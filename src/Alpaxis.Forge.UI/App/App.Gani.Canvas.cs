using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Rgba GaniToggleFill = new(0x88, 0x88, 0x88);

	/// <summary>The scale factors of a sprite: its own zoom and the two axis scales, each 1 when unset.</summary>
	public static (double Zoom, double XScale, double YScale) GaniSpriteScale(Sprite? sprite) => sprite is null ? (1, 1, 1) : sprite.Scale();

	/// <summary>A distance scaled and rounded.</summary>
	public static int GaniScaled(int value, double zoom) => GoMath.RoundToInt(value * zoom);

	/// <summary>The on-screen size of a placed piece at a canvas zoom, with the sprite's own zoom and scales.</summary>
	private (int Width, int Height) GaniPieceSize(Animation animation, Piece piece, double z)
	{
		var sprite = animation.ResolvePiece(piece);
		if (sprite is null)
			return (0, 0);
		var (zoom, sx, sy) = GaniSpriteScale(sprite);
		var w = GoMath.RoundToInt(sprite.Width * zoom * sx * z);
		var h = GoMath.RoundToInt(sprite.Height * zoom * sy * z);
		return (Math.Max(1, w), Math.Max(1, h));
	}

	/// <summary>Whether the piece has a visible pixel under a point; transparent corners do not count.</summary>
	private bool GaniPieceOpaqueAt(Animation animation, Piece piece, PointI pos, PointI center, double z)
		=> GaniSpriteOpaqueAt(animation, animation.ResolvePiece(piece), piece.XOffset, piece.YOffset, pos, center, z);

	private static (PointI[] Corners, PointI[] Rotate, bool Ok) GaniPieceGeometry(Animation animation, Piece piece, int cx, int cy, double z)
	{
		var sprite = animation.ResolvePiece(piece);
		if (sprite is null)
			return ([], [], false);
		var (zoom, sx, sy) = GaniSpriteScale(sprite);
		var halfW = sprite.Width * zoom * sx * z / 2;
		var halfH = sprite.Height * zoom * sy * z / 2;
		var centerX = cx + piece.XOffset * z + sprite.Width * zoom * z / 2;
		var centerY = cy + piece.YOffset * z + sprite.Height * zoom * z / 2;
		var angle = sprite.Rotation * Math.PI / 180;
		var cos = Math.Cos(angle);
		var sin = Math.Sin(angle);
		PointI Pt(double lx, double ly) => new(GoMath.RoundToInt(centerX + lx * cos - ly * sin), GoMath.RoundToInt(centerY + lx * sin + ly * cos));
		PointI[] corners = [Pt(-halfW, -halfH), Pt(halfW, -halfH), Pt(halfW, halfH), Pt(-halfW, halfH)];
		static PointI Mid(PointI a, PointI b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
		PointI Handle(PointI m)
		{
			var dx = m.X - centerX;
			var dy = m.Y - centerY;
			var length = Math.Sqrt(dx * dx + dy * dy);
			if (length == 0)
				return m;
			return new PointI(GoMath.RoundToInt(m.X + dx / length * 14), GoMath.RoundToInt(m.Y + dy / length * 14));
		}
		PointI[] rotate = [Handle(Mid(corners[0], corners[1])), Handle(Mid(corners[0], corners[3])), Handle(Mid(corners[1], corners[2]))];
		return (corners, rotate, true);
	}

	private bool GaniSpriteOpaqueAt(Animation animation, Sprite? sprite, int ox, int oy, PointI pos, PointI center, double z)
	{
		if (sprite is null)
			return false;
		var (zoom, sx, sy) = GaniSpriteScale(sprite);
		var baseW = Math.Max(1, GoMath.RoundToInt(sprite.Width * zoom * z));
		var baseH = Math.Max(1, GoMath.RoundToInt(sprite.Height * zoom * z));
		var w = Math.Max(1, GoMath.RoundToInt(sprite.Width * zoom * sx * z));
		var h = Math.Max(1, GoMath.RoundToInt(sprite.Height * zoom * sy * z));
		var left = center.X + GaniScaled(ox, z) + (baseW - w) / 2;
		var top = center.Y + GaniScaled(oy, z) + (baseH - h) / 2;
		var image = GaniRenderer.ImageFor(animation, sprite);
		bool Sample(int px, int py)
		{
			if (image is null)
				return true;
			if (!new PointI(px, py).In(image.Bounds))
				return false;
			return image.At(px, py).A > 10;
		}
		if (sprite.Rotation == 0)
		{
			if (pos.In(Rc(left, top, left + w, top + h)))
			{
				var lx = (pos.X - left) * Math.Max(1, sprite.Width) / Math.Max(1, w);
				var ly = (pos.Y - top) * Math.Max(1, sprite.Height) / Math.Max(1, h);
				if (Sample(sprite.Left + lx, sprite.Top + ly))
					return true;
			}
		}
		else
		{
			var cx = left + w / 2.0;
			var cy = top + h / 2.0;
			var dx = pos.X - cx;
			var dy = pos.Y - cy;
			var angle = sprite.Rotation * Math.PI / 180;
			var cos = Math.Cos(angle);
			var sin = Math.Sin(angle);
			var lx = dx * cos + dy * sin;
			var ly = -dx * sin + dy * cos;
			if (Math.Abs(lx) <= w / 2.0 && Math.Abs(ly) <= h / 2.0)
			{
				var px = sprite.Width / 2 + (int)(lx / (zoom * sx * z));
				var py = sprite.Height / 2 + (int)(ly / (zoom * sy * z));
				if (Sample(sprite.Left + px, sprite.Top + py))
					return true;
			}
		}
		var childPos = pos;
		if (sprite.Rotation != 0)
		{
			var pcx = left + w / 2.0;
			var pcy = top + h / 2.0;
			var dx = pos.X - pcx;
			var dy = pos.Y - pcy;
			var angle = sprite.Rotation * Math.PI / 180;
			var cos = Math.Cos(angle);
			var sin = Math.Sin(angle);
			childPos = new PointI(GoMath.RoundToInt(pcx + dx * cos + dy * sin), GoMath.RoundToInt(pcy - dx * sin + dy * cos));
		}
		foreach (var attach in sprite.Attached)
		{
			var childOx = ox + (int)(attach.Offset.X * sx);
			var childOy = oy + (int)(attach.Offset.Y * sy);
			animation.Sprites.TryGetValue(attach.Index, out var child);
			if (GaniSpriteOpaqueAt(animation, child, childOx, childOy, childPos, center, z))
				return true;
		}
		return false;
	}

	private void GaniStrokePoly(UiContext c, IReadOnlyList<PointI> points, double width, Rgba color)
	{
		if (points.Count < 2)
			return;
		var path = new (double X, double Y)[points.Count + 1];
		for (var i = 0; i < points.Count; i++)
			path[i] = (points[i].X, points[i].Y);
		path[^1] = path[0];
		c.Painter.StrokePolyline(path, width, c.Map(color));
	}

	private void GaniFillRound(UiContext c, RectI r, int radius, Rgba color)
	{
		if (r.IsEmpty)
			return;
		c.FillRounded(r, Math.Max(0, radius), color);
	}

	/// <summary>Draws a frame zoomed about a point.</summary>
	private void RenderGaniZoomed(UiContext c, int x, int y, Animation animation, int frame, int dir, double z)
		=> c.WithOffset(x, y, () => c.WithScale(z, () => GaniDraw.RenderAt(c, 0, 0, animation, frame, dir, 1, null)));

	private void DrawGaniCanvas(UiContext c, RectI outer, Animation animation, GaniView view)
	{
		var content = Rc(outer.Min.X, outer.Min.Y + 1, outer.Max.X, outer.Max.Y + 1);
		c.MarkRect("gani.canvas", content);
		c.Fill(Rc(outer.Min.X, outer.Min.Y, outer.Max.X, outer.Min.Y + 1), GaniDark);
		c.Fill(content, c.Th.CanvasVoid);
		c.WithClip(content, () => DrawGaniCanvasBody(c, outer, content, animation, view));
	}

	private void DrawGaniCanvasBody(UiContext c, RectI outer, RectI r, Animation animation, GaniView view)
	{
		view.CanvasRect = r;
		void Frames(int x, int y, int dir)
		{
			void Ghost(int frame)
			{
				if (view.Onion && frame >= 0 && frame < animation.Frames.Count)
					c.WithOpacity(0.3, () => RenderGaniZoomed(c, x, y, animation, frame, dir, view.Zoom));
			}
			Ghost(view.Frame - 1);
			RenderGaniZoomed(c, x, y, animation, view.Frame, dir, view.Zoom);
			Ghost(view.Frame + 1);
		}
		if (animation.Movie)
		{
			DrawGaniGuides(c, new PointI(r.Min.X + r.Dx / 2 + view.PanX, r.Min.Y + r.Dy / 2 + view.PanY), r, view);
			RenderMovie(c, r, animation, view);
			view.Split = false;
		}
		else if (view.Split && !animation.SingleDir)
		{
			var halfW = r.Dx / 2;
			var halfH = r.Dy / 2;
			for (var d = 0; d < 4; d++)
			{
				var dir = d;
				var q = Rc(r.Min.X + d % 2 * halfW, r.Min.Y + d / 2 * halfH, r.Min.X + (d % 2 + 1) * halfW, r.Min.Y + (d / 2 + 1) * halfH);
				c.WithClip(q, () =>
				{
					var origin = new PointI(q.Min.X + q.Dx / 2 + view.PanX, q.Min.Y + q.Dy / 2 + view.PanY);
					DrawGaniGuides(c, origin, q, view);
					if (dir == view.Dir)
						DrawGaniDragIndicator(c, origin, animation, view);
					Frames(origin.X, origin.Y, dir);
					c.Text(Rc(q.Min.X, q.Min.Y + 8, q.Max.X - 8, q.Min.Y + 26), DirName(dir), 14, IconWhite, TextAlign.End);
				});
			}
			c.Fill(Rc(r.Min.X + halfW - 1, r.Min.Y, r.Min.X + halfW + 1, r.Max.Y), c.Th.Divider);
			c.Fill(Rc(r.Min.X, r.Min.Y + halfH - 1, r.Max.X, r.Min.Y + halfH + 1), c.Th.Divider);
		}
		else
		{
			var cx = r.Min.X + r.Dx / 2 + view.PanX;
			var cy = r.Min.Y + r.Dy / 2 + view.PanY;
			DrawGaniGuides(c, new PointI(cx, cy), r, view);
			DrawGaniDragIndicator(c, new PointI(cx, cy), animation, view);
			Frames(cx, cy, GaniEffectiveDir(animation, view.Dir));
			if (view.Frame >= 0 && view.Frame < animation.Frames.Count)
			{
				foreach (var sound in animation.Frames[view.Frame].Sounds)
				{
					var sx = cx + GaniScaled((int)sound.XOffset, view.Zoom);
					var sy = cy + GaniScaled((int)sound.YOffset, view.Zoom);
					var icon = Icon("volume-high", new Rgba(0xff, 0xcc, 0x00));
					if (icon is not null)
						c.DrawImage(icon, Rc(sx - 8, sy - 8, sx + 8, sy + 8), true);
					else
						c.TextMid(Rc(sx - 8, sy - 8, sx + 8, sy + 8), "♪", 12, IconWhite, TextAlign.Center);
				}
			}
			if (view.InsertSprite >= 0 && view.InsertHover && animation.Sprites.TryGetValue(view.InsertSprite, out var sprite))
			{
				var image = GaniRenderer.ImageFor(animation, sprite);
				if (image is not null)
				{
					var source = Rc(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Height + sprite.Top);
					var (zoom, sx, sy) = GaniSpriteScale(sprite);
					var w = Math.Max(1, GoMath.RoundToInt(sprite.Width * zoom * sx * view.Zoom));
					var h = Math.Max(1, GoMath.RoundToInt(sprite.Height * zoom * sy * view.Zoom));
					var dest = Rc(view.InsertX - w / 2, view.InsertY - h / 2, view.InsertX - w / 2 + w, view.InsertY - h / 2 + h);
					c.DrawSubImage(image, source, dest, true);
					c.Stroke(dest, 2, GaniGreen);
					foreach (var p in new[] { new PointI(dest.Min.X, dest.Min.Y), new PointI(dest.Max.X, dest.Min.Y), new PointI(dest.Min.X, dest.Max.Y), new PointI(dest.Max.X, dest.Max.Y) })
						GaniFillRound(c, Rc(p.X - 3, p.Y - 3, p.X + 4, p.Y + 4), 3, GaniGreen);
				}
			}
		}
		if (!animation.Movie)
			GaniCanvasInteraction(c, r, animation, view);
		var overlay = c.Dp(34);
		var bx = r.Min.X + 10;
		var by = r.Min.Y + 4;
		bool Overlay(string id, string icon, string tip, bool active)
		{
			var hit = c.Button(Bs(id), Rc(bx, by, bx + overlay, by + overlay), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(icon, IconWhite), IconSize = 16, Active = active, ActiveFill = GaniToggleFill, Tooltip = tip });
			bx += overlay + 4;
			return hit;
		}
		if (Overlay("gOnion", "layer-group", "Onion Skin", view.Onion))
			view.Onion = !view.Onion;
		if (Overlay("gCenter", "crosshairs", "Center View", false))
		{
			view.Zoom = 1;
			view.PanX = 0;
			view.PanY = 0;
		}
		if (Overlay("gSplit", "border-all", "Split View", view.Split))
		{
			if (animation is { SingleDir: true, Movie: false })
				AskConfirm("This animation has a single direction. Give it four directions to use Split View?", false, () =>
				{
					GaniSnapshot(animation, view);
					GaniFourDirections(animation, view);
					view.Split = true;
					GaniDirtyNow();
				});
			else
				view.Split = !view.Split;
		}
		if (Overlay("gMirror", "magnet", "Multi Select", view.Mirror))
			view.Mirror = !view.Mirror;
		if (Overlay("gGrid", "grid", "Pixel Grid", view.PixelGrid))
			view.PixelGrid = !view.PixelGrid;
		var zoomBox = Rc(outer.Max.X - 118, outer.Max.Y - 38, outer.Max.X - 12, outer.Max.Y - 8);
		c.Fill(zoomBox, new Rgba(0x1a, 0x1a, 0x1a, 240));
		c.Stroke(zoomBox, 1, c.Th.Border);
		if (c.Button(Bs("gZoomOut"), Rc(zoomBox.Min.X + 2, zoomBox.Min.Y + 2, zoomBox.Min.X + 30, zoomBox.Max.Y - 2), "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("minus", IconWhite), IconSize = 12 }))
			view.ZoomStep(-1, default);
		c.TextMid(Rc(zoomBox.Min.X + 32, zoomBox.Min.Y, zoomBox.Min.X + 78, zoomBox.Max.Y), view.Zoom.ToString("0.0", CultureInfo.InvariantCulture) + "x", c.Metrics.SmallSize, c.Th.Text, TextAlign.Center);
		if (c.Button(Bs("gZoomIn"), Rc(zoomBox.Min.X + 80, zoomBox.Min.Y + 2, zoomBox.Max.X - 2, zoomBox.Max.Y - 2), "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("plus", IconWhite), IconSize = 12 }))
			view.ZoomStep(1, default);
	}

	/// <summary>Places the armed sprite at an absolute canvas position.</summary>
	private void GaniInsertPiece(Animation animation, GaniView view, PointI at)
	{
		if (view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return;
		if (!animation.Sprites.TryGetValue(view.InsertSprite, out var sprite))
			return;
		var canvas = view.CanvasRect;
		if (canvas.IsEmpty)
			return;
		var dir = GaniEffectiveDir(animation, view.Dir);
		var center = view.ViewCenter(canvas, animation, dir);
		var (zoom, sx, sy) = GaniSpriteScale(sprite);
		var xoff = GoMath.RoundToInt((at.X - center.X) / view.Zoom - sprite.Width * zoom * sx / 2);
		var yoff = GoMath.RoundToInt((at.Y - center.Y) / view.Zoom - sprite.Height * zoom * sy / 2);
		GaniSnapshot(animation, view);
		var pieces = animation.Frames[view.Frame].Dirs[dir];
		pieces.Add(new Piece { SpriteIndex = view.InsertSprite, SpriteName = view.InsertSprite.ToString(CultureInfo.InvariantCulture), XOffset = xoff, YOffset = yoff });
		view.Selected = view.InsertSprite;
		view.PieceSel = pieces.Count - 1;
		view.InsertSprite = -1;
		view.InsertFromList = false;
		view.InsertHover = false;
		view.Inputs = [];
		GaniDirtyNow();
	}

	private void GaniCanvasInteraction(UiContext c, RectI r, Animation animation, GaniView view)
	{
		var info = Area("ganiCanvas").Update(c.Frame, r, PointerCursor.Default);
		if (info.RightClick && view.PieceDrag && view.Frame >= 0 && view.Frame < animation.Frames.Count)
		{
			var restore = animation.Frames[view.Frame].Dirs[GaniEffectiveDir(animation, view.Dir)];
			foreach (var (i, start) in view.PieceStartPos)
			{
				if (i >= 0 && i < restore.Count)
				{
					restore[i].XOffset = start.X;
					restore[i].YOffset = start.Y;
				}
			}
			view.PieceDrag = false;
			view.PieceStartPos = [];
			view.Inputs = [];
			var n = view.Undo.Count;
			if (n > 0)
			{
				view.Undo.RemoveAt(n - 1);
				while (view.UndoDesc.Count > Math.Min(n - 1, view.UndoDesc.Count))
					view.UndoDesc.RemoveAt(view.UndoDesc.Count - 1);
			}
			return;
		}
		if (info.PanStarted)
		{
			view.Panning = true;
			view.PanStart = info.Position;
			view.PanBaseX = view.PanX;
			view.PanBaseY = view.PanY;
		}
		if (info.Panning && view.Panning)
		{
			view.PanX = view.PanBaseX + info.Position.X - view.PanStart.X;
			view.PanY = view.PanBaseY + info.Position.Y - view.PanStart.Y;
			return;
		}
		if (info.PanReleased)
			view.Panning = false;
		if (view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return;
		if (view.Split && !animation.SingleDir && (info.Started || (info.Hover && view.InsertSprite >= 0)) && r.Dx > 1 && r.Dy > 1)
			view.Dir = Math.Min(1, info.Position.Y / (r.Dy / 2)) * 2 + Math.Min(1, info.Position.X / (r.Dx / 2));
		var dir = GaniEffectiveDir(animation, view.Dir);
		var pieces = animation.Frames[view.Frame].Dirs[dir];
		var z = view.Zoom;
		var center = view.ViewCenter(r, animation, dir);
		var cx = center.X;
		var cy = center.Y;
		RectI PieceRect(Piece piece)
		{
			var sprite = animation.ResolvePiece(piece);
			var (w, h) = GaniPieceSize(animation, piece, z);
			if (sprite is null || w == 0 || h == 0)
				return default;
			var (zoom, _, _) = GaniSpriteScale(sprite);
			var baseW = GoMath.RoundToInt(sprite.Width * zoom * z);
			var baseH = GoMath.RoundToInt(sprite.Height * zoom * z);
			var left = cx + GaniScaled(piece.XOffset, z) + (baseW - w) / 2;
			var top = cy + GaniScaled(piece.YOffset, z) + (baseH - h) / 2;
			return Rc(left, top, left + w, top + h);
		}
		if (view.SelFrame != view.Frame || view.SelDir != dir)
		{
			view.SelFrame = view.Frame;
			view.SelDir = dir;
			view.PieceSelSet = [];
		}
		if (view.PieceSel >= 0 && view.PieceSel < pieces.Count && !view.PieceSelSet.Contains(view.PieceSel))
			view.PieceSelSet = [view.PieceSel];
		void SelectInBox()
		{
			var box = Rc(Math.Min(view.BoxStart.X, view.BoxEnd.X), Math.Min(view.BoxStart.Y, view.BoxEnd.Y), Math.Max(view.BoxStart.X, view.BoxEnd.X), Math.Max(view.BoxStart.Y, view.BoxEnd.Y));
			view.PieceSelSet = [];
			var primary = -1;
			for (var i = 0; i < pieces.Count; i++)
			{
				var pieceRect = PieceRect(pieces[i]);
				if (pieceRect.IsEmpty)
					continue;
				if (new PointI(pieceRect.Min.X + pieceRect.Dx / 2, pieceRect.Min.Y + pieceRect.Dy / 2).In(box))
				{
					view.PieceSelSet.Add(i);
					if (primary < 0)
						primary = i;
				}
			}
			view.PieceSel = primary;
			if (primary >= 0)
				view.Selected = pieces[primary].SpriteIndex;
			view.Inputs = [];
		}
		int HandleHit(PointI pos)
		{
			if (view.PieceSel < 0 || view.PieceSel >= pieces.Count)
				return 0;
			var (corners, rotate, ok) = GaniPieceGeometry(animation, pieces[view.PieceSel], cx, cy, z);
			if (!ok)
				return 0;
			bool Near(PointI p) => (pos.X - p.X) * (pos.X - p.X) + (pos.Y - p.Y) * (pos.Y - p.Y) <= 36;
			if (corners.Any(Near))
				return 1;
			return rotate.Any(Near) ? 2 : 0;
		}
		if (info.Scroll.Y != 0)
		{
			var middle = new PointI(r.Dx / 2, r.Dy / 2);
			if (view.Split && !animation.SingleDir && r.Dx > 1 && r.Dy > 1)
				middle = new PointI(info.Position.X / (r.Dx / 2) * (r.Dx / 2) + r.Dx / 4, info.Position.Y / (r.Dy / 2) * (r.Dy / 2) + r.Dy / 4);
			view.ZoomStep(-Math.Sign(info.Scroll.Y), info.Position - middle);
			return;
		}
		if (info.Hover || info.Started || info.Dragging)
		{
			var pos = info.Position + r.Min;
			view.InsertX = pos.X;
			view.InsertY = pos.Y;
			view.InsertHover = info.Hover;
		}
		if (info.RightClick)
		{
			view.InsertSprite = -1;
			view.InsertFromList = false;
			view.InsertHover = false;
		}
		if (view.InsertSprite >= 0)
		{
			if (info.Started && !view.InsertFromList)
				GaniInsertPiece(animation, view, info.Position + r.Min);
			return;
		}
		if (info.Started)
		{
			var pos = info.Position + r.Min;
			var mode = HandleHit(pos);
			if (mode != 0 && view.PieceSel >= 0 && view.PieceSel < pieces.Count)
			{
				var sprite = animation.ResolvePiece(pieces[view.PieceSel]);
				var box = PieceRect(pieces[view.PieceSel]);
				if (sprite is not null && !box.IsEmpty)
				{
					GaniSnapshot(animation, view);
					var (_, sx, sy) = GaniSpriteScale(sprite);
					view.TransformMode = mode;
					view.TransformPiece = view.PieceSel;
					view.TransformSprite = sprite.Index;
					view.TransformCenter = new PointI(box.Min.X + box.Dx / 2, box.Min.Y + box.Dy / 2);
					view.TransformStart = pos;
					view.TransformAngle = Math.Atan2(pos.Y - view.TransformCenter.Y, pos.X - view.TransformCenter.X);
					view.TransformRot = sprite.Rotation;
					view.TransformXScale = sx;
					view.TransformYScale = sy;
					view.PieceDrag = false;
					view.Inputs = [];
					return;
				}
			}
			var hit = -1;
			for (var i = pieces.Count - 1; i >= 0; i--)
			{
				if (GaniPieceOpaqueAt(animation, pieces[i], pos, new PointI(cx, cy), z))
				{
					hit = i;
					break;
				}
			}
			if (hit >= 0)
			{
				if (info.Shift && view.PieceSelSet.Contains(hit))
				{
					view.PieceSelSet.Remove(hit);
					if (view.PieceSel == hit)
					{
						view.PieceSel = -1;
						foreach (var i in view.PieceSelSet)
						{
							view.PieceSel = i;
							break;
						}
					}
				}
				else
				{
					if (!info.Shift && !view.PieceSelSet.Contains(hit))
						view.PieceSelSet = [];
					view.PieceSelSet.Add(hit);
					view.PieceSel = hit;
					view.Selected = pieces[hit].SpriteIndex;
				}
				if (view.PieceSel >= 0)
				{
					GaniSnapshot(animation, view);
					view.PieceDrag = true;
					view.PieceDragStart = pos;
					view.PieceStartPos = [];
					foreach (var i in view.PieceSelSet)
					{
						if (i >= 0 && i < pieces.Count)
							view.PieceStartPos[i] = new PointI(pieces[i].XOffset, pieces[i].YOffset);
					}
					view.BoxSelecting = false;
					view.Inputs = [];
				}
				else
				{
					view.PieceDrag = false;
				}
			}
			else
			{
				if (!info.Shift)
				{
					view.PieceSelSet = [];
					view.PieceSel = -1;
				}
				view.PieceDrag = false;
				view.BoxSelecting = true;
				view.BoxStart = pos;
				view.BoxEnd = pos;
			}
		}
		if (info.Dragging)
		{
			var pos = info.Position + r.Min;
			if (view.TransformMode != 0)
			{
				if (animation.Sprites.TryGetValue(view.TransformSprite, out var sprite))
				{
					if (view.TransformMode == 2)
					{
						var angle = Math.Atan2(pos.Y - view.TransformCenter.Y, pos.X - view.TransformCenter.X);
						sprite.Rotation = view.TransformRot + (angle - view.TransformAngle) * 180 / Math.PI;
						while (sprite.Rotation < 0)
							sprite.Rotation += 360;
						while (sprite.Rotation >= 360)
							sprite.Rotation -= 360;
					}
					else
					{
						var sd = Math.Sqrt(Math.Pow(view.TransformStart.X - view.TransformCenter.X, 2) + Math.Pow(view.TransformStart.Y - view.TransformCenter.Y, 2));
						var nd = Math.Sqrt(Math.Pow(pos.X - view.TransformCenter.X, 2) + Math.Pow(pos.Y - view.TransformCenter.Y, 2));
						if (sd > 0)
						{
							var factor = Math.Max(0.05, Math.Min(20, nd / sd));
							sprite.XScale = view.TransformXScale * factor;
							sprite.YScale = view.TransformYScale * factor;
						}
					}
					GaniDirtyNow();
				}
			}
			else if (view.PieceDrag)
			{
				var dx = (int)((pos.X - view.PieceDragStart.X) / z);
				var dy = (int)((pos.Y - view.PieceDragStart.Y) / z);
				foreach (var i in view.PieceSelSet)
				{
					if (!view.PieceStartPos.TryGetValue(i, out var start) || i < 0 || i >= pieces.Count)
						continue;
					pieces[i].XOffset = start.X + dx;
					pieces[i].YOffset = start.Y + dy;
				}
				if (view.PieceSel >= 0 && view.PieceSel < pieces.Count)
				{
					var piece = pieces[view.PieceSel];
					GaniField(view, "itemPosX", piece.XOffset.ToString(CultureInfo.InvariantCulture)).SetText(piece.XOffset.ToString(CultureInfo.InvariantCulture));
					GaniField(view, "itemPosY", piece.YOffset.ToString(CultureInfo.InvariantCulture)).SetText(piece.YOffset.ToString(CultureInfo.InvariantCulture));
				}
				GaniDirtyNow();
			}
			else if (view.BoxSelecting)
			{
				view.BoxEnd = pos;
				SelectInBox();
			}
		}
		if (info.Released)
		{
			if (view.BoxSelecting)
			{
				view.BoxEnd = info.Position + r.Min;
				if (view.BoxEnd != view.BoxStart)
					SelectInBox();
				view.BoxSelecting = false;
			}
			view.PieceDrag = false;
			view.TransformMode = 0;
			view.PieceStartPos = [];
		}
		if (view.PieceSelSet.Count > 0)
		{
			var border = SelBorderColor.WithAlpha((byte)(Clamp(SelBorderOpacity, 0, 100) * 255 / 100));
			var borderWidth = Math.Max(1, SelBorderWidth);
			foreach (var i in view.PieceSelSet.ToList())
			{
				if (i < 0 || i >= pieces.Count)
					continue;
				var (corners, rotate, ok) = GaniPieceGeometry(animation, pieces[i], cx, cy, z);
				if (!ok)
					continue;
				GaniStrokePoly(c, corners, borderWidth, border);
				if (i != view.PieceSel)
					continue;
				void Handle(PointI p)
				{
					GaniFillRound(c, Rc(p.X - 6, p.Y - 6, p.X + 6, p.Y + 6), 6, GaniDark);
					GaniFillRound(c, Rc(p.X - 5, p.Y - 5, p.X + 5, p.Y + 5), 5, border);
				}
				foreach (var p in corners)
					Handle(p);
				foreach (var p in rotate)
					Handle(p);
			}
		}
		if (view.BoxSelecting)
		{
			var box = Rc(Math.Min(view.BoxStart.X, view.BoxEnd.X), Math.Min(view.BoxStart.Y, view.BoxEnd.Y), Math.Max(view.BoxStart.X, view.BoxEnd.X), Math.Max(view.BoxStart.Y, view.BoxEnd.Y));
			c.Fill(box, new Rgba(0x00, 0xff, 0x00, 0x22));
			for (var x = box.Min.X; x < box.Max.X; x += 10)
			{
				c.Fill(Rc(x, box.Min.Y, Math.Min(x + 5, box.Max.X), box.Min.Y + 1), GaniGreen);
				c.Fill(Rc(x, box.Max.Y - 1, Math.Min(x + 5, box.Max.X), box.Max.Y), GaniGreen);
			}
			for (var y = box.Min.Y; y < box.Max.Y; y += 10)
			{
				c.Fill(Rc(box.Min.X, y, box.Min.X + 1, Math.Min(y + 5, box.Max.Y)), GaniGreen);
				c.Fill(Rc(box.Max.X - 1, y, box.Max.X, Math.Min(y + 5, box.Max.Y)), GaniGreen);
			}
		}
	}
}
