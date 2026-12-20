using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Gani;

/// <summary>One actor, sprite, sound or text object of a movie animation.</summary>
public sealed class MovieItem
{
	/// <summary>The item's number.</summary>
	public int Id { get; set; }

	/// <summary>The kind, upper case.</summary>
	public string Kind { get; set; } = "";

	/// <summary>The name after the kind.</summary>
	public string Name { get; set; } = "";

	/// <summary>The keyframes: frame number to the text of its command.</summary>
	public Dictionary<int, string> Frames { get; set; } = [];

	/// <summary>The keyframe numbers, ascending.</summary>
	public List<int> MovieFrameIds() => [.. Frames.Keys.Order()];

	/// <summary>Makes an independent copy.</summary>
	public MovieItem Clone() => new() { Id = Id, Kind = Kind, Name = Name, Frames = new Dictionary<int, string>(Frames) };
}
