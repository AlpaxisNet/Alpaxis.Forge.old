using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Particles;

namespace Alpaxis.Forge.UI.App;

/// <summary>A place in the graph.</summary>
/// <param name="X">The horizontal place.</param>
/// <param name="Y">The vertical place.</param>
public readonly record struct GraphPoint(double X, double Y);

/// <summary>A link from a node to the input of another.</summary>
public sealed class GraphLink
{
	/// <summary>Makes an empty link.</summary>
	public GraphLink()
	{
	}

	/// <summary>Makes a link.</summary>
	/// <param name="from">The node it leaves.</param>
	/// <param name="port">The output of that node; empty for the one in its title bar.</param>
	public GraphLink(string from, string port)
	{
		From = from;
		Port = port;
	}

	/// <summary>The node the link leaves.</summary>
	[JsonPropertyName("from")]
	public string From { get; set; } = "";

	/// <summary>The output of that node; empty for the one in its title bar.</summary>
	[JsonPropertyName("port")]
	public string Port { get; set; } = "";
}

/// <summary>A number node.</summary>
public sealed class GraphValue
{
	/// <summary>The name shown in the title.</summary>
	[JsonPropertyName("label")]
	public string Label { get; set; } = "";

	/// <summary>The number.</summary>
	[JsonPropertyName("value")]
	public double Value { get; set; }
}

/// <summary>What a drag in the graph is doing.</summary>
internal sealed class GraphDrag
{
	public string Mode { get; set; } = "";

	public GraphLink Link { get; set; } = new();

	public string Target { get; set; } = "";

	public PointI Start { get; set; }

	public Dictionary<string, GraphPoint> Origins { get; set; } = [];

	public GraphPoint Pan { get; set; }

	public GraphPoint Pointer { get; set; }

	public bool Moved { get; set; }
}

/// <summary>One node as it is drawn.</summary>
internal sealed record GraphNode(string Id, string Kind, string Title, int Index, string[] Lines, RectI Box)
{
	public const int Width = 200;
	public const int TitleHeight = 27;
	public const int SocketHeight = 21;

	/// <summary>The centre of a connector; an empty or unknown name means the one in the title bar.</summary>
	public PointI Port(string name, bool input)
	{
		var x = input ? Box.Min.X - 1 : Box.Max.X + 1;
		var i = Array.IndexOf(ParticleGraph.Sockets, name);
		if (i >= 0 && Kind == "particle")
			return new PointI(x, Box.Max.Y - 7 - (ParticleGraph.Sockets.Length - i) * SocketHeight + SocketHeight / 2);
		return new PointI(x, Box.Min.Y + 14);
	}

	/// <summary>Every connector of the node.</summary>
	public List<GraphPort> Ports()
	{
		var list = new List<GraphPort>();
		if (Kind != "emitter" && Kind != "value")
			list.Add(new GraphPort(Id, "", true, Port("", true)));
		list.Add(new GraphPort(Id, "out", false, Port("", false)));
		if (Kind == "particle")
		{
			foreach (var socket in ParticleGraph.Sockets)
			{
				list.Add(new GraphPort(Id, socket, true, Port(socket, true)));
				list.Add(new GraphPort(Id, socket, false, Port(socket, false)));
			}
		}
		return list;
	}

	/// <summary>The button that removes the node.</summary>
	public RectI RemoveBox() => RectI.From(Box.Max.X - 34, Box.Min.Y + 4, Box.Max.X - 16, Box.Min.Y + 22);
}

/// <summary>A connector.</summary>
/// <param name="Node">The node it belongs to.</param>
/// <param name="Name">Its name; empty for the one in the title bar.</param>
/// <param name="In">Whether it takes a link.</param>
/// <param name="At">Where it is.</param>
internal readonly record struct GraphPort(string Node, string Name, bool In, PointI At)
{
	/// <summary>The key of the link that ends here.</summary>
	public string Target() => Name is not "" and not "out" ? Node + ":" + Name : Node;
}

/// <summary>A link as it is drawn.</summary>
/// <param name="To">The key of the link.</param>
/// <param name="Points">The line.</param>
/// <param name="Color">The colour.</param>
internal sealed record GraphWire(string To, List<(double X, double Y)> Points, Theme.Rgba Color)
{
	/// <summary>Tells whether a point is within reach of the line.</summary>
	public bool Near(double x, double y, double reach)
	{
		for (var i = 1; i < Points.Count; i++)
		{
			var (ax, ay) = Points[i - 1];
			double dx = Points[i].X - ax, dy = Points[i].Y - ay;
			var t = 0.0;
			var l = dx * dx + dy * dy;
			if (l > 0)
				t = Math.Max(0, Math.Min(1, ((x - ax) * dx + (y - ay) * dy) / l));
			double gx = x - (ax + dx * t), gy = y - (ay + dy * t);
			if (gx * gx + gy * gy <= reach * reach)
				return true;
		}
		return false;
	}
}

/// <summary>The stored form of one step of the graph's history.</summary>
public sealed class ParticleGraphSnapshot
{
	/// <summary>The configuration.</summary>
	public ParticleConfig Config { get; set; } = new();

	/// <summary>The place of every node.</summary>
	public Dictionary<string, GraphPoint> Positions { get; set; } = [];

	/// <summary>The links.</summary>
	public Dictionary<string, GraphLink?> Links { get; set; } = [];

	/// <summary>The number nodes.</summary>
	public Dictionary<string, GraphValue> Values { get; set; } = [];
}

/// <summary>The node graph that edits a particle configuration: where its nodes are, how they are linked and what the view looks like.</summary>
public sealed class ParticleGraph
{
	/// <summary>The inputs of a particle node.</summary>
	internal static readonly string[] Sockets = ["speed", "angle", "zoom", "alpha", "color", "lifetime"];

	/// <summary>The variables a modifier may change.</summary>
	internal static readonly string[] Attributes = ["x", "y", "z", "movex", "movey", "movez", "angle", "zangle", "speed", "rotation", "spin", "stretchx", "stretchy", "red", "green", "blue", "alpha", "zoom"];

	/// <summary>The place of every node.</summary>
	[JsonPropertyName("positions")]
	public Dictionary<string, GraphPoint> Positions { get; set; } = [];

	/// <summary>The links, by the key of the input they end at; a null link was cut.</summary>
	[JsonPropertyName("links")]
	public Dictionary<string, GraphLink?> Links { get; set; } = [];

	/// <summary>The number nodes.</summary>
	[JsonPropertyName("values")]
	public Dictionary<string, GraphValue> Values { get; set; } = [];

	/// <summary>The shift of the view.</summary>
	[JsonPropertyName("pan")]
	public GraphPoint Pan { get; set; }

	/// <summary>The zoom of the view.</summary>
	[JsonPropertyName("zoom")]
	public double Zoom { get; set; } = 1;

	/// <summary>The selected nodes.</summary>
	[JsonIgnore]
	internal HashSet<string> Selected { get; set; } = [];

	/// <summary>The node whose fields are being edited.</summary>
	[JsonIgnore]
	internal string Editing { get; set; } = "";

	/// <summary>The earlier states, as text.</summary>
	[JsonIgnore]
	internal List<string> History { get; } = [];

	/// <summary>The state the graph is at in the history.</summary>
	[JsonIgnore]
	internal int Index { get; set; }

	/// <summary>The drag under way.</summary>
	[JsonIgnore]
	internal GraphDrag Drag { get; set; } = new();

	/// <summary>Makes an empty graph.</summary>
	public static ParticleGraph Create() => new();

	private static GraphPoint DefaultPosition(string kind, int i) => kind switch
	{
		"emitter" => new GraphPoint(48, 150),
		"particle" => new GraphPoint(330 + i / 3 * 275, 54 + i % 3 * 205),
		"modifier" => new GraphPoint(625 + i / 5 * 265, 42 + i % 5 * 142),
		_ => new GraphPoint(50 + i / 4 * 210, 42 + i % 4 * 116),
	};

	/// <summary>The number after the last dash of a node id.</summary>
	internal static int IndexOf(string id) => int.TryParse(id[(id.LastIndexOf('-') + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;

	private static string G(double value) => Text.GoNumber.FormatG(value);

	/// <summary>Lists the graph in drawing order, giving new nodes their default place and connection.</summary>
	internal List<GraphNode> Nodes(ParticleConfig cfg)
	{
		var list = new List<GraphNode>();
		void Add(string id, string kind, string title, int index, params string[] lines)
		{
			if (!Positions.ContainsKey(id))
				Positions[id] = DefaultPosition(kind, index);
			var h = GraphNode.TitleHeight + 14 + lines.Length * 16;
			if (kind == "particle")
				h += Sockets.Length * GraphNode.SocketHeight + 7;
			var at = new PointI((int)Positions[id].X, (int)Positions[id].Y);
			list.Add(new GraphNode(id, kind, title, index, lines, RectI.From(at.X, at.Y, at.X + GraphNode.Width, at.Y + h)));
		}
		static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
		Add("emitter", "emitter", "Emitter", 0, "delay " + G(cfg.DelayMin) + " - " + G(cfg.DelayMax), I(cfg.NrofParticles) + " particles/tick", "max " + I(cfg.MaxParticles), cfg.EmitAutomatically ? "auto emit" : "manual emit");
		for (var i = 0; i < cfg.Particles.Count; i++)
		{
			var t = cfg.Particles[i];
			var id = "particle-" + I(i);
			Add(id, "particle", "Particle " + I(i + 1), i, t.Image, "life " + G(t.Lifetime) + "   speed " + G(t.Speed), "zoom " + G(t.Zoom) + "   alpha " + G(t.Alpha), "rgb " + G(t.Red) + ", " + G(t.Green) + ", " + G(t.Blue));
			if (!Links.ContainsKey(id))
				Links[id] = new GraphLink("emitter", "");
		}
		for (var i = 0; i < cfg.Modifiers.Count; i++)
		{
			var m = cfg.Modifiers[i];
			var id = "modifier-" + I(i);
			Add(id, "modifier", "Modifier " + I(i + 1), i, m.Scope + " " + m.Type, m.Attribute + " " + m.Operation, G(m.MinTime) + " - " + G(m.MaxTime), G(m.MinVal) + " -> " + G(m.MaxVal));
			if (!Links.ContainsKey(id))
				Links[id] = new GraphLink("particle-0", "out");
		}
		var index = 0;
		foreach (var id in Values.Keys.Order(StringComparer.Ordinal))
		{
			var v = Values[id];
			Add(id, "value", v.Label == "" ? "Value" : v.Label, index++, "value " + G(v.Value));
		}
		return list;
	}

	private static List<(double X, double Y)> Curve(PointI a, PointI b, int bend)
	{
		(double X, double Y) p0 = (a.X, a.Y), p1 = (a.X + bend, a.Y), p2 = (b.X - bend, b.Y), p3 = (b.X, b.Y);
		var list = new List<(double X, double Y)>(25);
		for (var i = 0; i < 25; i++)
		{
			var t = (float)i / 24;
			var u = 1 - t;
			float c0 = u * u * u, c1 = 3 * u * u * t, c2 = 3 * u * t * t, c3 = t * t * t;
			list.Add(((float)p0.X * c0 + (float)p1.X * c1 + (float)p2.X * c2 + (float)p3.X * c3, (float)p0.Y * c0 + (float)p1.Y * c1 + (float)p2.Y * c2 + (float)p3.Y * c3));
		}
		return list;
	}

	/// <summary>The curve a link being dragged follows.</summary>
	internal static List<(double X, double Y)> DragCurve(PointI a, PointI b) => Curve(a, b, 45);

	/// <summary>Runs a link around the other nodes when a clear vertical lane exists.</summary>
	private static List<(double X, double Y)> Route(PointI a, PointI b, string from, string to, List<GraphNode> nodes)
	{
		if (a.X >= b.X - 28)
			return Curve(a, b, 55);
		bool Clear(RectI r) => !nodes.Any(n => n.Id != from && n.Id != to && n.Box.Inset(-8).Overlaps(r));
		static RectI Span(int x0, int y0, int x1, int y1) => RectI.From(Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1) + 1, Math.Max(y0, y1) + 1);
		for (var lane = a.X + 24; lane < b.X - 24; lane += 18)
		{
			if (Clear(Span(a.X, a.Y, lane, a.Y)) && Clear(Span(lane, a.Y, lane, b.Y)) && Clear(Span(lane, b.Y, b.X, b.Y)))
				return [(a.X, a.Y), (lane, a.Y), (lane, b.Y), (b.X, b.Y)];
		}
		return Curve(a, b, 45);
	}

	/// <summary>Lists the links with their lines.</summary>
	internal List<GraphWire> Wires(List<GraphNode> nodes)
	{
		var list = new List<GraphWire>();
		foreach (var to in Links.Keys.Order(StringComparer.Ordinal))
		{
			var link = Links[to];
			if (link is null)
				continue;
			var colon = to.IndexOf(':', StringComparison.Ordinal);
			var id = colon < 0 ? to : to[..colon];
			var property = colon < 0 ? "" : to[(colon + 1)..];
			var from = nodes.Find(n => n.Id == link.From);
			var target = nodes.Find(n => n.Id == id);
			if (from is null || target is null)
				continue;
			var color = new Theme.Rgba(0x78, 0xd8, 0xdf);
			if (to.StartsWith("modifier-", StringComparison.Ordinal))
				color = new Theme.Rgba(0xcb, 0x9e, 0xe0);
			else if (property != "")
				color = new Theme.Rgba(0xf1, 0xd8, 0x78);
			list.Add(new GraphWire(to, Route(from.Port(link.Port, false), target.Port(property, true), link.From, id, nodes), color));
		}
		return list;
	}

	/// <summary>Zooms the view about a point, within limits.</summary>
	internal void ZoomTo(double zoom, GraphPoint at)
	{
		var next = Math.Max(0.3, Math.Min(2.5, zoom));
		Pan = new GraphPoint(at.X - (at.X - Pan.X) * next / Zoom, at.Y - (at.Y - Pan.Y) * next / Zoom);
		Zoom = next;
	}
}
