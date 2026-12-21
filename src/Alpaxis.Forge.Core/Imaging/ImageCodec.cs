using System;
using System.Collections.Generic;
using System.IO;
using StbImageSharp;
using StbImageWriteSharp;
using ReadComponents = StbImageSharp.ColorComponents;
using WriteComponents = StbImageWriteSharp.ColorComponents;

namespace Alpaxis.Forge.Imaging;

/// <summary>Reads pictures from PNG, JPEG, GIF and BMP bytes and writes PNG.</summary>
public static class ImageCodec
{
	/// <summary>Decodes formats the built-in reader lacks, such as WebP; set by the host.</summary>
	public static Func<byte[], PixelImage?>? Fallback { get; set; }

	/// <summary>Decodes a picture; null when the bytes are not a picture of a known format.</summary>
	public static PixelImage? Decode(byte[] data)
	{
		if (data.Length > 12 && data[0] == (byte)'R' && data[1] == (byte)'I' && data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P')
			return Fallback?.Invoke(data);
		try
		{
			var result = ImageResult.FromMemory(data, ReadComponents.RedGreenBlueAlpha);
			return new PixelImage(result.Width, result.Height, result.Data, false);
		}
		catch (InvalidOperationException)
		{
			return null;
		}
	}

	/// <summary>Decodes every frame of a GIF with its delay in milliseconds; the frames are whole pictures, composited.</summary>
	public static List<(PixelImage Frame, int DelayMilliseconds)> DecodeAnimation(byte[] data)
	{
		var frames = new List<(PixelImage, int)>();
		using var stream = new MemoryStream(data);
		try
		{
			foreach (var frame in ImageResult.AnimatedGifFramesFromStream(stream, ReadComponents.RedGreenBlueAlpha))
				frames.Add((new PixelImage(frame.Width, frame.Height, frame.Data, false), Math.Max(10, frame.DelayInMs)));
		}
		catch (Exception error) when (error is InvalidOperationException || error.GetType() == typeof(Exception))
		{
			frames.Clear();
		}
		return frames;
	}

	/// <summary>Encodes a picture as PNG.</summary>
	public static byte[] EncodePng(PixelImage image)
	{
		var straight = image.Premultiplied ? Straighten(image) : image;
		using var output = new MemoryStream();
		new ImageWriter().WritePng(straight.Pixels, straight.Width, straight.Height, WriteComponents.RedGreenBlueAlpha, output);
		return output.ToArray();
	}

	private static PixelImage Straighten(PixelImage image)
	{
		var result = new PixelImage(image.Width, image.Height);
		for (var y = 0; y < image.Height; y++)
			for (var x = 0; x < image.Width; x++)
				result.Set(x, y, image.At(x, y));
		return result;
	}
}
