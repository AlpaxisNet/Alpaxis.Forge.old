using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Gani;

/// <summary>Colour effects of sprites: tinting, adding and erasing.</summary>
public static class GaniEffects
{
	/// <summary>Computes the premultiplied red, green, blue and alpha a pixel contributes under an effect; the colours are in the range 0 to 255 times alpha.</summary>
	public static (double R, double G, double B, double A) Source(Rgba color, EffectKind kind, double[] tint)
	{
		var alpha = color.A / 255.0 * tint[3];
		if (kind == EffectKind.Erase)
			return (0, 0, 0, alpha);
		return (color.R * tint[0] * alpha, color.G * tint[1] * alpha, color.B * tint[2] * alpha, alpha);
	}

	/// <summary>Blends one pixel onto a premultiplied picture under an effect.</summary>
	public static void Composite(PixelImage image, int x, int y, Rgba color, EffectKind kind, double[] tint)
	{
		var (red, green, blue, alpha) = Source(color, kind, tint);
		var offset = (y * image.Width + x) * 4;
		var pixels = image.Pixels;
		double keep = kind == EffectKind.Add ? 1 : 1 - alpha;
		byte Mix(double source, byte destination) => (byte)Math.Min(255, source + destination * keep + 0.5);
		var resultAlpha = Mix(alpha * 255, pixels[offset + 3]);
		if (kind == EffectKind.Erase)
			resultAlpha = (byte)(pixels[offset + 3] * keep + 0.5);
		pixels[offset] = Mix(red, pixels[offset]);
		pixels[offset + 1] = Mix(green, pixels[offset + 1]);
		pixels[offset + 2] = Mix(blue, pixels[offset + 2]);
		pixels[offset + 3] = resultAlpha;
	}

	/// <summary>Makes the premultiplied crop of a picture under an effect; additive pixels carry no coverage so that they add to what is below.</summary>
	public static PixelImage EffectImage(PixelImage image, RectI source, EffectKind kind, double[] tint)
	{
		var output = new PixelImage(source.Dx, source.Dy, new byte[source.Dx * source.Dy * 4], true);
		for (var y = 0; y < source.Dy; y++)
		{
			for (var x = 0; x < source.Dx; x++)
			{
				var atX = source.Min.X + x;
				var atY = source.Min.Y + y;
				if (atX < 0 || atY < 0 || atX >= image.Width || atY >= image.Height)
					continue;
				var (red, green, blue, alpha) = Source(image.At(atX, atY), kind, tint);
				if (kind == EffectKind.Add)
					alpha = 0;
				var offset = (y * source.Dx + x) * 4;
				output.Pixels[offset] = (byte)(red + 0.5);
				output.Pixels[offset + 1] = (byte)(green + 0.5);
				output.Pixels[offset + 2] = (byte)(blue + 0.5);
				output.Pixels[offset + 3] = (byte)(alpha * 255 + 0.5);
			}
		}
		return output;
	}

	/// <summary>Recolours the player palette of a body picture crop with the given slot colours; a slot with alpha 0 is left alone.</summary>
	public static PixelImage RecolorBody(PixelImage image, RectI source, Rgba[] colors)
	{
		var width = source.Dx;
		var height = source.Dy;
		var output = new PixelImage(width, height, new byte[width * height * 4], true);
		(int R, int G, int B, int Slot)[] palette = [(255, 255, 255, 1), (255, 173, 107, 0), (255, 0, 0, 2), (206, 24, 41, 3), (0, 0, 255, 4)];
		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < width; x++)
			{
				var color = image.At(source.Min.X + x, source.Min.Y + y);
				if (color.A >= 10)
				{
					foreach (var entry in palette)
					{
						if (colors[entry.Slot].A == 0)
							continue;
						if (Math.Abs(color.R - entry.R) + Math.Abs(color.G - entry.G) + Math.Abs(color.B - entry.B) < 40)
						{
							color = color with { R = colors[entry.Slot].R, G = colors[entry.Slot].G, B = colors[entry.Slot].B };
							break;
						}
					}
				}
				output.Set(x, y, color);
			}
		}
		return output;
	}
}
