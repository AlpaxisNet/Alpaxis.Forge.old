using System;
using System.Globalization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private void DrawTilesetPalette(UiContext c, RectI r, LevelDocument level)
	{
		if (level.Tileset is null)
			return;
		PaletteRect = r;
		c.Fill(r, c.Th.InputBg);
		var cellPixels = Math.Max(1, (int)(16 * TilesetZoom));
		var tilesetWidth = level.Tileset.Width * cellPixels / 16;
		var tilesetHeight = level.Tileset.Height * cellPixels / 16;
		var maxX = Math.Max(0, tilesetWidth - r.Dx);
		var maxY = Math.Max(0, tilesetHeight - r.Dy);
		var info = Area("tilesetPalette").Update(c.Frame, r, PointerCursor.Pointer);
		var delta = info.Scroll.X + info.Scroll.Y;
		if (delta != 0)
		{
			if (info.Ctrl)
				StepTilesetZoom(delta);
			else if (info.Shift || info.Alt)
				TilesetScroll += delta;
			else
				TilesetHScroll += delta;
		}
		var columns = Math.Max(1, level.Tileset.Width / 16);
		var rows = Math.Max(1, level.Tileset.Height / 16);
		(int Column, int Row, bool Inside) TileAt(PointI local)
		{
			var column = (local.X + TilesetHScroll) / Math.Max(1, cellPixels);
			var row = (local.Y + TilesetScroll) / Math.Max(1, cellPixels);
			return column < 0 || row < 0 || column >= columns || row >= rows ? (0, 0, false) : (column, row, true);
		}
		if (info.RightClick)
		{
			var (column, row, inside) = TileAt(info.Position);
			if (inside)
			{
				level.Secondary = row * level.TileColumns() + column;
				_status = "Secondary tile " + level.Secondary.ToString(CultureInfo.InvariantCulture);
			}
		}
		void SyncSelection(int column0, int row0, int column1, int row1)
		{
			if (column0 > column1)
				(column0, column1) = (column1, column0);
			if (row0 > row1)
				(row0, row1) = (row1, row0);
			column0 = Clamp(column0, 0, columns - 1);
			column1 = Clamp(column1, 0, columns - 1);
			row0 = Clamp(row0, 0, rows - 1);
			row1 = Clamp(row1, 0, rows - 1);
			PaletteSel = RectI.From(column0, row0, column1 + 1, row1 + 1);
			level.Selected = row0 * level.TileColumns() + column0;
			level.BrushW = column1 - column0 + 1;
			level.BrushH = row1 - row0 + 1;
		}
		if (info.Pressed && info.Button == PointerButtons.Primary && !PaletteDragging && !PaletteDragFrom)
		{
			StampArmed = false;
			var (column, row, inside) = TileAt(info.Position);
			if (inside)
			{
				if (!PaletteSel.IsEmpty && new PointI(column, row).In(PaletteSel))
				{
					PaletteDragFrom = true;
					PaletteDragMoved = false;
					PaletteDragging = false;
					PaletteDragStart = new PointI(column, row);
					PaletteKeep = PaletteSel;
				}
				else
				{
					PaletteDragFrom = false;
					PaletteDragging = true;
					PaletteDragStart = new PointI(column, row);
					PaletteKeep = default;
					SyncSelection(column, row, column, row);
				}
			}
		}
		if (info.Double)
		{
			var (column, row, inside) = TileAt(info.Position);
			if (inside)
			{
				level.Primary = row * level.TileColumns() + column;
				PaletteSel = RectI.From(column, row, column + 1, row + 1);
				_status = "Primary tile " + level.Primary.ToString(CultureInfo.InvariantCulture);
			}
		}
		if (info.Dragging)
		{
			if (!PaletteKeep.IsEmpty && (PaletteDragFrom || PaletteDragging))
			{
				var (column, row, inside) = TileAt(info.Position);
				if (!(info.Position + r.Min).In(r))
				{
					if (PaletteDragging)
						SyncSelection(PaletteKeep.Min.X, PaletteKeep.Min.Y, PaletteKeep.Max.X - 1, PaletteKeep.Max.Y - 1);
					PaletteDragFrom = true;
					PaletteDragMoved = true;
					PaletteDragging = false;
				}
				else if (inside && PaletteDragFrom && !PaletteDragMoved && new PointI(column, row) != PaletteDragStart)
				{
					PaletteDragFrom = false;
					PaletteDragging = true;
				}
			}
			if (PaletteDragFrom)
				PaletteDragPos = info.Position + r.Min;
			if (PaletteDragging)
			{
				var (column, row, inside) = TileAt(info.Position);
				if (inside)
					SyncSelection(PaletteDragStart.X, PaletteDragStart.Y, column, row);
			}
		}
		if (info.Released)
		{
			if (PaletteDragging)
			{
				PaletteDragging = false;
				StampArmed = true;
				PaletteDragPos = info.Position + r.Min;
				_status = string.Create(CultureInfo.InvariantCulture, $"{level.BrushW}x{level.BrushH} tiles selected - click the level to place");
			}
			else if (PaletteDragFrom && !PaletteSel.IsEmpty)
			{
				var absolute = info.Position + r.Min;
				PaletteDragPos = absolute;
				StampArmed = true;
				_status = string.Create(CultureInfo.InvariantCulture, $"{level.BrushW}x{level.BrushH} tiles selected - click the level to place");
				if (PaletteDragMoved && absolute.In(CanvasRect))
				{
					var (tileX, tileY, inside) = level.SelectedTileCoords(absolute.X - CanvasRect.Min.X, absolute.Y - CanvasRect.Min.Y);
					if (inside)
					{
						level.Snapshot();
						level.Paint(tileX, tileY, level.Selected);
						_status = string.Create(CultureInfo.InvariantCulture, $"Placed {level.BrushW}x{level.BrushH} tiles");
						StampArmed = false;
					}
				}
			}
			PaletteDragFrom = false;
			PaletteDragMoved = false;
		}
		if (info.Clicked && !PaletteDragging && PaletteSel.Dx == 1 && PaletteSel.Dy == 1 && !StampArmed)
		{
			var text = level.Tool == EditTool.Draw ? "Tile {0} selected" : "Tile {0} selected - click the level to place";
			_status = string.Format(CultureInfo.InvariantCulture, text, level.Selected);
		}
		if (PaletteSel.IsEmpty)
		{
			var column = level.Selected % level.TileColumns();
			var row = level.Selected / level.TileColumns();
			PaletteSel = RectI.From(column, row, column + 1, row + 1);
		}
		TilesetScroll = Clamp(TilesetScroll, 0, maxY);
		TilesetHScroll = Clamp(TilesetHScroll, 0, maxX);
		c.WithClip(r, () =>
		{
			var ox = r.Min.X - TilesetHScroll;
			var oy = r.Min.Y - TilesetScroll;
			c.DrawImage(level.Tileset, RectI.From(ox, oy, ox + tilesetWidth, oy + tilesetHeight), true);
			void Mark(RectI selection, Rgba color, int width)
			{
				if (selection.IsEmpty)
					return;
				var rect = RectI.From(ox + selection.Min.X * cellPixels, oy + selection.Min.Y * cellPixels, ox + selection.Max.X * cellPixels, oy + selection.Max.Y * cellPixels);
				if (rect.Overlaps(r))
					c.Stroke(rect, width, color);
			}
			if (info.Hover)
			{
				var (column, row, inside) = TileAt(info.Position);
				if (inside)
					Mark(RectI.From(column, row, column + 1, row + 1), new Rgba(0xff, 0xff, 0xff, 90), 1);
			}
			Mark(PaletteSel, new Rgba(0xff, 0xff, 0xff, 230), 2);
			Mark(PaletteSel, new Rgba(0, 0, 0, 200), 1);
		});
		if (maxY > 0)
			TilesetScroll = Clamp(c.Scrollbar(Bs("tilesetVSB"), RectI.From(r.Max.X - 7, r.Min.Y, r.Max.X, r.Max.Y), TilesetScroll, tilesetHeight, r.Dy), 0, maxY);
		if (maxX > 0)
			TilesetHScroll = Clamp(c.ScrollbarH(Bs("tilesetHSB"), RectI.From(r.Min.X, r.Max.Y - 7, r.Max.X, r.Max.Y), TilesetHScroll, tilesetWidth, r.Dx), 0, maxX);
	}
}
