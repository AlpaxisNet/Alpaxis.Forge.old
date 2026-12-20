using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Mcp;

/// <summary>Runs one tool. It returns a string, a <see cref="JsonNode"/>, a dictionary, a list, an <see cref="McpResult"/> or null (which answers "OK"), and throws <see cref="McpToolError"/> for an expected failure.</summary>
/// <param name="args">The validated arguments.</param>
/// <param name="ct">Cancelled when the caller gives up; a tool that cannot stop may ignore it.</param>
public delegate Task<object?> McpHandler(McpArgs args, CancellationToken ct);

/// <summary>One finished tool call.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="Time">When it started.</param>
/// <param name="Ok">Whether it succeeded.</param>
/// <param name="Ms">How long it took.</param>
/// <param name="Error">What went wrong.</param>
public sealed record McpActivity(string Tool, DateTimeOffset Time, bool Ok, long Ms, string Error);

/// <summary>Registers groups of tools; the editor offers every set it knows to its registry when the server is attached.</summary>
public interface IMcpToolSet
{
	/// <summary>Registers the handlers of the set. The names are those of the catalog, or new tools given with their definition.</summary>
	/// <param name="registry">The registry.</param>
	void Register(McpRegistry registry);
}

/// <summary>Holds the tool handlers and answers the requests the server relays to the application.</summary>
public sealed class McpRegistry
{
	private const string RegistryClient = "forge-app";
	private const int ActivityLimit = 200;

	private readonly List<JsonObject> _tools = [];
	private readonly Dictionary<string, JsonObject> _toolByName = [];
	private readonly List<JsonObject> _resources = [];
	private readonly Dictionary<string, McpHandler> _handlers = [];
	private readonly HashSet<string> _unlocked = [];
	private readonly Dictionary<string, int> _timeouts = [];
	private readonly string _instructions;
	private readonly object _gate = new();
	private readonly List<McpActivity> _activity = [];
	private readonly Channel<McpRequestEvent> _queue = Channel.CreateBounded<McpRequestEvent>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropWrite });
	private readonly HashSet<string> _cancelled = [];
	private int _busy;
	private string _runningId = "";
	private CancellationTokenSource? _running;
	private bool _serving;

	/// <summary>Loads the tool catalog.</summary>
	public McpRegistry()
	{
		using var stream = typeof(McpRegistry).Assembly.GetManifestResourceStream("catalog.json") ?? throw new InvalidOperationException("the tool catalog is missing");
		var catalog = JsonNode.Parse(stream) as JsonObject ?? throw new InvalidOperationException("the tool catalog is not an object");
		_instructions = Rpc.Str(catalog["instructions"]);
		foreach (var tool in catalog["tools"] as JsonArray ?? [])
		{
			var obj = (JsonObject)tool!.DeepClone();
			_tools.Add(obj);
			_toolByName[Rpc.Str(obj["name"])] = obj;
		}
		foreach (var resource in catalog["resources"] as JsonArray ?? [])
			_resources.Add((JsonObject)resource!.DeepClone());
		if (catalog["timeouts"] is JsonObject timeouts)
		{
			foreach (var (name, value) in timeouts)
			{
				if (value is JsonValue number && number.TryGetValue<double>(out var ms))
					_timeouts[name] = (int)ms;
			}
		}
		Unlocked("app_get_guide", (args, _) =>
		{
			if (ResourceText("forge://guide/" + args.Str("topic")) is { } text)
				return Task.FromResult<object?>(text);
			throw McpToolError.Failf("No guide \"{0}\".", args.Str("topic"));
		});
	}

	/// <summary>Runs a handler while the application's state may be touched; the editor runs it on its interface thread. Without one, handlers run on the calling thread.</summary>
	public Func<Func<Task>, Task>? Guard { get; set; }

	/// <summary>Called when the activity or the server status changed. It may be called from any thread.</summary>
	public Action? Changed { get; set; }

	/// <summary>Registers the handler of a catalog tool.</summary>
	/// <param name="name">The tool name.</param>
	/// <param name="handler">What it does.</param>
	public void Tool(string name, McpHandler handler) => _handlers[name] = handler;

	/// <summary>Registers the handler of a catalog tool that does not wait.</summary>
	/// <param name="name">The tool name.</param>
	/// <param name="handler">What it does.</param>
	public void Tool(string name, Func<McpArgs, object?> handler) => Tool(name, (args, _) => Task.FromResult(handler(args)));

	/// <summary>Registers a handler that runs without the application state held.</summary>
	/// <param name="name">The tool name.</param>
	/// <param name="handler">What it does.</param>
	public void Unlocked(string name, McpHandler handler)
	{
		_handlers[name] = handler;
		_unlocked.Add(name);
	}

	/// <summary>Registers a handler that runs without the application state held and does not wait.</summary>
	/// <param name="name">The tool name.</param>
	/// <param name="handler">What it does.</param>
	public void Unlocked(string name, Func<McpArgs, object?> handler) => Unlocked(name, (args, _) => Task.FromResult(handler(args)));

	/// <summary>Adds a tool that is not in the catalog, with its definition, and registers its handler.</summary>
	/// <param name="name">The tool name.</param>
	/// <param name="title">The title shown to people.</param>
	/// <param name="description">What the tool does, for the agent.</param>
	/// <param name="inputSchemaJson">The JSON schema of the arguments, as JSON text.</param>
	/// <param name="handler">What it does.</param>
	/// <param name="unlocked">Whether it runs without the application state held.</param>
	/// <param name="timeoutMilliseconds">How long a call may take; 0 for the default.</param>
	public void Define(string name, string title, string description, string inputSchemaJson, McpHandler handler, bool unlocked = false, int timeoutMilliseconds = 0)
	{
		var definition = new JsonObject
		{
			["name"] = name,
			["title"] = title,
			["description"] = description,
			["inputSchema"] = JsonNode.Parse(inputSchemaJson),
			["annotations"] = null,
		};
		if (_toolByName.TryGetValue(name, out var existing))
			_tools[_tools.IndexOf(existing)] = definition;
		else
			_tools.Add(definition);
		_toolByName[name] = definition;
		if (timeoutMilliseconds > 0)
			_timeouts[name] = timeoutMilliseconds;
		if (unlocked)
			Unlocked(name, handler);
		else
			Tool(name, handler);
	}

	/// <summary>Lists the catalog tools that have no handler.</summary>
	public IReadOnlyList<string> Missing() => _tools.Select(tool => Rpc.Str(tool["name"])).Where(name => !_handlers.ContainsKey(name)).ToList();

	/// <summary>Returns the latest finished calls, newest first, and the number running.</summary>
	/// <param name="limit">How many to return.</param>
	public (IReadOnlyList<McpActivity> Calls, int Busy) Recent(int limit)
	{
		lock (_gate)
		{
			var calls = new List<McpActivity>();
			for (var index = _activity.Count - 1; index >= 0 && calls.Count < limit; index--)
				calls.Add(_activity[index]);
			return (calls, _busy);
		}
	}

	/// <summary>Receives the server's events; pass it as <see cref="McpOptions.Emit"/>.</summary>
	/// <param name="name">The event name.</param>
	/// <param name="data">The payload.</param>
	public void Emit(string name, object data)
	{
		switch (data)
		{
			case McpRequestEvent request:
				_queue.Writer.TryWrite(request);
				return;
			case McpCancelEvent cancel:
				lock (_gate)
				{
					if (_cancelled.Count > 500)
						_cancelled.Clear();
					_cancelled.Add(cancel.Id);
					if (_runningId == cancel.Id)
						_running?.Cancel();
				}
				break;
			case McpRemoteActivity entry when name == McpServer.RemoteActivityEvent:
				if (entry.Running)
					Begin();
				else
					Record(new McpActivity(entry.Tool, DateTimeOffset.FromUnixTimeMilliseconds(entry.Time), entry.Ok, entry.Millis, entry.Error));
				break;
		}
		NotifyChanged();
	}

	/// <summary>Registers the manifest with the server and answers its requests one at a time.</summary>
	/// <param name="server">The server.</param>
	public void Serve(McpServer server)
	{
		server.RegisterFrontend(RegistryClient, Manifest());
		lock (_gate)
		{
			if (_serving)
				return;
			_serving = true;
		}
		_ = Task.Run(() => ServeLoop(server));
	}

	private async Task ServeLoop(McpServer server)
	{
		await foreach (var request in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
		{
			CancellationTokenSource source;
			lock (_gate)
			{
				var dropped = _cancelled.Remove(request.Id);
				if (dropped || (request.Deadline > 0 && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() > request.Deadline))
					continue;
				source = new CancellationTokenSource();
				_running = source;
				_runningId = request.Id;
			}
			JsonObject answer;
			try
			{
				answer = await HandleAsync(request.Method, request.Params, source.Token).ConfigureAwait(false);
			}
			catch (Exception failure) when (failure is not OutOfMemoryException)
			{
				answer = new JsonObject { ["error"] = new RpcError(Rpc.InternalError, failure.Message).ToJson() };
			}
			lock (_gate)
			{
				_running = null;
				_runningId = "";
			}
			source.Dispose();
			try
			{
				server.Resolve(request.Id, answer);
			}
			catch (InvalidOperationException)
			{
			}
		}
	}

	private string Manifest()
	{
		var tools = new JsonArray();
		foreach (var tool in _tools)
		{
			if (_handlers.ContainsKey(Rpc.Str(tool["name"])))
				tools.Add(tool.DeepClone());
		}
		var resources = new JsonArray();
		foreach (var resource in _resources)
		{
			var copy = (JsonObject)resource.DeepClone();
			copy.Remove("text");
			resources.Add((JsonNode)copy);
		}
		var timeouts = new JsonObject();
		foreach (var (name, ms) in _timeouts)
			timeouts[name] = ms;
		var manifest = new JsonObject
		{
			["instructions"] = _instructions,
			["tools"] = tools,
			["resources"] = resources,
			["resourceTemplates"] = new JsonArray(),
			["timeouts"] = timeouts,
			["prompts"] = new JsonArray(
				Prompt("build_world", "Build a game world", "Plan and build a complete world in Forge from a description.", Argument("description", "What the world should be like: setting, size, places, characters", true), Argument("folder", "Absolute path of the folder to create it in", false)),
				Prompt("create_npc", "Write an NPC", "Write a scripted NPC and place it in a level.", Argument("behaviour", "What the NPC should look like and do", true), Argument("level", "Level to place it in; defaults to the active level", false)),
				Prompt("create_animation", "Create an animation", "Create a .gani animation and check it visually.", Argument("description", "What the animation should show", true))),
		};
		return manifest.ToWireString();
	}

	private static JsonObject Argument(string name, string description, bool required) => new() { ["name"] = name, ["description"] = description, ["required"] = required };

	private static JsonObject Prompt(string name, string title, string description, params JsonObject[] arguments) => new()
	{
		["name"] = name,
		["title"] = title,
		["description"] = description,
		["arguments"] = new JsonArray(arguments.Select(argument => (JsonNode)argument).ToArray()),
	};

	private string? ResourceText(string uri)
	{
		foreach (var resource in _resources)
		{
			if (Rpc.Str(resource["uri"]) == uri)
				return Rpc.Str(resource["text"]);
		}
		return null;
	}

	private static string? PromptText(string name, Dictionary<string, string> args)
	{
		string Or(string key, string other) => args.TryGetValue(key, out var value) && value != "" ? value : other;
		switch (name)
		{
			case "build_world":
			{
				var folder = "Ask me which folder to create it in, or propose one under the documents folder from app_get_state.";
				if (Or("folder", "") != "")
					folder = "Create it in: " + args["folder"];
				return "Build a game world in Forge using its MCP tools.\n\nThe world: " + Or("description", "(ask me what it should be like)") + "\n" + folder + "\n\nWork like this:\n1. Call app_get_state, then read app_get_guide \"rules\" and \"world-building\".\n2. Tell me your plan in a few lines: the size of the map, its regions, the places and characters in it.\n3. Create the folder, set it as the workspace, and generate the land with world_generate.\n4. Add buildings and scenery with tile objects, interiors as separate levels joined by links, then NPCs with scripts, signs, chests and baddies.\n5. After each stage take a level_screenshot and check it against the plan; fix what looks wrong.\n6. Run level_check on the gmap and every separate level and fix what it reports. Walk the important paths in play mode (play_start, play_move) to check they are passable and the links work.\n7. Save everything (level_save for the gmap and each separate level), then summarise what you built and where the files are.";
			}
			case "create_npc":
			{
				var where = " in the active level";
				if (Or("level", "") != "")
					where = " in the level " + args["level"];
				return "Create an NPC in Forge" + where + ".\n\nWhat it should do: " + Or("behaviour", "(ask me)") + "\n\nRead app_get_guide \"gscript\", then confirm what the behaviour needs with script_reference and search the user's script folders with script_examples_search. Write the script in GS2, run script_check on it, then place it with level_add_npc at a sensible spot (take a level_screenshot first to choose one). Show me the script and a screenshot of where it stands.";
			}
			case "create_animation":
				return "Create a .gani animation in Forge: " + Or("description", "(ask me what it should show)") + "\n\nRead app_get_guide \"gani-format\". Open a bundled animation that is close to what is wanted (gani_open with no arguments lists them) and study it with gani_get_text and gani_render_sheet. Then build the new animation with gani_new, gani_set_sprites and gani_set_frames, render it with gani_render_sheet, and adjust offsets and timing until every direction reads well. Show me the final sheet and ask where to save it.";
		}
		return null;
	}

	/// <summary>Answers one relayed MCP request: a JSON object holding "result" or "error".</summary>
	/// <param name="method">The MCP method.</param>
	/// <param name="parameters">The parameters as JSON text.</param>
	/// <param name="ct">Cancelled when the caller gives up.</param>
	public async Task<JsonObject> HandleAsync(string method, string parameters, CancellationToken ct)
	{
		JsonObject p;
		try
		{
			p = parameters.Trim() == "" ? [] : JsonNode.Parse(parameters) as JsonObject ?? [];
		}
		catch (JsonException failure)
		{
			return new JsonObject { ["error"] = new RpcError(Rpc.InvalidParams, failure.Message).ToJson() };
		}
		var name = Rpc.Str(p["name"]);
		switch (method)
		{
			case "tools/call":
				return new JsonObject { ["result"] = (await CallAsync(name, p["arguments"], ct).ConfigureAwait(false)).ToJson() };
			case "resources/read":
			{
				var uri = Rpc.Str(p["uri"]);
				if (ResourceText(uri) is { } text)
					return new JsonObject { ["result"] = new JsonObject { ["contents"] = new JsonArray(new JsonObject { ["uri"] = uri, ["mimeType"] = "text/markdown", ["text"] = text }) } };
				return new JsonObject { ["error"] = new RpcError(-32002, "Resource not found: " + uri).ToJson() };
			}
			case "prompts/get":
			{
				var args = new Dictionary<string, string>();
				if (p["arguments"] is JsonObject given)
				{
					foreach (var (key, value) in given)
					{
						if (value is JsonValue v && v.TryGetValue<string>(out var s))
							args[key] = s;
					}
				}
				if (PromptText(name, args) is { } prompt)
					return new JsonObject { ["result"] = new JsonObject { ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = McpPart.FromText(prompt).ToJson() }) } };
				return new JsonObject { ["error"] = new RpcError(Rpc.InvalidParams, "Unknown prompt: " + name).ToJson() };
			}
		}
		return new JsonObject { ["error"] = new RpcError(Rpc.MethodNotFound, "Method not found: " + method).ToJson() };
	}

	private void Begin()
	{
		lock (_gate)
			_busy++;
	}

	private void Record(McpActivity entry)
	{
		lock (_gate)
		{
			_busy = Math.Max(0, _busy - 1);
			_activity.Add(entry);
			if (_activity.Count > ActivityLimit)
				_activity.RemoveAt(0);
		}
	}

	private void NotifyChanged() => Changed?.Invoke();

	/// <summary>Runs a tool by name and always returns an MCP tool result.</summary>
	/// <param name="name">The tool.</param>
	/// <param name="arguments">The arguments; null for none.</param>
	/// <param name="ct">Cancelled when the caller gives up.</param>
	public async Task<McpResult> CallAsync(string name, JsonNode? arguments, CancellationToken ct = default)
	{
		if (!_handlers.TryGetValue(name, out var handler) || !_toolByName.TryGetValue(name, out var definition))
			return McpResult.Failure("Unknown tool: " + name);
		var started = DateTimeOffset.UtcNow;
		Begin();
		NotifyChanged();
		McpResult output = McpResult.Failure("Internal error in Forge: the tool did not run");
		async Task Run()
		{
			try
			{
				JsonNode? input = arguments is null ? new JsonObject() : arguments;
				if (input is not JsonObject)
				{
					output = McpResult.Failure("The tool arguments must be an object, got " + McpValidation.TypeName(input));
					return;
				}
				if (definition["inputSchema"] is not JsonObject schema)
				{
					output = McpResult.Failure("Internal error in Forge: the tool has no schema");
					return;
				}
				var (checkedValue, error) = McpValidation.Validate(schema, input, "");
				if (error is not null)
				{
					output = McpResult.Failure(error);
					return;
				}
				var value = await handler(new McpArgs((JsonObject)checkedValue!), ct).ConfigureAwait(false);
				output = ToResult(value);
			}
			catch (McpToolError failure)
			{
				output = McpResult.Failure(failure.Message);
			}
			catch (Exception failure) when (failure is not OutOfMemoryException)
			{
				output = McpResult.Failure("Internal error in Forge: " + failure.Message);
			}
		}
		if (Guard is not null && !_unlocked.Contains(name))
			await Guard(Run).ConfigureAwait(false);
		else
			await Run().ConfigureAwait(false);
		var entry = new McpActivity(name, started, !output.IsError, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds, "");
		if (output.IsError)
			entry = entry with { Error = string.Concat(output.Content.Select(part => part.Text)) };
		Record(entry);
		NotifyChanged();
		return output;
	}

	private static McpResult ToResult(object? value)
	{
		switch (value)
		{
			case McpResult result:
				return result;
			case null:
				return McpResult.Text("OK");
			case string text:
				return McpResult.Text(text);
		}
		try
		{
			return McpResult.Text(McpJson.Plain(value));
		}
		catch (Exception failure) when (failure is NotSupportedException or JsonException)
		{
			return McpResult.Failure("Internal error in Forge: " + failure.Message);
		}
	}
}
