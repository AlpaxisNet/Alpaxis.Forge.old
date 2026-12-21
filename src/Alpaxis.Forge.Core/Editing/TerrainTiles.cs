using System;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Editing;

/// <summary>Draws one member level of a map over its height field, with water and slope shading.</summary>
internal static class TerrainTiles
{
	private static readonly double[] Thresholds = [0, 3, 4, 5, 25, 55, 65];
	private static readonly int[][] Offsets = [[7, 8], [0, 0], [2, 0], [1, 0], [0, 2], [0, 1], [3, 0], [4, 2], [2, 2], [4, 0], [2, 1], [3, 2], [1, 2], [4, 1], [3, 1], [1, 1]];

	internal static int Word(int tile)
	{
		tile = Math.Max(0, tile);
		return tile % 128 / 16 * 512 + tile % 16 + tile / 128 * 16;
	}

	internal static int FloorEps(double value) => (int)Math.Floor(value + 0.0001);

	internal static (int X, int Y) Source(int word, (double NorthWest, double NorthEast, double SouthWest, double SouthEast) corners, int tileX, int tileY)
	{
		double[] heights = [corners.NorthWest, corners.NorthEast, corners.SouthWest, corners.SouthEast];
		var x = (((word >> 9) << 4) + (word & 15)) * 16;
		var y = (word >> 4 & 31) * 16;
		var matched = x != 0 || y != 0;
		var variant = false;
		for (var band = Thresholds.Length - 1; band >= 0 && !matched; band--)
		{
			var mask = 0;
			var bits = new[] { 8, 4, 2, 1 };
			for (var index = 0; index < 4; index++)
				if (heights[index] >= Thresholds[band])
					mask |= bits[index];
			if (mask > 14)
			{
				x = ((band + 1) >> 1) * 256;
				y = ((band + 1) & 1) * 256;
				matched = true;
				variant = true;
			}
			else if (mask != 0)
			{
				x = (band >> 1) * 256 + 128 + Offsets[mask][0] * 16;
				y = (band & 1) * 256 + Offsets[mask][1] * 16;
				matched = true;
			}
		}
		if (!matched || variant)
		{
			var sum = heights[0] + heights[1] + heights[2] + heights[3];
			var random = (int)Math.Floor(Math.Max(0, sum - Math.Floor(sum + 0.0001)) * 1000 + 0.0001) & 0xff;
			if (random < 0x3f)
			{
				x += ((random + 1) & 7) * 16;
				y += ((random + 1) >> 3) * 16;
			}
			else
			{
				x += (tileX & 3) << 4;
				y += 0x40 + (tileY & 3) * 16;
			}
		}
		return (x, y);
	}

	/// <summary>Draws the tiles of one member over the member's height field. The tileset must hold straight (not premultiplied) pixels.</summary>
	internal static (PixelImage Image, int Top) RenderMember(GMap map, PixelImage tileset, int[] tiles, int memberX, int memberY)
	{
		var (low, high) = map.Extents();
		var top = (int)Math.Ceiling(Math.Max(0, high) * 16);
		var size = LevelDocument.MemberSize;
		var width = size * 16;
		var height = size * 16 + top + (int)Math.Ceiling(Math.Max(0, -low) * 16) + 1;
		var output = new PixelImage(width, height);
		var tilesetWidth = tileset.Width;
		var tilesetHeight = tileset.Height;
		static byte Clamp(int value) => (byte)Math.Max(0, Math.Min(255, value));
		for (var tileY = 0; tileY < size; tileY++)
		{
			for (var tileX = 0; tileX < size; tileX++)
			{
				var tile = tiles[tileY * size + tileX];
				if (tile == -2)
					continue;
				var worldX = memberX * size + tileX;
				var worldY = memberY * size + tileY;
				var corners = map.Corners(memberX, memberY, tileX, tileY);
				var (sourceX, sourceY) = Source(Word(tile), corners, tileX, tileY);
				var waterX = sourceX & 0xff;
				var waterY = (sourceY & 0xff) + 0x30;
				var minimum = Math.Min(Math.Min(corners.NorthWest, corners.NorthEast), Math.Min(corners.SouthWest, corners.SouthEast));
				var maximum = Math.Max(Math.Max(corners.NorthWest, corners.NorthEast), Math.Max(corners.SouthWest, corners.SouthEast));
				var hasWater = minimum < 0;
				var allWater = maximum < 0;
				var va = FloorEps(corners.NorthWest * 384);
				var vb = FloorEps(corners.NorthEast * 384);
				var vc = FloorEps(corners.SouthWest * 384);
				var vd = FloorEps(corners.SouthEast * 384);
				int Gradient(int x0, int y0, int x1, int y1) => FloorEps((map.Sample(x1, y1) - map.Sample(x0, y0)) * 512);
				var g0 = Gradient(worldX, worldY - 1, worldX, worldY + 1);
				var g1 = Gradient(worldX + 1, worldY, worldX + 1, worldY + 2);
				var g2 = Gradient(worldX, worldY, worldX, worldY + 2);
				var g3 = Gradient(worldX + 1, worldY - 1, worldX + 1, worldY + 1);
				var originY = (double)(top + tileY * 16);
				var start = originY - corners.NorthWest * 16;
				var end = originY + 16 - corners.SouthWest * 16;
				for (var column = 0; column < 16; column++)
				{
					var first = Math.Max(0, FloorEps(start));
					var last = Math.Min(height, FloorEps(end));
					var step = 256;
					var span = end - start;
					if (span != 0)
						step = FloorEps(16 / span * 256);
					var accumulator = 0;
					if (start < 0)
						accumulator = FloorEps(-start) * step;
					for (var destinationY = first; destinationY < last; destinationY++)
					{
						var row = accumulator >> 8;
						if (row >= 0 && row < 16)
						{
							var left = va + (((vc - va) * row) >> 4);
							var right = vb + (((vd - vb) * row) >> 4);
							var plane = left + (((right - left) * column) >> 4);
							var water = hasWater && plane < 0;
							var gradientTop = g0 + (((g2 - g0) * row) >> 4);
							var gradientBottom = g3 + (((g1 - g3) * row) >> 4);
							var shade = Math.Max(0, Math.Min(0x3f, ((gradientTop + (((gradientBottom - gradientTop) * column) >> 4)) >> 4) + 0x20));
							var px = sourceX + column;
							var py = sourceY + row;
							if (water && !allWater)
							{
								px = waterX + column;
								py = waterY + row;
							}
							if (px >= 0 && py >= 0 && px < tilesetWidth && py < tilesetHeight)
							{
								var at = (py * tilesetWidth + px) * 4;
								int red = tileset.Pixels[at], green = tileset.Pixels[at + 1], blue = tileset.Pixels[at + 2];
								var destination = (destinationY * width + tileX * 16 + column) * 4;
								if (water)
								{
									var delta = -plane;
									var waterShade = 0xc0;
									if (delta < 0xc00)
										waterShade = (delta >> 4) & 0xff;
									if (delta < 0x180)
										waterShade = (delta >> 5) + waterShade - 0xc0;
									var tint = Clamp(0xf0 - waterShade);
									if (waterShade < -0xf)
										tint = 0xff;
									output.Pixels[destination] = Clamp(red - waterShade);
									output.Pixels[destination + 1] = Clamp(green - waterShade);
									output.Pixels[destination + 2] = tint;
								}
								else
								{
									output.Pixels[destination] = Clamp(red - shade);
									output.Pixels[destination + 1] = Clamp(green - shade);
									output.Pixels[destination + 2] = Clamp(blue - shade);
								}
								output.Pixels[destination + 3] = 0xff;
							}
						}
						accumulator += step;
					}
					start += corners.NorthWest - corners.NorthEast;
					end += corners.SouthWest - corners.SouthEast;
				}
			}
		}
		return (output, top);
	}
}
