using System;
using System.Text;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>Reads and writes a level in whichever format its file is in.</summary>
public static class LevelFormat
{
	/// <summary>Parses a text or legacy binary level; the name only appears in the error message.</summary>
	public static Level Decode(byte[] data, string name)
	{
		var start = ByteText.Decode(data.AsSpan(0, Math.Min(data.Length, 64))).TrimStart();
		if (start.StartsWith("GLEVNW01", StringComparison.Ordinal))
			return NwFormat.Decode(data);
		if (data.Length >= 8 && (data[0] == 'G' && data[1] == 'R' || data[0] == 'Z' && data[1] == '3'))
			return LegacyFormat.Decode(data);
		throw new LevelFormatException($"{name}: unknown level format");
	}

	/// <summary>Writes a level back to the format it was read from; text levels lose nothing.</summary>
	public static byte[] Encode(Level level) => level.SourceFormat is "graal" or "zelda" ? LegacyFormat.Encode(level, level.SourceFormat == "zelda") : NwFormat.Encode(level);
}
