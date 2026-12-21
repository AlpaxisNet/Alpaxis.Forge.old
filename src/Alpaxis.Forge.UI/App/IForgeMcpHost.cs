using Alpaxis.Forge.Mcp;

namespace Alpaxis.Forge.UI.App;

/// <summary>Implemented by a host program that runs the MCP server: the editor offers its tools through the registry, shows the server in the title bar and lets the user configure it. A host that does not implement it has no MCP button.</summary>
public interface IForgeMcpHost
{
	/// <summary>The server the host created; the editor starts and stops it.</summary>
	McpServer McpServer { get; }

	/// <summary>The registry the server was created with (its <see cref="McpRegistry.Emit(string, object)"/> is the server's event sink). The host sets its <see cref="McpRegistry.Guard"/> to run handlers on the thread that draws the editor.</summary>
	McpRegistry McpRegistry { get; }
}
