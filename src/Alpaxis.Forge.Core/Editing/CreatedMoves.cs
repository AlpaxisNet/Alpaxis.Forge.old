using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

/// <summary>Finds where an NPC's created script moves it: the unconditional assignments to its x and y.</summary>
internal static partial class CreatedMoves
{
	[GeneratedRegex(@"\bif\s*\(\s*(?:[^()&]*\|\|\s*)?created\s*(?:\|\|[^()&]*)?\)|\bfunction\s+oncreated\s*\(\s*\)", RegexOptions.ECMAScript | RegexOptions.IgnoreCase)]
	private static partial Regex CreatedPattern();

	[GeneratedRegex(@"^(?:this\.)?([xy])\s*(\+\+|--|[-+*/]?=)\s*([\s\S]*)$", RegexOptions.IgnoreCase)]
	private static partial Regex MovePattern();

	[GeneratedRegex(@"^(?:(?:this\.)?[xy]\b|\d+(?:\.\d*)?|\.\d+)", RegexOptions.ECMAScript | RegexOptions.IgnoreCase)]
	private static partial Regex OperandPattern();

	/// <summary>One assignment to x or y.</summary>
	/// <param name="IsY">Whether it assigns y.</param>
	/// <param name="Operator">The operator character: '+', '-', '*', '/' or '='.</param>
	/// <param name="Expression">The right-hand side.</param>
	internal sealed record Move(bool IsY, char Operator, string Expression);

	/// <summary>Reads the moves of a script, without its comments.</summary>
	internal static List<Move> Read(string code)
	{
		var moves = new List<Move>();
		foreach (var statement in Statements(code))
		{
			var match = MovePattern().Match(statement.Trim());
			if (!match.Success)
				continue;
			var op = match.Groups[2].Value;
			moves.Add(new Move(match.Groups[1].Value.Equals("y", StringComparison.OrdinalIgnoreCase), op[0], op is "++" or "--" ? "1" : match.Groups[3].Value));
		}
		return moves;
	}

	/// <summary>Applies the moves to a position given relative to its member.</summary>
	internal static (double X, double Y) Apply(List<Move> moves, double x, double y)
	{
		foreach (var move in moves)
		{
			var calc = new Calc(move.Expression, x, y);
			var target = move.IsY ? y : x;
			var result = Combine(target, move.Operator, calc.Sum());
			if (!calc.Bad && calc.Text.Trim() == "" && !double.IsNaN(result) && !double.IsInfinity(result))
			{
				if (move.IsY)
					y = result;
				else
					x = result;
			}
		}
		return (x, y);
	}

	private static double Combine(double left, char op, double right) => op switch
	{
		'+' => left + right,
		'-' => left - right,
		'*' => left * right,
		'/' => left / right,
		_ => right,
	};

	private static List<string> Statements(string code)
	{
		var found = new List<string>();
		foreach (Match match in CreatedPattern().Matches(code))
		{
			var body = code[(match.Index + match.Length)..].Trim();
			if (!body.StartsWith('{'))
			{
				var semicolon = body.IndexOf(';', StringComparison.Ordinal);
				found.Add(semicolon < 0 ? body : body[..semicolon]);
				continue;
			}
			var depth = 0;
			var start = 1;
			var quoted = false;
			for (var index = 0; index < body.Length; index++)
			{
				var ch = body[index];
				if (ch == '"')
				{
					quoted = !quoted;
				}
				else if (!quoted && ch == '{')
				{
					depth++;
					start = index + 1;
				}
				else if (!quoted && ch == '}')
				{
					if (depth == 1)
						found.Add(body[start..index]);
					depth--;
					start = index + 1;
				}
				else if (!quoted && ch == ';' && depth == 1)
				{
					found.Add(body[start..index]);
					start = index + 1;
				}
				if (depth == 0)
					break;
			}
		}
		return found;
	}

	private sealed class Calc(string text, double x, double y)
	{
		public string Text { get; private set; } = text;

		public bool Bad { get; private set; }

		public double Sum()
		{
			var value = Product();
			for (var op = Next("+-"); op != '\0'; op = Next("+-"))
				value = Combine(value, op, Product());
			return value;
		}

		private char Next(string operators)
		{
			Text = Text.TrimStart(' ', '\t', '\r', '\n');
			if (Text == "" || !operators.Contains(Text[0], StringComparison.Ordinal))
				return '\0';
			var op = Text[0];
			Text = Text[1..];
			return op;
		}

		private double Product()
		{
			var value = Value();
			for (var op = Next("*/"); op != '\0'; op = Next("*/"))
				value = Combine(value, op, Value());
			return value;
		}

		private double Value()
		{
			switch (Next("-+("))
			{
				case '-':
					return -Value();
				case '+':
					return Value();
				case '(':
					var inner = Sum();
					Bad = Next(")") == '\0' || Bad;
					return inner;
			}
			var token = OperandPattern().Match(Text).Value;
			Text = Text[token.Length..];
			var name = token.ToLowerInvariant();
			if (name.StartsWith("this.", StringComparison.Ordinal))
				name = name[5..];
			if (name == "x")
				return x;
			if (name == "y")
				return y;
			var valid = GoNumber.TryParseFloat(token, out var number);
			Bad = Bad || !valid;
			return number;
		}
	}
}
