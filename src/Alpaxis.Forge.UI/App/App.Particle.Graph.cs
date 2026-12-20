using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Particles;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>One field of the editor of a node.</summary>
	private sealed class GraphField(string label, Func<string> text, Func<string, bool> set, string[]? choices = null, Func<bool>? flag = null, Action<bool>? setFlag = null)
	{
		public string Label { get; } = label;

		public string[]? Choices { get; } = choices;

		public Func<bool>? Flag { get; } = flag;

		public Action<bool>? SetFlag { get; } = setFlag;

		public string Text() => text();

		public bool TrySet(string value) => value != text() && set(value);
	}

	private static GraphField TextField(string label, Func<string> get, Action<string> set, string[]? choices = null) => new(label, get, value =>
	{
		set(value);
		return true;
	}, choices);

	private static GraphField IntField(string label, Func<int> get, Action<int> set) => new(label, () => Whole(get()), value =>
	{
		if (!int.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n))
			return false;
		set(n);
		return true;
	});

	private static GraphField NumberField(string label, Func<double> get, Action<double> set) => new(label, () => FloatText(get()), value =>
	{
		if (!TryNumber(value.Trim(), out var n) || double.IsInfinity(n) || double.IsNaN(n))
			return false;
		set(n);
		return true;
	});

	private static GraphField FlagField(string label, Func<bool> get, Action<bool> set) => new(label, () => "", _ => false, null, get, set);

	private static GraphField VectorField(string label, Func<double[]> get, Action<double[]> set) => new(label, () => GoNumber.FormatG(get()[0]) + "," + GoNumber.FormatG(get()[1]) + "," + GoNumber.FormatG(get()[2]), value =>
	{
		var parts = value.Replace(" ", "", StringComparison.Ordinal).Split(',');
		if (parts.Length < 3)
			return false;
		var next = new double[3];
		var tail = new string([.. parts[2].TakeWhile(ch => char.IsAsciiDigit(ch) || ch is '+' or '-' or '.' or 'e' or 'E')]);
		if (!TryNumber(parts[0], out next[0]) || !TryNumber(parts[1], out next[1]) || !TryNumber(tail, out next[2]) || next.SequenceEqual(get()))
			return false;
		set(next);
		return true;
	});

	/// <summary>Records the state of the graph as a step of its history, unless it is the state it is at.</summary>
	private static void RecordGraph(ParticleGraph g, ParticleConfig cfg)
	{
		var data = JsonSerializer.Serialize(new ParticleGraphSnapshot { Config = cfg, Positions = g.Positions, Links = g.Links, Values = g.Values }, ParticleJson.Default.ParticleGraphSnapshot);
		if (g.Index < g.History.Count && g.History[g.Index] == data)
			return;
		if (g.History.Count > 0)
			g.History.RemoveRange(g.Index + 1, g.History.Count - g.Index - 1);
		g.History.Add(data);
		g.Index = g.History.Count - 1;
	}

	private void StepParticleGraph(int steps)
	{
		var g = _particle.Graph;
		if (g is null || g.Index + steps < 0 || g.Index + steps >= g.History.Count)
			return;
		ParticleGraphSnapshot? s;
		try
		{
			s = JsonSerializer.Deserialize(g.History[g.Index + steps], ParticleJson.Default.ParticleGraphSnapshot);
		}
		catch (JsonException)
		{
			return;
		}
		if (s is null)
			return;
		g.Index += steps;
		(g.Positions, g.Links, g.Values, g.Editing) = (s.Positions, s.Links, s.Values, "");
		ApplyParticleConfig(s.Config);
	}

	private void ApplyParticleConfig(ParticleConfig cfg)
	{
		_particle.System = new ParticleSystem(cfg);
		SetParticleCode(_particle, ParticlePresets.Source(cfg));
	}

	private void ParticleGraphChanged()
	{
		var p = _particle;
		ApplyParticleConfig(p.System!.Config);
		RecordGraph(p.Graph!, p.System.Config);
	}

	private void RemoveGraphNode(GraphNode n)
	{
		var p = _particle;
		var g = p.Graph!;
		var cfg = p.System!.Config;
		switch (n.Kind)
		{
			case "particle":
				if (cfg.Particles.Count <= 1)
					return;
				cfg.Particles.RemoveAt(n.Index);
				cfg.ParticleTypes = cfg.Particles.Count;
				p.Selected = Math.Min(p.Selected, cfg.Particles.Count - 1);
				break;
			case "modifier":
				cfg.Modifiers.RemoveAt(n.Index);
				p.ModSel = Math.Max(0, Math.Min(p.ModSel, cfg.Modifiers.Count - 1));
				break;
			default:
				g.Values.Remove(n.Id);
				break;
		}
		g.Positions.Remove(n.Id);
		g.Links.Remove(n.Id);
		g.Selected.Remove(n.Id);
		g.Editing = "";
		ParticleGraphChanged();
	}

	/// <summary>Joins a dragged link to the port it was released on.</summary>
	private void ConnectGraph(GraphPort port)
	{
		var p = _particle;
		var g = p.Graph!;
		var cfg = p.System!.Config;
		var d = g.Drag;
		if (d.Link.From != "" && port.In && port.Node != d.Link.From)
		{
			g.Links[port.Target()] = new GraphLink(d.Link.From, d.Link.Port);
			if (port.Node.StartsWith("modifier-", StringComparison.Ordinal) && d.Link.Port is not "" and not "out")
			{
				var i = ParticleGraph.IndexOf(port.Node);
				if (i < cfg.Modifiers.Count)
				{
					var at = d.Link.Port.IndexOf("color", StringComparison.Ordinal);
					cfg.Modifiers[i].Attribute = at < 0 ? d.Link.Port : d.Link.Port[..at] + "alpha" + d.Link.Port[(at + 5)..];
				}
			}
			if (g.Values.TryGetValue(d.Link.From, out var value) && port.Target() != port.Node && ParticleGraph.IndexOf(port.Node) < cfg.Particles.Count)
			{
				var t = cfg.Particles[ParticleGraph.IndexOf(port.Node)];
				switch (port.Name)
				{
					case "speed":
						t.Speed = value.Value;
						break;
					case "angle":
						t.Angle = value.Value;
						break;
					case "zoom":
						t.Zoom = value.Value;
						break;
					case "alpha":
						t.Alpha = value.Value;
						break;
					case "lifetime":
						t.Lifetime = value.Value;
						break;
				}
			}
		}
		else if (d.Target != "" && !port.In && port.Node != d.Target)
		{
			g.Links[d.Target] = new GraphLink(port.Node, port.Name);
		}
		else
		{
			return;
		}
		ParticleGraphChanged();
	}

	private void ParticleGraphInput(UiContext c, RectI r, List<GraphNode> nodes)
	{
		var p = _particle;
		var g = p.Graph!;
		var info = Area("peGraph").Update(c.Frame, r, PointerCursor.Default);
		var pos = info.Position;
		double worldX = (pos.X - g.Pan.X) / g.Zoom, worldY = (pos.Y - g.Pan.Y) / g.Zoom;
		var at = new PointI((int)worldX, (int)worldY);
		GraphPort? PortAt()
		{
			for (var i = nodes.Count - 1; i >= 0; i--)
			{
				foreach (var port in nodes[i].Ports())
				{
					var d = at - port.At;
					if (d.X * d.X + d.Y * d.Y <= 49)
						return port;
				}
			}
			return null;
		}
		int NodeAt()
		{
			for (var i = nodes.Count - 1; i >= 0; i--)
			{
				if (at.In(nodes[i].Box))
					return i;
			}
			return -1;
		}
		if (info.ScrollSteps != 0)
		{
			var factor = info.ScrollSteps > 0 ? 1 / 1.12 : 1.12;
			g.ZoomTo(g.Zoom * factor, new GraphPoint(info.ScrollAt.X, info.ScrollAt.Y));
		}
		if (info.Started)
		{
			g.Drag = new GraphDrag { Start = pos, Pan = g.Pan, Pointer = new GraphPoint(worldX, worldY) };
			var onPort = PortAt();
			var i = NodeAt();
			if (onPort is { } port)
			{
				g.Drag.Mode = "link";
				if (port.In)
					g.Drag.Target = port.Target();
				else
					g.Drag.Link = new GraphLink(port.Node, port.Name);
			}
			else if (i >= 0 && nodes[i].Kind != "emitter" && at.In(nodes[i].RemoveBox()))
			{
				RemoveGraphNode(nodes[i]);
			}
			else if (i >= 0)
			{
				var id = nodes[i].Id;
				if (info.Ctrl)
				{
					if (!g.Selected.Remove(id))
						g.Selected.Add(id);
				}
				else
				{
					if (!g.Selected.Contains(id))
						g.Selected = [id];
					g.Drag.Mode = "nodes";
					g.Drag.Origins = [];
					foreach (var selected in g.Selected)
						g.Drag.Origins[selected] = g.Positions[selected];
					if (info.Double)
					{
						g.Drag.Mode = "";
						g.Editing = id;
						foreach (var key in _inputs.Keys.Where(key => key.StartsWith("peg:", StringComparison.Ordinal)).ToList())
							_inputs.Remove(key);
					}
				}
			}
			else
			{
				var wires = g.Wires(nodes);
				var w = wires.FindIndex(wire => wire.Near(worldX, worldY, 4));
				if (w >= 0)
				{
					g.Links[wires[w].To] = null;
					RecordGraph(g, p.System!.Config);
				}
				else if (info.Shift)
				{
					g.Drag.Mode = "box";
				}
				else
				{
					if (!info.Ctrl)
						g.Selected = [];
					g.Drag.Mode = "pan";
				}
			}
		}
		if (info.Dragging || info.Released)
		{
			var d = pos - g.Drag.Start;
			switch (g.Drag.Mode)
			{
				case "pan":
					g.Pan = new GraphPoint(g.Drag.Pan.X + d.X, g.Drag.Pan.Y + d.Y);
					break;
				case "nodes":
					double dx = d.X / g.Zoom, dy = d.Y / g.Zoom;
					g.Drag.Moved = g.Drag.Moved || Math.Abs(dx) > 1 || Math.Abs(dy) > 1;
					if (g.Drag.Moved)
					{
						foreach (var (id, from) in g.Drag.Origins)
							g.Positions[id] = new GraphPoint(Math.Max(0, from.X + dx), Math.Max(0, from.Y + dy));
					}
					break;
			}
		}
		g.Drag.Pointer = new GraphPoint(worldX, worldY);
		if (!info.Released)
			return;
		switch (g.Drag.Mode)
		{
			case "link":
				if (PortAt() is { } released)
					ConnectGraph(released);
				break;
			case "nodes":
				if (g.Drag.Moved)
					RecordGraph(g, p.System!.Config);
				break;
			case "box":
				var start = new PointI((int)((g.Drag.Start.X - g.Drag.Pan.X) / g.Zoom), (int)((g.Drag.Start.Y - g.Drag.Pan.Y) / g.Zoom));
				var box = RectI.From(Math.Min(start.X, at.X), Math.Min(start.Y, at.Y), Math.Max(start.X, at.X), Math.Max(start.Y, at.Y));
				if (!info.Ctrl)
					g.Selected = [];
				foreach (var n in nodes)
				{
					if (n.Box.Overlaps(box))
						g.Selected.Add(n.Id);
				}
				break;
		}
		g.Drag = new GraphDrag();
	}

	private static void StrokeGraphLine(UiContext c, IReadOnlyList<(double X, double Y)> points, double width, Rgba color) => c.Painter.StrokePolyline(points.ToArray(), width, c.Map(color));

	private void PaintParticleGraph(UiContext c, RectI r, List<GraphNode> nodes)
	{
		var g = _particle.Graph!;
		c.WithOffset(r.Min.X + GoMathRound(g.Pan.X), r.Min.Y + GoMathRound(g.Pan.Y), () => c.WithScale(g.Zoom, () => PaintGraphNodes(c, nodes, g)));
	}

	private static int GoMathRound(double value) => (int)Math.Floor(value + 0.5);

	private void PaintGraphNodes(UiContext c, List<GraphNode> nodes, ParticleGraph g)
	{
		foreach (var w in g.Wires(nodes))
			StrokeGraphLine(c, w.Points, 2, w.Color);
		Rgba ink = new(0xe7, 0xe7, 0xe7), edge = new(0x11, 0x18, 0x20), cyan = new(0x78, 0xd8, 0xdf);
		void Label(RectI at, string s, Rgba color) => c.TextMid(at, s, 11, color, TextAlign.Start);
		foreach (var n in nodes)
		{
			if (g.Selected.Contains(n.Id))
				c.Stroke(n.Box.Inset(-4), 2, cyan);
			c.Fill(n.Box, new Rgba(0x29, 0x2d, 0x35));
			var title = n.Kind switch
			{
				"particle" => new Rgba(0x3d, 0x69, 0x58),
				"modifier" => new Rgba(0x65, 0x4c, 0x70),
				_ => new Rgba(0x3d, 0x52, 0x69),
			};
			c.Fill(RectI.From(n.Box.Min.X, n.Box.Min.Y, n.Box.Max.X, n.Box.Min.Y + GraphNode.TitleHeight), title);
			c.Stroke(n.Box, 1, edge);
			Label(RectI.From(n.Box.Min.X + 8, n.Box.Min.Y, n.Box.Max.X - 36, n.Box.Min.Y + GraphNode.TitleHeight), n.Title, ink);
			if (n.Kind != "emitter")
			{
				c.Fill(n.RemoveBox(), edge);
				c.TextMid(n.RemoveBox(), "x", 11, ink, TextAlign.Center);
			}
			for (var i = 0; i < n.Lines.Length; i++)
			{
				var y = n.Box.Min.Y + GraphNode.TitleHeight + 7 + i * 16;
				Label(RectI.From(n.Box.Min.X + 8, y, n.Box.Max.X - 8, y + 16), n.Lines[i], new Rgba(0xc9, 0xd0, 0xd8));
			}
			if (n.Kind == "particle")
			{
				foreach (var s in ParticleGraph.Sockets)
				{
					var y = n.Port(s, true).Y;
					var row = RectI.From(n.Box.Min.X + 7, y - GraphNode.SocketHeight / 2 + 1, n.Box.Max.X - 7, y + GraphNode.SocketHeight / 2);
					c.Fill(row, new Rgba(0x20, 0x24, 0x2b));
					c.Stroke(row, 1, new Rgba(0x40, 0x48, 0x56));
					Label(RectI.From(row.Min.X + 11, row.Min.Y, row.Max.X - 11, row.Max.Y), s, new Rgba(0xae, 0xbc, 0xcd));
				}
			}
			foreach (var port in n.Ports())
			{
				var dot = RectI.From(port.At.X - 5, port.At.Y - 5, port.At.X + 5, port.At.Y + 5);
				c.FillEllipse(dot, edge);
				c.FillEllipse(dot.Inset(1), new Rgba(0x7d, 0xe1, 0xe8));
			}
		}
		if (g.Drag.Mode == "link" && g.Drag.Link.From != "")
		{
			var from = nodes.Find(n => n.Id == g.Drag.Link.From);
			if (from is not null)
			{
				var points = ParticleGraph.DragCurve(from.Port(g.Drag.Link.Port, false), new PointI((int)g.Drag.Pointer.X, (int)g.Drag.Pointer.Y));
				for (var j = 1; j < points.Count; j += 2)
					StrokeGraphLine(c, points.GetRange(j - 1, 2), 2, new Rgba(0xf1, 0xd8, 0x78));
			}
		}
		if (g.Drag.Mode == "box")
		{
			var start = new PointI((int)((g.Drag.Start.X - g.Drag.Pan.X) / g.Zoom), (int)((g.Drag.Start.Y - g.Drag.Pan.Y) / g.Zoom));
			var end = new PointI((int)g.Drag.Pointer.X, (int)g.Drag.Pointer.Y);
			var box = RectI.From(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));
			c.Fill(box, new Rgba(120, 216, 223, 41));
			c.Stroke(box, 1, cyan);
		}
	}

	private List<GraphField> GraphFields(GraphNode n)
	{
		var p = _particle;
		var cfg = p.System!.Config;
		switch (n.Kind)
		{
			case "emitter":
				return
				[
					NumberField("delay min", () => cfg.DelayMin, v => cfg.DelayMin = v), NumberField("delay max", () => cfg.DelayMax, v => cfg.DelayMax = v),
					IntField("particles/tick", () => cfg.NrofParticles, v => cfg.NrofParticles = v), IntField("max particles", () => cfg.MaxParticles, v => cfg.MaxParticles = v),
					FlagField("auto emit", () => cfg.EmitAutomatically, v => cfg.EmitAutomatically = v), FlagField("in front", () => cfg.FirstInFront, v => cfg.FirstInFront = v),
					VectorField("emission offset", () => cfg.Offset, v => cfg.Offset = v), IntField("layer", () => cfg.Layer, v => cfg.Layer = v),
				];
			case "particle":
				var t = cfg.Particles[n.Index];
				var images = Assets.ListImages("images/particleemu").Select(Path.GetFileName).OfType<string>().ToArray();
				return
				[
					TextField("image", () => t.Image, v => t.Image = v, images), NumberField("lifetime", () => t.Lifetime, v => t.Lifetime = v), NumberField("speed", () => t.Speed, v => t.Speed = v),
					NumberField("angle", () => t.Angle, v => t.Angle = v), NumberField("zangle", () => t.ZAngle, v => t.ZAngle = v), NumberField("zoom", () => t.Zoom, v => t.Zoom = v),
					NumberField("alpha", () => t.Alpha, v => t.Alpha = v), NumberField("red", () => t.Red, v => t.Red = v), NumberField("green", () => t.Green, v => t.Green = v),
					NumberField("blue", () => t.Blue, v => t.Blue = v), NumberField("mode", () => t.Mode, v => t.Mode = v), NumberField("rotation", () => t.Rotation, v => t.Rotation = v),
					NumberField("spin", () => t.Spin, v => t.Spin = v), IntField("layer", () => t.Layer, v => t.Layer = v),
				];
			case "modifier":
				var m = cfg.Modifiers[n.Index];
				return
				[
					TextField("scope", () => m.Scope, v => m.Scope = v, ModifierScopes), TextField("time type", () => m.Type, v => m.Type = v, ModifierTypes),
					NumberField("range min", () => m.MinTime, v => m.MinTime = v), NumberField("range max", () => m.MaxTime, v => m.MaxTime = v),
					TextField("variable", () => m.Attribute, v => m.Attribute = v, ParticleGraph.Attributes), TextField("operation", () => m.Operation, v => m.Operation = v, ModifierOperations),
					NumberField("value min", () => m.MinVal, v => m.MinVal = v), NumberField("value max", () => m.MaxVal, v => m.MaxVal = v),
				];
		}
		var stored = p.Graph!.Values.TryGetValue(n.Id, out var found) ? found : new GraphValue();
		var value = new GraphValue { Label = stored.Label, Value = stored.Value };
		ValueEdits[n.Id] = value;
		return [TextField("label", () => value.Label, v => value.Label = v), NumberField("value", () => value.Value, v => value.Value = v)];
	}

	private Dictionary<string, GraphValue> ValueEdits { get; } = [];

	private void DrawGraphEditor(UiContext c, RectI r, GraphNode n)
	{
		var p = _particle;
		var g = p.Graph!;
		var fields = GraphFields(n);
		const int Width = 280;
		var height = 68 + fields.Count * 26;
		var x = Math.Min(r.Dx - 308, Math.Max(8, (int)(n.Box.Max.X * g.Zoom + g.Pan.X) + 10));
		var y = Math.Min(r.Dy - height - 8, Math.Max(8, (int)(n.Box.Min.Y * g.Zoom + g.Pan.Y)));
		var box = RectI.From(0, 0, Width, height).Add(new PointI(r.Min.X + Math.Max(0, x), r.Min.Y + Math.Max(0, y)));
		Area("peGraphEditor").Update(c.Frame, box, PointerCursor.Default);
		c.MarkRect("peGraphEditor", box);
		c.Fill(box, new Rgba(0x20, 0x24, 0x2b));
		c.Stroke(box, 1, new Rgba(0x0a, 0x0a, 0x0a));
		c.TextMid(RectI.From(box.Min.X + 10, box.Min.Y + 6, box.Max.X - 10, box.Min.Y + 28), "Edit " + n.Title, 13, c.Th.Text, TextAlign.Start);
		var changed = false;
		void Store()
		{
			if (n.Kind == "value" && ValueEdits.TryGetValue(n.Id, out var edited))
				g.Values[n.Id] = new GraphValue { Label = edited.Label, Value = edited.Value };
			ParticleGraphChanged();
		}
		for (var i = 0; i < fields.Count; i++)
		{
			var f = fields[i];
			var top = box.Min.Y + 34 + i * 26;
			c.TextMid(RectI.From(box.Min.X + 10, top, box.Min.X + 102, top + 24), f.Label, 11, c.Th.Text, TextAlign.Start);
			var at = RectI.From(box.Min.X + 108, top, box.Max.X - 10, top + 24);
			var id = "peg:" + n.Id + ":" + f.Label;
			if (f.Flag is not null)
			{
				var flag = f.Flag();
				var next = c.Checkbox(Bs(id), RectI.From(at.Min.X, at.Min.Y, at.Min.X + 24, at.Max.Y), "", flag);
				if (next != flag)
				{
					f.SetFlag!(next);
					changed = true;
				}
			}
			else if (f.Choices is { } choices)
			{
				var value = f.Text();
				DropdownButton(c, id, at, value, choices, Array.IndexOf(choices, value), pick =>
				{
					if (pick >= 0 && pick < choices.Length && f.Text() != choices[pick])
					{
						f.TrySet(choices[pick]);
						Store();
					}
				});
			}
			else
			{
				var (text, _) = c.Input(Input(id), at, f.Text(), "");
				if (f.TrySet(text))
					changed = true;
			}
		}
		if (c.Button(Bs("peGraphEditorClose"), RectI.From(box.Max.X - 70, box.Max.Y - 30, box.Max.X - 10, box.Max.Y - 6), "Close", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 }))
			g.Editing = "";
		if (changed)
			Store();
	}

	/// <summary>Draws the node graph editor: its toolbar, the graph itself and the editor of the node being edited.</summary>
	private void DrawParticleNodeGraph(UiContext c, RectI r, ParticleView p)
	{
		p.Graph ??= ParticleGraph.Create();
		var g = p.Graph;
		c.Fill(r, c.Th.WindowBg);
		var x = r.Min.X + 8;
		bool Tool(string id, string label, int width, bool off)
		{
			var rect = RectI.From(x, r.Min.Y + 6, x + width, r.Min.Y + 34);
			x += width + 6;
			c.MarkRect(id, rect);
			return c.Button(Bs(id), rect, label, new ButtonOptions { Kind = ButtonKind.Toolbar, PadX = 2, Disabled = off });
		}
		if (Tool("peGraphBack", "Visual Editor", 100, false))
			p.NodeGraph = false;
		var cfg = p.System!.Config;
		if (Tool("peGraphAddParticle", "Add Particle", 96, false))
		{
			var t = new ParticleTemplate { Zoom = 1, Alpha = 1, Lifetime = 3, Speed = 2, StretchX = 1, StretchY = 1 };
			if (p.Selected >= 0 && p.Selected < cfg.Particles.Count)
				t = cfg.Particles[p.Selected].Clone();
			t.Image = "g4_particle_spark.png";
			cfg.Particles.Add(t);
			cfg.ParticleTypes = cfg.Particles.Count;
			p.Selected = cfg.Particles.Count - 1;
			ParticleGraphChanged();
			cfg = p.System.Config;
		}
		if (Tool("peGraphAddModifier", "Add Modifier", 96, false))
		{
			cfg.Modifiers.Add(new ParticleModifier { Scope = "local", Type = "once", Attribute = "angle", Operation = "replace" });
			p.ModSel = cfg.Modifiers.Count - 1;
			ParticleGraphChanged();
		}
		if (Tool("peGraphAddValue", "Add Value", 80, false))
		{
			var n = 1;
			while (g.Values.ContainsKey("value-" + Whole(n)))
				n++;
			g.Values["value-" + Whole(n)] = new GraphValue { Label = "Value" };
			RecordGraph(g, p.System.Config);
		}
		if (Tool("peGraphUndo", "Undo", 50, g.Index <= 0))
			StepParticleGraph(-1);
		if (Tool("peGraphRedo", "Redo", 50, g.Index >= g.History.Count - 1))
			StepParticleGraph(1);
		var area = RectI.From(r.Min.X, r.Min.Y + 40, r.Max.X, r.Max.Y);
		c.MarkRect("peGraphCanvas", area);
		c.WithClip(area, () =>
		{
			var nodes = g.Nodes(p.System.Config);
			if (g.History.Count == 0)
				RecordGraph(g, p.System.Config);
			ParticleGraphInput(c, area, nodes);
			nodes = g.Nodes(p.System.Config);
			PaintParticleGraph(c, area, nodes);
			var zx = area.Min.X + 8;
			bool Zoom(string id, string label)
			{
				var rect = RectI.From(zx, area.Min.Y + 8, zx + 28, area.Min.Y + 36);
				zx += 32;
				return c.Button(Bs(id), rect, label, new ButtonOptions { Kind = ButtonKind.Toolbar, PadX = 1 });
			}
			var center = new GraphPoint(area.Dx / 2.0, area.Dy / 2.0);
			if (Zoom("peGraphZoomOut", "-"))
				g.ZoomTo(g.Zoom / 1.2, center);
			c.TextMid(RectI.From(zx, area.Min.Y + 8, zx + 42, area.Min.Y + 36), Whole(ParticleRound(g.Zoom * 100)) + "%", 11, c.Th.Text, TextAlign.Center);
			zx += 46;
			if (Zoom("peGraphZoomIn", "+"))
				g.ZoomTo(g.Zoom * 1.2, center);
			if (Zoom("peGraphReset", "↺"))
			{
				g.Pan = default;
				g.Zoom = 1;
			}
			c.TextMid(RectI.From(area.Min.X + 8, area.Max.Y - 24, area.Max.X - 10, area.Max.Y - 6), "Scroll to zoom, drag the background to pan. Double-click a node to edit.", 11, c.Th.TextDim, TextAlign.End);
			var editing = nodes.Find(n => n.Id == g.Editing);
			if (editing is not null)
				DrawGraphEditor(c, area, editing);
		});
	}
}
