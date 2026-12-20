using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Alpaxis.Forge.Particles;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>What a visual editor input shows, so that its text is dropped once it belongs to something else.</summary>
/// <param name="System">The system.</param>
/// <param name="Selected">The selected particle type.</param>
/// <param name="Modifier">The selected modifier.</param>
/// <param name="Particles">How many particle types there are.</param>
/// <param name="Modifiers">How many modifiers there are.</param>
internal readonly record struct ParticleBinding(ParticleSystem? System, int Selected, int Modifier, int Particles, int Modifiers);

/// <summary>The state of the particle emulator: the running system, the views onto it and the editors of its configuration.</summary>
public sealed class ParticleView
{
	/// <summary>The system that is running; null until the emulator is first shown.</summary>
	public ParticleSystem? System { get; set; }

	/// <summary>The index of the preset the system was made from; -1 when it comes from script text.</summary>
	public int Preset { get; set; }

	/// <summary>The tile under the pointer in the preview, which scripts read as mousex and mousey.</summary>
	public (double X, double Y) MouseTile { get; set; }

	/// <summary>The zoom of the preview.</summary>
	public double Zoom { get; set; }

	/// <summary>The horizontal shift of the preview, in pixels.</summary>
	public double PanX { get; set; }

	/// <summary>The vertical shift of the preview, in pixels.</summary>
	public double PanY { get; set; }

	/// <summary>Whether the preview is being dragged.</summary>
	public bool Grabbed { get; set; }

	/// <summary>The shift of the preview when the drag started.</summary>
	public (double X, double Y) GrabPan { get; set; }

	/// <summary>The background of the preview; fully transparent means the default.</summary>
	public Rgba Bg { get; set; }

	/// <summary>When the preview was last advanced.</summary>
	public DateTime Last { get; set; }

	/// <summary>The script editor.</summary>
	public CodeEditorState? Code { get; set; }

	/// <summary>The text the script editor held when it was last read or filled.</summary>
	public string CodeSeen { get; set; } = "";

	/// <summary>Whether the raw script is shown at the left.</summary>
	public bool ShowCode { get; set; }

	/// <summary>Whether the node graph is shown at the left.</summary>
	public bool NodeGraph { get; set; }

	/// <summary>The node graph.</summary>
	public ParticleGraph? Graph { get; set; }

	/// <summary>The configuration as text when the script was last written from it.</summary>
	public string Synced { get; set; } = "";

	/// <summary>The system the script was last written from.</summary>
	public ParticleSystem? SyncedFor { get; set; }

	/// <summary>The scroll of the visual editor.</summary>
	public ScrollState VisualScroll { get; } = new();

	/// <summary>The height of the content of the visual editor.</summary>
	public int VisualHeight { get; set; }

	/// <summary>Reads the wheel over the visual editor.</summary>
	public WheelArea VisualWheel { get; } = new();

	/// <summary>The selected particle type.</summary>
	public int Selected { get; set; }

	/// <summary>The selected modifier.</summary>
	public int ModSel { get; set; }

	/// <summary>The scroll of the list of modifiers.</summary>
	public ScrollState ModScroll { get; } = new();

	/// <summary>The pixels of the preview.</summary>
	public byte[]? Pixels { get; set; }

	/// <summary>The width of the preview picture.</summary>
	public int ViewWidth { get; set; }

	/// <summary>The height of the preview picture.</summary>
	public int ViewHeight { get; set; }

	/// <summary>What each visual editor input showed last.</summary>
	internal Dictionary<string, ParticleBinding> Bound { get; } = [];

	/// <summary>Zooms the preview about a point, one wheel step at a time; positive steps zoom out.</summary>
	public void ZoomAt(double x, double y, int steps)
	{
		for (; steps != 0; steps -= Math.Max(-1, Math.Min(1, steps)))
		{
			var factor = steps > 0 ? 0.9 : 1.1;
			var next = Math.Max(0.1, Math.Min(10, Zoom * factor));
			(PanX, PanY, Zoom) = (x - (x - PanX) / Zoom * next, y - (y - PanY) / Zoom * next, next);
		}
	}
}

/// <summary>The state of the particle emulator as the session keeps it.</summary>
public sealed class ParticleSession
{
	/// <summary>The emitter configuration.</summary>
	[JsonPropertyName("config")]
	public ParticleConfig Config { get; set; } = new();

	/// <summary>The script text, when the script editor was in use.</summary>
	[JsonPropertyName("code")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? Code { get; set; }

	/// <summary>Whether the raw script was shown.</summary>
	[JsonPropertyName("showCode")]
	public bool ShowCode { get; set; }

	/// <summary>Whether the node graph was shown.</summary>
	[JsonPropertyName("nodeGraph")]
	public bool NodeGraph { get; set; }

	/// <summary>The preset.</summary>
	[JsonPropertyName("preset")]
	public int Preset { get; set; }

	/// <summary>The selected particle type.</summary>
	[JsonPropertyName("selected")]
	public int Selected { get; set; }

	/// <summary>The selected modifier.</summary>
	[JsonPropertyName("modSelected")]
	public int ModSelected { get; set; }

	/// <summary>The zoom of the preview.</summary>
	[JsonPropertyName("zoom")]
	public double Zoom { get; set; }

	/// <summary>The horizontal shift of the preview.</summary>
	[JsonPropertyName("panX")]
	public double PanX { get; set; }

	/// <summary>The vertical shift of the preview.</summary>
	[JsonPropertyName("panY")]
	public double PanY { get; set; }

	/// <summary>The background of the preview.</summary>
	[JsonPropertyName("bg")]
	public Rgba Bg { get; set; }

	/// <summary>The node graph.</summary>
	[JsonPropertyName("graph")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public ParticleGraph? Graph { get; set; }
}

/// <summary>The JSON shapes of the particle emulator, described at build time so that nothing needs reflection.</summary>
[JsonSerializable(typeof(ParticleSession))]
[JsonSerializable(typeof(ParticleConfig))]
[JsonSerializable(typeof(ParticleGraphSnapshot))]
[JsonSourceGenerationOptions(WriteIndented = false)]
internal sealed partial class ParticleJson : JsonSerializerContext
{
}
