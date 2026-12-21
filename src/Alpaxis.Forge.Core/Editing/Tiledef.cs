namespace Alpaxis.Forge.Editing;

/// <summary>An image that replaces a level's tileset or is drawn over part of it.</summary>
public class Tiledef
{
	/// <summary>The image file.</summary>
	public string Image { get; set; } = "";

	/// <summary>The level name prefix the definition applies to.</summary>
	public string Prefix { get; set; } = "";

	/// <summary>Whether the image is drawn over the tileset instead of replacing it.</summary>
	public bool Overlay { get; set; }

	/// <summary>Horizontal position of an overlay.</summary>
	public int X { get; set; }

	/// <summary>Vertical position of an overlay.</summary>
	public int Y { get; set; }

	/// <summary>Whether the definition is switched on.</summary>
	public bool Visible { get; set; }
}
