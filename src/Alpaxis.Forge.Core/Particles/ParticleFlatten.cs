using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Alpaxis.Forge.Particles;

/// <summary>Runs a particle script that is built from functions, parameters, loops and conditions, and writes the emitters it sets up as plain statements that <see cref="ParticleScript"/> reads.</summary>
internal static class ParticleFlatten
{
	/// <summary>The script as plain emitter statements, or null when it defines no functions or cannot be run.</summary>
	public static string? Run(string code, double mouseX = 0, double mouseY = 0)
	{
		if (!code.Contains("function", StringComparison.OrdinalIgnoreCase))
			return null;
		try
		{
			var machine = new Machine { MouseX = mouseX, MouseY = mouseY };
			new Parser(Lexer.Tokens(code), machine).Program();
			machine.Start();
			return machine.Render();
		}
		catch (FormatException)
		{
			return null;
		}
	}

	private enum Kind { Number, Text, Name, Mark, End }

	private readonly record struct Token(Kind Kind, string Text);

	private static class Lexer
	{
		private static readonly string[] Marks = ["==", "!=", "<=", ">=", "&&", "||", "++", "--", "+=", "-="];

		public static List<Token> Tokens(string code)
		{
			var tokens = new List<Token>();
			for (var at = 0; at < code.Length;)
			{
				var ch = code[at];
				if (char.IsWhiteSpace(ch))
				{
					at++;
				}
				else if (ch == '/' && at + 1 < code.Length && code[at + 1] == '/')
				{
					while (at < code.Length && code[at] != '\n')
						at++;
				}
				else if (ch == '/' && at + 1 < code.Length && code[at + 1] == '*')
				{
					var end = code.IndexOf("*/", at + 2, StringComparison.Ordinal);
					at = end < 0 ? code.Length : end + 2;
				}
				else if (char.IsDigit(ch) || (ch == '.' && at + 1 < code.Length && char.IsDigit(code[at + 1])))
				{
					var start = at;
					while (at < code.Length && (char.IsDigit(code[at]) || code[at] == '.'))
						at++;
					tokens.Add(new Token(Kind.Number, code[start..at]));
				}
				else if (char.IsLetter(ch) || ch == '_')
				{
					var start = at;
					while (at < code.Length && (char.IsLetterOrDigit(code[at]) || code[at] == '_'))
						at++;
					tokens.Add(new Token(Kind.Name, code[start..at]));
				}
				else if (ch == '"')
				{
					var builder = new StringBuilder();
					for (at++; at < code.Length && code[at] != '"'; at++)
					{
						if (code[at] == '\\' && at + 1 < code.Length)
							at++;
						builder.Append(code[at]);
					}
					at++;
					tokens.Add(new Token(Kind.Text, builder.ToString()));
				}
				else
				{
					var mark = Marks.FirstOrDefault(candidate => string.CompareOrdinal(code, at, candidate, 0, 2) == 0) ?? ch.ToString();
					tokens.Add(new Token(Kind.Mark, mark));
					at += mark.Length;
				}
			}
			tokens.Add(new Token(Kind.End, ""));
			return tokens;
		}
	}

	private enum Flow { Next, Return }

	private abstract class Target(int id)
	{
		public int Id { get; } = id;
	}

	private sealed class ImageTarget(int id) : Target(id);

	private sealed class EmitterTarget(int id) : Target(id);

	private sealed class ParticleTarget(int id) : Target(id);

	private sealed class Image
	{
		public string X = "", Y = "";
		public readonly Dictionary<string, string> Emitter = [];
		public readonly Dictionary<string, string> Particle = [];
		public readonly List<string> Modifiers = [];
	}

	private sealed class Function(List<string> names, Func<Flow> body)
	{
		public List<string> Names { get; } = names;

		public Func<Flow> Body { get; } = body;
	}

	private sealed class Machine
	{
		private const int Limit = 400000;
		private int _steps;
		private int _depth;
		private object? _result;
		public readonly Dictionary<string, Function> Functions = new(StringComparer.OrdinalIgnoreCase);
		public readonly Dictionary<string, object?> This = new(StringComparer.OrdinalIgnoreCase);
		public readonly Dictionary<string, object?> Player = new(StringComparer.OrdinalIgnoreCase) { ["dir"] = 3.0, ["x"] = 0.0, ["y"] = 0.0 };
		public readonly SortedDictionary<int, Image> Images = [];
		public readonly List<Target> With = [];
		public Dictionary<string, object?> Locals = new(StringComparer.OrdinalIgnoreCase);
		public double MouseX { get; init; }
		public double MouseY { get; init; }

		public void Step()
		{
			if (++_steps > Limit)
				throw new FormatException("The script runs too long.");
		}

		public void Start()
		{
			if (Functions.ContainsKey("oncreated"))
				Call("oncreated", []);
			else if (Functions.ContainsKey("ontimeout"))
				Call("ontimeout", []);
		}

		public Image ImageOf(int id)
		{
			if (!Images.TryGetValue(id, out var image))
				Images[id] = image = new Image();
			return image;
		}

		public object? Call(string name, List<object?> arguments)
		{
			Step();
			if (Functions.TryGetValue(name, out var function))
			{
				if (_depth >= 40)
					throw new FormatException("The script calls itself too deep.");
				var saved = Locals;
				Locals = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
				for (var index = 0; index < function.Names.Count; index++)
					Locals[function.Names[index]] = index < arguments.Count ? arguments[index] : 0.0;
				_depth++;
				_result = 0.0;
				function.Body();
				_depth--;
				Locals = saved;
				return _result;
			}
			double Number(int index) => index < arguments.Count ? Convert(arguments[index]) : 0.0;
			return name.ToLowerInvariant() switch
			{
				"sin" => Math.Sin(Number(0)),
				"cos" => Math.Cos(Number(0)),
				"abs" => Math.Abs(Number(0)),
				"int" => Math.Truncate(Number(0)),
				"sqrt" => Math.Sqrt(Number(0)),
				"min" => Math.Min(Number(0), Number(1)),
				"max" => Math.Max(Number(0), Number(1)),
				"random" => (Number(0) + Number(1)) / 2,
				"getangle" => (Math.Atan2(-Number(1), Number(0)) + 2 * Math.PI) % (2 * Math.PI),
				_ => 0.0,
			};
		}

		public void Return(object? value) => _result = value;

		public static double Convert(object? value) => value switch
		{
			double number => number,
			bool flag => flag ? 1 : 0,
			string text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0,
			_ => 0,
		};

		public static bool Truthy(object? value) => value switch
		{
			bool flag => flag,
			double number => number != 0,
			string text => text.Length > 0,
			_ => value is not null,
		};

		public static string Text(object? value) => value switch
		{
			bool flag => flag ? "true" : "false",
			double number => number.ToString("R", CultureInfo.InvariantCulture),
			string text => "\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
			List<object?> list => "{" + string.Join(", ", list.Select(Text)) + "}",
			_ => "0",
		};

		public string Render()
		{
			var builder = new StringBuilder();
			foreach (var (id, image) in Images)
			{
				if (!image.Particle.ContainsKey("image"))
					continue;
				builder.Append(CultureInfo.InvariantCulture, $"with (findimg({id})) {{\n");
				if (image.X != "")
					builder.Append(CultureInfo.InvariantCulture, $"x = {image.X}\n");
				if (image.Y != "")
					builder.Append(CultureInfo.InvariantCulture, $"y = {image.Y}\n");
				foreach (var (name, value) in image.Particle)
					builder.Append(CultureInfo.InvariantCulture, $"emitter.particle.{name} = {value}\n");
				foreach (var (name, value) in image.Emitter)
					builder.Append(CultureInfo.InvariantCulture, $"emitter.{name} = {value}\n");
				foreach (var modifier in image.Modifiers)
					builder.Append(modifier).Append('\n');
				builder.Append("}\n");
			}
			return builder.ToString();
		}

		public object? Get(Target target, string name)
		{
			switch (target)
			{
				case ImageTarget when name.Equals("emitter", StringComparison.OrdinalIgnoreCase):
					return new EmitterTarget(target.Id);
				case EmitterTarget when name.Equals("particle", StringComparison.OrdinalIgnoreCase):
					return new ParticleTarget(target.Id);
				case ImageTarget:
					var image = ImageOf(target.Id);
					return name.ToLowerInvariant() switch { "x" => Parse(image.X), "y" => Parse(image.Y), _ => 0.0 };
				case EmitterTarget:
					return ImageOf(target.Id).Emitter.TryGetValue(name.ToLowerInvariant(), out var emitter) ? Parse(emitter) : 0.0;
				default:
					return ImageOf(target.Id).Particle.TryGetValue(name.ToLowerInvariant(), out var particle) ? Parse(particle) : 0.0;
			}
		}

		private static object Parse(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : text;

		public void Set(Target target, string name, object? value)
		{
			var image = ImageOf(target.Id);
			var key = name.ToLowerInvariant();
			var text = Text(value);
			switch (target)
			{
				case ImageTarget when key == "x":
					image.X = text;
					break;
				case ImageTarget when key == "y":
					image.Y = text;
					break;
				case EmitterTarget:
					image.Emitter[key] = text;
					break;
				case ParticleTarget:
					image.Particle[key] = text;
					break;
			}
		}

		public object? Method(Target target, string name, List<object?> arguments)
		{
			if (target is not EmitterTarget)
				return 0.0;
			var image = ImageOf(target.Id);
			var key = name.ToLowerInvariant();
			if (key == "removemodifiers")
				image.Modifiers.Clear();
			else if (key is "addlocalmodifier" or "addemitmodifier" or "addtemplatemodifier")
				image.Modifiers.Add("emitter." + key + "(" + string.Join(", ", arguments.Select(Text)) + ")");
			return 0.0;
		}
	}

	private sealed class Parser(List<Token> tokens, Machine machine)
	{
		private int _at;

		private Token Peek => tokens[_at];

		private bool Is(string mark) => Peek.Kind == Kind.Mark && Peek.Text == mark;

		private bool Word(string word) => Peek.Kind == Kind.Name && Peek.Text.Equals(word, StringComparison.OrdinalIgnoreCase);

		private bool Take(string mark)
		{
			if (!Is(mark))
				return false;
			_at++;
			return true;
		}

		private void Need(string mark)
		{
			if (!Take(mark))
				throw new FormatException("Expected " + mark);
		}

		public void Program()
		{
			while (Peek.Kind != Kind.End)
			{
				if (Word("function"))
				{
					_at++;
					var name = tokens[_at++].Text;
					Need("(");
					var names = new List<string>();
					while (!Is(")") && Peek.Kind != Kind.End)
					{
						var parameter = tokens[_at++].Text;
						if (Is(".") && parameter.Equals("temp", StringComparison.OrdinalIgnoreCase))
						{
							_at++;
							parameter = tokens[_at++].Text;
						}
						names.Add(parameter);
						Take(",");
					}
					Need(")");
					machine.Functions[name] = new Function(names, Statement());
				}
				else
				{
					_at++;
				}
			}
		}

		private Func<Flow> Statement()
		{
			if (Take(";"))
				return () => Flow.Next;
			if (Is("{"))
			{
				_at++;
				var list = new List<Func<Flow>>();
				while (!Is("}") && Peek.Kind != Kind.End)
					list.Add(Statement());
				Need("}");
				return () =>
				{
					foreach (var statement in list)
						if (statement() == Flow.Return)
							return Flow.Return;
					return Flow.Next;
				};
			}
			if (Word("if"))
			{
				_at++;
				Need("(");
				var condition = Expression();
				Need(")");
				var then = Statement();
				Func<Flow>? otherwise = null;
				if (Word("else"))
				{
					_at++;
					otherwise = Statement();
				}
				return () => Machine.Truthy(condition()) ? then() : otherwise?.Invoke() ?? Flow.Next;
			}
			if (Word("for"))
			{
				_at++;
				Need("(");
				var init = Simple();
				Need(";");
				var condition = Expression();
				Need(";");
				var step = Simple();
				Need(")");
				var body = Statement();
				return () =>
				{
					for (init(); Machine.Truthy(condition()); step())
					{
						machine.Step();
						if (body() == Flow.Return)
							return Flow.Return;
					}
					return Flow.Next;
				};
			}
			if (Word("with"))
			{
				_at++;
				Need("(");
				var subject = Expression();
				Need(")");
				var body = Statement();
				return () =>
				{
					if (subject() is not Target target)
						return Flow.Next;
					machine.With.Add(target);
					try { return body(); }
					finally { machine.With.RemoveAt(machine.With.Count - 1); }
				};
			}
			if (Word("return"))
			{
				_at++;
				var value = Is(";") || Is("}") ? () => 0.0 : Expression();
				Take(";");
				return () =>
				{
					machine.Return(value());
					return Flow.Return;
				};
			}
			var simple = Simple();
			Take(";");
			return () =>
			{
				simple();
				return Flow.Next;
			};
		}

		private Action Simple()
		{
			var start = _at;
			var path = Path();
			if (path is null)
			{
				_at = start;
				var skipped = Expression();
				return () => skipped();
			}
			if (Take("="))
			{
				var value = Expression();
				return () => path.Set(value());
			}
			if (Take("+=") || Is("-="))
			{
				var minus = Is("-=");
				if (minus)
					_at++;
				var value = Expression();
				return () => path.Set(Machine.Convert(path.Get()) + (minus ? -1 : 1) * Machine.Convert(value()));
			}
			if (Take("++"))
				return () => path.Set(Machine.Convert(path.Get()) + 1);
			if (Take("--"))
				return () => path.Set(Machine.Convert(path.Get()) - 1);
			return () => path.Get();
		}

		private Func<object?> Expression() => Conditional();

		private Func<object?> Conditional()
		{
			var condition = Binary(0);
			if (!Take("?"))
				return condition;
			var yes = Conditional();
			Need(":");
			var no = Conditional();
			return () => Machine.Truthy(condition()) ? yes() : no();
		}

		private static readonly string[][] Levels =
		[
			["||"], ["&&"], ["==", "!="], ["<", ">", "<=", ">="], ["+", "-"], ["*", "/", "%"],
		];

		private Func<object?> Binary(int level)
		{
			if (level == Levels.Length)
				return Unary();
			var left = Binary(level + 1);
			while (Peek.Kind == Kind.Mark && Levels[level].Contains(Peek.Text))
			{
				var op = tokens[_at++].Text;
				var right = Binary(level + 1);
				var before = left;
				left = () => Apply(op, before(), right());
			}
			return left;
		}

		private static object Apply(string op, object? a, object? b)
		{
			if (op == "||")
				return Machine.Truthy(a) || Machine.Truthy(b);
			if (op == "&&")
				return Machine.Truthy(a) && Machine.Truthy(b);
			if (a is string left && b is string right && op is "==" or "!=")
				return (left == right) == (op == "==");
			double x = Machine.Convert(a), y = Machine.Convert(b);
			return op switch
			{
				"==" => x == y,
				"!=" => x != y,
				"<" => x < y,
				">" => x > y,
				"<=" => x <= y,
				">=" => x >= y,
				"+" => a is string or List<object?> ? throw new FormatException("Text is not added.") : x + y,
				"-" => x - y,
				"*" => x * y,
				"/" => y == 0 ? 0 : x / y,
				_ => y == 0 ? 0 : x % y,
			};
		}

		private Func<object?> Unary()
		{
			if (Take("-"))
			{
				var inner = Unary();
				return () => -Machine.Convert(inner());
			}
			if (Take("!"))
			{
				var inner = Unary();
				return () => !Machine.Truthy(inner());
			}
			return Primary();
		}

		private Func<object?> Primary()
		{
			var token = Peek;
			if (token.Kind == Kind.Number)
			{
				_at++;
				var number = double.Parse(token.Text, CultureInfo.InvariantCulture);
				return () => number;
			}
			if (token.Kind == Kind.Text)
			{
				_at++;
				return () => token.Text;
			}
			if (Take("("))
			{
				var inner = Expression();
				Need(")");
				return inner;
			}
			if (Take("{"))
			{
				var items = new List<Func<object?>>();
				while (!Is("}") && Peek.Kind != Kind.End)
				{
					items.Add(Expression());
					Take(",");
				}
				Need("}");
				return () => items.Select(item => item()).ToList();
			}
			if (Word("true") || Word("false"))
			{
				var flag = Word("true");
				_at++;
				return () => flag;
			}
			var path = Path() ?? throw new FormatException("Unexpected " + token.Text);
			return path.Get;
		}

		private PathNode? Path()
		{
			if (Peek.Kind != Kind.Name)
				return null;
			var segments = new List<Segment>();
			while (true)
			{
				if (Peek.Kind != Kind.Name)
					throw new FormatException("Expected a name");
				var name = tokens[_at++].Text;
				List<Func<object?>>? arguments = null;
				if (Take("("))
				{
					arguments = [];
					while (!Is(")") && Peek.Kind != Kind.End)
					{
						arguments.Add(Expression());
						Take(",");
					}
					Need(")");
				}
				while (Is("["))
				{
					_at++;
					Expression();
					Need("]");
				}
				segments.Add(new Segment(name, arguments));
				if (!Take("."))
					break;
			}
			return new PathNode(machine, segments);
		}
	}

	private sealed record Segment(string Name, List<Func<object?>>? Arguments);

	private sealed class PathNode(Machine machine, List<Segment> segments)
	{
		public object? Get() => Walk(false, null);

		public void Set(object? value) => Walk(true, value);

		private object? Walk(bool assign, object? value)
		{
			object? current = null;
			var scope = "";
			for (var index = 0; index < segments.Count; index++)
			{
				var segment = segments[index];
				var name = segment.Name;
				var last = index == segments.Count - 1;
				var arguments = segment.Arguments?.Select(argument => argument()).ToList();
				if (index == 0)
				{
					var key = name.ToLowerInvariant();
					if (arguments is not null)
					{
						current = key == "findimg" ? new ImageTarget((int)Machine.Convert(arguments.FirstOrDefault())) : machine.With.Count > 0 && machine.With[^1] is EmitterTarget emitter && !machine.Functions.ContainsKey(name) ? machine.Method(emitter, name, arguments) : machine.Call(name, arguments);
						continue;
					}
					if (key is "temp" or "this" or "player" or "thiso")
					{
						scope = key == "thiso" ? "this" : key;
						continue;
					}
					if (key is "mousex" or "mousey" && !machine.Locals.ContainsKey(name))
					{
						current = key == "mousex" ? machine.MouseX : machine.MouseY;
						continue;
					}
					if (key == "pi")
					{
						current = Math.PI;
						continue;
					}
					if (key is "emitter" or "particle" && machine.With.Count > 0)
					{
						var id = machine.With[^1].Id;
						current = key == "emitter" ? new EmitterTarget(id) : new ParticleTarget(id);
						continue;
					}
					if (machine.Locals.ContainsKey(name) && last)
					{
						if (assign)
							machine.Locals[name] = value;
						return machine.Locals[name];
					}
					if (machine.With.Count > 0)
					{
						if (last && assign)
						{
							machine.Set(machine.With[^1], name, value);
							return value;
						}
						current = machine.Get(machine.With[^1], name);
						continue;
					}
					if (last && assign)
					{
						machine.Locals[name] = value;
						return value;
					}
					current = 0.0;
					continue;
				}
				if (scope != "" && index == 1)
				{
					var store = scope == "temp" ? machine.Locals : scope == "this" ? machine.This : machine.Player;
					if (assign && last)
					{
						store[name] = value;
						return value;
					}
					current = store.TryGetValue(name, out var found) ? found : 0.0;
					scope = "";
					continue;
				}
				if (current is Target target)
				{
					if (arguments is not null)
					{
						current = machine.Method(target, name, arguments);
						continue;
					}
					if (assign && last)
					{
						machine.Set(target, name, value);
						return value;
					}
					current = machine.Get(target, name);
					continue;
				}
				current = 0.0;
			}
			return current;
		}
	}
}
