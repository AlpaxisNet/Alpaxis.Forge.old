using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System;
using Alpaxis.Forge.Engine.PlayerList;
using Alpaxis.Forge.Engine.Script;

namespace Alpaxis.Forge.Engine.Adventure;

/// <summary>What the map window's buttons ask of the rest of the window.</summary>
public interface IButtonWindow
{
    /// <summary>The game timer, when it exists (offset 0x498).</summary>
    ITimerSwitch? Timer { get; }

    /// <summary>Offset 0x400.</summary>
    bool Locked { get; }

    /// <summary>The level the window may point at, or zero (0x51D864).</summary>
    int PointableLevel { get; }

    /// <summary>Whether the object at offset 0x47C exists.</summary>
    bool HasDocument { get; }

    /// <summary>Original 0x586150.</summary>
    void FocusMap();

    /// <summary>Original 0x51FE1C.</summary>
    bool MayChangeTab();

    /// <summary>Original 0x514AC0.</summary>
    void ChangeTab();

    /// <summary>Original 0x51502C.</summary>
    void SaveLevel();

    /// <summary>Original 0x4E0BB4.</summary>
    void ShowLevelDialog(int level);

    /// <summary>Original 0x516150.</summary>
    void ClearSelection();

    /// <summary>Original 0x5154B0.</summary>
    void CopySelection();

    /// <summary>Original 0x516928.</summary>
    void UpdateButtons();

    /// <summary>Original 0x517328.</summary>
    void Undo();

    /// <summary>The item chosen in the combo box at offset 0x3A0.</summary>
    int ChosenGroup { get; }

    /// <summary>Original 0x518CD0.</summary>
    void ShowGroup(int index);

    /// <summary>Sizes the status bar.</summary>
    void SizeStatusBar(int width, int height);
}

/// <summary>A timer that can be switched.</summary>
public interface ITimerSwitch
{
    bool Enabled { set; }
}

/// <summary>The map window's buttons that the editor keys stand for.</summary>
public interface IEditorButtons
{
    void TabButton();

    void SaveButton();

    void LevelButton();

    void ClearButton();

    void CutButton();

    void CopyButton();

    void UndoButton();
}

/// <summary>The map window's buttons and the other handlers that only pass work on.</summary>
public sealed class MapButtons : IEditorButtons
{
    private readonly IButtonWindow window;

    public MapButtons(IButtonWindow window) => this.window = window;

    /// <summary>Set when the view has to be drawn again (offset 0x480).</summary>
    public byte Changed { get; set; }

    /// <summary>Original 0x50C8F4 and 0x50C908.</summary>
    public void SwitchTimer(bool on)
    {
        if (window.Timer is { } timer) timer.Enabled = on;
    }

    /// <summary>Original 0x5138B8.</summary>
    public void EditEntered()
    {
        if (!window.Locked) window.FocusMap();
    }

    /// <summary>Original 0x5163C4.</summary>
    public void TabButton()
    {
        if (window.MayChangeTab()) window.ChangeTab();
    }

    /// <summary>Original 0x516788.</summary>
    public void SaveButton()
    {
        if (window.PointableLevel != 0 && window.HasDocument) window.SaveLevel();
    }

    /// <summary>Original 0x51690C.</summary>
    public void LevelButton() => window.ShowLevelDialog(window.PointableLevel);

    /// <summary>Original 0x5170E4.</summary>
    public void ClearButton()
    {
        window.ClearSelection();
        Changed = 1;
        window.UpdateButtons();
    }

    /// <summary>Original 0x517100.</summary>
    public void CutButton()
    {
        window.CopySelection();
        ClearButton();
    }

    /// <summary>Original 0x517124.</summary>
    public void CopyButton() => window.CopySelection();

    /// <summary>Original 0x5174EC.</summary>
    public void UndoButton() => window.Undo();

    /// <summary>Original 0x521054.</summary>
    public void GroupChanged() => window.ShowGroup(window.ChosenGroup);

    /// <summary>Original 0x52032C.</summary>
    public void StatusBarResized() => window.SizeStatusBar(214, 23);
}

/// <summary>A level whose tiles the editor reads and writes.</summary>
public interface IEditedLevel
{
    /// <summary>Reads the first layer at a position that may lie in a neighbour (0x5802DC).</summary>
    int TileAt(int x, int y);

    /// <summary>Writes the first layer at a position that may lie in a neighbour (0x5803D8).</summary>
    void SetTile(int x, int y, int tile);

    /// <summary>Writes the level's own tile table at row times 64 plus column.</summary>
    void SetOwnTile(int index, int tile);

    void MarkChanged();
}

/// <summary>What editing the selection needs from the window.</summary>
public interface IEditWindow
{
    /// <summary>The level the window points at (0x51D864).</summary>
    IEditedLevel? Level { get; }

    bool HasPlayer { get; }

    bool EditorMode { get; }

    /// <summary>The selection object at offset 0x47C, when it exists.</summary>
    MapSelection? Selection { get; }

    /// <summary>Original 0x517198.</summary>
    void RecordUndo(int x, int y, int width, int height);

    /// <summary>Original 0x51DE80.</summary>
    void MarkDirty(int x, int y, int width, int height);

    /// <summary>Original 0x516928.</summary>
    void UpdateButtons();

    void ShowDefaultCursor();

    /// <summary>Takes a baddy or chest out of its level's list and marks that level changed.</summary>
    void LeaveLevel(IPickedObject picked);

    /// <summary>Takes an NPC away from the player (0x541E88).</summary>
    void RemoveNpc(IPickedObject picked);

    void Free(IPickedObject picked);

    /// <summary>The mouse position on the screen (0x43C618).</summary>
    (int X, int Y) CursorOnScreen { get; }

    /// <summary>The display's corner (0x586404, 0x586444).</summary>
    int DisplayLeft { get; }

    int DisplayTop { get; }

    /// <summary>The camera in map pixels (0x51D898, 0x51D8E4).</summary>
    int CameraX { get; }

    int CameraY { get; }

    /// <summary>Where the map is drawn inside the window (offsets 0x414 and 0x418).</summary>
    int ViewOriginX { get; }

    int ViewOriginY { get; }

    /// <summary>The neighbouring level at column and row 0 to 2 (player offsets 0x2E8 on).</summary>
    IEditedLevel? LevelAround(int column, int row);

    /// <summary>Sets to one every entry of the mask joined to the tile at the position (0x581650).</summary>
    void FloodFill(IEditedLevel level, int[] mask, int x, int y);
}

/// <summary>Placing, copying, clearing and filling the editor's selected tiles.</summary>
public sealed class MapEditing
{
    private const int Level = 64, Tile = 16, Baddy = 0, Npc = 1, Chest = 3;
    private readonly MapMouse mouse;
    private readonly IEditWindow window;

    public MapEditing(MapMouse mouse, IEditWindow window) => (this.mouse, this.window) = (mouse, window);

    /// <summary>The tile a cleared selection is filled with (offset 0x42C).</summary>
    public int BlankTile { get; set; }

    /// <summary>The copied tiles by row, with their size (offsets 0x444, 0x40C and 0x410).</summary>
    public int[] CopiedTiles { get; set; } = Array.Empty<int>();

    public int CopiedWidth { get; set; }

    public int CopiedHeight { get; set; }

    /// <summary>The copied object (offset 0x454).</summary>
    public IPickedObject? CopiedObject { get; set; }

    /// <summary>Whether the object rather than the tiles was copied last (offset 0x43B).</summary>
    public bool CopiedAnObject { get; set; }

    private MapSelection Selection => window.Selection ?? new MapSelection();

    private void SetSelecting(MapSelection selection, bool value)
    {
        selection.Selecting = value;
        window.UpdateButtons();
    }

    private void SetSelected(MapSelection selection, bool value)
    {
        selection.Selected = value;
        window.UpdateButtons();
    }

    private static (int X, int Y, int Width, int Height) Area(MapSelection selection) =>
        (Math.Min(selection.Left, selection.Right), Math.Min(selection.Top, selection.Bottom), Math.Abs(selection.Left - selection.Right), Math.Abs(selection.Top - selection.Bottom));

    private static int[] Read(IEditedLevel level, (int X, int Y, int Width, int Height) area)
    {
        int[] tiles = new int[area.Width * area.Height];
        for (int x = area.X; x < area.X + area.Width; x++)
            for (int y = area.Y; y < area.Y + area.Height; y++)
                tiles[x - area.X + (y - area.Y) * area.Width] = level.TileAt(x, y);
        return tiles;
    }

    /// <summary>Takes the selected tiles up as the carried piece (0x5152F4).</summary>
    public void TakePiece()
    {
        if (window.Level is not { } level) return;
        MapSelection selection = Selection;
        var area = Area(selection);
        selection.Tiles = Read(level, area);
        (selection.Width, selection.Height) = (area.Width, area.Height);
    }

    /// <summary>Puts the carried piece down and selects where it lies (0x515FC4).</summary>
    public void PlacePiece()
    {
        if (window.Level is not { } level || !window.HasPlayer) return;
        MapSelection selection = Selection;
        int left = selection.PieceX, top = selection.PieceY, width = selection.Width, height = selection.Height;
        window.RecordUndo(left, top, width, height);
        if (selection.Selecting || selection.Selected)
        {
            for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                    level.SetTile(x, y, selection.Tiles[x - left + (y - top) * width]);
            window.MarkDirty(left, top, width, height);
        }
        (selection.Left, selection.Top, selection.Right, selection.Bottom) = (left, top, left + width, top + height);
        SetSelecting(selection, true);
    }

    /// <summary>Deletes the picked object, or blanks the selected tiles (0x516150).</summary>
    public void ClearSelection()
    {
        if (window.Level is not { } level || !window.HasPlayer) return;
        MapSelection selection = Selection;
        if (!mouse.DraggingSelection && selection.Source is { } picked)
        {
            int kind = selection.PickedKind;
            if (kind is Baddy or Chest) window.LeaveLevel(picked);
            else if (kind == Npc)
            {
                picked.MarkLevelChanged();
                window.RemoveNpc(picked);
            }
            if (kind is Baddy or Chest or Npc) window.Free(picked);
            selection.Source = null;
            window.ShowDefaultCursor();
            return;
        }
        if (selection.Selected)
        {
            window.MarkDirty(selection.PieceX, selection.PieceY, selection.Width, selection.Height);
            SetSelected(selection, false);
        }
        if (!selection.Selecting) return;
        var area = Area(selection);
        window.RecordUndo(area.X, area.Y, area.Width, area.Height);
        for (int x = area.X; x < area.X + area.Width; x++)
            for (int y = area.Y; y < area.Y + area.Height; y++)
                level.SetTile(x, y, BlankTile);
        window.MarkDirty(area.X, area.Y, area.Width, area.Height);
        SetSelecting(selection, false);
    }

    /// <summary>Copies the picked object or the selected tiles (0x5154B0).</summary>
    public void CopySelection()
    {
        if (window.Level is not { } level) return;
        MapSelection selection = Selection;
        if (!mouse.DraggingSelection && selection.Source is { } picked)
        {
            if (selection.PickedKind is Baddy or Chest or Npc) (CopiedObject, CopiedAnObject) = (picked.Duplicate(), true);
        }
        else
        {
            if (selection.Selected)
            {
                PlacePiece();
                SetSelected(selection, false);
            }
            var area = Area(selection);
            CopiedTiles = Read(level, area);
            (CopiedWidth, CopiedHeight, CopiedAnObject) = (area.Width, area.Height, false);
        }
        window.UpdateButtons();
    }

    /// <summary>Fills the tiles joined to the one under the mouse; with shift only whole pieces are placed (0x51590C).</summary>
    public void Fill(bool wholePieces)
    {
        if (!window.HasPlayer || window.Selection is not { } selection) return;
        if (!mouse.DraggingSelection) PointPiece(selection);
        int width = selection.Width, height = selection.Height;
        if (width <= 0 || height <= 0) return;
        int column = selection.PieceX < 0 ? 0 : selection.PieceX >= Level ? 2 : 1, row = selection.PieceY < 0 ? 0 : selection.PieceY >= Level ? 2 : 1;
        selection.PieceX %= Level;
        selection.PieceY %= Level;
        if (window.LevelAround(column, row) is not { } level) return;
        int[] mask = new int[Level * Level];
        window.FloodFill(level, mask, selection.PieceX, selection.PieceY);
        int left = Level, right = 0, top = Level, bottom = 0;
        for (int x = 0; x < Level; x++)
            for (int y = 0; y < Level; y++)
                if (mask[y * Level + x] == 1) (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x + 1), Math.Min(top, y), Math.Max(bottom, y + 1));
        int across = right - left, down = bottom - top, originX = (column - 1) * Level, originY = (row - 1) * Level;
        if (across <= 0 || down <= 0) return;
        window.RecordUndo(originX + left, originY + top, across, down);
        for (int x = left; x < right; x++)
            for (int y = top; y < bottom; y++)
            {
                if (mask[y * Level + x] != 1) continue;
                if (!wholePieces) level.SetOwnTile(y * Level + x, selection.Tiles[x % selection.Width + selection.Width * (y % selection.Height)]);
                else if (Fits(mask, selection, x, y)) Stamp(level, mask, selection, x, y);
            }
        window.MarkDirty(originX + left, originY + top, across, down);
        window.MarkDirty(selection.PieceX + originX, selection.PieceY + originY, selection.Width, selection.Height);
        level.MarkChanged();
    }

    private void PointPiece(MapSelection selection)
    {
        selection.Tiles = new[] { BlankTile };
        (selection.Width, selection.Height) = (1, 1);
        (int cursorX, int cursorY) = window.CursorOnScreen;
        selection.PieceX = cursorX - window.DisplayLeft + window.CameraX;
        selection.PieceY = cursorY - window.DisplayTop + window.CameraY;
        selection.PieceX -= window.ViewOriginX;
        selection.PieceY -= window.ViewOriginY;
        selection.PieceX /= Tile;
        selection.PieceY /= Tile;
        if (window.EditorMode) return;
        selection.PieceX = Math.Clamp(selection.PieceX, 0, Level - 1);
        selection.PieceY = Math.Clamp(selection.PieceY, 0, Level - 1);
    }

    private static bool Fits(int[] mask, MapSelection piece, int x, int y)
    {
        if (piece.Width + x > Level || piece.Height + y > Level) return false;
        bool fits = true;
        for (int i = 0; i < piece.Width; i++)
            for (int j = 0; j < piece.Height; j++)
                if (mask[x + i + (j + y) * Level] != 1) fits = false;
        return fits;
    }

    private static void Stamp(IEditedLevel level, int[] mask, MapSelection piece, int x, int y)
    {
        for (int i = 0; i < piece.Width; i++)
            for (int j = 0; j < piece.Height; j++)
            {
                int index = x + i + (j + y) * Level;
                level.SetOwnTile(index, piece.Tiles[piece.Width * j + i]);
                mask[index] = 0;
            }
    }
}

/// <summary>What naming the players under the mouse needs from the window.</summary>
public interface IHoverWindow
{
    bool HasPlayer { get; }

    /// <summary>The players whose message marks lie at a point, or null when none can be looked for (0x51B8DC).</summary>
    IReadOnlyList<ListedPlayer>? PlayersWithMessagesAt(int x, int y);

    /// <summary>One while a text or menu is shown over the game (0x5286DC).</summary>
    int OverlayState { get; }

    int OverlayPage { get; }
}

/// <summary>What describing the side panel under the mouse needs from the window.</summary>
public interface IPanelHoverWindow : IPaletteWindow
{
    /// <summary>The text of the combo box at offset 0x39C.</summary>
    string StampText { get; }

    /// <summary>The translated word for selecting (global 0x591210).</summary>
    string SelectHint { get; }

    /// <summary>Global 0x59124C.</summary>
    string BackgroundHint { get; }

    void ShowMoveCursor();

    void ShowDefaultCursor();
}

/// <summary>The hint over players and the status texts over the editor's side panel.</summary>
public static class MapHints
{
    private const int Tile = 16, Column = 16, Page = 32, Corner = 2, Icons = 10, NewTop = 0xAF, ChestLeft = 0x58, ShortList = 10, ListPage = 1;

    internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The names of the players marked at a point, one to a line (0x51BD0C).</summary>
    public static string PlayerNames(IHoverWindow window, int x, int y)
    {
        if (!window.HasPlayer || window.PlayersWithMessagesAt(x, y) is not { } players) return "";
        bool full = window.OverlayState == 1 && window.OverlayPage == ListPage;
        StringBuilder text = new();
        for (int i = 0; i < players.Count; i++)
        {
            if (i > 0) text.Append('\n');
            text.Append(players[i].Name);
            if (i + 1 >= ShortList && !full) return text.Append("\n...").ToString();
        }
        return text.ToString();
    }

    /// <summary>Describes what lies under the mouse on the side panel, growing a marked tile rectangle (0x51781C).</summary>
    public static void OverPanel(MapMouse mouse, IPanelHoverWindow window, int x, int y)
    {
        if (window.StampsChosen) window.ShowStatus($"{window.SelectHint} {window.StampHint} {window.StampText}");
        else if (window.TilesChosen) OverTiles(mouse, window, x, y);
        else if (window.ObjectsChosen) OverObjects(window, x, y);
        if (mouse.DraggingSelection) window.ShowMoveCursor();
        else window.ShowDefaultCursor();
    }

    private static void OverTiles(MapMouse mouse, IPanelHoverWindow window, int x, int y)
    {
        int width = window.ViewWidth, height = window.ViewHeight;
        if (x >= width + Corner && x < width + Corner + Tile && y >= height && y < height + Corner + Tile)
        {
            window.ShowStatus(window.BackgroundHint);
            return;
        }
        x = Math.Min(Math.Max(x, 0), width) + window.ScrollX;
        y = Math.Min(Math.Max(y, 0), height) + window.ScrollY;
        if (window.HasLevel && mouse.SelectionPressed && mouse.PanelCaptured)
        {
            MapSelection selection = window.Selection ?? new MapSelection();
            (selection.Right, selection.Bottom) = ((x + 8) / Tile, (y + 8) / Tile);
            window.ShowStatus($"  ({Number(selection.Left)}, {Number(selection.Top)}) -> ({Number(selection.Right)}, {Number(selection.Bottom)}) = ({Number(Math.Abs(selection.Left - selection.Right))}, {Number(Math.Abs(selection.Top - selection.Bottom))})");
            mouse.Changed = 1;
            return;
        }
        int column = x / Tile % Column, row = y / Tile + x / (Tile * Column) * Page;
        window.ShowStatus($"{window.SelectHint} {window.TileHint} ({Number(column)}, {Number(row)})");
    }

    private static void OverObjects(IPanelHoverWindow window, int x, int y)
    {
        if (y >= NewTop && x < ChestLeft) window.ShowStatus($"{window.SelectHint} {window.NpcHint}");
        else if (window.Kingdoms || window.NewWorld) return;
        else if (y >= NewTop && x >= ChestLeft) window.ShowStatus($"{window.SelectHint} {window.ChestHint}");
        else
        {
            IReadOnlyList<(int Left, int Top, int Width, int Height)> pictures = window.ObjectPictures;
            for (int i = 0; i < Icons; i++)
            {
                var (left, top, width, height) = pictures[i];
                if (x < left || x >= left + width || y < top || y >= top + height) continue;
                window.ShowStatus($"{window.SelectHint} {window.ObjectName(i)}");
                return;
            }
            window.ShowStatus("");
        }
    }
}

/// <summary>What the map window's input handlers read from and ask of the local player.</summary>
public interface IInputPlayer
{
    bool InLevel { get; }

    bool Editing { get; }

    /// <summary>One while a text or menu is shown over the game (0x5286DC).</summary>
    int OverlayState { get; }

    /// <summary>Which one; from three on keys act again (offset 0x260).</summary>
    int OverlayPage { get; }

    /// <summary>Offsets 0x2F4 and 0x2FC; zero keeps the editor inside the upper and lower edge.</summary>
    int UpperLink { get; }

    int LowerLink { get; }

    double Y { get; }

    /// <summary>Offset 0x227.</summary>
    void ClearReloadHeld();

    void SetY(double value);

    void SetDirection(int direction);

    /// <summary>Original 0x5326F4.</summary>
    void Moved();

    /// <summary>Original 0x5337B0.</summary>
    void Press(int key);

    /// <summary>Original 0x53369C.</summary>
    void Act(int action, string parameters);
}

/// <summary>A scrolling control.</summary>
public interface IScrollControl
{
    int Position { get; set; }

    int Width { get; }

    int Height { get; }

    int LargeChange { get; }
}

/// <summary>What the map window's input handlers need from the window and the client.</summary>
public interface IInputWindow
{
    int Mode { get; }

    IInputPlayer? Player { get; }

    /// <summary>Offset 0x20E.</summary>
    bool KeysEnabled { get; }

    /// <summary>Offset 0x400.</summary>
    bool Locked { get; }

    /// <summary>Offset 0x200.</summary>
    int Busy { get; }

    /// <summary>Whether script events are held back (offset 0x439, 0x517004, 0x516B7C).</summary>
    bool EventsHeld { get; }

    /// <summary>Whether a script object receives events (offset 0x46C).</summary>
    bool HasScript { get; }

    void ScriptEvent(string name);

    void ScriptEvent(string name, string parameters);

    IScrollControl Horizontal { get; }

    IScrollControl Vertical { get; }

    IScrollControl InventoryHorizontal { get; }

    IScrollControl InventoryVertical { get; }

    /// <summary>Global 0x591160.</summary>
    int InventoryExtent { get; }

    /// <summary>Original 0x52B94C and 0x52B454.</summary>
    void SettleSurroundings();

    void Redraw();

    void SetCursor(string name);

    /// <summary>The platform's virtual key and shift state for a character.</summary>
    short ScanKey(char character);

    /// <summary>The platform's system metric.</summary>
    int Metric(int index);

    bool FullScreen { get; }

    /// <summary>Global 0x5911B8.</summary>
    bool ResizeUnchecked { get; }

    /// <summary>Offset 0x20B.</summary>
    int SizeKind { get; }

    void ToggleSize();
}

/// <summary>The map window's key, wheel, scroll bar and resize handlers.</summary>
public sealed class MapInput
{
    private const int KeyR = 0x52, FirstArrow = 0x25, EditorMode = 2, ActionKey = 12, KeyPressAction = 16, EditorStep = 8;
    private readonly IInputWindow window;

    public MapInput(IInputWindow window) => this.window = window;

    /// <summary>Set when the view has to be drawn again (offset 0x480).</summary>
    public byte Changed { get; set; }

    /// <summary>Wheel steps down minus steps up (global 0x5911BC).</summary>
    public int Wheel { get; private set; }

    /// <summary>Returns what is left of the key (0x520BE4).</summary>
    public int KeyUp(int key)
    {
        if (key == KeyR) window.Player?.ClearReloadHeld();
        if (window.Mode != EditorMode || window.Locked) return key;
        if (window.Player is { InLevel: true, Editing: true } && (uint)(key - FirstArrow) < 4)
        {
            window.SetCursor("editorcursor");
            Changed = 1;
        }
        return 0;
    }

    /// <summary>Original 0x521C64.</summary>
    public void KeyPress(char character)
    {
        string parameters = $"{window.ScanKey(character)},{character}";
        if (window.Mode == 0 && ActingPlayer() is { } player) player.Act(KeyPressAction, parameters);
        if (window.HasScript && !window.EventsHeld) window.ScriptEvent("keypressed", parameters);
    }

    /// <summary>Original 0x521928.</summary>
    public void WheelDown()
    {
        Wheel++;
        Turn(1);
    }

    /// <summary>Original 0x521AC8.</summary>
    public void WheelUp()
    {
        Wheel--;
        Turn(-1);
    }

    /// <summary>Original 0x521700.</summary>
    public void HorizontalChanged() => MapScrolled(window.Horizontal, window.Horizontal.Width);

    /// <summary>Original 0x52175C.</summary>
    public void VerticalChanged() => MapScrolled(window.Vertical, window.Vertical.Height);

    /// <summary>Original 0x51E6A0.</summary>
    public void InventoryHorizontalChanged() => Limit(window.InventoryHorizontal, window.InventoryExtent - 176);

    /// <summary>Original 0x51E6CC.</summary>
    public void InventoryVerticalChanged() => Limit(window.InventoryVertical, 512 - window.InventoryVertical.Height);

    /// <summary>Whether the window may take the new size (0x5203A8).</summary>
    public bool CanResize(int width, int height)
    {
        if (window.ResizeUnchecked || window.Mode != 0) return true;
        bool allow = width != window.Metric(0x39) || height != window.Metric(0x3A);
        if (window.FullScreen || width != window.Metric(0x3D) || height != window.Metric(0x3E) || window.SizeKind > 1) return allow;
        window.ToggleSize();
        return true;
    }

    private IInputPlayer? ActingPlayer() =>
        window.KeysEnabled && !window.Locked && window.Player is { } player && !(player.OverlayState == 1 && (uint)player.OverlayPage < 3) ? player : null;

    private void Turn(int sign)
    {
        if (window.Mode == 0)
        {
            ActingPlayer()?.Press(ActionKey);
            return;
        }
        if (window.HasScript && !window.EventsHeld)
        {
            window.ScriptEvent("mousewheel");
            return;
        }
        if (window.Busy != 0 || window.Player is not { InLevel: true } player) return;
        if (!player.Editing)
        {
            window.Vertical.Position += sign * window.Vertical.LargeChange;
            return;
        }
        player.SetY(player.Y + sign * EditorStep);
        if (sign > 0 ? player.LowerLink == 0 && player.Y > 61 : player.UpperLink == 0 && player.Y < -1) player.SetY(sign > 0 ? 61 : -1);
        player.SetDirection(sign > 0 ? 2 : 0);
        Changed = 1;
        player.Moved();
    }

    private void MapScrolled(IScrollControl bar, int size)
    {
        if (1024 - size < bar.Position) bar.Position = 1024 - size;
        if (window.Player is not null) window.SettleSurroundings();
        window.Redraw();
        Changed = 0;
    }

    private void Limit(IScrollControl bar, int limit)
    {
        if (limit < bar.Position) bar.Position = limit;
        window.Redraw();
    }
}

/// <summary>The modifier bits of a key event.</summary>
[System.Flags]
public enum KeyModifiers
{
    None = 0,
    Shift = 1,
    Alt = 2,
    Control = 4,
}

/// <summary>What the key-down handler needs from the window.</summary>
public interface IKeyWindow
{
    int Mode { get; }

    bool HasPlayer { get; }

    /// <summary>Offset 0x400.</summary>
    bool Locked { get; }

    /// <summary>One while a text or menu is shown over the game (0x5286DC).</summary>
    int OverlayState { get; }

    int OverlayPage { get; }

    /// <summary>The player's feature bits, as enablefeatures sets them.</summary>
    int EnabledFeatures { get; }

    bool Kingdoms { get; }

    bool NewWorld { get; }

    /// <summary>The window state byte at offset 0x209; two is maximised.</summary>
    int WindowState { get; }

    void SetWindowState(int state);

    /// <summary>Asks whether to quit.</summary>
    bool ConfirmQuit();

    void Close();

    /// <summary>Original 0x534CAC.</summary>
    void CloseOverlay();

    /// <summary>Original 0x51009C.</summary>
    void PlayKey(int key);

    /// <summary>Original 0x510330.</summary>
    void AltKey(int key);

    /// <summary>Original 0x52BD70.</summary>
    void PlayerShortcut(int key);

    void HoldReload();

    /// <summary>Original 0x5108CC.</summary>
    void EditorKey(int key, KeyModifiers modifiers);

    /// <summary>Original 0x510F34.</summary>
    void ToggleSize();

    /// <summary>Original 0x5105F0; returns what is left of the key.</summary>
    int MoveKey(int key);
}

/// <summary>The map window's key-down handler.</summary>
public sealed class MapKeys
{
    private const int Enter = 0x0D, Escape = 0x1B, Space = 0x20, KeyA = 0x41, KeyR = 0x52, KeyZ = 0x5A, F10 = 0x79, EditorMode = 2, ReloadFeature = 8;
    private readonly IKeyWindow window;

    public MapKeys(IKeyWindow window) => this.window = window;

    /// <summary>Whether Alt or Control was down at the last key (global 0x5911A0).</summary>
    public bool ModifierHeld { get; private set; }

    /// <summary>Returns what is left of the key (0x510D08).</summary>
    public int KeyDown(int key, KeyModifiers modifiers)
    {
        bool alt = modifiers.HasFlag(KeyModifiers.Alt), control = modifiers.HasFlag(KeyModifiers.Control);
        ModifierHeld = alt || control;
        if (window.Mode == 0 && window.HasPlayer && key is Enter or Escape or Space && !window.Locked && window.OverlayState == 1 && (window.OverlayPage is 0 or 1 || (window.OverlayPage == 2 && key == Escape)))
        {
            window.CloseOverlay();
            return 0;
        }
        if (key == Escape && window.ConfirmQuit()) window.Close();
        if (key == F10) window.SetWindowState(window.WindowState == 2 ? 0 : 2);
        if (window.Mode == 0) window.PlayKey(key);
        if (window.Mode == 0 && alt && (!control || !window.Locked)) window.AltKey(key);
        if (window.Mode == 0 && !window.Locked && control && key is >= KeyA and <= KeyZ && window.HasPlayer) window.PlayerShortcut(key);
        if (window.Mode == 0 && !window.Locked && !control && key == KeyR && !window.Kingdoms && !window.NewWorld && window.HasPlayer && (window.EnabledFeatures & ReloadFeature) > 0) window.HoldReload();
        if (window.Mode == EditorMode) window.EditorKey(key, modifiers);
        if (alt && key == Enter) window.ToggleSize();
        return window.Mode == EditorMode && !window.Locked ? window.MoveKey(key) : key;
    }
}

/// <summary>A control the map window places.</summary>
public interface IPlacedControl
{
    int Left { get; set; }

    int Top { get; set; }

    int Width { get; set; }

    int Height { get; set; }
}

/// <summary>A placed scroll bar.</summary>
public interface IPlacedScrollBar : IPlacedControl
{
    int Position { get; set; }

    /// <summary>Sets how much of the range one page covers.</summary>
    void SetPage(int page);
}

/// <summary>The controls of the map window that move when it is resized.</summary>
public interface ILayoutWindow
{
    bool Loading { get; }

    int ClientWidth { get; }

    int ClientHeight { get; }

    bool FullScreen { get; }

    int ScreenWidth { get; }

    int ScreenHeight { get; }

    IPlacedControl SidePanel { get; }

    IPlacedControl Panel1 { get; }

    IPlacedControl Panel3 { get; }

    IPlacedControl CornerPanel { get; }

    IPlacedControl BottomPanel { get; }

    IPlacedControl TabStrip { get; }

    IPlacedControl PlayButton { get; }

    IPlacedControl ButtonBesidePlay { get; }

    IPlacedScrollBar InventoryVertical { get; }

    IPlacedControl InventoryHorizontal { get; }

    IPlacedScrollBar MapHorizontal { get; }

    IPlacedScrollBar MapVertical { get; }

    IPlacedControl Chat { get; }

    /// <summary>Clears the value at global 0x5911C0.</summary>
    void ResetResizeState();

    /// <summary>Keeps the size to return to outside full screen.</summary>
    void RememberSize(int width, int height);

    /// <summary>Original 0x5866AC.</summary>
    void FitDisplay();

    /// <summary>Original 0x50E360.</summary>
    void ArrangeViews(bool first, bool second);
}

/// <summary>Lays the map window out.</summary>
public static class MapLayout
{
    private const int Map = 1024, List = 512;

    /// <summary>Places everything for the new size; false while the window is still loading (0x520C84).</summary>
    public static bool Resize(ILayoutWindow window)
    {
        if (window.Loading) return false;
        window.ResetResizeState();
        IPlacedControl panel = window.SidePanel, corner = window.CornerPanel, across = window.InventoryHorizontal;
        IPlacedScrollBar list = window.InventoryVertical, mapX = window.MapHorizontal, mapY = window.MapVertical;
        panel.Left = window.ClientWidth - panel.Width;
        foreach (IPlacedControl page in new[] { window.Panel1, window.Panel3 })
        {
            page.Left = panel.Left + 8;
            page.Top = panel.Top + 93;
        }
        corner.Left = window.ClientWidth - corner.Width;
        corner.Top = window.ClientHeight - corner.Height;
        window.BottomPanel.Left = panel.Left + 24;
        window.BottomPanel.Top = window.ClientHeight - 105;
        window.TabStrip.Width = panel.Left;
        window.PlayButton.Left = window.ClientWidth - 117;
        window.ButtonBesidePlay.Left = window.PlayButton.Left - 35;
        list.Top = panel.Top + 96;
        list.Height = Math.Min(corner.Top - 147, List);
        Clamp(list, List - list.Height);
        across.Left = panel.Left + 12;
        across.Top = list.Top + list.Height;
        list.Left = across.Left + across.Width;
        list.SetPage(list.Height);
        mapX.Top = window.ClientHeight - 19;
        mapX.Width = window.ClientWidth - 240;
        Clamp(mapX, Map - mapX.Width);
        mapY.Left = window.ClientWidth - 240;
        mapY.Height = window.ClientHeight - 80;
        Clamp(mapY, Map - mapY.Height);
        mapX.SetPage(mapX.Width);
        mapY.SetPage(mapY.Height);
        if (!window.FullScreen)
        {
            window.RememberSize(window.ClientWidth, window.ClientHeight);
            window.FitDisplay();
            window.Chat.Top = window.ScreenHeight - 24;
            window.Chat.Width = window.ScreenWidth;
            window.ArrangeViews(true, true);
        }
        return true;
    }

    private static void Clamp(IPlacedScrollBar bar, int limit)
    {
        if (bar.Position > limit) bar.Position = limit;
    }
}

/// <summary>Finding the players marked on a map near the mouse.</summary>
public static class MapMarkers
{
    private const int Near = 20, Inset = 10, Margin = 18, Cell = 64;

    /// <summary>The pixel on the scrolled world map of a position in tiles (original 0x51B8DC).</summary>
    public static (int X, int Y) OnWorld((int X, int Y) tile, (int Width, int Height) picture, (int Columns, int Rows) map, (int X, int Y) scroll) => ((int)Math.Round((double)picture.Width * tile.X / (map.Columns * Cell) - scroll.X), (int)Math.Round((double)picture.Height * tile.Y / (map.Rows * Cell) - scroll.Y));

    /// <summary>The pixel on the corner map, which sits above the bottom edge and never lower than 18 pixels from it (original 0x51B8DC).</summary>
    public static (int X, int Y) OnCorner((int X, int Y) tile, (int Width, int Height) picture, (int Columns, int Rows) map, (int Left, int Top, int Height) board)
    {
        int x = (int)Math.Round((double)picture.Width * tile.X / (map.Columns * Cell)) + board.Left + Inset;
        int y = (int)Math.Round((double)picture.Height * tile.Y / (map.Rows * Cell)) + board.Top + board.Height - Margin - picture.Height;
        return (x, Math.Min(y, board.Height - Margin));
    }

    /// <summary>The players within 20 pixels of the mouse, by the sum of both distances, the nearest moved to the front; negative positions are not on the map (original 0x51B8DC).</summary>
    public static List<T> Under<T>(IEnumerable<T> players, (int X, int Y) mouse, Func<T, (int X, int Y)> tile, Func<(int X, int Y), (int X, int Y)> pixel) where T : class
    {
        List<T> found = new();
        T? nearest = null;
        int best = Near;
        foreach (T player in players)
        {
            (int X, int Y) place = tile(player);
            if (place.X < 0) continue;
            (int x, int y) = pixel(place);
            int distance = Math.Abs(x - mouse.X) + Math.Abs(y - mouse.Y);
            if (distance < Near) found.Add(player);
            if (distance < best) (best, nearest) = (distance, player);
        }
        if (nearest is null) return found;
        found.Remove(nearest);
        found.Insert(0, nearest);
        return found;
    }
}

/// <summary>What opening a message over the map needs from the window.</summary>
public interface IMessageWindow
{
    /// <summary>The players whose message marks lie at a point, or null when none can be looked for (0x51B8DC).</summary>
    IReadOnlyList<ListedPlayer>? PlayersWithMessagesAt(int x, int y);

    /// <summary>Original 0x4D0BF8.</summary>
    void ReadPending(ListedPlayer player);

    /// <summary>The own player's shown message (offset 0x28C).</summary>
    string PlayerNotice { set; }
}

/// <summary>Opening the messages marked on the map.</summary>
public static class MapMessages
{
    private const int StaffRank = 0, PrivateRank = 1, GuildRank = 2, MassRank = 3, StoredRank = 4, NoRank = 1000, ShownNameLength = 8;
    private const string MassPrefix = "\"Mass message:\"", GuildPrefix = "\"Guild message:\"";

    private static int Rank(ListedPlayer player)
    {
        if (player.PendingMessage.Length == 0) return player.Messages.Count > 0 ? StoredRank : NoRank;
        if (player.IsStaff) return StaffRank;
        if (player.PendingMessage.StartsWith(MassPrefix, StringComparison.Ordinal)) return MassRank;
        return player.PendingMessage.StartsWith(GuildPrefix, StringComparison.Ordinal) ? GuildRank : PrivateRank;
    }

    /// <summary>Opens the most pressing message marked at the point (0x51BE40).</summary>
    public static void OpenAt(IMessageWindow window, int x, int y)
    {
        if (window.PlayersWithMessagesAt(x, y) is not { } players) return;
        ListedPlayer? chosen = null;
        int best = NoRank;
        foreach (ListedPlayer player in players)
        {
            int rank = Rank(player);
            if (rank < best) (chosen, best) = (player, rank);
        }
        if (chosen is null) window.PlayerNotice = "";
        else if (best != StoredRank) window.ReadPending(chosen);
        else
        {
            ShowStored(window, chosen.Name, chosen.Messages[0]);
            chosen.Messages.RemoveAt(0);
        }
    }

    /// <summary>Shows a stored message after the sender's shortened name (0x51C2BC).</summary>
    public static void ShowStored(IMessageWindow window, string name, string message)
    {
        int bracket = name.IndexOf('(');
        if (bracket >= 0) name = Trim(name[..bracket]);
        if (name.Length > ShownNameLength) name = name[..ShownNameLength] + ".";
        window.PlayerNotice = name + ": " + message;
    }

    private static string Trim(string text)
    {
        int start = 0, end = text.Length;
        while (start < end && text[start] <= ' ') start++;
        while (end > start && text[end - 1] <= ' ') end--;
        return text[start..end];
    }
}

/// <summary>The mouse buttons as the window reports them.</summary>
public enum MouseButton
{
    Left,
    Right,
    Middle,
}

/// <summary>What releasing a mouse button needs from the window.</summary>
public interface IMouseWindow
{
    int Mode { get; }

    bool HasPlayer { get; }

    bool Online { get; }

    /// <summary>Whether the window may point at the map (0x51D864).</summary>
    bool CanPoint { get; }

    /// <summary>The left edge of the side panel and the corner of its list.</summary>
    int PanelLeft { get; }

    int InventoryLeft { get; }

    int InventoryTop { get; }

    MapSelection? Selection { get; }

    /// <summary>Original 0x5337B0.</summary>
    void Press(int key);

    /// <summary>Original 0x51830C.</summary>
    void PanelReleased(MouseButton button, int shift, int x, int y);

    /// <summary>Original 0x51AC84.</summary>
    void DropPiece();

    /// <summary>Original 0x516928.</summary>
    void UpdateButtons();
}

/// <summary>What the map window remembers between mouse events.</summary>
public sealed class MapMouse
{
    private const int EditorMode = 2, ReleaseKey = 11;
    private readonly IMouseWindow window;

    public MapMouse(IMouseWindow window) => this.window = window;

    public bool LeftHeld { get; set; }

    public bool RightHeld { get; set; }

    public bool MiddleHeld { get; set; }

    public bool SelectionPressed { get; set; }

    public bool DraggingSelection { get; set; }

    public bool Resizing { get; set; }

    public bool StartedOnPanel { get; set; }

    public bool PanelCaptured { get; set; }

    /// <summary>Set when the view has to be drawn again (offset 0x480).</summary>
    public byte Changed { get; set; }

    /// <summary>Original 0x51D644.</summary>
    public void Release(MouseButton button, int shift, int x, int y)
    {
        if (button == MouseButton.Left) LeftHeld = false;
        if (button == MouseButton.Middle) MiddleHeld = false;
        if (button == MouseButton.Right) RightHeld = false;
        if (window.Mode == 0 && window.HasPlayer) window.Press(ReleaseKey);
        if (window.Online || window.Mode != EditorMode) return;
        if (PanelCaptured || (x >= window.PanelLeft && (DraggingSelection || window.Selection is { Selecting: true } ? StartedOnPanel : true)))
        {
            window.PanelReleased(button, shift, x - window.InventoryLeft, y - window.InventoryTop);
            SelectionPressed = false;
            return;
        }
        if (!window.CanPoint) return;
        MapSelection? selection = window.Selection;
        if ((selection?.Left ?? 0) == (selection?.Right ?? 0) || (selection?.Top ?? 0) == (selection?.Bottom ?? 0)) SetSelecting(false);
        SelectionPressed = Resizing = false;
        if (DraggingSelection)
        {
            DraggingSelection = StartedOnPanel = false;
            if (selection is { Carrying: true })
            {
                if (selection.Source is null && x >= window.PanelLeft) selection.Carrying = false;
                else window.DropPiece();
            }
            else
            {
                if (selection is not null) selection.Selected = true;
                window.UpdateButtons();
                if (selection is not null) (selection.Left, selection.Top, selection.Right, selection.Bottom) = (selection.PieceX, selection.PieceY, selection.PieceX + selection.Width, selection.PieceY + selection.Height);
            }
        }
        Changed = 1;
        window.UpdateButtons();
    }

    private void SetSelecting(bool value)
    {
        if (window.Selection is { } selection) selection.Selecting = value;
        window.UpdateButtons();
    }
}

/// <summary>The small window that shows a hint beside the mouse (offset 0x494).</summary>
public interface IHintPopup
{
    string Caption { get; }

    /// <summary>The byte at offset 0x16C of the popup.</summary>
    bool Active { get; }

    /// <summary>The size the text needs within a width.</summary>
    (int Width, int Height) Measure(int maximumWidth, string text);

    void Activate(int left, int top, int width, int height, string text);

    void Hide();
}

/// <summary>The level the mouse points at.</summary>
public interface IPointedLevel : IEditedLevel
{
    /// <summary>Offset 0x4D.</summary>
    bool HasHeights { get; }

    /// <summary>Sets the terrain height of a corner (0x5829AC).</summary>
    void SetHeight(double cornerX, double cornerY, double height);
}

/// <summary>What moving the mouse over the window needs.</summary>
public interface IMouseMoveWindow : IPanelHoverWindow, IHoverWindow
{
    /// <summary>Global byte 0x59115C.</summary>
    bool HoverText { get; }

    IHintPopup? Hint { get; }

    /// <summary>The screen size (0x504734, 0x50474C).</summary>
    int ScreenWidth { get; }

    int ScreenHeight { get; }

    /// <summary>The player's view height (offset 0x208).</summary>
    int PlayerViewHeight { get; }

    /// <summary>The rows kept free at the bottom of the screen and their margin (globals 0x591688 and 0x59168C).</summary>
    int ReservedRows { get; }

    int ReservedMargin { get; }

    (int X, int Y) ToScreen(int x, int y);

    /// <summary>The left edge of the side panel.</summary>
    int PanelLeft { get; }

    bool HasScript { get; }

    /// <summary>The level the window points at (0x51D864).</summary>
    IPointedLevel? PointedLevel { get; }

    /// <summary>Original 0x51D9A0.</summary>
    double UnliftedY(double x, double y);

    /// <summary>Original 0x51DE80.</summary>
    void MarkDirty(int x, int y, int width, int height);

    IMovedPlayer? Player { get; }

    /// <summary>Whether the world map object exists (global 0x5930E8).</summary>
    bool HasWorldMap { get; }

    void MarkWorldChanged();

    /// <summary>Sets the byte at offset 0x481.</summary>
    void MarkTerrainEdited();

    /// <summary>Global byte 0x591198.</summary>
    bool HeightEditing { get; }

    /// <summary>Global byte 0x59119C.</summary>
    bool NpcsHidden { get; }

    /// <summary>Original 0x51D82C.</summary>
    IPlacedObject? BaddyAt(double x, double y);

    /// <summary>Original 0x51D968.</summary>
    IPlacedObject? ChestAt(double x, double y);

    /// <summary>Original 0x51D930.</summary>
    IPlacedObject? NpcAt(double x, double y);

    /// <summary>The translated hints (globals 0x591238, 0x591224, 0x59122C, 0x591228, 0x591230 and 0x59123C).</summary>
    string ClickCursorHint { get; }

    string CopyBaddyHint { get; }

    string CopyChestHint { get; }

    string CopyNpcHint { get; }

    string CopySelectionHint { get; }

    string CursorWord { get; }
}

/// <summary>Moving the mouse over the map window.</summary>
public sealed class MapMove
{
    private const int Play = 0, EditorView = 2, ControlKey = 4, Tile = 16, Level = 64, HeightGrid = 8, HintDrop = 0x14, ViewInset = 8, BarHeight = 0x18, BarGap = 2;
    private const int Baddy = 0, Npc = 1, Character = 2, Chest = 3, Template = 4, Player = 5, Height = 6;
    private const double Half = 0.5, LowestLeft = -0.5, LowestTop = -1, HighestLeft = 61.5, HighestTop = 61, PlayerRight = 2.5, PlayerTop = 1, PlayerBottom = 3;
    private readonly MapMouse mouse;
    private readonly MapEditing editing;
    private readonly MapPick pick;
    private readonly IMouseMoveWindow window;

    public MapMove(MapMouse mouse, MapEditing editing, MapPick pick, IMouseMoveWindow window) => (this.mouse, this.editing, this.pick, this.window) = (mouse, editing, pick, window);

    private MapSelection Selection => window.Selection ?? new MapSelection();

    private static string Number(int value) => MapHints.Number(value);

    private static string Pair(int x, int y) => $"({Number(x)}, {Number(y)})";

    /// <summary>DXDrawMouseMove (0x51C3D8).</summary>
    public void Move(int shift, int x, int y)
    {
        if (window.Mode == Play) Hover(x, y);
        else if (window.Online || window.Mode != EditorView) window.ShowDefaultCursor();
        else if (!mouse.PanelCaptured && (window.PanelLeft > x || mouse.DraggingSelection || window.Selection is { Selecting: true })) OverMap(shift, x, y);
        else MapHints.OverPanel(mouse, window, x - window.ViewLeft, y - window.ViewTop);
    }

    private void Hover(int x, int y)
    {
        if (!window.HoverText || !window.HasPlayer)
        {
            window.Hint?.Hide();
            return;
        }
        string text = MapHints.PlayerNames(window, x, y);
        if (text.Length == 0)
        {
            window.Hint?.Hide();
            return;
        }
        IHintPopup hint = window.Hint!;
        if (hint.Caption == text && hint.Active) return;
        var (width, height) = hint.Measure(window.ScreenWidth, text);
        int limit = window.PlayerViewHeight - ViewInset;
        if (window.ReservedRows > 0) limit = window.ScreenHeight - BarHeight - window.ReservedMargin - BarGap - window.ReservedRows * BarHeight;
        var (left, top) = window.ToScreen(x, Math.Min(y, limit - height));
        hint.Activate(left, top + HintDrop, width, height, text);
    }

    private void OverMap(int shift, int x, int y)
    {
        if (window.HasScript && !mouse.DraggingSelection && window.Selection is not ({ Carrying: true } or { Selected: true })) return;
        if (window.PointedLevel is not { } level)
        {
            window.ShowDefaultCursor();
            return;
        }
        double mapX = (window.CameraX + x - window.ViewOriginX) / (double)Tile, mapY = (window.CameraY + y - window.ViewOriginY) / (double)Tile;
        mapY = window.UnliftedY(mapX, mapY);
        if (mouse.Resizing && mouse.SelectionPressed) PickUp(level);
        if (mouse.DraggingSelection) Drag(level, shift, y, mapX, mapY);
        else if (mouse.SelectionPressed && window.Selection is { Selecting: true } selection) Stretch(selection, mapX, mapY);
        else Point(level, mapX, mapY);
        bool grab = mouse.DraggingSelection;
        if (!mouse.DraggingSelection && !mouse.SelectionPressed) grab = Offer(level, mapX, mapY);
        if (grab) window.ShowMoveCursor();
        else window.ShowDefaultCursor();
    }

    private void PickUp(IPointedLevel level)
    {
        MapSelection selection = Selection;
        if (!(selection.Width == 1 && selection.Height == 1 && level.TileAt(selection.PieceX, selection.PieceY) == selection.Tiles[0])) editing.PlacePiece();
        mouse.DraggingSelection = mouse.Resizing = true;
    }

    private void Drag(IPointedLevel level, int shift, int y, double mapX, double mapY)
    {
        MapSelection selection = Selection;
        int oldX = selection.PieceX, oldY = selection.PieceY;
        selection.PieceX = ScriptMath.Round(mapX - selection.GrabX / (double)Tile);
        selection.PieceY = ScriptMath.Round(mapY - selection.GrabY / (double)Tile);
        if (selection.Carrying)
        {
            Carry(level, selection, shift, y);
            Describe(selection);
        }
        else
        {
            if (window.HasPlayer && (oldX != selection.PieceX || oldY != selection.PieceY))
                window.MarkDirty(Math.Min(selection.PieceX, oldX), Math.Min(selection.PieceY, oldY), Math.Abs(selection.PieceX - oldX) + selection.Width, Math.Abs(selection.PieceY - oldY) + selection.Height);
            window.ShowStatus($"  {Pair(selection.PieceX, selection.PieceY)} -> {Pair(selection.PieceX + selection.Width, selection.PieceY + selection.Height)} = {Pair(selection.Width, selection.Height)}");
        }
        mouse.Changed = 1;
    }

    private void Carry(IPointedLevel level, MapSelection selection, int shift, int y)
    {
        if (selection.PickedKind is Baddy or Chest && selection.Source is IPlacedObject placed)
        {
            (placed.X, placed.Y) = (selection.PieceX, selection.PieceY);
            level.MarkChanged();
        }
        else if (selection.PickedKind == Npc && selection.Source is IPlacedObject npc)
        {
            npc.MoveTo(selection.PieceX, selection.PieceY);
            level.MarkChanged();
            npc.MarkLevelChanged();
        }
        else if (selection.PickedKind == Height && window.HasWorldMap)
        {
            window.MarkWorldChanged();
            double height = (pick.StartRow - y - selection.GrabY) / (double)Tile + pick.StartHeight;
            if ((shift & ControlKey) != 0) height = ScriptMath.Round(height);
            level.SetHeight(pick.CornerX, pick.CornerY, height);
            window.MarkTerrainEdited();
        }
        else if (selection.PickedKind == Player) CarryPlayer(selection);
    }

    private void CarryPlayer(MapSelection selection)
    {
        IMovedPlayer player = window.Player!;
        double x = selection.PieceX, y = selection.PieceY;
        if (x == player.X && y == player.Y) return;
        if (Math.Abs(y - player.Y) > Math.Abs(x - player.X)) player.SetDirection(y > player.Y ? 2 : 0);
        else player.SetDirection(x > player.X ? 3 : 1);
        player.X = x;
        player.Y = y;
        if (!player.HasLevelAbove && player.Y < LowestTop) player.Y = LowestTop;
        if (!player.HasLevelLeft && player.X < LowestLeft) player.X = LowestLeft;
        if (!player.HasLevelBelow && player.Y > HighestTop) player.Y = HighestTop;
        if (!player.HasLevelRight && player.X > HighestLeft) player.X = HighestLeft;
        player.Moved();
    }

    private void Describe(MapSelection selection)
    {
        string? word = selection.PickedKind switch
        {
            Baddy => window.ObjectName(selection.Tiles[0]),
            Chest => window.ChestHint,
            Npc or Character or Template => window.NpcHint,
            Player => window.CursorWord,
            _ => null,
        };
        if (word is not null) window.ShowStatus($"{word} -> {Pair(selection.PieceX, selection.PieceY)}");
    }

    private void Stretch(MapSelection selection, double mapX, double mapY)
    {
        (selection.Right, selection.Bottom) = (ScriptMath.Round(mapX + Half), ScriptMath.Round(mapY + Half));
        if (!window.Player!.Editing) (selection.Right, selection.Bottom) = (Math.Clamp(selection.Right, 0, Level), Math.Clamp(selection.Bottom, 0, Level));
        window.ShowStatus($"  {Pair(selection.Left, selection.Top)} -> {Pair(selection.Right, selection.Bottom)} = {Pair(Math.Abs(selection.Left - selection.Right), Math.Abs(selection.Top - selection.Bottom))}");
        mouse.Changed = 1;
    }

    private void Point(IPointedLevel level, double mapX, double mapY)
    {
        int x = ScriptMath.Round(mapX + Half), y = ScriptMath.Round(mapY + Half), tile = level.TileAt(x, y);
        window.ShowStatus($"  {Pair(x, y)} - {window.TileHint} {Pair(tile % Tile, tile / Tile)}");
    }

    private bool Offer(IPointedLevel level, double mapX, double mapY)
    {
        IMovedPlayer player = window.Player!;
        if (player.Editing && player.X + Half <= mapX && player.X + PlayerRight > mapX && player.Y + PlayerTop <= mapY && player.Y + PlayerBottom > mapY) return Status(window.ClickCursorHint);
        if (level.HasHeights && window.HeightEditing && ScriptMath.Round(mapX + Half) % HeightGrid == 0 && ScriptMath.Round(mapY + Half) % HeightGrid == 0) return Status("Terrain Height Spot");
        if (window.BaddyAt(mapX, mapY) is not null) return Status(window.CopyBaddyHint);
        if (window.ChestAt(mapX, mapY) is not null) return Status(window.CopyChestHint);
        if (!window.NpcsHidden && window.NpcAt(mapX, mapY) is not null) return Status(window.CopyNpcHint);
        if (window.Selection is not ({ Selecting: true } or { Selected: true })) return false;
        MapSelection selection = Selection;
        int left = Math.Min(selection.Left, selection.Right), top = Math.Min(selection.Top, selection.Bottom);
        int right = Math.Abs(selection.Left - selection.Right) + left, bottom = Math.Abs(selection.Top - selection.Bottom) + top;
        return left <= mapX && right > mapX && top <= mapY && bottom > mapY && Status(window.CopySelectionHint);
    }

    private bool Status(string text)
    {
        window.ShowStatus(text);
        return true;
    }
}

/// <summary>A player the arrow keys can carry over the map in the editor.</summary>
public interface IMovedPlayer
{
    bool InLevel { get; }

    bool Editing { get; }

    /// <summary>Whether a level adjoins above, to the left, below and to the right (offsets 0x2F4, 0x2EC, 0x2FC, 0x304).</summary>
    bool HasLevelAbove { get; }

    bool HasLevelLeft { get; }

    bool HasLevelBelow { get; }

    bool HasLevelRight { get; }

    double X { get; set; }

    double Y { get; set; }

    void SetDirection(int direction);

    void SetCursor(string name);

    /// <summary>Original 0x5326F4.</summary>
    void Moved();
}

/// <summary>A scroll bar moved in small steps.</summary>
public interface ISteppedBar
{
    int Position { get; set; }

    int SmallChange { get; }
}

/// <summary>What the arrow keys need from the window.</summary>
public interface IMoveWindow
{
    IMovedPlayer? Player { get; }

    ISteppedBar Horizontal { get; }

    ISteppedBar Vertical { get; }

    /// <summary>Marks the view to be drawn again (offset 0x480).</summary>
    void Invalidate();
}

/// <summary>What changes of focus need from the window.</summary>
public interface IFocusWindow
{
    int Mode { get; }

    /// <summary>Offset 0x400.</summary>
    bool Locked { set; }

    bool ChatVisible { get; }

    bool ChatCanFocus { get; }

    void FocusChat();

    void ClearActiveControl();

    /// <summary>Whether this window is the screen's active one.</summary>
    bool IsActive { get; }

    /// <summary>Original 0x586150.</summary>
    void Focus();
}

/// <summary>The steps of switching between full screen and a window.</summary>
public interface ISizeWindow
{
    /// <summary>While set, resizing is not checked (global 0x5911B8).</summary>
    bool ResizeUnchecked { set; }

    bool FullScreen { get; }

    int ComboBox1Index { get; set; }

    /// <summary>Original 0x585FE8.</summary>
    void PrepareSwitch();

    /// <summary>Original 0x46922C.</summary>
    void StoreWindow();

    void ShowDefaultCursor();

    /// <summary>Original 0x5862D4.</summary>
    void EnterDisplay();

    /// <summary>Original 0x469258.</summary>
    void RestoreWindow();

    /// <summary>Original 0x58627C.</summary>
    void LeaveDisplay();

    void SetWindowState(int state);

    /// <summary>Original 0x50E360.</summary>
    void ArrangeViews(bool first, bool second);

    /// <summary>Original 0x50E308.</summary>
    void PlaceStatus();

    /// <summary>Original 0x5866AC.</summary>
    void FitDisplay();

    /// <summary>Original 0x585DB0.</summary>
    void ApplyDisplay();

    /// <summary>Original 0x50E258.</summary>
    void ArrangeWindow();

    void Announce(string message);

    /// <summary>Original 0x511034.</summary>
    void SelectArrowAndShowCursor();

    /// <summary>Marks the view to be drawn again (offset 0x480).</summary>
    void Invalidate();
}

/// <summary>Arrow keys, focus and the size switch of the map window.</summary>
public static class MapNavigation
{
    private const int Left = 37, Up = 38, Right = 39, Down = 40, EditorView = 2, Maximised = 2;

    /// <summary>Moves the editing player or scrolls the map; returns what is left of the key (0x5105F0).</summary>
    public static int MoveKey(IMoveWindow window, int key)
    {
        if (window.Player is not { InLevel: true } player) return key;
        if (key is < Left or > Down) return key;
        if (!player.Editing)
        {
            ISteppedBar bar = key is Up or Down ? window.Vertical : window.Horizontal;
            bar.Position += key is Up or Left ? -bar.SmallChange : bar.SmallChange;
            return 0;
        }
        switch (key)
        {
            case Up:
                player.Y -= 1;
                if (!player.HasLevelAbove && player.Y < -1) player.Y = -1;
                player.SetDirection(0);
                break;
            case Left:
                player.X -= 1;
                if (!player.HasLevelLeft && player.X < -0.5) player.X = -0.5;
                player.SetDirection(1);
                break;
            case Down:
                player.Y += 1;
                if (!player.HasLevelBelow && player.Y > 61) player.Y = 61;
                player.SetDirection(2);
                break;
            default:
                player.X += 1;
                if (!player.HasLevelRight && player.X > 61.5) player.X = 61.5;
                player.SetDirection(3);
                break;
        }
        player.SetCursor("editorcursor2");
        window.Invalidate();
        player.Moved();
        return 0;
    }

    /// <summary>Gives the keys to the map (0x5138C8).</summary>
    public static void FocusMap(IFocusWindow window)
    {
        window.Locked = false;
        if (window.Mode == EditorView) window.ClearActiveControl();
        else if (window.IsActive) window.Focus();
    }

    /// <summary>Gives the keys to the panel or the chat box (0x51392C).</summary>
    public static void FocusPanel(IFocusWindow window)
    {
        if (window.Mode == EditorView) window.Locked = true;
        else if (window.ChatVisible && window.ChatCanFocus)
        {
            window.Locked = true;
            window.FocusChat();
        }
    }

    /// <summary>Switches between full screen and a window (0x510F34).</summary>
    public static void ToggleSize(ISizeWindow window)
    {
        window.ResizeUnchecked = true;
        int chosen = window.ComboBox1Index;
        window.PrepareSwitch();
        if (window.FullScreen)
        {
            window.StoreWindow();
            window.ShowDefaultCursor();
            window.EnterDisplay();
            window.SetWindowState(Maximised);
        }
        else
        {
            window.RestoreWindow();
            window.LeaveDisplay();
            window.SetWindowState(0);
        }
        window.ArrangeViews(false, false);
        window.PlaceStatus();
        window.FitDisplay();
        window.ApplyDisplay();
        window.ArrangeWindow();
        window.Announce(window.FullScreen ? "Switched to fullscreen" : "Switched to window mode");
        window.ComboBox1Index = chosen;
        window.Invalidate();
        window.SelectArrowAndShowCursor();
        window.ResizeUnchecked = false;
    }
}

/// <summary>What picking something up with the left button needs from the window.</summary>
public interface IPickWindow
{
    /// <summary>Whether the window points at a level (0x51D864).</summary>
    bool HasLevel { get; }

    /// <summary>Whether that level has heights (offset 0x4D).</summary>
    bool HasHeights { get; }

    int LevelColumn { get; }

    int LevelRow { get; }

    /// <summary>The own player, when it may be moved as an editor object.</summary>
    IPickedObject? Player { get; }

    bool EditorMode { get; }

    /// <summary>The player's position (0x5287B8, 0x5288F8).</summary>
    double PlayerX { get; }

    double PlayerY { get; }

    /// <summary>Whether the world map object exists (global 0x5930E8).</summary>
    bool HasWorldMap { get; }

    /// <summary>Global byte 0x591198.</summary>
    bool HeightEditing { get; }

    /// <summary>Global byte 0x59119C.</summary>
    bool NpcsHidden { get; }

    /// <summary>Original 0x51D930.</summary>
    IPlacedObject? NpcAt(double x, double y);

    /// <summary>Original 0x51D82C.</summary>
    IPlacedObject? BaddyAt(double x, double y);

    /// <summary>Original 0x51D968.</summary>
    IPlacedObject? ChestAt(double x, double y);

    /// <summary>Original 0x582054.</summary>
    double TerrainHeight(double x, double y);

    /// <summary>The mouse row on the screen (0x43C618).</summary>
    int CursorY { get; }

    /// <summary>Original 0x586444.</summary>
    int DisplayTop { get; }

    MapSelection? Selection { get; }

    /// <summary>Original 0x516928.</summary>
    void UpdateButtons();
}

/// <summary>Picking up the player, a height corner or an object under the mouse.</summary>
public sealed class MapPick
{
    private const int Baddy = 0, Npc = 1, Chest = 3, Player = 5, Height = 6, Corner = 8, Tile = 16, LevelSize = 64;
    private const double Inset = 0.5, Width = 2.5, Top = 1, Bottom = 3;
    private readonly MapMouse mouse;
    private readonly MapEditing editing;
    private readonly IPickWindow window;

    public MapPick(MapMouse mouse, MapEditing editing, IPickWindow window) => (this.mouse, this.editing, this.window) = (mouse, editing, window);

    /// <summary>The height corner being dragged, in tiles (offsets 0x41C and 0x420).</summary>
    public int CornerX { get; set; }

    public int CornerY { get; set; }

    /// <summary>The mouse row and the height when the corner was taken (offsets 0x424 and 0x430).</summary>
    public int StartRow { get; set; }

    public double StartHeight { get; set; }

    private MapSelection Selection => window.Selection ?? new MapSelection();

    /// <summary>Takes what lies at a map position (0x51B2A8); false when nothing does.</summary>
    public bool TryPick(double x, double y)
    {
        if (!window.HasLevel) return false;
        if (window.Player is { } own && window.EditorMode && window.PlayerX + Inset <= x && window.PlayerX + Width > x && window.PlayerY + Top <= y && window.PlayerY + Bottom > y)
        {
            PutDownCarried();
            Take(own, Player);
            MapSelection selection = Selection;
            selection.PieceX = ScriptMath.Round(window.PlayerX);
            selection.PieceY = ScriptMath.Round(window.PlayerY);
            Grab(selection, x, y);
            return true;
        }
        if (window.HasHeights && window.HasWorldMap && window.HeightEditing && ScriptMath.Round(x + Inset) % Corner == 0 && ScriptMath.Round(y + Inset) % Corner == 0)
        {
            TakeCorner(x, y);
            return true;
        }
        if (!window.NpcsHidden && window.NpcAt(x, y) is { } npc) return TakeObject(npc, Npc, x, y);
        if (window.BaddyAt(x, y) is { } baddy) return TakeObject(baddy, Baddy, x, y);
        return window.ChestAt(x, y) is { } chest && TakeObject(chest, Chest, x, y);
    }

    private void PutDownCarried()
    {
        if (!Selection.Selected) return;
        editing.PlacePiece();
        Selection.Selected = false;
        window.UpdateButtons();
    }

    private void Take(IPickedObject? picked, int kind)
    {
        MapSelection selection = Selection;
        selection.Selecting = false;
        window.UpdateButtons();
        mouse.DraggingSelection = true;
        selection.Carrying = true;
        selection.Source = picked;
        selection.PickedKind = kind;
    }

    private bool TakeObject(IPlacedObject picked, int kind, double x, double y)
    {
        PutDownCarried();
        Take(picked, kind);
        MapSelection selection = Selection;
        if (kind == Baddy) selection.Tiles = new[] { picked.BaddyType };
        selection.PieceX = ScriptMath.Round(picked.X);
        selection.PieceY = ScriptMath.Round(picked.Y);
        Grab(selection, x, y);
        return true;
    }

    private static void Grab(MapSelection selection, double x, double y)
    {
        selection.GrabX = ScriptMath.Round((x - selection.PieceX) * Tile);
        selection.GrabY = ScriptMath.Round((y - selection.PieceY) * Tile);
    }

    private void TakeCorner(double x, double y)
    {
        Take(null, Height);
        CornerX = ScriptMath.Round(x + Inset);
        CornerY = ScriptMath.Round(y + Inset);
        MapSelection selection = Selection;
        (selection.PieceX, selection.PieceY, selection.GrabX, selection.GrabY) = (CornerX, CornerY, 0, 0);
        StartHeight = window.TerrainHeight(window.LevelColumn * LevelSize + CornerX, window.LevelRow * LevelSize + CornerY);
        StartRow = window.CursorY - window.DisplayTop;
    }
}

/// <summary>What generating a world map picture needs.</summary>
public interface IMapPictureHost
{
    bool Confirm(string title, string question);
    void Begin(int width, int height);
    string? Find(string level);
    bool Taller { get; }
    double Height(int x, int y);
    void Report(string level);
    void DrawLevel(string file, int shift, int left, int top, int side);
    void Blank(int left, int top, int side);
    bool Cancelled { get; }
    void End();
    string? AskFile(string suggested, string filter);
    void SaveIndexed(string file);
    void Discard();
}

/// <summary>Generating the picture of a world map.</summary>
public static class MapPictureMaker
{
    private const int Side = 56, Cell = 64;
    private const double Tall = 55;

    /// <summary>After asking, draws each listed level 56 pixels square, taking the level below and shifting up where a corner of tall terrain reaches 55, blanking missing ones; unless cancelled the picture is saved as an indexed PNG (original 0x520444).</summary>
    public static void Run(IMapPictureHost host, IReadOnlyList<string> levels, int columns, int rows, string folder)
    {
        if (!host.Confirm("Generate map", "Generating the map may take some minutes. Proceed?")) return;
        host.Begin(columns * Side, rows * Side);
        bool cancelled = false;
        for (int index = 0; index < levels.Count && !cancelled; index++)
        {
            int column = index % columns, row = index / columns;
            string? file = levels[index].Length > 0 ? host.Find(levels[index]) : null;
            if (file is null) host.Blank(column * Side, row * Side, Side);
            else
            {
                host.Report(Path.GetFileName(file));
                int shift = 0;
                if (host.Taller && rows - 1 > row && Reaches(host, column, row))
                {
                    shift = -Cell;
                    file = host.Find(levels[columns * (row + 1) + column]) ?? file;
                }
                host.DrawLevel(file, shift, column * Side, row * Side, Side);
            }
            cancelled = host.Cancelled;
        }
        host.End();
        try
        {
            if (!cancelled && host.AskFile(folder + "map.png", "PNG (*.png)|*.png|All file types|*.*") is { } chosen) host.SaveIndexed(Path.GetExtension(chosen).Length <= 1 ? chosen + ".png" : chosen);
        }
        catch (Exception) { }
        finally { host.Discard(); }
    }

    private static bool Reaches(IMapPictureHost host, int column, int row) => host.Height(column * Cell, row * Cell) >= Tall || host.Height((column + 1) * Cell, row * Cell) >= Tall || host.Height(column * Cell, (row + 1) * Cell) >= Tall || host.Height((column + 1) * Cell, (row + 1) * Cell) >= Tall;
}

/// <summary>The entries stacked at the edge of the game view (global list 0x592F60, shown while byte 0x591130 is set).</summary>
public interface IEdgeMenu
{
    bool Shown { get; }

    int Width { get; }

    int Count { get; }

    /// <summary>Marks one entry as chosen and clears the others.</summary>
    void Choose(int index);
}

/// <summary>What pressing a mouse button needs beyond what releasing it does.</summary>
public interface IPressWindow : IMouseWindow
{
    /// <summary>One while a text or menu is shown over the game (0x5286DC).</summary>
    int OverlayState { get; }

    int OverlayPage { get; }

    int EnabledFeatures { get; }

    bool EditorMode { get; }

    int ViewWidth { get; }

    /// <summary>The player's level column and row.</summary>
    int Column { get; }

    int Row { get; }

    IEdgeMenu EdgeMenu { get; }

    /// <summary>Original 0x5138C8.</summary>
    void FocusMap();

    /// <summary>Original 0x51392C.</summary>
    void FocusPanel();

    /// <summary>Original 0x543904.</summary>
    bool TryOverlayClick(int x, int y);

    void CloseOverlay();

    /// <summary>Original 0x51BFFC.</summary>
    void PickOverlayLine(int x, int y);

    /// <summary>Original 0x519E38.</summary>
    void ShowProfileAtCursor();

    /// <summary>Original 0x51BE40.</summary>
    void MessagePlayerAt(int x, int y);

    /// <summary>Runs a player action with its parameters (0x53369C).</summary>
    void Act(int action, string parameters);

    /// <summary>The map position under the cursor (0x51A18C, 0x51A1D0).</summary>
    (double X, double Y) CursorPosition { get; }

    /// <summary>Original 0x53E7A8.</summary>
    void TriggerMouse(string name, double x, double y);

    /// <summary>Original 0x5482B0.</summary>
    void SendMouseTrigger(string name, double x, double y);

    /// <summary>Original 0x517D34.</summary>
    void PanelPressed(MouseButton button, int shift, int x, int y);

    /// <summary>Original 0x51DE80.</summary>
    void MarkDirty(int x, int y, int width, int height);

    bool HasScript { get; }

    void ScriptEvent(string name, string parameters);

    int CameraX { get; }

    int CameraY { get; }

    /// <summary>Where the map is drawn inside the window (offsets 0x414 and 0x418).</summary>
    int ViewOriginX { get; }

    int ViewOriginY { get; }

    /// <summary>Original 0x51D9A0.</summary>
    double UnliftedY(double x, double y);

    /// <summary>Picks the object at a map position into the selection (0x51B2A8).</summary>
    bool TryPick(double x, double y);

    void ShowMoveCursor();

    /// <summary>Original 0x5152F4.</summary>
    void CopyToPiece();

    /// <summary>Original 0x515FC4.</summary>
    void PlacePiece();

    /// <summary>Original 0x516150.</summary>
    void ClearSelection();

    /// <summary>Original 0x51590C.</summary>
    void FillTiles(bool shift);
}

/// <summary>Pressing a mouse button over the map window.</summary>
public sealed class MapPress
{
    private const int EditorView = 2, ShiftKey = 1, ControlKey = 4, ClickAction = 10, ProfileFeature = 0x800, MessageFeature = 0x400, Entry = 16, Level = 64, Tile = 16;
    private const double Half = 0.5;
    private readonly MapMouse state;
    private readonly IPressWindow window;

    public MapPress(MapMouse state, IPressWindow window) => (this.state, this.window) = (state, window);

    /// <summary>DXDrawMouseDown (0x51A254).</summary>
    public void Press(MouseButton button, int shift, int x, int y)
    {
        if (button == MouseButton.Left) state.LeftHeld = true;
        if (button == MouseButton.Middle) state.MiddleHeld = true;
        if (button == MouseButton.Right) state.RightHeld = true;
        string name = button switch { MouseButton.Left => "left", MouseButton.Middle => "middle", MouseButton.Right => "right", _ => "" };
        if (window.Mode == 0) Play(button, name, shift, x, y);
        else if (!window.Online && window.Mode == EditorView) Edit(button, name, shift, x, y);
    }

    private void Play(MouseButton button, string name, int shift, int x, int y)
    {
        window.FocusMap();
        if (!window.HasPlayer) return;
        if (window.OverlayState == 1 && window.OverlayPage == 2 && window.TryOverlayClick(x, y))
        {
            window.CloseOverlay();
            return;
        }
        if (window.OverlayState == 1 && window.OverlayPage == 1 && (shift & ControlKey) != 0)
        {
            window.PickOverlayLine(x, y);
            return;
        }
        IEdgeMenu menu = window.EdgeMenu;
        if (menu.Shown && window.ViewWidth - menu.Width <= x && menu.Count * Entry > y)
        {
            menu.Choose(y / Entry);
            return;
        }
        if (window.Online && button == MouseButton.Right && (window.EnabledFeatures & ProfileFeature) > 0) window.ShowProfileAtCursor();
        if ((window.OverlayState == 1 && window.OverlayPage == 1) || (window.EnabledFeatures & MessageFeature) > 0) window.MessagePlayerAt(x, y + 8);
        window.Act(ClickAction, name);
        var (mapX, mapY) = window.CursorPosition;
        window.TriggerMouse(name + "mouse", mapX, mapY);
        if (window.Online) window.SendMouseTrigger(name + "mouse", mapX - (window.Column * Level), mapY - (window.Row * Level));
    }

    private void Edit(MouseButton button, string name, int shift, int x, int y)
    {
        state.PanelCaptured = false;
        MapSelection? selection = window.Selection;
        if (x >= window.PanelLeft)
        {
            window.FocusPanel();
            state.DraggingSelection = state.Resizing = false;
            if (state.StartedOnPanel) window.MarkDirty(selection?.PieceX ?? 0, selection?.PieceY ?? 0, selection?.Width ?? 0, selection?.Height ?? 0);
            state.StartedOnPanel = false;
            SetSource(null);
            window.PanelPressed(button, shift, x - window.InventoryLeft, y - window.InventoryTop);
            return;
        }
        if (window.Mode == EditorView) window.FocusMap();
        if (window.HasScript && !state.DraggingSelection && selection is not ({ Carrying: true } or { Selected: true }))
        {
            window.ScriptEvent("mousedown", name);
            return;
        }
        if (!window.CanPoint) return;
        int left = Math.Min(selection?.Left ?? 0, selection?.Right ?? 0), top = Math.Min(selection?.Top ?? 0, selection?.Bottom ?? 0);
        int right = Math.Abs((selection?.Left ?? 0) - (selection?.Right ?? 0)) + left, bottom = Math.Abs((selection?.Top ?? 0) - (selection?.Bottom ?? 0)) + top;
        double mapX = (window.CameraX + x - window.ViewOriginX) / (double)Tile, mapY = (window.CameraY + y - window.ViewOriginY) / (double)Tile;
        mapY = window.UnliftedY(mapX, mapY);
        bool inside = left <= mapX && right > mapX && top <= mapY && bottom > mapY;
        if (button == MouseButton.Right) RightPress(shift, mapX, mapY, left, top, inside);
        else if (state.DraggingSelection) PutDown();
        else
        {
            SetSource(null);
            if (window.TryPick(mapX, mapY)) window.ShowMoveCursor();
            else if (window.Selection is ({ Selecting: true } or { Selected: true }) && inside) Lift(mapX, mapY, left, top);
            else StartRectangle(mapX, mapY);
        }
        state.Changed = 1;
        window.UpdateButtons();
    }

    private void RightPress(int shift, double mapX, double mapY, int left, int top, bool inside)
    {
        SetSource(null);
        if (window.TryPick(mapX, mapY)) Duplicate();
        else if (inside && window.Selection is ({ Selecting: true } or { Selected: true }))
        {
            if (window.Selection is { Selecting: true }) window.CopyToPiece();
            else window.PlacePiece();
            state.DraggingSelection = true;
            Hold(mapX, mapY, left, top);
            SetSelected(false);
        }
        else
        {
            if (window.Selection is { Selected: true }) window.PlacePiece();
            else window.FillTiles((shift & ShiftKey) != 0);
            state.DraggingSelection = false;
            SetSelected(false);
        }
        SetSelecting(false);
    }

    private void Duplicate()
    {
        if (window.Selection is not { Source: { } source } selection || selection.PickedKind is not (0 or 1 or 3)) return;
        IPickedObject copy = source.Duplicate();
        if (selection.PickedKind != 1) copy.JoinLevelOf(source);
        copy.MarkLevelChanged();
        selection.Source = copy;
    }

    private void PutDown()
    {
        if (window.Selection is { Carrying: true }) window.DropPiece();
        else
        {
            SetSource(null);
            if (window.Selection is { } s) (s.Left, s.Top, s.Right, s.Bottom) = (s.PieceX, s.PieceY, s.PieceX + s.Width, s.PieceY + s.Height);
            SetSelected(true);
            state.DraggingSelection = false;
            if (window.Selection is not { Carrying: true }) state.Resizing = true;
            state.SelectionPressed = true;
        }
        state.StartedOnPanel = false;
    }

    private void Lift(double mapX, double mapY, int left, int top)
    {
        if (window.Selection is { Selecting: true })
        {
            window.CopyToPiece();
            window.ClearSelection();
        }
        state.DraggingSelection = true;
        if (window.Selection is { } selection) (selection.Carrying, selection.PickedKind) = (false, -1);
        Hold(mapX, mapY, left, top);
        SetSelecting(false);
        SetSelected(false);
    }

    private void StartRectangle(double mapX, double mapY)
    {
        if (window.Selection is { Selected: true })
        {
            window.PlacePiece();
            SetSelected(false);
        }
        if (window.Selection is { } s)
        {
            (s.Left, s.Top) = (ScriptMath.Round(mapX + Half), ScriptMath.Round(mapY + Half));
            (s.Right, s.Bottom) = (s.Left, s.Top);
            if (!window.EditorMode) (s.Left, s.Top) = (Math.Clamp(s.Left, 0, Level), Math.Clamp(s.Top, 0, Level));
        }
        SetSelecting(true);
        state.SelectionPressed = true;
    }

    private void Hold(double mapX, double mapY, int left, int top)
    {
        if (window.Selection is not { } selection) return;
        (selection.GrabX, selection.GrabY) = (ScriptMath.Round((mapX - left - Half) * Tile), ScriptMath.Round((mapY - top - Half) * Tile));
        (selection.PieceX, selection.PieceY) = (left, top);
    }

    private void SetSource(IPickedObject? source)
    {
        if (window.Selection is { } selection) selection.Source = source;
    }

    private void SetSelecting(bool value)
    {
        if (window.Selection is { } selection) selection.Selecting = value;
        window.UpdateButtons();
    }

    private void SetSelected(bool value)
    {
        if (window.Selection is { } selection) selection.Selected = value;
        window.UpdateButtons();
    }
}

/// <summary>A level object the editor can pick up with the right button.</summary>
public interface IPickedObject
{
    /// <summary>Makes a copy of the object (0x527CC8, 0x5586CC, 0x575A08 by kind).</summary>
    IPickedObject Duplicate();

    /// <summary>Takes the source's level and joins its list.</summary>
    void JoinLevelOf(IPickedObject source);

    /// <summary>Marks the object's level as changed.</summary>
    void MarkLevelChanged();
}

/// <summary>The map editor's selected rectangle and the piece being carried over the map.</summary>
public sealed class MapSelection
{
    public int Left { get; set; }

    public int Top { get; set; }

    public int Right { get; set; }

    public int Bottom { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public int PieceX { get; set; }

    public int PieceY { get; set; }

    /// <summary>The carried piece's tiles by row.</summary>
    public int[] Tiles { get; set; } = System.Array.Empty<int>();

    /// <summary>The object being moved or copied with the right button (offset 0x48).</summary>
    public IPickedObject? Source { get; set; }

    /// <summary>What kind it is, or -1 (offset 0x5C).</summary>
    public int PickedKind { get; set; }

    /// <summary>Where inside the piece it was taken hold of, in pixels.</summary>
    public int GrabX { get; set; }

    public int GrabY { get; set; }

    /// <summary>The steps that can be undone, oldest first (offset 0x74).</summary>
    public System.Collections.Generic.List<UndoStep>? UndoSteps { get; set; }

    /// <summary>Set while a tile rectangle is marked (offset 0x60).</summary>
    public bool Selecting { get; set; }

    /// <summary>Set while a taken up piece is selected (offset 0x61).</summary>
    public bool Selected { get; set; }

    /// <summary>Set while an object or palette item is held (offset 0x62).</summary>
    public bool Carrying { get; set; }

    /// <summary>Copies the marked or taken up tiles into an unnamed block for the name window, row by row (original 0x5174F4).</summary>
    public void TakeObject(bool hasLevel, System.Func<int, int, int> tileAt, System.Action<int, int, int[]> nameIt)
    {
        if (!hasLevel || !Selecting && !Selected) return;
        int x = System.Math.Min(Left, Right), y = System.Math.Min(Top, Bottom), width = System.Math.Abs(Right - Left), height = System.Math.Abs(Bottom - Top);
        int[] tiles = new int[width * height];
        for (int at = 0; at < tiles.Length; at++) tiles[at] = tileAt(x + at % width, y + at / width);
        nameIt(width, height, tiles);
    }

    /// <summary>The marked or taken up tiles as hex numbers: a comma list, and a braced grid padded to five columns, on one line when one tile wide (original 0x521D98).</summary>
    public void ShowTileCodes(bool hasLevel, System.Func<int, int, int> tileAt, System.Action<string, string> show)
    {
        if (!hasLevel || !Selecting && !Selected) return;
        int x = System.Math.Min(Left, Right), y = System.Math.Min(Top, Bottom), width = System.Math.Abs(Right - Left), height = System.Math.Abs(Bottom - Top);
        System.Text.StringBuilder list = new(), grid = new();
        for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
            {
                if (list.Length > 0) list.Append(',');
                if (grid.Length > 0) grid.Append(',');
                if (column == 0 && row > 0) grid.Append("\r\n");
                string code = "0x" + tileAt(x + column, y + row).ToString("X");
                list.Append(code);
                grid.Append(code.PadLeft(5));
            }
        show(list.ToString(), width > 1 ? "{\r\n" + grid + "\r\n}" : "{" + grid + "}");
    }

    /// <summary>Offers a new link over the marked or taken up rectangle, whichever corner it was started from (original 0x5167A8).</summary>
    public void LinkSelection(bool hasLevel, System.Action<int, int, int, int> openLink)
    {
        if (hasLevel && (Selecting || Selected)) openLink(System.Math.Min(Left, Right), System.Math.Min(Top, Bottom), System.Math.Abs(Right - Left), System.Math.Abs(Bottom - Top));
    }
}

/// <summary>The overview map of a world: a picture over a grid of levels.</summary>
public interface IWorldMap
{
    bool HasPicture { get; }

    int PictureWidth { get; }

    int PictureHeight { get; }

    /// <summary>Whether the level names are loaded (offset 0x8C).</summary>
    bool HasNames { get; }

    int Columns { get; }

    int Rows { get; }

    string NameAt(int index);

    /// <summary>The height of the ground at a point of the map, in map pixels (0x582120).</summary>
    double GroundHeight(double x, double y);
}

/// <summary>What a click on the overview map needs from the window.</summary>
public interface IWarpWindow
{
    /// <summary>Global 0x5930E8.</summary>
    IWorldMap? WorldMap { get; }

    bool HasPlayer { get; }

    /// <summary>How far the shown map is scrolled (player offsets 0x26C and 0x270).</summary>
    int ScrollX { get; }

    int ScrollY { get; }

    /// <summary>Original 0x56B0D4.</summary>
    string LevelFileName(string name);

    bool Online { get; }

    /// <summary>Shows the command as the player's chat line for the given time (offsets 0x88 and 0x130).</summary>
    void Say(string text, int time);

    /// <summary>Original 0x54870C.</summary>
    void SendChat(string text);

    /// <summary>Original 0x52C7CC.</summary>
    void WarpPlayer(string level, double x, double y);
}

/// <summary>Warping by a click on the overview map.</summary>
public static class MapWarp
{
    private const int LevelSize = 64, ChatTime = 60;

    /// <summary>Warps to the level and tile under a point of the map (0x51BFFC).</summary>
    public static void WarpTo(IWarpWindow window, int x, int y)
    {
        if (window.WorldMap is not { HasPicture: true, PictureWidth: > 0, PictureHeight: > 0 } map || !window.HasPlayer || !map.HasNames) return;
        int across = unchecked((x + window.ScrollX) * map.Columns * LevelSize) / map.PictureWidth;
        int down = unchecked((window.ScrollY + y) * map.Rows * LevelSize) / map.PictureHeight;
        down = unchecked(down + unchecked(ScriptMath.Round(map.GroundHeight(across, down)) * map.PictureHeight) / (map.Rows << 6));
        int column = across / LevelSize, row = down / LevelSize;
        if (column < 0 || column >= map.Columns || row < 0 || row >= map.Rows) return;
        int insideX = across - column * LevelSize, insideY = down - row * LevelSize;
        string level = window.LevelFileName(map.NameAt(map.Columns * row + column));
        if (!window.Online)
        {
            window.WarpPlayer(level, insideX, insideY);
            return;
        }
        string command = $"warpto {insideX} {insideY} {level}";
        window.Say(command, ChatTime);
        window.SendChat(command);
    }
}
