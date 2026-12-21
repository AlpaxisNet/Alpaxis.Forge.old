using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string MotionPreview = "forge-motion-preview.png";
	private static readonly Rgba MotionBone = new(0xff, 0xd0, 0x40);
	private static readonly Rgba MotionJoint = new(0x40, 0xc0, 0xff);

	private PixelImage? _motionImage;
	private (double X, double Y)[] _motionJoints = [];
	private string _motionName = "";
	private string _motionVideo = "";
	private double _motionLength;
	private IReadOnlyList<PosePoint[]> _motionPoses = [];
	private List<MotionPicture> _motionPictures = [];
	private MotionPicture? _motionShown;
	private PixelImage? _motionShot;
	private MotionRig? _motionRig;
	private Animation? _motionAnimation;
	private MotionOptions _motionOptions = new(true, false, true);
	private string _motionStatus = "";
	private bool _motionBusy;
	private int _motionDrag = -1;

	/// <summary>Whether the motion import dialog is shown.</summary>
	public bool ShowMotion { get; set; }

	private void OpenMotion()
	{
		_motionStatus = "";
		ShowMotion = true;
	}

	/// <summary>The motion import dialog: a character picture with its joints, a video of a person, and the animation made from both.</summary>
	public void DrawMotion(UiContext c, RectI window)
	{
		if (Host is not IMotionHost host)
			return;
		var w = Math.Min(c.Dp(980), window.Dx - 20);
		var h = Math.Min(c.Dp(560), window.Dy - 20);
		var r = RectI.From(window.Min.X + (window.Dx - w) / 2, window.Min.Y + (window.Dy - h) / 2, window.Min.X + (window.Dx + w) / 2, window.Min.Y + (window.Dy + h) / 2);
		c.MarkRect("motionDialog", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.Border);
		var title = Rc(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 34);
		c.Fill(title, c.Th.DialogTitle);
		DialogHeading(c, title, "file-import", "Import Motion", c.Metrics.BodySize);
		var column = (r.Dx - c.Dp(24)) / 3;
		var middle = r.Min.X + c.Dp(12) + column;
		var third = middle + column;
		var panes = r.Max.Y - c.Dp(150);
		var top = title.Max.Y + c.Dp(48);
		var dialog = new ButtonOptions { Kind = ButtonKind.Dialog };
		var imageButton = RectI.From(r.Min.X + c.Dp(12), title.Max.Y + c.Dp(10), r.Min.X + c.Dp(142), title.Max.Y + c.Dp(40));
		var videoButton = RectI.From(middle + c.Dp(6), imageButton.Min.Y, middle + c.Dp(136), imageButton.Max.Y);
		if (c.Button(Bs("motionImage"), imageButton, "Choose Image", dialog) && !_motionBusy)
			Fire(() => MotionImageAsync(host));
		if (c.Button(Bs("motionVideo"), videoButton, "Choose Video", dialog) && !_motionBusy)
			Fire(() => MotionVideoAsync(host));
		c.TextMid(RectI.From(imageButton.Max.X + c.Dp(8), imageButton.Min.Y, middle - c.Dp(6), imageButton.Max.Y), Ellipsis(_motionName, 20), c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		c.TextMid(RectI.From(videoButton.Max.X + c.Dp(8), videoButton.Min.Y, third - c.Dp(6), videoButton.Max.Y), _motionVideo == "" ? "" : Ellipsis(GoPath.Base(_motionVideo), 14) + " (" + _motionLength.ToString("0.0", CultureInfo.InvariantCulture) + " s)", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		DrawMotionJoints(c, RectI.From(r.Min.X + c.Dp(12), top, middle - c.Dp(6), panes));
		DrawMotionVideo(c, RectI.From(middle + c.Dp(6), top, third - c.Dp(6), panes));
		c.TextMid(RectI.From(third + c.Dp(6), imageButton.Min.Y, r.Max.X - c.Dp(12), imageButton.Max.Y), "Preview", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		DrawMotionResult(c, RectI.From(third + c.Dp(6), top, r.Max.X - c.Dp(12), panes));
		var row = panes + c.Dp(10);
		var x = r.Min.X + c.Dp(12);
		void Seconds(string id, string label)
		{
			c.TextMid(RectI.From(x, row, x + c.Dp(66), row + c.Dp(26)), label, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
			var box = RectI.From(x + c.Dp(66), row, x + c.Dp(122), row + c.Dp(26));
			c.MarkRect(id, box);
			_ = c.Input(Input(id), box, "", "");
			x = box.Max.X + c.Dp(14);
		}
		Seconds("motionStart", "Start (s):");
		Seconds("motionSpan", "Length (s):");
		if (c.Button(Bs("motionRead"), RectI.From(x, row - 2, x + c.Dp(120), row + c.Dp(28)), "Read Motion", dialog) && !_motionBusy && _motionVideo != "")
			Fire(() => MotionReadAsync(host));
		row += c.Dp(34);
		x = r.Min.X + c.Dp(12);
		bool Check(string id, string label, int width, bool value)
		{
			var changed = c.Checkbox(Bs(id), RectI.From(x, row, x + c.Dp(width), row + c.Dp(24)), label, value);
			x += c.Dp(width + 10);
			return changed;
		}
		var options = new MotionOptions(Check("motionMove", "Move the body", 130, _motionOptions.MoveBody), Check("motionMirror", "Mirror for left", 130, _motionOptions.Mirror), Check("motionLoop", "Loop", 80, _motionOptions.Loop));
		if (options != _motionOptions)
		{
			_motionOptions = options;
			BuildMotion();
		}
		c.TextMid(RectI.From(r.Min.X + c.Dp(12), row + c.Dp(26), r.Max.X - c.Dp(12), row + c.Dp(50)), _motionStatus, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		var footer = r.Max.Y - c.Dp(42);
		if (c.Button(Bs("motionCreate"), RectI.From(r.Max.X - c.Dp(202), footer, r.Max.X - c.Dp(112), footer + c.Dp(30)), "Create", dialog) && !_motionBusy)
			Fire(MotionCreateAsync);
		if (c.Button(Bs("motionCancel"), RectI.From(r.Max.X - c.Dp(102), footer, r.Max.X - c.Dp(12), footer + c.Dp(30)), "Close", dialog))
			ShowMotion = false;
	}

	private void DrawMotionJoints(UiContext c, RectI pane)
	{
		c.Checkerboard(pane, c.Th.PanelDark, c.Th.PanelHeader, c.Dp(8));
		c.Stroke(pane, 1, c.Th.Border);
		c.MarkRect("motionJoints", pane);
		var info = Area("motionJoints").Update(c.Frame, pane, _motionImage is null ? PointerCursor.Default : PointerCursor.Pointer);
		if (_motionImage is not { } image)
		{
			MotionHint(c, pane, "Choose the image to animate");
			return;
		}
		var scale = Math.Min((pane.Dx - 24.0) / image.Width, (pane.Dy - 24.0) / image.Height);
		scale = scale >= 1 ? Math.Floor(scale) : scale;
		var (left, top) = ((pane.Dx - image.Width * scale) / 2, (pane.Dy - image.Height * scale) / 2);
		(double X, double Y) Spot((double X, double Y) joint) => (pane.Min.X + left + joint.X * scale, pane.Min.Y + top + joint.Y * scale);
		(double X, double Y) mouse = ((info.Position.X - left) / scale, (info.Position.Y - top) / scale);
		var near = Enumerable.Range(0, _motionJoints.Length).MinBy(joint => Math.Pow(_motionJoints[joint].X - mouse.X, 2) + Math.Pow(_motionJoints[joint].Y - mouse.Y, 2));
		if (info.Started && !_motionBusy)
			_motionDrag = near;
		if (_motionDrag >= 0 && (info.Dragging || info.Released))
			_motionJoints[_motionDrag] = (Math.Clamp(mouse.X, 0, image.Width), Math.Clamp(mouse.Y, 0, image.Height));
		if (_motionDrag >= 0 && !info.Pressed)
		{
			_motionDrag = -1;
			_motionRig = null;
			BuildMotion();
		}
		c.WithClip(pane, () =>
		{
			c.DrawImage(image, RectI.From((int)Spot((0, 0)).X, (int)Spot((0, 0)).Y, (int)Spot((image.Width, image.Height)).X, (int)Spot((image.Width, image.Height)).Y), true);
			(double X, double Y) Between(int first, int second) => Spot(((_motionJoints[first].X + _motionJoints[second].X) / 2, (_motionJoints[first].Y + _motionJoints[second].Y) / 2));
			void Bone((double X, double Y) from, (double X, double Y) to) => c.Painter.StrokePolyline([from, to], 2, MotionBone);
			foreach (var (from, to) in MotionRig.Bones)
				Bone(Spot(_motionJoints[from]), Spot(_motionJoints[to]));
			Bone(Spot(_motionJoints[1]), Spot(_motionJoints[2]));
			Bone(Spot(_motionJoints[7]), Spot(_motionJoints[8]));
			Bone(Between(1, 2), Between(7, 8));
			Bone(Between(1, 2), Spot(_motionJoints[0]));
			var active = _motionDrag >= 0 ? _motionDrag : info.Hover ? near : -1;
			for (var joint = 0; joint < _motionJoints.Length; joint++)
			{
				var (x, y) = Spot(_motionJoints[joint]);
				var size = c.Dp(joint == active ? 6 : 4);
				c.FillEllipse(RectI.From((int)x - size, (int)y - size, (int)x + size, (int)y + size), MotionJoint);
			}
			if (active >= 0)
				c.Text(RectI.From(pane.Min.X + 6, pane.Max.Y - c.Dp(20), pane.Max.X - 6, pane.Max.Y), MotionRig.JointNames[active], c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		});
	}

	private static void MotionHint(UiContext c, RectI pane, string text) => c.TextMid(pane, text, c.Metrics.SmallSize, c.Th.Text, TextAlign.Center);

	/// <summary>The video with the points found on the person, playing once it is read and following the reader until then.</summary>
	private void DrawMotionVideo(UiContext c, RectI pane)
	{
		c.Checkerboard(pane, c.Th.PanelDark, c.Th.PanelHeader, c.Dp(8));
		c.Stroke(pane, 1, c.Th.Border);
		c.MarkRect("motionVideoPane", pane);
		if (_motionPictures.Count == 0)
		{
			MotionHint(c, pane, _motionBusy && _motionVideo != "" ? "Reading the video..." : "Choose a video of a person");
			return;
		}
		var picture = _motionPictures[_motionBusy ? ^1 : (int)(c.Frame.Now.Ticks / TimeSpan.TicksPerMillisecond / (MotionRig.FrameMilliseconds * 2) % _motionPictures.Count)];
		if (_motionShot is null || picture != _motionShown)
		{
			var pixels = new byte[picture.Side * picture.Side * 4];
			for (var index = 0; index < picture.Side * picture.Side; index++)
				(pixels[index * 4], pixels[index * 4 + 1], pixels[index * 4 + 2], pixels[index * 4 + 3]) = (picture.Rgb[index * 3], picture.Rgb[index * 3 + 1], picture.Rgb[index * 3 + 2], 255);
			(_motionShown, _motionShot) = (picture, new PixelImage(picture.Side, picture.Side, pixels, true));
		}
		var size = Math.Min(pane.Dx, pane.Dy) - 2;
		var (left, top) = (pane.Min.X + (pane.Dx - size) / 2, pane.Min.Y + (pane.Dy - size) / 2);
		var scale = (double)size / picture.Side;
		(double X, double Y) Spot(PosePoint point) => (left + point.X * scale, top + point.Y * scale);
		c.WithClip(pane, () =>
		{
			c.DrawImage(_motionShot, RectI.From(left, top, left + size, top + size), false);
			foreach (var (from, to) in new[] { (5, 7), (7, 9), (6, 8), (8, 10), (5, 6), (11, 12), (5, 11), (6, 12), (11, 13), (13, 15), (12, 14), (14, 16) })
				if (picture.Pose[from].Score >= MotionRig.Sure && picture.Pose[to].Score >= MotionRig.Sure)
					c.Painter.StrokePolyline([Spot(picture.Pose[from]), Spot(picture.Pose[to])], 2, MotionBone);
			foreach (var point in picture.Pose.Where(point => point.Score >= MotionRig.Sure))
				c.FillEllipse(RectI.From((int)Spot(point).X - c.Dp(3), (int)Spot(point).Y - c.Dp(3), (int)Spot(point).X + c.Dp(3), (int)Spot(point).Y + c.Dp(3)), MotionJoint);
		});
		c.Invalidate();
	}

	private void DrawMotionResult(UiContext c, RectI pane)
	{
		c.Checkerboard(pane, c.Th.PanelDark, c.Th.PanelHeader, c.Dp(8));
		c.Stroke(pane, 1, c.Th.Border);
		c.MarkRect("motionResult", pane);
		if (_motionAnimation is not { Frames.Count: > 0 } animation || _motionImage is not { } image)
		{
			MotionHint(c, pane, _motionImage is null ? "Needs an image" : "Needs a video");
			return;
		}
		var frame = animation.FrameAt((int)(c.Frame.Now.Ticks / TimeSpan.TicksPerMillisecond % animation.TotalDuration()));
		var (picture, box) = GaniRenderer.RenderFrame(animation, frame, 2, 1);
		var scale = Math.Max(0.1, Math.Min(pane.Dx / (image.Width * 1.8), pane.Dy / (image.Height * 1.5)));
		scale = scale >= 1 ? Math.Floor(scale) : scale;
		var (left, top) = ((int)((pane.Min.X + pane.Max.X) / 2 + (box.Min.X - 24) * scale), (int)(pane.Max.Y - pane.Dy / 6 + (box.Min.Y - 48) * scale));
		c.WithClip(pane, () => c.DrawImage(picture, RectI.From(left, top, left + (int)(box.Dx * scale), top + (int)(box.Dy * scale)), true));
		c.Invalidate();
	}

	private void BuildMotion()
	{
		_motionAnimation = null;
		if (_motionImage is not { } image)
			return;
		try
		{
			if (_motionRig is null)
			{
				_motionRig = new MotionRig(image, _motionJoints);
				Assets.SetCustomImage(MotionPreview, ImageCodec.EncodePng(_motionRig.Sheet));
			}
			if (_motionPoses.Count > 0)
			{
				_motionAnimation = _motionRig.Animate(_motionPoses, MotionPreview, _motionOptions);
				_motionStatus = "Press Create to save the animation and its image.";
			}
		}
		catch (InvalidOperationException failure)
		{
			_motionStatus = failure.Message;
		}
	}

	private async Task MotionWorkAsync(Func<Task> work)
	{
		_motionBusy = true;
		try
		{
			await work().ConfigureAwait(true);
		}
		catch (Exception failure) when (failure is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
		{
			_motionStatus = failure.Message;
		}
		finally
		{
			_motionBusy = false;
			Host.RequestFrame();
		}
	}

	private Progress<T> MotionProgress<T>(Func<T, string> text) => new(value =>
	{
		if (!_motionBusy)
			return;
		_motionStatus = text(value);
		Host.RequestFrame();
	});

	private async Task MotionImageAsync(IMotionHost host)
	{
		if (await Host.PickFileAsync(".png", ".gif", ".jpg", ".jpeg", ".bmp").ConfigureAwait(true) is not { } file)
			return;
		if (ImageCodec.Decode(file.Content) is not { } decoded)
		{
			_motionStatus = "This file is not an image that can be read.";
			return;
		}
		var image = MotionRig.Cutout(decoded);
		_motionImage = image;
		_motionName = file.Name;
		_motionRig = null;
		_motionJoints = MotionRig.Place(image, []);
		BuildMotion();
		await MotionWorkAsync(async () =>
		{
			await host.PrepareMotionAsync(MotionProgress<string>(text => text)).ConfigureAwait(true);
			_motionJoints = MotionRig.Place(image, await host.FindPoseAsync(image).ConfigureAwait(true));
			_motionRig = null;
			_motionStatus = "Drag the joints to where they belong.";
			BuildMotion();
		}).ConfigureAwait(true);
	}

	private async Task MotionVideoAsync(IMotionHost host)
	{
		if (await host.PickVideoAsync().ConfigureAwait(true) is not { Length: > 0 } path)
			return;
		await MotionWorkAsync(async () =>
		{
			await host.PrepareMotionAsync(MotionProgress<string>(text => text)).ConfigureAwait(true);
			_motionLength = await host.VideoLengthAsync(path).ConfigureAwait(true);
			_motionVideo = path;
			_motionPoses = [];
			_motionPictures = [];
			_motionAnimation = null;
			Input("motionStart").SetText("0");
			Input("motionSpan").SetText(Math.Min(5, _motionLength).ToString("0.##", CultureInfo.InvariantCulture));
		}).ConfigureAwait(true);
		if (_motionVideo == path)
			await MotionReadAsync(host).ConfigureAwait(true);
	}

	private Task MotionReadAsync(IMotionHost host) => MotionWorkAsync(async () =>
	{
		double Seconds(string id) => double.TryParse(Input(id).Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : -1;
		var (start, length) = (Seconds("motionStart"), Seconds("motionSpan"));
		if (start < 0 || length <= 0)
			throw new InvalidOperationException("Enter the start and the length in seconds.");
		var pictures = _motionPictures = [];
		var count = 0;
		_motionPoses = await host.ReadMotionAsync(_motionVideo, start, length, 1000 / MotionRig.FrameMilliseconds, new Progress<MotionPicture>(picture =>
		{
			if (count++ % 2 == 0)
				pictures.Add(picture);
			if (_motionBusy)
				_motionStatus = "Reading the motion... " + (int)(picture.Done * 100) + "%";
			Host.RequestFrame();
		})).ConfigureAwait(true);
		_motionStatus = _motionImage is null ? "Now choose the image to animate." : "";
		BuildMotion();
	});

	private Task MotionCreateAsync() => MotionWorkAsync(async () =>
	{
		if (_motionRig is not { } rig || _motionPoses.Count == 0)
			throw new InvalidOperationException("Choose an image and a video first.");
		static string Stem(string file) => GoPath.Base(file)[..^GoPath.Ext(file).Length];
		var name = Stem(_motionName) + "_motion";
		var (poses, options) = (_motionPoses, _motionOptions);
		if (await Host.SaveFileAsync(name + ".gani", rig.Animate(poses, name + "_parts.png", options).Encode()).ConfigureAwait(true) is not { } saved)
			return;
		var sheet = Stem(saved.Name) + "_parts.png";
		var data = rig.Animate(poses, sheet, options).Encode();
		var picture = ImageCodec.EncodePng(rig.Sheet);
		if (saved.Path != "")
		{
			await Storage.WriteAsync(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(saved.Path) ?? "", sheet), picture).ConfigureAwait(true);
			await Storage.WriteAsync(saved.Path, data).ConfigureAwait(true);
		}
		Assets.SetCustomImage(sheet, picture);
		if (Docs.FindIndex(doc => doc.GaniPath == saved.Path && saved.Path != "") is >= 0 and var open)
			Docs.RemoveAt(open);
		OpenGani(saved.Name, data, saved.Path);
		ShowMotion = false;
		Status = "Created " + saved.Name + " and " + sheet;
	});
}
