using System.Collections.Generic;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>A colour of the level generator's grid.</summary>
/// <param name="R">The red channel.</param>
/// <param name="G">The green channel.</param>
/// <param name="B">The blue channel.</param>
public readonly record struct LgRgb(int R, int G, int B);

/// <summary>The grid of the level generator at one moment, for undo.</summary>
/// <param name="W">The width.</param>
/// <param name="H">The height.</param>
/// <param name="Grid">The colours.</param>
public sealed record LgSnapshot(int W, int H, LgRgb[] Grid);

/// <summary>The preview of the level generator: the generated terrain shown beside the grid.</summary>
public sealed class LgPreview
{
	/// <summary>Whether the preview is open.</summary>
	public bool Show { get; set; }

	/// <summary>Whether the level must be painted again.</summary>
	public bool Stale { get; set; }

	/// <summary>The level shown.</summary>
	public LevelDocument? Editor { get; set; }

	/// <summary>The zoom on top of the fit.</summary>
	public double Zoom { get; set; }

	/// <summary>The pan.</summary>
	public PointI Pan { get; set; }

	/// <summary>Where the pointer was last.</summary>
	public PointI Last { get; set; }

	/// <summary>The pointer area.</summary>
	public PointerArea Area { get; } = new();

	/// <summary>The drawn pieces of the level by chunk, with the revision they show.</summary>
	public Dictionary<PointI, (int Revision, int Detail, ulong Sum, PixelImage Image)> Chunks { get; } = [];
}

/// <summary>The state of the level generator.</summary>
public sealed class LevelGenState
{
	/// <summary>The width of the map in pixels of the grid.</summary>
	public int W { get; set; }

	/// <summary>The height of the map.</summary>
	public int H { get; set; }

	/// <summary>The colours, row by row.</summary>
	public LgRgb[] Grid { get; set; } = [];

	/// <summary>The index in the zoom steps.</summary>
	public int ZoomLevel { get; set; }

	/// <summary>The zoom.</summary>
	public double Zoom { get; set; }

	/// <summary>The horizontal pan.</summary>
	public double PanX { get; set; }

	/// <summary>The vertical pan.</summary>
	public double PanY { get; set; }

	/// <summary>The palette entry being painted.</summary>
	public int Brush { get; set; }

	/// <summary>The grids before the current one.</summary>
	public List<LgSnapshot> Undo { get; set; } = [];

	/// <summary>The grids undone.</summary>
	public List<LgSnapshot> Redo { get; set; } = [];

	/// <summary>Whether a stroke is going on.</summary>
	public bool Painting { get; set; }

	/// <summary>Whether the grid is being panned.</summary>
	public bool Panning { get; set; }

	/// <summary>Where the pan started.</summary>
	public PointI PanStart { get; set; }

	/// <summary>The horizontal pan when it started.</summary>
	public double PanStartX { get; set; }

	/// <summary>The vertical pan when it started.</summary>
	public double PanStartY { get; set; }

	/// <summary>The picture of the grid.</summary>
	public PixelImage? Bitmap { get; set; }

	/// <summary>Whether the picture must be made again.</summary>
	public bool Stale { get; set; }

	/// <summary>Whether the session must be stored.</summary>
	public bool Dirty { get; set; }

	/// <summary>Whether the pointer is over the grid.</summary>
	public bool Hover { get; set; }

	/// <summary>Where the pointer is over the grid.</summary>
	public PointI HoverAt { get; set; }

	/// <summary>The pointer area of the grid.</summary>
	public PointerArea Area { get; } = new();

	/// <summary>Whether the cell grid is drawn.</summary>
	public bool ShowGrid { get; set; }

	/// <summary>Whether the fill tool is active.</summary>
	public bool FillTool { get; set; }

	/// <summary>Whether the info dialog is open.</summary>
	public bool ShowInfo { get; set; }

	/// <summary>The scroll of the info dialog.</summary>
	public ScrollState InfoScroll { get; } = new();

	/// <summary>Whether the generate dialog is open.</summary>
	public bool ShowGenerate { get; set; }

	/// <summary>The folder the world is written to.</summary>
	public string OutputDir { get; set; } = "";

	/// <summary>The start of the level file names.</summary>
	public string Prefix { get; set; } = "";

	/// <summary>Whether the levels link to each other.</summary>
	public bool Links { get; set; }

	/// <summary>The line the generate dialog shows.</summary>
	public string GenStatus { get; set; } = "";

	/// <summary>The preview.</summary>
	public LgPreview Preview { get; } = new();
}

/// <summary>The state of the gmap generator.</summary>
public sealed class GmapGenState
{
	/// <summary>The width in levels.</summary>
	public string W { get; set; } = "";

	/// <summary>The height in levels.</summary>
	public string H { get; set; } = "";

	/// <summary>The column of the centre.</summary>
	public string CX { get; set; } = "";

	/// <summary>The row of the centre.</summary>
	public string CY { get; set; } = "";

	/// <summary>The terrain seed.</summary>
	public string Seed { get; set; } = "";

	/// <summary>The prefix of the file names.</summary>
	public string Name { get; set; } = "";

	/// <summary>The tileset.</summary>
	public string Tileset { get; set; } = "";

	/// <summary>The height of the map terrain.</summary>
	public string Height { get; set; } = "";

	/// <summary>The chaos of the map terrain.</summary>
	public string Chaos { get; set; } = "";

	/// <summary>The height of the level terrain.</summary>
	public string LevH { get; set; } = "";

	/// <summary>The chaos of the level terrain.</summary>
	public string LevChaos { get; set; } = "";

	/// <summary>Whether the levels link to each other.</summary>
	public bool Links { get; set; }

	/// <summary>Whether the map has terrain.</summary>
	public bool Terrain { get; set; }

	/// <summary>Whether the level names use numbers.</summary>
	public bool Numbered { get; set; }

	/// <summary>The text of the template level.</summary>
	public string Template { get; set; } = "";

	/// <summary>The name of the template file.</summary>
	public string TemplateName { get; set; } = "";

	/// <summary>The line the dialog shows.</summary>
	public string Status { get; set; } = "";

	/// <summary>Whether the map is opened after it is generated.</summary>
	public bool OpenAfter { get; set; }

	/// <summary>Whether the status reports a failure.</summary>
	public bool Failed { get; set; }

	/// <summary>Whether the fields were given their first values.</summary>
	public bool Ready { get; set; }

	/// <summary>How far the dialog was dragged.</summary>
	public PointI Offset { get; set; }

	/// <summary>Where in the dialog the drag took hold.</summary>
	public PointI Grab { get; set; }
}

/// <summary>The grid of the setshape editor at one moment, for undo.</summary>
/// <param name="W">The width.</param>
/// <param name="H">The height.</param>
/// <param name="Tiles">The tile types.</param>
public sealed record SetshapeHist(int W, int H, int[] Tiles);

/// <summary>The state of the setshape editor.</summary>
public sealed class SetshapeState
{
	/// <summary>The width in tiles.</summary>
	public int W { get; set; }

	/// <summary>The height in tiles.</summary>
	public int H { get; set; }

	/// <summary>The zoom.</summary>
	public double Zoom { get; set; }

	/// <summary>The tile types, row by row.</summary>
	public int[] Tiles { get; set; } = [];

	/// <summary>The tile type being drawn.</summary>
	public int Selected { get; set; }

	/// <summary>Whether the pencil is active; otherwise the eraser.</summary>
	public bool Pencil { get; set; }

	/// <summary>Whether the grid is drawn.</summary>
	public bool ShowGrid { get; set; }

	/// <summary>The pointer area of the canvas.</summary>
	public PointerArea Area { get; } = new();

	/// <summary>The picture behind the grid.</summary>
	public PixelImage? Background { get; set; }

	/// <summary>The picture the user loaded.</summary>
	public PixelImage? Imported { get; set; }

	/// <summary>The name of the picture.</summary>
	public string BgName { get; set; } = "";

	/// <summary>Whether the output dialog is open.</summary>
	public bool ShowOutput { get; set; }

	/// <summary>Whether the import dialog is open.</summary>
	public bool ShowImport { get; set; }

	/// <summary>Whether the setimgpart dialog is open.</summary>
	public bool ShowSetimg { get; set; }

	/// <summary>Whether the cut mode is on.</summary>
	public bool CutMode { get; set; }

	/// <summary>The generated code.</summary>
	public string Output { get; set; } = "";

	/// <summary>The text field of the import dialog.</summary>
	public CodeEditorState ImportText { get; } = new() { LineNumbers = false };

	/// <summary>Whether the import field was cleared on opening.</summary>
	public bool ImportInit { get; set; }

	/// <summary>The indent of the generated code, in pairs of spaces.</summary>
	public int Indent { get; set; }

	/// <summary>Whether the code is written for the old script language.</summary>
	public bool Gs1 { get; set; }

	/// <summary>The indent slider.</summary>
	public SliderState IndentSlider { get; } = new();

	/// <summary>The left edge of the selection, in picture pixels.</summary>
	public double SelX { get; set; }

	/// <summary>The top edge of the selection.</summary>
	public double SelY { get; set; }

	/// <summary>The width of the selection.</summary>
	public double SelW { get; set; }

	/// <summary>The height of the selection.</summary>
	public double SelH { get; set; }

	/// <summary>Whether a selection exists.</summary>
	public bool SelActive { get; set; }

	/// <summary>What the pointer does to the selection: nothing, draw, move or resize.</summary>
	public int SelMode { get; set; }

	/// <summary>The x where the drag started.</summary>
	public double SelDX { get; set; }

	/// <summary>The y where the drag started.</summary>
	public double SelDY { get; set; }

	/// <summary>The x where the drag is.</summary>
	public double SelEX { get; set; }

	/// <summary>The y where the drag is.</summary>
	public double SelEY { get; set; }

	/// <summary>The handle being dragged, as bits for the edges it moves.</summary>
	public int SelHandle { get; set; }

	/// <summary>The left edge when the drag started.</summary>
	public double SelStartX { get; set; }

	/// <summary>The top edge when the drag started.</summary>
	public double SelStartY { get; set; }

	/// <summary>The width when the drag started.</summary>
	public double SelStartW { get; set; }

	/// <summary>The height when the drag started.</summary>
	public double SelStartH { get; set; }

	/// <summary>Whether the selection snaps.</summary>
	public bool Snap { get; set; }

	/// <summary>Whether the dialog that names a cut is open.</summary>
	public bool ShowSetimgName { get; set; }

	/// <summary>The setimgpart lines made so far.</summary>
	public string SetimgText { get; set; } = "";

	/// <summary>The field that names a cut.</summary>
	public InputState SetimgNameInput { get; } = new();

	/// <summary>The grids before the current one.</summary>
	public List<SetshapeHist> History { get; set; } = [];

	/// <summary>The place in the history.</summary>
	public int HistoryIdx { get; set; }

	/// <summary>Whether the history has its first entry.</summary>
	public bool HistoryInit { get; set; }

	/// <summary>The pan in x.</summary>
	public int PanX { get; set; }

	/// <summary>The pan in y.</summary>
	public int PanY { get; set; }
}

/// <summary>The state of the code beautifier.</summary>
public sealed class BeautifyState
{
	/// <summary>The code to process.</summary>
	public CodeEditorState? Input { get; set; }

	/// <summary>The processed code.</summary>
	public CodeEditorState? Output { get; set; }

	/// <summary>The input editor with its completion and hover help.</summary>
	public ScriptDoc? Script { get; set; }

	/// <summary>Whether the first frame was drawn.</summary>
	public bool Init { get; set; }

	/// <summary>Whether comments are removed.</summary>
	public bool StripComments { get; set; }

	/// <summary>Whether blank lines are removed.</summary>
	public bool StripSpaces { get; set; }

	/// <summary>Whether the code is indented again.</summary>
	public bool EnableBeautify { get; set; }

	/// <summary>The indent: two spaces, four spaces or tab.</summary>
	public int IndentMode { get; set; }

	/// <summary>The language.</summary>
	public int Language { get; set; }
}

/// <summary>The state of the utility screens.</summary>
public sealed class ToolState
{
	/// <summary>The level generator.</summary>
	public LevelGenState LevelGen { get; set; } = new();

	/// <summary>The gmap generator.</summary>
	public GmapGenState GmapGen { get; set; } = new();

	/// <summary>The setshape editor.</summary>
	public SetshapeState Setshape { get; } = new();

	/// <summary>The code beautifier.</summary>
	public BeautifyState Beautify { get; } = new();
}

public sealed partial class ForgeEditor
{
	private readonly ToolState _tool = new();

	/// <summary>The state of the utility screens.</summary>
	public ToolState Tool => _tool;
}
