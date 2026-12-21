using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] SettingsFontNames = ["Arial", "chevyray", "chevyrayOeuf", "Comic Sans MS", "Courier New", "Georgia", "Helvetica", "Impact", "Press Start 2P", "Silkscreen", "Tahoma", "Tempus Sans ITC", "Times New Roman", "Trebuchet MS", "Verdana"];
	private static readonly string[] SettingsFontStyles = ["Normal", "Italic", "Bold", "Bold Italic"];
	private static readonly string[] SettingsFontSizes = ["8px", "10px", "12px", "14px", "16px", "18px", "20px"];

	private readonly ScrollState _settingsKbScroll = new();
	private readonly ScrollState _settingsGeneralScroll = new();
	private readonly Dictionary<string, SliderState> _settingSliders = [];
	private readonly object _captureTag = new();
	private int _settingsGeneralMax;
	private string _keybindCapture = "";
	private string _assocStatus = "";
	private bool _assocFailed;

	private SliderState SettingsSlider(string id)
	{
		if (!_settingSliders.TryGetValue(id, out var state))
			_settingSliders[id] = state = new SliderState();
		return state;
	}

	private static Rgba Lighter(Rgba color, byte amount) => new((byte)Math.Min(255, color.R + amount), (byte)Math.Min(255, color.G + amount), (byte)Math.Min(255, color.B + amount), color.A);

	private void DrawSettings(UiContext c, RectI window)
	{
		ModalBlockOnly(c, window);
		var w = Math.Min(c.Dp(400), window.Dx - 24);
		var h = Math.Min(c.Dp(589), window.Dy - 24);
		var r = Centered(window, w, h);
		c.MarkRect("settings.box", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.PanelDark);
		var inner = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Max.Y - 2);
		var title = RectI.From(inner.Min.X, inner.Min.Y, inner.Max.X, inner.Min.Y + 38);
		c.MarkRect("settings.title", title);
		c.Fill(title, c.Th.DialogTitle);
		c.DrawIcon(Icon("gear", c.Th.Text), RectI.From(title.Min.X + 14, title.Min.Y + 11, title.Min.X + 30, title.Min.Y + 27));
		c.Text(RectI.From(title.Min.X + 36, title.Min.Y + 10, title.Max.X - 260, title.Min.Y + 28), "Settings", 13, new Rgba(0xc0, 0xc0, 0xc0), TextAlign.Start);
		string[] tabs = ["General", "Canvas", "Keybinds"];
		int[] tabWidths = [77, 77, 86];
		var tx = title.Max.X;
		for (var index = tabs.Length - 1; index >= 0; index--)
			tx -= c.Dp(tabWidths[index]);
		c.Fill(RectI.From(title.Min.X, title.Max.Y - 1, title.Max.X, title.Max.Y), c.Th.BorderHover);
		for (var index = 0; index < tabs.Length; index++)
		{
			var tr = RectI.From(tx, title.Min.Y + 4, tx + c.Dp(tabWidths[index]) - 2, title.Max.Y);
			c.MarkRect("settings.tab:" + tabs[index], tr);
			var info = Area("settingsTab:" + tabs[index]).Update(c.Frame, tr, PointerCursor.Pointer);
			c.TextMid(tr, tabs[index], 12, c.Tab(tr, SettingsTab == index, info.Hover), TextAlign.Center);
			if (info.Clicked)
			{
				SettingsTab = index;
				_settingsKbScroll.Offset = 0;
				_settingsGeneralScroll.Offset = 0;
			}
			tx += c.Dp(tabWidths[index]);
		}
		var footerTop = inner.Max.Y - c.Dp(89);
		var panel = RectI.From(inner.Min.X + 20, title.Max.Y, inner.Max.X - 20, footerTop);
		c.MarkRect("settings.panel", panel);
		if (SettingsTab == 0)
			SettingsGeneral(c, panel);
		else if (SettingsTab == 1)
			SettingsCanvas(c, panel);
		else
			SettingsKeybinds(c, RectI.From(panel.Min.X, panel.Min.Y + 16, panel.Max.X - 18, panel.Max.Y));
		c.MarkRect("settings.footer", RectI.From(inner.Min.X, footerTop, inner.Max.X, inner.Max.Y));
		c.Fill(RectI.From(inner.Min.X, footerTop, inner.Max.X, footerTop + 1), c.Th.PanelDark);
		var fx0 = inner.Min.X + 20;
		var fx1 = inner.Max.X - 20;
		var colW = (fx1 - fx0 - 8) / 2;
		bool FooterButton(string id, RectI rect, string label, Rgba bg, Rgba fg)
		{
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			c.MarkRect(id, rect);
			var fill = info.Hover ? bg.Mix(new Rgba(0xff, 0xff, 0xff), 0.08f) : bg;
			c.Bevel(rect, fill, fill, info.Pressed && info.Hover);
			c.TextMid(rect, label, 12, fg, TextAlign.Center);
			return info.Clicked;
		}
		var row1 = footerTop + c.Dp(17);
		var row2 = row1 + c.Dp(28);
		var button = new Rgba(0x1a, 0x1a, 0x1a);
		if (FooterButton("settingsDefaults", RectI.From(fx0, row1, fx0 + colW, row1 + 24), "Defaults", button, c.Th.Text))
			ApplyDefaultSettings();
		var reset = RectI.From(fx0 + colW + 8, row1, fx1, row1 + 24);
		if (FooterButton("settingsReset", reset, "", button, c.Th.Text))
		{
			AskConfirm("Reset the editor to default state? This will reset zoom, pan, selections, UI layout, and all settings.", true, () =>
			{
				ApplyDefaultSettings();
				_settingsGeneralScroll.Offset = 0;
				_settingsKbScroll.Offset = 0;
				ShowSettings = false;
				_status = "Editor reset to defaults";
			});
		}
		var mid = new PointI(reset.Min.X + reset.Dx / 2, reset.Min.Y + reset.Dy / 2);
		c.DrawIcon(Icon("recycle", c.Th.Text), RectI.From(mid.X - 7, mid.Y - 7, mid.X + 7, mid.Y + 7));
		if (FooterButton("settingsCancel", RectI.From(fx0, row2, fx0 + colW, row2 + 24), "Cancel", button, c.Th.Text))
			ShowSettings = false;
		if (FooterButton("settingsOK", RectI.From(fx0 + colW + 8, row2, fx1, row2 + 24), "OK", new Rgba(0x44, 0x72, 0xc4), c.Th.TextOn))
		{
			ApplySettings();
			ShowSettings = false;
		}
	}

	private void SettingsGeneral(UiContext c, RectI panel)
	{
		c.MarkRect("settings.panel.general", panel);
		var content = RectI.From(panel.Min.X, panel.Min.Y + 16, panel.Max.X - 18, panel.Max.Y);
		var info = Area("settingsGeneral").Update(c.Frame, panel, PointerCursor.Default);
		if (info.Scroll.Y != 0)
			_settingsGeneralScroll.Offset += info.Scroll.Y;
		_settingsGeneralScroll.Clamp(_settingsGeneralMax);
		var start = content.Min.Y - _settingsGeneralScroll.Offset;
		var x = content.Min.X;
		var right = content.Max.X;
		var ink = new Rgba(0xe0, 0xe0, 0xe0);
		void Label(int y, string text) => c.Text(RectI.From(x, y, right, y + 18), text, 12, ink, TextAlign.Start);
		var fontIndex = 0;
		for (var index = 0; index < SettingsFontNames.Length; index++)
			if (string.Equals(SettingsFontNames[index], UiFont, StringComparison.OrdinalIgnoreCase))
				fontIndex = index;
		var sizeIndex = Clamp(UiFontSize / 2 - 4, 0, SettingsFontSizes.Length - 1);
		var y = start;
		c.WithClip(panel, () =>
		{
			if (c.Button(Bs("settingsTutorial"), RectI.From(content.Min.X, y, Math.Min(content.Max.X, content.Min.X + 130), y + 26), "Show Tutorial", new ButtonOptions { Kind = ButtonKind.Dialog }))
			{
				ShowSettings = false;
				RestartTutorials();
			}
			y += 42;
			Label(y, "Font:");
			DropdownButton(c, "settingsFont", RectI.From(x, y + 26, right, y + 56), SettingsFontNames[fontIndex], SettingsFontNames, fontIndex, i => UiFont = SettingsFontNames[i]);
			var alias = UiFontAlias(UiFont);
			if (_metrics.FontName != alias)
				_metrics = _metrics with { FontName = alias };
			y += 72;
			Label(y, "Font Size:");
			DropdownButton(c, "settingsFontSize", RectI.From(x, y + 26, right, y + 56), SettingsFontSizes[sizeIndex], SettingsFontSizes, sizeIndex, i => UiFontSize = 8 + i * 2);
			if (UiFontSize >= 8 && (_metrics.BodySize != UiFontSize || _metrics.SmallSize != Math.Max(8, UiFontSize - 1)))
				_metrics = _metrics with { BodySize = UiFontSize, SmallSize = Math.Max(8, UiFontSize - 1) };
			y += 72;
			Label(y, "Font Style:");
			DropdownButton(c, "settingsFontStyle", RectI.From(x, y + 26, right, y + 56), SettingsFontStyles[UiFontStyle % SettingsFontStyles.Length], SettingsFontStyles, UiFontStyle % SettingsFontStyles.Length, i =>
			{
				UiFontStyle = i;
				_metrics = _metrics with { FontStyle = i };
			});
			y += 72;
			Label(y, string.Create(CultureInfo.InvariantCulture, $"UI Scale: {UiScale}%"));
			var scale = c.Slider(SettingsSlider("uiScale"), RectI.From(x, y + 26, right, y + 34), UiScale, 50, 200);
			UiScale = (int)Math.Round(scale, MidpointRounding.AwayFromZero);
			var number = UiScale.ToString(CultureInfo.InvariantCulture);
			var (typed, _) = c.Input(Input("settingsUIScaleNumber"), RectI.From(x, y + 48, right, y + 74), number, "");
			if (typed != number && int.TryParse(typed.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
				UiScale = Clamp(parsed, 50, 200);
			y += 90;
			c.Fill(RectI.From(x, y, right, y + 1), new Rgba(0x0a, 0x0a, 0x0a));
			Label(y + 16, "Options:");
			y += 48;
			void CheckRow(string id, int yy, string text, bool value, Action<bool> set)
			{
				var box = RectI.From(x, yy, x + 16, yy + 16);
				c.MarkRect("settings.check:" + id, box);
				if (value)
				{
					c.Fill(box, new Rgba(0x4a, 0x9e, 0xff));
					c.CheckMark(box, IconWhite);
				}
				else
				{
					c.Fill(box, c.Th.InputBg);
					c.Stroke(box, 1, c.Th.BorderHover);
				}
				c.Text(RectI.From(x + 24, yy - 1, right, yy + 17), text, 12, ink, TextAlign.Start);
				if (Area(id).Update(c.Frame, RectI.From(x, yy, right, yy + 18), PointerCursor.Pointer).Clicked)
					set(!value);
			}
			CheckRow("settingsSwapKeys", y, "Swap WASD/Arrow Keys", SwapKeys, v => SwapKeys = v);
			y += 26;
			CheckRow("settingsPixelRendering", y, "Pixel Perfect Rendering", PixelPerfect, v => PixelPerfect = v);
			y += 26;
			CheckRow("settingsShowHud", y, "Show HUD in Play Mode", ShowHud, v => ShowHud = v);
			y += 26;
			CheckRow("settingsAutoSave", y, "Auto Save", Autosave, v => Autosave = v);
			y += 26;
			CheckRow("settingsAutoReload", y, "Auto Reload Changed Files", AutoReload, v => AutoReload = v);
			y += 26;
			CheckRow("settingsShowGrid", y, "Show Grid", ShowGrid, v => ShowGrid = v);
			y += 26;
			CheckRow("settingsShowGaniGuides", y, "Show Gani Guides", GaniGuides, v => GaniGuides = v);
			y += 26;
			CheckRow("settingsGifAnimations", y, "GIF Animations", GifAnimations, v => GifAnimations = v);
			y += 26;
			CheckRow("settingsLightEffects", y, "Light Effects", LightEffects, v => LightEffects = v);
			y += 26;
			CheckRow("settingsShowPlaceholders", y, "Show Placeholders", ShowPlaceholders, v => ShowPlaceholders = v);
			y += 26;
			CheckRow("settingsTimelinePreviews", y, "Timeline Frame Previews", TimelinePreviews, v => TimelinePreviews = v);
			y += 26;
			c.Fill(RectI.From(content.Min.X, y + 8, content.Max.X, y + 9), new Rgba(0x0a, 0x0a, 0x0a));
			c.Text(RectI.From(content.Min.X, y + 25, content.Max.X, y + 43), "System:", 12, ink, TextAlign.Start);
			var br = RectI.From(content.Min.X, y + 49, Math.Min(content.Max.X, content.Min.X + 230), y + 75);
			if (c.Button(Bs("settingsRegisterAssoc"), br, "Register File Associations", new ButtonOptions { Kind = ButtonKind.Dialog }))
			{
				_assocStatus = "Registering...";
				_assocFailed = false;
				Fire(async () =>
				{
					try
					{
						_assocStatus = await Host.RegisterFileAssociationsAsync().ConfigureAwait(true);
						_assocFailed = false;
					}
					catch (Exception failure) when (failure is NotSupportedException or System.IO.IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
					{
						_assocStatus = failure.Message;
						_assocFailed = true;
					}
				});
			}
			var status = _assocFailed ? new Rgba(0xff, 0x66, 0x66) : new Rgba(0x66, 0xcc, 0x66);
			c.Text(RectI.From(content.Min.X, y + 81, content.Max.X, y + 120), _assocStatus, 11, status, TextAlign.Start);
			y += 112;
		});
		var used = y + _settingsGeneralScroll.Offset - panel.Min.Y;
		_settingsGeneralMax = Math.Max(0, used - panel.Dy);
		ScrollBar(c, "settingsGeneralBar", panel, _settingsGeneralScroll, used);
	}

	private void SettingsCanvas(UiContext c, RectI panel)
	{
		c.MarkRect("settings.panel.canvas", panel);
		var content = RectI.From(panel.Min.X, panel.Min.Y + 16, panel.Max.X - 18, panel.Max.Y);
		var x = content.Min.X;
		var right = content.Max.X;
		var ink = new Rgba(0xe0, 0xe0, 0xe0);
		c.WithClip(panel, () =>
		{
			c.Text(RectI.From(x, content.Min.Y, right, content.Min.Y + 18), "Selection Border:", 12, ink, TextAlign.Start);
			var y = content.Min.Y + 30;
			c.Text(RectI.From(x, y, right, y + 18), "Color:", 12, ink, TextAlign.Start);
			var well = RectI.From(x, y + 26, right, y + 58);
			DrawColorWell(c, well, SelBorderColor);
			c.MarkRect("settings.selColor", well);
			var hex = HexColor(SelBorderColor);
			var (typed, _) = c.Input(Input("settingsSelColor"), RectI.From(x, y + 64, right, y + 90), hex, "");
			if (typed != hex && ParseHexColor(typed.Trim(), out var color))
				SelBorderColor = color;
			y += 106;
			c.Text(RectI.From(x, y, right, y + 18), "Thickness:", 12, ink, TextAlign.Start);
			var thickness = c.Slider(SettingsSlider("selBorderWidth"), RectI.From(x, y + 26, right, y + 34), SelBorderWidth, 1, 10);
			SelBorderWidth = Clamp((int)Math.Round(thickness, MidpointRounding.AwayFromZero), 1, 10);
			var width = SelBorderWidth.ToString(CultureInfo.InvariantCulture);
			var (widthText, _) = c.Input(Input("settingsSelWidth"), RectI.From(x, y + 48, right, y + 74), width, "");
			if (widthText != width && int.TryParse(widthText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
				SelBorderWidth = Clamp(parsed, 1, 10);
			y += 90;
			c.Text(RectI.From(x, y, right, y + 18), string.Create(CultureInfo.InvariantCulture, $"Opacity: {SelBorderOpacity}%"), 12, ink, TextAlign.Start);
			var opacity = c.Slider(SettingsSlider("selBorderOpacity"), RectI.From(x, y + 26, right, y + 34), SelBorderOpacity, 0, 100);
			SelBorderOpacity = Clamp((int)Math.Round(opacity, MidpointRounding.AwayFromZero), 0, 100);
		});
	}

	private void SettingsKeybinds(UiContext c, RectI content)
	{
		var total = 26;
		var firstSection = true;
		var binds = ShownKeybinds();
		foreach (var row in binds)
		{
			if (row.Section)
			{
				if (!firstSection)
					total += 6;
				total += 23;
				firstSection = false;
			}
			else
			{
				total += 23;
			}
		}
		var maxScroll = Math.Max(0, total - content.Dy);
		var info = Area("settingsKB").Update(c.Frame, content, PointerCursor.Default);
		if (info.Scroll.Y != 0)
			_settingsKbScroll.Offset += info.Scroll.Y;
		_settingsKbScroll.Clamp(maxScroll);
		if (_keybindCapture != "")
		{
			c.Frame.Focus(_captureTag);
			foreach (var key in c.Frame.Keys.TakeKeys(_captureTag))
			{
				if (!key.Pressed)
					continue;
				if (key.Name == KeyNames.Escape)
				{
					_keybindCapture = "";
					_status = "Rebind cancelled";
					break;
				}
				AssignKeybind(_keybindCapture, _keybindCapture.StartsWith("level:", StringComparison.Ordinal) ? RefBinding(key) : KeybindString(key));
				break;
			}
			if (_keybindCapture == "" && c.Frame.IsFocused(_captureTag))
				c.Frame.Focus(null);
		}
		c.WithClip(content, () =>
		{
			var top = content.Min.Y - _settingsKbScroll.Offset;
			c.Text(RectI.From(content.Min.X, top, content.Min.X + 108, top + 18), "Editable Shortcuts", 12, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Start);
			c.MarkRect("settings.kb.header", RectI.From(content.Min.X, top, content.Max.X, top + 18));
			c.Text(RectI.From(content.Min.X + 112, top, content.Max.X, top + 18), "click to rebind   ·   right-click to reset", 10, new Rgba(0x66, 0x66, 0x66), TextAlign.Start);
			var y = top + 26;
			var first = true;
			var rowIndex = 0;
			foreach (var kb in binds)
			{
				var label = kb.Label == "" ? kb.Action : kb.Label;
				if (kb.Section)
				{
					if (!first)
						y += 6;
					c.Text(RectI.From(content.Min.X + 16, y, content.Max.X, y + 17), kb.Action.ToUpperInvariant(), 11, new Rgba(0x88, 0x88, 0x88), TextAlign.Start);
					y += 23;
					first = false;
					continue;
				}
				c.TextMid(RectI.From(content.Min.X + 16, y, content.Max.X - 82, y + 18), label, 12, new Rgba(0xc0, 0xc0, 0xc0), TextAlign.Start);
				var br = RectI.From(content.Max.X - 72, y, content.Max.X, y + 18);
				c.MarkRect(string.Create(CultureInfo.InvariantCulture, $"settings.kb:{rowIndex}"), br);
				rowIndex++;
				var binfo = Area("kb:" + kb.Action).Update(c.Frame, br, PointerCursor.Pointer);
				c.Fill(br, c.Th.InputBg);
				c.Stroke(br, 1, new Rgba(0x44, 0x44, 0x44));
				var keyLabel = kb.Key;
				if (_keybindCapture == kb.Action)
				{
					keyLabel = "...";
					c.Stroke(br, 1, c.Th.Accent);
				}
				c.TextMid(br, keyLabel, 11, c.Th.Text, TextAlign.Center);
				if (binfo.Clicked)
				{
					_keybindCapture = kb.Action;
					_status = "Press a key for " + label;
				}
				if (binfo.RightClick)
					ResetKeybind(kb.Action);
				y += 23;
			}
		});
		ScrollBar(c, "settingsKBBar", RectI.From(content.Min.X, content.Min.Y, content.Max.X + 14, content.Max.Y), _settingsKbScroll, total);
	}
}
