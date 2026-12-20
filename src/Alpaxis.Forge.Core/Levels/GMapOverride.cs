namespace Alpaxis.Forge.Levels;

/// <summary>Replaces the 9 by 9 height samples of one member level.</summary>
public sealed class GMapOverride
{
	/// <summary>The member level's file name.</summary>
	public string Name { get; set; } = "";

	/// <summary>The 81 samples, row by row.</summary>
	public double[] Samples { get; set; } = new double[81];

	/// <summary>Makes an independent copy.</summary>
	public GMapOverride Clone() => new() { Name = Name, Samples = (double[])Samples.Clone() };
}
