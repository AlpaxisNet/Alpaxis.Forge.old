using System.Collections.Generic;
using Alpaxis.Forge.Imaging;

namespace Alpaxis.Forge.Assets;

/// <summary>A decoded animated GIF: whole frames and their delays.</summary>
/// <param name="Frames">The frames, each fully composited.</param>
/// <param name="Delays">How long each frame shows, in milliseconds.</param>
public sealed record GifAnimation(IReadOnlyList<PixelImage> Frames, IReadOnlyList<int> Delays)
{
	/// <summary>The frame visible after an elapsed time in milliseconds.</summary>
	public int FrameAt(double milliseconds)
	{
		if (Frames.Count == 0)
			return 0;
		var total = 0;
		foreach (var delay in Delays)
			total += delay;
		if (total <= 0)
			return 0;
		var time = (int)milliseconds % total;
		for (var index = 0; index < Delays.Count; index++)
		{
			if (time < Delays[index])
				return index;
			time -= Delays[index];
		}
		return Frames.Count - 1;
	}
}
