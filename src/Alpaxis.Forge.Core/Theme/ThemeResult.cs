namespace Alpaxis.Forge.Theme;

/// <summary>A palette together with the remap that goes with it.</summary>
/// <param name="Palette">The palette.</param>
/// <param name="Remap">The remap of the stock colours; null when the active remap stays as it is.</param>
public sealed record ThemeResult(Palette Palette, ColorRemap? Remap);
