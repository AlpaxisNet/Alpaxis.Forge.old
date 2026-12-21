using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Mcp;

namespace Alpaxis.Forge.Desktop;

/// <summary>Finds the external files the video features need and downloads the missing ones into the settings folder.</summary>
internal static class DesktopTools
{
	private const string Builds = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/";
	private const string PoseUrl = "https://huggingface.co/Xenova/movenet-singlepose-thunder/resolve/38296077a99667cdad67af5096ce7eeb9b327453/onnx/model.onnx";
	private const string PoseHash = "3dca9f6e5f8a64dc9935a5be06fd8bf81bf01e696c9c05c6f2a650e0a401b763";

	private static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan };
	private static readonly SemaphoreSlim Gate = new(1, 1);

	private static string Folder => Path.Combine(McpConfig.ConfigDir(), "tools");

	private static string EncoderName => OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

	/// <summary>The encoder arguments for MP4 files; the downloaded program has another H.264 encoder than an installed one.</summary>
	public static string[] Mp4Encoder(string program) => program == Path.Combine(Folder, EncoderName) ? ["-c:v", "libopenh264", "-b:v", "8M"] : ["-c:v", "libx264"];

	/// <summary>The path of the video program, downloaded when the system has none.</summary>
	public static Task<string> FfmpegAsync(IProgress<string>? progress = null) => WithGateAsync(async () =>
	{
		var own = Path.Combine(Folder, EncoderName);
		if (File.Exists(own))
			return own;
		if ((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(folder => folder != "").Select(folder => Path.Combine(folder.Trim('"'), EncoderName)).FirstOrDefault(File.Exists) is { } installed)
			return installed;
		var system = (OperatingSystem.IsWindows(), OperatingSystem.IsLinux(), RuntimeInformation.OSArchitecture) switch
		{
			(true, _, Architecture.X64) => "win64",
			(true, _, Architecture.Arm64) => "winarm64",
			(_, true, Architecture.X64) => "linux64",
			(_, true, Architecture.Arm64) => "linuxarm64",
			_ => throw new InvalidOperationException("Install ffmpeg to use videos."),
		};
		var archive = "ffmpeg-master-latest-" + system + "-lgpl" + (OperatingSystem.IsWindows() ? ".zip" : ".tar.xz");
		var sums = await Web.GetStringAsync(Builds + "checksums.sha256").WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
		var hash = sums.Split('\n').Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).FirstOrDefault(parts => parts.Length == 2 && parts[1] == archive)?[0] ?? throw new InvalidOperationException("No ffmpeg build was found for this system.");
		var packed = Path.Combine(Folder, archive);
		await DownloadAsync(Builds + archive, packed, hash, "ffmpeg", progress).ConfigureAwait(false);
		try
		{
			progress?.Report("Unpacking ffmpeg...");
			await UnpackAsync(packed, own).ConfigureAwait(false);
		}
		finally
		{
			File.Delete(packed);
		}
		return own;
	});

	/// <summary>The path of the pose model, downloaded when it is not there.</summary>
	public static Task<string> PoseModelAsync(IProgress<string>? progress = null) => WithGateAsync(async () =>
	{
		var path = Path.Combine(Folder, "pose.onnx");
		if (!File.Exists(path))
			await DownloadAsync(PoseUrl, path, PoseHash, "the pose model", progress).ConfigureAwait(false);
		return path;
	});

	private static async Task<string> WithGateAsync(Func<Task<string>> work)
	{
		await Gate.WaitAsync().ConfigureAwait(false);
		try
		{
			return await work().ConfigureAwait(false);
		}
		catch (Exception failure) when (failure is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException)
		{
			throw new InvalidOperationException("Download failed: " + failure.Message, failure);
		}
		finally
		{
			Gate.Release();
		}
	}

	private static async Task UnpackAsync(string archive, string target)
	{
		var part = target + ".part";
		if (OperatingSystem.IsWindows())
		{
			using var zip = ZipFile.OpenRead(archive);
			var entry = zip.Entries.FirstOrDefault(entry => entry.Name == EncoderName) ?? throw new InvalidDataException("the archive holds no " + EncoderName);
			entry.ExtractToFile(part, true);
		}
		else
		{
			var folder = archive[..archive.IndexOf(".tar", StringComparison.Ordinal)];
			var start = new ProcessStartInfo("tar") { UseShellExecute = false };
			foreach (var argument in new[] { "-xJf", archive, "-C", Folder, Path.GetFileName(folder) + "/bin/" + EncoderName })
				start.ArgumentList.Add(argument);
			using var tar = Process.Start(start) ?? throw new InvalidDataException("tar is missing");
			await tar.WaitForExitAsync().ConfigureAwait(false);
			if (tar.ExitCode != 0)
				throw new InvalidDataException("tar could not unpack the archive");
			File.Move(Path.Combine(folder, "bin", EncoderName), part, true);
			Directory.Delete(folder, true);
			File.SetUnixFileMode(part, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
		}
		File.Move(part, target, true);
	}

	private static async Task DownloadAsync(string url, string target, string hash, string label, IProgress<string>? progress)
	{
		Directory.CreateDirectory(Folder);
		var part = target + ".part";
		try
		{
			using (var response = await Web.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false))
			{
				response.EnsureSuccessStatusCode();
				var size = response.Content.Headers.ContentLength ?? 0;
				await using var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
				await using var file = File.Create(part);
				using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
				var chunk = new byte[1 << 17];
				long done = 0;
				int read;
				while ((read = await body.ReadAsync(chunk).AsTask().WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false)) > 0)
				{
					sum.AppendData(chunk, 0, read);
					await file.WriteAsync(chunk.AsMemory(0, read)).ConfigureAwait(false);
					done += read;
					progress?.Report("Downloading " + label + "... " + (done >> 20) + (size > 0 ? " of " + (size >> 20) : "") + " MB");
				}
				if (!Convert.ToHexString(sum.GetHashAndReset()).Equals(hash, StringComparison.OrdinalIgnoreCase))
					throw new InvalidDataException(label + " did not arrive intact");
			}
			File.Move(part, target, true);
		}
		catch (TimeoutException failure)
		{
			throw new IOException("the server stopped answering", failure);
		}
		finally
		{
			File.Delete(part);
		}
	}
}
