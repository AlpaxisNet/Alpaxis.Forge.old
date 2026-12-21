using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using System;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Drawing;

/// <summary>What the level view draws besides the tiles.</summary>
public sealed class RenderOptions
{
	/// <summary>The tile grid.</summary>
	public bool ShowGrid { get; set; }

	/// <summary>Links.</summary>
	public bool ShowLinks { get; set; }

	/// <summary>Signs.</summary>
	public bool ShowSigns { get; set; }

	/// <summary>NPCs and baddies.</summary>
	public bool ShowNpcs { get; set; }

	/// <summary>Fading of inactive layers.</summary>
	public bool Fade { get; set; }

	/// <summary>The tile under the pointer, horizontally.</summary>
	public int HoverX { get; set; }

	/// <summary>The tile under the pointer, vertically.</summary>
	public int HoverY { get; set; }

	/// <summary>Whether the tile under the pointer is outlined.</summary>
	public bool ShowHover { get; set; }

	/// <summary>The tile selection to draw.</summary>
	public TileSelection Selection { get; set; }

	/// <summary>Whether the selection has handles.</summary>
	public bool SelectionHandles { get; set; }

	/// <summary>The colour around the level; alpha 0 means the palette's.</summary>
	public Rgba Void { get; set; }

	/// <summary>Whether the flowers are animated.</summary>
	public bool PlayFlowers { get; set; }

	/// <summary>The time of the flower animation in seconds.</summary>
	public double FlowerTime { get; set; }

	/// <summary>Whether pictures are smoothed.</summary>
	public bool Smooth { get; set; }

	/// <summary>Whether NPCs without a picture show a placeholder.</summary>
	public bool ShowPlaceholders { get; set; }

	/// <summary>Whether GIF pictures are animated.</summary>
	public bool GifAnimations { get; set; }

	/// <summary>The time of the GIF animation in seconds.</summary>
	public double GifTime { get; set; }

	/// <summary>Whether character NPCs are hidden.</summary>
	public bool HideCharacters { get; set; }

	/// <summary>When set, the NPCs inside <see cref="NpcOverrideArea"/> are drawn from this list instead of from the level.</summary>
	public List<LevelObject>? NpcOverride { get; set; }

	/// <summary>The area in tiles whose NPCs <see cref="NpcOverride"/> replaces.</summary>
	public RectI NpcOverrideArea { get; set; }

	/// <summary>Whether chests are hidden.</summary>
	public bool HideChests { get; set; }

	/// <summary>The size of nicknames.</summary>
	public int NickSize { get; set; }

	/// <summary>The size of chat text.</summary>
	public int ChatSize { get; set; }

	/// <summary>Drawn after the grid and objects, below the selection.</summary>
	public Action? BelowSelection { get; set; }

	/// <summary>When set, NPCs and baddies are depth sorted and this is drawn among them.</summary>
	public Action? Actor { get; set; }

	/// <summary>Things drawn among the depth sorted objects, each with its depth.</summary>
	public List<(double Depth, Action Draw)>? Live { get; set; }

	/// <summary>When set, says which objects are left out.</summary>
	public Func<LevelObject, bool>? Hides { get; set; }

	/// <summary>When set, says which chests are drawn open.</summary>
	public Func<LevelObject, bool>? Opened { get; set; }

	/// <summary>The depth the actor is drawn at.</summary>
	public double ActorDepth { get; set; }
}
