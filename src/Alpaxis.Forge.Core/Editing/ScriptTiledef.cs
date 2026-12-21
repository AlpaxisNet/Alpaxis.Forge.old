namespace Alpaxis.Forge.Editing;

/// <summary>A tile definition an NPC script declares.</summary>
public sealed class ScriptTiledef : Tiledef
{
	/// <summary>The index of the NPC in the level's objects.</summary>
	public int Object { get; set; }

	/// <summary>Whether it applies to the open level.</summary>
	public bool Applies { get; set; }
}
