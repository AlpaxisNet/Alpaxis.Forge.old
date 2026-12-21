using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Gani;

/// <summary>Finds where the feet of a person touch the ground.</summary>
public static class Footsteps
{
	private const double Lifted = 0.14;
	private const double Down = 0.07;
	private const int Apart = 3;

	/// <summary>The poses in which a foot lands.</summary>
	public static IReadOnlyList<int> Find(IReadOnlyList<PosePoint[]> poses)
	{
		if (poses.Count == 0)
			return [];
		var torso = MotionRig.TorsoLength(poses);
		double[] Line(int point) => MotionRig.Smooth(MotionRig.Fill([.. poses.Select(pose => pose[point].Score >= MotionRig.Sure ? pose[point].Y : (double?)null)], 0), 1);
		double[][] feet = [Line(15), Line(16)];
		var ground = feet.SelectMany(foot => foot).Order().ElementAt((int)((poses.Count * 2 - 1) * 0.8));
		var landed = new SortedSet<int>();
		for (var foot = 0; foot < 2; foot++)
		{
			var up = false;
			for (var at = 0; at < poses.Count; at++)
			{
				var high = Math.Max(ground - feet[foot][at], feet[1 - foot][at] - feet[foot][at]) / torso;
				if (up && high < Down && !landed.Any(other => Math.Abs(other - at) < Apart))
					landed.Add(at);
				up = high > Lifted || (up && high >= Down);
			}
		}
		return [.. landed];
	}
}
