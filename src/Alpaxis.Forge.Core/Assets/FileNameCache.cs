using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Numerics;

namespace Alpaxis.Forge.Assets;

/// <summary>Keeps the list of a folder's files on disk: the folder on the first line, then one relative path and CRC-32 per line.</summary>
/// <param name="path">The file the list is kept in.</param>
public sealed class FileNameCache(string path)
{
	/// <summary>The files kept for a folder as full paths with their checksums, in order; null when the list is of another folder or there is none.</summary>
	public List<(string File, uint Sum)>? Load(string folder)
	{
		if (AssetCatalog.TryReadFile(path) is not { } content)
			return null;
		var lines = Encoding.UTF8.GetString(content).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (lines.Length == 0 || lines[0] != folder)
			return null;
		var files = new List<(string, uint)>();
		foreach (var line in lines.Skip(1))
			if (line.LastIndexOf(',') is > 0 and var comma && uint.TryParse(line.AsSpan(comma + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var sum))
				files.Add((Path.Combine(folder, line[..comma].Replace('/', Path.DirectorySeparatorChar)), sum));
		return files;
	}

	/// <summary>Writes the list of a folder, reading only the files that changed since the last one was written.</summary>
	/// <param name="folder">The folder.</param>
	/// <param name="files">Its files as full paths.</param>
	/// <param name="current">Tells whether the list is still wanted.</param>
	public void Save(string folder, IReadOnlyList<string> files, Func<bool> current)
	{
		var known = Load(folder)?.ToDictionary(entry => entry.File, entry => entry.Sum) ?? [];
		var started = DateTime.UtcNow;
		var written = known.Count == 0 ? default : File.GetLastWriteTimeUtc(path);
		var text = new StringBuilder(folder).Append('\n');
		foreach (var file in files)
		{
			if (!current())
				return;
			if (!known.TryGetValue(file, out var sum) || File.GetLastWriteTimeUtc(file) >= written || File.GetCreationTimeUtc(file) >= written)
			{
				if (AssetCatalog.TryReadFile(file) is not { } content)
					continue;
				sum = Crc32.Of(content);
			}
			text.Append(Path.GetRelativePath(folder, file).Replace('\\', '/')).Append(',').Append(sum.ToString("x8", CultureInfo.InvariantCulture)).Append('\n');
		}
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		var part = path + ".part";
		File.WriteAllText(part, text.ToString());
		File.SetLastWriteTimeUtc(part, started);
		if (current())
			File.Move(part, path, true);
		else
			File.Delete(part);
	}
}
