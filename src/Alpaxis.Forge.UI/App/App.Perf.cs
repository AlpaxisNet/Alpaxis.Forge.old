using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<PerfSample> _perfSamples = [];
	private bool _perfOpen;
	private DateTime _perfToggled = DateTime.MinValue;
	private PointI _perfPos;
	private PointI _perfGrab;
	private bool _perfDragging;
	private DateTime _perfMemAt = DateTime.MinValue;
	private double _perfHeap;
	private double _perfSys;
	private int _perfGc;
	private double _perfPause;

	private struct PerfSample
	{
		public DateTime At;
		public double Update;
		public double Draw;
		public double Interval;
		public bool Presented;
	}

	/// <summary>Shows or hides the debug overlay.</summary>
	public void TogglePerfOverlay()
	{
		var now = DateTime.UtcNow;
		if ((now - _perfToggled).TotalMilliseconds < 200)
			return;
		_perfOpen = !_perfOpen;
		_perfToggled = now;
		_perfSamples.Clear();
		if (_perfPos == default)
			_perfPos = new PointI(10, 90);
		Host.RequestFrame();
	}

	/// <summary>Stores how long the last frame took to submit to the screen.</summary>
	/// <param name="duration">The time the host took to present the frame.</param>
	public void RecordPresent(TimeSpan duration)
	{
		if (!_perfOpen || _perfSamples.Count == 0)
			return;
		var last = _perfSamples[^1];
		last.Draw = duration.TotalMilliseconds;
		last.Presented = true;
		_perfSamples[^1] = last;
	}

	private void RecordPerf(DateTime start, double update)
	{
		if (!_perfOpen)
			return;
		var sample = new PerfSample { At = start, Update = update };
		if (_perfSamples.Count > 0)
			sample.Interval = (start - _perfSamples[^1].At).TotalMilliseconds;
		_perfSamples.Add(sample);
		while (_perfSamples.Count > 1 && (_perfSamples.Count > 900 || (start - _perfSamples[0].At).TotalSeconds > 5))
			_perfSamples.RemoveAt(0);
	}

	private static string Ms(double value) => value.ToString("F2", CultureInfo.InvariantCulture);

	private List<string> PerfRows(DateTime now)
	{
		int ticks = 0, frames = 0;
		var last = default(PerfSample);
		double sumUpdate = 0, sumDraw = 0, sumInterval = 0, worstUpdate = 0, worstDraw = 0, worstInterval = 0;
		foreach (var sample in _perfSamples)
		{
			if ((now - sample.At).TotalSeconds <= 1)
			{
				ticks++;
				if (sample.Presented)
					frames++;
			}
			sumUpdate += sample.Update;
			sumDraw += sample.Draw;
			sumInterval += sample.Interval;
			worstUpdate = Math.Max(worstUpdate, sample.Update);
			worstDraw = Math.Max(worstDraw, sample.Draw);
			worstInterval = Math.Max(worstInterval, sample.Interval);
			last = sample;
		}
		var count = Math.Max(1, _perfSamples.Count);
		var low = worstInterval > 0 ? 1000 / worstInterval : 0;
		return
		[
			$"FPS / TPS: {frames} / {ticks}",
			$"UPDATE ms: {Ms(last.Update)}  avg {Ms(sumUpdate / count)}  worst {Ms(worstUpdate)}",
			$"DRAW ms: {Ms(last.Draw)}  avg {Ms(sumDraw / count)}  worst {Ms(worstDraw)}",
			$"FRAME ms: {Ms(last.Interval)}  avg {Ms(sumInterval / Math.Max(1, count - 1))}  worst {Ms(worstInterval)}",
			$"LOWEST FPS (5s): {low.ToString("F1", CultureInfo.InvariantCulture)}",
			$"HEAP: {_perfHeap.ToString("F1", CultureInfo.InvariantCulture)} MB  SYS: {_perfSys.ToString("F1", CultureInfo.InvariantCulture)} MB",
			$"GC: {_perfGc}  last pause {Ms(_perfPause)} ms",
			$"THREADS: {ThreadPool.ThreadCount}",
		];
	}

	private void DrawPerfOverlay(UiContext c, RectI window)
	{
		if (!_perfOpen)
			return;
		c.Invalidate();
		var now = DateTime.UtcNow;
		if ((now - _perfMemAt).TotalMilliseconds > 500)
		{
			_perfMemAt = now;
			var info = GC.GetGCMemoryInfo();
			_perfHeap = GC.GetTotalMemory(false) / (double)(1 << 20);
			_perfSys = Environment.WorkingSet / (double)(1 << 20);
			_perfGc = GC.CollectionCount(0);
			_perfPause = info.PauseDurations.Length > 0 ? info.PauseDurations[0].TotalMilliseconds : 0;
		}
		int Dp(int value) => c.Dp(value);
		var rows = PerfRows(now);
		rows.Add($"WINDOW: {window.Dx}x{window.Dy}  {RuntimeInformation.OSDescription.Split(' ')[0]}/{RuntimeInformation.OSArchitecture}");
		var size = new PointI(Dp(340), Dp(24 + 8 + rows.Count * 20 + 56));
		_perfPos = new PointI(Math.Clamp(_perfPos.X, 0, Math.Max(0, window.Dx - size.X)), Math.Clamp(_perfPos.Y, 0, Math.Max(0, window.Dy - size.Y)));
		var panel = RectI.From(_perfPos.X, _perfPos.Y, _perfPos.X + size.X, _perfPos.Y + size.Y);
		c.MarkRect("perf.panel", panel);
		Area("perfPanel").Update(c.Frame, panel, PointerCursor.Default);
		c.Fill(panel, new Rgba(8, 12, 18, 252));
		var header = RectI.From(panel.Min.X, panel.Min.Y, panel.Max.X, panel.Min.Y + Dp(24));
		c.Fill(header, new Rgba(28, 76, 116));
		c.Stroke(panel, 1, new Rgba(98, 154, 190));
		var white = new Rgba(255, 255, 255);
		c.TextMid(RectI.From(header.Min.X + Dp(10), header.Min.Y, header.Max.X, header.Max.Y), "Debug", 14, white, TextAlign.Start);
		var drag = Area("perfHeader").Update(c.Frame, header, PointerCursor.Grab);
		if (drag.Started)
		{
			_perfDragging = true;
			_perfGrab = drag.Position;
		}
		if (_perfDragging && drag.Dragging)
			_perfPos += drag.Position - _perfGrab;
		if (drag.Released)
			_perfDragging = false;
		if (c.Button(Bs("perfClose"), RectI.From(header.Max.X - Dp(24), header.Min.Y + Dp(2), header.Max.X - Dp(4), header.Max.Y - Dp(2)), "×", new ButtonOptions { Kind = ButtonKind.Flat }))
			_perfOpen = false;
		var y = header.Max.Y + Dp(4);
		foreach (var row in rows)
		{
			c.TextMid(RectI.From(panel.Min.X + Dp(10), y, panel.Max.X - Dp(4), y + Dp(20)), row, 12, white, TextAlign.Start);
			y += Dp(20);
		}
		var graph = RectI.From(panel.Min.X + Dp(10), y + Dp(6), panel.Max.X - Dp(10), panel.Max.Y - Dp(6));
		c.Fill(graph, new Rgba(0, 0, 0, 160));
		for (var index = 0; index < Math.Min(_perfSamples.Count, graph.Dx); index++)
		{
			var sample = _perfSamples[_perfSamples.Count - 1 - index];
			var cost = sample.Update + sample.Draw;
			var color = cost > 16.7 ? new Rgba(240, 90, 70) : new Rgba(80, 220, 120);
			var height = Math.Clamp((int)(cost / 33.4 * graph.Dy), 1, graph.Dy);
			c.Fill(RectI.From(graph.Max.X - 1 - index, graph.Max.Y - height, graph.Max.X - index, graph.Max.Y), color);
		}
		c.Fill(RectI.From(graph.Min.X, graph.Min.Y + graph.Dy / 2, graph.Max.X, graph.Min.Y + graph.Dy / 2 + 1), new Rgba(255, 255, 255, 80));
	}
}
