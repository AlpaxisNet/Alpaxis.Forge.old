using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] SetshapeImageExtensions = [".png", ".gif", ".jpg", ".jpeg", ".mng", ".webp", ".bmp"];

	private static readonly (int Id, Rgba Color, string Desc)[] SsTileTypes =
	[
		(0, new(0, 0, 0), ""),
		(1, new(0, 0, 0), ""),
		(2, new(194, 35, 35), "Hurt"),
		(3, new(156, 107, 66), "Chair"),
		(4, new(189, 189, 255), "Bed Upper"),
		(5, new(223, 223, 255), "Bed Lower"),
		(6, new(41, 123, 57), "Swamp"),
		(7, new(99, 0, 0), "Lava Swamp"),
		(8, new(90, 132, 198), "Shallow Water"),
		(9, new(0, 0, 0), ""),
		(10, new(0, 0, 0), ""),
		(11, new(57, 99, 165), "Water"),
		(12, new(255, 0, 0), "Lava"),
		(13, new(0, 0, 0), ""),
		(14, new(0, 0, 0), ""),
		(15, new(0, 0, 0), ""),
		(16, new(0, 0, 0), ""),
		(17, new(0, 0, 0), ""),
		(18, new(0, 0, 0), ""),
		(19, new(0, 0, 0), ""),
		(20, new(99, 82, 49), "Throw-through"),
		(21, new(123, 189, 148), "Jumping"),
		(22, new(128, 0, 128), "Blocking"),
	];

	private static Rgba SsTileColor(int id) => id >= 0 && id < SsTileTypes.Length ? SsTileTypes[id].Color : new Rgba(0, 0, 0);

	private static Rgba MixToward(Rgba a, Rgba b, double t)
	{
		static byte Mix(byte x, byte y, double t) => (byte)Math.Round((double)x + ((double)y - x) * t, MidpointRounding.AwayFromZero);
		return new Rgba(Mix(a.R, b.R, t), Mix(a.G, b.G, t), Mix(a.B, b.B, t));
	}

	private static Rgba WithAlphaCol(Rgba c, double a) => c.WithAlpha((byte)Math.Round(c.A * a, MidpointRounding.AwayFromZero));

	private void DrawSetshape(UiContext c, RectI r)
	{
		var s = _tool.Setshape;
		if (s.W == 0)
		{
			s.W = 64;
			s.H = 64;
			s.Tiles = new int[s.W * s.H];
			s.Selected = 22;
			s.Zoom = 1;
			s.Pencil = true;
			s.ShowGrid = true;
			s.Indent = 1;
		}
		SeedSetshapeHistory(s);
		c.Fill(r, c.Th.WindowBg);
		var box = r;
		c.MarkRect("setshape.box", box);
		c.Fill(box, new Rgba(0x1e, 0x1e, 0x1e));
		var border = new Rgba(0x3a, 0x3a, 0x3a);
		c.Fill(RectI.From(box.Min.X, box.Min.Y, box.Max.X, box.Min.Y + 1), border);
		c.Fill(RectI.From(box.Min.X, box.Min.Y, box.Min.X + 1, box.Max.Y), border);
		c.Fill(RectI.From(box.Max.X - 1, box.Min.Y, box.Max.X, box.Max.Y), border);
		c.Fill(RectI.From(box.Min.X, box.Max.Y - 1, box.Max.X, box.Max.Y), border);
		var title = RectI.From(box.Min.X + 1, box.Min.Y + 1, box.Max.X - 1, box.Min.Y + 1 + c.Dp(34));
		c.Fill(title, new Rgba(0x2b, 0x2b, 0x2b));
		c.Fill(RectI.From(title.Min.X, title.Max.Y - 1, title.Max.X, title.Max.Y), new Rgba(0x11, 0x11, 0x11));
		var x = title.Min.X + 8;
		var bh = c.Dp(22);
		var by = title.Min.Y + 5;
		var light = new Rgba(0x40, 0x40, 0x40);
		bool ChromeAt(string id, string label, RectI br, bool active)
		{
			c.MarkRect(id, br);
			var info = Area(id).Update(c.Frame, br, PointerCursor.Pointer);
			var fill = new Rgba(0x35, 0x35, 0x35);
			if (active)
				fill = new Rgba(0x4a, 0x9e, 0xff);
			else if (info.Hover)
				fill = light;
			c.Fill(br, fill);
			c.Stroke(br, 1, new Rgba(0x0a, 0x0a, 0x0a));
			c.Fill(RectI.From(br.Min.X + 1, br.Min.Y + 1, br.Max.X - 1, br.Min.Y + 2), light);
			c.Fill(RectI.From(br.Min.X + 1, br.Min.Y + 1, br.Min.X + 2, br.Max.Y - 1), light);
			if (label != "")
				c.TextMid(br, label, 12, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Center);
			return info.Clicked;
		}
		bool ChromeBtn(string id, string label, int width, bool active)
		{
			var br = RectI.From(x, by, x + width, by + bh);
			var ok = ChromeAt(id, label, br, active);
			x = br.Max.X + 6;
			return ok;
		}
		int TextW(string label) => c.Measure(label, 12, "chevyray", 1 << 20, TextAlign.Start).X;
		if (ChromeBtn("ssGenerate", "Generate", 79, false))
		{
			if (s.CutMode)
			{
				if (s.SelActive)
				{
					s.SetimgText = SetimgpartLine(s);
					s.ShowSetimg = true;
				}
			}
			else
			{
				s.Output = SetshapeOutput(s);
				s.ShowOutput = true;
			}
		}
		if (ChromeBtn("ssClear", "Clear", 58, false))
		{
			PushSetshapeHistory(s);
			Array.Clear(s.Tiles);
		}
		if (ChromeBtn("ssImport", "Import", 63, false))
		{
			s.ShowImport = true;
			s.ImportText.SetText("");
			s.ImportInit = true;
		}
		if (ChromeBtn("ssLoadImage", "Load Image", 91, false))
		{
			if (Host.CanChooseFolder)
			{
				ChooseSetshapeImage();
			}
			else if (Assets.Image("images/pics1.png") is { } bundled)
			{
				bundled.Retained = true;
				s.Background = bundled;
				s.BgName = "pics1.png";
				EnsureGridFitsImage(s);
			}
		}
		var cutLabel = "Setimgpart";
		var cutWidth = 90;
		if (s.CutMode)
		{
			cutLabel = "Setshape2";
			cutWidth = 88;
		}
		if (ChromeBtn("ssCut", cutLabel, cutWidth, s.CutMode))
			s.CutMode = !s.CutMode;
		if (s.CutMode)
		{
			var sr = RectI.From(x, by - 2, x + 75, by - 2 + 26);
			if (ChromeAt("ssSnap", "Snap", sr, s.Snap))
				s.Snap = !s.Snap;
			x = sr.Max.X + 6;
		}
		x += 2;
		c.Fill(RectI.From(x, by + 1, x + 1, by + bh - 1), new Rgba(0x55, 0x55, 0x55));
		x += 9;
		if (!s.CutMode)
		{
			var pr = RectI.From(x, by - 1, x + TextW("✎") + 26, by - 1 + 25);
			if (ChromeAt("ssPencil", "✎", pr, s.Pencil))
				s.Pencil = true;
			x = pr.Max.X + 6;
			var er = RectI.From(x, by - 2, x + 42, by - 2 + 26);
			c.MarkRect("ssEraser", er);
			var info = Area("ssEraser").Update(c.Frame, er, PointerCursor.Pointer);
			var fill = new Rgba(0x3a, 0x3a, 0x3a);
			if (!s.Pencil)
				fill = new Rgba(0x4a, 0x9e, 0xff);
			else if (info.Hover)
				fill = new Rgba(0x4a, 0x4a, 0x4a);
			c.Fill(er, fill);
			c.Stroke(er, 1, new Rgba(0x0a, 0x0a, 0x0a));
			c.Fill(RectI.From(er.Min.X + 1, er.Min.Y + 1, er.Max.X - 1, er.Min.Y + 2), new Rgba(0x55, 0x55, 0x55));
			c.DrawIcon(Icon("eraser", IconWhite), RectI.From(er.Min.X + 15, er.Min.Y + 7, er.Min.X + 27, er.Min.Y + 19));
			if (info.Clicked)
				s.Pencil = false;
			x = er.Max.X + 6;
		}
		var body = RectI.From(box.Min.X + 1, title.Max.Y, box.Max.X - 1, box.Max.Y - 1);
		var picker = RectI.From(body.Min.X, body.Min.Y, body.Min.X + 36, body.Max.Y);
		var canvas = body;
		if (!s.CutMode)
		{
			c.Fill(picker, new Rgba(0x2b, 0x2b, 0x2b));
			var visible = 0;
			foreach (var (id, color, desc) in SsTileTypes)
			{
				if (desc == "")
					continue;
				var sw = RectI.From(picker.Min.X + 3, picker.Min.Y + 3 + visible * 30, picker.Min.X + 31, picker.Min.Y + 31 + visible * 30);
				c.MarkRect(string.Create(CultureInfo.InvariantCulture, $"setshape.swatch:{id}"), sw);
				var info = Area(string.Create(CultureInfo.InvariantCulture, $"sstile:{id}")).Update(c.Frame, sw, PointerCursor.Pointer);
				c.Fill(sw, color);
				c.Stroke(sw, 1, new Rgba(0, 0, 0));
				if (id == s.Selected)
					c.Stroke(sw.Inset(-2), 2, new Rgba(255, 255, 255));
				else if (info.Hover)
					c.Stroke(sw, 1, c.Th.BorderHover);
				c.TextMid(sw, id.ToString(CultureInfo.InvariantCulture), 11, new Rgba(255, 255, 255), TextAlign.Center);
				if (info.Clicked)
					s.Selected = id;
				visible++;
			}
			canvas = RectI.From(picker.Max.X, canvas.Min.Y, canvas.Max.X, canvas.Max.Y);
		}
		c.MarkRect("setshape.picker", picker);
		c.MarkRect("setshape.canvas", canvas);
		c.Fill(canvas, new Rgba(0x32, 0x32, 0x32));
		var zoom = s.Zoom;
		if (zoom <= 0)
			zoom = 1;
		var cell = Math.Max(1, (int)Math.Round(16 * zoom, MidpointRounding.AwayFromZero));
		int gridW = cell * s.W, gridH = cell * s.H;
		var ox = canvas.Min.X + s.PanX;
		var oy = canvas.Min.Y + s.PanY;
		c.MarkRect("setshape.grid", RectI.From(ox, oy, ox + gridW, oy + gridH));
		c.WithClip(canvas, () =>
		{
			if (s.Background is { } background)
			{
				var dest = RectI.From(ox, oy, ox + (int)(background.Width * zoom), oy + (int)(background.Height * zoom));
				c.WithOpacity(0.9, () => c.DrawImage(background, dest, false));
			}
			var info = s.Area.Update(c.Frame, canvas, PointerCursor.Crosshair);
			if (info.Scroll.Y != 0 && info.Hover)
			{
				var oldZoom = zoom;
				var step = info.Scroll.Y < 0 ? 1.1 : 0.9;
				zoom = Math.Max(0.25, Math.Min(32, zoom * step));
				if (zoom != oldZoom)
				{
					var zr = zoom / oldZoom;
					int mx = info.Position.X, my = info.Position.Y;
					s.PanX = mx - (int)Math.Round((mx - s.PanX) * zr, MidpointRounding.AwayFromZero);
					s.PanY = my - (int)Math.Round((my - s.PanY) * zr, MidpointRounding.AwayFromZero);
					s.Zoom = zoom;
					cell = Math.Max(1, (int)Math.Round(16 * zoom, MidpointRounding.AwayFromZero));
				}
			}
			if (info.Panning && (!s.CutMode || info.Button == PointerButtons.Tertiary))
			{
				s.PanX += info.DragDelta.X;
				s.PanY += info.DragDelta.Y;
				ox += info.DragDelta.X;
				oy += info.DragDelta.Y;
			}
			var gx = info.Position.X - s.PanX;
			var gy = info.Position.Y - s.PanY;
			int px = gx / Math.Max(1, cell), py = gy / Math.Max(1, cell);
			if (info.Started && info.Button == PointerButtons.Primary && !s.CutMode)
				PushSetshapeHistory(s);
			if ((info.Pressed || info.Dragging || info.Clicked) && info.Button == PointerButtons.Primary && !s.CutMode)
			{
				if (gx >= 0 && gy >= 0 && px < s.W && py < s.H)
					s.Tiles[py * s.W + px] = s.Pencil ? s.Selected : 0;
			}
			if (s.CutMode)
				UpdateSetshapeSelection(s, info, zoom);
			for (var y = 0; y < s.H; y++)
			{
				for (var tx = 0; tx < s.W; tx++)
				{
					var id = s.Tiles[y * s.W + tx];
					if (id == 0)
						continue;
					var cr = RectI.From(ox + tx * cell, oy + y * cell, ox + (tx + 1) * cell, oy + (y + 1) * cell);
					var col = SsTileColor(id);
					c.Fill(cr, col);
					var darker = new Rgba((byte)Math.Max(0, col.R - 50), (byte)Math.Max(0, col.G - 50), (byte)Math.Max(0, col.B - 50));
					c.Stroke(cr, Math.Max(1, (int)Math.Round(zoom, MidpointRounding.AwayFromZero)), darker);
				}
			}
			var gridCol = MixToward(new Rgba(0x32, 0x32, 0x32), new Rgba(255, 255, 255), 0.28);
			if (s.CutMode)
			{
				int maxX = s.W * 16, maxY = s.H * 16;
				if (zoom >= 10)
				{
					for (var i = 0; i <= maxX; i++)
					{
						var lx = ox + (int)Math.Round(i * zoom, MidpointRounding.AwayFromZero);
						c.Fill(RectI.From(lx, oy, lx + 1, oy + gridH), WithAlphaCol(gridCol, 0.18));
					}
					for (var i = 0; i <= maxY; i++)
					{
						var ly = oy + (int)Math.Round(i * zoom, MidpointRounding.AwayFromZero);
						c.Fill(RectI.From(ox, ly, ox + gridW, ly + 1), WithAlphaCol(gridCol, 0.18));
					}
				}
				else if (zoom >= 4)
				{
					for (var i = 0; i <= maxX; i += 4)
					{
						var lx = ox + (int)Math.Round(i * zoom, MidpointRounding.AwayFromZero);
						c.Fill(RectI.From(lx, oy, lx + 1, oy + gridH), WithAlphaCol(gridCol, 0.28));
					}
					for (var i = 0; i <= maxY; i += 4)
					{
						var ly = oy + (int)Math.Round(i * zoom, MidpointRounding.AwayFromZero);
						c.Fill(RectI.From(ox, ly, ox + gridW, ly + 1), WithAlphaCol(gridCol, 0.28));
					}
				}
			}
			if (s.ShowGrid && cell >= 6)
			{
				c.Grid(RectI.From(ox, oy, ox + gridW, oy + gridH), cell, gridCol);
				c.Fill(RectI.From(ox + gridW - 1, oy, ox + gridW, oy + gridH), gridCol);
				c.Fill(RectI.From(ox, oy + gridH - 1, ox + gridW, oy + gridH), gridCol);
			}
			if (s.CutMode)
				DrawSetshapeSelection(c, s, ox, oy, zoom);
		});
		c.TextFont(RectI.From(canvas.Min.X + 8, canvas.Max.Y - 26, canvas.Max.X, canvas.Max.Y - 8), string.Create(CultureInfo.InvariantCulture, $"Zoom: {(int)Math.Round(zoom * 100, MidpointRounding.AwayFromZero)}%"), 12, "chevyray", new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Start);
		DrawSetshapeModals(c, s);
	}

	private static void UpdateSetshapeSelection(SetshapeState s, ClickInfo info, double zoom)
	{
		double wx = (info.Position.X - s.PanX) / zoom;
		double wy = (info.Position.Y - s.PanY) / zoom;
		var snapStep = 16.0;
		if (zoom >= 10)
			snapStep = 1;
		else if (zoom >= 4)
			snapStep = 4;
		double Snap(double v) => Math.Floor(v / snapStep) * snapStep;
		var secondary = info.Button == PointerButtons.Secondary;
		var shouldSnap = s.Snap || info.Shift || secondary;
		var startSel = (info.Started && info.Button == PointerButtons.Primary) || (info.PanStarted && secondary);
		var dragSel = (info.Dragging && info.Button == PointerButtons.Primary) || (info.Panning && secondary);
		var endSel = info.Released || info.PanReleased;
		if (startSel)
		{
			if (shouldSnap)
			{
				wx = Snap(wx);
				wy = Snap(wy);
			}
			s.SelMode = 1;
			s.SelDX = wx;
			s.SelDY = wy;
			s.SelEX = wx;
			s.SelEY = wy;
			if (s.SelActive)
			{
				var handle = SsSelHandleAt(s, wx, wy, zoom);
				if (handle != 0)
				{
					s.SelMode = 3;
					s.SelHandle = handle;
					s.SelStartX = s.SelX;
					s.SelStartY = s.SelY;
					s.SelStartW = s.SelW;
					s.SelStartH = s.SelH;
				}
				else if (SsPointInSel(s, wx, wy))
				{
					s.SelMode = 2;
					s.SelStartX = s.SelX;
					s.SelStartY = s.SelY;
				}
			}
			if (s.SelMode == 1)
				s.SelActive = false;
		}
		if (dragSel && s.SelMode != 0)
		{
			if (shouldSnap)
			{
				wx = Snap(wx);
				wy = Snap(wy);
			}
			switch (s.SelMode)
			{
				case 1:
					s.SelEX = wx;
					s.SelEY = wy;
					break;
				case 2:
					s.SelX = s.SelStartX + (wx - s.SelDX);
					s.SelY = s.SelStartY + (wy - s.SelDY);
					break;
				case 3:
					double x1 = s.SelStartX, y1 = s.SelStartY;
					double x2 = x1 + s.SelStartW, y2 = y1 + s.SelStartH;
					if ((s.SelHandle & 1) != 0)
						x1 = wx;
					if ((s.SelHandle & 2) != 0)
						x2 = wx;
					if ((s.SelHandle & 4) != 0)
						y1 = wy;
					if ((s.SelHandle & 8) != 0)
						y2 = wy;
					s.SelX = Math.Min(x1, x2);
					s.SelY = Math.Min(y1, y2);
					s.SelW = Math.Max(1, Math.Abs(x2 - x1));
					s.SelH = Math.Max(1, Math.Abs(y2 - y1));
					break;
			}
		}
		if (endSel && s.SelMode == 1)
		{
			double sx = Math.Min(s.SelDX, s.SelEX), sy = Math.Min(s.SelDY, s.SelEY);
			double sw = Math.Abs(s.SelEX - s.SelDX), sh = Math.Abs(s.SelEY - s.SelDY);
			if (sw > 0 && sh > 0)
			{
				s.SelX = sx;
				s.SelY = sy;
				s.SelW = sw;
				s.SelH = sh;
				s.SelActive = true;
			}
			else
			{
				s.SelActive = false;
			}
		}
		if (endSel && s.SelMode == 3)
			s.SelActive = true;
		if (endSel)
			s.SelMode = 0;
	}

	private static void DrawSetshapeSelection(UiContext c, SetshapeState s, int ox, int oy, double zoom)
	{
		static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
		var yellow = new Rgba(255, 255, 0);
		if (s.SelMode == 1)
		{
			double sx = Math.Min(s.SelDX, s.SelEX), sy = Math.Min(s.SelDY, s.SelEY);
			double sw = Math.Abs(s.SelEX - s.SelDX), sh = Math.Abs(s.SelEY - s.SelDY);
			var sr = RectI.From(ox + Round(sx * zoom), oy + Round(sy * zoom), ox + Round((sx + sw) * zoom), oy + Round((sy + sh) * zoom));
			c.Fill(sr, new Rgba(255, 255, 0, 128));
			c.Stroke(sr, 1, yellow);
			c.Text(RectI.From(sr.Min.X + 5, sr.Min.Y - 18, sr.Min.X + 130, sr.Min.Y - 2), string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Floor(sw)} x {(int)Math.Floor(sh)}"), 12, new Rgba(255, 255, 255), TextAlign.Start);
		}
		if (!s.SelActive)
			return;
		var rect = RectI.From(ox + Round(s.SelX * zoom), oy + Round(s.SelY * zoom), ox + Round((s.SelX + s.SelW) * zoom), oy + Round((s.SelY + s.SelH) * zoom));
		c.Fill(rect, new Rgba(255, 255, 0, 56));
		c.Stroke(rect, 1, yellow);
		foreach (var (hx, hy) in SsSelHandles(s))
		{
			int px = ox + Round(hx * zoom), py = oy + Round(hy * zoom);
			var hr = RectI.From(px - 4, py - 4, px + 4, py + 4);
			c.Fill(hr, new Rgba(255, 255, 255));
			c.Stroke(hr, 1, new Rgba(0x11, 0x11, 0x11));
		}
	}

	private static bool SsPointInSel(SetshapeState s, double wx, double wy) => s.SelActive && wx >= s.SelX && wx <= s.SelX + s.SelW && wy >= s.SelY && wy <= s.SelY + s.SelH;

	private static (double X, double Y)[] SsSelHandles(SetshapeState s)
	{
		double x1 = s.SelX, y1 = s.SelY;
		double x2 = s.SelX + s.SelW, y2 = s.SelY + s.SelH;
		double mx = (x1 + x2) / 2, my = (y1 + y2) / 2;
		return [(x1, y1), (x2, y1), (x1, y2), (x2, y2), (mx, y1), (mx, y2), (x1, my), (x2, my)];
	}

	private static int SsSelHandleAt(SetshapeState s, double wx, double wy, double zoom)
	{
		var half = 4 / zoom;
		int[] bits = [5, 6, 9, 10, 4, 8, 1, 2];
		var handles = SsSelHandles(s);
		for (var i = 0; i < handles.Length; i++)
		{
			if (Math.Abs(wx - handles[i].X) <= half && Math.Abs(wy - handles[i].Y) <= half)
				return bits[i];
		}
		return 0;
	}

	private static string SetimgpartLine(SetshapeState s)
	{
		var name = s.BgName != "" ? s.BgName : "imagename.png";
		return string.Create(CultureInfo.InvariantCulture, $"setimgpart({name}, {(int)Math.Floor(s.SelX)}, {(int)Math.Floor(s.SelY)}, {(int)Math.Floor(s.SelW)}, {(int)Math.Floor(s.SelH)});");
	}

	private static void AppendSetimgpart(SetshapeState s, string comment)
	{
		if (!s.SelActive)
			return;
		var line = SetimgpartLine(s);
		comment = comment.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
		if (comment != "")
			line += " // " + comment;
		if (s.SetimgText != "")
			s.SetimgText += "\n";
		s.SetimgText += line;
		s.ShowSetimg = true;
	}

	private static void EnsureGridFitsImage(SetshapeState s)
	{
		if (s.Background is null)
			return;
		var w = Math.Max(64, (s.Background.Width + 15) / 16);
		var h = Math.Max(64, (s.Background.Height + 15) / 16);
		if (w == s.W && h == s.H)
			return;
		var next = new int[w * h];
		int copyW = Math.Min(s.W, w), copyH = Math.Min(s.H, h);
		for (var y = 0; y < copyH; y++)
		{
			for (var x = 0; x < copyW; x++)
				next[x + y * w] = s.Tiles[x + y * s.W];
		}
		s.W = w;
		s.H = h;
		s.Tiles = next;
	}

	private void ChooseSetshapeImage() => Fire(async () =>
	{
		var picked = await Host.PickFileAsync(SetshapeImageExtensions).ConfigureAwait(true);
		if (picked is null || ImageCodec.Decode(picked.Content) is not { } image)
			return;
		var name = picked.Name == "" ? "imagename.png" : GoPath.Base(picked.Name);
		ImportBackground(_tool.Setshape, image, name);
	});

	/// <summary>Handles a file that was dropped on the window: a picture goes to the setshape editor when it is the active tab, anything else is opened as a document.</summary>
	public async Task HandleDroppedPathAsync(string path)
	{
		var extension = GoPath.Ext(path).ToLowerInvariant();
		if (Active >= 0 && Active < Docs.Count && Docs[Active].Kind == DocKind.Setshape && SetshapeImageExtensions.Contains(extension))
		{
			await ImportSetshapeImageFileAsync(path).ConfigureAwait(true);
			return;
		}
		try
		{
			await OpenPathAsync(path).ConfigureAwait(true);
		}
		catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or Alpaxis.Forge.Levels.LevelFormatException)
		{
			_status = failure.Message;
		}
	}

	private async Task ImportSetshapeImageFileAsync(string path)
	{
		var data = await Storage.ReadAsync(path).ConfigureAwait(true);
		if (data is null)
		{
			_status = "File not found: " + path;
			return;
		}
		if (ImageCodec.Decode(data) is not { } image)
		{
			_status = "Unsupported image: " + GoPath.Base(path);
			return;
		}
		ImportBackground(_tool.Setshape, image, GoPath.Base(path));
		_status = "Loaded " + GoPath.Base(path);
		Host.RequestFrame();
	}

	private static void ImportBackground(SetshapeState s, PixelImage image, string name)
	{
		image.Retained = true;
		s.Imported = image;
		s.Background = image;
		s.BgName = name;
		EnsureGridFitsImage(s);
	}

	private static void SeedSetshapeHistory(SetshapeState s)
	{
		if (s.HistoryInit)
			return;
		s.History = [new SetshapeHist(s.W, s.H, (int[])s.Tiles.Clone())];
		s.HistoryIdx = 0;
		s.HistoryInit = true;
	}

	private static void PushSetshapeHistory(SetshapeState s)
	{
		SeedSetshapeHistory(s);
		s.History.RemoveRange(s.HistoryIdx + 1, s.History.Count - s.HistoryIdx - 1);
		s.History.Add(new SetshapeHist(s.W, s.H, (int[])s.Tiles.Clone()));
		s.HistoryIdx = s.History.Count - 1;
		if (s.History.Count > 50)
		{
			s.History.RemoveAt(0);
			s.HistoryIdx--;
		}
	}

	private static void ApplySetshapeHist(SetshapeState s, SetshapeHist h)
	{
		s.W = h.W;
		s.H = h.H;
		s.Tiles = (int[])h.Tiles.Clone();
	}

	/// <summary>Takes back the last change of the setshape grid.</summary>
	public void UndoSetshape()
	{
		var s = _tool.Setshape;
		if (!s.HistoryInit || s.HistoryIdx <= 0)
			return;
		s.HistoryIdx--;
		ApplySetshapeHist(s, s.History[s.HistoryIdx]);
	}

	/// <summary>Brings back the change that was taken back.</summary>
	public void RedoSetshape()
	{
		var s = _tool.Setshape;
		if (!s.HistoryInit || s.HistoryIdx >= s.History.Count - 1)
			return;
		s.HistoryIdx++;
		ApplySetshapeHist(s, s.History[s.HistoryIdx]);
	}

	/// <summary>How many tile types with a name come before a type.</summary>
	public static int LenVisibleBefore(int id)
	{
		var n = 0;
		foreach (var type in SsTileTypes)
		{
			if (type.Desc == "")
				continue;
			if (type.Id == id)
				return n;
			n++;
		}
		return n;
	}

	/// <summary>Writes the grid as a setshape2 command.</summary>
	public static string SetshapeOutput(SetshapeState s)
	{
		var ind = new string(' ', Math.Max(0, s.Indent) * 2);
		var b = new StringBuilder();
		if (s.Gs1)
			b.Append(CultureInfo.InvariantCulture, $"{ind}setshape2 {s.W},{s.H},{{\n");
		else
			b.Append(CultureInfo.InvariantCulture, $"{ind}setshape2({s.W},{s.H},{{\n");
		for (var y = 0; y < s.H; y++)
		{
			b.Append(ind).Append("  ");
			for (var x = 0; x < s.W; x++)
			{
				var v = s.Tiles[y * s.W + x];
				b.Append(CultureInfo.InvariantCulture, $"{v}{(v < 10 ? " " : "")},");
			}
			b.Append('\n');
		}
		b.Append(ind).Append(s.Gs1 ? "};" : "});");
		return b.ToString();
	}

	private void DrawSetshapeModals(UiContext c, SetshapeState s)
	{
		var window = c.Frame.Window;
		if (!s.ShowOutput && !s.ShowImport && !s.ShowSetimg && !s.ShowSetimgName)
			return;
		var text = new Rgba(0xdd, 0xdd, 0xdd);
		bool Btn(string id, RectI rect, string label)
		{
			c.MarkRect(id, rect);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			var fill = info.Hover ? new Rgba(0x40, 0x40, 0x40) : new Rgba(0x35, 0x35, 0x35);
			c.Fill(rect, fill);
			c.Stroke(rect, 1, new Rgba(0x0a, 0x0a, 0x0a));
			c.Fill(RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 1, rect.Min.Y + 2), new Rgba(0x40, 0x40, 0x40));
			c.Fill(RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Min.X + 2, rect.Max.Y - 1), new Rgba(0x40, 0x40, 0x40));
			c.TextMid(rect, label, 12, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Center);
			return info.Clicked;
		}
		void Frame(RectI rect, string heading)
		{
			c.Fill(rect, new Rgba(0x1e, 0x1e, 0x1e));
			c.Stroke(rect, 1, new Rgba(0x3a, 0x3a, 0x3a));
			var t = RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 1, rect.Min.Y + 35);
			c.Fill(t, new Rgba(0x2b, 0x2b, 0x2b));
			c.TextMid(RectI.From(t.Min.X + 12, t.Min.Y, t.Max.X - 12, t.Max.Y), heading, 12, text, TextAlign.Start);
		}
		void CodeBox(RectI rect, string body)
		{
			c.Fill(rect, new Rgba(0x1a, 0x1a, 0x1a));
			c.Stroke(rect, 1, new Rgba(0x3a, 0x3a, 0x3a));
			var inner = RectI.From(rect.Min.X + 8, rect.Min.Y + 8, rect.Max.X - 8, rect.Max.Y - 8);
			if (inner.IsEmpty)
				return;
			c.WithClip(inner, () => c.TextFont(inner, body, 12, "chevyray", text, TextAlign.Start));
		}
		RectI Footer(RectI rect)
		{
			var f = RectI.From(rect.Min.X + 1, rect.Max.Y - 40, rect.Max.X - 1, rect.Max.Y - 1);
			c.Fill(RectI.From(f.Min.X, f.Min.Y, f.Max.X, f.Min.Y + 1), new Rgba(0x2a, 0x2a, 0x2a));
			return f;
		}
		bool FooterBtn(string id, RectI f, int right, int width, string label) => Btn(id, RectI.From(f.Max.X - right - width, f.Min.Y + 9, f.Max.X - right, f.Min.Y + 9 + 22), label);
		void CopyText(string value)
		{
			if (value != "")
				c.Frame.Keys.ClipboardOut = value;
		}
		var grey = new Rgba(0xaa, 0xaa, 0xaa);
		if (s.ShowOutput)
		{
			ModalBlockOnly(c, window);
			var r = Centered(window, 700, 390);
			c.MarkRect("ssOutputDialog", r);
			Frame(r, "Setshape2 Output");
			var ed = RectI.From(r.Min.X + 15, r.Min.Y + 49, r.Max.X - 15, r.Min.Y + 309);
			c.MarkRect("ssOutputEditor", ed);
			CodeBox(ed, s.Output);
			var rowY = ed.Max.Y + 10;
			c.TextMid(RectI.From(r.Min.X + 15, rowY, r.Min.X + 58, rowY + 18), "Indent:", 12, grey, TextAlign.Start);
			var sl = RectI.From(r.Min.X + 58, rowY + 4, r.Min.X + 148, rowY + 12);
			var old = s.Indent;
			var value = c.SliderTall(s.IndentSlider, sl, s.Indent, 0, 20);
			s.Indent = Clamp((int)(value + 0.5), 0, 20);
			if (s.Indent != old)
				s.Output = SetshapeOutput(s);
			c.TextMid(RectI.From(r.Min.X + 152, rowY, r.Min.X + 180, rowY + 18), s.Indent.ToString(CultureInfo.InvariantCulture), 12, grey, TextAlign.Start);
			var box = RectI.From(r.Min.X + 165, rowY - 2, r.Min.X + 178, rowY + 11);
			c.Fill(box, new Rgba(0x1a, 0x1a, 0x1a));
			c.Stroke(box, 1, new Rgba(0x55, 0x55, 0x55));
			if (s.Gs1)
				c.CheckMark(box, IconWhite);
			if (Area("ssOutGS1").Update(c.Frame, RectI.From(box.Min.X, rowY - 2, r.Min.X + 230, rowY + 16), PointerCursor.Pointer).Clicked)
			{
				s.Gs1 = !s.Gs1;
				s.Output = SetshapeOutput(s);
			}
			c.TextMid(RectI.From(box.Max.X + 6, rowY, r.Min.X + 250, rowY + 18), "GS1", 12, grey, TextAlign.Start);
			var f = Footer(r);
			if (FooterBtn("ssOutCopy", f, 12 + 58 + 8, 55, "Copy"))
				CopyText(s.Output);
			if (FooterBtn("ssOutClose", f, 12, 58, "Close"))
				s.ShowOutput = false;
		}
		if (s.ShowImport)
		{
			var r = Centered(window, 500, 369);
			c.MarkRect("ssImportDialog", r);
			Frame(r, "Import Setshape2");
			var area = RectI.From(r.Min.X + 15, r.Min.Y + 49, r.Max.X - 15, r.Min.Y + 309);
			c.MarkRect("ssImportEditor", area);
			c.Fill(area, new Rgba(0x1a, 0x1a, 0x1a));
			c.Stroke(area, 1, new Rgba(0x3a, 0x3a, 0x3a));
			var inner = RectI.From(area.Min.X + 8, area.Min.Y + 8, area.Max.X - 8, area.Max.Y - 8);
			var field = s.ImportText;
			field.Colors.Background = new Rgba(0x1a, 0x1a, 0x1a);
			field.Colors.Foreground = c.Th.Text;
			field.Colors.Selection = c.Th.SelectionBg;
			field.Colors.Line = new Rgba(0x1a, 0x1a, 0x1a);
			field.Colors.LineNumber = c.Th.Text;
			field.Size = c.Metrics.BodySize;
			field.LineHeight = 1.2;
			field.GutterGap = 0;
			c.CodeEditor(field, inner);
			if (field.Text == "")
				c.Text(RectI.From(inner.Min.X + 2, inner.Min.Y + 2, inner.Max.X - 2, inner.Min.Y + 20), "Paste setshape2 code here (GS1 or GS2)...", 12, c.Th.Placeholder, TextAlign.Start);
			var f = Footer(r);
			if (FooterBtn("ssImpOK", f, 12 + 63 + 8, 63, "Import"))
			{
				ImportSetshape(s, field.Text);
				s.ShowImport = false;
			}
			if (FooterBtn("ssImpCancel", f, 12, 63, "Cancel"))
				s.ShowImport = false;
		}
		if (s.ShowSetimgName)
		{
			ModalBlockOnly(c, window);
			var r = Centered(window, 320, 129);
			c.MarkRect("ssNameDialog", r);
			Frame(r, "Name Cut");
			var ir = RectI.From(r.Min.X + 15, r.Min.Y + 49, r.Max.X - 15, r.Min.Y + 75);
			c.Fill(ir, new Rgba(0x25, 0x25, 0x25));
			c.Stroke(ir, 1, new Rgba(0x44, 0x44, 0x44));
			c.Input(s.SetimgNameInput, RectI.From(ir.Min.X + 7, ir.Min.Y + 1, ir.Max.X - 7, ir.Max.Y - 1), "", "comment name");
			var f = Footer(r);
			if (FooterBtn("ssNameAdd", f, 12 + 58 + 8, 48, "Add"))
			{
				AppendSetimgpart(s, s.SetimgNameInput.Text);
				s.ShowSetimgName = false;
			}
			if (FooterBtn("ssNameClose", f, 12, 58, "Close"))
				s.ShowSetimgName = false;
		}
		if (s.ShowSetimg)
		{
			ModalBlockOnly(c, window);
			var r = Centered(window, 420, 363);
			c.MarkRect("ssSetimgDialog", r);
			Frame(r, "Setimgpart Output");
			var line = s.SetimgText == "" ? SetimgpartLine(s) : s.SetimgText;
			var ed = RectI.From(r.Min.X + 15, r.Min.Y + 49, r.Max.X - 15, r.Min.Y + 309);
			c.MarkRect("ssSetimgEditor", ed);
			CodeBox(ed, line);
			var f = Footer(r);
			if (FooterBtn("ssCutCopy", f, 12 + 58 + 8, 55, "Copy"))
				CopyText(line);
			if (FooterBtn("ssCutClose", f, 12, 58, "Close"))
				s.ShowSetimg = false;
		}
	}

	private static void ImportSetshape(SetshapeState s, string text)
	{
		var open = text.IndexOf('{', StringComparison.Ordinal);
		var close = text.LastIndexOf('}');
		if (open < 0 || close <= open)
			return;
		var head = text[..open].Trim().Replace("setshape2", "", StringComparison.Ordinal).Trim('(', ')', ' ');
		var parts = head.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
		int w = s.W, h = s.H;
		if (parts.Length >= 2)
		{
			w = GoNumber.Atoi(parts[0]);
			h = GoNumber.Atoi(parts[1]);
		}
		if (w <= 0)
			w = 64;
		if (h <= 0)
			h = 64;
		w = Math.Max(64, w);
		h = Math.Max(64, h);
		var tiles = new int[w * h];
		var values = text[(open + 1)..close].Split([',', '\n', '\r', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
		for (var i = 0; i < values.Length && i < tiles.Length; i++)
			tiles[i] = GoNumber.Atoi(values[i]);
		PushSetshapeHistory(s);
		s.W = w;
		s.H = h;
		s.Tiles = tiles;
		s.PanX = 0;
		s.PanY = 0;
		s.Zoom = 1;
	}
}
