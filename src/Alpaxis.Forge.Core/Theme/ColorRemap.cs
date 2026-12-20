using System.Collections.Generic;

namespace Alpaxis.Forge.Theme;

/// <summary>The table that translates the stock chrome colours to those of the active colour scheme.</summary>
/// <param name="map">The colour of each stock value, keyed by 0xRRGGBB.</param>
public sealed class ColorRemap(Dictionary<uint, Rgba>? map)
{
	/// <summary>The remap that changes nothing.</summary>
	public static ColorRemap None { get; } = new(null);

	/// <summary>Translates a stock colour; a colour that is not stock, or any colour of the empty remap, is returned as it is. The alpha is kept.</summary>
	public Rgba Map(Rgba color) => map is not null && map.TryGetValue(color.Value, out var mapped) ? mapped with { A = color.A } : color;
}
