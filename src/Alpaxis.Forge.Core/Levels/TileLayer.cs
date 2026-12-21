using System;

namespace Alpaxis.Forge.Levels;

/// <summary>One layer of tiles; a tile is an index into the tileset and -1 means empty.</summary>
public sealed class TileLayer
{
	/// <summary>The tile indices, row by row.</summary>
	public int[] Tiles { get; set; } = [];

	/// <summary>Whether the layer is drawn.</summary>
	public bool Visible { get; set; }

	/// <summary>Makes an independent copy.</summary>
	public TileLayer Clone() => new() { Tiles = (int[])Tiles.Clone(), Visible = Visible };
}
