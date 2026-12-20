using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Imaging;

/// <summary>Draws one picture onto another with 16-bit intermediate precision; the target holds premultiplied pixels.</summary>
public static class Compositor
{
	/// <summary>Copies a part of a source onto a target rectangle, replacing what is there.</summary>
	public static void DrawSource(PixelImage target, RectI area, PixelImage source, PointI sourcePoint) => Draw(target, area, source, sourcePoint, false);

	/// <summary>Draws a part of a source over a target rectangle.</summary>
	public static void DrawOver(PixelImage target, RectI area, PixelImage source, PointI sourcePoint) => Draw(target, area, source, sourcePoint, true);

	/// <summary>Fills a rectangle with a colour, replacing what is there.</summary>
	public static void FillSource(PixelImage target, RectI area, Rgba color)
	{
		area = area.Intersect(target.Bounds);
		for (var y = area.Min.Y; y < area.Max.Y; y++)
			for (var x = area.Min.X; x < area.Max.X; x++)
				target.Set(x, y, color);
	}

	private static Rgba Straight(uint red, uint green, uint blue, uint alpha)
	{
		if (alpha == 0xffff)
			return new Rgba((byte)(red >> 8), (byte)(green >> 8), (byte)(blue >> 8), 0xff);
		if (alpha == 0)
			return default;
		return new Rgba((byte)(red * 0xffffu / alpha >> 8), (byte)(green * 0xffffu / alpha >> 8), (byte)(blue * 0xffffu / alpha >> 8), (byte)(alpha >> 8));
	}

	private static void Draw(PixelImage target, RectI area, PixelImage source, PointI sourcePoint, bool over)
	{
		var clipped = area.Intersect(target.Bounds);
		if (clipped.IsEmpty)
			return;
		var shift = new PointI(clipped.Min.X - area.Min.X, clipped.Min.Y - area.Min.Y);
		var start = sourcePoint + shift;
		for (var y = 0; y < clipped.Dy; y++)
		{
			for (var x = 0; x < clipped.Dx; x++)
			{
				var (red, green, blue, alpha) = source.At16(start.X + x, start.Y + y);
				var offset = ((clipped.Min.Y + y) * target.Width + clipped.Min.X + x) * 4;
				var pixels = target.Pixels;
				if (!target.Premultiplied)
				{
					var (destRed, destGreen, destBlue, destAlpha) = target.At16(clipped.Min.X + x, clipped.Min.Y + y);
					if (over)
					{
						var remain = 0xffffu - alpha;
						red += destRed * remain / 0xffffu;
						green += destGreen * remain / 0xffffu;
						blue += destBlue * remain / 0xffffu;
						alpha += destAlpha * remain / 0xffffu;
					}
					target.Set(clipped.Min.X + x, clipped.Min.Y + y, Straight(red, green, blue, alpha));
					continue;
				}
				if (!over)
				{
					pixels[offset] = (byte)(red >> 8);
					pixels[offset + 1] = (byte)(green >> 8);
					pixels[offset + 2] = (byte)(blue >> 8);
					pixels[offset + 3] = (byte)(alpha >> 8);
					continue;
				}
				const uint Full = 0xffff;
				var keep = (Full - alpha) * 0x101;
				pixels[offset] = (byte)((pixels[offset] * keep / Full + red) >> 8);
				pixels[offset + 1] = (byte)((pixels[offset + 1] * keep / Full + green) >> 8);
				pixels[offset + 2] = (byte)((pixels[offset + 2] * keep / Full + blue) >> 8);
				pixels[offset + 3] = (byte)((pixels[offset + 3] * keep / Full + alpha) >> 8);
			}
		}
	}
}
