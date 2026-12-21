using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Draws interface operations into an offscreen picture of the given size.</summary>
	private PixelImage McpPaint(int width, int height, Action<UiContext> paint)
	{
		try
		{
			return Offscreen.Render(width, height, _theme, _metrics, _remap, paint);
		}
		catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
		{
			throw McpToolError.Failf("The picture could not be drawn: {0}", failure.Message);
		}
	}

	/// <summary>Frames a picture with tile coordinates along its top and left edges.</summary>
	private PixelImage McpWithGrid(PixelImage source, RectI area, double pixelsPerTile, int step, int dividers)
	{
		const int margin = 22;
		int width = source.Width + margin, height = source.Height + margin;
		return McpPaint(width, height, c =>
		{
			c.Fill(RectI.From(0, 0, width, height), new Rgba(0x11, 0x11, 0x11));
			c.DrawImage(source, RectI.From(margin, margin, width, height), true);
			(Rgba Line, Rgba Text) Style(int n) => dividers > 0 && n % dividers == 0 ? (new Rgba(255, 255, 0, 230), new Rgba(255, 255, 0)) : (new Rgba(255, 255, 255, 71), new Rgba(0xdd, 0xdd, 0xdd));
			for (var column = (area.Min.X + step - 1) / step * step; column <= area.Max.X; column += step)
			{
				var (line, text) = Style(column);
				var x = margin + (int)Math.Round((column - area.Min.X) * pixelsPerTile, MidpointRounding.AwayFromZero);
				c.Fill(RectI.From(x, margin - 4, x + 1, height), line);
				if (column < area.Max.X)
					c.Text(RectI.From(x + 2, 4, x + 60, margin), N(column), 10, text, TextAlign.Start);
			}
			for (var row = (area.Min.Y + step - 1) / step * step; row <= area.Max.Y; row += step)
			{
				var (line, text) = Style(row);
				var y = margin + (int)Math.Round((row - area.Min.Y) * pixelsPerTile, MidpointRounding.AwayFromZero);
				c.Fill(RectI.From(margin - 4, y, width, y + 1), line);
				if (row < area.Max.Y)
					c.Text(RectI.From(0, y + 1, margin - 2, y + 15), N(row), 10, text, TextAlign.End);
			}
		});
	}

	/// <summary>Draws a tile region of a level, one member-sized chunk at a time.</summary>
	private PixelImage McpRender(LevelDocument ed, RectI region, double pixelsPerTile, RenderOptions option, int[]? layers)
	{
		int At(int v) => (int)Math.Round(v * pixelsPerTile, MidpointRounding.AwayFromZero);
		var output = new PixelImage(Math.Max(1, At(region.Dx)), Math.Max(1, At(region.Dy)));
		var size = LevelDocument.MemberSize;
		for (var cy = region.Min.Y; cy < region.Max.Y; cy += size)
		{
			for (var cx = region.Min.X; cx < region.Max.X; cx += size)
			{
				int w = Math.Min(size, region.Max.X - cx), h = Math.Min(size, region.Max.Y - cy);
				var view = ed.View(-cx * 16, -cy * 16, layers);
				var chunk = McpPaint(w * 16, h * 16, c => Renderer.Render(c, RectI.From(0, 0, w * 16, h * 16), view, option));
				int x = At(cx - region.Min.X), y = At(cy - region.Min.Y);
				var target = RectI.From(x, y, At(cx - region.Min.X + w), At(cy - region.Min.Y + h));
				if (target.IsEmpty)
					continue;
				var scaled = ResizeTo(chunk, target.Dx, target.Dy, pixelsPerTile < 16, null);
				Compositor.DrawSource(output, target, scaled, new PointI(0, 0));
			}
		}
		return output;
	}

	/// <summary>Takes a picture of a region of a level and describes it.</summary>
	private (SortedDictionary<string, object?> Meta, PixelImage Image) McpShoot(McpArgs args, bool grid)
	{
		var t = McpUse(args.Str("level"));
		var (x, y, w, h) = McpRegion(t, args);
		int[]? layers = null;
		if (args.Has("layers"))
		{
			layers = [.. McpIntList(args.Json["layers"]) ?? throw new McpToolError("layers must be a list of layer numbers.")];
			foreach (var layer in layers)
				McpHasLayer(t, layer);
		}
		var pixelsPerTile = Math.Min(16, Math.Floor(args.IntOr("max_size", 1024) / (double)Math.Max(w, h) * 100) / 100);
		var objects = args.BoolOr("objects", true);
		bool Show(string key) => args.BoolOr(key, objects);
		var option = new RenderOptions { ShowNpcs = Show("show_npcs"), HideCharacters = !Show("show_characters"), ShowSigns = Show("show_signs"), ShowLinks = Show("show_links"), HideChests = !Show("show_chests"), ShowPlaceholders = ShowPlaceholders, NickSize = NickFontSize, ChatSize = ChatFontSize, Void = new Rgba(0, 0, 0) };
		var image = McpRender(t.Ed, RectI.From(t.Ox + x, t.Oy + y, t.Ox + x + w, t.Oy + y + h), pixelsPerTile, option, layers);
		grid = args.BoolOr("grid", grid);
		if (grid)
		{
			var step = 64;
			foreach (var s in new[] { 1, 2, 4, 8, 16, 32 })
			{
				if (s * pixelsPerTile >= 28)
				{
					step = s;
					break;
				}
			}
			var dividers = t.W > LevelDocument.MemberSize || t.H > LevelDocument.MemberSize ? LevelDocument.MemberSize : 0;
			image = McpWithGrid(image, RectI.From(x, y, x + w, y + h), pixelsPerTile, step, dividers);
		}
		var meta = Map(("level", t.Label), ("x", x), ("y", y), ("width", w), ("height", h), ("pixels_per_tile", pixelsPerTile), ("image", N(image.Width) + "x" + N(image.Height)));
		if (grid && t.Ed.GMap is not null && t.Member < 0)
			meta["note"] = "Yellow lines separate member levels (64x64 tiles each). Pass a member name or a smaller region for detail.";
		if (t.Warning != "")
			meta["warning"] = t.Warning;
		return (meta, image);
	}

	private void RegisterLevelImageTools(McpRegistry r)
	{
		r.Tool("level_screenshot", args =>
		{
			var (meta, image) = McpShoot(args, true);
			return McpResult.Parts(meta, Picture(image));
		});
		r.Tool("level_export_image", async (args, _) =>
		{
			var target = Absolute(args.Str("path"), "path");
			if (!string.Equals(GoPath.Ext(target), ".png", StringComparison.OrdinalIgnoreCase))
				throw McpToolError.Failf("path must end in .png, got \"{0}\".", GoPath.Base(target));
			var (meta, image) = McpShoot(args, false);
			meta["saved"] = await SavePngAsync(Storage, image, target).ConfigureAwait(true);
			return McpResult.Parts(meta, Picture(image));
		});
		r.Tool("level_view_tileset", args =>
		{
			PixelImage? source = null;
			var name = "pics1.png";
			if (McpLevels().Count > 0)
			{
				var t = McpResolve(args.Str("level"));
				source = t.Ed.Tileset;
				name = Default(t.Ed.TilesetName, name);
			}
			source ??= Assets.Image("images/pics1.png") ?? throw new McpToolError("images/pics1.png: file does not exist");
			int column = args.Int("column"), row = args.Int("row"), scale = args.IntOr("scale", 2);
			int total = source.Width / 16, totalRows = source.Height / 16;
			var columns = Math.Min(args.IntOr("columns", 32), total - column);
			var rows = Math.Min(args.IntOr("rows", 32), totalRows - row);
			if (columns < 1 || rows < 1)
				throw McpToolError.Failf("{0} has {1} columns and {2} rows of tiles.", name, total, totalRows);
			var crop = new PixelImage(columns * 16, rows * 16, new byte[columns * 16 * rows * 16 * 4], source.Premultiplied);
			for (var line = 0; line < rows * 16; line++)
				Buffer.BlockCopy(source.Pixels, ((row * 16 + line) * source.Width + column * 16) * 4, crop.Pixels, line * columns * 16 * 4, columns * 16 * 4);
			var step = 1;
			if (columns > 48 || rows > 48)
				step = 8;
			else if (columns > 16 || rows > 16)
				step = 4;
			var framed = McpWithGrid(Resize(crop, scale, false, new Rgba(0x20, 0x20, 0x20)), RectI.From(column, row, column + columns, row + rows), 16 * scale, step, 0);
			var info = Map(("tileset", name), ("columns", total), ("rows", totalRows), ("showing", Map(("column", column), ("row", row), ("columns", columns), ("rows", rows))), ("tile_index", "row * " + N(total) + " + column"), ("pixels_per_tile", 16 * scale));
			return McpResult.Parts(info, Picture(framed));
		});
	}
}
