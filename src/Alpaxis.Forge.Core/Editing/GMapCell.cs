using System;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

/// <summary>One member level of an open map; the level is null when its file was not found.</summary>
public sealed class GMapCell
{
	/// <summary>The name the map lists.</summary>
	public string Name { get; set; } = "";

	/// <summary>Column in the map.</summary>
	public int X { get; set; }

	/// <summary>Row in the map.</summary>
	public int Y { get; set; }

	/// <summary>The member's level, or null.</summary>
	public Level? Level { get; set; }

	/// <summary>The file the member was loaded from or last saved to.</summary>
	public string Path { get; set; } = "";

	/// <summary>The bytes last read or written.</summary>
	public byte[]? Saved { get; set; }

	/// <summary>The file name the member is stored under.</summary>
	public string File()
	{
		var extension = GoPath.Ext(Name).ToLowerInvariant();
		return extension is ".nw" or ".graal" or ".zelda" ? Name : Name + ".nw";
	}

	/// <summary>Makes a copy of the cell that holds the same level.</summary>
	public GMapCell Copy() => (GMapCell)MemberwiseClone();
}
