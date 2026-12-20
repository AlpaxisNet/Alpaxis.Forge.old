using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Mcp;

/// <summary>The state of the bridge to Remote Control, as the settings dialog and the tools see it.</summary>
public sealed class McpRemoteStatus
{
	/// <summary>Whether the bridge is on.</summary>
	public bool Enabled { get; init; }

	/// <summary>Whether Remote Control answered.</summary>
	public bool Connected { get; init; }

	/// <summary>Whether a call is waiting for Remote Control.</summary>
	public bool Busy { get; init; }

	/// <summary>The configured executable.</summary>
	public string Command { get; init; } = "";

	/// <summary>The executable that was found.</summary>
	public string Resolved { get; init; } = "";

	/// <summary>The tools Remote Control offers.</summary>
	public IReadOnlyList<string> Tools { get; init; } = [];

	/// <summary>Why it cannot be reached.</summary>
	public string Error { get; init; } = "";
}

/// <summary>One call forwarded to Remote Control, as it is emitted to the frontend.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="Time">When it started, in milliseconds since the Unix epoch.</param>
/// <param name="Running">Whether it is still running.</param>
/// <param name="Ok">Whether it succeeded.</param>
/// <param name="Millis">How long it took.</param>
/// <param name="Error">What went wrong.</param>
internal sealed record McpRemoteActivity(string Tool, long Time, bool Running, bool Ok, long Millis, string Error);

/// <summary>Helpers over the tool definitions Remote Control lists.</summary>
internal static class McpServerTools
{
	/// <summary>The name of a tool definition.</summary>
	public static string Name(JsonNode? tool) => tool is JsonObject obj ? Rpc.Str(obj["name"]) : "";
}

public sealed partial class McpServer
{
	/// <summary>The name of every tool Remote Control offers starts with this.</summary>
	public const string RemoteToolPrefix = "rc_";

	/// <summary>The name of the event emitted to the frontend for each call forwarded to Remote Control.</summary>
	public const string RemoteActivityEvent = "mcp:activity";

	private const string RemoteControlName = "RemoteControl";
	private const string RemoteLogName = "remote-control.log";
	private const long RemoteLogLimit = 1 << 20;

	private readonly RemoteLog _remoteLog;
	private McpUpstream? _remote;
	private string _remoteCommandText = "";

	/// <summary>Replaces how the Remote Control executable is found; for checking the bridge with another program.</summary>
	internal Func<string, UpstreamCommand>? RemoteCommand { get; set; }

	private static UpstreamCommand RemoteControlCommand(string configured) => new()
	{
		Label = "Remote Control",
		Resolve = () => (FindRemoteControl(configured), ["--mcp"]),
		Explain = ExplainRemoteControlExit,
	};

	/// <summary>Returns the Remote Control executable: the configured one, else the one that is running (so the bridge matches its version), else one on the search path.</summary>
	private static string FindRemoteControl(string configured)
	{
		configured = configured.Trim();
		if (configured != "")
		{
			if (CheckRemoteControlPath(configured) is { Length: > 0 } problem)
				throw new InvalidOperationException(problem);
			return configured;
		}
		var running = McpProcesses.RunningExecutable(RemoteControlName);
		if (running != "")
			return running;
		if (OnSearchPath(RemoteControlName) is { } found)
			return found;
		throw new InvalidOperationException("Remote Control was not found: start Remote Control, or set the path of its executable in Forge's MCP settings");
	}

	private static string? OnSearchPath(string name)
	{
		var extensions = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd", ".bat" } : new[] { "" };
		foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
		{
			foreach (var extension in extensions)
			{
				try
				{
					var candidate = Path.Combine(folder, name + extension);
					if (File.Exists(candidate))
						return candidate;
				}
				catch (ArgumentException)
				{
				}
			}
		}
		return null;
	}

	/// <summary>Reports why a path cannot be used as the Remote Control executable; empty when it can. An empty path is fine: it means the executable is looked for.</summary>
	/// <param name="path">The path.</param>
	public static string CheckRemoteControlPath(string path)
	{
		path = path.Trim();
		if (path == "")
			return "";
		if (!Path.IsPathRooted(path))
			return "give the full path of the Remote Control executable, not \"" + path + "\"";
		var name = Path.GetFileName(path);
		if (!string.Equals(Path.GetFileNameWithoutExtension(name), RemoteControlName, StringComparison.OrdinalIgnoreCase))
			return path + " is not the Remote Control executable (it is named " + name + ")";
		if (!File.Exists(path))
			return "there is no Remote Control executable at " + path;
		return "";
	}

	/// <summary>Turns the exit codes of "RemoteControl --mcp" into advice.</summary>
	private static string ExplainRemoteControlExit(int code, string stderr)
	{
		switch (code)
		{
			case 2:
				return "Remote Control's MCP integration is turned off: tick \"Enable local MCP integration\" in Remote Control under Options > MCP";
			case 3:
				return "no running Remote Control answered: start Remote Control and tick \"Enable local MCP integration\" under Options > MCP";
			case 0 or -1:
				return "";
		}
		if (stderr != "")
			return "Remote Control could not be reached: " + LastLine(stderr);
		return "Remote Control could not be reached (exit code " + code.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
	}

	private static string LastLine(string text)
	{
		var lines = text.Trim().Split('\n');
		return lines[^1].Trim();
	}

	/// <summary>Records what was sent to Remote Control. Remote Control's own audit log has no way to tell that a request came through Forge, so Forge keeps its own.</summary>
	private sealed class RemoteLog(string dir)
	{
		private static readonly string[] TargetKeys = ["server", "from", "path", "folder", "newName", "localFolder", "files", "levels", "kind", "name", "id", "dryRun", "force"];
		private readonly object _gate = new();

		public void Write(string tool, JsonNode? arguments, string outcome, TimeSpan took)
		{
			if (dir == "")
				return;
			var target = new JsonObject();
			if (arguments is JsonObject all)
			{
				foreach (var key in TargetKeys)
				{
					if (all[key] is { } value && value.ToWireString().Length <= 2048)
						target[key] = value.DeepClone();
				}
			}
			var entry = new JsonObject
			{
				["time"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
				["tool"] = tool,
			};
			if (target.Count > 0)
				entry["target"] = target;
			entry["bytes"] = Encoding.UTF8.GetByteCount((arguments ?? new JsonObject()).ToWireString());
			entry["outcome"] = outcome;
			entry["ms"] = (long)took.TotalMilliseconds;
			var line = entry.ToWireString() + "\n";
			lock (_gate)
			{
				try
				{
					var path = Path.Combine(dir, RemoteLogName);
					if (File.Exists(path) && new FileInfo(path).Length > RemoteLogLimit)
						File.Move(path, path + ".1", true);
					Directory.CreateDirectory(dir);
					var existed = File.Exists(path);
					File.AppendAllText(path, line);
					if (!existed)
						McpConfig.RestrictToOwner(path);
				}
				catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
				{
				}
			}
		}
	}

	/// <summary>The Remote Control client, or null while the bridge is off.</summary>
	private McpUpstream? Remote()
	{
		lock (_gate)
			return _remote;
	}

	/// <summary>Starts or stops the Remote Control client to match the configuration.</summary>
	private void ApplyRemoteLocked()
	{
		var want = _config.RemoteControl;
		if (_remote is not null && (!want.Enabled || want.Command != _remoteCommandText))
		{
			var old = _remote;
			_ = Task.Run(old.Close);
			_remote = null;
		}
		if (want.Enabled && _remote is null)
		{
			_remoteCommandText = want.Command;
			var command = (RemoteCommand ?? RemoteControlCommand)(want.Command);
			_remote = new McpUpstream(command, _options.Version, tools =>
			{
				if (tools)
					Broadcast("notifications/tools/list_changed");
				_emit(StatusEvent, Status());
			});
		}
	}

	/// <summary>Reports the state of the Remote Control bridge. With refresh set it asks Remote Control for its tools again first, which also starts the connection.</summary>
	/// <param name="refresh">Whether to ask again.</param>
	public McpRemoteStatus RemoteStatus(bool refresh)
	{
		var config = CurrentConfig().RemoteControl;
		var remote = Remote();
		if (remote is null)
			return new McpRemoteStatus { Enabled = config.Enabled, Command = config.Command };
		if (refresh)
			remote.RefreshAsync().GetAwaiter().GetResult();
		var state = remote.State();
		return new McpRemoteStatus { Enabled = config.Enabled, Command = config.Command, Connected = state.Connected, Busy = state.Busy, Resolved = state.Resolved, Error = state.Error, Tools = state.Tools ?? [] };
	}

	/// <summary>Reports the state of the Remote Control bridge after asking Remote Control for its tools again; it does not block the calling thread.</summary>
	/// <param name="refresh">Whether to ask again.</param>
	public async Task<McpRemoteStatus> RemoteStatusAsync(bool refresh)
	{
		if (refresh && Remote() is { } remote)
			await remote.RefreshAsync().ConfigureAwait(false);
		return RemoteStatus(false);
	}

	/// <summary>Remote Control's tools that do not clash with one of the server's own.</summary>
	private async Task<List<JsonObject>> RemoteToolsAsync(CancellationToken ct, HashSet<string> own)
	{
		var remote = Remote();
		if (remote is null)
			return [];
		return (await remote.ListedAsync(ct).ConfigureAwait(false)).Where(tool => !own.Contains(McpServerTools.Name(tool))).ToList();
	}

	/// <summary>The definition Remote Control gave for one of its tools, as JSON text; empty when it lists no tool of that name.</summary>
	/// <param name="name">The tool name.</param>
	public string RemoteTool(string name)
	{
		var remote = Remote();
		if (remote is null)
			return "";
		foreach (var tool in remote.ToolsSnapshot())
		{
			if (McpServerTools.Name(tool) == name)
				return tool.ToWireString();
		}
		return "";
	}

	/// <summary>Runs one of Remote Control's tools and returns its answer unchanged.</summary>
	private async Task<RpcOutcome> CallRemoteAsync(string name, JsonNode? arguments, CancellationToken ct)
	{
		var remote = Remote();
		if (remote is null)
			return RpcOutcome.Fail(Rpc.InvalidParams, "the Remote Control bridge is turned off: it is turned on in Forge under MCP > Remote Control");
		var started = DateTimeOffset.UtcNow;
		_emit(RemoteActivityEvent, new McpRemoteActivity(name, started.ToUnixTimeMilliseconds(), true, false, 0, ""));
		var outcome = await remote.CallAsync(ct, name, arguments).ConfigureAwait(false);
		var took = DateTimeOffset.UtcNow - started;
		string text = "ok";
		var problem = "";
		if (outcome.Error is { } error)
		{
			// The log and the activity list hold what happened, not what was sent: a long message may quote contents.
			problem = FirstRunes(error.Message, 300);
			text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"error {error.Code}: {problem}");
		}
		else if (outcome.Result is JsonObject answer && answer["isError"] is JsonValue flag && flag.TryGetValue<bool>(out var failed) && failed)
		{
			problem = "the tool reported a failure";
			if (answer["content"] is JsonArray { Count: > 0 } content && content[0] is JsonObject first)
				problem = FirstRunes(Rpc.Str(first["text"]), 300);
			text = "failed: " + problem;
		}
		_remoteLog.Write(name, arguments, text, took);
		_emit(RemoteActivityEvent, new McpRemoteActivity(name, started.ToUnixTimeMilliseconds(), false, problem == "", (long)took.TotalMilliseconds, problem));
		return outcome;
	}

	private static string FirstRunes(string text, int limit)
	{
		var runes = text.EnumerateRunes().ToList();
		if (runes.Count <= limit)
			return text;
		var builder = new StringBuilder();
		foreach (var rune in runes.Take(limit))
			builder.Append(rune.ToString());
		return builder.Append("...").ToString();
	}

	/// <summary>Runs one of Remote Control's tools for the frontend: the answer is a JSON object holding either "result" or "error", as on the wire.</summary>
	/// <param name="name">The tool.</param>
	/// <param name="arguments">The arguments as JSON text.</param>
	/// <param name="ct">Cancels the wait.</param>
	public async Task<string> RemoteCallJsonAsync(string name, string arguments, CancellationToken ct)
	{
		JsonNode? parsed;
		try
		{
			parsed = arguments.Trim() == "" ? null : JsonNode.Parse(arguments);
		}
		catch (JsonException failure)
		{
			return new JsonObject { ["error"] = new RpcError(Rpc.InvalidParams, "the arguments are not valid JSON: " + failure.Message).ToJson() }.ToWireString();
		}
		var outcome = await CallRemoteAsync(name, parsed, ct).ConfigureAwait(false);
		var answer = outcome.Error is { } error ? new JsonObject { ["error"] = error.ToJson() } : new JsonObject { ["result"] = outcome.Result?.DeepClone() };
		return answer.ToWireString();
	}
}
