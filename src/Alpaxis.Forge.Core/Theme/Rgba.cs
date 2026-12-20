namespace Alpaxis.Forge.Theme;

/// <summary>A non-premultiplied colour of four 8-bit channels.</summary>
/// <param name="R">Red.</param>
/// <param name="G">Green.</param>
/// <param name="B">Blue.</param>
/// <param name="A">Alpha, 255 being opaque.</param>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 0xff)
{
	/// <summary>An opaque colour from 0xRRGGBB.</summary>
	public static Rgba Rgb(uint value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value);

	/// <summary>A colour from 0xRRGGBB with the given alpha.</summary>
	public static Rgba Rgb(uint value, byte alpha) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value, alpha);

	/// <summary>The red, green and blue channels as 0xRRGGBB.</summary>
	public uint Value => (uint)(R << 16 | G << 8 | B);

	/// <summary>This colour with its alpha replaced.</summary>
	public Rgba WithAlpha(byte alpha) => this with { A = alpha };

	/// <summary>Linear interpolation from this colour to another; t at or below 0 gives this, at or above 1 the other.</summary>
	public Rgba Mix(Rgba other, float t)
	{
		if (t <= 0)
			return this;
		if (t >= 1)
			return other;
		return new Rgba(Lerp(R, other.R, t), Lerp(G, other.G, t), Lerp(B, other.B, t), Lerp(A, other.A, t));
	}

	private static byte Lerp(byte from, byte to, float t) => (byte)(from + (to - from) * t);
}
