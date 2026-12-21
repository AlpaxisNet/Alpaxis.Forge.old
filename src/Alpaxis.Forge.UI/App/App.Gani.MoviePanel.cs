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
	/// <summary>The height of a row of the appearance table.</summary>
	public const int MovieRowHeight = 47;

	private static readonly string[] MovieAppearanceKeys = BuildMovieAppearanceKeys();

	private static string[] BuildMovieAppearanceKeys()
	{
		var keys = new List<string> { "head", "body", "sword", "shield", "horse" };
		foreach (var prefix in new[] { "attr", "param" })
		{
			for (var i = 1; i <= 30; i++)
				keys.Add(prefix + i.ToString(CultureInfo.InvariantCulture));
		}
		for (var i = 0; i < 5; i++)
			keys.Add("color" + i.ToString(CultureInfo.InvariantCulture));
		return [.. keys];
	}

	/// <summary>Draws the movie mode settings group with the fields of the selected item and the appearance table.</summary>
	private void DrawGaniMoviePanel(UiContext c, RectI r, Animation animation, GaniView view)
	{
		c.Fill(r, c.Th.Panel);
		c.Fill(Rc(r.Min.X, r.Min.Y, r.Min.X + 1, r.Max.Y), c.Th.Border);
		var item = MovieItemById(animation, view.MovieSel);
		var kind = "CHAR";
		var state = new Dictionary<string, string>();
		if (item is not null)
		{
			kind = FirstNonEmpty(item.Kind.ToUpperInvariant(), kind);
			state = MovieState(item, view.Frame).State;
		}
		var lookBase = kind switch
		{
			"CHAR" => 679,
			"SPRITE" or "SOUND" => 746,
			"TEXT" => 1000,
			_ => 679,
		};
		var groupHeight = lookBase + 39;
		if (view.MovieDefaultsOpen)
			groupHeight += 35 + MovieAppearanceKeys.Length * MovieRowHeight;
		var maxScroll = Math.Max(0, groupHeight + 16 - r.Dy);
		var wheel = view.MovieWheel.Update(c.Frame, r);
		if (wheel.Y != 0)
			view.MovieScroll.Offset += wheel.Y;
		var info = Area("gmPanelScroll").Update(c.Frame, r, PointerCursor.Default);
		if (info.Scroll.Y != 0)
			view.MovieScroll.Offset += info.Scroll.Y;
		view.MovieScroll.Clamp(maxScroll);
		var so = view.MovieScroll.Offset;
		void Update(string key, string value)
		{
			if (item is null)
				return;
			var edit = string.Join(':', item.Id, view.Frame, key);
			if (view.MovieEdit != edit)
			{
				GaniSnapshot(animation, view);
				view.MovieEdit = edit;
			}
			var raw = MovieSet(item.Frames.GetValueOrDefault(view.Frame) ?? "", key, value);
			if (value == "" && MovieEndsEarlier(item, view.Frame, key))
			{
				raw = raw + "," + key + "=";
				if (raw.StartsWith(','))
					raw = raw[1..];
			}
			item.Frames[view.Frame] = raw;
			state[key] = value;
			if (key == "name")
				item.Name = value;
			GaniDirtyNow();
		}
		var gy = r.Min.Y + 8 - so;
		c.WithClip(r, () =>
		{
			var group = Rc(r.Min.X + 9, gy, r.Max.X - 8, gy + groupHeight);
			c.MarkRect("gmGroup", group);
			c.Fill(group, c.Th.Panel);
			c.Stroke(group, 1, c.Th.Border);
			c.Text(Rc(group.Min.X + 9, group.Min.Y + 7, group.Max.X - 8, group.Min.Y + 25), "Movie Mode", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var bx = group.Min.X + 9;
			var by = group.Min.Y + 35;
			var actorIcon = Assets.Image("icons/actor_glyph.png");
			bool Add(string id, string label, Alpaxis.Forge.Imaging.PixelImage? icon, string tip)
			{
				var rect = Rc(bx, by, bx + 40, by + 34);
				bx += 44;
				return c.Button(Bs(id), rect, label, new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = icon, IconSize = 16, PadX = 1, Tooltip = tip });
			}
			if (Add("gmAddActor", "", actorIcon, "Add Character Actor"))
				MovieAddItem(animation, view, "CHAR");
			if (Add("gmAddText", "T", null, "Add Text"))
				MovieAddItem(animation, view, "TEXT");
			if (Add("gmAddSprite", "S", null, "Add Sprite"))
				MovieAddItem(animation, view, "SPRITE");
			if (Add("gmAddSound", "♪", null, "Add Sound"))
				MovieAddItem(animation, view, "SOUND");
			if (Add("gmDeleteItem", "", Icon("trash", IconWhite), "Delete Movie Item"))
				MovieDeleteSelected(animation, view);
			void Label(string text, int y) => c.Text(Rc(group.Min.X + 9, y, group.Max.X - 9, y + 18), text, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			Label("Frames:", group.Min.Y + 75);
			var frames = Rc(group.Min.X + 9, group.Min.Y + 96, group.Max.X - 9, group.Min.Y + 126);
			c.Sunken(frames, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
			var frameCount = Math.Max(1, animation.FrameCount).ToString(CultureInfo.InvariantCulture);
			var typed = c.Input(GaniMovieInput(view, "frames"), Rc(frames.Min.X + 6, frames.Min.Y, frames.Max.X - 30, frames.Max.Y), frameCount, "").Text;
			if (typed != frameCount && TryInt(typed, out var number) && number > 0 && number != animation.FrameCount)
			{
				animation.FrameCount = number;
				if (view.Frame >= number)
					view.Frame = number - 1;
				GaniDirtyNow();
			}
			var up = Rc(frames.Max.X - 28, frames.Min.Y + 4, frames.Max.X - 12, frames.Min.Y + 14);
			var down = Rc(frames.Max.X - 28, frames.Max.Y - 14, frames.Max.X - 12, frames.Max.Y - 4);
			if (Area("gmFramesUp").Update(c.Frame, up, PointerCursor.Pointer).Clicked)
			{
				GaniSnapshot(animation, view);
				animation.FrameCount = Math.Max(1, animation.FrameCount + 1);
				GaniMovieInput(view, "frames").SetText(animation.FrameCount.ToString(CultureInfo.InvariantCulture));
				GaniDirtyNow();
			}
			else
			{
				c.TextMid(up, "▲", 8, c.Th.Text, TextAlign.Center);
			}
			if (Area("gmFramesDown").Update(c.Frame, down, PointerCursor.Pointer).Clicked)
			{
				if (animation.FrameCount > 1)
				{
					GaniSnapshot(animation, view);
					animation.FrameCount--;
					GaniMovieInput(view, "frames").SetText(animation.FrameCount.ToString(CultureInfo.InvariantCulture));
					if (view.Frame >= animation.FrameCount)
						view.Frame = animation.FrameCount - 1;
					GaniDirtyNow();
				}
			}
			else
			{
				c.TextMid(down, "▼", 8, c.Th.Text, TextAlign.Center);
			}
			bool Check(string id, string text, int y, bool on)
			{
				var box = Rc(group.Min.X + 9, y, group.Min.X + 25, y + 16);
				var click = Area(id).Update(c.Frame, box, PointerCursor.Pointer);
				c.Fill(box, c.Th.PanelDark);
				c.Stroke(box, 1, c.Th.BorderHover);
				if (on)
					c.CheckMark(box, IconWhite);
				c.Text(Rc(group.Min.X + 33, y - 1, group.Max.X - 9, y + 17), text, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
				return click.Clicked;
			}
			if (Check("gmAuto", "Automatic Gani Setting", group.Min.Y + 140, !MovieAutoOff))
			{
				MovieAutoOff = !MovieAutoOff;
				SaveSettings();
			}
			Label("Selected:", group.Min.Y + 166);
			var names = new List<string> { "(none)" };
			var ids = new List<int> { -1 };
			var selected = 0;
			foreach (var each in animation.MovieItems)
			{
				var current = MovieState(each, view.Frame).State;
				names.Add(MovieKindLabel(each.Kind) + " " + each.Id.ToString(CultureInfo.InvariantCulture) + ": " + FirstNonEmpty(S(current, "name"), each.Name));
				ids.Add(each.Id);
				if (each.Id == view.MovieSel)
					selected = names.Count - 1;
			}
			DropdownButton(c, "gmItems", Rc(group.Min.X + 9, group.Min.Y + 187, group.Max.X - 9, group.Min.Y + 217), names[selected], names, selected, index =>
			{
				if (index >= 0 && index < ids.Count)
				{
					view.MovieSel = ids[index];
					view.MovieInputs = [];
				}
			});
			(string Id, string Text)[] keyButtons = [("gmPrevKey", "<"), ("gmAddKey", "+"), ("gmDelKey", "-"), ("gmNextKey", ">")];
			for (var i = 0; i < keyButtons.Length; i++)
			{
				var rect = Rc(group.Min.X + 9 + i * 55, group.Min.Y + 217, group.Min.X + 9 + i * 55 + 51, group.Min.Y + 247);
				if (c.Button(Bs(keyButtons[i].Id), rect, keyButtons[i].Text, new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }))
				{
					switch (keyButtons[i].Id)
					{
						case "gmPrevKey":
							MovieKeyNav(animation, view, -1);
							break;
						case "gmNextKey":
							MovieKeyNav(animation, view, 1);
							break;
						case "gmAddKey":
							MovieAddKey(animation, view);
							break;
						case "gmDelKey":
							MovieDeleteKey(animation, view);
							break;
					}
				}
			}
			string[] kinds = ["CHAR", "SPRITE", "SOUND", "TEXT"];
			Label("Kind:", group.Min.Y + 253);
			DropdownButton(c, "gmKind", Rc(group.Min.X + 9, group.Min.Y + 274, group.Max.X - 9, group.Min.Y + 304), kind, kinds, Math.Max(0, Array.IndexOf(kinds, kind)), index =>
			{
				if (item is not null && index >= 0 && index < kinds.Length)
				{
					GaniSnapshot(animation, view);
					item.Kind = kinds[index];
					GaniDirtyNow();
				}
			});
			void Field(string id, string key, RectI rect, string value)
			{
				var input = GaniMovieInput(view, id);
				SyncInput(c, input, value);
				var text = c.Input(input, rect, value, "").Text;
				if (text != value)
					Update(key, text);
			}
			void FieldAt(string labelText, int y, string key, string value)
			{
				Label(labelText, y);
				c.MarkRect("gmLabel:" + key, Rc(group.Min.X + 9, y, group.Max.X - 9, y + 18));
				var rect = Rc(group.Min.X + 9, y + 21, group.Max.X - 9, y + 51);
				if (key == "text")
					c.MarkRect("gmText", rect);
				else if (key == "file")
					c.MarkRect("gmSoundFile", rect);
				Field(key, key, rect, value);
			}
			var name = S(state, "name");
			var nameKey = "name";
			if (item is not null)
				name = FirstNonEmpty(name, item.Name);
			if (kind == "TEXT")
			{
				name = S(state, "text");
				nameKey = "text";
			}
			Label("Name/Text:", group.Min.Y + 310);
			Field("name", nameKey, Rc(group.Min.X + 9, group.Min.Y + 331, group.Max.X - 9, group.Min.Y + 361), name);
			FieldAt("Ani:", group.Min.Y + 375, "ani", S(state, "ani"));
			FieldAt("Chat:", group.Min.Y + 440, "chat", S(state, "chat"));
			var dir = 2;
			if (TryInt(S(state, "dir"), out var parsedDir))
				dir = Clamp(parsedDir, 0, 3);
			Label("Dir:", group.Min.Y + 505);
			string[] dirNames = ["up", "left", "down", "right"];
			DropdownButton(c, "gmDir", Rc(group.Min.X + 9, group.Min.Y + 526, group.Max.X - 9, group.Min.Y + 556), dirNames[dir], dirNames, dir, index =>
			{
				if (index >= 0 && index < 4)
					Update("dir", index.ToString(CultureInfo.InvariantCulture));
			});
			FieldAt("Layer:", group.Min.Y + 562, "layer", FirstNonEmpty(S(state, "layer"), "1"));
			if (Check("gmVisible", "Visible", group.Min.Y + 627, MovieOn(S(state, "visible"))))
				Update("visible", MovieOn(S(state, "visible")) ? "false" : "true");
			if (Check("gmPlayerLook", "Player Look", group.Min.Y + 653, MovieOn(S(state, "playerlook"))))
				Update("playerlook", MovieOn(S(state, "playerlook")) ? "false" : "true");
			switch (kind)
			{
				case "SPRITE":
					FieldAt("Sprite #:", group.Min.Y + 679, "sprite #", S(state, "sprite #"));
					break;
				case "SOUND":
					FieldAt("Sound File:", group.Min.Y + 679, "file", S(state, "file"));
					break;
				case "TEXT":
					{
						FieldAt("Text:", group.Min.Y + 679, "text", S(state, "text"));
						(string Label, string Key, string Value)[] fonts = [("Font", "font", S(state, "font")), ("Color", "color", S(state, "color")), ("Zoom", "zoom", FirstNonEmpty(S(state, "zoom"), "1"))];
						for (var i = 0; i < fonts.Length; i++)
						{
							var x = group.Min.X + 9 + i % 2 * 106;
							var y = group.Min.Y + 738 + i / 2 * 68;
							c.MarkRect("gmLabel:" + fonts[i].Key, Rc(x, y, x + 100, y + 18));
							c.Text(Rc(x, y, x + 100, y + 18), fonts[i].Label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
							var box = Rc(x, y + 18, x + 100, y + 48);
							c.MarkRect("gm:" + fonts[i].Key, box);
							Field(fonts[i].Key, fonts[i].Key, box, fonts[i].Value);
						}
						(string Key, string Label)[] flags = [("bold", "Bold"), ("italic", "Italic"), ("centered", "Centered"), ("rightaligned", "Right"), ("underline", "Underline"), ("strikeout", "Strikeout"), ("wordwrap", "Wrap"), ("shaded", "Shaded")];
						for (var i = 0; i < flags.Length; i++)
						{
							var col = i % 3;
							var row = i / 3;
							var rect = Rc(group.Min.X + 9 + col * 70, group.Min.Y + 874 + row * 46, group.Min.X + 9 + col * 70 + 64, group.Min.Y + 874 + row * 46 + 18);
							c.MarkRect("gmFlag:" + flags[i].Key, rect);
							var on = MovieOn(S(state, flags[i].Key));
							var next = c.Checkbox(Bs("gmFlag:" + flags[i].Key), rect, flags[i].Label, on);
							if (next != on)
								Update(flags[i].Key, next ? "true" : "false");
						}
						break;
					}
			}
			var toggle = Rc(group.Min.X + 9, group.Min.Y + lookBase, group.Max.X - 9, group.Min.Y + lookBase + 30);
			var arrow = view.MovieDefaultsOpen ? "▼" : "▶";
			c.MarkRect("gmDefaults", toggle);
			if (c.Button(Bs("gmDefaults"), toggle, "Defaults " + arrow, new ButtonOptions { Kind = ButtonKind.Dialog }))
				view.MovieDefaultsOpen = !view.MovieDefaultsOpen;
			if (!view.MovieDefaultsOpen)
				return;
			var split = toggle.Min.X + 96;
			var head = Rc(toggle.Min.X, toggle.Max.Y + 4, toggle.Max.X, toggle.Max.Y + 35);
			void Cell(RectI box, string text)
			{
				c.Stroke(box, 1, c.Th.Border);
				c.TextMid(Rc(box.Min.X + 9, box.Min.Y, box.Max.X - 4, box.Max.Y), text, 12, c.Th.Text, TextAlign.Start);
			}
			c.Fill(head, c.Th.DialogTitle);
			Cell(Rc(head.Min.X, head.Min.Y, split + 1, head.Max.Y), "Head");
			Cell(Rc(split, head.Min.Y, head.Max.X, head.Max.Y), "Value");
			for (var i = 0; i < MovieAppearanceKeys.Length; i++)
			{
				var key = MovieAppearanceKeys[i];
				var y = head.Max.Y + i * MovieRowHeight;
				if (y + MovieRowHeight < r.Min.Y || y > r.Max.Y)
					continue;
				Cell(Rc(head.Min.X, y - 1, split + 1, y + MovieRowHeight), key.ToUpperInvariant());
				var value = Rc(split, y - 1, head.Max.X, y + MovieRowHeight);
				c.Stroke(value, 1, c.Th.Border);
				c.MarkRect("gmLook:" + key, value.Inset(8));
				Field("look_" + key, key, value.Inset(8), S(state, key));
			}
		});
		ScrollBar(c, "ganiMovieBar", r, view.MovieScroll, groupHeight + 16);
	}
}
