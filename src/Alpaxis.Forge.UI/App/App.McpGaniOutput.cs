using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Reads a background given to a tool: transparent, the canvas green or a hex colour.</summary>
	private static Rgba McpAniBackground(string value)
	{
		switch (value)
		{
			case "transparent":
				return new Rgba(0, 0, 0, 0);
			case "canvas":
				return new Rgba(0, 0x64, 0);
		}
		if (value.StartsWith('#') && ParseHexColor(value, out var parsed))
			return parsed;
		throw McpToolError.Failf("background must be \"transparent\", \"canvas\" or a colour like \"#3c8c3c\".");
	}

	/// <summary>The directions a call asks for; a single-direction animation has only the first.</summary>
	private static List<int> McpAniDirList(Animation animation, string direction)
	{
		if (animation.SingleDir)
			return [0];
		var index = Array.IndexOf(McpAniDirections, direction);
		return index >= 0 ? [index] : [0, 1, 2, 3];
	}

	/// <summary>The name of a direction as the tools show it.</summary>
	private static string McpAniDirLabel(Animation animation, int dir) => animation.SingleDir ? "all" : McpAniDirections[dir];

	/// <summary>The area every frame of the given directions fits in, at scale 1.</summary>
	private RectI McpAniExportBounds(Animation animation, List<int> dirs)
	{
		var union = default(RectI);
		for (var i = 0; i < animation.Frames.Count; i++)
		{
			foreach (var dir in dirs)
				union = union.Union(GaniRenderer.RenderFrame(animation, i, dir, 1).Box);
		}
		return union.IsEmpty ? RectI.From(-16, -16, 16, 16) : union;
	}

	/// <summary>Draws one frame of one direction on a cell of the given bounds.</summary>
	private PixelImage McpAniCell(Animation animation, int frame, int dir, RectI bounds, int scale, int padding, Rgba fill)
	{
		var width = bounds.Dx * scale + padding * 2;
		var height = bounds.Dy * scale + padding * 2;
		var output = new PixelImage(width, height, new byte[width * height * 4], true);
		Compositor.FillSource(output, output.Bounds, fill);
		var (image, box) = GaniRenderer.RenderFrame(animation, frame, dir, scale);
		if (!box.IsEmpty)
		{
			var at = new PointI((box.Min.X - bounds.Min.X) * scale + padding, (box.Min.Y - bounds.Min.Y) * scale + padding);
			Compositor.DrawOver(output, RectI.From(at.X, at.Y, at.X + image.Width, at.Y + image.Height), image, new PointI(0, 0));
		}
		return output;
	}

	/// <summary>The absolute output path a call names.</summary>
	private static string McpAniOutputPath(McpArgs args)
	{
		var target = args.Str("path");
		if (!Path.IsPathRooted(target))
			throw McpToolError.Failf("path must be an absolute path.");
		return Path.GetFullPath(target);
	}

	/// <summary>Adds the images an animation misses to a result.</summary>
	private SortedDictionary<string, object?> McpAniWithMissing(SortedDictionary<string, object?> output, Animation animation)
	{
		var missing = McpAniMissingImages(animation);
		if (missing.Count > 0)
			output["missing_images"] = missing;
		return output;
	}

	/// <summary>Registers a tool that works on the animation a call names and may wait for work.</summary>
	private void McpAniToolAsync(McpRegistry registry, string name, Func<Doc, McpArgs, Task<object?>> run) => registry.Tool(name, (args, _) => run(McpAniDoc(args), args));

	/// <summary>Registers the tools that draw and export animations and set what the editor shows.</summary>
	private void McpAniRegisterOutputTools(McpRegistry registry)
	{
		McpAniRegisterMovieTools(registry);
		McpAniTool(registry, "gani_render", (doc, args) =>
		{
			var animation = doc.Gani!;
			var frame = args.Int("frame");
			McpAniNotMovie(doc, "is not drawn frame by direction");
			McpAniFrameRange(doc, frame);
			var fill = McpAniBackground(McpAppDefault(args.Str("background"), "#3c8c3c"));
			var dir = McpAniDirList(animation, McpAppDefault(args.Str("direction"), "down"))[0];
			var image = McpAniCell(animation, frame, dir, McpAniExportBounds(animation, McpAniDirList(animation, "all")), args.IntOr("scale", 4), 8, fill);
			var meta = McpAppMap();
			meta["gani"] = McpAniName(doc);
			meta["frame"] = frame;
			meta["direction"] = McpAniDirLabel(animation, dir);
			meta["duration_ms"] = animation.Frames[frame].Duration;
			meta["image"] = string.Format(CultureInfo.InvariantCulture, "{0}x{1}", image.Width, image.Height);
			return McpResult.Parts(McpAniWithMissing(meta, animation), McpAppPicture(image));
		});
		McpAniTool(registry, "gani_render_sheet", (doc, args) =>
		{
			var animation = doc.Gani!;
			var from = args.Int("from");
			McpAniNotMovie(doc, "is not drawn frame by direction");
			McpAniFrameRange(doc, from);
			var fill = McpAniBackground(McpAppDefault(args.Str("background"), "#3c8c3c"));
			const int Padding = 4;
			const int Header = 30;
			const int Labels = 46;
			const int Gap = 2;
			var dirs = McpAniDirList(animation, McpAppDefault(args.Str("direction"), "all"));
			var count = Math.Min(args.IntOr("count", 16), animation.Frames.Count - from);
			var bounds = McpAniExportBounds(animation, dirs);
			var scale = args.IntOr("scale", Math.Max(1, Math.Min(4, Math.Min((1600 - Labels) / count / (bounds.Dx + 4), 1200 / dirs.Count / (bounds.Dy + 4)))));
			var cell = new PointI(bounds.Dx * scale + Padding * 2, bounds.Dy * scale + Padding * 2);
			var size = new PointI(Math.Max(1, Labels + count * (cell.X + Gap)), Header + dirs.Count * (cell.Y + Gap));
			if (size.X > 8000 || size.Y > 8000)
				throw McpToolError.Failf("That sheet would be {0}x{1} pixels. Lower scale or count.", size.X, size.Y);
			var sheet = McpAppPaint(size, c =>
			{
				c.Fill(RectI.From(0, 0, size.X, size.Y), McpAppSheetBack);
				for (var column = 0; column < count; column++)
				{
					var x = Labels + column * (cell.X + Gap);
					var index = from + column;
					c.Text(RectI.From(x, 2, x + cell.X, 16), "#" + index.ToString(CultureInfo.InvariantCulture), 11, new Rgba(255, 255, 255), TextAlign.Center);
					c.Text(RectI.From(x, 15, x + cell.X, Header), animation.Frames[index].Duration.ToString(CultureInfo.InvariantCulture) + "ms", 11, new Rgba(0x99, 0xcc, 0x99), TextAlign.Center);
					for (var row = 0; row < dirs.Count; row++)
					{
						var top = Header + row * (cell.Y + Gap);
						var at = RectI.From(x, top, x + cell.X, top + cell.Y);
						if (fill.A == 0)
							c.Fill(at, new Rgba(0x33, 0x33, 0x33));
						c.DrawImage(McpAniCell(animation, index, dirs[row], bounds, scale, Padding, fill), at, true);
					}
				}
				for (var row = 0; row < dirs.Count; row++)
				{
					var y = Header + row * (cell.Y + Gap) + cell.Y / 2;
					c.Text(RectI.From(4, y - 7, Labels, y + 9), McpAniDirLabel(animation, dirs[row]), 11, new Rgba(255, 255, 255), TextAlign.Start);
				}
			});
			var meta = McpAppMap();
			meta["gani"] = McpAniName(doc);
			meta["total_frames"] = animation.Frames.Count;
			meta["showing_frames"] = string.Format(CultureInfo.InvariantCulture, "{0}-{1}", from, from + count - 1);
			meta["rows"] = dirs.Select(dir => McpAniDirLabel(animation, dir)).ToList();
			meta["scale"] = scale;
			meta["cell"] = string.Format(CultureInfo.InvariantCulture, "{0}x{1}", cell.X, cell.Y);
			meta["loop"] = animation.Loop;
			meta["total_duration_ms"] = McpAniDuration(animation);
			return McpResult.Parts(McpAniWithMissing(meta, animation), McpAppPicture(sheet));
		});
		McpAniToolAsync(registry, "gani_export_gif", (doc, args) =>
		{
			var target = McpAniOutputPath(args);
			if (!string.Equals(Path.GetExtension(target), ".gif", StringComparison.OrdinalIgnoreCase))
				throw McpToolError.Failf("The export is a GIF; give a path ending in .gif, got \"{0}\".", target);
			var fill = McpAniBackground(McpAppDefault(args.Str("background"), "transparent"));
			if (doc.Gani!.Movie)
				return Task.FromResult<object?>(McpAniExportMovie(doc, args, target, fill));
			List<PixelImage> frames;
			List<int> delays;
			byte[] data;
			try
			{
				(frames, delays) = GaniExporter.RenderFrames(GaniRenderer, doc.Gani, McpAniDirList(doc.Gani, McpAppDefault(args.Str("direction"), "down"))[0], args.IntOr("scale", 2), args.IntOr("padding", 4), fill, args.BoolOr("crop", true));
				data = GaniExporter.EncodeGif(frames, delays, args.BoolOr("loop", true));
			}
			catch (InvalidOperationException failure)
			{
				throw McpToolError.Failf("The GIF could not be made: {0}", failure.Message);
			}
			McpAppWriteFile(target, data);
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["path"] = McpAppSlash(target);
			output["frames"] = frames.Count;
			output["size"] = string.Format(CultureInfo.InvariantCulture, "{0}x{1}", frames[0].Width, frames[0].Height);
			output["bytes"] = data.Length;
			return Task.FromResult<object?>(McpAniWithMissing(output, doc.Gani));
		});
		McpAniToolAsync(registry, "gani_export_video", async (doc, args) =>
		{
			var target = McpAniOutputPath(args);
			var format = Path.GetExtension(target).TrimStart('.').ToLowerInvariant();
			if (format != "mp4" && format != "webm")
				throw McpToolError.Failf("A video is exported as .mp4 or .webm; got \"{0}\". For a GIF use gani_export_gif.", Path.GetFileName(target));
			if (doc.Gani!.Movie)
				throw McpToolError.Failf("Movie-mode animations are exported with gani_export_gif.");
			var fill = McpAniBackground(McpAppDefault(args.Str("background"), "canvas"));
			List<PixelImage> frames;
			List<int> delays;
			try
			{
				(frames, delays) = GaniExporter.RenderFrames(GaniRenderer, doc.Gani, McpAniDirList(doc.Gani, McpAppDefault(args.Str("direction"), "down"))[0], args.IntOr("scale", 2), args.IntOr("padding", 4), fill, false);
			}
			catch (InvalidOperationException failure)
			{
				throw McpToolError.Failf("The video could not be made: {0}", failure.Message);
			}
			byte[] data;
			try
			{
				var still = new List<byte[]>();
				for (var i = 0; i < frames.Count; i++)
				{
					var png = ImageCodec.EncodePng(frames[i]);
					for (var n = 0; n < Math.Max(1, (delays[i] + 25) / 50); n++)
						still.Add(png);
				}
				var sounds = format == "mp4" ? GaniSoundClips(doc.Gani) : [];
				data = await Host.EncodeVideoAsync(format, still, 20, sounds).ConfigureAwait(true);
			}
			catch (Exception failure) when (failure is InvalidOperationException or IOException or UnauthorizedAccessException)
			{
				throw McpToolError.Failf("The {0} could not be made ({1}). gani_export_gif always works.", format.ToUpperInvariant(), failure.Message);
			}
			McpAppWriteFile(target, data);
			var sound = doc.Gani.Frames.Exists(frame => frame.Sounds.Count > 0);
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["path"] = McpAppSlash(target);
			output["format"] = format;
			output["frames"] = frames.Count;
			output["duration_ms"] = McpAniDuration(doc.Gani);
			output["bytes"] = data.Length;
			if (format == "mp4" && sound)
				output["audio"] = "the frame sounds are mixed in when their files could be found";
			return McpAniWithMissing(output, doc.Gani);
		});
		McpAniTool(registry, "gani_set_view", (doc, args) =>
		{
			McpAniActivate(doc);
			var view = doc.GaniView!;
			var animation = doc.Gani!;
			if (args.Has("frame"))
			{
				var frame = args.Int("frame");
				if (animation.Movie)
				{
					if (frame >= animation.FrameCount)
						throw McpToolError.Failf("{0} has frames 0-{1}; got {2}.", McpAniName(doc), animation.FrameCount - 1, frame);
				}
				else
				{
					McpAniFrameRange(doc, frame);
				}
				view.Frame = frame;
			}
			var dir = Array.IndexOf(McpAniDirections, args.Str("direction"));
			if (dir >= 0 && !animation.SingleDir)
				view.Dir = dir;
			if (args.Has("playing") && args.Bool("playing") != view.Playing)
			{
				view.Playing = args.Bool("playing");
				view.PlayStart = DateTime.UtcNow;
			}
			var output = McpAppMap();
			output["gani"] = McpAniName(doc);
			output["frame"] = Math.Max(0, view.Frame);
			output["direction"] = McpAniDirLabel(animation, view.Dir);
			output["playing"] = view.Playing;
			return output;
		});
	}
}
