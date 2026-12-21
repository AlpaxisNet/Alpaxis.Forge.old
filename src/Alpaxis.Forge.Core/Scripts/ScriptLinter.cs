using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.Scripts;

/// <summary>One problem the script check found.</summary>
/// <param name="Line">The line, from 1.</param>
/// <param name="Column">The column, from 1.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Warning">Whether it is only a warning.</param>
public sealed record LintProblem(int Line, int Column, string Message, bool Warning)
{
	/// <summary>The problem as one line of text.</summary>
	public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"[line {Line}:{Column}] {Message}");
}

/// <summary>Reports the mistakes a script editor lists for its test button.</summary>
public static class ScriptLinter
{
	private static readonly Regex DoubleQuoted = new("\"(?:[^\"\\\\]|\\\\.)*\"", RegexOptions.ECMAScript);
	private static readonly Regex SingleQuoted = new("'(?:[^'\\\\]|\\\\.)*'", RegexOptions.ECMAScript);
	private static readonly Regex Header = new(@"^\s*(if|else\s*if|elseif|while|for|function|switch|case|default|else|do|try|catch|finally)\b", RegexOptions.ECMAScript | RegexOptions.IgnoreCase);

	/// <summary>Checks the source of a script and returns what it found, in the order found.</summary>
	public static List<LintProblem> Lint(string source)
	{
		var code = source.EnumerateRunes().Select(rune => rune.Value).ToArray();
		var found = new List<LintProblem>();
		int index = 0, line = 1, column = 1;
		var open = new Dictionary<int, List<(int Line, int Column)>> { ['{'] = [], ['('] = [], ['['] = [] };
		void Report(int atLine, int atColumn, bool warning, string message) => found.Add(new LintProblem(atLine, atColumn, message, warning));
		int At(int offset) => offset < code.Length ? code[offset] : 0;
		int Advance()
		{
			var value = code[index++];
			if (value == '\n')
			{
				line++;
				column = 1;
			}
			else
			{
				column++;
			}
			return value;
		}
		void Space()
		{
			while (index < code.Length && code[index] is ' ' or '\t' or '\r')
				Advance();
		}
		static bool Letter(int value) => value <= 127 && char.IsLetter((char)value);
		static bool Starts(int value) => value is '_' or '$' || Letter(value);
		static bool Part(int value) => Starts(value) || value is >= '0' and <= '9';
		string Word(Func<int, bool> match)
		{
			var from = index;
			while (index < code.Length && match(code[index]))
				Advance();
			var text = new StringBuilder();
			for (var at = from; at < index; at++)
				text.Append(char.ConvertFromUtf32(code[at]));
			return text.ToString();
		}
		while (index < code.Length)
		{
			int startLine = line, startColumn = column, current = code[index];
			if (current == '/' && At(index + 1) == '*')
			{
				Advance();
				Advance();
				var closed = false;
				while (index < code.Length && !closed)
				{
					closed = code[index] == '*' && At(index + 1) == '/';
					if (closed)
						Advance();
					Advance();
				}
				if (!closed)
					Report(startLine, startColumn, false, "Unclosed block comment");
			}
			else if (current == '/' && At(index + 1) == '/')
			{
				Word(value => value != '\n');
			}
			else if (current is '"' or '\'')
			{
				Advance();
				var closed = false;
				while (index < code.Length && !closed && code[index] != '\n')
				{
					if (code[index] == '\\')
					{
						Advance();
						if (index < code.Length)
							Advance();
						continue;
					}
					closed = Advance() == current;
				}
				if (!closed)
					Report(startLine, startColumn, false, "Unclosed string literal");
			}
			else if (current is '{' or '(' or '[')
			{
				open[current].Add((startLine, startColumn));
				Advance();
			}
			else if (current is '}' or ')' or ']')
			{
				var key = current == '}' ? '{' : current == ')' ? '(' : '[';
				var list = open[key];
				if (list.Count > 0)
					list.RemoveAt(list.Count - 1);
				else
					Report(startLine, startColumn, false, $"Unexpected '{(char)current}'");
				Advance();
			}
			else if (Starts(current))
			{
				var word = Word(Part);
				switch (word)
				{
					case "if" or "while" or "for":
						Space();
						if (At(index) != '(')
							Report(startLine, startColumn, false, $"'{word}' missing '('");
						break;
					case "function":
						Space();
						if (Starts(At(index)))
						{
							Word(Part);
							Space();
						}
						if (At(index) != '(')
							Report(startLine, startColumn, false, "'function' missing '('");
						break;
					case "else":
						Space();
						if (Letter(At(index)))
						{
							var from = index;
							var next = Word(Letter);
							if (next != "if" && At(index) != '{' && At(index) != '\n')
							{
								index = from;
							}
						}
						else if (index < code.Length && code[index] is not ('{' or '\n' or '/'))
						{
							Report(startLine, startColumn, true, "'else' should be followed by '{' or 'if'");
						}
						break;
				}
			}
			else
			{
				Advance();
			}
		}
		foreach (var key in new[] { '{', '(', '[' })
			foreach (var (atLine, atColumn) in open[key])
				Report(atLine, atColumn, false, $"Unclosed '{key}'");
		var lines = source.Split('\n');
		for (var number = 0; number < lines.Length; number++)
		{
			var text = lines[number];
			var comment = text.IndexOf("//", StringComparison.Ordinal);
			if (comment >= 0)
				text = text[..comment];
			text = DoubleQuoted.Replace(text, "\"\"");
			text = SingleQuoted.Replace(text, "''");
			var trimmed = text.Trim(' ', '\t', '\n', '\v', '\f', '\r', '\u0085', ' ');
			if (trimmed == "" || trimmed[0] is '{' or '}' || trimmed[^1] is '{' or '}' or ';' or ',' or '\\' || Header.IsMatch(trimmed))
				continue;
			if (trimmed.EndsWith(')'))
				Report(number + 1, text.TrimEnd().EnumerateRunes().Count(), true, "Statement possibly missing ';'");
		}
		return found;
	}
}
