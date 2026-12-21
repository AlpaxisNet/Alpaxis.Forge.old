using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.UI.App;
using Microsoft.ML.OnnxRuntime;

namespace Alpaxis.Forge.Desktop;

/// <summary>Finds the body points of people in pictures and videos.</summary>
internal static partial class MotionReader
{
	private const int Side = 512;
	private const int Input = 256;
	private const int Points = 17;
	private const float Sure = 0.25f;

	/// <summary>A square of the picture, given by its middle, and how far it is turned.</summary>
	private readonly record struct View(double X, double Y, double Size, double Turn);

	private static readonly View Whole = new(Side / 2.0, Side / 2.0, Side, 0);
	private static readonly SemaphoreSlim Turn = new(1, 1);
	private static InferenceSession? loaded;

	[GeneratedRegex(@"Duration: (\d+):(\d+):(\d+(?:\.\d+)?)")]
	private static partial Regex LengthLine();

	[GeneratedRegex(@"Stream #.*Video:.*?, (\d{2,5})x(\d{2,5})")]
	private static partial Regex SizeLine();

	[GeneratedRegex(@"rotation of (-?\d+(?:\.\d+)?) degrees")]
	private static partial Regex RotationLine();

	/// <summary>Makes sure everything needed is there.</summary>
	public static async Task PrepareAsync(IProgress<string> progress)
	{
		await DesktopTools.FfmpegAsync(progress).ConfigureAwait(false);
		var model = await DesktopTools.PoseModelAsync(progress).ConfigureAwait(false);
		if (loaded is not null)
			return;
		await Turn.WaitAsync().ConfigureAwait(false);
		try
		{
			using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
			loaded ??= new InferenceSession(model, options);
		}
		catch (Exception failure) when (failure is OnnxRuntimeException or DllNotFoundException or TypeInitializationException)
		{
			throw new InvalidOperationException("Finding poses does not work on this system: " + (failure.InnerException ?? failure).Message, failure);
		}
		finally
		{
			Turn.Release();
		}
	}

	/// <summary>The length of a video in seconds.</summary>
	public static async Task<double> LengthAsync(string path) => (await InfoAsync(path).ConfigureAwait(false)).Length;

	/// <summary>Finds the points of the character in a picture.</summary>
	public static async Task<PosePoint[]> FindAsync(PixelImage image)
	{
		var scale = (double)Side / Math.Max(image.Width, image.Height);
		var (left, top) = ((Side - image.Width * scale) / 2, (Side - image.Height * scale) / 2);
		var square = new byte[Side * Side * 3];
		for (var y = 0; y < Side; y++)
		{
			for (var x = 0; x < Side; x++)
			{
				var (sx, sy) = ((int)Math.Floor((x - left) / scale), (int)Math.Floor((y - top) / scale));
				var color = sx >= 0 && sy >= 0 && sx < image.Width && sy < image.Height ? image.At(sx, sy) : default;
				var at = (y * Side + x) * 3;
				var rest = image.Premultiplied ? 255 : color.A;
				(square[at], square[at + 1], square[at + 2]) = (Over(color.R, rest, color.A), Over(color.G, rest, color.A), Over(color.B, rest, color.A));
			}
		}
		var found = await Task.Run(() => Find(square, Whole)).ConfigureAwait(false);
		return [.. found.Select(point => new PosePoint((point.X - left) / scale, (point.Y - top) / scale, point.Score))];
	}

	/// <summary>Finds the points of the person in each picture of a part of a video.</summary>
	public static async Task<IReadOnlyList<PosePoint[]>> ReadAsync(string path, double start, double length, int rate, IReadOnlyList<MotionPick> picks, IProgress<MotionPicture> progress)
	{
		var (whole, width, height) = await InfoAsync(path).ConfigureAwait(false);
		length = Math.Min(length, whole - start);
		if (length <= 0)
			throw new InvalidOperationException("The start is past the end of the video.");
		var command = new ProcessStartInfo(await DesktopTools.FfmpegAsync().ConfigureAwait(false)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
		var plain = CultureInfo.InvariantCulture;
		foreach (var argument in new[] { "-nostdin", "-v", "error", "-ss", start.ToString("0.###", plain), "-t", length.ToString("0.###", plain), "-i", path, "-an", "-vf", $"fps={rate},scale={Side}:{Side}:force_original_aspect_ratio=decrease,pad={Side}:{Side}:(ow-iw)/2:(oh-ih)/2", "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1" })
			command.ArgumentList.Add(argument);
		using var process = Process.Start(command) ?? throw new InvalidOperationException("ffmpeg did not start.");
		var problems = process.StandardError.ReadToEndAsync();
		var poses = new List<PosePoint[]>();
		var square = new byte[Side * Side * 3];
		var follower = new Follower(rate * 2);
		var (shownWidth, shownHeight) = ((int)Math.Round((double)Side * width / Math.Max(width, height)), (int)Math.Round((double)Side * height / Math.Max(width, height)));
		var (left, top) = ((Side - shownWidth) / 2, (Side - shownHeight) / 2);
		var expected = Math.Max(1, length * rate);
		try
		{
			while (await process.StandardOutput.BaseStream.ReadAtLeastAsync(square, square.Length, false).ConfigureAwait(false) == square.Length)
			{
				var time = start + (double)poses.Count / rate;
				var pick = picks.FirstOrDefault(pick => Math.Abs(pick.Time - time) <= 0.5 / rate) ?? (poses.Count == 0 ? picks.MinBy(pick => Math.Abs(pick.Time - time)) : null);
				var pose = await Task.Run(() => follower.Next(square, pick is null ? null : (pick.X + left, pick.Y + top))).ConfigureAwait(false);
				poses.Add([.. pose.Select(point => new PosePoint(point.X - left, point.Y - top, point.Score))]);
				progress.Report(new MotionPicture(Math.Min(1, poses.Count / expected), shownWidth, shownHeight, Inside(square, left, top, shownWidth, shownHeight), poses[^1]));
			}
		}
		finally
		{
			if (!process.HasExited)
				process.Kill();
		}
		var text = (await problems.ConfigureAwait(false)).Trim();
		return poses.Count > 0 ? poses : throw new InvalidOperationException(text == "" ? "The video has no pictures there." : "ffmpeg: " + text);
	}

	private static byte[] Inside(byte[] square, int left, int top, int width, int height)
	{
		var inside = new byte[width * height * 3];
		for (var y = 0; y < height; y++)
			Array.Copy(square, ((y + top) * Side + left) * 3, inside, y * width * 3, width * 3);
		return inside;
	}

	private static async Task<(double Length, int Width, int Height)> InfoAsync(string path)
	{
		var command = new ProcessStartInfo(await DesktopTools.FfmpegAsync().ConfigureAwait(false)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
		foreach (var argument in new[] { "-nostdin", "-hide_banner", "-i", path })
			command.ArgumentList.Add(argument);
		using var process = Process.Start(command) ?? throw new InvalidOperationException("ffmpeg did not start.");
		var text = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
		if (LengthLine().Match(text) is not { Success: true } time || SizeLine().Match(text) is not { Success: true } size)
			throw new InvalidOperationException("This file is not a video that can be read.");
		double Number(Match match, int group) => double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
		var turned = RotationLine().Match(text) is { Success: true } rotation && Math.Abs(Number(rotation, 1)) is > 45 and < 135;
		var (width, height) = ((int)Number(size, 1), (int)Number(size, 2));
		return (Number(time, 1) * 3600 + Number(time, 2) * 60 + Number(time, 3), turned ? height : width, turned ? width : height);
	}

	/// <summary>Follows one person from picture to picture.</summary>
	private sealed class Follower(int patience)
	{
		private const double Good = 0.35;
		private View? _view;
		private int _lost;

		/// <summary>Finds the person again; the points have no score while the person is out of sight.</summary>
		public PosePoint[] Next(byte[] square, (double X, double Y)? pick)
		{
			var pose = pick is { } place ? Picked(square, place) : null;
			if (pose is null && _view is { } view)
			{
				pose = Find(square, view);
				if (!Fits(pose, view) || Quality(pose) < Good + 0.1)
				{
					var others = Enumerable.Range(1, 3).Select(turn => view with { Turn = view.Turn + turn * Math.PI / 2 }).Append(Whole).Select(other => Find(square, other)).Where(found => Fits(found, view)).ToList();
					if (others.Count > 0 && others.MaxBy(Quality) is { } better && (!Fits(pose, view) || Quality(better) > Quality(pose) + 0.05))
						pose = better;
				}
				if (!Fits(pose, view) || Quality(pose) < Good)
				{
					if (++_lost <= patience)
					{
						if (_lost % 4 == 0)
							_view = view with { Size = Math.Min(Side * 1.2, view.Size * 1.1) };
						return [.. pose.Select(point => point with { Score = 0 })];
					}
					pose = null;
				}
			}
			pose ??= Find(square, Whole);
			(_view, _lost) = (Body(pose) ? Around(pose) : null, 0);
			return pose;
		}

		private static PosePoint[]? Picked(byte[] square, (double X, double Y) place) => new[] { 0.2, 0.35, 0.55, 0.8 }.Select(size => Find(square, new View(place.X, place.Y, size * Side, 0))).Where(pose => Body(pose) && Box(pose) is var box && place.X > box.Left - box.Reach && place.X < box.Right + box.Reach && place.Y > box.Top - box.Reach && place.Y < box.Bottom + box.Reach).MaxBy(Quality);

		private static (double Left, double Top, double Right, double Bottom, double Reach) Box(PosePoint[] pose)
		{
			var known = pose.Where(point => point.Score >= Sure).ToArray();
			var (left, top, right, bottom) = (known.Min(point => point.X), known.Min(point => point.Y), known.Max(point => point.X), known.Max(point => point.Y));
			return (left, top, right, bottom, Math.Max(right - left, bottom - top) * 0.1);
		}

		private static double Quality(PosePoint[] pose) => pose.Skip(5).Average(point => point.Score);

		private static bool Body(PosePoint[] pose) => Math.Max(pose[5].Score, pose[6].Score) >= Sure && Math.Max(pose[11].Score, pose[12].Score) >= Sure;

		private static bool Fits(PosePoint[] pose, View view) => Body(pose) && Math.Abs((pose[11].X + pose[12].X) / 2 - view.X) < view.Size * 0.25 && Math.Abs((pose[11].Y + pose[12].Y) / 2 - view.Y) < view.Size * 0.25 && Tall(pose) is var tall && tall > view.Size * 0.05 && tall < view.Size * 0.5;

		private static double Tall(PosePoint[] pose) => Math.Sqrt(Math.Pow((pose[5].X + pose[6].X - pose[11].X - pose[12].X) / 2, 2) + Math.Pow((pose[5].Y + pose[6].Y - pose[11].Y - pose[12].Y) / 2, 2));

		/// <summary>The square to look at in the next picture, turned so that a person who is upside down or lies stands upright in it.</summary>
		private static View Around(PosePoint[] pose)
		{
			var (x, y) = ((pose[11].X + pose[12].X) / 2, (pose[11].Y + pose[12].Y) / 2);
			var reach = Math.Max(Tall(pose) * 1.9, pose.Where(point => point.Score >= Sure).Max(point => Math.Max(Math.Abs(point.X - x), Math.Abs(point.Y - y))) * 1.2);
			var turn = Math.Atan2((pose[5].X + pose[6].X) / 2 - x, y - (pose[5].Y + pose[6].Y) / 2);
			return new View(x, y, Math.Clamp(reach * 2, 16, Side * 1.2), Math.Abs(turn) < 0.9 ? 0 : turn);
		}
	}

	private static PosePoint[] Find(byte[] square, View area)
	{
		var session = loaded ?? throw new InvalidOperationException("The pose finder is not ready.");
		var pixels = new int[Input * Input * 3];
		var (sin, cos) = Math.SinCos(area.Turn);
		(double X, double Y) Spot(double across, double down) => (area.X + ((across - 0.5) * cos - (down - 0.5) * sin) * area.Size, area.Y + ((across - 0.5) * sin + (down - 0.5) * cos) * area.Size);
		for (var y = 0; y < Input; y++)
		{
			for (var x = 0; x < Input; x++)
			{
				var (sx, sy) = Spot((x + 0.5) / Input, (y + 0.5) / Input);
				(sx, sy) = (sx - 0.5, sy - 0.5);
				var (left, top) = ((int)Math.Floor(sx), (int)Math.Floor(sy));
				var (fx, fy) = (sx - left, sy - top);
				for (var channel = 0; channel < 3; channel++)
					pixels[(y * Input + x) * 3 + channel] = (int)(At(left, top, channel) * (1 - fx) * (1 - fy) + At(left + 1, top, channel) * fx * (1 - fy) + At(left, top + 1, channel) * (1 - fx) * fy + At(left + 1, top + 1, channel) * fx * fy + 0.5);
			}
		}
		int At(int x, int y, int channel) => x < 0 || y < 0 || x >= Side || y >= Side ? 0 : square[(y * Side + x) * 3 + channel];
		Turn.Wait();
		try
		{
			using var picture = OrtValue.CreateTensorValueFromMemory(pixels, [1, Input, Input, 3]);
			using var run = new RunOptions();
			using var output = session.Run(run, ["input"], [picture], ["output_0"]);
			var values = output[0].GetTensorDataAsSpan<float>();
			var pose = new PosePoint[Points];
			for (var point = 0; point < Points; point++)
			{
				var (across, down) = Spot(values[point * 3 + 1], values[point * 3]);
				pose[point] = new PosePoint(across, down, values[point * 3 + 2]);
			}
			return pose;
		}
		catch (OnnxRuntimeException failure)
		{
			throw new InvalidOperationException("The pose finder failed: " + failure.Message, failure);
		}
		finally
		{
			Turn.Release();
		}
	}

	private static byte Over(byte color, int weight, int alpha) => (byte)Math.Min(255, color * weight / 255 + 128 * (255 - alpha) / 255);
}
