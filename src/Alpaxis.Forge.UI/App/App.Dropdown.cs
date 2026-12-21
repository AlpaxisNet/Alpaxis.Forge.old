using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<RectI> _dropdownTrig = [];
	private string _dropdownSeen = "";
	private int _dropdownFrame;
	private List<string> _dropdownItems = [];
	private int _dropdownSel;
	private Action<int>? _dropdownPick;
	private RectI _dropdownPos;

	/// <summary>The dropdown that is open: its id, or empty.</summary>
	public string DropdownId { get; set; } = "";

	/// <summary>Keeps a value within a range.</summary>
	public static int Clamp(int value, int low, int high) => value < low ? low : value > high ? high : value;

	/// <summary>Draws a select-style field backed by a popup list; the list is drawn last, so the panel that owns the field never clips it.</summary>
	public void DropdownButton(UiContext c, string id, RectI r, string value, IReadOnlyList<string> items, int selected, Action<int> pick)
	{
		_dropdownTrig.Add(r);
		c.MarkRect("dd:" + id, r);
		c.Fill(r, c.Th.InputBg);
		c.Stroke(r, 1, c.Th.BorderHover);
		c.TextMid(RectI.From(r.Min.X + 8, r.Min.Y, r.Max.X - 24, r.Max.Y), value, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		c.DrawIcon(Icon("chevron-down", new Rgba(0xff, 0xff, 0xff)), RectI.From(r.Max.X - 20, r.Min.Y + (r.Dy - 16) / 2, r.Max.X - 4, r.Min.Y + (r.Dy - 16) / 2 + 16));
		var info = Area(id).Update(c.Frame, r, PointerCursor.Pointer);
		if (!info.Clicked)
			return;
		if (DropdownId == id)
		{
			DropdownId = "";
			return;
		}
		Menu = "";
		DropdownId = id;
		_dropdownItems = [.. items];
		_dropdownSel = selected;
		_dropdownPick = pick;
		var height = 4 + items.Count * 24;
		var y = r.Max.Y;
		if (y + height > _winH - 8)
			y = r.Min.Y - height;
		_dropdownPos = RectI.From(r.Min.X, y, r.Max.X, y + height);
	}

	private static List<(int From, int To)> SubtractSpans(List<(int From, int To)> spans, int x1, int x2)
	{
		var result = new List<(int From, int To)>();
		foreach (var span in spans)
		{
			if (x2 <= span.From || x1 >= span.To)
			{
				result.Add(span);
				continue;
			}
			if (x1 > span.From)
				result.Add((span.From, x1));
			if (x2 < span.To)
				result.Add((x2, span.To));
		}
		return result;
	}

	/// <summary>Reports a click outside a target; extra rectangles are excluded so that other triggers receive their own clicks while a popup is open.</summary>
	private bool OutsideClick(UiContext c, RectI window, RectI target, string id, IReadOnlyList<RectI> extra)
	{
		var excluded = new List<RectI> { target };
		foreach (var rect in extra)
			if (rect.Overlaps(window))
				excluded.Add(rect);
		const int Band = 16;
		for (var y = window.Min.Y; y < window.Max.Y; y += Band)
		{
			var y2 = Math.Min(y + Band, window.Max.Y);
			var spans = new List<(int From, int To)> { (window.Min.X, window.Max.X) };
			foreach (var rect in excluded)
			{
				if (rect.Max.Y <= y || rect.Min.Y >= y2)
					continue;
				spans = SubtractSpans(spans, rect.Min.X, rect.Max.X);
			}
			foreach (var span in spans)
			{
				if (span.To <= span.From)
					continue;
				var band = RectI.From(span.From, y, span.To, y2);
				var info = Area(string.Create(CultureInfo.InvariantCulture, $"{id}:{y}:{span.From}")).Update(c.Frame, band);
				if (info.Clicked)
					return true;
			}
		}
		return false;
	}

	private void DrawDropdownOverlay(UiContext c, RectI window)
	{
		if (DropdownId == "")
			return;
		if (DropdownId != _dropdownSeen)
		{
			_dropdownSeen = DropdownId;
			_dropdownFrame = _frameNo;
		}
		if (_dropdownFrame != _frameNo && OutsideClick(c, window, _dropdownPos, "dropdownCatcher", _dropdownTrig))
		{
			DropdownId = "";
			return;
		}
		var r = _dropdownPos;
		c.MarkRect("dropdown.list", r);
		c.Shadow(r);
		c.Fill(r, c.Th.MenuBg);
		c.Stroke(r, 1, c.Th.BorderHover);
		var info = Area("dropdownList").Update(c.Frame, r);
		var mouse = info.Position + r.Min;
		var y = r.Min.Y + 2;
		for (var index = 0; index < _dropdownItems.Count; index++)
		{
			var row = RectI.From(r.Min.X + 1, y, r.Max.X - 1, y + 24);
			var hover = info.Hover && mouse.In(row);
			if (index == _dropdownSel || hover)
				c.Fill(row, c.Th.MenuHover);
			c.TextMid(RectI.From(row.Min.X + 8, row.Min.Y, row.Max.X - 8, row.Max.Y), _dropdownItems[index], c.Metrics.BodySize, c.Th.MenuText, TextAlign.Start);
			if (hover && info.Clicked)
			{
				_dropdownPick?.Invoke(index);
				DropdownId = "";
				return;
			}
			y += 24;
		}
	}
}
