using System;
using System.Collections.Generic;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private bool _shotOpen;
	private bool _shotNpcs = true;
	private bool _shotChars = true;
	private bool _shotSigns;
	private bool _shotLinks;
	private bool _shotChests = true;

	/// <summary>Opens the screenshot options.</summary>
	public void ExportScreenshot()
	{
		if (ActiveLevel() is null)
			return;
		CloseModals();
		_shotOpen = true;
		_shotNpcs = true;
		_shotChars = true;
		_shotSigns = false;
		_shotLinks = false;
		_shotChests = true;
	}

	private PixelImage ScreenshotImage(LevelDocument level)
	{
		var fullWidth = level.Level.Width * 16;
		var fullHeight = level.Level.Height * 16;
		var viewWidth = Math.Min(fullWidth, 4096);
		var viewHeight = Math.Min(fullHeight, 4096);
		var option = new RenderOptions { ShowNpcs = _shotNpcs, HideCharacters = !_shotChars, ShowSigns = _shotSigns, ShowLinks = _shotLinks, HideChests = !_shotChests, ShowPlaceholders = ShowPlaceholders, NickSize = NickFontSize, ChatSize = ChatFontSize };
		var image = new PixelImage(fullWidth, fullHeight, new byte[fullWidth * fullHeight * 4], true);
		for (var y = 0; y < fullHeight; y += viewHeight)
		{
			for (var x = 0; x < fullWidth; x += viewWidth)
			{
				var part = Offscreen.Render(viewWidth, viewHeight, _theme, _metrics, _remap, c =>
				{
					c.Fill(RectI.From(0, 0, viewWidth, viewHeight), new Rgba(0, 0, 0));
					c.WithOffset(-x, -y, () =>
					{
						Renderer.DrawTilesAt(c, level, RectI.From(x, y, x + viewWidth, y + viewHeight));
						foreach (var item in level.Level.Objects)
						{
							var at = level.Placed(item);
							Renderer.DrawObject(c, new PointI((int)(at.X * 16), (int)(at.Y * 16) + level.TerrainOffset((int)at.X, (int)at.Y)), item, 1, option);
						}
					});
				});
				Compositor.DrawSource(image, RectI.From(x, y, x + viewWidth, y + viewHeight), part, new PointI(0, 0));
			}
		}
		return image;
	}

	private void SaveScreenshot()
	{
		var level = ActiveLevel();
		if (level is null)
			return;
		byte[] png;
		try
		{
			png = ImageCodec.EncodePng(ScreenshotImage(level));
		}
		catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
		{
			_status = "Screenshot failed: " + failure.Message;
			return;
		}
		var name = level.Name != "" ? GoPath.Base(level.Name).TrimStart('*') : "level";
		var extension = GoPath.Ext(name);
		var baseName = extension == "" ? name : name[..^extension.Length];
		Fire(async () =>
		{
			if (await Host.SaveFileAsync(baseName + ".png", png).ConfigureAwait(true) is { } saved)
				_status = "Exported " + saved.Name;
		});
	}

	private void DrawScreenshotDialog(UiContext c, RectI window)
	{
		ModalBlockOnly(c, window);
		int Dp(int value) => c.Dp(value);
		var size = new PointI(Dp(240), Dp(228));
		var r = RectI.From(0, 0, size.X, size.Y).Add(window.Min + new PointI((window.Dx - size.X) / 2, (window.Dy - size.Y) / 2));
		c.MarkRect("screenshot.dialog", r);
		Area("shot.box").Update(c.Frame, r);
		var ink = new Rgba(0xe0, 0xe0, 0xe0);
		c.Fill(r, new Rgba(0x2b, 0x2b, 0x2b));
		c.Stroke(r, 2, new Rgba(0x55, 0x55, 0x55));
		c.TextMid(RectI.From(r.Min.X + Dp(24), r.Min.Y + Dp(21), r.Max.X, r.Min.Y + Dp(39)), "Screenshot Options", 12, ink, TextAlign.Start);
		var y = r.Min.Y + Dp(36);
		(string Id, string Label, Func<bool> Get, Action<bool> Set)[] rows =
		[
			("shot.npcs", "Show NPCs / Baddies", () => _shotNpcs, value => _shotNpcs = value),
			("shot.chars", "Show Characters", () => _shotChars, value => _shotChars = value),
			("shot.signs", "Show Signs", () => _shotSigns, value => _shotSigns = value),
			("shot.links", "Show Links", () => _shotLinks, value => _shotLinks = value),
			("shot.chests", "Show Chests", () => _shotChests, value => _shotChests = value),
		];
		foreach (var (id, label, get, set) in rows)
		{
			var row = RectI.From(r.Min.X + Dp(24), y, r.Max.X - Dp(24), y + Dp(26));
			y = row.Max.Y;
			c.MarkRect(id, row);
			var info = Area(id).Update(c.Frame, row, PointerCursor.Pointer);
			if (info.Clicked)
				set(!get());
			var box = RectI.From(row.Min.X + Dp(1), row.Min.Y + Dp(7), row.Min.X + Dp(14), row.Min.Y + Dp(20));
			if (get())
			{
				c.Fill(box, new Rgba(0, 0x75, 0xff));
				c.CheckMark(box, IconWhite);
			}
			else
			{
				c.Fill(box, new Rgba(255, 255, 255));
				c.Stroke(box, 1, new Rgba(0x76, 0x76, 0x76));
			}
			c.TextMid(RectI.From(box.Max.X + Dp(7), row.Min.Y, row.Max.X, row.Max.Y), label, 12, ink, TextAlign.Start);
		}
		bool Button(string id, string label, RectI rect)
		{
			c.MarkRect(id, rect);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			var background = info.Hover ? new Rgba(0xe5, 0xe5, 0xe5) : new Rgba(0xef, 0xef, 0xef);
			c.Bevel(rect, background, new Rgba(0x76, 0x76, 0x76), info.Pressed && info.Hover);
			c.TextMid(rect, label, 12, new Rgba(0, 0, 0), TextAlign.Center);
			return info.Clicked;
		}
		var buttonY = r.Min.Y + Dp(178);
		if (Button("shot.save", "Save", RectI.From(r.Max.X - Dp(184), buttonY, r.Max.X - Dp(114), buttonY + Dp(28))))
		{
			_shotOpen = false;
			SaveScreenshot();
		}
		if (Button("shot.cancel", "Cancel", RectI.From(r.Max.X - Dp(104), buttonY, r.Max.X - Dp(27), buttonY + Dp(28))))
			_shotOpen = false;
	}
}
