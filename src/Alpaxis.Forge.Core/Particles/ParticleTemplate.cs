using System;

namespace Alpaxis.Forge.Particles;

/// <summary>One particle type: how a particle starts and what it shows.</summary>
public class ParticleTemplate
{
	/// <summary>The image file.</summary>
	public string Image { get; set; } = "";

	/// <summary>Zoom.</summary>
	public double Zoom { get; set; }

	/// <summary>Red tint, 0 to 1.</summary>
	public double Red { get; set; }

	/// <summary>Green tint, 0 to 1.</summary>
	public double Green { get; set; }

	/// <summary>Blue tint, 0 to 1.</summary>
	public double Blue { get; set; }

	/// <summary>Opacity, 0 to 1.</summary>
	public double Alpha { get; set; }

	/// <summary>Blend mode.</summary>
	public double Mode { get; set; }

	/// <summary>How long a particle lives, in seconds.</summary>
	public double Lifetime { get; set; }

	/// <summary>Direction of travel in radians.</summary>
	public double Angle { get; set; }

	/// <summary>Elevation of the direction of travel in radians.</summary>
	public double ZAngle { get; set; }

	/// <summary>Speed in tiles per second.</summary>
	public double Speed { get; set; }

	/// <summary>Rotation in radians.</summary>
	public double Rotation { get; set; }

	/// <summary>Spin in radians per second.</summary>
	public double Spin { get; set; }

	/// <summary>Horizontal stretch.</summary>
	public double StretchX { get; set; }

	/// <summary>Vertical stretch.</summary>
	public double StretchY { get; set; }

	/// <summary>The draw layer.</summary>
	public int Layer { get; set; }

	/// <summary>Text shown instead of an image.</summary>
	public string Text { get; set; } = "";

	/// <summary>Sound names to play, separated by commas.</summary>
	public string Sound { get; set; } = "";

	/// <summary>Polygon corners; null when the type is not a polygon.</summary>
	public double[]? Polygon { get; set; }

	/// <summary>Where particles start relative to the emitter.</summary>
	public double[] Offset { get; set; } = new double[3];

	/// <summary>The starting movement vector.</summary>
	public double[] Move { get; set; } = new double[3];

	/// <summary>Which movement components are set.</summary>
	public bool[] HasMove { get; set; } = new bool[3];

	/// <summary>The animation shown instead of an image.</summary>
	public string Ani { get; set; } = "";

	/// <summary>The direction of the animation.</summary>
	public int Dir { get; set; }

	/// <summary>The shown part of the image: x, y, width, height.</summary>
	public int[] Part { get; set; } = new int[4];

	/// <summary>The font of text.</summary>
	public string Font { get; set; } = "";

	/// <summary>The style of text.</summary>
	public string Style { get; set; } = "";

	/// <summary>Whether the rotation centre is set.</summary>
	public bool OwnCenter { get; set; }

	/// <summary>The rotation centre.</summary>
	public double[] Center { get; set; } = new double[2];

	/// <summary>Whether text has a shadow.</summary>
	public bool Shadow { get; set; }

	/// <summary>Whether the shadow offset and colour are set.</summary>
	public bool CustomShadow { get; set; }

	/// <summary>The shadow offset.</summary>
	public double[] Shift { get; set; } = new double[2];

	/// <summary>The shadow colour: red, green, blue, alpha.</summary>
	public double[] Tint { get; set; } = new double[4];

	/// <summary>Makes a template with the defaults a script starts from.</summary>
	public static ParticleTemplate CreateDefault() => new() { Zoom = 1, Alpha = 1, Red = 1, Green = 1, Blue = 1, StretchX = 1, StretchY = 1, Dir = 2 };

	/// <summary>Makes an independent copy.</summary>
	public ParticleTemplate Clone()
	{
		var copy = new ParticleTemplate();
		copy.Assign(this);
		return copy;
	}

	/// <summary>Copies every value of another template into this one.</summary>
	public void Assign(ParticleTemplate other)
	{
		Image = other.Image;
		Zoom = other.Zoom;
		Red = other.Red;
		Green = other.Green;
		Blue = other.Blue;
		Alpha = other.Alpha;
		Mode = other.Mode;
		Lifetime = other.Lifetime;
		Angle = other.Angle;
		ZAngle = other.ZAngle;
		Speed = other.Speed;
		Rotation = other.Rotation;
		Spin = other.Spin;
		StretchX = other.StretchX;
		StretchY = other.StretchY;
		Layer = other.Layer;
		Text = other.Text;
		Sound = other.Sound;
		Polygon = other.Polygon;
		Offset = (double[])other.Offset.Clone();
		Move = (double[])other.Move.Clone();
		HasMove = (bool[])other.HasMove.Clone();
		Ani = other.Ani;
		Dir = other.Dir;
		Part = (int[])other.Part.Clone();
		Font = other.Font;
		Style = other.Style;
		OwnCenter = other.OwnCenter;
		Center = (double[])other.Center.Clone();
		Shadow = other.Shadow;
		CustomShadow = other.CustomShadow;
		Shift = (double[])other.Shift.Clone();
		Tint = (double[])other.Tint.Clone();
	}

	/// <summary>Whether the type shows anything: an image, an animation, text or a polygon.</summary>
	public bool Shows => Image != "" || Ani != "" || Text != "" || Polygon is not null;

	/// <summary>Keeps a stretch between 0.001 and 32 in either direction.</summary>
	public static double LimitStretch(double value)
	{
		var size = Math.Max(0.001, Math.Min(32, Math.Abs(value)));
		return value > 0 ? size : -size;
	}

	/// <summary>Combines a value with one attribute of the template; unknown attributes are ignored.</summary>
	public void Set(string attribute, string operation, double value)
	{
		var current = attribute switch
		{
			"alpha" => Alpha,
			"zoom" => Zoom,
			"red" => Red,
			"green" => Green,
			"blue" => Blue,
			"angle" => Angle,
			"zangle" => ZAngle,
			"speed" => Speed,
			"stretchx" => StretchX,
			"stretchy" => StretchY,
			"rotation" => Rotation,
			"spin" => Spin,
			"mode" => Mode,
			"lifetime" => Lifetime,
			_ => double.NaN,
		};
		if (attribute is not ("alpha" or "zoom" or "red" or "green" or "blue" or "angle" or "zangle" or "speed" or "stretchx" or "stretchy" or "rotation" or "spin" or "mode" or "lifetime"))
			return;
		if (operation == "add")
			value += current;
		else if (operation == "multiply")
			value *= current;
		if (attribute is "alpha" or "zoom" or "red" or "green" or "blue")
			value = Math.Max(0, value);
		else if (attribute is "stretchx" or "stretchy")
			value = LimitStretch(value);
		switch (attribute)
		{
			case "alpha":
				Alpha = value;
				break;
			case "zoom":
				Zoom = value;
				break;
			case "red":
				Red = value;
				break;
			case "green":
				Green = value;
				break;
			case "blue":
				Blue = value;
				break;
			case "angle":
				Angle = value;
				break;
			case "zangle":
				ZAngle = value;
				break;
			case "speed":
				Speed = value;
				break;
			case "stretchx":
				StretchX = value;
				break;
			case "stretchy":
				StretchY = value;
				break;
			case "rotation":
				Rotation = value;
				break;
			case "spin":
				Spin = value;
				break;
			case "mode":
				Mode = value;
				break;
			case "lifetime":
				Lifetime = value;
				break;
		}
	}
}
