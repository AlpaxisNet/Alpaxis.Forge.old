using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

public sealed partial class UiContext
{
	private const int Unbounded = 1 << 20;

	/// <summary>Draws single-line text vertically centred in a rectangle.</summary>
	public PointI TextMid(RectI rect, string text, double size, Rgba color, TextAlign align)
	{
		if (text == "")
			return default;
		var height = Measure(text, size, Metrics.FontName, Unbounded, TextAlign.Start).Y;
		var y = rect.Min.Y + (rect.Dy - height) / 2;
		return Text(RectI.From(rect.Min.X, y, rect.Max.X, y + height + 2), text, size, color, align);
	}

	/// <summary>Draws text in a rectangle, honouring the alignment, and returns the size it takes.</summary>
	public PointI Text(RectI rect, string text, double size, Rgba color, TextAlign align)
	{
		if (text == "")
			return default;
		var shift = 0;
		if (align != TextAlign.Start)
		{
			var width = Measure(text, size, Metrics.FontName, Unbounded, TextAlign.Start).X;
			shift = align == TextAlign.Center ? (rect.Dx - width) / 2 : rect.Dx - width;
		}
		var result = default(PointI);
		Frame.WithOffset(rect.Min.X + shift, rect.Min.Y, () =>
		{
			void Draw()
			{
				result = DrawRaw(text, size, Metrics.FontName, color, rect.Dx, TextAlign.Start);
				if ((Metrics.FontStyle & 1) != 0)
					Frame.WithOffset(1, 0, () => DrawRaw(text, size, Metrics.FontName, color, rect.Dx, TextAlign.Start));
			}
			if ((Metrics.FontStyle & 2) != 0)
				Frame.WithShear(-0.22, Draw);
			else
				Draw();
		});
		return result;
	}

	/// <summary>Draws text in a specific typeface.</summary>
	public PointI TextFont(RectI rect, string text, double size, string typeface, Rgba color, TextAlign align)
	{
		if (text == "")
			return default;
		var result = default(PointI);
		Frame.WithOffset(rect.Min.X, rect.Min.Y, () =>
		{
			void Draw()
			{
				result = DrawRaw(text, size, typeface, color, rect.Dx, align);
				if ((Metrics.FontStyle & 1) != 0)
					Frame.WithOffset(1, 0, () => DrawRaw(text, size, typeface, color, rect.Dx, align));
			}
			if ((Metrics.FontStyle & 2) != 0)
				Frame.WithShear(-0.22, Draw);
			else
				Draw();
		});
		return result;
	}

	/// <summary>Draws text with a one pixel shadow, as the sprite labels have.</summary>
	public PointI TextShadow(RectI rect, string text, double size, Rgba color, TextAlign align)
	{
		Text(RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X + 1, rect.Max.Y + 1), text, size, new Rgba(0, 0, 0, 220), align);
		return Text(rect, text, size, color, align);
	}

	/// <summary>Draws a label in the body size.</summary>
	public PointI Label(RectI rect, string text, Rgba color) => Text(rect, text, Metrics.BodySize, color, TextAlign.Start);

	/// <summary>Draws a dimmed label.</summary>
	public PointI LabelDim(RectI rect, string text) => Label(rect, text, Th.TextDim);

	/// <summary>Draws the header of a settings section with a rule below.</summary>
	public void SectionHeader(RectI rect, string text)
	{
		Text(rect, text, Metrics.BodySize, Th.Text, TextAlign.Start);
		Fill(RectI.From(rect.Min.X, rect.Max.Y - 1, rect.Max.X, rect.Max.Y), Th.Border);
	}

	/// <summary>Measures text without drawing it.</summary>
	public PointI Measure(string text, double size, string typeface, int maxWidth, TextAlign align)
	{
		var pixels = Sp(size);
		var key = new MeasureKey(text, pixels, typeface, maxWidth, align);
		if (_measured.TryGetValue(key, out var cached))
			return cached;
		var measured = MeasureRaw(text, size, typeface, maxWidth, align);
		if (_measured.Count >= 8192)
			_measured.Clear();
		_measured[key] = measured;
		return measured;
	}

	/// <summary>Breaks text into lines no wider than a width, measuring the whole of each candidate line.</summary>
	public List<string> Wrap(string text, double size, string typeface, int width)
	{
		if (width <= 0)
			return [text];
		var lines = new List<string>();
		foreach (var paragraph in text.Split('\n'))
		{
			var words = paragraph.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
			if (words.Length == 0)
			{
				lines.Add("");
				continue;
			}
			var current = words[0];
			foreach (var word in words[1..])
			{
				var next = current + " " + word;
				if (Measure(next, size, typeface, Unbounded, TextAlign.Start).X <= width)
				{
					current = next;
				}
				else
				{
					lines.Add(current);
					current = word;
				}
			}
			lines.Add(current);
		}
		return lines;
	}

	/// <summary>Breaks text into lines no wider than a width, adding up the rounded advances of the characters; the bundled pixel faces have no kerning, so this matches the shaped line breaks.</summary>
	public List<string> WrapFast(string text, double size, string typeface, int width)
	{
		if (width <= 0)
			return [text];
		var pixels = Math.Max(1, Sp(size));
		var font = new FontSpec(typeface, pixels);
		int Advance(int codePoint) => codePoint is 0x2013 or 0x2014 ? 7 : (int)Math.Floor(Painter.Advance(codePoint, font) + 0.5);
		int WordWidth(string word)
		{
			var total = 0;
			foreach (var rune in word.EnumerateRunes())
				total += Advance(rune.Value);
			return total;
		}
		var space = Advance(' ');
		var lines = new List<string>();
		foreach (var paragraph in text.Split('\n'))
		{
			var words = paragraph.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
			if (words.Length == 0)
			{
				lines.Add("");
				continue;
			}
			var current = words[0];
			var currentWidth = WordWidth(current);
			foreach (var word in words[1..])
			{
				var wordWidth = WordWidth(word);
				if (currentWidth + space + wordWidth <= width)
				{
					current += " " + word;
					currentWidth += space + wordWidth;
				}
				else
				{
					lines.Add(current);
					current = word;
					currentWidth = wordWidth;
				}
			}
			lines.Add(current);
		}
		return lines;
	}

	private PointI DrawRaw(string text, double size, string typeface, Rgba color, int maxWidth, TextAlign align)
	{
		if (text == "" || size <= 0)
			return default;
		var pixels = Math.Max(1, Sp(size));
		if (maxWidth <= 0 || maxWidth > Unbounded)
			maxWidth = Unbounded;
		var size2 = Painter.DrawText(text, new FontSpec(typeface, pixels), Map(color), maxWidth, align);
		return size2;
	}

	private PointI MeasureRaw(string text, double size, string typeface, int maxWidth, TextAlign align)
	{
		if (text == "" || size <= 0)
			return default;
		var pixels = Math.Max(1, Sp(size));
		if (maxWidth <= 0 || maxWidth > Unbounded)
			maxWidth = Unbounded;
		return Painter.MeasureText(text, new FontSpec(typeface, pixels), maxWidth, align);
	}

	/// <summary>Queues the floating hint for this frame at a position.</summary>
	public void Tooltip(string text, PointI at)
	{
		_tooltipText = text;
		_tooltipAt = at;
	}

	/// <summary>Draws the queued hint inside a window rectangle.</summary>
	public void DrawTooltip(RectI window)
	{
		var text = _tooltipText;
		var at = _tooltipAt;
		_tooltipText = "";
		if (text == "")
			return;
		var size = Measure(text, 11, Metrics.FontName, Dp(284), TextAlign.Start) + new PointI(Dp(18), Dp(8));
		var p = new PointI(at.X - size.X / 2, at.Y - size.Y - Dp(12));
		if (p.Y < window.Min.Y + 4)
		{
			p = at + new PointI(Dp(18), Dp(6));
			if (p.X + size.X > window.Max.X - 4)
				p = new PointI(at.X - size.X - Dp(18), p.Y);
		}
		p = new PointI(Math.Max(window.Min.X + 4, Math.Min(p.X, window.Max.X - size.X - 4)), Math.Max(window.Min.Y + 4, Math.Min(p.Y, window.Max.Y - size.Y - 4)));
		var rect = RectI.From(p.X, p.Y, p.X + size.X, p.Y + size.Y);
		MarkRect("tooltip", rect);
		Painter.FillRounded(rect, Dp(3), Map(new Rgba(0x44, 0x44, 0x44)));
		Painter.FillRounded(rect.Inset(1), Dp(2), Map(new Rgba(0x1a, 0x1a, 0x1a)));
		Text(RectI.From(rect.Min.X + Dp(9), rect.Min.Y + Dp(4), rect.Max.X - Dp(8), rect.Max.Y), text, 11, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Start);
	}
}
