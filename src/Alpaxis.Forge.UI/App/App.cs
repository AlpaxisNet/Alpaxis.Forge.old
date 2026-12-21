using System;
using System.Collections.Generic;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>The editor as a whole: the open documents, the chrome around them and every dialog.</summary>
public sealed partial class ForgeEditor : IThemedScreen
{
	private readonly Dictionary<string, ButtonState> _btn = [];
	private readonly Dictionary<string, PointerArea> _areas = [];
	private readonly Dictionary<string, InputState> _inputs = [];
	private readonly TabBarState _tabBar = new();
	private string _shownTitle = "";
	private Palette _theme = Palette.Default;
	private Metrics _metrics = Metrics.Default;
	private ColorRemap _remap = ColorRemap.None;
	private int _tabsBottom;
	private string _status = "";
	private int _frameNo;
	private bool _maximized;
	private int _winW;
	private int _winH;

	/// <summary>Makes the editor.</summary>
	/// <param name="host">The program that hosts it.</param>
	/// <param name="storage">The files it works on.</param>
	/// <param name="assets">The program's data.</param>
	public ForgeEditor(IForgeHost host, IForgeStorage storage, AssetCatalog assets)
	{
		Host = host;
		Storage = storage;
		Assets = assets;
		if (host.SettingsFolder != "")
			assets.Cache = new FileNameCache(System.IO.Path.Combine(host.SettingsFolder, FileNameStore));
		Art = new LevelArt(assets);
		_tabBar.DragFrom = -1;
		ApplyDefaultSettings();
		var level = new LevelDocument(assets, Art) { Zoom = 2, CenterPending = true };
		Docs.Add(new Doc { Kind = DocKind.Level, Title = "new 1.nw", Level = level });
		Active = 0;
		_reloadTimer = new System.Threading.Timer(_ =>
		{
			if (AutoReload)
				Host.RequestFrame();
		}, null, 1000, 1000);
	}

	private readonly System.Threading.Timer _reloadTimer;

	/// <summary>The host program.</summary>
	public IForgeHost Host { get; }

	/// <summary>The files the editor works on.</summary>
	public IForgeStorage Storage { get; }

	/// <summary>The program's data.</summary>
	public AssetCatalog Assets { get; }

	/// <summary>What objects of a level look like.</summary>
	public LevelArt Art { get; }

	/// <summary>The open documents.</summary>
	public List<Doc> Docs { get; } = [];

	/// <summary>The index of the active document, or -1.</summary>
	public int Active
	{
		get => _active;
		set
		{
			var doc = value >= 0 && value < Docs.Count ? Docs[value] : null;
			if (!ReferenceEquals(doc, _activeDoc))
				ResetLevelSelection();
			_active = value;
			_activeDoc = doc;
		}
	}
	private int _active;
	private Doc? _activeDoc;

	/// <summary>The palette in force.</summary>
	public Palette Theme => _theme;

	/// <summary>The sizes of the chrome.</summary>
	public Metrics Metrics => _metrics;

	/// <summary>The translation of stock colours to the colour scheme.</summary>
	public ColorRemap Remap => _remap;

	/// <summary>The text of the status bar.</summary>
	public string Status
	{
		get => _status;
		set => _status = value;
	}

	/// <summary>Whether the screen must be redrawn continuously.</summary>
	public bool ShouldAnimate()
	{
		if (PlayMode)
			return true;
		if (Active >= 0 && Active < Docs.Count)
		{
			var doc = Docs[Active];
			if (doc.Kind == DocKind.Particle || doc is { Kind: DocKind.Gani, GaniView.Playing: true })
				return true;
		}
		return false;
	}

	/// <summary>The level document of the active tab, or null.</summary>
	public LevelDocument? ActiveLevel() => Active < 0 || Active >= Docs.Count ? null : Docs[Active].Level;

	/// <summary>Opens a document as a new tab.</summary>
	public void OpenDocument(Doc doc)
	{
		Docs.Add(doc);
		Active = Docs.Count - 1;
	}

	/// <summary>Opens a tab for a level.</summary>
	public void AddLevelTab(LevelDocument level) => OpenDocument(new Doc { Kind = DocKind.Level, Title = level.Title, Level = level });

	/// <summary>Closes a tab.</summary>
	public void CloseDoc(int index)
	{
		if (index < 0 || index >= Docs.Count)
			return;
		var active = Active >= 0 && Active < Docs.Count ? Docs[Active] : null;
		Docs.RemoveAt(index);
		if (Docs.Count == 0)
		{
			Active = -1;
			return;
		}
		if (active is not null)
		{
			var position = Docs.IndexOf(active);
			if (position >= 0)
			{
				Active = position;
				return;
			}
		}
		if (Active >= Docs.Count)
			Active = Docs.Count - 1;
	}

	/// <summary>Moves a tab to another position.</summary>
	public void MoveDoc(int from, int to)
	{
		if (from < 0 || from >= Docs.Count || to < 0 || to >= Docs.Count || from == to)
			return;
		var active = Active >= 0 && Active < Docs.Count ? Docs[Active] : null;
		var doc = Docs[from];
		Docs.RemoveAt(from);
		if (to > Docs.Count)
			to = Docs.Count;
		Docs.Insert(to, doc);
		if (active is not null)
		{
			var position = Docs.IndexOf(active);
			if (position >= 0)
				Active = position;
		}
	}

	/// <summary>Draws one frame.</summary>
	public void Draw(UiContext c)
	{
		_frameNo++;
		var frameStart = DateTime.UtcNow;
		PollFileChanges();
		var window = c.Frame.Window;
		_winW = window.Dx;
		_winH = window.Dy;
		c.Fill(window, _theme.WindowBg);
		SyncTitle();
		var titleHeight = 0;
		if (Host.DrawsTitleBar)
		{
			titleHeight = c.Dp(_metrics.TitleBarHeight);
			c.MarkRect("titlebar", RectI.From(0, 0, window.Max.X, titleHeight));
			DrawTitleBar(c, RectI.From(0, 0, window.Max.X, titleHeight));
		}
		var body = RectI.From(0, titleHeight, window.Max.X, window.Max.Y);
		if (c.Frame.Router.PressedThisFrame)
			c.Frame.Focus(null);
		if (c.Frame.Keys.Focus is null)
			c.Frame.Focus(this);
		HandlePlayKeys(c);
		DrawDocument(c, body);
		DrawOverlays(c, window);
		HandleResize(c, window);
		DrawPaletteGhost(c, window);
		if (PlayMode)
			DrawPlayOverlays(c, window);
		if (PlayMode)
			c.WithClip(_playArea, () => DrawPlayMenu(c, _playArea));
		DrawTutorial(c, window);
		CaptureTabPreview(c, new PointI(window.Dx, window.Dy));
		DrawTabDragPreview(c);
		c.DrawTooltip(window);
		DrawPerfOverlay(c, window);
		if (ShouldAnimate())
			c.Invalidate();
		RecordPerf(frameStart, (DateTime.UtcNow - frameStart).TotalMilliseconds);
	}

	/// <summary>Names the window after the active document.</summary>
	private void SyncTitle()
	{
		SyncDocTitles();
		var title = "Alpaxis Forge";
		if (Active >= 0 && Active < Docs.Count && Docs[Active].Title != "")
			title = Docs[Active].Title;
		if (title != _shownTitle)
			Host.SetTitle(title);
		_shownTitle = title;
	}

	private void DrawDocument(UiContext c, RectI body)
	{
		if (Docs.Count == 0)
		{
			var barHeight = c.Dp(52);
			DrawMainToolbar(c, RectI.From(body.Min.X, body.Min.Y, body.Max.X, body.Min.Y + barHeight));
			DrawEmpty(c, RectI.From(body.Min.X, body.Min.Y + barHeight, body.Max.X, body.Max.Y));
			return;
		}
		var doc = Docs[Active];
		if (PlayMode && !ReferenceEquals(doc.Level, PlayingLevel))
			EndPlay();
		if (PlayMode && !(PlayBypass && ActiveLevel() == PlayingLevel))
		{
			var y = body.Min.Y;
			var barHeight = c.Dp(52);
			var tabHeight = c.Dp(32);
			DrawMainToolbar(c, RectI.From(body.Min.X, y, body.Max.X, y + barHeight));
			y += barHeight;
			DrawDocTabs(c, RectI.From(body.Min.X, y, body.Max.X, y + tabHeight));
			y += tabHeight;
			DrawPlay(c, RectI.From(body.Min.X, y, body.Max.X, body.Max.Y));
		}
		else if (doc.Kind == DocKind.Level)
		{
			DrawLevel(c, body);
		}
		else if (doc.Kind == DocKind.Gani)
		{
			DrawGani(c, body);
		}
		else if (doc.Kind == DocKind.Script)
		{
			DrawScript(c, body);
		}
		else
		{
			var y = body.Min.Y;
			var barHeight = c.Dp(52);
			var tabHeight = c.Dp(32);
			DrawMainToolbar(c, RectI.From(body.Min.X, y, body.Max.X, y + barHeight));
			y += barHeight;
			DrawDocTabs(c, RectI.From(body.Min.X, y, body.Max.X, y + tabHeight));
			y += tabHeight;
			DrawUtility(c, RectI.From(body.Min.X, y, body.Max.X, body.Max.Y), doc);
		}
	}

	private void DrawEmpty(UiContext c, RectI rect)
	{
		c.Fill(rect, _theme.WindowBg);
		var box = Centered(rect, c.Dp(420), c.Dp(190));
		c.Fill(box, c.Th.Panel);
		c.Stroke(box, 2, c.Th.Border);
		c.Text(RectI.From(box.Min.X, box.Min.Y + 24, box.Max.X, box.Min.Y + 56), "No documents open", 20, c.Th.TextDim, TextAlign.Center);
		var width = c.Dp(150);
		var height = c.Dp(32);
		if (c.Button(Bs("emptyNew"), RectI.From(box.Min.X + 30, box.Min.Y + 90, box.Min.X + 30 + width, box.Min.Y + 90 + height), "New Level", new ButtonOptions { Kind = ButtonKind.Dialog }))
		{
			var level = new LevelDocument(Assets, Art);
			level.CenterView(900, 620);
			AddLevelTab(level);
		}
		if (c.Button(Bs("emptyOpen"), RectI.From(box.Max.X - 30 - width, box.Min.Y + 90, box.Max.X - 30, box.Min.Y + 90 + height), "Open File", new ButtonOptions { Kind = ButtonKind.Dialog }))
			OpenNativeFile();
	}

	/// <summary>The rectangle of a size centred in another, no larger than the other less 20 pixels each way.</summary>
	public static RectI Centered(RectI outer, int width, int height)
	{
		if (height > outer.Dy - 20)
			height = outer.Dy - 20;
		if (width > outer.Dx - 20)
			width = outer.Dx - 20;
		var x = outer.Min.X + (outer.Dx - width) / 2;
		var y = outer.Min.Y + (outer.Dy - height) / 2;
		return RectI.From(x, y, x + width, y + height);
	}

	/// <summary>The state of the button with an id.</summary>
	public ButtonState Bs(string id)
	{
		if (!_btn.TryGetValue(id, out var state))
			_btn[id] = state = new ButtonState { Name = id };
		return state;
	}

	/// <summary>The pointer area with an id.</summary>
	public PointerArea Area(string id)
	{
		if (!_areas.TryGetValue(id, out var area))
			_areas[id] = area = new PointerArea();
		return area;
	}

	/// <summary>The text field with an id.</summary>
	public InputState Input(string id)
	{
		if (!_inputs.TryGetValue(id, out var state))
			_inputs[id] = state = new InputState();
		return state;
	}

	/// <summary>A bundled icon, tinted when it is only a shape; null when there is none.</summary>
	public PixelImage? Icon(string name, Rgba color) => Assets.Image("icons/" + name + ".png") ?? Assets.IconTinted(name, 64, color);
}
