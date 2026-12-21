using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>The view state of one animation document: what is selected, the zoom, the panels and the undo history.</summary>
public sealed class GaniView
{
	/// <summary>The zoom steps the canvas moves along.</summary>
	public static readonly double[] Zooms = [0.25, 0.3, 0.35, 0.4, 0.5, 0.75, 1, 2, 3, 4, 8, 12, 16, 24, 32, 48, 64];

	/// <summary>The frame shown.</summary>
	public int Frame { get; set; }

	/// <summary>The direction edited: 0 up, 1 left, 2 down, 3 right.</summary>
	public int Dir { get; set; } = 2;

	/// <summary>The canvas zoom.</summary>
	public double Zoom { get; set; } = 1;

	/// <summary>The horizontal pan of the canvas.</summary>
	public int PanX { get; set; }

	/// <summary>The vertical pan of the canvas.</summary>
	public int PanY { get; set; }

	/// <summary>Whether the canvas is being panned.</summary>
	public bool Panning { get; set; }

	/// <summary>Where the pan started.</summary>
	public PointI PanStart { get; set; }

	/// <summary>The pan at the start of the drag.</summary>
	public int PanBaseX { get; set; }

	/// <summary>The pan at the start of the drag.</summary>
	public int PanBaseY { get; set; }

	/// <summary>Whether the animation plays.</summary>
	public bool Playing { get; set; }

	/// <summary>When playing started.</summary>
	public DateTime PlayStart { get; set; }

	/// <summary>The selected sprite.</summary>
	public int Selected { get; set; } = -1;

	/// <summary>Whether the four directions are shown at once.</summary>
	public bool Split { get; set; }

	/// <summary>Whether the neighbour frames are shown faintly.</summary>
	public bool Onion { get; set; }

	/// <summary>Whether the pixel grid is shown.</summary>
	public bool PixelGrid { get; set; }

	/// <summary>Whether several pieces can be selected.</summary>
	public bool Mirror { get; set; }

	/// <summary>Whether the side panels are hidden.</summary>
	public bool PanelsHidden { get; set; }

	/// <summary>Whether the history list is shown.</summary>
	public bool HistoryLog { get; set; } = true;

	/// <summary>Whether the movie defaults are open.</summary>
	public bool MovieDefaultsOpen { get; set; }

	/// <summary>Whether the ani defaults are open.</summary>
	public bool DefaultsOpen { get; set; }

	/// <summary>The movie field being edited.</summary>
	public string MovieEdit { get; set; } = "";

	/// <summary>The sounds of a movie that played already.</summary>
	public Dictionary<string, bool> MovieSfx { get; set; } = [];

	/// <summary>The movie time in frames.</summary>
	public double MovieTime { get; set; }

	/// <summary>The frame under the timeline pointer.</summary>
	public int TimelineFrame { get; set; } = -1;

	/// <summary>The frame whose duration field is shown.</summary>
	public int FrameFieldFrame { get; set; } = -1;

	/// <summary>The sprite armed for insertion.</summary>
	public int InsertSprite { get; set; } = -1;

	/// <summary>Where the armed sprite is shown.</summary>
	public int InsertX { get; set; }

	/// <summary>Where the armed sprite is shown.</summary>
	public int InsertY { get; set; }

	/// <summary>Whether the pointer is over the canvas while inserting.</summary>
	public bool InsertHover { get; set; }

	/// <summary>Whether the insertion started from the sprite list.</summary>
	public bool InsertFromList { get; set; }

	/// <summary>Where the canvas was drawn.</summary>
	public RectI CanvasRect { get; set; }

	/// <summary>The scroll of the sprite list.</summary>
	public ScrollState SpriteScroll { get; } = new();

	/// <summary>The scroll of the sprite picker.</summary>
	public ScrollState SpritePickScroll { get; } = new();

	/// <summary>The scroll of the timeline.</summary>
	public ScrollState TimelineScroll { get; } = new();

	/// <summary>The zoom of the timeline.</summary>
	public double TimelineZoom { get; set; } = 1;

	/// <summary>The text fields of the side panels by key.</summary>
	public Dictionary<string, InputState> Inputs { get; set; } = [];

	/// <summary>The sliders of the sprite panel.</summary>
	public SliderState[] SpriteSliders { get; } = [new(), new(), new(), new()];

	/// <summary>The slider of the timeline.</summary>
	public SliderState TimelineSlider { get; } = new();

	/// <summary>The states before each edit.</summary>
	public List<Animation> Undo { get; set; } = [];

	/// <summary>The states undone.</summary>
	public List<Animation> Redo { get; set; } = [];

	/// <summary>A description for each undo state.</summary>
	public List<string> UndoDesc { get; set; } = [];

	/// <summary>The copied frame.</summary>
	public Alpaxis.Forge.Gani.Frame? Clipboard { get; set; }

	/// <summary>The selected movie item.</summary>
	public int MovieSel { get; set; }

	/// <summary>The text fields of the movie panel.</summary>
	public Dictionary<string, InputState> MovieInputs { get; set; } = [];

	/// <summary>The scroll of the movie panel.</summary>
	public ScrollState MovieScroll { get; } = new();

	/// <summary>The content height of the movie panel.</summary>
	public int MovieMax { get; set; }

	/// <summary>Whether a movie item is being dragged.</summary>
	public bool MovieDrag { get; set; }

	/// <summary>The item being dragged.</summary>
	public int MovieDragId { get; set; } = -1;

	/// <summary>The item position at the start of the drag.</summary>
	public double MovieDragBaseX { get; set; }

	/// <summary>The item position at the start of the drag.</summary>
	public double MovieDragBaseY { get; set; }

	/// <summary>The last dragged x.</summary>
	public double MovieDragLastX { get; set; }

	/// <summary>The last dragged y.</summary>
	public double MovieDragLastY { get; set; }

	/// <summary>Where the item drag started.</summary>
	public PointI MovieDragStart { get; set; }

	/// <summary>Whether the drag snapped.</summary>
	public bool MovieDragSnapped { get; set; }

	/// <summary>Whether the sprite dialog is open.</summary>
	public bool SpriteDialog { get; set; }

	/// <summary>Whether the dialog edits a sprite rather than adding one.</summary>
	public bool SpriteEdit { get; set; }

	/// <summary>The sprite the dialog edits.</summary>
	public int SpriteSel { get; set; }

	/// <summary>The text fields of the sprite dialog.</summary>
	public Dictionary<string, InputState> SpriteInputs { get; set; } = [];

	/// <summary>The source chosen in the sprite dialog.</summary>
	public int SpriteSource { get; set; }

	/// <summary>The zoom of the sprite dialog's picture.</summary>
	public int SpriteZoom { get; set; }

	/// <summary>Where the selection drag started.</summary>
	public PointI SpriteDragFrom { get; set; }

	/// <summary>Whether the selection is dragged.</summary>
	public bool SpriteDragging { get; set; }

	/// <summary>The preview rectangle of the sprite panel.</summary>
	public RectI SpritePreview { get; set; }

	/// <summary>The selected attachment.</summary>
	public int SpriteAttachSel { get; set; } = -1;

	/// <summary>Whether an attachment is dragged.</summary>
	public bool AttachDrag { get; set; }

	/// <summary>The attachment dragged.</summary>
	public int AttachDragIdx { get; set; }

	/// <summary>Where the attachment drag started.</summary>
	public PointI AttachDragStart { get; set; }

	/// <summary>The attachment offset at the start.</summary>
	public int AttachStartX { get; set; }

	/// <summary>The attachment offset at the start.</summary>
	public int AttachStartY { get; set; }

	/// <summary>The scale of the sprite dialog's picture.</summary>
	public double SpriteImgScale { get; set; }

	/// <summary>Where the sprite dialog's picture is.</summary>
	public PointI SpriteImgAt { get; set; }

	/// <summary>The scroll of the settings panel.</summary>
	public ScrollState SettingsScroll { get; } = new();

	/// <summary>The scroll of the sprite edit panel.</summary>
	public ScrollState SpriteEditScroll { get; } = new();

	/// <summary>The content height of the sprite edit panel.</summary>
	public int SpriteEditH { get; set; }

	/// <summary>The content height of the settings panel.</summary>
	public int SettingsH { get; set; }

	/// <summary>Whether the sprite list scrolls to the selection.</summary>
	public bool ScrollToSel { get; set; }

	/// <summary>The last frame whose sound played.</summary>
	public int LastSoundFrame { get; set; }

	/// <summary>The selected piece.</summary>
	public int PieceSel { get; set; } = -1;

	/// <summary>The selected pieces.</summary>
	public HashSet<int> PieceSelSet { get; set; } = [];

	/// <summary>The positions of the pieces at the start of a drag.</summary>
	public Dictionary<int, PointI> PieceStartPos { get; set; } = [];

	/// <summary>Whether pieces are dragged.</summary>
	public bool PieceDrag { get; set; }

	/// <summary>Where the piece drag started.</summary>
	public PointI PieceDragStart { get; set; }

	/// <summary>The piece x at the start of a drag.</summary>
	public int PieceStartX { get; set; }

	/// <summary>The piece y at the start of a drag.</summary>
	public int PieceStartY { get; set; }

	/// <summary>The transform in progress: 0 none, 1 scale, 2 rotate.</summary>
	public int TransformMode { get; set; }

	/// <summary>The piece transformed.</summary>
	public int TransformPiece { get; set; }

	/// <summary>The sprite transformed.</summary>
	public int TransformSprite { get; set; }

	/// <summary>The centre of the transform.</summary>
	public PointI TransformCenter { get; set; }

	/// <summary>Where the transform started.</summary>
	public PointI TransformStart { get; set; }

	/// <summary>The angle at the start.</summary>
	public double TransformAngle { get; set; }

	/// <summary>The rotation at the start.</summary>
	public double TransformRot { get; set; }

	/// <summary>The x scale at the start.</summary>
	public double TransformXScale { get; set; }

	/// <summary>The y scale at the start.</summary>
	public double TransformYScale { get; set; }

	/// <summary>Whether a selection box is dragged.</summary>
	public bool BoxSelecting { get; set; }

	/// <summary>The corner the box started at.</summary>
	public PointI BoxStart { get; set; }

	/// <summary>The opposite corner.</summary>
	public PointI BoxEnd { get; set; }

	/// <summary>The frame the piece selection belongs to.</summary>
	public int SelFrame { get; set; } = -2;

	/// <summary>The direction the piece selection belongs to.</summary>
	public int SelDir { get; set; } = -2;

	/// <summary>The frame being dragged in the timeline.</summary>
	public int FrameDrag { get; set; }

	/// <summary>Where the frame drag started.</summary>
	public int FrameDragX { get; set; }

	/// <summary>Whether the frame drag moved.</summary>
	public bool FrameDragActive { get; set; }

	/// <summary>The wheel area of the settings panel.</summary>
	public WheelArea SettingsWheel { get; } = new();

	/// <summary>The wheel area of the sprite edit panel.</summary>
	public WheelArea SpriteEditWheel { get; } = new();

	/// <summary>The wheel area of the movie panel.</summary>
	public WheelArea MovieWheel { get; } = new();

	/// <summary>The selected sound.</summary>
	public int SoundSel { get; set; }

	/// <summary>Moves along the zoom list keeping the point under the pointer (relative to the view centre) in place.</summary>
	public void ZoomStep(int steps, PointI at)
	{
		var i = 0;
		while (i < Zooms.Length - 1 && Zooms[i] < Zoom)
			i++;
		var next = Zooms[Math.Clamp(i + steps, 0, Zooms.Length - 1)];
		var ratio = next / Zoom;
		PanX = at.X - Alpaxis.Forge.Numerics.GoMath.RoundToInt((at.X - PanX) * ratio);
		PanY = at.Y - Alpaxis.Forge.Numerics.GoMath.RoundToInt((at.Y - PanY) * ratio);
		Zoom = next;
	}

	/// <summary>The screen position of the animation origin for the direction edited; split view gives each direction a quadrant.</summary>
	public PointI ViewCenter(RectI r, Animation animation, int effectiveDir)
	{
		var at = new PointI(r.Min.X + r.Dx / 2, r.Min.Y + r.Dy / 2);
		if (Split && !animation.SingleDir)
			at = new PointI(r.Min.X + effectiveDir % 2 * (r.Dx / 2) + r.Dx / 4, r.Min.Y + effectiveDir / 2 * (r.Dy / 2) + r.Dy / 4);
		return at + new PointI(PanX, PanY);
	}
}
