namespace Alpaxis.Forge.Gani;

/// <summary>One sprite placement in a frame direction.</summary>
public sealed class Piece
{
	/// <summary>The sprite's index, or -1 when it is named.</summary>
	public int SpriteIndex { get; set; }

	/// <summary>The sprite's name when it is not numbered.</summary>
	public string SpriteName { get; set; } = "";

	/// <summary>Horizontal offset in pixels.</summary>
	public int XOffset { get; set; }

	/// <summary>Vertical offset in pixels.</summary>
	public int YOffset { get; set; }

	/// <summary>Makes an independent copy.</summary>
	public Piece Clone() => (Piece)MemberwiseClone();
}
