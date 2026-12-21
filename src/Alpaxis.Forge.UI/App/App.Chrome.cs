using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static Rgba IconWhite { get; set; } = new(0xff, 0xff, 0xff);

	/// <summary>A button of the title bar.</summary>
	/// <param name="Id">The id.</param>
	/// <param name="Icon">The icon.</param>
	/// <param name="Tip">The hint.</param>
	/// <param name="Size">The icon size.</param>
	/// <param name="Smooth">Whether the icon is drawn with interpolation.</param>
	/// <param name="Act">What it does.</param>
	private sealed record UtilityButton(string Id, PixelImage? Icon, string Tip, int Size, bool Smooth, Action Act);

	private void DrawTitleBar(UiContext c, RectI r)
	{
		c.Fill(r, _theme.TitleBar);
		c.Fill(RectI.From(r.Min.X, r.Max.Y - 1, r.Max.X, r.Max.Y), _theme.TitleBorder);
		var width = c.Dp(_metrics.WinButtonWidth);
		var x = r.Max.X;
		var closeRect = RectI.From(x - width, r.Min.Y, x, r.Max.Y);
		x -= width;
		var maxRect = RectI.From(x - width, r.Min.Y, x, r.Max.Y);
		x -= width;
		var minRect = RectI.From(x - width, r.Min.Y, x, r.Max.Y);
		x -= width;
		var titleInk = new Rgba(0x9a, 0x9a, 0x9e);
		var titleHover = new Rgba(0x3a, 0x3a, 0x3e);
		var hoverInk = new Rgba(0xe0, 0xe0, 0xe0);
		var white = new Rgba(0xff, 0xff, 0xff);
		bool Control(string id, RectI rect, Rgba hover, Rgba over, Action<(double X, double Y), Rgba> glyph)
		{
			c.MarkRect(id, rect);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			var ink = titleInk;
			if (info.Hover)
			{
				c.Fill(rect, hover);
				ink = over;
			}
			glyph((rect.Min.X + (rect.Dx - 12) / 2, rect.Min.Y + (rect.Dy - 12) / 2), ink);
			return info.Clicked;
		}
		void Strokes((double X, double Y) origin, Rgba ink, double lineWidth, params (double X, double Y)[][] lines)
		{
			foreach (var line in lines)
			{
				var points = new (double X, double Y)[line.Length];
				for (var index = 0; index < line.Length; index++)
					points[index] = (line[index].X * 1.2 + origin.X, line[index].Y * 1.2 + origin.Y);
				c.Painter.StrokePolyline(points, lineWidth, c.Map(ink));
			}
		}
		if (Control("winClose", closeRect, new Rgba(0xc4, 0x2b, 0x1c), white, (p, ink) => Strokes(p, ink, 1.44, [(1, 1), (9, 9)], [(9, 1), (1, 9)])))
			Host.Close();
		if (Control("winMax", maxRect, titleHover, hoverInk, (p, ink) => Strokes(p, ink, 1.2, [(0.5, 0.5), (9.5, 0.5), (9.5, 9.5), (0.5, 9.5), (0.5, 0.5), (9.5, 0.5)])))
			ToggleMaximize();
		if (Control("winMin", minRect, titleHover, hoverInk, (p, ink) => Strokes(p, ink, 1.2, [(0, 5), (10, 5)])))
			Host.Minimize();
		var tools = new List<UtilityButton>(UtilityButtons());
		tools.AddRange(McpTitleButtons());
		tools.Add(new UtilityButton("tbAbout", Icon("circle-question", titleInk), "About Forge", 16, true, ToggleAbout));
		for (var index = tools.Count - 1; index >= 0; index--)
		{
			var tool = tools[index];
			var buttonWidth = tool.Id switch
			{
				"tbBeautify" => 31,
				"tbMcp" => 36,
				"tbAbout" => 41,
				_ => 39,
			};
			buttonWidth = c.Dp(buttonWidth);
			var rect = RectI.From(x - buttonWidth, r.Min.Y, x, r.Max.Y - 1);
			x -= buttonWidth;
			c.MarkRect("titlebar:" + tool.Id, rect);
			var area = Area("title:" + tool.Id);
			var info = area.Update(c.Frame, rect, PointerCursor.Pointer);
			var icon = tool.Icon;
			if (tool.Id == "tbReference")
				icon = Icon("book-outline", titleInk);
			if (info.Hover)
			{
				if (tool.Id == "tbReference")
					icon = Icon("book-outline", hoverInk);
				c.Fill(rect, titleHover);
				if (!info.Pressed && !info.Clicked)
					c.Tooltip(tool.Tip, area.LastPos);
				if (tool.Id == "tbAbout")
					icon = Icon("circle-question", hoverInk);
			}
			c.Fill(RectI.From(rect.Max.X - 1, rect.Min.Y, rect.Max.X, rect.Max.Y), new Rgba(0x2a, 0x2a, 0x2a));
			var size = tool.Id switch
			{
				"tbParticle" or "tbLevelGen" => 19,
				"tbShapes" => 18,
				"tbMcp" => 15,
				"tbAbout" => 16,
				_ => 14,
			};
			var pixels = c.Dp(size);
			var iconRect = RectI.From(0, 0, pixels, pixels).Add(new PointI(rect.Min.X + (rect.Dx - pixels) / 2, rect.Min.Y + (rect.Dy - pixels) / 2));
			if (tool.Smooth)
				c.DrawIconSmooth(icon, iconRect);
			else
				c.DrawIcon(icon, iconRect);
			if (info.Clicked)
				tool.Act();
		}
		var title = _shownTitle;
		var titleSize = c.Measure(title, _metrics.TitleSize, _metrics.FontName, 1 << 20, TextAlign.Start);
		const int TitleIcon = 24;
		const int TitleGap = 6;
		var groupWidth = TitleIcon + TitleGap + titleSize.X;
		var start = r.Min.X + (r.Dx - groupWidth) / 2;
		var iconY = r.Min.Y + (r.Dy - TitleIcon) / 2;
		c.DrawImage(Assets.Favicon(), RectI.From(start, iconY, start + TitleIcon, iconY + TitleIcon), true);
		var textY = r.Min.Y + (r.Dy - titleSize.Y) / 2 + 1;
		c.Text(RectI.From(start + TitleIcon + TitleGap, textY, start + TitleIcon + TitleGap + titleSize.X + 2, textY + titleSize.Y + 2), title, _metrics.TitleSize, _theme.TitleText, TextAlign.Start);
		var drag = RectI.From(r.Min.X, r.Min.Y, x, r.Max.Y);
		var dragInfo = Area("titleDrag").Update(c.Frame, drag);
		if (dragInfo.Double)
			ToggleMaximize();
		else if (dragInfo.Started)
			Host.BeginMove();
	}

	private List<UtilityButton> UtilityButtons()
	{
		PixelImage? Bitmap(string name) => Assets.Image("icons/" + name + ".png") ?? Icon(name, _theme.ChromeText);
		return
		[
			new("tbParticle", Bitmap("particleemu"), "Particle Emulator", 20, false, () => OpenUtility(DocKind.Particle, "Particle Emulator")),
			new("tbLevelGen", Bitmap("levelgen"), "Level Generator", 20, false, () => OpenUtility(DocKind.LevelGen, "Level Generator")),
			new("tbShapes", Bitmap("setshape"), "Setshape2 Editor", 20, false, () => OpenUtility(DocKind.Setshape, "Setshape2")),
			new("tbGmap", Bitmap("gmapgen"), "Gmap Generator", 20, false, () =>
			{
				CloseModals();
				ShowGmap = true;
			}),
			new("tbBeautify", Icon("code", IconWhite), "Code Beautify", 14, true, () => OpenUtility(DocKind.Beautify, "Code Beautify")),
			new("tbReference", Icon("book-outline", IconWhite), "GScript Reference", 14, true, () => OpenReference()),
		];
	}

	private void ToggleAbout()
	{
		var was = ShowAbout;
		CloseModals();
		ShowAbout = !was;
	}

	private void ToggleMaximize()
	{
		Host.ToggleMaximize();
		_maximized = !_maximized;
	}

	/// <summary>Opens a utility document, or switches to it when it is open.</summary>
	public void OpenUtility(DocKind kind, string title)
	{
		for (var index = 0; index < Docs.Count; index++)
		{
			if (Docs[index].Kind == kind)
			{
				Active = index;
				return;
			}
		}
		Docs.Add(new Doc { Kind = kind, Title = title });
		Active = Docs.Count - 1;
	}

	private void DrawUtility(UiContext c, RectI r, Doc doc)
	{
		c.Fill(r, _theme.WindowBg);
		switch (doc.Kind)
		{
			case DocKind.Particle:
				DrawParticle(c, r);
				break;
			case DocKind.LevelGen:
				DrawLevelGen(c, r);
				break;
			case DocKind.GmapGen:
				DrawGmapGen(c, r);
				break;
			case DocKind.Setshape:
				DrawSetshape(c, r);
				break;
			case DocKind.Beautify:
				DrawBeautify(c, r);
				break;
			case DocKind.Motion:
				DrawMotion(c, r);
				break;
			default:
				c.Text(RectI.From(r.Min.X, r.Min.Y + 40, r.Max.X, r.Min.Y + 80), doc.Title, 16, c.Th.Text, TextAlign.Center);
				break;
		}
	}

	private void DrawDocTabs(UiContext c, RectI r)
	{
		c.MarkRect("tabs", r);
		_tabsBottom = r.Max.Y;
		var items = new List<TabItem>(Docs.Count);
		foreach (var doc in Docs)
			items.Add(new TabItem(doc.Title, DocIcon(doc), true));
		var action = c.TabBar(_tabBar, r, items, Active);
		if (action == -1)
			return;
		if (action >= 0)
		{
			Active = action;
			_status = Docs[Active].Title;
		}
		else if (action <= -1000)
		{
			var n = -action - 1000;
			MoveDoc(n / 100, n % 100);
		}
		else
		{
			CloseDoc(-2 - action);
		}
	}

	private PixelImage? DocIcon(Doc doc)
	{
		switch (doc.Kind)
		{
			case DocKind.Level:
				return Assets.Image("icons/rcfiles_nw.png");
			case DocKind.Gani:
				return Assets.Image("icons/actor_glyph.png") ?? Assets.IconTinted("user", 32, new Rgba(0xe0, 0xe0, 0xe0));
			case DocKind.Setshape:
				return Assets.Image("icons/setshape.png");
			case DocKind.LevelGen:
				return Assets.Image("icons/levelgen.png");
			case DocKind.Particle:
				return Assets.Image("icons/particleemu.png");
			case DocKind.Motion:
				return Assets.IconTinted("user", 32, new Rgba(224, 224, 224));
			case DocKind.Beautify or DocKind.Script:
				return Assets.IconTinted("code", 32, new Rgba(224, 224, 224));
		}
		return null;
	}
}
