using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Gani;

/// <summary>A point found on a body, in pixels of the picture, with how sure the finder is from 0 to 1.</summary>
public readonly record struct PosePoint(double X, double Y, double Score);

/// <summary>What the animation made from a motion does.</summary>
public sealed record MotionOptions
{
	/// <summary>Whether the left direction shows the mirrored picture.</summary>
	public bool Mirror { get; init; }

	/// <summary>Whether the animation repeats.</summary>
	public bool Loop { get; init; } = true;

	/// <summary>Whether linked sprites face the way the person faces; otherwise each direction keeps its own facing.</summary>
	public bool Turn { get; init; } = true;

	/// <summary>Whether the end runs over into the start.</summary>
	public bool Blend { get; set; }

	/// <summary>Whether the body, head and hat of linked sprites tilt with the person's torso.</summary>
	public bool Bend { get; set; } = true;

	/// <summary>How much of the person's movement the whole body follows; 0 for none and 1 for all.</summary>
	public double Movement { get; init; } = 1;

	/// <summary>How many poses to each side smooth a pose.</summary>
	public int Smooth { get; init; } = 2;

	/// <summary>How long one frame shows, a multiple of <see cref="MotionRig.FrameMilliseconds"/>.</summary>
	public int Milliseconds { get; init; } = MotionRig.FrameMilliseconds;

	/// <summary>The first pose that is used.</summary>
	public int First { get; init; }

	/// <summary>How many poses are used.</summary>
	public int Count { get; init; } = int.MaxValue;
}

/// <summary>Cuts a still character picture into body parts at its joints and moves them like a person in a video.</summary>
public sealed class MotionRig
{
	/// <summary>The degrees between two turned copies of a part.</summary>
	public const int StepDegrees = 15;

	/// <summary>The time one pose is shown, in milliseconds.</summary>
	public const int FrameMilliseconds = 50;

	/// <summary>How sure the finder must be of a point for it to count.</summary>
	public const double Sure = 0.25;

	private const int Head = 0, LeftShoulder = 1, RightShoulder = 2, LeftHip = 7, RightHip = 8;

	/// <summary>The joints a picture has, in the order the rig takes them.</summary>
	public static readonly string[] JointNames = ["Head", "Left shoulder", "Right shoulder", "Left elbow", "Right elbow", "Left wrist", "Right wrist", "Left hip", "Right hip", "Left knee", "Right knee", "Left ankle", "Right ankle"];

	/// <summary>The joints that are joined by a bone.</summary>
	public static readonly (int From, int To)[] Bones = [(1, 3), (3, 5), (2, 4), (4, 6), (7, 9), (9, 11), (8, 10), (10, 12)];

	private static readonly int[] PosePoints = [0, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
	private static readonly string[] PartNames = ["left upper arm", "left lower arm", "right upper arm", "right lower arm", "left upper leg", "left lower leg", "right upper leg", "right lower leg", "torso", "head"];
	private static readonly int[] DrawOrder = [5, 7, 4, 6, 8, 0, 2, 9, 1, 3];
	private static readonly (double X, double Y)[] Usual = [(0.5, -0.45), (0.68, 0.06), (0.32, 0.06), (0.8, 0.26), (0.2, 0.26), (0.88, 0.46), (0.12, 0.46), (0.6, 0.52), (0.4, 0.52), (0.61, 0.72), (0.39, 0.72), (0.62, 0.92), (0.38, 0.92)];
	private const int Torso = 8, HeadPart = 9;

	private sealed record Part(PointI Pivot, int Half, RectI Cell, RectI Mirrored);

	private readonly (double X, double Y)[] _rest;
	private readonly PointI _hip, _neck;
	private readonly RectI _box;
	private readonly Part[] _parts;

	/// <summary>The parts of the picture, each in a cell with the joint it turns around in the middle, and below them the same parts mirrored.</summary>
	public PixelImage Sheet { get; }

	/// <summary>Cuts a picture.</summary>
	/// <param name="image">The picture.</param>
	/// <param name="joints">The place of each joint, in the order of <see cref="JointNames"/>.</param>
	public MotionRig(PixelImage image, IReadOnlyList<(double X, double Y)> joints)
	{
		_rest = [.. joints.Select(joint => (Math.Round(joint.X), Math.Round(joint.Y)))];
		_hip = Middle(LeftHip, RightHip);
		_neck = Middle(LeftShoulder, RightShoulder);
		_box = Opaque(image);
		var pixels = new List<PointI>[PartNames.Length];
		for (var part = 0; part < pixels.Length; part++)
			pixels[part] = [];
		for (var y = _box.Min.Y; y < _box.Max.Y; y++)
			for (var x = _box.Min.X; x < _box.Max.X; x++)
				if (image.At(x, y).A != 0)
					pixels[Nearest(x + 0.5, y + 0.5)].Add(new PointI(x, y));
		var owned = pixels.Select(list => list.ToArray()).ToArray();
		for (var part = 0; part < Torso; part++)
		{
			var parent = part % 2 == 1 ? part - 1 : Torso;
			var (from, to) = (_rest[Bones[part].From], _rest[Bones[part].To]);
			var widths = owned[part].Select(pixel => SegmentDistance(pixel.X + 0.5, pixel.Y + 0.5, from, to)).Order().ToArray();
			var reach = widths.Length == 0 ? 1 : Math.Clamp(widths[widths.Length * 3 / 4] * 1.2, 1, Math.Max(1, Length(from, to) / 2));
			pixels[part].AddRange(owned[parent].Where(pixel => Length((pixel.X + 0.5, pixel.Y + 0.5), from) <= reach));
		}
		_parts = new Part[PartNames.Length];
		var halves = pixels.Select((list, part) => list.Count == 0 ? 1 : (int)Math.Ceiling(list.Max(pixel => Math.Max(Math.Abs(pixel.X + 0.5 - Pivot(part).X), Math.Abs(pixel.Y + 0.5 - Pivot(part).Y)))) + 1).ToArray();
		var height = halves.Max() * 2;
		Sheet = new PixelImage(halves.Sum() * 2, height * 2);
		var left = 0;
		for (var part = 0; part < _parts.Length; part++)
		{
			var (pivot, half) = (Pivot(part), halves[part]);
			var cell = RectI.From(left, 0, left + half * 2, half * 2);
			_parts[part] = new Part(pivot, half, cell, RectI.From(left, height, left + half * 2, height + half * 2));
			foreach (var pixel in pixels[part])
			{
				var (x, y, color) = (pixel.X - pivot.X + half, pixel.Y - pivot.Y + half, image.At(pixel.X, pixel.Y));
				Sheet.Set(left + x, y, color);
				Sheet.Set(left + half * 2 - 1 - x, height + y, color);
			}
			left += half * 2;
		}
	}

	/// <summary>Takes the plain background away from a picture without transparent pixels, from the edges inwards; other pictures stay as they are.</summary>
	public static PixelImage Cutout(PixelImage image)
	{
		for (var y = 0; y < image.Height; y++)
			for (var x = 0; x < image.Width; x++)
				if (image.At(x, y).A != 255)
					return image;
		var edge = new List<PointI>();
		for (var x = 0; x < image.Width; x++)
			edge.AddRange([new PointI(x, 0), new PointI(x, image.Height - 1)]);
		for (var y = 0; y < image.Height; y++)
			edge.AddRange([new PointI(0, y), new PointI(image.Width - 1, y)]);
		var plain = edge.Select(spot => image.At(spot.X, spot.Y)).GroupBy(color => color).MaxBy(group => group.Count())!.Key;
		bool Plain(PointI spot) => image.At(spot.X, spot.Y) is var color && Math.Abs(color.R - plain.R) + Math.Abs(color.G - plain.G) + Math.Abs(color.B - plain.B) <= 36;
		if (edge.Count(Plain) < edge.Count / 2)
			return image;
		var cut = image.Clone();
		var open = new Stack<PointI>(edge.Where(Plain));
		while (open.TryPop(out var spot))
		{
			if (spot.X < 0 || spot.Y < 0 || spot.X >= image.Width || spot.Y >= image.Height || cut.At(spot.X, spot.Y).A == 0 || !Plain(spot))
				continue;
			cut.Set(spot.X, spot.Y, new Rgba(0, 0, 0, 0));
			foreach (var next in new[] { new PointI(spot.X + 1, spot.Y), new PointI(spot.X - 1, spot.Y), new PointI(spot.X, spot.Y + 1), new PointI(spot.X, spot.Y - 1) })
				open.Push(next);
		}
		return cut;
	}

	/// <summary>The joints of a picture: where the finder is sure of them inside the picture, otherwise where a standing character has them.</summary>
	/// <param name="image">The picture.</param>
	/// <param name="found">What the finder found; empty when it found nothing.</param>
	public static (double X, double Y)[] Place(PixelImage image, IReadOnlyList<PosePoint> found)
	{
		var box = Opaque(image);
		var neck = Enumerable.Range((int)(box.Dy * 0.4), Math.Max(1, box.Dy / 4)).MinBy(row => Enumerable.Range(box.Min.X, box.Dx).Count(x => image.At(x, box.Min.Y + row).A != 0));
		var usual = Usual.Select(spot => (box.Min.X + spot.X * box.Dx, box.Min.Y + neck + spot.Y * (spot.Y < 0 ? neck : box.Dy - neck))).ToArray();
		if (found.Count <= PosePoints[^1])
			return usual;
		var points = PosePoints.Select(point => found[point]).ToArray();
		return points.Average(point => point.Score) < Sure ? usual : [.. points.Select((point, joint) => point.Score >= Sure && point.X >= box.Min.X && point.X < box.Max.X && point.Y >= box.Min.Y && point.Y < box.Max.Y ? (point.X, point.Y) : usual[joint])];
	}

	/// <summary>Makes the animation in which the picture moves like the person.</summary>
	/// <param name="poses">The person's points, one list per <see cref="FrameMilliseconds"/>.</param>
	/// <param name="sheet">The file name the sprites take their pixels from.</param>
	/// <param name="options">What the animation does.</param>
	public Animation Animate(IReadOnlyList<PosePoint[]> poses, string sheet, MotionOptions options)
	{
		RequirePerson(poses);
		poses = MotionLoop.Close(poses, options);
		var turns = new int[PartNames.Length][];
		for (var part = 0; part < Torso; part++)
		{
			var (from, to) = Bones[part];
			turns[part] = Steps(poses, pose => Angle(pose[PosePoints[from]], pose[PosePoints[to]]), Direction(_rest[from], _rest[to]), options.Smooth);
		}
		turns[Torso] = Steps(poses, pose => Angle(Between(pose[11], pose[12]), Between(pose[5], pose[6])), Direction((_hip.X, _hip.Y), (_neck.X, _neck.Y)), options.Smooth);
		turns[HeadPart] = Steps(poses, pose => Angle(pose[2], pose[1]) is { } tilt && Math.Abs(tilt) < 60 ? Math.Clamp(tilt, -30, 30) : null, 0, options.Smooth);
		var (moveX, moveY) = Moves(poses, options);
		var animation = new Animation { SingleDir = !options.Mirror, Loop = options.Loop };
		var sprites = new Dictionary<(int Part, int Step, bool Mirrored), int>();
		var (originX, originY) = (24 - (_box.Min.X + _box.Max.X) / 2, 48 - _box.Max.Y);
		foreach (var index in Used(poses.Count, options))
		{
			var spots = Spots(turns, index);
			var frame = new Frame { Duration = options.Milliseconds };
			for (var direction = 0; direction < 4; direction++)
			{
				var mirrored = options.Mirror && direction == 1;
				foreach (var part in DrawOrder)
				{
					var step = mirrored ? -turns[part][index] : turns[part][index];
					var key = (part, Wrap(step), mirrored);
					if (!sprites.TryGetValue(key, out var number))
					{
						sprites[key] = number = sprites.Count;
						var cell = mirrored ? _parts[part].Mirrored : _parts[part].Cell;
						animation.Sprites[number] = new Sprite { Index = number, Type = "CUSTOM", CustomImage = sheet, Left = cell.Min.X, Top = cell.Min.Y, Width = cell.Dx, Height = cell.Dy, Rotation = key.Item2 * StepDegrees, Comment = (mirrored ? "mirrored " : "") + PartNames[part] };
						animation.Order.Add(number);
					}
					var x = (int)Math.Round(spots[part].X + moveX[index]) + originX;
					frame.Dirs[direction].Add(new Piece { SpriteIndex = number, XOffset = (mirrored ? 48 - x : x) - _parts[part].Half, YOffset = (int)Math.Round(spots[part].Y + moveY[index]) + originY - _parts[part].Half });
				}
			}
			if (animation.Frames.LastOrDefault() is { } last && Same(last, frame))
				last.Duration += options.Milliseconds;
			else
				animation.Frames.Add(frame);
		}
		return animation;
	}

	/// <summary>The poses that become frames.</summary>
	internal static IEnumerable<int> Used(int count, MotionOptions options)
	{
		var first = Math.Clamp(options.First, 0, count - 1);
		var end = Math.Min(count, first + Math.Max(1L, options.Count));
		for (var index = first; index < end; index += Math.Max(1, options.Milliseconds / FrameMilliseconds))
			yield return index;
	}

	internal static void RequirePerson(IReadOnlyList<PosePoint[]> poses)
	{
		if (poses.Count(pose => pose[5].Score >= Sure && pose[6].Score >= Sure) < Math.Max(1, poses.Count / 10))
			throw new InvalidOperationException("No person was found in this part of the video.");
	}

	/// <summary>The usual distance from the person's neck to the hips.</summary>
	internal static double TorsoLength(IReadOnlyList<PosePoint[]> poses)
	{
		var lengths = poses.Select(pose => (Neck: Between(pose[5], pose[6]), Hip: Between(pose[11], pose[12]))).Where(pair => pair.Neck.Score >= Sure && pair.Hip.Score >= Sure).Select(pair => Length((pair.Neck.X, pair.Neck.Y), (pair.Hip.X, pair.Hip.Y))).Order().ToArray();
		return lengths.Length == 0 ? 1 : Math.Max(1, lengths[lengths.Length / 2]);
	}

	internal static bool Same(Frame first, Frame second) => first.Dirs.Zip(second.Dirs).All(pair => pair.First.Zip(pair.Second).All(pieces => (pieces.First.SpriteIndex, pieces.First.XOffset, pieces.First.YOffset) == (pieces.Second.SpriteIndex, pieces.Second.XOffset, pieces.Second.YOffset)));

	private (double X, double Y)[] Spots(int[][] turns, int index)
	{
		var spots = new (double X, double Y)[PartNames.Length];
		spots[Torso] = (_hip.X, _hip.Y);
		(double X, double Y) Follow(int parent, (double X, double Y) origin, (double X, double Y) rest)
		{
			var (sin, cos) = Math.SinCos(turns[parent][index] * StepDegrees * Math.PI / 180);
			var (x, y) = (rest.X - origin.X, rest.Y - origin.Y);
			return (spots[parent].X + x * cos - y * sin, spots[parent].Y + x * sin + y * cos);
		}
		spots[HeadPart] = Follow(Torso, (_hip.X, _hip.Y), (_neck.X, _neck.Y));
		for (var part = 0; part < Torso; part++)
			spots[part] = part % 2 == 1 ? Follow(part - 1, _rest[Bones[part - 1].From], _rest[Bones[part].From]) : part < 4 ? Follow(Torso, (_hip.X, _hip.Y), _rest[Bones[part].From]) : _rest[Bones[part].From];
		return spots;
	}

	private (double[] X, double[] Y) Moves(IReadOnlyList<PosePoint[]> poses, MotionOptions options)
	{
		var hips = poses.Select(pose => Between(pose[11], pose[12])).ToArray();
		var scale = Length((_hip.X, _hip.Y), (_neck.X, _neck.Y)) / TorsoLength(poses) * options.Movement;
		double[] Along(Func<PosePoint, double> value)
		{
			var line = Smooth(Fill([.. hips.Select(hip => hip.Score >= Sure ? value(hip) : (double?)null)], 0), options.Smooth);
			var middle = line.Order().ElementAt(line.Length / 2);
			return [.. line.Select(at => (at - middle) * scale)];
		}
		return (Along(hip => hip.X), Along(hip => hip.Y));
	}

	internal static int[] Steps(IReadOnlyList<PosePoint[]> poses, Func<PosePoint[], double?> angle, double rest, int smooth, double? unseen = null)
	{
		var line = Fill([.. poses.Select(angle)], unseen ?? rest);
		for (var index = 1; index < line.Length; index++)
			line[index] = line[index - 1] + Math.IEEERemainder(line[index] - line[index - 1], 360);
		line = Smooth(line, smooth);
		var steps = new int[line.Length];
		for (var index = 0; index < line.Length; index++)
		{
			var turn = (line[index] - rest) / StepDegrees;
			steps[index] = index > 0 && Math.Abs(turn - steps[index - 1]) < 0.65 ? steps[index - 1] : (int)Math.Round(turn);
		}
		return [.. steps.Select(Wrap)];
	}

	internal static double[] Fill(double?[] values, double fallback)
	{
		var known = Enumerable.Range(0, values.Length).Where(index => values[index] is not null).ToArray();
		var line = new double[values.Length];
		var next = 0;
		for (var index = 0; index < line.Length; index++)
		{
			while (next < known.Length && known[next] < index)
				next++;
			var (before, after) = (next > 0 ? known[next - 1] : -1, next < known.Length ? known[next] : -1);
			line[index] = known.Length == 0 ? fallback : before < 0 || after == index ? values[after]!.Value : after < 0 ? values[before]!.Value : values[before]!.Value + (values[after]!.Value - values[before]!.Value) * (index - before) / (after - before);
		}
		return line;
	}

	internal static double[] Smooth(double[] line, int reach)
	{
		var smooth = new double[line.Length];
		for (var index = 0; index < line.Length; index++)
			for (var away = -reach; away <= reach; away++)
				smooth[index] += line[Math.Clamp(index + away, 0, line.Length - 1)] * (reach + 1 - Math.Abs(away)) / ((reach + 1) * (reach + 1));
		return smooth;
	}

	private int Nearest(double x, double y)
	{
		(double X, double Y) neck = (_neck.X, _neck.Y), hip = (_hip.X, _hip.Y), head = _rest[Head];
		var tall = Math.Max(1, Length(neck, head));
		var best = HeadPart;
		var least = SegmentDistance(x, y, (neck.X + (head.X - neck.X) * 0.7, neck.Y + (head.Y - neck.Y) * 0.7), (head.X + (head.X - neck.X) * 0.7, head.Y + (head.Y - neck.Y) * 0.7)) - tall * 0.6;
		var torso = SegmentDistance(x, y, neck, hip) - Length(_rest[LeftShoulder], _rest[RightShoulder]) * 0.35;
		double Above((double X, double Y) spot) => ((spot.X - neck.X) * (head.X - neck.X) + (spot.Y - neck.Y) * (head.Y - neck.Y)) / tall;
		var over = Above((x, y)) > 0;
		if (!over && torso < least)
			(best, least) = (Torso, torso);
		for (var part = 0; part < Torso; part++)
			if ((!over || Above(_rest[Bones[part].From]) > tall * 0.15 || Above(_rest[Bones[part].To]) > tall * 0.15) && SegmentDistance(x, y, _rest[Bones[part].From], _rest[Bones[part].To]) is var distance && distance < least)
				(best, least) = (part, distance);
		return best;
	}

	private PointI Pivot(int part) => part == HeadPart ? _neck : part == Torso ? _hip : new PointI((int)_rest[Bones[part].From].X, (int)_rest[Bones[part].From].Y);

	private PointI Middle(int first, int second) => new((int)Math.Round((_rest[first].X + _rest[second].X) / 2), (int)Math.Round((_rest[first].Y + _rest[second].Y) / 2));

	private static RectI Opaque(PixelImage image)
	{
		var (left, top, right, bottom) = (image.Width, image.Height, 0, 0);
		for (var y = 0; y < image.Height; y++)
			for (var x = 0; x < image.Width; x++)
				if (image.At(x, y).A != 0)
					(left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1));
		return right == 0 ? image.Bounds : RectI.From(left, top, right, bottom);
	}

	private static int Wrap(int step) => (int)Math.IEEERemainder(step, 360 / StepDegrees);

	private static PosePoint Between(PosePoint first, PosePoint second) => new((first.X + second.X) / 2, (first.Y + second.Y) / 2, Math.Min(first.Score, second.Score));

	internal static double? Angle(PosePoint from, PosePoint to) => from.Score >= Sure && to.Score >= Sure ? Direction((from.X, from.Y), (to.X, to.Y)) : null;

	private static double Direction((double X, double Y) from, (double X, double Y) to) => Math.Atan2(to.Y - from.Y, to.X - from.X) * 180 / Math.PI;

	internal static double Length((double X, double Y) from, (double X, double Y) to) => Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));

	private static double SegmentDistance(double x, double y, (double X, double Y) from, (double X, double Y) to)
	{
		var (dx, dy) = (to.X - from.X, to.Y - from.Y);
		var along = dx == 0 && dy == 0 ? 0 : Math.Clamp(((x - from.X) * dx + (y - from.Y) * dy) / (dx * dx + dy * dy), 0, 1);
		return Length((x, y), (from.X + dx * along, from.Y + dy * along));
	}
}
