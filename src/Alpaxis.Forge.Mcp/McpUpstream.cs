using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Mcp;

/// <summary>Names the program to start and explains why it stopped.</summary>
internal sealed class UpstreamCommand
{
	/// <summary>Names the program in messages.</summary>
	public string Label { get; init; } = "";

	/// <summary>Returns the executable and its arguments, looked up afresh for every start; throws <see cref="InvalidOperationException"/> with the reason when there is none.</summary>
	public Func<(string Command, string[] Arguments)> Resolve { get; init; } = () => ("", []);

	/// <summary>Turns an exit code and the tail of stderr into a reason a person can act on; empty when there is none.</summary>
	public Func<int, string, string>? Explain { get; init; }
}

/// <summary>A snapshot of an upstream for the settings dialog.</summary>
internal sealed class UpstreamState
{
	public bool Connected { get; init; }

	public bool Busy { get; init; }

	public string Resolved { get; init; } = "";

	public List<string>? Tools { get; init; }

	public string Error { get; init; } = "";
}

/// <summary>A failure to exchange a message with the child; Sent says whether the request had already been handed to it.</summary>
internal sealed class TransportError(string message, bool sent) : Exception(message)
{
	/// <summary>Whether the request left.</summary>
	public bool Sent { get; } = sent;
}

/// <summary>
/// A client for an MCP server that is re-exposed. The server is started as a child process and speaks one JSON-RPC message per line
/// on its stdio. It answers strictly in order, so one request is in flight at a time.
/// </summary>
internal sealed class McpUpstream
{
	/// <summary>Bounds initialize and tools/list, which never wait on the user.</summary>
	internal static TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(10);

	/// <summary>How long a client's tools/list waits for a refresh of the tools before it is answered with the list from before.</summary>
	internal static TimeSpan ListWait { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>How long a connection may sit unused before it is checked with a ping ahead of the next request.</summary>
	internal static TimeSpan IdleCheck { get; set; } = TimeSpan.FromSeconds(1);

	private static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(15);
	private static readonly TimeSpan ListTtl = TimeSpan.FromSeconds(5);
	private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan BusyWait = TimeSpan.FromMilliseconds(1500);
	private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(5);
	private const int MaxLine = 60 << 20;

	private readonly UpstreamCommand _command;
	private readonly string _version;
	private readonly Action<bool> _changed;
	private readonly SemaphoreSlim _lane = new(1, 1);
	private readonly object _gate = new();
	private UpstreamProc? _proc;
	private List<JsonObject> _tools = [];
	private HashSet<string> _names = [];
	private DateTime _listedAt = DateTime.MinValue;
	private DateTime _failedAt = DateTime.MinValue;
	private Task? _refreshing;
	private string _lastError = "";
	private string _resolved = "";
	private ulong _nextId;
	private bool _closed;

	public McpUpstream(UpstreamCommand command, string version, Action<bool>? changed)
	{
		_command = command;
		_version = version;
		_changed = changed ?? (_ => { });
	}

	/// <summary>The tools the upstream listed.</summary>
	internal List<JsonObject> ToolsSnapshot()
	{
		lock (_gate)
			return [.. _tools];
	}

	/// <summary>A snapshot for the settings dialog.</summary>
	public UpstreamState State()
	{
		lock (_gate)
		{
			var connected = _proc is { } proc && !proc.Done.IsCompleted;
			List<string>? tools = null;
			foreach (var raw in _tools)
				(tools ??= []).Add(McpServerTools.Name(raw));
			return new UpstreamState { Resolved = _resolved, Error = _lastError, Busy = _lane.CurrentCount == 0, Connected = connected, Tools = tools };
		}
	}

	/// <summary>Whether the upstream listed a tool of this name the last time it was asked.</summary>
	public bool Has(string name)
	{
		lock (_gate)
			return _names.Contains(name);
	}

	/// <summary>Closes the connection for good.</summary>
	public void Close()
	{
		UpstreamProc? proc;
		lock (_gate)
		{
			_closed = true;
			proc = _proc;
			_proc = null;
		}
		proc?.Kill();
	}

	private async Task<bool> Acquire(CancellationToken ct, TimeSpan wait)
	{
		try
		{
			return await _lane.WaitAsync(wait > TimeSpan.Zero ? wait : Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			return false;
		}
	}

	private void Release() => _lane.Release();

	/// <summary>
	/// Returns the upstream's tools for a client's tools/list. A list that is still fresh, or the lack of one right after a failure, is
	/// returned as it is. Otherwise the list is refreshed in the background and the client waits for that only briefly: a new list that
	/// arrives later is announced with a list_changed notification.
	/// </summary>
	public async Task<List<JsonObject>> ListedAsync(CancellationToken ct)
	{
		Task done;
		lock (_gate)
		{
			var fresh = _listedAt != DateTime.MinValue && DateTime.UtcNow - _listedAt < ListTtl;
			var backingOff = _failedAt != DateTime.MinValue && DateTime.UtcNow - _failedAt < RetryAfter;
			if (fresh || backingOff || _closed)
				return [.. _tools];
			// A call is in flight and may be waiting on the user: the list from before will do.
			if (_refreshing is null && _lane.CurrentCount == 0)
				return [.. _tools];
			done = _refreshing ?? StartRefreshLocked();
		}
		try
		{
			await done.WaitAsync(ListWait, ct).ConfigureAwait(false);
		}
		catch (Exception failure) when (failure is TimeoutException or OperationCanceledException)
		{
		}
		lock (_gate)
			return [.. _tools];
	}

	/// <summary>Starts a refresh of the tool list in the background, one at a time. The caller holds the gate.</summary>
	private Task StartRefreshLocked()
	{
		if (_refreshing is not null)
			return _refreshing;
		var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_refreshing = source.Task;
		_ = Task.Run(async () =>
		{
			try
			{
				await RefreshAsync().ConfigureAwait(false);
			}
			finally
			{
				lock (_gate)
					_refreshing = null;
				source.SetResult();
			}
		});
		return source.Task;
	}

	/// <summary>
	/// Asks the upstream for its tools and records them. It runs on its own clock rather than a caller's: the list is shared, and one
	/// client hanging up must not cost the others their tools.
	/// </summary>
	public async Task<List<JsonObject>> RefreshAsync()
	{
		using var timeout = new CancellationTokenSource(BusyWait + 3 * HandshakeTimeout);
		var ct = timeout.Token;
		// A call in flight may be waiting on the user; do not queue the list behind it.
		if (!await Acquire(ct, BusyWait).ConfigureAwait(false))
		{
			lock (_gate)
				return [.. _tools];
		}
		try
		{
			UpstreamProc proc;
			try
			{
				proc = await ConnectAsync().ConfigureAwait(false);
			}
			catch (InvalidOperationException failure)
			{
				SetTools(null, failure.Message);
				return [];
			}
			var (result, error, transport) = await RoundTripAsync(ct, proc, "tools/list", new JsonObject(), HandshakeTimeout).ConfigureAwait(false);
			if (transport is not null)
			{
				Drop(proc);
				SetTools(null, transport.Message);
				return [];
			}
			// An answer that is not a list is not a lost connection: the tools known so far stay.
			if (error is not null)
				return SetProblem(error.Message);
			if (result?["tools"] is not JsonArray listed)
				return SetProblem(_command.Label + " sent a tool list that could not be read");
			var tools = new List<JsonObject>();
			foreach (var raw in listed)
			{
				if (raw is JsonObject obj && McpServerTools.Name(obj) != "")
					tools.Add((JsonObject)obj.DeepClone());
			}
			SetTools(tools, "");
			return tools;
		}
		finally
		{
			Release();
		}
	}

	/// <summary>Records a new tool list and announces it when the set of names changed.</summary>
	private void SetTools(List<JsonObject>? tools, string problem)
	{
		tools ??= [];
		var names = new HashSet<string>();
		foreach (var raw in tools)
			names.Add(McpServerTools.Name(raw));
		bool same;
		bool sameError;
		bool closed;
		lock (_gate)
		{
			same = names.SetEquals(_names);
			sameError = problem == _lastError;
			_tools = tools;
			_names = names;
			_lastError = problem;
			if (problem == "")
			{
				_listedAt = DateTime.UtcNow;
				_failedAt = DateTime.MinValue;
			}
			else
			{
				_listedAt = DateTime.MinValue;
				_failedAt = DateTime.UtcNow;
			}
			closed = _closed;
		}
		if ((!same || !sameError) && !closed)
			_ = Task.Run(() => _changed(!same));
	}

	/// <summary>Records why the tool list could not be refreshed, keeping the list there is.</summary>
	private List<JsonObject> SetProblem(string problem)
	{
		bool changed;
		List<JsonObject> tools;
		bool closed;
		lock (_gate)
		{
			changed = problem != _lastError;
			_lastError = problem;
			_failedAt = DateTime.UtcNow;
			tools = [.. _tools];
			closed = _closed;
		}
		if (changed && !closed)
			_ = Task.Run(() => _changed(false));
		return tools;
	}

	/// <summary>Runs one tool and returns the upstream's answer unchanged: a result, or the JSON-RPC error it gave. Problems reaching the program become an internal error.</summary>
	public async Task<RpcOutcome> CallAsync(CancellationToken ct, string name, JsonNode? arguments)
	{
		var label = _command.Label;
		// Calls wait their turn: the upstream answers one request at a time.
		if (!await Acquire(ct, TimeSpan.Zero).ConfigureAwait(false))
			return RpcOutcome.Fail(Rpc.InternalError, "the request was given up on while it waited for an earlier " + label + " request to finish (that one may be waiting for an answer in " + label + "'s window); it was not sent");
		var refreshAfter = false;
		try
		{
			var parameters = new JsonObject { ["name"] = name, ["arguments"] = arguments?.DeepClone() ?? new JsonObject() };
			for (var attempt = 0; ; attempt++)
			{
				UpstreamProc proc;
				try
				{
					proc = await ConnectAsync().ConfigureAwait(false);
				}
				catch (InvalidOperationException failure)
				{
					SetTools(null, failure.Message);
					return RpcOutcome.Fail(Rpc.InternalError, failure.Message);
				}
				var (result, error, transport) = await RoundTripAsync(ct, proc, "tools/call", parameters, CallTimeout).ConfigureAwait(false);
				if (transport is null)
				{
					lock (_gate)
					{
						if (error is not null && error.Code == Rpc.InvalidParams)
						{
							// The tool may have been switched off since it was listed: ask again next time.
							_listedAt = DateTime.MinValue;
						}
						// A call that got through while no list is known (the program was started after the last attempt to list
						// failed) is the moment to fetch one: clients are then told the tools are back. It runs once this call has
						// let go of the lane.
						if (_listedAt == DateTime.MinValue && _tools.Count == 0 && !_closed)
							refreshAfter = true;
					}
					return new RpcOutcome(result, error);
				}
				Drop(proc);
				// A request that never left can be sent again; one that left may have been carried out.
				if (!transport.Sent && attempt == 0)
					continue;
				return RpcOutcome.Fail(Rpc.InternalError, transport.Message);
			}
		}
		finally
		{
			Release();
			if (refreshAfter)
			{
				lock (_gate)
				{
					_failedAt = DateTime.MinValue;
					StartRefreshLocked();
				}
			}
		}
	}

	/// <summary>
	/// Returns a running, initialized child, starting one if needed. The caller holds the lane. The check and the handshake are quick
	/// and never wait on the user, so they run on their own clock: a caller that gives up must not take a working connection with it.
	/// </summary>
	private async Task<UpstreamProc> ConnectAsync()
	{
		UpstreamProc? proc;
		bool closed;
		lock (_gate)
		{
			proc = _proc;
			closed = _closed;
		}
		if (closed)
			throw new InvalidOperationException("the " + _command.Label + " bridge is turned off");
		if (proc is not null)
		{
			if (proc.Done.IsCompleted)
			{
				Drop(proc);
			}
			else
			{
				if (DateTime.UtcNow - proc.Used < IdleCheck)
					return proc;
				// Any answer, even a refusal, shows the connection works.
				var (_, _, ping) = await RoundTripAsync(CancellationToken.None, proc, "ping", new JsonObject(), PingTimeout).ConfigureAwait(false);
				if (ping is null)
					return proc;
				Drop(proc);
			}
		}
		var (command, arguments) = _command.Resolve();
		lock (_gate)
			_resolved = command;
		try
		{
			proc = UpstreamProc.Start(command, arguments);
		}
		catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
		{
			throw new InvalidOperationException("could not start " + command + ": " + failure.Message, failure);
		}
		var init = new JsonObject
		{
			["protocolVersion"] = "2025-06-18",
			["capabilities"] = new JsonObject(),
			["clientInfo"] = new JsonObject { ["name"] = "forge", ["title"] = "Alpaxis Forge", ["version"] = _version },
		};
		var (_, rpcError, transportError) = await RoundTripAsync(CancellationToken.None, proc, "initialize", init, HandshakeTimeout).ConfigureAwait(false);
		if (transportError is not null)
		{
			proc.Kill();
			throw new InvalidOperationException(transportError.Message);
		}
		if (rpcError is not null)
		{
			proc.Kill();
			throw new InvalidOperationException(_command.Label + " refused the connection: " + rpcError.Message);
		}
		await proc.SendAsync(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","method":"notifications/initialized"}""")).ConfigureAwait(false);
		bool recovered;
		lock (_gate)
		{
			if (_closed)
			{
				proc.Kill();
				throw new InvalidOperationException("the " + _command.Label + " bridge is turned off");
			}
			_proc = proc;
			recovered = _lastError != "";
			_lastError = "";
			_failedAt = DateTime.MinValue;
		}
		if (recovered)
			_ = Task.Run(() => _changed(false));
		return proc;
	}

	/// <summary>Forgets a child that can no longer be used and makes sure it is gone.</summary>
	private void Drop(UpstreamProc proc)
	{
		lock (_gate)
		{
			if (_proc == proc)
				_proc = null;
		}
		proc.Kill();
	}

	/// <summary>Sends one request and waits for its answer. The caller holds the lane. After a transport error the child is out of step and must be dropped.</summary>
	private async Task<(JsonNode? Result, RpcError? Error, TransportError? Transport)> RoundTripAsync(CancellationToken ct, UpstreamProc proc, string method, JsonNode parameters, TimeSpan timeout)
	{
		var label = _command.Label;
		string id;
		lock (_gate)
		{
			_nextId++;
			id = "forge-" + _nextId.ToString(CultureInfo.InvariantCulture);
		}
		var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters.DeepClone() }.ToWireString();
		var bytes = Encoding.UTF8.GetBytes(message);
		if (bytes.Length > MaxLine)
			return (null, new RpcError(Rpc.InvalidParams, string.Create(CultureInfo.InvariantCulture, $"the request is {bytes.Length >> 20} MB, more than {label} accepts in one message ({MaxLine >> 20} MB)")), null);
		// The write runs beside the wait, so a child that has stopped reading cannot hold the caller past its timeout. Giving up kills the
		// child, which ends the write.
		var written = false;
		Task<bool>? writing = proc.SendAsync(bytes);
		var expired = Task.Delay(timeout, CancellationToken.None);
		var cancelled = new TaskCompletionSource();
		using var registration = ct.Register(() => cancelled.TrySetResult());
		// A read that is still waiting when the exchange ends must not take the next message from a later exchange.
		using var abandon = new CancellationTokenSource();
		Task<byte[]>? line = null;
		try
		{
			while (true)
			{
				line ??= proc.Lines.Reader.ReadAsync(abandon.Token).AsTask();
				var waits = new List<Task> { line, proc.Done, expired, cancelled.Task };
				if (writing is not null)
					waits.Add(writing);
				var finished = await Task.WhenAny(waits).ConfigureAwait(false);
				if (finished == writing)
				{
					if (!await writing.ConfigureAwait(false))
						return (null, null, new TransportError(await proc.ReasonAsync(_command, label + " closed the connection").ConfigureAwait(false), false));
					written = true;
					writing = null;
				}
				else if (finished == line)
				{
					var data = await line.ConfigureAwait(false);
					line = null;
					JsonObject? response;
					try
					{
						response = JsonNode.Parse(data) as JsonObject;
					}
					catch (System.Text.Json.JsonException)
					{
						continue;
					}
					if (response is null)
						continue;
					var answered = response["id"] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";
					// A request that could not be parsed is answered without its id; with one request in flight, that answer can only be
					// for this one.
					var unparsed = response["error"] is not null && response["id"] is null;
					if (answered != id && !unparsed)
						continue;
					proc.Touch();
					if (response["error"] is JsonObject error)
						return (null, RpcError.FromJson(error), null);
					return (response["result"]?.DeepClone() ?? new JsonObject(), null, null);
				}
				else if (finished == proc.Done)
				{
					// A request the child never finished reading cannot have been carried out, and may be sent again. The write may have
					// ended in the same instant the child did: take its result first, and when in doubt count the request as sent.
					if (writing is not null)
					{
						var settled = await Task.WhenAny(writing, Task.Delay(200)).ConfigureAwait(false);
						written = settled != writing || await writing.ConfigureAwait(false);
					}
					return (null, null, new TransportError(await proc.ReasonAsync(_command, label + " closed the connection before answering").ConfigureAwait(false), written));
				}
				else if (finished == expired)
				{
					return (null, null, new TransportError(label + " did not answer " + method + " within " + Rpc.Duration(timeout) + "; if it is asking a question in its own window, the request is still carried out once that is allowed", true));
				}
				else
				{
					return (null, null, new TransportError("the request was cancelled here, but " + label + " cannot be told to stop: if it is asking a question in its own window, the request is still carried out once that is allowed", true));
				}
			}
		}
		finally
		{
			await abandon.CancelAsync().ConfigureAwait(false);
		}
	}

	/// <summary>One running child process, for the handshake that needs no answer.</summary>
	internal sealed class UpstreamProc
	{
		private readonly Process _process;
		private readonly CancellationTokenSource _quit = new();
		private readonly SemaphoreSlim _writeGate = new(1, 1);
		private readonly StringBuilder _stderr = new();
		private readonly object _stateGate = new();
		private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private int _killed;
		private long _usedTicks = DateTime.MinValue.Ticks;

		private UpstreamProc(Process process)
		{
			_process = process;
			Lines = Channel.CreateUnbounded<byte[]>();
		}

		/// <summary>The child's answers, one message each.</summary>
		public Channel<byte[]> Lines { get; }

		/// <summary>Completes once the child has exited.</summary>
		public Task Done => _done.Task;

		/// <summary>The exit code, valid once <see cref="Done"/> has completed (-1 when the child was killed).</summary>
		public int Exit { get; private set; }

		/// <summary>When the child last answered.</summary>
		public DateTime Used => new(Interlocked.Read(ref _usedTicks), DateTimeKind.Utc);

		public static UpstreamProc Start(string command, string[] arguments)
		{
			var process = Process.Start(McpProcesses.Helper(command, arguments)) ?? throw new InvalidOperationException("the program did not start");
			var proc = new UpstreamProc(process);
			_ = Task.Run(() => proc.ReadLoop());
			_ = Task.Run(() => proc.ReadStderr());
			return proc;
		}

		private async Task ReadStderr()
		{
			try
			{
				var buffer = new char[1024];
				while (true)
				{
					var read = await _process.StandardError.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
					if (read == 0)
						return;
					lock (_stateGate)
					{
						_stderr.Append(buffer, 0, read);
						if (_stderr.Length > TailLimit)
							_stderr.Remove(0, _stderr.Length - TailLimit);
					}
				}
			}
			catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
			{
			}
		}

		private const int TailLimit = 4 << 10;

		private async Task ReadLoop()
		{
			try
			{
				var stream = _process.StandardOutput.BaseStream;
				var pending = new List<byte>();
				var buffer = new byte[64 << 10];
				while (true)
				{
					var read = await stream.ReadAsync(buffer.AsMemory(), _quit.Token).ConfigureAwait(false);
					if (read == 0)
						break;
					var start = 0;
					for (var index = 0; index < read; index++)
					{
						if (buffer[index] != (byte)'\n')
							continue;
						pending.AddRange(buffer.AsSpan(start, index - start));
						Emit(pending);
						pending.Clear();
						start = index + 1;
					}
					pending.AddRange(buffer.AsSpan(start, read - start));
					// A line too long to accept ends the child's use.
					if (pending.Count > MaxLine + (4 << 20))
						break;
				}
				if (pending.Count > 0 && pending.Count <= MaxLine + (4 << 20))
					Emit(pending);
			}
			catch (Exception failure) when (failure is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
			{
			}
			// Reading stopped on end of output or on a line too long to accept; either way the child is of no further use.
			Kill();
			try
			{
				await _process.WaitForExitAsync().ConfigureAwait(false);
				Exit = _process.ExitCode;
			}
			catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception)
			{
				Exit = -1;
			}
			if (_killed == 1 && Exit != 0)
				Exit = -1;
			_done.TrySetResult();
		}

		private void Emit(List<byte> line)
		{
			var message = Trim(line);
			if (message.Length > 0)
				Lines.Writer.TryWrite(message);
		}

		private static byte[] Trim(List<byte> line)
		{
			var start = 0;
			var end = line.Count;
			while (start < end && line[start] is (byte)' ' or (byte)'\t' or (byte)'\r')
				start++;
			while (end > start && line[end - 1] is (byte)' ' or (byte)'\t' or (byte)'\r')
				end--;
			return line.GetRange(start, end - start).ToArray();
		}

		/// <summary>Records that the child just answered.</summary>
		public void Touch() => Interlocked.Exchange(ref _usedTicks, DateTime.UtcNow.Ticks);

		/// <summary>Writes one message and its newline; false when the child is gone.</summary>
		public async Task<bool> SendAsync(byte[] message)
		{
			await _writeGate.WaitAsync().ConfigureAwait(false);
			try
			{
				if (_done.Task.IsCompleted)
					return false;
				var line = new byte[message.Length + 1];
				message.CopyTo(line, 0);
				line[^1] = (byte)'\n';
				await _process.StandardInput.BaseStream.WriteAsync(line).ConfigureAwait(false);
				await _process.StandardInput.BaseStream.FlushAsync().ConfigureAwait(false);
				return true;
			}
			catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
			{
				return false;
			}
			finally
			{
				_writeGate.Release();
			}
		}

		/// <summary>Stops the child.</summary>
		public void Kill()
		{
			if (Interlocked.Exchange(ref _killed, 1) == 1)
				return;
			_quit.Cancel();
			try
			{
				_process.StandardInput.Close();
			}
			catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
			{
			}
			try
			{
				if (!_process.HasExited)
					_process.Kill();
			}
			catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception)
			{
			}
		}

		/// <summary>Explains why the child is gone, preferring what the command knows about its exit code.</summary>
		public async Task<string> ReasonAsync(UpstreamCommand command, string fallback)
		{
			var settled = await Task.WhenAny(_done.Task, Task.Delay(500)).ConfigureAwait(false);
			if (settled != _done.Task)
				return fallback;
			string stderr;
			lock (_stateGate)
				stderr = _stderr.ToString().Trim();
			if (command.Explain is not null && command.Explain(Exit, stderr) is { Length: > 0 } explained)
				return explained;
			return stderr != "" ? fallback + ": " + stderr : fallback;
		}
	}
}
