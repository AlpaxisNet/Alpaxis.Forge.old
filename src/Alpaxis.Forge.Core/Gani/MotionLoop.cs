using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Gani;

/// <summary>Makes a motion repeat without a jump.</summary>
public static class MotionLoop
{
	private const int Shortest = 8;
	private const int Longest = 8;
	private const double Moving = 0.12;
	private const double Alike = 0.4;

	/// <summary>The part of the motion that repeats best, as its first and last pose; null when nothing repeats.</summary>
	public static (int First, int Last)? Find(IReadOnlyList<PosePoint[]> poses, int first, int last)
	{
		if (last - first <= Shortest)
			return null;
		var torso = MotionRig.TorsoLength(poses);
		var lines = Enumerable.Range(5, 12).SelectMany(point => new[] { Line(point, pose => pose.X), Line(point, pose => pose.Y) }).ToArray();
		double[] Line(int point, Func<PosePoint, double> value) => MotionRig.Smooth(MotionRig.Fill([.. poses.Select(pose => pose[point].Score >= MotionRig.Sure && pose[11].Score >= MotionRig.Sure && pose[12].Score >= MotionRig.Sure ? (value(pose[point]) - (value(pose[11]) + value(pose[12])) / 2) / torso : (double?)null)], 0), 1);
		double Apart(int one, int other, int step) => Math.Sqrt(lines.Average(line => Math.Pow(step == 0 ? line[one] - line[other] : line[Math.Min(one + step, line.Length - 1)] - line[one] - line[Math.Min(other + step, line.Length - 1)] + line[other], 2)));
		var found = new List<(double Cost, int First, int Last)>();
		for (var from = first; from + Shortest <= last; from++)
		{
			var spread = 0.0;
			for (var to = from + 1; to <= last; to++)
			{
				var apart = Apart(from, to, 0);
				spread = Math.Max(spread, apart);
				if (to - from >= Shortest && spread >= Moving && apart < spread * Alike)
					found.Add(((apart + Apart(from, to, 2)) / spread, from, to - 1));
			}
		}
		if (found.Count == 0)
			return null;
		var least = found.Min(part => part.Cost);
		var best = found.Where(part => part.Cost <= least + 0.05).OrderBy(part => part.Last - part.First).ThenBy(part => part.Cost).First();
		return (best.First, best.Last);
	}

	/// <summary>Lets the last used poses run over into the first one when the options ask for it.</summary>
	internal static IReadOnlyList<PosePoint[]> Close(IReadOnlyList<PosePoint[]> poses, MotionOptions options)
	{
		var first = Math.Clamp(options.First, 0, poses.Count - 1);
		var count = (int)Math.Min(poses.Count - first, Math.Max(1L, options.Count));
		var blend = Math.Min(Longest, count / 3);
		if (!options.Blend || blend == 0)
			return poses;
		var closed = poses.ToArray();
		var start = poses[first];
		for (var index = 0; index < blend; index++)
		{
			var part = (index + 1.0) / (blend + 1);
			closed[first + count - blend + index] = [.. poses[first + count - blend + index].Select((point, number) => start[number] is var goal && goal.Score < MotionRig.Sure ? point : point.Score < MotionRig.Sure ? goal : new PosePoint(point.X + (goal.X - point.X) * part, point.Y + (goal.Y - point.Y) * part, Math.Min(point.Score, goal.Score)))];
		}
		return closed;
	}
}
