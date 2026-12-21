using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>A GRMAP001 map of member levels with optional generated terrain.</summary>
public sealed partial class GMap
{
	private const int Grid9 = 9;
	private const int Field = 65;
	private const double ZeroLimit = 0.0001;

	private double[] _horizontal = [];
	private double[] _vertical = [];
	private double[][] _levels = [];

	/// <summary>Number of member levels across.</summary>
	public int Width { get; set; }

	/// <summary>Number of member levels down.</summary>
	public int Height { get; set; }

	/// <summary>The GENERATED name template.</summary>
	public string Generated { get; set; } = "";

	/// <summary>The map image file.</summary>
	public string MapImage { get; set; } = "";

	/// <summary>The minimap image file.</summary>
	public string MinimapImage { get; set; } = "";

	/// <summary>The level the tile map is made from.</summary>
	public string TileMapLevel { get; set; } = "";

	/// <summary>The blocks of the tile map.</summary>
	public string TileMapBlocks { get; set; } = "";

	/// <summary>Whether automatic mapping is switched off.</summary>
	public bool NoAutomapping { get; set; }

	/// <summary>Whether the generator keeps the borders even.</summary>
	public bool EvenBorders { get; set; }

	/// <summary>The seed of the map terrain.</summary>
	public uint MapSeed { get; set; }

	/// <summary>The height every control point starts at.</summary>
	public double BaseHeight { get; set; }

	/// <summary>The height range of the control points.</summary>
	public double MapHeight { get; set; }

	/// <summary>The roughness of the control points.</summary>
	public double MapChaos { get; set; } = 0.6;

	/// <summary>The height range inside a member level.</summary>
	public double LevelHeight { get; set; }

	/// <summary>The roughness inside a member level.</summary>
	public double LevelChaos { get; set; } = 0.6;

	/// <summary>The control point heights, (Width + 1) by (Height + 1).</summary>
	public List<double> HeightMap { get; set; } = [];

	/// <summary>The seed of each member level.</summary>
	public List<uint> RandomSeeds { get; set; } = [];

	/// <summary>The file names of the member levels, row by row.</summary>
	public List<string> MemberNames { get; set; } = [];

	/// <summary>The hand placed heights.</summary>
	public List<GMapOverride> Overrides { get; set; } = [];

	/// <summary>The bytes the map was read from.</summary>
	public byte[] Raw { get; set; } = [];

	/// <summary>Whether the map carries terrain.</summary>
	public bool HasTerrain { get; set; }

	/// <summary>Whether the map changed since it was read or saved.</summary>
	public bool Modified { get; set; }

	/// <summary>Whether the member height fields have been generated.</summary>
	public bool Ready => Width > 0 && Height > 0 && _levels.Length == Width * Height;

	[GeneratedRegex(@"^(GENSEED|GENBASE|GENEVENBORDERS|GENHEIGHT|GENCHAOS|LEVHEIGHT|LEVCHAOS)(\s|$)", RegexOptions.ECMAScript)]
	private static partial Regex TerrainKeyPattern();

	[GeneratedRegex(@"^\s*HEIGHT(\s|$)", RegexOptions.ECMAScript)]
	private static partial Regex HeightLinePattern();

	/// <summary>Reads a GRMAP001 map.</summary>
	public static GMap Parse(byte[] data)
	{
		var lines = ByteText.Decode(data).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
		if (lines[0].Trim() != "GRMAP001")
			throw new LevelFormatException("not a GRMAP001 terrain map");
		var map = new GMap { Raw = [.. data] };
		for (var index = 1; index < lines.Length; index++)
		{
			var line = lines[index].Trim();
			if (line == "")
				continue;
			var key = line;
			var value = "";
			var split = line.IndexOfAny([' ', '\t']);
			if (split >= 0)
			{
				key = line[..split];
				value = line[(split + 1)..].Trim();
			}
			var terrain = true;
			switch (key)
			{
				case "GENSEED":
					map.MapSeed = ParseSeed(value);
					break;
				case "GENBASE":
					map.BaseHeight = ParseNumber(value, 0);
					break;
				case "GENEVENBORDERS":
					map.EvenBorders = value.Equals("true", StringComparison.OrdinalIgnoreCase);
					break;
				case "GENHEIGHT":
					map.MapHeight = ParseNumber(value, 0);
					break;
				case "GENCHAOS":
					map.MapChaos = ParseNumber(value, 0.6);
					break;
				case "LEVHEIGHT":
					map.LevelHeight = ParseNumber(value, 0);
					break;
				case "LEVCHAOS":
					map.LevelChaos = ParseNumber(value, 0);
					break;
				case "HEIGHTMAP":
					map.HeightMap = [];
					ReadSection(lines, ref index, "HEIGHTMAPEND", item => map.HeightMap.Add(ParseNumber(item, 0)));
					break;
				case "RANDOMSEEDS":
					map.RandomSeeds = [];
					ReadSection(lines, ref index, "RANDOMSEEDSEND", item => map.RandomSeeds.Add(ParseSeed(item)));
					break;
				case "HEIGHTS":
					map.Overrides.Add(ReadOverride(lines, ref index, value));
					break;
				default:
					terrain = false;
					break;
			}
			map.HasTerrain = map.HasTerrain || terrain;
			switch (key)
			{
				case "WIDTH":
					map.Width = GoNumber.Atoi(value);
					break;
				case "HEIGHT":
					map.Height = GoNumber.Atoi(value);
					break;
				case "GENERATED":
					map.Generated = value;
					break;
				case "MAPIMG":
					map.MapImage = value;
					break;
				case "MINIMAPIMG":
					map.MinimapImage = value;
					break;
				case "TILEMAP":
					var parts = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
					if (parts.Length > 0)
						map.TileMapLevel = parts[0];
					if (parts.Length > 1)
						map.TileMapBlocks = parts[1];
					break;
				case "NOAUTOMAPPING":
					map.NoAutomapping = value == "" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
					break;
				case "LEVELNAMES":
					map.MemberNames = [];
					ReadSection(lines, ref index, "LEVELNAMESEND", item =>
					{
						var name = Unquote(item);
						if (name != "")
							map.MemberNames.Add(name);
					});
					break;
			}
		}
		map.EnsureMemberNames();
		if (map.HasTerrain)
			map.Ensure();
		map.Modified = false;
		return map;
	}

	/// <summary>Fills missing terrain data and builds the member height fields.</summary>
	public void Ensure()
	{
		EnsureMemberNames();
		if (Width <= 0 || Height <= 0)
			return;
		ApplyLevelDefaults();
		if (HeightMap.Count != (Width + 1) * (Height + 1) || RandomSeeds.Count != Width * Height)
			GenerateTerrain();
		GenerateFields();
	}

	/// <summary>Rebuilds the terrain, optionally with a new control height map.</summary>
	public bool Regenerate(bool generateMap)
	{
		if (Width <= 0 || Height <= 0)
			return false;
		ApplyLevelDefaults();
		if (generateMap)
			GenerateTerrain();
		Ensure();
		Modified = true;
		HasTerrain = true;
		return true;
	}

	/// <summary>Changes one control height and rebuilds the member fields.</summary>
	public bool SetMapControl(int x, int y, double value)
	{
		var index = y * (Width + 1) + x;
		if (x < 0 || y < 0 || x > Width || y > Height || index >= HeightMap.Count || HeightMap[index] == value)
			return false;
		HeightMap[index] = value;
		GenerateFields();
		Modified = true;
		HasTerrain = true;
		return true;
	}

	/// <summary>Fills missing member names.</summary>
	public void EnsureMemberNames()
	{
		if (Width <= 0 || Height <= 0)
			return;
		var count = Width * Height;
		if (MemberNames.Count > count)
			MemberNames.RemoveRange(count, MemberNames.Count - count);
		while (MemberNames.Count < count)
		{
			var index = MemberNames.Count;
			var name = Generated != "" ? GeneratedName(index % Width, index / Width) : "";
			if (name == "")
				name = $"level_{index % Width}_{index / Width}.nw";
			MemberNames.Add(name);
		}
	}

	/// <summary>Builds a member name from the GENERATED template.</summary>
	public string GeneratedName(int levelX, int levelY)
	{
		var dot = Generated.LastIndexOf('.');
		var baseName = dot >= 0 ? Generated[..dot] : Generated;
		var suffix = dot >= 0 ? Generated[dot..] : "";
		var underscore = baseName.IndexOf('_', StringComparison.Ordinal);
		if (underscore < 0)
			return "";
		var prefix = baseName[..underscore];
		var tens = levelX / 26;
		var letter = (char)('a' + levelX - tens * 26);
		var letters = Width >= 26 ? new string([(char)('a' + tens % 26), letter]) : letter.ToString();
		var number = (levelY + 1).ToString(CultureInfo.InvariantCulture);
		if (Height >= 10 && number.Length < 2)
			number = "0" + number;
		if (Height >= 100 && number.Length < 3)
			number = "0" + number;
		return prefix + "_" + letters + "-" + number + suffix;
	}

	/// <summary>Runs the midpoint displacement generator for the control heights and the member seeds.</summary>
	public void GenerateTerrain()
	{
		if (Width <= 0 || Height <= 0)
			return;
		var heights = new double[(Width + 1) * (Height + 1)];
		Array.Fill(heights, BaseHeight);
		var random = new TerrainRandom(MapSeed);
		var stride = Width + 1;
		if (!EvenBorders)
		{
			Midpoint(heights, stride, random, MapChaos, MapHeight, 0, Width, 0, 0);
			Midpoint(heights, stride, random, MapChaos, MapHeight, Height, Width, Height, 0);
			Midpoint(heights, stride, random, MapChaos, MapHeight, Height, 0, 0, 0);
			Midpoint(heights, stride, random, MapChaos, MapHeight, Height, Width, 0, Width);
		}
		Quadrant(heights, stride, random, MapChaos, MapHeight, Height, Width, 0, 0);
		for (var index = 0; index < heights.Length; index++)
			heights[index] = Math.Floor(heights[index] + ZeroLimit);
		HeightMap = [.. heights];
		var seeds = new uint[Width * Height];
		for (var x = 0; x < Width; x++)
			for (var y = 0; y < Height; y++)
				seeds[y * Width + x] = (uint)(random.Fraction() * 2147483647);
		RandomSeeds = [.. seeds];
		HasTerrain = true;
		Modified = true;
	}

	/// <summary>Returns a control-point height, clamped to the map.</summary>
	public double HeightAt(int x, int y)
	{
		x = Math.Max(0, Math.Min(Width, x));
		y = Math.Max(0, Math.Min(Height, y));
		var index = y * (Width + 1) + x;
		return index < 0 || index >= HeightMap.Count ? 0 : HeightMap[index];
	}

	/// <summary>The height at a whole tile position of the map.</summary>
	public double Sample(int x, int y)
	{
		x = Math.Max(0, Math.Min(Width * 64, x));
		y = Math.Max(0, Math.Min(Height * 64, y));
		var levelX = Math.Min(Width - 1, x / 64);
		var levelY = Math.Min(Height - 1, y / 64);
		return _levels[levelY * Width + levelX][(y - levelY * 64) * Field + x - levelX * 64];
	}

	/// <summary>The interpolated height at pixel coordinates inside a member level.</summary>
	public double MemberHeight(int levelX, int levelY, int pixelX, int pixelY) => SurfaceHeight(levelX * 64 + pixelX / 16.0, levelY * 64 + pixelY / 16.0);

	/// <summary>The interpolated height at map tile coordinates.</summary>
	public double SurfaceHeight(double x, double y)
	{
		if (_levels.Length == 0)
			return 0;
		x = Math.Max(0, Math.Min(Width * 64, x));
		y = Math.Max(0, Math.Min(Height * 64, y));
		var x0 = (int)x;
		var y0 = (int)y;
		var tx = x - x0;
		var ty = y - y0;
		var top = Sample(x0, y0) + (Sample(x0 + 1, y0) - Sample(x0, y0)) * tx;
		var bottom = Sample(x0, y0 + 1) + (Sample(x0 + 1, y0 + 1) - Sample(x0, y0 + 1)) * tx;
		return top + (bottom - top) * ty;
	}

	/// <summary>The map row drawn at the projected row of column x.</summary>
	public double RowAt(double x, double projected)
	{
		var (low, high) = Extents();
		for (var row = Math.Max(0, Math.Floor(projected - high - 2)); row < Math.Min(Height * 64, Math.Ceiling(projected - low + 2)); row++)
		{
			var top = row - SurfaceHeight(x, row);
			var bottom = row + 1 - SurfaceHeight(x, row + 1);
			if (projected <= bottom && top < projected)
				return Math.Abs(bottom - top) < 0.0001 ? row : row + (projected - top) / (bottom - top);
		}
		return projected;
	}

	/// <summary>The lowest and highest terrain height.</summary>
	public (double Low, double High) Extents()
	{
		if (_levels.Length == 0)
			return (0, 0);
		var low = double.PositiveInfinity;
		var high = double.NegativeInfinity;
		foreach (var level in _levels)
		{
			low = Math.Min(low, level.Min());
			high = Math.Max(high, level.Max());
		}
		return (low, high);
	}

	/// <summary>Sets a hand placed height on every eighth tile, in each member level that shares the point.</summary>
	public bool SetHeightSpot(int x, int y, double value)
	{
		if (_levels.Length == 0 || x < 0 || y < 0 || x > Width * 64 || y > Height * 64 || x % 8 != 0 || y % 8 != 0)
			return false;
		static List<int> Shared(int position, int count)
		{
			var members = new List<int>();
			if (position / 64 < count)
				members.Add(position / 64);
			if (position % 64 == 0 && position >= 64)
				members.Add(position / 64 - 1);
			return members;
		}
		var changed = false;
		foreach (var memberX in Shared(x, Width))
		{
			foreach (var memberY in Shared(y, Height))
			{
				var index = memberY * Width + memberX;
				if (index >= MemberNames.Count)
					continue;
				var found = Overrides.Find(item => item.Name == MemberNames[index]);
				if (found is null)
				{
					found = new GMapOverride { Name = MemberNames[index] };
					for (var sampleY = 0; sampleY < Grid9; sampleY++)
						for (var sampleX = 0; sampleX < Grid9; sampleX++)
							found.Samples[sampleY * Grid9 + sampleX] = _levels[index][sampleY * 8 * Field + sampleX * 8];
					Overrides.Add(found);
				}
				var sample = (y - memberY * 64) / 8 * Grid9 + (x - memberX * 64) / 8;
				if (found.Samples[sample] == value)
					continue;
				found.Samples[sample] = value;
				_levels[index] = GenerateLevel(memberX, memberY);
				changed = true;
			}
		}
		if (changed)
		{
			Modified = true;
			HasTerrain = true;
		}
		return changed;
	}

	/// <summary>Raises or lowers the whole terrain.</summary>
	public void ShiftAll(double delta)
	{
		if (delta == 0)
			return;
		for (var index = 0; index < HeightMap.Count; index++)
			HeightMap[index] += delta;
		foreach (var item in Overrides)
			for (var sample = 0; sample < item.Samples.Length; sample++)
				item.Samples[sample] += delta;
		GenerateFields();
		Modified = true;
		HasTerrain = true;
	}

	/// <summary>Discards every hand placed height.</summary>
	public void ClearOverrides()
	{
		if (Overrides.Count == 0)
			return;
		Overrides = [];
		GenerateFields();
		Modified = true;
	}

	/// <summary>The north west, north east, south west and south east heights of one member tile.</summary>
	public (double NorthWest, double NorthEast, double SouthWest, double SouthEast) Corners(int levelX, int levelY, int tileX, int tileY)
	{
		var field = _levels[levelY * Width + levelX];
		var at = tileY * Field + tileX;
		return (field[at], field[at + 1], field[at + Field], field[at + Field + 1]);
	}

	/// <summary>Identifies one member's generated height field; the object is replaced whenever that member's heights change.</summary>
	public object FieldOf(int levelX, int levelY) => _levels[levelY * Width + levelX];

	/// <summary>Makes an independent copy of the map's terrain.</summary>
	public GMap Clone()
	{
		var copy = (GMap)MemberwiseClone();
		copy.HeightMap = [.. HeightMap];
		copy.RandomSeeds = [.. RandomSeeds];
		copy.MemberNames = [.. MemberNames];
		copy._levels = [.. _levels];
		copy.Overrides = [.. Overrides.Select(item => item.Clone())];
		return copy;
	}

	/// <summary>Serialises the map, keeping the source lines and replacing the terrain sections.</summary>
	public byte[] SaveText()
	{
		if (!HasTerrain && !Modified)
			return [.. Raw];
		var source = ByteText.Decode(Raw);
		var newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		var kept = new List<string>();
		var section = "";
		foreach (var raw in source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
		{
			var clean = raw.Trim();
			if (section != "")
			{
				if (clean == section + "END")
					section = "";
			}
			else if (clean is "HEIGHTMAP" or "RANDOMSEEDS")
			{
				section = clean;
			}
			else if (clean == "HEIGHTS" || clean.StartsWith("HEIGHTS ", StringComparison.Ordinal) || clean.StartsWith("HEIGHTS\t", StringComparison.Ordinal))
			{
				section = "HEIGHTS";
			}
			else if (!TerrainKeyPattern().IsMatch(clean))
			{
				kept.Add(raw);
			}
		}
		var at = 1;
		for (var index = 1; index < kept.Count; index++)
		{
			if (HeightLinePattern().IsMatch(kept[index]))
			{
				at = index + 1;
				break;
			}
		}
		at = Math.Min(at, kept.Count);
		var insert = new[]
		{
			"GENSEED " + MapSeed.ToString(CultureInfo.InvariantCulture),
			"GENBASE " + Format(BaseHeight),
			"GENEVENBORDERS " + (EvenBorders ? "true" : "false"),
			"GENHEIGHT " + Format(MapHeight),
			"GENCHAOS " + Format(MapChaos),
			"LEVHEIGHT " + Format(LevelHeight),
			"LEVCHAOS " + Format(LevelChaos),
		};
		var output = new List<string>(kept.Take(at));
		output.AddRange(insert);
		output.AddRange(kept.Skip(at));
		while (output.Count > 0 && output[^1].Trim() == "")
			output.RemoveAt(output.Count - 1);
		output.Add("HEIGHTMAP");
		for (var y = 0; y <= Height; y++)
			output.Add(string.Join(',', Enumerable.Range(0, Width + 1).Select(x => Format(HeightAt(x, y)))));
		output.Add("HEIGHTMAPEND");
		output.Add("RANDOMSEEDS");
		for (var y = 0; y < Height && (y + 1) * Width <= RandomSeeds.Count; y++)
		{
			var row = y;
			output.Add(string.Join(',', Enumerable.Range(0, Width).Select(x => RandomSeeds[row * Width + x].ToString(CultureInfo.InvariantCulture))));
		}
		output.Add("RANDOMSEEDSEND");
		foreach (var item in Overrides)
		{
			output.Add("");
			output.Add("HEIGHTS " + item.Name + " 8 8");
			for (var y = 0; y < Grid9; y++)
			{
				var row = y;
				output.Add(string.Join(' ', Enumerable.Range(0, Grid9).Select(x => Format(item.Samples[row * Grid9 + x]))));
			}
			output.Add("HEIGHTSEND");
		}
		return ByteText.Encode(string.Join(newline, output) + newline);
	}

	/// <summary>The member names by row and column as the map lists them.</summary>
	public List<List<string>> Grid()
	{
		var grid = new List<List<string>>();
		var inside = false;
		foreach (var line in ByteText.Decode(Raw).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
		{
			var clean = line.Trim();
			if (clean == "LEVELNAMES")
				inside = true;
			else if (clean == "LEVELNAMESEND")
				inside = false;
			else if (inside)
				grid.Add([.. clean.Split(',').Select(name => Unquote(name.Trim()))]);
		}
		if (grid.Count == 0 && Width > 0)
			for (var index = 0; index + Width <= MemberNames.Count; index += Width)
				grid.Add(MemberNames.GetRange(index, Width));
		return grid;
	}

	/// <summary>The tileset image the map names, or an empty string.</summary>
	public string Tileset()
	{
		foreach (var line in ByteText.Decode(Raw).Split('\n'))
		{
			var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
			if (fields.Length > 1 && fields[0] == "TILESET")
				return fields[1];
		}
		return "";
	}

	private static double ParseNumber(string text, double fallback)
	{
		text = text.Trim();
		if (text == "")
			return 0;
		return GoNumber.TryParseFloat(text, out var number) && double.IsFinite(number) ? number : fallback;
	}

	private static uint ParseSeed(string text)
	{
		var seed = Math.Truncate(ParseNumber(text, 0)) % 4294967296.0;
		if (seed < 0)
			seed += 4294967296.0;
		return (uint)seed;
	}

	private static string Unquote(string text)
	{
		text = text.Trim();
		return text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : text;
	}

	private static string Format(double value) => double.IsNaN(value) || double.IsInfinity(value) || Math.Abs(value) < ZeroLimit ? "0" : GoNumber.FormatPlain(value);

	private static void ReadSection(string[] lines, ref int index, string end, Action<string> item)
	{
		for (index++; index < lines.Length && lines[index].Trim() != end; index++)
		{
			foreach (var part in lines[index].Split(','))
			{
				var trimmed = part.Trim();
				if (trimmed != "")
					item(trimmed);
			}
		}
	}

	private static GMapOverride ReadOverride(string[] lines, ref int index, string header)
	{
		var parts = header.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length == 0)
			throw new LevelFormatException("invalid terrain override header");
		if ((parts.Length > 1 && parts[1] != "8") || (parts.Length > 2 && parts[2] != "8"))
			throw new LevelFormatException("invalid terrain override dimensions");
		var item = new GMapOverride { Name = Unquote(parts[0]) };
		var row = 0;
		for (index++; index < lines.Length && lines[index].Trim() != "HEIGHTSEND"; index++)
		{
			if (row >= Grid9)
				throw new LevelFormatException("terrain override has too many rows");
			var values = lines[index].Replace(',', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
			if (values.Length < Grid9)
				throw new LevelFormatException("terrain override row is incomplete");
			for (var column = 0; column < Grid9; column++)
				item.Samples[row * Grid9 + column] = ParseNumber(values[column], 0);
			row++;
		}
		if (row != Grid9)
			throw new LevelFormatException("invalid terrain override");
		return item;
	}

	private void ApplyLevelDefaults()
	{
		if (LevelHeight == 0)
			LevelHeight = MapHeight * Math.Pow(MapChaos, Math.Log2(Math.Max(2, (double)Width)));
		if (LevelChaos == 0)
			LevelChaos = MapChaos;
	}

	private static void Midpoint(double[] values, int stride, TerrainRandom random, double scale, double chaos, int bottom, int right, int top, int left)
	{
		if (right - left <= 1 && bottom - top <= 1)
			return;
		var middleX = (right + left) / 2;
		var middleY = (bottom + top) / 2;
		values[middleY * stride + middleX] = (values[top * stride + left] + values[bottom * stride + right]) / 2 + (random.Fraction() - 0.5) * 2 * chaos;
		Midpoint(values, stride, random, scale, chaos * scale, middleY, middleX, top, left);
		Midpoint(values, stride, random, scale, chaos * scale, bottom, right, middleY, middleX);
	}

	private static void Quadrant(double[] values, int stride, TerrainRandom random, double scale, double chaos, int bottom, int right, int top, int left)
	{
		if (right - left <= 1 && bottom - top <= 1)
			return;
		var middleX = (left + right) / 2;
		var middleY = (top + bottom) / 2;
		Midpoint(values, stride, random, scale, chaos, middleY, right, middleY, left);
		Midpoint(values, stride, random, scale, chaos * scale, middleY, middleX, top, middleX);
		Midpoint(values, stride, random, scale, chaos * scale, bottom, middleX, middleY, middleX);
		Quadrant(values, stride, random, scale, chaos * scale, middleY, middleX, top, left);
		Quadrant(values, stride, random, scale, chaos * scale, middleY, right, top, middleX);
		Quadrant(values, stride, random, scale, chaos * scale, bottom, middleX, middleY, left);
		Quadrant(values, stride, random, scale, chaos * scale, bottom, right, middleY, middleX);
	}

	private void GenerateFields()
	{
		var across = Width * 64 + 1;
		var down = Height * 64 + 1;
		_horizontal = new double[across * (Height + 1)];
		_vertical = new double[down * (Width + 1)];
		var random = new TerrainRandom(MapSeed);
		for (var x = 0; x <= Width; x++)
		{
			for (var y = 0; y <= Height; y++)
			{
				_horizontal[y * across + x * 64] = HeightAt(x, y);
				_vertical[y * 64 * (Width + 1) + x] = HeightAt(x, y);
			}
		}
		for (var x = 0; x <= Width; x++)
		{
			for (var y = 0; y <= Height; y++)
			{
				if (x < Width)
					Midpoint(_horizontal, across, random, LevelChaos, LevelHeight, y, (x + 1) * 64, y, x * 64);
				if (y < Height)
					Midpoint(_vertical, Width + 1, random, LevelChaos, LevelHeight, (y + 1) * 64, x, y * 64, x);
			}
		}
		_levels = new double[Width * Height][];
		for (var y = 0; y < Height; y++)
			for (var x = 0; x < Width; x++)
				_levels[y * Width + x] = GenerateLevel(x, y);
	}

	private double[] GenerateLevel(int levelX, int levelY)
	{
		var values = new double[Field * Field];
		var across = Width * 64 + 1;
		for (var tile = 0; tile <= 64; tile++)
		{
			values[tile] = _horizontal[levelY * across + levelX * 64 + tile];
			values[64 * Field + tile] = _horizontal[(levelY + 1) * across + levelX * 64 + tile];
			values[tile * Field] = _vertical[(levelY * 64 + tile) * (Width + 1) + levelX];
			values[tile * Field + 64] = _vertical[(levelY * 64 + tile) * (Width + 1) + levelX + 1];
		}
		var index = levelY * Width + levelX;
		Quadrant(values, Field, new TerrainRandom(RandomSeeds[index]), LevelChaos, LevelHeight * LevelChaos, 64, 64, 0, 0);
		foreach (var item in Overrides)
		{
			if (item.Name == MemberNames[index])
			{
				ApplyOverride(values, item.Samples);
				break;
			}
		}
		return values;
	}

	private static void ApplyOverride(double[] values, double[] samples)
	{
		for (var cellX = 0; cellX < 8; cellX++)
		{
			for (var cellY = 0; cellY < 8; cellY++)
			{
				var c00 = samples[cellY * Grid9 + cellX];
				var c01 = samples[(cellY + 1) * Grid9 + cellX];
				var c10 = samples[cellY * Grid9 + cellX + 1];
				var c11 = samples[(cellY + 1) * Grid9 + cellX + 1];
				var originX = cellX * 8;
				var originY = cellY * 8;
				var endX = originX + 8;
				var endY = originY + 8;
				if (cellX < 7)
					endX--;
				if (cellY < 7)
					endY--;
				if (c00 == c01 && c00 == c10 && c00 == c11)
				{
					for (var y = originY; y <= endY; y++)
						for (var x = originX; x <= endX; x++)
							values[y * Field + x] = c00;
					continue;
				}
				var r00 = c00 - values[originY * Field + originX];
				var r01 = c01 - values[(originY + 8) * Field + originX];
				var r10 = c10 - values[originY * Field + originX + 8];
				var r11 = c11 - values[(originY + 8) * Field + originX + 8];
				for (var y = originY; y <= endY; y++)
				{
					var offset = (double)(y - originY);
					var left = r00 + (r01 - r00) * offset / 8;
					var right = r10 + (r11 - r10) * offset / 8;
					for (var x = originX; x <= endX; x++)
						values[y * Field + x] += left + (right - left) * (x - originX) / 8;
				}
			}
		}
	}
}
