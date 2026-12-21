using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Alpaxis.Forge.Assets;

namespace Alpaxis.Forge.Data;

/// <summary>The data files compiled into the program.</summary>
public sealed class EmbeddedAssets : IAssetSource
{
	private readonly Assembly _assembly = typeof(EmbeddedAssets).Assembly;
	private readonly Dictionary<string, string> _names;

	/// <summary>Indexes the embedded files.</summary>
	public EmbeddedAssets() => _names = _assembly.GetManifestResourceNames().Where(name => name.StartsWith("data/", StringComparison.Ordinal)).ToDictionary(name => name[5..].Replace('\\', '/'), name => name);

	/// <inheritdoc/>
	public byte[]? Read(string name)
	{
		if (!_names.TryGetValue(name, out var resource))
			return null;
		using var stream = _assembly.GetManifestResourceStream(resource)!;
		using var memory = new System.IO.MemoryStream();
		stream.CopyTo(memory);
		return memory.ToArray();
	}

	/// <inheritdoc/>
	public IReadOnlyList<string> ListFiles(string folder)
	{
		var prefix = folder == "" ? "" : folder.TrimEnd('/') + "/";
		return [.. _names.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal) && !key[prefix.Length..].Contains('/', StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
	}
}
