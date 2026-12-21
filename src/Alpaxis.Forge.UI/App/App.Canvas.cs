using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly PointerArea _canvasArea = new();
	private readonly SliderState _zoomSlider = new();
	private LevelRenderer? _levelRenderer;

	private LevelRenderer Renderer => _levelRenderer ??= new LevelRenderer(Assets, Art, new GaniDrawer(new Alpaxis.Forge.Gani.GaniRenderer(Assets)));

	private RectI ObjectScreenRect(LevelDocument level, LevelObject item, RectI r, double zoom) => LevelDocument.ScaledRect(ObjectPixelBounds(item), zoom).Add(level.ObjectOrigin(item, r.Min, zoom));

	private void DrawObjectHighlight(UiContext c, LevelDocument level, LevelObject item, RectI canvas)
	{
		var zoom = level.Scale;
		var area = ObjectScreenRect(level, item, canvas, zoom);
		var cell = LevelDocument.Scaled(16, zoom);
		var stroke = new Rgba(255, 105, 180);
		var fill = new Rgba(255, 105, 180, 89);
		if (item.Type == LevelObjectKind.Sign)
		{
			stroke = new Rgba(255, 0, 0);
			fill = new Rgba(255, 0, 0, 64);
		}
		else if (item.Type == LevelObjectKind.Link)
		{
			stroke = new Rgba(255, 215, 0);
			fill = new Rgba(255, 215, 0, 64);
		}
		void Mark(RectI rect)
		{
			c.Fill(rect, fill);
			c.Stroke(rect, 2, stroke);
		}
		var shape = ParseNpcShape(item.Code);
		if (item.Type == LevelObjectKind.Npc && shape.Kind == 2)
		{
			for (var index = 0; index < shape.Tiles.Count; index++)
				if (shape.Tiles[index] != 0 && shape.Width > 0)
					Mark(RectI.From(0, 0, cell, cell).Add(area.Min).Add(new PointI(index % shape.Width * cell, index / shape.Width * cell)));
			return;
		}
		Mark(area);
		if (item.Type != LevelObjectKind.Link)
			return;
		var mx = (area.Min.X + area.Max.X) / 2;
		var my = (area.Min.Y + area.Max.Y) / 2;
		PointI[] points = [area.Min, new(mx, area.Min.Y), new(area.Max.X, area.Min.Y), new(area.Max.X, my), area.Max, new(mx, area.Max.Y), new(area.Min.X, area.Max.Y), new(area.Min.X, my)];
		foreach (var p in points)
		{
			var handle = RectI.From(p.X - 3, p.Y - 3, p.X + 3, p.Y + 3);
			c.Fill(handle, new Rgba(255, 255, 255));
			c.Stroke(handle, 1, stroke);
		}
	}

	private bool ObjectShown(LevelDocument level, LevelObject item) => item.Type switch
	{
		LevelObjectKind.Link => level.ShowLinks && FilterLinks,
		LevelObjectKind.Sign => level.ShowSigns && FilterSigns,
		LevelObjectKind.Baddy => level.ShowNpcs && FilterNpcs,
		LevelObjectKind.Npc => level.ShowNpcs && FilterNpcs && (VisChars || !Art.IsCharacter(item.Code)),
		_ => true,
	};

	private int ObjectIndexAt(LevelDocument level, PointI p, RectI r, double zoom)
	{
		var reach = LevelDocument.Scaled(2048, zoom);
		var past = LevelDocument.Scaled(128, zoom);
		var best = -1;
		var near = RectI.From(p.X - reach, p.Y - reach, p.X + past + 1, p.Y + past + 1);
		for (var index = level.Level.Objects.Count - 1; index >= 0; index--)
		{
			var item = level.Level.Objects[index];
			if (!ObjectShown(level, item) || !level.ObjectOrigin(item, r.Min, zoom).In(near) || !p.In(ObjectScreenRect(level, item, r, zoom)))
				continue;
			if (best < 0)
			{
				best = index;
				continue;
			}
			var rank = ObjectRank(item.Type) - ObjectRank(level.Level.Objects[best].Type);
			var area = ObjectScreenRect(level, item, r, zoom);
			var bestArea = ObjectScreenRect(level, level.Level.Objects[best], r, zoom);
			if (rank < 0 || (rank == 0 && area.Dx * area.Dy < bestArea.Dx * bestArea.Dy))
				best = index;
		}
		return best;
	}

	private (int X, int Y)? _linkResize;
	private (double X, double Y, int Width, int Height) _linkOrigin;

	private (int X, int Y)? LinkHandleAt(LevelDocument level, RectI canvas, LevelObject link, PointI absolute)
	{
		var area = ObjectScreenRect(level, link, canvas, level.Scale);
		var mx = (area.Min.X + area.Max.X) / 2;
		var my = (area.Min.Y + area.Max.Y) / 2;
		(int X, int Y, int Sx, int Sy)[] handles = [(area.Min.X, area.Min.Y, -1, -1), (mx, area.Min.Y, 0, -1), (area.Max.X, area.Min.Y, 1, -1), (area.Max.X, my, 1, 0), (area.Max.X, area.Max.Y, 1, 1), (mx, area.Max.Y, 0, 1), (area.Min.X, area.Max.Y, -1, 1), (area.Min.X, my, -1, 0)];
		foreach (var (x, y, sx, sy) in handles)
			if (Math.Abs(absolute.X - x) <= 7 && Math.Abs(absolute.Y - y) <= 7)
				return (sx, sy);
		return null;
	}

	private void ResizeLink(LevelDocument level, LevelObject link, PointI position)
	{
		var (px, py) = level.LevelPoint(position.X, position.Y);
		var (handleX, handleY) = _linkResize!.Value;
		double left = _linkOrigin.X, top = _linkOrigin.Y, right = left + _linkOrigin.Width, bottom = top + _linkOrigin.Height;
		if (handleX < 0)
			left = Math.Clamp(Math.Round(px), 0, right - 1);
		else if (handleX > 0)
			right = Math.Clamp(Math.Round(px), left + 1, level.Level.Width);
		if (handleY < 0)
			top = Math.Clamp(Math.Round(py), 0, bottom - 1);
		else if (handleY > 0)
			bottom = Math.Clamp(Math.Round(py), top + 1, level.Level.Height);
		(link.X, link.Y, link.Width, link.Height) = (left, top, (int)(right - left), (int)(bottom - top));
		level.Dirty = true;
		level.Touch();
	}

	private (double X, double Y) ObjectDragPoint(LevelDocument level, PointI p)
	{
		var (x, y) = level.LevelPoint(p.X, p.Y);
		return level.Snap ? (Math.Floor(x), Math.Floor(y)) : (x, y);
	}

	private PointerCursor LevelCanvasCursor(LevelDocument level, RectI canvas, ClickInfo info)
	{
		if (_panning || (info.Dragging && (info.Button is PointerButtons.Tertiary or PointerButtons.Secondary)))
			return PointerCursor.Grabbing;
		if (LinkPickIsDragging)
			return PointerCursor.Crosshair;
		if (level.Tool == EditTool.Terrain)
			return PointerCursor.RowResize;
		if (level.Tool != EditTool.Select)
			return PointerCursor.Default;
		if (info.Dragging && _resizingSel)
			return SelectionCursor(_resizeHandle);
		if (info.Dragging && _movingSel)
			return PointerCursor.Grabbing;
		var handle = SelectionHandleAt(level, info.Position.X, info.Position.Y);
		if (handle != 0)
			return SelectionCursor(handle);
		if (Selection.Active)
		{
			var (x1, y1, x2, y2) = Selection.Normalized();
			var (tx, ty, inside) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
			if (inside && tx >= x1 && tx <= x2 && ty >= y1 && ty <= y2)
				return PointerCursor.Move;
		}
		if (SelectedObject >= 0 && SelectedObject < level.Level.Objects.Count && level.Level.Objects[SelectedObject] is { Type: LevelObjectKind.Link } link && (_linkResize ?? LinkHandleAt(level, canvas, link, info.Position + canvas.Min)) is var (sx, sy))
			return sx != 0 && sy != 0 ? (sx == sy ? PointerCursor.ResizeNwse : PointerCursor.ResizeNesw) : sx != 0 ? PointerCursor.ColResize : PointerCursor.RowResize;
		if (ObjectIndexAt(level, info.Position + canvas.Min, canvas, level.Scale) >= 0)
			return PointerCursor.Pointer;
		return PointerCursor.Default;
	}

	private void DrawCanvas(UiContext c, RectI r, LevelDocument level)
	{
		var controls = c.Dp(31);
		var canvas = RectI.From(r.Min.X, r.Min.Y + 1, r.Max.X, r.Max.Y - controls);
		CanvasRect = canvas;
		c.MarkRect("canvas", canvas);
		if (level.CenterPending)
		{
			level.CenterView(canvas.Dx, canvas.Dy);
			level.CenterPending = false;
		}
		var bypass = PlayMode && PlayBypass && ReferenceEquals(level, PlayingLevel);
		var savedPan = (level.PanX, level.PanY);
		if (bypass)
		{
			StepPlay(c, level);
			level.PanX = canvas.Dx / 2 - LevelDocument.Scaled((int)PlayX, level.Scale);
			level.PanY = canvas.Dy / 2 - LevelDocument.Scaled((int)PlayY, level.Scale);
		}
		try
		{
			DrawCanvasBody(c, r, canvas, level, bypass);
		}
		finally
		{
			if (bypass)
				(level.PanX, level.PanY) = savedPan;
		}
	}

	private void DrawCanvasBody(UiContext c, RectI r, RectI canvas, LevelDocument level, bool bypass)
	{
		c.Fill(canvas, VoidColor);
		var info = _canvasArea.Update(c.Frame, canvas);
		var raw = info;
		if (info.Hover)
		{
			var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
			HoverTileX = tx;
			HoverTileY = ty;
			HoverTileOk = ok;
			if (StampArmed)
				PaletteDragPos = info.Position + canvas.Min;
		}
		if (info.Scroll.Y != 0)
			level.ZoomAt(-Math.Sign(info.Scroll.Y), info.Position.X, info.Position.Y);
		var cancelled = info.RightClick && (StampArmed || PendingBuiltin != "");
		if (cancelled)
		{
			StampArmed = false;
			PendingBuiltin = "";
			_status = "Placement cancelled";
			info.RightClick = false;
		}
		if (info.Started)
			_placedPress = false;
		if (info.PanStarted)
		{
			var pan = info.Button != PointerButtons.Secondary;
			if (!pan && !cancelled && !LinkPickIsOwnedBy(Active))
				pan = RightPressLevel(level, canvas, info);
			if (pan)
			{
				_panning = true;
				_panStart = info.Position;
				_panBaseX = level.PanX;
				_panBaseY = level.PanY;
			}
		}
		if (info.Panning && _panning)
		{
			level.PanX = _panBaseX + info.Position.X - _panStart.X;
			level.PanY = _panBaseY + info.Position.Y - _panStart.Y;
		}
		if (info.PanReleased)
		{
			_panning = false;
			if (_floatEd is not null)
				_movingSel = false;
		}
		if (LinkPickIsOwnedBy(Active))
		{
			HandleLinkPickCanvas(level, canvas, info);
			info = default;
		}
		if (level.Tool == EditTool.Terrain && info.Button != PointerButtons.Tertiary)
		{
			TerrainInput(level, info);
			info = default;
		}
		HandlePointer(c, level, canvas, ref info);
		DrawCanvasLayers(c, r, canvas, level, bypass, raw);
	}

	private void HandlePointer(UiContext c, LevelDocument level, RectI canvas, ref ClickInfo info)
	{
		if ((info.Pressed || info.Started) && !_placedPress)
		{
			c.Frame.Focus(this);
			var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
			if (ok)
			{
				HoverTileX = tx;
				HoverTileY = ty;
				_canvasConsumed = false;
				if (StampArmed && (level.Tool != EditTool.Select || (level.Tileset is not null && !GrabsSelection(level, info.Position, tx, ty) && ObjectIndexAt(level, info.Position + canvas.Min, canvas, level.Scale) < 0)))
				{
					if (level.Tool == EditTool.Select)
					{
						StartFloatingStamp(level, tx, ty);
					}
					else
					{
						level.Snapshot();
						level.Paint(tx, ty, level.Selected);
						_painting = true;
						_stamping = true;
						_lastPaintX = tx;
						_lastPaintY = ty;
						_status = string.Create(CultureInfo.InvariantCulture, $"Placed {level.BrushW}x{level.BrushH} tiles");
					}
					_canvasConsumed = true;
					_placedPress = true;
				}
				else if (PendingBuiltin != "")
				{
					PlaceBuiltin(level, PendingBuiltin, tx, ty);
					PendingBuiltin = "";
					_canvasConsumed = true;
					_placedPress = true;
				}
				else if (level.Tool == EditTool.Select && info.Started)
				{
					SelectPress(c, level, canvas, info, tx, ty);
				}
				if (!_canvasConsumed)
					ToolPress(level, info, tx, ty);
			}
		}
		ObjectDrag_(c, level, canvas, info);
		if (_linkResize is not null)
		{
			if ((info.Dragging || info.Pressed) && SelectedObject >= 0 && SelectedObject < level.Level.Objects.Count)
				ResizeLink(level, level.Level.Objects[SelectedObject], info.Position);
			if (info.Released)
				_linkResize = null;
		}
		if (info.Released && _objDragActive)
		{
			if (_objDragMoved)
				_status = "Moved objects";
			_objDragActive = false;
			_objDragStart = [];
		}
		if (info.Dragging && info.Button == PointerButtons.Tertiary)
		{
			level.PanX += info.DragDelta.X;
			level.PanY += info.DragDelta.Y;
		}
		if (info.Dragging && _painting)
		{
			var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
			if (ok)
			{
				var tool = _stamping ? EditTool.Draw : level.Tool;
				if (tool == EditTool.Draw && (tx != _lastPaintX || ty != _lastPaintY))
				{
					level.Paint(tx, ty, level.Selected);
					_lastPaintX = tx;
					_lastPaintY = ty;
				}
				else if (tool == EditTool.Eraser && (tx != _lastPaintX || ty != _lastPaintY))
				{
					level.Erase(tx, ty);
					_lastPaintX = tx;
					_lastPaintY = ty;
				}
			}
		}
		if (info.Released)
		{
			_painting = false;
			_stamping = false;
			_selecting = false;
			_pendingSel = false;
			if (_movingSel)
			{
				if (_floatEd is null)
					FinalizeSelectionMove(level);
				_movingSel = false;
			}
			if (_resizingSel)
			{
				if (_floatEd is null)
				{
					FinalizeSelectionResize(level);
				}
				else
				{
					var (tiles, width) = SelectionTiles();
					_moveTiles = tiles;
					_moveW = width;
					_moveH = tiles.Length / width;
					_resizeOrig = null;
				}
				_resizingSel = false;
			}
		}
		if (info.Clicked && !info.Pressed && _pasteActive)
		{
			var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
			if (ok)
				CommitPaste(level, tx, ty);
			_canvasConsumed = true;
		}
		if (info.Clicked && !info.Pressed)
		{
			if (!_canvasConsumed)
			{
				var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
				if (ok)
				{
					switch (level.Tool)
					{
						case EditTool.Draw:
							level.Snapshot();
							level.Paint(tx, ty, level.Selected);
							break;
						case EditTool.Eraser:
							level.Snapshot();
							level.Erase(tx, ty);
							break;
						case EditTool.Fill:
							level.Snapshot();
							level.Fill(tx, ty, level.Selected);
							break;
					}
				}
			}
			_canvasConsumed = false;
		}
		if (info.Double)
		{
			var index = ObjectIndexAt(level, info.Position + canvas.Min, canvas, level.Scale);
			if (index >= 0)
			{
				_objDragActive = false;
				_objDragStart = [];
				_selecting = false;
				_pendingSel = false;
				SelectedObject = index;
				SelectedObjects.Clear();
				SelectedObjects.Add(index);
				if (level.Level.Objects[index].Type == LevelObjectKind.Npc)
					OpenNpcEditor(Docs[Active], index);
				else
					OpenObjectEditorAt(level, index);
			}
			else
			{
				var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
				if (ok && !_canvasConsumed && !OpenNpcScriptAt(level, tx, ty))
					OpenObjectEditor(level, tx, ty);
			}
		}
		if (info.Dragging && level.Tool == EditTool.Select && _pendingSel)
		{
			var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
			if (ok)
			{
				var dx = Math.Abs(info.Position.X - _pendingMouse.X);
				var dy = Math.Abs(info.Position.Y - _pendingMouse.Y);
				if (tx != _pendingSelX || ty != _pendingSelY || dx + dy >= 4)
				{
					level.Snapshot();
					_pendingSel = false;
					Selection = new TileSelection { Active = true, X1 = _pendingSelX, Y1 = _pendingSelY, X2 = tx, Y2 = ty };
				}
			}
		}
		if ((info.Dragging || (info.Panning && _movingSel)) && level.Tool == EditTool.Select && Selection.Active && !_pendingSel)
			DragSelection(level, info);
	}

	private void DragSelection(LevelDocument level, ClickInfo info)
	{
		var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
		if (!ok)
			return;
		if (_resizingSel)
		{
			var dx = tx - _resizeStartTX;
			var dy = ty - _resizeStartTY;
			var x1 = Math.Min(_resizeSelX1, _resizeSelX2);
			var y1 = Math.Min(_resizeSelY1, _resizeSelY2);
			var x2 = Math.Max(_resizeSelX1, _resizeSelX2);
			var y2 = Math.Max(_resizeSelY1, _resizeSelY2);
			if ((_resizeHandle & 4) != 0)
				y1 = Math.Min(_resizeSelY1, _resizeSelY2) + dy;
			if ((_resizeHandle & 8) != 0)
				y2 = Math.Max(_resizeSelY1, _resizeSelY2) + dy;
			if ((_resizeHandle & 1) != 0)
				x1 = Math.Min(_resizeSelX1, _resizeSelX2) + dx;
			if ((_resizeHandle & 2) != 0)
				x2 = Math.Max(_resizeSelX1, _resizeSelX2) + dx;
			Selection = new TileSelection { Active = true, X1 = Math.Min(x1, x2), Y1 = Math.Min(y1, y2), X2 = Math.Max(x1, x2), Y2 = Math.Max(y1, y2) };
		}
		else if (_movingSel)
		{
			var dx = tx - _moveStartX;
			var dy = ty - _moveStartY;
			Selection = Selection with { X1 = _moveSelX1 + dx, Y1 = _moveSelY1 + dy, X2 = _moveSelX2 + dx, Y2 = _moveSelY2 + dy };
		}
		else if (_floatEd is null)
		{
			Selection = Selection with { X2 = tx, Y2 = ty };
		}
	}

	private void SelectPress(UiContext c, LevelDocument level, RectI canvas, ClickInfo info, int tx, int ty)
	{
		var absolute = info.Position + canvas.Min;
		if (SelectedObject >= 0 && SelectedObject < level.Level.Objects.Count && level.Level.Objects[SelectedObject] is { Type: LevelObjectKind.Link } link && LinkHandleAt(level, canvas, link, absolute) is { } handle)
		{
			level.Snapshot();
			_linkResize = handle;
			_linkOrigin = (link.X, link.Y, link.Width, link.Height);
			_canvasConsumed = true;
			_placedPress = true;
			return;
		}
		var index = ObjectIndexAt(level, absolute, canvas, level.Scale);
		if (index < 0)
		{
			SelectedObject = -1;
			SelectedObjects.Clear();
			return;
		}
		var kept = true;
		if (info.Shift || info.Ctrl)
		{
			if (SelectedObjects.Contains(index))
			{
				SelectedObjects.Remove(index);
				kept = false;
				if (SelectedObject == index)
					SelectedObject = -1;
			}
			else
			{
				SelectedObjects.Add(index);
			}
		}
		else if (!SelectedObjects.Contains(index))
		{
			SelectedObjects.Clear();
			SelectedObjects.Add(index);
		}
		if (kept)
		{
			SelectedObjects.Add(index);
			SelectedObject = index;
			_objDragActive = true;
			_objDragAnchor = index;
			_objDragMoved = false;
			var (rawX, rawY) = ObjectDragPoint(level, info.Position);
			_objDragPress = absolute;
			var item = level.Level.Objects[index];
			_objDragOff = (rawX - item.X, rawY - item.Y);
			_objDragStart = [];
			foreach (var selected in SelectedObjects)
				if (selected >= 0 && selected < level.Level.Objects.Count)
					_objDragStart[selected] = (level.Level.Objects[selected].X, level.Level.Objects[selected].Y);
		}
		Selection = default;
		_canvasConsumed = true;
		_placedPress = true;
		_status = "Selected object";
	}

	private void ToolPress(LevelDocument level, ClickInfo info, int tx, int ty)
	{
		switch (level.Tool)
		{
			case EditTool.Draw:
				if (!_painting)
				{
					level.Snapshot();
					_painting = true;
					_lastPaintX = -999;
					_lastPaintY = -999;
				}
				if (tx != _lastPaintX || ty != _lastPaintY)
				{
					level.Paint(tx, ty, level.Selected);
					_lastPaintX = tx;
					_lastPaintY = ty;
				}
				break;
			case EditTool.Eraser:
				if (!_painting)
				{
					level.Snapshot();
					_painting = true;
					_lastPaintX = -999;
					_lastPaintY = -999;
				}
				if (tx != _lastPaintX || ty != _lastPaintY)
				{
					level.Erase(tx, ty);
					_lastPaintX = tx;
					_lastPaintY = ty;
				}
				break;
			case EditTool.Select:
				SelectToolPress(level, info, tx, ty);
				break;
			case EditTool.Fill:
				if (!_painting)
				{
					level.Snapshot();
					_painting = true;
					level.Fill(tx, ty, level.Selected);
				}
				break;
		}
	}

	private void SelectToolPress(LevelDocument level, ClickInfo info, int tx, int ty)
	{
		if (_selecting)
		{
			if (!_movingSel && !_resizingSel)
				Selection = Selection with { X2 = tx, Y2 = ty };
			return;
		}
		var handle = SelectionHandleAt(level, info.Position.X, info.Position.Y);
		if (handle != 0)
		{
			_selecting = true;
			_resizingSel = true;
			_resizeHandle = handle;
			_resizeStartTX = tx;
			_resizeStartTY = ty;
			_resizeSelX1 = Selection.X1;
			_resizeSelY1 = Selection.Y1;
			_resizeSelX2 = Selection.X2;
			_resizeSelY2 = Selection.Y2;
			if (_floatEd is null)
				CaptureMoveTiles(level);
			_resizeOrig = _moveTiles is null ? null : [.. _moveTiles];
			_resizeOW = _moveW;
			_resizeOH = _moveH;
			_canvasConsumed = true;
			return;
		}
		var (x1, y1, x2, y2) = Selection.Normalized();
		if (Selection.Active && tx >= x1 && tx <= x2 && ty >= y1 && ty <= y2)
		{
			_selecting = true;
			_movingSel = true;
			_moveStartX = tx;
			_moveStartY = ty;
			_moveSelX1 = Selection.X1;
			_moveSelY1 = Selection.Y1;
			_moveSelX2 = Selection.X2;
			_moveSelY2 = Selection.Y2;
			if (_floatEd is null)
				CaptureMoveTiles(level);
			_canvasConsumed = true;
			return;
		}
		CommitFloatingStamp();
		_selecting = true;
		_pendingSel = true;
		_pendingSelX = tx;
		_pendingSelY = ty;
		_pendingMouse = info.Position;
		Selection = default;
		_moveTiles = null;
		_resizeOrig = null;
	}

	private void ObjectDrag_(UiContext c, LevelDocument level, RectI canvas, ClickInfo info)
	{
		var moved = info.Position + canvas.Min - _objDragPress;
		if (!((info.Dragging || info.Pressed) && _objDragActive && _objDragStart.Count > 0 && (_objDragMoved || Math.Abs(moved.X) + Math.Abs(moved.Y) >= c.Dp(4))))
			return;
		var anchor = _objDragStart[_objDragAnchor];
		var (rawX, rawY) = ObjectDragPoint(level, info.Position);
		var nx = rawX - _objDragOff.X;
		var ny = rawY - _objDragOff.Y;
		if (level.Snap)
		{
			nx = Math.Round(nx, MidpointRounding.AwayFromZero);
			ny = Math.Round(ny, MidpointRounding.AwayFromZero);
		}
		var dx = nx - anchor.X;
		var dy = ny - anchor.Y;
		double minX = anchor.X, maxX = anchor.X, minY = anchor.Y, maxY = anchor.Y;
		foreach (var start in _objDragStart.Values)
		{
			minX = Math.Min(minX, start.X);
			maxX = Math.Max(maxX, start.X);
			minY = Math.Min(minY, start.Y);
			maxY = Math.Max(maxY, start.Y);
		}
		dx = Math.Max(-minX, Math.Min(level.Level.Width - 1 - maxX, dx));
		dy = Math.Max(-minY, Math.Min(level.Level.Height - 1 - maxY, dy));
		if (dx == 0 && dy == 0)
			return;
		if (!_objDragMoved)
		{
			level.Snapshot();
			_objDragMoved = true;
		}
		foreach (var (index, start) in _objDragStart)
		{
			if (index >= 0 && index < level.Level.Objects.Count)
			{
				level.Level.Objects[index].X = start.X + dx;
				level.Level.Objects[index].Y = start.Y + dy;
			}
		}
		level.Dirty = true;
		level.Touch();
	}

	private void DrawCanvasLayers(UiContext c, RectI r, RectI canvas, LevelDocument level, bool bypass, ClickInfo info)
	{
		if (level.Tool != EditTool.Select || true)
			c.Frame.SetCursor(canvas, LevelCanvasCursor(level, canvas, info));
		var selection = Selection.Active ? Selection : default;
		var option = new RenderOptions
		{
			ShowGrid = level.ShowGrid,
			ShowLinks = level.ShowLinks,
			ShowSigns = level.ShowSigns,
			ShowNpcs = level.ShowNpcs,
			Fade = level.Fade,
			HoverX = HoverTileX,
			HoverY = HoverTileY,
			ShowHover = HoverTileOk && level.Tool != EditTool.Select,
			Selection = selection,
			SelectionHandles = level.Tool == EditTool.Select || _pasteActive,
			Void = VoidColor,
			Smooth = false,
			ShowPlaceholders = ShowPlaceholders,
			GifAnimations = GifAnimations,
			GifTime = (c.Frame.Now - DateTime.UnixEpoch).TotalSeconds,
			HideCharacters = !VisChars,
			NickSize = NickFontSize,
			ChatSize = ChatFontSize,
			BelowSelection = () => DrawSelectionTiles(c, canvas, level),
		};
		Renderer.Render(c, canvas, level, option);
		if (bypass)
		{
			_playArea = canvas;
			c.WithClip(canvas, () =>
			{
				DrawPlayPlayer(c, canvas, level, level.Scale);
				DrawPlayEffects(c, canvas, level, level.Scale);
				DrawPlayStatus(c, canvas, level, level.Scale);
			});
		}
		var selected = new HashSet<int>(SelectedObjects);
		if (selected.Count == 0 && SelectedObject >= 0)
			selected.Add(SelectedObject);
		c.WithClip(canvas, () =>
		{
			foreach (var index in selected)
				if (index >= 0 && index < level.Level.Objects.Count)
					DrawObjectHighlight(c, level, level.Level.Objects[index], canvas);
		});
		if (PendingBuiltin != "" && HoverTileOk && PendingObject(PendingBuiltin, HoverTileX, HoverTileY) is { } pending)
		{
			c.WithClip(canvas, () => c.WithOpacity(0.6, () => Renderer.DrawObject(c, level.ObjectOrigin(pending, canvas.Min, level.Scale), pending, level.Scale, new RenderOptions { ShowLinks = true, ShowSigns = true, ShowNpcs = true, ShowPlaceholders = true, NickSize = NickFontSize, ChatSize = ChatFontSize })));
		}
		if (LinkPickIsDragging && LinkPickIsOwnedBy(Active))
			c.WithClip(canvas, () => DrawLinkDrag(c, canvas, level));
		if (_pasteActive && _clipboard is { } clip && level.Tileset is not null)
		{
			var px = HoverTileX;
			var py = HoverTileY;
			var zoom = level.Scale;
			c.WithClip(canvas, () =>
			{
				var origin = canvas.Min + new PointI(level.PanX, level.PanY);
				DrawTiles(c, level, clip.Layers[0], clip.Width, px, py, origin);
				var at = origin + level.SurfacePoint(px, py, px + 0.5, py + 0.5);
				c.Stroke(RectI.From(at.X, at.Y, at.X + clip.Width * LevelDocument.Scaled(16, zoom), at.Y + clip.Height * LevelDocument.Scaled(16, zoom)), Math.Max(1, (int)(zoom / 2)), new Rgba(0, 255, 0, 220));
			});
		}
		DrawCanvasButtons(c, canvas, level);
		DrawCanvasControls(c, RectI.From(r.Min.X, canvas.Max.Y, r.Max.X, r.Max.Y), level);
	}

	private void DrawCanvasButtons(UiContext c, RectI canvas, LevelDocument level)
	{
		var size = c.Dp(34);
		var ox = canvas.Min.X + 4;
		var oy = canvas.Min.Y + 4;
		if (c.Button(Bs("canvasGrid"), RectI.From(ox, oy, ox + size, oy + size), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted("th", 32, IconWhite), IconSize = 16, Tooltip = LevelTip("Toggle Grid", "toggleGrid") }))
			level.ShowGrid = !level.ShowGrid;
		ox += size + 4;
		if (c.Button(Bs("canvasCenter"), RectI.From(ox, oy, ox + size, oy + size), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted("crosshairs", 32, IconWhite), IconSize = 16, Tooltip = LevelTip("Center View", "centerView") }))
			level.CenterView(canvas.Dx, canvas.Dy);
		ox += size + 4;
		if (c.Button(Bs("canvasSnap"), RectI.From(ox, oy, ox + size, oy + size), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted("magnet", 32, IconWhite), IconSize = 16, Active = level.Snap, ActiveFill = new Rgba(0x88, 0x88, 0x88), Tooltip = LevelTip("Snap to Grid", "snapGrid") }))
			level.Snap = !level.Snap;
		DrawTerrainControls(c, canvas, level);
		if (level.TilesetType == 5 || (level.GMap is { HasTerrain: true }))
		{
			ox += size + 4;
			var rect = RectI.From(ox, oy, ox + size, oy + size);
			c.MarkRect("canvasTerrain", rect);
			if (c.Button(Bs("canvasTerrain"), rect, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted("mountain", 32, IconWhite), IconSize = 16, Active = level.Tool == EditTool.Terrain, ActiveFill = new Rgba(0x88, 0x88, 0x88), Tooltip = "Terrain Height Controls" }))
				level.Tool = level.Tool == EditTool.Terrain ? EditTool.Select : EditTool.Terrain;
		}
		else if (level.Tool == EditTool.Terrain)
		{
			level.Tool = EditTool.Select;
		}
	}

	private void DrawCanvasControls(UiContext c, RectI r, LevelDocument level)
	{
		c.MarkRect("level.controls", r);
		c.Fill(r, c.Th.PanelHeader);
		c.Fill(RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 1), c.Th.PanelDark);
		var y = r.Min.Y + 7;
		void Label(int x, string text) => c.Text(RectI.From(r.Min.X + x, y, r.Min.X + x + 90, y + 18), text, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		void NumberBox(string id, int x, Func<int> get, Action<int> set, int min, int max)
		{
			var box = RectI.From(r.Min.X + x, y, r.Min.X + x + 29, y + 18);
			c.MarkRect("level.control:" + id, box);
			c.Sunken(box, c.Th.Panel, c.Th.BorderLight, c.Th.Border);
			c.TextMid(box, get().ToString(CultureInfo.InvariantCulture), c.Metrics.BodySize, c.Th.Text, TextAlign.Center);
			var info = Area(id).Update(c.Frame, box, PointerCursor.Pointer);
			if (info.Clicked)
			{
				var next = get() + 1;
				set(next > max ? min : next);
			}
			else if (info.Hover)
			{
				c.Stroke(box, 1, c.Th.BorderHover);
			}
			var up = RectI.From(r.Min.X + x + 37, r.Min.Y + 5, r.Min.X + x + 67, r.Min.Y + 27);
			var down = RectI.From(r.Min.X + x + 75, r.Min.Y + 5, r.Min.X + x + 105, r.Min.Y + 27);
			c.MarkRect("level.control:" + id + "Up", up);
			c.MarkRect("level.control:" + id + "Down", down);
			if (c.Button(Bs(id + "Up"), up, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("chevron-up", IconWhite), IconSize = 16 }))
				set(Math.Min(max, get() + 1));
			if (c.Button(Bs(id + "Down"), down, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("chevron-down", IconWhite), IconSize = 16 }))
				set(Math.Max(min, get() - 1));
		}
		Label(8, "Width:");
		NumberBox("brushW", 53, () => level.BrushW, value => level.BrushW = value, 1, 64);
		Label(160, "Height:");
		NumberBox("brushH", 226, () => level.BrushH, value => level.BrushH = value, 1, 64);
		var zoomRect = RectI.From(r.Min.X + 367, r.Min.Y + 12, r.Min.X + 496, r.Min.Y + 20);
		c.MarkRect("level.control:zoom", zoomRect);
		var zoom = c.Slider(_zoomSlider, zoomRect, LevelDocument.ZoomIndex(level.Scale), 0, LevelDocument.Zooms.Count - 1);
		level.Zoom = LevelDocument.Zooms[(int)Math.Round(zoom, MidpointRounding.AwayFromZero)];
		c.MarkRect("level.control:zoomLabel", RectI.From(r.Min.X + 505, y, r.Min.X + 520, y + 18));
		c.TextMid(RectI.From(r.Min.X + 505, y, r.Min.X + 560, y + 18), FormatZoom(level.Zoom) + "x", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
	}

	private void DrawStatusBar(UiContext c, RectI r, LevelDocument level)
	{
		c.MarkRect("statusbar", r);
		c.Fill(r, c.Th.PanelHeader);
		c.Fill(RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 1), c.Th.PanelDark);
		string[] parts =
		[
			"Mouse: " + string.Create(CultureInfo.InvariantCulture, $"{HoverTileX}, {HoverTileY}"),
			"Tile: " + level.Selected.ToString(CultureInfo.InvariantCulture),
			"Selection: " + SelectionText(Selection),
			"Zoom: " + GoNumber.FormatG(level.Scale * 100) + "%",
		];
		var x = r.Min.X + 8;
		var size = c.Metrics.BodySize;
		for (var index = 0; index < parts.Length; index++)
		{
			var width = c.Measure(parts[index], size, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + 16;
			c.MarkRect("status.part:" + index.ToString(CultureInfo.InvariantCulture), RectI.From(x, r.Min.Y + 3, x + width - 16, r.Min.Y + 21));
			c.TextMid(RectI.From(x, r.Min.Y, x + width, r.Max.Y), parts[index], size, c.Th.Text, TextAlign.Start);
			x += width;
		}
		if (_status != "")
			c.TextMid(RectI.From(x, r.Min.Y, r.Max.X - 8, r.Max.Y), _status, size, c.Th.TextDim, TextAlign.End);
	}
}
