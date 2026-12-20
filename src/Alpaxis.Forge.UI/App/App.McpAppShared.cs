using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;
using StbImageWriteSharp;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int McpAppMaxImageBytes = 3 * 1024 * 1024;

	private static readonly Rgba McpAppSheetBack = new(0x1b, 0x1b, 0x1b);

	private McpRegistry? _mcpAppRegistry;

	/// <summary>Registers the tools of the shell, files, scripts, animations, movies, play mode, settings and remote control.</summary>
	/// <param name="registry">The registry the tools go into.</param>
	public void RegisterAppTools(McpRegistry registry)
	{
		_mcpAppRegistry = registry;
		McpAppRegisterShellTools(registry);
		McpAppRegisterFileTools(registry);
		McpAppRegisterScriptTools(registry);
		McpAppRegisterSettingsTools(registry);
		McpAniRegisterTools(registry);
		McpPlayRegisterTools(registry);
		McpRcRegisterTools(registry);
	}

	/// <summary>A map whose keys are written in sorted order, as the tools' results are.</summary>
	private static SortedDictionary<string, object?> McpAppMap() => new(StringComparer.Ordinal);

	/// <summary>The value when it is not empty, else the fallback.</summary>
	private static string McpAppDefault(string value, string fallback) => value == "" ? fallback : value;

	/// <summary>A number written the way the tools write it: whole numbers without a fraction.</summary>
	private static string McpAppNumber(double value) => value == Math.Floor(value) && Math.Abs(value) < 1e15
		? ((long)value).ToString(CultureInfo.InvariantCulture)
		: value.ToString("R", CultureInfo.InvariantCulture);

	/// <summary>A JSON value as text: strings as they are, numbers without a needless fraction, others as JSON.</summary>
	private static string McpAppText(JsonNode? value)
	{
		if (value is null)
			return "<nil>";
		if (value is JsonValue scalar)
		{
			if (scalar.TryGetValue<string>(out var text))
				return text;
			if (scalar.TryGetValue<bool>(out var flag))
				return flag ? "true" : "false";
			if (scalar.TryGetValue<double>(out var number))
				return McpAppNumber(number);
		}
		return value.ToJsonString();
	}

	/// <summary>A JSON value as a whole number, 0 when it is none.</summary>
	private static int McpAppInt(JsonNode? value) => value is JsonValue scalar && scalar.TryGetValue<double>(out var number) ? (int)number : 0;

	/// <summary>Whether a JSON value is a number.</summary>
	private static bool McpAppIsNumber(JsonNode? value) => value is JsonValue scalar && scalar.GetValueKind() == System.Text.Json.JsonValueKind.Number;

	/// <summary>Whether a JSON value is a string.</summary>
	private static bool McpAppIsString(JsonNode? value) => value is JsonValue scalar && scalar.GetValueKind() == System.Text.Json.JsonValueKind.String;

	/// <summary>Writes a file, creating its folder first.</summary>
	private static void McpAppWriteFile(string target, byte[] data)
	{
		try
		{
			var folder = Path.GetDirectoryName(target);
			if (!string.IsNullOrEmpty(folder))
				Directory.CreateDirectory(folder);
			File.WriteAllBytes(target, data);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
		{
			throw McpToolError.Failf("Could not write {0}: {1}", target, failure.Message);
		}
	}

	/// <summary>Writes a path with forward slashes.</summary>
	private static string McpAppSlash(string path) => path.Replace('\\', '/');

	/// <summary>Requires an absolute path and cleans it.</summary>
	private static string McpAppAbsolute(string value, string name)
	{
		if (!Path.IsPathRooted(value) && !value.StartsWith('/'))
			throw McpToolError.Failf("{0} must be an absolute path, got \"{1}\". Call app_get_state for the home, documents and workspace directories.", name, value);
		return Path.GetFullPath(value);
	}

	/// <summary>Decodes base64 content, which may come as a data URL.</summary>
	private static byte[] McpAppBase64(string content)
	{
		var comma = content.IndexOf(',', StringComparison.Ordinal);
		if (content.StartsWith("data:", StringComparison.Ordinal) && comma >= 0)
			content = content[(comma + 1)..];
		var builder = new StringBuilder();
		foreach (var character in content)
		{
			if (!char.IsWhiteSpace(character))
				builder.Append(character);
		}
		try
		{
			return Convert.FromBase64String(builder.ToString());
		}
		catch (FormatException)
		{
			throw McpToolError.Failf("content is not valid base64");
		}
	}

	/// <summary>Scales a picture, optionally smoothing it, on top of an opaque background when one is given.</summary>
	private static PixelImage McpAppResize(PixelImage image, double scale, bool smooth, Rgba? background)
	{
		var width = Math.Max(1, (int)Math.Round(image.Width * scale, MidpointRounding.AwayFromZero));
		var height = Math.Max(1, (int)Math.Round(image.Height * scale, MidpointRounding.AwayFromZero));
		var scaled = smooth ? McpAppSmooth(image, width, height) : width == image.Width && height == image.Height ? image : Alpaxis.Forge.Assets.AssetCatalog.ScaleNearest(image, width, height);
		var output = new PixelImage(width, height, new byte[width * height * 4], true);
		if (background is { } fill)
			Compositor.FillSource(output, output.Bounds, fill);
		Compositor.DrawOver(output, output.Bounds, scaled, new PointI(0, 0));
		return output;
	}

	/// <summary>Scales a picture to a size with bilinear sampling.</summary>
	private static PixelImage McpAppSmooth(PixelImage image, int width, int height)
	{
		var output = new PixelImage(width, height, new byte[width * height * 4], true);
		var ratioX = (double)image.Width / width;
		var ratioY = (double)image.Height / height;
		var source = image.Pixels;
		var premultiplied = image.Premultiplied;
		for (var y = 0; y < height; y++)
		{
			var sy = Math.Clamp((y + 0.5) * ratioY - 0.5, 0, image.Height - 1);
			var y0 = (int)sy;
			var y1 = Math.Min(image.Height - 1, y0 + 1);
			var fy = sy - y0;
			for (var x = 0; x < width; x++)
			{
				var sx = Math.Clamp((x + 0.5) * ratioX - 0.5, 0, image.Width - 1);
				var x0 = (int)sx;
				var x1 = Math.Min(image.Width - 1, x0 + 1);
				var fx = sx - x0;
				var target = (y * width + x) * 4;
				var alpha = 0.0;
				var channels = new double[3];
				for (var corner = 0; corner < 4; corner++)
				{
					var px = corner % 2 == 0 ? x0 : x1;
					var py = corner < 2 ? y0 : y1;
					var weight = (corner % 2 == 0 ? 1 - fx : fx) * (corner < 2 ? 1 - fy : fy);
					var offset = (py * image.Width + px) * 4;
					var a = source[offset + 3];
					alpha += weight * a;
					for (var channel = 0; channel < 3; channel++)
						channels[channel] += weight * (premultiplied ? source[offset + channel] : source[offset + channel] * a / 255.0);
				}
				for (var channel = 0; channel < 3; channel++)
					output.Pixels[target + channel] = (byte)Math.Clamp(channels[channel] + 0.5, 0, 255);
				output.Pixels[target + 3] = (byte)Math.Clamp(alpha + 0.5, 0, 255);
			}
		}
		return output;
	}

	/// <summary>Encodes a picture for a tool result: a PNG, or a JPEG that is made smaller until it fits.</summary>
	private static McpPart McpAppPicture(PixelImage image)
	{
		var data = ImageCodec.EncodePng(image);
		var mime = "image/png";
		var source = McpAppResize(image, 1, false, McpAppSheetBack);
		for (var attempt = 0; attempt < 8 && data.Length > McpAppMaxImageBytes; attempt++)
		{
			using var output = new MemoryStream();
			new ImageWriter().WriteJpg(source.Pixels, source.Width, source.Height, ColorComponents.RedGreenBlueAlpha, output, 85);
			data = output.ToArray();
			mime = "image/jpeg";
			source = McpAppResize(source, 0.8, true, null);
		}
		return McpPart.FromImage(data, mime);
	}

	/// <summary>Scales a picture down to fit a size and encodes it.</summary>
	private static (McpPart Part, int Width, int Height) McpAppCanvasImage(PixelImage? image, int maxSize)
	{
		if (image is null || image.Width <= 0 || image.Height <= 0)
			throw McpToolError.Failf("There is nothing to capture: the canvas is empty.");
		if (maxSize <= 0)
			maxSize = 1024;
		var scale = Math.Min(1, (double)maxSize / Math.Max(image.Width, image.Height));
		if (scale < 1)
			image = McpAppResize(image, scale, scale < 0.5, null);
		return (McpAppPicture(image), image.Width, image.Height);
	}

	/// <summary>Draws interface operations into a picture of the given size.</summary>
	private PixelImage McpAppPaint(PointI size, Action<UiContext> paint)
	{
		try
		{
			return Offscreen.Render(size.X, size.Y, _theme, _metrics, _remap, paint);
		}
		catch (Exception failure) when (failure is InvalidOperationException or ArgumentException or OutOfMemoryException)
		{
			throw McpToolError.Failf("The picture could not be drawn: {0}", failure.Message);
		}
	}

	/// <summary>The title of a document without its unsaved marker.</summary>
	private static string McpAppDocName(Doc doc) => doc.Title.TrimStart('*');

	/// <summary>The tool set that registers the tools of this editor's shell, files, scripts, animations, movies, play mode, settings and remote control.</summary>
	/// <param name="editor">The editor.</param>
	public sealed class AppToolSet(ForgeEditor editor) : IMcpToolSet
	{
		/// <summary>Registers the tools.</summary>
		/// <param name="registry">The registry.</param>
		public void Register(McpRegistry registry) => editor.RegisterAppTools(registry);
	}
}
