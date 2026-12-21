using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Particles;

/// <summary>One attribute change a modifier makes.</summary>
/// <param name="Attribute">The attribute.</param>
/// <param name="Operation">"replace", "add" or "multiply".</param>
/// <param name="MinVal">The lowest value.</param>
/// <param name="MaxVal">The highest value.</param>
public sealed record ParticleChange(string Attribute, string Operation, double MinVal, double MaxVal);

/// <summary>Changes a particle attribute over time.</summary>
public sealed class ParticleModifier
{
	/// <summary>"local" or "global".</summary>
	public string Scope { get; set; } = "";

	/// <summary>"once", "impulse" or "range".</summary>
	public string Type { get; set; } = "";

	/// <summary>The earliest time.</summary>
	public double MinTime { get; set; }

	/// <summary>The latest time.</summary>
	public double MaxTime { get; set; }

	/// <summary>The first change's attribute.</summary>
	public string Attribute { get; set; } = "";

	/// <summary>The first change's operation.</summary>
	public string Operation { get; set; } = "";

	/// <summary>The first change's lowest value.</summary>
	public double MinVal { get; set; }

	/// <summary>The first change's highest value.</summary>
	public double MaxVal { get; set; }

	/// <summary>The changes added to the first.</summary>
	public List<ParticleChange> Extra { get; set; } = [];

	/// <summary>Whether the modifier acts on the whole emitter.</summary>
	public bool IsGlobal => string.Equals(Scope, "global", StringComparison.OrdinalIgnoreCase);

	/// <summary>Makes an independent copy.</summary>
	public ParticleModifier Clone()
	{
		var copy = (ParticleModifier)MemberwiseClone();
		copy.Extra = [.. Extra];
		return copy;
	}

	/// <summary>Every change of the modifier, the first one first.</summary>
	public List<ParticleChange> Changes() => [new ParticleChange(Attribute, Operation, MinVal, MaxVal), .. Extra];

	/// <summary>What a range modifier does at a time: its first change that does not multiply, moved along the range; null when it does nothing then.</summary>
	public (ParticleChange Change, double Value, bool Applies)? Ramp(double age, double dt)
	{
		if (age < MinTime || age > MaxTime + 0.1)
			return null;
		foreach (var change in Changes().Where(change => change.Operation != "multiply"))
		{
			var fraction = 1.0;
			if (MaxTime > MinTime)
				fraction = Math.Max(0, Math.Min(1, (age - MinTime) / (MaxTime - MinTime)));
			var value = change.MinVal + (change.MaxVal - change.MinVal) * fraction;
			if (change.Operation == "add")
				return (change, value * dt, age <= MaxTime);
			return (change, value, true);
		}
		return null;
	}
}
