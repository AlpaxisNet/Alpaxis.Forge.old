using System;
using System.Globalization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private (LevelDocument? Document, int X, int Y, int StartY, double StartHeight, bool Floored) _terrain;

	/// <summary>Finds the height control point under a canvas position on the raised surface.</summary>
	public static (int X, int Y, bool Found) TerrainControlAt(LevelDocument level, PointI at)
	{
		var map = level.Terrain();
		if (map is null)
			return (0, 0, false);
		var zoom = level.Scale;
		var worldX = (at.X - level.PanX) / zoom / 16;
		var projected = (at.Y - level.PanY) / zoom / 16;
		var maxX = map.Width * 64;
		var maxY = map.Height * 64;
		var worldY = projected;
		for (var row = 0; row < maxY; row++)
		{
			var top = row - Math.Max(0, map.MemberHeight(0, 0, (int)(worldX * 16), row * 16));
			var bottom = row + 1 - Math.Max(0, map.MemberHeight(0, 0, (int)(worldX * 16), (row + 1) * 16));
			if (projected <= bottom && top < projected)
			{
				worldY = row;
				if (Math.Abs(bottom - top) >= 0.0001)
					worldY += (projected - top) / (bottom - top);
				break;
			}
		}
		var x = (int)Math.Floor(worldX + 0.5001);
		var y = (int)Math.Floor(worldY + 0.5001);
		return (x, y, x >= 0 && y >= 0 && x <= maxX && y <= maxY && x % 8 == 0 && y % 8 == 0);
	}

	/// <summary>Drags a height control point; the secondary button snaps it to whole heights.</summary>
	private void TerrainInput(LevelDocument level, ClickInfo info)
	{
		var map = level.Terrain();
		var right = info.Button == PointerButtons.Secondary;
		if ((info.Started || (info.PanStarted && right)) && map is not null)
		{
			var (x, y, found) = TerrainControlAt(level, info.Position);
			if (found)
			{
				level.Snapshot();
				_terrain = (level, x, y, info.Position.Y, level.GMap!.Sample(x, y), right);
			}
		}
		var drag = _terrain;
		if (!ReferenceEquals(drag.Document, level) || map is null)
			return;
		if (info.Dragging || info.Panning || info.Released || info.PanReleased)
		{
			var height = drag.StartHeight + (drag.StartY - info.Position.Y) / (16 * level.Scale);
			if (drag.Floored)
				height = Math.Floor(height + 0.0001);
			if (info.Position.Y != drag.StartY && level.GMap!.SetHeightSpot(drag.X, drag.Y, height))
			{
				level.Dirty = true;
				level.Touch();
				_status = "Terrain " + drag.X.ToString(CultureInfo.InvariantCulture) + "," + drag.Y.ToString(CultureInfo.InvariantCulture) + " = " + height.ToString("F2", CultureInfo.InvariantCulture);
			}
		}
		if (info.Released || info.PanReleased)
			_terrain = default;
	}

	private void DrawTerrainControls(UiContext c, RectI canvas, LevelDocument level)
	{
		var map = level.Terrain();
		if (map is null || level.Tool != EditTool.Terrain)
			return;
		c.WithClip(canvas, () =>
		{
			var cell = LevelDocument.Scaled(16, level.Scale);
			var radius = c.Dp(4);
			var yellow = new Rgba(0xff, 0xd4, 0);
			for (var x = 0; x <= map.Width * 64; x += 8)
			{
				var px = canvas.Min.X + level.PanX + x * cell;
				if (px < canvas.Min.X - 2 * cell || px > canvas.Max.X + 2 * cell)
					continue;
				for (var y = 0; y <= map.Height * 64; y += 8)
				{
					var height = map.Sample(x, y);
					var py = canvas.Min.Y + level.PanY + (int)Math.Round((y - Math.Max(0, height)) * cell, MidpointRounding.AwayFromZero);
					if (py < canvas.Min.Y - 2 * cell || py > canvas.Max.Y + 2 * cell)
						continue;
					var fill = _terrain.Document == level && _terrain.X == x && _terrain.Y == y ? new Rgba(0xff, 0xff, 0xff) : yellow;
					var dot = RectI.From(px - radius, py - radius, px + radius, py + radius);
					c.FillEllipse(dot, new Rgba(0x1a, 0x1a, 0x1a));
					c.FillEllipse(dot.Inset(1), fill);
					c.TextFont(RectI.From(px - 40, py - radius - 14, px + 40, py - radius - 1), height.ToString("F2", CultureInfo.InvariantCulture), 10, "monospace", yellow, TextAlign.Center);
				}
			}
		});
	}

	/// <summary>Applies the secondary button's action on the canvas and tells whether the press should pan instead.</summary>
	private bool RightPressLevel(LevelDocument level, RectI canvas, ClickInfo info)
	{
		if (level.Tool == EditTool.Terrain)
			return false;
		var absolute = info.Position + canvas.Min;
		var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
		void Edit(int index)
		{
			SelectedObject = index;
			SelectedObjects.Clear();
			SelectedObjects.Add(index);
			if (level.Level.Objects[index].Type == LevelObjectKind.Npc && Active >= 0 && Active < Docs.Count)
				OpenNpcEditor(Docs[Active], index);
			else
				OpenObjectEditorAt(level, index);
		}
		var link = level.Level.Objects.FindIndex(item => item.Type == LevelObjectKind.Link && absolute.In(ObjectScreenRect(level, item, canvas, level.Scale)));
		if (link >= 0)
		{
			Edit(link);
			return false;
		}
		if (level.Tool == EditTool.Draw && ok)
		{
			var tile = level.Level.GetTile(level.Layer, tx, ty);
			if (tile >= 0)
				PickTile(level, tile);
			return false;
		}
		var index = ObjectIndexAt(level, absolute, canvas, level.Scale);
		if (index >= 0)
		{
			var item = level.Level.Objects[index];
			if (item.Type == LevelObjectKind.Npc && !ZeldaBlocked(level, "placeNPC"))
			{
				var copy = item.Clone();
				copy.Id = "";
				PendingClone = copy;
				PendingBuiltin = "clone";
				StampArmed = false;
				_status = "Click the level to place the copy";
			}
			else
			{
				Edit(index);
			}
			return false;
		}
		if (level.Tool == EditTool.Select && Selection.Active)
		{
			var (x1, y1, x2, y2) = Selection.Normalized();
			if (ok && tx >= x1 && tx <= x2 && ty >= y1 && ty <= y2)
			{
				CloneSelection(level, tx, ty);
				return false;
			}
			CancelFloatingStamp();
		}
		return true;
	}

	private void CloneSelection(LevelDocument level, int tx, int ty)
	{
		var (x1, y1, x2, y2) = Selection.Normalized();
		if (!ReferenceEquals(_floatEd, level) || _moveTiles is null)
			CaptureMoveTiles(level);
		var (source, width) = SelectionTiles();
		var tiles = (int[])source.Clone();
		CommitFloatingStamp();
		_moveTiles = tiles;
		_moveW = width;
		_moveH = tiles.Length / width;
		_resizeOrig = null;
		Selection = new TileSelection { Active = true, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
		_floatEd = level;
		_movingSel = true;
		_resizingSel = false;
		_moveStartX = tx;
		_moveStartY = ty;
		_moveSelX1 = x1;
		_moveSelY1 = y1;
		_moveSelX2 = x2;
		_moveSelY2 = y2;
		_status = "Duplicated selection";
	}

	private void PickTile(LevelDocument level, int tile)
	{
		level.Primary = tile;
		level.Selected = tile;
		level.BrushW = 1;
		level.BrushH = 1;
		StampArmed = false;
		if (level.Tileset is null)
			return;
		var columns = level.TileColumns();
		var cell = Math.Max(1, (int)(16 * TilesetZoom));
		var column = tile % columns;
		var row = tile / columns;
		PaletteSel = RectI.From(column, row, column + 1, row + 1);
		static int Reveal(int scroll, int at, int view, int cellSize) => at < scroll || at + cellSize > scroll + view ? Math.Max(0, at + cellSize / 2 - view / 2) : scroll;
		TilesetHScroll = Reveal(TilesetHScroll, column * cell, PaletteRect.Dx, cell);
		TilesetScroll = Reveal(TilesetScroll, row * cell, PaletteRect.Dy, cell);
		_status = "Picked tile";
	}
}
