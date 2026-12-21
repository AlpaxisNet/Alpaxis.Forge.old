namespace Alpaxis.Forge.UI.App;

/// <summary>The type of an open document.</summary>
public enum DocKind
{
	/// <summary>A level or map.</summary>
	Level,

	/// <summary>A Gani animation.</summary>
	Gani,

	/// <summary>The particle emulator.</summary>
	Particle,

	/// <summary>The level generator.</summary>
	LevelGen,

	/// <summary>The map generator.</summary>
	GmapGen,

	/// <summary>The setshape editor.</summary>
	Setshape,

	/// <summary>The code beautifier.</summary>
	Beautify,

	/// <summary>A script.</summary>
	Script,

	/// <summary>The motion importer.</summary>
	Motion,
}
