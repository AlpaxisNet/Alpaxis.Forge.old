using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Alpaxis.Forge.Editing;

/// <summary>A stamp of tiles that can be placed in a level.</summary>
public sealed class TileObject
{
	/// <summary>Width in tiles.</summary>
	[JsonPropertyName("width")]
	public int Width { get; set; }

	/// <summary>Height in tiles.</summary>
	[JsonPropertyName("height")]
	public int Height { get; set; }

	/// <summary>The tile indices by row; -1 is empty.</summary>
	[JsonPropertyName("tiles")]
	public List<List<int>> Tiles { get; set; } = [];
}
