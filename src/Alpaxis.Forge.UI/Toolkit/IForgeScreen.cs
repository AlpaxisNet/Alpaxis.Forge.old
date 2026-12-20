namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Whatever draws a frame: the editor as a whole, or a part of it.</summary>
public interface IForgeScreen
{
	/// <summary>Reads the input of the frame and draws it.</summary>
	void Draw(UiContext ui);
}

/// <summary>A screen that decides the palette, sizes and colour remap its frames are drawn with.</summary>
public interface IThemedScreen : IForgeScreen
{
	/// <summary>The palette in force.</summary>
	Alpaxis.Forge.Theme.Palette Theme { get; }

	/// <summary>The sizes of the chrome.</summary>
	Alpaxis.Forge.Theme.Metrics Metrics { get; }

	/// <summary>The translation of stock colours to the colour scheme.</summary>
	Alpaxis.Forge.Theme.ColorRemap Remap { get; }
}
