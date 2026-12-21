using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Mcp;

/// <summary>Configures an <see cref="McpServer"/>.</summary>
public sealed class McpOptions
{
	/// <summary>The name that identifies the server to MCP clients.</summary>
	public string Name { get; set; } = "forge";

	/// <summary>The title that identifies the server to MCP clients.</summary>
	public string Title { get; set; } = "Alpaxis Forge";

	/// <summary>The version that identifies the server to MCP clients.</summary>
	public string Version { get; set; } = "";

	/// <summary>The folder that holds mcp.json and the endpoint file; empty means <see cref="McpConfig.ConfigDir"/>.</summary>
	public string ConfigDir { get; set; } = "";

	/// <summary>Delivers an event to the frontend; <see cref="McpRegistry.Emit(string, object)"/> fits.</summary>
	public Action<string, object>? Emit { get; set; }

	/// <summary>Receives diagnostics.</summary>
	public Action<string>? Log { get; set; }

	/// <summary>Bounds a relayed request unless the tool sets its own; two minutes when not set.</summary>
	public TimeSpan CallTimeout { get; set; }

	/// <summary>How long a request waits for the frontend to register; twenty seconds when not set.</summary>
	public TimeSpan ReadyTimeout { get; set; }
}

/// <summary>The server's state, as the settings dialog shows it.</summary>
public sealed class McpStatus
{
	/// <summary>Whether the server is switched on.</summary>
	public bool Enabled { get; init; }

	/// <summary>Whether it is listening.</summary>
	public bool Running { get; init; }

	/// <summary>The configured port.</summary>
	public int Port { get; init; }

	/// <summary>The port it is bound to.</summary>
	public int ActivePort { get; init; }

	/// <summary>The address of the endpoint while it runs.</summary>
	public string Url { get; init; } = "";

	/// <summary>The bearer token.</summary>
	public string Token { get; init; } = "";

	/// <summary>Whether a frontend has registered its tools.</summary>
	public bool FrontendReady { get; init; }

	/// <summary>How many tools the frontend offers.</summary>
	public int Tools { get; init; }

	/// <summary>The last client that connected.</summary>
	public string Client { get; init; } = "";

	/// <summary>Why the server is not running, when it should.</summary>
	public string Error { get; init; } = "";

	/// <summary>The state of the bridge to Remote Control.</summary>
	public McpRemoteStatus RemoteControl { get; init; } = new();
}

/// <summary>The MCP server: Streamable HTTP on a loopback port, relaying tool calls, resource reads and prompt requests to the frontend. It knows nothing about individual tools.</summary>
public sealed partial class McpServer
{
	/// <summary>The name of the event emitted to the frontend when the status changes.</summary>
	public const string StatusEvent = "mcp:status";

	/// <summary>The name of the event that delivers a relayed request to the frontend.</summary>
	public const string RequestEvent = "mcp:request";

	/// <summary>The name of the event that tells the frontend a relayed request was given up on.</summary>
	public const string CancelEvent = "mcp:cancel";

	private readonly McpOptions _options;
	private readonly Action<string, object> _emit;
	private readonly McpBridge _bridge;
	private readonly object _gate = new();
	private readonly object _subscribersGate = new();
	private readonly HashSet<Channel<string>> _subscribers = [];
	private McpConfig _saved = McpConfig.Default();
	private McpConfig _config = McpConfig.Default();
	private Listener? _listener;
	private int _activePort;
	private string _lastError = "";
	private string _lastClient = "";

	/// <summary>Creates a server. It does not listen until <see cref="Start"/> is called.</summary>
	/// <param name="options">The options.</param>
	public McpServer(McpOptions options)
	{
		_options = new McpOptions
		{
			Name = options.Name == "" ? "forge" : options.Name,
			Title = options.Title == "" ? "Alpaxis Forge" : options.Title,
			Version = options.Version,
			ConfigDir = options.ConfigDir == "" ? McpConfig.ConfigDir() : options.ConfigDir,
			Emit = options.Emit ?? ((_, _) => { }),
			Log = options.Log ?? (_ => { }),
			CallTimeout = options.CallTimeout <= TimeSpan.Zero ? TimeSpan.FromMinutes(2) : options.CallTimeout,
			ReadyTimeout = options.ReadyTimeout <= TimeSpan.Zero ? TimeSpan.FromSeconds(20) : options.ReadyTimeout,
		};
		_emit = _options.Emit!;
		_bridge = new McpBridge(_emit);
		_remoteLog = new RemoteLog(_options.ConfigDir);
	}

	/// <summary>The folder that holds the configuration.</summary>
	public string ConfigDir => _options.ConfigDir;

	/// <summary>Loads the configuration and begins listening when the server is enabled.</summary>
	public void Start()
	{
		lock (_gate)
		{
			var saved = McpConfig.Load(_options.ConfigDir);
			var config = saved.WithEnvironment();
			if (config.Enabled && config.Token == "")
			{
				config.Token = McpConfig.NewToken();
				if (config.Token == "")
					throw new InvalidOperationException("could not generate an MCP token");
				saved.Token = config.Token;
				saved.Save(_options.ConfigDir);
			}
			_saved = saved;
			_config = config;
			ApplyRemoteLocked();
			ListenLocked();
		}
	}

	/// <summary>Closes the listener and fails requests still waiting on the frontend.</summary>
	public void Stop()
	{
		McpUpstream? remote;
		lock (_gate)
		{
			CloseLocked();
			remote = _remote;
			_remote = null;
		}
		remote?.Close();
		_bridge.Shutdown();
	}

	/// <summary>The configuration as it is stored, without the environment's overrides.</summary>
	public McpConfig Config()
	{
		lock (_gate)
			return _saved.Clone();
	}

	/// <summary>Saves a new configuration and applies it. The listener is restarted only when its own settings changed, so changing the Remote Control bridge does not cut off the agents that are connected.</summary>
	/// <param name="config">The configuration.</param>
	/// <param name="problem">The reason the configuration was not saved or the server could not listen; empty when all went well.</param>
	/// <returns>The status afterwards.</returns>
	public McpStatus Configure(McpConfig config, out string problem)
	{
		config = config.Normalized();
		var problems = new List<string>();
		if (config.Enabled && config.Token == "")
		{
			config.Token = McpConfig.NewToken();
			if (config.Token == "")
			{
				problem = "could not generate an MCP token";
				return Status();
			}
		}
		bool remoteChanged;
		lock (_gate)
		{
			try
			{
				config.Save(_options.ConfigDir);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
			{
				problems.Add(failure.Message);
			}
			_saved = config;
			var before = _config;
			_config = config.WithEnvironment();
			if (_config.Enabled != before.Enabled || _config.Port != before.Port || _config.Token != before.Token || (_config.Enabled && _listener is null))
			{
				CloseLocked();
				try
				{
					ListenLocked();
				}
				catch (InvalidOperationException failure)
				{
					problems.Add(failure.Message);
				}
			}
			ApplyRemoteLocked();
			remoteChanged = _config.RemoteControl.Enabled != before.RemoteControl.Enabled || _config.RemoteControl.Command != before.RemoteControl.Command;
		}
		if (remoteChanged)
			Broadcast("notifications/tools/list_changed");
		var status = Status();
		_emit(StatusEvent, status);
		problem = string.Join("\n", problems);
		return status;
	}

	/// <summary>Returns the current server state.</summary>
	public McpStatus Status()
	{
		var manifest = _bridge.Current;
		var remote = RemoteStatus(false);
		lock (_gate)
		{
			var running = _listener is not null;
			return new McpStatus
			{
				Enabled = _config.Enabled,
				Running = running,
				Port = _config.Port,
				ActivePort = _activePort,
				Token = _config.Token,
				FrontendReady = manifest is not null,
				Client = _lastClient,
				Error = _lastError,
				RemoteControl = remote,
				Tools = manifest?.Tools.Count ?? 0,
				Url = running ? EndpointUrl(_activePort) : "",
			};
		}
	}

	/// <summary>Records the frontend's manifest of tools, resources and prompts. The client identifies the page instance, so answers from a stale one are ignored.</summary>
	/// <param name="client">The frontend instance.</param>
	/// <param name="manifestJson">The manifest as JSON text.</param>
	public void RegisterFrontend(string client, string manifestJson)
	{
		_bridge.Register(client, manifestJson);
		foreach (var method in new[] { "notifications/tools/list_changed", "notifications/resources/list_changed", "notifications/prompts/list_changed" })
			Broadcast(method);
	}

	/// <summary>Delivers the frontend's answer to a relayed request: a JSON object holding "result" or "error".</summary>
	/// <param name="id">The request id from the request event.</param>
	/// <param name="payload">The answer as JSON text.</param>
	public void Resolve(string id, string payload)
	{
		JsonNode? parsed;
		try
		{
			parsed = JsonNode.Parse(payload);
		}
		catch (JsonException failure)
		{
			parsed = new JsonObject { ["error"] = new RpcError(Rpc.InternalError, "Forge returned an unreadable answer: " + failure.Message).ToJson() };
		}
		_bridge.Resolve(id, parsed);
	}

	internal void Resolve(string id, JsonNode answer) => _bridge.Resolve(id, answer);

	/// <summary>The address of the endpoint on a port.</summary>
	public static string EndpointUrl(int port) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/mcp");

	private void ListenLocked()
	{
		_lastError = "";
		_activePort = 0;
		if (!_config.Enabled)
			return;
		TcpListener? tcp = null;
		Exception? failure = null;
		for (var offset = 0; offset < McpConfig.PortFallbacks; offset++)
		{
			var port = _config.Port + offset;
			if (port > 65535)
				break;
			try
			{
				var candidate = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
				candidate.Start();
				tcp = candidate;
				break;
			}
			catch (SocketException error)
			{
				failure = error;
			}
		}
		if (tcp is null)
		{
			_lastError = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"could not listen on port {_config.Port}: {failure?.Message}");
			_options.Log!("mcp: " + _lastError);
			throw new InvalidOperationException(_lastError);
		}
		_activePort = ((IPEndPoint)tcp.LocalEndpoint).Port;
		_listener = new Listener(this, tcp);
		McpConfig.WriteEndpoint(_options.ConfigDir, new McpEndpoint { Url = EndpointUrl(_activePort), Port = _activePort, Pid = Environment.ProcessId });
		_options.Log!("mcp: listening on " + EndpointUrl(_activePort));
	}

	private void CloseLocked()
	{
		if (_listener is null)
			return;
		// Open event streams never go idle, and the port has to be free again before a reconfigured listener binds it.
		_listener.Close();
		_listener = null;
		_activePort = 0;
		McpConfig.RemoveEndpoint(_options.ConfigDir, Environment.ProcessId);
	}

	private McpConfig CurrentConfig()
	{
		lock (_gate)
			return _config;
	}

	private void NoteClient(string name, string version)
	{
		var label = name;
		if (label != "" && version != "")
			label += " " + version;
		lock (_gate)
			_lastClient = label;
		_emit(StatusEvent, Status());
	}

	/// <summary>Registers a channel that receives server-to-client notifications.</summary>
	private (Channel<string> Messages, Action Unsubscribe) Subscribe()
	{
		var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropWrite });
		lock (_subscribersGate)
			_subscribers.Add(channel);
		return (channel, () =>
		{
			lock (_subscribersGate)
				_subscribers.Remove(channel);
		});
	}

	/// <summary>Sends a parameterless notification to every open event stream.</summary>
	private void Broadcast(string method)
	{
		var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method }.ToWireString();
		lock (_subscribersGate)
		{
			foreach (var channel in _subscribers)
				channel.Writer.TryWrite(message);
		}
	}
}
