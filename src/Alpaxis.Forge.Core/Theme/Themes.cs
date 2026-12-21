using System.Collections.Generic;

namespace Alpaxis.Forge.Theme;

/// <summary>The selectable palettes. Only the stock dark chrome is built in; the Neon palette is an example skin.</summary>
public static class Themes
{
	/// <summary>The built-in palettes.</summary>
	public static IReadOnlyList<Palette> All { get; } = [Palette.Default];

	/// <summary>Finds a palette by name, falling back to the default.</summary>
	public static Palette ByName(string name)
	{
		foreach (var palette in All)
			if (palette.Name == name)
				return palette;
		return Palette.Default;
	}
}
