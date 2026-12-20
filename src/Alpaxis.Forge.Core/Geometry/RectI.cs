using System;

namespace Alpaxis.Forge.Geometry;

/// <summary>A rectangle with whole-number corners; the minimum corner is inside and the maximum corner outside.</summary>
/// <param name="Min">The top left corner.</param>
/// <param name="Max">The bottom right corner.</param>
public readonly record struct RectI(PointI Min, PointI Max)
{
	/// <summary>The rectangle between two corners given in any order.</summary>
	public static RectI From(int x0, int y0, int x1, int y1)
	{
		if (x0 > x1)
			(x0, x1) = (x1, x0);
		if (y0 > y1)
			(y0, y1) = (y1, y0);
		return new RectI(new PointI(x0, y0), new PointI(x1, y1));
	}

	/// <summary>Width.</summary>
	public int Dx => Max.X - Min.X;

	/// <summary>Height.</summary>
	public int Dy => Max.Y - Min.Y;

	/// <summary>Tells whether the rectangle holds no point.</summary>
	public bool IsEmpty => Min.X >= Max.X || Min.Y >= Max.Y;

	/// <summary>The smallest rectangle holding both; an empty one is ignored.</summary>
	public RectI Union(RectI other)
	{
		if (IsEmpty)
			return other;
		if (other.IsEmpty)
			return this;
		return new RectI(new PointI(Math.Min(Min.X, other.Min.X), Math.Min(Min.Y, other.Min.Y)), new PointI(Math.Max(Max.X, other.Max.X), Math.Max(Max.Y, other.Max.Y)));
	}

	/// <summary>The area both rectangles cover, or the empty rectangle.</summary>
	public RectI Intersect(RectI other)
	{
		var result = new RectI(new PointI(Math.Max(Min.X, other.Min.X), Math.Max(Min.Y, other.Min.Y)), new PointI(Math.Min(Max.X, other.Max.X), Math.Min(Max.Y, other.Max.Y)));
		return result.IsEmpty ? default : result;
	}

	/// <summary>Tells whether the rectangles share a point.</summary>
	public bool Overlaps(RectI other) => !IsEmpty && !other.IsEmpty && Min.X < other.Max.X && other.Min.X < Max.X && Min.Y < other.Max.Y && other.Min.Y < Max.Y;

	/// <summary>The rectangle moved by an offset.</summary>
	public RectI Add(PointI offset) => new(Min + offset, Max + offset);

	/// <summary>The rectangle moved back by an offset.</summary>
	public RectI Sub(PointI offset) => new(Min - offset, Max - offset);

	/// <summary>The rectangle shrunk on every side by n; one that would turn inside out collapses to its centre line.</summary>
	public RectI Inset(int n)
	{
		var result = this;
		if (Dx < 2 * n)
			result = new RectI(new PointI((Min.X + Max.X) / 2, result.Min.Y), new PointI((Min.X + Max.X) / 2, result.Max.Y));
		else
			result = new RectI(new PointI(result.Min.X + n, result.Min.Y), new PointI(result.Max.X - n, result.Max.Y));
		if (Dy < 2 * n)
			return new RectI(new PointI(result.Min.X, (Min.Y + Max.Y) / 2), new PointI(result.Max.X, (Min.Y + Max.Y) / 2));
		return new RectI(new PointI(result.Min.X, result.Min.Y + n), new PointI(result.Max.X, result.Max.Y - n));
	}
}
