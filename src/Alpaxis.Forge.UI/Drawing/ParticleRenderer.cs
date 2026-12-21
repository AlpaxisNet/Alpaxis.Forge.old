using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Particles;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.Drawing;

/// <summary>Paints a particle system into a picture of premultiplied red, green, blue and alpha bytes.</summary>
/// <remarks>The pixels are read and written as little-endian 32-bit words, as every supported platform stores them.</remarks>
public sealed partial class ParticleRenderer
{
	private const int CacheLimit = 512;
	private const int TexelLimit = 2048;

	private readonly AssetCatalog _assets;
	private readonly GaniRenderer _gani;
	private readonly Func<ParticleTemplate, PixelImage?> _textMask;
	private readonly Dictionary<string, Animated?> _animations = [];
	private readonly Dictionary<Tint, Texture> _tinted = [];
	private readonly Dictionary<(Texture Texture, uint Scale), uint[]> _texels = [];
	private readonly Dictionary<string, Animation?> _ganis = [];
	private readonly Dictionary<string, GaniFrame> _ganiFrames = [];

	/// <summary>Makes a renderer with empty caches.</summary>
	/// <param name="assets">Where particle pictures and animations are found.</param>
	/// <param name="gani">Draws the frames of animation particles.</param>
	/// <param name="textMask">Gives the white coverage mask of the text of a particle in its font and style; null when there is none.</param>
	public ParticleRenderer(AssetCatalog assets, GaniRenderer gani, Func<ParticleTemplate, PixelImage?> textMask)
	{
		_assets = assets;
		_gani = gani;
		_textMask = textMask;
	}

	private sealed class Animated
	{
		public required PixelImage[] Frames { get; init; }

		public required int[] Ends { get; init; }
	}

	private readonly record struct Tint(string Name, int R, int G, int B, int A);

	private sealed class Texture(int width, int height, byte[] pixels)
	{
		public int Width { get; } = width;

		public int Height { get; } = height;

		public byte[] Pixels { get; } = pixels;

		private uint[]? _words;

		public uint[] Words => _words ??= MemoryMarshal.Cast<byte, uint>(Pixels.AsSpan()).ToArray();
	}

	private readonly record struct GaniFrame(PixelImage? Image, RectI Box);

	/// <summary>A part of a picture, in the picture's own pixels.</summary>
	private readonly record struct Source(PixelImage Image, RectI Area)
	{
		public int Width => Area.Dx;

		public int Height => Area.Dy;
	}

	/// <summary>The pair of texels along one axis that a pixel samples, with the second one's weight out of 256.</summary>
	private readonly record struct Pair(int I, int J, uint T);

	/// <summary>Limits a value to the range from 0 to 1.</summary>
	public static double Clamp01(double value) => value < 0 ? 0 : value > 1 ? 1 : value;

	/// <summary>Decodes the frames of an animated particle picture, turning its dark pixels into transparency; null when it has none.</summary>
	private static Animated? Animate(GifAnimation? gif)
	{
		if (gif is null || gif.Frames.Count == 0)
			return null;
		var frames = new PixelImage[gif.Frames.Count];
		var ends = new int[gif.Frames.Count];
		var elapsed = 0;
		for (var i = 0; i < frames.Length; i++)
		{
			var frame = gif.Frames[i];
			var shown = new PixelImage(frame.Width, frame.Height, new byte[frame.Width * frame.Height * 4], true);
			for (var y = 0; y < frame.Height; y++)
			{
				for (var x = 0; x < frame.Width; x++)
				{
					var c = frame.At(x, y);
					double bright = Math.Max(c.R, Math.Max(c.G, c.B));
					if (c.A == 0 || bright < 24)
						continue;
					var white = Math.Max(0, Math.Min(0.65, (bright - 80) / 175));
					byte Lift(byte v) => (byte)Math.Round(v + (255 - v) * white, MidpointRounding.AwayFromZero);
					var alpha = (byte)Math.Round(Math.Pow(Math.Max(0, Math.Min(1, (bright - 32) / 160)), 1.35) * 255, MidpointRounding.AwayFromZero);
					shown.Set(x, y, new Theme.Rgba(Lift(c.R), Lift(c.G), Lift(c.B), alpha));
				}
			}
			var delay = i < gif.Delays.Count && gif.Delays[i] > 0 ? gif.Delays[i] : 100;
			elapsed += Math.Max(1000 / 30, delay);
			frames[i] = shown;
			ends[i] = elapsed;
		}
		return new Animated { Frames = frames, Ends = ends };
	}

	/// <summary>Finds the picture of a particle: the frame an animated picture shows now, or a still one; null when it is not found.</summary>
	private PixelImage? FindImage(string name)
	{
		if (name == "")
			return null;
		var gifName = name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
		if (_animations.TryGetValue(name, out var anim) && anim is not null)
		{
			var at = (int)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % anim.Ends[^1]);
			for (var i = 0; i < anim.Ends.Length; i++)
			{
				if (at < anim.Ends[i])
					return anim.Frames[i];
			}
			return anim.Frames[^1];
		}
		foreach (var candidate in new[] { "images/particleemu/" + name, "images/" + name, name })
		{
			if (gifName && !_animations.ContainsKey(name) && Animate(_assets.Gif(candidate)) is { } made)
			{
				_animations[name] = made;
				return made.Frames[0];
			}
			if (_assets.Image(candidate) is { } image)
				return image;
		}
		return null;
	}

	/// <summary>Tells whether a point lies inside a polygon given in tiles.</summary>
	private static bool InsidePolygon(double[] points, double x, double y)
	{
		var inside = false;
		for (int i = 0, j = points.Length / 2 - 1; i < points.Length / 2; j = i, i++)
		{
			double ax = points[i * 2] * 16, ay = points[i * 2 + 1] * 16, bx = points[j * 2] * 16, by = points[j * 2 + 1] * 16;
			if ((ay > y) != (by > y) && x < (bx - ax) * (y - ay) / (by - ay) + ax)
				inside = !inside;
		}
		return inside;
	}

	/// <summary>Multiplies the channels of a part of a picture by colour factors and makes premultiplied pixels of them.</summary>
	private Texture Tinted(Source source, string name, double r, double g, double b, double a)
	{
		r = Clamp01(r);
		g = Clamp01(g);
		b = Clamp01(b);
		a = Clamp01(a);
		static int Hundredths(double v) => (int)Math.Round(v * 100, MidpointRounding.AwayFromZero);
		var key = new Tint(name, Hundredths(r), Hundredths(g), Hundredths(b), Hundredths(a));
		if (_tinted.TryGetValue(key, out var cached))
			return cached;
		int width = source.Width, height = source.Height;
		var pixels = new byte[width * height * 4];
		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < width; x++)
			{
				var c = source.Image.At(source.Area.Min.X + x, source.Area.Min.Y + y);
				var p = PixelImage.Premultiply(new Theme.Rgba((byte)(c.R * r), (byte)(c.G * g), (byte)(c.B * b), (byte)(c.A * a)));
				var at = (y * width + x) * 4;
				pixels[at] = p.R;
				pixels[at + 1] = p.G;
				pixels[at + 2] = p.B;
				pixels[at + 3] = p.A;
			}
		}
		if (_tinted.Count > CacheLimit)
			_tinted.Clear();
		return _tinted[key] = new Texture(width, height, pixels);
	}

	/// <summary>The texels of a texture with every channel scaled to an opacity out of 255.</summary>
	private uint[] Texels(Texture texture, uint scale)
	{
		if (_texels.TryGetValue((texture, scale), out var cached))
			return cached;
		var texels = new uint[texture.Width * texture.Height];
		for (var i = 0; i < texels.Length; i++)
		{
			var p = texture.Pixels.AsSpan(i * 4, 4);
			texels[i] = (uint)((byte)(p[0] * scale / 255) | (byte)(p[1] * scale / 255) << 8 | (byte)(p[2] * scale / 255) << 16 | (byte)(p[3] * scale / 255) << 24);
		}
		if (_texels.Count > TexelLimit)
			_texels.Clear();
		return _texels[(texture, scale)] = texels;
	}

	private static bool Enlarged(double zx, double zy) => Math.Abs(zx) > 1 || Math.Abs(zy) > 1;

	private static Pair Axis(double position, int size, bool smooth)
	{
		if (!smooth)
		{
			var i = Math.Min((int)position, size - 1);
			return new Pair(i, i, 0);
		}
		position -= 0.5;
		var floor = (int)Math.Floor(position);
		return new Pair(Math.Max(0, Math.Min(floor, size - 1)), Math.Max(0, Math.Min(floor + 1, size - 1)), (uint)((position - floor) * 256));
	}

	/// <summary>Blends two packed premultiplied pixels, t out of 256 towards the second.</summary>
	private static uint Lerp(uint a, uint b, uint t)
	{
		var low = (((a & 0x00ff00ff) * (256 - t) + (b & 0x00ff00ff) * t) >> 8) & 0x00ff00ff;
		return low | (((a >> 8 & 0x00ff00ff) * (256 - t) + (b >> 8 & 0x00ff00ff) * t) & 0xff00ff00);
	}

	private static uint SampleWords(uint[] words, int width, int height, double u, double v, bool smooth)
	{
		var a = Axis(u, width, smooth);
		var b = Axis(v, height, smooth);
		if (!smooth)
			return words[b.I * width + a.I];
		return Lerp(Lerp(words[b.I * width + a.I], words[b.I * width + a.J], a.T), Lerp(words[b.J * width + a.I], words[b.J * width + a.J], a.T), b.T);
	}

	private static uint Sample(double u, double v, int width, int height, bool smooth, Func<int, int, uint> at)
	{
		var a = Axis(u, width, smooth);
		var b = Axis(v, height, smooth);
		if (!smooth)
			return at(a.I, b.I);
		return Lerp(Lerp(at(a.I, b.I), at(a.J, b.I), a.T), Lerp(at(a.I, b.J), at(a.J, b.J), a.T), b.T);
	}

	/// <summary>Blends a premultiplied pixel over another by the particle's blend mode.</summary>
	private static void BlendPixel(Span<byte> dst, uint r, uint g, uint b, uint a, double mode)
	{
		int sa = (int)a, da = dst[3], keep = 255 - sa;
		if (mode == 2)
		{
			dst[0] = (byte)Math.Min(((int)r * (255 - da) + dst[0] * keep + (int)r * dst[0]) / 255, 255);
			dst[1] = (byte)Math.Min(((int)g * (255 - da) + dst[1] * keep + (int)g * dst[1]) / 255, 255);
			dst[2] = (byte)Math.Min(((int)b * (255 - da) + dst[2] * keep + (int)b * dst[2]) / 255, 255);
		}
		else
		{
			dst[0] = (byte)Math.Min((int)r + dst[0] * keep / 255, 255);
			dst[1] = (byte)Math.Min((int)g + dst[1] * keep / 255, 255);
			dst[2] = (byte)Math.Min((int)b + dst[2] * keep / 255, 255);
		}
		dst[3] = (byte)Math.Min(sa + da * keep / 255, 255);
	}

	/// <summary>Renders the frame an animation particle shows at its age, with the box it covers around the particle.</summary>
	private (GaniFrame Frame, string Key) GaniAt(string name, int dir, double age)
	{
		if (!name.EndsWith(".gani", StringComparison.OrdinalIgnoreCase))
			name += ".gani";
		if (!_ganis.TryGetValue(name, out var an))
		{
			foreach (var path in new[] { "ganis/" + name, name })
			{
				if (_assets.Read(path) is not { } data)
					continue;
				try
				{
					an = Animation.Parse(data);
					break;
				}
				catch (Exception failure) when (failure is FormatException or ArgumentException or InvalidOperationException or IndexOutOfRangeException or OverflowException)
				{
					an = null;
				}
			}
			_ganis[name] = an;
		}
		if (an is null || an.Frames.Count == 0)
			return (default, "");
		double Length(int i) => Math.Max(1.0 / 120, an.Frames[i].Duration / 1000.0);
		var total = 0.0;
		for (var i = 0; i < an.Frames.Count; i++)
			total += Length(i);
		if (an.Loop)
		{
			while (age >= total)
				age -= total;
		}
		var frame = 0;
		for (; frame < an.Frames.Count - 1 && age >= Length(frame); frame++)
			age -= Length(frame);
		var key = name + "|" + frame.ToString(CultureInfo.InvariantCulture) + "|" + dir.ToString(CultureInfo.InvariantCulture);
		if (_ganiFrames.TryGetValue(key, out var made))
			return (made, key);
		var (image, box) = _gani.RenderFrame(an, frame, dir, 1);
		if (_ganiFrames.Count > CacheLimit)
			_ganiFrames.Clear();
		return (_ganiFrames[key] = new GaniFrame(image, box), key);
	}

	/// <summary>Reads a texel of a part of a picture as a packed premultiplied pixel multiplied by colour factors.</summary>
	private static uint Packed(Source source, int x, int y, double red, double green, double blue)
	{
		var (r, g, b, a) = source.Image.At16(source.Area.Min.X + x, source.Area.Min.Y + y);
		return (uint)((byte)((r >> 8) * red) | (byte)((g >> 8) * green) << 8 | (byte)((b >> 8) * blue) << 16 | (byte)(a >> 8) << 24);
	}

	/// <summary>Reads a packed little-endian pixel from bytes.</summary>
	private static uint Word(byte[] pixels, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(pixels.AsSpan(offset, 4));

	/// <summary>Paints a premultiplied pixel over another one in place.</summary>
	public static void BlendPremul(Span<byte> dst, ReadOnlySpan<byte> src)
	{
		uint sa = src[3];
		if (sa == 0)
			return;
		uint da = dst[3];
		var outA = sa + da * (255 - sa) / 255;
		if (outA == 0)
			return;
		for (var i = 0; i < 3; i++)
			dst[i] = (byte)((src[i] * sa + dst[i] * da * (255 - sa) / 255) / outA);
		dst[3] = (byte)outA;
	}
}
