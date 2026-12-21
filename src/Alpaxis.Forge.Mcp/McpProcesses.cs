using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Alpaxis.Forge.Mcp;

/// <summary>The parts that differ between operating systems: finding a running program, starting a helper without a console window, and starting a copy of this program that outlives its starter.</summary>
internal static class McpProcesses
{
	/// <summary>The path of a running program of this user whose executable has the given name (without extension); empty when there is none. Implemented on Linux and Windows.</summary>
	public static string RunningExecutable(string name)
	{
		if (OperatingSystem.IsLinux())
			return RunningOnLinux(name);
		if (OperatingSystem.IsWindows())
			return RunningOnWindows(name);
		return "";
	}

	private static string RunningOnLinux(string name)
	{
		string[] entries;
		try
		{
			entries = Directory.GetDirectories("/proc");
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			return "";
		}
		var self = Environment.ProcessId;
		foreach (var entry in entries)
		{
			if (!int.TryParse(Path.GetFileName(entry), NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid == self)
				continue;
			string? executable;
			try
			{
				// The link cannot be read for another user's processes, which is the filter wanted here.
				executable = new FileInfo(Path.Combine(entry, "exe")).LinkTarget;
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				continue;
			}
			if (executable is null || !string.Equals(Path.GetFileName(executable), name, StringComparison.OrdinalIgnoreCase))
				continue;
			if (File.Exists(executable))
				return executable;
		}
		return "";
	}

	private static string RunningOnWindows(string name)
	{
		var self = Environment.ProcessId;
		Process[] candidates;
		try
		{
			candidates = Process.GetProcessesByName(name);
		}
		catch (Exception failure) when (failure is InvalidOperationException or Win32Exception or PlatformNotSupportedException)
		{
			return "";
		}
		foreach (var candidate in candidates)
		{
			using (candidate)
			{
				if (candidate.Id == self)
					continue;
				try
				{
					if (candidate.MainModule?.FileName is { Length: > 0 } path)
						return path;
				}
				catch (Exception failure) when (failure is InvalidOperationException or Win32Exception or NotSupportedException)
				{
				}
			}
		}
		return "";
	}

	/// <summary>Describes how to start a helper whose input and output this program reads, without a console window.</summary>
	public static ProcessStartInfo Helper(string command, System.Collections.Generic.IEnumerable<string> arguments)
	{
		var info = new ProcessStartInfo(command)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		foreach (var argument in arguments)
			info.ArgumentList.Add(argument);
		return info;
	}

	/// <summary>Starts another copy of the running executable, detached from this process, so the stdio bridge can bring up the program it talks to.</summary>
	public static void LaunchSelf()
	{
		var executable = Environment.ProcessPath ?? throw new InvalidOperationException("the path of the running program is not known");
		ProcessStartInfo info;
		if (OperatingSystem.IsWindows())
		{
			// A shell start gives the copy no handle of the bridge's input or output.
			info = new ProcessStartInfo(executable) { UseShellExecute = true };
		}
		else
		{
			// A new session keeps the copy off the bridge's terminal, and the redirections off its pipes.
			info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
			info.ArgumentList.Add("-c");
			info.ArgumentList.Add("if command -v setsid >/dev/null 2>&1; then setsid \"$0\" </dev/null >/dev/null 2>&1 & else \"$0\" </dev/null >/dev/null 2>&1 & fi");
			info.ArgumentList.Add(executable);
		}
		using var started = Process.Start(info);
	}
}
