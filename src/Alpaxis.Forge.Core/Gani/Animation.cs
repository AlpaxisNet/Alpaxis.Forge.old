using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Gani;

/// <summary>A parsed Gani animation: sprites, frames with four directions, defaults, script and optional movie.</summary>
public sealed class Animation
{
	private static readonly Dictionary<string, string> TypeImages = new() { ["SPRITES"] = "sprites.png", ["HEAD"] = "head19.png", ["BODY"] = "body.png", ["SHIELD"] = "shield1.png", ["SWORD"] = "sword1.png", ["HORSE"] = "ride.png", ["PICS"] = "pics1.png" };

	private static readonly HashSet<string> KnownTypes = ["HEAD", "BODY", "SWORD", "SHIELD", "SPRITES", "HORSE", "PICS"];

	/// <summary>Whether the file is a movie.</summary>
	public bool Movie { get; set; }

	/// <summary>The sprites by index.</summary>
	public Dictionary<int, Sprite> Sprites { get; set; } = [];

	/// <summary>The sprite indices in file order.</summary>
	public List<int> Order { get; set; } = [];

	/// <summary>The DEFAULT image names by type.</summary>
	public Dictionary<string, string> Defaults { get; set; } = [];

	/// <summary>The types of <see cref="Defaults"/> in file order.</summary>
	public List<string> DefaultOrder { get; set; } = [];

	/// <summary>Whether the animation loops.</summary>
	public bool Loop { get; set; }

	/// <summary>Whether the animation is continuous.</summary>
	public bool Continuous { get; set; }

	/// <summary>Whether only one direction is stored.</summary>
	public bool SingleDir { get; set; }

	/// <summary>Whether images are smoothed.</summary>
	public bool Antialias { get; set; }

	/// <summary>Whether a projectile is rotated to its heading.</summary>
	public bool RotateProjectile { get; set; }

	/// <summary>Whether a LAYER line is present.</summary>
	public bool HasLayer { get; set; }

	/// <summary>The drawing layer.</summary>
	public int Layer { get; set; }

	/// <summary>The FRAMES count of a movie.</summary>
	public int FrameCount { get; set; }

	/// <summary>The animation that follows this one.</summary>
	public string NextAni { get; set; } = "";

	/// <summary>The frames.</summary>
	public List<Frame> Frames { get; set; } = [];

	/// <summary>The script text.</summary>
	public string Script { get; set; } = "";

	/// <summary>The bytes the animation was read from.</summary>
	public byte[] Raw { get; set; } = [];

	/// <summary>The actors of a movie.</summary>
	public List<string> MovieActors { get; set; } = [];

	/// <summary>The items of a movie.</summary>
	public List<MovieItem> MovieItems { get; set; } = [];

	/// <summary>Makes an empty single-direction animation holding the shadow sprite.</summary>
	public static Animation Create()
	{
		var animation = new Animation { SingleDir = true, Defaults = { ["SPRITES"] = "sprites.png" }, DefaultOrder = ["SPRITES"] };
		animation.Sprites[0] = new Sprite { Index = 0, Type = "SPRITES", Width = 24, Height = 12, Comment = "shadow" };
		animation.Order = [0];
		var frame = new Frame();
		for (var direction = 0; direction < 4; direction++)
			frame.Dirs[direction] = [new Piece { SpriteIndex = 0 }];
		animation.Frames = [frame];
		return animation;
	}

	/// <summary>Reads a Gani file.</summary>
	public static Animation Parse(byte[] data)
	{
		var lines = ByteText.Decode(data).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
		var animation = new Animation { Raw = [.. data] };
		if (lines[0].Trim() == "GANI0002")
			animation.Movie = true;
		for (var index = 0; index < lines.Length; index++)
		{
			var line = lines[index].Trim();
			if (line == "")
				continue;
			var words = Fields(line);
			if (words.Length == 0)
				continue;
			switch (words[0])
			{
				case "SPRITE":
					animation.ReadSprite(words);
					break;
				case "STRETCHXEFFECT":
					animation.Apply(words, 3, sprite => sprite.XScale = GoNumber.ParseFloat(words[2]));
					break;
				case "STRETCHYEFFECT":
					animation.Apply(words, 3, sprite => sprite.YScale = GoNumber.ParseFloat(words[2]));
					break;
				case "ROTATEEFFECT":
					animation.Apply(words, 3, sprite => sprite.Rotation = GoNumber.ParseFloat(words[2]) * 180 / 3.141592653589793);
					break;
				case "COLOREFFECT":
					animation.Apply(words, 6, sprite => sprite.ColorEffect = [GoNumber.ParseFloat(words[2]), GoNumber.ParseFloat(words[3]), GoNumber.ParseFloat(words[4]), GoNumber.ParseFloat(words[5])]);
					break;
				case "ZOOMEFFECT":
					animation.Apply(words, 3, sprite => sprite.Zoom = GoNumber.ParseFloat(words[2]));
					break;
				case "EFFECTMODE":
					animation.Apply(words, 3, sprite => sprite.Mode = GoNumber.Atoi(words[2]));
					break;
				case "ATTACHSPRITE" or "ATTACHSPRITE2":
					if (words.Length >= 5 && animation.Sprites.TryGetValue(GoNumber.Atoi(words[1]), out var parent))
					{
						var attach = new Attach(GoNumber.Atoi(words[2]), new PointI(GoNumber.Atoi(words[3]), GoNumber.Atoi(words[4])));
						if (words[0] == "ATTACHSPRITE2")
						{
							parent.Attached.Insert(parent.AttachBehind, attach);
							parent.AttachBehind++;
						}
						else
						{
							parent.Attached.Add(attach);
						}
					}
					break;
				case "LAYER":
					animation.HasLayer = true;
					if (words.Length >= 2)
						animation.Layer = GoNumber.Atoi(words[1]);
					break;
				case "ANTIALIAS":
					animation.Antialias = true;
					break;
				case "ROTATEPROJECTILE":
					animation.RotateProjectile = true;
					break;
				case "LOOP":
					animation.Loop = true;
					break;
				case "CONTINUOUS":
					animation.Continuous = true;
					break;
				case "FRAMES":
					if (words.Length >= 2)
						animation.FrameCount = Math.Max(1, GoNumber.Atoi(words[1]));
					break;
				case "SETBACKTO":
					if (words.Length >= 2)
						animation.NextAni = words[1];
					break;
				case "SINGLEDIR" or "SINGLEDIRECTION":
					animation.SingleDir = true;
					break;
				case "ANI":
					index = animation.ReadFrames(lines, index + 1);
					break;
				case "SCRIPT":
					var script = new StringBuilder();
					for (index++; index < lines.Length && lines[index].Trim() != "SCRIPTEND"; index++)
						script.Append(lines[index]).Append('\n');
					animation.Script = script.ToString().TrimEnd('\n');
					break;
				case "MOVIE":
					animation.Movie = true;
					index = animation.ReadMovie(lines, index);
					break;
				default:
					if (words[0].StartsWith("DEFAULT", StringComparison.Ordinal) && words.Length >= 2)
					{
						var type = words[0]["DEFAULT".Length..];
						if (!animation.Defaults.ContainsKey(type))
							animation.DefaultOrder.Add(type);
						animation.Defaults[type] = words[1];
					}
					break;
			}
		}
		return animation;
	}

	/// <summary>Makes a copy that shares the sprites and frames but has its own defaults.</summary>
	public Animation WithDefaults(Dictionary<string, string> defaults)
	{
		var copy = (Animation)MemberwiseClone();
		copy.Defaults = defaults;
		return copy;
	}

	/// <summary>Makes a deep copy.</summary>
	public Animation Clone()
	{
		var copy = (Animation)MemberwiseClone();
		copy.Sprites = Sprites.ToDictionary(pair => pair.Key, pair => pair.Value.Clone());
		copy.Order = [.. Order];
		copy.Defaults = new Dictionary<string, string>(Defaults);
		copy.DefaultOrder = [.. DefaultOrder];
		copy.Frames = [.. Frames.Select(frame => frame.Clone())];
		copy.Raw = [.. Raw];
		copy.MovieActors = [.. MovieActors];
		copy.MovieItems = [.. MovieItems.Select(item => item.Clone())];
		return copy;
	}

	/// <summary>Lists the image paths to try for a sprite, in order; an empty list means the sprite has no image. Paths are relative to the asset roots.</summary>
	public List<string> ImagePaths(Sprite? sprite)
	{
		var paths = new List<string>();
		if (sprite is null)
			return paths;
		if (sprite.Type == "CUSTOM")
		{
			paths.Add(sprite.CustomImage);
			paths.Add(GoPath.Join("images", sprite.CustomImage));
			return paths;
		}
		Defaults.TryGetValue(sprite.Type, out var name);
		name ??= "";
		TypeImages.TryGetValue(sprite.Type, out var fallback);
		fallback ??= "";
		var lower = name.ToLowerInvariant();
		if (name == "__movie_empty__" || (lower.StartsWith("no-", StringComparison.Ordinal) && lower.EndsWith(".png", StringComparison.Ordinal)))
			return paths;
		if (name == "" && sprite.Type is "ATTR1" or "ATTR2" or "ATTR3")
			name = "hat0.png";
		foreach (var candidate in new[] { name, fallback })
		{
			if (candidate == "")
				continue;
			paths.Add(candidate);
			paths.Add(GoPath.Join("images", candidate));
			paths.Add(GoPath.Join("ganis", candidate));
		}
		return paths;
	}

	/// <summary>Finds the sprite a piece places: by number, or by custom image, comment or type.</summary>
	public Sprite? ResolvePiece(Piece piece)
	{
		if (piece.SpriteIndex >= 0)
			return Sprites.GetValueOrDefault(piece.SpriteIndex);
		foreach (var index in Order)
			if (Sprites.TryGetValue(index, out var sprite) && sprite.CustomImage == piece.SpriteName)
				return sprite;
		foreach (var index in Order)
			if (Sprites.TryGetValue(index, out var sprite) && (sprite.Comment == piece.SpriteName || sprite.Type == piece.SpriteName))
				return sprite;
		return null;
	}

	/// <summary>The union of all frame sprite rectangles in pixels.</summary>
	public RectI Bounds()
	{
		var rect = default(RectI);
		foreach (var frame in Frames)
		{
			for (var direction = 0; direction < 4; direction++)
			{
				foreach (var piece in frame.Dirs[direction])
				{
					var sprite = ResolvePiece(piece);
					if (sprite is null)
						continue;
					var pieceRect = RectI.From(piece.XOffset, piece.YOffset, piece.XOffset + sprite.Width, piece.YOffset + sprite.Height);
					rect = rect.IsEmpty ? pieceRect : rect.Union(pieceRect);
				}
			}
		}
		return rect.IsEmpty ? RectI.From(-16, -16, 16, 16) : rect;
	}

	/// <summary>The union of the rotated and scaled sprite rectangles of one frame and direction.</summary>
	public RectI FrameBounds(int frame, int direction)
	{
		if (Frames.Count == 0)
			return default;
		if (frame < 0 || frame >= Frames.Count)
			frame = 0;
		if (direction < 0 || direction > 3)
			direction = 2;
		var box = default(RectI);
		foreach (var piece in Frames[frame].Dirs[direction])
		{
			var sprite = ResolvePiece(piece);
			if (sprite is null)
				continue;
			var (zoom, scaleX, scaleY) = sprite.Scale();
			var centerX = piece.XOffset + sprite.Width * zoom / 2;
			var centerY = piece.YOffset + sprite.Height * zoom / 2;
			var halfWidth = sprite.Width * zoom * scaleX / 2;
			var halfHeight = sprite.Height * zoom * scaleY / 2;
			var angle = sprite.Rotation * Math.PI / 180;
			var cos = Math.Cos(angle);
			var sin = Math.Sin(angle);
			double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
			foreach (var (cornerX, cornerY) in new[] { (-halfWidth, -halfHeight), (halfWidth, -halfHeight), (halfWidth, halfHeight), (-halfWidth, halfHeight) })
			{
				var x = centerX + cornerX * cos - cornerY * sin;
				var y = centerY + cornerX * sin + cornerY * cos;
				minX = Math.Min(minX, x);
				minY = Math.Min(minY, y);
				maxX = Math.Max(maxX, x);
				maxY = Math.Max(maxY, y);
			}
			var pieceBox = RectI.From((int)Math.Floor(minX), (int)Math.Floor(minY), (int)Math.Ceiling(maxX), (int)Math.Ceiling(maxY));
			box = box.IsEmpty ? pieceBox : box.Union(pieceBox);
		}
		return box;
	}

	/// <summary>The animation length in milliseconds; at least 50.</summary>
	public int TotalDuration()
	{
		var total = Frames.Sum(frame => frame.Duration);
		return total <= 0 ? 50 : total;
	}

	/// <summary>The frame shown at a time in milliseconds, honouring looping.</summary>
	public int FrameAt(int milliseconds)
	{
		if (Frames.Count == 0)
			return 0;
		var total = TotalDuration();
		if (Loop && total > 0)
			milliseconds %= total;
		var elapsed = 0;
		for (var index = 0; index < Frames.Count; index++)
		{
			elapsed += Frames[index].Duration;
			if (milliseconds < elapsed)
				return index;
		}
		return Frames.Count - 1;
	}

	/// <summary>Serialises the animation.</summary>
	public byte[] Encode()
	{
		var text = new StringBuilder(Movie ? "GANI0002\n" : "GANI0001\n");
		var other = new List<string>();
		foreach (var index in Order)
		{
			if (!Sprites.TryGetValue(index, out var sprite))
				continue;
			var type = sprite.Type == "CUSTOM" ? sprite.CustomImage : sprite.Type;
			text.Append(string.Create(CultureInfo.InvariantCulture, $"SPRITE {sprite.Index,4} {type,-15} {sprite.Left,4} {sprite.Top,4} {sprite.Width,4} {sprite.Height,4} {sprite.Comment}\n"));
			for (var attached = 0; attached < sprite.Attached.Count; attached++)
			{
				var attach = sprite.Attached[attached];
				other.Add(string.Create(CultureInfo.InvariantCulture, $"{(attached < sprite.AttachBehind ? "ATTACHSPRITE2" : "ATTACHSPRITE")} {sprite.Index,4} {attach.Index,4} {attach.Offset.X,4} {attach.Offset.Y,4}"));
			}
			if (sprite.Zoom != 0 && sprite.Zoom != 1)
				other.Add(string.Create(CultureInfo.InvariantCulture, $"ZOOMEFFECT {sprite.Index,4} {GoNumber.FormatPlain(sprite.Zoom)}"));
			if (sprite.XScale != 0 && sprite.XScale != 1)
				other.Add(string.Create(CultureInfo.InvariantCulture, $"STRETCHXEFFECT {sprite.Index,4} {GoNumber.FormatPlain(sprite.XScale)}"));
			if (sprite.YScale != 0 && sprite.YScale != 1)
				other.Add(string.Create(CultureInfo.InvariantCulture, $"STRETCHYEFFECT {sprite.Index,4} {GoNumber.FormatPlain(sprite.YScale)}"));
			if (sprite.Rotation != 0)
				other.Add(string.Create(CultureInfo.InvariantCulture, $"ROTATEEFFECT {sprite.Index,4} {GoNumber.FormatPlain(sprite.Rotation * 3.141592653589793 / 180)}"));
			if (sprite.Mode is not null)
				other.Add(string.Create(CultureInfo.InvariantCulture, $"EFFECTMODE {sprite.Index,4} {sprite.Mode}"));
			if (sprite.ColorEffect is { } color)
				other.Add(string.Create(CultureInfo.InvariantCulture, $"COLOREFFECT {sprite.Index,4} {GoNumber.FormatPlain(color[0])} {GoNumber.FormatPlain(color[1])} {GoNumber.FormatPlain(color[2])} {GoNumber.FormatPlain(color[3])}"));
		}
		if (Movie || (FrameCount != 0 && FrameCount != 100))
		{
			var count = FrameCount;
			if (count == 0)
				count = Frames.Count;
			if (count == 0)
				count = 100;
			text.Append(CultureInfo.InvariantCulture, $"FRAMES {Math.Max(1, count)}\n");
		}
		foreach (var type in DefaultOrder)
			if (Defaults.GetValueOrDefault(type, "") is { Length: > 0 } value)
				text.Append("DEFAULT").Append(type).Append(' ').Append(value).Append('\n');
		if (Loop)
			text.Append("LOOP\n");
		if (Continuous)
			text.Append("CONTINUOUS\n");
		if (NextAni != "")
			text.Append("SETBACKTO ").Append(NextAni).Append('\n');
		if (HasLayer)
			text.Append(CultureInfo.InvariantCulture, $"LAYER {Layer}\n");
		if (Antialias)
			text.Append("ANTIALIAS\n");
		if (RotateProjectile)
			text.Append("ROTATEPROJECTILE\n");
		if (SingleDir && !Movie)
			text.Append("SINGLEDIRECTION\n");
		foreach (var command in other)
			text.Append(command).Append('\n');
		if (Movie)
		{
			text.Append("MOVIE\n");
			for (var index = 0; index < MovieItems.Count; index++)
			{
				var item = MovieItems[index];
				if (index > 0)
					text.Append('\n');
				text.Append("  ACTOR ").Append(item.Kind).Append(' ').Append(item.Name).Append('\n');
				foreach (var frameId in item.MovieFrameIds())
					text.Append(CultureInfo.InvariantCulture, $"    FRAME {frameId} {item.Frames[frameId]}\n");
				text.Append("  ACTOREND\n");
			}
			text.Append("MOVIEEND\n");
			AppendScript(text);
			return ByteText.Encode(text.ToString());
		}
		text.Append("ANI\n");
		var directions = SingleDir ? 1 : 4;
		foreach (var frame in Frames)
		{
			for (var direction = 0; direction < directions; direction++)
			{
				text.Append(' ');
				var pieces = frame.Dirs[direction];
				for (var index = 0; index < pieces.Count; index++)
				{
					if (index > 0)
						text.Append(',');
					var piece = pieces[index];
					var name = piece.SpriteIndex < 0 ? piece.SpriteName : piece.SpriteIndex.ToString(CultureInfo.InvariantCulture);
					text.Append(string.Create(CultureInfo.InvariantCulture, $"{name} {piece.XOffset,3} {piece.YOffset,3}"));
				}
				text.Append('\n');
			}
			var totalWaits = Math.Max(0, (frame.Duration - 50) / 50);
			var emitted = 0;
			foreach (var sound in frame.Sounds)
			{
				var tag = Math.Max(1, sound.Tag);
				while (emitted < tag - 1 && emitted < totalWaits)
				{
					text.Append("WAIT 1\n");
					emitted++;
				}
				text.Append("PLAYSOUND ").Append(sound.FileName).Append(' ').Append(GoNumber.FormatPlain(sound.XOffset / 16)).Append(' ').Append(GoNumber.FormatPlain(sound.YOffset / 16)).Append('\n');
			}
			while (emitted < totalWaits)
			{
				text.Append("WAIT 1\n");
				emitted++;
			}
			text.Append('\n');
		}
		text.Append("ANIEND\n");
		AppendScript(text);
		return ByteText.Encode(text.ToString());
	}

	private static string[] Fields(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

	private static bool IsCustomType(string type) => !KnownTypes.Contains(type) && !type.StartsWith("ATTR", StringComparison.Ordinal) && !type.StartsWith("PARAM", StringComparison.Ordinal);

	private void AppendScript(StringBuilder text)
	{
		if (Script != "")
			text.Append("SCRIPT\n").Append(Script).Append("\nSCRIPTEND\n");
	}

	private void ReadSprite(string[] words)
	{
		if (words.Length < 6)
			return;
		var sprite = new Sprite { Index = GoNumber.Atoi(words[1]), Type = words[2] };
		if (IsCustomType(sprite.Type))
		{
			sprite.CustomImage = sprite.Type;
			sprite.Type = "CUSTOM";
		}
		sprite.Left = GoNumber.Atoi(words[3]);
		sprite.Top = GoNumber.Atoi(words[4]);
		sprite.Width = Math.Max(0, GoNumber.Atoi(words[5]));
		if (words.Length >= 7)
			sprite.Height = Math.Max(0, GoNumber.Atoi(words[6]));
		if (words.Length > 7)
			sprite.Comment = string.Join(' ', words[7..]);
		Sprites[sprite.Index] = sprite;
		Order.Add(sprite.Index);
	}

	private void Apply(string[] words, int needed, Action<Sprite> change)
	{
		if (words.Length >= needed && Sprites.TryGetValue(GoNumber.Atoi(words[1]), out var sprite))
			change(sprite);
	}

	private int ReadMovie(string[] lines, int index)
	{
		MovieItem? current = null;
		for (index++; index < lines.Length; index++)
		{
			var trimmed = lines[index].Trim();
			if (trimmed == "MOVIEEND")
				break;
			if (trimmed == "")
				continue;
			var words = Fields(trimmed);
			if (words.Length == 0)
				continue;
			switch (words[0])
			{
				case "ACTOR":
					if (words.Length >= 2)
					{
						current = new MovieItem { Id = MovieItems.Count, Kind = words[1].ToUpperInvariant(), Name = string.Join(' ', words[2..]) };
						MovieItems.Add(current);
					}
					break;
				case "FRAME":
					if (current is not null && words.Length >= 3)
					{
						var parts = trimmed.Split(' ', 3);
						if (parts.Length == 3)
							current.Frames[GoNumber.Atoi(parts[1])] = parts[2];
					}
					break;
				case "ACTOREND":
					current = null;
					break;
			}
		}
		return index;
	}

	private int ReadFrames(string[] lines, int start)
	{
		var index = start;
		var directions = SingleDir ? 1 : 4;
		var frame = new Frame();
		var direction = 0;
		for (; index < lines.Length; index++)
		{
			var raw = lines[index];
			var line = raw.Trim();
			if (line == "ANIEND")
			{
				if (direction > 0)
					Frames.Add(frame);
				return index;
			}
			if (line == "")
			{
				if (raw != "" && (raw[0] == ' ' || raw[0] == '\t') && direction < directions)
				{
					frame.Dirs[direction] = [];
					direction++;
					if (direction >= directions)
					{
						Frames.Add(frame);
						frame = new Frame();
						direction = 0;
					}
				}
				continue;
			}
			if (line.StartsWith("WAIT", StringComparison.Ordinal))
			{
				var waits = GoNumber.Atoi(line["WAIT".Length..].Trim()) * 50;
				if (Frames.Count > 0)
					Frames[^1].Duration += waits;
				else if (direction > 0)
					frame.Duration += waits;
				continue;
			}
			if (line.StartsWith("PLAYSOUND", StringComparison.Ordinal))
			{
				var words = Fields(line);
				if (words.Length >= 2)
				{
					var sound = new Sound { FileName = words[1], XOffset = 1.5, YOffset = 2 };
					if (words.Length >= 3)
						sound.XOffset = GoNumber.ParseFloat(words[2]);
					if (words.Length >= 4)
						sound.YOffset = GoNumber.ParseFloat(words[3]);
					sound.XOffset *= 16;
					sound.YOffset *= 16;
					if (Frames.Count > 0)
					{
						sound.Tag = Math.Max(1, Frames[^1].Duration / 50);
						Frames[^1].Sounds.Add(sound);
					}
					else
					{
						frame.Sounds.Add(sound);
					}
				}
				continue;
			}
			frame.Dirs[direction] = ParsePieces(line);
			direction++;
			if (direction >= directions)
			{
				Frames.Add(frame);
				frame = new Frame();
				direction = 0;
			}
		}
		if (direction > 0)
			Frames.Add(frame);
		return index;
	}

	private static List<Piece> ParsePieces(string line)
	{
		var pieces = new List<Piece>();
		foreach (var part in line.Split(','))
		{
			var fields = Fields(part);
			if (fields.Length < 3)
				continue;
			var piece = new Piece { XOffset = GoNumber.Atoi(fields[^2]), YOffset = GoNumber.Atoi(fields[^1]) };
			var head = string.Join(' ', fields[..^2]);
			if (GoNumber.TryParseInteger(head, out var number))
			{
				piece.SpriteIndex = number;
			}
			else
			{
				piece.SpriteIndex = -1;
				piece.SpriteName = head;
			}
			pieces.Add(piece);
		}
		return pieces;
	}
}
