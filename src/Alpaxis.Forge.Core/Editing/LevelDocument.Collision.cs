using System;
using System.Collections.Generic;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	/// <summary>The names of the collision types of the tile tables.</summary>
	public static IReadOnlyDictionary<int, string> TileTypeNames { get; } = new Dictionary<int, string> { [0] = "normal", [2] = "hurt", [3] = "chair", [4] = "bed_upper", [5] = "bed_lower", [6] = "swamp", [7] = "lava_swamp", [8] = "shallow_water", [9] = "hole_9", [10] = "hole_10", [11] = "water", [12] = "lava", [20] = "throw_through", [21] = "jumping", [22] = "blocking" };

	/// <summary>The collision type of a tile id in one of the tile type tables.</summary>
	public static int TileType(int id, int table)
	{
		if (table == 5)
			return 0;
		var tiles = table != 0 ? TileTypeTables.Table1 : TileTypeTables.Table0;
		return id < 0 || id >= tiles.Length ? 0 : tiles[id];
	}

	/// <summary>The tile type at a world pixel. Type 22 blocks movement, 20 is throw-through, 21 is jumpable and 0 is open.</summary>
	public int TileTypeAt(double worldX, double worldY)
	{
		if (Tileset is null)
			return 0;
		var tileX = (int)Math.Floor(worldX / 16);
		var tileY = (int)Math.Floor(worldY / 16);
		if (tileX < 0 || tileY < 0 || tileX >= Level.Width || tileY >= Level.Height)
			return 22;
		var perRow = Math.Max(1, Tileset.Width / 16);
		if (Level.TilesetType == 5)
			return 0;
		var table = Level.TilesetType != 0 ? TileTypeTables.Table1 : TileTypeTables.Table0;
		for (var layer = 0; layer < Level.Layers.Count; layer++)
		{
			var index = Level.GetTile(layer, tileX, tileY);
			if (index < 0)
				continue;
			var column = index % perRow;
			var row = index / perRow;
			var stored = column / 16 * 512 + column % 16 + row * 16;
			if (stored >= 0 && stored < table.Length && table[stored] != 0)
				return table[stored];
		}
		return 0;
	}

	/// <summary>Whether the player's collision box may occupy a point.</summary>
	public bool CanStandAt(double centerX, double centerY)
	{
		const double HalfWidth = 8.0;
		const double HalfHeight = 7.0;
		(double X, double Y)[] points =
		[
			(centerX - HalfWidth, centerY - HalfHeight), (centerX, centerY - HalfHeight), (centerX + HalfWidth, centerY - HalfHeight),
			(centerX - HalfWidth, centerY), (centerX + HalfWidth, centerY),
			(centerX - HalfWidth, centerY + HalfHeight), (centerX, centerY + HalfHeight), (centerX + HalfWidth, centerY + HalfHeight),
		];
		foreach (var (x, y) in points)
		{
			var type = TileTypeAt(x, y);
			if (type is 22 or 20)
				return false;
		}
		return true;
	}
}
