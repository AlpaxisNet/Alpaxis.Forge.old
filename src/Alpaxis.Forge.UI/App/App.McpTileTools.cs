using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string McpWalkLegend = ". walkable, # blocking, : throw-through (blocks walking; thrown things pass over), ~ water, w shallow water, s swamp, S lava swamp, L lava, ! hurt, c chair, B/b bed, j jumping, o hole, N blocking NPC";

	private static readonly Dictionary<int, string> McpWalkChars = new() { [0] = ".", [2] = "!", [3] = "c", [4] = "B", [5] = "b", [6] = "s", [7] = "S", [8] = "w", [9] = "o", [10] = "o", [11] = "~", [12] = "L", [20] = ":", [21] = "j", [22] = "#" };

	/// <summary>Reads x, y, width and height, defaulting the size to the rest of the target, and checks they fit.</summary>
	private static (int X, int Y, int W, int H) McpRegion(McpLevelTarget t, McpArgs args)
	{
		int x = args.Int("x"), y = args.Int("y");
		int w = args.IntOr("width", t.W - x), h = args.IntOr("height", t.H - y);
		McpCheckRegion(t, x, y, w, h);
		return (x, y, w, h);
	}

	private static void McpCheckRegion(McpLevelTarget t, int x, int y, int w, int h)
	{
		var size = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}, which is {1}x{2} tiles (x 0-{3}, y 0-{4}).", t.Label, t.W, t.H, t.W - 1, t.H - 1);
		if (x < 0 || y < 0 || x >= t.W || y >= t.H)
			throw McpToolError.Failf("Position x={0} y={1} is outside {2}", x, y, size);
		if (w < 1 || h < 1)
			throw new McpToolError("The region is empty: width and height must be at least 1.");
		if (x + w > t.W || y + h > t.H)
			throw McpToolError.Failf("The region x={0} y={1} {2}x{3} does not fit in {4}", x, y, w, h, size);
	}

	private static int McpTileValue(JsonNode? value, string name)
	{
		if (value is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var n) && n == Math.Truncate(n) && n >= -1 && n <= McpMaxTile)
			return (int)n;
		throw McpToolError.Failf("{0} must be a tile index from 0 to {1}, or -1 for empty; got {2}.", name, McpMaxTile, ValueText(value));
	}

	/// <summary>Reads rows of whole numbers; null when the value is not that.</summary>
	private static List<List<int>>? McpIntRows(JsonNode? value)
	{
		if (value is not JsonArray rows)
			return null;
		var result = new List<List<int>>();
		foreach (var row in rows)
		{
			if (row is not JsonArray cells)
				return null;
			var line = new List<int>();
			foreach (var cell in cells)
			{
				if (cell is not JsonValue v || v.GetValueKind() != JsonValueKind.Number || !v.TryGetValue<double>(out var n) || n != Math.Truncate(n))
					return null;
				line.Add((int)n);
			}
			result.Add(line);
		}
		return result;
	}

	private static List<int>? McpIntList(JsonNode? value)
	{
		if (value is not JsonArray items)
			return null;
		var result = new List<int>();
		foreach (var item in items)
		{
			if (item is not JsonValue v || v.GetValueKind() != JsonValueKind.Number || !v.TryGetValue<double>(out var n) || n != Math.Truncate(n))
				return null;
			result.Add((int)n);
		}
		return result;
	}

	/// <summary>Makes sure a layer can be painted, adding layers when the level format allows more.</summary>
	private static void McpLayer(McpLevelTarget t, int layer)
	{
		var lv = t.Ed.Level;
		if (layer < lv.Layers.Count)
			return;
		if (t.Ed.GMap is not null)
			throw McpToolError.Failf("A gmap has layers 0-{0}; got {1}.", lv.Layers.Count - 1, layer);
		if (lv.SourceFormat is "graal" or "zelda")
			throw McpToolError.Failf("{0} is a .{1} level, which only has layer 0.", t.Name, lv.SourceFormat);
		if (layer >= McpMaxLayers)
			throw McpToolError.Failf("Levels have at most {0} layers (0-{1}); got {2}.", McpMaxLayers, McpMaxLayers - 1, layer);
		lv.EnsureLayer(layer);
	}

	private static void McpHasLayer(McpLevelTarget t, int layer)
	{
		if (layer >= t.Ed.Level.Layers.Count)
			throw McpToolError.Failf("{0} has layers 0-{1}; got {2}.", t.Label, t.Ed.Level.Layers.Count - 1, layer);
	}

	private static List<List<int>> McpRows(McpLevelTarget t, int layer, int x, int y, int w, int h)
	{
		var rows = new List<List<int>>(h);
		for (var row = 0; row < h; row++)
		{
			var line = new List<int>(w);
			for (var column = 0; column < w; column++)
				line.Add(t.Tile(layer, x + column, y + row));
			rows.Add(line);
		}
		return rows;
	}

	private static int McpTilesPerRow(LevelDocument? ed) => ed is null || ed.Tileset is null ? Level.TilesPerRow : ed.TileColumns();

	private static int McpTileId(int tile, int columns)
	{
		var column = tile % columns;
		return column / 16 * 512 + column % 16 + tile / columns * 16;
	}

	private static SortedDictionary<string, object?> McpDescribeTile(int tile, int table, int columns)
	{
		var id = McpTileId(tile, columns);
		LevelDocument.TileTypeNames.TryGetValue(LevelDocument.TileType(id, table), out var name);
		if (string.IsNullOrEmpty(name))
			name = "normal";
		return Map(("tile", tile), ("column", tile % columns), ("row", tile / columns), ("tile_id", id), ("type", name));
	}

	private static int McpCommonTile(McpLevelTarget t, int layer)
	{
		var counts = new Dictionary<int, int>();
		int best = -1, most = 0;
		for (var y = 0; y < t.H; y++)
		{
			for (var x = 0; x < t.W; x++)
			{
				var tile = t.Tile(layer, x, y);
				counts[tile] = counts.GetValueOrDefault(tile) + 1;
				if (counts[tile] > most)
					(best, most) = (tile, counts[tile]);
			}
		}
		return best;
	}

	private void RegisterTileTools(McpRegistry r)
	{
		r.Tool("level_get_tiles", args =>
		{
			var t = McpResolve(args.Str("level"));
			var (x, y, w, h) = McpRegion(t, args);
			var layer = args.Int("layer");
			McpHasLayer(t, layer);
			return Map(("level", t.Label), ("layer", layer), ("x", x), ("y", y), ("width", w), ("height", h), ("tiles", McpRows(t, layer, x, y, w, h)));
		});
		r.Tool("level_set_tiles", args =>
		{
			var t = McpUse(args.Str("level"));
			var rows = args.List("tiles");
			int x = args.Int("x"), y = args.Int("y"), w = 0, h = rows.Count;
			foreach (var row in rows)
				w = Math.Max(w, row is JsonArray cells ? cells.Count : 0);
			McpCheckRegion(t, x, y, w, h);
			var written = new List<(int X, int Y, int Tile)>();
			for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
			{
				if (rows[rowIndex] is not JsonArray line)
					continue;
				for (var column = 0; column < line.Count; column++)
				{
					if (line[column] is null)
						continue;
					var tile = McpTileValue(line[column], "tiles[" + N(rowIndex) + "][" + N(column) + "]");
					written.Add((t.Ox + x + column, t.Oy + y + rowIndex, tile));
				}
			}
			var layer = args.Int("layer");
			McpLayer(t, layer);
			t.Ed.Snapshot();
			foreach (var c in written)
				t.Ed.Level.SetTile(layer, c.X, c.Y, c.Tile);
			McpCommit(t, false);
			return Map(("level", t.Label), ("layer", layer), ("x", x), ("y", y), ("width", w), ("height", h), ("tiles_written", written.Count));
		});
		r.Tool("level_fill_rect", args =>
		{
			var t = McpUse(args.Str("level"));
			var (x, y, w, h) = McpRegion(t, args);
			var given = new[] { "tile", "pattern", "tile_object" }.Count(args.Has);
			if (given != 1)
				throw new McpToolError("Give exactly one of tile, pattern or tile_object.");
			List<List<int>> pattern;
			if (args.Has("tile_object"))
				pattern = McpTileObject(args.Str("tile_object"), "").Object.Tiles;
			else if (args.Has("tile"))
				pattern = [[args.Int("tile")]];
			else
				pattern = McpIntRows(args.Json["pattern"]) ?? throw new McpToolError("pattern must be rows of tile indices.");
			if (pattern.Count == 0 || pattern.Any(row => row.Count == 0))
				throw new McpToolError("The pattern is empty: every row needs at least one tile.");
			for (var rowIndex = 0; rowIndex < pattern.Count; rowIndex++)
			{
				for (var column = 0; column < pattern[rowIndex].Count; column++)
					McpTileValue(JsonValue.Create((double)pattern[rowIndex][column]), "pattern[" + N(rowIndex) + "][" + N(column) + "]");
			}
			var layer = args.Int("layer");
			McpLayer(t, layer);
			t.Ed.Snapshot();
			for (var row = 0; row < h; row++)
			{
				var source = pattern[row % pattern.Count];
				for (var column = 0; column < w; column++)
				{
					var value = source[column % source.Count];
					if (value >= 0 || !args.Has("tile_object"))
						t.Ed.Level.SetTile(layer, t.Ox + x + column, t.Oy + y + row, value);
				}
			}
			McpCommit(t, false);
			return Map(("level", t.Label), ("layer", layer), ("x", x), ("y", y), ("width", w), ("height", h));
		});
		r.Tool("level_copy_region", args =>
		{
			var source = McpResolve(args.Str("from_level"));
			var to = args.Str("to_level");
			if (!args.Has("to_level"))
				to = args.Str("from_level");
			var t = McpUse(to);
			int x = args.Int("x"), y = args.Int("y"), w = args.Int("width"), h = args.Int("height"), tx = args.Int("to_x"), ty = args.Int("to_y");
			McpCheckRegion(source, x, y, w, h);
			McpCheckRegion(t, tx, ty, w, h);
			List<int> layers;
			if (args.Has("layers"))
				layers = McpIntList(args.Json["layers"]) ?? throw new McpToolError("layers must be a list of layer numbers.");
			else
				layers = [.. Enumerable.Range(0, source.Ed.Level.Layers.Count)];
			var copied = new Dictionary<int, List<List<int>>>();
			foreach (var layer in layers)
			{
				if (layer >= source.Ed.Level.Layers.Count)
					throw McpToolError.Failf("{0} has no layer {1}.", source.Label, layer);
				copied[layer] = McpRows(source, layer, x, y, w, h);
			}
			var objects = new List<LevelObject>();
			if (args.Bool("include_objects"))
			{
				foreach (var o in source.Ed.Level.Objects)
				{
					if (o.X >= source.Ox + x && o.X < source.Ox + x + w && o.Y >= source.Oy + y && o.Y < source.Oy + y + h)
					{
						var copy = o.Clone();
						copy.X = o.X - (source.Ox + x) + (t.Ox + tx);
						copy.Y = o.Y - (source.Oy + y) + (t.Oy + ty);
						copy.Id = "";
						objects.Add(copy);
					}
				}
			}
			foreach (var layer in layers)
				McpLayer(t, layer);
			t.Ed.Snapshot();
			foreach (var layer in layers)
			{
				for (var row = 0; row < copied[layer].Count; row++)
				{
					for (var column = 0; column < copied[layer][row].Count; column++)
					{
						var tile = copied[layer][row][column];
						if (tile >= 0 || (!args.Bool("skip_empty") && layer != 0))
							t.Ed.Level.SetTile(layer, t.Ox + tx + column, t.Oy + ty + row, tile);
					}
				}
			}
			foreach (var o in objects)
				t.Ed.Level.AddObject(o);
			McpCommit(t, objects.Count > 0);
			return Map(("from", source.Label), ("to", t.Label), ("width", w), ("height", h), ("layers", layers), ("objects_copied", objects.Count));
		});
		r.Tool("level_get_tile_info", args =>
		{
			var position = args.Has("x") || args.Has("y");
			if (args.Has("tiles"))
			{
				if (position)
					throw new McpToolError("Give either tiles, or x and y, not both.");
				var tiles = McpIntList(args.Json["tiles"]) ?? throw new McpToolError("tiles must be a list of tile indices.");
				int table = 0, columns = Level.TilesPerRow;
				if (McpLevels().Count > 0)
				{
					var found = McpResolve(args.Str("level"));
					(table, columns) = (found.Ed.Level.TilesetType, McpTilesPerRow(found.Ed));
				}
				return Map(("tiles", tiles.Select(tile => (object?)McpDescribeTile(tile, table, columns)).ToList()));
			}
			if (!args.Has("x") || !args.Has("y"))
				throw new McpToolError("Give tiles, or x and y.");
			var t = McpResolve(args.Str("level"));
			int x = args.Int("x"), y = args.Int("y");
			McpCheckRegion(t, x, y, 1, 1);
			var layers = new List<object?>();
			for (var layer = 0; layer < t.Ed.Level.Layers.Count; layer++)
			{
				var info = Map(("tile", -1));
				if (t.Tile(layer, x, y) is var tile && tile >= 0)
					info = McpDescribeTile(tile, t.Ed.Level.TilesetType, McpTilesPerRow(t.Ed));
				info["layer"] = layer;
				layers.Add(info);
			}
			McpObjectIds(t.Ed.Level);
			var objects = new List<object?>();
			foreach (var o in t.Ed.Level.Objects)
			{
				if ((int)Math.Floor(o.X) == t.Ox + x && (int)Math.Floor(o.Y) == t.Oy + y)
					objects.Add(McpDescribeObject(t, o, false));
			}
			return Map(("level", t.Label), ("x", x), ("y", y), ("layers", layers), ("objects", objects));
		});
		r.Tool("level_get_walkability", args =>
		{
			var t = McpUse(args.Str("level"));
			var (x, y, w, h) = McpRegion(t, args);
			if (w * h > 128 * 128)
				throw McpToolError.Failf("That is {0}x{1} tiles; ask for at most 128x128 at a time.", w, h);
			var blockers = new HashSet<(int, int)>();
			foreach (var o in t.Ed.Level.Objects)
			{
				if (o.Type != LevelObjectKind.Npc || !t.Holds(o) || (o.Image == "" && !o.Code.Contains("setshape", StringComparison.OrdinalIgnoreCase)))
					continue;
				var size = Art.NpcImageSize(o);
				var across = Math.Max(1, (int)Math.Round(size.Y / 16.0, MidpointRounding.AwayFromZero));
				var wide = Math.Max(1, (int)Math.Round(size.X / 16.0, MidpointRounding.AwayFromZero));
				for (var dy = 0; dy < across; dy++)
				{
					for (var dx = 0; dx < wide; dx++)
						blockers.Add(((int)Math.Floor(o.X) + dx, (int)Math.Floor(o.Y) + dy));
				}
			}
			var rows = new List<string>(h);
			for (var row = 0; row < h; row++)
			{
				var line = new StringBuilder();
				for (var column = 0; column < w; column++)
				{
					int tx = t.Ox + x + column, ty = t.Oy + y + row;
					var kind = t.Ed.TileTypeAt(tx * 16 + 8, ty * 16 + 8);
					if (blockers.Contains((tx, ty)) && kind != 22 && kind != 20)
						line.Append('N');
					else if (McpWalkChars.TryGetValue(kind, out var ch))
						line.Append(ch);
					else
						line.Append('?');
				}
				rows.Add(line.ToString());
			}
			return Map(("level", t.Label), ("x", x), ("y", y), ("width", w), ("height", h), ("legend", McpWalkLegend), ("note", "Row 0 of `rows` is tile row y; character 0 of each row is tile column x. A player takes up 2x2 tiles, so it needs a 2x2 walkable block to stand in and passages 2 tiles wide."), ("rows", rows));
		});
		r.Tool("level_set_layers", args =>
		{
			var t = McpUse(args.Str("level"));
			var ed = t.Ed;
			var lv = ed.Level;
			string action = args.Str("action"), warning = "";
			int layer = args.IntOr("layer", -1), to = args.IntOr("to", -1);
			if (action == "add")
			{
				McpLayer(t, lv.Layers.Count);
				McpCommit(t, false);
			}
			else
			{
				if (layer < 0 || layer >= lv.Layers.Count)
					throw McpToolError.Failf("Give a layer from 0 to {0}.", lv.Layers.Count - 1);
				switch (action)
				{
					case "move":
						if (lv.SourceFormat is "graal" or "zelda")
							throw McpToolError.Failf("{0} is a .{1} level, which has a single layer.", t.Label, lv.SourceFormat);
						if (to < 0 || to >= lv.Layers.Count || to == layer)
							throw McpToolError.Failf("Give to: a position from 0 to {0} other than {1}.", lv.Layers.Count - 1, layer);
						if ((layer == 0 || to == 0) && ed.GMap is { HasTerrain: true })
							throw new McpToolError("In a gmap with heightmap terrain the ground layer is drawn by the terrain and cannot be moved.");
						ed.ClearHistory();
						var moved = lv.Layers[layer];
						var visible = ed.Visible.ToList();
						var shown = visible[layer];
						lv.Layers.RemoveAt(layer);
						lv.Layers.Insert(to, moved);
						visible.RemoveAt(layer);
						visible.Insert(to, shown);
						visible.CopyTo(ed.Visible, 0);
						if (layer == 0 || to == 0)
							warning = "The ground layer changed. Empty tiles on layer 0 are drawn and saved as tile 0, so holes in the layer that is now the ground become solid.";
						McpCommit(t, false);
						break;
					case "remove":
						if (ed.GMap is not null)
							throw new McpToolError("A gmap always has three layers.");
						if (layer == 0)
							throw new McpToolError("Layer 0 is the ground and cannot be removed. To clear it, fill it with level_fill_rect.");
						ed.ClearHistory();
						lv.Layers.RemoveAt(layer);
						var remaining = ed.Visible.ToList();
						remaining.RemoveAt(layer);
						remaining.Add(true);
						remaining.CopyTo(ed.Visible, 0);
						ed.Layer = Math.Min(ed.Layer, lv.Layers.Count - 1);
						McpCommit(t, false);
						break;
					default:
						if (layer < ed.Visible.Length)
							ed.Visible[layer] = action == "show";
						ed.Touch();
						break;
				}
			}
			var layers = new List<object?>();
			for (var i = 0; i < lv.Layers.Count; i++)
				layers.Add(Map(("layer", i), ("visible", i >= ed.Visible.Length || ed.Visible[i])));
			var result = Map(("level", t.Label), ("layers", layers));
			if (warning != "")
				result["warning"] = warning;
			return result;
		});
	}
}
