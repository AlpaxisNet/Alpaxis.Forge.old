using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Alpaxis.Forge.UI.App;

namespace Alpaxis.Forge.Desktop;

/// <summary>Finds, verifies and installs the newest release from the signed update.json that CI publishes with it.</summary>
internal static class Updater
{
	private const string Releases = "https://github.com/AlpaxisNet/Alpaxis.Forge/releases/";

	private const string PublicKey = "-----BEGIN PUBLIC KEY-----\nMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEGdgaGiS8tx4CpwWFAiMXWC/JIsA4\nu9CZFrALkv3TeyCRbVrcxyoqnuTxKzF7svAVoO6BHKvQRNpmjSHHC8m09g==\n-----END PUBLIC KEY-----";

	private const string AfterUpdate = "--after-update";

	private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromMinutes(10) };

	/// <summary>The key of this system's build in update.json; empty where no build is published.</summary>
	public static string Platform => RuntimeInformation.ProcessArchitecture != Architecture.X64 ? "" : OperatingSystem.IsWindows() ? "windows-x64" : OperatingSystem.IsLinux() ? "linux-x64" : "";

	/// <summary>Whether this process is the standalone program with a published build, and not a host such as Remote Control running the plugin.</summary>
	public static bool Available => Platform != "" && Environment.ProcessPath is { } program && Path.GetFileNameWithoutExtension(program) == "AlpaxisForge";

	private static string Current => typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

	/// <summary>A published release's build for this system.</summary>
	public sealed record Release(string Version, IReadOnlyList<string> Notes, string Name, long Size, string Sha256, byte[] Signature);

	/// <summary>The newest release when it is newer than this program; null otherwise. A failure is thrown.</summary>
	public static async Task<Release?> LatestAsync()
	{
		byte[] manifest;
		try
		{
			using var response = await Web.GetAsync(Releases + "latest/download/update.json").ConfigureAwait(false);
			if (response.StatusCode == HttpStatusCode.NotFound)
				return null;
			if (response.StatusCode != HttpStatusCode.OK)
				throw new InvalidOperationException("update.json: HTTP " + (int)response.StatusCode);
			manifest = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
		}
		catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
		{
			throw new InvalidOperationException(failure.Message, failure);
		}
		try
		{
			using var json = JsonDocument.Parse(manifest);
			var root = json.RootElement;
			var version = root.GetProperty("version").GetString() ?? "";
			if (!ForgeEditor.IsNewerVersion(version, Current))
				return null;
			if (!root.GetProperty("files").TryGetProperty(Platform, out var file))
				throw new InvalidOperationException("version " + version + " has no build for this system");
			var notes = new List<string>();
			if (root.TryGetProperty("notes", out var list))
				foreach (var note in list.EnumerateArray())
					notes.Add(note.GetString() ?? "");
			var name = file.GetProperty("name").GetString() ?? "";
			if (name == "" || Path.GetFileName(name) != name)
				throw new InvalidOperationException("update.json names no valid file");
			return new Release(version, notes, name, file.GetProperty("size").GetInt64(), file.GetProperty("sha256").GetString() ?? "", Convert.FromBase64String(file.GetProperty("signature").GetString() ?? ""));
		}
		catch (Exception failure) when (failure is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
		{
			throw new InvalidOperationException("update.json: " + failure.Message, failure);
		}
	}

	/// <summary>Downloads the release, checks its size, digest and signature, puts it in place of this program and starts it; the caller then closes.</summary>
	public static async Task InstallAsync(Release release)
	{
		if (!Available)
			throw new InvalidOperationException("this build cannot update itself");
		var program = Environment.ProcessPath!;
		var staged = program + ".new";
		var old = program + ".old";
		try
		{
			using var response = await Web.GetAsync(Releases + "download/v" + release.Version + "/" + release.Name, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
			if (response.StatusCode != HttpStatusCode.OK)
				throw new InvalidOperationException(release.Name + ": HTTP " + (int)response.StatusCode);
			await using var file = File.Create(staged);
			await response.Content.CopyToAsync(file).ConfigureAwait(false);
		}
		catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
		{
			File.Delete(staged);
			throw new InvalidOperationException(failure.Message, failure);
		}
		byte[] digest;
		await using (var file = File.OpenRead(staged))
			digest = await SHA256.HashDataAsync(file).ConfigureAwait(false);
		using var key = ECDsa.Create();
		key.ImportFromPem(PublicKey);
		var signed = Encoding.UTF8.GetBytes(release.Version + "\n" + release.Name + "\n" + release.Sha256);
		if (new FileInfo(staged).Length != release.Size || !string.Equals(Convert.ToHexStringLower(digest), release.Sha256, StringComparison.Ordinal) || !key.VerifyData(signed, release.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
		{
			File.Delete(staged);
			throw new InvalidOperationException("the download does not match its signed update.json");
		}
		if (!OperatingSystem.IsWindows())
			File.SetUnixFileMode(staged, File.GetUnixFileMode(program));
		File.Delete(old);
		File.Move(program, old);
		try
		{
			File.Move(staged, program);
		}
		catch (IOException)
		{
			File.Move(old, program);
			throw;
		}
		var start = new ProcessStartInfo(program) { UseShellExecute = false };
		start.ArgumentList.Add(AfterUpdate);
		start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
		Process.Start(start)?.Dispose();
	}

	/// <summary>After an update, waits for the previous program to exit and removes it; returns the arguments without the update's own.</summary>
	public static string[] FinishPrevious(string[] args)
	{
		var at = Array.IndexOf(args, AfterUpdate);
		if (at < 0 || at + 1 >= args.Length)
			return args;
		if (int.TryParse(args[at + 1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
		{
			try
			{
				using var previous = Process.GetProcessById(id);
				previous.WaitForExit(TimeSpan.FromSeconds(15));
			}
			catch (ArgumentException)
			{
			}
		}
		try
		{
			if (Environment.ProcessPath is { } program)
				File.Delete(program + ".old");
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
		}
		return [.. args[..at], .. args[(at + 2)..]];
	}
}
