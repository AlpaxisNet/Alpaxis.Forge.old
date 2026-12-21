using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Regex Shape2Pattern = new(@"setshape2\s*\(\s*(\d+)\s*,\s*(\d+)\s*,\s*\{([^}]*)\}", RegexOptions.IgnoreCase | RegexOptions.ECMAScript);
	private static readonly Regex Shape1Pattern = new(@"setshape\s*\(\s*1\s*,\s*(\d+)\s*,\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.ECMAScript);
	private readonly Dictionary<string, NpcShape> _npcShapes = [];

	/// <summary>The solid shape an NPC script gives itself: none (0), a rectangle (1) or a grid of tiles (2).</summary>
	/// <param name="Kind">0, 1 or 2.</param>
	/// <param name="Width">Width, in pixels for a rectangle and in tiles for a grid.</param>
	/// <param name="Height">Height.</param>
	/// <param name="Tiles">The cells of a grid.</param>
	public sealed record NpcShape(int Kind, int Width, int Height, List<int> Tiles);

	/// <summary>Reads the shape an NPC script sets.</summary>
	public NpcShape ParseNpcShape(string code)
	{
		if (_npcShapes.TryGetValue(code, out var cached))
			return cached;
		if (_npcShapes.Count >= 65536)
			_npcShapes.Clear();
		var shape = ReadNpcShape(code);
		_npcShapes[code] = shape;
		return shape;
	}

	private static NpcShape ReadNpcShape(string code)
	{
		var grid = Shape2Pattern.Match(code);
		if (grid.Success)
			return new NpcShape(2, AtoiSafe(grid.Groups[1].Value), AtoiSafe(grid.Groups[2].Value), [.. grid.Groups[3].Value.Split(',').Select(part => AtoiSafe(part.Trim()))]);
		var box = Shape1Pattern.Match(code);
		return box.Success ? new NpcShape(1, AtoiSafe(box.Groups[1].Value), AtoiSafe(box.Groups[2].Value), []) : new NpcShape(0, 0, 0, []);
	}

	private static int AtoiSafe(string text)
	{
		var value = 0;
		foreach (var ch in text)
			if (ch is >= '0' and <= '9')
				value = value * 10 + (ch - '0');
		return value;
	}

	/// <summary>The size of an NPC without a picture of its own, from its image.</summary>
	public (double Width, double Height) NpcSize(LevelObject item)
	{
		if (item.Image != "")
		{
			foreach (var name in new[] { item.Image, "images/" + item.Image })
			{
				if (Assets.Image(name) is { } image && image.Width > 0 && image.Height > 0)
					return (image.Width, image.Height);
			}
		}
		return (32, 48);
	}

	/// <summary>The area an object covers in level pixels, relative to its position.</summary>
	public RectI ObjectPixelBounds(LevelObject item)
	{
		var shape = ParseNpcShape(item.Code);
		if (item.Type == LevelObjectKind.Npc && shape.Kind == 2)
			return RectI.From(0, 0, shape.Width * 16, shape.Height * 16);
		if (item.Type == LevelObjectKind.Npc && shape.Kind == 1)
			return RectI.From(0, 0, shape.Width, shape.Height);
		return Art.ObjectBounds(item);
	}

	/// <summary>How objects are ranked when several lie under the pointer: lower wins.</summary>
	public static int ObjectRank(LevelObjectKind kind) => kind switch
	{
		LevelObjectKind.Npc => 0,
		LevelObjectKind.Baddy => 1,
		LevelObjectKind.Chest => 2,
		LevelObjectKind.Sign => 3,
		_ => 4,
	};

	/// <summary>Whether an object covers a tile.</summary>
	public bool ObjectTileMatch(LevelObject item, int tileX, int tileY)
	{
		var shape = ParseNpcShape(item.Code);
		if (item.Type == LevelObjectKind.Npc && shape.Kind == 2)
		{
			var dx = tileX - (int)item.X;
			var dy = tileY - (int)item.Y;
			return dx >= 0 && dy >= 0 && dx < shape.Width && dy < shape.Height && dy * shape.Width + dx < shape.Tiles.Count && shape.Tiles[dy * shape.Width + dx] != 0;
		}
		return RectI.From(tileX * 16, tileY * 16, tileX * 16 + 16, tileY * 16 + 16).Overlaps(ObjectPixelBounds(item).Add(new PointI((int)item.X * 16, (int)item.Y * 16)));
	}

	/// <summary>The object other than an NPC on a tile, or -1.</summary>
	public int ObjectAt(LevelDocument level, int tileX, int tileY)
	{
		var best = -1;
		for (var index = 0; index < level.Level.Objects.Count; index++)
		{
			var item = level.Level.Objects[index];
			if (item.Type != LevelObjectKind.Npc && ObjectTileMatch(item, tileX, tileY) && (best < 0 || ObjectRank(item.Type) < ObjectRank(level.Level.Objects[best].Type)))
				best = index;
		}
		return best;
	}

	/// <summary>Whether a built-in object cannot be stored by the format of a .zelda level.</summary>
	public static bool ZeldaBlocked(LevelDocument? level, string id) => level is not null && (level.Level.SourceFormat == "zelda" || level.Name.EndsWith(".zelda", StringComparison.OrdinalIgnoreCase)) && id is "placeNPC" or "placeCharacter" or "placeChest";

	/// <summary>Reads the image and script of an NPC file; other text is taken whole as the script.</summary>
	public static (string Image, string Code) ParseNpcFile(string text)
	{
		var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
		var start = -1;
		var end = lines.Length;
		var image = "";
		for (var index = 0; index < lines.Length; index++)
		{
			var trimmed = lines[index].Trim();
			if (image == "" && start < 0 && trimmed.StartsWith("IMAGE ", StringComparison.OrdinalIgnoreCase))
				image = trimmed[6..].Trim();
			else if (start < 0 && trimmed == "SERVERCODE")
				start = index;
			else if (start >= 0 && end == lines.Length && trimmed == "SERVERCODEEND")
				end = index;
		}
		if (!text.StartsWith("NPC", StringComparison.Ordinal))
			return (image, text);
		if (start < 0)
			return (image, "");
		return (image, string.Join('\n', lines[(start + 1)..end]).Trim());
	}

	private LevelObject? LibraryObject(string file, int tileX, int tileY)
	{
		var data = Assets.Read(file);
		if (data is null)
			return null;
		var (image, code) = ParseNpcFile(ByteText.Decode(data));
		return new LevelObject { Type = LevelObjectKind.Npc, X = tileX, Y = tileY, Image = image, Code = code };
	}

	/// <summary>Makes the object a built-in placement button or a library file stands for; null for an unknown id.</summary>
	public LevelObject? PendingObject(string id, int x, int y)
	{
		var item = new LevelObject { X = x, Y = y };
		if (id.StartsWith("obj:", StringComparison.Ordinal))
			return LibraryObject(id[4..], x, y);
		switch (id)
		{
			case "clone":
				item = PendingClone?.Clone() ?? item;
				item.X = x;
				item.Y = y;
				break;
			case "placeBaddy":
				item.Type = LevelObjectKind.Baddy;
				break;
			case "placeNPC":
				item.Type = LevelObjectKind.Npc;
				break;
			case "placeChest":
				item.Type = LevelObjectKind.Chest;
				item.ItemName = "greenrupee";
				break;
			case "placeSign":
				item.Type = LevelObjectKind.Sign;
				break;
			case "placeLink":
				item.Type = LevelObjectKind.Link;
				item.Width = 2;
				item.Height = 2;
				item.NextX = "0";
				item.NextY = "0";
				break;
			case "placeCharacter":
				item.Type = LevelObjectKind.Npc;
				item.Code = CharacterScript.Text;
				break;
			default:
				return null;
		}
		return item;
	}

	/// <summary>Places a built-in object or a library file on a tile.</summary>
	public void PlaceBuiltin(LevelDocument level, string id, int x, int y)
	{
		if (ZeldaBlocked(level, id))
			return;
		var item = PendingObject(id, x, y);
		if (item is null)
			return;
		level.Snapshot();
		for (var index = level.Level.Objects.Count - 1; index >= 0; index--)
		{
			var at = level.Placed(level.Level.Objects[index]);
			if (new PointI(x * 16, y * 16).In(Art.ObjectBounds(at).Add(new PointI((int)(at.X * 16), (int)(at.Y * 16)))))
			{
				level.Level.Objects.RemoveAt(index);
				break;
			}
		}
		level.AddObject(item);
		SelectedObject = -1;
		SelectedObjects.Clear();
		if (id.StartsWith("obj:", StringComparison.Ordinal))
		{
			_status = "Placed " + GoPath.Base(id[4..]);
			return;
		}
		if (id == "clone")
		{
			_status = "Placed copy";
			return;
		}
		_status = "Placed " + (id.StartsWith("place", StringComparison.Ordinal) ? id[5..] : id);
		if (item.Type == LevelObjectKind.Link)
		{
			SelectedObject = level.Level.Objects.Count - 1;
			SelectedObjects.Add(SelectedObject);
		}
		if (item.Type != LevelObjectKind.Npc)
			OpenObjectEditor(level, x, y);
		else if (Active >= 0 && Active < Docs.Count)
			OpenNpcEditor(Docs[Active], level.Level.Objects.Count - 1);
	}

	/// <summary>Adds a link or sign at the tile selection and opens it, or arms it for a click without a selection.</summary>
	private void AddAtSelection(LevelDocument level, string id, string label)
	{
		if (!Selection.Active)
		{
			DropOrArm(level, id, new PointI(-1, -1), label);
			return;
		}
		var (x1, y1, x2, y2) = Selection.Normalized();
		var item = PendingObject(id, x1, y1);
		if (item is null)
			return;
		if (item.Type == LevelObjectKind.Link)
			(item.Width, item.Height) = (x2 - x1 + 1, y2 - y1 + 1);
		level.Snapshot();
		level.AddObject(item);
		SelectedObject = level.Level.Objects.Count - 1;
		SelectedObjects.Clear();
		SelectedObjects.Add(SelectedObject);
		_status = "Placed " + label;
		OpenObjectEditorAt(level, SelectedObject);
	}

	/// <summary>Opens the selected object when it is of a kind.</summary>
	private void EditSelected(LevelDocument level, LevelObjectKind kind, string label)
	{
		if (SelectedObject >= 0 && SelectedObject < level.Level.Objects.Count && level.Level.Objects[SelectedObject].Type == kind)
			OpenObjectEditorAt(level, SelectedObject);
		else
			_status = "Click a " + label + " in the level first";
	}

	/// <summary>Arms a placement, or places it at once when it was dropped on the level.</summary>
	public void DropOrArm(LevelDocument level, string id, PointI at, string label)
	{
		PendingBuiltin = id;
		StampArmed = false;
		_status = "Click the level to place " + label;
		if (at.In(CanvasRect))
		{
			var (x, y, inside) = level.SelectedTileCoords(at.X - CanvasRect.Min.X, at.Y - CanvasRect.Min.Y);
			if (inside)
			{
				PlaceBuiltin(level, id, x, y);
				PendingBuiltin = "";
			}
		}
	}

	/// <summary>The indices of the selected objects, ascending.</summary>
	public List<int> SelectedObjectIndices()
	{
		var indices = new SortedSet<int>(SelectedObjects.Where(index => index >= 0));
		if (SelectedObject >= 0)
			indices.Add(SelectedObject);
		return [.. indices];
	}
}
