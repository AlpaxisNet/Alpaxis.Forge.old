namespace Alpaxis.Forge.Levels;

/// <summary>The linear congruential generator the terrain generator is seeded with.</summary>
/// <param name="state">The seed.</param>
internal sealed class TerrainRandom(uint state)
{
	private uint _state = state;

	/// <summary>The next 32-bit value.</summary>
	public uint Next()
	{
		_state = unchecked(_state * 0x08088405 + 1);
		return _state;
	}

	/// <summary>The next value as a fraction in the range 0 up to 1.</summary>
	public double Fraction() => Next() / 4294967296.0;
}
