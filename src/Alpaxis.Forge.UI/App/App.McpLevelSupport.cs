using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>A picture made for a tool result, with the size it was scaled to.</summary>
/// <param name="Part">The picture as a result part.</param>
/// <param name="Width">The width of the picture.</param>
/// <param name="Height">The height of the picture.</param>
/// <param name="Scale">How much the original was scaled.</param>
public sealed record McpShot(McpPart Part, int Width, int Height, double Scale);

/// <summary>Helpers the level tools share: result maps, paths, pictures and files.</summary>
public static class McpLevelSupport
{
	/// <summary>The most bytes a picture in a result may take.</summary>
	public const int MaxImageBytes = 3 * 1024 * 1024;

	/// <summary>Makes a result object whose keys come out in sorted order, as the clients of the original tools read them.</summary>
	/// <param name="items">The keys and values.</param>
	public static SortedDictionary<string, object?> Map(params (string Key, object? Value)[] items)
	{
		var map = new SortedDictionary<string, object?>(StringComparer.Ordinal);
		foreach (var (key, value) in items)
			map[key] = value;
		return map;
	}

	/// <summary>Returns the text when it is not empty, otherwise the fallback.</summary>
	/// <param name="value">The text.</param>
	/// <param name="fallback">What to use for empty text.</param>
	public static string Default(string value, string fallback) => value == "" ? fallback : value;

	/// <summary>Replaces backslashes with slashes.</summary>
	/// <param name="path">The path.</param>
	public static string Slash(string path) => path.Replace('\\', '/');

	/// <summary>The file name without its extension.</summary>
	/// <param name="name">The name.</param>
	public static string Stem(string name)
	{
		var extension = GoPath.Ext(name);
		return extension == "" ? name : name[..^extension.Length];
	}

	/// <summary>Whether a path is absolute.</summary>
	/// <param name="path">The path.</param>
	public static bool IsAbsolute(string path) => path.StartsWith('/') || path.StartsWith('\\') || Path.IsPathRooted(path) || (path.Length > 2 && path[1] == ':');

	/// <summary>Checks that an argument is an absolute path and cleans it.</summary>
	/// <param name="value">The path.</param>
	/// <param name="name">The argument's name for the message.</param>
	public static string Absolute(string value, string name)
	{
		if (!IsAbsolute(value))
			throw McpToolError.Failf("{0} must be an absolute path, got \"{1}\". Call app_get_state for the home, documents and workspace directories.", name, value);
		return GoPath.Clean(value);
	}

	/// <summary>Decodes the base64 content of an argument, with or without a data URL prefix.</summary>
	/// <param name="content">The text.</param>
	public static byte[] Base64(string content)
	{
		var comma = content.IndexOf(',', StringComparison.Ordinal);
		if (content.StartsWith("data:", StringComparison.Ordinal) && comma >= 0)
			content = content[(comma + 1)..];
		try
		{
			return Convert.FromBase64String(string.Concat(content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
		}
		catch (FormatException)
		{
			throw new McpToolError("content is not valid base64");
		}
	}

	/// <summary>Writes a file, making its folder.</summary>
	/// <param name="storage">The storage.</param>
	/// <param name="target">The path.</param>
	/// <param name="data">The bytes.</param>
	public static async Task WriteFileAsync(IForgeStorage storage, string target, byte[] data)
	{
		try
		{
			await storage.WriteAsync(target, data).ConfigureAwait(true);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			throw McpToolError.Failf("Could not write {0}: {1}", target, failure.Message);
		}
	}

	/// <summary>Writes a picture as a PNG file and returns the path with forward slashes.</summary>
	/// <param name="storage">The storage.</param>
	/// <param name="image">The picture.</param>
	/// <param name="target">The path.</param>
	public static async Task<string> SavePngAsync(IForgeStorage storage, PixelImage image, string target)
	{
		await WriteFileAsync(storage, target, ImageCodec.EncodePng(image)).ConfigureAwait(true);
		return Slash(target);
	}

	/// <summary>Scales a picture by a factor, with nearest-neighbour or bilinear sampling, over an optional background.</summary>
	/// <param name="image">The picture.</param>
	/// <param name="scale">The factor.</param>
	/// <param name="smooth">Whether to blend neighbouring pixels.</param>
	/// <param name="background">The colour drawn first, or null for none.</param>
	public static PixelImage Resize(PixelImage image, double scale, bool smooth, Rgba? background) => ResizeTo(image, Math.Max(1, (int)Math.Round(image.Width * scale, MidpointRounding.AwayFromZero)), Math.Max(1, (int)Math.Round(image.Height * scale, MidpointRounding.AwayFromZero)), smooth, background);

	/// <summary>Scales a picture to a size, with nearest-neighbour or bilinear sampling, over an optional background.</summary>
	/// <param name="image">The picture.</param>
	/// <param name="width">The new width.</param>
	/// <param name="height">The new height.</param>
	/// <param name="smooth">Whether to blend neighbouring pixels.</param>
	/// <param name="background">The colour drawn first, or null for none.</param>
	public static PixelImage ResizeTo(PixelImage image, int width, int height, bool smooth, Rgba? background)
	{
		var output = new byte[width * height * 4];
		var source = image.Pixels;
		var premultiplied = image.Premultiplied;
		double[] Sample(int x, int y)
		{
			x = Math.Max(0, Math.Min(image.Width - 1, x));
			y = Math.Max(0, Math.Min(image.Height - 1, y));
			var at = (y * image.Width + x) * 4;
			double a = source[at + 3];
			if (premultiplied)
				return [source[at], source[at + 1], source[at + 2], a];
			return [source[at] * a / 255, source[at + 1] * a / 255, source[at + 2] * a / 255, a];
		}
		var back = background is { } color ? new[] { color.R * (double)color.A / 255, color.G * (double)color.A / 255, color.B * (double)color.A / 255, (double)color.A } : null;
		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < width; x++)
			{
				double[] pixel;
				if (!smooth)
				{
					pixel = Sample((int)Math.Floor((x + 0.5) * image.Width / width), (int)Math.Floor((y + 0.5) * image.Height / height));
				}
				else
				{
					var sx = (x + 0.5) * image.Width / width - 0.5;
					var sy = (y + 0.5) * image.Height / height - 0.5;
					int x0 = (int)Math.Floor(sx), y0 = (int)Math.Floor(sy);
					double fx = sx - x0, fy = sy - y0;
					var p00 = Sample(x0, y0);
					var p10 = Sample(x0 + 1, y0);
					var p01 = Sample(x0, y0 + 1);
					var p11 = Sample(x0 + 1, y0 + 1);
					pixel = new double[4];
					for (var k = 0; k < 4; k++)
						pixel[k] = (p00[k] * (1 - fx) + p10[k] * fx) * (1 - fy) + (p01[k] * (1 - fx) + p11[k] * fx) * fy;
				}
				if (back is not null)
				{
					var keep = 1 - pixel[3] / 255;
					for (var k = 0; k < 4; k++)
						pixel[k] += back[k] * keep;
				}
				var at = (y * width + x) * 4;
				for (var k = 0; k < 4; k++)
					output[at + k] = (byte)Math.Max(0, Math.Min(255, Math.Round(pixel[k], MidpointRounding.AwayFromZero)));
			}
		}
		return new PixelImage(width, height, output, true);
	}

	/// <summary>Encodes a picture for a result. A picture larger than the limit is scaled down until it fits.</summary>
	/// <param name="image">The picture.</param>
	public static McpPart Picture(PixelImage image)
	{
		byte[] data;
		try
		{
			data = ImageCodec.EncodePng(image);
			var source = Resize(image, 1, false, new Rgba(0x1b, 0x1b, 0x1b));
			for (var attempt = 0; data.Length > MaxImageBytes && attempt < 8; attempt++)
			{
				source = Resize(source, 0.8, true, null);
				data = ImageCodec.EncodePng(source);
			}
		}
		catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
		{
			return McpPart.FromText("The picture could not be encoded: " + failure.Message);
		}
		return McpPart.FromImage(data, "image/png");
	}

	/// <summary>Scales a picture to fit a size and encodes it.</summary>
	/// <param name="image">The picture, or null.</param>
	/// <param name="maxSize">The longest side; 0 for 1024.</param>
	public static McpShot CanvasImage(PixelImage? image, int maxSize)
	{
		if (image is null || image.Width == 0 || image.Height == 0)
			throw new McpToolError("There is nothing to capture: the canvas is empty.");
		if (maxSize <= 0)
			maxSize = 1024;
		var scale = Math.Min(1, (double)maxSize / Math.Max(image.Width, image.Height));
		if (scale < 1)
			image = Resize(image, scale, scale < 0.5, null);
		return new McpShot(Picture(image), image.Width, image.Height, scale);
	}

	/// <summary>Formats a JSON value as an error message shows it.</summary>
	/// <param name="value">The value.</param>
	public static string ValueText(JsonNode? value)
	{
		if (value is null)
			return "<nil>";
		if (value is JsonValue v && v.TryGetValue<double>(out var number))
			return GoNumber.FormatPlain(number);
		if (value is JsonValue s && s.TryGetValue<string>(out var text))
			return text;
		return value.ToJsonString();
	}

	/// <summary>Formats a number as the Go verb %g would for the sizes in a message.</summary>
	/// <param name="value">The number.</param>
	public static string G(double value) => GoNumber.FormatG(value);

	/// <summary>Formats an integer with invariant digits.</summary>
	/// <param name="value">The number.</param>
	public static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

	/// <summary>The file kind the workspace tools report for a file name.</summary>
	/// <param name="file">The file.</param>
	public static string FileKind(string file) => GoPath.Ext(file).ToLowerInvariant() switch
	{
		".gani" => "gani",
		".nw" or ".gmap" or ".graal" or ".zelda" => "level",
		".png" or ".gif" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".mng" => "image",
		".wav" or ".mp3" or ".ogg" or ".mid" => "sound",
		_ => "",
	};

	/// <summary>Whether a text is a number as the link and check tools accept one.</summary>
	/// <param name="text">The text.</param>
	public static bool IsNumber(string text)
	{
		var rest = text.StartsWith('-') ? text[1..] : text;
		var dot = rest.IndexOf('.', StringComparison.Ordinal);
		var whole = dot < 0 ? rest : rest[..dot];
		if (whole.Length == 0 || !whole.All(char.IsAsciiDigit))
			return false;
		if (dot < 0)
			return true;
		var fraction = rest[(dot + 1)..];
		return fraction.Length > 0 && fraction.All(char.IsAsciiDigit);
	}
}
