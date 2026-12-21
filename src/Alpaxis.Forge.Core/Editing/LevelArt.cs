using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Editing;

/// <summary>What objects of a level look like: baddy sprites, NPC images and characters, read from their scripts; keeps what it parsed.</summary>
/// <param name="assets">Where the pictures and animations come from.</param>
public sealed partial class LevelArt(AssetCatalog assets)
{
	/// <summary>How many kinds of baddy there are; the opponent character follows them.</summary>
	public const int BaddyTypes = 10;

	/// <summary>The index of the character sprite in the opponent sheet.</summary>
	public const int OpponentCharacter = BaddyTypes;

	private const int MemoLimit = 65536;
	private const RegexOptions Flags = RegexOptions.ECMAScript | RegexOptions.IgnoreCase;

	private static readonly Dictionary<string, Rgba> CharacterColors = new()
	{
		["white"] = new(255, 255, 255), ["yellow"] = new(255, 255, 0), ["orange"] = new(255, 173, 107), ["pink"] = new(255, 192, 203), ["red"] = new(255, 0, 0),
		["darkred"] = new(139, 0, 0), ["lightgreen"] = new(144, 238, 144), ["green"] = new(0, 128, 0), ["darkgreen"] = new(0, 100, 0), ["lightblue"] = new(173, 216, 230),
		["blue"] = new(0, 0, 255), ["darkblue"] = new(0, 0, 139), ["brown"] = new(139, 69, 19), ["cynober"] = new(255, 215, 0), ["purple"] = new(128, 0, 128),
		["darkpurple"] = new(64, 0, 64), ["lightgray"] = new(211, 211, 211), ["gray"] = new(128, 128, 128), ["black"] = new(0, 0, 0),
	};

	private readonly Dictionary<string, bool> _characterCodes = [];
	private readonly Dictionary<string, CharacterLook> _characters = [];
	private readonly Dictionary<string, string[]?> _imageParts = [];
	private readonly Dictionary<string, DepthScript> _depthScripts = [];
	private readonly Dictionary<string, Animation?> _characterAnis = [];
	private readonly Dictionary<PixelImage, RectI> _opaque = [];
	private readonly Dictionary<string, List<CreatedMoves.Move>> _createdMoves = [];
	private PixelImage? _opponentSheet;
	private List<RectI> _opponentRects = [];

	[GeneratedRegex(@"showcharacter\s*(\(\s*\)|;)", Flags)]
	private static partial Regex ShowCharacterPattern();

	[GeneratedRegex(@"\bdraw(under|over)player\b", Flags)]
	private static partial Regex DrawLayerPattern();

	[GeneratedRegex(@"//[^\n]*|/\*[\s\S]*?\*/")]
	private static partial Regex ScriptCommentPattern();

	[GeneratedRegex(@"(?:setcharani\s*(?:\(\s*[""']([^""']+)[""']|([a-z0-9_\-.]+))|this\.ani\s*=\s*[""']([^""']+)[""'])", Flags)]
	private static partial Regex CharAniPattern();

	[GeneratedRegex(@"this\.(head|headimg|body|bodyimg|shield|shieldimg|swordimg|nick|nickname|chat)\s*=\s*[""']([^""']*)[""']", Flags)]
	private static partial Regex CharStringPattern();

	[GeneratedRegex(@"setcharprop\s+(#\w+)\s*,\s*([^;]+);", Flags)]
	private static partial Regex CharPropPattern();

	[GeneratedRegex(@"this\.dir\s*=\s*(\d+)", Flags)]
	private static partial Regex CharDirPattern();

	[GeneratedRegex(@"this\.colors\[(\d)\]\s*=\s*[""']([^""']+)[""']", Flags)]
	private static partial Regex CharColorPattern();

	[GeneratedRegex(@"\bset(?:img|gif)part\b\s*\(?\s*[""']?([^"",;()\r\n]+?)[""']?\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)", Flags)]
	private static partial Regex ImagePartPattern();

	/// <summary>The scripts' own pictures and animations.</summary>
	public AssetCatalog Assets { get; } = assets;

	/// <summary>Removes the comments of a script.</summary>
	public static string StripComments(string code) => ScriptCommentPattern().Replace(code, "");

	/// <summary>Finds a sprite of the opponent sheet: the picture and the area it occupies.</summary>
	public bool TryOpponent(int index, out PixelImage? sheet, out RectI area)
	{
		sheet = null;
		area = default;
		var picture = Assets.Image("images/opps-array.png");
		if (picture is null)
			return false;
		if (!ReferenceEquals(picture, _opponentSheet))
		{
			_opponentSheet = picture;
			_opponentRects = BitmapArray(picture);
		}
		if (index < 0 || index >= _opponentRects.Count)
			return false;
		sheet = picture;
		area = _opponentRects[index];
		return true;
	}

	/// <summary>Finds the sprite of a baddy kind, clamping the kind to the known range.</summary>
	public bool TryBaddy(int kind, out PixelImage? sheet, out RectI area)
	{
		kind = Math.Min(Math.Max(kind, 0), BaddyTypes - 1);
		if (Assets.Image("opps.png") is { } opps)
		{
			var (x, y, w, h) = BaddyCrops[kind];
			sheet = opps;
			area = RectI.From(x, y, x + w, y + h);
			return true;
		}
		return TryOpponent(kind, out sheet, out area);
	}

	private static readonly (int X, int Y, int W, int H)[] BaddyCrops = [(0, 0, 44, 66), (44, 0, 44, 66), (88, 0, 44, 64), (132, 0, 44, 50), (0, 66, 52, 66), (52, 66, 24, 26), (52, 92, 32, 34), (84, 64, 44, 66), (132, 50, 44, 65), (132, 115, 44, 56)];

	/// <summary>Tells whether an NPC script draws itself as a character.</summary>
	public bool IsCharacter(string code) => Memo(_characterCodes, code, text => ShowCharacterPattern().IsMatch(text));

	/// <summary>Reads how a character script looks.</summary>
	public CharacterLook ParseCharacter(string code) => Memo(_characters, code, ReadCharacter);

	/// <summary>The picture an NPC shows, its path and the part of the picture shown; a null picture when it has none.</summary>
	public (PixelImage? Image, string Path, RectI Source) NpcImage(LevelObject item)
	{
		var name = item.Image;
		var part = Memo(_imageParts, item.Code, ReadImagePart);
		if (part is not null)
			name = part[1];
		if (name is "" or "-")
			return (null, "", default);
		foreach (var path in new[] { name, "images/" + name })
		{
			var picture = Assets.Image(path);
			if (picture is null)
				continue;
			var source = picture.Bounds;
			if (part is not null)
			{
				var values = new int[4];
				for (var index = 0; index < 4; index++)
					values[index] = GoNumber.Atoi(part[index + 2]);
				source = RectI.From(values[0], values[1], values[0] + values[2], values[1] + values[3]).Add(source.Min);
			}
			return (picture, path, source);
		}
		return (null, "", default);
	}

	/// <summary>The size of the picture an NPC shows, or 32 by 32 without one.</summary>
	public PointI NpcImageSize(LevelObject item)
	{
		var (picture, _, source) = NpcImage(item);
		return picture is null ? new PointI(32, 32) : new PointI(source.Dx, source.Dy);
	}

	/// <summary>The key play mode draws NPCs and baddies by: the draw layer first, then the bottom edge in level pixels.</summary>
	public double ObjectDepth(LevelObject item)
	{
		var height = 0;
		var layer = 0;
		if (item.Type == LevelObjectKind.Baddy)
		{
			height = 48;
		}
		else
		{
			var script = Memo(_depthScripts, item.Code, ReadDepthScript);
			var (picture, _, source) = NpcImage(item);
			if (picture is not null)
				height = source.Dy;
			else if (script.Character)
				height = 48;
			layer = script.Layer;
		}
		return layer * 100000.0 * 16 + item.Y * 16 + height;
	}

	/// <summary>An object's visible area in level pixels relative to its position.</summary>
	public RectI ObjectBounds(LevelObject item)
	{
		switch (item.Type)
		{
			case LevelObjectKind.Link:
				return RectI.From(0, 0, Tiles(item.Width, 2), Tiles(item.Height, 2));
			case LevelObjectKind.Sign:
				return RectI.From(0, 0, 32, 16);
			case LevelObjectKind.Baddy:
				if (TryBaddy(item.BaddyType, out _, out var sprite))
					return sprite.Sub(sprite.Min);
				break;
			case LevelObjectKind.Npc:
				var (picture, _, source) = NpcImage(item);
				if (picture is not null)
				{
					var tight = OpaqueBounds(picture).Intersect(source);
					return tight.IsEmpty ? source.Sub(source.Min) : tight.Sub(source.Min);
				}
				return IsCharacter(item.Code) ? ParseCharacter(item.Code).Bounds() : RectI.From(0, 0, 48, 48);
		}
		return RectI.From(0, 0, 32, 32);
	}

	/// <summary>Returns the object where its created script moves it, leaving the saved position unchanged.</summary>
	/// <param name="item">The object.</param>
	/// <param name="memberSize">The size of a member level when the level is a map, or 0.</param>
	public LevelObject Placed(LevelObject item, int memberSize)
	{
		if (item.Type != LevelObjectKind.Npc)
			return item;
		var moves = Memo(_createdMoves, item.Code, code => CreatedMoves.Read(StripComments(code)));
		if (moves.Count == 0)
			return item;
		var left = 0.0;
		var top = 0.0;
		if (memberSize > 0)
		{
			left = Math.Floor(item.X / memberSize) * memberSize;
			top = Math.Floor(item.Y / memberSize) * memberSize;
		}
		var (x, y) = CreatedMoves.Apply(moves, item.X - left, item.Y - top);
		var placed = item.Clone();
		placed.X = x + left;
		placed.Y = y + top;
		return placed;
	}

	/// <summary>Cuts a sheet whose sprites are separated by the colour of its first pixel into rectangles.</summary>
	public static List<RectI> BitmapArray(PixelImage source)
	{
		var rects = new List<RectI>();
		var bounds = source.Bounds;
		if (bounds.IsEmpty)
			return rects;
		var key = source.At16(bounds.Min.X, bounds.Min.Y);
		bool IsKey(int x, int y) => source.At16(x, y) == key;
		for (var y = bounds.Min.Y; y < bounds.Max.Y;)
		{
			if (IsKey(bounds.Min.X, y))
			{
				y++;
				continue;
			}
			for (var x = bounds.Min.X; x < bounds.Max.X;)
			{
				if (IsKey(x, y))
				{
					x++;
					continue;
				}
				var right = x;
				var bottom = y;
				while (right < bounds.Max.X && !IsKey(right, y))
					right++;
				while (bottom < bounds.Max.Y && !IsKey(x, bottom))
					bottom++;
				rects.Add(RectI.From(x, y, right, bottom));
				x = right;
			}
			while (y < bounds.Max.Y && !IsKey(bounds.Min.X, y))
				y++;
		}
		return rects;
	}

	private static string[]? ReadImagePart(string code)
	{
		var match = ImagePartPattern().Match(StripComments(code));
		if (!match.Success)
			return null;
		var groups = new string[6];
		for (var index = 0; index < 6; index++)
			groups[index] = match.Groups[index].Value;
		return groups;
	}

	private static int Tiles(int value, int fallback) => value < 1 ? fallback * 16 : value * 16;

	private static DepthScript ReadDepthScript(string code)
	{
		code = StripComments(code);
		var script = new DepthScript { Character = ShowCharacterPattern().IsMatch(code) };
		var match = DrawLayerPattern().Match(code);
		if (match.Success)
			script.Layer = match.Groups[1].Value.ToLowerInvariant() == "under" ? -1 : 1;
		return script;
	}

	private static V Memo<V>(Dictionary<string, V> cache, string code, Func<string, V> parse)
	{
		if (cache.TryGetValue(code, out var value))
			return value;
		if (cache.Count >= MemoLimit)
			cache.Clear();
		value = parse(code);
		cache[code] = value;
		return value;
	}

	private RectI OpaqueBounds(PixelImage picture)
	{
		if (_opaque.TryGetValue(picture, out var cached))
			return cached;
		var bounds = picture.Bounds;
		var result = default(RectI);
		for (var y = bounds.Min.Y; y < bounds.Max.Y; y++)
			for (var x = bounds.Min.X; x < bounds.Max.X; x++)
				if (picture.At16(x, y).A > 0)
					result = result.Union(RectI.From(x, y, x + 1, y + 1));
		if (_opaque.Count > 512)
			_opaque.Clear();
		_opaque[picture] = result;
		return result;
	}

	private Animation? CharacterAnimation(string name)
	{
		if (!name.EndsWith(".gani", StringComparison.OrdinalIgnoreCase))
			name += ".gani";
		if (_characterAnis.TryGetValue(name, out var cached))
			return cached;
		Animation? animation = null;
		if (Assets.Read("ganis/" + name) is { } data)
			animation = Animation.Parse(data);
		if (animation is null && name != "idle.gani")
			animation = CharacterAnimation("idle");
		_characterAnis[name] = animation;
		return animation;
	}

	private CharacterLook ReadCharacter(string code)
	{
		var look = new CharacterLook();
		code = StripComments(code);
		var name = "idle";
		var defaults = new Dictionary<string, string>();
		var match = CharAniPattern().Match(code);
		if (match.Success)
		{
			var candidate = (match.Groups[1].Value + match.Groups[2].Value + match.Groups[3].Value).Trim();
			if (candidate != "" && candidate != "null")
				name = candidate;
		}
		var slots = new Dictionary<string, string> { ["head"] = "HEAD", ["headimg"] = "HEAD", ["body"] = "BODY", ["bodyimg"] = "BODY", ["shield"] = "SHIELD", ["shieldimg"] = "SHIELD", ["swordimg"] = "SWORD", ["#1"] = "SWORD", ["#2"] = "SHIELD", ["#3"] = "HEAD", ["#8"] = "BODY" };
		foreach (Match assign in CharStringPattern().Matches(code))
		{
			var key = assign.Groups[1].Value.ToLowerInvariant();
			if (key is "nick" or "nickname")
				look.Nick = assign.Groups[2].Value;
			else if (key == "chat")
				look.Chat = assign.Groups[2].Value;
			else
				defaults[slots[key]] = assign.Groups[2].Value;
		}
		foreach (Match prop in CharPropPattern().Matches(code))
		{
			var value = prop.Groups[2].Value.Trim().Trim('"', '\'');
			var key = prop.Groups[1].Value.ToLowerInvariant();
			if (key == "#m")
				name = value;
			else if (slots.TryGetValue(key, out var slot) && slot != "")
				defaults[slot] = value;
		}
		look.Dir = 2;
		var direction = CharDirPattern().Match(code);
		if (direction.Success)
			look.Dir = Math.Min(Math.Max(GoNumber.Atoi(direction.Groups[1].Value), 0), 3);
		foreach (Match tint in CharColorPattern().Matches(code))
		{
			var slot = GoNumber.Atoi(tint.Groups[1].Value);
			if (CharacterColors.TryGetValue(tint.Groups[2].Value.ToLowerInvariant(), out var color) && slot < 5)
			{
				look.Colors ??= new Rgba[5];
				look.Colors[slot] = color;
			}
		}
		var animation = CharacterAnimation(name);
		if (animation is null)
			return look;
		if (animation.SingleDir)
			look.Dir = 0;
		var local = animation.WithDefaults(new Dictionary<string, string>(animation.Defaults));
		if (local.Defaults.GetValueOrDefault("HEAD", "") == "")
			local.Defaults["HEAD"] = "head0.png";
		look.Skip = new Dictionary<string, bool> { ["ATTR1"] = true, ["ATTR2"] = animation.Defaults.GetValueOrDefault("ATTR2", "") == "", ["ATTR3"] = animation.Defaults.GetValueOrDefault("ATTR3", "") == "" };
		foreach (var (slot, value) in defaults)
		{
			local.Defaults[slot] = value;
			var lower = value.ToLowerInvariant();
			look.Skip[slot] = lower is "no-shield.png" or "no-head.png" or "no-body.png";
		}
		look.Ani = local;
		return look;
	}

	private sealed class DepthScript
	{
		public int Layer { get; set; }

		public bool Character { get; set; }
	}
}
