using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Alpaxis.Forge.Scripts;

/// <summary>One entry of the function reference.</summary>
public sealed class RefFunction
{
	/// <summary>The name.</summary>
	public string Name { get; set; } = "";

	/// <summary>The parameters, as the reference writes them.</summary>
	public List<string> Params { get; set; } = [];

	/// <summary>What it returns; empty when nothing.</summary>
	public string Returns { get; set; } = "";

	/// <summary>Where it can be used, such as "client" or "server".</summary>
	public string Scope { get; set; } = "";

	/// <summary>What it does.</summary>
	public string Description { get; set; } = "";

	/// <summary>An example script; empty when there is none.</summary>
	public string Example { get; set; } = "";

	/// <summary>The name with its parameters, as "name(a, b)".</summary>
	public string Signature() => Name + "(" + string.Join(", ", Params) + ")";
}

/// <summary>A suggestion of the script editor's completion list.</summary>
/// <param name="Label">The name shown.</param>
/// <param name="Kind">"function" or "variable".</param>
/// <param name="Description">The scope and what it returns.</param>
/// <param name="NewText">The text inserted; for a snippet, with <c>${1:name}</c> placeholders.</param>
/// <param name="Snippet">Whether the text is a snippet.</param>
public sealed record ScriptSuggestion(string Label, string Kind, string Description, string NewText, bool Snippet);

/// <summary>Reading and searching the function reference.</summary>
public static class ScriptReference
{
	/// <summary>Whether a character can be part of a name in a script.</summary>
	public static bool IsWordChar(char value) => value == '_' || (value <= 127 && char.IsAsciiLetterOrDigit(value));

	/// <summary>Reads the reference, a JSON object of entries by name.</summary>
	/// <exception cref="JsonException">The data is not a reference.</exception>
	public static List<RefFunction> Parse(byte[] data)
	{
		using var document = JsonDocument.Parse(data);
		if (document.RootElement.ValueKind != JsonValueKind.Object)
			throw new JsonException("the reference is not an object");
		var list = new List<RefFunction>();
		foreach (var entry in document.RootElement.EnumerateObject())
		{
			if (entry.Value.ValueKind == JsonValueKind.Null)
			{
				list.Add(new RefFunction { Name = entry.Name });
				continue;
			}
			if (entry.Value.ValueKind != JsonValueKind.Object)
				throw new JsonException("an entry is not an object");
			var item = new RefFunction();
			foreach (var field in entry.Value.EnumerateObject())
			{
				switch (field.Name.ToLowerInvariant())
				{
					case "name":
						item.Name = Text(field.Value);
						break;
					case "params":
						if (field.Value.ValueKind == JsonValueKind.Array)
							item.Params = field.Value.EnumerateArray().Select(Format).ToList();
						else if (field.Value.ValueKind != JsonValueKind.Null)
							throw new JsonException("params is not a list");
						break;
					case "returns":
						item.Returns = Text(field.Value);
						break;
					case "scope":
						item.Scope = Text(field.Value);
						break;
					case "description":
						item.Description = Text(field.Value);
						break;
					case "example":
						item.Example = Text(field.Value);
						break;
				}
			}
			if (item.Name == "")
				item.Name = entry.Name;
			list.Add(item);
		}
		return list;
	}

	private static string Text(JsonElement value) => value.ValueKind switch
	{
		JsonValueKind.String => value.GetString() ?? "",
		JsonValueKind.Null => "",
		_ => throw new JsonException("a field is not text"),
	};

	private static string Format(JsonElement value)
	{
		switch (value.ValueKind)
		{
			case JsonValueKind.String:
				return value.GetString() ?? "";
			case JsonValueKind.Number:
				return value.GetDouble().ToString("R", CultureInfo.InvariantCulture);
			case JsonValueKind.True:
				return "true";
			case JsonValueKind.False:
				return "false";
			case JsonValueKind.Array:
				return "[" + string.Join(" ", value.EnumerateArray().Select(Format)) + "]";
			case JsonValueKind.Object:
				return "map[" + string.Join(" ", value.EnumerateObject().OrderBy(entry => entry.Name, StringComparer.Ordinal).Select(entry => entry.Name + ":" + Format(entry.Value))) + "]";
			default:
				return "<nil>";
		}
	}

	/// <summary>The entries that match a query, best first: exact name, name prefix, name part, then every word in name or description.</summary>
	public static List<RefFunction> Search(IReadOnlyList<RefFunction> list, string query)
	{
		var wanted = query.Trim().ToLowerInvariant();
		var terms = wanted.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		int Rank(RefFunction function)
		{
			var name = function.Name.ToLowerInvariant();
			if (name == wanted)
				return 0;
			if (name.StartsWith(wanted, StringComparison.Ordinal))
				return 1;
			if (name.Contains(wanted, StringComparison.Ordinal))
				return 2;
			var text = name + " " + function.Description.ToLowerInvariant();
			if (terms.Length > 0 && terms.All(term => text.Contains(term, StringComparison.Ordinal)))
				return 3;
			return -1;
		}
		return list
			.Select(function => (Function: function, Rank: Rank(function)))
			.Where(entry => entry.Rank >= 0)
			.OrderBy(entry => entry.Rank)
			.ThenBy(entry => entry.Function.Name.ToLowerInvariant(), StringComparer.Ordinal)
			.Select(entry => entry.Function)
			.ToList();
	}

	/// <summary>The completion suggestions whose name starts with a prefix, sorted by name.</summary>
	public static List<ScriptSuggestion> Suggest(IReadOnlyList<RefFunction> list, string prefix)
	{
		prefix = prefix.ToLowerInvariant();
		var found = new List<ScriptSuggestion>();
		foreach (var function in list)
		{
			if (!function.Name.ToLowerInvariant().StartsWith(prefix, StringComparison.Ordinal))
				continue;
			var description = function.Scope;
			if (function.Returns != "")
				description = (description + " → " + function.Returns).Trim();
			if (function.Name.StartsWith('$'))
			{
				found.Add(new ScriptSuggestion(function.Name, "variable", description, function.Name, false));
				continue;
			}
			var parameters = new List<string>();
			for (var index = 0; index < function.Params.Count; index++)
			{
				var name = function.Params[index].Replace("$", "", StringComparison.Ordinal).Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal).Replace("\\", "", StringComparison.Ordinal);
				parameters.Add(string.Create(CultureInfo.InvariantCulture, $"${{{index + 1}:{name}}}"));
			}
			if (parameters.Count == 0)
				parameters.Add("$0");
			found.Add(new ScriptSuggestion(function.Name, "function", description, function.Name + "(" + string.Join(", ", parameters) + ")", true));
		}
		found.Sort((a, b) => string.CompareOrdinal(a.Label.ToLowerInvariant(), b.Label.ToLowerInvariant()));
		return found;
	}

	/// <summary>Finds the entry for the name that covers an offset of a script; null when there is none.</summary>
	public static RefFunction? FindAt(IReadOnlyList<RefFunction> list, string code, int offset)
	{
		if (offset < 0 || offset >= code.Length || !IsWordChar(code[offset]))
			return null;
		int from = offset, to = offset;
		while (from > 0 && IsWordChar(code[from - 1]))
			from--;
		while (to < code.Length && IsWordChar(code[to]))
			to++;
		var word = code[from..to];
		foreach (var name in new[] { word, "$" + word })
		{
			var match = list.FirstOrDefault(function => function.Name == name);
			if (match is not null)
				return match;
		}
		return null;
	}
}
