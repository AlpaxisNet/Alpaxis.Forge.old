using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] BaddyTypeNames = ["Gray Soldier", "Blue Soldier", "Red Soldier", "Shooting Soldier", "Swamp Soldier", "Frog", "Spider", "Golden Warrior", "Lizardon", "Dragon"];

	private static readonly string[] ChestItems =
	[
		"greenrupee", "bluerupee", "redrupee", "bombs", "darts", "heart", "glove1", "bow", "bomb", "shield", "sword", "fullheart", "superbomb",
		"battleaxe", "goldensword", "mirrorshield", "glove2", "lizardshield", "lizardsword", "goldrupee", "fireball", "fireblast", "nukeshot", "joltbomb", "spinattack",
	];

	private Dictionary<string, InputState> _objInputs = [];
	private bool _objSignInit;
	private CodeEditorState? _objSign;

	/// <summary>Whether the dialog of a link, sign, chest or baddy is open.</summary>
	public bool ShowObject { get; set; }

	/// <summary>The index of the object the dialog edits.</summary>
	public int ObjIndex { get; set; }

	/// <summary>Opens the dialog of the object under a tile.</summary>
	private void OpenObjectEditor(LevelDocument level, int tileX, int tileY) => OpenObjectEditorAt(level, ObjectAt(level, tileX, tileY));

	/// <summary>Opens the dialog of an object of the level.</summary>
	private void OpenObjectEditorAt(LevelDocument level, int index)
	{
		if (index < 0 || index >= level.Level.Objects.Count)
			return;
		ObjIndex = index;
		_objInputs = [];
		_objSignInit = false;
		DropdownId = "";
		var item = level.Level.Objects[index];
		if (item.Type == LevelObjectKind.Chest && item.ItemName == "")
			item.ItemName = "greenrupee";
		level.Snapshot();
		ShowObject = true;
	}

	private void DrawObjectDialog(UiContext c, RectI window)
	{
		var level = ActiveLevel();
		if (level is null || ObjIndex < 0 || ObjIndex >= level.Level.Objects.Count)
		{
			ShowObject = false;
			return;
		}
		var item = level.Level.Objects[ObjIndex];
		ModalBlockOnly(c, window);
		int w = c.Dp(420);
		int h = c.Dp(220);
		int titleH = c.Dp(34);
		int footerH = c.Dp(42);
		switch (item.Type)
		{
			case LevelObjectKind.Sign:
				(w, h, footerH) = (c.Dp(500), c.Dp(276), c.Dp(38));
				break;
			case LevelObjectKind.Chest:
				(w, h, footerH) = (c.Dp(380), c.Dp(134), c.Dp(38));
				break;
			case LevelObjectKind.Baddy:
				(w, h, titleH) = (c.Dp(420), c.Dp(319), c.Dp(40));
				break;
		}
		var r = Centered(window, w, h);
		c.MarkRect("objectDialog", r);
		c.Fill(r, new Rgba(0x2b, 0x2b, 0x2b));
		c.Stroke(r, 2, new Rgba(0x1a, 0x1a, 0x1a));
		var title = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Min.Y + 2 + titleH);
		c.MarkRect("objectTitle", title);
		c.Fill(title, new Rgba(0x35, 0x35, 0x35));
		var name = item.Type switch
		{
			LevelObjectKind.Link => "Link Properties",
			LevelObjectKind.Sign => "Sign Text",
			LevelObjectKind.Chest => "Chest Properties",
			LevelObjectKind.Baddy => "Edit Baddy",
			_ => "",
		};
		var iconX = title.Min.X + 12;
		var iconY = title.Min.Y + (titleH - 16) / 2;
		var iconW = 16;
		PixelImage? icon = null;
		switch (item.Type)
		{
			case LevelObjectKind.Link:
				icon = Icon("arrow-right", new Rgba(0xff, 0xd7, 0));
				iconW = 13;
				iconY = title.Min.Y + (titleH - 13) / 2;
				break;
			case LevelObjectKind.Sign:
				icon = Assets.Image("images/sign.png");
				break;
			case LevelObjectKind.Chest:
				icon = Assets.Image("chest.png") ?? Assets.Image("images/chest.png");
				break;
			case LevelObjectKind.Baddy:
				icon = Assets.Image("images/baddy.png");
				iconY = title.Min.Y + (titleH - 24) / 2;
				break;
		}
		if (icon is not null)
		{
			var iconH = item.Type == LevelObjectKind.Baddy ? 24 : 16;
			c.DrawImage(icon, RectI.From(iconX, iconY, iconX + iconW, iconY + iconH), true);
		}
		var ink = new Rgba(0xe0, 0xe0, 0xe0);
		c.TextMid(RectI.From(iconX + iconW + 8, title.Min.Y, title.Max.X - 12, title.Max.Y), name, 13, ink, TextAlign.Start);
		var y = r.Min.Y + 2 + titleH;
		var labelX = r.Min.X + 2 + 12;
		string Field(string key, string label, string value, int rowH, int inputH, bool fixedLabel)
		{
			var lw = fixedLabel ? c.Dp(110) : c.Measure(label, 12, "chevyray", 1 << 20, TextAlign.Start).X;
			if (label == "Player hurt verse:")
			{
				c.TextMid(RectI.From(labelX, y + rowH / 2 - 16, labelX + lw, y + rowH / 2), "Player hurt", 12, ink, TextAlign.Start);
				c.TextMid(RectI.From(labelX, y + rowH / 2, labelX + lw, y + rowH / 2 + 16), "verse:", 12, ink, TextAlign.Start);
			}
			else
			{
				c.TextMid(RectI.From(labelX, y, labelX + lw, y + rowH), label, 12, ink, TextAlign.Start);
			}
			var ir = RectI.From(labelX + lw + 8, y + (rowH - inputH) / 2, r.Max.X - 2 - 12, y + (rowH - inputH) / 2 + inputH);
			c.MarkRect("object.field." + key, ir);
			if (!_objInputs.TryGetValue(key, out var state))
				_objInputs[key] = state = new InputState();
			var (text, _) = c.Input(state, ir, value, "");
			c.Stroke(ir, 1, new Rgba(0x55, 0x55, 0x55));
			y += rowH;
			return text;
		}
		switch (item.Type)
		{
			case LevelObjectKind.Link:
				{
					var next = Field("next", "Next Level", item.NextLevel, c.Dp(28), c.Dp(20), false);
					if (next != item.NextLevel)
						item.NextLevel = next.Trim();
					item.NextX = Field("nx", "Next X", item.NextX, c.Dp(28), c.Dp(20), false);
					item.NextY = Field("ny", "Next Y", item.NextY, c.Dp(28), c.Dp(20), false);
					var width = Field("w", "Width (tiles)", item.Width.ToString(CultureInfo.InvariantCulture), c.Dp(28), c.Dp(20), false);
					var height = Field("h", "Height (tiles)", item.Height.ToString(CultureInfo.InvariantCulture), c.Dp(28), c.Dp(20), false);
					if (int.TryParse(width, NumberStyles.Integer, CultureInfo.InvariantCulture, out var widthValue) && widthValue > 0)
						item.Width = widthValue;
					if (int.TryParse(height, NumberStyles.Integer, CultureInfo.InvariantCulture, out var heightValue) && heightValue > 0)
						item.Height = heightValue;
					break;
				}
			case LevelObjectKind.Sign:
				{
					var signR = RectI.From(r.Min.X + 2, y, r.Max.X - 2, y + c.Dp(200));
					c.MarkRect("objectText", signR);
					c.Fill(signR, new Rgba(0x1e, 0x1e, 0x1e));
					if (!_objSignInit || _objSign is null)
					{
						_objSignInit = true;
						_objSign = new CodeEditorState
						{
							Font = "chevyray",
							Size = 12,
							LineNumbers = false,
							GutterGap = 0,
							Colors = new CodeColors { Background = new Rgba(0x1e, 0x1e, 0x1e), Foreground = ink, Selection = c.Th.SelectionBg, Line = new Rgba(0, 0, 0, 0), LineNumber = ink },
						};
						_objSign.SetText(item.Text.TrimEnd('\n'));
					}
					var inner = signR.Inset(8);
					c.WithClip(inner, () => c.CodeEditor(_objSign, inner));
					y = signR.Max.Y;
					break;
				}
			case LevelObjectKind.Chest:
				{
					var lw = c.Measure("Item", 12, "chevyray", 1 << 20, TextAlign.Start).X;
					c.TextMid(RectI.From(labelX, y, labelX + lw, y + c.Dp(30)), "Item", 12, ink, TextAlign.Start);
					var selected = Math.Max(0, Array.IndexOf(ChestItems, item.ItemName));
					DropdownButton(c, "objChestItem", RectI.From(labelX + lw + 8, y + 4, r.Max.X - 2 - 12, y + 4 + c.Dp(22)), item.ItemName, ChestItems, selected, index =>
					{
						item.ItemName = ChestItems[index];
						level.Dirty = true;
						level.Touch();
					});
					y += c.Dp(30);
					var sign = Field("sign", "Sign Index", item.SignIndex.ToString(CultureInfo.InvariantCulture), c.Dp(28), c.Dp(20), false);
					if (int.TryParse(sign, NumberStyles.Integer, CultureInfo.InvariantCulture, out var signIndex))
						item.SignIndex = signIndex;
					break;
				}
			case LevelObjectKind.Baddy:
				{
					c.TextMid(RectI.From(labelX, y, r.Max.X - 2 - 12, y + c.Dp(34)), "Baddy options", 12, new Rgba(0xaa, 0xaa, 0xaa), TextAlign.Start);
					y += c.Dp(34);
					c.TextMid(RectI.From(labelX, y, r.Max.X - 2 - 12, y + c.Dp(21)), "Change the baddy type and baddy verses.", 11, new Rgba(0x88, 0x88, 0x88), TextAlign.Start);
					y += c.Dp(25);
					var rowH = c.Dp(74);
					var inputH = c.Dp(22);
					var fixedWidth = c.Dp(110);
					c.TextMid(RectI.From(labelX, y, labelX + fixedWidth, y + rowH), "Type:", 12, ink, TextAlign.Start);
					var selected = item.BaddyType;
					if (selected < 0 || selected >= BaddyTypeNames.Length)
						selected = 0;
					var ok = Art.TryBaddy(selected, out var sheet, out var src);
					var srcWidth = ok ? src.Dx : 0;
					var fieldR = RectI.From(labelX + fixedWidth + 8, y + (rowH - inputH) / 2, r.Max.X - 2 - 12 - srcWidth - 8, y + (rowH - inputH) / 2 + inputH);
					DropdownButton(c, "objBaddyType", fieldR, BaddyTypeNames[selected], BaddyTypeNames, selected, index => item.BaddyType = index);
					if (ok)
					{
						var dst = RectI.From(r.Max.X - 2 - 12 - src.Dx, y + (rowH - src.Dy) / 2, r.Max.X - 2 - 12, y + (rowH - src.Dy) / 2 + src.Dy);
						c.MarkRect("objectPreview", dst);
						c.DrawSubImage(sheet, src, dst, true);
					}
					y += rowH;
					item.Verses[0] = Field("v0", "Attack verse:", item.Verses[0], c.Dp(28), c.Dp(20), true);
					item.Verses[1] = Field("v1", "Hurt verse:", item.Verses[1], c.Dp(28), c.Dp(20), true);
					item.Verses[2] = Field("v2", "Player hurt verse:", item.Verses[2], c.Dp(44), c.Dp(20), true);
					break;
				}
		}
		var fy = r.Max.Y - 2 - footerH;
		c.MarkRect("objectFooter", RectI.From(r.Min.X + 2, fy, r.Max.X - 2, r.Max.Y - 2));
		c.Fill(RectI.From(r.Min.X + 2, fy, r.Max.X - 2, r.Max.Y - 2), new Rgba(0x35, 0x35, 0x35));
		bool Button(string id, string label, RectI br, Rgba bg, Rgba fg, Rgba border, PixelImage? image)
		{
			c.MarkRect("object." + id, br);
			var info = Area(id).Update(c.Frame, br, PointerCursor.Pointer);
			if (info.Hover)
				bg = Lighter(bg, 16);
			c.Bevel(br, bg, border, info.Pressed && info.Hover);
			if (image is not null)
			{
				var tw = c.Measure(label, 12, "chevyray", 1 << 20, TextAlign.Start).X;
				var x = br.Min.X + (br.Dx - 12 - 4 - tw) / 2;
				var iy = br.Min.Y + (br.Dy - 12) / 2;
				c.DrawImage(image, RectI.From(x, iy, x + 12, iy + 12), true);
				c.TextMid(RectI.From(x + 16, br.Min.Y, br.Max.X, br.Max.Y), label, 12, fg, TextAlign.Start);
			}
			else
			{
				c.TextMid(br, label, 12, fg, TextAlign.Center);
			}
			return info.Clicked;
		}
		var gray = new Rgba(0x44, 0x44, 0x44);
		var edge = new Rgba(0x55, 0x55, 0x55);
		var blue = new Rgba(0x44, 0x72, 0xc4);
		var rightX = r.Max.X - 2 - 12;
		if (item.Type == LevelObjectKind.Baddy)
		{
			if (Button("objDelete", "Delete", RectI.From(r.Min.X + 2 + 12, fy + 8, r.Min.X + 2 + 12 + c.Dp(87), fy + 8 + c.Dp(26)), new Rgba(0x8b, 0, 0), IconWhite, new Rgba(0x66, 0, 0), Icon("trash", IconWhite)))
			{
				level.Level.Objects.RemoveAt(ObjIndex);
				level.Dirty = true;
				level.Touch();
				ShowObject = false;
				return;
			}
			if (Button("objCancel", "Close", RectI.From(rightX - c.Dp(62), fy + 8, rightX, fy + 8 + c.Dp(26)), gray, ink, edge, null))
			{
				level.Dirty = true;
				level.Touch();
				ShowObject = false;
			}
			return;
		}
		var saveR = RectI.From(rightX - c.Dp(60), fy + 8, rightX, fy + 8 + c.Dp(22));
		var cancelR = RectI.From(saveR.Min.X - 8 - c.Dp(67), fy + 8, saveR.Min.X - 8, fy + 8 + c.Dp(22));
		if (item.Type == LevelObjectKind.Link)
		{
			cancelR = cancelR.Add(new PointI(0, 2));
			saveR = saveR.Add(new PointI(0, 2));
			var yellow = new Rgba(0xff, 0xd7, 0);
			if (Button("objHelper", "Link Helper", RectI.From(r.Min.X + 2 + 12, fy + 8, r.Min.X + 2 + 12 + c.Dp(114), fy + 8 + c.Dp(26)), new Rgba(0x3a, 0x3a, 0x3a), yellow, edge, Icon("link", yellow)))
			{
				BeginLinkHelper();
				return;
			}
		}
		if (Button("objSave", "Save", saveR, blue, IconWhite, new Rgba(0x30, 0x60, 0xa0), null))
		{
			if (item.Type == LevelObjectKind.Sign && _objSign is not null)
				item.Text = _objSign.Text.TrimEnd('\n');
			level.Dirty = true;
			level.Touch();
			ShowObject = false;
		}
		if (Button("objCancel", "Cancel", cancelR, gray, ink, edge, null))
		{
			level.Undo();
			ShowObject = false;
		}
	}
}
