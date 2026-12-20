using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Particles;

/// <summary>Evaluates the arithmetic of particle scripts.</summary>
public static partial class ParticleExpression
{
	[GeneratedRegex(@"^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?", RegexOptions.ECMAScript)]
	private static partial Regex LeadingNumberPattern();

	[GeneratedRegex(@"randomstring\s*\(\s*\{([^}]*)\}\s*\)", RegexOptions.ECMAScript | RegexOptions.IgnoreCase)]
	private static partial Regex RandomStringPattern();

	[GeneratedRegex(@"""([^""]+)""")]
	private static partial Regex QuotedPattern();

	[GeneratedRegex(@"\{\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^}]+)\s*\}")]
	private static partial Regex ArrayPattern();

	[GeneratedRegex(@"\{([^}]*)\}")]
	private static partial Regex ListPattern();

	/// <summary>Makes the values a script's expressions can use, for a loop variable and a time.</summary>
	public static Dictionary<string, double> CreateEnvironment(string loopVar, int loopValue, double time)
	{
		var modifier = time * (Math.PI / 3.2);
		var environment = new Dictionary<string, double>
		{
			["pi"] = Math.PI,
			["thiso.x"] = 0,
			["thiso.y"] = 0,
			["this.x"] = 0,
			["this.y"] = 0,
			["player.x"] = 0,
			["player.y"] = 0,
			["thiso.modifier"] = modifier,
			["lights"] = 10,
			["radius"] = 5 + Math.Cos(modifier),
			["inc"] = Math.PI * 2 / 10,
			["x"] = 0,
			["y"] = 0,
		};
		if (loopVar != "")
			environment["temp." + loopVar.ToLowerInvariant()] = loopValue;
		return environment;
	}

	/// <summary>Computes an arithmetic expression; false when it is not a complete valid one.</summary>
	public static bool TryEvaluate(string text, Dictionary<string, double> environment, out double value)
	{
		var trimmed = text.Trim();
		if (trimmed.EndsWith(';'))
			trimmed = trimmed[..^1];
		var parser = new Parser(trimmed, environment);
		value = parser.Sum();
		parser.Space();
		return !parser.Bad && parser.Position == parser.Text.Length && parser.Text != "" && !double.IsNaN(value) && !double.IsInfinity(value);
	}

	/// <summary>A number from text: a picked random string, an expression, or the number it starts with.</summary>
	public static double Numeric(string text)
	{
		text = text.Trim();
		if (RandomChoice(text) is { } choice)
			return Numeric(choice);
		if (TryEvaluate(text, new Dictionary<string, double> { ["pi"] = Math.PI }, out var value))
			return value;
		return GoNumber.ParseFloat(LeadingNumberPattern().Match(text).Value);
	}

	/// <summary>A number from text with the values of an environment.</summary>
	public static double Value(string text, Dictionary<string, double> environment) => TryEvaluate(text, environment, out var value) ? value : Numeric(text);

	/// <summary>A string from text: a picked random string, the first quoted text, or the text without quotes.</summary>
	public static string StringValue(string text)
	{
		if (RandomChoice(text) is { } choice)
			return StringValue(choice);
		var quoted = QuotedPattern().Match(text);
		if (quoted.Success)
			return quoted.Groups[1].Value;
		var trimmed = text.Trim();
		if (trimmed.EndsWith(';'))
			trimmed = trimmed[..^1];
		return trimmed.Trim().Trim('"', '\'');
	}

	/// <summary>Three numbers from text of the form {a, b, c}; zeros when it does not match.</summary>
	public static double[] ArrayValue(string text)
	{
		var match = ArrayPattern().Match(text);
		return match.Success ? [Numeric(match.Groups[1].Value), Numeric(match.Groups[2].Value), Numeric(match.Groups[3].Value)] : new double[3];
	}

	/// <summary>The numbers of a comma separated list, with or without braces.</summary>
	public static List<double> NumberList(string text)
	{
		var list = ListPattern().Match(text);
		if (list.Success)
			text = list.Groups[1].Value;
		return [.. text.Trim().Trim('"', '\'', ';').Split(',').Select(Numeric)];
	}

	/// <summary>Whether text says true or 1.</summary>
	public static bool BoolValue(string text) => text.Trim().ToLowerInvariant().TrimEnd(';') is "true" or "1";

	/// <summary>A picked entry of a randomstring call; null when the text has none.</summary>
	internal static string? RandomChoice(string text)
	{
		var match = RandomStringPattern().Match(text);
		if (!match.Success)
			return null;
		var values = match.Groups[1].Value.Split(',').Select(value => value.Trim()).Where(value => value != "").ToList();
		return values.Count == 0 ? null : values[ParticleRandom.Below(values.Count)];
	}

	internal static Regex LeadingNumber() => LeadingNumberPattern();

	internal static Regex List() => ListPattern();

	private sealed class Parser(string text, Dictionary<string, double> environment)
	{
		public string Text { get; } = text;

		public int Position { get; private set; }

		public bool Bad { get; private set; }

		public void Space()
		{
			while (Position < Text.Length && (Text[Position] == ' ' || Text[Position] == '\t'))
				Position++;
		}

		public double Sum()
		{
			var value = Product();
			while (true)
			{
				if (Eat("+"))
					value += Product();
				else if (Eat("-"))
					value -= Product();
				else
					return value;
			}
		}

		private bool Eat(string token)
		{
			Space();
			if (string.CompareOrdinal(Text, Position, token, 0, token.Length) == 0 && Position + token.Length <= Text.Length)
			{
				Position += token.Length;
				return true;
			}
			return false;
		}

		private double Product()
		{
			var value = Power();
			while (true)
			{
				if (Eat("*"))
					value *= Power();
				else if (Eat("/"))
					value /= Power();
				else if (Eat("%"))
					value %= Power();
				else
					return value;
			}
		}

		private double Power()
		{
			var value = Unary();
			if (Eat("^") || Eat("**"))
				return Math.Pow(value, Power());
			return value;
		}

		private double Unary()
		{
			if (Eat("-"))
				return -Unary();
			if (Eat("+"))
				return Unary();
			if (Eat("("))
			{
				var inner = Sum();
				Bad = Bad || !Eat(")");
				return inner;
			}
			var number = LeadingNumberPattern().Match(Text[Position..]).Value;
			if (number != "")
			{
				Position += number.Length;
				return GoNumber.ParseFloat(number);
			}
			var start = Position;
			while (Position < Text.Length && (Text[Position] == '_' || Text[Position] == '.' || (Text[Position] >= '0' && Text[Position] <= '9') || ((Text[Position] | 32) >= 'a' && (Text[Position] | 32) <= 'z')))
				Position++;
			var name = Text[start..Position].ToLowerInvariant();
			if (name.StartsWith("math.", StringComparison.Ordinal))
				name = name[5..];
			if (!Eat("("))
			{
				var found = environment.TryGetValue(name, out var variable);
				if (!found && name == "pi")
				{
					variable = Math.PI;
					found = true;
				}
				Bad = Bad || !found;
				return variable;
			}
			var args = new List<double>();
			while (!Eat(")"))
			{
				args.Add(Sum());
				if (!Eat(","))
				{
					Bad = Bad || !Eat(")");
					break;
				}
			}
			double Arg(int index)
			{
				if (index < args.Count)
					return args[index];
				Bad = true;
				return 0;
			}
			switch (name)
			{
				case "cos":
					return Math.Cos(Arg(0));
				case "sin":
					return Math.Sin(Arg(0));
				case "max":
					return args.Append(Arg(0)).Max();
				case "min":
					return args.Append(Arg(0)).Min();
				case "int":
					return Math.Floor(Arg(0));
				case "random":
					return ParticleRandom.Between(Arg(0), Arg(1));
				case "degtorad":
					return Arg(0) * Math.PI / 180;
				case "getangle":
					return Math.Atan2(-Arg(1), Arg(0));
			}
			Bad = true;
			return 0;
		}
	}
}
