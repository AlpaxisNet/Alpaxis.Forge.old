using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>The GLEVNW01 text level format.</summary>
public static class NwFormat
{
	private const string Base64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

	/// <summary>Converts a tile number as stored in board data to a tileset index.</summary>
	public static int NwTile(int stored) => (stored >> 4) % 32 * Level.TilesPerRow + (stored & 0xF) + 16 * ((stored >> 4) / 32);

	/// <summary>Writes a tileset index as the two characters of board data.</summary>
	public static string EncodeTile(int index)
	{
		if (index < 0)
			index = 0;
		var column = index % Level.TilesPerRow;
		var row = index / Level.TilesPerRow;
		var stored = column / 16 * 512 + column % 16 + row * 16;
		return new string([Base64[(stored >> 6) & 63], Base64[stored & 63]]);
	}

	/// <summary>Reads two characters of board data; false when either is outside the alphabet.</summary>
	public static bool TryDecodeTile(string pair, out int index)
	{
		index = 0;
		if (pair.Length < 2)
			return false;
		var high = pair[0] < 128 ? Base64.IndexOf(pair[0]) : -1;
		var low = pair[1] < 128 ? Base64.IndexOf(pair[1]) : -1;
		if (high < 0 || low < 0)
			return false;
		index = NwTile((high << 6) + low);
		return true;
	}

	/// <summary>Serialises a level in the GLEVNW01 format.</summary>
	public static byte[] Encode(Level level)
	{
		var text = new StringBuilder("GLEVNW01\n");
		for (var layerIndex = 0; layerIndex < level.Layers.Count; layerIndex++)
		{
			var layer = level.Layers[layerIndex];
			if (layerIndex > 0 && Array.TrueForAll(layer.Tiles, tile => tile < 0))
				continue;
			for (var row = 0; row < level.Height; row++)
			{
				if (layerIndex == 0)
				{
					text.Append(CultureInfo.InvariantCulture, $"BOARD 0 {row} {level.Width} 0 ");
					for (var column = 0; column < level.Width; column++)
						text.Append(EncodeTile(layer.Tiles[row * level.Width + column]));
					text.Append('\n');
					continue;
				}
				var start = 0;
				while (start < level.Width)
				{
					if (layer.Tiles[row * level.Width + start] < 0)
					{
						start++;
						continue;
					}
					var end = start;
					while (end < level.Width && layer.Tiles[row * level.Width + end] >= 0)
						end++;
					text.Append(CultureInfo.InvariantCulture, $"BOARD {start} {row} {end - start} {layerIndex} ");
					for (var column = start; column < end; column++)
						text.Append(EncodeTile(layer.Tiles[row * level.Width + column]));
					text.Append('\n');
					start = end;
				}
			}
			text.Append('\n');
		}
		foreach (var item in level.Objects)
			AppendObject(text, item);
		if (level.TilesetName != "")
		{
			text.Append("TILESET ").Append(level.TilesetName);
			if (level.TilesetType != 0)
				text.Append(CultureInfo.InvariantCulture, $" {level.TilesetType}");
			text.Append('\n');
		}
		if (level.Heights is not null)
		{
			text.Append("HEIGHTS\n");
			for (var row = 0; row < 9; row++)
			{
				for (var column = 0; column < 9; column++)
				{
					if (column > 0)
						text.Append(',');
					var height = level.Heights[row * 9 + column];
					text.Append(Math.Abs(height) < 0.0001 ? "0" : GoNumber.FormatPlain(height));
				}
				text.Append('\n');
			}
			text.Append("HEIGHTSEND\n");
		}
		return ByteText.Encode(text.ToString());
	}

	/// <summary>Parses a GLEVNW01 text level.</summary>
	public static Level Decode(ReadOnlySpan<byte> data)
	{
		var lines = SplitLines(ByteText.Decode(data));
		if (lines.Count == 0 || lines[0].Trim() != "GLEVNW01")
			throw new LevelFormatException("not a GLEVNW01 level");
		var level = Level.Create();
		for (var index = 1; index < lines.Count; index++)
		{
			var line = lines[index];
			if (line == "")
				continue;
			var words = line.Split(' ');
			switch (words[0])
			{
				case "BOARD":
					ReadBoard(level, words);
					break;
				case "TILESET":
					if (words.Length >= 2)
					{
						level.TilesetName = words[1];
						level.TilesetType = words.Length >= 3 ? GoNumber.Atoi(words[2]) : 0;
					}
					break;
				case "CHEST":
					if (words.Length >= 5)
					{
						var chest = new LevelObject { X = GoNumber.Atoi(words[1]), Y = GoNumber.Atoi(words[2]), Type = LevelObjectKind.Chest, ItemName = words[3], SignIndex = GoNumber.Atoi(words[4]) };
						if (words.Length > 5)
							chest.LayerIndex = GoNumber.Atoi(words[5]);
						level.AddObject(chest);
					}
					break;
				case "BADDY":
					if (words.Length >= 4)
					{
						var baddy = new LevelObject { X = GoNumber.Atoi(words[1]), Y = GoNumber.Atoi(words[2]), Type = LevelObjectKind.Baddy, BaddyType = GoNumber.Atoi(words[3]) };
						if (words.Length > 4)
							baddy.LayerIndex = GoNumber.Atoi(words[4]);
						var verses = new List<string>();
						for (index++; index < lines.Count && lines[index] != "BADDYEND"; index++)
							verses.Add(lines[index]);
						for (var verse = 0; verse < 3 && verse < verses.Count; verse++)
							baddy.Verses[verse] = verses[verse];
						level.AddObject(baddy);
					}
					break;
				case "SIGN":
					if (words.Length >= 3)
					{
						var sign = new LevelObject { X = GoNumber.Atoi(words[1]), Y = GoNumber.Atoi(words[2]), Type = LevelObjectKind.Sign };
						if (words.Length > 3)
							sign.LayerIndex = GoNumber.Atoi(words[3]);
						var text = new StringBuilder();
						for (index++; index < lines.Count && lines[index] != "SIGNEND"; index++)
							text.Append(lines[index]).Append('\n');
						sign.Text = text.ToString();
						level.AddObject(sign);
					}
					break;
				case "LINK":
					ReadLink(level, words);
					break;
				case "NPC":
					if (words.Length >= 4)
					{
						var npc = new LevelObject { Type = LevelObjectKind.Npc, Image = words[1], X = GoNumber.ParseFloat(words[2]), Y = GoNumber.ParseFloat(words[3]) };
						if (npc.Image == "-")
							npc.Image = "";
						if (words.Length > 4)
							npc.LayerIndex = GoNumber.Atoi(words[4]);
						var code = new StringBuilder();
						for (index++; index < lines.Count && lines[index] != "NPCEND"; index++)
							code.Append(lines[index]).Append('\n');
						npc.Code = code.ToString().TrimEnd('\n');
						level.AddObject(npc);
					}
					break;
				case "HEIGHTS":
					var heights = new double[81];
					var heightRow = 0;
					for (index++; index < lines.Count && lines[index].Trim() != "HEIGHTSEND" && heightRow < 9; index++)
					{
						var values = SplitValues(lines[index]);
						for (var column = 0; column < 9 && column < values.Length; column++)
							heights[heightRow * 9 + column] = GoNumber.ParseFloat(values[column]);
						heightRow++;
					}
					level.Heights = heights;
					break;
			}
		}
		return level;
	}

	internal static string[] SplitValues(string text) => text.Replace(',', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

	internal static bool IsNumber(string text) => GoNumber.TryParseFloat(text.Trim(), out _);

	private static List<string> SplitLines(string text)
	{
		var lines = new List<string>(text.Split('\n'));
		if (lines[^1] == "")
			lines.RemoveAt(lines.Count - 1);
		for (var index = 0; index < lines.Count; index++)
			lines[index] = lines[index].TrimEnd('\r');
		return lines;
	}

	private static void ReadBoard(Level level, string[] words)
	{
		if (words.Length < 6)
			return;
		var startX = GoNumber.Atoi(words[1]);
		var row = GoNumber.Atoi(words[2]);
		var width = GoNumber.Atoi(words[3]);
		var layer = GoNumber.Atoi(words[4]);
		if (layer < 0)
			return;
		level.EnsureLayer(layer);
		var data = words[5];
		for (var offset = 0; offset < width && offset * 2 + 1 < data.Length; offset++)
		{
			var pair = data.Substring(offset * 2, 2);
			if (pair == "//" && layer > 0)
				continue;
			if (TryDecodeTile(pair, out var tile))
				level.SetTile(layer, startX + offset, row, tile);
		}
	}

	private static void ReadLink(Level level, string[] words)
	{
		if (words.Length < 8)
			return;
		var first = 1;
		while (first < words.Length && !IsNumber(words[first]))
			first++;
		if (first + 3 >= words.Length)
			return;
		var next = string.Join(' ', words[1..first]);
		var link = new LevelObject
		{
			Type = LevelObjectKind.Link,
			NextLevel = next == "-" ? "" : next,
			X = GoNumber.ParseFloat(words[first]),
			Y = GoNumber.ParseFloat(words[first + 1]),
			Width = GoNumber.Atoi(words[first + 2]),
			Height = GoNumber.Atoi(words[first + 3]),
		};
		if (first + 4 < words.Length)
			link.NextX = words[first + 4];
		if (first + 5 < words.Length)
			link.NextY = words[first + 5];
		if (first + 6 < words.Length)
			link.NextLayer = GoNumber.Atoi(words[first + 6]);
		if (first + 7 < words.Length)
			link.LayerIndex = GoNumber.Atoi(words[first + 7]);
		level.AddObject(link);
	}

	private static void AppendLayer(StringBuilder text, LevelObject item)
	{
		if (item.LayerIndex != 0)
			text.Append(CultureInfo.InvariantCulture, $" {item.LayerIndex}");
		text.Append('\n');
	}

	private static void AppendObject(StringBuilder text, LevelObject item)
	{
		var x = GoNumber.FormatCoordinate(item.X);
		var y = GoNumber.FormatCoordinate(item.Y);
		switch (item.Type)
		{
			case LevelObjectKind.Link:
				text.Append(CultureInfo.InvariantCulture, $"LINK {(item.NextLevel == "" ? "-" : item.NextLevel)} {x} {y} {item.Width} {item.Height} {(item.NextX == "" ? "0" : item.NextX)} {(item.NextY == "" ? "0" : item.NextY)}");
				if (item.NextLayer != 0 || item.LayerIndex != 0)
					text.Append(CultureInfo.InvariantCulture, $" {item.NextLayer} {item.LayerIndex}");
				text.Append('\n');
				break;
			case LevelObjectKind.Sign:
				text.Append($"SIGN {x} {y}");
				AppendLayer(text, item);
				text.Append(item.Text.EndsWith('\n') ? item.Text[..^1] : item.Text).Append("\nSIGNEND\n\n");
				break;
			case LevelObjectKind.Chest:
				text.Append(CultureInfo.InvariantCulture, $"CHEST {x} {y} {(item.ItemName == "" ? "greenrupee" : item.ItemName)} {item.SignIndex}");
				AppendLayer(text, item);
				break;
			case LevelObjectKind.Baddy:
				text.Append(CultureInfo.InvariantCulture, $"BADDY {x} {y} {item.BaddyType}");
				AppendLayer(text, item);
				for (var verse = 0; verse < 3; verse++)
					text.Append(item.Verses[verse]).Append('\n');
				text.Append("BADDYEND\n\n");
				break;
			case LevelObjectKind.Npc:
				text.Append($"NPC {(item.Image == "" ? "-" : item.Image)} {x} {y}");
				AppendLayer(text, item);
				var code = item.Code.TrimEnd('\n');
				if (code != "")
					text.Append(code).Append('\n');
				text.Append("NPCEND\n\n");
				break;
		}
	}
}
