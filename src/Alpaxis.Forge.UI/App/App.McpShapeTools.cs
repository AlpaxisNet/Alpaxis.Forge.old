using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Particles;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int McpParticleBudget = 200_000_000;

	private static readonly SortedDictionary<int, string> McpShapeTypes = new() { [0] = "nonblock", [2] = "hurt", [3] = "chair", [4] = "bed_upper", [5] = "bed_lower", [6] = "swamp", [7] = "lava_swamp", [8] = "shallow_water", [11] = "water", [12] = "lava", [20] = "throw_through", [21] = "jumping", [22] = "blocking" };

	private static readonly Regex McpShapePattern = new(@"setshape2\s*\(?\s*[""']?(\d+)[""']?\s*,\s*(\d+)\s*,\s*\{([\s\S]*?)\}", RegexOptions.ECMAScript);
	private static readonly Regex McpNumberPattern = new(@"\d+", RegexOptions.ECMAScript);
	private static readonly Regex McpEmitterPattern = new("emitter", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	private static string McpShapeLegend() => string.Join(", ", McpShapeTypes.Select(pair => N(pair.Key) + " " + pair.Value));

	private static string McpShapeCode(int width, int height, int[] tiles, string style, int indent) => SetshapeOutput(new SetshapeState { W = width, H = height, Tiles = tiles, Gs1 = style == "gs1", Indent = indent });

	private static SortedDictionary<string, object?> McpShapeTypeNames()
	{
		var map = new SortedDictionary<string, object?>(StringComparer.Ordinal);
		foreach (var (key, name) in McpShapeTypes)
			map[N(key)] = name;
		return map;
	}

	private static List<List<int>> McpShapeRows(int width, int[] tiles)
	{
		var rows = new List<List<int>>();
		for (var at = 0; at < tiles.Length; at += width)
			rows.Add([.. tiles.Skip(at).Take(width)]);
		return rows;
	}

	/// <summary>Puts a shape into the Setshape2 grid, top-left aligned, as one undo step.</summary>
	private void McpShowShape(int width, int height, int[] tiles)
	{
		var s = _tool.Setshape;
		int w = Math.Max(Math.Max(s.W, width), 64), h = Math.Max(Math.Max(s.H, height), 64);
		SeedSetshapeHistory(s);
		var grid = new int[w * h];
		for (var row = 0; row < height; row++)
			Array.Copy(tiles, row * width, grid, row * w, width);
		s.W = w;
		s.H = h;
		s.Tiles = grid;
		PushSetshapeHistory(s);
	}

	private (List<object?> Summary, List<string> Images) McpParticleSummary(ParticleConfig cfg)
	{
		var emitters = cfg.Emitters.Count == 0 ? [cfg] : cfg.Emitters;
		var output = new List<object?>();
		var images = new List<string>();
		foreach (var e in emitters)
		{
			var own = new List<string>();
			foreach (var t in e.Particles)
			{
				if (t.Image != "" && !own.Contains(t.Image))
					own.Add(t.Image);
			}
			foreach (var name in own)
			{
				if (!images.Contains(name))
					images.Add(name);
			}
			output.Add(Map(("particle_types", e.Particles.Count), ("images", own), ("delay", new[] { e.DelayMin, e.DelayMax }), ("particles_per_emission", e.NrofParticles), ("max_particles", e.MaxParticles), ("emits_automatically", e.EmitAutomatically), ("modifiers", e.Modifiers.Count)));
		}
		return (output, images);
	}

	private ParticleView McpParticleTab()
	{
		OpenUtility(DocKind.Particle, "ParticleEmu");
		var p = _particle;
		if (p.System is null)
		{
			p.Preset = 0;
			p.Zoom = 1;
			p.ShowCode = true;
			p.System = new ParticleSystem(ParticlePresets.All[0]);
		}
		if (p.Code is null)
			SetParticleCode(p, ParticlePresets.Source(p.System.Config));
		return p;
	}

	private bool McpParticleImageExists(string name)
	{
		var gif = name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
		foreach (var candidate in new[] { "images/particleemu/" + name, "images/" + name, name })
		{
			if (gif && Assets.Gif(candidate) is { Frames.Count: > 0 })
				return true;
			if (Assets.Image(candidate) is not null)
				return true;
		}
		return false;
	}

	/// <summary>Reads the given script, or the one in the particle emulator tab.</summary>
	private (ParticleConfig Config, List<string> Missing, List<object?> Summary) McpParticleScript(McpArgs args, string missing)
	{
		var code = args.Str("code");
		if (!args.Has("code"))
		{
			var p = _particle;
			if (p.System is null || !Docs.Any(d => d.Kind == DocKind.Particle))
				throw new McpToolError("Give the particle script in `code`, or open the ParticleEmu tab first (particle_set_code).");
			code = p.Code is not null ? p.Code.Text : ParticlePresets.Source(p.System.Config);
		}
		if (!McpEmitterPattern.IsMatch(code))
			throw new McpToolError(missing);
		var cfg = ParticleScript.Parse(code);
		var (summary, images) = McpParticleSummary(cfg);
		var absent = images.Where(name => !McpParticleImageExists(name)).ToList();
		return (cfg, absent, summary);
	}

	private static Rgba McpParticleBackground(string value)
	{
		if (value == "transparent")
			return default;
		if (value.Length == 7 && value[0] == '#' && int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
			return new Rgba((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
		throw new McpToolError("background must be \"transparent\" or a colour like \"#101820\".");
	}

	private McpResult McpParticleRender(McpArgs args)
	{
		var (cfg, missing, summary) = McpParticleScript(args, "No particle emitter was found in the script. A particle script sets up `emitter` on an image, e.g. `with (findimg(200)) { with (emitter) { ... with (particles[0]) { image = \"g4_particle_spark.png\"; ... } } }`. See the guide \"particles\", or start from particle_load_preset.");
		var fill = McpParticleBackground(Default(args.Str("background"), "#101820"));
		if (fill.A == 0)
			fill = new Rgba(0x10, 0x18, 0x20);
		const int stage = 1280, fps = 30, header = 18;
		double seconds = args.NumOr("seconds", 3);
		int snapshots = args.IntOr("snapshots", 4), size = args.IntOr("size", 320);
		var steps = Math.Max(1, (int)Math.Round(seconds * fps, MidpointRounding.AwayFromZero));
		var marks = new int[Math.Max(0, snapshots)];
		for (var i = 0; i < marks.Length; i++)
			marks[i] = Math.Max(0, (int)Math.Round((double)((i + 1) * steps) / snapshots, MidpointRounding.AwayFromZero) - 1);
		var system = new ParticleSystem(cfg, 0, 0) { ScreenW = stage, ScreenH = stage };
		var shots = new List<(double Time, int Live, byte[] Pixels)>();
		int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
		var peak = 0;
		for (var i = 0; i < steps; i++)
		{
			system.Step(1.0 / fps);
			var live = system.Count;
			peak = Math.Max(peak, live);
			if (!marks.Contains(i))
				continue;
			var frame = new byte[stage * stage * 4];
			for (var at = 0; at < frame.Length; at += 4)
			{
				frame[at] = fill.R;
				frame[at + 1] = fill.G;
				frame[at + 2] = fill.B;
				frame[at + 3] = 255;
			}
			ParticlePainter.Draw(frame, stage, stage, system, stage / 2, stage / 2, 1);
			for (var y = 0; y < stage; y++)
			{
				for (var x = 0; x < stage; x++)
				{
					var at = (y * stage + x) * 4;
					if (Math.Abs(frame[at] - fill.R) + Math.Abs(frame[at + 1] - fill.G) + Math.Abs(frame[at + 2] - fill.B) > 12)
					{
						minX = Math.Min(minX, x);
						minY = Math.Min(minY, y);
						maxX = Math.Max(maxX, x + 1);
						maxY = Math.Max(maxY, y + 1);
					}
				}
			}
			shots.Add(((i + 1) / (double)fps, live, frame));
		}
		const int minimum = 96;
		var view = RectI.From((stage - minimum) / 2, (stage - minimum) / 2, (stage - minimum) / 2 + minimum, (stage - minimum) / 2 + minimum);
		if (maxX >= 0)
		{
			var side = Math.Min(stage, Math.Max(minimum, Math.Max(maxX - minX + 32, maxY - minY + 32)));
			int Corner(int low, int high) => Math.Max(0, Math.Min(stage - side, (low + high - 1 - side) / 2));
			var left = Corner(minX, maxX);
			var top = Corner(minY, maxY);
			view = RectI.From(left, top, left + side, top + side);
		}
		var sheetWidth = shots.Count * (size + 2);
		var sheet = McpPaint(sheetWidth, size + header, c =>
		{
			c.Fill(RectI.From(0, 0, sheetWidth, size + header), new Rgba(0x1b, 0x1b, 0x1b));
			for (var column = 0; column < shots.Count; column++)
			{
				var s = shots[column];
				var x = column * (size + 2);
				var crop = new PixelImage(view.Dx, view.Dy, new byte[view.Dx * view.Dy * 4], true);
				for (var line = 0; line < view.Dy; line++)
					Buffer.BlockCopy(s.Pixels, ((view.Min.Y + line) * stage + view.Min.X) * 4, crop.Pixels, line * view.Dx * 4, view.Dx * 4);
				c.DrawImage(Resize(crop, (double)size / view.Dx, view.Dx > size, null), RectI.From(x, header, x + size, header + size), true);
				c.Text(RectI.From(x + 4, 2, x + size, header), "t=" + s.Time.ToString("F2", CultureInfo.InvariantCulture) + "s  " + N(s.Live) + " particles", 11, new Rgba(255, 255, 255), TextAlign.Start);
			}
		});
		var moments = shots.Select(s => (object?)Map(("time", Math.Round(s.Time * 100, MidpointRounding.AwayFromZero) / 100), ("particles", s.Live))).ToList();
		var meta = Map(("emitters", summary), ("snapshots", moments), ("peak_particles", peak), ("view", Map(("note", "pixels relative to the emitter position"), ("x", view.Min.X - stage / 2), ("y", view.Min.Y - stage / 2), ("width", view.Dx), ("height", view.Dy))));
		if (missing.Count > 0)
			meta["missing_images"] = missing;
		if (peak == 0)
			meta["note"] = "No particle was ever alive. Check that the emitter emits automatically (emitautomatically = true) and that delaymin/delaymax are short enough for the time simulated.";
		return McpResult.Parts(meta, Picture(sheet));
	}

	private async System.Threading.Tasks.Task<object?> McpParticleExport(McpArgs args)
	{
		var target = args.Str("path");
		if (!IsAbsolute(target))
			throw new McpToolError("path must be an absolute path.");
		var format = GoPath.Ext(target).ToLowerInvariant() switch { ".gif" => "gif", ".png" => "apng", ".webm" => "webm", _ => "" };
		if (format == "")
			throw McpToolError.Failf("The export is a .gif, a .png (animated) or a .webm; got \"{0}\".", GoPath.Base(target));
		double seconds = args.NumOr("seconds", 3);
		int fps = args.IntOr("fps", 30), width = args.IntOr("width", 800), height = args.IntOr("height", 600);
		var crop = args.BoolOr("crop", true);
		var count = Math.Max(1, (int)Math.Round(seconds * fps, MidpointRounding.AwayFromZero));
		if (!crop && (double)count * width * height * 4 > McpParticleBudget)
			throw McpToolError.Failf("{0} frames of {1}x{2} is too much to hold in memory; turn crop on, or lower seconds, fps or the size.", count, width, height);
		var (cfg, missing, _) = McpParticleScript(args, "No particle emitter was found in the script. A particle script sets up `emitter` on an image, e.g. `with (findimg(200)) { with (emitter) { ... } }`.");
		var background = Default(args.Str("background"), "transparent");
		Rgba fill;
		if (background == "canvas")
		{
			fill = _particle.Bg;
			if (fill.A == 0)
				fill = ParticleDefaultBg;
		}
		else
		{
			fill = McpParticleBackground(background);
		}
		PrepareParticleMasks(cfg);
		var renderer = new ParticleRenderer(Assets, GaniRenderer, MaskIfKnown);
		List<ParticleFrame> frames;
		RectI box;
		int peak;
		try
		{
			(frames, box, peak) = RecordParticles(renderer, cfg, width, height, fps, seconds, fill, crop, McpParticleBudget, null);
		}
		catch (InvalidOperationException failure)
		{
			throw new McpToolError(failure.Message);
		}
		byte[] data;
		try
		{
			switch (format)
			{
				case "gif":
					data = EncodeParticleGif(frames, fps);
					break;
				case "apng":
					data = EncodeParticleApng(frames, fps);
					break;
				default:
					var pngs = frames.Select(frame => ImageCodec.EncodePng(frame.Image)).ToList();
					data = await Host.EncodeVideoAsync("webm", pngs, fps, []).ConfigureAwait(true);
					break;
			}
		}
		catch (Exception failure) when (failure is InvalidOperationException or ArgumentException or System.IO.IOException)
		{
			throw McpToolError.Failf("The {0} could not be written: {1}", format, failure.Message);
		}
		await WriteFileAsync(Storage, target, data).ConfigureAwait(true);
		var output = Map(("path", Slash(target)), ("format", format), ("frames", frames.Count), ("size", N(box.Dx) + "x" + N(box.Dy)), ("bytes", data.Length));
		if (crop && peak > 0)
			output["cropped_to"] = Map(("note", "pixels relative to the emitter"), ("x", box.Min.X - width / 2.0), ("y", box.Min.Y - height / 2.0), ("width", box.Dx), ("height", box.Dy));
		if (peak == 0)
			output["note"] = "No particle was ever alive, so the file is empty. Check that the emitter emits automatically and that its delays are short enough for the time simulated.";
		if (missing.Count > 0)
			output["missing_images"] = missing;
		return output;
	}

	private void RegisterShapeTools(McpRegistry r)
	{
		r.Tool("particle_render", args => McpParticleRender(args));
		r.Tool("particle_export", async (args, _) => await McpParticleExport(args).ConfigureAwait(true));
		r.Tool("particle_get_state", _ =>
		{
			var p = McpParticleTab();
			return Map(("code", p.Code!.Text), ("playing", p.System!.Emit), ("visual_editor", !p.ShowCode), ("presets", ParticlePresets.Names()));
		});
		r.Tool("particle_set_code", args =>
		{
			var code = args.Str("code").Replace("\r\n", "\n", StringComparison.Ordinal);
			var cfg = ParticleScript.Parse(code);
			var p = McpParticleTab();
			SetParticleCode(p, code);
			p.System = new ParticleSystem(cfg);
			p.Preset = -1;
			p.Selected = 0;
			p.ShowCode = true;
			p.NodeGraph = false;
			p.System.Emit = true;
			var (summary, _) = McpParticleSummary(cfg);
			return Map(("loaded", true), ("emitters", summary));
		});
		r.Tool("particle_load_preset", args =>
		{
			var names = ParticlePresets.Names();
			var i = names.FindIndex(n => string.Equals(n, args.Str("preset"), StringComparison.OrdinalIgnoreCase));
			if (i < 0)
				throw McpToolError.Failf("No preset \"{0}\". Presets: {1}.", args.Str("preset"), string.Join(", ", names));
			var p = McpParticleTab();
			p.System = new ParticleSystem(ParticlePresets.All[i]);
			p.Preset = i;
			p.Selected = 0;
			SetParticleCode(p, ParticlePresets.Source(p.System.Config));
			return Map(("preset", names[i]), ("code", p.Code!.Text));
		});
		r.Tool("setshape_generate", args =>
		{
			var raw = args.List("rows");
			var rows = raw.Select(row => row is JsonArray cells ? cells.ToList() : []).ToList();
			var width = rows.Count == 0 ? 0 : rows.Max(row => row.Count);
			var height = rows.Count;
			if (width == 0 || height == 0)
				throw new McpToolError("rows is empty.");
			if (width > 64 || height > 64)
				throw new McpToolError("A shape can be at most 64x64 tiles.");
			var bad = rows.FindIndex(row => row.Count != width);
			if (bad >= 0)
				throw McpToolError.Failf("rows[{0}] has {1} tiles and the widest row has {2}; every row needs the same number (use 0 for tiles that do not block).", bad, rows[bad].Count, width);
			var tiles = new List<int>();
			for (var y = 0; y < rows.Count; y++)
			{
				for (var x = 0; x < rows[y].Count; x++)
				{
					var value = rows[y][x];
					var id = -1;
					if (value is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var n))
					{
						if (n == Math.Truncate(n))
							id = (int)n;
					}
					else if (value is JsonValue s && s.TryGetValue<string>(out var text))
					{
						foreach (var (key, name) in McpShapeTypes)
						{
							if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
								id = key;
						}
					}
					if (!McpShapeTypes.ContainsKey(id))
						throw McpToolError.Failf("rows[{0}][{1}] is \"{2}\", which is not a tile type. Types: {3}.", y, x, ValueText(value), McpShapeLegend());
					tiles.Add(id);
				}
			}
			McpShowShape(width, height, [.. tiles]);
			return Map(("width", width), ("height", height), ("code", McpShapeCode(width, height, [.. tiles], args.Str("style"), args.Int("indent"))));
		});
		r.Tool("setshape_parse", args =>
		{
			var m = McpShapePattern.Match(args.Str("code"));
			if (!m.Success)
				throw new McpToolError("No setshape2 statement found. It looks like `setshape2(2,2,{22,22,22,22});` (GS2) or `setshape2 2,2,{22,22,22,22};` (GS1).");
			GoNumber.TryParseInteger(m.Groups[1].Value, out var width);
			GoNumber.TryParseInteger(m.Groups[2].Value, out var height);
			var tiles = new List<int>();
			foreach (Match v in McpNumberPattern.Matches(m.Groups[3].Value))
			{
				GoNumber.TryParseInteger(v.Value, out var n);
				tiles.Add(n);
			}
			if (width < 1 || height < 1 || width > 1024 || height > 1024 || tiles.Count != width * height)
				throw McpToolError.Failf("The setshape2 statement says {0}x{1} ({2} tiles) but lists {3}.", width, height, width * height, tiles.Count);
			McpShowShape(width, height, [.. tiles]);
			return Map(("width", width), ("height", height), ("rows", McpShapeRows(width, [.. tiles])), ("types", McpShapeTypeNames()));
		});
		r.Tool("setshape_get", args =>
		{
			var s = _tool.Setshape;
			int width = 0, height = 0;
			for (var i = 0; i < s.Tiles.Length; i++)
			{
				if (s.Tiles[i] > 0 && s.W > 0)
					(width, height) = (Math.Max(width, i % s.W + 1), Math.Max(height, i / s.W + 1));
			}
			if (width == 0)
				return Map(("empty", true), ("note", "Nothing is painted in the Setshape2 editor."));
			var tiles = new List<int>();
			for (var row = 0; row < height; row++)
				tiles.AddRange(s.Tiles.Skip(row * s.W).Take(width));
			var output = Map(("width", width), ("height", height), ("rows", McpShapeRows(width, [.. tiles])), ("code", McpShapeCode(width, height, [.. tiles], args.Str("style"), 0)));
			if (s.Imported is not null && s.BgName != "")
				output["image"] = s.BgName;
			return output;
		});
		r.Tool("setshape_setimgpart", args =>
		{
			var name = args.Str("image");
			if (name.IndexOfAny(['"', '\\', '\r', '\n']) >= 0)
				throw new McpToolError("The image name cannot contain a double quote, a backslash or a line break.");
			string x = N(args.Int("x")), y = N(args.Int("y")), w = N(args.Int("width")), h = N(args.Int("height"));
			return Map(("code", args.Str("style") == "gs1" ? "setimgpart " + name + "," + x + "," + y + "," + w + "," + h + ";" : "setimgpart(\"" + name + "\", " + x + ", " + y + ", " + w + ", " + h + ");"));
		});
	}
}
