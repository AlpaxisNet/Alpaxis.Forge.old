using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Draws the guide lines and the pixel grid of the canvas.</summary>
	private void DrawGaniGuides(UiContext c, PointI origin, RectI area, GaniView view)
	{
		var z = view.Zoom;
		void Rect(double x0, double y0, double x1, double y1, Rgba color)
		{
			var left = origin.X + GoMath.RoundToInt(x0 * z);
			var top = origin.Y + GoMath.RoundToInt(y0 * z);
			c.Fill(Rc(left, top, Math.Max(left + 1, origin.X + GoMath.RoundToInt(x1 * z)), Math.Max(top + 1, origin.Y + GoMath.RoundToInt(y1 * z))), color);
		}
		if (GaniGuides)
		{
			var bg = c.Th.CanvasVoid;
			static byte Light(byte v) => (byte)(v + 0.4 * (255 - v));
			var color = new Rgba(Light(bg.R), Light(bg.G), Light(bg.B), 153);
			for (var y = Math.Floor((area.Min.Y - origin.Y) / (4 * z)) * 4; y * z < area.Max.Y - origin.Y; y += 4)
				Rect(0, y, 1, y + 2, color);
			for (var x = Math.Floor((area.Min.X - origin.X) / (4 * z)) * 4; x * z < area.Max.X - origin.X; x += 4)
				Rect(x, 0, x + 2, 1, color);
			for (var v = 1.5; v < 48.5; v += 4)
			{
				Rect(48, v, 49, Math.Min(v + 2, 48.5), color);
				Rect(v, 48, Math.Min(v + 2, 48.5), 49, color);
			}
		}
		if (view.PixelGrid)
		{
			var width = Math.Max(1, (int)(z / 2));
			var color = new Rgba(255, 255, 255, (byte)(31 * Math.Min(1, z / 2)));
			var lo = GoMath.RoundToInt(-512 * z);
			var hi = GoMath.RoundToInt(512 * z);
			for (var v = -512; v <= 512; v += 16)
			{
				var at = GoMath.RoundToInt(v * z) - width / 2;
				c.Fill(Rc(at, lo, at + width, hi).Add(origin), color);
				c.Fill(Rc(lo, at, hi, at + width).Add(origin), color);
			}
		}
	}

	/// <summary>Draws the dashed line from where a dragged piece started to where it is now.</summary>
	private void DrawGaniDragIndicator(UiContext c, PointI origin, Animation animation, GaniView view)
	{
		if (!view.PieceDrag || view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return;
		var pieces = animation.Frames[view.Frame].Dirs[GaniEffectiveDir(animation, view.Dir)];
		var z = view.Zoom;
		var line = new Rgba(255, 200, 0, 178);
		var ring = new Rgba(255, 200, 0, 255);
		foreach (var (i, start) in view.PieceStartPos)
		{
			if (i < 0 || i >= pieces.Count)
				continue;
			var (w, h) = GaniPieceSize(animation, pieces[i], z);
			var sprite = animation.ResolvePiece(pieces[i]);
			if (sprite is null || w == 0 || h == 0)
				continue;
			var (zoom, _, _) = GaniSpriteScale(sprite);
			var halfX = sprite.Width * zoom * z / 2;
			var halfY = sprite.Height * zoom * z / 2;
			var fromX = origin.X + GaniScaled(start.X, z) + halfX;
			var fromY = origin.Y + GaniScaled(start.Y, z) + halfY;
			var toX = origin.X + GaniScaled(pieces[i].XOffset, z) + halfX;
			var toY = origin.Y + GaniScaled(pieces[i].YOffset, z) + halfY;
			var dx = toX - fromX;
			var dy = toY - fromY;
			var length = Math.Sqrt(dx * dx + dy * dy);
			if (length > 0)
			{
				for (double d = 0; d < length; d += 12)
				{
					var end = Math.Min(d + 6, length);
					c.Painter.StrokePolyline([(fromX + dx * (d / length), fromY + dy * (d / length)), (fromX + dx * (end / length), fromY + dy * (end / length))], 2.5, c.Map(line));
				}
			}
			var cx = GoMath.RoundToInt(fromX);
			var cy = GoMath.RoundToInt(fromY);
			c.FillRounded(Rc(cx - 9, cy - 9, cx + 9, cy + 9), 9, new Rgba(255, 200, 0, 89));
			var circle = new (double X, double Y)[33];
			for (var step = 0; step <= 32; step++)
				circle[step] = (cx + 9 * Math.Cos(step * Math.PI / 16), cy + 9 * Math.Sin(step * Math.PI / 16));
			c.Painter.StrokePolyline(circle, 2.5, c.Map(ring));
		}
	}

	/// <summary>The piece the panels edit: the selected one, or the first of the selected sprite.</summary>
	private static Piece? SelectedPiece(Animation? animation, GaniView view)
	{
		if (animation is null || view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return null;
		var dir = view.Dir;
		if (dir < 0 || dir > 3)
			dir = 2;
		var pieces = animation.Frames[view.Frame].Dirs[dir];
		if (view.PieceSel >= 0 && view.PieceSel < pieces.Count)
			return pieces[view.PieceSel];
		return pieces.Find(piece => piece.SpriteIndex == view.Selected);
	}
}
