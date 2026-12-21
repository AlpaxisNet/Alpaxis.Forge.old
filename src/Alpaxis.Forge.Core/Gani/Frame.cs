using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Gani;

/// <summary>One animation frame with four directions.</summary>
public sealed class Frame
{
	/// <summary>The pieces of each direction: up, left, down, right.</summary>
	public List<Piece>[] Dirs { get; set; } = [[], [], [], []];

	/// <summary>How long the frame shows, in milliseconds.</summary>
	public int Duration { get; set; } = 50;

	/// <summary>The sounds of the frame.</summary>
	public List<Sound> Sounds { get; set; } = [];

	/// <summary>Makes an independent copy.</summary>
	public Frame Clone() => new() { Dirs = [.. Dirs.Select(pieces => pieces.Select(piece => piece.Clone()).ToList())], Duration = Duration, Sounds = [.. Sounds.Select(sound => sound.Clone())] };
}
