using Alpaxis.Forge.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Alpaxis.Forge.UI;

/// <summary>The whole editor as one control, so that a host program can place it in a window of its own.</summary>
/// <param name="storage">The files the editor works on.</param>
public sealed class ForgeView(IForgeStorage storage) : Control
{
	private static readonly IBrush Background = new SolidColorBrush(Color.FromRgb(0x1a, 0x1a, 0x1a));

	/// <summary>The files the editor works on.</summary>
	public IForgeStorage Storage { get; } = storage;

	/// <inheritdoc/>
	public override void Render(DrawingContext context) => context.FillRectangle(Background, new Rect(Bounds.Size));
}
