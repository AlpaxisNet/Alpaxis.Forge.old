using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Storage;

/// <summary>Storage over a folder of the local file system; no path leaves the folder.</summary>
/// <param name="root">The folder every path is relative to.</param>
public sealed class FolderStorage(string root) : IForgeStorage
{
	private string Resolve(string path)
	{
		var start = Path.GetFullPath(root);
		var full = Path.GetFullPath(Path.Combine(start, path.TrimStart('/', '\\')));
		if (full != start && !full.StartsWith(start + Path.DirectorySeparatorChar, StringComparison.Ordinal))
			throw new UnauthorizedAccessException($"The path leaves the storage folder: {path}");
		return full;
	}

	/// <inheritdoc/>
	public async Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) => File.Exists(Resolve(path)) ? await File.ReadAllBytesAsync(Resolve(path), cancel).ConfigureAwait(false) : null;

	/// <inheritdoc/>
	public async Task WriteAsync(string path, byte[] content, CancellationToken cancel = default)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(Resolve(path))!);
		await File.WriteAllBytesAsync(Resolve(path), content, cancel).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<string>>(Directory.Exists(Resolve(folder)) ? Directory.GetFileSystemEntries(Resolve(folder)).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList() : []);

	/// <inheritdoc/>
	public Task<bool> IsFolderAsync(string path, CancellationToken cancel = default) => Task.FromResult(Directory.Exists(Resolve(path)));

	/// <inheritdoc/>
	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => Task.FromResult(File.Exists(Resolve(path)) || Directory.Exists(Resolve(path)));
}
