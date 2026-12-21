using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Whether a dialog that takes over the keyboard is open.</summary>
	private bool AnyModal() => AnyDialogOpen() || _shotOpen || UpdateOpen;


	/// <summary>The x position of the player in play mode.</summary>
	public double PlayX { get; set; }

	/// <summary>The y position of the player in play mode.</summary>
	public double PlayY { get; set; }
}
