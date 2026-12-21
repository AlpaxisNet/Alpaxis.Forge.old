using System.IO;
using Alpaxis.Forge.Imaging;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Alpaxis.Forge.UI;

/// <summary>The Avalonia application object every platform head derives from.</summary>
public class ForgeApplication : Application
{
	/// <inheritdoc />
	public override void OnFrameworkInitializationCompleted()
	{
		ImageCodec.Fallback = DecodeWithPlatform;
		base.OnFrameworkInitializationCompleted();
	}

	private static PixelImage? DecodeWithPlatform(byte[] data)
	{
		try
		{
			using var stream = new MemoryStream(data);
			using var bitmap = new Bitmap(stream);
			var width = bitmap.PixelSize.Width;
			var height = bitmap.PixelSize.Height;
			var pixels = new byte[width * height * 4];
			var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
			try
			{
				bitmap.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), pixels.Length, width * 4);
			}
			finally
			{
				handle.Free();
			}
			if (bitmap.Format == PixelFormat.Bgra8888)
				for (var i = 0; i < pixels.Length; i += 4)
					(pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
			return new PixelImage(width, height, pixels, true);
		}
		catch (System.Exception)
		{
			return null;
		}
	}
}
