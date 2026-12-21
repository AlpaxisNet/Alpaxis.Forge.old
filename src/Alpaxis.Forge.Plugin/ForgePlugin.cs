using System;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Data;
using Alpaxis.Forge.Desktop;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia.Controls;
using RemoteControl.Plugins;

namespace Alpaxis.Forge.Plugin;

/// <summary>Adds the editor to the main menu of Remote Control; it opens in a window of its own and works on the files of the machine.</summary>
public sealed class ForgePlugin : IRcPlugin
{
	private Window? _window;

	/// <inheritdoc/>
	public string Name => "Alpaxis Forge";

	/// <inheritdoc/>
	public void Load(IRcPluginHost host)
	{
		host.AddMenuItem("Misc", "Alpaxis Forge", _ => Open());
		host.AddHeaderButton("Alpaxis Forge", new AssetCatalog(new EmbeddedAssets()).Read("favicon.png"), _ => Open());
	}

	private Window Open()
	{
		if (_window is not null)
		{
			_window.Activate();
			return _window;
		}
		ForgeFonts.Register();
		var surface = new ForgeSurface();
		var catalog = new AssetCatalog(new EmbeddedAssets());
		var window = new Window { Title = "Alpaxis Forge", Width = 1280, Height = 800, MinWidth = 900, MinHeight = 600, Content = surface, SystemDecorations = SystemDecorations.None, Icon = catalog.Read("favicon.png") is { } icon ? new WindowIcon(new System.IO.MemoryStream(icon)) : null };
		var editor = new ForgeEditor(new DesktopHost(window, surface), new FileSystemStorage(), catalog);
		surface.Screen = editor;
		window.Opened += (_, _) => WindowFrame.Round(window);
		window.Closed += (_, _) => _window = null;
		surface.FilesDropped += paths =>
		{
			foreach (var path in paths)
				editor.Fire(() => editor.HandleDroppedPathAsync(path));
		};
		_window = window;
		window.Show();
		return window;
	}
}
