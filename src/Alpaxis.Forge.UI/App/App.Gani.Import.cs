using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The sprite import dialog of the animation editor: lists the bundled animations and imports the sprites of the one chosen.</summary>
	public void DrawGaniImport(UiContext c, RectI window)
	{
		var w = c.Dp(480);
		var h = Math.Min(c.Dp(520), window.Dy - 40);
		var r = Rc(window.Min.X + (window.Dx - w) / 2, window.Min.Y + (window.Dy - h) / 2, window.Min.X + (window.Dx - w) / 2 + w, window.Min.Y + (window.Dy - h) / 2 + h);
		c.MarkRect("ganiImportDialog", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.Border);
		var title = Rc(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 34);
		c.Fill(title, c.Th.DialogTitle);
		DialogHeading(c, title, "file-import", "Import Sprites from Gani", c.Metrics.BodySize);
		var list = Rc(r.Min.X + 8, title.Max.Y + 8, r.Max.X - 8, r.Max.Y - 46);
		c.Fill(list, c.Th.PanelDark);
		c.Stroke(list, 1, c.Th.Border);
		var names = Assets.ListFiles("ganis").Where(file => file.EndsWith(".gani", StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName).OfType<string>().ToList();
		var rowHeight = c.Dp(24);
		var info = Area("ganiImportList").Update(c.Frame, list, PointerCursor.Default);
		GaniImportScroll.Offset += info.Scroll.Y;
		GaniImportScroll.Clamp(Math.Max(0, names.Count * rowHeight - list.Dy));
		var y = list.Min.Y - GaniImportScroll.Offset;
		string? chosen = null;
		c.WithClip(list, () =>
		{
			foreach (var name in names)
			{
				var row = Rc(list.Min.X, y, list.Max.X, y + rowHeight);
				if (row.Max.Y > list.Min.Y && row.Min.Y < list.Max.Y)
				{
					c.Text(Rc(row.Min.X + 8, row.Min.Y, row.Max.X - 8, row.Max.Y), name, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
					if (Area("ganiImport:" + name).Update(c.Frame, row, PointerCursor.Pointer).Clicked)
						chosen ??= name;
				}
				y += rowHeight;
			}
		});
		ScrollBar(c, "ganiImportBar", list, GaniImportScroll, names.Count * rowHeight);
		if (chosen is not null)
		{
			ImportGaniSprites(chosen);
			return;
		}
		if (c.Button(Bs("ganiImportCancel"), Rc(r.Max.X - 16 - 90, r.Max.Y - 38, r.Max.X - 16, r.Max.Y - 10), "Cancel", new ButtonOptions { Kind = ButtonKind.Dialog }))
			ShowGaniImport = false;
	}

	/// <summary>Appends the sprites of a bundled animation to the active one, with new numbers and the attachments between them kept.</summary>
	/// <param name="name">The bundled animation's file name.</param>
	public void ImportGaniSprites(string name)
	{
		var (animation, view, doc) = ActiveGani();
		if (animation is null || view is null)
		{
			ShowGaniImport = false;
			return;
		}
		Animation source;
		try
		{
			source = Animation.Parse(Assets.Read("ganis/" + name) ?? throw new FileNotFoundException(name));
		}
		catch (Exception exception)
		{
			Status = "Import failed: " + exception.Message;
			return;
		}
		GaniSnapshot(animation, view);
		var next = animation.Order.Count == 0 ? 0 : animation.Order.Max() + 1;
		var remap = new Dictionary<int, int>();
		foreach (var old in source.Order.Where(old => source.Sprites.ContainsKey(old)))
			remap[old] = next++;
		foreach (var old in source.Order.Where(remap.ContainsKey))
		{
			var sprite = source.Sprites[old].Clone();
			sprite.Index = remap[old];
			sprite.Attached = [.. source.Sprites[old].Attached.Where(attach => remap.ContainsKey(attach.Index)).Select(attach => new Attach(remap[attach.Index], attach.Offset))];
			animation.Sprites[sprite.Index] = sprite;
			animation.Order.Add(sprite.Index);
		}
		if (source.Order.Count > 0 && remap.TryGetValue(source.Order[0], out var first))
			view.Selected = first;
		if (view.Selected < 0)
			view.Selected = FirstSprite(animation);
		view.ScrollToSel = true;
		view.Inputs = [];
		MarkGaniDirty(doc);
		Status = "Imported " + name;
		ShowGaniImport = false;
	}

	/// <summary>The workspace images dialog of the animation editor: picking one opens the sprite dialog with that image.</summary>
	public void DrawGaniImages(UiContext c, RectI window)
	{
		var w = c.Dp(620);
		var h = Math.Min(c.Dp(540), window.Dy - 40);
		var r = Rc(window.Min.X + (window.Dx - w) / 2, window.Min.Y + (window.Dy - h) / 2, window.Min.X + (window.Dx - w) / 2 + w, window.Min.Y + (window.Dy - h) / 2 + h);
		c.MarkRect("ganiImagesDialog", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.Border);
		var title = Rc(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 34);
		c.Fill(title, c.Th.DialogTitle);
		DialogHeading(c, title, "folder-open", "Workspace Images", c.Metrics.BodySize);
		var list = Rc(r.Min.X + 8, title.Max.Y + 8, r.Max.X - 8, r.Max.Y - 46);
		c.Fill(list, c.Th.PanelDark);
		c.Stroke(list, 1, c.Th.Border);
		var names = Assets.ListImages("images").Select(Path.GetFileName).OfType<string>().ToList();
		var cellW = c.Dp(118);
		var cellH = c.Dp(96);
		var columns = Math.Max(1, list.Dx / cellW);
		var rows = (names.Count + columns - 1) / columns;
		var info = Area("ganiImageList").Update(c.Frame, list, PointerCursor.Default);
		GaniImageScroll.Offset += info.Scroll.Y;
		GaniImageScroll.Clamp(Math.Max(0, rows * cellH - list.Dy));
		string? chosen = null;
		c.WithClip(list, () =>
		{
			for (var index = 0; index < names.Count; index++)
			{
				var column = index % columns;
				var row = index / columns;
				var cell = Rc(list.Min.X + column * cellW + 4, list.Min.Y + row * cellH + 4 - GaniImageScroll.Offset, list.Min.X + column * cellW + cellW - 4, list.Min.Y + row * cellH + cellH - 4 - GaniImageScroll.Offset);
				if (cell.Max.Y < list.Min.Y || cell.Min.Y > list.Max.Y)
					continue;
				c.Fill(cell, c.Th.PanelHeader);
				c.Stroke(cell, 1, c.Th.Border);
				if (Assets.Image("images/" + names[index]) is { } image && image.Width > 0 && image.Height > 0)
				{
					var scale = Math.Min(62.0 / image.Width, 62.0 / image.Height);
					var dw = (int)(image.Width * scale);
					var dh = (int)(image.Height * scale);
					var dx = cell.Min.X + (cell.Dx - dw) / 2;
					var dy = cell.Min.Y + 4 + (62 - dh) / 2;
					c.DrawImage(image, Rc(dx, dy, dx + dw, dy + dh), true);
				}
				c.Text(Rc(cell.Min.X + 2, cell.Max.Y - 18, cell.Max.X - 2, cell.Max.Y - 2), Ellipsis(names[index], 16), 9, c.Th.Text, TextAlign.Center);
				if (Area("ganiImage:" + names[index]).Update(c.Frame, cell, PointerCursor.Pointer).Clicked)
					chosen ??= names[index];
			}
		});
		ScrollBar(c, "ganiImageBar", list, GaniImageScroll, rows * cellH);
		if (chosen is not null)
		{
			var (animation, view, _) = ActiveGani();
			if (animation is not null && view is not null)
			{
				GaniSpriteDialogOpen(animation, view, false);
				view.SpriteSource = 0;
				SpriteDialogField(view, "image", "").SetText(chosen);
			}
			ShowGaniImages = false;
			return;
		}
		if (c.Button(Bs("ganiImagesCancel"), Rc(r.Max.X - 16 - 90, r.Max.Y - 38, r.Max.X - 16, r.Max.Y - 10), "Cancel", new ButtonOptions { Kind = ButtonKind.Dialog }))
			ShowGaniImages = false;
	}
}
