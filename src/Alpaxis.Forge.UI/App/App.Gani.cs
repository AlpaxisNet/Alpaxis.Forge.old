using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Rgba GaniDark = new(0x0a, 0x0a, 0x0a);
	private static readonly Rgba GaniEdge = new(0x40, 0x40, 0x40);
	private static readonly Rgba GaniGreen = new(0x00, 0xff, 0x00);

	private GaniRenderer? _ganiRenderer;
	private GaniDrawer? _ganiDrawer;
	private Sprite? _ganiClipboard;

	/// <summary>The revision of the animations: it grows with every edit and invalidates cached pictures.</summary>
	public int GaniRevision { get; set; }

	/// <summary>Whether the dialog that imports sprites from another animation is open.</summary>
	public bool ShowGaniImport { get; set; }

	/// <summary>The scroll of that dialog.</summary>
	public ScrollState GaniImportScroll { get; } = new();

	/// <summary>Whether the dialog that browses the workspace images is open.</summary>
	public bool ShowGaniImages { get; set; }

	/// <summary>The scroll of that dialog.</summary>
	public ScrollState GaniImageScroll { get; } = new();

	/// <summary>The sprite types a sprite can come from.</summary>
	public static readonly string[] SpriteTypes = ["CUSTOM", "SPRITES", "BODY", "HEAD", "SWORD", "SHIELD", "HORSE", "PICS", "ATTR1", "ATTR2", "ATTR3", "PARAM1"];

	/// <summary>The renderer that finds the pictures of sprites.</summary>
	public GaniRenderer GaniRenderer => _ganiRenderer ??= new GaniRenderer(Assets);

	private GaniDrawer GaniDraw => _ganiDrawer ??= new GaniDrawer(GaniRenderer);

	/// <summary>The animation, its view and the document of the active tab; the view is made when the document has none.</summary>
	public (Animation? Animation, GaniView? View, Doc? Doc) ActiveGani()
	{
		if (Active < 0 || Active >= Docs.Count)
			return (null, null, null);
		var doc = Docs[Active];
		if (doc.Kind != DocKind.Gani)
			return (null, null, doc);
		doc.GaniView ??= new GaniView();
		return (doc.Gani, doc.GaniView, doc);
	}

	/// <summary>A view for a new animation document.</summary>
	public static GaniView NewGaniView(Animation animation)
	{
		var view = new GaniView();
		if (animation.SingleDir)
			view.Dir = 0;
		view.Selected = FirstSprite(animation);
		return view;
	}

	/// <summary>The direction an animation is edited in: the only one when it has a single direction.</summary>
	public static int GaniEffectiveDir(Animation? animation, int dir)
	{
		if (animation is { SingleDir: true })
			return 0;
		return dir < 0 || dir > 3 ? 2 : dir;
	}

	/// <summary>Gives a single-direction animation four directions; those without sprites start as copies of the one it has.</summary>
	public static void GaniFourDirections(Animation animation, GaniView view)
	{
		foreach (var frame in animation.Frames)
			for (var dir = 1; dir < 4; dir++)
				if (frame.Dirs[dir].Count == 0)
					frame.Dirs[dir] = [.. frame.Dirs[0].Select(piece => piece.Clone())];
		animation.SingleDir = false;
		view.Dir = 2;
	}

	/// <summary>The first sprite of an animation, or -1.</summary>
	public static int FirstSprite(Animation animation) => animation.Order.Count > 0 ? animation.Order[0] : -1;

	/// <summary>A number the way it is written in fields.</summary>
	private static string G(double value) => value.ToString("R", CultureInfo.InvariantCulture);

	private static bool TryInt(string text, out int value) => int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

	private static bool TryDouble(string text, out double value) => double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

	private static RectI Rc(int x0, int y0, int x1, int y1) => RectI.From(x0, y0, x1, y1);

	/// <summary>The name of a direction.</summary>
	public static string DirName(int dir) => dir switch
	{
		0 => "UP",
		1 => "LEFT",
		3 => "RIGHT",
		_ => "DOWN",
	};

	private InputState GaniField(GaniView view, string key, string? initial = null)
	{
		if (!view.Inputs.TryGetValue(key, out var state))
		{
			state = new InputState();
			if (initial is not null)
				state.SetText(initial);
			view.Inputs[key] = state;
		}
		return state;
	}

	private static void SyncInput(UiContext c, InputState? state, string text)
	{
		if (state is null || c.Focused(state) || state.Editor.Text == text)
			return;
		state.SetText(text);
	}

	/// <summary>Marks the animation of a document as changed.</summary>
	public void MarkGaniDirty(Doc? doc)
	{
		GaniRevision++;
		if (doc is null)
			return;
		doc.GaniDirty = true;
		doc.Title = "*" + doc.Title.TrimStart('*');
	}

	private void GaniDirtyNow() => MarkGaniDirty(Active >= 0 && Active < Docs.Count ? Docs[Active] : null);

	/// <summary>Remembers the animation before an edit so that it can be undone.</summary>
	public void GaniSnapshot(Animation animation, GaniView view)
	{
		GaniRevision++;
		view.Undo.Add(animation.Clone());
		view.UndoDesc.Add("Edit");
		if (view.Undo.Count > 100)
		{
			view.Undo.RemoveRange(0, view.Undo.Count - 100);
			if (view.UndoDesc.Count > 100)
				view.UndoDesc.RemoveRange(0, view.UndoDesc.Count - 100);
		}
		view.Redo = [];
	}

	/// <summary>Takes back the last edit.</summary>
	public void GaniUndo(Animation animation, GaniView view)
	{
		if (view.Undo.Count == 0)
			return;
		view.Redo.Add(animation.Clone());
		var previous = view.Undo[^1];
		view.Undo.RemoveAt(view.Undo.Count - 1);
		if (view.UndoDesc.Count > 0)
			view.UndoDesc.RemoveAt(view.UndoDesc.Count - 1);
		Docs[Active].Gani = previous;
	}

	/// <summary>Does again what was taken back.</summary>
	public void GaniRedo(Animation animation, GaniView view)
	{
		if (view.Redo.Count == 0)
			return;
		view.Undo.Add(animation.Clone());
		view.UndoDesc.Add("Redo");
		var next = view.Redo[^1];
		view.Redo.RemoveAt(view.Redo.Count - 1);
		Docs[Active].Gani = next;
	}

	/// <summary>The name a sprite's source is shown under.</summary>
	public static string SpriteTypeName(Sprite sprite) => sprite.Type;

	/// <summary>Moves a sprite to the next source in the list.</summary>
	public static void CycleSpriteType(Sprite sprite)
	{
		var current = SpriteTypeName(sprite);
		var index = Math.Max(0, Array.IndexOf(SpriteTypes, current));
		index = (index + 1) % SpriteTypes.Length;
		var type = SpriteTypes[index];
		sprite.Type = type;
		if (type == "CUSTOM" && sprite.CustomImage == "")
			sprite.CustomImage = "sprites.png";
	}

	/// <summary>Shortens a text to a number of characters, ending in an ellipsis.</summary>
	public static string Ellipsis(string text, int count) => text.Length <= count ? text : text[..(count - 1)] + "…";

	private void DrawGani(UiContext c, RectI r)
	{
		var (animation, view, _) = ActiveGani();
		if (animation is null || view is null)
		{
			DrawEmpty(c, r);
			return;
		}
		var y = r.Min.Y;
		var toolbarHeight = c.Dp(52);
		var tabsHeight = c.Dp(32);
		DrawMainToolbar(c, Rc(r.Min.X, y, r.Max.X, y + toolbarHeight));
		y += toolbarHeight;
		DrawDocTabs(c, Rc(r.Min.X, y, r.Max.X, y + tabsHeight));
		y += tabsHeight;
		var timelineHeight = c.Dp(222);
		if (!TimelinePreviews)
			timelineHeight = c.Dp(150);
		var main = Rc(r.Min.X, y, r.Max.X, r.Max.Y - timelineHeight);
		var timeline = Rc(r.Min.X, main.Max.Y + 4, r.Max.X, r.Max.Y);
		c.MarkRect("gani.main", main);
		c.MarkRect("gani.timeline", timeline);
		DrawGaniMain(c, main, animation, view);
		DrawGaniTimeline(c, timeline, animation, view);
		if (view.SpriteDialog)
			DrawGaniSpriteDialog(c, r, animation, view);
		AdvanceGaniPlayback(c, animation, view);
	}

	/// <summary>Playback advances from the current animation time.</summary>
	private void AdvanceGaniPlayback(UiContext c, Animation animation, GaniView view)
	{
		if (animation.Movie)
		{
			var count = animation.FrameCount;
			if (count <= 0)
				count = 100;
			if (view.Frame >= count)
				view.Frame = count - 1;
			if (view.Playing)
			{
				var last = count - 1;
				if (animation.Loop)
					last = count;
				double ms = (c.Frame.Now - view.PlayStart).TotalSeconds * 1000;
				double total = (last + 1) * 50;
				if (ms >= total)
				{
					if (animation.Loop)
					{
						ms %= total;
					}
					else
					{
						view.Playing = false;
						ms = last * 50.0;
					}
				}
				view.MovieTime = Math.Min(last, ms / 50);
				var frame = Math.Min(count - 1, (int)view.MovieTime);
				if (frame != view.Frame)
				{
					if (frame < view.Frame)
						view.MovieSfx.Clear();
					view.Frame = frame;
				}
			}
		}
		else if (view.Playing && animation.Frames.Count > 0)
		{
			var ms = (int)(c.Frame.Now - view.PlayStart).TotalMilliseconds;
			view.Frame = animation.FrameAt(ms);
			if (view.Frame != view.LastSoundFrame)
			{
				view.LastSoundFrame = view.Frame;
				if (view.Frame >= 0 && view.Frame < animation.Frames.Count && animation.Frames[view.Frame].Sounds.Count > 0)
					PlaySoundNamed(animation.Frames[view.Frame].Sounds[0].FileName, 1);
			}
		}
	}

	/// <summary>Plays a bundled sound by name; a missing sound is ignored.</summary>
	public void PlaySoundNamed(string name, double rate)
	{
		if (name == "")
			return;
		if (!name.Contains('.'))
			name += ".wav";
		var candidates = new List<string> { name, "sounds/" + name };
		if (!name.StartsWith("sounds/", StringComparison.Ordinal))
			candidates.Add("sounds/" + Alpaxis.Forge.Text.GoPath.Base(name));
		foreach (var candidate in candidates)
		{
			var data = Assets.Read(candidate);
			if (data is { Length: > 0 })
			{
				Host.PlaySound(data, rate);
				return;
			}
		}
	}

	private void DrawGaniSpriteToolbar(UiContext c, RectI r)
	{
		c.Fill(r, c.Th.PanelHeader);
		c.Fill(Rc(r.Min.X, r.Max.Y - 1, r.Max.X, r.Max.Y), c.Th.PanelDark);
		var x = r.Min.X + 8;
		var y = r.Min.Y + 8;
		var size = c.Dp(32);
		(string Id, string Icon, string Tip)[] icons =
		[
			("gsAdd", "plus", "Add New Sprite - select a region from an image"),
			("gsEdit", "pencil", "Edit Sprite - modify the selected sprite's image region"),
			("gsImport", "file-import", "Import Sprites - import sprite definitions from another .gani file"),
			("gsCopy", "copy", "Copy Sprite - copy to clipboard for pasting into another tab"),
			("gsPaste", "paste", "Paste Sprite - paste a copied sprite definition"),
			("gsDelete", "trash", "Delete Sprite - remove the selected sprite definition"),
			("gsBrowse", "folder-open", "Browse Workspace - browse images and ganis from the loaded workspace"),
		];
		foreach (var (id, icon, tip) in icons)
		{
			var rect = Rc(x, y, x + size, y + size);
			c.MarkRect("ganiSpriteToolbar:" + id, rect);
			if (c.Button(Bs(id), rect, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(icon, IconWhite), IconSize = 16, Tooltip = tip }))
			{
				var (animation, view, _) = ActiveGani();
				if (animation is not null && view is not null)
					GaniSpriteAction(animation, view, id);
			}
			x += size + 4;
		}
	}

	private void DrawGaniDirection(UiContext c, RectI r, GaniView view)
	{
		var bar = Rc(r.Min.X + 1, r.Min.Y, r.Max.X - 10, r.Max.Y);
		c.Fill(bar, c.Th.PanelHeader);
		c.Fill(Rc(bar.Min.X, bar.Max.Y - 1, bar.Max.X, bar.Max.Y), c.Th.PanelDark);
		c.MarkRect("ganiDirectionBar", bar);
		c.Text(Rc(bar.Min.X + 8, bar.Min.Y + 14, bar.Min.X + 70, bar.Min.Y + 32), "Direction:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var dropdown = Rc(bar.Min.X + 71, bar.Min.Y + 8, bar.Max.X - 8, bar.Min.Y + 38);
		c.MarkRect("ganiDirectionDropdown", dropdown);
		DropdownButton(c, "ganiDir", dropdown, DirName(view.Dir), ["UP", "LEFT", "DOWN", "RIGHT"], view.Dir, index => view.Dir = index);
	}

	private void DrawGaniMain(UiContext c, RectI r, Animation animation, GaniView view)
	{
		var split = c.Dp(4);
		var leftWidth = c.Dp(270);
		var rightWidth = c.Dp(250);
		if (r.Dx < c.Dp(560))
		{
			leftWidth = r.Dx / 2;
			rightWidth = 0;
		}
		if (view.PanelsHidden)
		{
			leftWidth = 0;
			rightWidth = 0;
			split = 0;
		}
		var left = Rc(r.Min.X, r.Min.Y, r.Min.X + leftWidth, r.Max.Y);
		var splitLeft = Rc(left.Max.X, r.Min.Y, left.Max.X + split, r.Max.Y);
		var right = Rc(r.Max.X - rightWidth, r.Min.Y, r.Max.X, r.Max.Y);
		var splitRight = Rc(right.Min.X - split, r.Min.Y, right.Min.X, r.Max.Y);
		var center = Rc(splitLeft.Max.X, r.Min.Y, splitRight.Min.X, r.Max.Y);
		c.MarkRect("gani.left", left);
		c.MarkRect("gani.center", center);
		c.MarkRect("gani.right", right);
		c.Fill(splitLeft, GaniDark);
		c.Fill(Rc(splitLeft.Min.X, splitLeft.Min.Y, splitLeft.Min.X + 1, splitLeft.Max.Y), GaniEdge);
		c.Fill(splitRight, GaniDark);
		c.Fill(Rc(splitRight.Min.X, splitRight.Min.Y, splitRight.Min.X + 1, splitRight.Max.Y), GaniEdge);
		if (!view.PanelsHidden)
			DrawGaniSprites(c, left, animation, view);
		DrawGaniCanvas(c, center, animation, view);
		if (!view.PanelsHidden)
			DrawGaniSettings(c, right, animation, view);
	}

	private void DrawSpriteThumb(UiContext c, Animation animation, Sprite sprite, RectI card, string markName)
	{
		var image = GaniRenderer.ImageFor(animation, sprite);
		if (image is null)
			return;
		var source = Rc(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Top + sprite.Height);
		var area = Rc(card.Min.X + 9, card.Min.Y + 9, card.Min.X + 73, card.Min.Y + 73);
		var scale = 1.0;
		if (sprite.Width > 64 || sprite.Height > 64)
			scale = Math.Min(64.0 / Math.Max(1, sprite.Width), 64.0 / Math.Max(1, sprite.Height));
		var w = Math.Max(1, GoMath.RoundToInt(sprite.Width * scale));
		var h = Math.Max(1, GoMath.RoundToInt(sprite.Height * scale));
		var dest = Rc(area.Min.X + (area.Dx - w) / 2, area.Min.Y + (area.Dy - h) / 2, area.Min.X + (area.Dx - w) / 2 + w, area.Min.Y + (area.Dy - h) / 2 + h);
		if (markName != "")
			c.MarkRect(markName, dest);
		c.DrawSubImage(image, source, dest, true);
	}

	private void DrawGaniSprites(UiContext c, RectI r, Animation animation, GaniView view)
	{
		c.Fill(r, c.Th.Panel);
		c.Fill(Rc(r.Max.X - 1, r.Min.Y, r.Max.X, r.Max.Y), c.Th.Border);
		var toolbarHeight = c.Dp(49);
		DrawGaniSpriteToolbar(c, Rc(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + toolbarHeight));
		var list = Rc(r.Min.X, r.Min.Y + toolbarHeight, r.Max.X - 1, r.Min.Y + toolbarHeight + c.Dp(220));
		c.Fill(list, c.Th.PanelDark);
		var gap = c.Dp(4);
		var cardHeight = c.Dp(105);
		var innerWidth = list.Dx - 8;
		var cols = Math.Max(1, (innerWidth + gap) / (c.Dp(64) + gap));
		var cardWidth = (innerWidth - (cols - 1) * gap) / cols;
		var rows = (animation.Order.Count + cols - 1) / cols;
		var contentHeight = list.Dy - 8;
		var needScroll = rows * cardHeight + Math.Max(0, rows - 1) * gap > contentHeight;
		if (needScroll)
		{
			innerWidth -= 10;
			cols = Math.Max(1, (innerWidth + gap) / (c.Dp(64) + gap));
			cardWidth = (innerWidth - (cols - 1) * gap) / cols;
			rows = (animation.Order.Count + cols - 1) / cols;
		}
		var cellWidth = cardWidth + gap;
		var cellHeight = cardHeight + gap;
		var maxScroll = Math.Max(0, rows * cardHeight + Math.Max(0, rows - 1) * gap - contentHeight);
		var info = Area("ganiSpriteList").Update(c.Frame, list, PointerCursor.Default);
		if (info.Scroll.Y != 0)
			view.SpriteScroll.Offset += info.Scroll.Y;
		view.SpriteScroll.Clamp(maxScroll);
		if (view.ScrollToSel && view.Selected >= 0)
		{
			for (var i = 0; i < animation.Order.Count; i++)
			{
				if (animation.Order[i] == view.Selected)
				{
					var row = i / Math.Max(1, cols);
					var target = row * cellHeight - list.Dy / 2;
					view.SpriteScroll.Offset = Clamp(target, 0, maxScroll);
					break;
				}
			}
			view.ScrollToSel = false;
		}
		var hover = -1;
		if (info.Hover)
		{
			var col = (info.Position.X - 4) / Math.Max(1, cellWidth);
			var row = (info.Position.Y - 4 + view.SpriteScroll.Offset) / Math.Max(1, cellHeight);
			if (col >= 0 && col < cols && row >= 0)
			{
				var index = row * cols + col;
				if (index >= 0 && index < animation.Order.Count)
					hover = index;
			}
		}
		c.WithClip(list, () =>
		{
			for (var i = 0; i < animation.Order.Count; i++)
			{
				var id = animation.Order[i];
				if (!animation.Sprites.TryGetValue(id, out var sprite))
					continue;
				var col = i % cols;
				var row = i / cols;
				var card = Rc(list.Min.X + 4 + col * cellWidth, list.Min.Y + 4 + row * cellHeight - view.SpriteScroll.Offset, list.Min.X + 4 + col * cellWidth + cardWidth, list.Min.Y + 4 + row * cellHeight + cardHeight - view.SpriteScroll.Offset);
				c.MarkRect("gani.sprite:" + id, card);
				c.Fill(card, c.Th.SpriteBg);
				if (id == view.Selected)
				{
					c.Stroke(card, 2, c.Th.SpriteSelected);
				}
				else
				{
					c.Stroke(card, 1, GaniDark);
					c.Fill(Rc(card.Min.X, card.Min.Y, card.Max.X, card.Min.Y + 1), GaniEdge);
					c.Fill(Rc(card.Min.X, card.Min.Y, card.Min.X + 1, card.Max.Y), GaniEdge);
					if (i == hover)
						c.Fill(card, new Rgba(0xff, 0xff, 0xff, 0x10));
				}
				DrawSpriteThumb(c, animation, sprite, card, "gani.spriteThumb:" + id);
				c.TextMid(Rc(card.Min.X, card.Min.Y + 80, card.Max.X, card.Min.Y + 98), id.ToString(CultureInfo.InvariantCulture), 12, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Center);
			}
		});
		ScrollBar(c, "ganiSpriteBar", list, view.SpriteScroll, maxScroll + list.Dy);
		var absolute = info.Position + list.Min;
		int SpriteIndexAt(PointI p)
		{
			var col = (p.X - list.Min.X - 4) / Math.Max(1, cellWidth);
			var row = (p.Y - list.Min.Y - 4 + view.SpriteScroll.Offset) / Math.Max(1, cellHeight);
			if (!p.In(list) || col < 0 || col >= cols || row < 0)
				return -1;
			var index = row * cols + col;
			return index < 0 || index >= animation.Order.Count ? -1 : index;
		}
		if (info.Started && !animation.Movie)
		{
			var index = SpriteIndexAt(absolute);
			if (index >= 0)
			{
				view.Selected = animation.Order[index];
				view.PieceSel = -1;
				view.InsertSprite = view.Selected;
				view.InsertFromList = true;
				view.InsertX = absolute.X;
				view.InsertY = absolute.Y;
				view.InsertHover = absolute.In(view.CanvasRect);
				view.Inputs = [];
			}
		}
		if (view.InsertFromList)
		{
			if (info.Pressed || info.Dragging)
			{
				view.InsertX = absolute.X;
				view.InsertY = absolute.Y;
				view.InsertHover = absolute.In(view.CanvasRect);
			}
			if (info.Released)
			{
				if (absolute.In(view.CanvasRect))
					GaniInsertPiece(animation, view, absolute);
				view.InsertFromList = false;
				if (!absolute.In(view.CanvasRect))
					view.InsertHover = false;
			}
		}
		if (info.Clicked && absolute.In(list))
		{
			var index = SpriteIndexAt(absolute);
			if (index >= 0)
			{
				view.Selected = animation.Order[index];
				view.PieceSel = -1;
				view.InsertSprite = view.Selected;
				view.InsertFromList = false;
				view.Inputs = [];
				if (info.Double && animation.Sprites.ContainsKey(view.Selected))
					GaniSpriteDialogOpen(animation, view, true);
			}
		}
		var splitRect = Rc(r.Min.X, list.Max.Y, r.Max.X, list.Max.Y + 4);
		c.Fill(splitRect, c.Th.Border);
		var edit = Rc(r.Min.X, splitRect.Max.Y, r.Max.X, r.Max.Y);
		c.Fill(edit, c.Th.Panel);
		DrawGaniSpriteEdit(c, edit, animation, view);
		var wheel = view.SpriteEditWheel.Update(c.Frame, edit);
		if (wheel.Y != 0)
		{
			view.SpriteEditScroll.Offset += wheel.Y;
			view.SpriteEditScroll.Clamp(Math.Max(0, view.SpriteEditH - edit.Dy));
		}
	}

	private void GaniSpriteAction(Animation animation, GaniView view, string id)
	{
		switch (id)
		{
			case "gsAdd":
				GaniSpriteDialogOpen(animation, view, false);
				break;
			case "gsDelete":
				if (view.Selected < 0)
					return;
				GaniSnapshot(animation, view);
				animation.Sprites.Remove(view.Selected);
				animation.Order = [.. animation.Order.Where(value => value != view.Selected)];
				view.Selected = FirstSprite(animation);
				view.Inputs = [];
				GaniDirtyNow();
				break;
			case "gsCopy":
				if (animation.Sprites.TryGetValue(view.Selected, out var copied))
					_ganiClipboard = copied;
				break;
			case "gsPaste":
				{
					if (_ganiClipboard is null)
						return;
					GaniSnapshot(animation, view);
					var index = 0;
					foreach (var value in animation.Order)
					{
						if (value >= index)
							index = value + 1;
					}
					var sprite = _ganiClipboard.Clone();
					sprite.Index = index;
					animation.Sprites[index] = sprite;
					animation.Order.Add(index);
					view.Selected = index;
					view.ScrollToSel = true;
					view.Inputs = [];
					GaniDirtyNow();
					break;
				}
			case "gsEdit":
				if (animation.Sprites.ContainsKey(view.Selected))
					GaniSpriteDialogOpen(animation, view, true);
				break;
			case "gsImport":
				ShowGaniImport = true;
				GaniImportScroll.Offset = 0;
				break;
			case "gsBrowse":
				ShowGaniImages = true;
				GaniImageScroll.Offset = 0;
				break;
		}
	}
}
