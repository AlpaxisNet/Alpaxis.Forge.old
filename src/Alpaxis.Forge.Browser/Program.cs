using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Data;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Browser;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace Alpaxis.Forge.Browser;

internal static partial class Program
{
	internal const string BundleFolder = "/bundle";
	internal const string WorkspaceFolder = "/workspace";

	private static async Task Main()
	{
		await LoadBundleAsync().ConfigureAwait(true);
		await BuildApp().StartBrowserAppAsync("out").ConfigureAwait(true);
	}

	private static async Task LoadBundleAsync()
	{
		try
		{
			using var client = new System.Net.Http.HttpClient { BaseAddress = new Uri(PageBase()) };
			using var response = await client.GetAsync("bundle.zip").ConfigureAwait(true);
			if (!response.IsSuccessStatusCode)
				return;
			await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(true);
			System.IO.Compression.ZipFile.ExtractToDirectory(stream, BundleFolder, true);
		}
		catch (Exception error) when (error is System.Net.Http.HttpRequestException or System.IO.InvalidDataException or System.IO.IOException)
		{
			Console.Error.WriteLine("bundle.zip: " + error.Message);
		}
	}

	[JSImport("globalThis.forgeBase")]
	private static partial string PageBase();

	private static AppBuilder BuildApp() => AppBuilder.Configure<BrowserApp>().UseForgeFonts();
}

internal sealed class BrowserApp : ForgeApplication
{
	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is ISingleViewApplicationLifetime single)
		{
			var surface = new ForgeSurface();
			var host = new BrowserHost(surface);
			var catalog = new AssetCatalog(new EmbeddedAssets());
			var editor = new ForgeEditor(host, new MemoryStorage(), catalog);
			if (System.IO.Directory.Exists(Program.BundleFolder))
				catalog.SetWorkspace(Program.BundleFolder);
			surface.Screen = editor;
			single.MainView = surface;
		}
		base.OnFrameworkInitializationCompleted();
	}
}

/// <summary>Keeps the files the editor works on in memory for the length of the page.</summary>
internal sealed class MemoryStorage : IForgeStorage
{
	private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

	public Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) => Task.FromResult(_files.TryGetValue(path, out var data) ? data : System.IO.File.Exists(path) ? AssetCatalog.TryReadFile(path) : null);

	public Task WriteAsync(string path, byte[] content, CancellationToken cancel = default)
	{
		_files[path] = content;
		return Task.CompletedTask;
	}

	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default)
	{
		var prefix = folder.TrimEnd('/') + "/";
		var names = new List<string>();
		foreach (var key in _files.Keys)
		{
			if (key.StartsWith(prefix, StringComparison.Ordinal) && key.IndexOf('/', prefix.Length) < 0)
				names.Add(key[prefix.Length..]);
		}
		return Task.FromResult<IReadOnlyList<string>>(names);
	}

	public Task<bool> IsFolderAsync(string path, CancellationToken cancel = default)
	{
		var prefix = path.TrimEnd('/') + "/";
		foreach (var key in _files.Keys)
		{
			if (key.StartsWith(prefix, StringComparison.Ordinal))
				return Task.FromResult(true);
		}
		return Task.FromResult(false);
	}

	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => Task.FromResult(_files.ContainsKey(path) || System.IO.File.Exists(path));
}

internal sealed partial class BrowserHost(ForgeSurface surface) : IForgeHost
{
	public bool DrawsTitleBar => false;

	public bool CanCheckForUpdates => false;

	public string SettingsFolder => "";

	public string CurrentFolder => "";

	public bool CanResize => false;

	private const int FolderBatch = 32;

	public bool CanChooseFolder => false;

	public byte[]? ReadStore(string name) => LoadValue(name) is { } text ? Convert.FromBase64String(text) : null;

	public bool WriteStore(string name, byte[]? content)
	{
		if (content is null)
			RemoveValue(name);
		else
			SaveValue(name, Convert.ToBase64String(content));
		return true;
	}

	public async Task<PickedFile?> PickFileAsync(params string[] extensions)
	{
		var top = TopLevel.GetTopLevel(surface) ?? throw new InvalidOperationException("the page has no view yet");
		var options = new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Files") { Patterns = [.. System.Linq.Enumerable.Select(extensions, extension => "*" + extension)] }] };
		var files = await top.StorageProvider.OpenFilePickerAsync(options).ConfigureAwait(true);
		if (files.Count == 0)
			return null;
		await using var stream = await files[0].OpenReadAsync().ConfigureAwait(true);
		using var memory = new System.IO.MemoryStream();
		await stream.CopyToAsync(memory).ConfigureAwait(true);
		return new PickedFile(files[0].Name, "", memory.ToArray());
	}

	public async Task<PickedFile?> SaveFileAsync(string suggestedName, byte[] content)
	{
		var top = TopLevel.GetTopLevel(surface) ?? throw new InvalidOperationException("the page has no view yet");
		var file = await top.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions { SuggestedFileName = suggestedName }).ConfigureAwait(true);
		if (file is null)
			return null;
		await using (var stream = await file.OpenWriteAsync().ConfigureAwait(true))
			await stream.WriteAsync(content).ConfigureAwait(true);
		return new PickedFile(file.Name, "", content);
	}

	public async Task<string?> PickFolderAsync(Action<string>? report = null)
	{
		var count = await PickFolder(".png .gif .jpg .jpeg .bmp .gani .nw .graal .zelda .gmap .npc .txt .wav .mp3 .ogg .ttf .otf").ConfigureAwait(true);
		if (count < 0)
			return null;
		if (count == 0)
			throw new InvalidOperationException("That folder has no images, ganis, sounds or levels.");
		if (System.IO.Directory.Exists(Program.WorkspaceFolder))
			System.IO.Directory.Delete(Program.WorkspaceFolder, true);
		var root = FolderFileName(0).Split('/')[0];
		for (var start = 0; start < count; start += FolderBatch)
		{
			report?.Invoke($"Reading files: {start} of {count}");
			await ReadFolderFiles(start, FolderBatch).ConfigureAwait(true);
			for (var index = start; index < Math.Min(start + FolderBatch, count); index++)
			{
				var path = Program.WorkspaceFolder + "/" + FolderFileName(index);
				System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
				System.IO.File.WriteAllBytes(path, TakeFolderFile(index - start));
			}
		}
		return Program.WorkspaceFolder + "/" + root;
	}

	public Task<UpdateOffer?> CheckForUpdateAsync() => Task.FromResult<UpdateOffer?>(null);

	public Task InstallUpdateAsync() => throw new NotSupportedException("the page always runs the newest version");

	public Task<string> RegisterFileAssociationsAsync() => throw new NotSupportedException("file associations are not available in a browser");

	public void SetTitle(string title) => SetDocumentTitle(title);

	public void Minimize()
	{
	}

	public void ToggleMaximize()
	{
	}

	public void Close()
	{
	}

	public void RequestFrame() => Dispatcher.UIThread.Post(surface.RequestFrame);

	public void ResizeWindow(int width, int height)
	{
	}

	public void BeginMove()
	{
	}

	public void PlaySound(byte[] wav, double rate) => PlayWav(wav, rate);

	public Task<byte[]> EncodeVideoAsync(string format, IReadOnlyList<byte[]> frames, int frameRate, IReadOnlyList<VideoSound> sounds) => throw new InvalidOperationException("video export is not available in a browser");

	public async Task<byte[]> FetchAsync(string url)
	{
		using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
		return await client.GetByteArrayAsync(url).ConfigureAwait(true);
	}

	[JSImport("globalThis.forgePickFolder")]
	private static partial Task<int> PickFolder(string extensions);

	[JSImport("globalThis.forgeFolderName")]
	private static partial string FolderFileName(int index);

	[JSImport("globalThis.forgeFolderRead")]
	private static partial Task ReadFolderFiles(int start, int count);

	[JSImport("globalThis.forgeFolderTake")]
	private static partial byte[] TakeFolderFile(int index);

	[JSImport("globalThis.forgeStoreGet")]
	private static partial string? LoadValue(string key);

	[JSImport("globalThis.forgeStoreSet")]
	private static partial void SaveValue(string key, string value);

	[JSImport("globalThis.forgeStoreRemove")]
	private static partial void RemoveValue(string key);

	[JSImport("globalThis.forgeSetTitle")]
	private static partial void SetDocumentTitle(string title);

	[JSImport("globalThis.forgePlayWav")]
	private static partial void PlayWav(byte[] wav, double rate);
}
