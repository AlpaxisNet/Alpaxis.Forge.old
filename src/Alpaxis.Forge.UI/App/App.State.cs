using System;
using System.Collections.Generic;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<RectI> _menuTrig = [];

	/// <summary>The menu that is open: its name, or empty.</summary>
	public string Menu { get; set; } = "";

	/// <summary>Where the open menu is.</summary>
	public RectI MenuRect { get; set; }

	/// <summary>The colour of the canvas around a level.</summary>
	public Rgba VoidColor { get; set; } = new(0, 0, 0);

	/// <summary>Whether the new file dialog is open.</summary>
	public bool ShowNewFile { get; set; }

	/// <summary>Whether the dialog of the bundled files is open.</summary>
	public bool ShowDefaults { get; set; }

	/// <summary>The tab of that dialog.</summary>
	public int DefaultTab { get; set; }

	/// <summary>Whether the settings dialog is open.</summary>
	public bool ShowSettings { get; set; }

	/// <summary>The tab of the settings dialog.</summary>
	public int SettingsTab { get; set; }

	/// <summary>Whether the about dialog is open.</summary>
	public bool ShowAbout { get; set; }

	/// <summary>Whether the map generator dialog is open.</summary>
	public bool ShowGmap { get; set; }

	/// <summary>Whether the animation export dialog is open.</summary>
	public bool ShowGaniExport { get; set; }

	/// <summary>Whether the update dialog is open.</summary>
	public bool UpdateOpen => _update is not null;

	/// <summary>Whether play mode is on.</summary>
	public bool PlayMode { get; set; }

	/// <summary>Whether the level being played is shown as an editor.</summary>
	public bool PlayBypass { get; set; }

	/// <summary>The level being played.</summary>
	public LevelDocument? PlayingLevel { get; set; }

	/// <summary>Closes every dialog and menu.</summary>
	public void CloseModals()
	{
		ShowNewFile = ShowDefaults = ShowSettings = ShowAbout = ShowGmap = ShowGaniExport = false;
		Menu = "";
		CloseDialogs();
	}
}
