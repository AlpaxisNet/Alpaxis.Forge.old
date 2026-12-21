using System;
using System.Collections.Generic;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

/// <summary>Named groups of tile stamps, read from the text of a tile object set.</summary>
public sealed class TileObjectLibrary
{
	private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

	/// <summary>The stamps by group name and object name.</summary>
	public Dictionary<string, Dictionary<string, TileObject>> Groups { get; } = [];

	/// <summary>The group names in file order.</summary>
	public List<string> GroupOrder { get; } = [];

	/// <summary>The object names of each group in file order.</summary>
	public Dictionary<string, List<string>> ObjectOrder { get; } = [];

	/// <summary>Reads a tile object set.</summary>
	public static TileObjectLibrary Parse(string text)
	{
		var library = new TileObjectLibrary();
		var group = "Standard";
		library.Groups[group] = [];
		library.GroupOrder.Add(group);
		TileObject? current = null;
		foreach (var raw in text.Split('\n'))
		{
			var line = raw.Trim();
			if (line.StartsWith("#GROUP ", StringComparison.Ordinal))
			{
				group = line[7..].Trim();
				if (!library.Groups.ContainsKey(group))
				{
					library.Groups[group] = [];
					library.GroupOrder.Add(group);
				}
			}
			else if (line.StartsWith("OBJECT ", StringComparison.Ordinal))
			{
				var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
				if (parts.Length < 4)
				{
					current = null;
					continue;
				}
				var name = string.Join(' ', parts[3..]);
				current = new TileObject { Width = GoNumber.Atoi(parts[1]), Height = GoNumber.Atoi(parts[2]) };
				if (!library.Groups[group].ContainsKey(name))
				{
					if (!library.ObjectOrder.TryGetValue(group, out var order))
						library.ObjectOrder[group] = order = [];
					order.Add(name);
				}
				library.Groups[group][name] = current;
			}
			else if (line == "OBJECTEND")
			{
				current = null;
			}
			else if (current is not null && line != "" && !line.StartsWith("GOBJSET", StringComparison.Ordinal))
			{
				var row = new List<int>(line.Length / 2);
				for (var index = 0; index + 1 < line.Length; index += 2)
					row.Add(Decode(line[index], line[index + 1]));
				current.Tiles.Add(row);
			}
		}
		return library;
	}

	/// <summary>Reads the tile object set bundled with the program.</summary>
	public static TileObjectLibrary? Builtin(AssetCatalog assets)
	{
		var data = assets.Read("tileobjects-default.js");
		if (data is null)
			return null;
		var text = ByteText.Decode(data);
		var first = text.IndexOf('`', StringComparison.Ordinal);
		var last = text.LastIndexOf('`');
		return first < 0 || last <= first ? new TileObjectLibrary() : Parse(text[(first + 1)..last]);
	}

	private static int Decode(char first, char second)
	{
		var high = first < 128 ? Alphabet.IndexOf(first) : -1;
		var low = second < 128 ? Alphabet.IndexOf(second) : -1;
		if (high < 0 || low < 0)
			return -1;
		var stored = high * 64 + low;
		if (stored == 2047)
			return -1;
		var strip = stored / 512;
		var within = stored % 512;
		return within / 16 * 128 + strip * 16 + within % 16;
	}
}
