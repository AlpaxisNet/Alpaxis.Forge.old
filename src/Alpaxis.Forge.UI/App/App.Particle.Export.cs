using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Particles;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>One picture of a recorded particle effect.</summary>
/// <param name="Rect">The area the picture covers, from its own origin.</param>
/// <param name="Image">The pixels, premultiplied.</param>
public sealed record ParticleFrame(RectI Rect, PixelImage Image);

public sealed partial class ForgeEditor
{
	private static readonly int[] ParticleFrameRates = [24, 30, 60];

	/// <summary>The format chosen in the particle export dialog: 0 WebM, 1 GIF, 2 animated PNG.</summary>
	public int ParticleExportFormat { get; set; }

	/// <summary>The frame rate chosen in the particle export dialog.</summary>
	public int ParticleExportFps { get; set; } = 30;

	/// <summary>Whether the export has the canvas colour behind it instead of transparency.</summary>
	public bool ParticleExportCanvasColor { get; set; }

	/// <summary>Whether the export is cropped to the particles.</summary>
	public bool ParticleExportCrop { get; set; } = true;

	/// <summary>What the particle export dialog says.</summary>
	public string ParticleExportStatus { get; set; } = "";

	/// <summary>Whether a particle export is running.</summary>
	public bool ParticleExportBusy { get; set; }

	/// <summary>Whether the particle export dialog is open.</summary>
	public bool ShowParticleExport { get; set; }

	private void InitParticleExport()
	{
		ParticleExportFormat = 0;
		ParticleExportFps = 30;
		ParticleExportCrop = true;
		ParticleExportStatus = "";
		ParticleExportBusy = false;
		ShowParticleExport = true;
	}

	/// <summary>Draws the export dialog of the particle emulator; the overlay pass calls it while <see cref="ShowParticleExport"/> is set.</summary>
	public void DrawParticleExport(UiContext c, RectI window)
	{
		_particleUi = c;
		var w = c.Dp(390);
		var h = c.Dp(370);
		var r = RectI.From(window.Min.X + (window.Dx - w) / 2, window.Min.Y + (window.Dy - h) / 2, window.Min.X + (window.Dx - w) / 2 + w, window.Min.Y + (window.Dy - h) / 2 + h);
		Area("peExpBlock").Update(c.Frame, window, PointerCursor.Default);
		c.MarkRect("peExpDialog", r);
		c.Fill(r, new Rgba(0x24, 0x24, 0x24));
		c.Stroke(r, 1, new Rgba(0x0a, 0x0a, 0x0a));
		var title = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 39);
		c.Fill(title, new Rgba(0x35, 0x35, 0x35));
		c.Fill(RectI.From(title.Min.X, title.Max.Y - 1, title.Max.X, title.Max.Y), new Rgba(0x11, 0x11, 0x11));
		c.DrawIcon(Icon("file-import", IconWhite), RectI.From(title.Min.X + 12, title.Min.Y + 12, title.Min.X + 28, title.Min.Y + 28));
		c.TextMid(RectI.From(title.Min.X + 36, title.Min.Y, title.Max.X - 10, title.Max.Y), "Export Particle Animation", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var fieldX = r.Min.X + 140;
		var fieldWidth = r.Max.X - 15 - fieldX;
		var y = title.Max.Y + 15;
		string InputField(string id, string def, int width)
		{
			var box = RectI.From(fieldX, y, fieldX + width, y + 24);
			c.Fill(box, new Rgba(0x11, 0x11, 0x11));
			c.Stroke(box, 1, new Rgba(0x40, 0x40, 0x40));
			return c.Input(Input(id), RectI.From(box.Min.X + 5, box.Min.Y, box.Max.X - 4, box.Max.Y), def, "").Text;
		}
		void LabelAt(string text, int ly) => c.Text(RectI.From(r.Min.X + 15, ly, fieldX - 6, ly + 18), text, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		string[] formats = ["WebM video", "Animated GIF", "Animated PNG (smooth alpha)"];
		LabelAt("Format", y + 6);
		DropdownButton(c, "peExpFormat", RectI.From(fieldX, y, r.Max.X - 15, y + 30), formats[ParticleExportFormat], formats, ParticleExportFormat, i => ParticleExportFormat = i);
		y += 39;
		LabelAt("Length (seconds)", y + 3);
		var duration = InputField("peExpDuration", "3", fieldWidth);
		y += 33;
		LabelAt("Frame rate", y + 6);
		string[] fpsNames = ["24 FPS", "30 FPS", "60 FPS"];
		var fpsIndex = ParticleExportFps switch
		{
			24 => 0,
			60 => 2,
			_ => 1,
		};
		DropdownButton(c, "peExpFPS", RectI.From(fieldX, y, r.Max.X - 15, y + 30), fpsNames[fpsIndex], fpsNames, fpsIndex, i => ParticleExportFps = ParticleFrameRates[i]);
		y += 39;
		LabelAt("Width", y + 3);
		var width = InputField("peExpWidth", "800", fieldWidth);
		y += 33;
		LabelAt("Height", y + 3);
		var height = InputField("peExpHeight", "600", fieldWidth);
		y += 33;
		LabelAt("Background", y + 6);
		string[] backgrounds = ["Transparent", "Canvas color"];
		var bgIndex = ParticleExportCanvasColor ? 1 : 0;
		DropdownButton(c, "peExpBg", RectI.From(fieldX, y, r.Max.X - 15, y + 30), backgrounds[bgIndex], backgrounds, bgIndex, i => ParticleExportCanvasColor = i == 1);
		y += 41;
		LabelAt("Frame to particles", y - 2);
		var cropBox = RectI.From(fieldX, y + 2, fieldX + 14, y + 15);
		c.Fill(cropBox, c.Th.InputBg);
		c.Stroke(cropBox, 1, new Rgba(0x55, 0x55, 0x55));
		if (ParticleExportCrop)
			c.CheckMark(cropBox, IconWhite);
		if (Area("peExpCrop").Update(c.Frame, RectI.From(fieldX, y, r.Max.X - 15, y + 20), PointerCursor.Pointer).Clicked)
			ParticleExportCrop = !ParticleExportCrop;
		y += 30;
		if (ParticleExportStatus != "")
			c.Text(RectI.From(r.Min.X + 14, y, r.Max.X - 14, y + 30), ParticleExportStatus, c.Metrics.SmallSize, new Rgba(0x99, 0xaa, 0xdd), TextAlign.Start);
		var footerY = r.Max.Y - 39;
		c.Fill(RectI.From(r.Min.X, footerY - 8, r.Max.X, footerY - 7), new Rgba(0x11, 0x11, 0x11));
		var cancelWidth = c.Dp(57);
		var exportWidth = c.Dp(61);
		var exportX = r.Max.X - 15 - exportWidth;
		var cancelX = exportX - 7 - cancelWidth;
		var cancelRect = RectI.From(cancelX, footerY, cancelX + cancelWidth, footerY + 28);
		var exportRect = RectI.From(exportX, footerY, exportX + exportWidth, footerY + 28);
		c.MarkRect("peExpCancel", cancelRect);
		c.MarkRect("peExpStart", exportRect);
		if (c.Button(Bs("peExpCancel"), cancelRect, "Cancel", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = ParticleExportBusy }) && !ParticleExportBusy)
			ShowParticleExport = false;
		if (c.Button(Bs("peExpStart"), exportRect, "Export", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = ParticleExportBusy }) && !ParticleExportBusy)
			BeginParticleExport(duration, width, height);
	}

	/// <summary>The text masks of every particle type of a configuration that shows text, made before a worker thread needs them.</summary>
	private void PrepareParticleMasks(ParticleConfig cfg)
	{
		foreach (var t in cfg.Particles)
		{
			if (t.Text != "")
				ParticleMask(t);
		}
		foreach (var child in cfg.Emitters)
			PrepareParticleMasks(child);
		if (cfg.Drop is { } drop)
			PrepareParticleMasks(drop);
		if (cfg.DropWater is { } water)
			PrepareParticleMasks(water);
	}

	private void BeginParticleExport(string durationText, string widthText, string heightText)
	{
		if (_particle.System is null)
		{
			ParticleExportStatus = "No particle system loaded.";
			return;
		}
		var okDuration = double.TryParse(durationText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var duration);
		var okWidth = int.TryParse(widthText.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var w);
		var okHeight = int.TryParse(heightText.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var h);
		if (!okDuration || !okWidth || !okHeight || duration <= 0 || w < 32 || h < 32)
		{
			ParticleExportStatus = "Enter valid export values.";
			return;
		}
		duration = Math.Min(duration, 120);
		w = Math.Min(w, 3840);
		h = Math.Min(h, 2160);
		if (ParticleExportFps < 1 || ParticleExportFps > 60)
			ParticleExportFps = 30;
		var cfg = _particle.System.Config.Clone();
		var bg = ParticleExportCanvasColor ? new Rgba(0, 0x64, 0) : default;
		var format = ParticleExportFormat;
		var crop = ParticleExportCrop;
		var fps = ParticleExportFps;
		PrepareParticleMasks(cfg);
		ParticleExportBusy = true;
		ParticleExportStatus = "Rendering frames...";
		var renderer = new ParticleRenderer(Assets, GaniRenderer, MaskIfKnown);
		Fire(async () =>
		{
			try
			{
				var (frames, _, _) = await Task.Run(() => RecordParticles(renderer, cfg, w, h, fps, duration, bg, crop, 0, (done, total) =>
				{
					ParticleExportStatus = "Rendering frame " + Whole(done) + "/" + Whole(total);
					Host.RequestFrame();
				})).ConfigureAwait(true);
				byte[] data;
				string extension;
				switch (format)
				{
					case 1:
						data = await Task.Run(() => EncodeParticleGif(frames, fps)).ConfigureAwait(true);
						extension = "gif";
						break;
					case 2:
						data = await Task.Run(() => EncodeParticleApng(frames, fps)).ConfigureAwait(true);
						extension = "png";
						break;
					default:
						var pngs = await Task.Run(() => frames.Select(frame => ImageCodec.EncodePng(frame.Image)).ToList()).ConfigureAwait(true);
						data = await Host.EncodeVideoAsync("webm", pngs, fps, []).ConfigureAwait(true);
						extension = "webm";
						break;
				}
				var name = "particle-effect." + extension;
				var saved = await Host.SaveFileAsync(name, data).ConfigureAwait(true);
				if (saved is null)
				{
					ParticleExportStatus = "file dialog cancelled";
				}
				else
				{
					ParticleExportStatus = "Saved " + name;
					ShowParticleExport = false;
				}
			}
			catch (Exception failure) when (failure is InvalidOperationException or IOException or UnauthorizedAccessException)
			{
				ParticleExportStatus = failure.Message;
			}
			finally
			{
				ParticleExportBusy = false;
				Host.RequestFrame();
			}
		});
	}

	private PixelImage? MaskIfKnown(ParticleTemplate t) => _particleMasks.TryGetValue(t.Font + "|" + t.Style + "|" + t.Text, out var mask) ? mask : null;

	/// <summary>Runs an effect with its emitter in the middle of the stage and returns the frames, the stage area they show and the most particles alive at once.</summary>
	/// <param name="renderer">Paints the particles.</param>
	/// <param name="cfg">The effect.</param>
	/// <param name="w">The width of the stage.</param>
	/// <param name="h">The height of the stage.</param>
	/// <param name="fps">The frames per second.</param>
	/// <param name="duration">The length in seconds.</param>
	/// <param name="bg">The colour behind the effect; transparent for none.</param>
	/// <param name="crop">Whether to cut the frames down to the area the particles reach.</param>
	/// <param name="budget">The most bytes the frames may take; 0 for no limit.</param>
	/// <param name="progress">Told how many frames are done of how many.</param>
	public static (List<ParticleFrame> Frames, RectI Box, int Peak) RecordParticles(ParticleRenderer renderer, ParticleConfig cfg, int w, int h, int fps, double duration, Rgba bg, bool crop, int budget, Action<int, int>? progress)
	{
		var count = Math.Max(1, (int)Math.Round(duration * fps, MidpointRounding.AwayFromZero));
		var sys = new ParticleSystem(cfg, 0, 0) { ScreenW = w, ScreenH = h };
		var full = new byte[w * h * 4];
		var shots = new (RectI Rect, byte[] Pixels)?[count];
		var union = default(RectI);
		long peak = 0, held = 0;
		for (var i = 0; i < count; i++)
		{
			sys.Step(1.0 / fps);
			Array.Clear(full);
			renderer.Draw(full, w, h, sys, w / 2.0, h / 2.0, 1);
			peak = Math.Max(peak, sys.Count);
			var bounds = AlphaBounds(full, w, h);
			if (!bounds.IsEmpty)
			{
				var pixels = new byte[bounds.Dx * bounds.Dy * 4];
				for (var row = 0; row < bounds.Dy; row++)
					Buffer.BlockCopy(full, ((bounds.Min.Y + row) * w + bounds.Min.X) * 4, pixels, row * bounds.Dx * 4, bounds.Dx * 4);
				shots[i] = (bounds, pixels);
				union = union.IsEmpty ? bounds : union.Union(bounds);
				held += pixels.Length;
			}
			if (budget > 0 && held > budget)
				throw new InvalidOperationException("After " + Whole(i + 1) + " of " + Whole(count) + " frames the effect already fills " + (held / 1000000).ToString(CultureInfo.InvariantCulture) + " MB; lower seconds, fps or the size.");
			if (progress is not null && (i % 4 == 0 || i == count - 1))
				progress(i + 1, count);
		}
		var box = RectI.From(0, 0, w, h);
		if (crop && !union.IsEmpty)
			box = union.Inset(-8).Intersect(box);
		if (budget > 0 && (long)count * box.Dx * box.Dy * 4 > budget)
			throw new InvalidOperationException(Whole(count) + " frames of " + Whole(box.Dx) + "x" + Whole(box.Dy) + " is too much to hold in memory; lower seconds, fps or the size.");
		var frames = new List<ParticleFrame>(count);
		foreach (var shot in shots)
		{
			var dst = new byte[box.Dx * box.Dy * 4];
			if (bg.A != 0)
			{
				for (var i = 0; i < dst.Length; i += 4)
				{
					dst[i] = bg.R;
					dst[i + 1] = bg.G;
					dst[i + 2] = bg.B;
					dst[i + 3] = bg.A;
				}
			}
			if (shot is { } part)
				PaintOver(dst, box, part.Rect, part.Pixels);
			frames.Add(new ParticleFrame(RectI.From(0, 0, box.Dx, box.Dy), new PixelImage(box.Dx, box.Dy, dst, true)));
		}
		return (frames, box, (int)peak);
	}

	/// <summary>Paints a premultiplied picture over the frame at its place on the stage.</summary>
	private static void PaintOver(byte[] dst, RectI box, RectI at, byte[] source)
	{
		var area = at.Intersect(box);
		for (var y = area.Min.Y; y < area.Max.Y; y++)
		{
			for (var x = area.Min.X; x < area.Max.X; x++)
			{
				var s = ((y - at.Min.Y) * at.Dx + (x - at.Min.X)) * 4;
				var d = ((y - box.Min.Y) * box.Dx + (x - box.Min.X)) * 4;
				var inverse = 0xffffu - source[s + 3] * 0x101u;
				for (var k = 0; k < 4; k++)
					dst[d + k] = (byte)(((dst[d + k] * 0x101u * inverse / 0xffff) + source[s + k] * 0x101u) >> 8);
			}
		}
	}

	/// <summary>The smallest area holding every pixel that is more than faintly visible.</summary>
	private static RectI AlphaBounds(byte[] pixels, int w, int h)
	{
		int minX = w, minY = h, maxX = -1, maxY = -1;
		for (var y = 0; y < h; y++)
		{
			for (var x = 0; x < w; x++)
			{
				if (pixels[(y * w + x) * 4 + 3] <= 8)
					continue;
				minX = Math.Min(minX, x);
				maxX = Math.Max(maxX, x);
				minY = Math.Min(minY, y);
				maxY = Math.Max(maxY, y);
			}
		}
		return maxX < minX || maxY < minY ? default : RectI.From(minX, minY, maxX + 1, maxY + 1);
	}

	private static byte[] EncodeParticleGif(List<ParticleFrame> frames, int fps)
	{
		var delay = Math.Max(2, 100 / Math.Max(1, fps)) * 10;
		return GaniExporter.EncodeGif([.. frames.Select(frame => frame.Image)], [.. frames.Select(_ => delay)], true);
	}

	private static uint[]? crcTable;

	private static uint Crc32(ReadOnlySpan<byte> data)
	{
		if (crcTable is null)
		{
			var table = new uint[256];
			for (uint n = 0; n < 256; n++)
			{
				var value = n;
				for (var k = 0; k < 8; k++)
					value = (value & 1) != 0 ? 0xedb88320 ^ (value >> 1) : value >> 1;
				table[n] = value;
			}
			crcTable = table;
		}
		var crc = 0xffffffffu;
		foreach (var b in data)
			crc = crcTable[(crc ^ b) & 0xff] ^ (crc >> 8);
		return ~crc;
	}

	private static byte[] PngChunk(string type, byte[] data)
	{
		var chunk = new byte[12 + data.Length];
		Be32(data.Length).CopyTo(chunk, 0);
		System.Text.Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
		data.CopyTo(chunk, 8);
		Be32((int)Crc32(chunk.AsSpan(4, 4 + data.Length))).CopyTo(chunk, 8 + data.Length);
		return chunk;
	}

	private static byte[] Be16(int value) => [(byte)(value >> 8), (byte)value];

	private static byte[] Be32(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

	private static byte[] EncodeParticleApng(List<ParticleFrame> frames, int fps)
	{
		if (frames.Count == 0)
			throw new InvalidOperationException("no frames");
		int w = frames[0].Image.Width, h = frames[0].Image.Height;
		using var output = new MemoryStream();
		output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
		output.Write(PngChunk("IHDR", [.. Be32(w), .. Be32(h), 8, 6, 0, 0, 0]));
		output.Write(PngChunk("acTL", [.. Be32(frames.Count), .. Be32(0)]));
		var seq = 0;
		for (var i = 0; i < frames.Count; i++)
		{
			var image = frames[i].Image;
			output.Write(PngChunk("fcTL", [.. Be32(seq), .. Be32(w), .. Be32(h), .. Be32(0), .. Be32(0), .. Be16(Math.Max(1, 1000 / fps)), .. Be16(1000), 0, 0]));
			seq++;
			var raw = new byte[h * (w * 4 + 1)];
			for (var y = 0; y < h; y++)
			{
				var row = y * (w * 4 + 1);
				for (var x = 0; x < w; x++)
				{
					var at = (y * w + x) * 4;
					var a = image.Pixels[at + 3];
					if (a == 0)
						continue;
					raw[row + 1 + x * 4] = (byte)(image.Pixels[at] * 255u / a);
					raw[row + 2 + x * 4] = (byte)(image.Pixels[at + 1] * 255u / a);
					raw[row + 3 + x * 4] = (byte)(image.Pixels[at + 2] * 255u / a);
					raw[row + 4 + x * 4] = a;
				}
			}
			using var z = new MemoryStream();
			using (var zip = new ZLibStream(z, CompressionLevel.Optimal, true))
				zip.Write(raw);
			if (i == 0)
			{
				output.Write(PngChunk("IDAT", z.ToArray()));
			}
			else
			{
				output.Write(PngChunk("fdAT", [.. Be32(seq), .. z.ToArray()]));
				seq++;
			}
		}
		output.Write(PngChunk("IEND", []));
		return output.ToArray();
	}
}
