using System.Collections.Generic;

namespace Alpaxis.Forge.Text;

/// <summary>Path joining with the cleaning rules of the original program; separators are forward slashes.</summary>
public static class GoPath
{
	/// <summary>Joins elements with slashes and cleans the result; empty elements are ignored and an empty result is ".".</summary>
	public static string Join(params string[] elements)
	{
		var parts = new List<string>();
		foreach (var element in elements)
			if (element != "")
				parts.Add(element);
		return parts.Count == 0 ? "" : Clean(string.Join('/', parts));
	}

	/// <summary>The last element of a path; a path that ends in a separator gives its last name, an empty path ".".</summary>
	public static string Base(string path)
	{
		if (path == "")
			return ".";
		path = path.TrimEnd('/', '\\');
		if (path == "")
			return "/";
		var cut = path.LastIndexOfAny(['/', '\\']);
		return cut >= 0 ? path[(cut + 1)..] : path;
	}

	/// <summary>Everything but the last element of a path, cleaned; "." when there is none.</summary>
	public static string Dir(string path)
	{
		var cut = path.LastIndexOfAny(['/', '\\']);
		return Clean(cut >= 0 ? path[..(cut + 1)] : "");
	}

	/// <summary>The file name extension including the dot, or an empty string.</summary>
	public static string Ext(string path)
	{
		for (var index = path.Length - 1; index >= 0 && path[index] is not ('/' or '\\'); index--)
			if (path[index] == '.')
				return path[index..];
		return "";
	}

	/// <summary>Returns the shortest equivalent path: repeated slashes, "." and "name/.." are removed.</summary>
	public static string Clean(string path)
	{
		if (path == "")
			return ".";
		var rooted = path[0] == '/';
		var output = new List<string>();
		foreach (var element in path.Split('/'))
		{
			if (element is "" or ".")
				continue;
			if (element == "..")
			{
				if (output.Count > 0 && output[^1] != "..")
					output.RemoveAt(output.Count - 1);
				else if (!rooted)
					output.Add("..");
				continue;
			}
			output.Add(element);
		}
		var joined = string.Join('/', output);
		if (rooted)
			return "/" + joined;
		return joined == "" ? "." : joined;
	}
}
