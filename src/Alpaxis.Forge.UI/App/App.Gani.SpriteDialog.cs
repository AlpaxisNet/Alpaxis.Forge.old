using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The first of two texts that is not empty.</summary>
	private static string FirstNonEmpty(string? first, string second) => string.IsNullOrEmpty(first) ? second : first;

	private void GaniSpriteDialogOpen(Animation animation, GaniView view, bool edit)
	{
		view.SpriteDialog = true;
		view.SpriteEdit = edit;
		view.SpriteSel = view.Selected;
		view.SpriteInputs = [];
		view.SpriteZoom = 1;
		view.SpriteSource = 0;
		if (animation.Sprites.TryGetValue(view.Selected, out var sprite) && edit)
		{
			var index = Array.IndexOf(SpriteTypes, SpriteTypeName(sprite));
			if (index >= 0)
				view.SpriteSource = index;
		}
	}

	private static string SpriteDefaultImage(string source, Animation animation)
	{
		switch (source)
		{
			case "SPRITES":
				return "sprites.png";
			case "BODY":
				return "body.png";
			case "HEAD":
				return FirstNonEmpty(animation.Defaults.GetValueOrDefault("HEAD"), "head0.png");
			case "SWORD":
				return FirstNonEmpty(animation.Defaults.GetValueOrDefault("SWORD"), "sword1.png");
			case "SHIELD":
				return FirstNonEmpty(animation.Defaults.GetValueOrDefault("SHIELD"), "shield1.png");
			case "HORSE":
				return FirstNonEmpty(animation.Defaults.GetValueOrDefault("HORSE"), "horse.png");
			case "PICS":
				return "pics1.png";
		}
		return source.StartsWith("ATTR", StringComparison.Ordinal) ? animation.Defaults.GetValueOrDefault(source) ?? "" : "";
	}

	private PixelImage? LoadSpriteImage(string source, string custom, Animation animation)
	{
		var name = source != "CUSTOM" ? SpriteDefaultImage(source, animation) : custom;
		if (name == "")
			return null;
		foreach (var candidate in new[] { "images/" + name, name })
		{
			var image = Assets.Image(candidate);
			if (image is not null)
				return image;
		}
		return null;
	}

	private InputState SpriteDialogField(GaniView view, string key, string initial)
	{
		if (!view.SpriteInputs.TryGetValue(key, out var state))
		{
			state = new InputState();
			state.SetText(initial);
			view.SpriteInputs[key] = state;
		}
		return state;
	}

	private void DrawGaniSpriteDialog(UiContext c, RectI window, Animation animation, GaniView view)
	{
		animation.Sprites.TryGetValue(view.Selected, out var sprite);
		var w = c.Dp(780);
		var h = c.Dp(875);
		if (h > window.Dy - 20)
			h = window.Dy - 20;
		if (w > window.Dx - 20)
			w = window.Dx - 20;
		var r = Rc(window.Min.X + (window.Dx - w) / 2, window.Min.Y + (window.Dy - h) / 2, window.Min.X + (window.Dx - w) / 2 + w, window.Min.Y + (window.Dy - h) / 2 + h);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.Border);
		var title = Rc(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 34);
		c.Fill(title, c.Th.DialogTitle);
		var label = view.SpriteEdit ? "Edit Sprite" : "Add Sprite";
		c.DrawIcon(Icon("pencil", IconWhite), Rc(title.Min.X + 10, title.Min.Y + 9, title.Min.X + 26, title.Min.Y + 25));
		c.Text(Rc(title.Min.X + 32, title.Min.Y, title.Max.X - 40, title.Max.Y), label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		if (Area("gsdClose").Update(c.Frame, Rc(title.Max.X - 32, title.Min.Y + 4, title.Max.X - 4, title.Min.Y + 30), PointerCursor.Pointer).Clicked)
		{
			view.SpriteDialog = false;
			return;
		}
		c.DrawIcon(Icon("times", c.Th.TextDim), Rc(title.Max.X - 28, title.Min.Y + 11, title.Max.X - 14, title.Min.Y + 25));
		var leftWidth = Math.Min(c.Dp(320), r.Dx / 2);
		var left = Rc(r.Min.X + 2, title.Max.Y + 2, r.Min.X + 2 + leftWidth, r.Max.Y - 42);
		var right = Rc(left.Max.X + 2, title.Max.Y + 2, r.Max.X - 2, r.Max.Y - 42);
		c.Fill(left, c.Th.DialogBg);
		c.Fill(right, c.Th.PanelDark);
		var nextIndex = 0;
		foreach (var value in animation.Order)
		{
			if (value >= nextIndex)
				nextIndex = value + 1;
		}
		int initLeft = 0, initTop = 0, initW = 32, initH = 32;
		var initComment = "New Sprite";
		var initIndex = nextIndex;
		var initCustom = "";
		var initZoom = 1.0;
		var initRotate = 0.0;
		double initSx = 1.0, initSy = 1.0;
		var initMode = "";
		var initColorEnabled = false;
		int initR = 255, initG = 255, initB = 255, initA = 255;
		if (view.SpriteEdit && sprite is not null)
		{
			initLeft = sprite.Left;
			initTop = sprite.Top;
			initW = sprite.Width;
			initH = sprite.Height;
			initComment = sprite.Comment;
			initIndex = sprite.Index;
			if (sprite.Type == "CUSTOM")
				initCustom = sprite.CustomImage;
			initZoom = sprite.Zoom;
			if (initZoom <= 0)
				initZoom = 1;
			initRotate = sprite.Rotation;
			if (sprite.XScale != 0)
				initSx = sprite.XScale;
			if (sprite.YScale != 0)
				initSy = sprite.YScale;
			if (sprite.Mode is { } mode)
				initMode = mode.ToString(CultureInfo.InvariantCulture);
			if (sprite.ColorEffect is { } tint)
			{
				initColorEnabled = true;
				initR = (int)(tint[0] * 255);
				initG = (int)(tint[1] * 255);
				initB = (int)(tint[2] * 255);
				initA = (int)(tint[3] * 255);
			}
		}
		static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
		SpriteDialogField(view, "source", SpriteTypes[view.SpriteSource]);
		SpriteDialogField(view, "image", initCustom);
		SpriteDialogField(view, "comment", initComment);
		SpriteDialogField(view, "index", N(initIndex));
		SpriteDialogField(view, "left", N(initLeft));
		SpriteDialogField(view, "top", N(initTop));
		SpriteDialogField(view, "width", N(initW));
		SpriteDialogField(view, "height", N(initH));
		SpriteDialogField(view, "cols", "1");
		SpriteDialogField(view, "colsep", "0");
		SpriteDialogField(view, "rows", "1");
		SpriteDialogField(view, "rowsep", "0");
		SpriteDialogField(view, "zoom", G(initZoom));
		SpriteDialogField(view, "rotate", G(initRotate));
		SpriteDialogField(view, "stretchx", G(initSx));
		SpriteDialogField(view, "stretchy", G(initSy));
		SpriteDialogField(view, "colorR", N(initR));
		SpriteDialogField(view, "colorG", N(initG));
		SpriteDialogField(view, "colorB", N(initB));
		SpriteDialogField(view, "colorA", N(initA));
		SpriteDialogField(view, "mode", initMode);
		var values = new Dictionary<string, string>();
		var x0 = left.Min.X + 10;
		var x1 = left.Max.X - 8;
		var y = left.Min.Y + 8;
		var lx1 = x0 + 100;
		void Field(string labelText, string key)
		{
			if (y + 24 > left.Max.Y)
				return;
			c.Text(Rc(x0, y, lx1 - 4, y + 22), labelText, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
			values[key] = c.Input(SpriteDialogField(view, key, ""), Rc(lx1, y, x1, y + 22), "", "").Text;
			y += 24;
		}
		c.Text(Rc(x0, y, lx1 - 4, y + 22), "Image Source:", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		DropdownButton(c, "gsdSource", Rc(lx1, y, x1, y + 22), SpriteTypes[view.SpriteSource], SpriteTypes, view.SpriteSource, index =>
		{
			if (index >= 0 && index < SpriteTypes.Length)
			{
				view.SpriteSource = index;
				values["source"] = SpriteTypes[index];
			}
		});
		values["source"] = SpriteTypes[view.SpriteSource];
		y += 24;
		Field("Image File:", "image");
		Field("Comment:", "comment");
		Field("Sprite Index:", "index");
		void Group(string text)
		{
			if (y + 22 > left.Max.Y)
				return;
			c.Text(Rc(x0, y, x1, y + 20), text, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			y += 20;
		}
		Group("Sprite Size");
		Field("Left:", "left");
		Field("Top:", "top");
		Field("Width:", "width");
		Field("Height:", "height");
		Group("Grid Settings");
		Field("Columns:", "cols");
		Field("Column Separation:", "colsep");
		Field("Rows:", "rows");
		Field("Row Separation:", "rowsep");
		Group("Effects");
		if (y + 24 <= left.Max.Y)
		{
			c.Text(Rc(x0, y, lx1 - 4, y + 22), "Color Enabled:", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
			var on = c.Checkbox(Bs("gsdColorOn"), Rc(lx1, y, lx1 + 120, y + 20), "Color", initColorEnabled);
			values["colorOn"] = on ? "true" : "false";
			y += 24;
		}
		Field("Color R:", "colorR");
		Field("Color G:", "colorG");
		Field("Color B:", "colorB");
		Field("Color A:", "colorA");
		Field("Zoom:", "zoom");
		Field("Rotate:", "rotate");
		if (y + 24 <= left.Max.Y)
		{
			c.Text(Rc(x0, y, lx1 - 4, y + 22), "Mode:", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
			string[] modeValues = ["", "0", "1", "2"];
			var current = view.SpriteInputs["mode"].Editor.Text;
			var modeIndex = Math.Max(0, Array.IndexOf(modeValues, current));
			DropdownButton(c, "gsdMode", Rc(lx1, y, x1, y + 22), SpriteModes[modeIndex], SpriteModes, modeIndex, index =>
			{
				if (index >= 0 && index < modeValues.Length)
					view.SpriteInputs["mode"].SetText(modeValues[index]);
			});
			y += 24;
		}
		Field("StretchX:", "stretchx");
		Field("StretchY:", "stretchy");
		foreach (var (key, input) in view.SpriteInputs)
			values[key] = input.Editor.Text;
		values["source"] = SpriteTypes[view.SpriteSource];
		values["mode"] = view.SpriteInputs["mode"].Editor.Text;

		c.Text(Rc(right.Min.X + 8, right.Min.Y + 6, right.Max.X - 8, right.Min.Y + 24), "Preview:", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		var zoomBar = Rc(right.Max.X - 190, right.Min.Y + 4, right.Max.X - 8, right.Min.Y + 26);
		if (c.Button(Bs("gsdCenter"), Rc(zoomBar.Min.X, zoomBar.Min.Y, zoomBar.Min.X + 30, zoomBar.Max.Y), "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon("crosshairs", IconWhite), IconSize = 11 }))
			view.SpriteZoom = 1;
		if (c.Button(Bs("gsdZoomOut"), Rc(zoomBar.Min.X + 34, zoomBar.Min.Y, zoomBar.Min.X + 64, zoomBar.Max.Y), "-", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }) && view.SpriteZoom > 1)
			view.SpriteZoom--;
		c.TextMid(Rc(zoomBar.Min.X + 66, zoomBar.Min.Y, zoomBar.Min.X + 126, zoomBar.Max.Y), N(view.SpriteZoom * 100) + "%", c.Metrics.SmallSize, c.Th.Text, TextAlign.Center);
		if (c.Button(Bs("gsdZoomIn"), Rc(zoomBar.Min.X + 128, zoomBar.Min.Y, zoomBar.Max.X, zoomBar.Max.Y), "+", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }) && view.SpriteZoom < 8)
			view.SpriteZoom++;
		var preview = Rc(right.Min.X + 4, right.Min.Y + 30, right.Max.X - 4, right.Max.Y - 4);
		c.Fill(preview, c.Th.InputBg);
		c.Stroke(preview, 1, c.Th.Border);
		var image = LoadSpriteImage(values["source"], values.GetValueOrDefault("image", "").Trim(), animation);
		if (image is not null)
		{
			var b = image.Bounds;
			var scale = Math.Min((double)preview.Dx / Math.Max(1, b.Dx), (double)preview.Dy / Math.Max(1, b.Dy));
			if (scale > view.SpriteZoom)
				scale = view.SpriteZoom;
			if (scale < 0.05)
				scale = 0.05;
			int dw = (int)(b.Dx * scale), dh = (int)(b.Dy * scale);
			var dx = preview.Min.X + (preview.Dx - dw) / 2;
			var dy = preview.Min.Y + (preview.Dy - dh) / 2;
			view.SpritePreview = preview;
			view.SpriteImgScale = scale;
			view.SpriteImgAt = new PointI(dx, dy);
			c.DrawImage(image, Rc(dx, dy, dx + dw, dy + dh), true);
			TryInt(values.GetValueOrDefault("left", ""), out var l);
			TryInt(values.GetValueOrDefault("top", ""), out var t);
			TryInt(values.GetValueOrDefault("width", ""), out var wv);
			TryInt(values.GetValueOrDefault("height", ""), out var hv);
			var selection = Rc(dx + (int)(l * scale), dy + (int)(t * scale), dx + (int)((l + wv) * scale), dy + (int)((t + hv) * scale));
			if (selection.Dx > 0 && selection.Dy > 0)
			{
				c.Fill(selection, new Rgba(0x4a, 0x9e, 0xff, 40));
				c.Stroke(selection, 2, new Rgba(0x4a, 0x9e, 0xff));
			}
			TryInt(values.GetValueOrDefault("cols", ""), out var cols);
			TryInt(values.GetValueOrDefault("rows", ""), out var rows);
			TryInt(values.GetValueOrDefault("colsep", ""), out var colsep);
			TryInt(values.GetValueOrDefault("rowsep", ""), out var rowsep);
			if (cols > 1 || rows > 1)
			{
				var cellW = (double)(wv - (Math.Max(1, cols) - 1) * colsep) / Math.Max(1, cols);
				var cellH = (double)(hv - (Math.Max(1, rows) - 1) * rowsep) / Math.Max(1, rows);
				for (var cy = 0; cy < Math.Max(1, rows); cy++)
				{
					for (var cx = 0; cx < Math.Max(1, cols); cx++)
					{
						var gx = selection.Min.X + cx * (cellW + colsep) * scale;
						var gy = selection.Min.Y + cy * (cellH + rowsep) * scale;
						c.Stroke(Rc((int)gx, (int)gy, (int)(gx + cellW * scale), (int)(gy + cellH * scale)), 1, new Rgba(0xff, 0xc8, 0x32, 220));
					}
				}
			}
		}
		var info = Area("gsdPreview").Update(c.Frame, preview, PointerCursor.Crosshair);
		if (info.Started)
		{
			view.SpriteDragging = true;
			view.SpriteDragFrom = info.Position + preview.Min;
		}
		else if (info.Dragging && view.SpriteDragging)
		{
			var current = info.Position + preview.Min;
			int px0 = view.SpriteDragFrom.X, py0 = view.SpriteDragFrom.Y, px1 = current.X, py1 = current.Y;
			if (px0 > px1)
				(px0, px1) = (px1, px0);
			if (py0 > py1)
				(py0, py1) = (py1, py0);
			if (view.SpriteImgScale > 0)
			{
				var l = (int)((px0 - view.SpriteImgAt.X) / view.SpriteImgScale);
				var t = (int)((py0 - view.SpriteImgAt.Y) / view.SpriteImgScale);
				var wv = (int)((px1 - px0) / view.SpriteImgScale);
				var hv = (int)((py1 - py0) / view.SpriteImgScale);
				if (wv > 0 && hv > 0)
				{
					view.SpriteInputs["left"].SetText(N(l));
					view.SpriteInputs["top"].SetText(N(t));
					view.SpriteInputs["width"].SetText(N(wv));
					view.SpriteInputs["height"].SetText(N(hv));
				}
			}
		}
		else if (info.Released)
		{
			view.SpriteDragging = false;
		}
		var footerY = r.Max.Y - 38;
		var buttonWidth = c.Dp(88);
		if (c.Button(Bs("gsdCancel"), Rc(r.Max.X - 16 - buttonWidth, footerY, r.Max.X - 16, footerY + 28), "Close", new ButtonOptions { Kind = ButtonKind.Dialog }))
		{
			view.SpriteDialog = false;
			return;
		}
		if (c.Button(Bs("gsdApply"), Rc(r.Max.X - 32 - 2 * buttonWidth, footerY, r.Max.X - 32 - buttonWidth, footerY + 28), view.SpriteEdit ? "Update" : "Add", new ButtonOptions { Kind = ButtonKind.Dialog }))
		{
			ApplyGaniSpriteDialog(animation, view, values);
			view.SpriteDialog = false;
		}
	}

	private void ApplyGaniSpriteDialog(Animation animation, GaniView view, Dictionary<string, string> values)
	{
		int Int(string key, int fallback) => TryInt(values.GetValueOrDefault(key, ""), out var value) ? value : fallback;
		double Real(string key, double fallback) => TryDouble(values.GetValueOrDefault(key, ""), out var value) ? value : fallback;
		var source = values.GetValueOrDefault("source", "");
		if (source == "")
			source = SpriteTypes[view.SpriteSource];
		GaniSnapshot(animation, view);
		void Apply(Sprite sprite)
		{
			if (source == "CUSTOM")
			{
				sprite.Type = "CUSTOM";
				sprite.CustomImage = values.GetValueOrDefault("image", "").Trim();
			}
			else
			{
				sprite.Type = source;
				sprite.CustomImage = "";
			}
			sprite.Comment = values.GetValueOrDefault("comment", "");
			sprite.Left = Int("left", 0);
			sprite.Top = Int("top", 0);
			sprite.Width = Math.Max(1, Int("width", 32));
			sprite.Height = Math.Max(1, Int("height", 32));
			sprite.Zoom = Real("zoom", 1);
			if (sprite.Zoom <= 0)
				sprite.Zoom = 1;
			sprite.Rotation = Real("rotate", 0);
			sprite.XScale = Real("stretchx", 1);
			sprite.YScale = Real("stretchy", 1);
			if (sprite.XScale == 0)
				sprite.XScale = 1;
			if (sprite.YScale == 0)
				sprite.YScale = 1;
			sprite.ColorEffect = values.GetValueOrDefault("colorOn", "") == "true"
				? [Int("colorR", 255) / 255.0, Int("colorG", 255) / 255.0, Int("colorB", 255) / 255.0, Int("colorA", 255) / 255.0]
				: null;
			sprite.Mode = values.GetValueOrDefault("mode", "") switch
			{
				"0" => 0,
				"1" => 1,
				"2" => 2,
				_ => null,
			};
		}
		if (view.SpriteEdit)
		{
			if (animation.Sprites.TryGetValue(view.Selected, out var existing))
				Apply(existing);
		}
		else
		{
			var index = Int("index", -1);
			if (index < 0)
			{
				foreach (var value in animation.Order)
				{
					if (value >= index)
						index = value + 1;
				}
			}
			var cols = Math.Max(1, Int("cols", 1));
			var rows = Math.Max(1, Int("rows", 1));
			var colsep = Int("colsep", 0);
			var rowsep = Int("rowsep", 0);
			var w = Math.Max(1, Int("width", 32));
			var h = Math.Max(1, Int("height", 32));
			var left = Int("left", 0);
			var top = Int("top", 0);
			var comment = values.GetValueOrDefault("comment", "");
			for (var ry = 0; ry < rows; ry++)
			{
				for (var cx = 0; cx < cols; cx++)
				{
					var sprite = new Sprite { Index = index + ry * cols + cx, XScale = 1, YScale = 1, Zoom = 1 };
					Apply(sprite);
					sprite.Left = left + cx * (w + colsep);
					sprite.Top = top + ry * (h + rowsep);
					sprite.Width = w;
					sprite.Height = h;
					sprite.Comment = comment;
					animation.Sprites[sprite.Index] = sprite;
					animation.Order.Add(sprite.Index);
				}
			}
			view.Selected = index;
			view.ScrollToSel = true;
			view.Inputs = [];
		}
		GaniDirtyNow();
	}
}
