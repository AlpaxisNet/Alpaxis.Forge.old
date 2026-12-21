using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>The legacy binary .graal and Zelda level formats.</summary>
public static class LegacyFormat
{
	/// <summary>The legacy chest item table.</summary>
	public static IReadOnlyList<string> ChestItems { get; } = ["greenrupee", "bluerupee", "redrupee", "bombs", "darts", "heart", "glove1", "bow", "bomb", "shield", "sword", "fullheart", "superbomb", "battleaxe", "goldenrupee", "mirrorshield", "glove2", "bow2", "lamp", "hammer", "magicwand"];

	/// <summary>Writes the legacy binary format, with the control-code run compression of the original editor.</summary>
	public static byte[] Encode(Level level, bool isZelda)
	{
		var header = isZelda ? "Z3-V1.04" : level.Heights is not null ? "GR-V1.04" : "GR-V1.03";
		var bits = isZelda ? 12 : 13;
		var output = new List<byte>(Encoding.ASCII.GetBytes(header));
		uint buffer = 0;
		var pending = 0;
		void Write(uint value)
		{
			buffer |= value << pending;
			pending += bits;
			while (pending >= 8)
			{
				output.Add((byte)buffer);
				buffer >>= 8;
				pending -= 8;
			}
		}
		var tiles = level.Layers[0].Tiles;
		for (var index = 0; index < 4096; index++)
			Write(index < tiles.Length && tiles[index] >= 0 ? Convert(tiles[index]) : 0);
		if (pending > 0)
			output.Add((byte)buffer);
		void Line(string text)
		{
			output.AddRange(ByteText.Encode(text));
			output.Add((byte)'\n');
		}
		foreach (var item in level.Objects)
			if (item.Type == LevelObjectKind.Link)
				Line(string.Create(CultureInfo.InvariantCulture, $"{(item.NextLevel == "" ? "-" : item.NextLevel)} {GoNumber.FormatCoordinate(item.X)} {GoNumber.FormatCoordinate(item.Y)} {item.Width} {item.Height} {(item.NextX == "" ? "0" : item.NextX)} {(item.NextY == "" ? "0" : item.NextY)}"));
		Line("#");
		foreach (var item in level.Objects)
		{
			if (item.Type != LevelObjectKind.Baddy)
				continue;
			output.Add(unchecked((byte)(long)item.X));
			output.Add(unchecked((byte)(long)item.Y));
			output.Add(unchecked((byte)item.BaddyType));
			Line(string.Join('\\', item.Verses));
		}
		output.AddRange([0xff, 0xff, 0xff]);
		Line("");
		if (!isZelda)
		{
			foreach (var item in level.Objects)
			{
				if (item.Type != LevelObjectKind.Npc)
					continue;
				output.Add(unchecked((byte)((long)item.X + 32)));
				output.Add(unchecked((byte)((long)item.Y + 32)));
				output.AddRange(ByteText.Encode(item.Image));
				if (item.Code != "")
				{
					output.Add((byte)'#');
					output.AddRange(ByteText.Encode(item.Code.Replace('\n', ByteText.Escape(0xa7))));
				}
				output.Add((byte)'\n');
			}
			Line("#");
			foreach (var item in level.Objects)
			{
				if (item.Type != LevelObjectKind.Chest)
					continue;
				output.Add(unchecked((byte)((long)item.X + 32)));
				output.Add(unchecked((byte)((long)item.Y + 32)));
				output.Add(unchecked((byte)(ChestIndex(item.ItemName) + 32)));
				output.Add(unchecked((byte)(item.SignIndex + 32)));
				output.Add((byte)'\n');
			}
			Line("#");
		}
		foreach (var item in level.Objects)
		{
			if (item.Type != LevelObjectKind.Sign)
				continue;
			output.Add(unchecked((byte)((long)item.X + 32)));
			output.Add(unchecked((byte)((long)item.Y + 32)));
			output.AddRange(SignText.Encode(item.Text));
			output.Add((byte)'\n');
		}
		if (level.Heights is not null)
		{
			Line("HEIGHTS");
			for (var row = 0; row < 9; row++)
			{
				var values = new string[9];
				for (var column = 0; column < 9; column++)
					values[column] = GoNumber.FormatCoordinate(level.Heights[row * 9 + column]);
				Line(string.Join(',', values));
			}
			Line("HEIGHTSEND");
		}
		return [.. output];
	}

	/// <summary>Parses a legacy binary .graal or Zelda level.</summary>
	public static Level Decode(byte[] data)
	{
		if (data.Length < 9)
			throw new LevelFormatException("level too short");
		var header = Encoding.Latin1.GetString(data, 0, 8);
		var isZelda = header.StartsWith("Z3", StringComparison.Ordinal);
		var isGraal = header.StartsWith("GR", StringComparison.Ordinal);
		if (!isZelda && !isGraal)
			throw new LevelFormatException($"unknown legacy level header \"{header}\"");
		var hasChests = header is "GR-V1.02" or "GR-V1.03" or "GR-V1.04";
		var bits = hasChests ? 13 : 12;
		var controlBit = bits == 13 ? 0x1000u : 0x800u;
		var level = Level.Create();
		level.SourceFormat = isZelda ? "zelda" : "graal";
		var position = 8;
		uint buffer = 0;
		var read = 0;
		var count = 1;
		var haveFirst = false;
		var first = 0;
		var doubleMode = false;
		var board = new List<int>(4096);
		while (board.Count < 4096 && position < data.Length)
		{
			while (read < bits && position < data.Length)
			{
				buffer += (uint)data[position] << read;
				position++;
				read += 8;
			}
			if (read < bits)
				break;
			var code = (int)(buffer & ((1u << bits) - 1));
			buffer >>= bits;
			read -= bits;
			if ((code & controlBit) != 0)
			{
				if ((code & 0x100) != 0)
					doubleMode = true;
				count = code & 0xFF;
				continue;
			}
			if (count == 1)
			{
				board.Add(ConvertBack(code));
			}
			else if (doubleMode)
			{
				if (!haveFirst)
				{
					first = code;
					haveFirst = true;
					continue;
				}
				for (var repeat = 0; repeat < count && board.Count < 4095; repeat++)
				{
					board.Add(ConvertBack(first));
					board.Add(ConvertBack(code));
				}
				haveFirst = false;
				doubleMode = false;
				count = 1;
			}
			else
			{
				for (var repeat = 0; repeat < count && board.Count < 4096; repeat++)
					board.Add(ConvertBack(code));
				count = 1;
			}
		}
		for (var index = 0; index < 4096; index++)
			level.Layers[0].Tiles[index] = index < board.Count ? board[index] : 0;
		byte[] ReadLine()
		{
			var start = position;
			while (position < data.Length && data[position] != '\n')
				position++;
			var end = position;
			if (position < data.Length)
				position++;
			if (end > start && data[end - 1] == '\r')
				end--;
			return data[start..end];
		}
		while (position < data.Length)
		{
			var line = ByteText.Decode(ReadLine());
			if (line.Trim() == "#")
				break;
			var parts = line.Split(' ');
			if (parts.Length < 7)
				continue;
			var firstNumber = 0;
			while (firstNumber < parts.Length && !NwFormat.IsNumber(parts[firstNumber]))
				firstNumber++;
			if (firstNumber + 3 >= parts.Length)
				continue;
			var next = string.Join(' ', parts[..firstNumber]);
			var link = new LevelObject { Type = LevelObjectKind.Link, NextLevel = next == "-" ? "" : next, X = GoNumber.ParseFloat(parts[firstNumber]), Y = GoNumber.ParseFloat(parts[firstNumber + 1]), Width = GoNumber.Atoi(parts[firstNumber + 2]), Height = GoNumber.Atoi(parts[firstNumber + 3]) };
			if (firstNumber + 4 < parts.Length)
				link.NextX = parts[firstNumber + 4];
			if (firstNumber + 5 < parts.Length)
				link.NextY = parts[firstNumber + 5];
			level.AddObject(link);
		}
		while (position + 2 < data.Length)
		{
			var x = unchecked((sbyte)data[position]);
			var y = unchecked((sbyte)data[position + 1]);
			var kind = unchecked((sbyte)data[position + 2]);
			position += 3;
			var verses = ReadLine();
			if (x == -1 && y == -1 && kind == -1)
				break;
			var baddy = new LevelObject { Type = LevelObjectKind.Baddy, X = x, Y = y, BaddyType = kind };
			var split = ByteText.Decode(verses).Split('\\');
			for (var verse = 0; verse < 3 && verse < split.Length; verse++)
				baddy.Verses[verse] = split[verse];
			level.AddObject(baddy);
		}
		if (isGraal)
		{
			while (position < data.Length)
			{
				var line = ReadLine();
				if (line.Length == 0 || ByteText.Decode(line).Trim() == "#")
					break;
				if (line.Length < 2)
					continue;
				var rest = line.AsSpan(2);
				var hash = rest.IndexOf((byte)'#');
				var npc = new LevelObject { Type = LevelObjectKind.Npc, X = unchecked((byte)(line[0] - 32)), Y = unchecked((byte)(line[1] - 32)) };
				if (hash >= 0)
				{
					npc.Image = ByteText.Decode(rest[..hash]);
					npc.Code = ByteText.Decode(rest[(hash + 1)..]).Replace(ByteText.Escape(0xa7), '\n');
				}
				else
				{
					npc.Image = ByteText.Decode(rest);
				}
				level.AddObject(npc);
			}
		}
		if (hasChests)
		{
			while (position < data.Length)
			{
				var line = ReadLine();
				if (line.Length == 0 || ByteText.Decode(line).Trim() == "#")
					break;
				if (line.Length < 4)
					continue;
				var item = unchecked((byte)(line[2] - 32));
				level.AddObject(new LevelObject { Type = LevelObjectKind.Chest, X = unchecked((byte)(line[0] - 32)), Y = unchecked((byte)(line[1] - 32)), ItemName = item < ChestItems.Count ? ChestItems[item] : "greenrupee", SignIndex = unchecked((byte)(line[3] - 32)) });
			}
		}
		while (position < data.Length)
		{
			var line = ReadLine();
			if (ByteText.Decode(line).Trim() == "HEIGHTS")
			{
				var heights = new double[81];
				var row = 0;
				while (position < data.Length && row < 9)
				{
					var values = NwFormat.SplitValues(ByteText.Decode(ReadLine()));
					if (values.Length > 0 && values[0] == "HEIGHTSEND")
						break;
					for (var column = 0; column < 9 && column < values.Length; column++)
						heights[row * 9 + column] = GoNumber.ParseFloat(values[column]);
					row++;
				}
				level.Heights = heights;
				break;
			}
			if (line.Length < 2)
				continue;
			level.AddObject(new LevelObject { Type = LevelObjectKind.Sign, X = unchecked((byte)(line[0] - 32)), Y = unchecked((byte)(line[1] - 32)), Text = SignText.Decode(line.AsSpan(2)) });
		}
		return level;
	}

	private static uint Convert(int tile)
	{
		if (tile < 0)
			tile = 0;
		var column = tile % Level.TilesPerRow;
		var row = tile / Level.TilesPerRow;
		return (uint)(column / 16 * 512 + column % 16 + row * 16);
	}

	private static int ConvertBack(int stored) => (stored >> 4) % 32 * Level.TilesPerRow + ((stored & 0xF) + 16 * ((stored >> 4) / 32));

	private static int ChestIndex(string name)
	{
		for (var index = 0; index < ChestItems.Count; index++)
			if (ChestItems[index] == name)
				return index;
		return 0;
	}
}
