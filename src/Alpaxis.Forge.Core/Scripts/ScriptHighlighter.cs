using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.Scripts;

/// <summary>Finds the syntax tokens of GScript source and of stylesheets.</summary>
public static partial class ScriptHighlighter
{
	private static readonly HashSet<string> Keywords = Words("class extends implements import instanceof interface native package volatile throws break case continue default do else elseif for function if in return switch while with xor public const enum");
	private static readonly HashSet<string> MemoryWords = Words("new datablock");
	private static readonly HashSet<string> BuiltinWords = Words("true false nil null pi");
	private static readonly HashSet<string> ExtraWords = Words("this thiso temp server serverr client clientr player");
	private static readonly (Regex Pattern, string Scope)[] NumberRules =
	[
		(HexPattern(), "number"),
		(FloatPattern(), "number.float"),
		(ExponentPattern(), "number.float"),
		(SuffixPattern(), "number.float"),
		(IntegerPattern(), "number"),
	];

	[GeneratedRegex(@"^0[xX][0-9a-fA-F]+[Ll]?\b", RegexOptions.ECMAScript)]
	private static partial Regex HexPattern();

	[GeneratedRegex(@"^[0-9]*\.[0-9]+([eE][-+]?[0-9]+)?[fFdD]?\b", RegexOptions.ECMAScript)]
	private static partial Regex FloatPattern();

	[GeneratedRegex(@"^[0-9]+[eE][-+]?[0-9]+[fFdD]?\b", RegexOptions.ECMAScript)]
	private static partial Regex ExponentPattern();

	[GeneratedRegex(@"^[0-9]+[fFdD]\b", RegexOptions.ECMAScript)]
	private static partial Regex SuffixPattern();

	[GeneratedRegex(@"^[0-9]+[Ll]?\b", RegexOptions.ECMAScript)]
	private static partial Regex IntegerPattern();

	/// <summary>Returns the syntax tokens of GScript source.</summary>
	public static List<SyntaxToken> Highlight(string source)
	{
		var tokens = new List<SyntaxToken>(source.Length / 6);
		int Until(int from, string stop)
		{
			var at = source.IndexOf(stop, from, StringComparison.Ordinal);
			return at >= 0 ? at + stop.Length : source.Length;
		}
		for (var index = 0; index < source.Length;)
		{
			var ch = source[index];
			if (string.CompareOrdinal(source, index, "//", 0, 2) == 0)
			{
				var end = source.IndexOf('\n', index);
				if (end < 0)
					end = source.Length;
				tokens.Add(new SyntaxToken(index, end, "comment"));
				index = end;
			}
			else if (string.CompareOrdinal(source, index, "/*", 0, 2) == 0)
			{
				var end = Until(index + 2, "*/");
				tokens.Add(new SyntaxToken(index, end, "comment"));
				index = end;
			}
			else if (ch is '"' or '\'')
			{
				var end = Until(index + 1, ch.ToString());
				tokens.Add(new SyntaxToken(index, end, "string"));
				index = end;
			}
			else if ((ch >= '0' && ch <= '9') || (ch == '.' && index + 1 < source.Length && source[index + 1] >= '0' && source[index + 1] <= '9'))
			{
				var end = index + 1;
				var rest = source[index..];
				foreach (var (pattern, scope) in NumberRules)
				{
					var match = pattern.Match(rest);
					if (match.Length > 0)
					{
						end = index + match.Length;
						tokens.Add(new SyntaxToken(index, end, scope));
						break;
					}
				}
				index = end;
			}
			else if (IsWordChar(ch))
			{
				var end = index + 1;
				while (end < source.Length && IsWordChar(source[end]))
					end++;
				var word = source[index..end];
				var next = end;
				while (next < source.Length && (source[next] == ' ' || source[next] == '\t'))
					next++;
				var bounded = index == 0 || !IsWordChar(source[index - 1]);
				var scope = "";
				if (bounded && BuiltinWords.Contains(word))
					scope = "keyword.builtin";
				else if (bounded && ExtraWords.Contains(word))
					scope = "keyword.extras";
				else if (Keywords.Contains(word))
					scope = "keyword";
				else if (MemoryWords.Contains(word))
					scope = "keyword.memory";
				else if (next < source.Length && source[next] == '(')
					scope = "function.call";
				else if (word == "name")
					scope = "variable.property";
				if (scope != "")
					tokens.Add(new SyntaxToken(index, end, scope));
				index = end;
			}
			else if ("-~^@/%|=+*!?&<>[]".Contains(ch, StringComparison.Ordinal))
			{
				tokens.Add(new SyntaxToken(index, index + 1, "operator"));
				index++;
			}
			else if ("{}();:,.".Contains(ch, StringComparison.Ordinal))
			{
				tokens.Add(new SyntaxToken(index, index + 1, "delimiter"));
				index++;
			}
			else
			{
				index += char.IsHighSurrogate(ch) && index + 1 < source.Length ? 2 : 1;
			}
		}
		return tokens;
	}

	/// <summary>Returns the syntax tokens of a stylesheet.</summary>
	public static List<SyntaxToken> HighlightCss(string source)
	{
		var tokens = new List<SyntaxToken>(source.Length / 6);
		var depth = 0;
		var inValue = false;
		static bool Word(char c) => c == '-' || c == '_' || c >= 0x80 || (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
		bool Selector(int from)
		{
			var at = source.IndexOfAny(['{', ';', '}'], from);
			return at >= 0 && source[at] == '{';
		}
		for (var index = 0; index < source.Length;)
		{
			var c = source[index];
			var next = index + 1;
			if (string.CompareOrdinal(source, index, "/*", 0, 2) == 0)
			{
				next = source.Length;
				var at = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
				if (at >= 0)
					next = at + 2;
				tokens.Add(new SyntaxToken(index, next, "comment"));
			}
			else if (c is '"' or '\'')
			{
				while (next < source.Length && source[next] != c && source[next] != '\n')
				{
					if (source[next] == '\\')
						next++;
					next++;
				}
				next = Math.Min(source.Length, next + 1);
				tokens.Add(new SyntaxToken(index, next, "string"));
			}
			else if (c == '{' || c == '}' || c == ';' || (c == ':' && depth > 0 && !Selector(index)) || c == ',')
			{
				if (c == '{')
					depth++;
				else if (c == '}')
					depth = Math.Max(0, depth - 1);
				inValue = c == ':' || (c == ',' && inValue);
				tokens.Add(new SyntaxToken(index, next, "delimiter"));
			}
			else if (inValue && (c == '#' || (c >= '0' && c <= '9') || ((c == '.' || c == '-') && next < source.Length && (source[next] == '.' || (source[next] >= '0' && source[next] <= '9')))))
			{
				while (next < source.Length && (Word(source[next]) || source[next] == '.' || source[next] == '%'))
					next++;
				tokens.Add(new SyntaxToken(index, next, "number"));
			}
			else if (c == '!' || c == '@')
			{
				while (next < source.Length && Word(source[next]))
					next++;
				tokens.Add(new SyntaxToken(index, next, "keyword"));
			}
			else if (Word(c) || ((c == '.' || c == '#' || c == '*' || c == ':') && !inValue))
			{
				while (next < source.Length && (Word(source[next]) || (!inValue && source[next] == ':' && Selector(next))))
					next++;
				if (inValue && next < source.Length && source[next] == '(')
					tokens.Add(new SyntaxToken(index, next, "function.call"));
				else if (inValue)
					tokens.Add(new SyntaxToken(index, next, "keyword.builtin"));
				else if (Selector(index))
					tokens.Add(new SyntaxToken(index, next, "keyword"));
				else if (depth > 0)
					tokens.Add(new SyntaxToken(index, next, "variable.property"));
			}
			index = next;
		}
		return tokens;
	}

	private static HashSet<string> Words(string list) => [.. list.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

	private static bool IsWordChar(char c) => c == '_' || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
}
