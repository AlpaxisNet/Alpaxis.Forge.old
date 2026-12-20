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

internal static class Program
{
	[STAThread]
	public static int Main(string[] args)
	{
		if (args.Contains("--mcp-stdio"))
			return RunMcpStdio();
		return AppBuilder.Configure<DesktopApp>().UsePlatformDetect().UseForgeFonts().StartWithClassicDesktopLifetime(Updater.FinishPrevious(args));
	}

	/// <summary>Serves MCP over standard input and output for clients that start a command; it brings the editor up when it is not running.</summary>
	private static int RunMcpStdio()
	{
		try
		{
			McpStdio.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), new McpStdioOptions { Launch = McpStdio.LaunchSelf, Log = Console.Error.WriteLine }, default).GetAwaiter().GetResult();
			return 0;
		}
		catch (Exception failure) when (failure is System.IO.IOException or InvalidOperationException)
		{
			Console.Error.WriteLine("forge mcp: " + failure.Message);
			return 1;
		}
	}
}


internal sealed class DesktopApp : ForgeApplication
{
	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			var surface = new ForgeSurface();
			var catalog = new AssetCatalog(new EmbeddedAssets());
			var window = new Window { Title = "Alpaxis Forge", Width = 1280, Height = 800, MinWidth = 900, MinHeight = 600, Content = surface, SystemDecorations = SystemDecorations.None, Icon = catalog.Read("favicon.png") is { } icon ? new WindowIcon(new System.IO.MemoryStream(icon)) : null };
			var host = new DesktopHost(window, surface);
			var editor = new ForgeEditor(host, new FileSystemStorage(), catalog);
			surface.Screen = editor;
			editor.StartMcp();
			window.Opened += (_, _) => WindowFrame.Round(window);
			window.Closed += (_, _) => editor.StopMcp();
			surface.FilesDropped += paths =>
			{
				foreach (var path in paths)
					editor.Fire(() => editor.HandleDroppedPathAsync(path));
			};
			desktop.MainWindow = window;
		}
		base.OnFrameworkInitializationCompleted();
	}
}
