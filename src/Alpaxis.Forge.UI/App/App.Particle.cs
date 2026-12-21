using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Particles;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Rgba ParticleDefaultBg = new(0, 0x64, 0);
	private readonly ParticleView _particle = new();
	private readonly ConcurrentDictionary<string, PixelImage> _particleMasks = new();
	private ParticleRenderer? _particleRenderer;
	private UiContext? _particleUi;

	/// <summary>The state of the particle emulator.</summary>
	public ParticleView Particle => _particle;

	/// <summary>Draws a small solid triangle centred in a rectangle.</summary>
	private static void StepArrow(UiContext c, RectI r, bool up, Rgba color)
	{
		double cx = (r.Min.X + r.Max.X) / 2.0, cy = (r.Min.Y + r.Max.Y) / 2.0, rise = up ? 2.5 : -2.5;
		c.Painter.FillPolygon([(cx - 4, cy + rise), (cx + 4, cy + rise), (cx, cy - rise)], c.Map(color));
	}

	/// <summary>The renderer of the preview, made when first needed.</summary>
	private ParticleRenderer ParticlePainter => _particleRenderer ??= new ParticleRenderer(Assets, GaniRenderer, ParticleMask);

	/// <summary>The font of the bundled set that a particle font name stands for; empty for the plain default.</summary>
	private static string ParticleFontAlias(string name)
	{
		var lower = name.ToLowerInvariant();
		if (lower.Contains("tempus", StringComparison.Ordinal))
			return "tempus sans itc";
		if (lower.Contains("silkscreen", StringComparison.Ordinal))
			return "silkscreen";
		if (lower.Contains("pressstart", StringComparison.Ordinal))
			return "pressstart2p";
		return lower.Contains("chevyray", StringComparison.Ordinal) ? "chevyray" : "";
	}

	/// <summary>The white coverage mask of a particle's text in its font and style, at 24 pixels; null while it cannot be made.</summary>
	private PixelImage? ParticleMask(ParticleTemplate t)
	{
		var key = t.Font + "|" + t.Style + "|" + t.Text;
		if (_particleMasks.TryGetValue(key, out var cached))
			return cached;
		if (_particleUi is null)
			return null;
		var alias = ParticleFontAlias(t.Font);
		var bold = t.Style.Contains('b', StringComparison.Ordinal);
		var italic = t.Style.Contains('i', StringComparison.Ordinal);
		var metrics = Metrics.Default with { FontStyle = (bold ? 1 : 0) | (italic ? 2 : 0) };
		var size = default(PointI);
		Offscreen.Render(1, 1, Palette.Default, metrics, ColorRemap.None, ui => size = ui.Measure(t.Text, 24, alias, 1 << 20, TextAlign.Start));
		int width = Math.Max(1, size.X + (bold ? 1 : 0)), height = Math.Max(1, size.Y);
		var mask = Offscreen.Render(width, height, Palette.Default, metrics, ColorRemap.None, ui => ui.TextFont(RectI.From(0, 0, width, height), t.Text, 24, alias, new Rgba(255, 255, 255), TextAlign.Start));
		if (_particleMasks.Count > 128)
			_particleMasks.Clear();
		return _particleMasks[key] = mask;
	}

	private static string FloatText(double value) => GoNumber.FormatPlain(value);

	/// <summary>Draws the particle emulator: the toolbar, the editor at the left and the preview at the right.</summary>
	private void DrawParticle(UiContext c, RectI r)
	{
		var p = _particle;
		_particleUi = c;
		if (p.System is null)
		{
			p.Preset = 0;
			p.System = new ParticleSystem(ParticlePresets.All[0]);
			p.Zoom = 1;
			p.Selected = 0;
			p.ShowCode = true;
		}
		c.Fill(r, c.Th.WindowBg);
		var barHeight = c.Dp(40);
		var top = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + barHeight);
		c.Fill(top, c.Th.PanelHeader);
		c.Fill(RectI.From(top.Min.X, top.Max.Y - 1, top.Max.X, top.Max.Y), c.Th.Border);
		var x = top.Min.X + 8;
		bool Tool(string id, string label, bool active, int width)
		{
			var rect = RectI.From(x, top.Min.Y + 5, x + width, top.Min.Y + 29);
			var clicked = c.Button(Bs(id), rect, label, new ButtonOptions { Kind = ButtonKind.Toolbar, Active = active, ActiveFill = new Rgba(0x44, 0x72, 0xc4), ActiveText = IconWhite, PadX = 1 });
			x += width + 8;
			return clicked;
		}
		if (Tool("peRaw", "Raw GS2", p.ShowCode, 62))
		{
			p.ShowCode = true;
			p.NodeGraph = false;
		}
		if (c.Button(Bs("peSync"), RectI.From(x, top.Min.Y + 5, x + 36, top.Min.Y + 29), "->", new ButtonOptions { Kind = ButtonKind.Toolbar, PadX = 1, Tooltip = "Load current raw GS2 into the visual editor" }))
			SyncParticleVisual();
		x += 44;
		if (Tool("peVisual", "Visual Editor", !p.ShowCode && !p.NodeGraph, 86))
		{
			p.ShowCode = false;
			p.NodeGraph = false;
		}
		if (Tool("pePause", "Pause", !p.System.Emit, 50))
			p.System.Emit = !p.System.Emit;
		if (Tool("peExport", "Export", false, 58))
			InitParticleExport();
		if (Tool("peStop", "Stop", false, 46))
		{
			p.System.Emit = false;
			p.System.Clear();
		}
		var body = RectI.From(r.Min.X, top.Max.Y, r.Max.X, r.Max.Y);
		var leftWidth = body.Dx / 2;
		var left = RectI.From(body.Min.X, body.Min.Y, body.Min.X + leftWidth, body.Max.Y);
		var view = RectI.From(left.Max.X, body.Min.Y, body.Max.X, body.Max.Y);
		c.Fill(RectI.From(left.Max.X - 1, body.Min.Y, left.Max.X, body.Max.Y), c.Th.Border);
		if (p.ShowCode)
			DrawParticleCode(c, left, p);
		else if (p.NodeGraph)
			DrawParticleNodeGraph(c, left, p);
		else
			DrawParticleLeft(c, left, p);
		if (!p.ShowCode)
			SyncParticleCode(p);
		DrawParticleView(c, view, p);
	}

	/// <summary>Draws the script editor; an edit of the text makes a new system from it.</summary>
	private void DrawParticleCode(UiContext c, RectI r, ParticleView p)
	{
		c.Fill(r, c.Th.PanelDark);
		c.Fill(RectI.From(r.Min.X, r.Min.Y, r.Min.X + 1, r.Max.Y), c.Th.Border);
		if (p.Code is null)
			SetParticleCode(p, ParticlePresets.Source(p.System!.Config));
		var area = RectI.From(r.Min.X + 1, r.Min.Y, r.Max.X, r.Max.Y);
		c.MarkRect("peCode", area);
		c.WithClip(area, () => c.CodeEditor(p.Code!, area));
		var text = p.Code!.Text;
		if (text != p.CodeSeen)
		{
			p.CodeSeen = text;
			p.Code.Tokens = ScriptHighlighter.Highlight(text);
			p.System = new ParticleSystem(ParticleScript.Parse(text, p.MouseTile.X, p.MouseTile.Y));
			p.Preset = -1;
		}
	}

	/// <summary>Reads the script into the visual editor.</summary>
	private void SyncParticleVisual()
	{
		var p = _particle;
		if (p.Code is not null)
		{
			var code = p.Code.Text;
			if (!code.ToLowerInvariant().Contains("particle", StringComparison.Ordinal))
			{
				_status = "Could not find an editable emitter in the current code";
				return;
			}
			p.System = new ParticleSystem(ParticleScript.Parse(code, p.MouseTile.X, p.MouseTile.Y));
			p.Preset = -1;
		}
		p.ShowCode = false;
		p.NodeGraph = false;
	}

	/// <summary>Replaces the text of the script editor, making the editor when there is none yet.</summary>
	private void SetParticleCode(ParticleView p, string text)
	{
		if (p.Code is null)
		{
			p.Code = NewCodeState(text, 16.0 / 12.0, 2, 16, "chevyray");
		}
		else
		{
			p.Code.SetText(text);
		}
		p.Code.Tokens = ScriptHighlighter.Highlight(text);
		p.CodeSeen = text;
	}

	/// <summary>Writes the script again after a visual edit changed the running configuration.</summary>
	private void SyncParticleCode(ParticleView p)
	{
		var data = JsonSerializer.Serialize(p.System!.Config, ParticleJson.Default.ParticleConfig);
		if (ReferenceEquals(p.SyncedFor, p.System) && p.Synced != data)
			SetParticleCode(p, ParticlePresets.Source(p.System.Config));
		p.SyncedFor = p.System;
		p.Synced = data;
	}

	/// <summary>Keeps the state of the emulator in the session.</summary>
	partial void ParticleSnapshot(ref JsonElement? snapshot)
	{
		var p = _particle;
		if (p.System is null)
			return;
		var session = new ParticleSession { Config = p.System.Config, ShowCode = p.ShowCode, NodeGraph = p.NodeGraph, Preset = p.Preset, Selected = p.Selected, ModSelected = p.ModSel, Zoom = p.Zoom, PanX = p.PanX, PanY = p.PanY, Bg = p.Bg, Graph = p.Graph, Code = p.Code?.Text };
		snapshot = JsonSerializer.SerializeToElement(session, ParticleJson.Default.ParticleSession);
	}

	/// <summary>Restores the state the session kept.</summary>
	partial void RestoreParticle(JsonElement snapshot)
	{
		ParticleSession? s;
		try
		{
			s = snapshot.Deserialize(ParticleJson.Default.ParticleSession);
		}
		catch (JsonException)
		{
			return;
		}
		if (s is null)
			return;
		var p = _particle;
		(p.System, p.ShowCode, p.NodeGraph, p.Preset, p.Selected, p.ModSel) = (new ParticleSystem(s.Config), s.ShowCode, s.NodeGraph, s.Preset, s.Selected, s.ModSelected);
		(p.Zoom, p.PanX, p.PanY, p.Bg) = (s.Zoom, s.PanX, s.PanY, s.Bg);
		if (s.Graph is { Zoom: > 0 } g)
		{
			g.Selected = [];
			p.Graph = g;
		}
		if (s.Code is not null)
			SetParticleCode(p, s.Code);
	}

	/// <summary>Advances the system and draws it in the right half, with the zoom and pan the pointer sets.</summary>
	private void DrawParticleView(UiContext c, RectI r, ParticleView p)
	{
		c.MarkRect("particle.view", r);
		var now = c.Frame.Now;
		if (p.Last == default)
			p.Last = now;
		var dt = (now - p.Last).TotalSeconds;
		p.Last = now;
		if (dt > 0.25)
			dt = 0;
		p.System!.Update(Math.Min(dt, 1.0 / 30));
		var sounds = p.System.Sounds();
		sounds.Sort(StringComparer.Ordinal);
		foreach (var name in sounds.Distinct())
			PlaySoundNamed(name, 1);
		if (p.Zoom <= 0)
			p.Zoom = 1;
		if (p.Bg.A == 0)
			p.Bg = ParticleDefaultBg;
		var info = Area("peViewport").Update(c.Frame, r, PointerCursor.Grab);
		if (info.Started)
		{
			p.Grabbed = true;
			p.GrabPan = (p.PanX, p.PanY);
		}
		if (p.Grabbed && (info.Dragging || info.Released))
		{
			var d = info.Position - info.Origin;
			p.PanX = p.GrabPan.X + d.X;
			p.PanY = p.GrabPan.Y + d.Y;
		}
		if (info.Released || !info.Pressed)
			p.Grabbed = false;
		if (info.ScrollSteps != 0)
			p.ZoomAt(info.ScrollAt.X - r.Dx / 2.0, info.ScrollAt.Y - r.Dy / 2.0, info.ScrollSteps);
		if (info.RightClick && !info.Pressed)
			OpenColorDialog("Canvas Background", p.Bg, col => p.Bg = col);
		if (info.Hover && p.Code is not null && p.System is not null && p.Code.Text.Contains("mouse", StringComparison.OrdinalIgnoreCase))
		{
			var tile = (Math.Round((info.Position.X - (r.Dx / 2.0 + p.PanX)) / (16 * p.Zoom), 2), Math.Round((info.Position.Y - (r.Dy / 2.0 + p.PanY)) / (16 * p.Zoom), 2));
			if (tile != p.MouseTile)
			{
				p.MouseTile = tile;
				p.System.Retarget(ParticleScript.Parse(p.Code.Text, tile.Item1, tile.Item2));
			}
		}
		c.DrawImage(RenderParticleViewport(p, r.Dx, r.Dy), r, true);
		if (c.Button(Bs("peResetView"), RectI.From(r.Min.X + 4, r.Min.Y + 4, r.Min.X + 90, r.Min.Y + 34), "Reset View", new ButtonOptions { Kind = ButtonKind.Toolbar, PadX = 2 }))
		{
			p.Zoom = 1;
			p.PanX = 0;
			p.PanY = 0;
			p.Bg = ParticleDefaultBg;
		}
		c.Text(RectI.From(r.Min.X + 10, r.Max.Y - 24, r.Max.X - 10, r.Max.Y - 6), "Scroll to zoom, drag to pan", c.Metrics.SmallSize, new Rgba(230, 230, 230, 184), TextAlign.Start);
	}

	private static int ParticleRound(double value) => (int)Math.Floor(value + 0.5);

	/// <summary>Paints the background, the grid and the particles into the picture of the preview.</summary>
	private PixelImage RenderParticleViewport(ParticleView p, int w, int h)
	{
		w = Math.Max(1, w);
		h = Math.Max(1, h);
		if (p.Pixels is null || p.ViewWidth != w || p.ViewHeight != h)
		{
			p.Pixels = new byte[w * h * 4];
			(p.ViewWidth, p.ViewHeight) = (w, h);
		}
		var img = p.Pixels;
		var bg = p.Bg.A == 0 ? ParticleDefaultBg : p.Bg;
		System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(img.AsSpan()).Fill((uint)(bg.R | bg.G << 8 | bg.B << 16 | 255 << 24));
		var view = p.Zoom <= 0 ? 1 : p.Zoom;
		var originX = w / 2.0 + p.PanX;
		var originY = h / 2.0 + p.PanY;
		static byte Light(byte v) => (byte)(v + 0.4 * (255 - v));
		byte[] grid = [Light(bg.R), Light(bg.G), Light(bg.B), 153];
		void FillWorld(double x0, double y0, double x1, double y1)
		{
			var rowEnd = Math.Min(h, Math.Max(ParticleRound(originY + y1 * view), ParticleRound(originY + y0 * view) + 1));
			var columnEnd = Math.Min(w, Math.Max(ParticleRound(originX + x1 * view), ParticleRound(originX + x0 * view) + 1));
			for (var y = Math.Max(0, ParticleRound(originY + y0 * view)); y < rowEnd; y++)
			{
				for (var x = Math.Max(0, ParticleRound(originX + x0 * view)); x < columnEnd; x++)
					ParticleRenderer.BlendPremul(img.AsSpan((y * w + x) * 4, 4), grid);
			}
		}
		for (var y = Math.Floor(-originY / view / 4) * 4; originY + y * view < h; y += 4)
			FillWorld(0, y, 1, y + 2);
		for (var x = Math.Floor(-originX / view / 4) * 4; originX + x * view < w; x += 4)
			FillWorld(x, 0, x + 2, 1);
		for (var v = 1.5; v < 1024.5; v += 4)
		{
			FillWorld(1024, v, 1025, Math.Min(v + 2, 1024.5));
			FillWorld(v, 1024, Math.Min(v + 2, 1024.5), 1025);
		}
		ParticlePainter.Draw(img, w, h, p.System!, originX, originY, view);
		return new PixelImage(w, h, img, true);
	}
}
