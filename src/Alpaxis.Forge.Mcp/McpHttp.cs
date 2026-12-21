using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Mcp;

public sealed partial class McpServer
{
	private const int MaxRequestBytes = 64 << 20;
	private const int MaxHeaderBytes = 64 << 10;
	private static readonly TimeSpan StreamKeepAlive = TimeSpan.FromSeconds(25);
	private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(10);

	/// <summary>One HTTP request.</summary>
	private sealed record HttpRequest(string Method, string Path, string Host, Dictionary<string, string> Headers, byte[] Body, bool KeepAlive);

	/// <summary>The loopback listener and the connections it accepted.</summary>
	private sealed class Listener
	{
		private readonly McpServer _server;
		private readonly TcpListener _tcp;
		private readonly CancellationTokenSource _stop = new();

		public Listener(McpServer server, TcpListener tcp)
		{
			_server = server;
			_tcp = tcp;
			_ = Task.Run(AcceptLoop);
		}

		public void Close()
		{
			_stop.Cancel();
			_tcp.Stop();
		}

		private async Task AcceptLoop()
		{
			while (!_stop.IsCancellationRequested)
			{
				TcpClient client;
				try
				{
					client = await _tcp.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
				}
				catch (Exception failure) when (failure is OperationCanceledException or ObjectDisposedException or SocketException)
				{
					if (!_stop.IsCancellationRequested)
						_server._options.Log!("mcp: server stopped: " + failure.Message);
					return;
				}
				_ = Task.Run(() => Serve(client));
			}
		}

		private async Task Serve(TcpClient client)
		{
			using var registration = _stop.Token.Register(client.Dispose);
			try
			{
				client.NoDelay = true;
				var stream = client.GetStream();
				var buffer = new ConnectionBuffer(stream);
				while (!_stop.IsCancellationRequested)
				{
					HttpRequest? request;
					try
					{
						request = await ReadRequest(buffer, _stop.Token).ConfigureAwait(false);
					}
					catch (BodyTooLargeException)
					{
						var rpc = Rpc.Response(null, null, new RpcError(Rpc.ParseError, "could not read the request body"));
						await WriteJson(stream, 400, rpc.ToWireString(), false).ConfigureAwait(false);
						return;
					}
					if (request is null)
						return;
					using var gone = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
					using var watcher = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
					var watch = WatchClient(client, watcher, gone);
					bool keep;
					try
					{
						keep = await _server.Handle(request, stream, gone.Token).ConfigureAwait(false);
					}
					finally
					{
						watcher.Dispose();
						await watch.ConfigureAwait(false);
					}
					if (!keep || !request.KeepAlive)
						return;
				}
			}
			catch (Exception failure) when (failure is IOException or ObjectDisposedException or SocketException or OperationCanceledException or InvalidOperationException)
			{
			}
			finally
			{
				client.Dispose();
			}
		}

		/// <summary>Cancels the request when the client hangs up before the answer is ready.</summary>
		private static async Task WatchClient(TcpClient client, PeriodicTimer timer, CancellationTokenSource gone)
		{
			try
			{
				while (await timer.WaitForNextTickAsync().ConfigureAwait(false))
				{
					var socket = client.Client;
					if (socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0)
					{
						await gone.CancelAsync().ConfigureAwait(false);
						return;
					}
				}
			}
			catch (Exception failure) when (failure is ObjectDisposedException or SocketException)
			{
				await gone.CancelAsync().ConfigureAwait(false);
			}
		}
	}

	private sealed class BodyTooLargeException : Exception
	{
	}

	/// <summary>Reads from a connection with a look-ahead buffer, so that requests can follow one another.</summary>
	private sealed class ConnectionBuffer(NetworkStream stream)
	{
		private byte[] _data = new byte[8192];
		private int _start;
		private int _end;

		public NetworkStream Stream => stream;

		public async Task<bool> Fill(CancellationToken ct)
		{
			if (_start == _end)
				_start = _end = 0;
			if (_end == _data.Length)
			{
				if (_start > 0)
				{
					Buffer.BlockCopy(_data, _start, _data, 0, _end - _start);
					_end -= _start;
					_start = 0;
				}
				else
				{
					Array.Resize(ref _data, _data.Length * 2);
				}
			}
			var read = await stream.ReadAsync(_data.AsMemory(_end), ct).ConfigureAwait(false);
			_end += read;
			return read > 0;
		}

		public int Available => _end - _start;

		public int IndexOfHeaderEnd()
		{
			var span = _data.AsSpan(_start, _end - _start);
			return span.IndexOf("\r\n\r\n"u8);
		}

		public string TakeHeader(int length)
		{
			var text = Encoding.Latin1.GetString(_data, _start, length);
			_start += length + 4;
			return text;
		}

		public async Task<byte[]> TakeBody(long length, CancellationToken ct)
		{
			var body = new byte[length];
			var copied = 0;
			while (copied < length)
			{
				if (Available == 0 && !await Fill(ct).ConfigureAwait(false))
					throw new IOException("the connection closed inside a request body");
				var take = (int)Math.Min(Available, length - copied);
				Buffer.BlockCopy(_data, _start, body, copied, take);
				_start += take;
				copied += take;
			}
			return body;
		}

		public async Task<string> TakeLine(CancellationToken ct)
		{
			while (true)
			{
				var span = _data.AsSpan(_start, _end - _start);
				var index = span.IndexOf("\r\n"u8);
				if (index >= 0)
				{
					var line = Encoding.Latin1.GetString(_data, _start, index);
					_start += index + 2;
					return line;
				}
				if (Available > MaxHeaderBytes || !await Fill(ct).ConfigureAwait(false))
					throw new IOException("bad chunk");
			}
		}
	}

	private static async Task<HttpRequest?> ReadRequest(ConnectionBuffer buffer, CancellationToken stop)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
		int end;
		while (true)
		{
			end = buffer.IndexOfHeaderEnd();
			if (end >= 0)
				break;
			if (buffer.Available > MaxHeaderBytes)
				return null;
			if (buffer.Available > 0)
				timeout.CancelAfter(HeaderTimeout);
			if (!await buffer.Fill(timeout.Token).ConfigureAwait(false))
				return null;
		}
		var lines = buffer.TakeHeader(end).Split("\r\n");
		var requestLine = lines[0].Split(' ');
		if (requestLine.Length < 3)
			return null;
		var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		for (var index = 1; index < lines.Length; index++)
		{
			var colon = lines[index].IndexOf(':', StringComparison.Ordinal);
			if (colon > 0)
				headers[lines[index][..colon].Trim()] = lines[index][(colon + 1)..].Trim();
		}
		var target = requestLine[1];
		var query = target.IndexOf('?', StringComparison.Ordinal);
		var path = query >= 0 ? target[..query] : target;
		if (headers.TryGetValue("Expect", out var expect) && expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase))
			await buffer.Stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), stop).ConfigureAwait(false);
		byte[] body = [];
		if (headers.TryGetValue("Transfer-Encoding", out var encoding) && encoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
		{
			using var collected = new MemoryStream();
			while (true)
			{
				var sizeText = (await buffer.TakeLine(stop).ConfigureAwait(false)).Split(';')[0].Trim();
				if (!long.TryParse(sizeText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) || size < 0)
					throw new BodyTooLargeException();
				if (size == 0)
				{
					while ((await buffer.TakeLine(stop).ConfigureAwait(false)).Length > 0)
					{
					}
					break;
				}
				if (collected.Length + size > MaxRequestBytes)
					throw new BodyTooLargeException();
				collected.Write(await buffer.TakeBody(size, stop).ConfigureAwait(false));
				await buffer.TakeLine(stop).ConfigureAwait(false);
			}
			body = collected.ToArray();
		}
		else if (headers.TryGetValue("Content-Length", out var lengthText))
		{
			if (!long.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length > MaxRequestBytes)
				throw new BodyTooLargeException();
			body = await buffer.TakeBody(length, stop).ConfigureAwait(false);
		}
		var keep = requestLine[2].Equals("HTTP/1.1", StringComparison.OrdinalIgnoreCase);
		if (headers.TryGetValue("Connection", out var connection))
		{
			if (connection.Contains("close", StringComparison.OrdinalIgnoreCase))
				keep = false;
			else if (connection.Contains("keep-alive", StringComparison.OrdinalIgnoreCase))
				keep = true;
		}
		headers.TryGetValue("Host", out var host);
		return new HttpRequest(requestLine[0], path, host ?? "", headers, body, keep);
	}

	/// <summary>Answers a request. It returns false when the connection must be closed after it.</summary>
	/// <remarks>
	/// The server only binds loopback, so what remains is a web page in the user's browser reaching it. The Host check stops DNS
	/// rebinding. A request that carries an Origin header comes from a web page and must come from this machine. Every request has to
	/// present the configured bearer token; a server with no token refuses everything.
	/// </remarks>
	private async Task<bool> Handle(HttpRequest request, NetworkStream stream, CancellationToken ct)
	{
		var headers = new List<(string, string)>();
		if (!IsLoopbackHost(request.Host))
			return await WriteText(stream, 403, "forbidden host", headers, request.KeepAlive).ConfigureAwait(false);
		if (request.Headers.TryGetValue("Origin", out var origin) && origin != "")
		{
			if (!IsLoopbackOrigin(origin))
				return await WriteText(stream, 403, "forbidden origin", headers, request.KeepAlive).ConfigureAwait(false);
			headers.Add(("Access-Control-Allow-Origin", origin));
			headers.Add(("Vary", "Origin"));
			headers.Add(("Access-Control-Allow-Headers", "Content-Type, Accept, Authorization, Mcp-Session-Id, Mcp-Protocol-Version, Last-Event-ID"));
			headers.Add(("Access-Control-Allow-Methods", "GET, POST, DELETE, OPTIONS"));
		}
		if (request.Method == "OPTIONS")
			return await Write(stream, 204, "No Content", headers, [], request.KeepAlive).ConfigureAwait(false);
		var token = CurrentConfig().Token;
		if (token == "")
			return await WriteText(stream, 503, "the MCP token is not configured", headers, request.KeepAlive).ConfigureAwait(false);
		var given = request.Headers.TryGetValue("Authorization", out var authorization) ? (authorization.StartsWith("Bearer ", StringComparison.Ordinal) ? authorization[7..] : authorization) : "";
		if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(token)))
		{
			headers.Add(("WWW-Authenticate", "Bearer"));
			return await WriteText(stream, 401, "missing or wrong token", headers, request.KeepAlive).ConfigureAwait(false);
		}
		switch (request.Path)
		{
			case "/mcp":
				return await ServeMcp(request, stream, headers, ct).ConfigureAwait(false);
			case "/status":
				return await ServeStatus(request, stream, headers).ConfigureAwait(false);
			default:
				return await WriteText(stream, 404, "404 page not found", headers, request.KeepAlive).ConfigureAwait(false);
		}
	}

	internal static bool IsLoopbackHost(string hostPort)
	{
		var host = hostPort;
		if (hostPort.StartsWith('['))
		{
			var close = hostPort.IndexOf(']', StringComparison.Ordinal);
			host = close > 0 ? hostPort[..(close + 1)] : hostPort;
		}
		else if (hostPort.Count(':') == 1)
		{
			host = hostPort[..hostPort.IndexOf(':', StringComparison.Ordinal)];
		}
		host = host.Trim('[', ']');
		if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
			return true;
		return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
	}

	internal static bool IsLoopbackOrigin(string origin)
		=> Uri.TryCreate(origin, UriKind.Absolute, out var parsed) && (parsed.Scheme is "http" or "https") && IsLoopbackHost(parsed.Authority);

	private async Task<bool> ServeStatus(HttpRequest request, NetworkStream stream, List<(string, string)> headers)
	{
		var status = Status();
		var body = new JsonObject { ["name"] = _options.Name, ["version"] = _options.Version, ["frontendReady"] = status.FrontendReady, ["tools"] = status.Tools };
		return await WriteJson(stream, 200, body.ToWireString(), request.KeepAlive, headers).ConfigureAwait(false);
	}

	private async Task<bool> ServeMcp(HttpRequest request, NetworkStream stream, List<(string, string)> headers, CancellationToken ct)
	{
		switch (request.Method)
		{
			case "POST":
				return await ServePost(request, stream, headers, ct).ConfigureAwait(false);
			case "GET":
				return await ServeStream(request, stream, headers, ct).ConfigureAwait(false);
			case "DELETE":
				// Sessions are not tracked, so there is nothing to end.
				return await Write(stream, 200, "OK", headers, [], request.KeepAlive).ConfigureAwait(false);
			default:
				headers.Add(("Allow", "GET, POST, DELETE, OPTIONS"));
				return await WriteText(stream, 405, "method not allowed", headers, request.KeepAlive).ConfigureAwait(false);
		}
	}

	private async Task<bool> ServePost(HttpRequest request, NetworkStream stream, List<(string, string)> headers, CancellationToken ct)
	{
		var text = Encoding.UTF8.GetString(request.Body).Trim();
		JsonNode? body;
		try
		{
			body = JsonNode.Parse(text);
		}
		catch (JsonException)
		{
			body = null;
			text = "";
		}
		if (text == "")
			return await WriteJson(stream, 400, Rpc.Response(null, null, new RpcError(Rpc.ParseError, "request body is not valid JSON")).ToWireString(), request.KeepAlive, headers).ConfigureAwait(false);
		if (body is JsonArray batch)
		{
			if (batch.Count == 0)
				return await WriteJson(stream, 400, Rpc.Response(null, null, new RpcError(Rpc.InvalidRequest, "empty batch")).ToWireString(), request.KeepAlive, headers).ConfigureAwait(false);
			var responses = new JsonArray();
			foreach (var message in batch)
			{
				if (await HandleMessage(message, ct).ConfigureAwait(false) is { } response)
					responses.Add((JsonNode)response);
			}
			if (responses.Count == 0)
				return await Write(stream, 202, "Accepted", headers, [], request.KeepAlive).ConfigureAwait(false);
			return await WriteJson(stream, 200, responses.ToWireString(), request.KeepAlive, headers).ConfigureAwait(false);
		}
		var single = await HandleMessage(body, ct).ConfigureAwait(false);
		if (single is null)
			return await Write(stream, 202, "Accepted", headers, [], request.KeepAlive).ConfigureAwait(false);
		return await WriteJson(stream, 200, single.ToWireString(), request.KeepAlive, headers).ConfigureAwait(false);
	}

	/// <summary>Holds an event stream open for server-to-client notifications.</summary>
	private async Task<bool> ServeStream(HttpRequest request, NetworkStream stream, List<(string, string)> headers, CancellationToken ct)
	{
		if (!request.Headers.TryGetValue("Accept", out var accept) || !accept.Contains("text/event-stream", StringComparison.Ordinal))
		{
			headers.Add(("Allow", "POST, DELETE, OPTIONS"));
			return await WriteText(stream, 405, "this endpoint streams text/event-stream on GET", headers, request.KeepAlive).ConfigureAwait(false);
		}
		headers.Add(("Content-Type", "text/event-stream"));
		headers.Add(("Cache-Control", "no-cache"));
		headers.Add(("Connection", "close"));
		await WriteHead(stream, 200, "OK", headers).ConfigureAwait(false);
		var (messages, unsubscribe) = Subscribe();
		try
		{
			using var keepAlive = new PeriodicTimer(StreamKeepAlive);
			var tick = keepAlive.WaitForNextTickAsync(ct).AsTask();
			var next = messages.Reader.ReadAsync(ct).AsTask();
			while (true)
			{
				var done = await Task.WhenAny(tick, next).ConfigureAwait(false);
				string chunk;
				if (done == next)
				{
					chunk = "event: message\ndata: " + await next.ConfigureAwait(false) + "\n\n";
					next = messages.Reader.ReadAsync(ct).AsTask();
				}
				else
				{
					if (!await tick.ConfigureAwait(false))
						break;
					chunk = ": keep-alive\n\n";
					tick = keepAlive.WaitForNextTickAsync(ct).AsTask();
				}
				await stream.WriteAsync(Encoding.UTF8.GetBytes(chunk), ct).ConfigureAwait(false);
				await stream.FlushAsync(ct).ConfigureAwait(false);
			}
		}
		catch (Exception failure) when (failure is OperationCanceledException or IOException or ObjectDisposedException or ChannelClosedException)
		{
		}
		finally
		{
			unsubscribe();
		}
		return false;
	}

	private static Task<bool> WriteText(NetworkStream stream, int status, string text, List<(string, string)> headers, bool keep)
	{
		var copy = new List<(string, string)>(headers) { ("Content-Type", "text/plain; charset=utf-8"), ("X-Content-Type-Options", "nosniff") };
		return Write(stream, status, Reason(status), copy, Encoding.UTF8.GetBytes(text + "\n"), keep);
	}

	private static Task<bool> WriteJson(NetworkStream stream, int status, string json, bool keep, List<(string, string)>? headers = null)
	{
		var copy = new List<(string, string)>(headers ?? []) { ("Content-Type", "application/json") };
		return Write(stream, status, Reason(status), copy, Encoding.UTF8.GetBytes(json + "\n"), keep);
	}

	private static async Task<bool> Write(NetworkStream stream, int status, string reason, List<(string, string)> headers, byte[] body, bool keep)
	{
		var copy = new List<(string, string)>(headers);
		copy.Add(("Content-Length", body.Length.ToString(CultureInfo.InvariantCulture)));
		if (!keep)
			copy.Add(("Connection", "close"));
		await WriteHead(stream, status, reason, copy).ConfigureAwait(false);
		if (body.Length > 0)
			await stream.WriteAsync(body).ConfigureAwait(false);
		await stream.FlushAsync().ConfigureAwait(false);
		return keep;
	}

	private static async Task WriteHead(NetworkStream stream, int status, string reason, List<(string, string)> headers)
	{
		var head = new StringBuilder();
		head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status} {reason}\r\nDate: {DateTime.UtcNow:R}\r\n");
		foreach (var (name, value) in headers)
			head.Append(name).Append(": ").Append(value.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal)).Append("\r\n");
		head.Append("\r\n");
		await stream.WriteAsync(Encoding.Latin1.GetBytes(head.ToString())).ConfigureAwait(false);
		await stream.FlushAsync().ConfigureAwait(false);
	}

	private static string Reason(int status) => status switch
	{
		200 => "OK",
		202 => "Accepted",
		204 => "No Content",
		400 => "Bad Request",
		401 => "Unauthorized",
		403 => "Forbidden",
		404 => "Not Found",
		405 => "Method Not Allowed",
		503 => "Service Unavailable",
		_ => "Status",
	};
}
