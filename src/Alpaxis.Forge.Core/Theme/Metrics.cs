namespace Alpaxis.Forge.Theme;

/// <summary>The sizes of the chrome at one-times scale, in device-independent pixels; font sizes in points.</summary>
public sealed record Metrics
{
	/// <summary>The stock metric set.</summary>
	public static Metrics Default { get; } = new();

	/// <summary>Height of the title bar.</summary>
	public float TitleBarHeight { get; init; } = 32;

	/// <summary>Width of a window button.</summary>
	public float WinButtonWidth { get; init; } = 46;

	/// <summary>Height of the toolbar.</summary>
	public float ToolbarHeight { get; init; } = 48;

	/// <summary>Height of a tab.</summary>
	public float TabHeight { get; init; } = 33;

	/// <summary>Height of the status bar.</summary>
	public float StatusHeight { get; init; } = 24;

	/// <summary>Width of the left panel.</summary>
	public float LeftPanel { get; init; } = 270;

	/// <summary>Width of the right panel.</summary>
	public float RightPanel { get; init; } = 300;

	/// <summary>Width of a splitter.</summary>
	public float Splitter { get; init; } = 4;

	/// <summary>Size of body text.</summary>
	public float BodySize { get; init; } = 12;

	/// <summary>Size of small text.</summary>
	public float SmallSize { get; init; } = 11;

	/// <summary>Size of title text.</summary>
	public float TitleSize { get; init; } = 12;

	/// <summary>Name of the interface font.</summary>
	public string FontName { get; init; } = "chevyray";

	/// <summary>Name of the pixel font.</summary>
	public string PixelFont { get; init; } = "chevyray";

	/// <summary>Style of the interface font.</summary>
	public int FontStyle { get; init; }
}
