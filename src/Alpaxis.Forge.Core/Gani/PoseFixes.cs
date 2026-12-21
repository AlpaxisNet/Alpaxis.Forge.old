using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Gani;

/// <summary>A point the user put in its right place.</summary>
/// <param name="At">The number of the pose.</param>
/// <param name="Point">The number of the point.</param>
/// <param name="X">Its place across.</param>
/// <param name="Y">Its place down.</param>
public sealed record PoseFix(int At, int Point, double X, double Y);

/// <summary>Moves points that the finder put in the wrong place.</summary>
public static class PoseFixes
{
	private const int Fade = 6;
	private const int Join = 20;

	/// <summary>A person standing upright and seen from the front, once for each pose.</summary>
	public static IReadOnlyList<PosePoint[]> Standing(int count)
	{
		(int X, int Y)[] places = [(256, 120), (266, 112), (246, 112), (280, 118), (232, 118), (300, 180), (212, 180), (318, 240), (194, 240), (322, 296), (190, 296), (284, 300), (228, 300), (286, 380), (226, 380), (288, 460), (224, 460)];
		return [.. Enumerable.Range(0, count).Select(_ => places.Select(place => new PosePoint(place.X, place.Y, 1)).ToArray())];
	}

	/// <summary>The pose seen in a mirror: left and right change places and the hips stay where they are.</summary>
	public static PosePoint[] Flipped(PosePoint[] pose)
	{
		var middle = pose[11].X + pose[12].X;
		return [.. pose.Select((_, number) => pose[number == 0 ? 0 : number % 2 == 1 ? number + 1 : number - 1] is var other ? other with { X = middle - other.X } : default)];
	}

	/// <summary>The points that move along when a point of a posed person is moved.</summary>
	public static int[] Carried(int point) => point switch { < 5 => [0, 1, 2, 3, 4], 5 or 6 => [.. Enumerable.Range(0, 11)], 7 or 8 => [point, point + 2], 11 or 12 => [.. Enumerable.Range(0, 13)], 13 or 14 => [point, point + 2], _ => [point] };

	/// <summary>The poses with the fixes as keys: a point moves evenly from key to key and stays after the last one.</summary>
	public static IReadOnlyList<PosePoint[]> Keyed(IReadOnlyList<PosePoint[]> poses, IReadOnlyCollection<PoseFix> keys)
	{
		var moved = poses.Select(pose => pose.ToArray()).ToArray();
		foreach (var group in keys.Where(key => key.At >= 0 && key.At < poses.Count).GroupBy(key => key.Point))
		{
			var known = group.OrderBy(key => key.At).ToList();
			if (known[0].At > 0)
				known.Insert(0, new PoseFix(0, group.Key, poses[0][group.Key].X, poses[0][group.Key].Y));
			for (int at = 0, index = 0; at < poses.Count; at++)
			{
				while (index + 1 < known.Count && known[index + 1].At <= at)
					index++;
				var (from, to) = (known[index], known[Math.Min(index + 1, known.Count - 1)]);
				var part = to.At == from.At ? 0 : (double)(at - from.At) / (to.At - from.At);
				part = part * part * (3 - 2 * part);
				moved[at][group.Key] = new PosePoint(from.X + (to.X - from.X) * part, from.Y + (to.Y - from.Y) * part, 1);
			}
		}
		return moved;
	}

	/// <summary>The poses with the fixes; a fix also moves the poses around it, and two near fixes of a point move all poses between them.</summary>
	public static IReadOnlyList<PosePoint[]> Apply(IReadOnlyList<PosePoint[]> poses, IReadOnlyCollection<PoseFix> fixes)
	{
		if (fixes.Count == 0 || poses.Count == 0)
			return poses;
		var moved = poses.Select(pose => pose.ToArray()).ToArray();
		foreach (var group in fixes.Where(fix => fix.At >= 0 && fix.At < poses.Count).GroupBy(fix => fix.Point))
		{
			var known = group.OrderBy(fix => fix.At).ToArray();
			double[] Line(Func<PosePoint, double> value) => MotionRig.Fill([.. poses.Select(pose => pose[group.Key].Score >= MotionRig.Sure ? value(pose[group.Key]) : (double?)null)], 0);
			var (x, y) = (Line(point => point.X), Line(point => point.Y));
			for (var at = 0; at < poses.Count; at++)
			{
				var before = known.LastOrDefault(fix => fix.At <= at);
				var after = known.FirstOrDefault(fix => fix.At >= at);
				var joined = before is not null && after is not null && after.At - before.At <= Join;
				var toAfter = joined ? after!.At == before!.At ? 0 : (double)(at - before.At) / (after.At - before.At) : 0;
				var near = joined || after is null || (before is not null && at - before.At <= after.At - at) ? before! : after;
				var part = joined ? 1 : Math.Max(0, 1 - (double)Math.Abs(at - near.At) / Fade);
				if (part <= 0)
					continue;
				var (offX, offY) = (near.X - x[near.At], near.Y - y[near.At]);
				if (joined)
					(offX, offY) = (offX + (after!.X - x[after.At] - offX) * toAfter, offY + (after.Y - y[after.At] - offY) * toAfter);
				moved[at][group.Key] = new PosePoint(x[at] + offX * part, y[at] + offY * part, 1);
			}
		}
		return moved;
	}
}
