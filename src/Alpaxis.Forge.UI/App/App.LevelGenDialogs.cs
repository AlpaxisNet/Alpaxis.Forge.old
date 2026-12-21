using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int LgPreviewChunk = 64;

	private static readonly (string Name, string Text)[] LevelGenDocRows =
	[
		("Grass", "Normal grass"),
		("Trees", "Forest"),
		("Water", "Sea and rivers"),
		("Mountains", "Mountains"),
		("Flowers", "Flowers"),
		("Sand", "Sand"),
		("Sand stones", "Small sand stones"),
		("Big sand", "Big Sand Stone"),
		("Swamp", "Swamp"),
		("Bushes", "Bushes"),
		("Puddle", "Puddle"),
		("Puddle stone", "Puddle stone"),
	];

	private const string LgDocPara1 = "Draw a small color map and generate a world outline from it. Each pixel is interpreted as terrain, then expanded into aligned .nw levels and a .gmap by the generator.";
	private const string LgDocPara2 = "Use image sizes from 8x8 to 128x128. A 64x64 map is one level, 128x64 is two levels wide, and so on.";
	private const string LgDocPara3 = "Generated output includes linked levels named from the selected prefix and a matching .gmap. Offline maps can be loaded with if (created) loadmap worldname; or via loadgmaps.txt.";
	private const string LgDocPara4 = "Running generation over existing levels adds terrain on top of them instead of replacing the whole level, so multiple passes can layer trees, bushes, sand, and mountains.";

	private void DrawLevelGenInfo(UiContext c, RectI window)
	{
		var g = _tool.LevelGen;
		ModalBlockOnly(c, window);
		int lineH = c.Dp(18), pad = c.Dp(14);
		var cardW = Math.Min(c.Dp(760), window.Dx * 92 / 100);
		var textW = cardW - c.Dp(2) - pad * 2 - c.Dp(10);
		if (textW < c.Dp(80))
			textW = c.Dp(80);
		(PixelImage? Image, PointI Size) DocImage(string name)
		{
			var image = Assets.Image("images/" + name);
			if (image is null)
				return (null, default);
			int w = c.Dp(image.Width), h = c.Dp(image.Height);
			if (w > textW)
			{
				h = h * textW / Math.Max(1, w);
				w = textW;
			}
			return (image, new PointI(w, h));
		}
		var (img1, sz1) = DocImage("levelgendoc1.png");
		var (img2, sz2) = DocImage("levelgendoc2.png");
		int ImgBlock(PointI size) => size.X == 0 ? 0 : size.Y + c.Dp(2) + c.Dp(4);
		int LinesH(string s) => c.Wrap(s, 12, c.Metrics.FontName, textW).Count * lineH;
		var tableH = LevelGenDocRows.Length * c.Dp(24);
		var contentH = LinesH(LgDocPara1) + c.Dp(12) + ImgBlock(sz1) + c.Dp(12) + LinesH(LgDocPara2) + c.Dp(12) + tableH + c.Dp(12) + LinesH(LgDocPara3) + c.Dp(12) + ImgBlock(sz2) + c.Dp(12) + LinesH(LgDocPara4) + pad * 2;
		var maxBodyH = _winH * 82 / 100 - c.Dp(43);
		if (maxBodyH < c.Dp(120))
			maxBodyH = c.Dp(120);
		var bodyH = Math.Min(contentH, maxBodyH);
		var cardH = c.Dp(43) + bodyH;
		var x0 = window.Min.X + (window.Dx - cardW) / 2;
		var y0 = window.Min.Y + (window.Dy - cardH) / 2;
		var card = RectI.From(x0, y0, x0 + cardW, y0 + cardH);
		c.MarkRect("levelgen.info.card", card);
		var body = DrawLevelGenCard(c, card, "levelgen.info", "Level Generator Info", "lgInfoClose", () => g.ShowInfo = false);
		var scrollMax = Math.Max(0, contentH - bodyH);
		g.InfoScroll.Offset = Clamp(g.InfoScroll.Offset, 0, scrollMax);
		var info = Area("lgInfoScroll").Update(c.Frame, body, PointerCursor.Default);
		if (info.Scroll.Y != 0)
			g.InfoScroll.Offset = Clamp(g.InfoScroll.Offset - info.Scroll.Y * c.Dp(53), 0, scrollMax);
		c.WithClip(body, () =>
		{
			var x = body.Min.X + pad;
			var y = body.Min.Y + pad - g.InfoScroll.Offset;
			c.MarkRect("levelgen.info.content", RectI.From(x, y, x + textW, y + contentH - pad * 2));
			int DrawPara(string s, int top)
			{
				var lines = c.Wrap(s, 12, c.Metrics.FontName, textW);
				for (var i = 0; i < lines.Count; i++)
					c.Text(RectI.From(x, top + i * lineH, x + textW, top + (i + 1) * lineH + c.Dp(2)), lines[i], 12, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Start);
				return top + LinesH(s);
			}
			int DrawImg(PixelImage? image, PointI size, int top, string mark)
			{
				if (image is null || size.X == 0)
					return top;
				var ir = RectI.From(x + (textW - size.X) / 2, top, x + (textW - size.X) / 2 + size.X + c.Dp(2), top + size.Y + c.Dp(2));
				c.MarkRect(mark, ir);
				c.Fill(ir, new Rgba(0x33, 0x33, 0x33));
				c.DrawImage(image, RectI.From(ir.Min.X + c.Dp(1), ir.Min.Y + c.Dp(1), ir.Max.X - c.Dp(1), ir.Max.Y - c.Dp(1)), false);
				return top + size.Y + c.Dp(2) + c.Dp(4) + c.Dp(12);
			}
			y = DrawPara(LgDocPara1, y) + c.Dp(12);
			y = DrawImg(img1, sz1, y, "levelgen.info.image1");
			y = DrawPara(LgDocPara2, y) + c.Dp(12);
			c.MarkRect("levelgen.info.table", RectI.From(x, y, x + textW, y + tableH));
			var nameW = textW * 202 / 489;
			for (var i = 0; i < LevelGenDocRows.Length; i++)
			{
				var ry = y + i * c.Dp(24);
				c.TextMid(RectI.From(x, ry, x + nameW - c.Dp(8), ry + c.Dp(24)), LevelGenDocRows[i].Name, 12, new Rgba(0xaa, 0xaa, 0xaa), TextAlign.Start);
				var sw = RectI.From(x + nameW, ry + c.Dp(4), x + nameW + c.Dp(28), ry + c.Dp(20));
				c.Fill(sw, PaletteColor(i));
				c.Stroke(sw, 1, new Rgba(0x55, 0x55, 0x55));
				c.TextMid(RectI.From(x + nameW + c.Dp(34), ry, x + textW, ry + c.Dp(24)), LevelGenDocRows[i].Text, 12, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Start);
			}
			y += tableH + c.Dp(12);
			y = DrawPara(LgDocPara3, y) + c.Dp(12);
			y = DrawImg(img2, sz2, y, "levelgen.info.image2");
			DrawPara(LgDocPara4, y);
			ScrollBar(c, "lgInfoBar", body, g.InfoScroll, contentH);
		});
	}

	/// <summary>Draws the frame of a dialog of the level generator and returns its body.</summary>
	private RectI DrawLevelGenCard(UiContext c, RectI card, string mark, string title, string closeId, Action close)
	{
		c.Fill(card, new Rgba(0x1e, 0x1e, 0x1e));
		c.Stroke(card, 1, new Rgba(0x3a, 0x3a, 0x3a));
		var head = RectI.From(card.Min.X + 1, card.Min.Y + 1, card.Max.X - 1, card.Min.Y + 1 + c.Dp(41));
		c.MarkRect(mark + ".header", head);
		c.Fill(head, new Rgba(0x2a, 0x2a, 0x2a));
		c.Fill(RectI.From(head.Min.X, head.Max.Y - 1, head.Max.X, head.Max.Y), new Rgba(0x11, 0x11, 0x11));
		var titleR = RectI.From(head.Min.X + c.Dp(12), head.Min.Y, head.Max.X - c.Dp(80), head.Max.Y - c.Dp(1));
		c.MarkRect(mark + ".title", titleR);
		c.TextMid(titleR, title, 12, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Start);
		var closeR = RectI.From(head.Max.X - c.Dp(66), head.Min.Y + c.Dp(8), head.Max.X - c.Dp(12), head.Min.Y + c.Dp(32));
		c.MarkRect(mark + ".close", closeR);
		if (c.Button(Bs(closeId), closeR, "Close", new ButtonOptions { Kind = ButtonKind.Small, PadX = c.Dp(10) }))
			close();
		var body = RectI.From(card.Min.X + 1, head.Max.Y, card.Max.X - 1, card.Max.Y - 1);
		c.MarkRect(mark + ".body", body);
		return body;
	}

	private static string LevelGenGenStatus(LevelGenState g, bool desktop)
	{
		var s = string.Create(CultureInfo.InvariantCulture, $"{g.W} x {g.H} map: {(g.W + 63) / 64} x {(g.H + 63) / 64} levels");
		return desktop ? s : s + " - downloads as a ZIP.";
	}

	private static void OpenLevelGenGenerate(LevelGenState g, bool desktop)
	{
		g.ShowGenerate = true;
		g.ShowInfo = false;
		if (g.Prefix.Trim() == "")
			g.Prefix = "myworld_";
		g.GenStatus = LevelGenGenStatus(g, desktop);
	}

	private void OpenLevelGenGenerate(LevelGenState g) => OpenLevelGenGenerate(g, Host.CanChooseFolder);

	private void DrawLevelGenGenerate(UiContext c, RectI window, bool desktop)
	{
		var g = _tool.LevelGen;
		ModalBlockOnly(c, window);
		var cardW = Math.Min(c.Dp(520), window.Dx * 92 / 100);
		int pad = c.Dp(12), gap = c.Dp(10);
		var rowH = c.Dp(36);
		var bodyH = pad * 2 + rowH + gap + rowH + gap + c.Dp(18) + gap + c.Dp(18) + gap + c.Dp(24);
		if (!desktop)
			bodyH -= rowH + gap;
		var cardH = c.Dp(43) + bodyH;
		var x0 = window.Min.X + (window.Dx - cardW) / 2;
		var y0 = window.Min.Y + (window.Dy - cardH) / 2;
		var card = RectI.From(x0, y0, x0 + cardW, y0 + cardH);
		c.MarkRect("levelgen.gen.card", card);
		var body = DrawLevelGenCard(c, card, "levelgen.gen", "Generate World", "lgGenClose", () => g.ShowGenerate = false);
		var cx = body.Min.X + pad;
		var cw = body.Dx - pad * 2;
		var light = new Rgba(0xdd, 0xdd, 0xdd);
		void Label(int top, string text) => c.TextMid(RectI.From(cx, top, cx + c.Dp(92), top + rowH), text, 12, light, TextAlign.Start);
		string InputBox(string id, RectI rect, string value)
		{
			c.MarkRect(id, rect);
			c.Fill(rect, new Rgba(0x11, 0x11, 0x11));
			c.Stroke(rect, 1, new Rgba(0x44, 0x44, 0x44));
			return c.Input(Input(id), RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 1, rect.Max.Y - 1), value, "").Text;
		}
		var y = body.Min.Y + pad;
		if (desktop)
		{
			Label(y, "Output folder:");
			var browseW = c.Dp(60);
			var output = RectI.From(cx + c.Dp(98), y + c.Dp(3), cx + cw - c.Dp(6) - browseW, y + c.Dp(3) + c.Dp(30));
			g.OutputDir = InputBox("lgGenOutput", output, g.OutputDir);
			var browse = RectI.From(output.Max.X + c.Dp(6), y + c.Dp(6), output.Max.X + c.Dp(6) + browseW, y + c.Dp(6) + c.Dp(24));
			if (c.Button(Bs("lgGenBrowse"), browse, "Browse", new ButtonOptions { Kind = ButtonKind.Small, PadX = c.Dp(8) }))
			{
				Fire(async () =>
				{
					var dir = await Host.PickFolderAsync().ConfigureAwait(true);
					if (!string.IsNullOrEmpty(dir))
					{
						g.OutputDir = dir;
						Input("lgGenOutput").SetText(dir);
					}
				});
			}
			y += rowH + gap;
		}
		Label(y, "Filename prefix:");
		var prefix = RectI.From(cx + c.Dp(98), y + c.Dp(3), cx + cw, y + c.Dp(3) + c.Dp(30));
		g.Prefix = InputBox("lgGenPrefix", prefix, g.Prefix);
		y += rowH + gap;
		var links = RectI.From(cx, y, cx + cw, y + c.Dp(18));
		c.MarkRect("levelgen.gen.links", links);
		var box = RectI.From(cx, y + c.Dp(2), cx + c.Dp(13), y + c.Dp(15));
		if (g.Links)
		{
			c.Fill(box, new Rgba(0x00, 0x75, 0xff));
			c.CheckMark(box, IconWhite);
		}
		else
		{
			c.Fill(box, new Rgba(0x1a, 0x1a, 0x1a));
			c.Stroke(box, 1, new Rgba(0x55, 0x55, 0x55));
		}
		c.TextMid(RectI.From(box.Max.X + c.Dp(6), y, cx + cw, y + c.Dp(18)), "Create level links", 12, light, TextAlign.Start);
		if (Area("lgGenLinks").Update(c.Frame, links, PointerCursor.Pointer).Clicked)
			g.Links = !g.Links;
		y += c.Dp(18) + gap;
		var status = RectI.From(cx, y, cx + cw, y + c.Dp(18));
		c.MarkRect("levelgen.gen.status", status);
		c.TextMid(status, g.GenStatus, 12, new Rgba(0xaa, 0xaa, 0xaa), TextAlign.Start);
		y += c.Dp(18) + gap;
		var label2 = desktop ? "Generate World" : "Download World ZIP";
		var bw = c.Measure(label2, 12, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(20);
		if (bw < c.Dp(135) && !desktop)
			bw = c.Dp(135);
		var confirm = RectI.From(cx + cw - bw, y, cx + cw, y + c.Dp(24));
		c.MarkRect("levelgen.gen.confirm", confirm);
		if (c.Button(Bs("lgGenConfirm"), confirm, label2, new ButtonOptions { Kind = ButtonKind.Small, PadX = c.Dp(10) }))
			RunLevelGenGenerate(g, desktop);
	}

	private void RunLevelGenGenerate(LevelGenState g, bool desktop)
	{
		var prefix = g.Prefix.Trim();
		var output = g.OutputDir.Trim();
		if (g.W % 64 != 0 || g.H % 64 != 0)
		{
			g.GenStatus = "Map width and height must both be multiples of 64.";
			return;
		}
		if (desktop && (prefix == "" || output == ""))
		{
			g.GenStatus = "Choose an output folder and filename prefix.";
			return;
		}
		if (prefix == "")
		{
			g.GenStatus = "Enter a filename prefix.";
			return;
		}
		g.GenStatus = "Generating world...";
		List<LgGenFile> files;
		string gmapName;
		try
		{
			(files, gmapName) = BuildLevelGenFiles(g, prefix, g.Links);
		}
		catch (InvalidOperationException failure)
		{
			g.GenStatus = "Could not generate world: " + failure.Message;
			return;
		}
		var n = g.W / 64 * (g.H / 64);
		var plural = n == 1 ? "" : "s";
		Fire(async () =>
		{
			try
			{
				if (desktop)
				{
					await WriteLevelGenFilesAsync(output, files).ConfigureAwait(true);
					g.GenStatus = string.Create(CultureInfo.InvariantCulture, $"Generated {n} level{plural} and {gmapName}.gmap.");
					return;
				}
				var saved = await Host.SaveFileAsync(gmapName + ".zip", LevelGenZip(files)).ConfigureAwait(true);
				g.GenStatus = saved is null ? LevelGenGenStatus(g, false) : string.Create(CultureInfo.InvariantCulture, $"Downloaded {gmapName}.zip with {n} level{plural}.");
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
			{
				g.GenStatus = "Could not generate world: " + failure.Message;
			}
		});
	}

	private static void RefreshPreview(LevelGenState g, Func<LevelDocument> make)
	{
		var p = g.Preview;
		if (p.Editor is null)
			p.Editor = make();
		else if (!p.Stale)
			return;
		var lv = new Level { Width = g.W, Height = g.H, TilesetName = p.Editor.TilesetName, SourceFormat = "nw" };
		lv.EnsureLayer(0);
		var tiles = PaintLevelGenTiles(g);
		for (var i = 0; i < tiles.Length; i++)
			lv.SetTile(0, i % g.W, i / g.W, NwFormat.NwTile(tiles[i]));
		p.Editor.Level = lv;
		p.Stale = false;
		p.Editor.Touch();
	}

	private void DrawLevelGenPreview(UiContext c, RectI r)
	{
		var g = _tool.LevelGen;
		var p = g.Preview;
		RefreshPreview(g, () => new LevelDocument(Assets, Art));
		var level = p.Editor!;
		c.MarkRect("levelgen.preview", r);
		c.Fill(r, new Rgba(0x26, 0x26, 0x26));
		var fit = Math.Min((double)(r.Dx - 40) / (g.W * 16), (double)(r.Dy - 40) / (g.H * 16));
		if (fit <= 0)
			return;
		(double Zoom, PointI Origin) Place()
		{
			var z = fit * p.Zoom;
			return (z, r.Min + new PointI((r.Dx - LevelDocument.Scaled(g.W * 16, z)) / 2, (r.Dy - LevelDocument.Scaled(g.H * 16, z)) / 2) + p.Pan);
		}
		if (!g.ShowInfo && !g.ShowGenerate)
		{
			var info = p.Area.Update(c.Frame, r, PointerCursor.Grab);
			for (var steps = info.ScrollSteps; steps != 0; steps += ScrollSign(steps))
			{
				var (z, origin) = Place();
				p.Zoom = Math.Max(0.25, Math.Min(32, p.Zoom * Math.Pow(1.25, ScrollSign(steps))));
				var (next, centered) = Place();
				var at = info.ScrollAt + r.Min;
				var d = at - origin;
				p.Pan += at - new PointI(LgRound(d.X * next / z), LgRound(d.Y * next / z)) - centered;
			}
			if (info.Started || info.PanStarted)
				p.Last = info.Origin;
			if (info.Dragging || info.Released || info.Panning || info.PanReleased)
			{
				p.Pan += info.Position - p.Last;
				p.Last = info.Position;
			}
		}
		c.WithClip(r, () =>
		{
			var (z, origin) = Place();
			DrawPreviewTiles(c, p, level, r, origin, z, z >= 1);
			var line = new Rgba(0xff, 0xff, 0xff, 0x90);
			int w = LevelDocument.Scaled(g.W * 16, z), h = LevelDocument.Scaled(g.H * 16, z);
			for (var x = 64; x < g.W; x += 64)
			{
				var px = origin.X + LevelDocument.Scaled(x * 16, z);
				c.Fill(RectI.From(px, origin.Y, px + 1, origin.Y + h), line);
			}
			for (var y = 64; y < g.H; y += 64)
			{
				var py = origin.Y + LevelDocument.Scaled(y * 16, z);
				c.Fill(RectI.From(origin.X, py, origin.X + w, py + 1), line);
			}
			c.Fill(RectI.From(r.Min.X, r.Min.Y, r.Min.X + 1, r.Max.Y), c.Th.PanelDark);
		});
	}

	private static void DrawPreviewTiles(UiContext c, LgPreview p, LevelDocument doc, RectI view, PointI origin, double zoom, bool nearest)
	{
		var area = view.Sub(origin).Intersect(RectI.From(0, 0, LevelDocument.Scaled(doc.Level.Width * 16, zoom), LevelDocument.Scaled(doc.Level.Height * 16, zoom)));
		if (doc.Tileset is null || area.IsEmpty)
			return;
		var size = LevelDocument.Scaled(LgPreviewChunk * 16, zoom);
		var detail = 1 << BitOperations.Log2((uint)Math.Max(1, Math.Min(16, (int)(1 / zoom))));
		var shown = RectI.From(area.Min.X / size, area.Min.Y / size, (area.Max.X - 1) / size + 1, (area.Max.Y - 1) / size + 1);
		var chunks = p.Chunks;
		if (chunks.Count > shown.Dx * shown.Dy + 32)
		{
			foreach (var key in new List<PointI>(chunks.Keys))
			{
				if (!key.In(shown))
					chunks.Remove(key);
			}
		}
		for (var cy = shown.Min.Y; cy < shown.Max.Y; cy++)
		{
			for (var cx = shown.Min.X; cx < shown.Max.X; cx++)
			{
				var at = new PointI(cx, cy);
				var found = chunks.TryGetValue(at, out var chunk);
				if (!found || chunk.Revision != doc.Revision || chunk.Detail != detail)
				{
					var tiles = RectI.From(cx * LgPreviewChunk, cy * LgPreviewChunk, (cx + 1) * LgPreviewChunk, (cy + 1) * LgPreviewChunk).Intersect(RectI.From(0, 0, doc.Level.Width, doc.Level.Height));
					var sum = doc.TileSum(tiles);
					if (!found || chunk.Sum != sum || chunk.Detail != detail)
					{
						var image = doc.Bitmap(tiles, detail);
						image.Retained = true;
						chunk = (doc.Revision, detail, sum, image);
					}
					else
					{
						chunk = (doc.Revision, detail, chunk.Sum, chunk.Image);
					}
					chunks[at] = chunk;
				}
				var bounds = chunk.Image.Bounds;
				c.DrawImageRect(chunk.Image, bounds, LevelDocument.ScaledRect(bounds, detail * zoom).Add(origin).Add(new PointI(at.X * size, at.Y * size)), nearest);
			}
		}
	}
}
