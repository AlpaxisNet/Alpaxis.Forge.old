using Alpaxis.Forge.Geometry;

namespace Alpaxis.Forge.Gani;

/// <summary>Couples another sprite to a sprite.</summary>
/// <param name="Index">The attached sprite's index.</param>
/// <param name="Offset">Where it sits relative to the parent.</param>
public readonly record struct Attach(int Index, PointI Offset);
