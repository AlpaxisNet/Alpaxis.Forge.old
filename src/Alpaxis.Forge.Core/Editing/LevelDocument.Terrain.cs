using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	private readonly Dictionary<int, TerrainMember> _terrainCache = [];
	private readonly int[] _terrainScratch = new int[MemberSize * MemberSize];
	private PixelImage? _terrainSource;
	private PixelImage? _terrainStraight;

	/// <summary>The map terrain when the open document has generated height data; otherwise null.</summary>
	public GMap? Terrain() => GMap is { HasTerrain: true } map && map.Ready ? map : null;

	/// <summary>Empties a selected cell, leaving a hole in the terrain surface.</summary>
	public void ClearTile(int x, int y, int fill)
	{
		if (Terrain() is not null && x >= 0 && y >= 0 && x < Level.Width && y < Level.Height)
		{
			Holes.Add(y * Level.Width + x);
			if (Layer == 0)
				return;
		}
		Level.SetTile(Layer, x, y, fill);
	}

	/// <summary>Writes a stamped tile; on terrain it always lands on the ground layer.</summary>
	public void PlaceTile(int x, int y, int tile)
	{
		var layer = Layer;
		if (Terrain() is not null)
		{
			layer = 0;
			if (tile >= 0)
				Holes.Remove(y * Level.Width + x);
		}
		Level.SetTile(layer, x, y, tile);
	}

	/// <summary>Draws one member of the terrain, or returns the one drawn before when nothing changed.</summary>
	public TerrainMember MemberTerrain(GMap map, int memberX, int memberY)
	{
		var tiles = _terrainScratch;
		var layer = Level.Layers[0].Tiles;
		for (var tileY = 0; tileY < MemberSize; tileY++)
		{
			for (var tileX = 0; tileX < MemberSize; tileX++)
			{
				var x = memberX * MemberSize + tileX;
				var y = memberY * MemberSize + tileY;
				var tile = -2;
				var at = y * Level.Width + x;
				if (x < Level.Width && y < Level.Height && !Holes.Contains(at))
					tile = Math.Max(0, layer[at]);
				tiles[tileY * MemberSize + tileX] = tile;
			}
		}
		var key = memberY * map.Width + memberX;
		var field = map.FieldOf(memberX, memberY);
		if (_terrainCache.TryGetValue(key, out var cached) && ReferenceEquals(cached.Field, field) && ReferenceEquals(cached.Tileset, Tileset) && cached.Tiles.AsSpan().SequenceEqual(tiles))
			return cached;
		tiles = (int[])tiles.Clone();
		var (image, top) = TerrainTiles.RenderMember(map, StraightTileset(), tiles, memberX, memberY);
		image.Retained = true;
		var member = new TerrainMember(field, Tileset, tiles, image, top);
		_terrainCache[key] = member;
		return member;
	}

	private PixelImage StraightTileset()
	{
		if (!ReferenceEquals(_terrainSource, Tileset) || _terrainStraight is null)
		{
			var source = Tileset!;
			var straight = new PixelImage(source.Width, source.Height);
			for (var y = 0; y < source.Height; y++)
				for (var x = 0; x < source.Width; x++)
					straight.Set(x, y, source.At(x, y));
			_terrainStraight = straight;
			_terrainSource = Tileset;
		}
		return _terrainStraight;
	}

	/// <summary>The drawn tiles of one member of the terrain.</summary>
	/// <param name="Field">The height field the picture was made from.</param>
	/// <param name="Tileset">The tileset it was made from.</param>
	/// <param name="Tiles">The tiles it shows; -2 is a hole.</param>
	/// <param name="Image">The picture.</param>
	/// <param name="Top">How many pixels of the picture lie above the member's own area.</param>
	public sealed record TerrainMember(object Field, PixelImage? Tileset, int[] Tiles, PixelImage Image, int Top);
}
