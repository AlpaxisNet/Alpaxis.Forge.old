using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Storage;

/// <summary>Storage over the whole local file system: paths are absolute.</summary>
public sealed class FileSystemStorage : IForgeStorage
{
	/// <inheritdoc/>
	public async Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) => File.Exists(path) ? await File.ReadAllBytesAsync(path, cancel).ConfigureAwait(false) : null;

	/// <inheritdoc/>
	public async Task WriteAsync(string path, byte[] content, CancellationToken cancel = default)
	{
		var folder = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(folder))
			Directory.CreateDirectory(folder);
		await File.WriteAllBytesAsync(path, content, cancel).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<string>>(Directory.Exists(folder) ? Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList() : []);

	/// <inheritdoc/>
	public Task<bool> IsFolderAsync(string path, CancellationToken cancel = default) => Task.FromResult(Directory.Exists(path));

	/// <inheritdoc/>
	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => Task.FromResult(File.Exists(path) || Directory.Exists(path));
}
