using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Mcp;

/// <summary>Configures the stdio bridge.</summary>
public sealed class McpStdioOptions
{
	/// <summary>The folder that holds mcp.json and the endpoint file; empty means <see cref="McpConfig.ConfigDir"/>.</summary>
	public string ConfigDir { get; set; } = "";

	/// <summary>Starts the program when it is not running. Without it the bridge only reports that the program is not running.</summary>
	public Action? Launch { get; set; }

	/// <summary>How long to wait for a launched program to answer; 45 seconds when not set.</summary>
	public TimeSpan LaunchWait { get; set; }

	/// <summary>Receives diagnostics (standard error in practice; standard output carries the protocol).</summary>
	public Action<string>? Log { get; set; }
}

/// <summary>Bridges MCP's stdio transport to the running program's HTTP endpoint, for MCP clients that start a server as a subprocess. Each line read is one JSON-RPC message; each answer is written as one line.</summary>
public sealed class McpStdio
{
	private readonly McpStdioOptions _options;
	private readonly string _configDir;
	private readonly TimeSpan _launchWait;
	private readonly Action<string> _log;
	private readonly Stream _output;
	private readonly HttpClient _client = new() { Timeout = Timeout.InfiniteTimeSpan };
	private readonly SemaphoreSlim _outputGate = new(1, 1);
	private readonly SemaphoreSlim _connectGate = new(1, 1);
	private string _url = "";

	private McpStdio(McpStdioOptions options, Stream output)
	{
		_options = options;
		_configDir = options.ConfigDir == "" ? McpConfig.ConfigDir() : options.ConfigDir;
		_launchWait = options.LaunchWait <= TimeSpan.Zero ? TimeSpan.FromSeconds(45) : options.LaunchWait;
		_log = options.Log ?? (_ => { });
		_output = output;
	}

	/// <summary>Runs the bridge; it returns when the input reaches its end or the token is cancelled.</summary>
	/// <param name="input">Where the client writes.</param>
	/// <param name="output">Where answers go.</param>
	/// <param name="options">The options.</param>
	/// <param name="ct">Stops the bridge.</param>
	public static async Task RunAsync(Stream input, Stream output, McpStdioOptions options, CancellationToken ct)
	{
		var bridge = new McpStdio(options, output);
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
		var notifications = bridge.ForwardNotifications(linked.Token);
		var inFlight = new List<Task>();
		using var reader = new StreamReader(input, new UTF8Encoding(false), false, 1 << 20);
		try
		{
			while (!ct.IsCancellationRequested)
			{
				var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
				if (line is null)
					break;
				var message = line.Trim();
				if (message.Length > 0)
					inFlight.Add(Task.Run(() => bridge.Forward(message, linked.Token), CancellationToken.None));
				inFlight.RemoveAll(task => task.IsCompleted);
			}
		}
		catch (OperationCanceledException)
		{
		}
		await Task.WhenAll(inFlight).ConfigureAwait(false);
		await linked.CancelAsync().ConfigureAwait(false);
		try
		{
			await notifications.ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
		}
	}

	private async Task Write(string message)
	{
		byte[] bytes;
		try
		{
			using var document = JsonDocument.Parse(message);
			using var buffer = new MemoryStream();
			using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
				document.WriteTo(writer);
			buffer.WriteByte((byte)'\n');
			bytes = buffer.ToArray();
		}
		catch (JsonException)
		{
			return;
		}
		await _outputGate.WaitAsync().ConfigureAwait(false);
		try
		{
			await _output.WriteAsync(bytes).ConfigureAwait(false);
			await _output.FlushAsync().ConfigureAwait(false);
		}
		finally
		{
			_outputGate.Release();
		}
	}

	/// <summary>Posts one message to the program and writes back whatever it answers.</summary>
	private async Task Forward(string message, CancellationToken ct)
	{
		try
		{
			var body = await Post(message, ct).ConfigureAwait(false);
			if (body.Trim().Length > 0)
				await Write(body).ConfigureAwait(false);
		}
		catch (IdleException)
		{
			var answer = Idle(message);
			if (answer != "")
				await Write(answer).ConfigureAwait(false);
		}
		catch (Exception failure) when (failure is InvalidOperationException or HttpRequestException or IOException or OperationCanceledException)
		{
			await Fail(message, failure).ConfigureAwait(false);
		}
	}

	/// <summary>Raised for a message that does not justify starting the program while it is not running.</summary>
	private sealed class IdleException() : InvalidOperationException("Forge is not running");

	private string CachePath => Path.Combine(_configDir, "tools-cache.json");

	private static string Method(string message)
	{
		try
		{
			return Rpc.Str((JsonNode.Parse(message) as JsonObject)?["method"]);
		}
		catch (JsonException)
		{
			return "";
		}
	}

	/// <summary>Answers a message from what is known while the program is not running, so a client that connects does not start the editor.</summary>
	private string Idle(string message)
	{
		var request = JsonNode.Parse(message) as JsonObject;
		if (request is null || Rpc.IsNotification(request))
			return "";
		var method = Rpc.Str(request["method"]);
		JsonNode? result = null;
		switch (method)
		{
			case "initialize":
				var requested = Rpc.Str(request["params"]?["protocolVersion"]);
				result = new JsonObject
				{
					["protocolVersion"] = Array.IndexOf(Rpc.ProtocolVersions, requested) >= 0 ? requested : Rpc.ProtocolVersions[0],
					["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
					["serverInfo"] = new JsonObject { ["name"] = "forge", ["version"] = "1" },
					["instructions"] = Rpc.FallbackInstructions,
				};
				break;
			case "ping":
				result = new JsonObject();
				break;
			case "tools/list":
				result = JsonNode.Parse(File.ReadAllText(CachePath));
				break;
			case "resources/list":
				result = new JsonObject { ["resources"] = new JsonArray() };
				break;
			case "prompts/list":
				result = new JsonObject { ["prompts"] = new JsonArray() };
				break;
		}
		return (result is null ? Rpc.Response(request["id"], null, new RpcError(Rpc.InternalError, "Forge is not running")) : Rpc.Response(request["id"], result, null)).ToWireString();
	}

	private async Task<string> Post(string message, CancellationToken ct)
	{
		Exception? last = null;
		var method = Method(message);
		var launch = method == "tools/call" || (method == "tools/list" && !File.Exists(CachePath));
		for (var attempt = 0; attempt < 2; attempt++)
		{
			var endpoint = await Endpoint(ct, attempt > 0, launch).ConfigureAwait(false);
			using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(message, new UTF8Encoding(false), "application/json") };
			request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
			Authorize(request);
			try
			{
				using var response = await _client.SendAsync(request, ct).ConfigureAwait(false);
				var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
				if (response.StatusCode == System.Net.HttpStatusCode.Accepted)
					return "";
				if (response.StatusCode != System.Net.HttpStatusCode.OK && !IsJson(body))
					throw new InvalidOperationException("Forge answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ": " + body.Trim());
				if (method == "tools/list" && IsJson(body) && JsonNode.Parse(body)?["result"] is { } tools)
					File.WriteAllText(CachePath, tools.ToJsonString());
				return body;
			}
			catch (HttpRequestException failure)
			{
				// The program may have been restarted on another port; look it up again once.
				last = failure;
			}
		}
		throw new InvalidOperationException("Forge is not reachable: " + last?.Message);
	}

	private static bool IsJson(string text)
	{
		try
		{
			using var document = JsonDocument.Parse(text);
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private void Authorize(HttpRequestMessage request)
	{
		var token = McpConfig.Load(_configDir).WithEnvironment().Token;
		if (token != "")
			request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
	}

	/// <summary>Answers a request the program could not be reached for. Notifications get no answer.</summary>
	private async Task Fail(string message, Exception failure)
	{
		_log("forge mcp: " + failure.Message);
		JsonObject? request;
		try
		{
			request = JsonNode.Parse(message) as JsonObject;
		}
		catch (JsonException)
		{
			return;
		}
		if (request is null || Rpc.Str(request["method"]) == "" || Rpc.IsNotification(request))
			return;
		await Write(Rpc.Response(request["id"], null, new RpcError(Rpc.InternalError, failure.Message)).ToWireString()).ConfigureAwait(false);
	}

	/// <summary>Returns the program's MCP URL, starting the program if it is not running.</summary>
	private async Task<string> Endpoint(CancellationToken ct, bool refresh, bool launch)
	{
		await _connectGate.WaitAsync(ct).ConfigureAwait(false);
		try
		{
			if (_url != "" && !refresh)
				return _url;
			_url = "";
			var (found, rejected) = await Probe(ct).ConfigureAwait(false);
			if (found != "")
			{
				_url = found;
				return found;
			}
			if (rejected)
			{
				// Starting another copy would not help: the one that is running refused this token.
				throw new InvalidOperationException("Forge is running but rejected the MCP token; make FORGE_MCP_TOKEN match the token in Forge's MCP settings");
			}
			if (!McpConfig.Load(_configDir).WithEnvironment().Enabled)
				throw new InvalidOperationException("the Forge MCP server is turned off; enable it in Forge with the MCP button in the title bar");
			if (!launch)
				throw new IdleException();
			if (_options.Launch is null)
				throw new InvalidOperationException("Forge is not running; start Forge and try again");
			_log("forge mcp: starting Forge");
			try
			{
				_options.Launch();
			}
			catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
			{
				throw new InvalidOperationException("could not start Forge: " + failure.Message, failure);
			}
			var deadline = DateTime.UtcNow + _launchWait;
			while (DateTime.UtcNow < deadline)
			{
				await Task.Delay(300, ct).ConfigureAwait(false);
				var (again, _) = await Probe(ct).ConfigureAwait(false);
				if (again != "")
				{
					_url = again;
					return again;
				}
			}
			throw new InvalidOperationException("Forge was started but its MCP server did not come up; check the settings behind the MCP button in Forge's title bar");
		}
		finally
		{
			_connectGate.Release();
		}
	}

	/// <summary>Returns the MCP URL of a running program, or empty when none answers; rejected reports that a program answered but refused the token.</summary>
	private async Task<(string Found, bool Rejected)> Probe(CancellationToken ct)
	{
		var ports = new List<int>();
		if (McpConfig.ReadEndpoint(_configDir) is { } endpoint)
			ports.Add(endpoint.Port);
		var configured = McpConfig.Load(_configDir).WithEnvironment().Port;
		if (ports.Count == 0 || ports[0] != configured)
			ports.Add(configured);
		var rejected = false;
		foreach (var port in ports)
		{
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
			timeout.CancelAfter(TimeSpan.FromSeconds(2));
			try
			{
				using var request = new HttpRequestMessage(HttpMethod.Get, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/status"));
				Authorize(request);
				using var response = await _client.SendAsync(request, timeout.Token).ConfigureAwait(false);
				if (response.StatusCode == System.Net.HttpStatusCode.OK)
				{
					var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false)) as JsonObject;
					if (Rpc.Str(body?["name"]) != "")
						return (McpServer.EndpointUrl(port), false);
				}
				if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
					rejected = true;
			}
			catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException or JsonException)
			{
				if (ct.IsCancellationRequested)
					throw;
			}
		}
		return ("", rejected);
	}

	/// <summary>Relays the program's server-to-client notifications to the output. It only attaches to a program that is already running; it never starts one.</summary>
	private async Task ForwardNotifications(CancellationToken ct)
	{
		while (!ct.IsCancellationRequested)
		{
			string endpoint;
			await _connectGate.WaitAsync(ct).ConfigureAwait(false);
			try
			{
				endpoint = _url;
			}
			finally
			{
				_connectGate.Release();
			}
			if (endpoint != "")
				await StreamOnce(endpoint, ct).ConfigureAwait(false);
			try
			{
				await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				return;
			}
		}
	}

	private async Task StreamOnce(string endpoint, CancellationToken ct)
	{
		try
		{
			using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
			request.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
			Authorize(request);
			using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
			if (response.StatusCode != System.Net.HttpStatusCode.OK)
				return;
			using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), Encoding.UTF8);
			while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
			{
				if (line.StartsWith("data:", StringComparison.Ordinal))
					await Write(line[5..].Trim()).ConfigureAwait(false);
			}
		}
		catch (Exception failure) when (failure is HttpRequestException or IOException or OperationCanceledException)
		{
		}
	}

	/// <summary>Starts another copy of the running executable, detached from this process, so that the bridge can bring up the program it talks to.</summary>
	public static void LaunchSelf() => McpProcesses.LaunchSelf();
}
