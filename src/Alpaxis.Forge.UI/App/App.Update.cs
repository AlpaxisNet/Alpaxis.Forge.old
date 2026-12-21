using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private UpdateDialogState? _update;

	/// <summary>Orders versions: major and minor as integers and the patch as decimal digits, so 1.0.2 is newer than 1.0.11.</summary>
	public static bool IsNewerVersion(string latest, string current)
	{
		static (int Major, int Minor, string Patch) Parse(string version)
		{
			var core = version.TrimStart('v');
			var dash = core.IndexOf('-', StringComparison.Ordinal);
			if (dash >= 0)
				core = core[..dash];
			var parts = core.Split('.', 3);
			var major = parts.Length > 0 ? GoNumber.Atoi(parts[0]) : 0;
			var minor = parts.Length > 1 ? GoNumber.Atoi(parts[1]) : 0;
			return (major, minor, parts.Length == 3 ? parts[2] : "");
		}
		var (latestMajor, latestMinor, latestPatch) = Parse(latest);
		var (currentMajor, currentMinor, currentPatch) = Parse(current);
		var order = latestMajor.CompareTo(currentMajor);
		if (order == 0)
			order = latestMinor.CompareTo(currentMinor);
		if (order == 0)
			order = string.CompareOrdinal(latestPatch, currentPatch);
		return order > 0;
	}

	/// <summary>Looks for a newer release, showing progress when asked for and only an offer otherwise.</summary>
	private void CheckUpdate(bool manual, TimeSpan delay)
	{
		UpdateDialogState? dialog = null;
		if (manual)
		{
			dialog = new UpdateDialogState { Checking = true };
			_update = dialog;
		}
		Fire(async () =>
		{
			if (delay > TimeSpan.Zero)
				await Task.Delay(delay).ConfigureAwait(true);
			UpdateOffer? offer = null;
			string? failure = null;
			try
			{
				offer = await Host.CheckForUpdateAsync().ConfigureAwait(true);
			}
			catch (Exception problem) when (problem is not OperationCanceledException)
			{
				failure = problem.Message;
			}
			FinishUpdateCheck(dialog, offer?.Version ?? "", failure);
			if (_update is { } shown && offer is not null && shown.Version == offer.Version)
				shown.Notes = [.. offer.Notes];
		});
	}

	private void FinishUpdateCheck(UpdateDialogState? dialog, string version, string? failure)
	{
		var newer = failure is null && version != "" && IsNewerVersion(version, AppVersion()) && version != SkipUpdate;
		if (dialog is null)
		{
			if (newer && _update is null)
				_update = new UpdateDialogState { Version = version };
		}
		else if (_update != dialog)
		{
		}
		else if (failure is not null)
		{
			dialog.Checking = false;
			dialog.Problem = "Update check failed: " + failure;
		}
		else if (newer)
		{
			dialog.Checking = false;
			dialog.Version = version;
		}
		else
		{
			dialog.Checking = false;
			dialog.Problem = "You're up to date!";
		}
	}

	private void StartInstall(UpdateDialogState dialog)
	{
		SyncDocTitles();
		if (Docs.Exists(doc => doc.Title.StartsWith('*')))
		{
			dialog.Problem = "Save your open files before updating.";
			return;
		}
		dialog.Installing = true;
		dialog.Problem = "";
		Fire(async () =>
		{
			try
			{
				await Host.InstallUpdateAsync().ConfigureAwait(true);
			}
			catch (Exception problem) when (problem is not OperationCanceledException)
			{
				dialog.Installing = false;
				dialog.Problem = "Update failed: " + problem.Message;
			}
		});
	}

	private void DrawUpdateDialog(UiContext c, RectI window)
	{
		var d = _update;
		if (d is null)
			return;
		var failed = d.Problem.StartsWith("Update failed", StringComparison.Ordinal);
		var offer = d.Version != "" && !d.Installing && !failed;
		var width = Math.Min(c.Dp(360), window.Dx);
		var height = c.Dp(92);
		var rows = new List<string>();
		var bullets = new List<bool>();
		var notesH = 0;
		if (offer && d.Notes.Count > 0)
		{
			width = Math.Min(c.Dp(480), window.Dx);
			foreach (var change in d.Notes)
			{
				var lines = c.WrapFast(change, 12, c.Metrics.FontName, width - c.Dp(70));
				for (var index = 0; index < lines.Count; index++)
				{
					rows.Add(lines[index]);
					bullets.Add(index == 0);
				}
			}
			notesH = Math.Max(0, Math.Min(rows.Count * c.Dp(19) + c.Dp(12), Math.Min(c.Dp(260), window.Dy - c.Dp(214))));
		}
		if (offer)
		{
			height = c.Dp(150);
			if (notesH > 0)
				height += notesH + c.Dp(8);
		}
		else if (failed)
		{
			height = c.Dp(130);
		}
		var r = RectI.From(0, 0, width, height).Add(new PointI(window.Min.X + (window.Dx - width) / 2, window.Min.Y + c.Dp(48)));
		Area("updateBlock").Update(c.Frame, r, PointerCursor.Default);
		var body = DialogFrame(c, r, "updateDialog", d.Version != "" ? "Update Available" : "Check for Updates", "sync");
		var closeR = RectI.From(r.Max.X - c.Dp(32), r.Min.Y + c.Dp(6), r.Max.X - c.Dp(8), r.Min.Y + c.Dp(30));
		c.MarkRect("updateClose", closeR);
		if (c.Button(Bs("updateClose"), closeR, "×", new ButtonOptions { Kind = ButtonKind.TitleBar }))
			_update = null;
		var line = RectI.From(body.Min.X + c.Dp(14), body.Min.Y + c.Dp(12), body.Max.X - c.Dp(14), body.Max.Y - c.Dp(8));
		if (!offer)
		{
			var text = d.Problem;
			var color = c.Th.Text;
			if (d.Installing)
			{
				text = "Downloading and installing...";
			}
			else if (d.Checking)
			{
				text = "Checking for updates...";
			}
			else if (d.Problem != "You're up to date!")
			{
				color = new Rgba(0xff, 0x6b, 0x6b);
			}
			c.Text(line, text, 13, color, TextAlign.Start);
			return;
		}
		var headline = "Alpaxis Forge " + d.Version + " is available.";
		var headlineColor = c.Th.Text;
		if (d.Problem != "")
		{
			headline = d.Problem;
			headlineColor = new Rgba(0xff, 0x6b, 0x6b);
		}
		c.Text(RectI.From(line.Min.X, line.Min.Y, line.Max.X, line.Min.Y + c.Dp(20)), headline, 13, headlineColor, TextAlign.Start);
		var top = line.Min.Y + c.Dp(30);
		if (notesH > 0)
		{
			var box = RectI.From(line.Min.X, top, line.Max.X, top + notesH);
			c.MarkRect("update.notes", box);
			c.Fill(box, c.Th.PanelDark);
			var content = rows.Count * c.Dp(19) + c.Dp(12);
			var info = Area("updateNotes").Update(c.Frame, box, PointerCursor.Default);
			d.Scroll.Offset += info.Scroll.Y;
			d.Scroll.Clamp(content - notesH);
			if (content > notesH)
			{
				d.Scroll.Offset = c.Scrollbar(Bs("updateNotesBar"), RectI.From(box.Max.X - c.Dp(10), box.Min.Y, box.Max.X, box.Max.Y), d.Scroll.Offset, content, notesH);
				d.Scroll.Clamp(content - notesH);
			}
			c.WithClip(box, () =>
			{
				for (var index = 0; index < rows.Count; index++)
				{
					var y = box.Min.Y + c.Dp(6) + index * c.Dp(19) - d.Scroll.Offset;
					if (y + c.Dp(19) < box.Min.Y || y > box.Max.Y)
						continue;
					if (bullets[index])
						c.Fill(RectI.From(box.Min.X + c.Dp(9), y + c.Dp(8), box.Min.X + c.Dp(12), y + c.Dp(11)), c.Th.Text);
					c.Text(RectI.From(box.Min.X + c.Dp(20), y + c.Dp(2), box.Min.X + c.Dp(20) + 100000, y + c.Dp(22)), rows[index], 12, c.Th.Text, TextAlign.Start);
				}
			});
			top = box.Max.Y + c.Dp(8);
		}
		d.Skip = c.Checkbox(Bs("updateSkip"), RectI.From(line.Min.X, top, line.Min.X + c.Dp(180), top + c.Dp(22)), "Skip this version", d.Skip);
		var now = RectI.From(body.Max.X - c.Dp(112), body.Max.Y - c.Dp(34), body.Max.X - c.Dp(10), body.Max.Y - c.Dp(8));
		if (DialogButton(c, "updateLater", RectI.From(now.Min.X - c.Dp(76), now.Min.Y, now.Min.X - c.Dp(8), now.Max.Y), "Later"))
		{
			SkipUpdate = d.Skip ? d.Version : "";
			_update = null;
			SaveSettings();
		}
		if (DialogButton(c, "updateNow", now, "Update Now"))
			StartInstall(d);
	}

	private sealed class UpdateDialogState
	{
		public bool Checking;
		public bool Skip;
		public bool Installing;
		public string Version = "";
		public string Problem = "";
		public List<string> Notes = [];
		public ScrollState Scroll = new();
	}
}
