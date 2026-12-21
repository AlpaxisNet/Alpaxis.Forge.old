using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private bool _motionLinked;
	private SpriteRig? _motionSprites;
	private int _motionFacing = 2;
	private Limb _motionLimb = Limb.LeftArm;
	private (PointI From, LimbLink Link)? _motionPull;
	private bool _motionCutting;
	private PointI? _motionCutFrom;
	private int _motionScroll;
	private int _motionLimbScroll;
	private (int From, IReadOnlyList<LimbChange> Links)? _motionCopied;

	/// <summary>The limbs of one facing, the sprites that can be linked to them, and the controls of the chosen limb.</summary>
	private void DrawMotionLinks(UiContext c, RectI pane, SpriteRig rig)
	{
		var line = c.Dp(28);
		string[] facings = ["Up", "Left", "Down", "Right"];
		for (var facing = 0; facing < 4; facing++)
			if (c.Button(Bs("motionFacing:" + facing), RectI.From(pane.Min.X + pane.Dx * facing / 4, pane.Min.Y, pane.Min.X + pane.Dx * (facing + 1) / 4 - (facing == 3 ? 0 : c.Dp(4)), pane.Min.Y + line), facings[facing], new ButtonOptions { Kind = ButtonKind.Dialog, Active = _motionFacing == facing }))
				(_motionFacing, _motionPlaying) = (facing, false);
		var list = RectI.From(pane.Min.X, pane.Min.Y + line + c.Dp(6), pane.Min.X + c.Dp(136), pane.Max.Y);
		DrawMotionLimbs(c, list, rig);
		var link = rig[_motionFacing, _motionLimb];
		var (x, y) = (list.Max.X + c.Dp(6), pane.Max.Y - line * 3 - c.Dp(8));
		var grid = RectI.From(x, list.Min.Y, pane.Max.X, y - c.Dp(6));
		bool Press(string id, string label, int width, string tooltip, bool active = false)
		{
			var hit = c.Button(Bs(id), RectI.From(x, y, x + c.Dp(width), y + line), label, new ButtonOptions { Kind = ButtonKind.Dialog, Tooltip = tooltip, Active = active });
			x += c.Dp(width + 4);
			return hit;
		}
		var move = new PointI((Press("motionLeft", "Left", 42, "Move the limb left") ? -1 : 0) + (Press("motionRight", "Right", 46, "Move the limb right") ? 1 : 0), (Press("motionUp", "Up", 34, "Move the limb up") ? -1 : 0) + (Press("motionDown", "Down", 46, "Move the limb down") ? 1 : 0));
		link = link with { X = link.X + move.X, Y = link.Y + move.Y };
		if (Press("motionTurnBack", "Turn -", 60, "Turn the limb to the left"))
			link = link with { Rotate = (link.Rotate - MotionRig.StepDegrees) % 360 };
		if (Press("motionTurnOn", "Turn +", 60, "Turn the limb to the right"))
			link = link with { Rotate = (link.Rotate + MotionRig.StepDegrees) % 360 };
		(x, y) = (grid.Min.X, y + line + c.Dp(4));
		if (Press("motionOwnCut", "Cut", 40, "Drag a box over the picture to cut a sprite for the limb", _motionCutting))
			(_motionCutting, _motionScroll) = (!_motionCutting, 0);
		if (Press("motionNone", "None", 44, "Show no sprite for this limb"))
			link = link with { Sprite = -1 };
		if (SpriteRig.Turns(_motionLimb))
		{
			if (Press("motionPoints", "Points " + (link.Points switch { 0 => "right", 90 => "down", 180 => "left", _ => "up" }), 90, "The way the limb points in its picture, from the joint to its end"))
				link = link with { Points = (link.Points + 90) % 360 };
			if (Press("motionFront", "Front", 54, "Draw the limb over the body and the head", link.Front))
				link = link with { Front = !link.Front };
			if (Press("motionFollow", "Follow", 56, "The limb moves with the person; off keeps it as drawn", link.Follows))
				link = link with { Follows = !link.Follows };
		}
		if (_motionLimb is Limb.Sitting or Limb.Lying && Press("motionArms", "Arms", 50, "Draw the linked arms too; off when the sprite has its own", link.Follows))
			link = link with { Follows = !link.Follows };
		(x, y) = (grid.Min.X, y + line + c.Dp(4));
		if (Press("motionReset", "Reset", 50, "Link the limb as at the start and take away its changes") && !_motionBusy)
		{
			KeepMotion();
			rig.Reset(_motionFacing, _motionLimb);
			BuildMotion();
			return;
		}
		if (Press("motionAddChange", "Change From Here", 122, "What you set for this limb now counts from this step on; the steps before keep theirs", rig.ChangesNow(_motionFacing, _motionLimb)) && !_motionBusy && _motionPose > 0 && !rig.ChangesNow(_motionFacing, _motionLimb))
		{
			KeepMotion();
			_motionPlaying = false;
			rig.AddChange(_motionFacing, _motionLimb);
			BuildMotion();
			return;
		}
		if (Press("motionRemoveChange", "Remove Change", 108, "Take away the change that is in force at this step") && !_motionBusy && rig.Changes(_motionFacing, _motionLimb).Any(from => from <= _motionPose))
		{
			KeepMotion();
			rig.RemoveChange(_motionFacing, _motionLimb);
			BuildMotion();
			return;
		}
		c.Fill(grid, c.Th.PanelDark);
		c.MarkRect("motionSprites", grid);
		var chosen = (_motionCutting ? DrawMotionSheet(c, grid, rig, link.Sprite) : DrawMotionChoices(c, grid, rig, link.Sprite)) ?? link.Sprite;
		c.Stroke(grid, 1, c.Th.Border);
		link = link with { Sprite = chosen };
		if (link == rig[_motionFacing, _motionLimb] || _motionBusy)
			return;
		KeepMotion();
		rig[_motionFacing, _motionLimb] = link;
		BuildMotion();
	}

	private void DrawMotionLimbs(UiContext c, RectI list, SpriteRig rig)
	{
		c.Fill(list, c.Th.PanelDark);
		c.Stroke(list, 1, c.Th.Border);
		c.MarkRect("motionLimbs", list);
		var high = Math.Max(c.Dp(18), list.Dy / SpriteRig.Names.Length);
		var info = Area("motionLimbs").Update(c.Frame, list, PointerCursor.Pointer);
		_motionLimbScroll = Math.Clamp(_motionLimbScroll + info.Scroll.Y, 0, Math.Max(0, high * SpriteRig.Names.Length - list.Dy));
		if (info.Clicked && (info.Position.Y + _motionLimbScroll) / high is var picked && picked < SpriteRig.Names.Length)
			(_motionLimb, _motionScroll) = ((Limb)picked, _motionCutting ? 0 : _motionScroll);
		c.WithClip(list, () =>
		{
			for (var limb = 0; limb < SpriteRig.Names.Length; limb++)
			{
				var item = RectI.From(list.Min.X + 1, list.Min.Y + limb * high - _motionLimbScroll, list.Max.X - 1, list.Min.Y + (limb + 1) * high - _motionLimbScroll);
				if (_motionLimb == (Limb)limb)
					c.Fill(item, c.Th.PanelRaised);
				var sprite = rig.Source.Sprites.GetValueOrDefault(rig[_motionFacing, (Limb)limb].Sprite);
				c.TextMid(RectI.From(item.Min.X + c.Dp(6), item.Min.Y, item.Max.X - high, item.Max.Y), SpriteRig.Names[limb], c.Metrics.SmallSize, sprite is null ? c.Th.TextDim : c.Th.Text, TextAlign.Start);
				if (sprite is not null)
					DrawMotionSprite(c, rig.Source, sprite, RectI.From(item.Max.X - high - c.Dp(2), item.Min.Y + 1, item.Max.X - c.Dp(2), item.Max.Y - 1));
			}
		});
	}

	private void ScrollMotion(int by, int content, int shown) => _motionScroll = Math.Clamp(_motionScroll + by, 0, Math.Max(0, content - shown));

	/// <summary>The sprites of the gani; returns the one that is clicked.</summary>
	private int? DrawMotionChoices(UiContext c, RectI grid, SpriteRig rig, int linked)
	{
		var choices = rig.Source.Sprites.Values.Where(sprite => sprite.Rotation == 0).OrderBy(sprite => sprite.Index).ToList();
		var columns = Math.Max(1, grid.Dx / c.Dp(52));
		var size = grid.Dx / columns;
		var pointer = Area("motionSprites").Update(c.Frame, grid, PointerCursor.Pointer);
		ScrollMotion(pointer.Scroll.Y, (choices.Count + columns - 1) / columns * size, grid.Dy);
		var over = pointer.Hover ? (pointer.Position.Y + _motionScroll) / size * columns + Math.Min(columns - 1, pointer.Position.X / size) : -1;
		c.WithClip(grid, () =>
		{
			for (var index = 0; index < choices.Count; index++)
			{
				var (x, y) = (grid.Min.X + index % columns * size, grid.Min.Y + index / columns * size - _motionScroll);
				var card = RectI.From(x + 1, y + 1, x + size - 1, y + size - 1);
				if (card.Max.Y <= grid.Min.Y || card.Min.Y >= grid.Max.Y)
					continue;
				c.Fill(card, choices[index].Index == linked || index == over ? c.Th.PanelRaised : c.Th.Panel);
				DrawMotionSprite(c, rig.Source, choices[index], RectI.From(card.Min.X + 2, card.Min.Y + 2, card.Max.X - 2, card.Max.Y - 2));
				if (choices[index].Index == linked)
					c.Stroke(card, 2, MotionJoint);
			}
			if (over < 0 || over >= choices.Count)
				return;
			var label = RectI.From(grid.Min.X, grid.Max.Y - c.Dp(20), grid.Max.X, grid.Max.Y);
			c.Fill(label, c.Th.PanelDark);
			c.TextMid(RectI.From(label.Min.X + 6, label.Min.Y, label.Max.X - 6, label.Max.Y), choices[over].Index + " " + choices[over].Comment, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		});
		return pointer.Clicked && over >= 0 && over < choices.Count ? choices[over].Index : null;
	}

	/// <summary>The whole picture the limb's sprite comes from; returns the sprite cut out by dragging a box.</summary>
	private int? DrawMotionSheet(UiContext c, RectI grid, SpriteRig rig, int linked)
	{
		var sprite = rig.Source.Sprites.GetValueOrDefault(linked) ?? rig.Source.Sprites.GetValueOrDefault(rig[_motionFacing, Limb.Body].Sprite) ?? rig.Source.Sprites.Values.FirstOrDefault();
		if (sprite is null || GaniRenderer.ImageFor(rig.Source, sprite) is not { } image)
		{
			MotionHint(c, grid, "Link a sprite first to cut from its picture");
			return null;
		}
		var scale = Math.Max(0.1, (double)grid.Dx / image.Width);
		scale = scale >= 1 ? Math.Floor(scale) : scale;
		var pointer = Area("motionSheet").Update(c.Frame, grid, PointerCursor.Crosshair);
		ScrollMotion(pointer.Scroll.Y, (int)(image.Height * scale), grid.Dy);
		var spot = new PointI(Math.Clamp((int)(pointer.Position.X / scale), 0, image.Width - 1), Math.Clamp((int)((pointer.Position.Y + _motionScroll) / scale), 0, image.Height - 1));
		if (pointer.Started)
			_motionCutFrom = spot;
		var area = _motionCutFrom is { } from ? RectI.From(Math.Min(from.X, spot.X), Math.Min(from.Y, spot.Y), Math.Max(from.X, spot.X) + 1, Math.Max(from.Y, spot.Y) + 1) : RectI.From(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Top + sprite.Height);
		RectI Shown(RectI part) => RectI.From(grid.Min.X + (int)(part.Min.X * scale), grid.Min.Y + (int)(part.Min.Y * scale) - _motionScroll, grid.Min.X + (int)(part.Max.X * scale), grid.Min.Y + (int)(part.Max.Y * scale) - _motionScroll);
		c.WithClip(grid, () =>
		{
			c.DrawImage(image, Shown(image.Bounds), true);
			c.Stroke(Shown(area), 2, MotionJoint);
		});
		if (_motionCutFrom is null || pointer.Pressed)
			return null;
		_motionCutFrom = null;
		return area.Dx >= 2 && area.Dy >= 2 ? rig.Cut(sprite, area) : null;
	}

	private void DrawMotionSprite(UiContext c, Animation animation, Sprite sprite, RectI box)
	{
		if (GaniRenderer.ImageFor(animation, sprite) is not { } image || sprite.Width <= 0 || sprite.Height <= 0)
			return;
		var scale = Math.Min((double)box.Dx / sprite.Width, (double)box.Dy / sprite.Height);
		scale = scale >= 1 ? Math.Floor(scale) : scale;
		var (w, h) = ((int)(sprite.Width * scale), (int)(sprite.Height * scale));
		var (x, y) = (box.Min.X + (box.Dx - w) / 2, box.Min.Y + (box.Dy - h) / 2);
		c.Painter.DrawImage(image, RectI.From(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Top + sprite.Height), RectI.From(x, y, x + w, y + h), true);
	}

	/// <summary>Moves the chosen limb by dragging in the preview.</summary>
	private void PullMotionLimb(UiContext c, RectI pane, double scale, SpriteRig rig)
	{
		var info = Area("motionResult").Update(c.Frame, pane, PointerCursor.Move);
		for (var steps = info.ScrollSteps; steps != 0; steps -= Math.Sign(steps))
			_motionZoom = Math.Clamp((int)Math.Round(_motionZoom == 0 ? scale : _motionZoom) - Math.Sign(steps), 1, 16);
		if (info.Started && !_motionBusy)
		{
			KeepMotion();
			(_motionPull, _motionPlaying) = ((info.Position, rig[_motionFacing, _motionLimb]), false);
		}
		if (_motionPull is not { } pull)
			return;
		var tilted = _motionLimb is not (Limb.LeftForearm or Limb.RightForearm or Limb.LeftShin or Limb.RightShin or Limb.LeftItem or Limb.RightItem);
		var (sin, cos) = Math.SinCos(tilted ? rig.TiltAt(_motionPose, _motionFacing) * Math.PI / 180 : 0);
		var (across, down) = ((info.Position.X - pull.From.X) / scale, (info.Position.Y - pull.From.Y) / scale);
		var moved = pull.Link with { X = pull.Link.X + (int)Math.Round(across * cos + down * sin), Y = pull.Link.Y + (int)Math.Round(down * cos - across * sin) };
		if (moved != rig[_motionFacing, _motionLimb])
		{
			rig[_motionFacing, _motionLimb] = moved;
			BuildMotion();
		}
		if (info.Pressed)
			return;
		_motionPull = null;
		SettleMotion();
	}
}
