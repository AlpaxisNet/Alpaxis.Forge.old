using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The height of the header of the defaults table.</summary>
	private const int GaniDefaultsHead = 31;

	/// <summary>The keys of the defaults table.</summary>
	private static readonly string[] GaniDefaultKeys = BuildDefaultKeys();

	private static string[] BuildDefaultKeys()
	{
		var keys = new List<string> { "HEAD", "BODY", "SWORD", "SHIELD", "HORSE", "PICS", "SPRITES" };
		foreach (var prefix in new[] { "ATTR", "PARAM" })
		{
			for (var i = 0; i < 30; i++)
				keys.Add(prefix + (i + 1).ToString(CultureInfo.InvariantCulture));
		}
		return [.. keys];
	}

	private void DrawGaniSettings(UiContext c, RectI r, Animation animation, GaniView view)
	{
		if (animation.Movie)
		{
			DrawGaniMoviePanel(c, r, animation, view);
			return;
		}
		c.Fill(r, c.Th.Panel);
		c.Fill(Rc(r.Min.X, r.Min.Y, r.Min.X + 1, r.Max.Y), c.Th.Border);
		var offset = view.SettingsScroll.Offset;
		var info = Area("ganiSettingsScroll").Update(c.Frame, r, PointerCursor.Default);
		if (info.Scroll.Y != 0)
			offset += info.Scroll.Y;
		view.SettingsScroll.Offset = Math.Max(0, offset);
		if (view.SettingsH > 0)
			view.SettingsScroll.Clamp(Math.Max(0, view.SettingsH - r.Dy));
		var so = view.SettingsScroll.Offset;
		c.WithClip(r, () =>
		{
			var dirHeight = c.Dp(47);
			DrawGaniDirection(c, Rc(r.Min.X, r.Min.Y - so, r.Max.X, r.Min.Y - so + dirHeight), view);
			var gx0 = r.Min.X + 9;
			var gx1 = r.Max.X - 18;
			var tableHeight = 0;
			if (view.DefaultsOpen)
				tableHeight = GaniDefaultsHead + GaniDefaultKeys.Length * MovieRowHeight + 8;
			var group = Rc(gx0, r.Min.Y + 55 - so, gx1, r.Min.Y + 55 - so + 373 + tableHeight);
			c.MarkRect("ganiAniGroup", group);
			c.Fill(group, c.Th.Panel);
			c.Stroke(group, 1, c.Th.Border);
			c.Text(Rc(group.Min.X + 9, group.Min.Y + 9, group.Max.X - 8, group.Min.Y + 27), "Ani Settings", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var yy = group.Min.Y + 35;
			void Check(string id, string label, bool value, Action<bool> set)
			{
				var box = Rc(group.Min.X + 9, yy + 1, group.Min.X + 25, yy + 17);
				var row = Rc(group.Min.X + 9, yy, group.Max.X - 8, yy + 18);
				c.MarkRect(id, row);
				var click = Area(id).Update(c.Frame, row, PointerCursor.Pointer);
				c.Fill(box, c.Th.PanelDark);
				c.Stroke(box, 1, c.Th.BorderHover);
				if (value)
					c.CheckMark(box, IconWhite);
				c.Text(Rc(box.Max.X + 8, yy, group.Max.X - 8, yy + 18), label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
				if (click.Clicked)
				{
					set(!value);
					GaniDirtyNow();
				}
				yy += 26;
			}
			Check("gSingle", "Single Dir", animation.SingleDir, v =>
			{
				GaniSnapshot(animation, view);
				if (v)
					animation.SingleDir = true;
				else
					GaniFourDirections(animation, view);
			});
			Check("gLoop", "Looped", animation.Loop, v => animation.Loop = v);
			Check("gCont", "Continuous", animation.Continuous, v => animation.Continuous = v);
			Check("gAnti", "Antialias", animation.Antialias, v => animation.Antialias = v);
			Check("gRot", "Rotate Projectile", animation.RotateProjectile, v => animation.RotateProjectile = v);
			yy = group.Min.Y + 165;
			c.Text(Rc(group.Min.X + 9, yy, group.Max.X - 8, yy + 18), "Layer:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			yy += 26;
			var layerRect = Rc(group.Min.X + 9, yy, group.Max.X - 9, yy + 30);
			var layerText = c.Input(GaniField(view, "aniLayer", animation.Layer.ToString(CultureInfo.InvariantCulture)), layerRect, "", "").Text;
			if (layerText != "" && TryInt(layerText, out var layer) && layer != animation.Layer)
			{
				animation.Layer = layer;
				animation.HasLayer = true;
				GaniDirtyNow();
			}
			var up = Area("ganiLayerUp").Update(c.Frame, Rc(layerRect.Max.X - 60, layerRect.Min.Y + 4, layerRect.Max.X - 44, layerRect.Max.Y - 4), PointerCursor.Pointer);
			c.TextMid(Rc(layerRect.Max.X - 60, layerRect.Min.Y, layerRect.Max.X - 44, layerRect.Max.Y), "▲", 8, c.Th.Text, TextAlign.Center);
			var down = Area("ganiLayerDown").Update(c.Frame, Rc(layerRect.Max.X - 26, layerRect.Min.Y + 4, layerRect.Max.X - 10, layerRect.Max.Y - 4), PointerCursor.Pointer);
			c.TextMid(Rc(layerRect.Max.X - 26, layerRect.Min.Y, layerRect.Max.X - 10, layerRect.Max.Y), "▼", 8, c.Th.Text, TextAlign.Center);
			if (up.Clicked)
			{
				animation.HasLayer = true;
				animation.Layer++;
				GaniDirtyNow();
			}
			if (down.Clicked && animation.Layer > 0)
			{
				animation.HasLayer = true;
				animation.Layer--;
				GaniDirtyNow();
			}
			yy = layerRect.Max.Y + 8;
			c.Text(Rc(group.Min.X + 9, yy, group.Max.X - 8, yy + 18), "Next Ani:", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			yy += 26;
			var nextRect = Rc(group.Min.X + 9, yy, group.Max.X - 9, yy + 30);
			var nextText = c.Input(GaniField(view, "nextAni", animation.NextAni), nextRect, "", "").Text;
			if (nextText.Trim() != animation.NextAni)
			{
				animation.NextAni = nextText.Trim();
				GaniDirtyNow();
			}
			yy = nextRect.Max.Y + 8;
			var defaultsRect = Rc(group.Min.X + 9, yy, group.Max.X - 9, yy + 33);
			var arrow = view.DefaultsOpen ? "▼" : "▶";
			c.MarkRect("ganiDefaultsButton", defaultsRect);
			if (c.Button(Bs("gDefaults"), defaultsRect, "Defaults " + arrow, new ButtonOptions { Kind = ButtonKind.Toolbar }))
			{
				view.DefaultsOpen = !view.DefaultsOpen;
				c.Invalidate();
			}
			yy = defaultsRect.Max.Y + 8;
			if (tableHeight > 0)
			{
				DrawGaniDefaults(c, r, Rc(defaultsRect.Min.X, yy, defaultsRect.Max.X, yy + tableHeight - 8), animation, view);
				yy += tableHeight;
			}
			c.MarkRect("ganiScriptButton", Rc(group.Min.X + 9, yy, group.Max.X - 9, yy + 30));
			if (c.Button(Bs("gScript"), Rc(group.Min.X + 9, yy, group.Max.X - 9, yy + 30), "Edit Script", new ButtonOptions { Kind = ButtonKind.Toolbar }))
				OpenGaniScript(Docs[Active], animation);
			var history = Rc(gx0, group.Max.Y + 16, gx1, group.Max.Y + 126);
			c.MarkRect("ganiHistoryGroup", history);
			c.Fill(history, c.Th.Panel);
			c.Stroke(history, 1, c.Th.Border);
			c.Text(Rc(history.Min.X + 9, history.Min.Y + 9, history.Min.X + 55, history.Min.Y + 27), "History", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var historyBox = Rc(history.Min.X + 61, history.Min.Y + 10, history.Min.X + 77, history.Min.Y + 26);
			var historyClick = Area("gHistory").Update(c.Frame, historyBox, PointerCursor.Pointer);
			c.Fill(historyBox, c.Th.PanelDark);
			c.Stroke(historyBox, 1, c.Th.BorderHover);
			if (view.HistoryLog)
				c.CheckMark(historyBox, IconWhite);
			if (historyClick.Clicked)
				view.HistoryLog = !view.HistoryLog;
			var listY = history.Min.Y + 35;
			if (view.HistoryLog)
			{
				var shown = Math.Min(1, view.Undo.Count);
				for (var i = 0; i < shown; i++)
				{
					var index = view.Undo.Count - 1 - i;
					var row = Rc(history.Min.X + 9, listY + i * 22, history.Max.X - 9, listY + i * 22 + 22);
					c.Fill(row, c.Th.PanelDark);
					var description = index < view.UndoDesc.Count ? view.UndoDesc[index] : "";
					c.Text(Rc(row.Min.X + 4, row.Min.Y, row.Max.X - 4, row.Max.Y), (index + 1).ToString(CultureInfo.InvariantCulture) + ": " + description, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
				}
				listY += shown * 22;
				if (view.Undo.Count == 0)
				{
					c.Text(Rc(history.Min.X + 9, listY, history.Max.X - 9, listY + 20), "(empty)", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
					listY += 22;
				}
			}
			var by = history.Min.Y + 71;
			var undoRect = Rc(history.Min.X + 9, by, history.Min.X + 75, by + 30);
			var redoRect = Rc(history.Min.X + 79, by, history.Min.X + 145, by + 30);
			var clearRect = Rc(history.Min.X + 149, by, history.Min.X + 214, by + 30);
			c.MarkRect("ganiHistUndo", undoRect);
			c.MarkRect("ganiHistRedo", redoRect);
			c.MarkRect("ganiHistClear", clearRect);
			if (c.Button(Bs("gHistUndo"), undoRect, "Undo", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }))
				GaniUndo(animation, view);
			if (c.Button(Bs("gHistRedo"), redoRect, "Redo", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }))
				GaniRedo(animation, view);
			if (c.Button(Bs("gHistClear"), clearRect, "Clear", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }))
			{
				view.Undo = [];
				view.Redo = [];
				view.UndoDesc = [];
			}
			var height = DrawGaniItemFrameSettings(c, r, animation, view, history.Max.Y + 16) + so - r.Min.Y;
			if (height != view.SettingsH)
			{
				view.SettingsH = height;
				c.Invalidate();
			}
		});
		ScrollBar(c, "ganiSettingsBar", r, view.SettingsScroll, view.SettingsH);
		var wheel = view.SettingsWheel.Update(c.Frame, r);
		if (wheel.Y != 0)
		{
			view.SettingsScroll.Offset += wheel.Y;
			view.SettingsScroll.Clamp(Math.Max(0, view.SettingsH - r.Dy));
		}
	}

	/// <summary>Paints the Head/Value table of default images under the Defaults button.</summary>
	private void DrawGaniDefaults(UiContext c, RectI view, RectI r, Animation animation, GaniView state)
	{
		c.MarkRect("ganiDefaultsTable", r);
		var split = r.Min.X + 96;
		void Cell(RectI box, string text)
		{
			c.Stroke(box, 1, c.Th.Border);
			c.TextMid(Rc(box.Min.X + 9, box.Min.Y, box.Max.X - 4, box.Max.Y), text, 12, c.Th.Text, TextAlign.Start);
		}
		var head = Rc(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + GaniDefaultsHead);
		c.Fill(head, c.Th.DialogTitle);
		Cell(Rc(head.Min.X, head.Min.Y, split + 1, head.Max.Y), "Head");
		Cell(Rc(split, head.Min.Y, head.Max.X, head.Max.Y), "Value");
		for (var i = 0; i < GaniDefaultKeys.Length; i++)
		{
			var key = GaniDefaultKeys[i];
			var y = head.Max.Y + i * MovieRowHeight;
			if (y + MovieRowHeight < view.Min.Y || y > view.Max.Y)
				continue;
			Cell(Rc(head.Min.X, y - 1, split + 1, y + MovieRowHeight), key);
			var value = Rc(split, y - 1, head.Max.X, y + MovieRowHeight);
			c.Stroke(value, 1, c.Th.Border);
			var box = value.Inset(8);
			c.MarkRect("ganiDefault:" + key, box);
			c.Fill(box, c.Th.PanelDark);
			animation.Defaults.TryGetValue(key, out var current);
			current ??= "";
			var input = GaniField(state, "default:" + key, current);
			SyncInput(c, input, current);
			var text = c.Input(input, box, current, "").Text;
			if (text != current)
			{
				SetGaniDefault(animation, key, text);
				if (key == "SPRITES")
					EnsureShadowSprite(animation);
				GaniDirtyNow();
			}
		}
	}

	private static void SetGaniDefault(Animation animation, string key, string value)
	{
		var known = animation.Defaults.ContainsKey(key);
		if (value == "")
		{
			animation.Defaults.Remove(key);
			animation.DefaultOrder.RemoveAll(entry => entry == key);
			return;
		}
		animation.Defaults[key] = value;
		if (!known)
			animation.DefaultOrder.Add(key);
	}

	/// <summary>Adds the shadow sprite once the SPRITES default names an image that exists.</summary>
	private void EnsureShadowSprite(Animation animation)
	{
		var name = (animation.Defaults.GetValueOrDefault("SPRITES") ?? "").ToLowerInvariant();
		var next = 0;
		foreach (var (index, sprite) in animation.Sprites)
		{
			if (sprite.Comment == "shadow" && sprite.Type == "SPRITES")
				return;
			next = Math.Max(next, index + 1);
		}
		if (name == "" || !new[] { "", "images/", "ganis/" }.Any(dir => Assets.Read(dir + name) is not null))
			return;
		animation.Sprites[next] = new Sprite { Index = next, Type = "SPRITES", Width = 24, Height = 12, Comment = "shadow", XScale = 1, YScale = 1, Zoom = 1 };
		animation.Order.Add(next);
	}
}
