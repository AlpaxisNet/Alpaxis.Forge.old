using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int LgHistoryMax = 100;
	private const string LevelGenStore = "levelgen.json";
	private static readonly double[] LgZoomFactors = [0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4, 6, 8];
	private static readonly Regex LgPixel = new(@"^rgb\(\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*\)", RegexOptions.CultureInvariant);

	/// <summary>The palette entry as a grid colour.</summary>
	private static LgRgb LgPaletteRgb(int i)
	{
		var color = PaletteColor(i);
		return new LgRgb(color.R, color.G, color.B);
	}

	private static LgRgb[] LgFilled(int n, LgRgb color)
	{
		var result = new LgRgb[n];
		Array.Fill(result, color);
		return result;
	}

	private static int LgRound(double value) => (int)Math.Floor(value + 0.5);

	/// <summary>Reads a map size from the start of a text: a number from 8 to 128, 32 when there is none.</summary>
	private static int LgSize(string text)
	{
		text = text.Trim();
		var end = 0;
		while (end < text.Length && ((text[end] >= '0' && text[end] <= '9') || (end == 0 && (text[end] == '-' || text[end] == '+'))))
			end++;
		if (!int.TryParse(text[..end], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) || n == 0)
			n = 32;
		return Clamp(n, 8, 128);
	}

	private static double LgCellSize(LevelGenState g) => Math.Max(2, 400 / Math.Max(g.W, g.H) * g.Zoom);

	private static void LgChanged(LevelGenState g)
	{
		g.Dirty = true;
		g.Stale = true;
		g.Preview.Stale = true;
	}

	private static void StepZoom(LevelGenState g, int dir, double anchorX, double anchorY)
	{
		var old = g.Zoom;
		g.ZoomLevel = Clamp(g.ZoomLevel + dir, 0, LgZoomFactors.Length - 1);
		g.Zoom = LgZoomFactors[g.ZoomLevel];
		if (old == g.Zoom)
			return;
		var ratio = g.Zoom / old;
		g.PanX = anchorX - (anchorX - g.PanX) * ratio;
		g.PanY = anchorY - (anchorY - g.PanY) * ratio;
		g.Dirty = true;
	}

	private static bool LgTileAt(LevelGenState g, PointI p, out int x, out int y)
	{
		var cell = LgCellSize(g);
		x = (int)Math.Floor((p.X - LgRound(g.PanX)) / cell);
		y = (int)Math.Floor((p.Y - LgRound(g.PanY)) / cell);
		return x >= 0 && y >= 0 && x < g.W && y < g.H;
	}

	private static void PaintAt(LevelGenState g, PointI p)
	{
		if (LgTileAt(g, p, out var x, out var y))
		{
			g.Grid[y * g.W + x] = LgPaletteRgb(g.Brush);
			LgChanged(g);
		}
	}

	private static void FillAt(LevelGenState g, PointI p)
	{
		if (!LgTileAt(g, p, out var x, out var y))
			return;
		var replacement = LgPaletteRgb(g.Brush);
		var target = g.Grid[y * g.W + x];
		if (target == replacement)
			return;
		var stack = new Stack<int>();
		stack.Push(y * g.W + x);
		while (stack.Count > 0)
		{
			var i = stack.Pop();
			if (g.Grid[i] != target)
				continue;
			g.Grid[i] = replacement;
			int px = i % g.W, py = i / g.W;
			if (px > 0)
				stack.Push(i - 1);
			if (px + 1 < g.W)
				stack.Push(i + 1);
			if (py > 0)
				stack.Push(i - g.W);
			if (py + 1 < g.H)
				stack.Push(i + g.W);
		}
		LgChanged(g);
	}

	private static LgSnapshot Snapshot(LevelGenState g) => new(g.W, g.H, (LgRgb[])g.Grid.Clone());

	private static void Remember(LevelGenState g)
	{
		g.Undo.Add(Snapshot(g));
		if (g.Undo.Count > LgHistoryMax)
			g.Undo.RemoveAt(0);
		g.Redo.Clear();
	}

	private void SyncLevelGenSize(LevelGenState g)
	{
		Input("lgW").SetText(g.W.ToString(CultureInfo.InvariantCulture));
		Input("lgH").SetText(g.H.ToString(CultureInfo.InvariantCulture));
	}

	private void StepLevelGenHistory(List<LgSnapshot> from, List<LgSnapshot> to)
	{
		var g = _tool.LevelGen;
		if (from.Count == 0)
			return;
		var s = from[^1];
		from.RemoveAt(from.Count - 1);
		to.Add(Snapshot(g));
		g.W = s.W;
		g.H = s.H;
		g.Grid = s.Grid;
		SyncLevelGenSize(g);
		LgChanged(g);
	}

	/// <summary>Takes back the last change of the level generator's grid.</summary>
	public void UndoLevelGen() => StepLevelGenHistory(_tool.LevelGen.Undo, _tool.LevelGen.Redo);

	/// <summary>Brings back the change that was taken back.</summary>
	public void RedoLevelGen() => StepLevelGenHistory(_tool.LevelGen.Redo, _tool.LevelGen.Undo);

	private void NewLevelGenGrid(LevelGenState g)
	{
		Remember(g);
		g.W = LgSize(Input("lgW").Text);
		g.H = LgSize(Input("lgH").Text);
		g.Grid = LgFilled(g.W * g.H, LgPaletteRgb(0));
		SyncLevelGenSize(g);
		LgChanged(g);
	}

	private bool ApplyLevelGenImage(byte[] data)
	{
		var image = ImageCodec.Decode(data);
		if (image is null || image.Width < 8 || image.Height < 8 || image.Width > 128 || image.Height > 128)
			return false;
		var g = _tool.LevelGen;
		Remember(g);
		g.W = image.Width;
		g.H = image.Height;
		g.Grid = new LgRgb[g.W * g.H];
		for (var i = 0; i < g.Grid.Length; i++)
		{
			var color = image.At(i % g.W, i / g.W);
			if (color.A != 0)
				g.Grid[i] = new LgRgb(color.R, color.G, color.B);
		}
		SyncLevelGenSize(g);
		LgChanged(g);
		return true;
	}

	private void LoadLevelGenExample()
	{
		if (Assets.Read("images/levelgen.png") is { } data)
			ApplyLevelGenImage(data);
	}

	private void ChooseLevelGenImage() => Fire(async () =>
	{
		var picked = await Host.PickFileAsync(".png", ".gif").ConfigureAwait(true);
		if (picked is null)
			return;
		var extension = GoPath.Ext(picked.Name).ToLowerInvariant();
		if (extension is not (".png" or ".gif"))
			return;
		ApplyLevelGenImage(picked.Content);
	});

	private static PixelImage LgImage(LevelGenState g)
	{
		var pixels = new byte[g.W * g.H * 4];
		for (var i = 0; i < g.Grid.Length; i++)
		{
			var color = g.Grid[i];
			pixels[i * 4] = (byte)color.R;
			pixels[i * 4 + 1] = (byte)color.G;
			pixels[i * 4 + 2] = (byte)color.B;
			pixels[i * 4 + 3] = 255;
		}
		return new PixelImage(g.W, g.H, pixels, false);
	}

	private void SaveLevelGenImage(LevelGenState g)
	{
		byte[] data;
		try
		{
			data = ImageCodec.EncodePng(LgImage(g));
		}
		catch (ArgumentException failure)
		{
			_status = "Could not save the map image: " + failure.Message;
			return;
		}
		Fire(async () => await Host.SaveFileAsync("map.png", data).ConfigureAwait(true));
	}

	private static byte[] SessionBytes(LevelGenState g)
	{
		var buffer = new ArrayBufferWriter<byte>();
		using (var writer = new Utf8JsonWriter(buffer))
		{
			writer.WriteStartObject();
			writer.WriteNumber("version", 2);
			writer.WriteNumber("updatedAt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
			writer.WriteNumber("width", g.W);
			writer.WriteNumber("height", g.H);
			writer.WriteStartArray("pixels");
			foreach (var color in g.Grid)
				writer.WriteStringValue(string.Create(CultureInfo.InvariantCulture, $"rgb({color.R},{color.G},{color.B})"));
			writer.WriteEndArray();
			writer.WriteNumber("zoomLevel", g.ZoomLevel);
			writer.WriteNumber("panX", g.PanX);
			writer.WriteNumber("panY", g.PanY);
			writer.WriteBoolean("showGrid", g.ShowGrid);
			writer.WriteNumber("selectedPalette", g.Brush);
			writer.WriteString("tool", g.FillTool ? "fill" : "draw");
			writer.WriteEndObject();
		}
		return buffer.WrittenSpan.ToArray();
	}

	private static bool ApplySession(LevelGenState g, byte[]? data)
	{
		if (data is not { Length: > 0 })
			return false;
		try
		{
			using var document = JsonDocument.Parse(data);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
				return false;
			var width = root.TryGetProperty("width", out var w) && w.TryGetInt32(out var wv) ? wv : 0;
			var height = root.TryGetProperty("height", out var h) && h.TryGetInt32(out var hv) ? hv : 0;
			if (width < 8 || width > 128 || height < 8 || height > 128 || !root.TryGetProperty("pixels", out var pixels) || pixels.ValueKind != JsonValueKind.Array || pixels.GetArrayLength() != width * height)
				return false;
			var grid = new LgRgb[width * height];
			var index = 0;
			foreach (var item in pixels.EnumerateArray())
			{
				var match = item.ValueKind == JsonValueKind.String ? LgPixel.Match(item.GetString() ?? "") : Match.Empty;
				if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var red) || !int.TryParse(match.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var green) || !int.TryParse(match.Groups[3].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var blue))
					return false;
				grid[index++] = new LgRgb(red, green, blue);
			}
			g.W = width;
			g.H = height;
			g.Grid = grid;
			g.ZoomLevel = 3;
			g.PanX = 20;
			g.PanY = 20;
			if (root.TryGetProperty("zoomLevel", out var zoomLevel) && zoomLevel.TryGetInt32(out var zl))
				g.ZoomLevel = Clamp(zl, 0, LgZoomFactors.Length - 1);
			if (root.TryGetProperty("panX", out var panX) && panX.ValueKind == JsonValueKind.Number)
				g.PanX = panX.GetDouble();
			if (root.TryGetProperty("panY", out var panY) && panY.ValueKind == JsonValueKind.Number)
				g.PanY = panY.GetDouble();
			g.Zoom = LgZoomFactors[g.ZoomLevel];
			g.ShowGrid = !(root.TryGetProperty("showGrid", out var showGrid) && showGrid.ValueKind == JsonValueKind.False);
			g.Brush = Clamp(root.TryGetProperty("selectedPalette", out var palette) && palette.TryGetInt32(out var pv) ? pv : 0, 0, 11);
			g.FillTool = root.TryGetProperty("tool", out var tool) && tool.ValueKind == JsonValueKind.String && tool.GetString() == "fill";
			g.Stale = true;
			g.Preview.Stale = true;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private void SaveLevelGenSession()
	{
		_tool.LevelGen.Dirty = false;
		Host.WriteStore(LevelGenStore, SessionBytes(_tool.LevelGen));
	}

	/// <summary>Runs the shortcuts of the utility screens: undo and redo of the level generator and the setshape editor, and the cut keys of the setshape editor. Returns whether the key was used.</summary>
	public bool HandleToolKey(KeyEventData key)
	{
		if (!key.Pressed || PlayMode || Active < 0 || Active >= Docs.Count)
			return false;
		var kind = Docs[Active].Kind;
		var shortcut = (key.Modifiers & KeyModifiers.Ctrl) != 0;
		if (kind == DocKind.LevelGen && shortcut && (key.Modifiers & KeyModifiers.Alt) == 0 && !AnyModal())
		{
			switch (key.Name)
			{
				case "Z":
					UndoLevelGen();
					return true;
				case "Y":
					RedoLevelGen();
					return true;
			}
		}
		if (kind == DocKind.Motion)
			return HandleMotionKey(key);
		if (kind != DocKind.Setshape)
			return false;
		var s = _tool.Setshape;
		if (s.ShowSetimgName && key.Name == KeyNames.Escape)
		{
			s.ShowSetimgName = false;
			return true;
		}
		if (shortcut && !s.ShowOutput && !s.ShowImport && !s.ShowSetimg && !s.ShowSetimgName)
		{
			switch (key.Name)
			{
				case "Z":
					if ((key.Modifiers & KeyModifiers.Shift) != 0)
						RedoSetshape();
					else
						UndoSetshape();
					return true;
				case "Y":
					RedoSetshape();
					return true;
			}
		}
		if (s.CutMode && s.SelActive)
		{
			switch (key.Name)
			{
				case "1":
					AppendSetimgpart(s, "");
					return true;
				case "2":
					s.ShowSetimgName = true;
					s.SetimgNameInput.SetText("");
					return true;
			}
		}
		return false;
	}

	private void LevelGenInput(UiContext c, RectI canvas)
	{
		var g = _tool.LevelGen;
		var info = g.Area.Update(c.Frame, canvas, PointerCursor.Crosshair);
		g.Hover = info.Hover && !g.ShowInfo && !g.ShowGenerate;
		g.HoverAt = info.Position;
		if (g.ShowInfo || g.ShowGenerate)
		{
			g.Painting = false;
			g.Panning = false;
			return;
		}
		for (var steps = info.ScrollSteps; steps != 0; steps += ScrollSign(steps))
			StepZoom(g, ScrollSign(steps), info.ScrollAt.X, info.ScrollAt.Y);
		if (info.PanStarted)
		{
			g.Panning = true;
			g.PanStart = info.Origin;
			g.PanStartX = g.PanX;
			g.PanStartY = g.PanY;
		}
		if (g.Panning && (info.Panning || info.PanReleased))
		{
			g.PanX = g.PanStartX + (info.Position.X - g.PanStart.X);
			g.PanY = g.PanStartY + (info.Position.Y - g.PanStart.Y);
			g.Dirty = true;
		}
		if (info.PanReleased)
			g.Panning = false;
		if (info.Started)
		{
			c.Frame.Focus(this);
			Remember(g);
			if (g.FillTool)
			{
				FillAt(g, info.Origin);
			}
			else
			{
				g.Painting = true;
				PaintAt(g, info.Origin);
			}
		}
		if (g.Painting && (info.Dragging || info.Released))
			PaintAt(g, info.Position);
		if (!info.Pressed)
			g.Painting = false;
	}

	private static void TogglePreview(LevelGenState g, int width)
	{
		var p = g.Preview;
		p.Show = !p.Show;
		p.Stale = true;
		p.Zoom = 1;
		p.Pan = default;
		if (p.Show)
		{
			g.PanX -= width / 4;
		}
		else
		{
			g.PanX += width / 4;
			p.Editor = null;
			p.Chunks.Clear();
		}
		g.Dirty = true;
	}

	private void DrawLevelGenBoard(UiContext c, LevelGenState g, RectI canvas)
	{
		c.WithClip(canvas, () =>
		{
			var cell = LgCellSize(g);
			var origin = canvas.Min + new PointI(LgRound(g.PanX), LgRound(g.PanY));
			double gw = g.W * cell, gh = g.H * cell;
			c.MarkRect("levelgen.grid", RectI.From(origin.X, origin.Y, origin.X + LgRound(gw), origin.Y + LgRound(gh)));
			if (g.Stale || g.Bitmap is null || g.Bitmap.Width != g.W || g.Bitmap.Height != g.H)
			{
				g.Bitmap = LgImage(g);
				g.Bitmap.Retained = true;
				g.Stale = false;
			}
			c.DrawImage(g.Bitmap, RectI.From(origin.X, origin.Y, origin.X + LgRound(gw), origin.Y + LgRound(gh)), true);
			if (g.ShowGrid && cell >= 4)
			{
				var line = new Rgba(0x77, 0x77, 0x77);
				double ox = origin.X, oy = origin.Y;
				for (var x = 0; x <= g.W; x++)
					c.FillF(ox + x * cell, oy, 1, gh, line);
				for (var y = 0; y <= g.H; y++)
					c.FillF(ox, oy + y * cell, gw, 1, line);
			}
			if (!g.FillTool || !g.Hover)
				return;
			var p = canvas.Min + g.HoverAt;
			var black = new Rgba(0, 0, 0);
			var white = new Rgba(255, 255, 255);
			c.Fill(RectI.From(-3, -8, 4, 9).Add(p), black);
			c.Fill(RectI.From(-8, -3, 9, 4).Add(p), black);
			c.Fill(RectI.From(-2, -7, 3, 8).Add(p), white);
			c.Fill(RectI.From(-7, -2, 8, 3).Add(p), white);
		});
	}
}
