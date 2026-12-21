using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Mcp;

public sealed partial class McpServer
{
	/// <summary>Answers one JSON-RPC message; null when the message needs no answer.</summary>
	private async Task<JsonObject?> HandleMessage(JsonNode? raw, CancellationToken ct)
	{
		if (raw is not JsonObject request)
			return Rpc.Response(null, null, new RpcError(Rpc.InvalidRequest, "invalid JSON-RPC message"));
		var method = Rpc.Str(request["method"]);
		if (method == "")
		{
			// A response to a server request; this server sends none.
			return null;
		}
		if (Rpc.IsNotification(request))
			return null;
		var outcome = await Dispatch(method, request["params"], ct).ConfigureAwait(false);
		return Rpc.Response(request["id"], outcome.Result, outcome.Error);
	}

	private async Task<RpcOutcome> Dispatch(string method, JsonNode? parameters, CancellationToken ct)
	{
		switch (method)
		{
			case "initialize":
				return RpcOutcome.Ok(Initialize(parameters));
			case "ping" or "logging/setLevel":
				return RpcOutcome.Ok(new JsonObject());
			case "tools/list":
			{
				var (manifest, failure) = await ManifestAsync(ct).ConfigureAwait(false);
				if (manifest is null)
					return RpcOutcome.Fail(failure!.Code, failure.Message);
				var tools = new JsonArray();
				foreach (var tool in manifest.Tools)
					tools.Add(tool.DeepClone());
				foreach (var remote in await RemoteToolsAsync(ct, manifest.ToolNames).ConfigureAwait(false))
					tools.Add(remote.DeepClone());
				return RpcOutcome.Ok(new JsonObject { ["tools"] = tools });
			}
			case "resources/list":
				return await ListAsync("resources", m => m.Resources, ct).ConfigureAwait(false);
			case "resources/templates/list":
				return await ListAsync("resourceTemplates", m => m.ResourceTemplates, ct).ConfigureAwait(false);
			case "prompts/list":
				return await ListAsync("prompts", m => m.Prompts, ct).ConfigureAwait(false);
			case "tools/call":
				return await CallTool(parameters, ct).ConfigureAwait(false);
			case "resources/read" or "prompts/get":
			{
				var (manifest, failure) = await ManifestAsync(ct).ConfigureAwait(false);
				if (manifest is null)
					return RpcOutcome.Fail(failure!.Code, failure.Message);
				return await _bridge.CallAsync(method, parameters, _options.CallTimeout, ct).ConfigureAwait(false);
			}
			default:
				return RpcOutcome.Fail(Rpc.MethodNotFound, "method not found: " + method);
		}
	}

	private async Task<RpcOutcome> ListAsync(string key, Func<Manifest, List<JsonNode>> pick, CancellationToken ct)
	{
		var (manifest, failure) = await ManifestAsync(ct).ConfigureAwait(false);
		if (manifest is null)
			return RpcOutcome.Fail(failure!.Code, failure.Message);
		var items = new JsonArray();
		foreach (var item in pick(manifest))
			items.Add(item.DeepClone());
		return RpcOutcome.Ok(new JsonObject { [key] = items });
	}

	private JsonObject Initialize(JsonNode? parameters)
	{
		var requested = Rpc.Str(parameters?["protocolVersion"]);
		var clientName = Rpc.Str(parameters?["clientInfo"]?["name"]);
		var clientVersion = Rpc.Str(parameters?["clientInfo"]?["version"]);
		var version = Rpc.ProtocolVersions[0];
		foreach (var supported in Rpc.ProtocolVersions)
		{
			if (supported == requested)
			{
				version = supported;
				break;
			}
		}
		NoteClient(clientName, clientVersion);
		var instructions = Rpc.FallbackInstructions;
		if (_bridge.Current is { } manifest && manifest.Instructions != "")
			instructions = manifest.Instructions;
		return new JsonObject
		{
			["protocolVersion"] = version,
			["capabilities"] = new JsonObject
			{
				["tools"] = new JsonObject { ["listChanged"] = true },
				["resources"] = new JsonObject { ["listChanged"] = true },
				["prompts"] = new JsonObject { ["listChanged"] = true },
				["logging"] = new JsonObject(),
			},
			["serverInfo"] = new JsonObject { ["name"] = _options.Name, ["title"] = _options.Title, ["version"] = _options.Version },
			["instructions"] = instructions,
		};
	}

	/// <summary>Returns the frontend's manifest, waiting for the frontend to load if it has to.</summary>
	private async Task<(Manifest? Manifest, RpcError? Error)> ManifestAsync(CancellationToken ct)
	{
		try
		{
			return (await _bridge.AwaitAsync(_options.ReadyTimeout, ct).ConfigureAwait(false), null);
		}
		catch (Exception failure) when (failure is InvalidOperationException or OperationCanceledException)
		{
			return (null, new RpcError(Rpc.InternalError, failure is OperationCanceledException ? "operation was canceled" : failure.Message));
		}
	}

	private async Task<RpcOutcome> CallTool(JsonNode? parameters, CancellationToken ct)
	{
		var name = Rpc.Str(parameters?["name"]);
		if (name == "")
			return RpcOutcome.Fail(Rpc.InvalidParams, "tools/call needs a tool name");
		var (manifest, failure) = await ManifestAsync(ct).ConfigureAwait(false);
		if (manifest is null)
			return RpcOutcome.Fail(failure!.Code, failure.Message);
		if (!manifest.ToolNames.Contains(name))
		{
			var remote = Remote();
			if (name.StartsWith(RemoteToolPrefix, StringComparison.Ordinal) || (remote is not null && remote.Has(name)))
				return await CallRemoteAsync(name, parameters?["arguments"], ct).ConfigureAwait(false);
			return RpcOutcome.Fail(Rpc.InvalidParams, "unknown tool: " + name);
		}
		var timeout = _options.CallTimeout;
		if (manifest.Timeouts.TryGetValue(name, out var ms) && ms > 0)
			timeout = TimeSpan.FromMilliseconds(ms);
		return await _bridge.CallAsync("tools/call", parameters, timeout, ct).ConfigureAwait(false);
	}
}
