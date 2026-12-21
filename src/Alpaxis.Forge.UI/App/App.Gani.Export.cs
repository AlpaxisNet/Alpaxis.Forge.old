using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly int[] GaniScales = [1, 2, 4, 8];
	private static readonly int[] GaniPads = [0, 4, 8, 16];

	/// <summary>The format chosen in the export dialog: 0 GIF, 1 MP4, 2 WebM.</summary>
	public int ExportFormat { get; set; }

	/// <summary>The scale chosen, as an index.</summary>
	public int ExportScale { get; set; } = 1;

	/// <summary>The padding chosen, as an index.</summary>
	public int ExportPad { get; set; } = 1;

	/// <summary>The direction chosen: -1 for the one being edited.</summary>
	public int ExportDir { get; set; } = -1;

	/// <summary>The background chosen, as an index.</summary>
	public int ExportBackground { get; set; }

	/// <summary>Whether the GIF loops.</summary>
	public bool ExportLoop { get; set; } = true;

	/// <summary>Whether the export is cropped to the visible pixels.</summary>
	public bool ExportCrop { get; set; } = true;

	/// <summary>What the dialog says about the export.</summary>
	public string ExportStatus { get; set; } = "";

	/// <summary>Whether an export is running.</summary>
	public bool ExportBusy { get; set; }

	private void OpenGaniExport()
	{
		ExportFormat = 0;
		ExportScale = 1;
		ExportPad = 1;
		ExportDir = -1;
		ExportBackground = 0;
		ExportLoop = true;
		ExportCrop = true;
		ExportStatus = "";
		ExportBusy = false;
		ShowGaniExport = true;
	}

	/// <summary>Draws the animation export dialog; the overlay pass calls it while <see cref="ShowGaniExport"/> is set.</summary>
	public void DrawGaniExport(UiContext c, RectI window)
	{
		var w = c.Dp(340);
		var rowHeight = c.Dp(30);
		var h = c.Dp(384);
		var r = Rc(window.Min.X + (window.Dx - w) / 2, window.Min.Y + (window.Dy - h) / 2, window.Min.X + (window.Dx - w) / 2 + w, window.Min.Y + (window.Dy - h) / 2 + h);
		c.MarkRect("geDialog", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.Border);
		var title = Rc(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 40);
		c.Fill(title, c.Th.DialogTitle);
		c.DrawIcon(Icon("file-import", IconWhite), Rc(title.Min.X + 12, title.Min.Y + 12, title.Min.X + 28, title.Min.Y + 28));
		c.TextMid(Rc(title.Min.X + 36, title.Min.Y, title.Max.X - 10, title.Max.Y), "Export Animation", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var x0 = r.Min.X + 22;
		var lx1 = r.Min.X + 120;
		var x1 = r.Max.X - 22;
		var y = title.Max.Y + 12;
		void Row(string label) => c.Text(Rc(x0, y + 6, lx1 - 4, y + 24), label, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		void SelectRow(string id, string[] values, int selected, Action<int> pick)
		{
			DropdownButton(c, id, Rc(lx1, y, x1, y + rowHeight), values[selected], values, selected, pick);
			y += rowHeight + 10;
		}
		Row("Format:");
		SelectRow("geFormat", ["GIF (animated)", "MP4 (H.264)", "WebM (VP8/VP9)"], ExportFormat, i => ExportFormat = i);
		Row("Scale:");
		SelectRow("geScale", ["1x (native)", "2x", "4x", "8x"], ExportScale, i => ExportScale = i);
		Row("Direction:");
		SelectRow("geDir", ["Current", "Up", "Left", "Down", "Right"], ExportDir is >= 0 and <= 3 ? ExportDir + 1 : 0, i => ExportDir = i - 1);
		Row("Padding:");
		SelectRow("gePad", ["None", "4px", "8px", "16px"], ExportPad, i => ExportPad = i);
		Row("Background:");
		SelectRow("geBg", ["Transparent", "Canvas background", "Black", "White"], ExportBackground, i => ExportBackground = i);
		void Check(string id, string label, bool value, Action<bool> set)
		{
			var box = Rc(x0, y, x0 + 16, y + 16);
			c.Fill(box, c.Th.InputBg);
			c.Stroke(box, 1, c.Th.BorderLight);
			if (value)
				c.CheckMark(box, IconWhite);
			c.MarkRect(id, Rc(x0, y, x1, y + 18));
			if (Area(id).Update(c.Frame, Rc(x0, y, x1, y + 18), PointerCursor.Pointer).Clicked)
				set(!value);
			c.Text(Rc(x0 + 22, y, x1, y + 18), label, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
			y += 28;
		}
		Check("geCrop", "Crop to visible pixels", ExportCrop, v => ExportCrop = v);
		Check("geLoop", "Loop (GIF only)", ExportLoop, v => ExportLoop = v);
		y += 2;
		if (ExportStatus != "")
			c.Text(Rc(x0, y, x1, y + 34), ExportStatus, c.Metrics.SmallSize, new Rgba(0xff, 0x88, 0x88), TextAlign.Start);
		var cancelWidth = c.Dp(80);
		var exportWidth = c.Dp(84);
		var gap = c.Dp(10);
		var footerY = r.Max.Y - c.Dp(44);
		var cx = r.Min.X + (r.Dx - (cancelWidth + gap + exportWidth)) / 2;
		var cancel = Rc(cx, footerY, cx + cancelWidth, footerY + 30);
		var export = Rc(cx + cancelWidth + gap, footerY, cx + cancelWidth + gap + exportWidth, footerY + 30);
		c.MarkRect("geCancel", cancel);
		c.MarkRect("geExport", export);
		if (c.Button(Bs("geCancel"), cancel, "Cancel", new ButtonOptions { Kind = ButtonKind.Dialog }) && !ExportBusy)
			ShowGaniExport = false;
		if (c.Button(Bs("geExport"), export, "Export", new ButtonOptions { Kind = ButtonKind.Dialog }) && !ExportBusy)
			BeginGaniExport();
	}

	private void BeginGaniExport()
	{
		var (animation, view, doc) = ActiveGani();
		if (animation is null || view is null || doc is null)
			return;
		var format = ExportFormat;
		var scale = GaniScales[Clamp(ExportScale, 0, GaniScales.Length - 1)];
		var pad = GaniPads[Clamp(ExportPad, 0, GaniPads.Length - 1)];
		var dir = view.Dir;
		if (ExportDir is >= 0 and <= 3)
			dir = ExportDir;
		var background = ExportBackground switch
		{
			1 => new Rgba(0, 0x64, 0),
			2 => new Rgba(0, 0, 0),
			3 => new Rgba(255, 255, 255),
			_ => new Rgba(0, 0, 0, 0),
		};
		var crop = ExportCrop;
		var loop = ExportLoop;
		var name = GoPath.Base(doc.Title).TrimStart('*');
		var extension = GoPath.Ext(name);
		name = extension == "" ? name : name[..^extension.Length];
		if (name == "")
			name = "animation";
		var clone = animation.Clone();
		ExportBusy = true;
		ExportStatus = "Rendering frames...";
		Fire(async () =>
		{
			try
			{
				var renderer = GaniRenderer;
				var (frames, delays) = await Task.Run(() => GaniExporter.RenderFrames(renderer, clone, dir, scale, pad, background, crop)).ConfigureAwait(true);
				byte[] data;
				string fileExtension;
				if (format == 0)
				{
					data = await Task.Run(() => GaniExporter.EncodeGif(frames, delays, loop)).ConfigureAwait(true);
					fileExtension = "gif";
				}
				else
				{
					var still = new List<byte[]>();
					for (var i = 0; i < frames.Count; i++)
					{
						var png = ImageCodec.EncodePng(frames[i]);
						for (var n = 0; n < Math.Max(1, (delays[i] + 25) / 50); n++)
							still.Add(png);
					}
					var sounds = format == 1 ? GaniSoundClips(clone) : [];
					fileExtension = format == 1 ? "mp4" : "webm";
					data = await Host.EncodeVideoAsync(fileExtension, still, 20, sounds).ConfigureAwait(true);
				}
				var filename = name + "." + fileExtension;
				var saved = await Host.SaveFileAsync(filename, data).ConfigureAwait(true);
				ExportStatus = saved is null ? "" : "Exported " + saved.Name;
			}
			catch (Exception failure) when (failure is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
			{
				ExportStatus = failure.Message;
			}
			finally
			{
				ExportBusy = false;
				Host.RequestFrame();
			}
		});
	}

	/// <summary>Lists the sound files of an animation that can be found, with their start times.</summary>
	private List<VideoSound> GaniSoundClips(Animation animation)
	{
		var clips = new List<VideoSound>();
		var at = 0;
		var found = new Dictionary<string, byte[]?>();
		foreach (var frame in animation.Frames)
		{
			foreach (var sound in frame.Sounds)
			{
				if (!found.TryGetValue(sound.FileName, out var data))
					found[sound.FileName] = data = Assets.Read("sounds/" + sound.FileName) ?? Assets.ReadWorkspace(sound.FileName);
				if (data is not null)
					clips.Add(new VideoSound(data, GoPath.Ext(sound.FileName), at));
			}
			at += frame.Duration;
		}
		return clips;
	}
}
