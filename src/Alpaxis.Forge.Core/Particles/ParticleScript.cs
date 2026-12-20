using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Particles;

/// <summary>Reads GS2 particle scripts into emitter configurations.</summary>
public static partial class ParticleScript
{
	private const string ModifierArgs = @"\s*\(\s*""([^""]+)""\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*(.+?)\s*,\s*((?:[^),]|\([^)]*\))+)\s*\)";
	private const RegexOptions Flags = RegexOptions.IgnoreCase;

	private static readonly Regex EmitModifier = new(@"(?:emitter\.)?addemitmodifier" + ModifierArgs, Flags);
	private static readonly Regex TemplateModifier = new(@"(?:emitter\.)?addtemplatemodifier" + ModifierArgs, Flags);
	private static readonly Regex LocalModifier = new(@"(?:emitter\.)?addlocalmodifier" + ModifierArgs, Flags);
	private static readonly Regex GlobalModifier = new(@"addglobalmodifier" + ModifierArgs, Flags);
	private static readonly Regex StrictLocal = new(@"^(?:[\w.]+\s*=\s*)?emitter\.addlocalmodifier" + ModifierArgs, Flags);
	private static readonly Regex Advance = new(@"^(?:emitter\.)?advancetime\s*\(\s*(.+?)\s*\)\s*;?$", Flags);
	private static readonly Regex RemoveModifiers = new(@"^(?:emitter\.)?removemodifiers\s*\(\s*\)\s*;?$", Flags);
	private static readonly Regex RemoveParticles = new(@"^(?:emitter\.)?removeparticles\s*\(\s*\)\s*;?$", Flags);
	private static readonly Regex ShowImage = new(@"^showimg\s*\(\s*(\d+)\s*,\s*""([^""]+)""\s*,\s*(.+?)\s*,\s*(.+?)\s*\)\s*;?$", Flags);
	private static readonly Regex HideImage = new(@"^hideimg\s*\(\s*(\d+)\s*\)\s*;?$", Flags);
	private static readonly Regex ImageZoom = new(@"^changeimgzoom\s*\(\s*(\d+)\s*,\s*(.+?)\s*\)\s*;?$", Flags);
	private static readonly Regex ImageVis = new(@"^changeimgvis\s*\(\s*(\d+)\s*,\s*(.+?)\s*\)\s*;?$", Flags);
	private static readonly Regex ImageColors = new(@"^changeimgcolors\s*\(\s*(\d+)\s*,\s*(.+?)\s*,\s*(.+?)\s*,\s*(.+?)\s*,\s*(.+?)\s*\)\s*;?$", Flags);
	private static readonly Regex XPattern = new(@"^x\s*=\s*(.+?);?$", Flags);
	private static readonly Regex YPattern = new(@"^y\s*=\s*(.+?);?$", Flags);
	private static readonly Regex OnlyParticle = new(@"^emitter\.particle\.(\w+)\s*=\s*(.+?);?$", Flags);
	private static readonly Regex OnlyEmitter = new(@"^emitter\.(\w+)\s*=\s*(.+?);?$", Flags);
	private static readonly Regex AddModPattern = new(@"(?:([\w.]+)\.)?\baddmod\s*\(\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*([^,]+)\s*,\s*((?:[^),]|\([^)]*\))+)\s*\)", Flags);
	private static readonly Regex ModVar = new(@"([\w.]+)\s*=\s*(?:emitter\.)?add(?:local|global|emit|template)modifier", Flags);
	private static readonly Regex WithMod = new(@"^with\s*\(\s*(.*?)\s*\)\s*\{?$", Flags);
	private static readonly Regex EmitPattern = new(@"^(?:emitter\.)?emit\s*\(\s*\)\s*;?$", Flags);
	private static readonly Regex EmitAt = new(@"^(?:emitter\.)?emitat\s*\(\s*(.+?)\s*\)\s*;?$", Flags);
	private static readonly Regex AdvancedPattern = new(@"findimg\s*\(|emitter\.particle\.", Flags);
	private static readonly Regex Conditional = new(@"if\s*\(\s*this\.attr\[2\]\s*==\s*""Graal5516715""\s*\)\s*\{([^{}]*)\}\s*else\s*\{([^{}]*)\}", Flags);
	private static readonly Regex Loop = new(@"for\s*\(\s*temp\.(\w+)\s*=\s*([^;]+)\s*;\s*temp\.(\w+)\s*<\s*([^;]+)\s*;\s*temp\.(\w+)\+\+\s*\)", Flags);
	private static readonly Regex LoopBody = new(@"for\s*\(\s*temp\.\w+\s*=\s*[^;]+\s*;\s*temp\.\w+\s*<\s*[^;]+\s*;\s*temp\.\w+\+\+\s*\)\s*\{[\s\S]*?\n\s*\}", Flags);
	private static readonly Regex FindImage = new(@"with\s*\(\s*findimg\s*\(([^)]*)\)\s*\)", Flags);
	private static readonly Regex LineComment = new(@"//.*$", RegexOptions.Multiline);
	private static readonly Regex BlockComment = new(@"/\*[\s\S]*?\*/");
	private static readonly Regex DropPattern = new(@"with\s*\(\s*(dropemitter|dropwateremitter)\s*\)", Flags);
	private static readonly Regex EmitterIndex = new(@"with\s*\(\s*emitter\.particles\[(\d+)\]", Flags);
	private static readonly Regex IndexPattern = new(@"with\s*\(\s*particles\[(\d+)\]", Flags);
	private static readonly Regex WithParticle = new(@"with\s*\(\s*particle\s*\)", Flags);
	private static readonly Regex WithPattern = new(@"with\s*\(\s*(findimg|emitter|emitter\.particle)", Flags);
	private static readonly Regex Assign = new(@"(\w+)\s*=\s*(.+?)(?:;|$)");
	private static readonly Regex SingleParticle = new(@"emitter\.particle\.(\w+)\s*=\s*(.+);?$", Flags);
	private static readonly Regex EmitterAssign = new(@"emitter\.(\w+)\s*=\s*(.+?)(?:;|$)", Flags);
	private static readonly Regex IndexedParticle = new(@"emitter\.particles?\[?(\d+)?\]?\.(\w+)\s*=\s*(.+);?$", Flags);
	private static readonly Regex DropParticle = new(@"particle\.(\w+)\s*=\s*(.+?)(?:;|$)");

	/// <summary>Reads a GS2 particle script into an emitter configuration; mouseX and mouseY are the pointer's tile position the script sees.</summary>
	public static ParticleConfig Parse(string code, double mouseX = 0, double mouseY = 0)
	{
		var original = code;
		if (ParticleFlatten.Run(code, mouseX, mouseY) is { Length: > 0 } flat)
		{
			var flattened = Parse(flat);
			flattened.Script = original;
			return flattened;
		}
		code = BlockComment.Replace(LineComment.Replace(code.Replace("\r", "", StringComparison.Ordinal), ""), "");
		var statics = StaticImages(code);
		if (ParseAdvanced(code) is { } advanced)
		{
			advanced.Statics = statics;
			advanced.Script = original;
			return advanced;
		}
		var config = NewConfig();
		config.Statics = statics;
		var context = new List<string>();
		var dropContext = new List<string>();
		ParticleConfig? drop = null;
		var inEmitter = false;
		var inDrop = false;
		var current = 0;
		string Top() => context.Count == 0 ? "" : context[^1];
		void Set(ParticleConfig target, int index, string property, string value) => SetParticle(Particle(target, index), property.ToLowerInvariant(), value.Trim(), ParticleExpression.Numeric);
		foreach (var raw in code.Split('\n'))
		{
			var line = StripComment(raw);
			if (line == "")
				continue;
			var target = inDrop ? drop! : config;
			var withModifier = WithMod.Match(line);
			if (withModifier.Success)
			{
				var name = withModifier.Groups[1].Value.ToLowerInvariant();
				if (target.Vars.ContainsKey(name) || name.Contains("modifier(", StringComparison.Ordinal))
				{
					if (!Statement(target, line))
						Modifier(target, line);
					if (inDrop)
						dropContext.Add("modifier");
					else
						context.Add("modifier");
					continue;
				}
			}
			if (AddModPattern.IsMatch(line))
			{
				Statement(target, line);
				continue;
			}
			var dropMatch = DropPattern.Match(line);
			if (dropMatch.Success)
			{
				inDrop = true;
				dropContext = [];
				context.Add(dropMatch.Groups[1].Value.ToLowerInvariant());
				drop = NewConfig();
				drop.EmitAutomatically = false;
				continue;
			}
			var indexMatch = EmitterIndex.Match(line);
			if (!indexMatch.Success)
				indexMatch = IndexPattern.Match(line);
			if (indexMatch.Success)
			{
				current = GoNumber.Atoi(indexMatch.Groups[1].Value);
				context.Add("particle");
				continue;
			}
			if (WithParticle.IsMatch(line) && !inDrop)
			{
				context.Add("particle");
				current = 0;
				continue;
			}
			var withMatch = WithPattern.Match(line);
			if (withMatch.Success)
			{
				var kind = withMatch.Groups[1].Value.ToLowerInvariant();
				if (kind != "emitter")
					kind = "findimg";
				context.Add(kind);
				inEmitter = true;
				continue;
			}
			if (line == "}")
			{
				if (inDrop && dropContext.Count > 0)
				{
					dropContext.RemoveAt(dropContext.Count - 1);
					continue;
				}
				if (context.Count > 0)
				{
					var popped = Top();
					context.RemoveAt(context.Count - 1);
					switch (popped)
					{
						case "emitter":
							inEmitter = false;
							break;
						case "particle":
							current = 0;
							break;
						case "findimg":
							inEmitter = inEmitter && context.Count > 0;
							break;
						case "dropemitter" or "dropwateremitter":
							inDrop = false;
							if (popped == "dropemitter")
								config.Drop = drop;
							else
								config.DropWater = drop;
							drop = null;
							dropContext = [];
							break;
					}
				}
				continue;
			}
			var top = Top();
			if (top is "emitter" or "findimg")
			{
				var assign = Assign.Match(line);
				if (assign.Success && AssignProperty(config, assign.Groups[1].Value.ToLowerInvariant(), assign.Groups[2].Value.Trim()))
					continue;
			}
			if (!inEmitter && !line.Contains("emitter.", StringComparison.Ordinal))
				continue;
			var single = SingleParticle.Match(line);
			if (single.Success)
			{
				Set(config, 0, single.Groups[1].Value, single.Groups[2].Value);
				continue;
			}
			var emitterAssign = EmitterAssign.Match(line);
			if (emitterAssign.Success && AssignProperty(config, emitterAssign.Groups[1].Value.ToLowerInvariant(), emitterAssign.Groups[2].Value.Trim()))
				continue;
			var indexed = IndexedParticle.Match(line);
			if (indexed.Success)
			{
				var index = indexed.Groups[1].Value != "" ? GoNumber.Atoi(indexed.Groups[1].Value) : current;
				Set(config, index, indexed.Groups[2].Value, indexed.Groups[3].Value);
				continue;
			}
			if (Top() == "particle")
			{
				var assign = Assign.Match(line);
				if (assign.Success)
				{
					Set(config, current, assign.Groups[1].Value, assign.Groups[2].Value);
					continue;
				}
			}
			if (inDrop)
			{
				var assign = Assign.Match(line);
				if (WithParticle.IsMatch(line))
					dropContext.Add("particle");
				else if (assign.Success && dropContext.Count > 0)
					Set(drop!, 0, assign.Groups[1].Value, assign.Groups[2].Value);
				else if (Statement(drop!, line) || Modifier(drop!, line))
				{
				}
				else if (assign.Success && AssignProperty(drop!, assign.Groups[1].Value.ToLowerInvariant(), assign.Groups[2].Value.Trim()))
				{
				}
				else if (DropParticle.Match(line) is { Success: true } dropParticle)
					Set(drop!, 0, dropParticle.Groups[1].Value, dropParticle.Groups[2].Value);
				continue;
			}
			if (!Statement(config, line))
				Modifier(config, line);
		}
		if (config.Particles.Count == 0)
		{
			var template = ParticleTemplate.CreateDefault();
			template.Lifetime = 1;
			template.Speed = 1;
			config.Particles = [template];
		}
		return config;
	}

	/// <summary>Reads a script and gives the result a name.</summary>
	public static ParticleConfig Scripted(string name, string code)
	{
		var config = Parse(code);
		config.Name = name;
		return config;
	}

	private static ParticleConfig NewConfig() => new() { Name = "Custom", DelayMin = 1, DelayMax = 1, MaxParticles = 100000, ParticleTypes = 1, EmitAutomatically = true, FirstInFront = true, ParticleLifetime = 1 };

	private static string StripComment(string line)
	{
		var comment = line.IndexOf("//", StringComparison.Ordinal);
		if (comment >= 0)
			line = line[..comment];
		return line.Trim();
	}

	private static ParticleTemplate Particle(ParticleConfig config, int index)
	{
		while (config.Particles.Count <= Math.Min(index, 99))
			config.Particles.Add(ParticleTemplate.CreateDefault());
		return config.Particles[Math.Min(index, 99)];
	}

	private static int Direction(string text)
	{
		var index = Array.IndexOf(new[] { "up", "left", "down", "right" }, ParticleExpression.StringValue(text).ToLowerInvariant());
		return index >= 0 ? index : (int)ParticleExpression.Numeric(ParticleExpression.StringValue(text)) & 3;
	}

	private static void SetParticle(ParticleTemplate template, string property, string value, Func<string, double> number)
	{
		switch (property)
		{
			case "image":
				template.Image = ParticleExpression.StringValue(value);
				break;
			case "text":
				template.Text = ParticleExpression.StringValue(value);
				break;
			case "sound":
				template.Sound = ParticleExpression.StringValue(value);
				break;
			case "polygon":
				template.Polygon = [.. ParticleExpression.NumberList(value)];
				break;
			case "ani":
				var text = ParticleExpression.StringValue(value);
				var comma = text.IndexOf(',', StringComparison.Ordinal);
				template.Ani = (comma >= 0 ? text[..comma] : text).Trim();
				if (comma >= 0)
					template.Dir = Direction(text[(comma + 1)..]);
				break;
			case "dir":
				template.Dir = Direction(value);
				break;
			case "font":
				template.Font = ParticleExpression.StringValue(value);
				break;
			case "style":
				template.Style = ParticleExpression.StringValue(value);
				break;
			case "textshadow":
				template.Shadow = ParticleExpression.BoolValue(value);
				break;
			case "useowncenter":
				template.OwnCenter = ParticleExpression.BoolValue(value);
				break;
			case "rotationcenter":
				CopyInto(template.Center, ParticleExpression.NumberList(value));
				break;
			case "shadowoffset":
				CustomShadow(template);
				CopyInto(template.Shift, ParticleExpression.NumberList(value));
				break;
			case "shadowcolor":
				CustomShadow(template);
				CopyInto(template.Tint, ParticleExpression.NumberList(value));
				break;
			case "partx" or "party" or "partw" or "parth":
				template.Part["xywh".IndexOf(property[4], StringComparison.Ordinal)] = Math.Max(0, Math.Min(16000, (int)number(value)));
				break;
			case "offset" or "attachoffset":
				template.Offset = ParticleExpression.ArrayValue(value);
				break;
			case "movementvector":
				var vector = ParticleExpression.ArrayValue(value);
				for (var axis = 0; axis < 3; axis++)
				{
					if (!template.HasMove[axis])
					{
						template.Move[axis] = vector[axis];
						template.HasMove[axis] = true;
					}
				}
				break;
			case "movex" or "movey" or "movez":
				var component = property[4] - 'x';
				template.Move[component] = number(value);
				template.HasMove[component] = true;
				break;
			case "zoom":
				template.Zoom = number(value);
				break;
			case "red":
				template.Red = number(value);
				break;
			case "green":
				template.Green = number(value);
				break;
			case "blue":
				template.Blue = number(value);
				break;
			case "alpha":
				template.Alpha = number(value);
				break;
			case "mode":
				template.Mode = number(value);
				break;
			case "lifetime":
				template.Lifetime = number(value);
				break;
			case "angle":
				template.Angle = number(value);
				break;
			case "zangle":
				template.ZAngle = number(value);
				break;
			case "speed":
				template.Speed = number(value);
				break;
			case "rotation":
				template.Rotation = number(value);
				break;
			case "spin":
				template.Spin = number(value);
				break;
			case "stretchx":
				template.StretchX = ParticleTemplate.LimitStretch(number(value));
				break;
			case "stretchy":
				template.StretchY = ParticleTemplate.LimitStretch(number(value));
				break;
			case "layer":
				template.Layer = (int)number(value);
				break;
		}
	}

	private static void CopyInto(double[] target, List<double> source)
	{
		for (var index = 0; index < Math.Min(target.Length, source.Count); index++)
			target[index] = source[index];
	}

	private static void CustomShadow(ParticleTemplate template)
	{
		if (template.CustomShadow)
			return;
		template.CustomShadow = true;
		template.Shift = [1, 1];
		template.Tint = [0, 0, 0, 1];
	}

	private static bool AssignProperty(ParticleConfig config, string property, string value)
	{
		switch (property)
		{
			case "emitautomatically":
				config.EmitAutomatically = ParticleExpression.BoolValue(value);
				return true;
			case "firstinfront":
				config.FirstInFront = ParticleExpression.BoolValue(value);
				return true;
			case "checkbelowterrain":
				config.CheckBelowTerrain = ParticleExpression.BoolValue(value);
				return true;
			case "forceaboveterrain":
				config.ForceAboveTerrain = ParticleExpression.BoolValue(value);
				return true;
			case "emitatterrainheight":
				config.EmitAtTerrainHeight = ParticleExpression.BoolValue(value);
				return true;
			case "autorotation":
				config.AutoRotation = ParticleExpression.BoolValue(value);
				return true;
			case "wraptoclippingbox":
				config.WrapToClippingBox = ParticleExpression.BoolValue(value);
				return true;
			case "cliptoscreen":
				config.ClipToScreen = ParticleExpression.BoolValue(value);
				return true;
			case "noclipping":
				config.NoClipping = ParticleExpression.BoolValue(value);
				return true;
			case "isfrozen":
				config.Frozen = ParticleExpression.BoolValue(value);
				return true;
			case "attachposition":
				config.AttachPosition = ParticleExpression.BoolValue(value);
				return true;
			case "delaymin":
				config.DelayMin = ParticleExpression.Numeric(value);
				return true;
			case "delaymax":
				config.DelayMax = ParticleExpression.Numeric(value);
				return true;
			case "nrofparticles":
				config.NrofParticles = (int)Math.Floor(ParticleExpression.Numeric(value));
				return true;
			case "maxparticles":
				config.MaxParticles = (int)Math.Floor(ParticleExpression.Numeric(value));
				return true;
			case "particletypes":
				config.ParticleTypes = (int)Math.Floor(ParticleExpression.Numeric(value));
				return true;
			case "emissionoffset":
				config.Offset = ParticleExpression.ArrayValue(value);
				return true;
			case "clippingbox":
				var list = ParticleExpression.List().Match(value);
				if (list.Success)
					value = list.Groups[1].Value;
				var box = new double[6];
				var parts = value.Split(',');
				for (var index = 0; index < parts.Length && index < 6; index++)
					box[index] = ParticleExpression.Numeric(parts[index]);
				config.ClippingBox = box;
				return true;
			case "particlelifetime":
				config.ParticleLifetime = ParticleExpression.Numeric(value);
				return true;
			case "movementfactor":
				config.MoveScale = ParticleExpression.Numeric(value);
				return true;
			case "layer":
				config.Layer = (int)ParticleExpression.Numeric(value);
				return true;
			case "continueafterdestroy" or "showontop" or "showonground" or "switchyandzaxis":
				return true;
		}
		return false;
	}

	private static ParticleModifier NewModifier(Match match, string scope, Dictionary<string, double>? environment = null)
	{
		environment ??= ParticleExpression.CreateEnvironment("", 0, 0);
		var last = match.Groups[7].Value;
		if (last.Contains('(', StringComparison.Ordinal) && !last.EndsWith(')'))
			last += ")";
		return new ParticleModifier
		{
			Scope = scope,
			Type = match.Groups[1].Value.ToLowerInvariant(),
			MinTime = ParticleExpression.Value(match.Groups[2].Value, environment),
			MaxTime = ParticleExpression.Value(match.Groups[3].Value, environment),
			Attribute = match.Groups[4].Value.ToLowerInvariant(),
			Operation = match.Groups[5].Value.ToLowerInvariant(),
			MinVal = ParticleExpression.Value(match.Groups[6].Value, environment),
			MaxVal = ParticleExpression.Value(last, environment),
		};
	}

	private static void AddModifier(ParticleConfig config, string line, ParticleModifier modifier, bool template)
	{
		var list = template ? config.TemplateModifiers : config.Modifiers;
		list.Add(modifier);
		config.Recent = new ModifierRef(template, list.Count - 1);
		var variable = ModVar.Match(line);
		if (variable.Success)
			config.Vars[variable.Groups[1].Value.ToLowerInvariant()] = config.Recent;
	}

	private static void AddMod(ParticleConfig config, Match match)
	{
		var reference = config.Recent;
		if (config.Vars.TryGetValue(match.Groups[1].Value.ToLowerInvariant(), out var named))
			reference = named;
		if (reference is null)
			return;
		var list = reference.Template ? config.TemplateModifiers : config.Modifiers;
		if (reference.Index < list.Count)
		{
			var environment = ParticleExpression.CreateEnvironment("", 0, 0);
			list[reference.Index].Extra.Add(new ParticleChange(match.Groups[2].Value.ToLowerInvariant(), match.Groups[3].Value.ToLowerInvariant(), ParticleExpression.Value(match.Groups[4].Value, environment), ParticleExpression.Value(match.Groups[5].Value, environment)));
		}
	}

	private static bool Statement(ParticleConfig config, string line)
	{
		var addMod = AddModPattern.Match(line);
		if (addMod.Success)
		{
			AddMod(config, addMod);
			return true;
		}
		var emitModifier = EmitModifier.Match(line);
		if (emitModifier.Success)
		{
			AddModifier(config, line, NewModifier(emitModifier, "local"), true);
			return true;
		}
		var withModifier = WithMod.Match(line);
		if (withModifier.Success && config.Vars.TryGetValue(withModifier.Groups[1].Value.ToLowerInvariant(), out var reference))
		{
			config.Recent = reference;
			return true;
		}
		if (EmitPattern.IsMatch(line))
		{
			config.Emits.Add(new ParticleBurst(null));
			return true;
		}
		var emitAt = EmitAt.Match(line);
		if (emitAt.Success)
		{
			var text = emitAt.Groups[1].Value;
			var environment = ParticleExpression.CreateEnvironment("", 0, 0);
			var at = new double[3];
			var list = ParticleExpression.List().Match(text);
			if (list.Success)
				text = list.Groups[1].Value;
			var parts = text.Trim('"', '\'').Split(',');
			for (var index = 0; index < parts.Length && index < 3; index++)
				at[index] = ParticleExpression.Value(parts[index], environment);
			config.Emits.Add(new ParticleBurst(at));
			return true;
		}
		var advance = Advance.Match(line);
		if (advance.Success)
		{
			config.AdvanceTime += Math.Max(0, ParticleExpression.Numeric(advance.Groups[1].Value));
			return true;
		}
		if (RemoveModifiers.IsMatch(line))
		{
			config.Modifiers = [];
			config.TemplateModifiers = [];
			config.Vars = [];
			config.Recent = null;
			return true;
		}
		return RemoveParticles.IsMatch(line);
	}

	private static bool Modifier(ParticleConfig config, string line)
	{
		var template = TemplateModifier.Match(line);
		if (template.Success)
		{
			AddModifier(config, line, NewModifier(template, "local"), true);
			return true;
		}
		var local = LocalModifier.Match(line);
		if (local.Success)
		{
			AddModifier(config, line, NewModifier(local, "local"), false);
			return true;
		}
		var global = GlobalModifier.Match(line);
		if (global.Success)
		{
			AddModifier(config, line, NewModifier(global, "global"), false);
			return true;
		}
		return false;
	}

	private static List<StaticImage> StaticImages(string code)
	{
		var images = new Dictionary<int, StaticImage>();
		var hidden = new HashSet<int>();
		var environment = ParticleExpression.CreateEnvironment("", 0, 0);
		(Match Match, StaticImage? Item) Find(Regex pattern, string line)
		{
			var match = pattern.Match(line);
			if (!match.Success)
				return (match, null);
			return (match, images.GetValueOrDefault(GoNumber.Atoi(match.Groups[1].Value)));
		}
		foreach (var raw in code.Split('\n'))
		{
			var line = StripComment(raw);
			var show = ShowImage.Match(line);
			if (show.Success)
			{
				var id = GoNumber.Atoi(show.Groups[1].Value);
				images[id] = new StaticImage { Id = id, Image = show.Groups[2].Value, X = ParticleExpression.Value(show.Groups[3].Value, environment), Y = ParticleExpression.Value(show.Groups[4].Value, environment), Zoom = 1, Red = 1, Green = 1, Blue = 1, Alpha = 1 };
				hidden.Remove(id);
				continue;
			}
			var (hide, hideItem) = Find(HideImage, line);
			if (hide.Success)
			{
				if (hideItem is not null)
					hidden.Add(hideItem.Id);
				continue;
			}
			var (zoom, zoomItem) = Find(ImageZoom, line);
			if (zoomItem is not null)
			{
				zoomItem.Zoom = ParticleExpression.Value(zoom.Groups[2].Value, environment);
				continue;
			}
			var (vis, visItem) = Find(ImageVis, line);
			if (visItem is not null)
			{
				visItem.Layer = (int)ParticleExpression.Value(vis.Groups[2].Value, environment);
				continue;
			}
			var (colors, colorItem) = Find(ImageColors, line);
			if (colorItem is not null)
			{
				colorItem.Red = ParticleExpression.Value(colors.Groups[2].Value, environment);
				colorItem.Green = ParticleExpression.Value(colors.Groups[3].Value, environment);
				colorItem.Blue = ParticleExpression.Value(colors.Groups[4].Value, environment);
				colorItem.Alpha = ParticleExpression.Value(colors.Groups[5].Value, environment);
			}
		}
		return [.. images.Where(pair => !hidden.Contains(pair.Key)).Select(pair => pair.Value).OrderBy(item => item.Layer).ThenBy(item => item.Id)];
	}

	private static int BlockEnd(string code, int open)
	{
		var depth = 0;
		var quote = '\0';
		for (var index = open; index < code.Length; index++)
		{
			var ch = code[index];
			if (quote != '\0')
			{
				if (ch == quote && code[index - 1] != '\\')
					quote = '\0';
			}
			else if (ch is '"' or '\'')
			{
				quote = ch;
			}
			else if (ch == '{')
			{
				depth++;
			}
			else if (ch == '}')
			{
				depth--;
				if (depth == 0)
					return index;
			}
		}
		return -1;
	}

	private static List<(string[] Match, string Body)> Blocks(string code, Regex pattern)
	{
		var blocks = new List<(string[], string)>();
		for (var at = 0; at < code.Length;)
		{
			var match = pattern.Match(code[at..]);
			if (!match.Success)
				break;
			var start = at + match.Index;
			var next = at + match.Index + match.Length;
			var open = code.IndexOf('{', start);
			if (open < 0)
				break;
			var end = BlockEnd(code, open);
			if (end < 0)
			{
				at = next;
				continue;
			}
			var groups = new string[match.Groups.Count];
			for (var index = 0; index < groups.Length; index++)
				groups[index] = match.Groups[index].Success ? match.Groups[index].Value : "";
			blocks.Add((groups, code[(open + 1)..end]));
			at = end + 1;
		}
		return blocks;
	}

	private static ParticleConfig? AdvancedEmitter(string body, string loopVar, int loopValue)
	{
		var config = NewConfig();
		config.Particles = [ParticleTemplate.CreateDefault()];
		var environment = ParticleExpression.CreateEnvironment(loopVar, loopValue, 0);
		string xExpression = "", yExpression = "", angleExpression = "";
		foreach (var raw in body.Split('\n'))
		{
			var line = StripComment(raw);
			if (line == "")
				continue;
			var x = XPattern.Match(line);
			if (x.Success)
			{
				xExpression = x.Groups[1].Value;
				var value = ParticleExpression.Value(xExpression, environment);
				config.X = value;
				environment["x"] = value;
				continue;
			}
			var y = YPattern.Match(line);
			if (y.Success)
			{
				yExpression = y.Groups[1].Value;
				var value = ParticleExpression.Value(yExpression, environment);
				config.Y = value;
				environment["y"] = value;
				continue;
			}
			var onlyParticle = OnlyParticle.Match(line);
			if (onlyParticle.Success)
			{
				var property = onlyParticle.Groups[1].Value.ToLowerInvariant();
				var value = onlyParticle.Groups[2].Value.Trim();
				if (property == "angle")
					angleExpression = value;
				SetParticle(config.Particles[0], property, value, text => ParticleExpression.Value(text, environment));
				continue;
			}
			var onlyEmitter = OnlyEmitter.Match(line);
			if (onlyEmitter.Success && AssignProperty(config, onlyEmitter.Groups[1].Value.ToLowerInvariant(), onlyEmitter.Groups[2].Value.Trim()))
				continue;
			if (Statement(config, line))
				continue;
			var strict = StrictLocal.Match(line);
			if (strict.Success)
				AddModifier(config, line, NewModifier(strict, "local", environment), false);
		}
		var first = config.Particles[0];
		if (first.Image == "" && first.Ani == "" && first.Text == "")
			return null;
		if (loopVar != "" && (xExpression != "" || yExpression != "" || angleExpression != ""))
			config.Orbit = new ParticleOrbit(loopVar, loopValue, xExpression, yExpression, angleExpression);
		return config;
	}

	private static ParticleConfig? ParseAdvanced(string code)
	{
		if (!AdvancedPattern.IsMatch(code))
			return null;
		for (var previous = ""; previous != code;)
		{
			previous = code;
			code = Conditional.Replace(code, "$1");
		}
		var emitters = new List<ParticleConfig>();
		void Add(ParticleConfig? config)
		{
			if (config is not null)
				emitters.Add(config);
		}
		foreach (var loop in Blocks(code, Loop))
		{
			var name = loop.Match[1];
			if (!string.Equals(name, loop.Match[3], StringComparison.OrdinalIgnoreCase) || !string.Equals(name, loop.Match[5], StringComparison.OrdinalIgnoreCase))
				continue;
			var environment = ParticleExpression.CreateEnvironment("", 0, 0);
			var start = (int)Math.Floor(ParticleExpression.Value(loop.Match[2], environment));
			var end = (int)Math.Floor(ParticleExpression.Value(loop.Match[4], environment));
			var withs = Blocks(loop.Body, FindImage);
			for (var index = start; index < Math.Min(end, start + 200); index++)
				foreach (var with in withs)
					Add(AdvancedEmitter(with.Body, name, index));
		}
		foreach (var with in Blocks(LoopBody.Replace(code, ""), FindImage))
			Add(AdvancedEmitter(with.Body, "", 0));
		if (emitters.Count == 0)
			return null;
		var config = NewConfig();
		config.Particles = [.. emitters[0].Particles.Select(template => template.Clone())];
		config.Modifiers = [.. emitters[0].Modifiers.Select(modifier => modifier.Clone())];
		config.Emitters = emitters;
		return config;
	}
}
