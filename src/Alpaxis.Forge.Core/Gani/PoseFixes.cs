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
