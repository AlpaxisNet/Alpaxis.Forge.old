using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>A typeface request: an alias of a bundled font, a pixel size and a style.</summary>
/// <param name="Alias">The font alias, such as "chevyray".</param>
/// <param name="Pixels">The size in pixels.</param>
public readonly record struct FontSpec(string Alias, int Pixels);

/// <summary>How a line of text sits in the width it is given.</summary>
public enum TextAlign
{
	/// <summary>At the start.</summary>
	Start,

	/// <summary>In the middle.</summary>
	Center,

	/// <summary>At the end.</summary>
	End,
}

/// <summary>The surface a frame is drawn on. Coordinates are device pixels; colours are already mapped to the active scheme.</summary>
public interface IPainter
{
	/// <summary>Paints a rectangle.</summary>
	void Fill(RectI rect, Rgba color);

	/// <summary>Paints a rectangle with rounded corners.</summary>
	void FillRounded(RectI rect, int radius, Rgba color);

	/// <summary>Paints an ellipse inscribed in a rectangle.</summary>
	void FillEllipse(RectI rect, Rgba color);

	/// <summary>Paints a polygon.</summary>
	void FillPolygon(ReadOnlySpan<(double X, double Y)> points, Rgba color);

	/// <summary>Strokes a line through points.</summary>
	void StrokePolyline(ReadOnlySpan<(double X, double Y)> points, double width, Rgba color);

	/// <summary>Paints a part of a picture into a rectangle; nearest takes the closest source pixel instead of blending.</summary>
	void DrawImage(PixelImage image, RectI source, RectI destination, bool nearest);

	/// <summary>Limits drawing to a rectangle until <see cref="Pop"/>.</summary>
	void PushClip(RectI rect);

	/// <summary>Moves the origin until <see cref="Pop"/>.</summary>
	void PushOffset(int x, int y);

	/// <summary>Scales about the origin until <see cref="Pop"/>.</summary>
	void PushScale(double scale);

	/// <summary>Rotates about a point until <see cref="Pop"/>.</summary>
	void PushRotation(double centerX, double centerY, double radians);

	/// <summary>Skews horizontally about the origin until <see cref="Pop"/>.</summary>
	void PushShear(double factor);

	/// <summary>Multiplies the opacity of what follows until <see cref="Pop"/>.</summary>
	void PushOpacity(double opacity);

	/// <summary>Ends the latest push.</summary>
	void Pop();

	/// <summary>Draws text with its top left corner at the origin and returns the size it takes.</summary>
	PointI DrawText(string text, FontSpec font, Rgba color, int maxWidth, TextAlign align);

	/// <summary>Measures text as <see cref="DrawText"/> would draw it.</summary>
	PointI MeasureText(string text, FontSpec font, int maxWidth, TextAlign align);

	/// <summary>The width a character advances by in a font.</summary>
	double Advance(int codePoint, FontSpec font);
}
