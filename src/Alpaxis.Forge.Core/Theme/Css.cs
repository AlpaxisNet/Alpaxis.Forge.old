using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.Theme;

/// <summary>Reads the colours of a custom stylesheet and lays them over a palette.</summary>
public static partial class Css
{
	[GeneratedRegex(@"/\*[\s\S]*?\*/")]
	private static partial Regex CommentPattern();

	[GeneratedRegex(@"([^{}]+)\{([^{}]*)\}")]
	private static partial Regex RulePattern();

	[GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b|rgba?\([^)]*\)|\b(?:black|white)\b", RegexOptions.ECMAScript)]
	private static partial Regex ColorPattern();

	/// <summary>Returns the declarations of a stylesheet keyed by "selector|property", and its variables by name.</summary>
	public static Dictionary<string, string> Values(string css)
	{
		var values = new Dictionary<string, string>();
		foreach (Match rule in RulePattern().Matches(CommentPattern().Replace(css, "")))
		{
			foreach (var declaration in rule.Groups[2].Value.Split(';'))
			{
				var colon = declaration.IndexOf(':', StringComparison.Ordinal);
				if (colon < 0)
					continue;
				var property = declaration[..colon].Trim();
				var text = declaration[(colon + 1)..];
				var important = text.IndexOf("!important", StringComparison.Ordinal);
				var value = (important < 0 ? text : text.Remove(important, "!important".Length)).Trim();
				if (property.StartsWith("--", StringComparison.Ordinal))
				{
					values[property] = value;
					continue;
				}
				foreach (var selector in rule.Groups[1].Value.Split(','))
					values[selector.Trim() + "|" + property] = value;
			}
		}
		return values;
	}

	/// <summary>Reads the first colour of a CSS value.</summary>
	public static bool TryColor(string value, out Rgba color)
	{
		color = default;
		var found = ColorPattern().Match(value);
		if (!found.Success)
			return false;
		var text = found.Value;
		if (text == "black")
		{
			color = new Rgba(0, 0, 0);
			return true;
		}
		if (text == "white")
		{
			color = new Rgba(255, 255, 255);
			return true;
		}
		if (text[0] == '#')
			return TryHex(text[1..], out color);
		var parts = text[(text.IndexOf('(', StringComparison.Ordinal) + 1)..^1].Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length < 3)
			return false;
		var channel = new double[] { 0, 0, 0, 1 };
		for (var index = 0; index < Math.Min(4, parts.Length); index++)
			if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out channel[index]))
				return false;
		color = new Rgba(Clamp(channel[0]), Clamp(channel[1]), Clamp(channel[2]), Clamp(channel[3] * 255));
		return true;
	}

	/// <summary>Lays a stylesheet's colours over a palette. When the stylesheet sets none, the base palette comes back with no remap change.</summary>
	public static ThemeResult Apply(Palette basePalette, string css)
	{
		var values = Values(css);
		var palette = basePalette with { };
		var applied = false;
		void Set(string[] keys, params Action<Rgba>[] targets)
		{
			foreach (var key in keys)
			{
				var found = values.TryGetValue(key, out var value);
				if (!found && key.EndsWith("|background", StringComparison.Ordinal))
					found = values.TryGetValue(key + "-color", out value);
				if (found && TryColor(value!, out var color))
				{
					foreach (var target in targets)
						target(color);
					applied = true;
					return;
				}
			}
		}
		Set(["body|background"], c => palette.WindowBg = c, c => palette.PanelDark = c);
		Set(["body|color"], c => palette.Text = c, c => palette.TitleText = c, c => palette.ChromeText = c, c => palette.TabActiveText = c, c => palette.MenuText = c, c => palette.InputText = c, c => palette.CheckboxMark = c);
		Set(["#wailsBar|background"], c => palette.TitleBar = c);
		Set(["#wailsBar .tb-title|color"], c => palette.TitleText = c);
		Set(["#wailsBar button:not(.tb-winbtn)|color", "#wailsBar .tb-winbtn|color"], c => palette.ChromeText = c);
		Set(["#wailsBar button:not(.tb-winbtn):hover|background", "#wailsBar .tb-winbtn:hover|background"], c => palette.ChromeHover = c);
		Set(["#wailsBar .tb-close:hover|background"], c => palette.CloseHover = c);
		Set(["#wailsBar|border-bottom"], c => palette.TitleBorder = c);
		Set([".left-panel|background", ".right-panel|background", ".toolbar|background"], c => palette.Panel = c, c => palette.MenuBg = c);
		Set([".left-panel|border-color", ".tabs|border-bottom"], c => palette.Border = c, c => palette.BorderLight = c, c => palette.MenuBorder = c, c => palette.SliderTrack = c, c => palette.ScrollThumb = c);
		Set([".toolbar button|background", ".right-panel button|background"], c => palette.PanelHeader = c, c => palette.PanelRaised = c);
		Set([".toolbar button:hover|background", ".right-panel button:hover|background"], c => palette.MenuHover = c, c => palette.BorderHover = c);
		Set([".toolbar button.active|background", ".canvas-controls button.active|background"], c => palette.Accent = c, c => palette.AccentDark = c);
		Set([".tabs|background"], c => palette.PanelDark = c, c => palette.ScrollTrack = c);
		Set([".tab|color"], c => palette.TabText = c);
		Set([".tab.active|background"], c => palette.TabActiveBg = c);
		Set([".tab.active|color"], c => palette.TabActiveText = c);
		Set([".tab:hover|background"], c => palette.TabHoverBg = c);
		Set([".left-panel label|color", ".sprite-settings label|color"], c => palette.TextDim = c, c => palette.TextFaint = c, c => palette.Placeholder = c);
		Set([".left-panel textarea|background", "--dialog-input-bg"], c => palette.InputBg = c);
		Set(["input[type=range]::-webkit-slider-thumb|background"], c => palette.SliderThumb = c);
		Set(["--dialog-bg"], c => palette.DialogBg = c, c => palette.DialogTitle = c);
		Set(["--dialog-border"], c => palette.InputBorder = c);
		Set(["--canvas-bg", ".canvas-container|background"], c => palette.CanvasVoid = c);
		Set(["--canvas-grid"], c => palette.CanvasGrid = c);
		Set(["--preview-bg", ".sprite-preview|background"], c => palette.SpriteBg = c);
		Set(["--sprite-preview-selection"], c => palette.SpriteSelected = c);
		Set(["--timeline-frame-bg"], c => palette.FrameBg = c);
		Set(["--timeline-frame-selected-bg"], c => palette.FrameSelected = c);
		Set(["--timeline-frame-multi-bg"], c => palette.FrameMulti = c);
		Set(["--quadrant-divider"], c => palette.Divider = c);
		Set(["--timeline-ruler-bg"], c => palette.RulerBg = c);
		Set(["--timeline-ruler-tick"], c => palette.RulerTick = c);
		Set(["--timeline-ruler-text"], c => palette.RulerText = c);
		Set(["--tooltip-bg"], c => palette.TooltipBg = c);
		Set(["--tooltip-color"], c => palette.TooltipText = c);
		Set(["--tooltip-border"], c => palette.TooltipBorder = c);
		if (!applied)
			return new ThemeResult(basePalette, null);
		palette.Name = basePalette.Name;
		if (palette.Border == palette.BorderLight || palette.PanelHeader != basePalette.PanelHeader)
			palette = ColorScheme.Bevel(palette);
		return new ThemeResult(palette, ColorScheme.Retarget(palette.WindowBg, palette.Panel, palette.Border, palette.Text, palette.ChromeHover, palette.TextDim, palette.BorderLight));
	}

	private static bool TryHex(string digits, out Rgba color)
	{
		color = default;
		if (digits.Length is 3 or 4)
			digits = string.Concat(Array.ConvertAll(digits.ToCharArray(), c => new string(c, 2)));
		if (digits.Length == 6)
			digits += "ff";
		if (digits.Length != 8 || !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packed))
			return false;
		color = new Rgba((byte)(packed >> 24), (byte)(packed >> 16), (byte)(packed >> 8), (byte)packed);
		return true;
	}

	private static byte Clamp(double value) => (byte)Math.Max(0, Math.Min(255, value));
}
