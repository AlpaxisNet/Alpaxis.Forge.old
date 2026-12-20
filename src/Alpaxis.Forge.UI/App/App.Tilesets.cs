using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] BundledTilesets = ["pics1.png", "picso.png", "picso2-sky.png", "zlttp_tiles_lightworld_day.png"];
	private const string TilesetStore = "tilesets.json";
	private Dictionary<string, byte[]>? _tilesets;

	/// <summary>The tileset names in the order the user chose.</summary>
	public List<string> TilesetOrder { get; set; } = [];

	private void EnsureTilesets()
	{
		if (_tilesets is not null)
			return;
		_tilesets = [];
		if (Host.ReadStore(TilesetStore) is { Length: > 0 } stored)
		{
			try
			{
				_tilesets = JsonSerializer.Deserialize(stored, ForgeJson.Default.DictionaryStringByteArray) ?? [];
			}
			catch (JsonException)
			{
				_tilesets = [];
			}
		}
		foreach (var (name, data) in _tilesets)
			Assets.SetCustomImage(name, data);
	}

	private List<string> CustomTilesetNames()
	{
		EnsureTilesets();
		return [.. _tilesets!.Keys.OrderBy(name => name.ToLowerInvariant(), StringComparer.Ordinal)];
	}

	/// <summary>The names of all tilesets: bundled and custom, in the chosen order.</summary>
	public List<string> TilesetNames()
	{
		var names = new List<string>(BundledTilesets);
		names.AddRange(CustomTilesetNames());
		int Rank(string name)
		{
			var index = TilesetOrder.IndexOf(name);
			return index >= 0 ? index : TilesetOrder.Count;
		}
		return [.. names.OrderBy(Rank)];
	}

	/// <summary>Remembers a custom tileset picture, or forgets it when the content is null; returns whether the list was stored.</summary>
	public bool SetTileset(string name, byte[]? content)
	{
		EnsureTilesets();
		if (content is null)
			_tilesets!.Remove(name);
		else
			_tilesets![name] = content;
		Assets.SetCustomImage(name, content);
		return Host.WriteStore(TilesetStore, JsonSerializer.SerializeToUtf8Bytes(_tilesets, ForgeJson.Default.DictionaryStringByteArray));
	}
}
