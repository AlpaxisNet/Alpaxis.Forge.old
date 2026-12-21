using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The wheel steps as the original counts them: a turn up is positive.</summary>
	private static int ScrollSign(int steps) => steps > 0 ? -1 : steps < 0 ? 1 : 0;

	/// <summary>A fresh level generator: a grass map of 32 by 32.</summary>
	private LevelGenState NewLevelGen()
	{
		var g = new LevelGenState { W = 32, H = 32, ZoomLevel = 3, Zoom = 1, PanX = 20, PanY = 20, ShowGrid = true, Links = true, Prefix = "myworld_", Stale = true };
		g.Grid = LgFilled(g.W * g.H, LgPaletteRgb(0));
		return g;
	}

	/// <summary>The tiles that a level of the bundled world uses most, the most used first, padded with tile 0.</summary>
	public List<int> PaletteTiles(int n)
	{
		var level = LevelDocument.OpenBundled(Assets, Art, "onlinestartlocal.nw");
		if (level is null)
			return [0, 1, 2, 3, 4, 5, 6, 7];
		var counts = new Dictionary<int, int>();
		foreach (var tile in level.Level.Layers[0].Tiles)
		{
			if (tile >= 0)
				counts[tile] = counts.GetValueOrDefault(tile) + 1;
		}
		var result = counts.OrderByDescending(pair => pair.Value).Take(n).Select(pair => pair.Key).ToList();
		while (result.Count < n)
			result.Add(0);
		return result;
	}

	/// <summary>The colour of a palette entry of the level generator.</summary>
	public static Rgba PaletteColor(int i)
	{
		Rgba[] colors =
		[
			new(24, 140, 24), new(181, 239, 189), new(0, 0, 255), new(128, 0, 0), new(255, 0, 0), new(150, 110, 0),
			new(113, 82, 0), new(83, 61, 0), new(0, 106, 0), new(0, 66, 0), new(0, 255, 255), new(0, 179, 179),
		];
		return colors[i % colors.Length];
	}

	private void DrawLevelGen(UiContext c, RectI r)
	{
		var g = _tool.LevelGen;
		if (g.W == 0)
		{
			g = _tool.LevelGen = NewLevelGen();
			ApplySession(g, Host.ReadStore(LevelGenStore));
			SyncLevelGenSize(g);
		}
		var canvas = RectI.From(r.Min.X, r.Min.Y + 88, r.Max.X, r.Max.Y);
		void Focus() => c.Frame.Focus(this);
		var dark = new Rgba(0x1a, 0x1a, 0x1a);
		var grey = new Rgba(0xaa, 0xaa, 0xaa);
		c.Fill(r, new Rgba(0x1e, 0x1e, 0x1e));
		var top = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 47);
		c.Fill(top, c.Th.Panel);
		c.Fill(RectI.From(top.Min.X, top.Max.Y - 1, top.Max.X, top.Max.Y), c.Th.PanelDark);
		var x = top.Min.X + 8;
		var y = top.Min.Y + 6;
		c.MarkRect("levelgen.root", r);
		c.TextMid(RectI.From(x, y, x + 60, y + 24), "Map size:", 12, c.Th.Text, TextAlign.Start);
		void Spin(string id, int sx)
		{
			var r0 = RectI.From(sx, y + 2, sx + 48, y + 22);
			c.MarkRect("levelgen:" + id, r0);
			c.Fill(r0, dark);
			c.Stroke(r0, 1, new Rgba(0x44, 0x44, 0x44));
			var st = Input(id);
			c.InputSized(st, RectI.From(r0.Min.X + 2, r0.Min.Y, r0.Max.X - 14, r0.Max.Y), (id == "lgW" ? g.W : g.H).ToString(CultureInfo.InvariantCulture), "", 12, 3);
			var upR = RectI.From(r0.Max.X - 14, r0.Min.Y, r0.Max.X, r0.Min.Y + 10);
			var dnR = RectI.From(r0.Max.X - 14, r0.Min.Y + 10, r0.Max.X, r0.Max.Y);
			c.MarkRect("levelgen:" + id + "Up", upR);
			c.MarkRect("levelgen:" + id + "Down", dnR);
			var up = Area(id + "Up").Update(c.Frame, upR, PointerCursor.Pointer);
			var dn = Area(id + "Down").Update(c.Frame, dnR, PointerCursor.Pointer);
			c.TextMid(upR, "▲", 8, c.Th.Text, TextAlign.Center);
			c.TextMid(dnR, "▼", 8, c.Th.Text, TextAlign.Center);
			if (up.Clicked)
			{
				st.SetText(Clamp(LgSize(st.Text) + 1, 8, 128).ToString(CultureInfo.InvariantCulture));
				Focus();
			}
			if (dn.Clicked)
			{
				st.SetText(Clamp(LgSize(st.Text) - 1, 8, 128).ToString(CultureInfo.InvariantCulture));
				Focus();
			}
		}
		Spin("lgW", top.Min.X + 70);
		c.TextMid(RectI.From(top.Min.X + 122, y, top.Min.X + 136, y + 24), "x", 12, c.Th.Text, TextAlign.Center);
		Spin("lgH", top.Min.X + 138);
		x = top.Min.X + 195;
		bool Btn(string id, string label, int w)
		{
			var br = RectI.From(x, y, x + w, y + 24);
			c.MarkRect("levelgen:" + id, br);
			var ok = c.Button(Bs(id), br, label, new ButtonOptions { Kind = ButtonKind.Small, PadX = 8 });
			x += w + 6;
			if (ok)
				Focus();
			return ok;
		}
		if (Btn("lgNew", "New grid", 73))
			NewLevelGenGrid(g);
		if (Btn("lgExample", "Example", 69))
			LoadLevelGenExample();
		if (Btn("lgLoad", "Load map...", 86))
			ChooseLevelGenImage();
		if (Btn("lgSave", "Save map...", 87))
			SaveLevelGenImage(g);
		if (Btn("lgGenerate", "Generate World", 111))
			OpenLevelGenGenerate(g);
		c.WithOpacity(g.ShowGrid ? 1 : 0.55, () =>
		{
			if (Btn("lgGrid", "Grid", 47))
			{
				g.ShowGrid = !g.ShowGrid;
				g.Dirty = true;
			}
		});
		var active = new Rgba(0x41, 0x69, 0xa8);
		if (c.Button(Bs("lgPreview"), RectI.From(x, y, x + 66, y + 24), "Preview", new ButtonOptions { Kind = ButtonKind.Small, PadX = 8, Active = g.Preview.Show, ActiveFill = active }))
		{
			TogglePreview(g, canvas.Dx);
			Focus();
		}
		c.MarkRect("levelgen:lgPreview", RectI.From(x, y, x + 66, y + 24));
		x += 72;
		if (Btn("lgInfo", "Info", 44))
		{
			g.ShowInfo = true;
			g.ShowGenerate = false;
		}
		var levels = string.Create(CultureInfo.InvariantCulture, $"Levels: {(g.W + 63) / 64} x {(g.H + 63) / 64}");
		c.MarkRect("levelgen:levels", RectI.From(top.Min.X + 844, y, top.Min.X + 917, y + 24));
		c.TextMid(RectI.From(top.Min.X + 844, y, top.Min.X + 944, y + 24), levels, 12, grey, TextAlign.Start);
		var zout = RectI.From(top.Min.X + 923, y, top.Min.X + 986, y + 24);
		var zin = RectI.From(top.Min.X + 992, y, top.Min.X + 1056, y + 24);
		c.MarkRect("levelgen:lgZoomOut", zout);
		c.MarkRect("levelgen:lgZoomIn", zin);
		if (c.Button(Bs("lgZoomOut"), zout, "Zoom -", new ButtonOptions { Kind = ButtonKind.Small, PadX = 6 }))
		{
			StepZoom(g, -1, canvas.Dx / 2.0, canvas.Dy / 2.0);
			Focus();
		}
		if (c.Button(Bs("lgZoomIn"), zin, "Zoom +", new ButtonOptions { Kind = ButtonKind.Small, PadX = 6 }))
		{
			StepZoom(g, 1, canvas.Dx / 2.0, canvas.Dy / 2.0);
			Focus();
		}
		var zlabel = string.Create(CultureInfo.InvariantCulture, $"Zoom: {LgRound(g.Zoom * 100)}%");
		c.TextMid(RectI.From(top.Min.X + 1062, y, top.Min.X + 1162, y + 24), zlabel, 12, grey, TextAlign.Start);

		var palRow = RectI.From(r.Min.X, top.Max.Y, r.Max.X, top.Max.Y + 41);
		c.Fill(palRow, new Rgba(0x25, 0x25, 0x25));
		c.Fill(RectI.From(palRow.Min.X, palRow.Max.Y - 1, palRow.Max.X, palRow.Max.Y), c.Th.PanelDark);
		c.MarkRect("levelgen.palette", palRow);
		var px = palRow.Min.X + 12;
		c.TextMid(RectI.From(px, palRow.Min.Y, px + 52, palRow.Max.Y), "Palette", 12, c.Th.Text, TextAlign.Start);
		px += 50;
		for (var i = 0; i < 12; i++)
		{
			var pr = RectI.From(px, palRow.Min.Y + 8, px + 28, palRow.Min.Y + 32);
			c.MarkRect(string.Create(CultureInfo.InvariantCulture, $"lgpal:{i}"), pr);
			c.Fill(pr, PaletteColor(i));
			c.Stroke(pr, 2, i == g.Brush ? new Rgba(255, 255, 255) : new Rgba(0x11, 0x11, 0x11));
			c.Stroke(pr.Inset(2), 1, new Rgba(0x55, 0x55, 0x55));
			var info = Area(string.Create(CultureInfo.InvariantCulture, $"lgpal:{i}")).Update(c.Frame, pr, PointerCursor.Pointer);
			if (info.Clicked)
			{
				g.Brush = i;
				g.Dirty = true;
				Focus();
			}
			px += 32;
		}
		px += 4;
		c.Fill(RectI.From(px, palRow.Min.Y + 9, px + 1, palRow.Max.Y - 9), c.Th.PanelDark);
		px += 8;
		if (c.Button(Bs("lgDraw"), RectI.From(px, palRow.Min.Y + 8, px + 28, palRow.Min.Y + 32), "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon("pencil", c.Th.Text), IconSize = 12, Active = !g.FillTool, ActiveFill = active }))
		{
			g.FillTool = false;
			g.Dirty = true;
			Focus();
		}
		px += 36;
		if (c.Button(Bs("lgFill"), RectI.From(px, palRow.Min.Y + 8, px + 28, palRow.Min.Y + 32), "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon("fill", c.Th.Text), IconSize = 12, Active = g.FillTool, ActiveFill = active }))
		{
			g.FillTool = true;
			g.Dirty = true;
			Focus();
		}

		c.MarkRect("levelgen.canvas", canvas);
		c.Fill(canvas, new Rgba(0x32, 0x32, 0x32));
		var board = canvas;
		if (g.Preview.Show)
			board = RectI.From(canvas.Min.X, canvas.Min.Y, canvas.Min.X + canvas.Dx / 2, canvas.Max.Y);
		LevelGenInput(c, board);
		DrawLevelGenBoard(c, g, board);
		if (g.Preview.Show)
			DrawLevelGenPreview(c, RectI.From(board.Max.X, canvas.Min.Y, canvas.Max.X, canvas.Max.Y));
		if (g.Dirty && !g.Painting && !g.Panning)
			SaveLevelGenSession();
		if (g.ShowInfo)
			DrawLevelGenInfo(c, r);
		if (g.ShowGenerate)
			DrawLevelGenGenerate(c, r, Host.CanChooseFolder);
	}

	private void DrawGmapGen(UiContext c, RectI r) => DrawGmapDialog(c, r);
}
