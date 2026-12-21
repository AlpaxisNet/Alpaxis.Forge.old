using System;
using System.Runtime.InteropServices;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Draws a screen into a picture instead of a window.</summary>
public static class Offscreen
{
	/// <summary>Draws one frame of a drawing routine into a picture of a size; the input of the frame is empty.</summary>
	public static PixelImage Render(int width, int height, Palette palette, Metrics metrics, ColorRemap remap, Action<UiContext> draw)
	{
		var control = new FrameControl(width, height, palette, metrics, remap, draw);
		control.Measure(new Size(width, height));
		control.Arrange(new Rect(0, 0, width, height));
		using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
		bitmap.Render(control);
		var stride = width * 4;
		var pixels = new byte[stride * height];
		var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
		try
		{
			bitmap.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), pixels.Length, stride);
		}
		finally
		{
			handle.Free();
		}
		if (bitmap.Format == PixelFormat.Bgra8888)
		{
			for (var index = 0; index < pixels.Length; index += 4)
				(pixels[index], pixels[index + 2]) = (pixels[index + 2], pixels[index]);
		}
		return new PixelImage(width, height, pixels, true);
	}

	private sealed class FrameControl(int width, int height, Palette palette, Metrics metrics, ColorRemap remap, Action<UiContext> draw) : Control
	{
		private readonly PaintCache _cache = new();

		protected override Size MeasureOverride(Size availableSize) => new(width, height);

		public override void Render(DrawingContext context)
		{
			var painter = new AvaloniaPainter(context, _cache);
			var frame = new Frame(painter, new InputRouter(), new KeyInput(), DateTime.UtcNow, 1, RectI.From(0, 0, width, height));
			var ui = new UiContext(frame, palette, metrics, remap);
			draw(ui);
		}
	}
}
