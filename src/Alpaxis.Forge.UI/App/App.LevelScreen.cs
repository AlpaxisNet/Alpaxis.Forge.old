using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly ButtonState _leftSplitter = new();
	private readonly ButtonState _rightSplitter = new();
	private readonly List<LibraryEntry> _library = [];
	private DateTime _libraryAt;

	/// <summary>The width of the left panel.</summary>
	public int LeftWidth { get; set; } = 250;

	/// <summary>The width of the right panel.</summary>
	public int RightWidth { get; set; } = 300;

	/// <summary>The file chosen in the library of saved objects.</summary>
	public string ObjectSel { get; set; } = "";

	/// <summary>The library file being dragged.</summary>
	public string ObjectDrag { get; set; } = "";

	/// <summary>Whether the pointer moved while dragging a library file.</summary>
	public bool ObjectDragMoved { get; set; }

	/// <summary>Whether the link picker is open.</summary>
	public bool LinkPickOpen { get; set; }

	private sealed record LibraryEntry(string File, PixelImage? Thumb);

	private void DrawLevel(UiContext c, RectI r)
	{
		var level = ActiveLevel();
		if (level is null)
		{
			DrawEmpty(c, r);
			return;
		}
		var y = r.Min.Y;
		var toolbar = c.Dp(51);
		var tabs = c.Dp(32);
		var levelBar = c.Dp(39);
		var status = c.Dp(24);
		DrawMainToolbar(c, RectI.From(r.Min.X, y, r.Max.X, y + toolbar));
		y += toolbar;
		DrawDocTabs(c, RectI.From(r.Min.X, y, r.Max.X, y + tabs));
		y += tabs;
		DrawLevelToolbar(c, RectI.From(r.Min.X, y, r.Max.X, y + levelBar));
		y += levelBar;
		var body = RectI.From(r.Min.X, y, r.Max.X, r.Max.Y - status);
		DrawLevelBody(c, body, level);
		DrawStatusBar(c, RectI.From(r.Min.X, r.Max.Y - status, r.Max.X, r.Max.Y), level);
	}

	private void DrawLevelToolbar(UiContext c, RectI r)
	{
		c.MarkRect("levelbar", r);
		c.Fill(r, c.Th.PanelHeader);
		c.Fill(RectI.From(r.Min.X, r.Max.Y - 1, r.Max.X, r.Max.Y), c.Th.PanelDark);
		var level = ActiveLevel();
		if (level is null)
			return;
		var size = c.Dp(34);
		var y = r.Min.Y + 2;
		var x = r.Min.X + 2;
		const int Gap = 2;
		bool Add(string id, string iconName, string tip, bool active)
		{
			var rect = RectI.From(x, y, x + size, y + size);
			c.MarkRect("levelToolbar:" + id, rect);
			x += size + Gap;
			if (id is "functions" or "selectionFilter" or "view")
				_menuTrig.Add(rect);
			return c.Button(Bs(id), rect, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(iconName, IconWhite), IconSize = 16, Active = active, Tooltip = tip });
		}
		var separators = 0;
		void Separator()
		{
			var rect = RectI.From(x + 4, r.Min.Y + 2, x + 5, r.Max.Y - 2);
			c.MarkRect("levelToolbar:sep:" + (separators++).ToString(CultureInfo.InvariantCulture), rect);
			c.Fill(rect, c.Th.PanelDark);
			x += 9 + Gap;
		}
		if (Add("toolSelect", "mouse-pointer", LevelTip("Select", "selectTool"), level.Tool == EditTool.Select))
			level.Tool = EditTool.Select;
		if (Add("toolDraw", "pencil", LevelTip("Draw", "drawTool"), level.Tool == EditTool.Draw))
			level.Tool = EditTool.Draw;
		if (Add("toolEraser", "eraser", LevelTip("Eraser", "eraseTool"), level.Tool == EditTool.Eraser))
			level.Tool = EditTool.Eraser;
		if (Add("toolFill", "fill", LevelTip("Flood Fill", "fillTool"), level.Tool == EditTool.Fill))
			level.Tool = EditTool.Fill;
		Separator();
		if (Add("editLinks", "link", "Edit Links", false))
			EditSelected(level, LevelObjectKind.Link, "link");
		if (Add("newLink", "link-plus", "Add Link at Selection", false))
			AddAtSelection(level, "placeLink", "Link");
		Separator();
		if (Add("editSigns", "sign", "Edit Signs", false))
			EditSelected(level, LevelObjectKind.Sign, "sign");
		if (Add("newSign", "sign-plus", "Add Sign at Selection", false))
			AddAtSelection(level, "placeSign", "Sign");
		Separator();
		if (Add("undo", "undo", "Undo (Ctrl+Z)", false))
			level.Undo();
		if (Add("redo", "redo", "Redo (Ctrl+Y)", false))
			level.Redo();
		if (Add("cut", "scissors", "Cut (Ctrl+X)", false))
			CopySelection(true);
		if (Add("copy", "copy", "Copy (Ctrl+C)", false))
			CopySelection(false);
		if (Add("paste", "paste", "Paste (Ctrl+V)", false))
			PasteSelection();
		if (Add("delete", "trash", "Delete (Del)", false))
			DeleteSelection();
		if (Add("exportNPC", "npc-export", "Export selected NPC as .npc file", false))
			ExportNpc();
		Separator();
		if (Add("functions", "screwdriver-wrench", "Miscellaneous Functions", Menu == "functions"))
			ToggleMenu("functions", RectI.From(x - size - Gap, r.Min.Y + 2 + size, x - size - Gap + 134, r.Min.Y + 2 + size + 88));
		if (Add("screenshot", "camera", "Screenshot", false))
			ExportScreenshot();
		Separator();
		if (Add("selectionFilter", "object-group", "Selection Filter", Menu == "selectFilter"))
			ToggleMenu("selectFilter", RectI.From(x - size - Gap, r.Min.Y + 2 + size, x - size - Gap + 120, r.Min.Y + 2 + size + 88));
		if (Add("view", "eye", "Visibility", Menu == "visibility"))
			ToggleMenu("visibility", RectI.From(x - size - Gap, r.Min.Y + 2 + size, x - size - Gap + 120, r.Min.Y + 2 + size + 200));
		Separator();
		c.DrawIcon(Assets.IconTinted("layer-group", 32, IconWhite), RectI.From(x, r.Min.Y + 12, x + 16, r.Min.Y + 28));
		c.MarkRect("levelToolbar:layerIcon", RectI.From(x, r.Min.Y + 12, x + 16, r.Min.Y + 28));
		x += 16 + Gap;
		var layerRect = RectI.From(x, r.Min.Y + 4, x + 44, r.Min.Y + 34);
		c.MarkRect("levelToolbar:layerInput", layerRect);
		c.Sunken(layerRect, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
		c.TextMid(layerRect, level.Layer.ToString(CultureInfo.InvariantCulture), c.Metrics.BodySize, c.Th.Text, TextAlign.Center);
		var layerInfo = Area("layerSpin").Update(c.Frame, layerRect, PointerCursor.Pointer);
		if (layerInfo.Clicked)
		{
			level.Layer++;
			if (level.Layer >= level.Level.Layers.Count)
				level.Layer = 0;
		}
		else if (layerInfo.Hover)
		{
			c.Stroke(layerRect, 1, c.Th.BorderHover);
		}
		x += 44;
		var up = RectI.From(x, r.Min.Y + 4, x + 28, r.Min.Y + 34);
		c.MarkRect("levelToolbar:layerUp", up);
		if (c.Button(Bs("layerUp"), up, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("chevron-up", IconWhite), IconSize = 16, Tooltip = "Layer Up" }) && level.Layer < level.Level.Layers.Count - 1)
			level.Layer++;
		x += 28;
		var down = RectI.From(x, r.Min.Y + 4, x + 28, r.Min.Y + 34);
		c.MarkRect("levelToolbar:layerDown", down);
		if (c.Button(Bs("layerDown"), down, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("chevron-down", IconWhite), IconSize = 16, Tooltip = "Layer Down" }) && level.Layer > 0)
			level.Layer--;
		x += 28 + Gap;
		var fade = RectI.From(x, y, x + size, y + size);
		c.MarkRect("levelToolbar:fade", fade);
		if (c.Button(Bs("fadeLayers"), fade, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("eye-low-vision", IconWhite), IconSize = 16, Active = level.Fade, Tooltip = "Fade Inactive Layers" }))
			level.Fade = !level.Fade;
	}

	private void ToggleMenu(string name, RectI rect)
	{
		if (Menu == name)
		{
			Menu = "";
			return;
		}
		Menu = name;
		MenuRect = rect;
	}

	private void DrawLevelBody(UiContext c, RectI r, LevelDocument level)
	{
		var split = c.Dp(4);
		var leftWidth = Math.Max(180, LeftWidth);
		var rightWidth = Math.Max(180, RightWidth);
		if (leftWidth + rightWidth + split * 2 > r.Dx - 200)
		{
			leftWidth = r.Dx / 4;
			rightWidth = r.Dx / 4;
		}
		var left = RectI.From(r.Min.X, r.Min.Y, r.Min.X + leftWidth, r.Max.Y);
		var splitLeft = RectI.From(left.Max.X, r.Min.Y, left.Max.X + split, r.Max.Y);
		var right = RectI.From(r.Max.X - rightWidth, r.Min.Y, r.Max.X, r.Max.Y);
		var splitRight = RectI.From(right.Min.X - split, r.Min.Y, right.Min.X, r.Max.Y);
		var center = RectI.From(splitLeft.Max.X, r.Min.Y, splitRight.Min.X, r.Max.Y);
		c.MarkRect("left", left);
		c.MarkRect("center", center);
		c.MarkRect("right", right);
		DrawObjectLibrary(c, left, level);
		var dLeft = c.Splitter(_leftSplitter, splitLeft, true);
		if (dLeft != 0)
			LeftWidth += dLeft;
		var dRight = c.Splitter(_rightSplitter, splitRight, true);
		if (dRight != 0)
			RightWidth -= dRight;
		DrawRightTabs(c, right, level);
		DrawCanvas(c, center, level);
	}

	private void DrawObjectLibrary(UiContext c, RectI r, LevelDocument level)
	{
		c.Fill(r, c.Th.Panel);
		c.Fill(RectI.From(r.Max.X - 1, r.Min.Y, r.Max.X, r.Max.Y), c.Th.Border);
		var headerHeight = c.Dp(27);
		c.MarkRect("left.header", RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + headerHeight));
		var header = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + headerHeight);
		c.Fill(header, new Rgba(0x44, 0x72, 0xc4));
		c.Fill(RectI.From(r.Min.X, header.Max.Y - 2, r.Max.X, header.Max.Y), new Rgba(0x6f, 0xa8, 0xdc));
		c.TextMid(RectI.From(r.Min.X, r.Min.Y, r.Max.X - 1, r.Min.Y + headerHeight - 2), "Saved Objects", c.Metrics.BodySize, c.Th.Accent, TextAlign.Center);
		var fieldHeight = c.Dp(49);
		var fy = r.Min.Y + headerHeight;
		var folderArea = RectI.From(r.Min.X, fy, r.Max.X, fy + fieldHeight);
		c.Fill(folderArea, c.Th.PanelHeader);
		c.Fill(RectI.From(r.Min.X, folderArea.Max.Y - 1, r.Max.X, folderArea.Max.Y), c.Th.Border);
		var folder = RectI.From(r.Min.X + 8, fy + 9, r.Min.X + 161, fy + 39);
		c.Sunken(folder, c.Th.InputBg, c.Th.BorderLight, c.Th.Border);
		var folderName = "No folder loaded";
		var folderColor = c.Th.TextDim;
		if (Assets.Workspace != "")
		{
			folderName = GoPath.Base(Assets.Workspace);
			folderColor = c.Th.Text;
		}
		c.TextMid(RectI.From(folder.Min.X + 8, folder.Min.Y, folder.Max.X - 4, folder.Max.Y), folderName, c.Metrics.BodySize, folderColor, TextAlign.Start);
		if (c.Button(Bs("objLibFolder"), RectI.From(r.Min.X + 169, fy + 8, r.Min.X + 201, fy + 40), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("folder", IconWhite), IconSize = 16, Tooltip = "Load objects folder" }))
			ChooseWorkingDirectory();
		if (c.Button(Bs("objLibExport"), RectI.From(r.Min.X + 209, fy + 8, r.Min.X + 241, fy + 40), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("npc-export", IconWhite), IconSize = 16, Tooltip = "Export selected NPC as .npc file" }))
			ExportNpc();
		var y = fy + fieldHeight + 8;
		if (c.Frame.Now - _libraryAt > TimeSpan.FromSeconds(5))
		{
			_libraryAt = c.Frame.Now;
			_library.Clear();
			foreach (var file in Assets.ListFiles("objects"))
			{
				var lower = file.ToLowerInvariant();
				if (lower.EndsWith(".npc", StringComparison.Ordinal) || lower.EndsWith(".txt", StringComparison.Ordinal))
					_library.Add(new LibraryEntry(file, ObjectThumb(file)));
			}
		}
		foreach (var entry in _library)
		{
			var file = entry.File;
			var thumb = entry.Thumb;
			var itemHeight = thumb is null ? 28 : 34;
			var item = RectI.From(r.Min.X + 8, y, r.Max.X - 9, y + itemHeight);
			var info = Area("obj:" + file).Update(c.Frame, item, PointerCursor.Pointer);
			c.Fill(item, c.Th.InputBg);
			if (ObjectSel == file)
				c.Fill(item, new Rgba(0x2a, 0x4a, 0x6a));
			else if (info.Hover)
				c.Fill(item, c.Th.PanelRaised);
			c.Stroke(item, 1, new Rgba(0x33, 0x33, 0x33));
			if (thumb is not null)
				c.DrawImage(thumb, RectI.From(item.Min.X + 6, item.Min.Y + 5, item.Min.X + 30, item.Min.Y + 29), true);
			var textX = thumb is not null ? item.Min.X + 34 : item.Min.X + 6;
			var name = GoPath.Base(file);
			var extension = GoPath.Ext(name);
			c.TextMid(RectI.From(textX, item.Min.Y, item.Max.X - 6, item.Max.Y), extension == "" ? name : name[..^extension.Length], c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			y = item.Max.Y;
			if (info.Pressed)
			{
				ObjectDrag = file;
				ObjectDragMoved = false;
				ObjectSel = file;
				_status = "Drag " + GoPath.Base(file) + " onto the level";
			}
			if (info.Dragging)
				ObjectDragMoved = true;
			if (info.Released && ObjectDrag == file)
			{
				DropOrArm(level, "obj:" + file, info.Position + item.Min, GoPath.Base(file));
				ObjectDrag = "";
			}
		}
	}

	private PixelImage? ObjectThumb(string file)
	{
		var data = Assets.Read(file);
		if (data is null)
			return null;
		foreach (var raw in ByteText.Decode(data).Split('\n'))
		{
			var line = raw.Trim();
			if (line.StartsWith("IMAGE ", StringComparison.OrdinalIgnoreCase) && Assets.Image("images/" + line[6..].Trim()) is { } image)
				return image;
		}
		return null;
	}
}
