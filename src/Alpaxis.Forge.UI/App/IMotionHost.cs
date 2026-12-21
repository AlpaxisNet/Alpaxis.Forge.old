using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;

namespace Alpaxis.Forge.UI.App;

/// <summary>A picture of a video while it is read.</summary>
/// <param name="Done">How much of the part is read, from 0 to 1.</param>
/// <param name="Width">The width of the picture.</param>
/// <param name="Height">The height of the picture.</param>
/// <param name="Rgb">Its pixels, three bytes each.</param>
/// <param name="Pose">The person's points in its pixels.</param>
public sealed record MotionPicture(double Done, int Width, int Height, byte[] Rgb, PosePoint[] Pose);

/// <summary>A place on the person to follow.</summary>
/// <param name="Time">The time in the video, in seconds.</param>
/// <param name="X">The place across in the picture.</param>
/// <param name="Y">The place down in the picture.</param>
public sealed record MotionPick(double Time, double X, double Y);

/// <summary>A host that can find people in pictures and videos. Its tasks throw <see cref="InvalidOperationException"/> with a message for the user when they fail.</summary>
public interface IMotionHost
{
	/// <summary>Makes sure the video reader and the pose finder are there, downloading what is missing.</summary>
	Task PrepareMotionAsync(IProgress<string> progress);

	/// <summary>Lets the user pick a video, a gani, an image or a motion setup and returns its path; null when they cancel.</summary>
	Task<string?> PickMotionFileAsync();

	/// <summary>The length of a video in seconds.</summary>
	Task<double> VideoLengthAsync(string path);

	/// <summary>Finds the body points of the character in a picture, in its pixels.</summary>
	Task<PosePoint[]> FindPoseAsync(PixelImage image);

	/// <summary>Finds the body points of the person in a part of a video, at a number of pictures a second; the picks tell which person to follow from their time on.</summary>
	Task<IReadOnlyList<PosePoint[]>> ReadMotionAsync(string path, double start, double length, int rate, IReadOnlyList<MotionPick> picks, IProgress<MotionPicture> progress);
}
