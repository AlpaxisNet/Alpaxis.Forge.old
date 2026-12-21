using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Particles;

/// <summary>One scripted emission, at the emitter when the position is null.</summary>
/// <param name="At">The position, or null.</param>
public sealed record ParticleBurst(double[]? At);

/// <summary>A picture a script shows with showimg.</summary>
public sealed class StaticImage
{
	/// <summary>The picture's number.</summary>
	public int Id { get; set; }

	/// <summary>The image file.</summary>
	public string Image { get; set; } = "";

	/// <summary>Horizontal position.</summary>
	public double X { get; set; }

	/// <summary>Vertical position.</summary>
	public double Y { get; set; }

	/// <summary>Zoom.</summary>
	public double Zoom { get; set; }

	/// <summary>Red tint.</summary>
	public double Red { get; set; }

	/// <summary>Green tint.</summary>
	public double Green { get; set; }

	/// <summary>Blue tint.</summary>
	public double Blue { get; set; }

	/// <summary>Opacity.</summary>
	public double Alpha { get; set; }

	/// <summary>Blend mode.</summary>
	public double Mode { get; set; }

	/// <summary>The draw layer.</summary>
	public int Layer { get; set; }
}

/// <summary>Moves an emitter made by a loop along its position and angle expressions.</summary>
/// <param name="Var">The loop variable.</param>
/// <param name="Value">The loop variable's value.</param>
/// <param name="X">The expression of the horizontal position.</param>
/// <param name="Y">The expression of the vertical position.</param>
/// <param name="Angle">The expression of the angle.</param>
public sealed record ParticleOrbit(string Var, int Value, string X, string Y, string Angle);

/// <summary>Where a parsed modifier sits, so that addmod can extend it.</summary>
/// <param name="Template">Whether it is a template modifier.</param>
/// <param name="Index">Its position in its list.</param>
internal sealed record ModifierRef(bool Template, int Index);

/// <summary>An emitter configuration.</summary>
public sealed class ParticleConfig
{
	/// <summary>The name.</summary>
	public string Name { get; set; } = "";

	/// <summary>The shortest wait between emissions.</summary>
	public double DelayMin { get; set; }

	/// <summary>The longest wait between emissions.</summary>
	public double DelayMax { get; set; }

	/// <summary>How many particles an emission makes.</summary>
	public int NrofParticles { get; set; }

	/// <summary>How many particles may live at once.</summary>
	public int MaxParticles { get; set; }

	/// <summary>How many particle types are used.</summary>
	public int ParticleTypes { get; set; }

	/// <summary>Whether the emitter emits by itself.</summary>
	public bool EmitAutomatically { get; set; }

	/// <summary>Where emissions start relative to the emitter.</summary>
	public double[] Offset { get; set; } = new double[3];

	/// <summary>A factor on how fast particles move.</summary>
	public double ParticleLifetime { get; set; }

	/// <summary>The draw layer.</summary>
	public int Layer { get; set; }

	/// <summary>Whether the first particle is drawn in front.</summary>
	public bool FirstInFront { get; set; }

	/// <summary>The particle types.</summary>
	public List<ParticleTemplate> Particles { get; set; } = [];

	/// <summary>The modifiers of particles.</summary>
	public List<ParticleModifier> Modifiers { get; set; } = [];

	/// <summary>The modifiers of the particle types.</summary>
	public List<ParticleModifier> TemplateModifiers { get; set; } = [];

	/// <summary>A factor on movement, or null.</summary>
	public double? MoveScale { get; set; }

	/// <summary>Whether particles move with the emitter.</summary>
	public bool AttachPosition { get; set; }

	/// <summary>The scripted emissions.</summary>
	public List<ParticleBurst> Emits { get; set; } = [];

	/// <summary>Whether particles below the terrain are removed.</summary>
	public bool CheckBelowTerrain { get; set; }

	/// <summary>Whether particles are kept above the terrain.</summary>
	public bool ForceAboveTerrain { get; set; }

	/// <summary>Whether emissions start at the terrain height.</summary>
	public bool EmitAtTerrainHeight { get; set; }

	/// <summary>Whether particles turn to their direction.</summary>
	public bool AutoRotation { get; set; }

	/// <summary>The clipping box: minimum then maximum corner; null for the default.</summary>
	public double[]? ClippingBox { get; set; }

	/// <summary>Whether particles leaving the clipping box come back on the other side.</summary>
	public bool WrapToClippingBox { get; set; }

	/// <summary>Whether the clipping box is the screen.</summary>
	public bool ClipToScreen { get; set; }

	/// <summary>Whether particles are never clipped.</summary>
	public bool NoClipping { get; set; }

	/// <summary>Whether the emitter is frozen.</summary>
	public bool Frozen { get; set; }

	/// <summary>How many seconds to simulate at once when the emitter starts.</summary>
	public double AdvanceTime { get; set; }

	/// <summary>The fixed horizontal position, or null.</summary>
	public double? X { get; set; }

	/// <summary>The fixed vertical position, or null.</summary>
	public double? Y { get; set; }

	/// <summary>The loop movement, or null.</summary>
	public ParticleOrbit? Orbit { get; set; }

	/// <summary>The emitter made where particles end, or null.</summary>
	public ParticleConfig? Drop { get; set; }

	/// <summary>The emitter made where particles end in water, or null.</summary>
	public ParticleConfig? DropWater { get; set; }

	/// <summary>The emitters of a script with several.</summary>
	public List<ParticleConfig> Emitters { get; set; } = [];

	/// <summary>The pictures the script shows.</summary>
	public List<StaticImage> Statics { get; set; } = [];

	/// <summary>The script text of a script with several emitters.</summary>
	public string Script { get; set; } = "";

	internal Dictionary<string, ModifierRef> Vars { get; set; } = [];

	internal ModifierRef? Recent { get; set; }

	/// <summary>Makes a copy with its own particle types, modifiers and emissions.</summary>
	public ParticleConfig Clone()
	{
		var copy = (ParticleConfig)MemberwiseClone();
		copy.Offset = (double[])Offset.Clone();
		copy.Particles = [.. Particles.Select(template => template.Clone())];
		copy.Modifiers = [.. Modifiers.Select(modifier => modifier.Clone())];
		copy.TemplateModifiers = [.. TemplateModifiers.Select(modifier => modifier.Clone())];
		copy.Emits = [.. Emits];
		copy.Emitters = [.. Emitters];
		copy.Statics = [.. Statics];
		copy.Vars = new Dictionary<string, ModifierRef>(Vars);
		copy.ClippingBox = (double[]?)ClippingBox?.Clone();
		return copy;
	}
}
