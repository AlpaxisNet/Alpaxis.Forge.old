using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>One tab of the header.</summary>
/// <param name="Title">The title.</param>
/// <param name="Icon">The icon, or null.</param>
/// <param name="Closable">Whether the tab has a close button.</param>
public sealed record TabItem(string Title, PixelImage? Icon, bool Closable);

/// <summary>The state the tab strip keeps between frames.</summary>
public sealed class TabBarState
{
	/// <summary>The states of the tabs.</summary>
	public List<ButtonState> Tabs { get; } = [];

	/// <summary>The states of the close buttons.</summary>
	public List<ButtonState> Close { get; } = [];

	/// <summary>The tab being dragged, or -1.</summary>
	public int DragFrom { get; set; } = -1;

	/// <summary>The horizontal pointer position while dragging.</summary>
	public int DragX { get; set; }

	/// <summary>The vertical pointer position while dragging.</summary>
	public int DragY { get; set; }

	/// <summary>Whether the drag has gone far enough to count.</summary>
	public bool DragActive { get; set; }

	/// <summary>Where in the tab the drag started.</summary>
	public int DragOffX { get; set; }

	/// <summary>The tab the drag started on.</summary>
	public int DragArea { get; set; }

	/// <summary>Where the press happened.</summary>
	public PointI PressAt { get; set; }
}

public sealed partial class UiContext
{
	/// <summary>Draws the document tab strip. Returns the index of the tab clicked, -2 minus the index for a close click, -1000 minus 100 times the old position minus the new one for a move, or -1 for nothing.</summary>
	public int TabBar(TabBarState state, RectI rect, IReadOnlyList<TabItem> tabs, int active)
	{
		Fill(rect, Th.Panel);
		Fill(RectI.From(rect.Min.X, rect.Max.Y - 1, rect.Max.X, rect.Max.Y), Th.BorderHover);
		var rects = new RectI[tabs.Count];
		var x = rect.Min.X + 4;
		for (var index = 0; index < tabs.Count; index++)
		{
			var tab = tabs[index];
			var width = Measure(tab.Title, Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).X + 34;
			if (tab.Icon is not null)
				width += 24;
			if (tab.Closable)
				width += 21;
			if (width < 90)
				width = 90;
			rects[index] = RectI.From(x, rect.Min.Y + 4, x + width, rect.Max.Y);
			x += width + 2;
		}
		for (var index = 0; index < rects.Length; index++)
			MarkRect("tab:" + index.ToString(CultureInfo.InvariantCulture), rects[index]);
		var action = -1;
		var released = false;
		var moved = false;
		for (var index = 0; index < tabs.Count; index++)
		{
			var tab = tabs[index];
			while (index >= state.Tabs.Count)
				state.Tabs.Add(new ButtonState());
			var tabRect = rects[index];
			var info = state.Tabs[index].Area.Update(Frame, tabRect, PointerCursor.Pointer);
			var at = tabRect.Min + info.Position;
			if (state.DragFrom < 0 && (info.Started || info.Pressed))
			{
				state.DragFrom = index;
				state.DragArea = index;
				state.DragActive = false;
				state.DragOffX = info.Position.X;
				state.DragX = at.X;
				state.DragY = at.Y;
				state.PressAt = at;
			}
			if (state.DragFrom >= 0 && state.DragArea == index)
			{
				if (info.Dragging)
				{
					moved = at.X != state.DragX || at.Y != state.DragY;
					state.DragX = at.X;
					state.DragY = at.Y;
					var delta = at - state.PressAt;
					state.DragActive = state.DragActive || delta.X > 5 || delta.X < -5 || delta.Y > 5 || delta.Y < -5;
				}
				released = info.Released || !info.Pressed;
			}
			var dragged = state.DragActive && state.DragFrom == index;
			var color = Tab(tabRect, index == active || dragged, info.Hover);
			if (index != active && !dragged)
				tabRect = RectI.From(tabRect.Min.X, tabRect.Min.Y + 3, tabRect.Max.X, tabRect.Max.Y);
			var textX = tabRect.Min.X + 17;
			if (tab.Icon is not null)
			{
				DrawIcon(tab.Icon, RectI.From(textX, tabRect.Min.Y + 3, textX + 18, tabRect.Min.Y + 21));
				textX += 24;
			}
			var height = Measure(tab.Title, Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).Y;
			Text(RectI.From(textX, tabRect.Min.Y + (tabRect.Dy - height) / 2, tabRect.Max.X - 20, tabRect.Max.Y), tab.Title, Metrics.BodySize, color, TextAlign.Start);
			if (tab.Closable)
			{
				while (index >= state.Close.Count)
					state.Close.Add(new ButtonState());
				var closeRect = RectI.From(tabRect.Max.X - 30, tabRect.Min.Y + 5, tabRect.Max.X - 17, tabRect.Min.Y + 23);
				var closeInfo = state.Close[index].Area.Update(Frame, closeRect, PointerCursor.Pointer);
				if (closeInfo.Hover)
					Fill(closeRect, Rgba.Rgb(0xff3c3c).WithAlpha(0x2e));
				TextMid(closeRect, "x", 20, new Rgba(0x66, 0x66, 0x66), TextAlign.Center);
				if (closeInfo.Clicked && !state.DragActive)
					action = -2 - index;
			}
			if (info.Clicked && !state.DragActive && action == -1)
				action = index;
		}
		if (moved && state.DragActive && state.DragFrom >= 0 && state.DragFrom < tabs.Count && action == -1)
		{
			var from = state.DragFrom;
			var at = new PointI(state.DragX, state.DragY);
			for (var index = 0; index < rects.Length; index++)
			{
				var tabRect = rects[index];
				if (index == from || !at.In(tabRect))
					continue;
				var before = at.X < tabRect.Min.X + tabRect.Dx / 2;
				var to = index;
				if (before && index > from)
					to = index - 1;
				else if (!before && index < from)
					to = index + 1;
				if (to != from)
				{
					action = -1000 - from * 100 - to;
					state.DragFrom = to;
				}
				break;
			}
		}
		if (released || state.DragArea >= tabs.Count)
		{
			state.DragFrom = -1;
			state.DragActive = false;
		}
		return action;
	}

	/// <summary>Paints an active tab, or a shorter inactive one, and returns the colour of its label.</summary>
	public Rgba Tab(RectI rect, bool active, bool hover)
	{
		if (active)
		{
			TabShape(rect, Th.TabActiveBg, Th.BorderHover);
			return Th.TabActiveText;
		}
		var body = RectI.From(rect.Min.X, rect.Min.Y + 3, rect.Max.X, rect.Max.Y - 1);
		TabShape(body, Th.Panel.Mix(new Rgba(0, 0, 0, 255), 0.28f), Th.BorderLight);
		if (hover)
			TabShape(body.Inset(1), Th.TabHoverBg, Th.TabHoverBg);
		return Th.TabText;
	}

	private void TabShape(RectI rect, Rgba fill, Rgba edge)
	{
		Fill(rect, edge);
		Fill(RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 1, rect.Max.Y), fill);
	}
}
