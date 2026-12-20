using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The look of a stock button.</summary>
public enum ButtonKind
{
	/// <summary>A toolbar button.</summary>
	Toolbar,

	/// <summary>A small button.</summary>
	Small,

	/// <summary>A dialog button.</summary>
	Dialog,

	/// <summary>A title bar button.</summary>
	TitleBar,

	/// <summary>A window button.</summary>
	Window,

	/// <summary>The window close button.</summary>
	WindowClose,

	/// <summary>A flat button.</summary>
	Flat,
}

/// <summary>The state one button keeps between frames.</summary>
public sealed class ButtonState
{
	/// <summary>The pointer area.</summary>
	public PointerArea Area { get; } = new();

	/// <summary>Whether the button is shown as active.</summary>
	public bool Active { get; set; }

	/// <summary>A name for automation.</summary>
	public string Name { get; set; } = "";

	internal bool Muted { get; set; }
}

/// <summary>How a button is drawn.</summary>
public sealed class ButtonOptions
{
	/// <summary>The look.</summary>
	public ButtonKind Kind { get; set; }

	/// <summary>The icon, if any.</summary>
	public PixelImage? Icon { get; set; }

	/// <summary>The icon size in pixels; 0 means 16.</summary>
	public int IconSize { get; set; }

	/// <summary>Whether the button is shown as active.</summary>
	public bool Active { get; set; }

	/// <summary>Whether the button is disabled.</summary>
	public bool Disabled { get; set; }

	/// <summary>The hint shown while the pointer rests on it.</summary>
	public string Tooltip { get; set; } = "";

	/// <summary>Whether the label is bold.</summary>
	public bool Bold { get; set; }

	/// <summary>The horizontal padding; 0 means 8.</summary>
	public int PadX { get; set; }

	/// <summary>Whether the label is left aligned.</summary>
	public bool AlignLeft { get; set; }

	/// <summary>The fill when active; alpha 0 means the stock one.</summary>
	public Rgba ActiveFill { get; set; }

	/// <summary>The text colour when active; alpha 0 means the stock one.</summary>
	public Rgba ActiveText { get; set; }

	/// <summary>Whether the icon is drawn with interpolation.</summary>
	public bool SmoothIcon { get; set; }
}

public sealed partial class UiContext
{
	/// <summary>Draws a button and tells whether it was clicked.</summary>
	public bool Button(ButtonState state, RectI rect, string label, ButtonOptions option)
	{
		if (rect.IsEmpty)
			return false;
		MarkRect(state.Name, rect);
		var info = state.Area.Update(Frame, rect, PointerCursor.Pointer);
		var hover = info.Hover;
		var pressed = info.Pressed && hover;
		var enabled = !option.Disabled;
		state.Muted = hover && (state.Muted || info.Pressed || info.Started || info.Clicked);
		if (hover && !state.Muted && option.Tooltip != "")
			Tooltip(option.Tooltip, state.Area.LastPos);
		var th = Th;
		var fill = th.PanelRaised;
		var light = th.BorderLight;
		var dark = th.Border;
		var textColor = th.Text;
		var border = true;
		var chrome = option.Kind is ButtonKind.TitleBar or ButtonKind.Window or ButtonKind.WindowClose;
		switch (option.Kind)
		{
			case ButtonKind.Toolbar:
				fill = th.PanelHeader;
				break;
			case ButtonKind.Small:
				fill = th.Panel;
				break;
			case ButtonKind.Dialog:
				fill = th.InputBg;
				textColor = th.TextOn;
				break;
			case ButtonKind.TitleBar:
				fill = default;
				textColor = th.ChromeText;
				border = false;
				if (hover)
					fill = th.ChromeHover;
				if (pressed)
					fill = th.ChromeHover.Mix(th.WindowBg, 0.35f);
				break;
			case ButtonKind.Window:
				fill = default;
				textColor = th.ChromeText;
				border = false;
				if (hover)
				{
					fill = th.ChromeHover;
					textColor = th.Text;
				}
				break;
			case ButtonKind.WindowClose:
				fill = default;
				textColor = th.ChromeText;
				border = false;
				if (hover)
				{
					fill = th.CloseHover;
					textColor = Palette.Default.TextOn;
				}
				break;
			case ButtonKind.Flat:
				fill = default;
				textColor = th.Text;
				border = false;
				if (hover)
					fill = th.PanelRaised;
				break;
		}
		if (option.Active)
		{
			if (option.ActiveFill.A != 0)
			{
				fill = option.ActiveFill;
				if (option.ActiveText.A != 0)
					textColor = option.ActiveText;
			}
			else
			{
				fill = th.AccentDark;
				textColor = th.TextOn;
				light = th.Accent;
				dark = th.Border;
			}
		}
		if (hover && !chrome)
			fill = fill.Mix(th.PanelRaised, 0.8f);
		if (pressed && !chrome)
			fill = fill.Mix(th.Border, 0.45f);
		if (!enabled && option.Kind != ButtonKind.TitleBar)
			textColor = th.TextFaint;
		if (chrome || option.Kind == ButtonKind.Flat)
			Fill(rect, fill);
		else if (border && pressed)
			Sunken(rect, fill, light, dark);
		else if (border)
			Raised(rect, fill, light, dark);
		else
			Fill(rect, fill);
		var pad = option.PadX > 0 ? option.PadX : 8;
		var content = RectI.From(rect.Min.X + pad, rect.Min.Y, rect.Max.X - pad, rect.Max.Y);
		if (option.Icon is not null)
		{
			var iconSize = option.IconSize == 0 ? 16 : option.IconSize;
			if (option.Kind == ButtonKind.TitleBar)
				iconSize = 20;
			if (label == "")
			{
				var x = rect.Min.X + (rect.Dx - iconSize) / 2;
				var y = rect.Min.Y + (rect.Dy - iconSize) / 2;
				var iconRect = RectI.From(x, y, x + iconSize, y + iconSize);
				if (option.SmoothIcon)
					DrawIconSmooth(option.Icon, iconRect);
				else
					DrawIcon(option.Icon, iconRect);
			}
			else
			{
				var iconWidth = iconSize + 6;
				var total = Measure(label, Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).X;
				var start = rect.Min.X + (rect.Dx - (total + iconWidth)) / 2;
				var top = rect.Min.Y + (rect.Dy - iconSize) / 2;
				DrawIcon(option.Icon, RectI.From(start, top, start + iconSize, top + iconSize));
				content = RectI.From(start + iconWidth, rect.Min.Y, rect.Max.X, rect.Max.Y);
			}
		}
		if (label != "")
		{
			var height = Measure(label, Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).Y;
			var top = rect.Min.Y + (rect.Dy - height) / 2;
			Text(RectI.From(content.Min.X, top, content.Max.X, top + height + 2), label, Metrics.BodySize, textColor, option.AlignLeft ? TextAlign.Start : TextAlign.Center);
		}
		return info.Clicked && enabled;
	}

	/// <summary>Draws an icon-only toolbar button.</summary>
	public bool IconButton(ButtonState state, RectI rect, PixelImage? icon, bool active) => Button(state, rect, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = icon, IconSize = 16, Active = active });

	/// <summary>Draws a checkbox and returns its new value.</summary>
	public bool Checkbox(ButtonState state, RectI rect, string label, bool value)
	{
		MarkRect(state.Name, rect);
		var info = state.Area.Update(Frame, rect, PointerCursor.Pointer);
		var top = rect.Min.Y + (rect.Dy - 13) / 2;
		var box = RectI.From(rect.Min.X, top, rect.Min.X + 13, top + 13);
		var fill = info.Hover ? Th.PanelRaised : Th.InputBg;
		Sunken(box, fill, Th.BorderLight, Th.Border);
		if (value)
			Text(RectI.From(box.Min.X, box.Min.Y - 1, box.Max.X, box.Max.Y + 2), "✓", Metrics.BodySize, Th.CheckboxMark, TextAlign.Center);
		if (label != "")
			TextMid(RectI.From(box.Max.X + 8, rect.Min.Y, rect.Max.X, rect.Max.Y), label, Metrics.BodySize, Th.Text, TextAlign.Start);
		return info.Clicked ? !value : value;
	}
}
