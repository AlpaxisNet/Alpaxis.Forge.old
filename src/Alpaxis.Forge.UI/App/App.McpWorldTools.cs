using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

/// <summary>A kind of ground a world can be made of.</summary>
/// <param name="Name">The name.</param>
/// <param name="Char">The character that stands for it in a map.</param>
/// <param name="Color">The colour that stands for it in a map picture.</param>
/// <param name="Note">What it makes.</param>
public sealed record McpTerrain(string Name, char Char, LgRgb Color, string Note);

/// <summary>The arguments the gmap and world tools share.</summary>
public sealed class McpNewGmap
{
	/// <summary>The name of the gmap without extension.</summary>
	public string Stem { get; set; } = "";

	/// <summary>The folder it is saved to, or empty.</summary>
	public string Folder { get; set; } = "";

	/// <summary>The member file names by row and column.</summary>
	public List<List<string>> Names { get; set; } = [];

	/// <summary>The number of columns of levels.</summary>
	public int Columns { get; set; }

	/// <summary>The number of rows of levels.</summary>
	public int Rows { get; set; }

	/// <summary>Whether the levels link to their neighbours.</summary>
	public bool Edges { get; set; }

	/// <summary>Whether existing files are replaced.</summary>
	public bool Overwrite { get; set; }
}

public sealed partial class ForgeEditor
{
	private const int McpMaxGmapLevels = 100;

	private static readonly Regex McpStemInvalid = new("[^A-Za-z0-9_-]", RegexOptions.CultureInvariant);

	private static readonly McpTerrain[] McpTerrains =
	[
		new("grass", '.', new LgRgb(24, 140, 24), "open ground"),
		new("trees", 'T', new LgRgb(181, 239, 189), "forest"),
		new("water", '~', new LgRgb(0, 0, 255), "sea, lakes and rivers"),
		new("mountains", 'M', new LgRgb(128, 0, 0), "raised cliffs"),
		new("flowers", 'f', new LgRgb(255, 0, 0), "flower patches"),
		new("sand", 's', new LgRgb(150, 110, 0), "sand"),
		new("sand_stones", 'o', new LgRgb(113, 82, 0), "sand with small stones"),
		new("big_sand_stone", 'O', new LgRgb(83, 61, 0), "sand with a big stone"),
		new("swamp", '%', new LgRgb(0, 106, 0), "swamp"),
		new("bushes", 'b', new LgRgb(0, 66, 0), "bushes"),
		new("puddle", 'p', new LgRgb(0, 255, 255), "puddles"),
		new("puddle_stone", 'P', new LgRgb(0, 179, 179), "puddle with a stone"),
	];

	private static int McpTerrainIndex(string name) => Array.FindIndex(McpTerrains, t => t.Name == name);

	private static string McpTerrainNames() => string.Join(", ", McpTerrains.Select(t => t.Name));

	private static List<List<string>> McpMemberNames(string prefix, int columns, int rows, string naming, int centreX, int centreY)
	{
		var stem = prefix;
		if (!stem.EndsWith('_') && !stem.EndsWith('-'))
			stem += "_";
		static string Letter(int v) => ((char)('a' + v % 26)).ToString();
		static int Digits(int count) => count > 99 ? 3 : count > 9 ? 2 : 1;
		string Part(int x, int y)
		{
			if (naming == "generator_lettered")
				return Letter(x / 26) + Letter(x) + "-" + Letter(y / 26) + Letter(y);
			static int Out(int v, int centre) => v >= centre ? v - centre : centre - v - 1;
			return Out(x + 1, centreX).ToString("D2", CultureInfo.InvariantCulture) + "-" + Out(y + 1, centreY).ToString("D2", CultureInfo.InvariantCulture);
		}
		var names = new List<List<string>>();
		var seen = new Dictionary<string, (int, int)>();
		for (var row = 0; row < rows; row++)
		{
			names.Add([]);
			for (var column = 0; column < columns; column++)
			{
				string name;
				switch (naming)
				{
					case "generator_numbered" or "generator_lettered":
						name = prefix + "_" + Part(column, row) + ".nw";
						break;
					case "numbered":
						name = stem + column.ToString("D2", CultureInfo.InvariantCulture) + "-" + row.ToString("D2", CultureInfo.InvariantCulture) + ".nw";
						break;
					default:
						var letters = Letter(column);
						if (columns > 26)
							letters = Letter(column / 26) + letters;
						name = stem + letters + (row + 1).ToString("D" + N(Digits(rows)), CultureInfo.InvariantCulture) + ".nw";
						break;
				}
				if (seen.TryGetValue(name, out var at))
					throw McpToolError.Failf("With centre {0},{1} the levels at column {2}, row {3} and column {4}, row {5} would both be named {6}: numbers count outwards from the centre without a sign. Use centre 1,1, or another naming.", centreX, centreY, at.Item1 + 1, at.Item2 + 1, column + 1, row + 1, name);
				seen[name] = (column, row);
				names[row].Add(name);
			}
		}
		return names;
	}

	private static string McpGmapText(List<List<string>> names, string tileset)
	{
		var lines = new List<string> { "GRMAP001", "WIDTH " + N(names[0].Count), "HEIGHT " + N(names.Count) };
		if (tileset != "")
			lines.Add("TILESET " + tileset);
		lines.Add("LEVELNAMES");
		foreach (var row in names)
			lines.Add("\"" + string.Join("\",\"", row) + "\"");
		lines.Add("LEVELNAMESEND");
		return string.Join("\n", lines) + "\n";
	}

	private static List<LevelObject> McpEdgeLinks(List<List<string>> names, int column, int row)
	{
		var links = new List<LevelObject>();
		void Add(string name, double x, double y, int w, int h, string nx, string ny) => links.Add(new LevelObject { Type = LevelObjectKind.Link, NextLevel = name, X = x, Y = y, Width = w, Height = h, NextX = nx, NextY = ny });
		if (column > 0)
			Add(names[row][column - 1], 0, 0, 1, 64, "61", "playery");
		if (column + 1 < names[row].Count)
			Add(names[row][column + 1], 63, 0, 1, 64, "0", "playery");
		if (row > 0)
			Add(names[row - 1][column], 0, 0, 64, 1, "playerx", "61");
		if (row + 1 < names.Count)
			Add(names[row + 1][column], 0, 63, 64, 1, "playerx", "0");
		return links;
	}

	private string McpGmapName(string name, int columns, int rows)
	{
		if (columns * rows > McpMaxGmapLevels)
			throw McpToolError.Failf("A gmap of {0}x{1} is {2} levels; this tool creates up to {3}. Build larger worlds as several gmaps.", columns, rows, columns * rows, McpMaxGmapLevels);
		var stem = McpStemInvalid.Replace(Stem(GoPath.Base(name)), "");
		if (stem == "")
			throw new McpToolError("name must contain letters or digits.");
		McpUniqueLevelName(stem + ".gmap");
		return stem;
	}

	private async Task McpRefuseExisting(string folder, IEnumerable<string> files, bool overwrite)
	{
		if (folder == "" || overwrite)
			return;
		var existing = new List<string>();
		foreach (var file in files)
		{
			if (await Storage.ExistsAsync(GoPath.Join(folder, file)).ConfigureAwait(true))
				existing.Add(file);
		}
		if (existing.Count > 0)
			throw McpToolError.Failf("These files already exist in {0}: {1}. Choose another name or folder, or pass overwrite: true to replace them.", folder, string.Join(", ", existing));
	}

	private static List<string> McpGmapFiles(string stem, List<List<string>> names) => [stem + ".gmap", .. names.SelectMany(row => row)];

	/// <summary>Opens a gmap built in memory and saves it when a folder is given.</summary>
	private async Task<(McpLevelTarget Target, SortedDictionary<string, object?> Saved)> McpOpenGmap(string stem, string text, string folder, Func<int, int, Level> member)
	{
		LevelDocument ed;
		try
		{
			ed = LevelDocument.NewGMap(Assets, Art, Encoding.UTF8.GetBytes(text), stem + ".gmap", cell => member(cell.X, cell.Y));
		}
		catch (Exception failure) when (failure is LevelFormatException or FormatException or InvalidOperationException or ArgumentException)
		{
			throw McpToolError.Failf("The gmap could not be built: {0}", failure.Message);
		}
		ed.Name = stem + ".gmap";
		var t = McpAddLevel(ed);
		if (folder == "")
			return (t, Map(("saved", false), ("note", "The gmap is open but not on disk yet. Save it with level_save and a path ending in .gmap.")));
		var written = await McpWriteLevel(t.Doc, GoPath.Join(folder, stem + ".gmap")).ConfigureAwait(true);
		return (t, Map(("saved", true), ("result", Map(("saved", stem + ".gmap"), ("folder", Slash(folder)), ("files", written)))));
	}

	private McpNewGmap McpNewGmapArgs(McpArgs args)
	{
		var g = new McpNewGmap { Columns = args.Int("columns"), Rows = args.Int("rows"), Folder = args.Str("folder"), Edges = args.Bool("edge_links"), Overwrite = args.Bool("overwrite") };
		g.Stem = McpGmapName(args.Str("name"), g.Columns, g.Rows);
		if (g.Folder != "")
			g.Folder = Absolute(g.Folder, "folder");
		g.Names = McpMemberNames(g.Stem, g.Columns, g.Rows, args.Str("naming"), args.IntOr("center_x", 1), args.IntOr("center_y", 1));
		return g;
	}

	private async Task<(Level Level, byte[] Data)> McpReadNw(string path)
	{
		var data = await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw McpToolError.Failf("No such file: {0}", path);
		if (!McpStartsWith(data, "GLEVNW01"))
			throw McpToolError.Failf("{0} is not a .nw level: it does not start with GLEVNW01.", GoPath.Base(path));
		try
		{
			return (NwFormat.Decode(data), data);
		}
		catch (Exception failure) when (failure is LevelFormatException or FormatException or InvalidOperationException or ArgumentException)
		{
			throw McpToolError.Failf("{0} could not be read: {1}", GoPath.Base(path), failure.Message);
		}
	}

	private static int[] McpTerrainCells(int w, int h, McpArgs args, List<string>? rows)
	{
		var baseIndex = McpTerrainIndex(Default(args.Str("base"), "grass"));
		if (baseIndex < 0)
			throw McpToolError.Failf("base \"{0}\" is not a terrain. Terrains: {1}.", args.Str("base"), McpTerrainNames());
		var scale = args.IntOr("scale", 4);
		var cells = new int[w * h];
		Array.Fill(cells, baseIndex);
		if (rows is not null)
		{
			if (rows.Count != h / scale)
				throw McpToolError.Failf("map has {0} rows; a {1}x{2}-tile world at scale {3} needs {4} rows of {5} characters.", rows.Count, w, h, scale, h / scale, w / scale);
			for (var row = 0; row < rows.Count; row++)
			{
				var line = rows[row];
				if (line.Length != w / scale)
					throw McpToolError.Failf("map row {0} has {1} characters; it needs {2}.", row, line.Length, w / scale);
				for (var column = 0; column < line.Length; column++)
				{
					if (line[column] == '\0')
						continue;
					var terrain = Array.FindIndex(McpTerrains, t => t.Char == line[column]);
					if (terrain < 0)
					{
						var legend = McpTerrains.Select(t => "\"" + t.Char + "\" " + t.Name);
						throw McpToolError.Failf("map row {0} has an unknown character \"{1}\". Legend: {2}.", row, line[column], string.Join(", ", legend));
					}
					for (var dy = 0; dy < scale; dy++)
					{
						for (var dx = 0; dx < scale; dx++)
							cells[(row * scale + dy) * w + column * scale + dx] = terrain;
					}
				}
			}
		}
		var shapes = args.Objects("shapes");
		for (var i = 0; i < shapes.Count; i++)
		{
			var shape = shapes[i];
			var terrain = McpTerrainIndex(shape.Str("terrain"));
			if (terrain < 0)
				throw McpToolError.Failf("shapes[{0}].terrain \"{1}\" is not a terrain. Terrains: {2}.", i, shape.Str("terrain"), McpTerrainNames());
			int x = shape.Int("x"), y = shape.Int("y"), sw = shape.Int("width"), sh = shape.Int("height");
			if (x >= w || y >= h || x + sw <= 0 || y + sh <= 0)
				throw McpToolError.Failf("shapes[{0}] at {1},{2} ({3}x{4}) lies outside the world, which is {5}x{6} tiles.", i, x, y, sw, sh, w, h);
			double rx = sw / 2.0, ry = sh / 2.0;
			for (var ty = Math.Max(0, y); ty < Math.Min(h, y + sh); ty++)
			{
				for (var tx = Math.Max(0, x); tx < Math.Min(w, x + sw); tx++)
				{
					if (shape.Str("shape") != "ellipse" || Math.Pow((tx + 0.5 - x - rx) / rx, 2) + Math.Pow((ty + 0.5 - y - ry) / ry, 2) <= 1)
						cells[ty * w + tx] = terrain;
				}
			}
		}
		return cells;
	}

	/// <summary>Reads a terrain map picture into rows of map characters, a zero character where a pixel is no terrain colour.</summary>
	private async Task<(int W, int H, List<string> Rows, int Unmatched)> McpMapPicture(string source)
	{
		LgRgb[] colours;
		int w, h;
		if (source == "tab")
		{
			var g = _tool.LevelGen;
			if (g.Grid.Length == 0)
				throw new McpToolError("The Level Generator tab has no map yet. Open it with app_open_tool, or give a picture file.");
			(w, h, colours) = (g.W, g.H, g.Grid);
		}
		else
		{
			byte[]? data;
			var label = "The example map";
			if (source == "example")
			{
				data = Assets.Read("images/levelgen.png");
			}
			else
			{
				source = Absolute(source, "map_image");
				var ext = GoPath.Ext(source).ToLowerInvariant();
				if (ext is not (".png" or ".gif"))
					throw McpToolError.Failf("A terrain map picture is a .png or .gif, got \"{0}\".", GoPath.Base(source));
				label = GoPath.Base(source);
				data = await Storage.ReadAsync(source).ConfigureAwait(true) ?? throw McpToolError.Failf("No such file: {0}", source);
			}
			var picture = data is null ? null : ImageCodec.Decode(data);
			if (picture is null)
				throw McpToolError.Failf("{0} could not be read as a picture.", label);
			w = picture.Width;
			h = picture.Height;
			colours = new LgRgb[w * h];
			for (var y = 0; y < h; y++)
			{
				for (var x = 0; x < w; x++)
				{
					var c = picture.At(x, y);
					colours[y * w + x] = new LgRgb(c.R, c.G, c.B);
				}
			}
		}
		var unmatched = 0;
		var rows = new List<string>();
		for (var y = 0; y < h; y++)
		{
			var row = new char[w];
			for (var x = 0; x < w; x++)
			{
				var c = colours[y * w + x];
				var i = Array.FindIndex(McpTerrains, t => LgNear(c, t.Color.R, t.Color.G, t.Color.B));
				if (i >= 0)
					row[x] = McpTerrains[i].Char;
				else
					unmatched++;
			}
			rows.Add(new string(row));
		}
		return (w, h, rows, unmatched);
	}

	private bool McpShowInLevelGen(int w, int h, LgRgb[] grid)
	{
		var g = _tool.LevelGen;
		if (g.W == 0 || w > 128 || h > 128)
			return false;
		Remember(g);
		g.W = w;
		g.H = h;
		g.Grid = (LgRgb[])grid.Clone();
		SyncLevelGenSize(g);
		LgChanged(g);
		return true;
	}

	private static double McpRound2(double v) => Math.Round(v * 100, MidpointRounding.AwayFromZero) / 100;

	private void RegisterWorldTools(McpRegistry r)
	{
		r.Tool("gmap_new", async (args, _) =>
		{
			var g = McpNewGmapArgs(args);
			var tileset = args.Str("tileset");
			var fill = args.IntOr("fill_tile", McpGrassTile);
			byte[]? template = null;
			if (args.Str("template") is { Length: > 0 } path)
			{
				path = Absolute(path, "template");
				var (lv, data) = await McpReadNw(path).ConfigureAwait(true);
				template = data;
				tileset = Default(tileset, lv.TilesetName);
			}
			tileset = Default(tileset, "pics1.png");
			await McpRefuseExisting(g.Folder, McpGmapFiles(g.Stem, g.Names), g.Overwrite).ConfigureAwait(true);
			var named = tileset == "pics1.png" ? "" : tileset;
			var (t, saved) = await McpOpenGmap(g.Stem, McpGmapText(g.Names, named), g.Folder, (column, row) =>
			{
				Level lv;
				if (template is not null)
				{
					lv = NwFormat.Decode(template);
				}
				else
				{
					lv = Level.Create();
					Array.Fill(lv.Layers[0].Tiles, fill);
				}
				if (g.Edges)
					lv.Objects.AddRange(McpEdgeLinks(g.Names, column, row));
				lv.TilesetName = tileset;
				return lv;
			}).ConfigureAwait(true);
			saved["created"] = McpDescribeLevel(t);
			return saved;
		});
		r.Tool("gmap_from_levels", async (args, _) =>
		{
			var folder = Absolute(args.Str("folder"), "folder");
			var stem = McpStemInvalid.Replace(Stem(GoPath.Base(args.Str("name"))), "");
			if (stem == "")
				throw new McpToolError("name must contain letters or digits.");
			var levels = new List<List<string>>();
			var valid = args.Json["levels"] is JsonArray outer;
			if (valid)
			{
				foreach (var row in (JsonArray)args.Json["levels"]!)
				{
					if (row is not JsonArray cells || cells.Any(cell => cell is not JsonValue v || !v.TryGetValue<string>(out string? _)))
					{
						valid = false;
						break;
					}
					levels.Add([.. cells.Select(cell => cell!.GetValue<string>())]);
				}
			}
			if (!valid || levels.Count == 0 || levels.Any(row => row.Count == 0 || row.Count != levels[0].Count))
				throw new McpToolError("levels must be a grid: at least one row, every row the same length.");
			var missing = new List<string>();
			foreach (var row in levels)
			{
				foreach (var member in row)
				{
					if (!await Storage.ExistsAsync(GoPath.Join(folder, member)).ConfigureAwait(true))
						missing.Add(member);
				}
			}
			if (missing.Count > 0)
				throw McpToolError.Failf("These levels are not in {0}: {1}.", folder, string.Join(", ", missing));
			McpUniqueLevelName(stem + ".gmap");
			await McpRefuseExisting(folder, [stem + ".gmap"], args.Bool("overwrite")).ConfigureAwait(true);
			var target = GoPath.Join(folder, stem + ".gmap");
			await WriteFileAsync(Storage, target, Encoding.UTF8.GetBytes(McpGmapText(levels, ""))).ConfigureAwait(true);
			return await McpOpenLevel(new McpArgs(new JsonObject { ["path"] = target })).ConfigureAwait(true);
		});
		r.Tool("gmap_set_terrain", args =>
		{
			var t = McpUse(args.Str("level"));
			if (t.Ed.GMap is null)
				throw McpToolError.Failf("{0} is a single level; heightmap terrain belongs to gmaps.", t.Name);
			var g = t.Ed.GMap;
			var first = !g.HasTerrain;
			var settings = new[] { "seed", "map_height", "chaos", "level_height", "level_chaos", "base_height", "flat_borders" }.Any(args.Has);
			var regenerate = args.Str("regenerate");
			if (regenerate == "")
				regenerate = first || settings ? "map" : "none";
			if (first && regenerate == "levels")
				regenerate = "map";
			var controls = args.Objects("controls");
			var spots = args.Objects("spots");
			for (var i = 0; i < controls.Count; i++)
			{
				if (controls[i].Int("x") > g.Width || controls[i].Int("y") > g.Height)
					throw McpToolError.Failf("controls[{0}] is at corner {1},{2}; {3} has corners 0-{4} across and 0-{5} down.", i, controls[i].Int("x"), controls[i].Int("y"), t.Name, g.Width, g.Height);
			}
			for (var i = 0; i < spots.Count; i++)
			{
				int x = spots[i].Int("x"), y = spots[i].Int("y");
				if (x % 8 != 0 || y % 8 != 0)
					throw McpToolError.Failf("spots[{0}] is at {1},{2}; spots sit on every 8th tile (0, 8, 16, ...).", i, x, y);
				if (x > g.Width * 64 || y > g.Height * 64)
					throw McpToolError.Failf("spots[{0}] at {1},{2} is outside {3}, which is {4}x{5} tiles.", i, x, y, t.Name, g.Width * 64, g.Height * 64);
			}
			if (first && regenerate == "none")
				throw McpToolError.Failf("{0} has no terrain yet. Generate it first (regenerate: \"map\", the default), then shape it.", t.Name);
			t.Ed.Snapshot();
			g = t.Ed.GMap;
			if (first)
				(g.MapSeed, g.MapHeight, g.MapChaos, g.LevelChaos) = (1, 4, 0.6, 0.6);
			if (args.Has("seed"))
				g.MapSeed = (uint)args.Num("seed");
			g.MapHeight = args.NumOr("map_height", g.MapHeight);
			g.MapChaos = args.NumOr("chaos", g.MapChaos);
			g.LevelHeight = args.NumOr("level_height", g.LevelHeight);
			g.LevelChaos = args.NumOr("level_chaos", g.LevelChaos);
			g.BaseHeight = args.NumOr("base_height", g.BaseHeight);
			g.EvenBorders = args.BoolOr("flat_borders", g.EvenBorders);
			if (first || settings)
				(g.HasTerrain, g.Modified) = (true, true);
			if (regenerate != "none")
				g.Regenerate(regenerate == "map");
			else
				g.Ensure();
			if (args.Bool("clear_spots"))
				g.ClearOverrides();
			foreach (var c in controls)
				g.SetMapControl(c.Int("x"), c.Int("y"), c.Num("height"));
			foreach (var s in spots)
				g.SetHeightSpot(s.Int("x"), s.Int("y"), s.Num("height"));
			g.ShiftAll(args.Num("shift"));
			(t.Ed.Level.TilesetType, t.Ed.TilesetType) = (5, 5);
			if (first && (t.Ed.TilesetName is "" or "pics1.png") && !t.Ed.SetTileset("picso.png"))
				throw new McpToolError("Tileset image \"picso.png\" was not found.");
			McpCommit(t, false);
			var corners = new List<List<double>>();
			for (var row = 0; row <= g.Height; row++)
			{
				var line = new List<double>();
				for (var column = 0; column <= g.Width; column++)
					line.Add(McpRound2(g.HeightAt(column, row)));
				corners.Add(line);
			}
			var (low, high) = g.Extents();
			var result = Map(("gmap", t.Name), ("tileset", t.Ed.TilesetName), ("terrain", Map(("seed", g.MapSeed), ("map_height", g.MapHeight), ("chaos", g.MapChaos), ("level_height", g.LevelHeight), ("level_chaos", g.LevelChaos), ("base_height", g.BaseHeight), ("lowest", McpRound2(low)), ("highest", McpRound2(high)))), ("corner_heights", corners));
			if (g.Overrides.Count > 0)
				result["hand_set_spots"] = N(g.Overrides.Count) + " level(s) have spots set by hand";
			if (t.Warning != "")
				result["warning"] = t.Warning;
			return result;
		});
		r.Tool("world_generate", async (args, _) =>
		{
			var g = McpNewGmapArgs(args);
			var scale = args.IntOr("scale", 4);
			if (scale is not (1 or 2 or 4 or 8))
				throw new McpToolError("scale must be 1, 2, 4 or 8.");
			var save = args.Str("save_map_image");
			if (save != "")
			{
				save = Absolute(save, "save_map_image");
				if (!string.Equals(GoPath.Ext(save), ".png", StringComparison.OrdinalIgnoreCase))
					throw McpToolError.Failf("save_map_image must end in .png, got \"{0}\".", GoPath.Base(save));
			}
			int w = g.Columns * LevelDocument.MemberSize, h = g.Rows * LevelDocument.MemberSize;
			await McpRefuseExisting(g.Folder, McpGmapFiles(g.Stem, g.Names), g.Overwrite).ConfigureAwait(true);
			List<string>? rows = args.Has("map") ? [.. args.Strings("map")] : null;
			var unmatched = 0;
			if (args.Str("map_image") is { Length: > 0 } source)
			{
				if (args.Has("map"))
					throw new McpToolError("Give map or map_image, not both. Shapes can be painted over either.");
				var (pw, ph, picture, missed) = await McpMapPicture(source).ConfigureAwait(true);
				if (pw * scale != w || ph * scale != h)
					throw McpToolError.Failf("The terrain picture is {0}x{1} pixels, which at scale {2} makes a world of {3}x{4} tiles; {5}x{6} levels need {7}x{8} tiles ({9}x{10} pixels). Change columns, rows or scale to fit.", pw, ph, scale, pw * scale, ph * scale, g.Columns, g.Rows, w, h, w / scale, h / scale);
				(rows, unmatched) = (picture, missed);
			}
			var cells = McpTerrainCells(w, h, args, rows);
			var grid = cells.Select(cell => McpTerrains[cell].Color).ToArray();
			if (save != "")
			{
				var picture = new PixelImage(w, h);
				for (var i = 0; i < grid.Length; i++)
					picture.Set(i % w, i / w, new Rgba((byte)grid[i].R, (byte)grid[i].G, (byte)grid[i].B));
				await SavePngAsync(Storage, picture, save).ConfigureAwait(true);
			}
			var boards = PaintLevelGenWorld(new LevelGenState { W = w, H = h, Grid = grid });
			var members = new Level[boards.Length];
			for (var i = 0; i < boards.Length; i++)
			{
				try
				{
					members[i] = NwFormat.Decode(Encoding.UTF8.GetBytes(LgLevelText(boards[i], [])));
				}
				catch (Exception failure) when (failure is LevelFormatException or FormatException or InvalidOperationException or ArgumentException)
				{
					throw new McpToolError(failure.Message);
				}
			}
			var (t, saved) = await McpOpenGmap(g.Stem, McpGmapText(g.Names, ""), g.Folder, (column, row) =>
			{
				var lv = members[row * g.Columns + column];
				if (g.Edges)
					lv.Objects.AddRange(McpEdgeLinks(g.Names, column, row));
				lv.TilesetName = "pics1.png";
				return lv;
			}).ConfigureAwait(true);
			var counts = new Dictionary<int, int>();
			foreach (var cell in cells)
				counts[cell] = counts.GetValueOrDefault(cell) + 1;
			var share = new SortedDictionary<string, object?>(StringComparer.Ordinal);
			foreach (var (terrain, count) in counts)
				share[McpTerrains[terrain].Name] = N((int)Math.Round((double)count / cells.Length * 100, MidpointRounding.AwayFromZero)) + "%";
			saved["created"] = McpDescribeLevel(t);
			saved["terrain_share"] = share;
			if (McpShowInLevelGen(w, h, grid))
				saved["level_generator_tab"] = "The terrain map is also loaded in the Level Generator tab.";
			if (save != "")
				saved["map_image_saved"] = Slash(save);
			if (unmatched > 0)
				saved["unmatched_pixels"] = N(unmatched) + " pixels of the picture are not one of the twelve terrain colours (world_terrain_legend) and became " + Default(args.Str("base"), "grass");
			if (!args.BoolOr("preview", true))
				return saved;
			try
			{
				var (_, image) = McpShoot(new McpArgs(new JsonObject { ["level"] = t.Name }), true);
				return McpResult.Parts(saved, Picture(image));
			}
			catch (McpToolError)
			{
				return saved;
			}
		});
		r.Tool("world_terrain_legend", _ => McpTerrains.Select(t => (object?)Map(("terrain", t.Name), ("character", t.Char.ToString()), ("color", "rgb(" + N(t.Color.R) + "," + N(t.Color.G) + "," + N(t.Color.B) + ")"), ("makes", t.Note))).ToList());
		r.Tool("workspace_set_directory", async (args, _) =>
		{
			var target = Absolute(args.Str("path"), "path");
			if (!await Storage.IsFolderAsync(target).ConfigureAwait(true))
				throw McpToolError.Failf("{0} is not a folder. Create it with fs_make_directory first.", target);
			Assets.SetWorkspace(target);
			var counts = new Dictionary<string, int>();
			foreach (var file in Assets.WorkspaceFiles())
			{
				if (FileKind(file) is { Length: > 0 } kind)
					counts[kind] = counts.GetValueOrDefault(kind) + 1;
			}
			foreach (var d in McpLevels())
			{
				d.Level!.SetTileset(d.Level.TilesetName);
				d.Level.Touch();
			}
			return Map(("workspace", Slash(target)), ("files", Map(("images", counts.GetValueOrDefault("image")), ("ganis", counts.GetValueOrDefault("gani")), ("levels", counts.GetValueOrDefault("level")), ("sounds", counts.GetValueOrDefault("sound")))));
		});
		r.Tool("workspace_find_files", args =>
		{
			var workspace = Assets.Workspace;
			if (workspace == "")
				throw new McpToolError("No workspace folder is set. Use workspace_set_directory.");
			var query = args.Str("query").ToLowerInvariant();
			var kind = Default(args.Str("kind"), "any");
			var matches = 0;
			var files = new List<object?>();
			foreach (var file in Assets.WorkspaceFiles())
			{
				var found = FileKind(file);
				if (found == "" || found == "sound" || (kind != "any" && kind != found) || !GoPath.Base(file).ToLowerInvariant().Contains(query, StringComparison.Ordinal))
					continue;
				matches++;
				if (files.Count < args.IntOr("limit", 100))
					files.Add(Map(("name", GoPath.Base(file)), ("path", Slash(file))));
			}
			return Map(("workspace", Slash(workspace)), ("matches", matches), ("files", files));
		});
	}
}
