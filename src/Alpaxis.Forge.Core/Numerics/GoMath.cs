using System;

namespace Alpaxis.Forge.Numerics;

/// <summary>Arithmetic that rounds the way the original program does.</summary>
public static class GoMath
{
	/// <summary>Rounds to the nearest whole number, halves away from zero.</summary>
	public static double Round(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

	/// <summary>Rounds to the nearest whole number, halves away from zero, as an integer.</summary>
	public static int RoundToInt(double value) => (int)Round(value);
}
