using System;
using System.Linq;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Data;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Alpaxis.Forge.Desktop;

public static class WindowFrame
{
	[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
	private struct Margins
	{
		public int Left, Right, Top, Bottom;
	}

#pragma warning disable SYSLIB1054
	[System.Runtime.InteropServices.DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

	[System.Runtime.InteropServices.DllImport("dwmapi.dll")]
	private static extern int DwmExtendFrameIntoClientArea(IntPtr handle, ref Margins margins);
#pragma warning restore SYSLIB1054

	/// <summary>Gives the borderless window the rounded corners and drop shadow of other Windows 11 apps.</summary>
	public static void Round(Window window)
	{
		if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle()?.Handle is not { } handle || handle == IntPtr.Zero)
			return;
		var corners = 2;
		_ = DwmSetWindowAttribute(handle, 33, ref corners, sizeof(int));
		var margins = new Margins { Left = 1, Right = 1, Top = 1, Bottom = 1 };
		_ = DwmExtendFrameIntoClientArea(handle, ref margins);
	}
}
