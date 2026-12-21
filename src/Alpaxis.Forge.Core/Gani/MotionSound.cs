using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Gani;

/// <summary>A sound that plays at a pose of a motion.</summary>
/// <param name="At">The number of the pose.</param>
/// <param name="File">The sound file.</param>
public sealed record MotionSound(int At, string File)
{
	/// <summary>Puts the sounds of the used part into the animation made from it.</summary>
	public static void Put(Animation animation, IEnumerable<MotionSound> sounds, MotionOptions options)
	{
		foreach (var sound in sounds.OrderBy(sound => sound.At))
		{
			var time = (sound.At - options.First) * MotionRig.FrameMilliseconds;
			foreach (var frame in time < 0 ? [] : animation.Frames)
			{
				if (time < frame.Duration)
				{
					frame.Sounds.Add(new Sound { FileName = sound.File, XOffset = 24, YOffset = 32, Tag = time / MotionRig.FrameMilliseconds + 1 });
					break;
				}
				time -= frame.Duration;
			}
		}
	}
}
