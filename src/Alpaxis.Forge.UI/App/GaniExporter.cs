using System;
using System.Collections.Generic;
using System.IO;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.App;

/// <summary>Renders the frames of an animation for export and encodes them as a GIF.</summary>
public static class GaniExporter
{
	/// <summary>Renders every frame of an animation onto a common canvas; the delays are in milliseconds, at least 10.</summary>
	/// <param name="renderer">Finds the pictures of the sprites.</param>
	/// <param name="animation">The animation.</param>
	/// <param name="dir">The direction.</param>
	/// <param name="scale">The integer zoom.</param>
	/// <param name="padding">The border around the picture, in pixels.</param>
	/// <param name="background">The background; transparent when its alpha is 0.</param>
	/// <param name="crop">Whether to cut away what is transparent in every frame.</param>
	public static (List<PixelImage> Frames, List<int> Delays) RenderFrames(GaniRenderer renderer, Animation animation, int dir, int scale, int padding, Rgba background, bool crop)
	{
		if (animation.Frames.Count == 0)
			throw new InvalidOperationException("animation has no frames");
		if (dir < 0 || dir > 3)
			dir = 2;
		var images = new List<PixelImage>();
		var bounds = new List<RectI>();
		var union = default(RectI);
		for (var i = 0; i < animation.Frames.Count; i++)
		{
			var (image, box) = renderer.RenderFrame(animation, i, dir, scale);
			images.Add(image);
			bounds.Add(box);
			union = union.Union(box);
		}
		if (union.IsEmpty)
			union = RectI.From(-32, -32, 32, 32);
		var width = Math.Max(1, union.Dx * scale + 2 * padding);
		var height = Math.Max(1, union.Dy * scale + 2 * padding);
		var layers = new List<PixelImage>();
		var visible = default(RectI);
		for (var i = 0; i < images.Count; i++)
		{
			var layer = new PixelImage(width, height, new byte[width * height * 4], true);
			var atX = (bounds[i].Min.X - union.Min.X) * scale + padding;
			var atY = (bounds[i].Min.Y - union.Min.Y) * scale + padding;
			if (!bounds[i].IsEmpty)
				Over(layer, images[i], atX, atY);
			layers.Add(layer);
			visible = visible.Union(AlphaBounds(layer));
		}
		var area = RectI.From(0, 0, width, height);
		if (crop && background.A == 0 && !visible.IsEmpty)
			area = RectI.From(visible.Min.X - padding, visible.Min.Y - padding, visible.Max.X + padding, visible.Max.Y + padding).Intersect(area);
		var frames = new List<PixelImage>();
		var delays = new List<int>();
		for (var i = 0; i < animation.Frames.Count; i++)
		{
			var canvas = new PixelImage(area.Dx, area.Dy, new byte[area.Dx * area.Dy * 4], true);
			var premultiplied = PixelImage.Premultiply(background);
			for (var p = 0; p < canvas.Pixels.Length; p += 4)
			{
				canvas.Pixels[p] = premultiplied.R;
				canvas.Pixels[p + 1] = premultiplied.G;
				canvas.Pixels[p + 2] = premultiplied.B;
				canvas.Pixels[p + 3] = premultiplied.A;
			}
			Over(canvas, layers[i], -area.Min.X, -area.Min.Y);
			frames.Add(canvas);
			delays.Add(Math.Max(10, animation.Frames[i].Duration));
		}
		return (frames, delays);
	}

	private static void Over(PixelImage target, PixelImage source, int atX, int atY)
	{
		for (var y = 0; y < source.Height; y++)
		{
			var ty = y + atY;
			if (ty < 0 || ty >= target.Height)
				continue;
			for (var x = 0; x < source.Width; x++)
			{
				var tx = x + atX;
				if (tx < 0 || tx >= target.Width)
					continue;
				var s = (y * source.Width + x) * 4;
				var sa = source.Pixels[s + 3];
				if (sa == 0)
					continue;
				var t = (ty * target.Width + tx) * 4;
				var inverse = 255 - sa;
				for (var channel = 0; channel < 4; channel++)
					target.Pixels[t + channel] = (byte)Math.Min(255, source.Pixels[s + channel] + (target.Pixels[t + channel] * inverse + 127) / 255);
			}
		}
	}

	private static RectI AlphaBounds(PixelImage image)
	{
		int minX = image.Width, minY = image.Height, maxX = -1, maxY = -1;
		for (var y = 0; y < image.Height; y++)
		{
			for (var x = 0; x < image.Width; x++)
			{
				if (image.Pixels[(y * image.Width + x) * 4 + 3] > 8)
				{
					minX = Math.Min(minX, x);
					maxX = Math.Max(maxX, x);
					minY = Math.Min(minY, y);
					maxY = Math.Max(maxY, y);
				}
			}
		}
		return maxX < minX || maxY < minY ? default : RectI.From(minX, minY, maxX + 1, maxY + 1);
	}

	/// <summary>Encodes pictures as an animated GIF with a transparent first colour and up to 63 others per picture.</summary>
	public static byte[] EncodeGif(IReadOnlyList<PixelImage> frames, IReadOnlyList<int> delays, bool loop)
	{
		using var output = new MemoryStream();
		var width = frames[0].Width;
		var height = frames[0].Height;
		output.Write("GIF89a"u8);
		WriteShort(output, width);
		WriteShort(output, height);
		output.Write([0, 0, 0]);
		if (loop)
		{
			output.Write([0x21, 0xff, 0x0b]);
			output.Write("NETSCAPE2.0"u8);
			output.Write([0x03, 0x01, 0, 0, 0]);
		}
		for (var i = 0; i < frames.Count; i++)
		{
			var (palette, indices) = Quantize(frames[i]);
			output.Write([0x21, 0xf9, 0x04, 0x09]);
			WriteShort(output, Math.Max(2, delays[i] / 10));
			output.Write([0x00, 0x00]);
			output.WriteByte(0x2c);
			WriteShort(output, 0);
			WriteShort(output, 0);
			WriteShort(output, width);
			WriteShort(output, height);
			output.WriteByte(0x80 | 5);
			for (var p = 0; p < 64; p++)
			{
				var color = p < palette.Count ? palette[p] : default;
				output.WriteByte(color.R);
				output.WriteByte(color.G);
				output.WriteByte(color.B);
			}
			output.WriteByte(6);
			var compressed = Compress(indices, 6);
			for (var offset = 0; offset < compressed.Length; offset += 255)
			{
				var length = Math.Min(255, compressed.Length - offset);
				output.WriteByte((byte)length);
				output.Write(compressed, offset, length);
			}
			output.WriteByte(0);
		}
		output.WriteByte(0x3b);
		return output.ToArray();
	}

	private static void WriteShort(Stream output, int value)
	{
		output.WriteByte((byte)value);
		output.WriteByte((byte)(value >> 8));
	}

	private static (List<Rgba> Palette, byte[] Indices) Quantize(PixelImage image)
	{
		var counts = new Dictionary<uint, int>();
		var pixels = image.Pixels;
		static byte Straight(byte value, byte alpha) => (byte)Math.Min(255, value * 255 / alpha);
		for (var i = 0; i < pixels.Length; i += 4)
		{
			var a = pixels[i + 3];
			if (a < 16)
				continue;
			var key = (uint)(Straight(pixels[i], a) << 16 | Straight(pixels[i + 1], a) << 8 | Straight(pixels[i + 2], a));
			counts[key] = counts.GetValueOrDefault(key) + 1;
		}
		var list = new List<KeyValuePair<uint, int>>(counts);
		list.Sort((x, y) => y.Value != x.Value ? y.Value.CompareTo(x.Value) : x.Key.CompareTo(y.Key));
		if (list.Count > 63)
			list.RemoveRange(63, list.Count - 63);
		var palette = new List<Rgba> { default };
		var lookup = new Dictionary<uint, byte>();
		for (var i = 0; i < list.Count; i++)
		{
			var key = list[i].Key;
			palette.Add(new Rgba((byte)(key >> 16), (byte)(key >> 8), (byte)key));
			lookup[key] = (byte)(i + 1);
		}
		var indices = new byte[image.Width * image.Height];
		var nearest = new Dictionary<uint, byte>();
		for (var i = 0; i < indices.Length; i++)
		{
			var a = pixels[i * 4 + 3];
			if (a < 16)
				continue;
			byte r = Straight(pixels[i * 4], a), g = Straight(pixels[i * 4 + 1], a), b = Straight(pixels[i * 4 + 2], a);
			var key = (uint)(r << 16 | g << 8 | b);
			if (lookup.TryGetValue(key, out var index) || nearest.TryGetValue(key, out index))
			{
				indices[i] = index;
				continue;
			}
			var best = 1;
			var distance = double.MaxValue;
			for (var p = 1; p < palette.Count; p++)
			{
				double dr = r - palette[p].R, dg = g - palette[p].G, db = b - palette[p].B;
				var d = dr * dr + dg * dg + db * db;
				if (d < distance)
				{
					distance = d;
					best = p;
				}
			}
			nearest[key] = (byte)best;
			indices[i] = (byte)best;
		}
		return (palette, indices);
	}

	private static byte[] Compress(byte[] indices, int literalWidth)
	{
		var clear = 1 << literalWidth;
		var end = clear + 1;
		var output = new List<byte>();
		var bitBuffer = 0u;
		var bitCount = 0;
		void Emit(int code, int width)
		{
			bitBuffer |= (uint)code << bitCount;
			bitCount += width;
			while (bitCount >= 8)
			{
				output.Add((byte)bitBuffer);
				bitBuffer >>= 8;
				bitCount -= 8;
			}
		}
		var table = new Dictionary<int, int>();
		var next = end + 1;
		var codeWidth = literalWidth + 1;
		Emit(clear, codeWidth);
		if (indices.Length == 0)
		{
			Emit(end, codeWidth);
			if (bitCount > 0)
				output.Add((byte)bitBuffer);
			return [.. output];
		}
		var prefix = (int)indices[0];
		for (var index = 1; index < indices.Length; index++)
		{
			var symbol = indices[index];
			var key = (prefix << 8) | symbol;
			if (table.TryGetValue(key, out var existing))
			{
				prefix = existing;
				continue;
			}
			Emit(prefix, codeWidth);
			if (next < 4096)
			{
				table[key] = next++;
				if (next > (1 << codeWidth) && codeWidth < 12)
					codeWidth++;
			}
			else
			{
				Emit(clear, codeWidth);
				table.Clear();
				next = end + 1;
				codeWidth = literalWidth + 1;
			}
			prefix = symbol;
		}
		Emit(prefix, codeWidth);
		Emit(end, codeWidth);
		if (bitCount > 0)
			output.Add((byte)bitBuffer);
		return [.. output];
	}
}
