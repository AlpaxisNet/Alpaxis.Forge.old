using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace Alpaxis.Forge.Mcp;

/// <summary>Says whether Remote Control's tools are offered and where its executable is.</summary>
public sealed class McpRemoteControlConfig
{
	/// <summary>Whether the bridge to Remote Control is on.</summary>
	public bool Enabled { get; set; }

	/// <summary>The path of the Remote Control executable; empty means the running one, or the one on the search path.</summary>
	public string Command { get; set; } = "";
}

/// <summary>The user's MCP server configuration, stored in the config folder as mcp.json.</summary>
public sealed class McpConfig
{
	/// <summary>The loopback port the server listens on unless configured otherwise.</summary>
	public const int DefaultPort = 47848;

	/// <summary>How many ports above the configured one are tried when it is taken.</summary>
	internal const int PortFallbacks = 10;

	private const string ConfigFileName = "mcp.json";
	private const string EndpointFileName = "mcp-endpoint.json";

	/// <summary>Whether the server runs.</summary>
	public bool Enabled { get; set; }

	/// <summary>The port.</summary>
	public int Port { get; set; }

	/// <summary>The bearer token every client has to present.</summary>
	public string Token { get; set; } = "";

	/// <summary>The bridge to Remote Control.</summary>
	public McpRemoteControlConfig RemoteControl { get; set; } = new();

	/// <summary>The configuration used when no config file exists.</summary>
	public static McpConfig Default() => new() { Enabled = true, Port = DefaultPort };

	/// <summary>A copy that can be changed without touching this one.</summary>
	public McpConfig Clone() => new() { Enabled = Enabled, Port = Port, Token = Token, RemoteControl = new McpRemoteControlConfig { Enabled = RemoteControl.Enabled, Command = RemoteControl.Command } };

	/// <summary>Returns a random token for the bearer authorization; empty when none can be made.</summary>
	public static string NewToken()
	{
		try
		{
			return Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
		}
		catch (CryptographicException)
		{
			return "";
		}
	}

	/// <summary>The per-user folder: <c>%APPDATA%\Alpaxis\Forge</c> on Windows, otherwise <c>~/.alpaxis/Forge</c>.</summary>
	public static string ConfigDir() => UserFolder.Value;

	private static readonly Lazy<string> UserFolder = new(() => MoveLegacyFolder(LegacyConfigDir(), OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Alpaxis", "Forge") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".alpaxis", "Forge")));

	private static string LegacyConfigDir()
	{
		var baseFolder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
		if (baseFolder == "")
			baseFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
		return Path.Combine(baseFolder, "AlpaxisForge");
	}

	/// <summary>Moves the earlier settings folder to the current one when only the earlier one exists; returns the folder to use.</summary>
	public static string MoveLegacyFolder(string legacy, string current)
	{
		if (Directory.Exists(current) || !Directory.Exists(legacy))
			return current;
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(current)!);
			try
			{
				Directory.Move(legacy, current);
			}
			catch (IOException)
			{
				CopyFolder(legacy, current);
				Directory.Delete(legacy, true);
			}
			return current;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return Directory.Exists(legacy) ? legacy : current;
		}
	}

	private static void CopyFolder(string from, string to)
	{
		Directory.CreateDirectory(to);
		foreach (var file in Directory.GetFiles(from))
			File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
		foreach (var folder in Directory.GetDirectories(from))
			CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
	}

	/// <summary>Reads the config from a folder, falling back to defaults for a missing or invalid file.</summary>
	public static McpConfig Load(string dir)
	{
		var config = Default();
		try
		{
			using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir, ConfigFileName)));
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
				return config;
			var loaded = Default();
			foreach (var property in root.EnumerateObject())
			{
				switch (property.Name)
				{
					case "enabled":
						loaded.Enabled = property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False ? property.Value.GetBoolean() : throw new JsonException();
						break;
					case "port":
						loaded.Port = property.Value.TryGetInt32(out var port) ? port : throw new JsonException();
						break;
					case "token":
						loaded.Token = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : throw new JsonException();
						break;
					case "remoteControl":
						if (property.Value.ValueKind != JsonValueKind.Object)
							throw new JsonException();
						foreach (var inner in property.Value.EnumerateObject())
						{
							if (inner.Name == "enabled")
								loaded.RemoteControl.Enabled = inner.Value.ValueKind is JsonValueKind.True or JsonValueKind.False ? inner.Value.GetBoolean() : throw new JsonException();
							else if (inner.Name == "command")
								loaded.RemoteControl.Command = inner.Value.ValueKind == JsonValueKind.String ? inner.Value.GetString() ?? "" : throw new JsonException();
						}
						break;
				}
			}
			return loaded.Normalized();
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
		{
			return config;
		}
	}

	/// <summary>Writes the config to a folder.</summary>
	public void Save(string dir)
	{
		Directory.CreateDirectory(dir);
		var normalized = Normalized();
		using var buffer = new MemoryStream();
		using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, IndentSize = 2, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
		{
			writer.WriteStartObject();
			writer.WriteBoolean("enabled", normalized.Enabled);
			writer.WriteNumber("port", normalized.Port);
			if (normalized.Token != "")
				writer.WriteString("token", normalized.Token);
			writer.WriteStartObject("remoteControl");
			writer.WriteBoolean("enabled", normalized.RemoteControl.Enabled);
			if (normalized.RemoteControl.Command != "")
				writer.WriteString("command", normalized.RemoteControl.Command);
			writer.WriteEndObject();
			writer.WriteEndObject();
		}
		var data = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(buffer.ToArray()) + "\n");
		var target = Path.Combine(dir, ConfigFileName);
		var temporary = Path.Combine(dir, ConfigFileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
		try
		{
			// The stdio bridge re-reads the file on every request, so it is replaced whole.
			File.WriteAllBytes(temporary, data);
			RestrictToOwner(temporary);
			// Windows does not replace a file another program has open, which the bridge does for a moment on every
			// request: try a few times, then write in place as a last resort.
			for (var attempt = 0; attempt < 5; attempt++)
			{
				try
				{
					File.Move(temporary, target, true);
					return;
				}
				catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
				{
					Thread.Sleep(20);
				}
			}
			File.WriteAllBytes(target, data);
			RestrictToOwner(target);
		}
		finally
		{
			try
			{
				File.Delete(temporary);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
			}
		}
	}

	internal static void RestrictToOwner(string path)
	{
		if (!OperatingSystem.IsWindows())
			File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
	}

	/// <summary>A copy with the port in range and the text fields trimmed.</summary>
	internal McpConfig Normalized()
	{
		var copy = Clone();
		if (copy.Port < 1 || copy.Port > 65535)
			copy.Port = DefaultPort;
		copy.Token = copy.Token.Trim();
		copy.RemoteControl.Command = copy.RemoteControl.Command.Trim();
		return copy;
	}

	/// <summary>A copy with the FORGE_MCP, FORGE_MCP_PORT and FORGE_MCP_TOKEN overrides applied.</summary>
	internal McpConfig WithEnvironment()
	{
		var copy = Clone();
		switch ((Environment.GetEnvironmentVariable("FORGE_MCP") ?? "").Trim().ToLowerInvariant())
		{
			case "0" or "false" or "off" or "no":
				copy.Enabled = false;
				break;
			case "1" or "true" or "on" or "yes":
				copy.Enabled = true;
				break;
		}
		if (int.TryParse((Environment.GetEnvironmentVariable("FORGE_MCP_PORT") ?? "").Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var port) && port >= 1 && port <= 65535)
			copy.Port = port;
		var token = (Environment.GetEnvironmentVariable("FORGE_MCP_TOKEN") ?? "").Trim();
		if (token != "")
			copy.Token = token;
		return copy;
	}

	/// <summary>Returns the endpoint recorded by a running program, if any.</summary>
	public static McpEndpoint? ReadEndpoint(string dir)
	{
		try
		{
			var endpoint = JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(dir, EndpointFileName)), McpJsonContext.Default.McpEndpoint);
			return endpoint is { Port: not 0 } ? endpoint : null;
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	internal static void WriteEndpoint(string dir, McpEndpoint endpoint)
	{
		try
		{
			Directory.CreateDirectory(dir);
			var path = Path.Combine(dir, EndpointFileName);
			File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(endpoint, McpJsonContext.Default.McpEndpoint));
			RestrictToOwner(path);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
		}
	}

	internal static void RemoveEndpoint(string dir, int pid)
	{
		if (ReadEndpoint(dir) is { } endpoint && endpoint.Pid == pid)
		{
			try
			{
				File.Delete(Path.Combine(dir, EndpointFileName));
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
			}
		}
	}
}

/// <summary>Describes the running server; it is written next to the config so the stdio bridge can find the port that was bound.</summary>
public sealed class McpEndpoint
{
	/// <summary>The address of the MCP endpoint.</summary>
	[JsonPropertyName("url")]
	public string Url { get; set; } = "";

	/// <summary>The port.</summary>
	[JsonPropertyName("port")]
	public int Port { get; set; }

	/// <summary>The process that owns it.</summary>
	[JsonPropertyName("pid")]
	public int Pid { get; set; }
}

/// <summary>The JSON shapes of the MCP files, described at build time.</summary>
[JsonSerializable(typeof(McpEndpoint))]
internal sealed partial class McpJsonContext : JsonSerializerContext
{
}
