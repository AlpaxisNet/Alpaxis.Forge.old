using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

/// <summary>One open level document: the level, its tileset, the view onto it, the tool state and the undo history.</summary>
public sealed partial class LevelDocument
{
	/// <summary>The width and height in tiles of one member level of a map.</summary>
	public const int MemberSize = 64;

	private static readonly double[] ZoomSteps = [0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4, 6, 8];

	private readonly List<HistoryState> _undo = [];
	private readonly List<HistoryState> _redo = [];
	private int _revision;
	private string _source = "";
	private string _ownTileset = "";

	/// <summary>Makes a document with a blank level and the default tileset.</summary>
	public LevelDocument(AssetCatalog assets, LevelArt art)
	{
		Assets = assets;
		Art = art;
		Level = Level.Create();
		Name = "untitled.nw";
		TilesetName = "pics1.png";
		LoadTileset();
	}

	private LevelDocument(AssetCatalog assets, LevelArt art, Level level, string name)
	{
		Assets = assets;
		Art = art;
		Level = level;
		Path = name;
		Name = GoPath.Base(name);
		TilesetName = level.TilesetName;
		TilesetType = level.TilesetType;
	}

	/// <summary>The zoom steps of the view.</summary>
	public static IReadOnlyList<double> Zooms => ZoomSteps;

	/// <summary>The pictures the document draws with.</summary>
	public AssetCatalog Assets { get; }

	/// <summary>What the level's objects look like.</summary>
	public LevelArt Art { get; }

	/// <summary>The level, or the merged level of a map.</summary>
	public Level Level { get; set; }

	/// <summary>The file the level is saved to; empty for none.</summary>
	public string Path { get; set; } = "";

	/// <summary>The file name shown as the title.</summary>
	public string Name { get; set; } = "";

	/// <summary>The tileset image file name.</summary>
	public string TilesetName { get; set; } = "";

	/// <summary>The tileset picture.</summary>
	public PixelImage? Tileset { get; set; }

	/// <summary>The tileset type.</summary>
	public int TilesetType { get; set; }

	/// <summary>The view zoom; 0 or less means 1.</summary>
	public double Zoom { get; set; } = 1;

	/// <summary>Horizontal pan in screen pixels.</summary>
	public int PanX { get; set; }

	/// <summary>Vertical pan in screen pixels.</summary>
	public int PanY { get; set; }

	/// <summary>Whether to centre the view on the next draw, once the canvas size is known.</summary>
	public bool CenterPending { get; set; }

	/// <summary>The active tool.</summary>
	public EditTool Tool { get; set; }

	/// <summary>The layer being edited.</summary>
	public int Layer { get; set; }

	/// <summary>Brush width in tiles.</summary>
	public int BrushW { get; set; } = 1;

	/// <summary>Brush height in tiles.</summary>
	public int BrushH { get; set; } = 1;

	/// <summary>The selected object, or -1.</summary>
	public int Selected { get; set; }

	/// <summary>The primary tile.</summary>
	public int Primary { get; set; }

	/// <summary>The secondary tile.</summary>
	public int Secondary { get; set; }

	/// <summary>Whether the tile grid is drawn.</summary>
	public bool ShowGrid { get; set; }

	/// <summary>Whether placing snaps to tiles.</summary>
	public bool Snap { get; set; } = true;

	/// <summary>Whether the layers above the active one fade.</summary>
	public bool Fade { get; set; }

	/// <summary>Which layers are shown.</summary>
	public bool[] Visible { get; set; } = [true, true, true, true, true, true, true, true];

	/// <summary>Whether NPCs are shown.</summary>
	public bool ShowNpcs { get; set; } = true;

	/// <summary>Whether characters are shown.</summary>
	public bool ShowChars { get; set; } = true;

	/// <summary>Whether links are shown.</summary>
	public bool ShowLinks { get; set; } = true;

	/// <summary>Whether signs are shown.</summary>
	public bool ShowSigns { get; set; } = true;

	/// <summary>Whether the document has unsaved changes.</summary>
	public bool Dirty { get; set; }

	/// <summary>The map when the document is one.</summary>
	public GMap? GMap { get; set; }

	/// <summary>The cells of the terrain that were cleared.</summary>
	public HashSet<int> Holes { get; set; } = [];

	/// <summary>The member levels of an open map.</summary>
	public List<GMapCell> Members { get; set; } = [];

	/// <summary>The tile definitions managed in the editor.</summary>
	public List<Tiledef> Tiledefs { get; set; } = [];

	/// <summary>Changes whenever the level tiles need to be composited again.</summary>
	public int Revision => _revision;

	/// <summary>The title with a marker when there are unsaved changes.</summary>
	public string Title => (Name == "" ? "untitled.nw" : Name) is var title && Dirty ? "*" + title : title;

	/// <summary>The lower-case file name extension of the path.</summary>
	public string Ext => GoPath.Ext(Path).ToLowerInvariant();

	/// <summary>The view zoom, 1 when unset.</summary>
	public double Scale => Zoom <= 0 ? 1 : Zoom;

	/// <summary>Opens a level or map from bytes; the name picks the format and the title.</summary>
	public static LevelDocument Load(AssetCatalog assets, LevelArt art, byte[] data, string name)
	{
		var start = ByteText.Decode(data.AsSpan(0, Math.Min(data.Length, 64))).TrimStart();
		if (start.StartsWith("GRMAP001", StringComparison.Ordinal))
			return LoadMap(assets, art, data, name);
		var document = new LevelDocument(assets, art, LevelFormat.Decode(data, name), name);
		document.LoadTileset();
		return document;
	}

	/// <summary>Opens a level from the program's own data.</summary>
	public static LevelDocument? OpenBundled(AssetCatalog assets, LevelArt art, string name)
	{
		var data = assets.Read(GoPath.Join("levels", name));
		if (data is null)
			return null;
		var document = Load(assets, art, data, name);
		document.Path = "";
		document.Name = GoPath.Base(name);
		return document;
	}

	/// <summary>Opens a level or map from a storage.</summary>
	public static async Task<LevelDocument?> OpenAsync(AssetCatalog assets, LevelArt art, IForgeStorage storage, string path, CancellationToken cancel = default)
	{
		var data = await storage.ReadAsync(path, cancel).ConfigureAwait(false);
		if (data is null)
			return null;
		var document = Load(assets, art, data, path);
		document.Path = path;
		document.Name = GoPath.Base(path);
		if (document.GMap is not null)
			await document.LoadMembersAsync(storage, cancel).ConfigureAwait(false);
		return document;
	}

	/// <summary>Opens a map whose member levels come from a function instead of files beside it.</summary>
	public static LevelDocument NewGMap(AssetCatalog assets, LevelArt art, byte[] text, string name, Func<GMapCell, Level?> load)
	{
		var document = LoadMap(assets, art, text, name);
		document.Path = "";
		document.Dirty = true;
		document.Merge(load);
		return document;
	}

	/// <summary>Writes the level to its path and returns the bytes written.</summary>
	public async Task<byte[]> SaveAsync(IForgeStorage storage, CancellationToken cancel = default)
	{
		if (Path == "")
			throw new InvalidOperationException("level has no path");
		if (GMap is not null)
			return await SaveMapAsync(storage, cancel).ConfigureAwait(false);
		var data = LevelFormat.Encode(Level);
		await storage.WriteAsync(Path, data, cancel).ConfigureAwait(false);
		Dirty = false;
		return data;
	}

	/// <summary>Writes the level to a new path.</summary>
	public Task<byte[]> SaveAsAsync(IForgeStorage storage, string path, CancellationToken cancel = default)
	{
		Path = path;
		Name = GoPath.Base(path);
		return SaveAsync(storage, cancel);
	}

	/// <summary>Serialises the level without writing it.</summary>
	public byte[] Data() => GMap is not null ? GMap.SaveText() : LevelFormat.Encode(Level);

	/// <summary>Changes the tileset by file name; false when the picture does not exist.</summary>
	public bool SetTileset(string name)
	{
		var picture = Assets.Image(GoPath.Join("images", name));
		if (picture is null)
			return false;
		TilesetName = name;
		_ownTileset = "";
		Tileset = picture;
		Level.TilesetName = name;
		Dirty = true;
		Touch();
		return true;
	}

	/// <summary>Loads the tileset picture again without marking the level changed.</summary>
	public void ReloadTileset()
	{
		if (_ownTileset != "")
		{
			TilesetName = _ownTileset;
			Level.TilesetName = _ownTileset;
		}
		LoadTileset();
		Touch();
	}

	/// <summary>The source rectangle of a tile index in the tileset.</summary>
	public RectI TileRect(int index)
	{
		if (index < 0)
			index = 0;
		var perRow = TileColumns();
		var x = index % perRow * Level.TileWidth;
		var y = index / perRow * Level.TileWidth;
		return RectI.From(x, y, x + Level.TileWidth, y + Level.TileWidth);
	}

	/// <summary>The number of tile indices per tileset row; terrain fixes it at 128 whatever the picture's width.</summary>
	public int TileColumns() => Tileset is null || Terrain() is not null ? Level.TilesPerRow : Math.Max(1, Tileset.Width / 16);

	/// <summary>Moves a number of steps along the zoom steps from the one nearest to a zoom.</summary>
	public static double ZoomStep(double zoom, int delta) => ZoomSteps[Math.Max(0, Math.Min(ZoomSteps.Length - 1, ZoomIndex(zoom) + delta))];

	/// <summary>The position among the zoom steps of the one nearest to a zoom.</summary>
	public static int ZoomIndex(double zoom)
	{
		var best = 0;
		for (var index = 0; index < ZoomSteps.Length; index++)
			if (Math.Abs(ZoomSteps[index] - zoom) < Math.Abs(ZoomSteps[best] - zoom))
				best = index;
		return best;
	}

	/// <summary>Converts a length in level pixels to screen pixels.</summary>
	public static int Scaled(int value, double zoom) => GoMath.RoundToInt(value * zoom);

	/// <summary>Converts a rectangle in level pixels to screen pixels.</summary>
	public static RectI ScaledRect(RectI rect, double zoom) => RectI.From(Scaled(rect.Min.X, zoom), Scaled(rect.Min.Y, zoom), Scaled(rect.Max.X, zoom), Scaled(rect.Max.Y, zoom));

	/// <summary>Converts a canvas position to level tiles, following the terrain surface.</summary>
	public (double X, double Y) LevelPoint(int pixelX, int pixelY)
	{
		var zoom = Scale;
		var x = (pixelX - PanX) / (16 * zoom);
		var y = (pixelY - PanY) / (16 * zoom);
		if (Terrain() is { } terrain)
			y = terrain.RowAt(x, y);
		return (x, y);
	}

	/// <summary>The screen offset of a level position from the level origin, lifted by the terrain at the height position.</summary>
	public PointI SurfacePoint(double x, double y, double heightX, double heightY)
	{
		var zoom = 16 * Scale;
		var lift = Terrain() is { } terrain ? terrain.SurfaceHeight(heightX, heightY) : 0.0;
		return new PointI(GoMath.RoundToInt(x * zoom), GoMath.RoundToInt((y - lift) * zoom));
	}

	/// <summary>The interpolated terrain height at world pixels.</summary>
	public double TerrainHeightAt(int pixelX, int pixelY)
	{
		if (GMap is { Width: > 0, Height: > 0 } map)
			return map.MemberHeight(0, 0, pixelX, pixelY);
		if (Level.Heights is null)
			return 0;
		var fx = pixelX / 128.0;
		var fy = pixelY / 128.0;
		var x0 = (int)Math.Floor(fx);
		var y0 = (int)Math.Floor(fy);
		if (x0 > 7)
			x0 = 7;
		if (y0 > 7)
			y0 = 7;
		var tx = fx - x0;
		var ty = fy - y0;
		double Height(int x, int y) => x < 0 || y < 0 || x > 8 || y > 8 ? 0 : Level.Heights![y * 9 + x];
		return (Height(x0, y0) * (1 - tx) + Height(x0 + 1, y0) * tx) * (1 - ty) + (Height(x0, y0 + 1) * (1 - tx) + Height(x0 + 1, y0 + 1) * tx) * ty;
	}

	/// <summary>The vertical pixel offset used to warp a tile.</summary>
	public int TerrainOffset(int tileX, int tileY) => Terrain() is null ? 0 : -GoMath.RoundToInt(TerrainHeightAt(tileX * 16 + 8, tileY * 16 + 16) * 16);

	/// <summary>Invalidates the cached level bitmaps.</summary>
	public void Touch() => _revision++;

	/// <summary>Captures the current state for undo.</summary>
	public void Snapshot()
	{
		_undo.Add(State());
		if (_undo.Count > 100)
			_undo.RemoveRange(0, _undo.Count - 100);
		_redo.Clear();
	}

	/// <summary>Restores the previous state; false when there is none.</summary>
	public bool Undo()
	{
		if (_undo.Count == 0)
			return false;
		var snapshot = _undo[^1];
		_undo.RemoveAt(_undo.Count - 1);
		_redo.Add(State());
		Restore(snapshot);
		Dirty = true;
		Touch();
		return true;
	}

	/// <summary>Restores an undone state; false when there is none.</summary>
	public bool Redo()
	{
		if (_redo.Count == 0)
			return false;
		var snapshot = _redo[^1];
		_redo.RemoveAt(_redo.Count - 1);
		_undo.Add(State());
		Restore(snapshot);
		Dirty = true;
		Touch();
		return true;
	}

	/// <summary>The number of undo and redo steps available.</summary>
	public (int Undo, int Redo) History() => (_undo.Count, _redo.Count);

	/// <summary>Forgets every undo and redo step.</summary>
	public void ClearHistory()
	{
		_undo.Clear();
		_redo.Clear();
	}

	/// <summary>A copy of the document for drawing the given layers at a pan offset without touching the open view; null layers keeps the shown ones.</summary>
	public LevelDocument View(int panX, int panY, int[]? layers)
	{
		var view = (LevelDocument)MemberwiseClone();
		view.PanX = panX;
		view.PanY = panY;
		view.Zoom = 1;
		if (layers is not null)
		{
			view.Visible = new bool[8];
			foreach (var layer in layers)
				if (layer >= 0 && layer < view.Visible.Length)
					view.Visible[layer] = true;
		}
		return view;
	}

	/// <summary>Sets a brush-shaped block of tiles with its corner at a tile.</summary>
	public void Paint(int tileX, int tileY, int tile)
	{
		var width = Math.Max(1, BrushW);
		var height = Math.Max(1, BrushH);
		var perRow = TileColumns();
		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < width; x++)
			{
				var value = tile;
				if (value >= 0)
					value = tile + x + y * perRow;
				if (value >= 0 && Layer == 0)
					Holes.Remove((tileY + y) * Level.Width + tileX + x);
				Level.SetTile(Layer, tileX + x, tileY + y, value);
			}
		}
		Dirty = true;
		Touch();
	}

	/// <summary>Clears a brush-shaped block.</summary>
	public void Erase(int tileX, int tileY) => Paint(tileX, tileY, -1);

	/// <summary>Flood fills the active layer from a tile.</summary>
	public void Fill(int tileX, int tileY, int tile)
	{
		if (tileX < 0 || tileY < 0 || tileX >= Level.Width || tileY >= Level.Height)
			return;
		var target = Level.GetTile(Layer, tileX, tileY);
		if (target == tile)
			return;
		var stack = new Stack<(int X, int Y)>();
		stack.Push((tileX, tileY));
		while (stack.Count > 0)
		{
			var (x, y) = stack.Pop();
			if (x < 0 || y < 0 || x >= Level.Width || y >= Level.Height || Level.GetTile(Layer, x, y) != target)
				continue;
			Level.SetTile(Layer, x, y, tile);
			stack.Push((x + 1, y));
			stack.Push((x - 1, y));
			stack.Push((x, y + 1));
			stack.Push((x, y - 1));
		}
		Dirty = true;
		Touch();
	}

	/// <summary>Converts a canvas position to a tile and tells whether it is inside the level.</summary>
	public (int X, int Y, bool Inside) SelectedTileCoords(int pixelX, int pixelY)
	{
		var (x, y) = LevelPoint(pixelX, pixelY);
		var tileX = (int)Math.Floor(x);
		var tileY = (int)Math.Floor(y);
		return (tileX, tileY, tileX >= 0 && tileY >= 0 && tileX < Level.Width && tileY < Level.Height);
	}

	/// <summary>Centres the level in a viewport.</summary>
	public void CenterView(int width, int height)
	{
		PanX = (width - Scaled(Level.Width * 16, Scale)) / 2;
		PanY = (height - Scaled(Level.Height * 16, Scale)) / 2;
	}

	/// <summary>Changes the zoom by steps and keeps the level point under a screen position still.</summary>
	public void ZoomAt(int delta, int anchorX, int anchorY)
	{
		var old = Scale;
		var zoom = ZoomStep(old, delta);
		if (zoom == old)
			return;
		PanX = anchorX - Scaled(anchorX - PanX, zoom / old);
		PanY = anchorY - Scaled(anchorY - PanY, zoom / old);
		Zoom = zoom;
	}

	/// <summary>Changes the zoom by steps and keeps the viewport centre still.</summary>
	public void ZoomBy(int delta, int width, int height) => ZoomAt(delta, width / 2, height / 2);

	/// <summary>Appends an object and marks the document changed.</summary>
	public void AddObject(LevelObject item)
	{
		Level.AddObject(item);
		Dirty = true;
		Touch();
	}

	/// <summary>How many layers hold tiles; at least 1.</summary>
	public int NonEmptyLayers()
	{
		var count = Level.Layers.Count(layer => layer.Tiles.Any(tile => tile >= 0));
		return count == 0 ? 1 : count;
	}

	/// <summary>Returns an object where its created script moves it, leaving the saved position unchanged.</summary>
	public LevelObject Placed(LevelObject item) => Art.Placed(item, GMap is not null ? MemberSize : 0);

	/// <summary>The screen point of an object's position inside a viewport that starts at its top left corner.</summary>
	public PointI ObjectOrigin(LevelObject item, PointI viewportMin, double zoom)
	{
		item = Placed(item);
		return new PointI(viewportMin.X + PanX + Scaled((int)(item.X * 16), zoom), viewportMin.Y + PanY + Scaled((int)(item.Y * 16), zoom) + Scaled(TerrainOffset((int)item.X, (int)item.Y), zoom));
	}

	/// <summary>The tile under a point of the tileset palette, or -1.</summary>
	public int TileIndexAt(int x, int y, int zoom, int scroll)
	{
		if (Tileset is null || zoom < 1)
			return -1;
		var tileX = (x + scroll) / (16 * zoom);
		var tileY = y / (16 * zoom);
		if (tileX < 0 || tileY < 0)
			return -1;
		if (tileX >= Tileset.Width / 16 || tileY >= Tileset.Height / 16)
			return -1;
		return tileY * TileColumns() + tileX;
	}

	private static LevelDocument LoadMap(AssetCatalog assets, LevelArt art, byte[] data, string name)
	{
		var map = GMap.Parse(data);
		var (level, cells) = NewMapLevel(map);
		var document = new LevelDocument(assets, art, level, name) { GMap = map, Members = cells };
		document.LoadTileset();
		return document;
	}

	private void LoadTileset()
	{
		var name = TilesetName == "" ? "pics1.png" : TilesetName;
		Tileset = Assets.Image(GoPath.Join("images", name)) ?? Assets.Image("images/pics1.png");
		_ownTileset = "";
		ApplyTiledefs();
	}

	private HistoryState State() => new(Level.Clone(), GMap?.Clone(), Selected, Layer, [.. Holes]);

	private void Restore(HistoryState snapshot)
	{
		Level = snapshot.Level;
		Selected = snapshot.Selected;
		Layer = snapshot.Layer;
		Holes = snapshot.Holes;
		if (snapshot.Terrain is not null)
			GMap = snapshot.Terrain;
	}

	private sealed record HistoryState(Level Level, GMap? Terrain, int Selected, int Layer, HashSet<int> Holes);
}
