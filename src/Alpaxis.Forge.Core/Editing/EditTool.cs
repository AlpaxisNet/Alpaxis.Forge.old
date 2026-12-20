namespace Alpaxis.Forge.Editing;

/// <summary>The tool active on the level canvas.</summary>
public enum EditTool
{
	/// <summary>Select tiles and objects.</summary>
	Select,

	/// <summary>Draw tiles.</summary>
	Draw,

	/// <summary>Erase tiles.</summary>
	Eraser,

	/// <summary>Flood fill.</summary>
	Fill,

	/// <summary>Edit terrain heights.</summary>
	Terrain,
}
