using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Mcp;

/// <summary>The event that delivers a relayed request to the frontend; it answers through <see cref="McpServer.Resolve(string, string)"/>.</summary>
/// <param name="Id">The request id.</param>
/// <param name="Client">The frontend it is meant for.</param>
/// <param name="Method">The MCP method.</param>
/// <param name="Params">The parameters, as JSON text.</param>
/// <param name="Deadline">When the caller stops waiting, in milliseconds since the Unix epoch.</param>
internal sealed record McpRequestEvent(string Id, string Client, string Method, string Params, long Deadline);

/// <summary>Tells the frontend that a relayed request was given up on, so a request still waiting in its queue is not run after its caller has been told it failed.</summary>
/// <param name="Id">The request id.</param>
internal sealed record McpCancelEvent(string Id);

/// <summary>What the frontend registers: everything the server lists without asking again.</summary>
internal sealed class Manifest
{
	/// <summary>The instructions sent to clients.</summary>
	public string Instructions { get; init; } = "";

	/// <summary>The tools.</summary>
	public List<JsonObject> Tools { get; } = [];

	/// <summary>The resources.</summary>
	public List<JsonNode> Resources { get; } = [];

	/// <summary>The resource templates.</summary>
	public List<JsonNode> ResourceTemplates { get; } = [];

	/// <summary>The prompts.</summary>
	public List<JsonNode> Prompts { get; } = [];

	/// <summary>The call timeout of a tool in milliseconds.</summary>
	public Dictionary<string, int> Timeouts { get; } = [];

	/// <summary>The names of the tools.</summary>
	public HashSet<string> ToolNames { get; } = [];
}

/// <summary>Relays requests to the frontend that registered most recently.</summary>
internal sealed class McpBridge(Action<string, object> emit)
{
	private readonly object _gate = new();
	private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly Dictionary<string, TaskCompletionSource<RpcOutcome>> _pending = [];
	private string _client = "";
	private Manifest? _manifest;
	private ulong _nextId;

	/// <summary>Records a frontend and its manifest. Requests in flight for a previous frontend are failed.</summary>
	public void Register(string client, string manifestJson)
	{
		if (client == "")
			throw new InvalidOperationException("missing client id");
		Manifest manifest;
		try
		{
			manifest = ParseManifest(manifestJson);
		}
		catch (Exception failure) when (failure is System.Text.Json.JsonException or InvalidCastException or InvalidOperationException or FormatException)
		{
			throw new InvalidOperationException("invalid manifest: " + failure.Message, failure);
		}
		lock (_gate)
		{
			if (_client != "" && _client != client)
				FailPending("the Forge window was reloaded while the request was running");
			_client = client;
			if (_manifest is null)
				_ready.TrySetResult();
			_manifest = manifest;
		}
	}

	private static Manifest ParseManifest(string json)
	{
		if (JsonNode.Parse(json) is not JsonObject root)
			throw new InvalidOperationException("the manifest is not an object");
		var manifest = new Manifest { Instructions = Rpc.Str(root["instructions"]) };
		foreach (var tool in root["tools"] as JsonArray ?? [])
		{
			var name = tool is JsonObject obj ? Rpc.Str(obj["name"]) : "";
			if (name == "")
				throw new InvalidOperationException("every tool needs a name");
			manifest.Tools.Add((JsonObject)tool!.DeepClone());
			manifest.ToolNames.Add(name);
		}
		foreach (var item in root["resources"] as JsonArray ?? [])
			manifest.Resources.Add(item!.DeepClone());
		foreach (var item in root["resourceTemplates"] as JsonArray ?? [])
			manifest.ResourceTemplates.Add(item!.DeepClone());
		foreach (var item in root["prompts"] as JsonArray ?? [])
			manifest.Prompts.Add(item!.DeepClone());
		if (root["timeouts"] is JsonObject timeouts)
		{
			foreach (var (name, value) in timeouts)
			{
				if (value is JsonValue number && number.TryGetValue<double>(out var ms))
					manifest.Timeouts[name] = (int)ms;
			}
		}
		return manifest;
	}

	private void FailPending(string message)
	{
		foreach (var (id, waiter) in _pending)
			waiter.TrySetResult(new RpcOutcome(null, new RpcError(Rpc.InternalError, message)));
		_pending.Clear();
	}

	/// <summary>Fails every request in flight.</summary>
	public void Shutdown()
	{
		lock (_gate)
			FailPending("Forge is shutting down");
	}

	/// <summary>The registered manifest, or null while no frontend has registered.</summary>
	public Manifest? Current
	{
		get
		{
			lock (_gate)
				return _manifest;
		}
	}

	/// <summary>Waits until a frontend has registered, the timeout passes or the token is cancelled.</summary>
	public async Task<Manifest> AwaitAsync(TimeSpan timeout, CancellationToken ct)
	{
		if (Current is { } manifest)
			return manifest;
		try
		{
			await _ready.Task.WaitAsync(timeout, ct).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			throw new InvalidOperationException("the Forge window has not finished loading");
		}
		return Current!;
	}

	/// <summary>Relays one request to the frontend and waits for its answer.</summary>
	public async Task<RpcOutcome> CallAsync(string method, JsonNode? parameters, TimeSpan timeout, CancellationToken ct)
	{
		var waiter = new TaskCompletionSource<RpcOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
		string id;
		string client;
		lock (_gate)
		{
			_nextId++;
			id = _nextId.ToString(CultureInfo.InvariantCulture);
			client = _client;
			_pending[id] = waiter;
		}
		void Forget()
		{
			lock (_gate)
				_pending.Remove(id);
			emit(McpServer.CancelEvent, new McpCancelEvent(id));
		}
		emit(McpServer.RequestEvent, new McpRequestEvent(id, client, method, (parameters ?? new JsonObject()).ToWireString(), DateTimeOffset.UtcNow.Add(timeout).ToUnixTimeMilliseconds()));
		try
		{
			var answer = await waiter.Task.WaitAsync(timeout, ct).ConfigureAwait(false);
			if (answer.Error is not null)
				return answer;
			return RpcOutcome.Ok(answer.Result ?? new JsonObject());
		}
		catch (TimeoutException)
		{
			Forget();
			return RpcOutcome.Fail(Rpc.InternalError, "Forge did not answer " + method + " within " + Rpc.Duration(timeout));
		}
		catch (OperationCanceledException)
		{
			Forget();
			return RpcOutcome.Fail(Rpc.InternalError, "request cancelled");
		}
	}

	/// <summary>Delivers the frontend's answer for a relayed request.</summary>
	public void Resolve(string id, JsonNode? payload)
	{
		RpcOutcome outcome;
		if (payload is JsonObject obj)
			outcome = obj["error"] is JsonObject error ? new RpcOutcome(null, RpcError.FromJson(error)) : new RpcOutcome(obj["result"]?.DeepClone(), null);
		else
			outcome = RpcOutcome.Fail(Rpc.InternalError, "Forge returned an unreadable answer");
		TaskCompletionSource<RpcOutcome>? waiter;
		lock (_gate)
		{
			if (_pending.Remove(id, out waiter) is false)
				throw new InvalidOperationException("no pending request \"" + id + "\"");
		}
		waiter.TrySetResult(outcome);
	}
}
