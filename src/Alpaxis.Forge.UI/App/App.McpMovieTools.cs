using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] McpAniMovieKinds = ["CHAR", "TEXT", "SPRITE", "SOUND"];

	private static readonly string[] McpAniMovieFlags = ["bold", "italic", "centered", "rightaligned", "underline", "strikeout", "wordwrap", "shaded"];

	private static readonly string[] McpAniMovieImages = ["head", "body", "sword", "shield", "horse"];

	private static readonly string[] McpAniMovieOrderKeys = [.. new[] { "visible", "dx", "dy", "layer", "ani", "dir", "playerlook", "chat", "text", "head", "body", "sprite #", "font", "color", "zoom" }, .. McpAniMovieFlags];

	private static readonly Dictionary<string, string[]> McpAniMovieKindFields = new()
	{
		["CHAR"] = ["ani", "dir", "chat", "playerlook", "head", "body", "sword", "shield", "horse"],
		["TEXT"] = [.. new[] { "text", "font", "color", "zoom" }, .. McpAniMovieFlags],
		["SPRITE"] = ["sprite"],
		["SOUND"] = ["file"],
	};

	private static readonly Regex McpAniMovieColorRe = new(@"^(#|0x)?[0-9a-f]{6}\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

	/// <summary>Splits a movie key into its attributes.</summary>
	private static Dictionary<string, string> McpAniMovieMap(string raw)
	{
		var output = new Dictionary<string, string>();
		foreach (var token in SplitMovieTokens(raw))
		{
			var key = MovieTokenKey(token);
			if (key != "")
				output[key] = MovieTokenValue(token);
		}
		return output;
	}

	/// <summary>Writes the attributes of a movie key in the order the file keeps.</summary>
	private static string McpAniMovieRaw(MovieItem item, int frame, Dictionary<string, string> key)
	{
		var extra = key.Keys.Where(name => !McpAniMovieOrderKeys.Contains(name) && name != "name").ToList();
		extra.Sort(StringComparer.Ordinal);
		var pairs = new List<string>();
		foreach (var name in McpAniMovieOrderKeys.Concat(extra))
		{
			if (!key.TryGetValue(name, out var value))
				continue;
			if (value == "")
			{
				if (name != "chat" && name != "text")
					continue;
				var last = "";
				foreach (var id in item.MovieFrameIds())
				{
					if (McpAniMovieMap(item.Frames[id]).TryGetValue(name, out var earlier) && id < frame)
						last = earlier;
				}
				if (last == "")
					continue;
			}
			pairs.Add(name + "=" + MovieQuote(value));
		}
		return string.Join(',', pairs);
	}

	/// <summary>Refuses a sprite animation where a movie is needed.</summary>
	private static void McpAniRequireMovie(Doc doc)
	{
		if (!doc.Gani!.Movie)
			throw McpToolError.Failf("{0} is a sprite animation, not a movie. Create a movie with gani_new (movie: true), or switch this one with gani_set_mode.", McpAniName(doc));
	}

	/// <summary>Finds a movie item by id or name.</summary>
	private static int McpAniMovieItem(Animation animation, JsonNode? reference)
	{
		var text = McpAppText(reference);
		if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id))
		{
			var found = animation.MovieItems.FindIndex(item => item.Id == id);
			if (found >= 0)
				return found;
		}
		var named = new List<int>();
		var ids = new List<string>();
		var all = new List<string>();
		for (var i = 0; i < animation.MovieItems.Count; i++)
		{
			var item = animation.MovieItems[i];
			all.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1} ({2})", item.Id, item.Name, item.Kind));
			if (string.Equals(item.Name, text, StringComparison.OrdinalIgnoreCase))
			{
				named.Add(i);
				ids.Add(item.Id.ToString(CultureInfo.InvariantCulture));
			}
		}
		if (named.Count == 1)
			return named[0];
		if (named.Count > 1)
			throw McpToolError.Failf("{0} items are named \"{1}\": use the id ({2}).", named.Count, text, string.Join(", ", ids));
		throw McpToolError.Failf("No movie item \"{0}\". Items: {1}.", text, McpAppDefault(string.Join(", ", all), "none"));
	}

	/// <summary>Parses a number the way the movie keys are read: 0 when it is not one.</summary>
	private static double McpAniNumber(string text) => double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;

	/// <summary>Describes one key of a movie item.</summary>
	private static SortedDictionary<string, object?> McpAniDescribeKey(MovieItem item, int frame)
	{
		var output = McpAppMap();
		output["frame"] = frame;
		var attrs = new SortedDictionary<string, string>(StringComparer.Ordinal);
		foreach (var (name, value) in McpAniMovieMap(item.Frames[frame]))
		{
			var number = McpAniNumber(value);
			if (name == "name")
			{
				continue;
			}
			else if (name == "visible" || name == "playerlook" || McpAniMovieFlags.Contains(name))
			{
				output[name] = value == "true" || value == "1";
			}
			else if (name == "dir" && (int)number >= 0 && (int)number < 4)
			{
				output[name] = McpAniDirections[(int)number];
			}
			else if (name is "dx" or "dy" or "layer" or "dir")
			{
				output[name] = (int)number;
			}
			else if (name == "sprite #")
			{
				output["sprite"] = (int)number;
			}
			else if (name == "zoom")
			{
				output[name] = number;
			}
			else if (name is "ani" or "chat" or "text" or "head" or "body" or "sword" or "shield" or "horse" or "font" or "color" or "file")
			{
				output[name] = value;
			}
			else
			{
				attrs[name] = value;
			}
		}
		if (attrs.Count > 0)
			output["attrs"] = attrs;
		return output;
	}

	/// <summary>Describes a movie item, with its keys when asked.</summary>
	private static SortedDictionary<string, object?> McpAniDescribeItem(Animation animation, MovieItem item, bool withKeys)
	{
		var frames = item.MovieFrameIds();
		var output = McpAppMap();
		output["id"] = item.Id;
		output["name"] = item.Name;
		output["kind"] = item.Kind;
		output["key_frames"] = frames;
		if (withKeys)
			output["keys"] = frames.Select(frame => (object?)McpAniDescribeKey(item, frame)).ToList();
		var beyond = frames.FindIndex(frame => frame >= animation.FrameCount);
		if (beyond >= 0)
			output["keys_beyond_the_end"] = frames[beyond..];
		return output;
	}

	/// <summary>Describes what an item shows at a frame; null when it has no keys.</summary>
	private static SortedDictionary<string, object?>? McpAniItemAt(MovieItem item, int frame)
	{
		if (item.Frames.Count == 0)
			return null;
		var (state, dx, dy) = MovieState(item, frame);
		var output = McpAppMap();
		output["id"] = item.Id;
		output["name"] = item.Name;
		output["kind"] = item.Kind;
		output["visible"] = !state.TryGetValue("visible", out var visible) || visible != "false";
		output["dx"] = (int)dx;
		output["dy"] = (int)dy;
		string Get(string key) => state.TryGetValue(key, out var value) ? value : "";
		switch (item.Kind)
		{
			case "CHAR":
			{
				var dir = 2;
				if (state.TryGetValue("dir", out var text))
					int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out dir);
				output["ani"] = McpAppDefault(Get("ani"), "idle");
				output["dir"] = McpAniDirections[Math.Clamp(dir, 0, 3)];
				if (Get("chat") != "")
					output["chat"] = Get("chat");
				break;
			}
			case "TEXT":
				output["text"] = Get("text");
				break;
			case "SPRITE":
			{
				int.TryParse(Get("sprite #"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var sprite);
				output["sprite"] = sprite;
				break;
			}
			case "SOUND":
				output["file"] = Get("file");
				output["plays_now"] = item.MovieFrameIds()[0] == frame;
				break;
		}
		return output;
	}

	/// <summary>The length of a movie in milliseconds.</summary>
	private static int McpAniMovieDuration(Animation animation) => animation.Loop ? (animation.FrameCount + 1) * McpAniTickMs : animation.FrameCount * McpAniTickMs;

	/// <summary>Merges attributes into a key of an item at a frame.</summary>
	private static void McpAniWriteKey(Animation animation, string name, MovieItem item, int frame, McpArgs patch, string where)
	{
		var own = McpAniMovieKindFields.GetValueOrDefault(item.Kind, []);
		var wrong = new List<string>();
		foreach (var key in patch.Json.Select(pair => pair.Key))
		{
			if (!own.Contains(key) && McpAniMovieKinds.Any(kind => McpAniMovieKindFields[kind].Contains(key)))
				wrong.Add(key);
		}
		if (wrong.Count > 0)
		{
			wrong.Sort(StringComparer.Ordinal);
			throw McpToolError.Failf("{0}: {1} {2} not apply to {3}, which is a {4}. A {4} key takes: visible, dx, dy, layer, {5}, attrs.", where, string.Join(", ", wrong), wrong.Count == 1 ? "does" : "do", item.Name, item.Kind, string.Join(", ", own));
		}
		var exists = item.Frames.TryGetValue(frame, out var earlier);
		var map = McpAniMovieMap(earlier ?? "");
		var hadX = map.ContainsKey("dx");
		var hadY = map.ContainsKey("dy");
		if (patch.Has("dx") != patch.Has("dy") && !(hadX && hadY))
			throw McpToolError.Failf("{0}: give dx and dy together.", where);
		if (patch.Has("sprite") && !animation.Sprites.ContainsKey(patch.Int("sprite")))
			throw McpToolError.Failf("{0}: sprite {1} is not defined in {2}. Define it with gani_set_sprites.", where, patch.Int("sprite"), name);
		if (patch.Json.Count == 0 && !exists)
			throw McpToolError.Failf("{0}: give at least one attribute for the key; a key that sets nothing is not kept in the file.", where);
		if (patch.Has("color") && !McpAniMovieColorRe.IsMatch(patch.Str("color")))
			throw McpToolError.Failf("{0}: color must be six hex digits such as \"FFFFFF\", got \"{1}\".", where, patch.Str("color"));
		foreach (var image in McpAniMovieImages)
		{
			if (patch.Has(image) && patch.Str(image) == "")
				throw McpToolError.Failf("{0}: {1} cannot be empty. Use playerlook, or leave {1} out to keep what an earlier key set.", where, image);
		}
		foreach (var (attr, value) in patch.Obj("attrs").Json)
		{
			var text = McpAppText(value);
			if (text == "" || text.Contains('\r', StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal))
				throw McpToolError.Failf("{0}: attrs.{1} must be one line of text that is not empty.", where, attr);
		}
		foreach (var field in new[] { "text", "chat", "ani", "file", "font" })
		{
			var text = patch.Str(field);
			if (text.Contains('\r', StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal))
				throw McpToolError.Failf("{0}: {1} cannot hold a line break.", where, field);
		}
		foreach (var (field, value) in patch.Json)
		{
			switch (field)
			{
				case "attrs":
					foreach (var (attr, v) in patch.Obj("attrs").Json)
						map[attr.ToLowerInvariant()] = McpAppText(v);
					break;
				case "dir":
					map["dir"] = Math.Max(0, Array.IndexOf(McpAniDirections, patch.Str("dir"))).ToString(CultureInfo.InvariantCulture);
					break;
				case "sprite":
					map["sprite #"] = patch.Int("sprite").ToString(CultureInfo.InvariantCulture);
					break;
				case "color":
					map["color"] = patch.Str("color")[^6..].ToUpperInvariant();
					break;
				default:
					map[field] = McpAppText(value);
					break;
			}
		}
		item.Frames[frame] = McpAniMovieRaw(item, frame, map);
	}

	/// <summary>The first key of a new item: what a call gave over the defaults of its kind.</summary>
	private static McpArgs McpAniFirstKey(Animation animation, string kind, McpArgs given, string where)
	{
		if (kind == "SOUND" && given.Str("file") == "")
			throw McpToolError.Failf("{0}: a SOUND item needs the file it plays, e.g. key: {{ file: \"sword.wav\" }}.", where);
		if (kind == "SPRITE" && !given.Has("sprite"))
		{
			var first = animation.Order.Count > 0 ? animation.Order.Min() : 0;
			throw McpToolError.Failf("{0}: a SPRITE item needs the sprite it shows, e.g. key: {{ sprite: {1} }} (gani_list_sprites).", where, first);
		}
		var key = new JsonObject { ["visible"] = true, ["dx"] = -16.0, ["dy"] = -24.0, ["layer"] = 1.0 };
		switch (kind)
		{
			case "TEXT":
				key = new JsonObject { ["visible"] = true, ["dx"] = 0.0, ["dy"] = -32.0, ["layer"] = 1.0, ["text"] = "text", ["font"] = "Tempus Sans ITC", ["color"] = "FFFFFF", ["zoom"] = 1.0 };
				break;
			case "CHAR":
				key["ani"] = "idle";
				key["dir"] = "down";
				break;
		}
		foreach (var (name, value) in given.Json)
			key[name] = value?.DeepClone();
		return new McpArgs(key);
	}

	/// <summary>The images and actor animations a movie uses that cannot be found.</summary>
	private (List<string> Images, List<string> Anis) McpAniMovieAssets(Animation animation)
	{
		var images = McpAniMissingImages(animation);
		var anis = new List<string>();
		static void Note(List<string> list, string name)
		{
			if (!list.Contains(name))
				list.Add(name);
		}
		foreach (var item in animation.MovieItems)
		{
			if (item.Kind != "CHAR")
				continue;
			foreach (var frame in item.MovieFrameIds())
			{
				var key = McpAniMovieMap(item.Frames[frame]);
				var name = McpAppDefault(key.GetValueOrDefault("ani", ""), "idle");
				var sub = MovieAni(name);
				if (sub is null)
				{
					Note(anis, name);
				}
				else
				{
					foreach (var missing in McpAniMissingImages(sub))
						Note(images, missing);
				}
				foreach (var slot in McpAniMovieImages)
				{
					var file = key.GetValueOrDefault(slot, "");
					if (file != "" && !Assets.ImageExists(file) && !Assets.ImageExists("images/" + file))
						Note(images, file);
				}
			}
		}
		return (images, anis);
	}

	/// <summary>The area a movie fills at the given frames, with a margin.</summary>
	private RectI McpAniMovieBounds(Animation animation, List<int> frames)
	{
		var union = default(RectI);
		McpAppPaint(new PointI(64, 64), c =>
		{
			foreach (var frame in frames)
			{
				foreach (var item in animation.MovieItems)
				{
					if (item.Kind == "SOUND")
						continue;
					var box = MovieItemBounds(c, animation, item, frame, default, 1);
					if (box.IsEmpty)
						continue;
					union = union.Union(box);
					var (state, dx, dy) = MovieState(item, frame);
					if (item.Kind == "CHAR" && state.TryGetValue("chat", out var chat) && chat != "")
					{
						var m = c.Measure(chat, 20, "TempusSansITC", 1 << 20, TextAlign.Center);
						var x = (int)dx + 16;
						var y = (int)dy - 3;
						union = union.Union(RectI.From(x - m.X / 2, y - m.Y, x + m.X / 2 + 3, y + 2));
					}
				}
			}
		});
		return union.IsEmpty ? RectI.From(-32, -32, 32, 32) : union.Inset(-4);
	}

	/// <summary>Draws one movie frame so that the top left corner of the view lands on the cell.</summary>
	private void McpAniMovieCell(UiContext c, Animation animation, int frame, RectI view, double scale, RectI at, Rgba fill)
	{
		c.WithClip(at, () =>
		{
			if (fill.A > 0)
				c.Fill(at, fill);
			c.WithOffset(at.Min.X, at.Min.Y, () => c.WithScale(scale, () => c.WithOffset(-view.Min.X, -view.Min.Y, () =>
			{
				var order = new List<(MovieItem Item, int Layer)>();
				foreach (var item in animation.MovieItems)
				{
					var (state, _, _) = MovieState(item, frame);
					if (!state.TryGetValue("visible", out var visible) || visible != "false")
					{
						int.TryParse(state.GetValueOrDefault("layer", ""), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var layer);
						order.Add((item, layer));
					}
				}
				var sorted = order.OrderBy(entry => entry.Layer).ThenBy(entry => entry.Item.Id).ToList();
				foreach (var (item, _) in sorted)
				{
					var (state, dx, dy) = MovieState(item, frame);
					DrawMovieItem(c, animation, null, item, state, frame, (int)dx, (int)dy, 1);
				}
			})));
		});
	}

	/// <summary>The view a call asks for, when it gives one.</summary>
	private static RectI? McpAniMovieView(McpArgs args)
	{
		var view = args.Obj("view");
		if (view.Num("width") <= 0 || view.Num("height") <= 0)
			return null;
		var x = view.Int("x");
		var y = view.Int("y");
		return RectI.From(x, y, x + (int)Math.Ceiling(view.Num("width")), y + (int)Math.Ceiling(view.Num("height")));
	}

	/// <summary>Exports a movie as a GIF.</summary>
	private SortedDictionary<string, object?> McpAniExportMovie(Doc doc, McpArgs args, string target, Rgba fill)
	{
		var animation = doc.Gani!;
		var from = args.Int("from");
		var step = args.IntOr("step", 1);
		var last = Math.Min(args.IntOr("to", animation.FrameCount - 1), animation.FrameCount - 1);
		if (from > last)
			throw McpToolError.Failf("from ({0}) is beyond the last frame to export ({1}).", from, last);
		var picked = new List<int>();
		for (var frame = from; frame <= last; frame += Math.Max(1, step))
			picked.Add(frame);
		if (picked.Count > 600)
			throw McpToolError.Failf("That is {0} frames; export at most 600 at a time (use step, or from and to).", picked.Count);
		var (images, anis) = McpAniMovieAssets(animation);
		var view = McpAniMovieView(args) ?? McpAniMovieBounds(animation, picked);
		var scale = args.IntOr("scale", 2);
		var padding = args.IntOr("padding", 4);
		var size = new PointI(view.Dx * scale + padding * 2, view.Dy * scale + padding * 2);
		if (size.X > 4000 || size.Y > 4000)
			throw McpToolError.Failf("A frame of that export would be {0}x{1} pixels. Lower scale or give a view around the part to export.", size.X, size.Y);
		if ((double)picked.Count * size.X * size.Y * 4 > 400e6)
			throw McpToolError.Failf("That export is too large to hold in memory: lower scale, export fewer frames (step, from, to) or give a smaller view.");
		var frames = new List<PixelImage>();
		var delays = new List<int>();
		foreach (var frame in picked)
		{
			var shown = RectI.From(view.Min.X - padding / scale, view.Min.Y - padding / scale, view.Max.X, view.Max.Y);
			var at = RectI.From(padding % scale, padding % scale, size.X, size.Y);
			frames.Add(McpAppPaint(size, c =>
			{
				if (fill.A > 0)
					c.Fill(RectI.From(0, 0, size.X, size.Y), fill);
				McpAniMovieCell(c, animation, frame, shown, scale, at, fill);
			}));
			delays.Add(McpAniTickMs * Math.Max(1, step));
		}
		byte[] data;
		try
		{
			data = GaniExporter.EncodeGif(frames, delays, args.BoolOr("loop", true));
		}
		catch (InvalidOperationException failure)
		{
			throw McpToolError.Failf("The GIF could not be made: {0}", failure.Message);
		}
		McpAppWriteFile(target, data);
		var output = McpAppMap();
		output["gani"] = McpAniName(doc);
		output["path"] = target;
		output["frames"] = picked.Count;
		output["size"] = string.Format(CultureInfo.InvariantCulture, "{0}x{1}", size.X, size.Y);
		output["bytes"] = data.Length;
		if (images.Count > 0)
			output["missing_images"] = images;
		if (anis.Count > 0)
			output["missing_actor_animations"] = anis;
		return output;
	}

	/// <summary>Registers the tools that switch an animation between sprite and movie mode and edit and draw movies.</summary>
	private void McpAniRegisterMovieTools(McpRegistry registry)
	{
		McpAniTool(registry, "gani_set_mode", (doc, args) =>
		{
			var animation = doc.Gani!;
			var toMovie = args.Str("mode") == "movie";
			var name = McpAniName(doc);
			var target = toMovie ? "a movie" : "a sprite animation";
			if (toMovie == animation.Movie)
				throw McpToolError.Failf("{0} already is {1}.", name, target);
			var lost = "";
			var placed = animation.Frames.Count(frame => frame.Dirs[0].Count + frame.Dirs[1].Count + frame.Dirs[2].Count + frame.Dirs[3].Count != 0);
			if (toMovie && placed > 0)
				lost = string.Format(CultureInfo.InvariantCulture, "the sprites placed in {0} frame(s)", placed);
			else if (!toMovie && animation.MovieItems.Count > 0)
				lost = string.Format(CultureInfo.InvariantCulture, "{0} movie item(s) with their keyframes", animation.MovieItems.Count);
			if (lost != "" && !args.Bool("confirm"))
				throw McpToolError.Failf("Switching {0} to {1} removes {2}. Pass confirm: true to go ahead (gani_undo brings them back).", name, target, lost);
			var description = toMovie ? "Switch to Movie Mode" : "Switch to Sprite Mode";
			var count = args.IntOr("frames", Math.Max(100, animation.Frames.Count));
			McpAniEdit(doc, description, edited =>
			{
				edited.Movie = toMovie;
				edited.SingleDir = false;
				edited.Frames = [];
				doc.GaniView!.MovieSel = -1;
				if (toMovie)
				{
					edited.FrameCount = count;
					return;
				}
				var shadow = 0;
				if (!edited.Sprites.ContainsKey(0) && edited.Order.Count > 0)
					shadow = edited.Order[0];
				var frame = new Alpaxis.Forge.Gani.Frame { Duration = McpAniTickMs };
				for (var dir = 0; dir < 4; dir++)
					frame.Dirs[dir] = [new Piece { SpriteIndex = shadow, XOffset = 12, YOffset = 34 + dir % 2 * 2 }];
				edited.MovieItems = [];
				edited.Frames = [frame];
				edited.FrameCount = 0;
				doc.GaniView!.Frame = 0;
			});
			var output = McpAppMap();
			output["changed"] = McpAniDescribe(doc);
			if (lost != "")
				output["removed"] = lost;
			return output;
		});
		McpAniMovieTool(registry, "gani_get_movie", (doc, args) =>
		{
			var animation = doc.Gani!;
			var frame = args.Int("frame");
			if (args.Has("frame") && frame >= animation.FrameCount)
				throw McpToolError.Failf("{0} has frames 0-{1}; got {2}.", McpAniName(doc), animation.FrameCount - 1, frame);
			var only = -1;
			if (args.Has("item"))
				only = McpAniMovieItem(animation, args.Json["item"]);
			var items = new List<object?>();
			for (var i = 0; i < animation.MovieItems.Count; i++)
			{
				if (only >= 0 && i != only)
					continue;
				var entry = McpAniDescribeItem(animation, animation.MovieItems[i], true);
				if (args.Has("frame"))
					entry["at_frame"] = McpAniItemAt(animation.MovieItems[i], frame);
				items.Add(entry);
			}
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["frame_count"] = animation.FrameCount;
			output["duration_ms"] = McpAniMovieDuration(animation);
			output["loop"] = animation.Loop;
			output["set_back_to"] = animation.NextAni;
			output["items"] = items;
			return output;
		});
		McpAniMovieTool(registry, "gani_set_movie", (doc, args) =>
		{
			if (!args.Has("length") && !args.Has("add") && !args.Has("change") && !args.Has("delete"))
				throw McpToolError.Failf("Nothing to change: give length, add, change or delete.");
			var next = doc.Gani!.Clone();
			var end = args.IntOr("length", next.FrameCount);
			static bool ValidName(McpArgs item) => !item.Has("name") || (item.Str("name").Trim() != "" && !item.Str("name").Contains('\r', StringComparison.Ordinal) && !item.Str("name").Contains('\n', StringComparison.Ordinal));
			var adds = args.Objects("add");
			for (var i = 0; i < adds.Count; i++)
			{
				if (adds[i].Int("frame") >= end)
					throw McpToolError.Failf("add[{0}].frame is {1}; the movie has frames 0-{2}.", i, adds[i].Int("frame"), end - 1);
				if (!ValidName(adds[i]))
					throw McpToolError.Failf("add[{0}].name must be one line of text.", i);
			}
			var changes = args.Objects("change");
			for (var i = 0; i < changes.Count; i++)
			{
				var entry = changes[i];
				var at = McpAniMovieItem(next, entry.Has("item") ? entry.Json["item"] : null);
				var item = next.MovieItems[at];
				if (!ValidName(entry))
					throw McpToolError.Failf("change[{0}].name must be one line of text.", i);
				var kind = entry.Str("kind");
				if (kind != "" && kind != item.Kind)
				{
					if (item.Frames.Count > 0)
						throw McpToolError.Failf("{0} has keys made for a {1}; delete it and add a {2} instead.", item.Name, item.Kind, kind);
					item.Kind = kind;
				}
				if (entry.Has("name"))
					item.Name = entry.Str("name").Trim();
			}
			var doomed = new List<int>();
			foreach (var reference in args.List("delete"))
				doomed.Add(next.MovieItems[McpAniMovieItem(next, reference)].Id);
			var pruned = 0;
			if (args.Has("length"))
			{
				next.FrameCount = end;
				if (args.Bool("prune_keys"))
				{
					foreach (var item in next.MovieItems)
					{
						foreach (var frame in item.MovieFrameIds())
						{
							if (frame >= end)
							{
								item.Frames.Remove(frame);
								pruned++;
							}
						}
					}
				}
			}
			next.MovieItems.RemoveAll(item => doomed.Contains(item.Id));
			var added = new List<int>();
			for (var i = 0; i < adds.Count; i++)
			{
				var entry = adds[i];
				var id = 0;
				foreach (var existing in next.MovieItems)
					id = Math.Max(id, existing.Id + 1);
				var kind = entry.Str("kind");
				var prefix = kind == "TEXT" ? "Text" : "Actor";
				var item = new MovieItem { Id = id, Kind = kind, Name = McpAppDefault(entry.Str("name").Trim(), prefix + id.ToString(CultureInfo.InvariantCulture)), Frames = [] };
				var key = McpAniFirstKey(next, kind, entry.Obj("key"), string.Format(CultureInfo.InvariantCulture, "add[{0}]", i));
				McpAniWriteKey(next, McpAniName(doc), item, entry.Int("frame"), key, string.Format(CultureInfo.InvariantCulture, "add[{0}].key", i));
				next.MovieItems.Add(item);
				added.Add(id);
			}
			McpAniReplace(doc, "Edit movie", next);
			doc.GaniView!.MovieSel = -1;
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["frame_count"] = doc.Gani!.FrameCount;
			output["duration_ms"] = McpAniMovieDuration(doc.Gani);
			output["items"] = doc.Gani.MovieItems.Select(item => (object?)McpAniDescribeItem(doc.Gani, item, false)).ToList();
			if (added.Count > 0)
				output["added"] = added;
			if (doomed.Count > 0)
				output["deleted"] = doomed.Count;
			if (pruned > 0)
				output["keys_pruned"] = pruned;
			return output;
		});
		McpAniMovieTool(registry, "gani_set_movie_keys", (doc, args) =>
		{
			var keys = args.Objects("keys");
			var removals = args.Objects("delete");
			if (keys.Count == 0 && removals.Count == 0)
				throw McpToolError.Failf("Give keys to write, or delete.");
			var next = doc.Gani!.Clone();
			var deleted = 0;
			var touched = new List<int>();
			void Touch(int index)
			{
				if (!touched.Contains(index))
					touched.Add(index);
			}
			foreach (var entry in removals)
			{
				var at = McpAniMovieItem(next, entry.Has("item") ? entry.Json["item"] : null);
				foreach (var value in entry.List("frames"))
				{
					if (next.MovieItems[at].Frames.Remove(McpAppInt(value)))
						deleted++;
				}
			}
			for (var i = 0; i < keys.Count; i++)
			{
				var entry = keys[i];
				var frame = entry.Int("frame");
				if (frame >= next.FrameCount)
					throw McpToolError.Failf("keys[{0}].frame is {1}; {2} has frames 0-{3} (gani_set_movie changes the length).", i, frame, McpAniName(doc), next.FrameCount - 1);
				var at = McpAniMovieItem(next, entry.Has("item") ? entry.Json["item"] : null);
				var patchValues = new JsonObject();
				foreach (var (name, value) in entry.Json)
				{
					if (name != "item" && name != "frame" && name != "unset")
						patchValues[name] = value?.DeepClone();
				}
				var patch = new McpArgs(patchValues);
				var item = next.MovieItems[at];
				var unset = entry.Strings("unset");
				if (patchValues.Count > 0 || unset.Count == 0)
					McpAniWriteKey(next, McpAniName(doc), item, frame, patch, string.Format(CultureInfo.InvariantCulture, "keys[{0}]", i));
				if (item.Frames.TryGetValue(frame, out var raw) && unset.Count > 0)
				{
					var map = McpAniMovieMap(raw);
					foreach (var name in unset)
					{
						switch (name.ToLowerInvariant())
						{
							case "dx":
							case "dy":
								map.Remove("dx");
								map.Remove("dy");
								break;
							case "sprite":
								map.Remove("sprite #");
								break;
							default:
								map.Remove(name.ToLowerInvariant());
								break;
						}
					}
					item.Frames[frame] = McpAniMovieRaw(item, frame, map);
					if (item.Frames[frame] == "")
						item.Frames.Remove(frame);
				}
				Touch(at);
			}
			foreach (var entry in removals)
			{
				try
				{
					Touch(McpAniMovieItem(next, entry.Has("item") ? entry.Json["item"] : null));
				}
				catch (McpToolError)
				{
				}
			}
			McpAniReplace(doc, "Set movie keys", next);
			var items = new List<object?>();
			var hidden = new List<string>();
			foreach (var index in touched)
			{
				var item = doc.Gani!.MovieItems[index];
				items.Add(McpAniDescribeItem(doc.Gani, item, false));
				if (item.Kind != "SOUND" && item.Frames.Count > 0 && !item.MovieFrameIds().Exists(frame => McpAniMovieMap(item.Frames[frame]).GetValueOrDefault("visible", "") == "true"))
					hidden.Add(item.Name);
			}
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["written"] = keys.Count;
			output["items"] = items;
			if (deleted > 0)
				output["deleted"] = deleted;
			if (hidden.Count > 0)
				output["warning"] = string.Join(", ", hidden) + " never becomes visible: one of its keys has to set visible: true.";
			return output;
		});
		McpAniMovieTool(registry, "gani_render_movie", (doc, args) =>
		{
			var animation = doc.Gani!;
			var count = args.IntOr("count", 8);
			var picked = args.List("frames").Select(McpAppInt).ToList();
			if (picked.Count > 0)
			{
				var beyond = picked.FindIndex(frame => frame >= animation.FrameCount);
				if (beyond >= 0)
					throw McpToolError.Failf("{0} has frames 0-{1}; got {2}.", McpAniName(doc), animation.FrameCount - 1, picked[beyond]);
			}
			else if (args.Has("from") || args.Has("step"))
			{
				var first = args.Int("from");
				if (first >= animation.FrameCount)
					throw McpToolError.Failf("{0} has frames 0-{1}; got {2}.", McpAniName(doc), animation.FrameCount - 1, first);
				var each = args.IntOr("step", 1);
				for (var i = 0; i < count && first + i * each < animation.FrameCount; i++)
					picked.Add(first + i * each);
			}
			else
			{
				var shown = Math.Min(count, animation.FrameCount);
				for (var i = 0; i < shown; i++)
					picked.Add((int)Math.Round((double)(i * (animation.FrameCount - 1)) / Math.Max(1, shown - 1), MidpointRounding.AwayFromZero));
			}
			if (picked.Count > 48)
				throw McpToolError.Failf("That is {0} frames; at most 48 fit in one picture.", picked.Count);
			if (picked.Count == 0)
				throw McpToolError.Failf("There is no frame to draw.");
			var fill = McpAniBackground(McpAppDefault(args.Str("background"), "#3c8c3c"));
			var (images, anis) = McpAniMovieAssets(animation);
			var view = McpAniMovieView(args) ?? McpAniMovieBounds(animation, picked);
			var columns = Math.Min(picked.Count, 8);
			var rows = (picked.Count + columns - 1) / columns;
			var scale = args.NumOr("scale", Math.Max(0.25, Math.Min(4, Math.Floor(Math.Min(1600 / (double)(columns * view.Dx), 1200 / (double)(rows * view.Dy)) * 4) / 4)));
			const int Header = 16;
			const int Gap = 4;
			var cell = new PointI(Math.Max(1, (int)Math.Round(view.Dx * scale, MidpointRounding.AwayFromZero)), Math.Max(1, (int)Math.Round(view.Dy * scale, MidpointRounding.AwayFromZero)));
			if (columns * cell.X > 8000 || rows * cell.Y > 8000)
				throw McpToolError.Failf("That picture would be {0}x{1} pixels: the items are {2}x{3} pixels apart. Draw fewer frames, lower scale, or give a view around the part to look at.", columns * cell.X, rows * cell.Y, view.Dx, view.Dy);
			var size = new PointI(columns * (cell.X + Gap) + Gap, rows * (cell.Y + Header + Gap) + Gap);
			var sheet = McpAppPaint(size, c =>
			{
				c.Fill(RectI.From(0, 0, size.X, size.Y), McpAppSheetBack);
				for (var i = 0; i < picked.Count; i++)
				{
					var x = Gap + i % columns * (cell.X + Gap);
					var y = Gap + i / columns * (cell.Y + Header + Gap);
					c.Text(RectI.From(x + 2, y + 1, x + cell.X, y + Header), string.Format(CultureInfo.InvariantCulture, "#{0}  {1} ms", picked[i], picked[i] * McpAniTickMs), 11, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Start);
					McpAniMovieCell(c, animation, picked[i], view, scale, RectI.From(x, y + Header, x + cell.X, y + Header + cell.Y), fill);
				}
			});
			var shows = new List<object?>();
			foreach (var frame in picked)
			{
				var list = new List<object?>();
				foreach (var item in animation.MovieItems)
				{
					var state = McpAniItemAt(item, frame);
					if (state is not null && ((state["visible"] is true) || (state.TryGetValue("plays_now", out var plays) && plays is true)))
						list.Add(state);
				}
				var entry = McpAppMap();
				entry["frame"] = frame;
				entry["shows"] = list;
				shows.Add(entry);
			}
			var meta = McpAppMap();
			meta["gani"] = McpAniName(doc);
			meta["frame_count"] = animation.FrameCount;
			meta["duration_ms"] = McpAniMovieDuration(animation);
			meta["scale"] = scale;
			meta["cell"] = string.Format(CultureInfo.InvariantCulture, "{0}x{1}", cell.X, cell.Y);
			var viewInfo = McpAppMap();
			viewInfo["x"] = view.Min.X;
			viewInfo["y"] = view.Min.Y;
			viewInfo["width"] = view.Dx;
			viewInfo["height"] = view.Dy;
			meta["view"] = viewInfo;
			meta["frames"] = shows;
			if (images.Count > 0)
				meta["missing_images"] = images;
			if (anis.Count > 0)
				meta["missing_actor_animations"] = anis;
			return McpResult.Parts(meta, McpAppPicture(sheet));
		});
	}

	/// <summary>Registers a tool that works on a movie the call names.</summary>
	private void McpAniMovieTool(McpRegistry registry, string name, Func<Doc, McpArgs, object?> run) => registry.Tool(name, args =>
	{
		var doc = McpAniDoc(args);
		McpAniRequireMovie(doc);
		return run(doc, args);
	});
}
