using System;

namespace Alpaxis.Forge.Particles;

/// <summary>The random numbers of the particle simulation.</summary>
public static class ParticleRandom
{
	/// <summary>A value between a lowest and a highest one.</summary>
	public static double Between(double low, double high) => Random.Shared.NextDouble() * (high - low) + low;

	/// <summary>A whole number from 0 up to but not including a limit.</summary>
	public static int Below(int limit) => Random.Shared.Next(limit);
}
