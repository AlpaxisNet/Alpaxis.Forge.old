using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Storage;

/// <summary>Where the editor reads and writes files: a folder on a desktop, the system picker on a phone, a connection when the editor is embedded in a remote control.</summary>
public interface IForgeStorage
{
	/// <summary>Reads a file; returns null when it does not exist.</summary>
	Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default);

	/// <summary>Writes a file, making the folders above it.</summary>
	Task WriteAsync(string path, byte[] content, CancellationToken cancel = default);

	/// <summary>Lists the names of the entries in a folder, sorted; an absent folder is empty.</summary>
	Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default);

	/// <summary>Tells whether a path is a folder.</summary>
	Task<bool> IsFolderAsync(string path, CancellationToken cancel = default);

	/// <summary>Tells whether a file or folder exists.</summary>
	Task<bool> ExistsAsync(string path, CancellationToken cancel = default);
}
