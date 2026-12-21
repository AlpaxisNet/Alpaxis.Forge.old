using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The state a slider keeps between frames.</summary>
public sealed class SliderState
{
	/// <summary>The pointer area.</summary>
	public PointerArea Area { get; } = new();

	/// <summary>Whether the thumb is being dragged.</summary>
	public bool Drag { get; set; }
}

public sealed partial class UiContext
{
	/// <summary>Draws a horizontal slider and returns the new value.</summary>
	public double Slider(SliderState state, RectI rect, double value, double min, double max)
	{
		if (max <= min)
			return value;
		var info = state.Area.Update(Frame, rect, PointerCursor.Pointer);
		value = Drag(state, info, rect, value, min, max);
		var center = rect.Min.Y + rect.Dy / 2;
		var track = RectI.From(rect.Min.X, center - 4, rect.Max.X, center + 4);
		Sunken(track, Th.InputBg, Th.BorderLight, Th.Border);
		var fraction = Math.Max(0, Math.Min(1, (value - min) / (max - min)));
		var thumbX = track.Min.X + (int)(fraction * (track.Dx - 12));
		var thumb = RectI.From(thumbX, center - 8, thumbX + 12, center + 8);
		Raised(thumb, Th.PanelRaised, Th.BorderLight, Th.Border);
		if (info.Hover || state.Drag)
			Stroke(thumb, 1, Th.Accent);
		return value;
	}

	/// <summary>Draws the timeline slider: an 8 pixel sunken track with a 16 by 24 dark thumb.</summary>
	public double SliderTall(SliderState state, RectI rect, double value, double min, double max)
	{
		if (max <= min)
			return value;
		var info = state.Area.Update(Frame, rect, PointerCursor.Pointer);
		value = Drag(state, info, rect, value, min, max);
		var center = rect.Min.Y + rect.Dy / 2;
		var track = RectI.From(rect.Min.X, center - 4, rect.Max.X, center + 4);
		Sunken(track, Th.InputBg, Th.BorderLight, Th.Border);
		var fraction = Math.Max(0, Math.Min(1, (value - min) / (max - min)));
		var thumbX = track.Min.X + (int)(fraction * (track.Dx - 16));
		var thumb = RectI.From(thumbX, center - 12, thumbX + 16, center + 12);
		Raised(thumb, new Rgba(0x2b, 0x2d, 0x31), new Rgba(0x40, 0x42, 0x48), Th.Border);
		if (info.Hover || state.Drag)
			Stroke(thumb, 1, Th.Accent);
		return value;
	}

	private static double Drag(SliderState state, ClickInfo info, RectI rect, double value, double min, double max)
	{
		if (info.Pressed)
			state.Drag = true;
		if (info.Released)
			state.Drag = false;
		if (state.Drag && info.Position.X >= 0)
		{
			var fraction = (double)info.Position.X / Math.Max(1, rect.Dx);
			fraction = Math.Max(0, Math.Min(1, fraction));
			value = min + fraction * (max - min);
		}
		return value;
	}
}
