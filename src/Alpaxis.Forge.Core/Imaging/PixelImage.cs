using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Imaging;

/// <summary>A picture of 8-bit red, green, blue and alpha pixels, row by row.</summary>
public sealed class PixelImage
{
	/// <summary>Makes a transparent picture of a size.</summary>
	public PixelImage(int width, int height)
	{
		Width = Math.Max(0, width);
		Height = Math.Max(0, height);
		Pixels = new byte[Width * Height * 4];
	}

	/// <summary>Makes a picture from pixel bytes in red, green, blue, alpha order.</summary>
	public PixelImage(int width, int height, byte[] pixels, bool premultiplied)
	{
		if (pixels.Length != width * height * 4)
			throw new ArgumentException("The pixel data does not match the picture size.", nameof(pixels));
		Width = width;
		Height = height;
		Pixels = pixels;
		Premultiplied = premultiplied;
	}

	private static long nextId;

	/// <summary>A number that tells this picture from every other, for caches.</summary>
	public long Id { get; } = System.Threading.Interlocked.Increment(ref nextId);

	/// <summary>Whether the pixels never change, so that a drawing surface may keep an uploaded copy.</summary>
	public bool Retained { get; set; }

	/// <summary>Width in pixels.</summary>
	public int Width { get; }

	/// <summary>Height in pixels.</summary>
	public int Height { get; }

	/// <summary>The pixel bytes: red, green, blue, alpha for each pixel.</summary>
	public byte[] Pixels { get; }

	/// <summary>Whether the colour channels are already multiplied by the alpha.</summary>
	public bool Premultiplied { get; }

	/// <summary>The area the picture covers, from the origin.</summary>
	public RectI Bounds => RectI.From(0, 0, Width, Height);

	/// <summary>Reads a pixel as a colour that is not premultiplied; outside the picture is transparent.</summary>
	public Rgba At(int x, int y)
	{
		if (x < 0 || y < 0 || x >= Width || y >= Height)
			return default;
		var offset = (y * Width + x) * 4;
		var color = new Rgba(Pixels[offset], Pixels[offset + 1], Pixels[offset + 2], Pixels[offset + 3]);
		return Premultiplied ? Unpremultiply(color) : color;
	}

	/// <summary>Reads a pixel as 16-bit premultiplied channels; outside the picture is transparent.</summary>
	public (uint R, uint G, uint B, uint A) At16(int x, int y)
	{
		if (x < 0 || y < 0 || x >= Width || y >= Height)
			return default;
		var offset = (y * Width + x) * 4;
		uint red = Pixels[offset], green = Pixels[offset + 1], blue = Pixels[offset + 2], alpha = Pixels[offset + 3];
		red |= red << 8;
		green |= green << 8;
		blue |= blue << 8;
		alpha |= alpha << 8;
		if (!Premultiplied)
		{
			red = red * alpha / 0xffff;
			green = green * alpha / 0xffff;
			blue = blue * alpha / 0xffff;
		}
		return (red, green, blue, alpha);
	}

	/// <summary>Writes a pixel given as a colour that is not premultiplied; outside the picture nothing happens.</summary>
	public void Set(int x, int y, Rgba color)
	{
		if (x < 0 || y < 0 || x >= Width || y >= Height)
			return;
		var offset = (y * Width + x) * 4;
		if (Premultiplied)
			color = Premultiply(color);
		Pixels[offset] = color.R;
		Pixels[offset + 1] = color.G;
		Pixels[offset + 2] = color.B;
		Pixels[offset + 3] = color.A;
	}

	/// <summary>Makes an independent copy.</summary>
	public PixelImage Clone() => new(Width, Height, (byte[])Pixels.Clone(), Premultiplied);

	/// <summary>Converts a colour to premultiplied form with 16-bit intermediate precision.</summary>
	public static Rgba Premultiply(Rgba color)
	{
		var alpha = (uint)(color.A * 0x101);
		return new Rgba(Scale(color.R, alpha), Scale(color.G, alpha), Scale(color.B, alpha), color.A);
	}

	/// <summary>Converts a premultiplied colour back with 16-bit intermediate precision.</summary>
	public static Rgba Unpremultiply(Rgba color)
	{
		if (color.A == 0xff)
			return color;
		if (color.A == 0)
			return default;
		var alpha = (uint)(color.A * 0x101);
		return new Rgba(Divide(color.R, alpha), Divide(color.G, alpha), Divide(color.B, alpha), color.A);
	}

	private static byte Scale(byte channel, uint alpha) => (byte)(channel * 0x101 * alpha / 0xffff >> 8);

	private static byte Divide(byte channel, uint alpha) => (byte)((uint)(channel * 0x101) * 0xffffu / alpha >> 8);
}
