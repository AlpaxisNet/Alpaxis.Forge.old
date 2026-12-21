using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Particles;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] ParticleImageNames = ["aincrad_effect-smoke.gif", "delt_aciddrop.png", "delt_honeydrop.png", "delt_overhead_dragon_particle2.png", "era_kozzy-circle-2.png", "fire.gif", "g4_animation_fire.gif", "g4_particle_bluelight.png", "g4_particle_bluex.png", "g4_particle_bubble.png", "g4_particle_cloud.png", "g4_particle_halo.png", "g4_particle_leaf.png", "g4_particle_minus.png", "g4_particle_ring.png", "g4_particle_sbubble.png", "g4_particle_smoke.png", "g4_particle_spark.png", "g4_particle_spark3.png", "g4_particle_spark3a.png", "g4_particle_sun.png", "g4_particle_tornado.png", "g4_particle_whitespot.png", "g4_particle_x.png", "g4_particle_yellowlight.png", "light2.png", "light2s.png", "light4.png", "ol_whom-effect26-heartup4.gif", "smoke.gif", "smoke.png", "smoke2.png", "smoke3.png", "tig-raindrop.gif"];
	private static readonly string[] ModifierScopes = ["local", "global", "emit"];
	private static readonly string[] ModifierTypes = ["once", "range", "impulse"];
	private static readonly string[] ModifierOperations = ["replace", "add", "multiply"];
	private readonly Dictionary<string, WheelArea> _particleWheels = [];

	private static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);

	private static bool TryNumber(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

	/// <summary>Writes one visual editor input into the emitter, the selected particle or the selected modifier.</summary>
	private static void SetParticleField(ParticleView p, string id, string text)
	{
		var cfg = p.System!.Config;
		text = text.Trim();
		switch (id)
		{
			case "peCustom":
				if (text != "" && p.Selected >= 0 && p.Selected < cfg.Particles.Count)
					cfg.Particles[p.Selected].Image = text;
				return;
			case "peOffset":
				var parts = text.Trim('{', '}', ' ').Split(',');
				if (parts.Length != 3)
					return;
				var offset = new double[3];
				for (var i = 0; i < 3; i++)
				{
					if (!TryNumber(parts[i].Trim(), out offset[i]))
						return;
				}
				cfg.Offset = offset;
				return;
		}
		if (!TryNumber(text, out var v))
			return;
		switch (id)
		{
			case "peDelayMin":
				cfg.DelayMin = v;
				break;
			case "peDelayMax":
				cfg.DelayMax = v;
				break;
			case "peNrof":
				cfg.NrofParticles = (int)v;
				break;
			case "peMax":
				cfg.MaxParticles = (int)v;
				break;
			case "peLayer":
				cfg.Layer = (int)v;
				break;
		}
		if (p.ModSel >= 0 && p.ModSel < cfg.Modifiers.Count)
		{
			var m = cfg.Modifiers[p.ModSel];
			switch (id)
			{
				case "peModMinT":
					m.MinTime = v;
					break;
				case "peModMaxT":
					m.MaxTime = v;
					break;
				case "peModMinV":
					m.MinVal = v;
					break;
				case "peModMaxV":
					m.MaxVal = v;
					break;
			}
		}
		if (p.Selected < 0 || p.Selected >= cfg.Particles.Count)
			return;
		var t = cfg.Particles[p.Selected];
		switch (id)
		{
			case "peLifetime":
				t.Lifetime = v;
				break;
			case "peSpeed":
				t.Speed = v;
				break;
			case "peAngle":
				t.Angle = v;
				break;
			case "peZAngle":
				t.ZAngle = v;
				break;
			case "peZoom":
				t.Zoom = v;
				break;
			case "peAlpha":
				t.Alpha = v;
				break;
			case "peMode":
				t.Mode = v;
				break;
			case "peRed":
				t.Red = v;
				break;
			case "peGreen":
				t.Green = v;
				break;
			case "peBlue":
				t.Blue = v;
				break;
			case "peStretchX":
				t.StretchX = v;
				break;
			case "peStretchY":
				t.StretchY = v;
				break;
			case "peRotation":
				t.Rotation = v;
				break;
			case "peSpin":
				t.Spin = v;
				break;
			case "pePLayer":
				t.Layer = (int)v;
				break;
		}
	}

	private string[] _particleChoices = ParticleImageNames;
	private string _particleChoicesFor = "";

	/// <summary>The bundled particle pictures followed by the pictures of the workspace folder.</summary>
	private string[] ParticleImageChoices()
	{
		if (_particleChoicesFor == Assets.Workspace)
			return _particleChoices;
		_particleChoicesFor = Assets.Workspace;
		var extra = new List<string>();
		foreach (var file in Assets.WorkspaceFiles())
		{
			var name = System.IO.Path.GetFileName(file);
			if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
				extra.Add(name);
		}
		extra.Sort(StringComparer.OrdinalIgnoreCase);
		return _particleChoices = [.. ParticleImageNames, .. extra.Distinct(StringComparer.OrdinalIgnoreCase).Where(name => Array.IndexOf(ParticleImageNames, name) < 0)];
	}

	/// <summary>The scroll-only area behind a numeric field.</summary>
	private int ParticleWheel(UiContext c, string id, RectI area) => Area(id).UpdateScroll(c.Frame, area);

	/// <summary>Draws the visual editor of the emitter, its particle types and its modifiers.</summary>
	private void DrawParticleLeft(UiContext c, RectI r, ParticleView p)
	{
		c.Fill(r, c.Th.WindowBg);
		var d = p.VisualWheel.Update(c.Frame, r);
		if (d.Y != 0)
			p.VisualScroll.Offset += d.Y;
		p.VisualScroll.Offset = Math.Max(0, p.VisualScroll.Offset);
		if (p.VisualHeight > 0)
			p.VisualScroll.Offset = Math.Min(p.VisualScroll.Offset, Math.Max(0, p.VisualHeight - r.Dy));
		var content = RectI.From(r.Min.X, r.Min.Y - p.VisualScroll.Offset, r.Max.X, r.Max.Y);
		c.WithClip(r, () => DrawParticleVisual(c, r, content, p));
		ScrollBar(c, "peVisualBar", r, p.VisualScroll, p.VisualHeight);
	}

	private void DrawParticleVisual(UiContext c, RectI r, RectI content, ParticleView p)
	{
		var cfg = p.System!.Config;
		var presetNames = ParticlePresets.Names();
		var sel = p.Preset;
		if (sel < 0 || sel >= presetNames.Count)
			sel = 0;
		var presetBox = RectI.From(r.Min.X + 8, content.Min.Y + 25, r.Max.X - 8, content.Min.Y + 59);
		DropdownButton(c, "pePreset", presetBox, presetNames[sel], presetNames, sel, i =>
		{
			p.Preset = i;
			p.System = new ParticleSystem(ParticlePresets.All[i]);
			SetParticleCode(p, ParticlePresets.Source(p.System.Config));
		});
		bool Small(string id, RectI rect, string label) => c.Button(Bs(id), rect, label, new ButtonOptions { Kind = ButtonKind.Small, PadX = 6 });
		if (Small("peLoadPreset", RectI.From(r.Min.X + 8, content.Min.Y + 65, r.Min.X + 96, content.Min.Y + 92), "Load Preset") && p.Preset >= 0 && p.Preset < ParticlePresets.All.Count)
		{
			p.System = new ParticleSystem(ParticlePresets.All[p.Preset]);
			SetParticleCode(p, ParticlePresets.Source(p.System.Config));
		}
		if (Small("pePreviewEditor", RectI.From(r.Min.X + 102, content.Min.Y + 65, r.Min.X + 206, content.Min.Y + 92), "Preview Editor"))
			p.ShowCode = false;
		if (Small("peNodeGraph", RectI.From(r.Min.X + 212, content.Min.Y + 65, r.Min.X + 352, content.Min.Y + 92), "Node Graph (Alpha)"))
		{
			p.NodeGraph = !p.NodeGraph;
			p.ShowCode = false;
		}
		cfg = p.System.Config;
		void Bind(string id)
		{
			var now = new ParticleBinding(p.System, p.Selected, p.ModSel, p.System.Config.Particles.Count, p.System.Config.Modifiers.Count);
			if (!p.Bound.TryGetValue(id, out var old) || old != now)
			{
				_inputs.Remove(id);
				p.Bound[id] = now;
			}
		}
		void Box(int x0, int x1, int y0, int y1, string title)
		{
			var rect = RectI.From(x0, y0, x1, y1);
			c.Fill(rect, c.Th.Panel);
			c.Stroke(rect, 1, c.Th.Border);
			c.TextMid(RectI.From(x0 + 8, y0, x1 - 8, y0 + 26), title, 13, c.Th.Text, TextAlign.Start);
		}
		var columnWidth = (r.Dx - 33) / 2;
		int leftX0 = r.Min.X + 8, leftX1 = r.Min.X + 8 + columnWidth;
		int rightX0 = leftX1 + 11, rightX1 = leftX1 + 11 + columnWidth;
		int boxY0 = content.Min.Y + 113, sectionHeight = 640;
		Box(leftX0, leftX1, boxY0, boxY0 + sectionHeight, "Emitter");
		Box(rightX0, rightX1, boxY0, boxY0 + sectionHeight, "Particle Types");
		c.MarkRect("peEmitterBox", RectI.From(leftX0, boxY0, leftX1, boxY0 + sectionHeight));
		c.MarkRect("peParticleBox", RectI.From(rightX0, boxY0, rightX1, boxY0 + sectionHeight));

		void Number(string id, RectI box, string value)
		{
			var parsed = TryNumber(value, out var v);
			var wheel = ParticleWheel(c, id + "Wheel", box);
			var side = RectI.From(box.Max.X - 20, box.Min.Y, box.Max.X, box.Max.Y);
			var mid = box.Min.Y + box.Dy / 2;
			var (txt, _) = c.Input(Input(id), RectI.From(box.Min.X, box.Min.Y, side.Min.X, box.Max.Y), value, "");
			ClickInfo Arrow(string key, RectI rect, bool up)
			{
				var info = Area(id + key).Update(c.Frame, rect, PointerCursor.Pointer);
				c.Bevel(rect, info.Hover ? c.Th.PanelRaised : c.Th.PanelHeader, c.Th.BorderLight, info.Pressed);
				StepArrow(c, rect, up, c.Th.Text);
				return info;
			}
			var upInfo = Arrow("Up", RectI.From(side.Min.X, side.Min.Y, side.Max.X, mid), true);
			var downInfo = Arrow("Down", RectI.From(side.Min.X, mid, side.Max.X, side.Max.Y), false);
			var step = 0.0;
			if (upInfo.Clicked)
			{
				step = 1;
			}
			else if (downInfo.Clicked)
			{
				step = -1;
			}
			else if (wheel != 0)
			{
				step = v != Math.Truncate(v) ? 0.01 : 1;
				if (wheel > 0)
					step = -step;
			}
			if (step != 0 && parsed)
			{
				txt = FloatText(Math.Round((v + step) * 1e6, MidpointRounding.AwayFromZero) / 1e6);
				Input(id).Editor.SetText(txt);
			}
			if (txt != value)
				SetParticleField(p, id, txt);
		}
		void Field(int x0, int x1, int y, string label, string id, string value, bool numeric)
		{
			c.TextMid(RectI.From(x0 + 8, y, x0 + 120, y + 24), label, 12, c.Th.Text, TextAlign.Start);
			var box = RectI.From(x0 + 124, y, x1 - 10, y + 24);
			c.MarkRect(id, box);
			Bind(id);
			if (numeric)
			{
				Number(id, box, value);
			}
			else
			{
				var (txt, _) = c.Input(Input(id), box, value, "");
				if (txt != value)
					SetParticleField(p, id, txt);
			}
		}
		var y = boxY0 + 32;
		foreach (var (label, id, value) in new[] { ("delay min", "peDelayMin", FloatText(cfg.DelayMin)), ("delay max", "peDelayMax", FloatText(cfg.DelayMax)), ("particles/tick", "peNrof", Whole(cfg.NrofParticles)), ("max particles", "peMax", Whole(cfg.MaxParticles)), ("layer", "peLayer", Whole(cfg.Layer)) })
		{
			Field(leftX0, leftX1, y, label, id, value, true);
			y += 26;
		}
		Field(leftX0, leftX1, y, "emission offset", "peOffset", "{" + FloatText(cfg.Offset[0]) + ", " + FloatText(cfg.Offset[1]) + ", " + FloatText(cfg.Offset[2]) + "}", false);
		y += 30;
		cfg.EmitAutomatically = c.Checkbox(Bs("peAuto"), RectI.From(leftX0 + 8, y, leftX0 + 240, y + 18), "auto emit", cfg.EmitAutomatically);
		y += 22;
		cfg.FirstInFront = c.Checkbox(Bs("peFirst"), RectI.From(leftX0 + 8, y, leftX0 + 240, y + 18), "First in Front", cfg.FirstInFront);

		var modTop = boxY0 + sectionHeight + 8;
		int sectionX0 = leftX0, sectionX1 = rightX1;
		c.MarkRect("peModifiers", RectI.From(sectionX0, modTop, sectionX1, modTop + 307));
		c.Text(RectI.From(sectionX0 + 12, modTop + 9, sectionX1 - 9, modTop + 29), "Modifiers", 13, c.Th.Text, TextAlign.Start);
		var listX = sectionX0 + 12;
		const int DetailWidth = 180;
		var detailX = sectionX1 - 9 - DetailWidth;
		var listWidth = Math.Max(100, detailX - 10 - listX);
		var listY = modTop + 36;
		const int RowHeight = 26;
		c.MarkRect("peModList", RectI.From(listX, listY, listX + listWidth, listY + 5 * RowHeight));
		c.MarkRect("peModDetail", RectI.From(detailX, listY, detailX + DetailWidth, listY + 261));
		var listR = RectI.From(listX, listY, listX + listWidth, listY + 5 * RowHeight);
		if (cfg.Modifiers.Count > 5)
			p.ModScroll.Offset += ParticleWheel(c, "peModWheel", listR);
		p.ModScroll.Offset = Math.Max(0, Math.Min(p.ModScroll.Offset, (cfg.Modifiers.Count - 5) * RowHeight));
		c.WithClip(listR, () =>
		{
			for (var i = 0; i < cfg.Modifiers.Count; i++)
			{
				var m = cfg.Modifiers[i];
				var row = RectI.From(listX, listY + i * RowHeight - p.ModScroll.Offset, listX + listWidth, listY + i * RowHeight - p.ModScroll.Offset + RowHeight - 1);
				if (!row.Overlaps(listR))
					continue;
				c.Fill(row, i == p.ModSel ? c.Th.SelectionBg : c.Th.PanelDark);
				c.Stroke(row, 1, c.Th.Border);
				c.TextMid(RectI.From(row.Min.X + 8, row.Min.Y, row.Min.X + 52, row.Max.Y), "M" + Whole(i), c.Metrics.SmallSize, new Rgba(0x99, 0xaa, 0xdd), TextAlign.Start);
				c.TextMid(RectI.From(row.Min.X + 58, row.Min.Y, row.Max.X - 8, row.Max.Y), m.Scope + " " + m.Type + " " + m.Attribute + " " + m.Operation, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				if (Area("peMod:" + Whole(i)).Update(c.Frame, row.Intersect(listR), PointerCursor.Pointer).Clicked)
					p.ModSel = i;
			}
		});
		ScrollBar(c, "peModBarScroll", listR, p.ModScroll, cfg.Modifiers.Count * RowHeight);
		if (cfg.Modifiers.Count == 0)
			c.Text(RectI.From(listX + 2, listY + 4, listX + listWidth, listY + 22), "(none)", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		var barY = listY + 5 * RowHeight + 8;
		c.MarkRect("peModBar", RectI.From(listX, barY, listX + listWidth, barY + 28));
		if (c.Button(Bs("peAddMod"), RectI.From(listX, barY, listX + 42, barY + 28), "Add", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }))
		{
			cfg.Modifiers.Add(new ParticleModifier { Scope = "local", Type = "range", Attribute = "alpha", Operation = "replace", MinTime = 0, MaxTime = 1, MinVal = 0.5, MaxVal = 1 });
			p.ModSel = cfg.Modifiers.Count - 1;
		}
		if (c.Button(Bs("peDelMod"), RectI.From(listX + 47, barY, listX + 112, barY + 28), "Remove", new ButtonOptions { Kind = ButtonKind.Small, PadX = 1 }) && p.ModSel >= 0 && p.ModSel < cfg.Modifiers.Count)
		{
			cfg.Modifiers.RemoveAt(p.ModSel);
			p.ModSel = Clamp(p.ModSel, 0, Math.Max(0, cfg.Modifiers.Count - 1));
		}
		var detailY = modTop + 36;
		if (p.ModSel >= 0 && p.ModSel < cfg.Modifiers.Count)
		{
			var m = cfg.Modifiers[p.ModSel];
			void Drop(string label, int dy, string id, string[] values, Func<string> get, Action<string> set)
			{
				var idx = Math.Max(0, Array.IndexOf(values, get()));
				c.Text(RectI.From(detailX, detailY + dy + 6, detailX + 94, detailY + dy + 26), label, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				DropdownButton(c, id, RectI.From(detailX + 96, detailY + dy, detailX + 180, detailY + dy + 30), values[idx], values, idx, i =>
				{
					if (i >= 0 && i < values.Length)
						set(values[i]);
				});
			}
			void Num(string label, int dy, string id, double val, bool numeric)
			{
				c.Text(RectI.From(detailX, detailY + dy + 4, detailX + 94, detailY + dy + 22), label, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
				var box = RectI.From(detailX + 96, detailY + dy, detailX + 180, detailY + dy + 24);
				c.Fill(box, c.Th.InputBg);
				c.Stroke(box, 1, c.Th.Border);
				Bind(id);
				if (numeric)
				{
					Number(id, box, FloatText(val));
				}
				else
				{
					var (text, _) = c.Input(Input(id), box, FloatText(val), "");
					if (text != FloatText(val))
						SetParticleField(p, id, text);
				}
			}
			Drop("scope", 5, "peModScope", ModifierScopes, () => m.Scope, v => m.Scope = v);
			Drop("time type", 40, "peModType", ModifierTypes, () => m.Type, v => m.Type = v);
			Num("range min", 75, "peModMinT", m.MinTime, true);
			Num("range max", 104, "peModMaxT", m.MaxTime, true);
			Drop("variable", 133, "peModAttr", ParticleGraph.Attributes, () => m.Attribute, v => m.Attribute = v);
			Drop("operator", 168, "peModOp", ModifierOperations, () => m.Operation, v => m.Operation = v);
			Num("value min", 203, "peModMinV", m.MinVal, false);
			Num("value max", 232, "peModMaxV", m.MaxVal, false);
		}

		var typeY = boxY0 + 32;
		if (cfg.Particles.Count > 1)
		{
			var names = new string[cfg.Particles.Count];
			for (var i = 0; i < names.Length; i++)
				names[i] = "Particle " + Whole(i + 1) + " - " + (cfg.Particles[i].Image != "" ? cfg.Particles[i].Image : "no image");
			var selected = Clamp(p.Selected, 0, names.Length - 1);
			DropdownButton(c, "peParticle", RectI.From(rightX0 + 8, typeY, rightX1 - 10, typeY + 28), "Particle " + Whole(selected + 1), names, selected, i => p.Selected = i);
			typeY += 34;
		}
		if (c.Button(Bs("peAddParticle"), RectI.From(rightX0 + 8, typeY, rightX0 + 100, typeY + 24), "Add Particle", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 }))
		{
			cfg.Particles.Add(new ParticleTemplate { Image = "light2s.png", Zoom = 1, Alpha = 1, Lifetime = 3, Speed = 2, StretchX = 1, StretchY = 1 });
			p.Selected = cfg.Particles.Count - 1;
		}
		if (c.Button(Bs("peRemoveParticle"), RectI.From(rightX0 + 106, typeY, rightX0 + 220, typeY + 24), "Remove Particle", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 }) && cfg.Particles.Count > 1 && p.Selected >= 0 && p.Selected < cfg.Particles.Count)
		{
			cfg.Particles.RemoveAt(p.Selected);
			if (p.Selected >= cfg.Particles.Count)
				p.Selected = cfg.Particles.Count - 1;
		}
		typeY += 42;
		if (cfg.Particles.Count > 0)
		{
			if (p.Selected < 0 || p.Selected >= cfg.Particles.Count)
				p.Selected = 0;
			var t = cfg.Particles[p.Selected];
			c.TextMid(RectI.From(rightX0 + 8, typeY, rightX0 + 120, typeY + 24), "image", 12, c.Th.Text, TextAlign.Start);
			var names = ParticleImageChoices();
			var listed = Array.IndexOf(names, t.Image);
			string shown = t.Image, custom = t.Image;
			if (listed >= 0)
				custom = "";
			else
				shown = names[0];
			DropdownButton(c, "peImage", RectI.From(rightX0 + 124, typeY, rightX1 - 10, typeY + 24), shown, names, Math.Max(0, listed), i => t.Image = names[i]);
			typeY += 26;
			Field(rightX0, rightX1, typeY, "custom image", "peCustom", custom, false);
			typeY += 26;
			foreach (var (label, id, value, numeric) in new[]
			{
				("lifetime", "peLifetime", FloatText(t.Lifetime), true), ("speed", "peSpeed", FloatText(t.Speed), true), ("angle", "peAngle", FloatText(t.Angle), false), ("zangle", "peZAngle", FloatText(t.ZAngle), true),
				("zoom", "peZoom", FloatText(t.Zoom), true), ("alpha", "peAlpha", FloatText(t.Alpha), true), ("mode", "peMode", FloatText(t.Mode), true), ("red", "peRed", FloatText(t.Red), true),
				("green", "peGreen", FloatText(t.Green), true), ("blue", "peBlue", FloatText(t.Blue), true), ("stretch x", "peStretchX", FloatText(t.StretchX), true), ("stretch y", "peStretchY", FloatText(t.StretchY), true),
				("rotation", "peRotation", FloatText(t.Rotation), false), ("spin", "peSpin", FloatText(t.Spin), false), ("layer", "pePLayer", Whole(t.Layer), true),
			})
			{
				Field(rightX0, rightX1, typeY, label, id, value, numeric);
				typeY += 26;
			}
			typeY -= 26;
		}
		var height = Math.Max(modTop + 307, typeY + 26) + 8 - content.Min.Y;
		if (height != p.VisualHeight)
		{
			p.VisualHeight = height;
			c.Invalidate();
		}
	}
}
