using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private Doc? _snapDoc;
	private PixelImage? _snapImage;

	/// <summary>Takes a picture of the document being dragged by its tab, once per drag.</summary>
	private void CaptureTabPreview(UiContext c, PointI size)
	{
		var index = _tabBar.DragFrom;
		if (index < 0 || index >= Docs.Count || _snapDoc == Docs[index] || size.X <= 0 || size.Y <= 0)
			return;
		_snapDoc = Docs[index];
		_snapImage = null;
		var savedActive = Active;
		var savedBottom = _tabsBottom;
		var savedDrag = (_tabBar.DragFrom, _tabBar.DragActive, _tabBar.DragX, _tabBar.DragY);
		PixelImage shot;
		try
		{
			Active = index;
			_tabsBottom = 0;
			shot = Offscreen.Render(size.X, size.Y, _theme, _metrics, _remap, ui =>
			{
				ui.Fill(RectI.From(0, 0, size.X, size.Y), _theme.WindowBg);
				DrawDocument(ui, RectI.From(0, 0, size.X, size.Y));
			});
			var bottom = _tabsBottom;
			if (bottom <= 0 || bottom >= size.Y)
				return;
			var rows = size.Y - bottom;
			var pixels = new byte[size.X * rows * 4];
			Array.Copy(shot.Pixels, bottom * size.X * 4, pixels, 0, pixels.Length);
			_snapImage = new PixelImage(size.X, rows, pixels, shot.Premultiplied);
		}
		finally
		{
			Active = savedActive;
			_tabsBottom = savedBottom;
			(_tabBar.DragFrom, _tabBar.DragActive, _tabBar.DragX, _tabBar.DragY) = savedDrag;
		}
	}

	/// <summary>Paints the floating tab and scaled document picture that follow the pointer during a tab drag.</summary>
	private void DrawTabDragPreview(UiContext c)
	{
		var index = _tabBar.DragFrom;
		if (!_tabBar.DragActive || index < 0 || index >= Docs.Count || _snapDoc != Docs[index])
			return;
		var doc = Docs[index];
		int Px(int value) => c.Dp(value);
		var head = Px(28);
		var headWidth = c.Measure(doc.Title, _metrics.BodySize, _metrics.FontName, 1 << 20, TextAlign.Start).X + Px(58);
		var view = new PointI(0, 0);
		if (_snapImage is { } snap && snap.Width > 0 && snap.Height > 0)
		{
			var scale = Math.Min(Math.Min(Px(360) / (double)snap.Width, Px(220) / (double)snap.Height), 1);
			view = new PointI(Math.Max(1, (int)GoMath.Round(snap.Width * scale)), Math.Max(1, (int)GoMath.Round(snap.Height * scale)));
		}
		var width = Math.Max(view.X, Math.Min(Math.Max(headWidth, Px(180)), Px(360))) + 2;
		var origin = new PointI(_tabBar.DragX + 14, _tabBar.DragY + 16);
		var box = RectI.From(0, 0, width, head + view.Y + 2);
		c.WithOffset(origin.X, origin.Y, () =>
		{
			for (var spread = Px(11); spread > 0; spread -= 2)
			{
				var grown = RectI.From(box.Min.X - spread + Px(5), box.Min.Y + Px(10) - spread + Px(5), box.Max.X + spread - Px(5), box.Max.Y + Px(10) + spread - Px(5));
				c.FillRounded(grown, Px(4) + spread, new Rgba(0, 0, 0, 18));
			}
			c.FillRounded(box, Px(4), new Rgba(0x2b, 0x2b, 0x2b, 0xfa));
			c.Frame.WithClip(box, () =>
			{
				var tx = Px(17);
				if (DocIcon(doc) is { } icon)
				{
					c.DrawIcon(icon, RectI.From(tx, (head - Px(18)) / 2, tx + Px(18), (head + Px(18)) / 2));
					tx += Px(24);
				}
				c.TextMid(RectI.From(tx, 1, width - Px(8), head), doc.Title, _metrics.BodySize, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Start);
				c.Fill(RectI.From(0, head, width, head + 1), new Rgba(0x1a, 0x1a, 0x1a));
				if (view.Y > 0 && _snapImage is { } image)
				{
					var area = RectI.From(1, head + 1, width - 1, head + 1 + view.Y);
					c.Fill(area, new Rgba(0x1f, 0x21, 0x26));
					c.DrawImage(image, RectI.From(1, head + 1, 1 + view.X, head + 1 + view.Y), false);
				}
				var light = new Rgba(0x40, 0x40, 0x40);
				var dark = new Rgba(0x0a, 0x0a, 0x0a);
				c.Fill(RectI.From(0, box.Max.Y - 1, width, box.Max.Y), dark);
				c.Fill(RectI.From(width - 1, 0, width, box.Max.Y), dark);
				c.Fill(RectI.From(0, 0, width, 1), light);
				c.Fill(RectI.From(0, 0, 1, box.Max.Y), light);
			});
		});
	}
}
