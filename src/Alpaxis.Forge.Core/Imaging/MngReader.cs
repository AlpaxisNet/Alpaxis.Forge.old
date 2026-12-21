using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Alpaxis.Forge.Imaging;

/// <summary>Reads the frames of a palette MNG animation by decoding each embedded PNG, with each frame's delay in milliseconds.</summary>
public static class MngReader
{
	private static readonly byte[] PngSign = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

	/// <summary>The frames in order; a plain PNG gives one frame, anything else gives none.</summary>
	public static List<(PixelImage Frame, int DelayMilliseconds)> Read(byte[] file)
	{
		var frames = new List<(PixelImage, int)>();
		if (file.Length < 8)
			return frames;
		if (file.AsSpan(0, 8).SequenceEqual(PngSign))
		{
			if (ImageCodec.Decode(file) is { } still)
				frames.Add((still, 100));
			return frames;
		}
		var ticks = 100;
		var delay = 1;
		byte[]? globalPalette = null, globalTrans = null;
		using var png = new MemoryStream();
		var inFrame = false;
		for (var at = 8; at + 12 <= file.Length;)
		{
			var length = (int)Read(file, at);
			if (length < 0 || at + 12 + length > file.Length)
				break;
			var name = Encoding.Latin1.GetString(file, at + 4, 4);
			var whole = file.AsSpan(at, 12 + length);
			var data = file.AsSpan(at + 8, length);
			at += 12 + length;
			if (name == "MHDR" && length >= 12)
				ticks = Math.Max(1, (int)Read(data, 8));
			else if (name == "FRAM")
			{
				var zero = data.Length > 1 ? data[1..].IndexOf((byte)0) : -1;
				var after = zero < 0 ? 2 : zero + 2;
				if (data.Length >= after + 8 && data[after] > 0)
					delay = (int)Read(data, after + 4);
			}
			else if (name == "IHDR")
			{
				inFrame = true;
				png.SetLength(0);
				png.Write(PngSign);
				png.Write(whole);
			}
			else if (!inFrame && name == "PLTE")
				globalPalette = whole.ToArray();
			else if (!inFrame && name == "tRNS")
				globalTrans = whole.ToArray();
			else if (inFrame && name == "IEND")
			{
				png.Write(whole);
				var bytes = png.ToArray();
				if (ImageCodec.Decode(bytes) is { } frame)
					frames.Add((frame, Math.Max(20, delay * 1000 / ticks)));
				inFrame = false;
			}
			else if (inFrame)
			{
				if (name == "IDAT" && globalPalette is not null && !HasChunk(png, "PLTE"))
				{
					png.Write(globalPalette);
					if (globalTrans is not null)
						png.Write(globalTrans);
				}
				png.Write(whole);
			}
		}
		return frames;
	}

	private static bool HasChunk(MemoryStream png, string name)
	{
		var bytes = png.GetBuffer();
		var tag = Encoding.Latin1.GetBytes(name);
		return bytes.AsSpan(0, (int)png.Length).IndexOf(tag) >= 0;
	}

	private static uint Read(ReadOnlySpan<byte> data, int at) => (uint)(data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3]);
}
