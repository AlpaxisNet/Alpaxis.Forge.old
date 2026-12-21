using System;

namespace Alpaxis.Forge.Editing;

/// <summary>An inclusive rectangle of tiles.</summary>
public struct TileSelection
{
	/// <summary>Whether the selection exists.</summary>
	public bool Active { get; set; }

	/// <summary>Left column of one corner.</summary>
	public int X1 { get; set; }

	/// <summary>Row of one corner.</summary>
	public int Y1 { get; set; }

	/// <summary>Column of the opposite corner.</summary>
	public int X2 { get; set; }

	/// <summary>Row of the opposite corner.</summary>
	public int Y2 { get; set; }

	/// <summary>The corners in minimum and maximum order: left, top, right, bottom.</summary>
	public readonly (int Left, int Top, int Right, int Bottom) Normalized() => (Math.Min(X1, X2), Math.Min(Y1, Y2), Math.Max(X1, X2), Math.Max(Y1, Y2));
}
