using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Gani;

namespace Alpaxis.Forge.UI.App;

/// <summary>One open editor document.</summary>
public sealed class Doc
{
	/// <summary>The type.</summary>
	public DocKind Kind { get; set; }

	/// <summary>The title shown in the tab.</summary>
	public string Title { get; set; } = "";

	/// <summary>The level, for a level document.</summary>
	public LevelDocument? Level { get; set; }

	/// <summary>The animation, for a Gani document.</summary>
	public Animation? Gani { get; set; }

	/// <summary>The file of the animation.</summary>
	public string GaniPath { get; set; } = "";

	/// <summary>Whether the animation has unsaved changes.</summary>
	public bool GaniDirty { get; set; }

	/// <summary>The view state of the animation: selection, zoom, panels and undo history.</summary>
	public GaniView? GaniView { get; set; }

	/// <summary>The editor state of a script document.</summary>
	public ScriptDoc? Script { get; set; }
}
