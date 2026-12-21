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

public sealed class DesktopHost(Window window, ForgeSurface surface) : IForgeHost, IForgeMcpHost, IMotionHost
{
	public System.Threading.Tasks.Task PrepareMotionAsync(IProgress<string> progress) => MotionReader.PrepareAsync(progress);

	public async System.Threading.Tasks.Task<string?> PickMotionFileAsync()
	{
		var options = new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Videos, ganis, images and motion setups") { Patterns = ["*.motion", "*.rig", "*.gani", "*.mp4", "*.mov", "*.m4v", "*.webm", "*.mkv", "*.avi", "*.png", "*.gif", "*.jpg", "*.jpeg", "*.bmp"] }] };
		var files = await window.StorageProvider.OpenFilePickerAsync(options).ConfigureAwait(true);
		return files.Count == 0 ? null : files[0].TryGetLocalPath();
	}

	public System.Threading.Tasks.Task<double> VideoLengthAsync(string path) => MotionReader.LengthAsync(path);

	public System.Threading.Tasks.Task<Alpaxis.Forge.Gani.PosePoint[]> FindPoseAsync(Alpaxis.Forge.Imaging.PixelImage image) => MotionReader.FindAsync(image);

	public System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<Alpaxis.Forge.Gani.PosePoint[]>> ReadMotionAsync(string path, double start, double length, int rate, System.Collections.Generic.IReadOnlyList<MotionPick> picks, IProgress<MotionPicture> progress) => MotionReader.ReadAsync(path, start, length, rate, picks, progress);

	public McpRegistry McpRegistry { get; } = new() { Guard = run => Dispatcher.UIThread.InvokeAsync(run) };

	private McpServer? _mcpServer;

	public McpServer McpServer => _mcpServer ??= new McpServer(new McpOptions
	{
		Version = typeof(DesktopHost).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
		Emit = McpRegistry.Emit,
		Log = Console.Error.WriteLine,
	});

	public bool DrawsTitleBar => true;

	public bool CanCheckForUpdates => Updater.Available;

	public string SettingsFolder => Alpaxis.Forge.Mcp.McpConfig.ConfigDir();

	public byte[]? ReadStore(string name)
	{
		var path = System.IO.Path.Combine(SettingsFolder, name);
		return System.IO.File.Exists(path) ? System.IO.File.ReadAllBytes(path) : null;
	}

	public bool WriteStore(string name, byte[]? content)
	{
		try
		{
			var path = System.IO.Path.Combine(SettingsFolder, name);
			if (content is null)
			{
				System.IO.File.Delete(path);
				return true;
			}
			System.IO.Directory.CreateDirectory(SettingsFolder);
			System.IO.File.WriteAllBytes(path, content);
			return true;
		}
		catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	private Updater.Release? _release;

	public async System.Threading.Tasks.Task<UpdateOffer?> CheckForUpdateAsync()
	{
		_release = await Updater.LatestAsync().ConfigureAwait(true);
		return _release is null ? null : new UpdateOffer(_release.Version, _release.Notes);
	}

	public async System.Threading.Tasks.Task InstallUpdateAsync()
	{
		var release = _release ?? await Updater.LatestAsync().ConfigureAwait(true) ?? throw new InvalidOperationException("no update is available");
		await Updater.InstallAsync(release).ConfigureAwait(true);
		Close();
	}

	public async System.Threading.Tasks.Task<string> RegisterFileAssociationsAsync()
	{
		if (!OperatingSystem.IsWindows())
			throw new NotSupportedException("file associations are only supported on Windows");
		var program = Environment.ProcessPath ?? throw new InvalidOperationException("the program's path is not known");
		var failed = new System.Collections.Generic.List<string>();
		async System.Threading.Tasks.Task<bool> Add(string key, string value)
		{
			var info = new System.Diagnostics.ProcessStartInfo("reg") { CreateNoWindow = true, UseShellExecute = false };
			foreach (var argument in new[] { "add", key, "/ve", "/d", value, "/f" })
				info.ArgumentList.Add(argument);
			using var process = System.Diagnostics.Process.Start(info) ?? throw new InvalidOperationException("reg could not be started");
			await process.WaitForExitAsync().ConfigureAwait(true);
			return process.ExitCode == 0;
		}
		foreach (var (extension, name) in new[] { ("nw", "Level"), ("gmap", "Map"), ("gani", "Animation"), ("zelda", "Level (Zelda)"), ("graal", "Level") })
		{
			var progId = "AlpaxisForge." + extension;
			if (!await Add(@"HKCU\Software\Classes\." + extension, progId).ConfigureAwait(true)
				|| !await Add(@"HKCU\Software\Classes\" + progId, name).ConfigureAwait(true)
				|| !await Add(@"HKCU\Software\Classes\" + progId + @"\shell\open\command", "\"" + program + "\" \"%1\"").ConfigureAwait(true))
				failed.Add(extension);
		}
		if (failed.Count != 0)
			throw new InvalidOperationException("failed: " + string.Join(", ", failed));
		return "Registered .nw .gmap .gani .zelda .graal";
	}

	public string CurrentFolder => Environment.CurrentDirectory;

	public bool CanChooseFolder => true;

	public async System.Threading.Tasks.Task<string?> PickFolderAsync(Action<string>? report = null)
	{
		var folders = await window.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { AllowMultiple = false }).ConfigureAwait(true);
		return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
	}

	public async System.Threading.Tasks.Task<PickedFile?> SaveFileAsync(string suggestedName, byte[] content)
	{
		var file = await window.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions { SuggestedFileName = suggestedName }).ConfigureAwait(true);
		if (file is null)
			return null;
		await using (var stream = await file.OpenWriteAsync().ConfigureAwait(true))
		{
			stream.SetLength(0);
			await stream.WriteAsync(content).ConfigureAwait(true);
		}
		return new PickedFile(file.Name, file.TryGetLocalPath() ?? "", content);
	}

	public async System.Threading.Tasks.Task<PickedFile?> PickFileAsync(params string[] extensions)
	{
		var options = new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Files") { Patterns = [.. System.Linq.Enumerable.Select(extensions, extension => "*" + extension)] }] };
		var files = await window.StorageProvider.OpenFilePickerAsync(options).ConfigureAwait(true);
		if (files.Count == 0)
			return null;
		await using var stream = await files[0].OpenReadAsync().ConfigureAwait(true);
		using var memory = new System.IO.MemoryStream();
		await stream.CopyToAsync(memory).ConfigureAwait(true);
		return new PickedFile(files[0].Name, files[0].TryGetLocalPath() ?? "", memory.ToArray());
	}

	public void SetTitle(string title) => window.Title = title;

	public void Minimize() => Dispatcher.UIThread.Post(() => window.WindowState = WindowState.Minimized);

	public void ToggleMaximize() => Dispatcher.UIThread.Post(() => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);

	public void Close() => Dispatcher.UIThread.Post(window.Close);

	public bool CanResize => window.WindowState == WindowState.Normal;

	public void ResizeWindow(int width, int height) => Dispatcher.UIThread.Post(() =>
	{
		var scale = window.RenderScaling;
		window.Width = width / scale;
		window.Height = height / scale;
	});

	public void BeginMove() => window.BeginMoveDrag(surface.LastPointerPressed!);

	public void RequestFrame() => Dispatcher.UIThread.Post(surface.RequestFrame);

	public void PlaySound(byte[] wav, double rate)
	{
		if (OperatingSystem.IsWindows())
		{
			WaveOutput.Play(wav, rate);
			return;
		}
		try
		{
			var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forge-" + Guid.NewGuid().ToString("N") + ".wav");
			System.IO.File.WriteAllBytes(file, wav);
			string[][] players = OperatingSystem.IsMacOS()
				? [["afplay", file]]
				: [["paplay", file], ["aplay", "-q", file], ["ffplay", "-nodisp", "-autoexit", "-loglevel", "quiet", file]];
			foreach (var command in players)
			{
				var start = new System.Diagnostics.ProcessStartInfo(command[0]) { UseShellExecute = false, CreateNoWindow = true };
				foreach (var argument in command[1..])
					start.ArgumentList.Add(argument);
				try
				{
					var process = System.Diagnostics.Process.Start(start);
					if (process is null)
						continue;
					_ = process.WaitForExitAsync().ContinueWith(_ => System.IO.File.Delete(file), System.Threading.Tasks.TaskScheduler.Default);
					return;
				}
				catch (System.ComponentModel.Win32Exception)
				{
				}
			}
			System.IO.File.Delete(file);
		}
		catch (System.IO.IOException)
		{
		}
	}

	private static readonly System.Net.Http.HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(20) };

	public async System.Threading.Tasks.Task<byte[]> FetchAsync(string url)
	{
		try
		{
			using var response = await Web.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
			if (response.StatusCode != System.Net.HttpStatusCode.OK)
				throw new InvalidOperationException(url + ": HTTP " + (int)response.StatusCode);
			await using var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
			using var buffer = new System.IO.MemoryStream();
			var chunk = new byte[81920];
			int read;
			while (buffer.Length < (32 << 20) && (read = await body.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, (32 << 20) - buffer.Length))).ConfigureAwait(false)) > 0)
				buffer.Write(chunk, 0, read);
			return buffer.ToArray();
		}
		catch (Exception failure) when (failure is System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException)
		{
			throw new InvalidOperationException(failure.Message, failure);
		}
	}

	public async System.Threading.Tasks.Task<byte[]> EncodeVideoAsync(string format, System.Collections.Generic.IReadOnlyList<byte[]> frames, int frameRate, System.Collections.Generic.IReadOnlyList<VideoSound> sounds)
	{
		var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forge-video-" + Guid.NewGuid().ToString("N"));
		System.IO.Directory.CreateDirectory(folder);
		try
		{
			var program = await DesktopTools.FfmpegAsync().ConfigureAwait(false);
			var start = new System.Diagnostics.ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
			void Add(params string[] arguments)
			{
				foreach (var argument in arguments)
					start.ArgumentList.Add(argument);
			}
			Add("-y", "-loglevel", "error", "-f", "image2pipe", "-framerate", frameRate.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", "pipe:0");
			var filter = "";
			var mix = "";
			for (var i = 0; i < sounds.Count; i++)
			{
				var path = System.IO.Path.Combine(folder, "sound" + i + sounds[i].Extension);
				await System.IO.File.WriteAllBytesAsync(path, sounds[i].Data).ConfigureAwait(false);
				Add("-i", path);
				filter += "[" + (i + 1) + ":a]adelay=" + sounds[i].StartMilliseconds + ":all=1[a" + i + "];";
				mix += "[a" + i + "]";
			}
			if (sounds.Count > 0)
				Add("-filter_complex", filter + mix + "amix=inputs=" + sounds.Count + ":normalize=0[a]", "-map", "0:v", "-map", "[a]", "-c:a", "aac");
			Add("-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2");
			if (format == "mp4")
				Add([.. DesktopTools.Mp4Encoder(program), "-pix_fmt", "yuv420p", "-movflags", "frag_keyframe+empty_moov", "-f", "mp4", "pipe:1"]);
			else
				Add("-c:v", "libvpx-vp9", "-pix_fmt", "yuva420p", "-f", "webm", "pipe:1");
			System.Diagnostics.Process process;
			try
			{
				process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start");
			}
			catch (System.ComponentModel.Win32Exception failure)
			{
				throw new InvalidOperationException("ffmpeg did not start: " + failure.Message, failure);
			}
			using (process)
			{
				var output = new System.IO.MemoryStream();
				var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
				var problems = process.StandardError.ReadToEndAsync();
				try
				{
					foreach (var frame in frames)
						await process.StandardInput.BaseStream.WriteAsync(frame).ConfigureAwait(false);
					process.StandardInput.Close();
				}
				catch (System.IO.IOException)
				{
				}
				await copy.ConfigureAwait(false);
				await process.WaitForExitAsync().ConfigureAwait(false);
				if (process.ExitCode != 0)
				{
					var text = (await problems.ConfigureAwait(false)).Trim();
					throw new InvalidOperationException("ffmpeg: " + (text == "" ? "exit code " + process.ExitCode : text));
				}
				return output.ToArray();
			}
		}
		finally
		{
			System.IO.Directory.Delete(folder, true);
		}
	}
}
