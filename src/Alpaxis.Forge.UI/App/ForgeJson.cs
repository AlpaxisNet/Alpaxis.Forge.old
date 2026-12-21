using System.Collections.Generic;
using System.Text.Json.Serialization;
using Alpaxis.Forge.Editing;

namespace Alpaxis.Forge.UI.App;

/// <summary>The stored form of the tile objects: group order, object order and the stamps.</summary>
public sealed class TileObjectFile
{
	/// <summary>The group names in order.</summary>
	[JsonPropertyName("order")]
	public List<string>? Order { get; set; }

	/// <summary>The object names of each group in order.</summary>
	[JsonPropertyName("objects")]
	public Dictionary<string, List<string>>? Objects { get; set; }

	/// <summary>The stamps by group and name.</summary>
	[JsonPropertyName("data")]
	public Dictionary<string, Dictionary<string, TileObject?>>? Data { get; set; }
}

/// <summary>The JSON shapes the editor stores, described at build time so that nothing needs reflection.</summary>
[JsonSerializable(typeof(Dictionary<string, byte[]>))]
[JsonSerializable(typeof(TileObjectFile))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, TileObject?>>))]
[JsonSourceGenerationOptions(WriteIndented = false)]
internal sealed partial class ForgeJson : JsonSerializerContext
{
}

/// <summary>The same shapes written indented, for files the user keeps.</summary>
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, TileObject?>>))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class ForgeJsonIndented : JsonSerializerContext
{
}
