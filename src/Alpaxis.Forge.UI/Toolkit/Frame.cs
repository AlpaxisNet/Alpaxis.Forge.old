using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>What one frame draws on and reads from: the painter, the pointer router, the clock and the transform in force.</summary>
public sealed class Frame
{
	private readonly Stack<(RectI Clip, PointI Origin)> _saved = new();

	/// <summary>Makes a frame.</summary>
	public Frame(IPainter painter, InputRouter router, KeyInput keys, DateTime now, double pixelsPerDp, RectI window)
	{
		Keys = keys;
		Painter = painter;
		Router = router;
		Now = now;
		PixelsPerDp = pixelsPerDp;
		Window = window;
		Clip = window;
	}

	/// <summary>The keyboard side of the frame.</summary>
	public KeyInput Keys { get; }

	/// <summary>The surface drawn on.</summary>
	public IPainter Painter { get; }

	/// <summary>The router the areas register with.</summary>
	public InputRouter Router { get; }

	/// <summary>The time of the frame.</summary>
	public DateTime Now { get; }

	/// <summary>Device pixels per device-independent pixel.</summary>
	public double PixelsPerDp { get; }

	/// <summary>The whole window in pixels.</summary>
	public RectI Window { get; }

	/// <summary>The sum of the offsets in force.</summary>
	public PointI Origin { get; private set; }

	/// <summary>The clip in force, in window coordinates.</summary>
	public RectI Clip { get; private set; }

	/// <summary>Whether another frame was asked for.</summary>
	public bool InvalidateRequested { get; set; }

	/// <summary>Gives the focus to a part, or takes it away with null.</summary>
	public void Focus(object? tag)
	{
		if (!ReferenceEquals(Keys.Focus, tag))
		{
			Keys.Focus = tag;
			InvalidateRequested = true;
		}
	}

	/// <summary>Whether a part has the focus.</summary>
	public bool IsFocused(object tag) => ReferenceEquals(Keys.Focus, tag);

	/// <summary>Converts device-independent pixels to device pixels.</summary>
	public int Dp(double value) => GoMath.RoundToInt(value * PixelsPerDp);

	/// <summary>Registers an area under the pointer's eye; its rectangle is in the current space.</summary>
	internal void RegisterArea(PointerArea area, RectI rect, bool pass, PointerKinds kinds, PointerCursor cursor)
	{
		var hit = rect.Add(Origin).Intersect(Clip);
		Router.Register(area, hit, Origin, pass, kinds, cursor);
	}

	/// <summary>Sets the pointer shape over a rectangle for the next frame.</summary>
	public void SetCursor(RectI rect, PointerCursor cursor) => Router.RegisterCursor(rect.Add(Origin).Intersect(Clip), cursor);

	/// <summary>Runs a drawing with a clip.</summary>
	public void WithClip(RectI rect, Action draw)
	{
		if (rect.IsEmpty)
			return;
		_saved.Push((Clip, Origin));
		Clip = Clip.Intersect(rect.Add(Origin));
		Painter.PushClip(rect);
		try
		{
			draw();
		}
		finally
		{
			Painter.Pop();
			(Clip, Origin) = _saved.Pop();
		}
	}

	/// <summary>Runs a drawing with the origin moved.</summary>
	public void WithOffset(int x, int y, Action draw)
	{
		_saved.Push((Clip, Origin));
		Origin += new PointI(x, y);
		Painter.PushOffset(x, y);
		try
		{
			draw();
		}
		finally
		{
			Painter.Pop();
			(Clip, Origin) = _saved.Pop();
		}
	}

	/// <summary>Runs a drawing scaled about the origin.</summary>
	public void WithScale(double scale, Action draw)
	{
		Painter.PushScale(scale);
		try
		{
			draw();
		}
		finally
		{
			Painter.Pop();
		}
	}

	/// <summary>Runs a drawing rotated about a point.</summary>
	public void WithRotation(double centerX, double centerY, double radians, Action draw)
	{
		Painter.PushRotation(centerX, centerY, radians);
		try
		{
			draw();
		}
		finally
		{
			Painter.Pop();
		}
	}

	/// <summary>Runs a drawing skewed horizontally.</summary>
	public void WithShear(double factor, Action draw)
	{
		Painter.PushShear(factor);
		try
		{
			draw();
		}
		finally
		{
			Painter.Pop();
		}
	}

	/// <summary>Runs a drawing with its opacity multiplied by a factor from 0 to 1.</summary>
	public void WithOpacity(double opacity, Action draw)
	{
		Painter.PushOpacity(Math.Max(0, Math.Min(1, opacity)));
		try
		{
			draw();
		}
		finally
		{
			Painter.Pop();
		}
	}
}
