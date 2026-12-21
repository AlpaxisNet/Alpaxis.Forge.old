namespace Alpaxis.Forge.Gani;

/// <summary>How a sprite's colour effect combines with what is below it.</summary>
public enum EffectKind
{
	/// <summary>No effect.</summary>
	None,

	/// <summary>The sprite is multiplied by a tint.</summary>
	Tint,

	/// <summary>The tinted sprite is added to what is below.</summary>
	Add,

	/// <summary>The sprite erases what is below.</summary>
	Erase,
}
