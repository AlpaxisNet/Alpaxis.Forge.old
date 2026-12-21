using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Rgba[] MovieKeyColors =
	[
		new(0x44, 0x72, 0xc4),
		new(0xc0, 0x50, 0x4d),
		new(0x9b, 0xbb, 0x59),
		new(0x80, 0x64, 0xa2),
		new(0x4b, 0xac, 0xc6),
		new(0xf7, 0x96, 0x46),
	];

	private void DrawGaniTimeline(UiContext c, RectI r, Animation animation, GaniView view)
	{
		var movie = animation.Movie;
		var count = animation.Frames.Count;
		int Duration(int i)
		{
			if (movie)
				return 50;
			return i >= 0 && i < animation.Frames.Count ? animation.Frames[i].Duration : 50;
		}
		if (movie)
			count = Math.Max(1, animation.FrameCount);
		if (count < 1)
			count = 1;
		var totalMs = count * 50;
		if (!movie)
		{
			totalMs = 0;
			for (var i = 0; i < count; i++)
				totalMs += Duration(i);
		}
		double u = c.Dp(1);
		c.Fill(r, new Rgba(0x2b, 0x2b, 0x2b));
		c.Fill(Rc(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 1), GaniDark);
		var playHeight = c.Dp(51);
		var play = Rc(r.Min.X, r.Max.Y - playHeight, r.Max.X, r.Max.Y);
		var header = Rc(r.Min.X, r.Min.Y + 9, r.Max.X - 8, r.Min.Y + 33);
		c.MarkRect("gani.timelineHeader", header);
		int Measure(string text) => c.Measure(text, 12, "chevyray", 1 << 20, TextAlign.Start).X;
		var labelWidth = Measure("Frames:") + 1;
		var x = header.Min.X + labelWidth + 8;
		var countText = (view.Frame + 1).ToString(CultureInfo.InvariantCulture) + "/" + count.ToString(CultureInfo.InvariantCulture);
		var countWidth = Math.Max(40, Measure(countText));
		var labelRect = Rc(header.Min.X, header.Min.Y + 3, header.Min.X + labelWidth, header.Min.Y + 21);
		var countRect = Rc(x, header.Min.Y + 3, x + countWidth, header.Min.Y + 21);
		c.TextMid(labelRect, "Frames:", 12, c.Th.Text, TextAlign.Start);
		c.TextMid(countRect, countText, 12, c.Th.Text, TextAlign.Start);
		c.MarkRect("gani.timeline.frames", labelRect);
		c.MarkRect("gani.timeline.count", countRect);
		x += countWidth + 8;
		var durationText = (totalMs / 1000).ToString(CultureInfo.InvariantCulture) + "." + (totalMs % 1000 / 10).ToString("00", CultureInfo.InvariantCulture) + "s";
		var durationWidth = Measure(durationText);
		var sliderWidth = GoMath.RoundToInt(header.Dx * 0.91);
		var slider = Rc(x, header.Min.Y + 4, x + sliderWidth, header.Min.Y + 12);
		c.MarkRect("gani.timeline.slider", slider);
		if (count > 1)
		{
			var value = c.SliderTall(view.TimelineSlider, slider, view.Frame, 0, count - 1);
			view.Frame = Clamp(GoMath.RoundToInt(value), 0, count - 1);
		}
		else
		{
			c.Fill(slider, c.Th.SliderTrack);
		}
		var durationRect = Rc(slider.Max.X + 8, header.Min.Y + 3, slider.Max.X + 8 + durationWidth + 1, header.Min.Y + 21);
		c.TextMid(durationRect, durationText, 12, c.Th.Text, TextAlign.Start);
		c.MarkRect("gani.timeline.duration", durationRect);

		var strip = Rc(r.Min.X, r.Min.Y + 37, r.Max.X - 8, play.Min.Y);
		c.MarkRect("ganiTimelineStrip", strip);
		c.Fill(strip, new Rgba(0x2b, 0x2b, 0x2b));
		c.Fill(Rc(strip.Min.X, strip.Min.Y, strip.Max.X, strip.Min.Y + 1), GaniEdge);
		c.Fill(Rc(strip.Min.X, strip.Min.Y, strip.Min.X + 1, strip.Max.Y), GaniEdge);
		c.Fill(Rc(strip.Min.X, strip.Max.Y - 1, strip.Max.X, strip.Max.Y), GaniDark);
		c.Fill(Rc(strip.Max.X - 1, strip.Min.Y, strip.Max.X, strip.Max.Y), GaniDark);
		var inner = Rc(strip.Min.X + 1, strip.Min.Y + 1, strip.Max.X - 1, strip.Max.Y - 1);

		var frameInfo = Area("ganiFrameStrip").Update(c.Frame, inner, PointerCursor.Pointer);
		if (frameInfo.Scroll.Y != 0)
		{
			var factor = frameInfo.Scroll.Y < 0 ? 1.15 : 0.87;
			view.TimelineZoom = Math.Max(0.25, Math.Min(5, view.TimelineZoom * factor));
			if (frameInfo.Scroll.Y > 0)
				view.TimelineScroll.Offset += 50;
			else
				view.TimelineScroll.Offset -= 50;
			if (view.TimelineScroll.Offset < 0)
				view.TimelineScroll.Offset = 0;
		}
		var zoom = view.TimelineZoom;
		if (zoom <= 0)
			zoom = 1;
		var pxPerMs = 1.5 * u * zoom;
		var minFrameWidth = 48.0 * u * zoom;
		var widths = new double[count];
		var totalWidth = 0.0;
		for (var i = 0; i < count; i++)
		{
			widths[i] = Math.Max(Duration(i) * pxPerMs, minFrameWidth);
			totalWidth += widths[i];
		}
		var maxScrollX = Math.Max(0, GoMath.RoundToInt(totalWidth + 2 * u - inner.Dx));
		view.TimelineScroll.Clamp(maxScrollX);
		if (view.Frame != view.TimelineFrame && count > 0)
		{
			var start = 0.0;
			for (var i = 0; i < view.Frame && i < count; i++)
				start += widths[i];
			var end = start + widths[Math.Clamp(view.Frame, 0, count - 1)];
			if (start < view.TimelineScroll.Offset)
				view.TimelineScroll.Offset = (int)Math.Floor(start);
			else if (end > view.TimelineScroll.Offset + inner.Dx)
				view.TimelineScroll.Offset = (int)Math.Ceiling(end - inner.Dx);
			view.TimelineScroll.Clamp(maxScrollX);
			view.TimelineFrame = view.Frame;
		}
		var baseX = inner.Min.X + 1 * u - view.TimelineScroll.Offset;
		var cardY = inner.Min.Y + (int)(20 * u);
		var cardHeight = (int)(110 * u);
		if (!TimelinePreviews)
			cardHeight = (int)(34 * u);
		var radius = (int)(10 * u);
		var stripPos = frameInfo.Position + inner.Min;
		int FrameAt(int px)
		{
			var xx = px - baseX;
			return xx < 0 ? -1 : IndexOfWidth(widths, xx);
		}
		if (frameInfo.Started)
		{
			var index = FrameAt(stripPos.X);
			if (index >= 0)
			{
				view.Frame = index;
				view.FrameDrag = index;
				view.FrameDragActive = false;
				view.FrameDragX = stripPos.X;
				if (movie)
					view.FrameDrag = -1;
			}
			else
			{
				view.FrameDrag = -1;
			}
		}
		if (frameInfo.Dragging && view.FrameDrag >= 0)
		{
			view.FrameDragActive = true;
			view.FrameDragX = stripPos.X;
		}

		c.WithClip(inner, () =>
		{
			var cx = baseX;
			for (var i = 0; i < count; i++)
			{
				var w = widths[i];
				if (cx + w < inner.Min.X || cx > inner.Max.X)
				{
					cx += w;
					continue;
				}
				var card = Rc(GoMath.RoundToInt(cx), cardY, GoMath.RoundToInt(cx + w) - (int)(3 * u), cardY + cardHeight);
				c.MarkRect("ganiFrameCard:" + i, card);
				var selected = i == view.Frame;
				GaniFillRound(c, card, radius, selected ? c.Th.FrameSelected : c.Th.FrameBg);
				var clip = Rc(card.Min.X + 2, card.Min.Y + (int)(14 * u), card.Min.X + 2 + (int)w - (int)(4 * u), card.Min.Y + cardHeight - (int)(16 * u));
				if (TimelinePreviews && movie)
				{
					DrawMovieThumb(c, clip, animation, i);
				}
				else if (TimelinePreviews)
				{
					var image = GaniRenderer.RenderImage(animation, i, GaniEffectiveDir(animation, view.Dir), 1);
					var b = image.Bounds;
					if (!b.IsEmpty && b.Dx > 1 && b.Dy > 1 && !clip.IsEmpty)
					{
						var scale = Math.Min((clip.Dx - (int)(4 * u)) / (double)b.Dx, (clip.Dy - (int)(4 * u)) / (double)b.Dy);
						if (scale > 0.5 * u)
							scale = 0.5 * u;
						var dw = (int)(b.Dx * scale);
						var dh = (int)(b.Dy * scale);
						if (dw > 0 && dh > 0)
							c.DrawImage(image, Rc(clip.Min.X + (clip.Dx - dw) / 2, clip.Min.Y + (clip.Dy - dh) / 2, clip.Min.X + (clip.Dx - dw) / 2 + dw, clip.Min.Y + (clip.Dy - dh) / 2 + dh), false);
					}
				}
				c.TextFont(Rc(card.Min.X, cardY, card.Max.X, cardY + (int)(16 * u)), i.ToString(CultureInfo.InvariantCulture), 12, "Arial", IconWhite, TextAlign.Center);
				c.TextFont(Rc(card.Min.X, cardY + cardHeight - (int)(19 * u), card.Max.X, cardY + cardHeight - (int)(5 * u)), Duration(i).ToString(CultureInfo.InvariantCulture) + " ms", 12, "Arial", IconWhite, TextAlign.Center);
				cx += w;
			}
			if (movie)
			{
				for (var itemIndex = 0; itemIndex < animation.MovieItems.Count; itemIndex++)
				{
					foreach (var keyFrame in animation.MovieItems[itemIndex].Frames.Keys)
					{
						if (keyFrame < 0 || keyFrame >= count)
							continue;
						var kx = GoMath.RoundToInt(baseX + keyFrame * widths[0]) + 3;
						if (kx + 3 > inner.Min.X && kx < inner.Max.X)
							c.Fill(Rc(kx, cardY + 2, kx + 3, cardY + 9), MovieKeyColors[itemIndex % MovieKeyColors.Length]);
					}
				}
			}
			var ruler = Rc(inner.Min.X, inner.Min.Y, inner.Max.X, inner.Min.Y + (int)(20 * u));
			c.Fill(ruler, c.Th.RulerBg);
			var lastLabelRight = -1.0;
			var rx = baseX;
			var acc = 0;
			var labelWidths = new Dictionary<int, double>();
			void DrawTick(double tickX, int ms)
			{
				var xi = GoMath.RoundToInt(tickX);
				if (xi > inner.Max.X)
					return;
				var digits = 1;
				for (var s = ms / 1000; s >= 10; s /= 10)
					digits++;
				if (!labelWidths.TryGetValue(digits, out var width))
				{
					width = c.Measure((ms / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) + "s", 11, "Arial", 1 << 20, TextAlign.Start).X;
					labelWidths[digits] = width;
				}
				var labelX = tickX + 2 * u;
				var shown = labelX > lastLabelRight;
				if (shown)
					lastLabelRight = labelX + width + 4 * u;
				if (labelX + width < inner.Min.X)
					return;
				c.Fill(Rc(xi, ruler.Min.Y + (int)(8 * u), xi + 1, ruler.Max.Y - 1), c.Th.RulerTick);
				if (shown)
					c.TextFont(Rc((int)labelX, ruler.Min.Y + 1, inner.Max.X, ruler.Min.Y + (int)(18 * u)), (ms / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) + "s", 11, "Arial", c.Th.RulerText, TextAlign.Start);
			}
			for (var i = 0; i < count; i++)
			{
				DrawTick(rx, acc);
				rx += widths[i];
				acc += Duration(i);
			}
			DrawTick(rx, acc);
		});

		if (view.FrameDragActive && view.FrameDrag >= 0)
		{
			var to = FrameAt(view.FrameDragX);
			if (to < 0)
				to = animation.Frames.Count;
			var dropX = baseX;
			for (var i = 0; i < to && i < animation.Frames.Count; i++)
			{
				if (i == view.FrameDrag)
					continue;
				dropX += widths[i];
			}
			var xi = GoMath.RoundToInt(dropX);
			c.Fill(Rc(xi - 1, inner.Min.Y, xi + 2, inner.Max.Y), new Rgba(0xff, 0xff, 0x00));
		}
		if (frameInfo.Released && view.FrameDrag >= 0)
		{
			var from = view.FrameDrag;
			var to = FrameAt(view.FrameDragX);
			if (view.FrameDragActive && to >= 0 && to != from)
			{
				GaniSnapshot(animation, view);
				var moved = animation.Frames[from];
				animation.Frames.RemoveAt(from);
				animation.Frames.Insert(Math.Min(to, animation.Frames.Count), moved);
				view.Frame = to;
				GaniDirtyNow();
			}
			view.FrameDrag = -1;
			view.FrameDragActive = false;
		}

		c.Fill(play, new Rgba(0x35, 0x35, 0x35));
		var buttonSize = c.Dp(32);
		var xp = play.Min.X + 8;
		bool Button(string id, string icon, string tip, bool active)
		{
			var rect = Rc(xp, play.Min.Y + 9, xp + buttonSize, play.Min.Y + 9 + buttonSize);
			c.MarkRect("ganiTimelineBtn:" + id, rect);
			var hit = c.Button(Bs(id), rect, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(icon, c.Th.Text), IconSize = 15, Active = active, Tooltip = tip });
			xp += buttonSize + 4;
			return hit;
		}
		if (Button("gPlay", "play", "Play", view.Playing))
		{
			view.Playing = true;
			view.PlayStart = c.Frame.Now;
			view.MovieSfx = [];
		}
		if (Button("gStop", "stop", "Stop", false))
		{
			view.Playing = false;
			view.Frame = 0;
		}
		if (Button("gNewFrame", "plus", "New Frame", false))
		{
			if (movie)
			{
				GaniSnapshot(animation, view);
				animation.FrameCount = count + 1;
				view.Frame = count;
				GaniDirtyNow();
			}
			else
			{
				GaniSnapshot(animation, view);
				var insert = Clamp(view.Frame + 1, 0, animation.Frames.Count);
				animation.Frames.Insert(insert, new Alpaxis.Forge.Gani.Frame { Duration = 50 });
				view.Frame = insert;
				GaniDirtyNow();
			}
		}
		if (movie)
		{
			var actorIcon = Assets.Image("icons/actor_glyph.png");
			var actorRect = Rc(xp, play.Min.Y + 9, xp + buttonSize, play.Min.Y + 9 + buttonSize);
			if (c.Button(Bs("gmAddActorBottom"), actorRect, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = actorIcon, IconSize = 16, Tooltip = "Add Character Actor" }))
				MovieAddItem(animation, view, "CHAR");
			xp += buttonSize + 4;
			var textRect = Rc(xp, play.Min.Y + 9, xp + buttonSize, play.Min.Y + 9 + buttonSize);
			if (c.Button(Bs("gmAddTextBottom"), textRect, "T", new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = "Add Text" }))
				MovieAddItem(animation, view, "TEXT");
			xp += buttonSize + 4;
		}
		if (Button("gDelFrame", "minus", "Delete Frame", false))
		{
			if (movie)
			{
				if (count > 1)
				{
					GaniSnapshot(animation, view);
					animation.FrameCount = count - 1;
					if (view.Frame >= animation.FrameCount)
						view.Frame = animation.FrameCount - 1;
					GaniDirtyNow();
				}
			}
			else if (animation.Frames.Count > 1)
			{
				GaniSnapshot(animation, view);
				animation.Frames.RemoveAt(view.Frame);
				if (view.Frame >= animation.Frames.Count)
					view.Frame = animation.Frames.Count - 1;
				GaniDirtyNow();
			}
		}
		if (Button("gCopyFrame", "copy", "Copy Frame", false) && !movie && animation.Frames.Count > 0)
			view.Clipboard = animation.Frames[view.Frame].Clone();
		if (Button("gPasteBefore", "paste", "Paste Before", false) && !movie && view.Clipboard is not null)
		{
			GaniSnapshot(animation, view);
			var insert = view.Frame;
			animation.Frames.Insert(insert, view.Clipboard.Clone());
			view.Frame = insert;
			GaniDirtyNow();
		}
		if (Button("gPasteAfter", "paste", "Paste After", false) && !movie && view.Clipboard is not null)
		{
			GaniSnapshot(animation, view);
			var insert = view.Frame + 1;
			animation.Frames.Insert(Math.Min(insert, animation.Frames.Count), view.Clipboard.Clone());
			view.Frame = insert;
			GaniDirtyNow();
		}
		if (Button("gReverse", "recycle", "Reverse Frames", false) && !movie)
		{
			GaniSnapshot(animation, view);
			animation.Frames.Reverse();
			GaniDirtyNow();
		}
		xp = play.Min.X + 305;
		if (movie)
			xp = play.Min.X + 377;
		if (Button("gUndo", "undo", "Undo", false))
			GaniUndo(animation, view);
		if (Button("gRedo", "redo", "Redo", false))
			GaniRedo(animation, view);
	}

	private static int IndexOfWidth(double[] widths, double position)
	{
		for (var i = 0; i < widths.Length; i++)
		{
			if (position < widths[i])
				return i;
			position -= widths[i];
		}
		return -1;
	}
}
