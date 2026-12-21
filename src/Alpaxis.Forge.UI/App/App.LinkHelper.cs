using System;
using System.Globalization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int LinkNew = 0;
	private const int LinkExisting = 1;
	private const int LinkPin = 2;

	private LinkPickState? _linkPick;

	/// <summary>Whether the link helper is dragging out a destination on the canvas; the placeholder property of the canvas reads this.</summary>
	private bool LinkPickIsDragging => _linkPick is { Drag: true };

	/// <summary>Whether the link helper belongs to the document at an index.</summary>
	private bool LinkPickIsOwnedBy(int document) => _linkPick is { } pick && document >= 0 && document < Docs.Count && pick.Owner == Docs[document];

	private void SetLinkPick(LinkPickState? pick)
	{
		_linkPick = pick;
		LinkPickOpen = pick is not null;
	}

	/// <summary>Starts picking a destination for the link the dialog shows.</summary>
	private void BeginLinkHelper()
	{
		if (_linkPick is not null || Active < 0 || Active >= Docs.Count)
			return;
		var level = ActiveLevel();
		if (level is null || ObjIndex < 0 || ObjIndex >= level.Level.Objects.Count)
			return;
		if (level.Level.Objects[ObjIndex].Type != LevelObjectKind.Link)
			return;
		SetLinkPick(new LinkPickState { Owner = Docs[Active], ObjIndex = ObjIndex, OriginLevel = level.Name });
		ShowObject = false;
		_status = "Link Helper: drag tiles or click a link to set the destination";
	}

	private void RestoreLinkDialog(LinkPickState? pick)
	{
		if (pick?.Owner?.Level is not { } level || pick.ObjIndex < 0 || pick.ObjIndex >= level.Level.Objects.Count)
			return;
		if (Active < 0 || Active >= Docs.Count || Docs[Active] != pick.Owner)
			return;
		ObjIndex = pick.ObjIndex;
		_objInputs = [];
		_objSignInit = false;
		DropdownId = "";
		ShowObject = true;
	}

	private void CancelLinkPick(bool restore)
	{
		var pick = _linkPick;
		SetLinkPick(null);
		if (restore)
			RestoreLinkDialog(pick);
	}

	private void ShowLinkConfirm(int kind, string nextLevel, string nextX, string nextY, int width, int height)
	{
		if (_linkPick is not { } pick)
			return;
		pick.Confirm = true;
		pick.Drag = false;
		pick.Kind = kind;
		pick.NextLevel = nextLevel;
		pick.NextX = nextX;
		pick.NextY = nextY;
		pick.SizeW = width;
		pick.SizeH = height;
		pick.LevelIn = new InputState();
		pick.XIn = new InputState();
		pick.YIn = new InputState();
		pick.PanelOff = default;
	}

	private void AcceptLinkPick()
	{
		if (_linkPick is not { Confirm: true, Owner.Level: { } level } pick)
			return;
		if (pick.ObjIndex < 0 || pick.ObjIndex >= level.Level.Objects.Count)
		{
			SetLinkPick(null);
			return;
		}
		var item = level.Level.Objects[pick.ObjIndex];
		item.NextLevel = pick.NextLevel.Trim();
		item.NextX = pick.NextX.Trim();
		item.NextY = pick.NextY.Trim();
		level.Dirty = true;
		level.Touch();
		_status = "Link destination set";
		SetLinkPick(null);
		RestoreLinkDialog(pick);
	}

	/// <summary>Takes the player's position in play mode as the destination.</summary>
	private void PinLinkDestination()
	{
		if (_linkPick is not { } pick)
			return;
		var tileX = (int)(PlayX / 16);
		var tileY = (int)(PlayY / 16);
		var name = pick.OriginLevel;
		if (PlayingLevel is { Name: not "" } playing)
			name = playing.Name;
		ShowLinkConfirm(LinkPin, name, tileX.ToString(CultureInfo.InvariantCulture), tileY.ToString(CultureInfo.InvariantCulture), 1, 1);
	}

	private static int LinkObjectAt(LevelDocument level, int tileX, int tileY)
	{
		for (var index = 0; index < level.Level.Objects.Count; index++)
		{
			var item = level.Level.Objects[index];
			if (item.Type != LevelObjectKind.Link)
				continue;
			var width = item.Width == 0 ? 2 : item.Width;
			var height = item.Height == 0 ? 2 : item.Height;
			if (tileX >= (int)item.X && tileX < (int)item.X + width && tileY >= (int)item.Y && tileY < (int)item.Y + height)
				return index;
		}
		return -1;
	}

	/// <summary>Reads the pointer on the canvas while the link helper picks a destination.</summary>
	private void HandleLinkPickCanvas(LevelDocument level, RectI canvas, ClickInfo info)
	{
		var pick = _linkPick;
		if (pick is null || Active < 0 || Active >= Docs.Count || pick.Owner != Docs[Active])
			return;
		var absolute = info.Position + canvas.Min;
		if (absolute.In(pick.BannerRect) || absolute.In(pick.PanelRect))
			return;
		if (info.Started && info.Button == PointerButtons.Primary)
		{
			pick.Confirm = false;
			var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
			if (!ok)
				return;
			var found = LinkObjectAt(level, tx, ty);
			if (found >= 0)
			{
				var item = level.Level.Objects[found];
				var width = item.Width == 0 ? 2 : item.Width;
				var height = item.Height == 0 ? 2 : item.Height;
				ShowLinkConfirm(LinkExisting, item.NextLevel, item.NextX == "" ? "0" : item.NextX, item.NextY == "" ? "0" : item.NextY, width, height);
				return;
			}
			pick.Drag = true;
			(pick.Sx, pick.Sy, pick.Ex, pick.Ey) = (tx, ty, tx, ty);
			(pick.Cx, pick.Cy) = (info.Position.X, info.Position.Y);
		}
		if (!pick.Drag)
			return;
		if (info.Dragging || info.Released)
		{
			var (tx, ty, ok) = level.SelectedTileCoords(info.Position.X, info.Position.Y);
			if (ok)
				(pick.Ex, pick.Ey) = (tx, ty);
			(pick.Cx, pick.Cy) = (info.Position.X, info.Position.Y);
		}
		if (info.Released)
		{
			var x1 = Math.Min(pick.Sx, pick.Ex);
			var y1 = Math.Min(pick.Sy, pick.Ey);
			var x2 = Math.Max(pick.Sx, pick.Ex);
			var y2 = Math.Max(pick.Sy, pick.Ey);
			pick.Drag = false;
			ShowLinkConfirm(LinkNew, level.Name, x1.ToString(CultureInfo.InvariantCulture), y1.ToString(CultureInfo.InvariantCulture), x2 - x1 + 1, y2 - y1 + 1);
		}
	}

	/// <summary>Draws the rectangle being dragged out on the canvas.</summary>
	private void DrawLinkDrag(UiContext c, RectI canvas, LevelDocument level)
	{
		if (_linkPick is not { } pick)
			return;
		var cell = LevelDocument.Scaled(16, level.Scale);
		var x1 = canvas.Min.X + Math.Min(pick.Sx, pick.Ex) * cell + level.PanX;
		var y1 = canvas.Min.Y + Math.Min(pick.Sy, pick.Ey) * cell + level.PanY;
		var x2 = canvas.Min.X + (Math.Max(pick.Sx, pick.Ex) + 1) * cell + level.PanX;
		var y2 = canvas.Min.Y + (Math.Max(pick.Sy, pick.Ey) + 1) * cell + level.PanY;
		var r = RectI.From(x1, y1, x2, y2);
		c.MarkRect("link.dragRect", r);
		c.Fill(r, new Rgba(255, 220, 0, 46));
		c.Stroke(r, 2, new Rgba(255, 220, 0, 242));
		var label = string.Create(CultureInfo.InvariantCulture, $"{Math.Min(pick.Sx, pick.Ex)},{Math.Min(pick.Sy, pick.Ey)} → {Math.Max(pick.Sx, pick.Ex)},{Math.Max(pick.Sy, pick.Ey)}");
		var lr = RectI.From(canvas.Min.X + pick.Cx + 14, canvas.Min.Y + pick.Cy - 24, canvas.Min.X + pick.Cx + 220, canvas.Min.Y + pick.Cy - 10);
		c.Text(RectI.From(lr.Min.X + 1, lr.Min.Y + 1, lr.Max.X + 1, lr.Max.Y + 1), label, 12, new Rgba(0, 0, 0, 153), TextAlign.Start);
		c.Text(lr, label, 12, new Rgba(255, 215, 0), TextAlign.Start);
	}

	private void DrawLinkHelper(UiContext c, RectI window)
	{
		var pick = _linkPick;
		if (pick is null)
			return;
		if (pick.Owner is null || Active < 0 || Active >= Docs.Count || Docs[Active] != pick.Owner)
		{
			SetLinkPick(null);
			return;
		}
		var banner = RectI.From(window.Min.X, window.Max.Y - c.Dp(59), window.Max.X, window.Max.Y);
		pick.BannerRect = banner;
		c.MarkRect("linkBanner", banner);
		c.Fill(banner, new Rgba(20, 20, 20, 235));
		c.Fill(RectI.From(banner.Min.X, banner.Min.Y, banner.Max.X, banner.Min.Y + 2), new Rgba(255, 215, 0));
		Area("linkBannerBlock").Update(c.Frame, banner, PointerCursor.Default);
		var cy = banner.Min.Y + 2 + c.Dp(10);
		var ch = c.Dp(37);
		var yellow = new Rgba(255, 215, 0);
		if (Icon("link", yellow) is { } linkIcon)
			c.DrawImage(linkIcon, RectI.From(banner.Min.X + c.Dp(18), cy + c.Dp(10), banner.Min.X + c.Dp(34), cy + c.Dp(26)), true);
		var cancelR = RectI.From(banner.Max.X - c.Dp(18) - c.Dp(67), cy + (ch - c.Dp(22)) / 2, banner.Max.X - c.Dp(18), cy + (ch - c.Dp(22)) / 2 + c.Dp(22));
		var playR = RectI.From(cancelR.Min.X - c.Dp(14) - c.Dp(93), cy, cancelR.Min.X - c.Dp(14), cy + c.Dp(37));
		var fromText = "From: " + pick.OriginLevel;
		var fromW = c.Measure(fromText, 12, "chevyray", 1 << 20, TextAlign.Start).X;
		var fromX = playR.Min.X - c.Dp(14) - fromW;
		if (fromX < banner.Min.X + c.Dp(300))
			fromX = banner.Min.X + c.Dp(300);
		c.TextMid(RectI.From(fromX, cy, fromX + fromW, cy + ch), fromText, 12, new Rgba(0x88, 0x88, 0x88), TextAlign.Start);
		var textX = banner.Min.X + c.Dp(48);
		var textW = fromX - c.Dp(14) - textX;
		var lines = c.WrapFast("Link Helper — drag tiles or click a link to set destination. Or enter play mode and press Space to pin your position.", 12, "chevyray", textW);
		if (lines.Count > 2)
			lines = lines.GetRange(0, 2);
		var ty = cy + (ch - lines.Count * 18) / 2;
		foreach (var line in lines)
		{
			c.Text(RectI.From(textX, ty, textX + textW, ty + 18), line, 12, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Start);
			ty += 18;
		}
		bool Button(string id, string label, RectI br, Rgba bg, Rgba fg, Rgba border, PixelImage? image)
		{
			c.MarkRect("link.banner." + id, br);
			var info = Area(id).Update(c.Frame, br, PointerCursor.Pointer);
			if (info.Hover)
				bg = Lighter(bg, 16);
			c.Bevel(br, bg, border, info.Pressed && info.Hover);
			if (image is not null)
			{
				var tw = c.Measure(label, 12, "chevyray", 1 << 20, TextAlign.Start).X;
				var x = br.Min.X + (br.Dx - c.Dp(12) - c.Dp(4) - tw) / 2;
				var iy = br.Min.Y + (br.Dy - c.Dp(12)) / 2;
				c.DrawImage(image, RectI.From(x, iy, x + c.Dp(12), iy + c.Dp(12)), true);
				c.TextMid(RectI.From(x + c.Dp(16), br.Min.Y, br.Max.X, br.Max.Y), label, 12, fg, TextAlign.Start);
			}
			else
			{
				c.TextMid(br, label, 12, fg, TextAlign.Center);
			}
			return info.Clicked;
		}
		var green = new Rgba(0x7f, 0xff, 0x7f);
		if (Button("linkPlayMode", "Play Mode", playR, new Rgba(0x2a, 0x5a, 0x2a), green, new Rgba(0x3a, 0x8a, 0x3a), Icon("play", green)) && !PlayMode)
			TogglePlay();
		if (Button("linkBannerCancel", "Cancel", cancelR, new Rgba(0x44, 0x44, 0x44), new Rgba(0xe0, 0xe0, 0xe0), new Rgba(0x55, 0x55, 0x55), null))
		{
			CancelLinkPick(true);
			return;
		}
		if (pick.Confirm)
			DrawLinkConfirm(c, window, pick);
	}

	private void DrawLinkConfirm(UiContext c, RectI window, LinkPickState pick)
	{
		var h = pick.Kind != LinkNew ? c.Dp(166) : c.Dp(190);
		var left = window.Min.X + (window.Dx - c.Dp(300)) / 2;
		var baseRect = RectI.From(left, window.Max.Y - c.Dp(54) - h, left + c.Dp(300), window.Max.Y - c.Dp(54));
		var panel = baseRect.Add(pick.PanelOff);
		pick.PanelRect = panel;
		c.MarkRect("linkConfirm", panel);
		var yellow = new Rgba(255, 215, 0);
		c.Fill(panel, new Rgba(0x1e, 0x1e, 0x1e));
		c.Stroke(panel, 2, yellow);
		Area("linkPanelBlock").Update(c.Frame, panel, PointerCursor.Default);
		var title = RectI.From(panel.Min.X + 2, panel.Min.Y + 2, panel.Max.X - 2, panel.Min.Y + 2 + c.Dp(37));
		c.MarkRect("link.confirm.title", title);
		c.Fill(title, new Rgba(0x2a, 0x2a, 0x2a));
		c.Fill(RectI.From(title.Min.X, title.Max.Y - 1, title.Max.X, title.Max.Y), new Rgba(0x44, 0x44, 0x44));
		var label = "New Destination";
		PixelImage? titleIcon = null;
		switch (pick.Kind)
		{
			case LinkExisting:
				label = "Existing Link";
				titleIcon = Icon("link", yellow);
				break;
			case LinkPin:
				label = "Play Mode Pin";
				titleIcon = Icon("play", yellow);
				break;
		}
		if (pick.Kind == LinkNew)
		{
			var top = title.Min.Y + (c.Dp(37) - c.Dp(9)) / 2;
			c.Fill(RectI.From(title.Min.X + c.Dp(14), top, title.Min.X + c.Dp(23), top + c.Dp(9)), yellow);
		}
		else if (titleIcon is not null)
		{
			c.DrawImage(titleIcon, RectI.From(title.Min.X + c.Dp(14), title.Min.Y + c.Dp(12), title.Min.X + c.Dp(27), title.Min.Y + c.Dp(25)), true);
		}
		c.TextMid(RectI.From(title.Min.X + c.Dp(35), title.Min.Y, title.Max.X - c.Dp(14), title.Max.Y), label, 13, yellow, TextAlign.Start);
		c.TextMid(RectI.From(title.Max.X - c.Dp(14) - c.Dp(70), title.Min.Y, title.Max.X - c.Dp(14), title.Max.Y), "drag to move", 10, new Rgba(0x66, 0x66, 0x66), TextAlign.End);
		var drag = Area("linkPanelTitle").Update(c.Frame, title, PointerCursor.Grab);
		if (drag.Dragging)
			pick.PanelOff += drag.DragDelta;
		var bodyX = panel.Min.X + 2 + c.Dp(14);
		var inputX = bodyX + c.Dp(45);
		RectI InputRect(int index)
		{
			var y = title.Max.Y + c.Dp(9) + index * c.Dp(24);
			return RectI.From(inputX, y, panel.Max.X - 2 - c.Dp(14), y + c.Dp(20));
		}
		string[] labels = ["Level", "X", "Y"];
		InputState[] states = [pick.LevelIn, pick.XIn, pick.YIn];
		for (var index = 0; index < labels.Length; index++)
		{
			var row = InputRect(index);
			c.TextMid(RectI.From(bodyX, row.Min.Y, inputX - c.Dp(12), row.Max.Y), labels[index], 12, new Rgba(0x88, 0x88, 0x88), TextAlign.Start);
			var value = index switch { 0 => pick.NextLevel, 1 => pick.NextX, _ => pick.NextY };
			var (text, _) = c.Input(states[index], row, value, "");
			switch (index)
			{
				case 0:
					pick.NextLevel = text;
					break;
				case 1:
					pick.NextX = text;
					break;
				default:
					pick.NextY = text;
					break;
			}
			c.Stroke(row, 1, new Rgba(0x55, 0x55, 0x55));
		}
		if (pick.Kind == LinkNew)
		{
			var row = InputRect(3);
			c.TextMid(RectI.From(bodyX, row.Min.Y, inputX - c.Dp(12), row.Max.Y), "Size", 12, new Rgba(0x88, 0x88, 0x88), TextAlign.Start);
			var size = string.Create(CultureInfo.InvariantCulture, $"{pick.SizeW} × {pick.SizeH} tiles");
			c.MarkRect("link.confirm.size", RectI.From(inputX, row.Min.Y, panel.Max.X - 16, row.Max.Y));
			c.TextMid(RectI.From(inputX, row.Min.Y, panel.Max.X - 16, row.Max.Y), size, 12, new Rgba(0xaa, 0xaa, 0xaa), TextAlign.Start);
		}
		var fy = panel.Max.Y - 2 - c.Dp(39);
		c.Fill(RectI.From(panel.Min.X + 2, fy, panel.Max.X - 2, fy + 1), new Rgba(0x33, 0x33, 0x33));
		bool Button(string id, string text, RectI br, Rgba bg, Rgba fg, Rgba border)
		{
			c.MarkRect("link.confirm." + id, br);
			var info = Area("link" + id).Update(c.Frame, br, PointerCursor.Pointer);
			if (info.Hover)
				bg = Lighter(bg, 16);
			c.Bevel(br, bg, border, info.Pressed && info.Hover);
			c.TextMid(br, text, 12, fg, TextAlign.Center);
			return info.Clicked;
		}
		var by = fy + c.Dp(8);
		var acceptR = RectI.From(panel.Max.X - 2 - c.Dp(14) - c.Dp(67), by, panel.Max.X - 2 - c.Dp(14), by + c.Dp(22));
		var cancelR = RectI.From(acceptR.Min.X - c.Dp(8) - c.Dp(63), by, acceptR.Min.X - c.Dp(8), by + c.Dp(22));
		var retryR = RectI.From(cancelR.Min.X - c.Dp(8) - c.Dp(60), by, cancelR.Min.X - c.Dp(8), by + c.Dp(22));
		var gray = new Rgba(0x44, 0x44, 0x44);
		var plain = new Rgba(0xe0, 0xe0, 0xe0);
		var edge = new Rgba(0x55, 0x55, 0x55);
		if (Button("Retry", "Retry", retryR, gray, plain, edge))
		{
			pick.Confirm = false;
			pick.PanelOff = default;
			pick.LevelIn = new InputState();
			pick.XIn = new InputState();
			pick.YIn = new InputState();
		}
		if (Button("Cancel", "Cancel", cancelR, gray, plain, edge))
		{
			CancelLinkPick(true);
			return;
		}
		if (Button("Accept", "Accept", acceptR, new Rgba(0x44, 0x72, 0xc4), IconWhite, new Rgba(0x30, 0x60, 0xa0)))
			AcceptLinkPick();
	}

	private sealed class LinkPickState
	{
		public Doc? Owner;
		public int ObjIndex;
		public string OriginLevel = "";
		public bool Drag;
		public int Sx;
		public int Sy;
		public int Ex;
		public int Ey;
		public int Cx;
		public int Cy;
		public bool Confirm;
		public int Kind;
		public string NextLevel = "";
		public string NextX = "";
		public string NextY = "";
		public int SizeW;
		public int SizeH;
		public InputState LevelIn = new();
		public InputState XIn = new();
		public InputState YIn = new();
		public PointI PanelOff;
		public RectI BannerRect;
		public RectI PanelRect;
	}
}
