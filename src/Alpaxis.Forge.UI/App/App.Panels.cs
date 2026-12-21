using System;
using System.Collections.Generic;
using System.Globalization;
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
	private readonly ScrollState _layersScroll = new();
	private readonly List<PixelImage> _thumbs = [];
	private (LevelDocument? Document, int Revision) _thumbsFor;

	/// <summary>The scroll of the NPC list.</summary>
	public int NpcScroll { get; set; }

	/// <summary>Draws a scrollbar at the right edge of an area and keeps an offset within the content.</summary>
	public void ScrollBar(UiContext c, string id, RectI area, ScrollState scroll, int content)
	{
		var limit = Math.Max(0, content - area.Dy);
		scroll.Offset = Clamp(scroll.Offset, 0, limit);
		if (limit == 0)
			return;
		var track = RectI.From(area.Max.X - c.Dp(7), area.Min.Y, area.Max.X, area.Max.Y);
		c.MarkRect(id, track);
		var next = Clamp(c.Scrollbar(Bs(id), track, scroll.Offset, content, area.Dy), 0, limit);
		if (next != scroll.Offset)
		{
			scroll.Offset = next;
			c.Invalidate();
		}
	}

	private void DrawBuiltInPanel(UiContext c, RectI r, LevelDocument level)
	{
		var group = RectI.From(r.Min.X + 16, r.Min.Y + 16, r.Min.X + 16 + 233, r.Min.Y + 16 + 275);
		c.Fill(group, c.Th.Panel);
		c.Stroke(group, 1, c.Th.Border);
		c.Text(RectI.From(group.Min.X + 9, group.Min.Y + 9, group.Max.X - 8, group.Min.Y + 27), "Built-In Objects", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var y = group.Min.Y + 35;
		const int Width = 106;
		const int Height = 79;
		const int Gap = 4;
		(string Id, string Label, string Image)[] objects = [("placeBaddy", "Baddy", "baddy.png"), ("placeNPC", "NPC", "npc.png"), ("placeCharacter", "Character", "no.png"), ("placeChest", "Chest", "chest.png"), ("placeSign", "Sign", "sign.png"), ("placeLink", "Link", "")];
		for (var index = 0; index < objects.Length; index++)
		{
			var (id, label, imageName) = objects[index];
			var column = index % 2;
			var row = index / 2;
			var height = row > 0 ? 68 : Height;
			var rect = RectI.From(group.Min.X + 9 + column * (Width + Gap), y + row * (Height + Gap), group.Min.X + 9 + column * (Width + Gap) + Width, y + row * (Height + Gap) + height);
			var active = PendingBuiltin == id;
			var blocked = ZeldaBlocked(level, id);
			var dimmed = blocked && id != "placeCharacter" ? 0.35 : 1.0;
			if (c.Button(Bs(id), rect, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Active = active, ActiveFill = new Rgba(0x2a, 0x4a, 0x6a), Disabled = blocked }) && !blocked)
				DropOrArm(level, id, Bs(id).Area.LastPos, label);
			var image = imageName == "" ? null : Assets.Image("images/" + imageName);
			var source = default(RectI);
			var size = new PointI(22, 22);
			if (id == "placeCharacter")
			{
				if (Art.TryOpponent(LevelArt.OpponentCharacter, out var sheet, out source) && !source.IsEmpty)
				{
					image = sheet;
					size = new PointI(22 * source.Dx / source.Dy, size.Y);
				}
			}
			else if (id == "placeLink")
			{
				image = Icon("arrow-right", IconWhite);
				size = new PointI(16, 16);
			}
			else if (image is not null)
			{
				source = image.Bounds;
				if (id == "placeBaddy")
					size = new PointI(size.X, 22 * source.Dy / source.Dx);
			}
			var top = rect.Min.Y + (rect.Dy - size.Y - 4 - 16) / 2;
			var icon = RectI.From(0, 0, size.X, size.Y).Add(new PointI(rect.Min.X + (rect.Dx - size.X) / 2, top));
			c.MarkRect(id + ".icon", icon);
			c.WithOpacity(dimmed, () =>
			{
				if (image is not null)
				{
					if (id == "placeLink")
						c.DrawIcon(image, icon);
					else if (id == "placeCharacter")
						c.DrawSubImage(image, source, icon, true);
					else
						c.DrawImage(image, icon, true);
				}
				c.TextMid(RectI.From(rect.Min.X, icon.Max.Y + 4, rect.Max.X, icon.Max.Y + 20), label, c.Metrics.BodySize, c.Th.Text, TextAlign.Center);
			});
		}
		c.MarkRect("builtin.group", group);
		var npcs = new List<int>();
		for (var index = 0; index < level.Level.Objects.Count; index++)
			if (level.Level.Objects[index].Type == LevelObjectKind.Npc)
				npcs.Add(index);
		var rowHeight = c.Dp(20);
		var listHeight = Math.Min(Math.Max(1, npcs.Count) * rowHeight, Math.Max(rowHeight, Math.Min(c.Dp(200) - c.Dp(23), r.Max.Y - group.Max.Y - c.Dp(8) - c.Dp(36 + 23 + 10))));
		var npcGroup = RectI.From(group.Min.X, group.Max.Y + c.Dp(8), group.Max.X, group.Max.Y + c.Dp(8) + c.Dp(36 + 23 + 10) + listHeight);
		c.MarkRect("builtin.npcGroup", npcGroup);
		c.Fill(npcGroup, c.Th.Panel);
		c.Stroke(npcGroup, 1, c.Th.Border);
		var title = RectI.From(npcGroup.Min.X + 9, npcGroup.Min.Y + 11, npcGroup.Max.X - 49, npcGroup.Min.Y + 29);
		c.MarkRect("builtin.npcTitle", title);
		c.Text(title, "NPCs in Level", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var refresh = RectI.From(npcGroup.Max.X - 43, npcGroup.Min.Y + 9, npcGroup.Max.X - 9, npcGroup.Min.Y + 31);
		c.MarkRect("builtin.npcRefresh", refresh);
		if (c.Button(Bs("refreshNPCList"), refresh, "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon("sync", IconWhite), IconSize = 12, Tooltip = "Refresh" }))
			_status = "Refreshed NPC list";
		var table = RectI.From(npcGroup.Min.X + 10, npcGroup.Min.Y + 36, npcGroup.Max.X - 10, npcGroup.Min.Y + 59);
		c.MarkRect("builtin.npcTable", table);
		c.Fill(table, c.Th.PanelHeader);
		c.Stroke(table, 1, c.Th.Border);
		int[] xs = [table.Min.X + 6, table.Min.X + 59, table.Min.X + 111];
		string[] heads = ["X", "Y", "Image"];
		for (var index = 0; index < 3; index++)
			c.TextMid(RectI.From(xs[index], table.Min.Y, table.Max.X - 3, table.Max.Y), heads[index], c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		var list = RectI.From(table.Min.X, table.Max.Y, table.Max.X, table.Max.Y + listHeight);
		c.MarkRect("builtin.npcList", list);
		c.Fill(list, c.Th.PanelDark);
		c.Stroke(list, 1, c.Th.Border);
		if (npcs.Count == 0)
		{
			c.TextMid(RectI.From(xs[0], list.Min.Y, list.Max.X - 3, list.Max.Y), "No NPCs", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
			return;
		}
		var maxScroll = Math.Max(0, npcs.Count * rowHeight - listHeight);
		var delta = Area("npcList.scroll").UpdateScroll(c.Frame, list);
		NpcScroll = Clamp(NpcScroll + delta, 0, maxScroll);
		c.WithClip(list, () =>
		{
			for (var n = 0; n < npcs.Count; n++)
			{
				var index = npcs[n];
				var item = level.Level.Objects[index];
				var row = RectI.From(list.Min.X, list.Min.Y + n * rowHeight - NpcScroll, list.Max.X, list.Min.Y + (n + 1) * rowHeight - NpcScroll);
				if (row.Max.Y <= list.Min.Y || row.Min.Y >= list.Max.Y)
					continue;
				var info = Area("npcRow" + index.ToString(CultureInfo.InvariantCulture)).Update(c.Frame, row.Intersect(list), PointerCursor.Pointer);
				if (SelectedObject == index)
					c.Fill(row, new Rgba(0x2a, 0x4a, 0x6a));
				c.TextMid(RectI.From(xs[0], row.Min.Y, xs[1] - 3, row.Max.Y), GoNumber.FormatG(item.X), c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				c.TextMid(RectI.From(xs[1], row.Min.Y, xs[2] - 3, row.Max.Y), GoNumber.FormatG(item.Y), c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				c.WithClip(RectI.From(xs[2], row.Min.Y, list.Max.X - 3, row.Max.Y), () => c.TextMid(RectI.From(xs[2], row.Min.Y, xs[2] + 2000, row.Max.Y), item.Image, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start));
				if (info.Clicked)
				{
					var zoom = level.Scale;
					SelectedObject = index;
					SelectedObjects.Clear();
					SelectedObjects.Add(index);
					var at = level.Placed(item);
					level.PanX = CanvasRect.Dx / 2 - LevelDocument.Scaled((int)(at.X * 16), zoom);
					level.PanY = CanvasRect.Dy / 2 - LevelDocument.Scaled((int)(at.Y * 16), zoom);
				}
				if (info.Double && Active >= 0 && Active < Docs.Count)
					OpenNpcEditor(Docs[Active], index);
			}
		});
		if (maxScroll > 0)
			NpcScroll = Clamp(c.Scrollbar(Bs("npcListBar"), RectI.From(list.Max.X - 7, list.Min.Y, list.Max.X, list.Max.Y), NpcScroll, npcs.Count * rowHeight, listHeight), 0, maxScroll);
	}

	private void DrawLayersPanel(UiContext c, RectI r, LevelDocument level)
	{
		var top = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 35);
		c.MarkRect("layers.toolbar", top);
		c.Fill(top, c.Th.PanelHeader);
		c.Fill(RectI.From(top.Min.X, top.Max.Y - 1, top.Max.X, top.Max.Y), c.Th.Border);
		var add = RectI.From(top.Min.X + 6, top.Min.Y + 5, top.Min.X + 50, top.Min.Y + 29);
		var delete = RectI.From(top.Min.X + 54, top.Min.Y + 5, top.Min.X + 113, top.Min.Y + 29);
		c.MarkRect("layers.add", add);
		c.MarkRect("layers.delete", delete);
		if (c.Button(Bs("addLayer"), add, "Add", new ButtonOptions { Kind = ButtonKind.Small }))
		{
			level.Level.Layers.Add(level.Level.NewLayer());
			level.Layer = level.Level.Layers.Count - 1;
			level.Dirty = true;
			level.Touch();
		}
		if (c.Button(Bs("deleteLayer"), delete, "Delete", new ButtonOptions { Kind = ButtonKind.Small }) && level.Level.Layers.Count > 1 && level.Layer >= 0 && level.Layer < level.Level.Layers.Count)
		{
			level.Level.Layers.RemoveAt(level.Layer);
			if (level.Layer >= level.Level.Layers.Count)
				level.Layer = level.Level.Layers.Count - 1;
			level.Dirty = true;
			level.Touch();
		}
		var list = RectI.From(r.Min.X, top.Max.Y, r.Max.X, r.Max.Y);
		c.Fill(list, c.Th.Panel);
		c.MarkRect("layers.list", list);
		var content = RectI.From(list.Min.X + 4, list.Min.Y + 4, list.Max.X - 4, list.Max.Y - 4);
		const int RowHeight = 78;
		var rowsHeight = level.Level.Layers.Count * RowHeight + Math.Max(0, level.Level.Layers.Count - 1) * 3;
		var maxScroll = Math.Max(0, rowsHeight - content.Dy);
		var info = Area("layersList").Update(c.Frame, content);
		if (info.Scroll.Y != 0)
			_layersScroll.Offset += info.Scroll.Y;
		_layersScroll.Clamp(maxScroll);
		var y = content.Min.Y - _layersScroll.Offset;
		if (_thumbsFor.Document != level || _thumbsFor.Revision != level.Revision || _thumbs.Count != level.Level.Layers.Count)
		{
			_thumbsFor = (level, level.Revision);
			_thumbs.Clear();
			for (var index = 0; index < level.Level.Layers.Count; index++)
			{
				var thumb = level.LayerThumb(index);
				thumb.Retained = true;
				_thumbs.Add(thumb);
			}
		}
		for (var index = 0; index < level.Level.Layers.Count; index++)
		{
			var row = RectI.From(content.Min.X, y, content.Max.X, y + RowHeight);
			c.MarkRect("layers.row:" + index.ToString(CultureInfo.InvariantCulture), row);
			if (row.Overlaps(content))
				DrawLayerRow(c, level, index, row, content, maxScroll);
			y += RowHeight + 3;
		}
		ScrollBar(c, "layersBar", RectI.From(content.Min.X, content.Min.Y, list.Max.X, content.Max.Y), _layersScroll, rowsHeight);
	}

	private void DrawLayerRow(UiContext c, LevelDocument level, int index, RectI row, RectI content, int maxScroll)
	{
		var number = index.ToString(CultureInfo.InvariantCulture);
		var info = Area("layer:" + number).Update(c.Frame, row, PointerCursor.Pointer);
		if (info.Scroll.Y != 0)
		{
			_layersScroll.Offset += info.Scroll.Y;
			_layersScroll.Offset = Math.Max(0, Math.Min(maxScroll, _layersScroll.Offset));
		}
		if (index == level.Layer)
		{
			c.Fill(row, new Rgba(0x1e, 0x3a, 0x5f));
			c.Stroke(row, 1, new Rgba(0x44, 0x72, 0xc4));
		}
		else
		{
			c.Fill(row, c.Th.Panel);
			c.Stroke(row, 1, c.Th.Border);
		}
		const int RowHeight = 78;
		var boxTop = row.Min.Y + (RowHeight - 13 + 1) / 2;
		var box = RectI.From(row.Min.X + 7, boxTop, row.Min.X + 20, boxTop + 13);
		c.MarkRect("layers.vis:" + number, box);
		if (index < level.Visible.Length && level.Visible[index])
		{
			c.Fill(box, new Rgba(0x00, 0x75, 0xff));
			c.CheckMark(box, IconWhite);
		}
		else
		{
			c.Fill(box, c.Th.InputBg);
			c.Stroke(box, 1, c.Th.BorderHover);
		}
		var thumb = RectI.From(row.Min.X + 26, row.Min.Y + 6, row.Min.X + 92, row.Min.Y + 72);
		c.MarkRect("layers.thumb:" + number, thumb);
		c.Fill(thumb, c.Th.PanelDark);
		if (index < _thumbs.Count)
			c.DrawImageRect(_thumbs[index], RectI.From(0, 0, 64, 64), thumb.Inset(1), true);
		c.Stroke(thumb, 1, c.Th.PanelDark);
		c.TextMid(RectI.From(thumb.Max.X + 6, row.Min.Y, row.Max.X - 35, row.Max.Y), "Layer " + number, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		c.MarkRect("layers.label:" + number, RectI.From(thumb.Max.X + 6, row.Min.Y, row.Max.X - 35, row.Max.Y));
		var up = RectI.From(row.Max.X - 29, row.Min.Y + 18, row.Max.X - 7, row.Min.Y + 38);
		var down = RectI.From(row.Max.X - 29, row.Min.Y + 40, row.Max.X - 7, row.Min.Y + 60);
		c.MarkRect("layers.up:" + number, up);
		c.MarkRect("layers.down:" + number, down);
		if (LayerArrow(c, "layerUp:" + number, up, "chevron-up") && index < level.Level.Layers.Count - 1)
			SwapLayers(level, index, index + 1);
		if (LayerArrow(c, "layerDown:" + number, down, "chevron-down") && index > 0)
			SwapLayers(level, index, index - 1);
		if (info.Clicked)
		{
			if ((info.Position + row.Min).In(box))
			{
				if (index < level.Visible.Length)
				{
					level.Visible[index] = !level.Visible[index];
					level.Touch();
				}
			}
			else
			{
				level.Layer = index;
			}
		}
	}

	private static void SwapLayers(LevelDocument level, int index, int other)
	{
		(level.Level.Layers[index], level.Level.Layers[other]) = (level.Level.Layers[other], level.Level.Layers[index]);
		if (level.Layer == index)
			level.Layer = other;
		else if (level.Layer == other)
			level.Layer = index;
		level.Dirty = true;
		level.Touch();
	}

	private bool LayerArrow(UiContext c, string id, RectI rect, string iconName)
	{
		var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
		c.Fill(rect, info.Hover ? c.Th.PanelRaised : c.Th.PanelHeader);
		c.Stroke(rect, 1, c.Th.Border);
		c.DrawIcon(Icon(iconName, IconWhite), RectI.From(rect.Min.X + 5, rect.Min.Y + 4, rect.Max.X - 5, rect.Max.Y - 4));
		return info.Clicked;
	}
}
