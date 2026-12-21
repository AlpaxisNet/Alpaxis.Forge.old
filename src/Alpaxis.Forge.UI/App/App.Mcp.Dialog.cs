using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly ScrollState _mcpScroll = new();
	private readonly Dictionary<string, (string Text, int Width, List<string> Rows)> _mcpSnippets = [];
	private bool _mcpEnabled;
	private bool _mcpRemote;
	private int _mcpMax;
	private string _mcpRemoteMessage = "";
	private string _mcpCopied = "";

	/// <summary>Whether the MCP dialog is open.</summary>
	public bool McpOpen { get; set; }

	/// <summary>Closes the MCP dialog.</summary>
	public void CloseMcp() => McpOpen = false;

	/// <summary>Opens the MCP dialog, or closes it when it is open.</summary>
	private void ToggleMcp()
	{
		if (McpOpen)
		{
			McpOpen = false;
			return;
		}
		CloseModals();
		McpOpen = true;
		_mcpScroll.Offset = 0;
		_mcpRemoteMessage = "";
		_mcpCopied = "";
		MarkMcpStale();
		var status = McpStatusNow();
		_mcpEnabled = status.Enabled;
		_mcpRemote = status.RemoteControl.Enabled;
		foreach (var id in new[] { "mcp.port", "mcp.token", "mcp.program" })
			_inputs.Remove(id);
	}

	private void MarkMcpStale() => System.Threading.Interlocked.Exchange(ref _mcpStale, 1);

	/// <summary>Draws the MCP dialog: the state of the server, its settings, how to connect an agent, the bridge to Remote Control and the latest tool calls.</summary>
	private void DrawMcp(UiContext c, RectI window)
	{
		if (!McpOpen)
			return;
		ModalBlockOnly(c, window);
		var status = McpStatusNow();
		var width = Math.Min(c.Dp(560), window.Dx * 92 / 100);
		var height = Math.Min(_mcpMax + c.Dp(92), window.Dy * 86 / 100);
		if (_mcpMax == 0)
		{
			height = window.Dy * 86 / 100;
			c.Invalidate();
		}
		var r = RectI.From(0, 0, width, height).Add(new PointI(window.Min.X + (window.Dx - width) / 2, window.Min.Y + (window.Dy - height) / 2));
		var outside = Area("mcp.outside").Update(c.Frame, window, PointerCursor.Default);
		if (outside.Clicked)
		{
			McpOpen = false;
			return;
		}
		Area("mcp.box").Update(c.Frame, r, PointerCursor.Default);
		c.MarkRect("mcp.dialog", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, Rgba.Rgb(0x1a1a1a));
		c.TextMid(RectI.From(r.Min.X + c.Dp(16), r.Min.Y + c.Dp(2), r.Max.X, r.Min.Y + c.Dp(40)), "MCP Server", 13, Rgba.Rgb(0xc0c0c0), TextAlign.Start);
		var body = RectI.From(r.Min.X + c.Dp(2), r.Min.Y + c.Dp(40), r.Max.X - c.Dp(2), r.Max.Y - c.Dp(50));
		c.MarkRect("mcp.body", body);
		var left = body.Min.X + c.Dp(12);
		var right = body.Max.X - c.Dp(14);
		c.WithClip(body, () => DrawMcpBody(c, status, body, left, right));
		var delta = Area("mcp.scroll").UpdateScroll(c.Frame, body);
		_mcpScroll.Offset = Clamp(_mcpScroll.Offset + delta, 0, Math.Max(0, _mcpMax - body.Dy));
		ScrollBar(c, "mcp.bar", body, _mcpScroll, _mcpMax);
		c.Fill(RectI.From(r.Min.X + c.Dp(2), r.Max.Y - c.Dp(50), r.Max.X - c.Dp(2), r.Max.Y - c.Dp(49)), Rgba.Rgb(0x0a0a0a));
		c.TextMid(RectI.From(r.Min.X + c.Dp(14), r.Max.Y - c.Dp(49), r.Max.X - c.Dp(90), r.Max.Y - c.Dp(2)), "Lets AI agents drive Forge.", 12, Rgba.Rgb(0x888888), TextAlign.Start);
		if (c.Button(Bs("mcp.close"), RectI.From(r.Max.X - c.Dp(80), r.Max.Y - c.Dp(38), r.Max.X - c.Dp(14), r.Max.Y - c.Dp(12)), "Close", new ButtonOptions()))
			McpOpen = false;
	}

	private void DrawMcpBody(UiContext c, McpStatus status, RectI body, int left, int right)
	{
		var server = _mcpHost?.McpServer;
		var y = body.Min.Y + c.Dp(12) - _mcpScroll.Offset;
		var grey = Rgba.Rgb(0xaaaaaa);
		var faint = Rgba.Rgb(0x888888);
		var ink = c.Th.Text;
		var font = c.Metrics.FontName;
		int Measure(string text, string face) => c.Measure(text, 12, face, 1 << 20, TextAlign.Start).X;
		void Line(params (string Text, Rgba Color)[] parts)
		{
			var x = left;
			foreach (var (text, color) in parts)
			{
				c.TextMid(RectI.From(x, y, right, y + c.Dp(18)), text, 12, color, TextAlign.Start);
				x += Measure(text, font);
			}
			y += c.Dp(18);
		}
		void Note(string text, Rgba color)
		{
			foreach (var row in c.WrapFast(text, 12, font, right - left))
				Line((row, color));
		}
		bool Button(string id, string label, RectI rect)
		{
			c.MarkRect(id, rect);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			c.Fill(rect, info.Hover ? Rgba.Rgb(0x454545) : Rgba.Rgb(0x3a3a3a));
			c.Stroke(rect, 1, Rgba.Rgb(0x0a0a0a));
			c.Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Max.X, rect.Min.Y + 1), Rgba.Rgb(0x555555));
			c.Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Min.X + 1, rect.Max.Y), Rgba.Rgb(0x555555));
			c.TextMid(rect, label, 12, Rgba.Rgb(0xdddddd), TextAlign.Center);
			return info.Clicked && Area(id).LastPos.In(body);
		}
		int Check(string id, string label, int x, ref bool value)
		{
			var box = RectI.From(x, y, x + c.Dp(26) + c.Measure(label, c.Metrics.BodySize, font, 1 << 20, TextAlign.Start).X, y + c.Dp(24));
			value = c.Checkbox(Bs(id), box, label, value);
			return box.Max.X + c.Dp(14);
		}
		string Field(string id, string text, string hint, RectI rect) => c.InputSized(Input(id), rect, text, hint, 12, 8).Text.Trim();
		if (status.Error != "")
			Note(status.Error, Rgba.Rgb(0xff7b72));
		else if (status.Running)
			Line(("Running", Rgba.Rgb(0x56d364)), (" at " + status.Url, ink));
		else
			Line(("Off", grey));
		y += c.Dp(4);
		var client = status.Client != "" ? "last client: " + status.Client : "no agent has connected yet";
		Line((string.Create(CultureInfo.InvariantCulture, $"{status.Tools} tools · {client}"), grey));
		y += c.Dp(12);
		var x = Check("mcp.enabled", "Enabled", left, ref _mcpEnabled);
		c.TextMid(RectI.From(x, y, right, y + c.Dp(24)), "Port", 12, ink, TextAlign.Start);
		x += Measure("Port", font) + c.Dp(6);
		var port = Field("mcp.port", status.Port.ToString(CultureInfo.InvariantCulture), "", RectI.From(x, y, x + c.Dp(70), y + c.Dp(24)));
		x += c.Dp(84);
		c.TextMid(RectI.From(x, y, right, y + c.Dp(24)), "Token", 12, ink, TextAlign.Start);
		x += Measure("Token", font) + c.Dp(6);
		var token = Field("mcp.token", status.Token, "required", RectI.From(x, y, right - c.Dp(76), y + c.Dp(24)));
		if (Button("mcp.apply", "Apply", RectI.From(right - c.Dp(62), y, right, y + c.Dp(24))) && server is not null)
		{
			var config = server.Config();
			config.Enabled = _mcpEnabled;
			config.Token = token;
			config.Port = int.TryParse(port, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;
			server.Configure(config, out var problem);
			if (problem != "")
				_status = problem;
			MarkMcpStale();
			_inputs.Remove("mcp.port");
			_inputs.Remove("mcp.token");
		}
		y += c.Dp(30);
		Note("The server only accepts connections from programs on this computer. Every client must send the token as a Bearer authorization header.", faint);
		void Snippet(string id, string label, string text)
		{
			y += c.Dp(10);
			Line((label, grey));
			y += c.Dp(4);
			var wrapWidth = right - left - c.Dp(90);
			if (!_mcpSnippets.TryGetValue(id, out var cached) || cached.Text != text || cached.Width != wrapWidth)
			{
				var rows = new List<string>();
				foreach (var line in text.Split('\n'))
				{
					var raw = line;
					while (raw != "")
					{
						var n = raw.Length;
						while (n > 1 && Measure(raw[..n], "monospace") > wrapWidth)
							n--;
						rows.Add(raw[..n]);
						raw = raw[n..];
					}
				}
				_mcpSnippets[id] = cached = (text, wrapWidth, rows);
			}
			var lines = cached.Rows;
			var box = RectI.From(left, y, right - c.Dp(66), y + lines.Count * c.Dp(15) + c.Dp(12));
			c.Fill(box, Rgba.Rgb(0x1a1a1a));
			c.Stroke(box, 1, Rgba.Rgb(0x3a3a3a));
			for (var index = 0; index < lines.Count; index++)
				c.TextFont(RectI.From(box.Min.X + c.Dp(8), box.Min.Y + c.Dp(6) + index * c.Dp(15), box.Max.X, box.Min.Y + c.Dp(21) + index * c.Dp(15)), lines[index], 11, "monospace", ink, TextAlign.Start);
			var caption = _mcpCopied == id ? "Copied" : "Copy";
			if (Button(id, caption, RectI.From(right - c.Dp(60), y, right, y + c.Dp(24))))
			{
				c.Frame.Keys.ClipboardOut = text;
				_mcpCopied = id;
			}
			y = box.Max.Y;
		}
		if (status.Running)
		{
			Snippet("mcp.copy.claude", "Claude Code", $"claude mcp add --transport http forge {status.Url} --header \"Authorization: Bearer {status.Token}\"");
			Snippet("mcp.copy.http", "Clients that connect over HTTP", status.Url + "\nAuthorization: Bearer " + status.Token);
		}
		Snippet("mcp.copy.stdio", "Clients that start a command (Claude Desktop, Cursor, ...)", StdioClientConfig());
		y += c.Dp(14);
		c.Fill(RectI.From(left, y, right, y + 1), Rgba.Rgb(0x2a2a2a));
		y += c.Dp(10);
		Line(("Remote Control", Rgba.Rgb(0xc0c0c0)));
		y += c.Dp(4);
		Note("Also gives agents the tools of Remote Control (rc_...), so what they build here can be sent to the game server Remote Control is connected to. Those tools act on the live server. Remote Control decides what is allowed and asks you before a change: see its Options > MCP, which must be turned on there too.", faint);
		y += c.Dp(8);
		x = Check("mcp.rc.enabled", "Offer Remote Control's tools", left, ref _mcpRemote);
		var remote = status.RemoteControl;
		c.TextMid(RectI.From(x, y, right, y + c.Dp(24)), "Program", 12, ink, TextAlign.Start);
		x += Measure("Program", font) + c.Dp(6);
		var hint = remote.Resolved != "" ? remote.Resolved : "found automatically";
		var program = Field("mcp.program", remote.Command, hint, RectI.From(x, y, right - c.Dp(76), y + c.Dp(24)));
		if (Button("mcp.rc.apply", "Apply", RectI.From(right - c.Dp(62), y, right, y + c.Dp(24))))
			ApplyRemoteControl(_mcpRemote, program);
		y += c.Dp(30);
		if (_mcpRemoteMessage != "")
		{
			Note(_mcpRemoteMessage, Rgba.Rgb(0xff7b72));
		}
		else if (!remote.Enabled)
		{
			Line(("Off", grey));
		}
		else if (remote.Connected)
		{
			var busy = remote.Busy ? " · waiting for Remote Control" : "";
			Line(("Connected", Rgba.Rgb(0x56d364)), (string.Create(CultureInfo.InvariantCulture, $" · {remote.Tools.Count} tools{busy}"), ink));
		}
		else if (remote.Error != "")
		{
			Note(remote.Error, Rgba.Rgb(0xff7b72));
		}
		else
		{
			Line(("Not connected yet: it connects when an agent first asks", grey));
		}
		y += c.Dp(12);
		Line(("Recent tool calls", grey));
		y += c.Dp(4);
		IReadOnlyList<McpActivity> recent = _mcpHost is null ? [] : _mcpHost.McpRegistry.Recent(8).Calls;
		var list = RectI.From(left, y, right, y + Math.Max(1, recent.Count) * c.Dp(20) + c.Dp(8));
		c.Fill(list, Rgba.Rgb(0x1a1a1a));
		c.Stroke(list, 1, Rgba.Rgb(0x3a3a3a));
		if (recent.Count == 0)
			c.TextFont(RectI.From(list.Min.X + c.Dp(8), list.Min.Y + c.Dp(7), list.Max.X, list.Max.Y), "None yet", 11, "monospace", Rgba.Rgb(0x777777), TextAlign.Start);
		for (var index = 0; index < recent.Count; index++)
		{
			var entry = recent[index];
			var row = RectI.From(list.Min.X + c.Dp(8), list.Min.Y + c.Dp(6) + index * c.Dp(20), list.Max.X - c.Dp(8), list.Min.Y + c.Dp(26) + index * c.Dp(20));
			var (state, color) = entry.Ok ? ("ok", Rgba.Rgb(0x56d364)) : ("failed", Rgba.Rgb(0xff7b72));
			c.TextFont(row, state, 11, "monospace", color, TextAlign.Start);
			c.TextFont(RectI.From(row.Min.X + c.Dp(52), row.Min.Y, row.Max.X, row.Max.Y), entry.Tool, 11, "monospace", ink, TextAlign.Start);
			c.TextFont(row, string.Create(CultureInfo.InvariantCulture, $"{entry.Ms} ms"), 11, "monospace", faint, TextAlign.End);
		}
		_mcpMax = list.Max.Y + c.Dp(14) + _mcpScroll.Offset - body.Min.Y;
	}

	/// <summary>The settings a client that starts a command needs to reach this program through the stdio bridge.</summary>
	private static string StdioClientConfig()
	{
		var executable = Environment.ProcessPath is { Length: > 0 } path ? path : "AlpaxisForge";
		using var buffer = new MemoryStream();
		using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
		{
			writer.WriteStartObject();
			writer.WriteStartObject("mcpServers");
			writer.WriteStartObject("forge");
			writer.WriteString("command", executable);
			writer.WriteStartArray("args");
			writer.WriteStringValue("--mcp-stdio");
			writer.WriteEndArray();
			writer.WriteEndObject();
			writer.WriteEndObject();
			writer.WriteEndObject();
		}
		return Encoding.UTF8.GetString(buffer.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
	}

	/// <summary>Turns the bridge to Remote Control on or off and connects it in the background.</summary>
	/// <param name="enabled">Whether the bridge is on.</param>
	/// <param name="command">The path of the Remote Control executable; empty to look for it.</param>
	private void ApplyRemoteControl(bool enabled, string command)
	{
		var server = _mcpHost?.McpServer;
		if (server is null)
			return;
		_mcpRemoteMessage = "";
		if (enabled && McpServer.CheckRemoteControlPath(command) is { Length: > 0 } reason)
		{
			_mcpRemoteMessage = reason;
			return;
		}
		var config = server.Config();
		config.RemoteControl = new McpRemoteControlConfig { Enabled = enabled, Command = command };
		Fire(async () =>
		{
			await Task.Run(() =>
			{
				server.Configure(config, out _);
				if (enabled)
					server.RemoteStatus(true);
			}).ConfigureAwait(true);
			MarkMcpStale();
			Host.RequestFrame();
		});
	}
}
