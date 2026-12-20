using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Draws the item and frame groups of the settings panel at their measured offsets; returns the bottom of the content.</summary>
	private int DrawGaniItemFrameSettings(UiContext c, RectI r, Animation animation, GaniView view, int y)
	{
		var gx0 = r.Min.X + 9;
		var gx1 = r.Max.X - 18;
		RectI Box(string title, int height)
		{
			var box = Rc(gx0, y, gx1, y + height);
			c.Fill(box, c.Th.Panel);
			c.Stroke(box, 1, c.Th.Border);
			c.Text(Rc(box.Min.X + 9, box.Min.Y + 7, box.Max.X - 8, box.Min.Y + 25), title, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			y = box.Max.Y + 16;
			return box;
		}
		var item = Box("Item", 444);
		c.MarkRect("ganiItemGroup", item);
		var dir = view.Dir;
		if (dir < 0 || dir > 3)
			dir = 2;
		List<Piece> pieces = [];
		if (view.Frame >= 0 && view.Frame < animation.Frames.Count)
			pieces = animation.Frames[view.Frame].Dirs[dir];
		Piece? piece = view.PieceSel >= 0 && view.PieceSel < pieces.Count ? pieces[view.PieceSel] : null;
		var names = new List<string>();
		foreach (var each in pieces)
		{
			var label = each.SpriteIndex.ToString(CultureInfo.InvariantCulture);
			if (animation.Sprites.TryGetValue(each.SpriteIndex, out var sprite) && sprite.Comment != "")
				label += ": " + sprite.Comment;
			names.Add(label);
		}
		var comboRect = Rc(item.Min.X + 9, item.Min.Y + 35, item.Max.X - 9, item.Min.Y + 65);
		var comboNames = new List<string> { "(none)" };
		comboNames.AddRange(names);
		var sel = view.PieceSel >= 0 && view.PieceSel < names.Count ? view.PieceSel + 1 : 0;
		DropdownButton(c, "ganiItemCombo", comboRect, comboNames[sel], comboNames, sel, index =>
		{
			if (index == 0)
			{
				view.PieceSel = -1;
				view.PieceSelSet = [];
				view.Inputs = [];
				return;
			}
			index--;
			if (index >= 0 && index < pieces.Count)
			{
				view.PieceSel = index;
				view.PieceSelSet = [index];
				view.Selected = pieces[index].SpriteIndex;
				view.Inputs = [];
			}
		});
		void Label(string text, int yy) => c.Text(Rc(item.Min.X + 17, yy, item.Max.X - 17, yy + 18), text, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		Label("Sprite ID:", item.Min.Y + 73);
		var idRect = Rc(item.Min.X + 17, item.Min.Y + 99, item.Max.X - 17, item.Min.Y + 129);
		c.MarkRect("ganiItemSpriteID", idRect);
		c.Sunken(idRect, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
		var spriteId = names.Count > 0 ? pieces[Clamp(view.PieceSel, 0, pieces.Count - 1)].SpriteIndex.ToString(CultureInfo.InvariantCulture) : "";
		c.TextMid(Rc(idRect.Min.X + 7, idRect.Min.Y, idRect.Max.X - 7, idRect.Max.Y), spriteId, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		Label("Layer:", item.Min.Y + 137);
		var layerRect = Rc(item.Min.X + 17, item.Min.Y + 163, item.Max.X - 17, item.Min.Y + 193);
		c.MarkRect("ganiItemLayer", layerRect);
		c.Sunken(layerRect, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
		var layer = piece is not null ? view.PieceSel.ToString(CultureInfo.InvariantCulture) : "";
		c.Text(Rc(layerRect.Min.X + 7, layerRect.Min.Y, layerRect.Max.X - 7, layerRect.Max.Y), layer, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		const int ButtonSize = 32;
		var back = Rc(item.Min.X + 36, item.Min.Y + 211, item.Min.X + 36 + ButtonSize, item.Min.Y + 211 + ButtonSize);
		var forward = Rc(item.Min.X + 36, item.Min.Y + 249, item.Min.X + 36 + ButtonSize, item.Min.Y + 249 + ButtonSize);
		c.MarkRect("ganiItemBack", back);
		c.MarkRect("ganiItemFwd", forward);
		if (c.Button(Bs("ganiItemBack"), back, "L-", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1, Tooltip = "Move Backward" }) && view.PieceSel > 0 && view.PieceSel < pieces.Count)
		{
			GaniSnapshot(animation, view);
			(pieces[view.PieceSel], pieces[view.PieceSel - 1]) = (pieces[view.PieceSel - 1], pieces[view.PieceSel]);
			view.PieceSel--;
			GaniDirtyNow();
		}
		if (c.Button(Bs("ganiItemFwd"), forward, "L+", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1, Tooltip = "Move Forward" }) && view.PieceSel >= 0 && view.PieceSel < pieces.Count - 1)
		{
			GaniSnapshot(animation, view);
			(pieces[view.PieceSel], pieces[view.PieceSel + 1]) = (pieces[view.PieceSel + 1], pieces[view.PieceSel]);
			view.PieceSel++;
			GaniDirtyNow();
		}
		void DirButton(string id, int x, int yy, string text, int direction)
		{
			var rect = Rc(item.Min.X + x, item.Min.Y + 211 + yy, item.Min.X + x + ButtonSize, item.Min.Y + 211 + yy + ButtonSize);
			c.MarkRect(id, rect);
			if (c.Button(Bs(id), rect, text, new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }))
			{
				view.Dir = direction;
				view.PieceSel = -1;
			}
		}
		DirButton("ganiDirUp", 114, 0, "▲", 0);
		DirButton("ganiDirLeft", 76, 38, "◀", 1);
		DirButton("ganiDirDown", 114, 38, "▼", 2);
		DirButton("ganiDirRight", 152, 38, "▶", 3);
		void Position(string label, int labelY, int fieldTop, string key, Func<int> get, Action<int> set)
		{
			Label(label, item.Min.Y + labelY);
			var text = piece is not null ? get().ToString(CultureInfo.InvariantCulture) : "";
			var rect = Rc(item.Min.X + 17, item.Min.Y + fieldTop, item.Max.X - 17, item.Min.Y + fieldTop + 30);
			c.MarkRect("ganiItem" + key[4..], rect);
			c.Sunken(rect, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
			var input = GaniField(view, key, text);
			var typed = c.Input(input, Rc(rect.Min.X + 6, rect.Min.Y, rect.Max.X - 30, rect.Max.Y), "", "").Text;
			if (piece is not null && c.Focused(input) && TryInt(typed, out var number) && number != get())
			{
				set(number);
				GaniDirtyNow();
			}
			void Step(int delta)
			{
				if (piece is null)
					return;
				set(get() + delta);
				GaniField(view, key).SetText(get().ToString(CultureInfo.InvariantCulture));
				GaniDirtyNow();
			}
			GaniSpinner(c, key, rect, () => Step(1), () => Step(-1));
		}
		Position("Pos X:", 299, 325, "itemPosX", () => piece!.XOffset, v => piece!.XOffset = v);
		Position("Pos Y:", 363, 389, "itemPosY", () => piece!.YOffset, v => piece!.YOffset = v);

		var frame = Box("Frame Settings", 261);
		c.MarkRect("ganiFrameGroup", frame);
		void LabelF(string text, int yy) => c.Text(Rc(frame.Min.X + 9, yy, frame.Max.X - 9, yy + 18), text, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		LabelF("Position:", frame.Min.Y + 35);
		var positionRect = Rc(frame.Min.X + 9, frame.Min.Y + 61, frame.Max.X - 9, frame.Min.Y + 91);
		c.MarkRect("ganiFramePosition", positionRect);
		c.Sunken(positionRect, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
		var duration = view.Frame >= 0 && view.Frame < animation.Frames.Count ? animation.Frames[view.Frame].Duration : 0;
		if (view.FrameFieldFrame != view.Frame)
		{
			GaniField(view, "framePosition", view.Frame.ToString(CultureInfo.InvariantCulture)).SetText(view.Frame.ToString(CultureInfo.InvariantCulture));
			GaniField(view, "frameDuration", duration.ToString(CultureInfo.InvariantCulture)).SetText(duration.ToString(CultureInfo.InvariantCulture));
			view.FrameFieldFrame = view.Frame;
		}
		var positionInput = GaniField(view, "framePosition", view.Frame.ToString(CultureInfo.InvariantCulture));
		var positionText = c.Input(positionInput, Rc(positionRect.Min.X + 6, positionRect.Min.Y, positionRect.Max.X - 30, positionRect.Max.Y), "", "").Text;
		if (TryInt(positionText, out var position) && animation.Frames.Count > 0 && c.Focused(positionInput))
			view.Frame = Clamp(position, 0, animation.Frames.Count - 1);
		GaniSpinner(c, "framePosition", positionRect, () =>
		{
			if (animation.Frames.Count > 0)
			{
				view.Frame = Clamp(view.Frame + 1, 0, animation.Frames.Count - 1);
				view.FrameFieldFrame = -1;
			}
		}, () =>
		{
			if (animation.Frames.Count > 0)
			{
				view.Frame = Clamp(view.Frame - 1, 0, animation.Frames.Count - 1);
				view.FrameFieldFrame = -1;
			}
		});
		LabelF("Duration (MS):", frame.Min.Y + 99);
		var durationRect = Rc(frame.Min.X + 9, frame.Min.Y + 125, frame.Max.X - 9, frame.Min.Y + 155);
		c.MarkRect("ganiFrameDuration", durationRect);
		c.Sunken(durationRect, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
		var durationInput = GaniField(view, "frameDuration", duration.ToString(CultureInfo.InvariantCulture));
		var durationText = c.Input(durationInput, Rc(durationRect.Min.X + 6, durationRect.Min.Y, durationRect.Max.X - 30, durationRect.Max.Y), "", "").Text;
		if (TryInt(durationText, out var typedDuration) && typedDuration > 0 && view.Frame >= 0 && view.Frame < animation.Frames.Count && typedDuration != animation.Frames[view.Frame].Duration && c.Focused(durationInput))
		{
			animation.Frames[view.Frame].Duration = typedDuration;
			GaniDirtyNow();
		}
		GaniSpinner(c, "frameDuration", durationRect, () =>
		{
			if (view.Frame >= 0 && view.Frame < animation.Frames.Count)
			{
				var value = ++animation.Frames[view.Frame].Duration;
				GaniField(view, "frameDuration").SetText(value.ToString(CultureInfo.InvariantCulture));
				GaniDirtyNow();
			}
		}, () =>
		{
			if (view.Frame >= 0 && view.Frame < animation.Frames.Count && animation.Frames[view.Frame].Duration > 1)
			{
				var value = --animation.Frames[view.Frame].Duration;
				GaniField(view, "frameDuration").SetText(value.ToString(CultureInfo.InvariantCulture));
				GaniDirtyNow();
			}
		});
		LabelF("Sounds:", frame.Min.Y + 163);
		const int ButtonWidth = 67;
		var sy = frame.Min.Y + 189;
		var add = Rc(frame.Min.X + 9, sy, frame.Min.X + 9 + ButtonWidth, sy + 34);
		var delete = Rc(frame.Min.X + 78, sy, frame.Min.X + 78 + ButtonWidth, sy + 34);
		var load = Rc(frame.Min.X + 147, sy, frame.Min.X + 147 + ButtonWidth, sy + 34);
		c.MarkRect("ganiAddSound", add);
		c.MarkRect("ganiDelSound", delete);
		c.MarkRect("ganiLoadSound", load);
		if (c.Button(Bs("ganiAddSound"), add, "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon("plus", IconWhite), IconSize = 14, Tooltip = "Add Sound" }) && view.Frame >= 0 && view.Frame < animation.Frames.Count)
		{
			GaniSnapshot(animation, view);
			animation.Frames[view.Frame].Sounds.Add(new Sound { FileName = "new", XOffset = 24, YOffset = 32 });
			view.SoundSel = animation.Frames[view.Frame].Sounds.Count - 1;
			view.Inputs = [];
			GaniDirtyNow();
		}
		if (c.Button(Bs("ganiDelSound"), delete, "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon("minus", IconWhite), IconSize = 14, Tooltip = "Delete Sound" }) && view.Frame >= 0 && view.Frame < animation.Frames.Count)
		{
			var sounds = animation.Frames[view.Frame].Sounds;
			if (sounds.Count > 0)
			{
				GaniSnapshot(animation, view);
				var index = view.SoundSel;
				if (index < 0 || index >= sounds.Count)
					index = sounds.Count - 1;
				sounds.RemoveAt(index);
				view.SoundSel = Clamp(view.SoundSel, 0, Math.Max(0, sounds.Count - 1));
				view.Inputs = [];
				GaniDirtyNow();
			}
		}
		if (c.Button(Bs("ganiLoadSound"), load, "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon("folder-open", IconWhite), IconSize = 14, Tooltip = "Load Sound" }))
			_status = "Load a sound into sounds/ and type its name below";
		var fy = frame.Min.Y + 231;
		if (view.Frame >= 0 && view.Frame < animation.Frames.Count)
		{
			var sounds = animation.Frames[view.Frame].Sounds;
			var rows = Math.Min(1, sounds.Count);
			for (var i = 0; i < rows; i++)
			{
				var row = Rc(frame.Min.X + 9, fy + i * 20, frame.Max.X - 9, fy + i * 20 + 19);
				c.Fill(row, c.Th.PanelDark);
				c.Stroke(row, 1, c.Th.Border);
				c.Text(Rc(row.Min.X + 4, row.Min.Y, row.Max.X - 4, row.Max.Y), sounds[i].FileName, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				if (Area("ganiSound:" + i).Update(c.Frame, row, PointerCursor.Pointer).Clicked)
				{
					view.SoundSel = i;
					view.Inputs = [];
				}
			}
			fy += rows * 20 + 4;
			if (view.SoundSel >= 0 && view.SoundSel < sounds.Count)
			{
				var sound = sounds[view.SoundSel];
				c.Text(Rc(frame.Min.X + 9, fy, frame.Max.X - 9, fy + 18), "File:", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				var file = c.Input(GaniField(view, "soundFile", sound.FileName), Rc(frame.Min.X + 9, fy + 18, frame.Max.X - 9, fy + 38), "", "").Text;
				if (file.Trim() != sound.FileName)
				{
					sound.FileName = file.Trim();
					GaniDirtyNow();
				}
				fy += 44;
				c.Text(Rc(frame.Min.X + 9, fy, frame.Min.X + 49, fy + 18), "X:", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				var soundX = c.Input(GaniField(view, "soundX", G(sound.XOffset)), Rc(frame.Min.X + 30, fy + 18, frame.Min.X + 96, fy + 38), "", "").Text;
				if (TryDouble(soundX, out var x) && x != sound.XOffset)
				{
					sound.XOffset = x;
					GaniDirtyNow();
				}
				c.Text(Rc(frame.Min.X + 104, fy, frame.Min.X + 144, fy + 18), "Y:", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				var soundY = c.Input(GaniField(view, "soundY", G(sound.YOffset)), Rc(frame.Min.X + 126, fy + 18, frame.Max.X - 9, fy + 38), "", "").Text;
				if (TryDouble(soundY, out var yv) && yv != sound.YOffset)
				{
					sound.YOffset = yv;
					GaniDirtyNow();
				}
			}
		}
		return Math.Max(y, fy + 54);
	}

	/// <summary>Draws the small up and down arrows of a numeric field and calls the step actions.</summary>
	private void GaniSpinner(UiContext c, string id, RectI r, Action up, Action down)
	{
		var upRect = Rc(r.Max.X - 28, r.Min.Y + 3, r.Max.X - 10, r.Min.Y + 14);
		var downRect = Rc(r.Max.X - 28, r.Max.Y - 14, r.Max.X - 10, r.Max.Y - 3);
		var upInfo = Area(id + "Up").Update(c.Frame, upRect, PointerCursor.Pointer);
		c.TextMid(upRect, "▲", 7, c.Th.TextDim, TextAlign.Center);
		if (upInfo.Clicked)
			up();
		var downInfo = Area(id + "Down").Update(c.Frame, downRect, PointerCursor.Pointer);
		c.TextMid(downRect, "▼", 7, c.Th.TextDim, TextAlign.Center);
		if (downInfo.Clicked)
			down();
	}
}
