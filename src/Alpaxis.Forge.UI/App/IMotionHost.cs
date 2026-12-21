using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;

namespace Alpaxis.Forge.UI.App;

/// <summary>A host that can find people in pictures and videos. Its tasks throw <see cref="InvalidOperationException"/> with a message for the user when they fail.</summary>
public interface IMotionHost
{
	/// <summary>Makes sure the video reader and the pose finder are there, downloading what is missing.</summary>
	Task PrepareMotionAsync(IProgress<string> progress);

	/// <summary>Lets the user pick a video; null when they cancel.</summary>
	Task<string?> PickVideoAsync();

	/// <summary>The length of a video in seconds.</summary>
	Task<double> VideoLengthAsync(string path);

	/// <summary>Finds the body points of the character in a picture, in its pixels.</summary>
	Task<PosePoint[]> FindPoseAsync(PixelImage image);

	/// <summary>Finds the body points of the person in a part of a video, at a number of pictures a second.</summary>
	Task<IReadOnlyList<PosePoint[]>> ReadMotionAsync(string path, double start, double length, int rate, IProgress<double> progress);
}
