using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly ScrollState _defaultScroll = new();
	private string _menuSeen = "";
	private int _menuFrame;
	private Action? _confirmYes;
	private string _confirmMsg = "";
	private bool _confirmClear;
	private bool _confirmClearChecked;

	/// <summary>How many documents were started with a new file command, for naming the next.</summary>
	public int NewCounter { get; set; } = 2;

	/// <summary>Whether a confirmation is shown.</summary>
	public bool ShowConfirm { get; set; }

	/// <summary>Whether any dialog that blocks the editor is open.</summary>
	public bool AnyDialogOpen() => McpOpen || ShowGmap || ShowPlayer || NpcModal is not null || SmallDialogOpen();

	/// <summary>Whether a dialog without a tutorial is open.</summary>
	private bool SmallDialogOpen() => ShowAbout || ShowSettings || ShowNewFile || ShowDefaults || ShowConfirm || ShowGaniExport || ShowGaniImport || ShowGaniImages || ShowParticleExport || ShowObject || _cssEditor is not null || _tsDlg is not null || _tileDlg != TileDlgNone;

	/// <summary>Closes the dialogs and menus that closing every modal also takes away.</summary>
	private void CloseDialogs()
	{
		ShowObject = false;
		NpcModal = null;
		ShowPlayer = false;
		ShowConfirm = false;
		McpOpen = false;
		DropdownId = "";
	}

	private bool _frameHooked;

	/// <summary>Draws the dialogs and menus on top of everything, in the order they stack.</summary>
	private void DrawOverlays(UiContext c, RectI window)
	{
		if (!_frameHooked)
		{
			_frameHooked = true;
			LoadSettings();
			RestoreSession();
			if (Assets.Workspace == "" && _tutorialsSeen.Contains("forge"))
				AskConfirm("Forge ships without game art. Choose the folder that holds your own images, ganis, sounds and levels; it is scanned for every file the editor needs.", false, ChooseWorkingDirectory);
			if (Host.CanCheckForUpdates)
				CheckUpdate(false, TimeSpan.FromSeconds(3));
		}
		var titleHeight = Host.DrawsTitleBar ? c.Dp(_metrics.TitleBarHeight) : 0;
		var body = RectI.From(window.Min.X, window.Min.Y + titleHeight, window.Max.X, window.Max.Y);
		if (ShowAbout)
			DrawAbout(c, body);
		if (McpOpen)
			DrawMcp(c, body);
		if (ShowSettings)
			DrawSettings(c, body);
		if (ShowNewFile)
			DrawNewFile(c, body);
		if (ShowDefaults)
			DrawOpenDefault(c, body);
		if (ShowObject)
			DrawObjectDialog(c, body);
		if (NpcModal is not null)
			DrawNpcDialog(c, body);
		if (_tileDlg != TileDlgNone)
			DrawTileObjectDialog(c, body);
		if (ShowGmap)
			DrawGmapDialog(c, body);
		DrawReference(c, body);
		if (ShowGaniExport)
			DrawGaniExport(c, window);
		if (ShowGaniImport)
			DrawGaniImport(c, window);
		if (ShowGaniImages)
			DrawGaniImages(c, window);
		if (ShowParticleExport)
			DrawParticleExport(c, window);
		if (_shotOpen)
			DrawScreenshotDialog(c, window);
		DrawTilesetDialog(c, body);
		if (_cssEditor is not null)
			DrawCssDialog(c, body);
		if (ShowPlayer)
			DrawPlayerSettings(c, body);
		if (ShowConfirm)
			DrawConfirm(c, body);
		if (_colorDlg is not null)
			DrawColorDialog(c, body);
		if (Menu != "")
			DrawMenu(c, body);
		DrawDropdownOverlay(c, body);
		DrawLinkHelper(c, body);
		DrawUpdateDialog(c, body);
		_menuTrig.Clear();
		_dropdownTrig.Clear();
		FinishSessionFrame(c.Frame.Now);
	}

	private void DrawNewFile(UiContext c, RectI window)
	{
		var r = Centered(window, 223, 242);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, new Rgba(0x40, 0x40, 0x40));
		c.Text(RectI.From(r.Min.X + 30, r.Min.Y + 26, r.Max.X - 30, r.Min.Y + 46), "New File", 13, c.Th.Text, TextAlign.Start);
		(string Id, string Label, string Format)[] items =
		[
			("newNW", ".nw — Level (text)", "nw"),
			("newGraal", ".graal — Classic Binary", "graal"),
			("newZelda", ".zelda — Zelda Binary", "zelda"),
			("newGani", ".gani — Animation", "gani"),
		];
		var y = r.Min.Y + 49;
		foreach (var item in items)
		{
			var br = RectI.From(r.Min.X + 30, y, r.Min.X + 193, y + 26);
			if (c.Button(Bs(item.Id), br, item.Label, new ButtonOptions { Kind = ButtonKind.Small, AlignLeft = true, PadX = 5 }))
			{
				ShowNewFile = false;
				if (item.Format == "gani")
				{
					OpenDocument(new Doc { Kind = DocKind.Gani, Title = string.Create(CultureInfo.InvariantCulture, $"New {NewCounter}.gani"), Gani = Animation.Create() });
					NewCounter++;
				}
				else
				{
					var level = new LevelDocument(Assets, Art);
					level.Level.SourceFormat = item.Format;
					level.Zoom = 2;
					level.CenterPending = true;
					AddLevelTab(level);
					Docs[Active].Title = string.Create(CultureInfo.InvariantCulture, $"new {NewCounter}.{item.Format}");
					NewCounter++;
				}
			}
			y += 34;
		}
		if (c.Button(Bs("newCancel"), RectI.From(r.Min.X + 130, r.Min.Y + 192, r.Min.X + 193, r.Min.Y + 218), "Cancel", new ButtonOptions { Kind = ButtonKind.Small }))
			ShowNewFile = false;
	}

	private List<string> _defaultGanis = [];
	private List<string> _defaultLevels = [];

	/// <summary>Opens the list of ganis and levels in the working folder and among the program's own files.</summary>
	private void OpenDefaults()
	{
		var files = Assets.ListFiles("ganis").Concat(Assets.ListFiles("levels")).Concat(Assets.WorkspaceFiles()).DistinctBy(GoPath.Base, StringComparer.OrdinalIgnoreCase).OrderBy(GoPath.Base, StringComparer.OrdinalIgnoreCase).ToList();
		_defaultGanis = [.. files.Where(file => GoPath.Ext(file).Equals(".gani", StringComparison.OrdinalIgnoreCase))];
		_defaultLevels = [.. files.Where(file => GoPath.Ext(file).ToLowerInvariant() is ".nw" or ".graal" or ".zelda" or ".gmap")];
		_defaultScroll.Offset = 0;
		Input("defaultFilter").SetText("");
		ShowDefaults = true;
	}

	private void DrawOpenDefault(UiContext c, RectI window)
	{
		var filter = Input("defaultFilter").Text.Trim();
		var valid = (DefaultTab == 0 ? _defaultGanis : _defaultLevels).Where(file => GoPath.Base(file).Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
		var contentH = Math.Clamp(window.Dy - 140, 120, 420);
		var r = Centered(window, 420, contentH + 127);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.PanelDark);
		var title = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Min.Y + 42);
		c.Fill(title, c.Th.DialogTitle);
		c.DrawIcon(Icon("book", IconWhite), RectI.From(title.Min.X + 14, title.Min.Y + 9, title.Min.X + 30, title.Min.Y + 25));
		c.Text(RectI.From(title.Min.X + 38, title.Min.Y + 9, title.Max.X - 150, title.Min.Y + 27), "Open Default", c.Metrics.BodySize, new Rgba(0xc0, 0xc0, 0xc0), TextAlign.Start);
		string[] tabNames = ["Ganis", "Levels"];
		int[] tabWidths = [65, 73];
		var tx = title.Max.X;
		for (var index = tabNames.Length - 1; index >= 0; index--)
			tx -= tabWidths[index];
		for (var index = 0; index < tabNames.Length; index++)
		{
			var tr = RectI.From(tx, title.Min.Y, tx + tabWidths[index], title.Min.Y + 38);
			var info = Area("defaultTab:" + tabNames[index]).Update(c.Frame, tr, PointerCursor.Pointer);
			if (DefaultTab == index)
				c.Fill(tr, new Rgba(0x44, 0x72, 0xc4));
			else if (info.Hover)
				c.Fill(tr, c.Th.TabHoverBg);
			c.TextMid(tr, tabNames[index], c.Metrics.BodySize, DefaultTab == index ? c.Th.TextOn : c.Th.TextDim, TextAlign.Center);
			if (info.Clicked)
			{
				DefaultTab = index;
				_defaultScroll.Offset = 0;
			}
			tx += tabWidths[index];
		}
		_ = c.Input(Input("defaultFilter"), RectI.From(r.Min.X + 10, r.Min.Y + 48, r.Max.X - 10, r.Min.Y + 74), "", "Filter");
		var content = RectI.From(r.Min.X + 2, r.Min.Y + 80, r.Max.X - 2, r.Max.Y - 47);
		c.Fill(content, c.Th.Panel);
		if (valid.Count == 0)
			c.TextMid(content, filter != "" ? "Nothing matches the filter" : Assets.Workspace == "" ? "Choose a working directory first" : DefaultTab == 0 ? "No ganis in the working directory" : "No levels in the working directory", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Center);
		var maxScroll = Math.Max(0, valid.Count * 43 - content.Dy);
		var list = Area("defaultList").Update(c.Frame, content, PointerCursor.Default);
		if (list.Scroll.Y != 0)
			_defaultScroll.Offset += list.Scroll.Y;
		_defaultScroll.Clamp(maxScroll);
		var hoverRow = -1;
		if (list.Hover)
		{
			var index = (list.Position.Y + _defaultScroll.Offset) / 43;
			if (index >= 0 && index < valid.Count)
				hoverRow = index;
		}
		var y = content.Min.Y - _defaultScroll.Offset;
		c.WithClip(content, () =>
		{
			for (var index = 0; index < valid.Count; index++)
			{
				var item = RectI.From(content.Min.X, y, content.Max.X, y + 43);
				if (index == hoverRow)
					c.Fill(item, c.Th.PanelRaised);
				c.Fill(RectI.From(item.Min.X, item.Max.Y - 1, item.Max.X, item.Max.Y), c.Th.PanelDark);
				c.Text(RectI.From(item.Min.X + 16, item.Min.Y + 12, item.Max.X - 16, item.Min.Y + 30), GoPath.Base(valid[index]), c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
				y += 43;
			}
		});
		if (list.Clicked)
		{
			var index = (list.Position.Y + _defaultScroll.Offset) / 43;
			if (index >= 0 && index < valid.Count)
				OpenBundledFile(valid[index]);
		}
		ScrollBar(c, "defaultListBar", content, _defaultScroll, valid.Count * 43);
		if (c.Button(Bs("defaultOpenCancel"), RectI.From(r.Max.X - 88, r.Max.Y - 31, r.Max.X - 16, r.Max.Y - 5), "Cancel", new ButtonOptions { Kind = ButtonKind.Dialog }))
			ShowDefaults = false;
	}

	/// <summary>Opens one of the program's own animations or levels as a new tab.</summary>
	private void OpenBundledFile(string file)
	{
		var name = GoPath.Base(file);
		if (Assets.Read(file) is not { } data)
			return;
		try
		{
			if (DefaultTab == 0)
			{
				OpenGani(name, data, "");
				ShowDefaults = false;
				return;
			}
			var level = LoadBundledLevel(file, data);
			level.Zoom = 2;
			level.CenterPending = true;
			AddLevelTab(level);
			ShowDefaults = false;
		}
		catch (Exception failure) when (failure is LevelFormatException or ArgumentException or InvalidOperationException or FormatException)
		{
			_status = "Open failed: " + failure.Message;
		}
	}

	/// <summary>Opens a bundled level, reading the members of a map from beside it.</summary>
	private LevelDocument LoadBundledLevel(string file, byte[] data)
	{
		var name = GoPath.Base(file);
		if (!GoPath.Ext(name).Equals(".gmap", StringComparison.OrdinalIgnoreCase))
		{
			var level = LevelDocument.Load(Assets, Art, data, name);
			level.Path = "";
			return level;
		}
		var map = LevelDocument.NewGMap(Assets, Art, data, name, member =>
		{
			var beside = GoPath.Join(GoPath.Dir(file), member.File());
			if (Assets.Read(beside) is { } bytes)
			{
				try
				{
					return LevelFormat.Decode(bytes, beside);
				}
				catch (LevelFormatException)
				{
					return null;
				}
			}
			return null;
		});
		map.Dirty = false;
		return map;
	}

	private void DrawConfirm(UiContext c, RectI window)
	{
		var h = _confirmClear ? 190 : 172;
		var r = Centered(window, 400, h);
		c.MarkRect("confirm.box", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.Border);
		var title = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 38);
		c.Fill(title, c.Th.DialogTitle);
		c.DrawIcon(Icon("exclamation-circle", c.Th.Text), RectI.From(title.Min.X + 16, title.Min.Y + 9, title.Min.X + 32, title.Min.Y + 25));
		c.Text(RectI.From(title.Min.X + 40, title.Min.Y + 10, title.Max.X - 12, title.Min.Y + 28), "Confirm", 13, c.Th.Text, TextAlign.Start);
		var msg = RectI.From(r.Min.X + 22, r.Min.Y + 54, r.Max.X - 22, r.Max.Y);
		c.MarkRect("confirm.message", RectI.From(msg.Min.X, msg.Min.Y, msg.Max.X, msg.Min.Y + 38));
		var lines = c.WrapFast(_confirmMsg, 12, c.Metrics.FontName, msg.Dx);
		for (var index = 0; index < lines.Count && index <= 2; index++)
			c.Text(RectI.From(msg.Min.X, msg.Min.Y + (int)(index * ChangelogLineH), msg.Max.X, msg.Min.Y + (int)((index + 1) * ChangelogLineH)), lines[index], 12, c.Th.Text, TextAlign.Start);
		if (_confirmClear)
		{
			const string Label = "Also clear all stored data";
			var tw = c.Measure(Label, 12, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
			var gx = r.Min.X + (r.Dx - (16 + 8 + tw)) / 2;
			var box = RectI.From(gx, r.Min.Y + 109, gx + 16, r.Min.Y + 125);
			c.MarkRect("confirm.clearBox", box);
			if (_confirmClearChecked)
			{
				c.Fill(box, new Rgba(0x4a, 0x9e, 0xff));
				c.CheckMark(box, IconWhite);
			}
			else
			{
				c.Fill(box, c.Th.InputBg);
				c.Stroke(box, 1, c.Th.BorderHover);
			}
			c.Text(RectI.From(gx + 24, r.Min.Y + 109, r.Max.X - 22, r.Min.Y + 127), Label, 12, c.Th.Text, TextAlign.Start);
			var clear = Area("confirmClear").Update(c.Frame, RectI.From(gx, r.Min.Y + 108, gx + 24 + tw, r.Min.Y + 127), PointerCursor.Pointer);
			if (clear.Clicked)
				_confirmClearChecked = !_confirmClearChecked;
		}
		var by = r.Min.Y + 142;
		var yes = RectI.From(r.Min.X + 138, by, r.Min.X + 198, by + 26);
		var no = RectI.From(r.Min.X + 208, by, r.Min.X + 261, by + 26);
		c.MarkRect("confirm.yes", yes);
		c.MarkRect("confirm.no", no);
		if (c.Button(Bs("confirmNo"), no, "No", new ButtonOptions { Kind = ButtonKind.Dialog }))
		{
			ShowConfirm = false;
			_confirmYes = null;
			_confirmClear = false;
		}
		if (c.Button(Bs("confirmYes"), yes, "Yes", new ButtonOptions { Kind = ButtonKind.Dialog }))
		{
			if (_confirmClear && _confirmClearChecked)
				ClearPersistentSettings();
			var action = _confirmYes;
			ShowConfirm = false;
			_confirmYes = null;
			_confirmClear = false;
			action?.Invoke();
		}
	}

	private void DrawMenu(UiContext c, RectI window)
	{
		if (Menu != _menuSeen)
		{
			_menuSeen = Menu;
			_menuFrame = _frameNo;
			DropdownId = "";
		}
		if (_menuFrame != _frameNo && OutsideClick(c, window, MenuRect, "menuCatcher", _menuTrig))
		{
			Menu = "";
			return;
		}
		var items = new List<MenuItem>();
		switch (Menu)
		{
			case "theme":
				foreach (var name in CodeSchemeNames)
					items.Add(new MenuItem { Label = name, Enabled = true, Checked = CodeScheme == name });
				items.Add(new MenuItem { Separator = true });
				items.Add(new MenuItem { Label = "Custom CSS...", Enabled = true, Accent = true });
				break;
			case "functions":
				items.Add(new MenuItem { Label = "Delete Edge Links", Enabled = true });
				items.Add(new MenuItem { Label = "Trim Script Endings", Enabled = true });
				items.Add(new MenuItem { Label = "Trim Sign Endings", Enabled = true });
				break;
			case "selectFilter":
				items.Add(new MenuItem { Label = "NPCs", Enabled = true, Checked = FilterNpcs, Checkbox = true });
				items.Add(new MenuItem { Label = "Links", Enabled = true, Checked = FilterLinks, Checkbox = true });
				items.Add(new MenuItem { Label = "Signs", Enabled = true, Checked = FilterSigns, Checkbox = true });
				break;
			case "visibility":
				items.Add(new MenuItem { Label = "NPCs", Enabled = true, Checked = VisNpcs, Checkbox = true });
				items.Add(new MenuItem { Label = "Characters", Enabled = true, Checked = VisChars, Checkbox = true });
				items.Add(new MenuItem { Label = "Links", Enabled = true, Checked = VisLinks, Checkbox = true });
				items.Add(new MenuItem { Label = "Signs", Enabled = true, Checked = VisSigns, Checkbox = true });
				items.Add(new MenuItem { Separator = true });
				items.Add(new MenuItem { Label = "Layer 0", Enabled = true, Checked = VisLayer0, Checkbox = true });
				items.Add(new MenuItem { Label = "Layer 1", Enabled = true, Checked = VisLayer1, Checkbox = true });
				items.Add(new MenuItem { Label = "Layer 2", Enabled = true, Checked = VisLayer2, Checkbox = true });
				break;
		}
		var kind = Menu == "theme" ? MenuKind.Scheme : MenuKind.Tool;
		var index = c.DrawMenu(Bs("popupMenu"), MenuRect, items, kind);
		if (index < 0)
			return;
		switch (Menu)
		{
			case "theme":
				if (index < CodeSchemeNames.Count)
				{
					SetCodeScheme(CodeSchemeNames[index]);
					SaveSettings();
					_status = "Color scheme: " + CodeScheme;
				}
				else
				{
					OpenCssDialog();
					return;
				}
				Menu = "";
				break;
			case "functions":
				Menu = "";
				RunFunction(index);
				break;
			case "selectFilter":
				switch (index)
				{
					case 0:
						FilterNpcs = !FilterNpcs;
						break;
					case 1:
						FilterLinks = !FilterLinks;
						break;
					case 2:
						FilterSigns = !FilterSigns;
						break;
				}
				break;
			case "visibility":
				switch (index)
				{
					case 0:
						VisNpcs = !VisNpcs;
						break;
					case 1:
						VisChars = !VisChars;
						break;
					case 2:
						VisLinks = !VisLinks;
						break;
					case 3:
						VisSigns = !VisSigns;
						break;
					case 5:
						VisLayer0 = !VisLayer0;
						break;
					case 6:
						VisLayer1 = !VisLayer1;
						break;
					case 7:
						VisLayer2 = !VisLayer2;
						break;
				}
				if (ActiveLevel() is { } level)
				{
					level.Visible[0] = VisLayer0;
					level.Visible[1] = VisLayer1;
					level.Visible[2] = VisLayer2;
					level.ShowNpcs = VisNpcs;
					level.ShowLinks = VisLinks;
					level.ShowSigns = VisSigns;
					level.Touch();
				}
				break;
		}
	}

	private void RunFunction(int index)
	{
		if (ActiveLevel() is not { } level)
			return;
		static string TrimEnd(string text) => text.TrimEnd(' ', '\t', '\r', '\n');
		switch (index)
		{
			case 0:
				{
					level.Snapshot();
					var count = level.Level.Objects.Count;
					level.Level.Objects.RemoveAll(item => item.Type == LevelObjectKind.Link && (item.X <= 0 || item.Y <= 0 || item.X >= level.Level.Width - 1 || item.Y >= level.Level.Height - 1));
					level.Dirty = true;
					level.Touch();
					_status = string.Create(CultureInfo.InvariantCulture, $"Removed {count - level.Level.Objects.Count} edge links");
					break;
				}
			case 1:
				level.Snapshot();
				foreach (var item in level.Level.Objects)
					item.Code = TrimEnd(item.Code);
				level.Dirty = true;
				level.Touch();
				_status = "Trimmed script endings";
				break;
			case 2:
				level.Snapshot();
				foreach (var item in level.Level.Objects.Where(item => item.Type == LevelObjectKind.Sign))
					item.Text = TrimEnd(item.Text);
				level.Dirty = true;
				level.Touch();
				_status = "Trimmed sign endings";
				break;
		}
	}

	/// <summary>Asks a question; the action runs when the user answers yes.</summary>
	private void AskConfirm(string message, bool offerClear, Action yes)
	{
		_confirmMsg = message;
		_confirmClear = offerClear;
		_confirmClearChecked = false;
		_confirmYes = yes;
		ShowConfirm = true;
	}
}
