using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private bool _motionSounding;
	private string _motionSound = "";
	private int _motionSoundScroll;
	private int _motionUsedScroll;
	private List<string>? _motionSoundFiles;

	/// <summary>The sounds that can be found, the ones the motion plays, and the buttons to add and remove them.</summary>
	private void DrawMotionSounds(UiContext c, RectI pane)
	{
		_motionSoundFiles ??= [.. Assets.ListFiles("sounds").Concat(Assets.WorkspaceFiles()).Where(file => GoPath.Ext(file).ToLowerInvariant() is ".wav" or ".mp3" or ".ogg").Select(file => GoPath.Base(file.Replace('\\', '/'))).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
		var (line, gap) = (c.Dp(28), c.Dp(6));
		var search = RectI.From(pane.Min.X, pane.Min.Y, pane.Max.X, pane.Min.Y + line);
		c.MarkRect("motionSoundSearch", search);
		var filter = c.Input(Input("motionSoundSearch"), search, "", "Search sounds").Text.Trim();
		var files = _motionSoundFiles.Where(file => file.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
		var half = pane.Min.X + pane.Dx / 2;
		var bottom = pane.Max.Y - line - gap;
		var list = RectI.From(pane.Min.X, search.Max.Y + gap, half - gap / 2, bottom);
		var used = RectI.From(half + gap / 2, search.Max.Y + gap, pane.Max.X, bottom);
		if (Rows(c, "motionSoundList", list, files, index => files[index] == _motionSound, ref _motionSoundScroll) is >= 0 and var picked)
		{
			_motionSound = files[picked];
			PlaySoundNamed(_motionSound, 1);
		}
		if (files.Count == 0)
			MotionHint(c, list, "No sounds found");
		var sounds = _motionSounds.OrderBy(sound => sound.At).ToList();
		if (Rows(c, "motionSoundUsed", used, [.. sounds.Select(sound => string.Create(CultureInfo.InvariantCulture, $"{_motionReadFrom + sound.At * MotionRig.FrameMilliseconds / 1000.0:0.00} s  {sound.File}"))], index => sounds[index].At == _motionPose, ref _motionUsedScroll) is >= 0 and var gone)
			GoToMotion(sounds[gone].At);
		if (sounds.Count == 0)
			MotionHint(c, used, "No sounds in the motion yet");
		var add = RectI.From(pane.Min.X, pane.Max.Y - line, pane.Min.X + c.Dp(84), pane.Max.Y);
		var ready = !_motionBusy && _motionSound != "" && _motionPoses.Count > 0;
		if (c.Button(Bs("motionSoundAdd"), add, "Add Here", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = !ready, Tooltip = "Play the chosen sound at this step" }) && ready && !_motionSounds.Contains(new MotionSound(_motionPose, _motionSound)))
		{
			KeepMotion();
			_motionPlaying = false;
			_motionSounds.Add(new MotionSound(_motionPose, _motionSound));
			BuildMotion();
		}
		if (c.Button(Bs("motionFootsteps"), RectI.From(add.Max.X + c.Dp(4), add.Min.Y, add.Max.X + c.Dp(96), add.Max.Y), "Footsteps", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = !ready, Tooltip = "Play the chosen sound wherever a foot lands" }) && ready)
		{
			KeepMotion();
			_motionSounds = [.. _motionSounds.Union(Footsteps.Find(_motionPoses).Select(at => new MotionSound(at, _motionSound)))];
			BuildMotion();
			SettleMotion();
		}
		var here = !_motionBusy && _motionSounds.Exists(sound => sound.At == _motionPose);
		if (c.Button(Bs("motionSoundRemove"), RectI.From(half + gap / 2, add.Min.Y, half + gap / 2 + c.Dp(104), add.Max.Y), "Remove Here", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = !here, Tooltip = "Take away the sounds at this step; a right-click on their mark in the timeline does the same" }) && here)
		{
			KeepMotion();
			_motionSounds.RemoveAll(sound => sound.At == _motionPose);
			BuildMotion();
		}
	}

	private int Rows(UiContext c, string id, RectI list, List<string> rows, Func<int, bool> chosen, ref int scroll)
	{
		var high = c.Dp(20);
		c.Fill(list, c.Th.PanelDark);
		c.Stroke(list, 1, c.Th.Border);
		c.MarkRect(id, list);
		var info = Area(id).Update(c.Frame, list, PointerCursor.Pointer);
		var top = scroll = Math.Clamp(scroll + info.Scroll.Y, 0, Math.Max(0, rows.Count * high - list.Dy));
		var over = info.Hover && (info.Position.Y + top) / high is var row && row < rows.Count ? row : -1;
		c.WithClip(list, () =>
		{
			for (var index = top / high; index < rows.Count && index * high - top < list.Dy; index++)
			{
				var item = RectI.From(list.Min.X + 1, list.Min.Y + index * high - top, list.Max.X - 1, list.Min.Y + (index + 1) * high - top);
				if (index == over || chosen(index))
					c.Fill(item, chosen(index) ? c.Th.PanelRaised : c.Th.Panel);
				c.TextMid(RectI.From(item.Min.X + c.Dp(6), item.Min.Y, item.Max.X - c.Dp(4), item.Max.Y), rows[index], c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
			}
		});
		return info.Clicked ? over : -1;
	}
}
