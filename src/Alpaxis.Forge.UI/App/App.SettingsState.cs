using System.Collections.Generic;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The size of chat text above characters.</summary>
	public int ChatFontSize { get; set; }

	/// <summary>The size of nicknames below characters.</summary>
	public int NickFontSize { get; set; }

	/// <summary>The interface font alias.</summary>
	public string UiFont { get; set; } = "chevyray";

	/// <summary>The interface font style bits: 1 bold, 2 italic.</summary>
	public int UiFontStyle { get; set; }

	/// <summary>The interface font size.</summary>
	public int UiFontSize { get; set; } = 12;

	/// <summary>The interface scale in percent.</summary>
	public int UiScale { get; set; } = 100;

	/// <summary>Whether flowers are animated in play mode.</summary>
	public bool PlayFlowers { get; set; }

	/// <summary>Whether objects can be picked up in play mode.</summary>
	public bool ObjectPickup { get; set; }

	/// <summary>How translucent tiles are drawn.</summary>
	public int TileTranslucency { get; set; }

	/// <summary>The zoom speed.</summary>
	public int ZoomSpeed { get; set; } = 5;

	/// <summary>Whether the grid is on by default.</summary>
	public bool ShowGrid { get; set; }

	/// <summary>Whether placing snaps to tiles.</summary>
	public bool SnapGrid { get; set; } = true;

	/// <summary>Whether levels are saved automatically.</summary>
	public bool Autosave { get; set; }

	/// <summary>Whether inactive layers fade.</summary>
	public bool FadeLayers { get; set; } = true;

	/// <summary>Whether the minimap is shown.</summary>
	public bool ShowMinimap { get; set; } = true;

	/// <summary>Whether play mode draws the heads-up display.</summary>
	public bool ShowHud { get; set; } = true;

	/// <summary>Whether terrain maps dress the player in the human2 animations.</summary>
	public bool Human2Terrain { get; set; } = true;

	/// <summary>The colour of the border around selected objects.</summary>
	public Rgba SelBorderColor { get; set; } = new(0x00, 0xff, 0x00);

	/// <summary>The width of that border.</summary>
	public int SelBorderWidth { get; set; } = 2;

	/// <summary>The opacity of that border in percent.</summary>
	public int SelBorderOpacity { get; set; } = 100;

	/// <summary>Whether the primary and secondary keys are swapped.</summary>
	public bool SwapKeys { get; set; }

	/// <summary>Whether zoomed pictures keep hard pixels.</summary>
	public bool PixelPerfect { get; set; } = true;

	/// <summary>Whether guides are shown in the animation editor.</summary>
	public bool GaniGuides { get; set; } = true;

	/// <summary>Whether GIF pictures are animated.</summary>
	public bool GifAnimations { get; set; } = true;

	/// <summary>Whether files in use are reloaded when their modified time changes.</summary>
	public bool AutoReload { get; set; } = true;

	/// <summary>Whether light effects are drawn.</summary>
	public bool LightEffects { get; set; } = true;

	/// <summary>Whether NPCs without a picture show a placeholder.</summary>
	public bool ShowPlaceholders { get; set; } = true;

	/// <summary>Whether the timeline shows previews.</summary>
	public bool TimelinePreviews { get; set; } = true;

	/// <summary>Whether the movie mode prompt is switched off.</summary>
	public bool MovieAutoOff { get; set; }

	/// <summary>The folders searched by the script reference.</summary>
	public List<string> ScriptFolders { get; set; } = [];

	/// <summary>The name of the colour scheme.</summary>
	public string CodeScheme { get; set; } = "Default";

	/// <summary>Whether NPCs are shown in the selection filter.</summary>
	public bool FilterNpcs { get; set; } = true;

	/// <summary>Whether links can be selected.</summary>
	public bool FilterLinks { get; set; } = true;

	/// <summary>Whether signs can be selected.</summary>
	public bool FilterSigns { get; set; } = true;

	/// <summary>Whether NPCs are visible.</summary>
	public bool VisNpcs { get; set; } = true;

	/// <summary>Whether characters are visible.</summary>
	public bool VisChars { get; set; } = true;

	/// <summary>Whether links are visible.</summary>
	public bool VisLinks { get; set; } = true;

	/// <summary>Whether signs are visible.</summary>
	public bool VisSigns { get; set; } = true;

	/// <summary>Whether layer 0 is visible.</summary>
	public bool VisLayer0 { get; set; } = true;

	/// <summary>Whether layer 1 is visible.</summary>
	public bool VisLayer1 { get; set; } = true;

	/// <summary>Whether layer 2 is visible.</summary>
	public bool VisLayer2 { get; set; } = true;

	/// <summary>Sets every setting to its default.</summary>
	public void ApplyDefaultSettings()
	{
		ChatFontSize = 20;
		NickFontSize = 20;
		UiFont = "chevyray";
		UiFontStyle = 0;
		UiFontSize = 12;
		UiScale = 100;
		PlayFlowers = true;
		ObjectPickup = true;
		TileTranslucency = 0;
		ZoomSpeed = 5;
		ShowGrid = false;
		SnapGrid = true;
		Autosave = false;
		FadeLayers = true;
		ShowMinimap = true;
		ShowHud = true;
		Human2Terrain = true;
		SelBorderColor = new Rgba(0x00, 0xff, 0x00);
		SelBorderWidth = 2;
		SelBorderOpacity = 100;
		SwapKeys = false;
		PixelPerfect = true;
		GaniGuides = true;
		GifAnimations = true;
		AutoReload = true;
		LightEffects = true;
		ShowPlaceholders = true;
		TimelinePreviews = true;
	}
}
