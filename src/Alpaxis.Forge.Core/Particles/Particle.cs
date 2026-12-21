using System;
using System.Collections.Generic;

namespace Alpaxis.Forge.Particles;

/// <summary>One live particle: a type's values plus its position, velocity, age and current look.</summary>
public sealed class Particle : ParticleTemplate
{
	/// <summary>Horizontal position in tiles.</summary>
	public double X { get; set; }

	/// <summary>Vertical position in tiles.</summary>
	public double Y { get; set; }

	/// <summary>Height in tiles.</summary>
	public double Z { get; set; }

	/// <summary>Horizontal velocity.</summary>
	public double VX { get; set; }

	/// <summary>Vertical velocity.</summary>
	public double VY { get; set; }

	/// <summary>Climb velocity.</summary>
	public double VZ { get; set; }

	/// <summary>Seconds lived.</summary>
	public double Age { get; set; }

	/// <summary>Seconds it lives.</summary>
	public double Life { get; set; }

	/// <summary>Current zoom.</summary>
	public double CurZoom { get; set; }

	/// <summary>Current opacity.</summary>
	public double CurAlpha { get; set; }

	/// <summary>Current red.</summary>
	public double CurRed { get; set; }

	/// <summary>Current green.</summary>
	public double CurGreen { get; set; }

	/// <summary>Current blue.</summary>
	public double CurBlue { get; set; }

	/// <summary>Current rotation.</summary>
	public double CurRotation { get; set; }

	internal Dictionary<int, double> Due { get; set; } = [];

	/// <summary>Makes a particle of a type, with nothing else set.</summary>
	public Particle(ParticleTemplate template) => Assign(template);

	/// <summary>Makes an independent copy.</summary>
	public Particle CloneParticle()
	{
		var copy = new Particle(this);
		copy.X = X;
		copy.Y = Y;
		copy.Z = Z;
		copy.VX = VX;
		copy.VY = VY;
		copy.VZ = VZ;
		copy.Age = Age;
		copy.Life = Life;
		copy.CurZoom = CurZoom;
		copy.CurAlpha = CurAlpha;
		copy.CurRed = CurRed;
		copy.CurGreen = CurGreen;
		copy.CurBlue = CurBlue;
		copy.CurRotation = CurRotation;
		copy.Due = new Dictionary<int, double>(Due);
		return copy;
	}

	internal void Step(double dt, double scale)
	{
		Age += dt;
		X += VX * dt * scale;
		Y += VY * dt * scale;
		Z += VZ * dt * scale;
		CurRotation += Spin * dt;
	}

	internal void AutoRotate()
	{
		CurRotation = Angle;
		if (Ani != "")
			CurRotation -= Math.PI / 2;
	}

	internal void UpdateVelocity()
	{
		ZAngle = Math.Max(-Math.PI / 2, Math.Min(Math.PI / 2, ZAngle));
		VX = Speed * Math.Cos(Angle) * Math.Cos(ZAngle);
		VY = -Speed * Math.Sin(Angle) * Math.Cos(ZAngle);
		VZ = Speed * Math.Sin(ZAngle);
	}

	internal void MoveTo(double x, double y, double z)
	{
		VX = x;
		VY = y;
		VZ = z;
		if (x != 0 || y != 0)
		{
			var angle = Math.Atan2(-y, x);
			Angle = angle - Math.Floor(angle / (Math.PI * 2)) * Math.PI * 2;
		}
		else if (z != 0)
		{
			ZAngle = Math.CopySign(Math.PI / 2, z);
		}
		var flat = Math.Sqrt(x * x + y * y);
		if (flat != 0 || z != 0)
			ZAngle = Math.Atan2(z, flat);
		Speed = Math.Sqrt(x * x + y * y + z * z);
	}

	internal void Fire(int index, ParticleModifier modifier, double age, double scale)
	{
		if (!Due.TryGetValue(index, out var at))
		{
			at = ParticleRandom.Between(modifier.MinTime, modifier.MaxTime);
			Due[index] = at;
		}
		if (age < at - 1e-9)
			return;
		Change(modifier, scale);
		Due[index] = double.PositiveInfinity;
		if (modifier.Type == "impulse")
			Due[index] = age + Math.Max(ParticleSystem.FrameDelta, ParticleRandom.Between(modifier.MinTime, modifier.MaxTime));
	}

	internal void Change(ParticleModifier modifier, double scale)
	{
		foreach (var change in modifier.Changes())
			SetAttribute(change.Attribute, change.Operation, ParticleRandom.Between(change.MinVal, change.MaxVal), scale);
	}

	internal void Ramp(ParticleModifier modifier, double age, double dt, double scale)
	{
		if (modifier.Ramp(age, dt) is { } ramp)
			SetAttribute(ramp.Change.Attribute, ramp.Change.Operation, ramp.Value, scale);
	}

	/// <summary>Combines a value with one attribute; additions to the position are scaled like movement.</summary>
	internal void SetAttribute(string attribute, string operation, double value, double scale)
	{
		attribute = attribute.ToLowerInvariant();
		double current;
		switch (attribute)
		{
			case "x":
				current = X;
				break;
			case "y":
				current = Y;
				break;
			case "z":
				current = Z;
				break;
			case "alpha":
				current = CurAlpha;
				break;
			case "zoom":
				current = CurZoom;
				break;
			case "red":
				current = CurRed;
				break;
			case "green":
				current = CurGreen;
				break;
			case "blue":
				current = CurBlue;
				break;
			case "angle":
				current = Angle;
				break;
			case "zangle":
				current = ZAngle;
				break;
			case "speed":
				current = Speed;
				break;
			case "stretchx":
				current = StretchX;
				break;
			case "stretchy":
				current = StretchY;
				break;
			case "rotation":
				current = CurRotation;
				break;
			case "movex":
				current = VX;
				break;
			case "movey":
				current = VY;
				break;
			case "movez":
				current = VZ;
				break;
			case "spin":
				current = Spin;
				break;
			default:
				return;
		}
		if (operation == "add")
		{
			if (attribute is "x" or "y" or "z")
				value *= scale;
			value += current;
		}
		else if (operation == "multiply")
		{
			value *= current;
		}
		switch (attribute)
		{
			case "x":
				X = value;
				break;
			case "y":
				Y = value;
				break;
			case "z":
				Z = value;
				break;
			case "alpha":
				CurAlpha = Math.Max(0, value);
				break;
			case "zoom":
				CurZoom = Math.Max(0, value);
				break;
			case "red":
				CurRed = Math.Max(0, value);
				break;
			case "green":
				CurGreen = Math.Max(0, value);
				break;
			case "blue":
				CurBlue = Math.Max(0, value);
				break;
			case "stretchx":
				StretchX = LimitStretch(value);
				break;
			case "stretchy":
				StretchY = LimitStretch(value);
				break;
			case "angle":
				Angle = value - Math.Floor(value / (Math.PI * 2)) * Math.PI * 2;
				UpdateVelocity();
				break;
			case "zangle":
				ZAngle = value;
				UpdateVelocity();
				break;
			case "speed":
				value = Math.Max(0, value);
				if (Speed > 0)
				{
					var factor = value / Speed;
					VX *= factor;
					VY *= factor;
					VZ *= factor;
					Speed = value;
				}
				else
				{
					Speed = value;
					UpdateVelocity();
				}
				break;
			case "movex":
				MoveTo(value, VY, VZ);
				break;
			case "movey":
				MoveTo(VX, value, VZ);
				break;
			case "movez":
				MoveTo(VX, VY, value);
				break;
			case "rotation":
				CurRotation = value;
				break;
			case "spin":
				Spin = value;
				break;
		}
	}
}
