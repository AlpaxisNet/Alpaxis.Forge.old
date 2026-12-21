using System;

namespace Alpaxis.Forge.Levels;

/// <summary>A link, sign, chest, baddy or NPC. Copies are made with <see cref="Clone"/>.</summary>
public sealed class LevelObject
{
	/// <summary>Horizontal position in tiles.</summary>
	public double X { get; set; }

	/// <summary>Vertical position in tiles.</summary>
	public double Y { get; set; }

	/// <summary>What kind of object this is.</summary>
	public LevelObjectKind Type { get; set; }

	/// <summary>The tile layer the object belongs to.</summary>
	public int LayerIndex { get; set; }

	/// <summary>For a link, the level it leads to; empty for none.</summary>
	public string NextLevel { get; set; } = "";

	/// <summary>For a link, its width in tiles.</summary>
	public int Width { get; set; }

	/// <summary>For a link, its height in tiles.</summary>
	public int Height { get; set; }

	/// <summary>For a link, where the player arrives horizontally, as text so that expressions are kept.</summary>
	public string NextX { get; set; } = "";

	/// <summary>For a link, where the player arrives vertically.</summary>
	public string NextY { get; set; } = "";

	/// <summary>For a link, the layer the player arrives on.</summary>
	public int NextLayer { get; set; }

	/// <summary>For a chest, the item inside.</summary>
	public string ItemName { get; set; } = "";

	/// <summary>For a chest, the number of the sign shown when it opens.</summary>
	public int SignIndex { get; set; }

	/// <summary>For a baddy, its kind.</summary>
	public int BaddyType { get; set; }

	/// <summary>For a baddy, the three verses it says.</summary>
	public string[] Verses { get; set; } = ["", "", ""];

	/// <summary>For an NPC, its image file.</summary>
	public string Image { get; set; } = "";

	/// <summary>For an NPC, its script.</summary>
	public string Code { get; set; } = "";

	/// <summary>For a sign, its text.</summary>
	public string Text { get; set; } = "";

	/// <summary>Names the object while its level is open; it is not part of the level file.</summary>
	public string Id { get; set; } = "";

	/// <summary>The member of a map the object was loaded from, counted from 1; 0 for none.</summary>
	public int Home { get; set; }

	/// <summary>The horizontal position the object had in its home member.</summary>
	public double HomeX { get; set; }

	/// <summary>The vertical position the object had in its home member.</summary>
	public double HomeY { get; set; }

	/// <summary>Makes an independent copy.</summary>
	public LevelObject Clone()
	{
		var copy = (LevelObject)MemberwiseClone();
		copy.Verses = (string[])Verses.Clone();
		return copy;
	}
}
