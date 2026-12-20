using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string ExampleThemeFile = "themes/example-theme.css";

	private static readonly Dictionary<string, (uint Background, uint Foreground)> CodeSchemeSurfaces = new()
	{
		["Fusion Dark"] = (0x1e1e1e, 0xe8e8e8),
		["Dark Style"] = (0x1e1e1e, 0xcccccc),
		["Dark Orange"] = (0x2a1f1a, 0xffaa55),
		["Aqua"] = (0x0a1a1f, 0x55ffff),
		["Elegant Dark"] = (0x1a1a1a, 0xe8e8e8),
		["Material Dark"] = (0x121212, 0xffffff),
		["Ayu Mirage"] = (0x1f2430, 0xcbccc6),
		["Dracula"] = (0x282a36, 0xf8f8f2),
	};

	private readonly List<WeakReference<CodeEditorState>> _codeStates = [];
	private ColorDialogState? _colorDlg;
	private int _colorSeed;
	private CodeEditorState? _cssEditor;
	private string _cssHighlighted = "";

	/// <summary>The names of the colour schemes the theme menu lists.</summary>
	public static readonly IReadOnlyList<string> CodeSchemeNames =
	[
		"Default", "Fusion Light", "Fusion Dark", "Dark Style", "Dark Orange", "Aqua",
		"Elegant Dark", "Material Dark", "Light Style", "Ayu Mirage", "Dracula",
	];

	/// <summary>The editor colours of a colour scheme.</summary>
	public static CodeColors CodeColorsFor(string name)
	{
		uint background;
		uint foreground;
		uint selection;
		uint line;
		uint lineNumber;
		uint comment;
		uint quoted;
		uint number;
		uint keyword;
		uint builtin;
		uint extras;
		uint function;
		uint property;
		uint op;
		uint delimiter;
		if (name is "Fusion Light" or "Light Style")
		{
			(background, foreground, selection, line, lineNumber) = (0xffffff, 0x1a1a1a, 0xcfe3ff, 0xf5f5f5, 0x888888);
			(comment, quoted, number, keyword, builtin) = (0x68707a, 0x8a5a00, 0x7a38a8, 0xb00045, 0x6b2f92);
			(extras, function, property, op, delimiter) = (0xa04d00, 0x23753d, 0x1d6a85, 0x9a1743, 0x303030);
		}
		else if (CodeSchemeSurfaces.TryGetValue(name, out var surface))
		{
			(background, foreground, selection, line, lineNumber) = (surface.Background, surface.Foreground, 0x264f78, surface.Background, 0x858585);
			(comment, quoted, number, keyword, builtin) = (0x75715e, 0xe6db74, 0xbe84ff, 0xf92672, 0xbe84ff);
			(extras, function, property, op, delimiter) = (0xf92672, 0xa6e22b, 0x74b0df, surface.Foreground, 0xdcdcdc);
		}
		else
		{
			(background, foreground, selection, line, lineNumber) = (0x33322b, 0xf8f8f2, 0x444444, 0x333333, 0xbebeba);
			(comment, quoted, number, keyword, builtin) = (0x75715e, 0xe6db74, 0xbe84ff, 0xf92672, 0xbe84ff);
			(extras, function, property, op, delimiter) = (0xf57900, 0xa6e22b, 0x3f8c61, 0xf92672, 0xffffff);
		}
		return new CodeColors
		{
			Background = Rgba.Rgb(background),
			Foreground = Rgba.Rgb(foreground),
			Selection = Rgba.Rgb(selection),
			Line = Rgba.Rgb(line, 0x90),
			LineNumber = Rgba.Rgb(lineNumber),
			Scopes = new Dictionary<string, Rgba>
			{
				["comment"] = Rgba.Rgb(comment),
				["string"] = Rgba.Rgb(quoted),
				["number"] = Rgba.Rgb(number),
				["number.float"] = Rgba.Rgb(number),
				["keyword"] = Rgba.Rgb(keyword),
				["keyword.memory"] = Rgba.Rgb(keyword),
				["keyword.builtin"] = Rgba.Rgb(builtin),
				["keyword.extras"] = Rgba.Rgb(extras),
				["function.call"] = Rgba.Rgb(function),
				["variable.property"] = Rgba.Rgb(property),
				["operator"] = Rgba.Rgb(op),
				["delimiter"] = Rgba.Rgb(delimiter),
			},
		};
	}

	/// <summary>Makes a code editor in the style of the script editors and keeps it coloured with the colour scheme.</summary>
	private CodeEditorState NewCodeState(string text, double lineHeight, int tabWidth, double gutterGap, string font)
	{
		var state = new CodeEditorState { Font = font, Size = 12, LineHeight = lineHeight, GutterGap = gutterGap, LineNumbers = true, Colors = CodeColorsFor(CodeScheme) };
		state.Editor.TabWidth = tabWidth;
		state.Editor.SoftTab = true;
		state.SetText(text);
		_codeStates.RemoveAll(entry => !entry.TryGetTarget(out _));
		_codeStates.Add(new WeakReference<CodeEditorState>(state));
		return state;
	}

	/// <summary>Writes a file the user keeps through the system's save dialog.</summary>
	private void ExportFile(string name, byte[] data) => Fire(async () =>
	{
		if (await Host.SaveFileAsync(name, data).ConfigureAwait(true) is { } saved)
			_status = "Saved " + saved.Name;
	});

	/// <summary>Draws a dialog title with its icon, both centred on the bar.</summary>
	private void DialogHeading(UiContext c, RectI bar, string icon, string text, float size)
	{
		var mid = (bar.Min.Y + bar.Max.Y) / 2;
		c.DrawIcon(Icon(icon, c.Th.Text), RectI.From(bar.Min.X + 14, mid - 8, bar.Min.X + 30, mid + 8));
		c.TextMid(RectI.From(bar.Min.X + 38, bar.Min.Y, bar.Max.X, bar.Max.Y), text, size, c.Th.Text, TextAlign.Start);
	}

	/// <summary>Opens a dialog with a title bar over the content; returns the area under the bar.</summary>
	private RectI DialogFrame(UiContext c, RectI r, string id, string title, string icon = "gear")
	{
		var bar = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Min.Y + c.Dp(34));
		c.MarkRect(id, r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.Border);
		c.Fill(bar, c.Th.DialogTitle);
		DialogHeading(c, bar, icon, title, 13);
		return RectI.From(r.Min.X + 2, bar.Max.Y, r.Max.X - 2, r.Max.Y - 2);
	}

	/// <summary>Draws a dialog button.</summary>
	private bool DialogButton(UiContext c, string id, RectI r, string label)
	{
		c.MarkRect(id, r);
		return c.Button(Bs(id), r, label, new ButtonOptions { Kind = ButtonKind.Dialog });
	}

	/// <summary>Draws a swatch of a colour.</summary>
	private void DrawColorWell(UiContext c, RectI r, Rgba color)
	{
		c.Fill(r, c.Th.InputBg);
		c.Stroke(r, 1, c.Th.BorderHover);
		var inner = RectI.From(r.Min.X + 1, r.Min.Y + 1, r.Max.X - 1, r.Max.Y - 1);
		c.Fill(inner, color);
		c.Stroke(inner, 1, c.Th.Border);
	}

	/// <summary>Opens the colour picker.</summary>
	private void OpenColorDialog(string title, Rgba color, Action<Rgba> apply)
	{
		_colorSeed++;
		var (h, s, v) = RgbToHsv(color);
		_colorDlg = new ColorDialogState { Title = title, Apply = apply, InputSeed = _colorSeed, H = h, S = s, V = v };
	}

	private static (double H, double S, double V) RgbToHsv(Rgba color)
	{
		double r = color.R / 255.0;
		double g = color.G / 255.0;
		double b = color.B / 255.0;
		var hi = Math.Max(r, Math.Max(g, b));
		var lo = Math.Min(r, Math.Min(g, b));
		var d = hi - lo;
		double h = 0;
		double s = 0;
		if (d > 0)
		{
			if (hi == r)
				h = ((g - b) / d + 6) % 6;
			else if (hi == g)
				h = (b - r) / d + 2;
			else
				h = (r - g) / d + 4;
		}
		if (hi > 0)
			s = d / hi;
		return (h / 6, s, hi);
	}

	private static Rgba HsvToRgb(double h, double s, double v)
	{
		byte Channel(double n)
		{
			var k = (n + h * 6) % 6;
			var factor = Math.Max(0, Math.Min(k, Math.Min(4 - k, 1)));
			return (byte)Math.Round(255 * (v - v * s * factor), MidpointRounding.AwayFromZero);
		}
		return new Rgba(Channel(5), Channel(3), Channel(1));
	}

	private void DrawColorDialog(UiContext c, RectI window)
	{
		var d = _colorDlg!;
		var r = Centered(window, 252, 300);
		c.MarkRect("color.dialog", r);
		c.Fill(r, c.Th.Panel);
		c.Stroke(r, 1, c.Th.Border);
		c.TextMid(RectI.From(r.Min.X + 12, r.Min.Y + 4, r.Max.X - 12, r.Min.Y + 30), d.Title, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var field = RectI.From(r.Min.X + 12, r.Min.Y + 34, r.Min.X + 240, r.Min.Y + 184);
		var strip = RectI.From(field.Min.X, field.Max.Y + 8, field.Max.X, field.Max.Y + 24);
		static double Fraction(int value, int size) => Math.Max(0, Math.Min(1, (double)value / (size - 1)));
		var info = Area("colorField").Update(c.Frame, field, PointerCursor.Crosshair);
		if (info.Started || info.Pressed)
		{
			d.S = Fraction(info.Position.X, field.Dx);
			d.V = 1 - Fraction(info.Position.Y, field.Dy);
			d.InputSeed = NextColorSeed();
		}
		var hue = Area("colorHue").Update(c.Frame, strip, PointerCursor.Pointer);
		if (hue.Started || hue.Pressed)
		{
			d.H = Fraction(hue.Position.X, strip.Dx);
			d.InputSeed = NextColorSeed();
		}
		if (d.Field is null || d.FieldHue != d.H)
		{
			d.Field = new PixelImage(field.Dx, field.Dy);
			d.FieldHue = d.H;
			for (var y = 0; y < field.Dy; y++)
				for (var x = 0; x < field.Dx; x++)
					d.Field.Set(x, y, HsvToRgb(d.H, Fraction(x, field.Dx), 1 - Fraction(y, field.Dy)));
		}
		if (d.HueStrip is null)
		{
			d.HueStrip = new PixelImage(strip.Dx, strip.Dy);
			for (var y = 0; y < strip.Dy; y++)
				for (var x = 0; x < strip.Dx; x++)
					d.HueStrip.Set(x, y, HsvToRgb(Fraction(x, strip.Dx), 1, 1));
		}
		c.DrawImage(d.Field, field, false);
		c.DrawImage(d.HueStrip, strip, false);
		var atX = field.Min.X + (int)(d.S * (field.Dx - 1));
		var atY = field.Min.Y + (int)((1 - d.V) * (field.Dy - 1));
		c.WithClip(field, () => c.Stroke(RectI.From(atX - 4, atY - 4, atX + 5, atY + 5), 2, IconWhite));
		var hx = strip.Min.X + (int)(d.H * (strip.Dx - 1));
		c.Stroke(RectI.From(hx - 3, strip.Min.Y - 2, hx + 4, strip.Max.Y + 2), 2, IconWhite);
		var color = HsvToRgb(d.H, d.S, d.V);
		DrawColorWell(c, RectI.From(r.Min.X + 12, strip.Max.Y + 10, r.Min.X + 72, strip.Max.Y + 36), color);
		var hex = HexColor(color);
		var id = string.Create(CultureInfo.InvariantCulture, $"colorHex:{d.InputSeed}");
		var (typed, _) = c.Input(Input(id), RectI.From(r.Min.X + 80, strip.Max.Y + 10, r.Max.X - 12, strip.Max.Y + 36), hex, "");
		if (typed != hex && ParseHexColor(typed, out var parsed) && typed.Trim().Length == 7)
			(d.H, d.S, d.V) = RgbToHsv(parsed);
		if (c.Button(Bs("colorOK"), RectI.From(r.Max.X - 168, r.Max.Y - 38, r.Max.X - 92, r.Max.Y - 10), "OK", new ButtonOptions { Kind = ButtonKind.Toolbar }))
		{
			d.Apply(HsvToRgb(d.H, d.S, d.V));
			_colorDlg = null;
		}
		if (c.Button(Bs("colorCancel"), RectI.From(r.Max.X - 88, r.Max.Y - 38, r.Max.X - 12, r.Max.Y - 10), "Cancel", new ButtonOptions { Kind = ButtonKind.Toolbar }))
			_colorDlg = null;
	}

	private int NextColorSeed() => ++_colorSeed;

	private void SetCustomCss(string css)
	{
		if (string.IsNullOrWhiteSpace(css))
			css = "";
		CustomCss = css;
		SetCodeScheme(CodeScheme);
		SaveSettings();
	}

	/// <summary>Opens the custom style sheet dialog.</summary>
	private void OpenCssDialog()
	{
		_cssEditor = NewCodeState(CustomCss, 16.0 / 12.0, 4, 16, "chevyray");
		_cssEditor.Tokens = ScriptHighlighter.HighlightCss(CustomCss);
		_cssHighlighted = CustomCss;
		Menu = "";
		DropdownId = "";
	}

	private void ImportCss()
	{
		var editor = _cssEditor;
		Fire(async () =>
		{
			var picked = await Host.PickFileAsync(".css").ConfigureAwait(true);
			if (picked is null || editor is null)
				return;
			var text = Encoding.UTF8.GetString(picked.Content);
			editor.SetText(text);
			SetCustomCss(text);
		});
	}

	private void DrawCssDialog(UiContext c, RectI window)
	{
		var ed = _cssEditor!;
		var r = Centered(window, Math.Min(c.Dp(660), window.Dx - 20), Math.Max(c.Dp(280), window.Dy * 80 / 100));
		c.MarkRect("cssDialog", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.Border);
		var title = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Min.Y + c.Dp(36));
		c.Fill(title, c.Th.DialogTitle);
		DialogHeading(c, title, "code", "Custom CSS", 13);
		c.TextMid(RectI.From(title.Min.X, title.Min.Y, title.Max.X - c.Dp(12), title.Max.Y), "applied over the color scheme", 11, c.Th.TextDim, TextAlign.End);
		var footer = r.Max.Y - c.Dp(46);
		var area = RectI.From(r.Min.X + 2, title.Max.Y, r.Max.X - 2, footer);
		c.Fill(area, c.Th.InputBg);
		c.MarkRect("cssEditor", area);
		c.WithClip(area, () => c.CodeEditor(ed, area));
		var text = ed.Text;
		if (text != _cssHighlighted)
		{
			_cssHighlighted = text;
			ed.Tokens = ScriptHighlighter.HighlightCss(text);
		}
		var x = r.Min.X + c.Dp(12);
		bool Button(string id, string label, Rgba bg, Rgba fg, bool right)
		{
			var width = c.Dp(72);
			var br = RectI.From(x, footer + c.Dp(10), x + width, footer + c.Dp(36));
			if (right)
			{
				br = RectI.From(r.Max.X - c.Dp(12) - width, br.Min.Y, r.Max.X - c.Dp(12), br.Max.Y);
				if (id == "cssClear")
					br = br.Sub(new PointI(width + c.Dp(8), 0));
			}
			else
			{
				x += width + c.Dp(8);
			}
			c.MarkRect(id, br);
			var info = Area(id).Update(c.Frame, br, PointerCursor.Pointer);
			if (info.Hover)
				bg = new Rgba((byte)Math.Min(255, bg.R + 16), (byte)Math.Min(255, bg.G + 16), (byte)Math.Min(255, bg.B + 16));
			c.Bevel(br, bg, bg, info.Pressed && info.Hover);
			c.TextMid(br, label, 12, fg, TextAlign.Center);
			return info.Clicked;
		}
		var white = new Rgba(0xff, 0xff, 0xff);
		var dark = new Rgba(0x1a, 0x1a, 0x1a);
		var plain = new Rgba(0xe0, 0xe0, 0xe0);
		if (Button("cssApply", "Apply", new Rgba(0x1a, 0x6b, 0x1a), white, false))
			SetCustomCss(ed.Text);
		if (Button("cssImport", "Import", dark, plain, false))
			ImportCss();
		if (Button("cssExport", "Export", dark, plain, false))
			ExportFile("custom-theme.css", Encoding.UTF8.GetBytes(ed.Text));
		if (Button("cssExample", "Example", dark, new Rgba(0x4a, 0x9e, 0xff), false))
		{
			if (Assets.Read(ExampleThemeFile) is { } example)
				ed.SetText(Encoding.UTF8.GetString(example));
			else
				_status = "Example theme unavailable: file not found";
		}
		if (Button("cssClear", "Clear", new Rgba(0x6b, 0x1a, 0x1a), white, true))
		{
			ed.SetText("");
			SetCustomCss("");
		}
		if (Button("cssClose", "Close", dark, plain, true))
			_cssEditor = null;
	}

	private sealed class ColorDialogState
	{
		public string Title = "";
		public double H;
		public double S;
		public double V;
		public Action<Rgba> Apply = _ => { };
		public PixelImage? Field;
		public double FieldHue;
		public PixelImage? HueStrip;
		public int InputSeed;
	}
}
