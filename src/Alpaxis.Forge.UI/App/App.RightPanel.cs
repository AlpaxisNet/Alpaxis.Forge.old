using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly SliderState _tilesetZoomSlider = new();

	/// <summary>The tab of the right panel that is open.</summary>
	public int RightTab { get; set; }

	/// <summary>The vertical scroll of the tileset palette.</summary>
	public int TilesetScroll { get; set; }

	/// <summary>The horizontal scroll of the tileset palette.</summary>
	public int TilesetHScroll { get; set; }

	/// <summary>The zoom of the tileset palette.</summary>
	public double TilesetZoom { get; set; } = 2;

	/// <summary>The selection in the palette, in tiles.</summary>
	public RectI PaletteSel { get; set; }

	/// <summary>Where a palette drag started, in tiles.</summary>
	public PointI PaletteDragStart { get; set; }

	/// <summary>The selection a palette drag started inside.</summary>
	public RectI PaletteKeep { get; set; }

	/// <summary>Where the dragged palette selection is, in window pixels.</summary>
	public PointI PaletteDragPos { get; set; }

	/// <summary>Where the palette is.</summary>
	public RectI PaletteRect { get; set; }

	/// <summary>Whether a palette selection is being drawn.</summary>
	public bool PaletteDragging { get; set; }

	/// <summary>Whether the selection is being dragged out of the palette.</summary>
	public bool PaletteDragFrom { get; set; }

	/// <summary>Whether the dragged selection moved.</summary>
	public bool PaletteDragMoved { get; set; }

	/// <summary>Whether a stamp from the palette waits to be placed.</summary>
	public bool StampArmed { get; set; }

	/// <summary>Where the level canvas is.</summary>
	public RectI CanvasRect { get; set; }

	private void DrawVerticalLabel(UiContext c, RectI tab, string name, Rgba color)
	{
		var size = c.Measure(name, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start);
		var x = tab.Min.X + (tab.Dx + size.Y) / 2;
		var y = tab.Min.Y + (tab.Dy - size.X) / 2;
		c.WithOffset(x, y, () => c.Frame.WithRotation(0, 0, Math.PI / 2, () => c.Text(RectI.From(0, 0, size.X + 2, size.Y + 2), name, c.Metrics.BodySize, color, TextAlign.Start)));
	}

	private void DrawRightTabs(UiContext c, RectI r, LevelDocument level)
	{
		c.Fill(r, c.Th.Panel);
		var tabWidth = c.Dp(35);
		var content = RectI.From(r.Min.X, r.Min.Y, r.Max.X - tabWidth, r.Max.Y);
		var bar = RectI.From(r.Max.X - tabWidth, r.Min.Y, r.Max.X, r.Max.Y);
		c.MarkRect("right.content", content);
		c.MarkRect("right.bar", bar);
		c.Fill(bar, c.Th.PanelHeader);
		(string Name, int Y, int Height)[] tabs = [("Tileset", 2, 61), ("Tile Objects", 64, 88), ("Built-In Objects", 154, 110), ("Layers", 266, 64)];
		for (var index = 0; index < tabs.Length; index++)
		{
			var (name, y, height) = tabs[index];
			var rect = RectI.From(bar.Min.X + 3, bar.Min.Y + c.Dp(y), bar.Max.X - 2, bar.Min.Y + c.Dp(y + height));
			c.MarkRect("rtab." + name, rect);
			var info = Area("rtab:" + name).Update(c.Frame, rect, PointerCursor.Pointer);
			if (index == RightTab)
				c.Fill(rect, c.Th.Panel);
			else if (info.Hover)
				c.Fill(rect, c.Th.TabHoverBg);
			DrawVerticalLabel(c, rect, name, index == RightTab ? c.Th.TabActiveText : c.Th.TabText);
			if (info.Clicked)
				RightTab = index;
		}
		switch (RightTab)
		{
			case 0:
				DrawTilesetPanel(c, content, level);
				break;
			case 1:
				DrawTileObjectsPanel(c, content, level);
				break;
			case 2:
				DrawBuiltInPanel(c, content, level);
				break;
			case 3:
				DrawLayersPanel(c, content, level);
				break;
		}
	}

	private void DrawTilesetPanel(UiContext c, RectI r, LevelDocument level)
	{
		var rowHeight = c.Dp(49);
		var top = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + rowHeight);
		c.MarkRect("tileset.top", top);
		c.Fill(top, c.Th.PanelHeader);
		c.Fill(RectI.From(top.Min.X, top.Max.Y - 1, top.Max.X, top.Max.Y), c.Th.Border);
		var size = c.Dp(32);
		var bx = top.Min.X + 8;
		if (c.Button(Bs("tilesetOrder"), RectI.From(bx, top.Min.Y + 8, bx + size, top.Min.Y + 8 + size), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted("list", 32, IconWhite), IconSize = 16, Tooltip = "Edit Tileset Order" }))
			OpenTilesetOrderDialog(level);
		var combo = RectI.From(bx + size + 4, top.Min.Y + 8, top.Max.X - 8, top.Min.Y + 8 + size);
		var names = TilesetNames();
		var selected = Math.Max(0, names.IndexOf(level.TilesetName));
		DropdownButton(c, "tilesetCombo", combo, level.TilesetName, names, selected, index => level.SetTileset(names[index]));
		var row2 = RectI.From(r.Min.X, top.Max.Y, r.Max.X, top.Max.Y + rowHeight);
		c.MarkRect("tileset.row2", row2);
		c.Fill(row2, c.Th.PanelHeader);
		c.Fill(RectI.From(row2.Min.X, row2.Max.Y - 1, row2.Max.X, row2.Max.Y), c.Th.Border);
		var typeCombo = RectI.From(row2.Min.X + 8, row2.Min.Y + 8, row2.Min.X + 149, row2.Min.Y + 8 + size);
		string[] typeNames = ["Type 0", "Type 1", "Type 5 (Terrain)"];
		int[] typeValues = [0, 1, 5];
		var typeSelected = Math.Max(0, Array.IndexOf(typeValues, level.TilesetType));
		DropdownButton(c, "tilesetType", typeCombo, typeNames[typeSelected], typeNames, typeSelected, index =>
		{
			level.TilesetType = typeValues[index];
			level.Level.TilesetType = level.TilesetType;
		});
		var ax = row2.Min.X + 153;
		foreach (var (id, icon, tip) in new[] { ("refreshTileset", "sync", "Refresh Tileset"), ("loadTileset", "folder-open", "Load Tileset"), ("deleteTileset", "trash", "Delete Tileset") })
		{
			if (c.Button(Bs(id), RectI.From(ax, row2.Min.Y + 8, ax + size, row2.Min.Y + 8 + size), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted(icon, 32, c.Th.Text), IconSize = 16, Tooltip = tip }))
			{
				if (id == "refreshTileset")
					RefreshTileset(level);
				else if (id == "loadTileset")
					Fire(async () =>
					{
						if (await Host.PickFileAsync(".png", ".gif").ConfigureAwait(true) is { } picked)
						{
							if (picked.Path != "")
								_tilesetSources[picked.Name.ToLowerInvariant()] = picked.Path;
							AddTilesetFile(level, picked.Name, picked.Content);
						}
					});
				else
					DeleteTileset(level);
			}
			ax += size + 4;
		}
		var selectionHeight = c.Dp(37);
		var selectionBar = RectI.From(r.Min.X, r.Max.Y - selectionHeight, r.Max.X, r.Max.Y);
		c.MarkRect("tileset.selbar", selectionBar);
		var palette = RectI.From(r.Min.X + 4, row2.Max.Y + 4, r.Max.X - 4, selectionBar.Min.Y - 4);
		c.MarkRect("tileset.palette", palette);
		DrawTilesetPalette(c, palette, level);
		c.Fill(selectionBar, c.Th.PanelHeader);
		c.Fill(RectI.From(selectionBar.Min.X, selectionBar.Min.Y, selectionBar.Max.X, selectionBar.Min.Y + 1), c.Th.Border);
		if (c.Button(Bs("tilesetEdit"), RectI.From(selectionBar.Min.X + 2, selectionBar.Min.Y + 2, selectionBar.Min.X + 34, selectionBar.Min.Y + 34), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted("th", 32, IconWhite), IconSize = 16, Tooltip = "Tile Definitions" }))
			OpenTileDefinitions(level);
		var zoomRect = RectI.From(selectionBar.Min.X + 42, selectionBar.Min.Y + 14, selectionBar.Min.X + 172, selectionBar.Min.Y + 22);
		var shown = Math.Min(TilesetZoom, 4);
		var zoom = c.Slider(_tilesetZoomSlider, zoomRect, shown, 1, 4);
		if (zoom != shown)
			TilesetZoom = Math.Round(zoom * 2, MidpointRounding.AwayFromZero) / 2;
		c.Text(RectI.From(selectionBar.Min.X + 180, selectionBar.Min.Y + 9, selectionBar.Min.X + 214, selectionBar.Min.Y + 27), FormatZoom(TilesetZoom) + "x", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var box = RectI.From(selectionBar.Max.X - 44, selectionBar.Min.Y + 2, selectionBar.Max.X - 2, selectionBar.Min.Y + 34);
		c.Fill(box, c.Th.InputBg);
		c.Stroke(box, 1, c.Th.Border);
		var primary = RectI.From(box.Min.X + 22, box.Min.Y + 4, box.Min.X + 38, box.Min.Y + 20);
		c.MarkRect("tileset.previewPrimary", primary);
		TilePreview(c, level, primary, level.Primary);
		var primaryInfo = Area("tilesetPrimary").Update(c.Frame, primary, PointerCursor.Pointer);
		if (primaryInfo.Double)
		{
			level.Primary = 0;
			level.Selected = 0;
			PaletteSel = RectI.From(0, 0, 1, 1);
			_status = "Primary tile reset";
		}
		var secondary = RectI.From(box.Min.X + 4, box.Min.Y + 12, box.Min.X + 20, box.Min.Y + 28);
		c.MarkRect("tileset.previewSecondary", secondary);
		TilePreview(c, level, secondary, level.Secondary);
		var secondaryInfo = Area("tilesetSecondary").Update(c.Frame, secondary, PointerCursor.Pointer);
		if (secondaryInfo.Double)
		{
			level.Secondary = 0;
			_status = "Secondary tile reset";
		}
		else if (secondaryInfo.Clicked)
		{
			SwapSelectedTiles(level);
		}
		var swap = RectI.From(box.Max.X - 15, box.Max.Y - 15, box.Max.X - 1, box.Max.Y - 1);
		var swapInfo = Area("tilesetSwap").Update(c.Frame, swap, PointerCursor.Pointer);
		c.Fill(swap, new Rgba(0x2a, 0x2a, 0x2a, 0xdd));
		c.TextMid(swap, "⇅", 10, c.Th.Text, TextAlign.Center);
		if (swapInfo.Clicked)
			SwapSelectedTiles(level);
	}

	private static string FormatZoom(double zoom) => Alpaxis.Forge.Text.GoNumber.FormatG(zoom);

	private void TilePreview(UiContext c, LevelDocument level, RectI rect, int tile)
	{
		if (level.Tileset is not null)
			c.DrawSubImage(level.Tileset, level.TileRect(tile), rect, true);
	}

	/// <summary>Swaps the primary and secondary tile.</summary>
	public void SwapSelectedTiles(LevelDocument level)
	{
		if (level.Primary < 0)
			level.Primary = 0;
		if (level.Secondary < 0)
			level.Secondary = 0;
		(level.Primary, level.Secondary) = (level.Secondary, level.Primary);
		level.Selected = level.Primary;
		if (level.Tileset is not null)
		{
			var columns = level.TileColumns();
			PaletteSel = RectI.From(level.Primary % columns, level.Primary / columns, level.Primary % columns + 1, level.Primary / columns + 1);
		}
		_status = "Swapped primary/secondary tile";
	}

	private void StepTilesetZoom(int delta)
	{
		double[] factors = [1, 2, 3, 4, 6, 8];
		var next = TilesetZoom;
		for (var index = 0; index < factors.Length; index++)
		{
			if (delta < 0 && factors[index] > TilesetZoom)
			{
				next = factors[index];
				break;
			}
			var value = factors[factors.Length - 1 - index];
			if (delta > 0 && value < TilesetZoom)
			{
				next = value;
				break;
			}
		}
		TilesetZoom = next;
	}
}
