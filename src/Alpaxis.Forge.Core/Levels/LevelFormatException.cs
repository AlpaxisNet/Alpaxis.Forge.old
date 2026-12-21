using System;

namespace Alpaxis.Forge.Levels;

/// <summary>Raised when a file is not a level of a known format.</summary>
public sealed class LevelFormatException : Exception
{
	/// <summary>Makes the exception with its message.</summary>
	public LevelFormatException(string message) : base(message)
	{
	}
}
