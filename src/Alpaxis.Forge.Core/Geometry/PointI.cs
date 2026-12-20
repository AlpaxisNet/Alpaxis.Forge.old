namespace Alpaxis.Forge.Geometry;

/// <summary>A point with whole-number coordinates.</summary>
/// <param name="X">Horizontal coordinate.</param>
/// <param name="Y">Vertical coordinate.</param>
public readonly record struct PointI(int X, int Y)
{
	/// <summary>The sum of two points.</summary>
	public static PointI operator +(PointI left, PointI right) => new(left.X + right.X, left.Y + right.Y);

	/// <summary>The difference of two points.</summary>
	public static PointI operator -(PointI left, PointI right) => new(left.X - right.X, left.Y - right.Y);

	/// <summary>Tells whether the point lies inside a rectangle; the right and bottom edges are outside.</summary>
	public bool In(RectI rect) => rect.Min.X <= X && X < rect.Max.X && rect.Min.Y <= Y && Y < rect.Max.Y;
}
