using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Mcp;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int McpAniTickMs = 50;

	private static readonly string[] McpAniDirections = ["up", "left", "down", "right"];

	private static readonly Regex McpAniSlotRe = new(@"^(SPRITES|PICS|HEAD|BODY|SWORD|SHIELD|HORSE|ATTR([1-9]|[12][0-9]|30)|PARAM([1-9]|[12][0-9]|30))\z", RegexOptions.CultureInvariant);

	private static readonly Regex McpAniControlRe = new("[\u0000-\u0008\u000e-\u001f]", RegexOptions.CultureInvariant);

	private static readonly Regex McpAniHeadRe = new(@"^GANI0", RegexOptions.CultureInvariant);

	private static readonly Regex McpAniLineRe = new(@"^[\t\n\f\r ]*(SPRITE[\t\n\f\r ]|ANI[\t\n\f\r ]*$|MOVIE[\t\n\f\r ]*$)", RegexOptions.CultureInvariant | RegexOptions.Multiline);

	private static readonly Regex McpAniPlaceholderRe = new(@"^no-[a-z0-9_-]+\.png\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

	private static readonly Regex McpAniIndexLikeRe = new(@"^[-+]?[0-9]|^(?i)0x|^(true|false)\z|[\t\n\f\r ,]", RegexOptions.CultureInvariant);

	private static readonly Dictionary<string, string> McpAniFallbackImages = new() { ["SHIELD"] = "shield1.png", ["SWORD"] = "sword1.png", ["HEAD"] = "head19.png", ["BODY"] = "body.png", ["HORSE"] = "ride.png", ["PICS"] = "pics1.png", ["SPRITES"] = "sprites.png" };

	/// <summary>The name of an animation tab without its unsaved marker.</summary>
	private static string McpAniName(Doc doc) => doc.Title.StartsWith('*') ? doc.Title[1..] : doc.Title;

	/// <summary>The open animation tabs.</summary>
	private List<Doc> McpAniDocs()
	{
		var list = new List<Doc>();
		foreach (var doc in Docs)
		{
			if (doc.Kind == DocKind.Gani && doc.Gani is not null)
			{
				doc.GaniView ??= new GaniView();
				list.Add(doc);
			}
		}
		return list;
	}

	/// <summary>Finds the animation a call names: by number, name, path or name without extension, else the active one.</summary>
	private Doc McpAniDoc(McpArgs args)
	{
		var docs = McpAniDocs();
		if (docs.Count == 0)
			throw McpToolError.Failf("No animation is open. Create one with gani_new or open one with gani_open.");
		var reference = args.Str("gani");
		if (args.Has("gani") && McpAppIsNumber(args.Json["gani"]))
			reference = McpAppInt(args.Json["gani"]).ToString(CultureInfo.InvariantCulture);
		if (reference == "")
		{
			if (Active >= 0 && Active < Docs.Count && docs.Contains(Docs[Active]))
				return Docs[Active];
			return docs[^1];
		}
		if (int.TryParse(reference, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number >= 0 && number < docs.Count)
			return docs[number];
		static string Norm(string path) => path.Replace('\\', '/').ToLowerInvariant();
		Func<Doc, bool>[] matches =
		[
			doc => string.Equals(McpAniName(doc), reference, StringComparison.OrdinalIgnoreCase),
			doc => doc.GaniPath != "" && Norm(doc.GaniPath) == Norm(reference),
			doc => string.Equals(McpAniName(doc)[..(McpAniName(doc).Length - Path.GetExtension(McpAniName(doc)).Length)], reference, StringComparison.OrdinalIgnoreCase),
		];
		foreach (var same in matches)
		{
			var found = docs.FindIndex(doc => same(doc));
			if (found >= 0)
				return docs[found];
		}
		var open = docs.Select((doc, index) => index.ToString(CultureInfo.InvariantCulture) + ": " + McpAniName(doc));
		throw McpToolError.Failf("No open animation matches \"{0}\". Open animations: {1}.", reference, string.Join(", ", open));
	}

	/// <summary>Makes a tab the active one.</summary>
	private void McpAniActivate(Doc doc) => Active = Docs.IndexOf(doc);

	/// <summary>Puts the view of an animation back in range after its content changed.</summary>
	private static void McpAniReset(Doc doc)
	{
		var view = doc.GaniView!;
		var animation = doc.Gani!;
		view.Frame = Math.Max(0, Math.Min(view.Frame, animation.Frames.Count - 1));
		if (animation.SingleDir)
			view.Dir = 0;
		if (!animation.Sprites.ContainsKey(view.Selected))
			view.Selected = FirstSprite(animation);
		view.Inputs = [];
		view.SpriteInputs = [];
		view.MovieInputs = [];
		view.FrameFieldFrame = -1;
		view.TimelineFrame = -1;
		view.PieceSel = -1;
		view.PieceSelSet = [];
	}

	/// <summary>Applies a change to an animation as one undo step.</summary>
	private void McpAniEdit(Doc doc, string description, Action<Animation> change)
	{
		McpAniActivate(doc);
		GaniSnapshot(doc.Gani!, doc.GaniView!);
		doc.GaniView!.UndoDesc[^1] = description;
		change(doc.Gani!);
		McpAniReset(doc);
		MarkGaniDirty(doc);
	}

	/// <summary>Replaces a whole animation as one undo step.</summary>
	private void McpAniReplace(Doc doc, string description, Animation next)
	{
		McpAniActivate(doc);
		GaniSnapshot(doc.Gani!, doc.GaniView!);
		doc.GaniView!.UndoDesc[^1] = description;
		doc.Gani = next;
		McpAniReset(doc);
		MarkGaniDirty(doc);
	}

	/// <summary>The names of the images an animation uses that cannot be found.</summary>
	private List<string> McpAniMissingImages(Animation animation)
	{
		var missing = new List<string>();
		foreach (var index in animation.Order)
		{
			if (!animation.Sprites.TryGetValue(index, out var sprite))
				continue;
			var name = sprite.CustomImage;
			if (sprite.Type != "CUSTOM")
			{
				animation.Defaults.TryGetValue(sprite.Type, out var given);
				McpAniFallbackImages.TryGetValue(sprite.Type, out var fallback);
				name = McpAppDefault(given ?? "", fallback ?? "");
			}
			if (name != "" && !McpAniPlaceholderRe.IsMatch(name) && GaniRenderer.ImageFor(animation, sprite) is null && !missing.Contains(name))
				missing.Add(name);
		}
		return missing;
	}

	/// <summary>Describes an animation tab for a result.</summary>
	private SortedDictionary<string, object?> McpAniDescribe(Doc doc)
	{
		var animation = doc.Gani!;
		var duration = 0;
		foreach (var frame in animation.Frames)
			duration += frame.Duration;
		var defaults = new SortedDictionary<string, string>(animation.Defaults, StringComparer.Ordinal);
		var info = McpAppMap();
		info["name"] = McpAniName(doc);
		info["index"] = McpAniDocs().IndexOf(doc);
		info["path"] = "";
		info["unsaved"] = doc.GaniDirty;
		info["active"] = Active >= 0 && Active < Docs.Count && Docs[Active] == doc;
		info["mode"] = "animation";
		info["directions"] = 4;
		info["loop"] = animation.Loop;
		info["continuous"] = animation.Continuous;
		info["set_back_to"] = animation.NextAni;
		info["antialias"] = animation.Antialias;
		info["rotate_projectile"] = animation.RotateProjectile;
		info["defaults"] = defaults;
		info["sprites"] = animation.Sprites.Count;
		info["frames"] = animation.Frames.Count;
		info["duration_ms"] = duration;
		info["has_script"] = animation.Script != "";
		if (Path.IsPathRooted(doc.GaniPath))
			info["path"] = McpAppSlash(doc.GaniPath);
		if (animation.SingleDir)
			info["directions"] = 1;
		if (animation.HasLayer)
			info["layer"] = animation.Layer;
		if (animation.Movie)
		{
			var tracks = new List<object?>();
			foreach (var item in animation.MovieItems)
			{
				var track = McpAppMap();
				track["name"] = item.Name;
				track["kind"] = item.Kind.ToLowerInvariant();
				track["keys"] = item.Frames.Count;
				tracks.Add(track);
			}
			var movie = McpAppMap();
			movie["length_frames"] = animation.FrameCount;
			movie["tracks"] = tracks;
			info["mode"] = "movie";
			info["movie"] = movie;
		}
		return info;
	}

	/// <summary>Describes an animation under a key, with the images that are missing.</summary>
	private SortedDictionary<string, object?> McpAniOpened(Doc doc, string key)
	{
		var output = McpAppMap();
		output[key] = McpAniDescribe(doc);
		var missing = McpAniMissingImages(doc.Gani!);
		if (missing.Count > 0)
			output["missing_images"] = missing;
		return output;
	}

	/// <summary>Refuses text that cannot be an animation file.</summary>
	private static void McpAniCheckText(string text)
	{
		if (McpAniControlRe.IsMatch(text[..Math.Min(256, text.Length)]))
			throw McpToolError.Failf("This is not a readable .gani file (it may be encrypted or binary).");
		if (!McpAniHeadRe.IsMatch(text.Trim()) && !McpAniLineRe.IsMatch(text))
			throw McpToolError.Failf("This does not look like a .gani file: it has no GANI0001 header, SPRITE lines or ANI block. See the guide \"gani-format\".");
	}

	/// <summary>Refuses a name an open animation already has.</summary>
	private void McpAniNameFree(string name)
	{
		if (McpAniDocs().Exists(doc => string.Equals(McpAniName(doc), name, StringComparison.OrdinalIgnoreCase)))
			throw McpToolError.Failf("An animation named \"{0}\" is already open. Close it first, or use another name.", name);
	}

	/// <summary>Opens animation text as a new tab.</summary>
	private Doc McpAniOpenText(string name, string text, Encoding encoding, string file)
	{
		McpAniCheckText(text);
		McpAniNameFree(name);
		try
		{
			OpenGani(name, encoding.GetBytes(text.Replace("\r\n", "\n", StringComparison.Ordinal)), file);
		}
		catch (Exception failure) when (failure is not OutOfMemoryException)
		{
			throw McpToolError.Failf("{0} could not be read: {1}", name, failure.Message);
		}
		return Docs[Active];
	}

	/// <summary>The file name of an animation, with its extension.</summary>
	private static string McpAniFile(string name) => name.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? name : name + ".gani";

	/// <summary>Describes a sprite for a result.</summary>
	private static SortedDictionary<string, object?> McpAniDescribeSprite(Sprite sprite)
	{
		var output = McpAppMap();
		output["index"] = sprite.Index;
		output["source"] = sprite.Type == "CUSTOM" ? sprite.CustomImage : sprite.Type;
		output["x"] = sprite.Left;
		output["y"] = sprite.Top;
		output["width"] = sprite.Width;
		output["height"] = sprite.Height;
		if (sprite.Comment != "")
			output["comment"] = sprite.Comment;
		if (sprite.Rotation != 0)
			output["rotation"] = sprite.Rotation;
		if (sprite.Zoom != 1)
			output["zoom"] = sprite.Zoom;
		if (sprite.XScale != 1)
			output["stretch_x"] = sprite.XScale;
		if (sprite.YScale != 1)
			output["stretch_y"] = sprite.YScale;
		if (sprite.ColorEffect is { } color)
			output["color"] = new List<double> { Math.Round(color[0] * 255, MidpointRounding.AwayFromZero), Math.Round(color[1] * 255, MidpointRounding.AwayFromZero), Math.Round(color[2] * 255, MidpointRounding.AwayFromZero), Math.Round(color[3] * 255, MidpointRounding.AwayFromZero) };
		if (sprite.Mode is { } mode)
			output["mode"] = mode;
		if (sprite.Attached.Count > 0)
		{
			var list = new List<object?>();
			for (var index = 0; index < sprite.Attached.Count; index++)
			{
				var attachment = McpAppMap();
				attachment["sprite"] = sprite.Attached[index].Index;
				attachment["x"] = sprite.Attached[index].Offset.X;
				attachment["y"] = sprite.Attached[index].Offset.Y;
				attachment["behind"] = index < sprite.AttachBehind;
				list.Add(attachment);
			}
			output["attachments"] = list;
		}
		return output;
	}

	/// <summary>Describes a frame for a result.</summary>
	private static SortedDictionary<string, object?> McpAniDescribeFrame(Animation animation, int index)
	{
		var frame = animation.Frames[index];
		var pieces = McpAppMap();
		List<object?> List(int dir)
		{
			var output = new List<object?>();
			foreach (var piece in frame.Dirs[dir])
			{
				var entry = McpAppMap();
				entry["sprite"] = piece.SpriteIndex < 0 ? piece.SpriteName : piece.SpriteIndex;
				entry["x"] = piece.XOffset;
				entry["y"] = piece.YOffset;
				output.Add(entry);
			}
			return output;
		}
		if (animation.SingleDir)
		{
			pieces["all"] = List(0);
		}
		else
		{
			for (var dir = 0; dir < McpAniDirections.Length; dir++)
				pieces[McpAniDirections[dir]] = List(dir);
		}
		var result = McpAppMap();
		result["frame"] = index;
		result["duration_ms"] = frame.Duration;
		result["pieces"] = pieces;
		if (frame.Sounds.Count > 0)
		{
			var sounds = new List<object?>();
			foreach (var sound in frame.Sounds)
			{
				var entry = McpAppMap();
				entry["file"] = sound.FileName;
				entry["x"] = sound.XOffset / 16;
				entry["y"] = sound.YOffset / 16;
				entry["tick"] = sound.Tag;
				sounds.Add(entry);
			}
			result["sounds"] = sounds;
		}
		return result;
	}

	/// <summary>Builds a frame from a call's description of it.</summary>
	private static Frame McpAniBuildFrame(Animation animation, string name, McpArgs item, int position)
	{
		var frame = new Frame { Duration = item.IntOr("duration_ms", McpAniTickMs) };
		if (frame.Duration % McpAniTickMs != 0)
			throw McpToolError.Failf("frames[{0}].duration_ms is {1}; a frame lasts a multiple of {2} ms (one game tick), e.g. {3}.", position, frame.Duration, McpAniTickMs, Math.Max(McpAniTickMs, (int)Math.Round((double)frame.Duration / McpAniTickMs, MidpointRounding.AwayFromZero) * McpAniTickMs));
		var pieces = item.Obj("pieces");
		var directions = animation.SingleDir ? 1 : 4;
		for (var dir = 0; dir < directions; dir++)
		{
			var key = McpAniDirections[dir];
			if (!pieces.Has(key))
				key = "all";
			foreach (var entry in pieces.Objects(key))
			{
				var piece = new Piece { XOffset = (int)Math.Round(entry.Num("x"), MidpointRounding.AwayFromZero), YOffset = (int)Math.Round(entry.Num("y"), MidpointRounding.AwayFromZero) };
				if (entry.Has("sprite") && McpAppIsString(entry.Json["sprite"]))
				{
					var text = entry.Str("sprite").Trim();
					if (text == "" || McpAniIndexLikeRe.IsMatch(text))
						throw McpToolError.Failf("frames[{0}] names the sprite \"{1}\": a sprite name is one word that does not start with a digit.", position, text);
					piece.SpriteIndex = -1;
					piece.SpriteName = text;
					if (animation.ResolvePiece(piece) is null)
						throw McpToolError.Failf("frames[{0}] names the sprite \"{1}\", but no sprite of {2} has that image name. A name refers to a sprite whose source is an image file of that name (gani_list_sprites); otherwise use the sprite's index.", position, text, name);
				}
				else
				{
					piece.SpriteIndex = entry.Int("sprite");
					if (!animation.Sprites.ContainsKey(piece.SpriteIndex))
						throw McpToolError.Failf("frames[{0}] places sprite {1}, which is not defined. Define it with gani_set_sprites first; gani_list_sprites shows what exists.", position, piece.SpriteIndex);
				}
				frame.Dirs[dir].Add(piece);
			}
			if (frame.Dirs[dir].Count == 0)
			{
				var shown = animation.SingleDir ? "all" : McpAniDirections[dir];
				throw McpToolError.Failf("frames[{0}] has nothing placed for direction \"{1}\". Every direction of every frame needs at least one sprite (the shadow, for instance); use pieces.all to give all four the same.", position, shown);
			}
		}
		foreach (var sound in item.Objects("sounds"))
			frame.Sounds.Add(new Sound { FileName = sound.Str("file"), XOffset = sound.NumOr("x", 1.5) * 16, YOffset = sound.NumOr("y", 2) * 16, Tag = sound.IntOr("tick", 1) });
		return frame;
	}

	/// <summary>Refuses a movie where a sprite animation is needed.</summary>
	private static void McpAniNotMovie(Doc doc, string why)
	{
		if (doc.Gani!.Movie)
			throw McpToolError.Failf("{0} is a movie, which {1}. Use gani_get_movie, gani_set_movie, gani_set_movie_keys and gani_render_movie.", McpAniName(doc), why);
	}

	/// <summary>Refuses a frame number past the last frame.</summary>
	private static void McpAniFrameRange(Doc doc, int from)
	{
		if (from >= doc.Gani!.Frames.Count)
			throw McpToolError.Failf("{0} has frames 0-{1}; got {2}.", McpAniName(doc), doc.Gani.Frames.Count - 1, from);
	}

	/// <summary>The total duration of the frames of an animation.</summary>
	private static int McpAniDuration(Animation animation)
	{
		var duration = 0;
		foreach (var frame in animation.Frames)
			duration += frame.Duration;
		return duration;
	}

	/// <summary>Registers a tool that works on the animation the call names.</summary>
	private void McpAniTool(McpRegistry registry, string name, Func<Doc, McpArgs, object?> run) => registry.Tool(name, args => run(McpAniDoc(args), args));

	/// <summary>Registers the animation, movie and output tools.</summary>
	private void McpAniRegisterTools(McpRegistry registry)
	{
		McpAniRegisterOutputTools(registry);
		McpAniRegisterBasicTools(registry);
		McpAniRegisterEditTools(registry);
	}

	/// <summary>Registers the tools that create, open, save and close animations and change their properties.</summary>
	private void McpAniRegisterBasicTools(McpRegistry registry)
	{
		registry.Tool("gani_new", args =>
		{
			var name = McpAniFile(args.Str("name"));
			McpAniNameFree(name);
			var animation = new Animation { Loop = args.Bool("loop") };
			if (args.Bool("movie"))
			{
				animation.Movie = true;
				animation.FrameCount = args.IntOr("frames", 100);
			}
			else
			{
				foreach (var (slot, image) in new[] { ("SPRITES", "sprites.png"), ("PICS", "pics1.png"), ("HEAD", "head19.png"), ("BODY", "body.png"), ("SWORD", "sword1.png"), ("SHIELD", "shield1.png") })
				{
					animation.Defaults[slot] = image;
					animation.DefaultOrder.Add(slot);
				}
				animation.Sprites[0] = new Sprite { Index = 0, Type = "SPRITES", Width = 24, Height = 12, Comment = "shadow", XScale = 1, YScale = 1, Zoom = 1 };
				animation.Order = [0];
				animation.SingleDir = args.Bool("single_direction");
				var frame = new Frame { Duration = McpAniTickMs };
				for (var dir = 0; dir < 4; dir++)
				{
					if (dir == 0 || !animation.SingleDir)
						frame.Dirs[dir] = [new Piece { SpriteIndex = 0, XOffset = 12, YOffset = 34 + dir % 2 * 2 }];
				}
				animation.Frames = [frame];
			}
			var doc = new Doc { Kind = DocKind.Gani, Title = name, Gani = animation, GaniView = new GaniView() };
			doc.GaniView.Selected = FirstSprite(animation);
			OpenDocument(doc);
			McpAniReset(doc);
			MarkGaniDirty(doc);
			var output = McpAppMap();
			output["created"] = McpAniDescribe(doc);
			if (animation.Movie)
				output["next"] = "Add actors, texts, sprites and sounds with gani_set_movie, place them with gani_set_movie_keys, and look at the result with gani_render_movie.";
			return output;
		});
		registry.Tool("gani_open", args =>
		{
			var target = args.Str("path");
			var bundled = args.Str("bundled");
			if (target == "" && bundled == "")
			{
				var names = new List<string>();
				foreach (var file in Assets.ListFiles("ganis"))
				{
					if (file.EndsWith(".gani", StringComparison.OrdinalIgnoreCase))
						names.Add(file[(file.LastIndexOf('/') + 1)..]);
				}
				var listing = McpAppMap();
				listing["bundled"] = names;
				return listing;
			}
			byte[] data;
			string name;
			if (target != "")
			{
				if (!Path.IsPathRooted(target))
					throw McpToolError.Failf("path must be an absolute path.");
				foreach (var doc in McpAniDocs())
				{
					if (doc.GaniPath != "" && string.Equals(Path.GetFullPath(doc.GaniPath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
					{
						McpAniActivate(doc);
						var already = McpAppMap();
						already["opened"] = McpAniDescribe(doc);
						already["already_open"] = true;
						return already;
					}
				}
				try
				{
					data = File.ReadAllBytes(target);
				}
				catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
				{
					throw McpToolError.Failf("No such file: {0}", target);
				}
				name = Path.GetFileName(target);
			}
			else
			{
				name = McpAniFile(bundled);
				data = Assets.Read("ganis/" + name) ?? throw McpToolError.Failf("No bundled animation \"{0}\". Call gani_open with no arguments to list them.", name);
			}
			var opened = McpAniOpenText(name, Encoding.Latin1.GetString(data), Encoding.Latin1, target);
			return McpAniOpened(opened, "opened");
		});
		registry.Tool("gani_open_text", args =>
		{
			var doc = McpAniOpenText(McpAniFile(args.Str("name")), args.Str("text"), new UTF8Encoding(false), "");
			MarkGaniDirty(doc);
			return McpAniOpened(doc, "opened");
		});
		McpAniTool(registry, "gani_get_info", (doc, _) => McpAniDescribe(doc));
		McpAniTool(registry, "gani_get_text", (doc, _) => Encoding.UTF8.GetString(doc.Gani!.Encode()));
		McpAniTool(registry, "gani_set_text", (doc, args) =>
		{
			var text = args.Str("text");
			McpAniCheckText(text);
			Animation parsed;
			try
			{
				parsed = Animation.Parse(new UTF8Encoding(false).GetBytes(text.Replace("\r\n", "\n", StringComparison.Ordinal)));
			}
			catch (Exception failure) when (failure is not OutOfMemoryException)
			{
				throw McpToolError.Failf("The text could not be read: {0}", failure.Message);
			}
			McpAniReplace(doc, "Replace animation", parsed);
			return McpAniOpened(doc, "updated");
		});
		McpAniTool(registry, "gani_save", (doc, args) =>
		{
			var name = McpAniName(doc);
			var target = args.Str("path");
			if (target == "" && Path.IsPathRooted(doc.GaniPath))
				target = doc.GaniPath;
			if (target == "")
				throw McpToolError.Failf("{0} has never been saved. Pass an absolute path, e.g. \"<folder>/{0}\".", name);
			if (!Path.IsPathRooted(target))
				throw McpToolError.Failf("path must be an absolute path.");
			if (!string.Equals(Path.GetExtension(target), ".gani", StringComparison.OrdinalIgnoreCase))
				throw McpToolError.Failf("Save an animation to a path ending in .gani; got \"{0}\".", target);
			var data = doc.Gani!.Encode();
			try
			{
				var folder = Path.GetDirectoryName(target);
				if (!string.IsNullOrEmpty(folder))
					Directory.CreateDirectory(folder);
				File.WriteAllBytes(target, data);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
			{
				throw McpToolError.Failf("Could not save {0}: {1}", name, failure.Message);
			}
			doc.Gani.Raw = data;
			doc.GaniPath = target;
			doc.GaniDirty = false;
			doc.Title = Path.GetFileName(target);
			var saved = McpAppMap();
			saved["saved"] = doc.Title;
			saved["path"] = McpAppSlash(target);
			return saved;
		});
		McpAniTool(registry, "gani_close", (doc, args) =>
		{
			var name = McpAniName(doc);
			if (doc.GaniDirty && !args.Bool("discard_changes"))
				throw McpToolError.Failf("{0} has unsaved changes. Save it with gani_save, or pass discard_changes: true.", name);
			doc.GaniDirty = false;
			CloseDoc(Docs.IndexOf(doc));
			var output = McpAppMap();
			output["closed"] = name;
			output["open_animations"] = McpAniDocs().Select(McpAniName).ToList();
			return output;
		});
		McpAniTool(registry, "gani_undo", (doc, args) =>
		{
			McpAniActivate(doc);
			var before = Encoding.UTF8.GetString(doc.Gani!.Encode());
			var kept = doc.Gani;
			var key = "undone";
			if (args.Bool("redo"))
			{
				key = "redone";
				GaniRedo(doc.Gani, doc.GaniView!);
			}
			else
			{
				GaniUndo(doc.Gani, doc.GaniView!);
			}
			var animation = doc.Gani;
			animation.Layer = kept.Layer;
			animation.HasLayer = kept.HasLayer;
			animation.Antialias = kept.Antialias;
			animation.RotateProjectile = kept.RotateProjectile;
			McpAniReset(doc);
			var changed = Encoding.UTF8.GetString(animation.Encode()) != before;
			if (changed)
				MarkGaniDirty(doc);
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output[key] = changed;
			output["frames"] = animation.Frames.Count;
			output["sprites"] = animation.Sprites.Count;
			return output;
		});
		McpAniTool(registry, "gani_set_properties", (doc, args) =>
		{
			var defaults = args.Obj("defaults").Json;
			var bad = defaults.Select(pair => pair.Key).Where(slot => !McpAniSlotRe.IsMatch(slot.ToUpperInvariant())).ToList();
			if (bad.Count > 0)
			{
				bad.Sort(StringComparer.Ordinal);
				throw McpToolError.Failf("{0} is not a default image slot. Slots: SPRITES, PICS, HEAD, BODY, SWORD, SHIELD, HORSE, ATTR1-30, PARAM1-30.", string.Join(", ", bad));
			}
			var animation = doc.Gani!;
			if (args.Has("single_direction") && animation.Movie)
				throw McpToolError.Failf("A movie has no directions to change.");
			McpAniActivate(doc);
			if (args.Has("loop"))
				animation.Loop = args.Bool("loop");
			if (args.Has("continuous"))
				animation.Continuous = args.Bool("continuous");
			if (args.Has("antialias"))
				animation.Antialias = args.Bool("antialias");
			if (args.Has("rotate_projectile"))
				animation.RotateProjectile = args.Bool("rotate_projectile");
			var single = args.Bool("single_direction");
			if (args.Has("single_direction") && single != animation.SingleDir)
			{
				foreach (var frame in animation.Frames)
				{
					for (var dir = 1; dir < 4; dir++)
					{
						frame.Dirs[dir] = [];
						if (!single)
							frame.Dirs[dir] = [.. frame.Dirs[0].Select(piece => piece.Clone())];
					}
				}
				animation.SingleDir = single;
				doc.GaniView!.Undo = [];
				doc.GaniView.Redo = [];
				doc.GaniView.UndoDesc = [];
				if (!single)
					doc.GaniView.Dir = 2;
			}
			if (args.Has("set_back_to"))
				animation.NextAni = args.Str("set_back_to");
			if (args.Has("layer"))
			{
				animation.Layer = args.Int("layer");
				animation.HasLayer = true;
			}
			if (args.Has("script"))
				animation.Script = args.Str("script").Replace("\r\n", "\n", StringComparison.Ordinal);
			foreach (var (slot, node) in defaults)
			{
				var key = slot.ToUpperInvariant();
				var value = McpAppText(node);
				if (value == "")
				{
					animation.Defaults.Remove(key);
					animation.DefaultOrder.RemoveAll(entry => entry == key);
					continue;
				}
				if (!animation.Defaults.ContainsKey(key))
					animation.DefaultOrder.Add(key);
				animation.Defaults[key] = value;
			}
			McpAniReset(doc);
			MarkGaniDirty(doc);
			var output = McpAppMap();
			output["updated"] = McpAniDescribe(doc);
			var missing = McpAniMissingImages(animation);
			if (defaults.Count > 0 && missing.Count > 0)
				output["missing_images"] = missing;
			return output;
		});
	}

	/// <summary>Registers the tools that read and change sprites and frames.</summary>
	private void McpAniRegisterEditTools(McpRegistry registry)
	{
		McpAniTool(registry, "gani_list_sprites", (doc, _) =>
		{
			var list = new List<object?>();
			foreach (var index in doc.Gani!.Sprites.Keys.Order())
				list.Add(McpAniDescribeSprite(doc.Gani.Sprites[index]));
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["sprites"] = list;
			return output;
		});
		McpAniTool(registry, "gani_set_sprites", (doc, args) =>
		{
			var items = args.Objects("sprites");
			for (var position = 0; position < items.Count; position++)
			{
				var item = items[position];
				if (!item.Has("index") || !doc.Gani!.Sprites.ContainsKey(item.Int("index")))
				{
					foreach (var key in new[] { "source", "x", "y", "width", "height" })
					{
						if (!item.Has(key))
							throw McpToolError.Failf("sprites[{0}] is a new sprite and needs {1}.", position, key);
					}
				}
				var count = item.List("color").Count;
				if (count != 0 && count != 4)
					throw McpToolError.Failf("sprites[{0}].color needs four numbers: red, green, blue, alpha.", position);
			}
			var changed = new List<int>();
			McpAniEdit(doc, "Set sprites", animation =>
			{
				foreach (var item in items)
				{
					Sprite? sprite = null;
					if (item.Has("index"))
						animation.Sprites.TryGetValue(item.Int("index"), out sprite);
					if (sprite is null)
					{
						var next = 0;
						foreach (var index in animation.Sprites.Keys)
							next = Math.Max(next, index + 1);
						sprite = new Sprite { Index = item.IntOr("index", next), XScale = 1, YScale = 1, Zoom = 1 };
						animation.Sprites[sprite.Index] = sprite;
						animation.Order.Add(sprite.Index);
					}
					if (item.Has("source"))
					{
						var slot = item.Str("source").ToUpperInvariant();
						if (McpAniSlotRe.IsMatch(slot))
						{
							sprite.Type = slot;
							sprite.CustomImage = "";
						}
						else
						{
							sprite.Type = "CUSTOM";
							sprite.CustomImage = item.Str("source");
						}
					}
					if (item.Has("x"))
						sprite.Left = item.Int("x");
					if (item.Has("y"))
						sprite.Top = item.Int("y");
					if (item.Has("width"))
						sprite.Width = item.Int("width");
					if (item.Has("height"))
						sprite.Height = item.Int("height");
					if (item.Has("rotation"))
						sprite.Rotation = item.Num("rotation");
					if (item.Has("zoom"))
						sprite.Zoom = item.Num("zoom");
					if (item.Has("stretch_x"))
						sprite.XScale = item.Num("stretch_x");
					if (item.Has("stretch_y"))
						sprite.YScale = item.Num("stretch_y");
					if (item.Has("comment"))
						sprite.Comment = item.Str("comment");
					if (item.Has("mode"))
						sprite.Mode = item.Int("mode");
					if (item.Has("color"))
					{
						sprite.ColorEffect = null;
						var color = item.List("color");
						if (color.Count == 4)
						{
							sprite.ColorEffect = new double[4];
							for (var i = 0; i < 4; i++)
								sprite.ColorEffect[i] = (McpAppIsNumber(color[i]) ? color[i]!.GetValue<double>() : 0) / 255;
						}
					}
					if (item.Has("attachments"))
					{
						sprite.Attached = [];
						sprite.AttachBehind = 0;
						foreach (var behind in new[] { true, false })
						{
							foreach (var attachment in item.Objects("attachments"))
							{
								if (attachment.Bool("behind") != behind)
									continue;
								sprite.Attached.Add(new Attach(attachment.Int("sprite"), new PointI((int)attachment.Num("x"), (int)attachment.Num("y"))));
								if (behind)
									sprite.AttachBehind++;
							}
						}
					}
					changed.Add(sprite.Index);
				}
			});
			var list = new List<object?>();
			foreach (var index in changed)
				list.Add(McpAniDescribeSprite(doc.Gani!.Sprites[index]));
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["sprites"] = list;
			var missing = McpAniMissingImages(doc.Gani!);
			if (missing.Count > 0)
				output["missing_images"] = missing;
			return output;
		});
		McpAniTool(registry, "gani_delete_sprites", (doc, args) =>
		{
			var animation = doc.Gani!;
			var indices = args.List("indices").Select(McpAppInt).ToList();
			var unknown = indices.Where(index => !animation.Sprites.ContainsKey(index)).Select(index => index.ToString(CultureInfo.InvariantCulture)).ToList();
			if (unknown.Count > 0)
				throw McpToolError.Failf("{0} has no sprite {1}. Call gani_list_sprites for the indices.", McpAniName(doc), string.Join(", ", unknown));
			var doomed = new HashSet<Piece>(ReferenceEqualityComparer.Instance);
			var emptied = new List<string>();
			for (var i = 0; i < animation.Frames.Count; i++)
			{
				var frame = animation.Frames[i];
				for (var dir = 0; dir < 4; dir++)
				{
					var gone = 0;
					foreach (var piece in frame.Dirs[dir])
					{
						var sprite = animation.ResolvePiece(piece);
						if ((sprite is not null && indices.Contains(sprite.Index)) || (piece.SpriteIndex >= 0 && indices.Contains(piece.SpriteIndex)))
						{
							doomed.Add(piece);
							gone++;
						}
					}
					if (gone > 0 && gone == frame.Dirs[dir].Count && (dir == 0 || !animation.SingleDir))
					{
						var label = "frame " + i.ToString(CultureInfo.InvariantCulture) + " " + McpAniDirections[dir];
						if (animation.SingleDir)
							label = "frame " + i.ToString(CultureInfo.InvariantCulture);
						emptied.Add(label);
					}
				}
			}
			if (emptied.Count > 0 && !animation.Movie)
			{
				var what = indices.Count > 1 ? "these sprites" : "this sprite";
				var more = "";
				if (emptied.Count > 6)
				{
					more = string.Format(CultureInfo.InvariantCulture, " and {0} more", emptied.Count - 6);
					emptied = emptied[..6];
				}
				throw McpToolError.Failf("Deleting {0} would leave nothing placed in {1}{2}. Put something else there with gani_set_frames first, or delete those frames.", what, string.Join(", ", emptied), more);
			}
			var removed = 0;
			McpAniEdit(doc, "Delete sprites", edited =>
			{
				foreach (var frame in edited.Frames)
				{
					for (var dir = 0; dir < 4; dir++)
					{
						frame.Dirs[dir].RemoveAll(piece =>
						{
							var isDoomed = doomed.Contains(piece);
							if (isDoomed)
								removed++;
							return isDoomed;
						});
					}
				}
				foreach (var index in indices)
					edited.Sprites.Remove(index);
				edited.Order.RemoveAll(index => indices.Contains(index));
				foreach (var sprite in edited.Sprites.Values)
				{
					for (var i = sprite.Attached.Count - 1; i >= 0; i--)
					{
						if (!indices.Contains(sprite.Attached[i].Index))
							continue;
						if (i < sprite.AttachBehind)
							sprite.AttachBehind--;
						sprite.Attached.RemoveAt(i);
					}
				}
			});
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["deleted"] = indices.Count;
			output["placements_removed"] = removed;
			output["sprites"] = doc.Gani!.Sprites.Count;
			return output;
		});
		McpAniTool(registry, "gani_get_frames", (doc, args) =>
		{
			var from = args.Int("from");
			McpAniFrameRange(doc, from);
			var frames = new List<object?>();
			var end = Math.Min(doc.Gani!.Frames.Count, from + args.IntOr("count", 20));
			for (var i = from; i < end; i++)
				frames.Add(McpAniDescribeFrame(doc.Gani, i));
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["total_frames"] = doc.Gani.Frames.Count;
			output["frames"] = frames;
			return output;
		});
		McpAniTool(registry, "gani_set_frames", (doc, args) =>
		{
			McpAniNotMovie(doc, "has no frames of sprites");
			var items = args.Objects("frames");
			var count = doc.Gani!.Frames.Count;
			var mode = McpAppDefault(args.Str("mode"), "replace");
			if (items.Count == 0)
				throw McpToolError.Failf("frames is empty.");
			var at = args.IntOr("at", count);
			if (at > count)
				throw McpToolError.Failf("{0} has {1} frame{2}; `at` can be 0-{3} ({3} appends), got {4}.", McpAniName(doc), count, count == 1 ? "" : "s", count, at);
			if (mode == "replace_all")
				at = 0;
			var built = new List<Frame>();
			for (var i = 0; i < items.Count; i++)
				built.Add(McpAniBuildFrame(doc.Gani, McpAniName(doc), items[i], i));
			McpAniEdit(doc, "Set frames", animation =>
			{
				switch (mode)
				{
					case "replace_all":
						animation.Frames = [.. built];
						break;
					case "insert":
						animation.Frames.InsertRange(at, built);
						break;
					default:
						animation.Frames.RemoveRange(at, Math.Min(animation.Frames.Count, at + built.Count) - at);
						animation.Frames.InsertRange(at, built);
						break;
				}
			});
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["wrote"] = built.Count;
			output["at"] = at;
			output["total_frames"] = doc.Gani.Frames.Count;
			output["duration_ms"] = McpAniDuration(doc.Gani);
			return output;
		});
		McpAniTool(registry, "gani_delete_frames", (doc, args) =>
		{
			McpAniNotMovie(doc, "has no frames of sprites");
			var from = args.Int("from");
			McpAniFrameRange(doc, from);
			var count = Math.Min(args.IntOr("count", 1), doc.Gani!.Frames.Count - from);
			if (count >= doc.Gani.Frames.Count)
				throw McpToolError.Failf("That would delete every frame; an animation needs at least one. Use gani_set_frames with mode \"replace_all\" to start over.");
			McpAniEdit(doc, "Delete frames", animation => animation.Frames.RemoveRange(from, count));
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["deleted"] = count;
			output["total_frames"] = doc.Gani.Frames.Count;
			return output;
		});
	}
}
