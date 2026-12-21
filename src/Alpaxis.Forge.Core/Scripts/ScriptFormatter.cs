using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.Scripts;

/// <summary>Strips comments and blank lines from scripts and re-indents them.</summary>
public static partial class ScriptFormatter
{
	private static readonly Regex Directive = new(@"^//#CLIENTSIDE\s*$", RegexOptions.ECMAScript);
	private static readonly Regex Trailing = new(@"[ \t]+\n");
	private static readonly Regex BreakAfter = new(@"([{};])");
	private static readonly Regex BlankRun = new(@"\n+");
	private static readonly Regex JoinBefore = new(@"\n([;,\])])");
	private static readonly Regex CloseSemicolon = new(@"([}\]])\n;");
	private static readonly Regex CloseComma = new(@"([}\]])\n,");
	private static readonly Regex Simple = new(@"^[\s""',.:{}\[\]\w-]+$", RegexOptions.ECMAScript);
	private static readonly Regex SpaceRun = new(@"\s+", RegexOptions.ECMAScript);
	private static readonly Regex ArrayLiteral = new(@"=\s*\[\s*([\s\S]*?)\s*\];");
	private static readonly Regex ObjectLiteral = new(@"=\s*\{\s*([\s\S]*?)\s*\};");
	private static readonly Regex Argument = new(@"\(\s*\{\s*([\s\S]*?)\s*\}\s*\)");

	/// <summary>Removes comments and keeps the //#CLIENTSIDE line.</summary>
	public static string StripComments(string code)
	{
		var lines = code.Split('\n');
		var block = false;
		var quote = '\0';
		var escaped = false;
		for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
		{
			var line = lines[lineIndex];
			if (!block && Directive.IsMatch(line))
				continue;
			var kept = new StringBuilder();
			for (var index = 0; index < line.Length; index++)
			{
				var ch = line[index];
				var pair = line.Substring(index, Math.Min(2, line.Length - index));
				if (block)
				{
					if (pair == "*/")
					{
						block = false;
						index++;
					}
					continue;
				}
				if (quote != '\0')
				{
					if (ch == '\\' && !escaped)
					{
						escaped = true;
					}
					else
					{
						if (ch == quote && !escaped)
							quote = '\0';
						escaped = false;
					}
				}
				else if (ch is '"' or '\'' or '`')
				{
					quote = ch;
				}
				else if (pair == "/*")
				{
					block = true;
					index++;
					continue;
				}
				else if (pair == "//")
				{
					index = line.Length;
					continue;
				}
				kept.Append(ch);
			}
			lines[lineIndex] = kept.ToString();
		}
		return string.Join('\n', lines);
	}

	/// <summary>Drops empty lines and trailing space.</summary>
	public static string StripBlankLines(string code)
	{
		var output = new List<string>();
		foreach (var line in code.Split('\n'))
		{
			var trimmed = line.TrimEnd(' ', '\t', '\r');
			if (trimmed.Trim() != "")
				output.Add(trimmed);
		}
		return string.Join('\n', output);
	}

	/// <summary>Re-indents a script; the indent is "2", "4" or "tab".</summary>
	public static string Beautify(string code, string indent)
	{
		var unit = indent switch
		{
			"4" => "    ",
			"tab" => "\t",
			_ => "  ",
		};
		code = Trailing.Replace(code.Replace("\r\n", "\n", StringComparison.Ordinal), "\n");
		code = BlankRun.Replace(BreakAfter.Replace(code, "$1\n"), "\n");
		code = CloseComma.Replace(CloseSemicolon.Replace(JoinBefore.Replace(code, "$1"), "$1;"), "$1,");
		var output = new List<string>();
		var depth = 0;
		foreach (var raw in code.Split('\n'))
		{
			var line = raw.Trim();
			if (line == "")
				continue;
			if ("}])".Contains(line[0], StringComparison.Ordinal))
				depth = Math.Max(0, depth - 1);
			output.Add(string.Concat(System.Linq.Enumerable.Repeat(unit, depth)) + line);
			if ("{[(".Contains(line[^1], StringComparison.Ordinal))
				depth++;
		}
		return CompactLiterals(string.Join('\n', output));
	}

	private static string CompactLiterals(string code)
	{
		foreach (var (pattern, before, after, limit) in new (Regex, string, string, int)[] { (ArrayLiteral, "= [", "];", 120), (ObjectLiteral, "= { ", " };", 120), (Argument, "({", "})", 160) })
		{
			code = pattern.Replace(code, match =>
			{
				var inner = pattern.Match(match.Value).Groups[1].Value;
				var compact = SpaceRun.Replace(inner, " ").Trim();
				return Simple.IsMatch(inner) && compact != "" && compact.Length <= limit ? before + compact + after : match.Value;
			});
		}
		return code;
	}
}
