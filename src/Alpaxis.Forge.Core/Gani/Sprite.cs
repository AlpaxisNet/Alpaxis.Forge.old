using System;
using System.Collections.Generic;

namespace Alpaxis.Forge.Gani;

/// <summary>One SPRITE definition with its effects.</summary>
public sealed class Sprite
{
	/// <summary>The sprite's number.</summary>
	public int Index { get; set; }

	/// <summary>The image type: HEAD, BODY, SPRITES and so on, or CUSTOM.</summary>
	public string Type { get; set; } = "";

	/// <summary>The image file of a CUSTOM sprite.</summary>
	public string CustomImage { get; set; } = "";

	/// <summary>Left edge in the image.</summary>
	public int Left { get; set; }

	/// <summary>Top edge in the image.</summary>
	public int Top { get; set; }

	/// <summary>Width in pixels.</summary>
	public int Width { get; set; }

	/// <summary>Height in pixels.</summary>
	public int Height { get; set; }

	/// <summary>The comment after the definition.</summary>
	public string Comment { get; set; } = "";

	/// <summary>Horizontal stretch.</summary>
	public double XScale { get; set; } = 1;

	/// <summary>Vertical stretch.</summary>
	public double YScale { get; set; } = 1;

	/// <summary>Rotation in degrees.</summary>
	public double Rotation { get; set; }

	/// <summary>Zoom factor.</summary>
	public double Zoom { get; set; } = 1;

	/// <summary>The effect mode, or null when none is set.</summary>
	public int? Mode { get; set; }

	/// <summary>The colour effect (red, green, blue, alpha), or null when none is set.</summary>
	public double[]? ColorEffect { get; set; }

	/// <summary>The sprites attached to this one; the first <see cref="AttachBehind"/> are drawn behind it.</summary>
	public List<Attach> Attached { get; set; } = [];

	/// <summary>How many attached sprites are drawn behind.</summary>
	public int AttachBehind { get; set; }

	/// <summary>Makes an independent copy.</summary>
	public Sprite Clone()
	{
		var copy = (Sprite)MemberwiseClone();
		copy.Attached = [.. Attached];
		copy.ColorEffect = (double[]?)ColorEffect?.Clone();
		return copy;
	}

	/// <summary>The zoom and the horizontal and vertical stretch, each defaulting to 1 when unset.</summary>
	public (double Zoom, double XScale, double YScale) Scale() => (Zoom > 0 ? Zoom : 1, XScale != 0 ? XScale : 1, YScale != 0 ? YScale : 1);

	/// <summary>The kind of colour effect and the tint it uses.</summary>
	public (EffectKind Kind, double[] Tint) Effect()
	{
		var tint = new double[] { 1, 1, 1, 1 };
		var mode = -1;
		if (ColorEffect is not null)
			for (var index = 0; index < 4; index++)
				tint[index] = Math.Max(0, Math.Min(1, ColorEffect[index]));
		if (Mode is not null)
			mode = Mode.Value;
		var white = tint[0] == 1 && tint[1] == 1 && tint[2] == 1 && tint[3] == 1;
		if (mode == 2)
			return (EffectKind.Erase, tint);
		if (ColorEffect is null || (white && mode <= 1))
			return (EffectKind.None, tint);
		return mode == 0 ? (EffectKind.Add, tint) : (EffectKind.Tint, tint);
	}
}
