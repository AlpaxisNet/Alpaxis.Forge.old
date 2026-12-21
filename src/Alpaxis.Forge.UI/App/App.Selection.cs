using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Tiles that were copied.</summary>
	/// <param name="Width">Width in tiles.</param>
	/// <param name="Height">Height in tiles.</param>
	/// <param name="Layer">The layer they came from.</param>
	/// <param name="Layers">The tiles, row by row.</param>
	public sealed record TileClip(int Width, int Height, int Layer, List<int[]> Layers);

	/// <summary>The tile selection.</summary>
	public TileSelection Selection { get; set; }

	/// <summary>The selected object, or -1.</summary>
	public int SelectedObject { get; set; } = -1;

	/// <summary>The selected objects.</summary>
	public HashSet<int> SelectedObjects { get; } = [];

	/// <summary>The object waiting to be placed with a click.</summary>
	public string PendingBuiltin { get; set; } = "";

	/// <summary>The object cloned for placement.</summary>
	public LevelObject? PendingClone { get; set; }

	/// <summary>The tile under the pointer, horizontally.</summary>
	public int HoverTileX { get; set; }

	/// <summary>The tile under the pointer, vertically.</summary>
	public int HoverTileY { get; set; }

	/// <summary>Whether the pointer is over a tile of the level.</summary>
	public bool HoverTileOk { get; set; }

	private bool _painting;
	private bool _stamping;
	private bool _panning;
	private bool _placedPress;
	private bool _selecting;
	private bool _pendingSel;
	private bool _movingSel;
	private bool _resizingSel;
	private bool _canvasConsumed;
	private bool _pasteActive;
	private PointI _panStart;
	private int _panBaseX;
	private int _panBaseY;
	private int _pendingSelX;
	private int _pendingSelY;
	private PointI _pendingMouse;
	private int _moveStartX;
	private int _moveStartY;
	private int _moveSelX1;
	private int _moveSelY1;
	private int _moveSelX2;
	private int _moveSelY2;
	private int[]? _moveTiles;
	private int _moveW;
	private int _moveH;
	private int _resizeHandle;
	private int _resizeStartTX;
	private int _resizeStartTY;
	private int _resizeSelX1;
	private int _resizeSelY1;
	private int _resizeSelX2;
	private int _resizeSelY2;
	private int[]? _resizeOrig;
	private int _resizeOW;
	private int _resizeOH;
	private int _lastPaintX;
	private int _lastPaintY;
	private LevelDocument? _floatEd;
	private TileClip? _clipboard;
	private List<LevelObject> _objClipboard = [];
	private double _objClipOX;
	private double _objClipOY;
	private bool _objDragActive;
	private int _objDragAnchor;
	private (double X, double Y) _objDragOff;
	private Dictionary<int, (double X, double Y)> _objDragStart = [];
	private bool _objDragMoved;
	private PointI _objDragPress;

	private static string SelectionText(TileSelection selection)
	{
		if (!selection.Active)
			return "(0, 0) -> (0, 0) = (0, 0)";
		var (x1, y1, x2, y2) = selection.Normalized();
		return string.Create(CultureInfo.InvariantCulture, $"({x1}, {y1}) -> ({x2}, {y2}) = ({x2 - x1 + 1}, {y2 - y1 + 1})");
	}

	private void DrawTiles(UiContext c, LevelDocument level, int[] tiles, int width, int x, int y, PointI origin)
	{
		var cell = LevelDocument.Scaled(16, level.Scale);
		for (var index = 0; index < tiles.Length; index++)
		{
			if (tiles[index] < 0)
				continue;
			double tx = x + index % width;
			double ty = y + index / width;
			var point = origin + level.SurfacePoint(tx, ty, tx + 0.5, ty + 0.5);
			c.DrawSubImage(level.Tileset, level.TileRect(tiles[index]), RectI.From(point.X, point.Y, point.X + cell, point.Y + cell), true);
		}
	}

	private int[] StampTiles(LevelDocument level)
	{
		var columns = level.TileColumns();
		var tiles = new List<int>(PaletteSel.Dx * PaletteSel.Dy);
		for (var y = 0; y < PaletteSel.Dy; y++)
			for (var x = 0; x < PaletteSel.Dx; x++)
				tiles.Add(level.Selected + x + y * columns);
		return [.. tiles];
	}

	private void StartFloatingStamp(LevelDocument level, int tileX, int tileY) => FloatTiles(level, StampTiles(level), PaletteSel.Dx, tileX, tileY);

	private void FloatTiles(LevelDocument level, int[] tiles, int width, int tileX, int tileY)
	{
		CommitFloatingStamp();
		_moveTiles = tiles;
		_moveW = width;
		_moveH = tiles.Length / width;
		_resizeOrig = null;
		Selection = new TileSelection { Active = true, X1 = tileX, Y1 = tileY, X2 = tileX + _moveW - 1, Y2 = tileY + _moveH - 1 };
		_floatEd = level;
		StampArmed = false;
		_pasteActive = false;
		_status = string.Create(CultureInfo.InvariantCulture, $"Placing {_moveW}x{_moveH} tiles - drag to move, click outside to apply");
	}

	private void CommitFloatingStamp()
	{
		var level = _floatEd;
		if (level is null || !Selection.Active || _moveTiles is null)
		{
			_floatEd = null;
			return;
		}
		var (x1, y1, _, _) = Selection.Normalized();
		level.Snapshot();
		for (var index = 0; index < _moveTiles.Length; index++)
		{
			var x = x1 + index % _moveW;
			var y = y1 + index / _moveW;
			if (_moveTiles[index] >= 0 && x >= 0 && y >= 0 && x < level.Level.Width && y < level.Level.Height)
				level.PlaceTile(x, y, _moveTiles[index]);
		}
		level.Dirty = true;
		level.Touch();
		CancelFloatingStamp();
		_status = "Placed tiles";
	}

	private void ResetLevelSelection()
	{
		CommitFloatingStamp();
		Selection = default;
		SelectedObject = -1;
		SelectedObjects.Clear();
		_moveTiles = null;
		_resizeOrig = null;
		_selecting = _pendingSel = _movingSel = _resizingSel = _pasteActive = _objDragActive = false;
	}

	private void CancelFloatingStamp()
	{
		_floatEd = null;
		_moveTiles = null;
		_resizeOrig = null;
		Selection = default;
		_movingSel = false;
		_resizingSel = false;
	}

	/// <summary>Draws the armed or dragged palette selection at the pointer, over the level canvas.</summary>
	private void DrawPaletteGhost(UiContext c, RectI window)
	{
		var canvas = CanvasRect;
		if (!(StampArmed || (PaletteDragFrom && PaletteDragMoved)) || PaletteSel.IsEmpty || !PaletteDragPos.In(canvas.Intersect(window)))
			return;
		var level = ActiveLevel();
		if (level?.Tileset is null)
			return;
		var at = PaletteDragPos - canvas.Min;
		var (tileX, tileY, _) = level.SelectedTileCoords(at.X, at.Y);
		c.WithClip(canvas, () => c.WithOpacity(0.7, () => DrawTiles(c, level, StampTiles(level), PaletteSel.Dx, tileX, tileY, canvas.Min + new PointI(level.PanX, level.PanY))));
	}

	private void DrawSelectionTiles(UiContext c, RectI canvas, LevelDocument level)
	{
		if (!Selection.Active || _moveTiles is null || level.Tileset is null || (!ReferenceEquals(_floatEd, level) && !_movingSel && !_resizingSel))
			return;
		var (x1, y1, _, _) = Selection.Normalized();
		var opacity = ReferenceEquals(_floatEd, level) ? 1.0 : 0.7;
		var (tiles, width) = SelectionTiles();
		c.WithOpacity(opacity, () => DrawTiles(c, level, tiles, width, x1, y1, canvas.Min + new PointI(level.PanX, level.PanY)));
	}

	private (int[] Tiles, int Width) SelectionTiles()
	{
		if (!_resizingSel || _resizeOrig is null)
			return (_moveTiles ?? [], _moveW);
		var (x1, y1, x2, y2) = Selection.Normalized();
		var width = x2 - x1 + 1;
		var tiles = new int[width * (y2 - y1 + 1)];
		for (var index = 0; index < tiles.Length; index++)
			tiles[index] = _resizeOrig[index / width % _resizeOH * _resizeOW + index % width % _resizeOW];
		return (tiles, width);
	}

	/// <summary>Deletes the selected objects, or clears the selected tiles.</summary>
	public void DeleteSelection()
	{
		var level = ActiveLevel();
		if (level is null)
			return;
		if (_floatEd is not null)
		{
			CancelFloatingStamp();
			return;
		}
		var indices = SelectedObjectIndices();
		if (indices.Count > 0)
		{
			level.Snapshot();
			foreach (var index in indices.OrderByDescending(index => index))
				if (index >= 0 && index < level.Level.Objects.Count)
					level.Level.Objects.RemoveAt(index);
			level.Dirty = true;
			level.Touch();
			SelectedObject = -1;
			SelectedObjects.Clear();
			_status = "Deleted objects";
			return;
		}
		if (!Selection.Active)
			return;
		level.Snapshot();
		var (x1, y1, x2, y2) = Selection.Normalized();
		var fill = Math.Max(0, level.Primary);
		for (var y = y1; y <= y2; y++)
			for (var x = x1; x <= x2; x++)
				level.ClearTile(x, y, fill);
		level.Dirty = true;
		level.Touch();
		_status = "Deleted selection";
	}

	/// <summary>Copies the selected objects or tiles, and removes them when cutting.</summary>
	public void CopySelection(bool cut)
	{
		var level = ActiveLevel();
		if (level is null)
			return;
		var indices = SelectedObjectIndices();
		if (indices.Count > 0)
		{
			var minX = double.PositiveInfinity;
			var minY = double.PositiveInfinity;
			_objClipboard = [];
			foreach (var index in indices)
			{
				if (index < 0 || index >= level.Level.Objects.Count)
					continue;
				var item = level.Level.Objects[index];
				minX = Math.Min(minX, item.X);
				minY = Math.Min(minY, item.Y);
				_objClipboard.Add(item.Clone());
			}
			if (_objClipboard.Count == 0)
				return;
			_clipboard = null;
			_objClipOX = minX;
			_objClipOY = minY;
			if (cut)
			{
				level.Snapshot();
				foreach (var index in indices.OrderByDescending(index => index))
					if (index >= 0 && index < level.Level.Objects.Count)
						level.Level.Objects.RemoveAt(index);
				level.Dirty = true;
				level.Touch();
				SelectedObject = -1;
				SelectedObjects.Clear();
				_status = "Cut objects";
			}
			else
			{
				_status = "Copied objects";
			}
			return;
		}
		if (!Selection.Active)
		{
			_status = "Nothing selected";
			return;
		}
		var (x1, y1, x2, y2) = Selection.Normalized();
		var width = x2 - x1 + 1;
		var height = y2 - y1 + 1;
		var clip = new TileClip(width, height, level.Layer, []);
		var tiles = new int[width * height];
		for (var y = 0; y < height; y++)
			for (var x = 0; x < width; x++)
				tiles[y * width + x] = level.Level.GetTile(level.Layer, x1 + x, y1 + y);
		if (ReferenceEquals(_floatEd, level) && _moveTiles is not null)
		{
			clip = new TileClip(_moveW, _moveH, level.Layer, []);
			tiles = [.. _moveTiles];
		}
		clip.Layers.Add(tiles);
		_clipboard = clip;
		_objClipboard = [];
		if (cut && ReferenceEquals(_floatEd, level))
		{
			CancelFloatingStamp();
			_status = "Cut selection";
		}
		else if (cut)
		{
			level.Snapshot();
			var fill = Math.Max(0, level.Primary);
			for (var y = y1; y <= y2; y++)
				for (var x = x1; x <= x2; x++)
					level.ClearTile(x, y, fill);
			level.Dirty = true;
			level.Touch();
			_status = "Cut selection";
		}
		else
		{
			_status = "Copied selection";
		}
	}

	/// <summary>Pastes the copied objects at the pointer, or the copied tiles as a floating selection.</summary>
	public void PasteSelection()
	{
		var level = ActiveLevel();
		if (level is null)
			return;
		if (_objClipboard.Count > 0)
		{
			level.Snapshot();
			double baseX = HoverTileX;
			double baseY = HoverTileY;
			if (HoverTileX < 0 || HoverTileY < 0)
			{
				baseX = _objClipOX;
				baseY = _objClipOY;
			}
			SelectedObjects.Clear();
			SelectedObject = -1;
			foreach (var item in _objClipboard)
			{
				var placed = item.Clone();
				placed.X = Math.Max(0, Math.Min(level.Level.Width - 1, baseX + (item.X - _objClipOX)));
				placed.Y = Math.Max(0, Math.Min(level.Level.Height - 1, baseY + (item.Y - _objClipOY)));
				level.AddObject(placed);
				var index = level.Level.Objects.Count - 1;
				SelectedObjects.Add(index);
				SelectedObject = index;
			}
			_status = "Pasted objects";
			return;
		}
		if (_clipboard is null)
			return;
		var tileX = HoverTileX;
		var tileY = HoverTileY;
		if (!HoverTileOk)
			(tileX, tileY, _) = level.SelectedTileCoords(CanvasRect.Dx / 2, CanvasRect.Dy / 2);
		level.Tool = EditTool.Select;
		SelectedObject = -1;
		SelectedObjects.Clear();
		FloatTiles(level, [.. _clipboard.Layers[0]], _clipboard.Width, tileX, tileY);
	}

	private void CommitPaste(LevelDocument level, int px, int py)
	{
		var clip = _clipboard;
		if (clip is null)
		{
			_pasteActive = false;
			return;
		}
		level.Snapshot();
		foreach (var tiles in clip.Layers)
			for (var y = 0; y < clip.Height; y++)
				for (var x = 0; x < clip.Width; x++)
					level.PlaceTile(px + x, py + y, tiles[y * clip.Width + x]);
		level.Dirty = true;
		level.Touch();
		_pasteActive = false;
		_status = "Pasted selection";
	}

	private bool GrabsSelection(LevelDocument level, PointI point, int tileX, int tileY)
	{
		var (x1, y1, x2, y2) = Selection.Normalized();
		return Selection.Active && (SelectionHandleAt(level, point.X, point.Y) != 0 || (tileX >= x1 && tileX <= x2 && tileY >= y1 && tileY <= y2));
	}

	private void CaptureMoveTiles(LevelDocument level)
	{
		var (x1, y1, x2, y2) = Selection.Normalized();
		_moveW = x2 - x1 + 1;
		_moveH = y2 - y1 + 1;
		_moveTiles = new int[_moveW * _moveH];
		for (var y = 0; y < _moveH; y++)
		{
			for (var x = 0; x < _moveW; x++)
			{
				var value = -1;
				var tx = x1 + x;
				var ty = y1 + y;
				if (tx >= 0 && ty >= 0 && tx < level.Level.Width && ty < level.Level.Height)
					value = level.Level.GetTile(level.Layer, tx, ty);
				_moveTiles[y * _moveW + x] = value;
			}
		}
	}

	private void FinalizeSelectionMove(LevelDocument level)
	{
		if (_moveTiles is null || !Selection.Active)
		{
			_moveTiles = null;
			return;
		}
		level.Snapshot();
		var oldX = Math.Min(_moveSelX1, _moveSelX2);
		var oldY = Math.Min(_moveSelY1, _moveSelY2);
		var (newX, newY, _, _) = Selection.Normalized();
		var fill = Math.Max(0, level.Primary);
		for (var y = 0; y < _moveH; y++)
			for (var x = 0; x < _moveW; x++)
				if (oldX + x >= 0 && oldY + y >= 0 && oldX + x < level.Level.Width && oldY + y < level.Level.Height)
					level.ClearTile(oldX + x, oldY + y, fill);
		for (var y = 0; y < _moveH; y++)
			for (var x = 0; x < _moveW; x++)
				if (newX + x >= 0 && newY + y >= 0 && newX + x < level.Level.Width && newY + y < level.Level.Height)
					level.PlaceTile(newX + x, newY + y, _moveTiles[y * _moveW + x]);
		level.Dirty = true;
		level.Touch();
		_status = "Moved selection";
		_moveTiles = null;
	}

	private void FinalizeSelectionResize(LevelDocument level)
	{
		if (_resizeOrig is null || !Selection.Active)
		{
			_resizeOrig = null;
			return;
		}
		level.Snapshot();
		var oldX = Math.Min(_resizeSelX1, _resizeSelX2);
		var oldY = Math.Min(_resizeSelY1, _resizeSelY2);
		var oldEX = Math.Max(_resizeSelX1, _resizeSelX2);
		var oldEY = Math.Max(_resizeSelY1, _resizeSelY2);
		var (newX, newY, newEX, newEY) = Selection.Normalized();
		var fill = Math.Max(0, level.Primary);
		for (var y = oldY; y <= oldEY; y++)
			for (var x = oldX; x <= oldEX; x++)
				if (x >= 0 && y >= 0 && x < level.Level.Width && y < level.Level.Height)
					level.ClearTile(x, y, fill);
		for (var y = 0; y <= newEY - newY; y++)
		{
			for (var x = 0; x <= newEX - newX; x++)
			{
				var nx = newX + x;
				var ny = newY + y;
				if (nx < 0 || ny < 0 || nx >= level.Level.Width || ny >= level.Level.Height)
					continue;
				level.PlaceTile(nx, ny, _resizeOrig[y % _resizeOH * _resizeOW + x % _resizeOW]);
			}
		}
		level.Dirty = true;
		level.Touch();
		_status = "Resized selection";
		_resizeOrig = null;
	}

	private int SelectionHandleAt(LevelDocument level, int relX, int relY)
	{
		if (!Selection.Active)
			return 0;
		var (x1, y1, x2, y2) = Selection.Normalized();
		var tw = LevelDocument.Scaled(16, level.Scale);
		double sx = x1 * tw + level.PanX;
		double sy = y1 * tw + level.PanY;
		double ex = (x2 + 1) * tw + level.PanX;
		double ey = (y2 + 1) * tw + level.PanY;
		double mx = (x1 + x2 + 1) * tw / 2 + level.PanX;
		double my = (y1 + y2 + 1) * tw / 2 + level.PanY;
		(double X, double Y, int Id)[] handles = [(sx, sy, 5), (ex, sy, 6), (sx, ey, 9), (ex, ey, 10), (mx, sy, 4), (mx, ey, 8), (sx, my, 1), (ex, my, 2)];
		foreach (var (hx, hy, id) in handles)
			if (Math.Abs(relX - hx) <= 10 && Math.Abs(relY - hy) <= 10)
				return id;
		return 0;
	}

	private static PointerCursor SelectionCursor(int handle) => handle switch
	{
		5 or 10 => PointerCursor.ResizeNwse,
		6 or 9 => PointerCursor.ResizeNesw,
		4 or 8 => PointerCursor.RowResize,
		1 or 2 => PointerCursor.ColResize,
		_ => PointerCursor.Default,
	};
}
