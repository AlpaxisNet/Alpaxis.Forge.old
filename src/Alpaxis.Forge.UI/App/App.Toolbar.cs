using System;
using System.Globalization;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private void DrawMainToolbar(UiContext c, RectI r)
	{
		c.MarkRect("toolbar", r);
		c.Fill(r, c.Th.Panel);
		c.Fill(RectI.From(r.Min.X, r.Max.Y - 1, r.Max.X, r.Max.Y), c.Th.Border);
		var pad = c.Dp(8);
		var gap = c.Dp(4);
		var size = c.Dp(34);
		var height = r.Dy - c.Dp(17);
		var x = r.Min.X + pad;
		var y = r.Min.Y + pad;
		bool AddButton(string id, string iconName, string tip, bool active)
		{
			var rect = RectI.From(x, y, x + size, y + height);
			c.MarkRect("mainToolbar:" + id, rect);
			x += size + gap;
			return c.Button(Bs(id), rect, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(iconName, IconWhite), IconSize = 16, Active = active, Tooltip = tip });
		}
		var separators = 0;
		void AddSeparator()
		{
			var rect = RectI.From(x + 4, r.Min.Y + 8, x + 5, r.Max.Y - 8);
			c.MarkRect("mainToolbar:sep:" + (separators++).ToString(CultureInfo.InvariantCulture), rect);
			c.Fill(rect, c.Th.PanelDark);
			x += 9 + gap;
		}
		var level = ActiveLevel();
		if (AddButton("new", "file", "New - create a blank file", false))
		{
			CloseModals();
			ShowNewFile = true;
		}
		if (AddButton("open", "folder-open", "Open file", false))
		{
			CloseModals();
			OpenNativeFile();
		}
		if (AddButton("defaults", "book", "Open Default - ganis and levels from your working directory", ShowDefaults))
		{
			CloseModals();
			OpenDefaults();
		}
		if (AddButton("save", "save", "Save (Ctrl+S)", false))
			SaveActive();
		if (AddButton("saveAs", "save-as", "Save As", false))
		{
			CloseModals();
			SaveAsActive();
		}
		if (AddButton("saveAll", "save-all", "Save All", false))
			SaveAll();
		AddSeparator();
		if (AddButton("workingDir", "folder", "Set Working Directory", false))
			ChooseWorkingDirectory();
		AddSeparator();
		var schemeRect = RectI.From(x, y, x + size, y + size);
		_menuTrig.Add(schemeRect);
		if (AddButton("colorScheme", "palette", "Color Scheme", Menu == "theme"))
		{
			if (Menu == "theme")
			{
				Menu = "";
			}
			else
			{
				Menu = "theme";
				MenuRect = RectI.From(schemeRect.Min.X, schemeRect.Max.Y + 2, schemeRect.Min.X + 150, schemeRect.Max.Y + 2 + 430);
			}
		}
		if (level is not null)
		{
			var background = RectI.From(x - gap, r.Min.Y + 8, x - gap + 60, r.Min.Y + 40);
			c.MarkRect("mainToolbar:bg", background);
			x = background.Max.X + 8;
			c.Raised(background, new Rgba(0, 0, 0), c.Th.BorderLight, c.Th.Border);
			var swatch = RectI.From(background.Min.X + 1, background.Min.Y + 1, background.Max.X - 1, background.Max.Y - 1);
			c.Fill(swatch, VoidColor);
			c.Stroke(swatch, 1, c.Th.Border);
			var info = Area("bgColor").Update(c.Frame, background, PointerCursor.Pointer);
			if (info.Clicked)
				OpenColorDialog("Canvas Background / Void Color", VoidColor, color =>
				{
					VoidColor = color;
					SaveSettings();
				});
			else if (info.Hover)
				c.Stroke(background, 1, c.Th.BorderHover);
		}
		AddSeparator();
		if (AddButton("closeAll", "times", "Close All", false))
		{
			Docs.Clear();
			Active = -1;
		}
		if (AddButton("reset", "recycle", "Reset Editor", false))
			ResetEditor(level);
		AddSeparator();
		if (AddButton("settings", "gear", "Settings", ShowSettings))
		{
			var was = ShowSettings;
			CloseModals();
			ShowSettings = !was;
			SettingsTab = 0;
		}
		if (Host.CanCheckForUpdates && AddButton("update", "sync", "Check for Updates", UpdateOpen) && !UpdateOpen)
			CheckUpdate(true, TimeSpan.Zero);
		AddSeparator();
		if (Active >= 0 && Docs[Active].Kind == DocKind.Gani)
		{
			if (AddButton("exportAnim", "npc-export", "Export Animation (GIF / MP4 / WebM)", ShowGaniExport))
				OpenGaniExport();
		}
		if (Host is IMotionHost && AddButton("importMotion", "user", "Import Motion - make a gani from a video of a person", Active >= 0 && Docs[Active].Kind == DocKind.Motion))
			OpenMotion();
		if (level is not null)
		{
			var playWidth = c.Dp(65);
			var playerWidth = c.Dp(79);
			var right = r.Max.X - pad;
			var playRect = RectI.From(right - playWidth, y, right, y + size);
			right -= playWidth + gap;
			var playerRect = RectI.From(right - playerWidth, y, right, y + size);
			c.MarkRect("mainToolbar:play", playRect);
			c.MarkRect("mainToolbar:player", playerRect);
			var label = PlayMode ? "■ Stop" : "▶ Play";
			var tip = PlayMode ? "Stop Play Mode (F4)" : "Play Mode (F4)";
			if (c.Button(Bs("play"), playRect, label, new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = tip }))
			{
				if (PlayMode)
					PlayMode = false;
				else
					TogglePlay();
			}
			if (c.Button(Bs("player"), playerRect, "Player", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted("user", 32, IconWhite), IconSize = 14, Tooltip = "Player Settings" }))
			{
				CloseModals();
				OpenPlayerSettings();
			}
		}
		else if (Docs.Count > 0 && Docs[Active].Kind == DocKind.Gani && Docs[Active].Gani is { } animation)
		{
			var width = c.Dp(118);
			var left = r.Max.X - pad - width;
			var minimum = c.Dp(842);
			if (left < minimum)
				left = minimum;
			var rect = RectI.From(left, y, left + width, y + c.Dp(35));
			var label = animation.Movie ? "→ Sprite Mode" : "→ Movie Mode";
			var tip = animation.Movie ? "Switch to Sprite Mode" : "Switch to Movie Mode";
			if (c.Button(Bs("movieMode"), rect, label, new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = tip, Active = animation.Movie }))
				GaniMoviePrompt(Docs[Active]);
		}
	}

	private void ResetEditor(LevelDocument? level)
	{
		if (level is not null && level.Path != "")
		{
			Fire(async () =>
			{
				var reloaded = await LevelDocument.OpenAsync(Assets, Art, Storage, level.Path).ConfigureAwait(true);
				if (reloaded is null)
					return;
				level.Level = reloaded.Level;
				level.Tileset = reloaded.Tileset;
				level.Dirty = false;
				_status = "Reloaded " + level.Name;
			});
			return;
		}
		if (Active >= 0 && Docs[Active] is { Kind: DocKind.Gani, GaniPath: not "" } doc)
			ResetGani(doc);
	}

	/// <summary>Runs asynchronous work started from the interface; a failure goes to the status bar.</summary>
	public void Fire(Func<Task> work) => _ = Run(work);

	private async Task Run(Func<Task> work)
	{
		try
		{
			await work().ConfigureAwait(true);
		}
		catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or LevelFormatException or ArgumentException or InvalidOperationException)
		{
			_status = failure.Message;
		}
		Host.RequestFrame();
	}
}
