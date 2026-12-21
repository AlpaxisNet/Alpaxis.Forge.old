using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>A vertical scroll offset with clamping.</summary>
public sealed class ScrollState
{
	/// <summary>The offset in pixels.</summary>
	public int Offset { get; set; }

	/// <summary>Keeps the offset between 0 and a maximum.</summary>
	public void Clamp(int max)
	{
		max = Math.Max(0, max);
		if (Offset > max)
			Offset = max;
		if (Offset < 0)
			Offset = 0;
	}

	/// <summary>Adds a wheel delta in pixels; a positive delta scrolls up.</summary>
	public void Apply(int delta, int max)
	{
		Offset -= delta;
		Clamp(max);
	}
}

/// <summary>A scroll-only overlay: it takes the wheel but leaves presses to what lies under it.</summary>
public sealed class WheelArea
{
	private readonly PointerArea _area = new();

	/// <summary>Returns the wheel movement since the previous frame.</summary>
	public PointI Update(Frame frame, RectI rect) => _area.UpdateWheel(frame, rect);
}

public sealed partial class UiContext
{
	/// <summary>Draws a vertical scrollbar and returns the new offset.</summary>
	public int Scrollbar(ButtonState state, RectI track, int offset, int content, int viewport) => ScrollbarBar(state, track, offset, content, viewport, false);

	/// <summary>Draws a horizontal scrollbar and returns the new offset.</summary>
	public int ScrollbarH(ButtonState state, RectI track, int offset, int content, int viewport) => ScrollbarBar(state, track, offset, content, viewport, true);

	/// <summary>Draws a draggable splitter and returns the movement in pixels along the split.</summary>
	public int Splitter(ButtonState state, RectI rect, bool vertical)
	{
		Fill(rect, Th.Border);
		var info = state.Area.Update(Frame, rect, vertical ? PointerCursor.ColResize : PointerCursor.RowResize);
		if (info.Hover || info.Dragging)
			Fill(rect, Th.BorderHover);
		if (info.Dragging)
			return vertical ? info.DragDelta.X : info.DragDelta.Y;
		return 0;
	}

	private int ScrollbarBar(ButtonState state, RectI track, int offset, int content, int viewport, bool horizontal)
	{
		Fill(track, Th.ScrollTrack);
		if (content <= viewport || viewport <= 0)
			return offset;
		var length = horizontal ? track.Dx : track.Dy;
		var thick = horizontal ? track.Dy : track.Dx;
		var size = Math.Max(20, viewport * viewport / content);
		var maxOffset = content - viewport;
		var position = (int)((length - size) * (double)offset / maxOffset);
		var thumb = horizontal
			? RectI.From(track.Min.X + position, track.Min.Y + 1, track.Min.X + position + size, track.Min.Y + thick - 1)
			: RectI.From(track.Min.X + 1, track.Min.Y + position, track.Max.X - 1, track.Min.Y + position + size);
		var info = state.Area.Update(Frame, track, PointerCursor.Pointer);
		if (info.Dragging && length > size)
		{
			var delta = (horizontal ? info.DragDelta.X : info.DragDelta.Y) * maxOffset / Math.Max(1, length - size);
			offset += delta;
		}
		if (info.Clicked && !info.Position.In(thumb))
		{
			if (horizontal)
				offset += info.Position.X < position ? -viewport : viewport;
			else
				offset += info.Position.Y < position ? -viewport : viewport;
		}
		Fill(thumb, Th.ScrollThumb);
		if (info.Hover || info.Pressed)
			Fill(thumb, Th.ScrollThumb.Mix(Th.Text, 0.2f));
		return Math.Max(0, Math.Min(maxOffset, offset));
	}
}
