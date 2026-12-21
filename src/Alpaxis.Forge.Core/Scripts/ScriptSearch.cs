using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Scripts;

/// <summary>One line of a file that holds the text searched for.</summary>
/// <param name="Path">The file.</param>
/// <param name="Line">The line number, from 1.</param>
/// <param name="Text">The line, trimmed and cut to 240 bytes.</param>
public sealed record TextMatch(string Path, int Line, string Text);

/// <summary>Searches the text files below a folder.</summary>
public static class ScriptSearch
{
	private const int MaxFileBytes = 4 << 20;
	private static readonly string[] DefaultExtensions = ["txt", "nw", "gmap", "gani", "gs", "gs2", "npc", "md"];

	/// <summary>Returns up to a limit of lines under a folder that hold every word, in any order and ignoring case.</summary>
	public static Task<List<TextMatch>> WordsAsync(IForgeStorage storage, string folder, IEnumerable<string> words, IReadOnlyCollection<string> extensions, int limit, CancellationToken cancel = default)
	{
		var needles = words.Select(word => word.Trim().ToLowerInvariant()).Where(word => word != "").ToList();
		if (needles.Count == 0)
			throw new ArgumentException("nothing to search for", nameof(words));
		return SearchAsync(storage, folder, extensions, limit, line => needles.TrueForAll(needle => line.Contains(needle, StringComparison.Ordinal)), cancel);
	}

	/// <summary>Returns up to a limit of lines under a folder that hold a text, ignoring case.</summary>
	public static Task<List<TextMatch>> TextAsync(IForgeStorage storage, string folder, string query, IReadOnlyCollection<string> extensions, int limit, CancellationToken cancel = default)
	{
		var needle = query.ToLowerInvariant();
		if (needle.Trim() == "")
			throw new ArgumentException("nothing to search for", nameof(query));
		return SearchAsync(storage, folder, extensions, limit, line => line.Contains(needle, StringComparison.Ordinal), cancel);
	}

	private static async Task<List<TextMatch>> SearchAsync(IForgeStorage storage, string folder, IReadOnlyCollection<string> extensions, int limit, Func<string, bool> match, CancellationToken cancel)
	{
		if (!await storage.IsFolderAsync(folder, cancel).ConfigureAwait(false))
			throw new ArgumentException($"{folder} is not a folder", nameof(folder));
		var wanted = (extensions.Count == 0 ? DefaultExtensions : extensions).Select(extension => extension.TrimStart('.').ToLowerInvariant()).ToHashSet();
		if (limit <= 0)
			limit = 50;
		var matches = new List<TextMatch>();
		async Task<bool> Walk(string current)
		{
			var entries = await storage.ListAsync(current, cancel).ConfigureAwait(false);
			foreach (var name in entries)
			{
				var path = GoPath.Join(current, name);
				if (await storage.IsFolderAsync(path, cancel).ConfigureAwait(false))
				{
					if (!name.StartsWith('.') && await Walk(path).ConfigureAwait(false))
						return true;
					continue;
				}
				if (!wanted.Contains(GoPath.Ext(path).TrimStart('.').ToLowerInvariant()))
					continue;
				var data = await storage.ReadAsync(path, cancel).ConfigureAwait(false);
				if (data is null || data.Length > MaxFileBytes)
					continue;
				var lineNumber = 0;
				foreach (var raw in ByteText.Decode(data).Split('\n'))
				{
					lineNumber++;
					var text = raw.TrimEnd('\r');
					if (!match(text.ToLowerInvariant()))
						continue;
					text = text.Trim();
					if (System.Text.Encoding.UTF8.GetByteCount(text) > 240)
						text = CutToBytes(text, 240);
					matches.Add(new TextMatch(path, lineNumber, text));
					if (matches.Count >= limit)
						return true;
				}
			}
			return false;
		}
		await Walk(folder).ConfigureAwait(false);
		return matches;
	}

	private static string CutToBytes(string text, int limit)
	{
		var bytes = 0;
		var end = 0;
		foreach (var rune in text.EnumerateRunes())
		{
			var size = rune.Utf8SequenceLength;
			if (bytes + size > limit)
				break;
			bytes += size;
			end += rune.Utf16SequenceLength;
		}
		return text[..end];
	}
}
