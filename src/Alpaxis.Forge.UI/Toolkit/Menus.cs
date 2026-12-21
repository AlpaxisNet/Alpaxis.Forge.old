using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The family a popup menu belongs to.</summary>
public enum MenuKind
{
	/// <summary>The tall colour scheme list.</summary>
	Scheme,

	/// <summary>The compact dropdown with checkbox rows.</summary>
	Tool,
}

/// <summary>One entry of a popup menu.</summary>
public sealed class MenuItem
{
	/// <summary>The text.</summary>
	public string Label { get; set; } = "";

	/// <summary>The shortcut shown at the right.</summary>
	public string Shortcut { get; set; } = "";

	/// <summary>Whether the entry can be chosen.</summary>
	public bool Enabled { get; set; }

	/// <summary>Whether the entry is ticked.</summary>
	public bool Checked { get; set; }

	/// <summary>Whether the entry is a dividing line.</summary>
	public bool Separator { get; set; }

	/// <summary>Whether the entry is drawn as a warning.</summary>
	public bool Danger { get; set; }

	/// <summary>Whether the entry is highlighted.</summary>
	public bool Highlight { get; set; }

	/// <summary>Whether the entry is drawn in the accent colour.</summary>
	public bool Accent { get; set; }

	/// <summary>Whether the entry has a checkbox.</summary>
	public bool Checkbox { get; set; }

	/// <summary>The height in pixels; 0 means the stock one.</summary>
	public int Height { get; set; }
}

public sealed partial class UiContext
{
	/// <summary>Draws a popup menu in a rectangle and returns the index of the entry clicked, or -1.</summary>
	public int DrawMenu(ButtonState state, RectI rect, IReadOnlyList<MenuItem> items, MenuKind kind)
	{
		MarkRect(state.Name + ".menu", rect);
		var info = state.Area.Update(Frame, rect);
		var pointer = info.Position + rect.Min;
		var clicked = -1;
		var body = RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 1, rect.Max.Y - 1);
		if (kind == MenuKind.Scheme)
		{
			Shadow(RectI.From(rect.Min.X - 1, rect.Min.Y + 2, rect.Max.X + 1, rect.Max.Y + 5));
			Fill(rect, Th.MenuBg);
			Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Max.X, rect.Min.Y + 1), Th.BorderLight);
			Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Min.X + 1, rect.Max.Y), Th.BorderLight);
			Fill(RectI.From(rect.Min.X, rect.Max.Y - 1, rect.Max.X, rect.Max.Y), Th.Border);
			Fill(RectI.From(rect.Max.X - 1, rect.Min.Y, rect.Max.X, rect.Max.Y), Th.Border);
			var y = rect.Min.Y + 1;
			for (var index = 0; index < items.Count; index++)
			{
				var item = items[index];
				if (item.Separator)
				{
					Fill(RectI.From(rect.Min.X + 1, y + 4, rect.Max.X - 1, y + 5), Th.BorderLight);
					y += 9;
					continue;
				}
				var height = item.Accent ? 34 : 35;
				if (item.Height > 0)
					height = item.Height;
				var row = RectI.From(rect.Min.X + 1, y, rect.Max.X - 1, y + height);
				var hover = pointer.In(row);
				var color = Th.MenuText;
				if (item.Accent)
					color = Th.Accent;
				if (item.Danger)
					color = Th.Error;
				if (!item.Enabled)
					color = Th.TextFaint;
				if (item.Checked || (hover && item.Enabled))
					Fill(row, Th.MenuHover);
				if (!item.Accent)
					Fill(RectI.From(row.Min.X, row.Max.Y - 1, row.Max.X, row.Max.Y), Th.Border);
				var textHeight = Measure(item.Label, Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).Y;
				var top = row.Min.Y + (row.Dy - textHeight) / 2;
				Text(RectI.From(row.Min.X + 8, top, row.Max.X - 8, top + textHeight + 2), item.Label, Metrics.BodySize, color, TextAlign.Start);
				if (hover && item.Enabled && info.Clicked)
					clicked = index;
				y += height;
			}
			return clicked;
		}
		FillRounded(rect, 4, Th.BorderHover);
		FillRounded(body, 3, Th.MenuBg);
		var rowTop = rect.Min.Y + 5;
		for (var index = 0; index < items.Count; index++)
		{
			var item = items[index];
			if (item.Separator)
			{
				Fill(RectI.From(rect.Min.X + 7, rowTop + 3, rect.Max.X - 7, rowTop + 5), Th.BorderLight);
				rowTop += 8;
				continue;
			}
			var height = item.Height > 0 ? item.Height : 26;
			var row = RectI.From(rect.Min.X + 1, rowTop, rect.Max.X - 1, rowTop + height);
			var hover = pointer.In(row);
			if (hover && item.Enabled)
				Fill(row, Th.MenuHover);
			var color = Th.MenuText;
			if (item.Danger)
				color = Th.Error;
			if (!item.Enabled)
				color = Th.TextFaint;
			var textX = row.Min.X + 10;
			if (item.Checkbox)
			{
				var boxTop = row.Min.Y + (height - 13) / 2;
				var box = RectI.From(row.Min.X + 10, boxTop, row.Min.X + 23, boxTop + 13);
				if (item.Checked)
				{
					FillRounded(box, 2, Rgba.Rgb(0x0075ff));
					CheckMark(box, new Rgba(0xff, 0xff, 0xff));
				}
				else
				{
					FillRounded(box, 2, Th.InputBg);
					StrokeRounded(box, 2, 1, Th.BorderHover, Th.InputBg);
				}
				textX = box.Max.X + 6;
			}
			var textHeight = Measure(item.Label, Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).Y;
			var textTop = row.Min.Y + (row.Dy - textHeight) / 2;
			Text(RectI.From(textX, textTop, row.Max.X - 8, textTop + textHeight + 2), item.Label, Metrics.BodySize, color, TextAlign.Start);
			if (item.Shortcut != "")
				Text(RectI.From(row.Min.X, textTop, row.Max.X - 10, textTop + textHeight + 2), item.Shortcut, Metrics.SmallSize, Th.TextFaint, TextAlign.End);
			if (hover && item.Enabled && info.Clicked)
				clicked = index;
			rowTop += height;
		}
		return clicked;
	}
}
