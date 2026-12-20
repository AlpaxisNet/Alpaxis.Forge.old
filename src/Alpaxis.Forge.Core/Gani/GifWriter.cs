using System;
using System.Collections.Generic;
using System.IO;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Gani;

/// <summary>Writes an animated GIF whose every picture has the same 256-colour table.</summary>
internal static class GifWriter
{
	/// <summary>Writes the GIF: a local colour table per picture, looping forever.</summary>
	internal static byte[] Write(int width, int height, Rgba[] palette, List<(byte[] Indices, int Delay)> frames)
	{
		using var output = new MemoryStream();
		output.Write("GIF89a"u8);
		WriteShort(output, width);
		WriteShort(output, height);
		output.WriteByte(0);
		output.WriteByte(0);
		output.WriteByte(0);
		if (frames.Count > 1)
		{
			output.Write([0x21, 0xff, 0x0b]);
			output.Write("NETSCAPE2.0"u8);
			output.Write([0x03, 0x01]);
			output.Write([0, 0, 0]);
		}
		foreach (var (indices, delay) in frames)
		{
			output.Write([0x21, 0xf9, 0x04, 0x00]);
			WriteShort(output, delay);
			output.Write([0x00, 0x00]);
			output.WriteByte(0x2c);
			WriteShort(output, 0);
			WriteShort(output, 0);
			WriteShort(output, width);
			WriteShort(output, height);
			output.WriteByte(0x80 | 7);
			foreach (var color in palette)
			{
				output.WriteByte(color.R);
				output.WriteByte(color.G);
				output.WriteByte(color.B);
			}
			output.WriteByte(8);
			var compressed = Compress(indices, 8);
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
		var width = literalWidth + 1;
		Emit(clear, width);
		if (indices.Length == 0)
		{
			Emit(end, width);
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
			Emit(prefix, width);
			if (next < 4096)
			{
				table[key] = next++;
				if (next > (1 << width) && width < 12)
					width++;
			}
			else
			{
				Emit(clear, width);
				table.Clear();
				next = end + 1;
				width = literalWidth + 1;
			}
			prefix = symbol;
		}
		Emit(prefix, width);
		Emit(end, width);
		if (bitCount > 0)
			output.Add((byte)bitBuffer);
		return [.. output];
	}
}
