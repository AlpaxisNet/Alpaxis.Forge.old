using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Particles;

/// <summary>The bundled emitter presets and the script text of a configuration.</summary>
public static class ParticlePresets
{
	private static ParticleTemplate Template(string image, double zoom, double red, double green, double blue, double alpha, double mode, double lifetime, double angle, double speed, double stretchX, double stretchY, int layer = 0) => new() { Image = image, Zoom = zoom, Red = red, Green = green, Blue = blue, Alpha = alpha, Mode = mode, Lifetime = lifetime, Angle = angle, Speed = speed, StretchX = stretchX, StretchY = stretchY, Layer = layer };

	private static ParticleModifier Local(string type, double minTime, double maxTime, string attribute, string operation, double minVal, double maxVal) => new() { Scope = "local", Type = type, MinTime = minTime, MaxTime = maxTime, Attribute = attribute, Operation = operation, MinVal = minVal, MaxVal = maxVal };

	/// <summary>The presets: four written out and the teleporter read from its script.</summary>
	public static List<ParticleConfig> All { get; } =
	[
		new()
		{
			Name = "Soft Light Stream", DelayMin = 0.05, DelayMax = 0.05, NrofParticles = 9, MaxParticles = 500, ParticleTypes = 1, EmitAutomatically = true, FirstInFront = true, Layer = 2,
			Particles = [Template("light2s.png", 2, 0.35, 0.51, 0.78, 0.2, 0, 4, Math.PI / 2, 2, 1, 1, 2)],
			Modifiers =
			[
				Local("impulse", 0, 0, "angle", "add", -0.04, 0.04),
				Local("once", 0, 0, "x", "add", 0, 5),
				Local("range", 0.5, 4, "alpha", "replace", 0.66, 0),
				Local("range", 0.4, 4, "zoom", "replace", 0.6, 0),
				Local("range", 0.2, 1, "speed", "replace", 0.5, 3),
			],
		},
		new()
		{
			Name = "Default Smoke", DelayMin = 0.05, DelayMax = 0.15, NrofParticles = 3, MaxParticles = 200, ParticleTypes = 1, EmitAutomatically = true, FirstInFront = false,
			Particles = [Template("g4_particle_smoke.png", 1.5, 1, 0.8, 0.6, 0.8, 0, 3, 0, 2, 1, 1)],
			Modifiers =
			[
				Local("once", 0, 0, "angle", "replace", 0, 6.28),
				Local("once", 0, 0, "speed", "replace", 2, 4),
				Local("range", 0, 0.5, "alpha", "replace", 0.8, 1),
				Local("range", 0.5, 3, "alpha", "replace", 1, 0),
				Local("range", 0, 3, "zoom", "replace", 1.5, 0.5),
			],
		},
		new()
		{
			Name = "Glow Burst", DelayMin = 0.05, DelayMax = 0.08, NrofParticles = 1, MaxParticles = 120, ParticleTypes = 1, EmitAutomatically = true, FirstInFront = false, Offset = [-2.5, -2, 0], Layer = 3,
			Particles = [Template("light4.png", 0.3, 1, 0.5, 0.8, 0.3, 0.2, 0.8, 1.57, 2.5, 1, 1, 3)],
			Modifiers =
			[
				Local("once", 0, 0, "angle", "replace", 0.97, 2.17),
				Local("once", 0, 0, "x", "replace", -3, -2),
				Local("once", 0, 0, "speed", "replace", 2.5, 10),
				Local("range", 0, 0.5, "alpha", "replace", 0.4, 0.15),
				Local("range", 0, 0.5, "zoom", "replace", 1, 0.1),
			],
		},
		new()
		{
			Name = "Magic Ring", DelayMin = 0.65, DelayMax = 0.65, NrofParticles = 2, MaxParticles = 3, ParticleTypes = 1, EmitAutomatically = true, FirstInFront = true, Offset = [-1, 1.5, 0],
			Particles = [Template("era_kozzy-circle-2.png", 1.1, 1, 1, 1, 0.8, 0, 1.1, 0.5585, 0, 2.5, 1.4)],
			Modifiers =
			[
				Local("range", 0, 0.4, "green", "replace", 1, 0.25),
				Local("range", 0, 0.4, "blue", "replace", 1, 0.7),
				Local("range", 0, 0.5, "zoom", "replace", 0, 2),
				Local("range", 0.5, 1.2, "alpha", "replace", 1, 0.5),
				Local("range", 0.8, 1, "zoom", "replace", 2, 0),
			],
		},
		ParticleScript.Scripted("Teleporter", TeleporterScript.Text),
		ParticleScript.Scripted("Jetstream", JetstreamScript.Text),
	];

	/// <summary>The preset labels.</summary>
	public static List<string> Names() => [.. All.Select(preset => preset.Name)];

	/// <summary>Writes a GS2 emitter script for a configuration; a script with several emitters keeps its own text.</summary>
	public static string Source(ParticleConfig config)
	{
		if (config.Script != "" && config.Emitters.Count > 0)
			return config.Script;
		static string G(double value) => GoNumber.FormatG(value);
		static string Bool(bool value) => value ? "true" : "false";
		var text = new StringBuilder();
		text.Append(CultureInfo.InvariantCulture, $"//#CLIENTSIDE\nfunction onCreated() {{\n  with (findimg(200)) {{\n    layer = {config.Layer};\n    x = thiso.x;\n    y = thiso.y;\n    with (emitter) {{\n");
		text.Append($"      delaymin = {G(config.DelayMin)};\n      delaymax = {G(config.DelayMax)};\n      nrofparticles = {config.NrofParticles.ToString(CultureInfo.InvariantCulture)};\n      maxparticles = {config.MaxParticles.ToString(CultureInfo.InvariantCulture)};\n      emitautomatically = {Bool(config.EmitAutomatically)};\n      firstinfront = {Bool(config.FirstInFront)};\n");
		text.Append($"      particletypes = {Math.Max(1, config.Particles.Count).ToString(CultureInfo.InvariantCulture)};\n      emissionoffset = {{{G(config.Offset[0])}, {G(config.Offset[1])}, {G(config.Offset[2])}}};\n");
		if (config.AttachPosition)
			text.Append("      attachposition = true;\n");
		if (config.MoveScale is { } factor)
			text.Append($"      movementfactor = {G(factor)};\n");
		for (var index = 0; index < config.Particles.Count; index++)
		{
			var particle = config.Particles[index];
			text.Append(CultureInfo.InvariantCulture, $"      with (particles[{index}]) {{\n        image = \"{particle.Image}\";\n");
			(string Name, double Value)[] numbers = [("zoom", particle.Zoom), ("red", particle.Red), ("green", particle.Green), ("blue", particle.Blue), ("alpha", particle.Alpha), ("mode", particle.Mode), ("lifetime", particle.Lifetime), ("angle", particle.Angle), ("zangle", particle.ZAngle), ("speed", particle.Speed), ("rotation", particle.Rotation), ("spin", particle.Spin), ("stretchx", particle.StretchX), ("stretchy", particle.StretchY), ("layer", particle.Layer)];
			foreach (var (name, value) in numbers)
				text.Append($"        {name} = {G(value)};\n");
			foreach (var (name, value) in new[] { ("ani", particle.Ani), ("text", particle.Text), ("sound", particle.Sound), ("font", particle.Font), ("style", particle.Style) })
				if (value != "")
					text.Append($"        {name} = \"{value}\";\n");
			if (particle.Ani != "")
				text.Append(CultureInfo.InvariantCulture, $"        dir = {particle.Dir};\n");
			if (particle.Part.Any(value => value != 0))
				text.Append(CultureInfo.InvariantCulture, $"        partx = {particle.Part[0]};\n        party = {particle.Part[1]};\n        partw = {particle.Part[2]};\n        parth = {particle.Part[3]};\n");
			if (particle.OwnCenter)
				text.Append($"        useowncenter = true;\n        rotationcenter = {{{G(particle.Center[0])}, {G(particle.Center[1])}}};\n");
			if (particle.Shadow)
				text.Append("        textshadow = true;\n");
			if (particle.CustomShadow)
				text.Append($"        shadowoffset = {{{G(particle.Shift[0])}, {G(particle.Shift[1])}}};\n        shadowcolor = {{{G(particle.Tint[0])}, {G(particle.Tint[1])}, {G(particle.Tint[2])}, {G(particle.Tint[3])}}};\n");
			text.Append("      }\n");
		}
		foreach (var modifier in config.Modifiers)
		{
			var scope = modifier.IsGlobal ? "global" : "local";
			var variable = modifier.Extra.Count > 0 ? "temp.mod = " : "";
			text.Append($"      {variable}add{scope}modifier(\"{modifier.Type}\", {G(modifier.MinTime)}, {G(modifier.MaxTime)}, \"{modifier.Attribute}\", \"{modifier.Operation}\", {G(modifier.MinVal)}, {G(modifier.MaxVal)});\n");
			foreach (var extra in modifier.Extra)
				text.Append($"      temp.mod.addmod(\"{extra.Attribute}\", \"{extra.Operation}\", {G(extra.MinVal)}, {G(extra.MaxVal)});\n");
		}
		foreach (var burst in config.Emits)
		{
			if (burst.At is null)
				text.Append("      emit();\n");
			else
				text.Append($"      emitat({{{G(burst.At[0])}, {G(burst.At[1])}, {G(burst.At[2])}}});\n");
		}
		text.Append("    }\n  }\n}");
		return text.ToString();
	}
}
