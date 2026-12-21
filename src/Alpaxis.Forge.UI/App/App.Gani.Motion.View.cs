using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private enum MotionGrip { None, Head, First, Last, Change, Fix, Sound }

	private static readonly Rgba MotionBone = new(0xff, 0xd0, 0x40);
	private static readonly Rgba MotionJoint = new(0x40, 0xc0, 0xff);
	private static readonly Rgba MotionFixed = new(0x60, 0xe0, 0x60);
	private static readonly double[] MotionSpeeds = [1, 0.5, 0.25, 0.1, 2];
	private static readonly string[] MotionPointNames = ["Nose", "Left eye", "Right eye", "Left ear", "Right ear", "Left shoulder", "Right shoulder", "Left elbow", "Right elbow", "Left wrist", "Right wrist", "Left hip", "Right hip", "Left knee", "Right knee", "Left ankle", "Right ankle"];
	private static readonly (int From, int To)[] MotionBones = [(5, 7), (7, 9), (6, 8), (8, 10), (5, 6), (11, 12), (5, 11), (6, 12), (11, 13), (13, 15), (12, 14), (14, 16)];

	private readonly Dictionary<int, PixelImage> _motionThumbs = [];
	private MotionPicture? _motionShown;
	private PixelImage? _motionShot;
	private int _motionDrag = -1;
	private int _motionPose;
	private int _motionFaced = -1;
	private bool _motionPlaying = true;
	private DateTime _motionTick;
	private double _motionAhead;
	private int _motionSpeed;
	private int _motionPoint = -1;
	private int _motionZoom;
	private bool _motionFour;
	private bool _motionSmoothView;
	private MotionGrip _motionGrip;
	private int _motionMark;
	private bool _motionPicking;
	private bool _motionGhost;
	private (double X, double Y) _motionGrab;
	private PosePoint[] _motionHeld = [];

	private int MotionFirst => Math.Clamp(_motionOptions.First, 0, Math.Max(0, _motionPoses.Count - 1));

	private int MotionLast => (int)Math.Min(_motionPoses.Count - 1L, MotionFirst + Math.Max(1L, _motionOptions.Count) - 1);

	private void GoToMotion(int pose)
	{
		_motionPlaying = false;
		_motionPose = Math.Clamp(pose, 0, Math.Max(0, _motionPoses.Count - 1));
		Host.RequestFrame();
	}

	private void PlayMotion(bool play)
	{
		(_motionPlaying, _motionAhead, _motionTick) = (play, 0, default);
		if (play && (_motionPose < MotionFirst || _motionPose >= MotionLast))
			_motionPose = MotionFirst;
		Host.RequestFrame();
	}

	private void TrimMotion(int first, int last)
	{
		if (_motionBusy || _motionPoses.Count == 0 || last < first)
			return;
		KeepMotion();
		_motionOptions = _motionOptions with { First = first, Count = last - first + 1 };
		BuildMotion();
	}

	/// <summary>Moves a mark of the timeline to another step, or takes it away when that is below zero; false when the place is taken.</summary>
	private bool MoveMotionMark(MotionGrip kind, int from, int to)
	{
		switch (kind)
		{
			case MotionGrip.Change when _motionSprites is { } rig && to < 0:
				rig.Now = from;
				rig.RemoveChange(_motionFacing, _motionLimb);
				rig.Now = _motionPose;
				return true;
			case MotionGrip.Change:
				return _motionSprites?.MoveChange(_motionFacing, _motionLimb, from, to) == true;
			case MotionGrip.Fix when to < 0 || !_motionFixes.Exists(fix => fix.At == to):
				_motionFixes = [.. _motionFixes.Where(fix => fix.At != from || to >= 0).Select(fix => fix.At == from ? fix with { At = to } : fix)];
				return true;
			case MotionGrip.Sound when to < 0 || !_motionSounds.Exists(sound => sound.At == to):
				_motionSounds = [.. _motionSounds.Where(sound => sound.At != from || to >= 0).Select(sound => sound.At == from ? sound with { At = to } : sound)];
				return true;
			default:
				return false;
		}
	}

	/// <summary>Keeps every point where it is at this step, so later changes start from here.</summary>
	private void KeyMotionPose()
	{
		if (_motionBusy || !MotionPosed)
			return;
		KeepMotion();
		var pose = _motionPoses[_motionPose];
		_motionFixes.RemoveAll(fix => fix.At == _motionPose);
		_motionFixes.AddRange(pose.Select((point, number) => new PoseFix(_motionPose, number, point.X, point.Y)));
		BuildMotion();
	}

	private void FindMotionLoop()
	{
		if (MotionLoop.Find(_motionPoses, 0, _motionPoses.Count - 1) is not { } part)
		{
			_motionStatus = "Nothing repeats in this part of the video";
			return;
		}
		KeepMotion();
		_motionOptions = _motionOptions with { First = part.First, Count = part.Last - part.First + 1, Loop = true, Blend = true };
		(_motionStatus, _motionFaced) = ("", -1);
		BuildMotion();
		PlayMotion(true);
	}

	private void AdvanceMotion(UiContext c)
	{
		if (_motionPlaying && !_motionBusy && _motionPoses.Count > 0)
		{
			var passed = _motionTick == default ? 0 : Math.Clamp((c.Frame.Now - _motionTick).TotalMilliseconds, 0, 500);
			(_motionTick, _motionAhead) = (c.Frame.Now, _motionAhead + passed * MotionSpeeds[_motionSpeed]);
			var steps = (int)(_motionAhead / MotionRig.FrameMilliseconds);
			_motionAhead -= steps * MotionRig.FrameMilliseconds;
			var before = _motionPose;
			_motionPose += steps;
			var wrapped = _motionPose > MotionLast;
			if (_motionPose > MotionLast || _motionPose < MotionFirst)
				_motionPose = MotionFirst + Math.Max(0, _motionPose - MotionFirst) % (MotionLast - MotionFirst + 1);
			if (steps > 0)
				foreach (var sound in _motionSounds.Where(sound => sound.At >= MotionFirst && sound.At <= MotionLast && (wrapped ? sound.At > before || sound.At <= _motionPose : sound.At > before && sound.At <= _motionPose)))
					PlaySoundNamed(sound.File, 1);
			c.Invalidate();
		}
		if (_motionSprites is not { } rig)
			return;
		rig.Now = _motionPose;
		if (_motionLinked && _motionOptions.Turn && _motionFaced != _motionPose && _motionPoses.Count > 0)
			_motionFacing = rig.FacingAt(_motionPose);
		_motionFaced = _motionPose;
	}

	/// <summary>The motion importer: the video with the person's points, the gani made from it, the character's parts, and a timeline.</summary>
	public void DrawMotion(UiContext c, RectI r)
	{
		if (Host is not IMotionHost host)
			return;
		if (_motionReread && !_motionBusy)
		{
			_motionReread = false;
			Fire(() => MotionReadAsync(host));
		}
		c.Fill(r, c.Th.DialogBg);
		c.MarkRect("motionTab", r);
		AdvanceMotion(c);
		var (gap, line) = (c.Dp(8), c.Dp(28));
		var side = Math.Min(c.Dp(456), r.Dx / 2);
		var third = r.Max.X - gap - side;
		var top = r.Min.Y + gap;
		var x = r.Min.X + gap;
		bool Press(string id, string label, int width, string tooltip, bool active = false, bool disabled = false)
		{
			var hit = c.Button(Bs(id), RectI.From(x, top, x + c.Dp(width), top + line), label, new ButtonOptions { Kind = ButtonKind.Dialog, Tooltip = tooltip, Active = active, Disabled = disabled });
			x += c.Dp(width + 4);
			return hit && !disabled;
		}
		if (Press("motionFile", "Choose File", 92, "A video of a person, a character as gani or image, or a saved setup", disabled: _motionBusy))
			Fire(() => MotionFileAsync(host));
		if (Press("motionUndo", "Undo", 48, "Undo (Ctrl+Z)", disabled: _motionBusy || _motionUndo.Count == 0))
			StepMotionHistory(_motionUndo, _motionRedo);
		if (Press("motionRedo", "Redo", 48, "Redo (Ctrl+Y)", disabled: _motionBusy || _motionRedo.Count == 0))
			StepMotionHistory(_motionRedo, _motionUndo);
		if (Press("motionSave", "Save Setup", 84, "Save the video, links, fixes and settings to go on later (Ctrl+S)", disabled: _motionBusy))
			Fire(SaveMotionSetupAsync);
		if (Press("motionCreate", "Create Gani", 92, "Save the gani and open it in a tab", disabled: _motionBusy || _motionAnimation is null))
			Fire(MotionCreateAsync);
		x = third;
		var linked = _motionLinked;
		if (_motionSprites is not null && Press("motionLinked", "Link Sprites", 104, "Links whole sprites of the gani, or your own cuts, to the limbs", linked))
			linked = true;
		if (Press("motionCut", "Auto Cut", 84, "Cuts one picture of the character into parts at its joints", !linked))
			linked = false;
		if (Press("motionSounds", "Sounds", 64, "Add sounds to the motion", _motionSounding))
			(_motionSounding, _motionSoundFiles) = (!_motionSounding, null);
		if (_motionLinked && !_motionSounding && _motionSprites is { } copied)
		{
			if (Press("motionCopy", "Copy Side", 78, "Copy all links of this direction", _motionCopied is not null))
				_motionCopied = (_motionFacing, copied.Links);
			if (Press("motionPaste", "Paste Side", 84, "Give this direction the copied links; the opposite direction gets them mirrored", disabled: _motionBusy || _motionCopied is not { } ready || ready.From == _motionFacing) && _motionCopied is { } copy)
			{
				KeepMotion();
				copied.Paste(copy.Links, copy.From, _motionFacing);
				BuildMotion();
			}
		}
		if (linked != _motionLinked && !_motionBusy)
		{
			KeepMotion();
			_motionLinked = linked;
			BuildMotion();
		}
		var panes = r.Max.Y - c.Dp(222);
		top += line + gap;
		var half = (third - gap - r.Min.X - gap) / 2;
		DrawMotionVideo(c, RectI.From(r.Min.X + gap, top, r.Min.X + gap + half - gap / 2, panes));
		DrawMotionResult(c, RectI.From(r.Min.X + gap + half + gap / 2, top, third - gap, panes));
		var controls = RectI.From(third, top, r.Max.X - gap, panes);
		if (_motionSounding)
			DrawMotionSounds(c, controls);
		else if (_motionLinked && _motionSprites is { } sprites)
			DrawMotionLinks(c, controls, sprites);
		else
			DrawMotionJoints(c, controls);
		DrawMotionSettings(c, RectI.From(r.Min.X + gap, panes + gap, r.Max.X - gap, panes + gap + c.Dp(60)), host);
		DrawMotionTimeline(c, RectI.From(r.Min.X + gap, panes + gap + c.Dp(66), r.Max.X - gap, r.Max.Y - gap));
	}

	private void DrawMotionSettings(UiContext c, RectI r, IMotionHost host)
	{
		var (x, y, line) = (r.Min.X, r.Min.Y, c.Dp(26));
		void Label(string text, int width)
		{
			c.TextMid(RectI.From(x, y, x + c.Dp(width), y + line), text, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
			x += c.Dp(width);
		}
		void Seconds(string id, string label, int width)
		{
			Label(label, width);
			var box = RectI.From(x, y, x + c.Dp(56), y + line);
			c.MarkRect(id, box);
			_ = c.Input(Input(id), box, "", "");
			x = box.Max.X + c.Dp(12);
		}
		Seconds("motionStart", "Start (s):", 62);
		Seconds("motionSpan", "Length (s):", 70);
		bool Press(string id, string label, int width, string tooltip, bool active, bool disabled)
		{
			var hit = c.Button(Bs(id), RectI.From(x, y, x + c.Dp(width), y + line), label, new ButtonOptions { Kind = ButtonKind.Dialog, Tooltip = tooltip, Active = active, Disabled = disabled });
			x += c.Dp(width + 4);
			return hit && !disabled;
		}
		if (MotionPosed)
		{
			if (Press("motionRead", "Set Length", 92, "Make the motion this long; your steps stay", false, _motionBusy))
				PoseMotion(false);
		}
		else if (Press("motionRead", "Read Video", 92, "Read this part of the video", false, _motionBusy || _motionVideo == ""))
			Fire(() => MotionReadAsync(host));
		if (Press("motionPick", "Pick Person", 96, "Click the person to follow in the video; also helps where the wrong one is followed", _motionPicking, _motionBusy || _motionVideo == "" || _motionPictures.Count == 0))
			(_motionPicking, _motionPlaying) = (!_motionPicking, false);
		if (Press("motionNew", "New Motion", 96, "Pose a motion by hand, without a video", false, _motionBusy))
			PoseMotion(true);
		if (Press("motionSaveRig", "Save Rig", 74, "Save the character with its links to use it on any motion; Choose File opens it", false, _motionBusy || _motionImage is null))
			Fire(SaveMotionRigAsync);
		x += c.Dp(6);
		c.TextMid(RectI.From(x, y, r.Max.X, y + line), _motionStatus != "" ? _motionStatus : _motionPicking ? "Click the person to follow" : _motionVideo == "" ? "" : "The video is " + _motionLength.ToString("0.0", CultureInfo.InvariantCulture) + " s long", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		(x, y) = (r.Min.X, y + line + c.Dp(6));
		double Slide(string id, string label, int width, double value, double max)
		{
			Label(label, width);
			var state = MotionSlider(id);
			var was = state.Drag;
			var next = c.Slider(state, RectI.From(x, y, x + c.Dp(64), y + line), value, 0, max);
			if (state.Drag && !was)
				KeepMotion();
			x += c.Dp(74);
			return next;
		}
		bool Check(string id, string label, int width, bool value)
		{
			var next = c.Checkbox(Bs(id), RectI.From(x, y, x + c.Dp(width), y + line), label, value);
			x += c.Dp(width + 8);
			return next;
		}
		var before = _motionOptions;
		var movement = Math.Round(Slide("motionMovement", "Movement " + (int)Math.Round(before.Movement * 100) + "%", 104, before.Movement, 2) * 20) / 20;
		var smooth = (int)Math.Round(Slide("motionSmooth", "Smoothing " + before.Smooth, 84, before.Smooth, 8));
		var slid = before with { Movement = movement, Smooth = smooth };
		var options = slid;
		if (c.Button(Bs("motionFrame"), RectI.From(x, y, x + c.Dp(112), y + line), "Frames " + before.Milliseconds + " ms", new ButtonOptions { Kind = ButtonKind.Dialog, Tooltip = "How long each frame of the gani shows; longer makes fewer frames" }))
			options = options with { Milliseconds = before.Milliseconds >= 200 ? MotionRig.FrameMilliseconds : before.Milliseconds + MotionRig.FrameMilliseconds };
		x += c.Dp(122);
		options = options with { Loop = Check("motionLoop", "Loop", 54, before.Loop), Blend = Check("motionBlend", "Smooth loop", 104, before.Blend) };
		options = _motionLinked ? options with { Turn = Check("motionTurn", "Turn with the person", 164, before.Turn), Bend = Check("motionBend", "Bend", 62, before.Bend) } : options with { Mirror = Check("motionMirror", "Mirror for left", 120, before.Mirror) };
		if (options == before || _motionBusy)
			return;
		if (options != slid)
			KeepMotion();
		_motionOptions = options;
		_motionFaced = -1;
		BuildMotion();
	}

	private readonly Dictionary<string, SliderState> _motionSliders = [];

	private SliderState MotionSlider(string id)
	{
		if (!_motionSliders.TryGetValue(id, out var state))
			_motionSliders[id] = state = new SliderState();
		return state;
	}

	private void DrawMotionJoints(UiContext c, RectI pane)
	{
		c.Checkerboard(pane, c.Th.PanelDark, c.Th.PanelHeader, c.Dp(8));
		c.Stroke(pane, 1, c.Th.Border);
		c.MarkRect("motionJoints", pane);
		var info = Area("motionJoints").Update(c.Frame, pane, _motionImage is null ? PointerCursor.Default : PointerCursor.Pointer);
		if (_motionImage is not { } image)
		{
			MotionHint(c, pane, "Choose a gani or an image of a character");
			return;
		}
		var scale = Math.Min((pane.Dx - 24.0) / image.Width, (pane.Dy - 24.0) / image.Height);
		scale = scale >= 1 ? Math.Floor(scale) : scale;
		var (left, top) = ((pane.Dx - image.Width * scale) / 2, (pane.Dy - image.Height * scale) / 2);
		(double X, double Y) Spot((double X, double Y) joint) => (pane.Min.X + left + joint.X * scale, pane.Min.Y + top + joint.Y * scale);
		(double X, double Y) mouse = ((info.Position.X - left) / scale, (info.Position.Y - top) / scale);
		var near = Enumerable.Range(0, _motionJoints.Length).MinBy(joint => Math.Pow(_motionJoints[joint].X - mouse.X, 2) + Math.Pow(_motionJoints[joint].Y - mouse.Y, 2));
		if (info.Started && !_motionBusy)
		{
			KeepMotion();
			_motionDrag = near;
		}
		if (_motionDrag >= 0 && (info.Dragging || info.Released))
			_motionJoints[_motionDrag] = (Math.Clamp(mouse.X, 0, image.Width), Math.Clamp(mouse.Y, 0, image.Height));
		if (_motionDrag >= 0 && !info.Pressed)
		{
			_motionDrag = -1;
			_motionRig = null;
			BuildMotion();
			SettleMotion();
		}
		c.WithClip(pane, () =>
		{
			c.DrawImage(image, RectI.From((int)Spot((0, 0)).X, (int)Spot((0, 0)).Y, (int)Spot((image.Width, image.Height)).X, (int)Spot((image.Width, image.Height)).Y), true);
			(double X, double Y) Between(int first, int second) => Spot(((_motionJoints[first].X + _motionJoints[second].X) / 2, (_motionJoints[first].Y + _motionJoints[second].Y) / 2));
			void Bone((double X, double Y) from, (double X, double Y) to) => c.Painter.StrokePolyline([from, to], 2, MotionBone);
			foreach (var (from, to) in MotionRig.Bones)
				Bone(Spot(_motionJoints[from]), Spot(_motionJoints[to]));
			Bone(Spot(_motionJoints[1]), Spot(_motionJoints[2]));
			Bone(Spot(_motionJoints[7]), Spot(_motionJoints[8]));
			Bone(Between(1, 2), Between(7, 8));
			Bone(Between(1, 2), Spot(_motionJoints[0]));
			var active = _motionDrag >= 0 ? _motionDrag : info.Hover ? near : -1;
			for (var joint = 0; joint < _motionJoints.Length; joint++)
			{
				var (x, y) = Spot(_motionJoints[joint]);
				var size = c.Dp(joint == active ? 6 : 4);
				c.FillEllipse(RectI.From((int)x - size, (int)y - size, (int)x + size, (int)y + size), MotionJoint);
			}
			if (active >= 0)
				MotionCaption(c, pane, MotionRig.JointNames[active]);
		});
	}

	private static void MotionHint(UiContext c, RectI pane, string text)
	{
		var area = pane.Inset(c.Dp(8));
		var top = area.Min.Y + (area.Dy - c.Measure(text, c.Metrics.SmallSize, c.Metrics.FontName, area.Dx, TextAlign.Center).Y) / 2;
		c.TextFont(RectI.From(area.Min.X, top, area.Max.X, area.Max.Y), text, c.Metrics.SmallSize, c.Metrics.FontName, c.Th.Text, TextAlign.Center);
	}

	private static void MotionCaption(UiContext c, RectI pane, string text)
	{
		var bar = RectI.From(pane.Min.X + 1, pane.Max.Y - c.Dp(22), pane.Max.X - 1, pane.Max.Y - 1);
		c.Fill(bar, c.Th.PanelDark);
		c.TextMid(RectI.From(bar.Min.X + c.Dp(6), bar.Min.Y, bar.Max.X - c.Dp(6), bar.Max.Y), text, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
	}

	private static PixelImage MotionBitmap(MotionPicture picture, int step)
	{
		var (width, height) = (picture.Width / step, picture.Height / step);
		var pixels = new byte[width * height * 4];
		for (var y = 0; y < height; y++)
			for (var x = 0; x < width; x++)
			{
				var (at, from) = ((y * width + x) * 4, (y * step * picture.Width + x * step) * 3);
				(pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (picture.Rgb[from], picture.Rgb[from + 1], picture.Rgb[from + 2], 255);
			}
		return new PixelImage(width, height, pixels, true);
	}

	/// <summary>The video with the person's points, which can be dragged to their right place.</summary>
	private void DrawMotionVideo(UiContext c, RectI pane)
	{
		c.Checkerboard(pane, c.Th.PanelDark, c.Th.PanelHeader, c.Dp(8));
		c.Stroke(pane, 1, c.Th.Border);
		c.MarkRect("motionVideoPane", pane);
		var info = Area("motionVideo").Update(c.Frame, pane, PointerCursor.Default);
		if (_motionPictures.Count == 0 && _motionPoses.Count == 0)
		{
			MotionHint(c, pane, _motionBusy && _motionVideo != "" ? "Reading the video..." : "Choose a video of a person, or New Motion to pose by hand");
			return;
		}
		var picture = _motionPictures.Count == 0 ? null : _motionPictures[_motionBusy ? ^1 : Math.Min(_motionPose / _motionStride, _motionPictures.Count - 1)];
		var pose = _motionBusy && picture is not null ? picture.Pose : _motionPose < _motionPoses.Count ? _motionPoses[_motionPose] : [];
		if (picture is not null && (_motionShot is null || !ReferenceEquals(picture, _motionShown)))
			(_motionShown, _motionShot) = (picture, MotionBitmap(picture, 1));
		var room = RectI.From(pane.Min.X + 1, pane.Min.Y + 1, pane.Max.X - 1, pane.Max.Y - c.Dp(22));
		var (width, height) = picture is null ? (512, 512) : (picture.Width, picture.Height);
		var scale = Math.Min((double)room.Dx / width, (double)room.Dy / height);
		var (left, top) = (room.Min.X + (int)(room.Dx - width * scale) / 2, room.Min.Y + (int)(room.Dy - height * scale) / 2);
		(double X, double Y) Spot(PosePoint point) => (left + point.X * scale, top + point.Y * scale);
		(double X, double Y) mouse = ((pane.Min.X + info.Position.X - left) / scale, (pane.Min.Y + info.Position.Y - top) / scale);
		var fixes = _motionBusy ? [] : _motionFixes.Where(fix => fix.At == _motionPose).Select(fix => fix.Point).ToHashSet();
		var near = -1;
		if (!_motionBusy && pose.Length > 0 && (info.Hover || info.Pressed))
		{
			var close = Enumerable.Range(0, pose.Length).Where(point => pose[point].Score >= MotionRig.Sure).DefaultIfEmpty(0).MinBy(point => Math.Pow(pose[point].X - mouse.X, 2) + Math.Pow(pose[point].Y - mouse.Y, 2));
			near = Math.Sqrt(Math.Pow(pose[close].X - mouse.X, 2) + Math.Pow(pose[close].Y - mouse.Y, 2)) * scale <= c.Dp(12) ? close : -1;
		}
		if (_motionPicking && !_motionBusy)
		{
			near = -1;
			if (info.Clicked && Host is IMotionHost host)
			{
				var time = _motionReadFrom + _motionPose * MotionRig.FrameMilliseconds / 1000.0;
				_motionPicks.RemoveAll(pick => Math.Abs(pick.Time - time) < 0.03);
				_motionPicks.Add(new MotionPick(time, Math.Clamp(mouse.X, 0, width), Math.Clamp(mouse.Y, 0, height)));
				_motionPicking = false;
				Fire(() => MotionReadAsync(host));
			}
		}
		if (info.RightClick && near >= 0 && fixes.Contains(near))
		{
			KeepMotion();
			_motionFixes.RemoveAll(fix => fix.At == _motionPose && fix.Point == near);
			BuildMotion();
		}
		if (info.Started && near >= 0 && info.Button != PointerButtons.Secondary)
		{
			KeepMotion();
			(_motionPoint, _motionPlaying, _motionGrab, _motionHeld) = (near, false, mouse, pose);
		}
		if (_motionPoint >= 0)
		{
			if (info.Dragging || info.Released)
			{
				int[] carried = MotionPosed ? PoseFixes.Carried(_motionPoint) : [_motionPoint];
				_motionFixes.RemoveAll(fix => fix.At == _motionPose && carried.Contains(fix.Point));
				if (MotionPosed)
					_motionFixes.AddRange(carried.Select(point => new PoseFix(_motionPose, point, _motionHeld[point].X + mouse.X - _motionGrab.X, _motionHeld[point].Y + mouse.Y - _motionGrab.Y)));
				else
					_motionFixes.Add(new PoseFix(_motionPose, _motionPoint, Math.Clamp(mouse.X, 0, width), Math.Clamp(mouse.Y, 0, height)));
				BuildMotion();
				pose = _motionPoses[_motionPose];
			}
			near = _motionPoint;
			if (!info.Pressed)
			{
				_motionPoint = -1;
				SettleMotion();
			}
		}
		c.WithClip(pane, () =>
		{
			if (picture is not null)
				c.DrawImage(_motionShot, RectI.From(left, top, left + (int)(width * scale), top + (int)(height * scale)), false);
			if (pose.Length > 0)
				foreach (var (from, to) in MotionBones)
					if (pose[from].Score >= MotionRig.Sure && pose[to].Score >= MotionRig.Sure)
						c.Painter.StrokePolyline([Spot(pose[from]), Spot(pose[to])], 2, MotionBone);
			for (var point = 0; point < pose.Length; point++)
			{
				if (pose[point].Score < MotionRig.Sure)
					continue;
				var (x, y) = Spot(pose[point]);
				var size = c.Dp(point == near ? 6 : 3);
				c.FillEllipse(RectI.From((int)x - size, (int)y - size, (int)x + size, (int)y + size), fixes.Contains(point) ? MotionFixed : MotionJoint);
			}
			MotionCaption(c, pane, near < 0 ? MotionPosed ? "Posed by hand" : GoPath.Base(_motionVideo) : MotionPointNames[near] + (fixes.Contains(near) ? " - set here, right-click to undo it" : MotionPosed ? " - drag to pose" : " - drag to fix"));
		});
	}

	private void DrawMotionResult(UiContext c, RectI pane)
	{
		c.Checkerboard(pane, c.Th.PanelDark, c.Th.PanelHeader, c.Dp(8));
		c.Stroke(pane, 1, c.Th.Border);
		c.MarkRect("motionResult", pane);
		var bar = RectI.From(pane.Min.X + 1, pane.Max.Y - c.Dp(28), pane.Max.X - 1, pane.Max.Y - 1);
		c.Fill(bar, c.Th.PanelDark);
		var room = RectI.From(pane.Min.X + 1, pane.Min.Y + 1, pane.Max.X - 1, bar.Min.Y);
		var (across, tall) = _motionLinked || _motionImage is null ? (48, 56) : (_motionImage.Width, _motionImage.Height);
		var part = _motionFour ? 2 : 1;
		var fit = Math.Max(0.1, Math.Min(room.Dx / part / (across * 1.6), room.Dy / part / (tall * 1.4)));
		fit = fit >= 1 ? Math.Floor(fit) : fit;
		var scale = _motionZoom == 0 ? fit : _motionZoom;
		var x = bar.Min.X + c.Dp(4);
		bool Press(string id, string label, int width, string tooltip, bool active = false)
		{
			var hit = c.Button(Bs(id), RectI.From(x, bar.Min.Y + 2, x + c.Dp(width), bar.Max.Y - 2), label, new ButtonOptions { Kind = ButtonKind.Dialog, Tooltip = tooltip, Active = active });
			x += c.Dp(width + 4);
			return hit;
		}
		if (Press("motionZoomOut", "-", 24, "Smaller"))
			_motionZoom = Math.Max(1, (int)Math.Ceiling(scale) - 1);
		if (Press("motionZoomFit", scale.ToString("0.##", CultureInfo.InvariantCulture) + "x", 40, "The size against the game; click to fill the space", _motionZoom == 0))
			_motionZoom = 0;
		if (Press("motionZoomIn", "+", 24, "Larger"))
			_motionZoom = Math.Min(16, (int)Math.Floor(scale) + 1);
		if (Press("motionSmoothView", "Soft", 42, "Soften the enlarged pixels in this preview", _motionSmoothView))
			_motionSmoothView = !_motionSmoothView;
		if (Press("motionFour", "All 4", 46, "Show all four directions", _motionFour))
			_motionFour = !_motionFour;
		if (x + c.Dp(50) <= bar.Max.X && Press("motionGhost", "Ghost", 50, "Show the frames before and after this one faintly", _motionGhost))
			_motionGhost = !_motionGhost;
		c.TextMid(RectI.From(x + c.Dp(4), bar.Min.Y, bar.Max.X - c.Dp(4), bar.Max.Y), _motionName, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		if (_motionAnimation is not { Frames.Count: > 0 } animation)
		{
			MotionHint(c, room, _motionImage is null ? "Choose a gani or an image of a character" : _motionBusy ? "Reading the video..." : "Choose a video to see the animation");
			return;
		}
		if (_motionLinked && _motionSprites is { } rig)
			PullMotionLimb(c, room, scale, rig);
		var frame = animation.FrameAt(Math.Min(Math.Clamp(_motionPose - MotionFirst, 0, MotionLast - MotionFirst) * MotionRig.FrameMilliseconds, animation.TotalDuration() - 1));
		void Show(RectI cell, int direction)
		{
			if (_motionGhost && animation.Frames.Count > 2)
				foreach (var other in new[] { frame - 1, frame + 1 }.Where(other => other >= 0 && other < animation.Frames.Count))
					c.WithOpacity(0.3, () => Draw(cell, direction, other));
			Draw(cell, direction, frame);
		}
		void Draw(RectI cell, int direction, int number)
		{
			var (picture, box) = GaniRenderer.RenderFrame(animation, number, direction, 1);
			var (left, top) = ((int)((cell.Min.X + cell.Max.X) / 2 + (box.Min.X - 24) * scale), (int)(cell.Max.Y - cell.Dy / 6 + (box.Min.Y - 48) * scale));
			c.WithClip(cell, () => c.DrawImage(picture, RectI.From(left, top, left + (int)(box.Dx * scale), top + (int)(box.Dy * scale)), !_motionSmoothView));
		}
		if (!_motionFour)
		{
			Show(room, _motionLinked ? _motionFacing : 2);
			return;
		}
		for (var direction = 0; direction < 4; direction++)
			Show(RectI.From(room.Min.X + room.Dx * (direction % 2) / 2, room.Min.Y + room.Dy * (direction / 2) / 2, room.Min.X + room.Dx * (direction % 2 + 1) / 2, room.Min.Y + room.Dy * (direction / 2 + 1) / 2), direction);
	}

	/// <summary>The playback buttons, and the pictures of the video with the used part, the changes of the limb and the fixes.</summary>
	private void DrawMotionTimeline(UiContext c, RectI r)
	{
		var (x, line) = (r.Min.X, c.Dp(28));
		bool Press(string id, string label, int width, string tooltip, bool active = false, bool disabled = false)
		{
			var hit = c.Button(Bs(id), RectI.From(x, r.Min.Y, x + c.Dp(width), r.Min.Y + line), label, new ButtonOptions { Kind = ButtonKind.Dialog, Tooltip = tooltip, Active = active, Disabled = disabled });
			x += c.Dp(width + 4);
			return hit && !disabled;
		}
		var empty = _motionPoses.Count == 0 || _motionBusy;
		if (Press("motionPlay", _motionPlaying ? "Pause" : "Play", 56, "Play or pause (Space)", _motionPlaying, empty))
			PlayMotion(!_motionPlaying);
		if (Press("motionFirst", "|<", 30, "To the start (Home)", disabled: empty))
			GoToMotion(MotionFirst);
		if (Press("motionBack", "<", 30, "One step back (Left; Shift for ten)", disabled: empty))
			GoToMotion(_motionPose - 1);
		if (Press("motionNext", ">", 30, "One step on (Right; Shift for ten)", disabled: empty))
			GoToMotion(_motionPose + 1);
		if (Press("motionLast", ">|", 30, "To the end (End)", disabled: empty))
			GoToMotion(MotionLast);
		if (Press("motionSpeed", MotionSpeeds[_motionSpeed].ToString("0.##", CultureInfo.InvariantCulture) + "x", 46, "How fast it plays here; the gani keeps its own speed"))
			_motionSpeed = (_motionSpeed + 1) % MotionSpeeds.Length;
		if (Press("motionTrimStart", "Start Here", 80, "The gani starts at this step (I)", disabled: empty || _motionPose > MotionLast))
			TrimMotion(_motionPose, MotionLast);
		if (Press("motionTrimEnd", "End Here", 74, "The gani ends at this step (O)", disabled: empty || _motionPose < MotionFirst))
			TrimMotion(MotionFirst, _motionPose);
		if (Press("motionTrimAll", "Use All", 62, "Use the whole part that was read", disabled: empty || (MotionFirst == 0 && MotionLast == _motionPoses.Count - 1)))
			TrimMotion(0, _motionPoses.Count - 1);
		if (Press("motionUnfix", "Clear Fixes", 88, "Take away the fixed points at this step", disabled: empty || !_motionFixes.Exists(fix => fix.At == _motionPose)))
		{
			KeepMotion();
			_motionFixes.RemoveAll(fix => fix.At == _motionPose);
			BuildMotion();
		}
		if (MotionPosed)
		{
			if (Press("motionKey", "Key Pose", 74, "Keep the whole pose as it is at this step (K)", disabled: empty))
				KeyMotionPose();
		}
		else if (Press("motionFindLoop", "Find Loop", 78, "Use the part that repeats best", disabled: empty))
			FindMotionLoop();
		if (Press("motionCopyPose", "Copy", 44, "Copy the pose of this step (Ctrl+C)", disabled: empty))
			CopyMotionPose();
		if (Press("motionPastePose", "Paste", 58, "Put the copied pose at this step (Ctrl+V)", disabled: empty || _motionPoseCopy is null))
			PasteMotionPose(_motionPoseCopy);
		if (Press("motionFlipPose", "Flip", 40, "Swap left and right in the pose of this step", disabled: empty))
			PasteMotionPose(PoseFixes.Flipped(_motionPoses[_motionPose]));
		if (!empty)
			c.TextMid(RectI.From(x + c.Dp(4), r.Min.Y, r.Max.X, r.Min.Y + line), string.Create(CultureInfo.InvariantCulture, $"Step {_motionPose + 1}/{_motionPoses.Count}, {_motionReadFrom + _motionPose * MotionRig.FrameMilliseconds / 1000.0:0.00} s, {_motionAnimation?.Frames.Count ?? 0} frames"), c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		var strip = RectI.From(r.Min.X, r.Min.Y + line + c.Dp(6), r.Max.X, r.Max.Y);
		c.Fill(strip, c.Th.PanelDark);
		c.Stroke(strip, 1, c.Th.Border);
		c.MarkRect("motionStrip", strip);
		if (_motionPoses.Count == 0)
			return;
		var pad = c.Dp(10);
		var inner = RectI.From(strip.Min.X + pad, strip.Min.Y + 1, strip.Max.X - pad, strip.Max.Y - 1);
		var (count, ruler, row) = (_motionPoses.Count, c.Dp(16), c.Dp(14));
		var pictures = RectI.From(inner.Min.X, inner.Min.Y + ruler, inner.Max.X, inner.Max.Y - row * 3);
		int At(int pose) => inner.Min.X + (int)((long)inner.Dx * pose / count);
		var info = Area("motionStrip").Update(c.Frame, strip, PointerCursor.Pointer);
		var under = Math.Clamp((int)((long)(info.Position.X - pad) * count / Math.Max(1, inner.Dx)), 0, count - 1);
		var kind = (info.Position.Y - (pictures.Max.Y - strip.Min.Y)) is >= 0 and var below ? (MotionGrip)Math.Min((int)MotionGrip.Sound, (int)MotionGrip.Change + below / row) : MotionGrip.None;
		IEnumerable<int> marks = kind switch { MotionGrip.Change when _motionLinked && _motionSprites is { } shown => shown.Changes(_motionFacing, _motionLimb), MotionGrip.Fix => _motionFixes.Select(fix => fix.At), MotionGrip.Sound => _motionSounds.Select(sound => sound.At), _ => [] };
		var mark = marks.Where(at => Math.Abs(At(at) - strip.Min.X - info.Position.X) <= c.Dp(7)).DefaultIfEmpty(-1).MinBy(at => Math.Abs(At(at) - strip.Min.X - info.Position.X));
		if (info.RightClick && !_motionBusy && mark >= 0)
		{
			KeepMotion();
			MoveMotionMark(kind, mark, -1);
			BuildMotion();
		}
		if (info.Started && !_motionBusy && info.Button != PointerButtons.Secondary)
		{
			var mouse = strip.Min.X + info.Position.X;
			var over = info.Position.Y >= ruler && info.Position.Y < pictures.Max.Y - strip.Min.Y;
			_motionGrip = over && Math.Abs(mouse - At(MotionFirst)) <= c.Dp(7) ? MotionGrip.First : over && Math.Abs(mouse - At(MotionLast + 1)) <= c.Dp(7) ? MotionGrip.Last : mark >= 0 ? kind : MotionGrip.Head;
			_motionMark = mark;
			if (_motionGrip != MotionGrip.Head)
				KeepMotion();
		}
		if (_motionGrip != MotionGrip.None && !_motionBusy)
		{
			var (first, last) = _motionGrip switch { MotionGrip.First => (Math.Min(under, MotionLast), MotionLast), MotionGrip.Last => (MotionFirst, Math.Max(under, MotionFirst)), _ => (MotionFirst, MotionLast) };
			if (_motionGrip >= MotionGrip.Change && under != _motionMark && MoveMotionMark(_motionGrip, _motionMark, under))
			{
				_motionMark = under;
				BuildMotion();
			}
			if ((first, last) != (MotionFirst, MotionLast))
			{
				_motionOptions = _motionOptions with { First = first, Count = last - first + 1 };
				BuildMotion();
			}
			GoToMotion(_motionGrip >= MotionGrip.Change ? _motionMark : _motionGrip == MotionGrip.Head ? under : _motionGrip == MotionGrip.First ? first : last);
			if (!info.Pressed)
			{
				if (_motionGrip != MotionGrip.Head)
					SettleMotion();
				_motionGrip = MotionGrip.None;
			}
		}
		c.WithClip(strip, () =>
		{
			var second = 1000 / MotionRig.FrameMilliseconds;
			for (var pose = 0; pose <= count; pose += second)
				c.Text(RectI.From(At(pose) + 2, inner.Min.Y + 1, At(pose) + c.Dp(50), pictures.Min.Y), (_motionReadFrom + pose / second).ToString("0.#", CultureInfo.InvariantCulture) + " s", c.Metrics.SmallSize - 2, c.Th.TextDim, TextAlign.Start);
			for (var pose = 0; pose < count; pose += second / 4)
				c.Fill(RectI.From(At(pose), pictures.Min.Y - c.Dp(pose % second == 0 ? 8 : 3), At(pose) + 1, pictures.Min.Y), c.Th.TextDim);
			if (_motionPictures.Count > 0 && pictures.Dy > 4)
			{
				var wide = Math.Max(8, pictures.Dy * _motionPictures[0].Width / _motionPictures[0].Height);
				for (var left = pictures.Min.X; left < pictures.Max.X; left += wide)
				{
					var index = Math.Min((int)((long)(left + wide / 2 - inner.Min.X) * count / inner.Dx) / _motionStride, _motionPictures.Count - 1);
					if (!_motionThumbs.TryGetValue(index, out var thumb))
						_motionThumbs[index] = thumb = MotionBitmap(_motionPictures[index], 4);
					thumb.Retained = true;
					c.WithClip(pictures, () => c.DrawImage(thumb, RectI.From(left, pictures.Min.Y, left + wide, pictures.Max.Y), false));
				}
			}
			var shade = new Rgba(0, 0, 0, 150);
			c.Fill(RectI.From(pictures.Min.X, pictures.Min.Y, At(MotionFirst), pictures.Max.Y), shade);
			c.Fill(RectI.From(At(MotionLast + 1), pictures.Min.Y, pictures.Max.X, pictures.Max.Y), shade);
			foreach (var edge in new[] { At(MotionFirst), At(MotionLast + 1) })
				c.Fill(RectI.From(edge - c.Dp(3), pictures.Min.Y, edge + c.Dp(3), pictures.Max.Y), MotionBone);
			void Marks(IEnumerable<int> poses, int top, Rgba color)
			{
				foreach (var pose in poses.Where(pose => pose >= 0 && pose < count).Distinct())
					c.FillEllipse(RectI.From(At(pose) - c.Dp(4), top + c.Dp(3), At(pose) + c.Dp(4), top + c.Dp(11)), color);
			}
			if (_motionLinked && _motionSprites is { } rig)
			{
				Marks(rig.Links.Where(change => change.From > 0).Select(change => change.From), pictures.Max.Y, c.Th.TextDim);
				Marks(rig.Changes(_motionFacing, _motionLimb), pictures.Max.Y, MotionJoint);
			}
			Marks(_motionFixes.Select(fix => fix.At), pictures.Max.Y + row, MotionFixed);
			Marks(_motionSounds.Select(sound => sound.At), pictures.Max.Y + row * 2, MotionBone);
			var head = (At(_motionPose) + At(_motionPose + 1)) / 2;
			c.Fill(RectI.From(head - 1, inner.Min.Y, head + 1, inner.Max.Y), new Rgba(0xff, 0x50, 0x50));
		});
	}
}
