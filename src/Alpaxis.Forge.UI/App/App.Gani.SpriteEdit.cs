using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] SpriteModes = ["Simple (Off)", "Lights (0)", "Transparency (1)", "Blacklight (2)"];

	/// <summary>The panel below the sprite list: the fields of the selected sprite, the attachments and the picker.</summary>
	private void DrawGaniSpriteEdit(UiContext c, RectI edit, Animation animation, GaniView view)
	{
		var einfo = Area("ganiSpriteEditScroll").Update(c.Frame, edit, PointerCursor.Default);
		if (einfo.Scroll.Y != 0)
			view.SpriteEditScroll.Offset += einfo.Scroll.Y;
		if (view.SpriteEditH > 0)
			view.SpriteEditScroll.Clamp(Math.Max(0, view.SpriteEditH - edit.Dy));
		var eoff = view.SpriteEditScroll.Offset;
		c.WithClip(edit, () =>
		{
			if (!animation.Sprites.TryGetValue(view.Selected, out var sprite))
			{
				c.Text(edit, "Select a sprite", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Center);
				return;
			}
			InputState Ip(string key) => GaniField(view, key);
			string Field(string key, string label, int labelY, InputState editor, string value, bool readOnly)
			{
				labelY -= eoff;
				var labelRect = Rc(edit.Min.X + 8, edit.Min.Y + labelY, edit.Min.X + 251, edit.Min.Y + labelY + 18);
				var fieldRect = Rc(edit.Min.X + 8, edit.Min.Y + labelY + 24, edit.Min.X + 251, edit.Min.Y + labelY + 54);
				c.MarkRect("gani.spriteLabel:" + key, labelRect);
				c.MarkRect("gani.spriteInput:" + key, fieldRect);
				if (labelY + 54 < 0 || edit.Min.Y + labelY > edit.Max.Y)
					return value;
				c.Text(labelRect, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
				if (readOnly)
				{
					c.Sunken(fieldRect, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
					c.TextMid(Rc(fieldRect.Min.X + 8, fieldRect.Min.Y, fieldRect.Max.X - 8, fieldRect.Max.Y), value, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
					return value;
				}
				return c.Input(editor, fieldRect, value, "").Text;
			}
			Field("id", "Sprite ID:", 13, Ip("id"), sprite.Index.ToString(CultureInfo.InvariantCulture), true);
			c.Text(Rc(edit.Min.X + 8, edit.Min.Y + 89 - eoff, edit.Max.X - 8, edit.Min.Y + 107 - eoff), "Source:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var sourceRect = Rc(edit.Min.X + 8, edit.Min.Y + 113 - eoff, edit.Min.X + 251, edit.Min.Y + 143 - eoff);
			var typeSel = Math.Max(0, Array.IndexOf(SpriteTypes, SpriteTypeName(sprite)));
			DropdownButton(c, "spriteSource", sourceRect, SpriteTypeName(sprite), SpriteTypes, typeSel, index =>
			{
				sprite.Type = SpriteTypes[index];
				if (sprite.Type == "CUSTOM" && sprite.CustomImage == "")
					sprite.CustomImage = "sprites.png";
				animation.Order = [.. animation.Order];
				view.Inputs = [];
				GaniDirtyNow();
			});
			if (sprite.Type == "CUSTOM")
			{
				var value = Field("image", "Image:", 153, Ip("image"), sprite.CustomImage, false);
				if (value != sprite.CustomImage)
				{
					sprite.CustomImage = value.Trim();
					GaniDirtyNow();
				}
			}
			else
			{
				Field("image", "Image:", 153, Ip("image"), sprite.CustomImage, true);
			}
			var comment = Field("comment", "Comment:", 229, Ip("comment"), sprite.Comment, false);
			if (comment != sprite.Comment)
			{
				sprite.Comment = comment;
				GaniDirtyNow();
			}
			void ScaleRow(int slot, int labelY, string label, string key, double current, double low, double high, Action<double> set)
			{
				var y = edit.Min.Y + labelY - eoff;
				c.Text(Rc(edit.Min.X + 8, y, edit.Min.X + 251, y + 18), label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
				var slider = Rc(edit.Min.X + 8, y + 28, edit.Min.X + 251, y + 44);
				c.MarkRect("gani.spriteLabel:" + key, Rc(edit.Min.X + 8, y, edit.Min.X + 251, y + 18));
				c.MarkRect("gani.spriteSlider:" + key, slider);
				var moved = c.SliderTall(view.SpriteSliders[slot], slider, current, low, high);
				if (moved != current)
				{
					current = moved;
					set(moved);
					GaniDirtyNow();
				}
				var fieldRect = Rc(edit.Min.X + 8, y + 48, edit.Min.X + 251, y + 80);
				c.MarkRect("gani.spriteInput:" + key, fieldRect);
				var want = G(current);
				var state = Ip(key);
				SyncInput(c, state, want);
				var text = c.Input(state, fieldRect, want, "").Text;
				if (TryDouble(text, out var parsed) && parsed != current)
				{
					set(parsed);
					GaniDirtyNow();
				}
			}
			ScaleRow(0, 305, "X Scale:", "spSX", sprite.XScale, 0.01, 8, value => sprite.XScale = value);
			ScaleRow(1, 407, "Y Scale:", "spSY", sprite.YScale, 0.01, 8, value => sprite.YScale = value);
			ScaleRow(2, 509, "Rotation:", "spRotate", sprite.Rotation, 0, 360, value => sprite.Rotation = value);
			ScaleRow(3, 611, "Zoom:", "spZoom", sprite.Zoom, 0.01, 8, value => sprite.Zoom = value);

			var modeY = edit.Min.Y + 713 - eoff;
			c.Text(Rc(edit.Min.X + 8, modeY, edit.Min.X + 251, modeY + 18), "Mode:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var modeIndex = 0;
			if (sprite.Mode is { } mode)
				modeIndex = Clamp(mode + 1, 1, 3);
			DropdownButton(c, "spMode", Rc(edit.Min.X + 8, modeY + 24, edit.Min.X + 251, modeY + 54), SpriteModes[modeIndex], SpriteModes, modeIndex, index =>
			{
				GaniSnapshot(animation, view);
				sprite.Mode = index == 0 ? null : index - 1;
				GaniDirtyNow();
			});

			var rectY = edit.Min.Y + 777 - eoff;
			c.Text(Rc(edit.Min.X + 8, rectY, edit.Min.X + 251, rectY + 18), "Rect:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			(string Label, Func<int> Get, Action<int> Set, int LabelY, int InputY)[] rectValues =
			[
				("X:", () => sprite.Left, v => sprite.Left = v, 812, 801),
				("Y:", () => sprite.Top, v => sprite.Top = v, 861, 847),
				("W:", () => sprite.Width, v => sprite.Width = v, 907, 893),
				("H:", () => sprite.Height, v => sprite.Height = v, 953, 939),
			];
			for (var i = 0; i < rectValues.Length; i++)
			{
				var (label, get, set, labelY, inputY) = rectValues[i];
				var ly = edit.Min.Y + labelY - eoff;
				var y = edit.Min.Y + inputY - eoff;
				c.Text(Rc(edit.Min.X + 8, ly, edit.Min.X + 19, ly + 18), label, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
				var fieldRect = Rc(edit.Min.X + 27, y, edit.Min.X + 251, y + 30);
				c.MarkRect("gani.spriteRect:" + label, fieldRect);
				c.Sunken(fieldRect, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
				var state = Ip("rect" + label);
				var want = get().ToString(CultureInfo.InvariantCulture);
				SyncInput(c, state, want);
				var text = c.Input(state, Rc(fieldRect.Min.X + 2, fieldRect.Min.Y, fieldRect.Max.X - 34, fieldRect.Max.Y), want, "").Text;
				if (TryInt(text, out var number) && number != get())
				{
					set(number);
					GaniDirtyNow();
				}
				var up = Rc(fieldRect.Max.X - 32, fieldRect.Min.Y, fieldRect.Max.X - 16, fieldRect.Max.Y);
				if (Area("spRectUp" + i).Update(c.Frame, up, PointerCursor.Pointer).Clicked)
				{
					set(get() + 1);
					GaniDirtyNow();
				}
				else
				{
					c.TextMid(Rc(fieldRect.Max.X - 32, fieldRect.Min.Y, fieldRect.Max.X - 14, fieldRect.Max.Y), "▲", 8, c.Th.TextDim, TextAlign.Center);
				}
				var down = Rc(fieldRect.Max.X - 16, fieldRect.Min.Y, fieldRect.Max.X, fieldRect.Max.Y);
				if (Area("spRectDown" + i).Update(c.Frame, down, PointerCursor.Pointer).Clicked)
				{
					set(get() - 1);
					GaniDirtyNow();
				}
				else
				{
					c.TextMid(down, "▼", 8, c.Th.TextDim, TextAlign.Center);
				}
			}

			var colorEnabledY = edit.Min.Y + 991 - eoff;
			c.Text(Rc(edit.Min.X + 8, colorEnabledY, edit.Min.X + 251, colorEnabledY + 18), "Color Enabled:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var enabledBox = Rc(edit.Min.X + 100, colorEnabledY + 1, edit.Min.X + 116, colorEnabledY + 17);
			c.Fill(enabledBox, c.Th.InputBg);
			c.Stroke(enabledBox, 1, c.Th.BorderLight);
			if (sprite.ColorEffect is not null)
				c.CheckMark(enabledBox, IconWhite);
			if (Area("spColorOn").Update(c.Frame, Rc(edit.Min.X + 8, colorEnabledY, edit.Min.X + 251, colorEnabledY + 18), PointerCursor.Pointer).Clicked)
			{
				GaniSnapshot(animation, view);
				sprite.ColorEffect = sprite.ColorEffect is not null ? null : [1, 1, 1, 1];
				GaniDirtyNow();
			}

			var colorY = edit.Min.Y + 1015 - eoff;
			c.Text(Rc(edit.Min.X + 8, colorY, edit.Min.X + 251, colorY + 44), "Color:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var swatch = Rc(edit.Min.X + 51, colorY, edit.Min.X + 251, colorY + 32);
			c.MarkRect("gani.spriteColor", swatch);
			c.Fill(swatch, c.Th.InputBg);
			c.Stroke(swatch, 1, c.Th.BorderLight);
			if (sprite.ColorEffect is { } tint)
			{
				c.Fill(swatch.Inset(1), new Rgba((byte)(tint[0] * 255), (byte)(tint[1] * 255), (byte)(tint[2] * 255)));
				string[] labels = ["R:", "G:", "B:", "A:"];
				int[] labelYs = [1072, 1113, 1151, 1189];
				int[] inputYs = [1065, 1103, 1141, 1179];
				for (var i = 0; i < 4; i++)
				{
					var ly = edit.Min.Y + labelYs[i] - eoff;
					var y = edit.Min.Y + inputYs[i] - eoff;
					c.Text(Rc(edit.Min.X + 8, ly, edit.Min.X + 19, ly + 18), labels[i], c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
					var fieldRect = Rc(edit.Min.X + 27, y, edit.Min.X + 251, y + 22);
					c.MarkRect("gani.spriteColor:" + i, fieldRect);
					c.Fill(fieldRect, c.Th.InputBg);
					c.Stroke(fieldRect, 1, c.Th.Border);
					var value = (int)(tint[i] * 255);
					var want = value.ToString(CultureInfo.InvariantCulture);
					var state = Ip("spColor" + i);
					SyncInput(c, state, want);
					var text = c.Input(state, Rc(fieldRect.Min.X + 2, fieldRect.Min.Y, fieldRect.Max.X - 2, fieldRect.Max.Y), want, "").Text;
					if (TryInt(text, out var parsed) && parsed != value)
					{
						tint[i] = Clamp(parsed, 0, 255) / 255.0;
						GaniDirtyNow();
					}
				}
			}

			var stepY = edit.Min.Y + 1223 - eoff;
			void StepSprite(int delta)
			{
				if (animation.Order.Count == 0)
					return;
				var index = 0;
				for (var i = 0; i < animation.Order.Count; i++)
				{
					if (animation.Order[i] == view.Selected)
						index = i;
				}
				view.Selected = animation.Order[Clamp(index + delta, 0, animation.Order.Count - 1)];
				view.PieceSel = -1;
				view.PieceSelSet = [];
				view.ScrollToSel = true;
				view.Inputs = [];
			}
			var back = Rc(edit.Min.X + 92, stepY, edit.Min.X + 124, stepY + 32);
			var forward = Rc(edit.Min.X + 132, stepY, edit.Min.X + 164, stepY + 32);
			c.MarkRect("ganiSpritePrev", back);
			c.MarkRect("ganiSpriteNext", forward);
			if (c.Button(Bs("ganiAttachBack"), back, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("arrow-left", IconWhite), IconSize = 14, Tooltip = "Previous sprite" }))
				StepSprite(-1);
			if (c.Button(Bs("ganiAttachForward"), forward, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("arrow-right", IconWhite), IconSize = 14, Tooltip = "Next sprite" }))
				StepSprite(1);
			var captionY = edit.Min.Y + 1287 - eoff;
			c.MarkRect("ganiAttachCaption", Rc(edit.Min.X, captionY, edit.Min.X + 259, captionY + 16));
			c.Text(Rc(edit.Min.X, captionY, edit.Min.X + 259, captionY + 17), "ATTACHSPRITE/ATTACHSPRITE2", 11, c.Th.TextDim, TextAlign.Center);
			var grid = Rc(edit.Min.X, edit.Min.Y + 1307 - eoff, edit.Min.X + 259, edit.Min.Y + 1507 - eoff);
			c.MarkRect("ganiSpritePicker", grid);
			c.Fill(grid, new Rgba(0x2b, 0x2b, 0x2b));
			var pickRows = (animation.Order.Count + 2) / 3;
			var maxPick = Math.Max(0, pickRows * 109 - grid.Dy);
			var pickInfo = Area("ganiSpritePickerScroll").Update(c.Frame, grid, PointerCursor.Default);
			if (pickInfo.Scroll.Y != 0)
				view.SpritePickScroll.Offset += pickInfo.Scroll.Y;
			view.SpritePickScroll.Clamp(maxPick);
			c.WithClip(grid, () =>
			{
				for (var i = 0; i < animation.Order.Count; i++)
				{
					var id = animation.Order[i];
					if (!animation.Sprites.TryGetValue(id, out var other))
						continue;
					var card = Rc(grid.Min.X + 4 + i % 3 * 85, grid.Min.Y + i / 3 * 109 - view.SpritePickScroll.Offset, grid.Min.X + 4 + i % 3 * 85 + 81, grid.Min.Y + i / 3 * 109 - view.SpritePickScroll.Offset + 105);
					if (!card.Overlaps(grid))
						continue;
					c.MarkRect("gani.spritePick:" + id, card);
					c.Fill(card, new Rgba(0x35, 0x35, 0x35));
					if (id == view.Selected)
						c.Stroke(card, 2, GaniGreen);
					else
						c.Stroke(card, 1, GaniDark);
					DrawSpriteThumb(c, animation, other, card, "");
					c.TextMid(Rc(card.Min.X, card.Min.Y + 80, card.Max.X, card.Min.Y + 98), id.ToString(CultureInfo.InvariantCulture), 12, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Center);
					if (Area("ganiPickCard:" + id).Update(c.Frame, card, PointerCursor.Pointer).Clicked)
					{
						view.Selected = id;
						view.PieceSel = -1;
						view.PieceSelSet = [];
						view.Inputs = [];
					}
				}
			});
			var ay = edit.Min.Y + 1515 - eoff;
			c.Text(Rc(edit.Min.X + 8, ay, edit.Min.X + 251, ay + 18), "Attachments:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			ay += 22;
			var attachId = c.Input(Ip("attachID"), Rc(edit.Min.X + 8, ay, edit.Min.X + 88, ay + 24), "", "Sprite ID").Text;
			if (c.Button(Bs("ganiAddAttach"), Rc(edit.Min.X + 94, ay, edit.Min.X + 174, ay + 24), "Attach", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 }))
			{
				if (TryInt(attachId, out var target) && animation.Sprites.ContainsKey(target) && target != sprite.Index)
				{
					GaniSnapshot(animation, view);
					sprite.Attached.Add(new Attach(target, default));
					GaniDirtyNow();
				}
			}
			ay += 30;
			for (var i = 0; i < sprite.Attached.Count; i++)
			{
				var attach = sprite.Attached[i];
				if (ay > edit.Max.Y - 2)
				{
					ay += 24;
					continue;
				}
				var row = Rc(edit.Min.X + 8, ay, edit.Min.X + 60, ay + 20);
				if (Area("ganiAttachRow" + i).Update(c.Frame, row, PointerCursor.Pointer).Clicked)
					view.SpriteAttachSel = i;
				c.Text(row, "-> " + attach.Index.ToString(CultureInfo.InvariantCulture), c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				c.Text(Rc(edit.Min.X + 62, ay, edit.Min.X + 74, ay + 20), "X", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
				var xInput = Ip("atx" + i);
				var xRect = Rc(edit.Min.X + 74, ay, edit.Min.X + 114, ay + 20);
				c.MarkRect("atx" + i, xRect);
				var xText = c.Input(xInput, xRect, "", "").Text;
				if (c.Focused(xInput) && TryInt(xText, out var nx) && nx != attach.Offset.X)
				{
					attach = attach with { Offset = new PointI(nx, attach.Offset.Y) };
					sprite.Attached[i] = attach;
					GaniDirtyNow();
				}
				c.Text(Rc(edit.Min.X + 116, ay, edit.Min.X + 128, ay + 20), "Y", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
				var yInput = Ip("aty" + i);
				var yText = c.Input(yInput, Rc(edit.Min.X + 128, ay, edit.Min.X + 168, ay + 20), "", "").Text;
				if (c.Focused(yInput) && TryInt(yText, out var ny) && ny != attach.Offset.Y)
				{
					attach = attach with { Offset = new PointI(attach.Offset.X, ny) };
					sprite.Attached[i] = attach;
					GaniDirtyNow();
				}
				if (c.Button(Bs("ganiDelAttach" + i), Rc(edit.Max.X - 30, ay, edit.Max.X - 8, ay + 20), "x", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }))
				{
					GaniSnapshot(animation, view);
					sprite.Attached.RemoveAt(i);
					GaniDirtyNow();
					break;
				}
				ay += 24;
			}
			ay += 8;
			if (c.Button(Bs("ganiAddPiece"), Rc(edit.Min.X + 8, ay, edit.Min.X + 120, ay + 24), "Add to Frame", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 })
				&& view.Selected >= 0 && animation.Sprites.ContainsKey(view.Selected) && view.Frame >= 0 && view.Frame < animation.Frames.Count && view.Dir >= 0 && view.Dir <= 3)
			{
				GaniSnapshot(animation, view);
				var pieces = animation.Frames[view.Frame].Dirs[view.Dir];
				pieces.Add(new Piece { SpriteIndex = view.Selected });
				view.PieceSel = pieces.Count - 1;
				GaniDirtyNow();
			}
			if (c.Button(Bs("ganiDelPiece"), Rc(edit.Min.X + 126, ay, edit.Min.X + 238, ay + 24), "Remove Piece", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 })
				&& view.Frame >= 0 && view.Frame < animation.Frames.Count && view.Dir >= 0 && view.Dir <= 3)
			{
				var pieces = animation.Frames[view.Frame].Dirs[view.Dir];
				if (view.PieceSel >= 0 && view.PieceSel < pieces.Count)
				{
					GaniSnapshot(animation, view);
					pieces.RemoveAt(view.PieceSel);
					view.PieceSel = Clamp(view.PieceSel, 0, Math.Max(0, pieces.Count - 1));
					GaniDirtyNow();
				}
			}
			ay += 30;
			var preview = Rc(edit.Min.X + 8, ay, edit.Min.X + 148, ay + 118);
			var height = preview.Max.Y + 8 + eoff - edit.Min.Y;
			if (height != view.SpriteEditH)
			{
				view.SpriteEditH = height;
				c.Invalidate();
			}
			if (preview.Min.Y < edit.Max.Y && animation.Sprites.ContainsKey(view.Selected))
				DrawSpritePreview(c, preview, animation, view, sprite);
		});
		ScrollBar(c, "ganiSpriteEditBar", edit, view.SpriteEditScroll, view.SpriteEditH);
	}

	private void DrawSpritePreview(UiContext c, RectI preview, Animation animation, GaniView view, Sprite sprite)
	{
		c.Checkerboard(preview, new Rgba(0x3a, 0x3a, 0x3a), new Rgba(0x4a, 0x4a, 0x4a), 8);
		c.Stroke(preview, 1, c.Th.Border);
		var frame = new Alpaxis.Forge.Gani.Frame();
		for (var d = 0; d < 4; d++)
			frame.Dirs[d] = [new Piece { SpriteIndex = view.Selected }];
		var temp = new Animation { Sprites = animation.Sprites, Defaults = animation.Defaults, Frames = [frame] };
		var bounds = temp.FrameBounds(0, 2);
		foreach (var attach in sprite.Attached)
		{
			if (animation.Sprites.TryGetValue(attach.Index, out var child))
			{
				var rect = Rc(attach.Offset.X, attach.Offset.Y, attach.Offset.X + child.Width, attach.Offset.Y + child.Height);
				bounds = bounds.IsEmpty ? rect : bounds.Union(rect);
			}
		}
		var image = GaniRenderer.RenderImage(temp, 0, 2, 1);
		if (!image.Bounds.IsEmpty)
		{
			var area = Rc(preview.Min.X + 6, preview.Min.Y + 6, preview.Max.X - 6, preview.Max.Y - 22);
			if (!area.IsEmpty)
			{
				var scale = Math.Min((double)area.Dx / image.Bounds.Dx, (double)area.Dy / image.Bounds.Dy);
				var w = Math.Max(1, (int)(image.Bounds.Dx * scale));
				var h = Math.Max(1, (int)(image.Bounds.Dy * scale));
				var dest = Rc(area.Min.X + (area.Dx - w) / 2, area.Min.Y + (area.Dy - h) / 2, area.Min.X + (area.Dx - w) / 2 + w, area.Min.Y + (area.Dy - h) / 2 + h);
				c.DrawImage(image, dest, true);
				view.SpritePreview = dest;
				var sx = (double)dest.Dx / Math.Max(1, image.Bounds.Dx);
				var sy = (double)dest.Dy / Math.Max(1, image.Bounds.Dy);
				if (view.SpriteAttachSel >= 0 && view.SpriteAttachSel < sprite.Attached.Count)
				{
					var attach = sprite.Attached[view.SpriteAttachSel];
					if (animation.Sprites.TryGetValue(attach.Index, out var child))
					{
						var box = Rc(
							dest.Min.X + (int)((attach.Offset.X - bounds.Min.X) * sx),
							dest.Min.Y + (int)((attach.Offset.Y - bounds.Min.Y) * sy),
							dest.Min.X + (int)((attach.Offset.X + child.Width - bounds.Min.X) * sx),
							dest.Min.Y + (int)((attach.Offset.Y + child.Height - bounds.Min.Y) * sy));
						c.Stroke(box, 2, GaniGreen);
					}
				}
				var info = Area("ganiSpritePreview").Update(c.Frame, dest, PointerCursor.Pointer);
				if (sx <= 0 || sy <= 0)
				{
					sx = 1;
					sy = 1;
				}
				var wx = bounds.Min.X + (int)(info.Position.X / sx);
				var wy = bounds.Min.Y + (int)(info.Position.Y / sy);
				int HitAttach(int x, int y)
				{
					for (var i = 0; i < sprite.Attached.Count; i++)
					{
						var attach = sprite.Attached[i];
						if (animation.Sprites.TryGetValue(attach.Index, out var child) && new PointI(x, y).In(Rc(attach.Offset.X, attach.Offset.Y, attach.Offset.X + child.Width, attach.Offset.Y + child.Height)))
							return i;
					}
					return -1;
				}
				if (info.Started)
				{
					view.SpriteAttachSel = HitAttach(wx, wy);
					view.AttachDrag = view.SpriteAttachSel >= 0;
					if (view.AttachDrag)
					{
						GaniSnapshot(animation, view);
						view.AttachDragIdx = view.SpriteAttachSel;
						view.AttachDragStart = new PointI(wx, wy);
						view.AttachStartX = sprite.Attached[view.AttachDragIdx].Offset.X;
						view.AttachStartY = sprite.Attached[view.AttachDragIdx].Offset.Y;
					}
				}
				if (info.Dragging && view.AttachDrag && view.AttachDragIdx >= 0 && view.AttachDragIdx < sprite.Attached.Count)
				{
					var offset = new PointI(view.AttachStartX + wx - view.AttachDragStart.X, view.AttachStartY + wy - view.AttachDragStart.Y);
					sprite.Attached[view.AttachDragIdx] = sprite.Attached[view.AttachDragIdx] with { Offset = offset };
					GaniField(view, "atx" + view.AttachDragIdx).SetText(offset.X.ToString(CultureInfo.InvariantCulture));
					GaniField(view, "aty" + view.AttachDragIdx).SetText(offset.Y.ToString(CultureInfo.InvariantCulture));
					GaniDirtyNow();
				}
				if (info.Released)
					view.AttachDrag = false;
			}
		}
		c.Text(Rc(preview.Min.X + 4, preview.Max.Y - 18, preview.Max.X - 4, preview.Max.Y - 2), "Sprite Preview", 9, c.Th.TextDim, TextAlign.Center);
	}
}
