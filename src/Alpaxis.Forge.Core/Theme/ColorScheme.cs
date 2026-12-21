using System.Collections.Generic;

namespace Alpaxis.Forge.Theme;

/// <summary>Builds the palette of a named colour scheme and the table that maps the stock chrome colours to it.</summary>
public static class ColorScheme
{
	private sealed record Colors(uint Bg, uint Panel, uint Border, uint Text, uint Hover, uint Button, uint ButtonHover, uint Input, uint Frame, uint Selected, uint Multi, uint Divider);

	private static readonly Dictionary<string, Colors> Schemes = new()
	{
		["Fusion Light"] = new(0xf5f5f5, 0xffffff, 0xd0d0d0, 0x1a1a1a, 0xe8e8e8, 0xffffff, 0xf0f0f0, 0xffffff, 0xc8a0a0, 0x90c090, 0x90a8c0, 0xd0d0d0),
		["Fusion Dark"] = new(0x1e1e1e, 0x2d2d2d, 0x0f0f0f, 0xe8e8e8, 0x3d3d3d, 0x2d2d2d, 0x3d3d3d, 0x1e1e1e, 0x5a2020, 0x1a4a1a, 0x1a2a4a, 0x0f0f0f),
		["Dark Style"] = new(0x1e1e1e, 0x252525, 0x3c3c3c, 0xcccccc, 0x3e3e3e, 0x252525, 0x3e3e3e, 0x1e1e1e, 0x5a2020, 0x1a4a1a, 0x1a2a4a, 0x3c3c3c),
		["Dark Orange"] = new(0x2a1f1a, 0x3a2f2a, 0x1a0f0a, 0xffaa55, 0x4a3f3a, 0x3a2f2a, 0x4a3f3a, 0x2a1f1a, 0x4a2a10, 0x2a3a10, 0x102a3a, 0x2a1a0a),
		["Aqua"] = new(0x0a1a1f, 0x1a2a2f, 0x0a0a0a, 0x55ffff, 0x2a3a3f, 0x1a2a2f, 0x2a3a3f, 0x0a1a1f, 0x1a3535, 0x0a2a1a, 0x0a1a38, 0x0a1a20),
		["Elegant Dark"] = new(0x1a1a1a, 0x2d2d2d, 0x404040, 0xe8e8e8, 0x3d3d3d, 0x2d2d2d, 0x3d3d3d, 0x1a1a1a, 0x5a2020, 0x1a4a1a, 0x1a2a4a, 0x404040),
		["Material Dark"] = new(0x121212, 0x1e1e1e, 0x333333, 0xffffff, 0x2e2e2e, 0x1e1e1e, 0x2e2e2e, 0x121212, 0x3a1010, 0x103a10, 0x10203a, 0x333333),
		["Light Style"] = new(0xffffff, 0xffffff, 0xe0e0e0, 0x000000, 0xf5f5f5, 0xffffff, 0xf0f0f0, 0xffffff, 0xe0b0b0, 0xb0d0b0, 0xb0c0d8, 0xe0e0e0),
		["Ayu Mirage"] = new(0x1f2430, 0x232834, 0x191e2a, 0xcbccc6, 0x2a2f3a, 0x232834, 0x2a2f3a, 0x1f2430, 0x3a1f1f, 0x1f3a1f, 0x1f2a3a, 0x191e2a),
		["Dracula"] = new(0x282a36, 0x343746, 0x21222c, 0xf8f8f2, 0x44475a, 0x343746, 0x44475a, 0x282a36, 0x44282a, 0x283844, 0x2a2844, 0x21222c),
	};

	private static readonly Dictionary<uint, int> Roles = new()
	{
		[0x111111] = 0,
		[0x151515] = 0,
		[0x181818] = 0,
		[0x1a1a1a] = 0,
		[0x1c1c1c] = 0,
		[0x1e1e1e] = 0,
		[0x1e1e1f] = 1,
		[0x222222] = 1,
		[0x252525] = 1,
		[0x2a2a2a] = 1,
		[0x2b2b2b] = 1,
		[0x2d2d2d] = 1,
		[0x0a0a0a] = 2,
		[0x404040] = 6,
		[0x444444] = 6,
		[0xc0c0c0] = 3,
		[0xc8c8cc] = 3,
		[0xcccccc] = 3,
		[0xd0d0d0] = 3,
		[0xdddddd] = 3,
		[0xe0e0e0] = 3,
		[0x303030] = 4,
		[0x333333] = 4,
		[0x353535] = 4,
		[0x383838] = 4,
		[0x3a3a3a] = 4,
		[0x3a3a3e] = 4,
		[0x3d3d3d] = 4,
		[0x555555] = 4,
		[0x666666] = 5,
		[0x888888] = 5,
		[0x999999] = 5,
		[0x9a9a9e] = 5,
		[0xaaaaaa] = 5,
	};

	/// <summary>The names of the schemes, in the order the settings list them.</summary>
	public static IReadOnlyCollection<string> Names => Schemes.Keys;

	/// <summary>Builds the palette of a scheme and the remap of the stock colours to it; an unknown name gives the default palette and no remap.</summary>
	public static ThemeResult Apply(string name)
	{
		if (!Schemes.TryGetValue(name, out var scheme))
			return new ThemeResult(Palette.Default, ColorRemap.None);
		var bg = Solid(scheme.Bg);
		var panel = Solid(scheme.Panel);
		var border = Solid(scheme.Border);
		var text = Solid(scheme.Text);
		var hover = Solid(scheme.Hover);
		var button = Solid(scheme.Button);
		var buttonHover = Solid(scheme.ButtonHover);
		var input = Solid(scheme.Input);
		var dim = Solid(text.Mix(panel, 0.3f).Value);
		var faint = Solid(text.Mix(panel, 0.5f).Value);
		var palette = Palette.Default with
		{
			Name = name,
			WindowBg = bg, PanelDark = bg, TabActiveBg = bg, DialogTitle = bg, ScrollTrack = bg, TooltipBg = bg,
			TitleBar = panel, Panel = panel, DialogBg = panel, MenuBg = panel, SliderThumb = panel,
			Border = border, BorderLight = border, TitleBorder = border, TooltipBorder = border, InputBorder = border, MenuBorder = border, SliderTrack = border, ScrollThumb = border,
			TitleText = text, ChromeText = text, Text = text, TabActiveText = text, TooltipText = text, InputText = text, CheckboxMark = text, MenuText = text,
			ChromeHover = hover, BorderHover = hover, TabHoverBg = hover, MenuHover = hover,
			PanelHeader = button, PanelRaised = buttonHover, InputBg = input,
			TextDim = dim, TextFaint = faint, TabText = dim, Placeholder = faint,
			AccentDark = Rgba.Rgb(0x4a9eff),
			FrameBg = Solid(scheme.Frame), FrameSelected = Solid(scheme.Selected), FrameMulti = Solid(scheme.Multi), Divider = Solid(scheme.Divider),
			RulerBg = border, RulerTick = text, RulerText = text, SpriteBg = bg, SpriteSelected = Rgba.Rgb(0x4a9eff),
		};
		if (scheme.Bg >> 16 > 0x80)
			palette = palette with { TextOn = text, ScrollThumb = hover };
		palette = Bevel(palette);
		return new ThemeResult(palette, Retarget(bg, panel, palette.Border, text, hover, dim, palette.BorderLight));
	}

	/// <summary>Builds the remap that sends each stock colour to the colour of its role.</summary>
	internal static ColorRemap Retarget(params Rgba[] targets)
	{
		var map = new Dictionary<uint, Rgba>();
		foreach (var (stock, role) in Roles)
			map[stock] = targets[role];
		return new ColorRemap(map);
	}

	/// <summary>Gives a themed palette's controls a lit top-left edge and a shaded bottom-right edge, keeping every result clear of the remapped stock colours.</summary>
	internal static Palette Bevel(Palette palette)
	{
		var shade = 0.6f;
		var header = palette.PanelHeader;
		if (header.G > 0x80)
		{
			header = AvoidStock(header.Mix(Rgba.Rgb(0), 0.06f));
			shade = 0.35f;
		}
		var result = palette with { PanelHeader = header, BorderLight = AvoidStock(header.Mix(Rgba.Rgb(0xffffff), 0.2f)), Border = AvoidStock(header.Mix(Rgba.Rgb(0), shade)) };
		return result.Accent == result.AccentDark ? result with { Accent = AvoidStock(result.AccentDark.Mix(Rgba.Rgb(0xffffff), 0.35f)) } : result;
	}

	private static Rgba Solid(uint value) => Rgba.Rgb(Roles.ContainsKey(value) ? value ^ 1 : value);

	private static Rgba AvoidStock(Rgba color) => Roles.ContainsKey(color.Value) ? color with { B = (byte)(color.B ^ 1) } : color;
}
