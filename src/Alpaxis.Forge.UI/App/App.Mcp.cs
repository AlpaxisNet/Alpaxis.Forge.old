using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Dictionary<DocKind, string> McpTabTypes = new()
	{
		[DocKind.Level] = "level",
		[DocKind.Gani] = "gani",
		[DocKind.Particle] = "particleemu",
		[DocKind.LevelGen] = "levelgen",
		[DocKind.GmapGen] = "gmapgen",
		[DocKind.Setshape] = "setshape",
		[DocKind.Beautify] = "beautify",
		[DocKind.Script] = "script",
		[DocKind.Motion] = "motion",
	};

	private readonly Dictionary<Doc, string> _mcpIds = [];
	private IForgeMcpHost? _mcpHost;
	private McpStatus _mcpStatus = new();
	private int _mcpStale = 1;
	private int _mcpNextId;

	/// <summary>Whether the host runs an MCP server for this editor.</summary>
	public bool McpAvailable => _mcpHost is not null;

	/// <summary>The server of the host, or null while there is none.</summary>
	public McpServer? McpServerOfHost => _mcpHost?.McpServer;

	/// <summary>The registry the tool handlers are registered in, or null while there is no server.</summary>
	public McpRegistry? McpRegistryOfHost => _mcpHost?.McpRegistry;

	/// <summary>The sets of tools offered to agents; to add tools, add their set here.</summary>
	private IEnumerable<IMcpToolSet> McpToolSets() => [McpLevelToolSet(), new AppToolSet(this)];

	/// <summary>Registers the tools with the registry of the host and starts its server. A host that implements <see cref="IForgeMcpHost"/> calls it once after creating the editor; any other host need not.</summary>
	public void StartMcp()
	{
		if (Host is not IForgeMcpHost mcp || _mcpHost is not null)
			return;
		_mcpHost = mcp;
		var previous = mcp.McpRegistry.Changed;
		mcp.McpRegistry.Changed = () =>
		{
			previous?.Invoke();
			Interlocked.Exchange(ref _mcpStale, 1);
			Host.RequestFrame();
		};
		foreach (var set in McpToolSets())
			set.Register(mcp.McpRegistry);
		try
		{
			mcp.McpServer.Start();
		}
		catch (InvalidOperationException)
		{
			// The reason is in the server's status, which the dialog and the title bar button show.
		}
		mcp.McpRegistry.Serve(mcp.McpServer);
		Interlocked.Exchange(ref _mcpStale, 1);
	}

	/// <summary>Stops the server of the host; the host calls it when the window closes.</summary>
	public void StopMcp() => _mcpHost?.McpServer.Stop();

	/// <summary>The server's status, read again when something changed since the last call.</summary>
	private McpStatus McpStatusNow()
	{
		if (_mcpHost is null)
			return _mcpStatus;
		if (Interlocked.Exchange(ref _mcpStale, 0) == 1)
			_mcpStatus = _mcpHost.McpServer.Status();
		return _mcpStatus;
	}

	/// <summary>The id agents use for a document, made when it is first asked for.</summary>
	/// <param name="doc">The document.</param>
	public string McpDocId(Doc doc)
	{
		if (_mcpIds.TryGetValue(doc, out var id))
			return id;
		_mcpNextId++;
		id = "tab-" + _mcpNextId.ToString(CultureInfo.InvariantCulture);
		_mcpIds[doc] = id;
		return id;
	}

	/// <summary>Forgets the id of a document that was closed.</summary>
	/// <param name="doc">The document.</param>
	public void McpForgetDoc(Doc doc) => _mcpIds.Remove(doc);

	/// <summary>The name agents use for the type of a document: level, gani, particleemu, levelgen, gmapgen, setshape, beautify or script.</summary>
	/// <param name="doc">The document.</param>
	public static string McpDocType(Doc doc) => McpTabTypes.GetValueOrDefault(doc.Kind, "");

	/// <summary>The button of the title bar that shows the server and opens its dialog; none when the host has no server.</summary>
	private List<UtilityButton> McpTitleButtons()
	{
		if (_mcpHost is null)
			return [];
		var status = McpStatusNow();
		var color = Rgba.Rgb(0x777777);
		var tip = "MCP server: off";
		if (status.Error != "")
		{
			color = Rgba.Rgb(0xff7b72);
			tip = "MCP server: " + status.Error;
		}
		else if (status.Running)
		{
			color = Rgba.Rgb(0x56d364);
			tip = "MCP server: " + status.Url;
			if (status.Client != "")
				tip += " (last client: " + status.Client + ")";
			if (_mcpHost.McpRegistry.Recent(0).Busy > 0)
				color = Rgba.Rgb(0xffa657);
		}
		return [new UtilityButton("tbMcp", Assets.IconTinted("mcp", 64, color), tip, 15, true, ToggleMcp)];
	}
}
