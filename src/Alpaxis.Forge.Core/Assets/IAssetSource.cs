using System.Collections.Generic;

namespace Alpaxis.Forge.Assets;

/// <summary>The program's own data files: images, animations, levels, sounds, fonts and icons.</summary>
public interface IAssetSource
{
	/// <summary>Reads a file by its path below the data folder, using forward slashes; null when there is none.</summary>
	byte[]? Read(string name);

	/// <summary>Lists the files directly inside a folder, as paths below the data folder, sorted.</summary>
	IReadOnlyList<string> ListFiles(string folder);
}
