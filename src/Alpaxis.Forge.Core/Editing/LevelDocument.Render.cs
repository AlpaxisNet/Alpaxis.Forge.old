using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	private readonly Dictionary<int, PixelImage> _sheets = [];
	private PixelImage? _sheetSource;

	/// <summary>Fingerprints the visible tiles inside a tile rectangle.</summary>
	public ulong TileSum(RectI tiles)
	{
		var sum = 14695981039346656037UL;
		for (var layerIndex = 0; layerIndex < Level.Layers.Count; layerIndex++)
		{
			if (layerIndex < Visible.Length && !Visible[layerIndex])
				continue;
			sum = unchecked((sum ^ (ulong)(layerIndex + 1)) * 1099511628211UL);
			var layer = Level.Layers[layerIndex];
			for (var y = tiles.Min.Y; y < tiles.Max.Y; y++)
				for (var x = tiles.Min.X; x < tiles.Max.X; x++)
					sum = unchecked((sum ^ (uint)layer.Tiles[y * Level.Width + x]) * 1099511628211UL);
		}
		return sum;
	}

	/// <summary>Composites the visible tile layers inside a tile rectangle, shrunk by a detail factor.</summary>
	public PixelImage Bitmap(RectI tiles, int detail)
	{
		var size = 16 / detail;
		var image = new PixelImage(tiles.Dx * size, tiles.Dy * size, new byte[tiles.Dx * size * tiles.Dy * size * 4], true);
		if (Tileset is null)
			return image;
		var sheet = TileSheet(detail);
		var bounds = Tileset.Bounds;
		for (var layerIndex = 0; layerIndex < Level.Layers.Count; layerIndex++)
		{
			if (layerIndex < Visible.Length && !Visible[layerIndex])
				continue;
			var layer = Level.Layers[layerIndex];
			for (var y = tiles.Min.Y; y < tiles.Max.Y; y++)
			{
				for (var x = tiles.Min.X; x < tiles.Max.X; x++)
				{
					var index = layer.Tiles[y * Level.Width + x];
					if (index < 0)
					{
						if (layerIndex != 0)
							continue;
						index = 0;
					}
					var source = TileRect(index);
					if (source.Max.X > bounds.Max.X || source.Max.Y > bounds.Max.Y)
						continue;
					var at = new PointI((x - tiles.Min.X) * size, (y - tiles.Min.Y) * size);
					Compositor.DrawOver(image, RectI.From(at.X, at.Y, at.X + size, at.Y + size), sheet, new PointI((source.Min.X - bounds.Min.X) / detail, (source.Min.Y - bounds.Min.Y) / detail));
				}
			}
		}
		return image;
	}

	/// <summary>Renders one whole layer into a 64 pixel square preview.</summary>
	public PixelImage LayerThumb(int layer)
	{
		var image = new PixelImage(64, 64, new byte[64 * 64 * 4], true);
		Compositor.FillSource(image, image.Bounds, new Rgba(0x11, 0x11, 0x11));
		var width = Level.Width;
		var height = Level.Height;
		if (Tileset is null || layer < 0 || layer >= Level.Layers.Count || width <= 0 || height <= 0)
			return image;
		var scale = Math.Min(60.0 / (width * 16), 60.0 / (height * 16));
		var imageWidth = (int)(width * 16 * scale);
		var imageHeight = (int)(height * 16 * scale);
		var originX = (64 - imageWidth) / 2;
		var originY = (64 - imageHeight) / 2;
		var d = Math.Max(1, (int)Math.Ceiling(16 * scale));
		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < width; x++)
			{
				var index = Level.Layers[layer].Tiles[y * width + x];
				if (index < 0)
				{
					if (layer != 0)
						continue;
					index = 0;
				}
				var source = TileRect(index);
				if (!(source.Min.X >= 0 && source.Min.Y >= 0 && source.Max.X <= Tileset.Width && source.Max.Y <= Tileset.Height))
					continue;
				var at = new PointI(originX + (int)(x * 16 * scale), originY + (int)(y * 16 * scale));
				for (var py = 0; py < d; py++)
				{
					for (var px = 0; px < d; px++)
					{
						var (_, _, _, alpha) = Tileset.At16(source.Min.X + (2 * px + 1) * 8 / d, source.Min.Y + (2 * py + 1) * 8 / d);
						if (alpha != 0)
							image.Set(at.X + px, at.Y + py, Tileset.At(source.Min.X + (2 * px + 1) * 8 / d, source.Min.Y + (2 * py + 1) * 8 / d));
					}
				}
			}
		}
		var edge = new Rgba(0x44, 0x44, 0x44);
		foreach (var rect in new[] { RectI.From(originX - 1, originY - 1, originX + imageWidth + 1, originY), RectI.From(originX - 1, originY + imageHeight, originX + imageWidth + 1, originY + imageHeight + 1), RectI.From(originX - 1, originY, originX, originY + imageHeight), RectI.From(originX + imageWidth, originY, originX + imageWidth + 1, originY + imageHeight) })
			Compositor.FillSource(image, rect, edge);
		return image;
	}

	private PixelImage TileSheet(int detail)
	{
		if (!ReferenceEquals(_sheetSource, Tileset))
		{
			_sheets.Clear();
			_sheetSource = Tileset;
		}
		if (_sheets.TryGetValue(detail, out var cached))
			return cached;
		var bounds = Tileset!.Bounds;
		var sheet = new PixelImage(bounds.Dx / detail, bounds.Dy / detail, new byte[bounds.Dx / detail * (bounds.Dy / detail) * 4], true);
		if (detail == 1)
		{
			Compositor.DrawSource(sheet, sheet.Bounds, Tileset, bounds.Min);
		}
		else
		{
			var full = TileSheet(1);
			var scaled = Alpaxis.Forge.Assets.AssetCatalog.ScaleNearest(full, RectI.From(0, 0, sheet.Width * detail, sheet.Height * detail), sheet.Width, sheet.Height);
			Compositor.DrawSource(sheet, sheet.Bounds, scaled, scaled.Bounds.Min);
		}
		_sheets[detail] = sheet;
		return sheet;
	}
}
