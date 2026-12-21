namespace Alpaxis.Forge.Gani;

/// <summary>A sound played during a frame.</summary>
public sealed class Sound
{
	/// <summary>The sound file.</summary>
	public string FileName { get; set; } = "";

	/// <summary>Horizontal offset in pixels.</summary>
	public double XOffset { get; set; }

	/// <summary>Vertical offset in pixels.</summary>
	public double YOffset { get; set; }

	/// <summary>The time slot of the frame the sound starts in.</summary>
	public int Tag { get; set; }

	/// <summary>Makes an independent copy.</summary>
	public Sound Clone() => (Sound)MemberwiseClone();
}
