using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Alpaxis.Forge.Engine.Script;

namespace Alpaxis.Forge.Engine.Adventure;

/// <summary>What can be reloaded when a file arrives or changes.</summary>
public interface IReloadHost<TImage> where TImage : class
{
    void ForgetScripts();
    void ReloadAnimation(string name);
    void ReloadSound(string file);
    bool DrawingReady { set; }
    IEnumerable<TImage> ImagesNamed(string file);
    IEnumerable<TImage> DependentsOf(TImage image);
    void Unload(TImage image);
    void Load(TImage image, string file);
    void RefreshPlayerLooks(string file);
    void RefreshListIcons(string file);
    string ProtectedListFile { get; }
    void ReloadProtectedList();
    string? MapFile { get; }
    void LoadWorldMap(string file);
    void DropMap();
    string TileDefinitionsFile { get; }
    void ReloadTileDefinitions();
    string? MapPictureFile { get; }
    void RemakeMapPicture();
    string ObjectDefinitionsFile { get; }
    void ReloadObjectDefinitions();
}

/// <summary>Reloading whatever uses a changed file.</summary>
public static class ChangedFileReload
{
    /// <summary>Animations and sounds reload by themselves; any other file reloads images and their dependents, then player looks, icons, definitions and the map that use it (original 0x51EAB0).</summary>
    public static void Run<TImage>(IReloadHost<TImage> host, string file, bool scripts) where TImage : class
    {
        if (scripts) host.ForgetScripts();
        string extension = Path.GetExtension(file);
        if (extension == ".gani") host.ReloadAnimation(file[..^5]);
        else if (extension == ".wav") host.ReloadSound(file);
        else Others(host, file);
    }

    private static void Others<TImage>(IReloadHost<TImage> host, string file) where TImage : class
    {
        host.DrawingReady = false;
        List<TImage> images = new();
        foreach (TImage image in host.ImagesNamed(file))
        {
            images.Add(image);
            foreach (TImage dependent in host.DependentsOf(image))
                if (!images.Contains(dependent)) images.Add(dependent);
        }
        for (int index = images.Count - 1; index >= 0; index--) host.Unload(images[index]);
        foreach (TImage image in images) host.Load(image, file);
        host.DrawingReady = true;
        host.RefreshPlayerLooks(file);
        if (file.StartsWith("plisticon", StringComparison.Ordinal)) host.RefreshListIcons(file);
        if (file == host.ProtectedListFile) host.ReloadProtectedList();
        if (host.MapFile is { } map && Path.GetFileName(map) == file)
        {
            if (Path.GetExtension(file).ToLowerInvariant() == ".gmap") host.LoadWorldMap(map);
            else
            {
                host.DropMap();
                host.ReloadTileDefinitions();
            }
        }
        else if (host.TileDefinitionsFile == file) host.ReloadTileDefinitions();
        if (host.MapPictureFile == file) host.RemakeMapPicture();
        if (host.ObjectDefinitionsFile == file) host.ReloadObjectDefinitions();
    }
}

/// <summary>The local player as the chat box changes it.</summary>
public interface IChatPlayer
{
    string ChatText { set; }

    /// <summary>How long the name stays shown (offset 0x25C).</summary>
    int NameTicks { set; }

    /// <summary>The countdown of the bubble over the player (offset 0x130).</summary>
    int BubbleTicks { set; }

    /// <summary>Original 0x5337B0.</summary>
    void Press(int key);
}

/// <summary>The chat edit box and what it sends to.</summary>
public interface IChatWindow
{
    string Text { get; set; }

    void Select(int start, int length);

    IChatPlayer? Player { get; }

    bool Online { get; }

    /// <summary>Original 0x546DA4.</summary>
    void SendToAll(string message);

    /// <summary>Original 0x54870C.</summary>
    void SendChat(string message);
}

/// <summary>The chat edit box with the lines typed before.</summary>
public sealed class ChatBox
{
    private const int Enter = 13, Up = 38, Down = 40, Left = 37, Right = 39, Kept = 100, ShownTicks = 60, SpokenTicks = 61, TalkKey = 3;
    private const string ToAll = "toall:";
    private readonly IChatWindow window;

    public ChatBox(IChatWindow window) => this.window = window;

    /// <summary>The newest line first; the first entry is the one being typed (offset 0x404).</summary>
    public List<string> History { get; } = new();

    /// <summary>The history line shown (offset 0x408).</summary>
    public int Position { get; set; }

    /// <summary>Edit1KeyDown; returns what is left of the key (0x513A00).</summary>
    public int KeyDown(int key)
    {
        switch (key)
        {
            case Enter:
                Submit();
                return key;
            case Up:
                return Browse(Math.Min(Position + 1, History.Count - 1)) ? 0 : key;
            case Down:
                return Browse(Math.Max(Position - 1, 0)) ? 0 : key;
            case Left or Right:
                return key;
            default:
                Position = 0;
                return key;
        }
    }

    private bool Browse(int target)
    {
        int old = Position;
        Position = target;
        if (old == target) return false;
        History[old] = window.Text;
        window.Text = History[target];
        window.Select(0, window.Text.Length);
        return true;
    }

    private void Submit()
    {
        History[0] = window.Text;
        if (window.Text.Length > 0)
        {
            History.Insert(0, "");
            if (History.Count > Kept) History.RemoveAt(Kept);
        }
        Position = 0;
        Send(Trim(window.Text));
        window.Text = "";
    }

    private void Send(string line)
    {
        if (line.StartsWith(ToAll, StringComparison.Ordinal))
        {
            if (window.Online) window.SendToAll(Trim(line[ToAll.Length..]));
            return;
        }
        if (window.Player is not { } player) return;
        if (line == "showname")
        {
            player.NameTicks = ShownTicks;
            return;
        }
        player.ChatText = line;
        bool power = line == "showap";
        player.BubbleTicks = power ? ShownTicks : SpokenTicks;
        if (window.Online) window.SendChat(power ? "" : line);
        player.Press(TalkKey);
    }

    private static string Trim(string text)
    {
        int first = 0, last = text.Length;
        while (first < last && text[first] <= ' ') first++;
        while (last > first && text[last - 1] <= ' ') last--;
        return text[first..last];
    }
}

/// <summary>Taking an object class from the editor's list.</summary>
public static class ClassPick
{
    private const int Icons = 48, Placing = 4;

    /// <summary>Clears the other list, announces the new choice, and for a press left of 48 pixels on a ticked list with a level starts placing the named class (original 0x5210B4).</summary>
    public static void Press(Action clearOther, Action choose, bool ticked, int index, bool hasLevel, int x, Action resetSelection, Func<int, string> name, Action<string> take, Action<string> hint, string first, string second, Action<int> startPlacing)
    {
        clearOther();
        choose();
        if (!ticked || index < 0 || x >= Icons || !hasLevel) return;
        resetSelection();
        take(name(index));
        hint(first + " " + second);
        startPlacing(Placing);
    }
}

/// <summary>Reopening and closing a computer's connection.</summary>
public static class ComputerLink
{
    /// <summary>When there is a socket, drops it and connects to the given address (original 0x524AA8).</summary>
    public static void Reconnect<TSocket>(TSocket? socket, string address, Action disconnect, Action<string> connect) where TSocket : class
    {
        if (socket is null) return;
        disconnect();
        connect(address);
    }

    /// <summary>Closes the socket when there is one, then finishes the disconnect (original 0x524B04).</summary>
    public static void Close<TSocket>(TSocket? socket, Action<TSocket> close, Action finish) where TSocket : class
    {
        if (socket is not null) close(socket);
        finish();
    }
}

/// <summary>Putting the mouse pointer on a spot of the level.</summary>
public static class CursorPlacement
{
    private const double Pixels = 16;

    /// <summary>Moves the pointer to the level position, less the view's height offset, through the view origin, scroll, margin and window corner (original 0x51A0BC).</summary>
    public static void Move(double x, double y, double lift, (int X, int Y) origin, (int X, int Y) scroll, (int X, int Y) margin, (int X, int Y) corner, Action<int, int> setPointer) =>
        setPointer((int)Math.Round(x * Pixels) + origin.X - scroll.X + margin.X + corner.X, (int)Math.Round((y - lift) * Pixels) + origin.Y - scroll.Y + margin.Y + corner.Y);
}

/// <summary>A part of the sprite sheet and the offset from the cursor it is drawn at.</summary>
public readonly record struct CursorSprite(int SourceX, int SourceY, int Width, int Height, int OffsetX, int OffsetY);

/// <summary>The editor's preview of what is about to be placed under the cursor.</summary>
public static class CursorPreview
{
    private const int Tile = 16;

    /// <summary>The sprite for a kind: 0 takes the object table row (source, size and hotspot); unknown kinds have none (original 0x512CDC).</summary>
    public static CursorSprite? Sprite(int kind, (int SourceX, int SourceY, int Width, int Height, int HotX, int HotY) row) => kind switch
    {
        0 => new(row.SourceX, row.SourceY, row.Width, row.Height, Tile - row.HotX, Tile - row.HotY),
        1 or 4 => new(0, 182, 45, 48, 0, 0),
        2 => new(49, 182, 32, 44, 8, 2),
        3 => new(113, 188, 32, 32, 0, 0),
        _ => null
    };

    /// <summary>The screen position of the cursor tile, raised when the ground there is above zero (original 0x512CDC).</summary>
    public static (int X, int Y) Position(int column, int row, (int X, int Y) boardOrigin, (int X, int Y) view, double ground) => (column * Tile + boardOrigin.X - view.X, row * Tile + boardOrigin.Y - view.Y - Math.Max(0, (int)Math.Round(ground * Tile)));

    /// <summary>While dragging or placing, draws the sprite when nothing is picked; then outlines the selection when one is shown (original 0x512CDC).</summary>
    public static void Draw(bool active, bool placing, CursorSprite? sprite, (int X, int Y) position, Action<CursorSprite, int, int> blit, bool outlined, Action outline)
    {
        if (active && placing && sprite is { } part) blit(part, position.X + part.OffsetX, position.Y + part.OffsetY);
        if (outlined) outline();
    }
}

/// <summary>Putting the default file names back.</summary>
public interface IDefaultFilesHost
{
    void RestoreStartLevel();
    void RestoreStartScript();
    bool HasMap { get; }
    void LoadMap();
    void RestorePicture();
    void RestoreList();
    void LoadList();
    void LoadMapPicture();
}

/// <summary>Restoring defaults before a new board.</summary>
public static class DefaultFiles
{
    /// <summary>Puts each default name back, loading the map when none is, then the list and the map picture (original 0x50D9C8).</summary>
    public static void Restore(IDefaultFilesHost host)
    {
        host.RestoreStartLevel();
        host.RestoreStartScript();
        if (!host.HasMap) host.LoadMap();
        host.RestorePicture();
        host.RestoreList();
        host.LoadList();
        host.LoadMapPicture();
    }
}

/// <summary>A link rectangle in tiles.</summary>
public sealed record LinkArea(int Left, int Top, int Width, int Height);

/// <summary>What a double click on the game window can reach.</summary>
public interface IDoubleClickHost
{
    int Mode { get; }
    bool SideListShown { get; }
    (int X, int Y) Mouse { get; }
    int BoardWidth { get; }
    int SideListWidth { get; }
    IReadOnlyList<object?> SideList { get; }
    bool OpenListed(object entry);
    bool HasBoard { get; }
    void RaiseDouble();
    void SendDouble();
    bool Online { get; }
    bool HasLevel { get; }
    bool AnimationTakesPress { get; }
    void PressAnimation(string action, string button);
    int SelectedKind { get; }
    object? Selected { get; }
    void OpenEditor(int kind, object selected);
    void EndDrag();
    int BoardRight { get; }
    (int X, int Y) TileUnder((int X, int Y) mouse);
    bool OpenSignAt(int x, int y);
    IReadOnlyList<LinkArea> Links { get; }
    void OpenLink(LinkArea link);
}

/// <summary>Double clicking the game window.</summary>
public static class DoubleClick
{
    private const int Row = 16;

    /// <summary>In mode 0 a side list row opens its entry, otherwise the board hears the double click; offline in mode 2 the picked animation, object, sign or link under the mouse is opened (original 0x51E150).</summary>
    public static void Run(IDoubleClickHost host)
    {
        if (host.Mode == 0 && host.SideListShown)
        {
            (int x, int y) = host.Mouse;
            if (host.BoardWidth - host.SideListWidth <= x && host.SideList.Count * Row > y)
            {
                if (host.SideList[y / Row] is { } entry) host.OpenListed(entry);
                return;
            }
        }
        if (host.Mode == 0)
        {
            if (!host.HasBoard) return;
            host.RaiseDouble();
            if (host.Online) host.SendDouble();
            return;
        }
        if (host.Online || host.Mode != 2 || !host.HasLevel) return;
        if (host.AnimationTakesPress)
        {
            host.PressAnimation("mousedown", "double");
            return;
        }
        if (host.SelectedKind is 0 or 1 or 3 && host.Selected is { } selected)
        {
            host.OpenEditor(host.SelectedKind, selected);
            return;
        }
        host.EndDrag();
        (int X, int Y) mouse = host.Mouse;
        if (!host.HasBoard || host.BoardRight <= mouse.X) return;
        (int column, int row) = host.TileUnder(mouse);
        if (host.OpenSignAt(column, row)) return;
        foreach (LinkArea link in host.Links)
        {
            if (column < link.Left || column > link.Left + link.Width || row < link.Top || row > link.Top + link.Height) continue;
            host.OpenLink(link);
            return;
        }
    }
}

/// <summary>The drawing resources being made.</summary>
public interface IDrawingMaker<TImage>
{
    void MakeBackBuffer();
    IReadOnlyList<TImage?> Images { get; }
    bool NeedsTexture(TImage image);
    void MakeTexture(TImage image);
    void StartDevice();
    void MakeFrontBuffer(int width, int height, int transparent);
    void MakeBoardSurfaces();
    void ResetFrames();
}

/// <summary>Making the drawing resources.</summary>
public static class DrawingCreate
{
    private const int Side = 48, Transparent = 0x840000;

    /// <summary>Makes the zoomed back buffer when scaled above 1 with a board, textures, device, the 48 pixel buffer and board surfaces (original 0x511058).</summary>
    public static void Run<TImage>(double scale, bool hasBoard, IDrawingMaker<TImage> maker) where TImage : class
    {
        if (scale > 1 && hasBoard) maker.MakeBackBuffer();
        foreach (TImage? image in maker.Images)
            if (image is not null && maker.NeedsTexture(image)) maker.MakeTexture(image);
        maker.StartDevice();
        maker.MakeFrontBuffer(Side, Side, Transparent);
        if (hasBoard) maker.MakeBoardSurfaces();
        maker.ResetFrames();
    }
}

/// <summary>The drawing resources the game window holds.</summary>
public interface IDrawingResources<TImage, TSurface>
{
    bool Ready { set; }
    void FreeBackBuffer();
    IReadOnlyList<TImage> Images { get; }
    void Unload(TImage image);
    void FreeFrontBuffer();
    void ReleaseDevice();
    IReadOnlyList<TSurface> Surfaces { get; }
    TSurface? Overlay { get; }
    void Release(TSurface surface);
    void ReleaseBoard();
}

/// <summary>Releasing the drawing resources.</summary>
public static class DrawingRelease
{
    /// <summary>Marks drawing unready while buffers, images, the device, surfaces and the board are released (original 0x51118C).</summary>
    public static void Run<TImage, TSurface>(IDrawingResources<TImage, TSurface> resources) where TSurface : class
    {
        resources.Ready = false;
        resources.FreeBackBuffer();
        foreach (TImage image in resources.Images)
            if (image is not null) resources.Unload(image);
        resources.FreeFrontBuffer();
        resources.ReleaseDevice();
        foreach (TSurface surface in resources.Surfaces) resources.Release(surface);
        if (resources.Overlay is { } overlay) resources.Release(overlay);
        resources.ReleaseBoard();
        resources.Ready = true;
    }
}

/// <summary>Restoring and losing the drawing resources.</summary>
public static class DrawingRestore
{
    /// <summary>Unless already restoring: makes the resources, notes it in the log and restores the device (original 0x5137FC).</summary>
    public static void Restored(ref bool restoring, Action make, Action note, Action restoreDevice)
    {
        if (restoring) return;
        restoring = true;
        make();
        note();
        restoreDevice();
        restoring = false;
    }

    /// <summary>Releases the resources and notes it in the log (original 0x513874).</summary>
    public static void Lost(Action release, Action note)
    {
        release();
        note();
    }
}

/// <summary>What a file dropped on the editor is used as.</summary>
public enum Drop { Text, Picture, Animation, Open }

/// <summary>Files dragged onto the editor window.</summary>
public static class DroppedFiles
{
    private static Drop Kind(string file) => Path.GetExtension(file).ToLowerInvariant() switch { ".txt" => Drop.Text, ".gif" or ".png" or ".mng" => Drop.Picture, ".gani" => Drop.Animation, _ => Drop.Open };

    /// <summary>In mode 2, uses each existing file by its extension; text, pictures and animations only when dropped alone, other files are opened (original 0x50D718).</summary>
    public static void Take(int mode, IReadOnlyList<string> files, Func<string, bool> exists, Action<Drop, string> use)
    {
        if (mode != 2) return;
        foreach (string file in files)
        {
            if (!exists(file)) continue;
            Drop kind = Kind(file);
            if (kind == Drop.Open || files.Count == 1) use(kind, file);
        }
    }
}

/// <summary>The editor steps that place an object made from a dropped file.</summary>
public interface IDropTarget<T>
{
    (double X, double Y) ToLevel(double x, double y);
    T Make(int x, int y);
    void AddToLevel(T item);
    void Pick(T item);
    void Record(T item);
    void Finish();
}

/// <summary>Placing a dropped picture or script file where the pointer is.</summary>
public static class DroppedObject
{
    private const double Tile = 16;

    /// <summary>The script for a dropped animation file, from its DEFAULTPARAM1 to 8, DEFAULTATTR1 to 9, DEFAULTHEAD and DEFAULTBODY lines (original 0x56E6E4).</summary>
    public static string AnimationScript(string animation, IEnumerable<string> lines)
    {
        Dictionary<string, string> defaults = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines)
            if (line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } words && words[0].StartsWith("DEFAULT", StringComparison.OrdinalIgnoreCase)) defaults[words[0]] = words[1];
        string Of(string key) => defaults.TryGetValue(key, out string? value) ? value : "";
        string[] Numbered(string key, int count) => Enumerable.Range(1, count).Select(number => Of(key + number)).ToArray();
        return CharacterScript(animation, Numbered("DEFAULTPARAM", 8), Of("DEFAULTHEAD"), Of("DEFAULTBODY"), Numbered("DEFAULTATTR", 9));
    }

    /// <summary>The script for a dropped animation: shows the character, sets the animation with its eight attributes less trailing empty ones, then head, body and numbered strings; section signs part the lines (original 0x50D324).</summary>
    public static string CharacterScript(string animation, IReadOnlyList<string> attributes, string head, string body, IReadOnlyList<string> numbered)
    {
        System.Text.StringBuilder script = new("if (created) {\u00A7  showcharacter;\u00A7");
        script.Append("  setcharani ").Append(animation).Append(',').Append(string.Join(',', attributes).TrimEnd(',')).Append(";\u00A7");
        if (head.Length > 0) script.Append("  setcharprop #3,").Append(head).Append(";\u00A7");
        if (body.Length > 0) script.Append("  setcharprop #8,").Append(body).Append(";\u00A7");
        for (int index = 0; index < numbered.Count; index++)
            if (numbered[index].Length > 0) script.Append("  setcharprop #P").Append(index + 1).Append(',').Append(numbered[index]).Append(";\u00A7");
        return script.Append("}\u00A7").ToString();
    }

    /// <summary>Makes an object at the pointer's tile, fills it from the file, adds it to the level and picks it up; nothing without a level or file (original 0x50D190, 0x50CF7C).</summary>
    public static void Place<T>(bool hasLevel, bool fileExists, (int X, int Y) pointer, (int X, int Y) windowOrigin, (int X, int Y) scroll, (int X, int Y) margin, IDropTarget<T> target, Action<T> fill)
    {
        if (!hasLevel || !fileExists) return;
        (double x, double y) = target.ToLevel((pointer.X - windowOrigin.X + scroll.X - margin.X) / Tile, (pointer.Y - windowOrigin.Y + scroll.Y - margin.Y) / Tile);
        T item = target.Make((int)Math.Round(x), (int)Math.Round(y));
        fill(item);
        target.AddToLevel(item);
        target.Pick(item);
        target.Record(item);
        target.Finish();
    }
}

/// <summary>The tiles of a rectangle as they were before an edit.</summary>
public sealed record UndoStep(int X, int Y, int Width, int Height, int[] Tiles);

/// <summary>What undoing and pasting need from the window.</summary>
public interface IHistoryWindow : IEditWindow
{
    /// <summary>Original 0x5156F0.</summary>
    void PastePiece();

    /// <summary>The player's view on the display (offsets 0x1FC to 0x208).</summary>
    (int Left, int Width, int Top, int Height) PlayerView { get; }

    void MoveCursor(int x, int y);
}

/// <summary>The editor's undo steps and its paste button.</summary>
public sealed class EditHistory
{
    private const int Limit = 128, Level = 64;
    private readonly MapMouse mouse;
    private readonly IHistoryWindow window;

    public EditHistory(MapMouse mouse, IHistoryWindow window) => (this.mouse, this.window) = (mouse, window);

    /// <summary>Remembers a rectangle's tiles, dropping the oldest step beyond 128 (0x517198).</summary>
    public void Record(int x, int y, int width, int height)
    {
        if (window.Level is not { } level || window.Selection?.UndoSteps is not { } steps) return;
        int[] tiles = new int[Math.Max(width * height, 0)];
        for (int column = 0; column < width; column++)
            for (int row = 0; row < height; row++)
                tiles[row * width + column] = level.TileAt(x + column, y + row);
        steps.Add(new UndoStep(x, y, width, height, tiles));
        if (steps.Count > Limit) steps.RemoveAt(0);
        window.UpdateButtons();
    }

    /// <summary>Puts back the newest step and marks its rectangle unless it covers a whole level (0x517328).</summary>
    public void Undo()
    {
        if (window.Level is not { } level || !window.HasPlayer || window.Selection is not { UndoSteps: { Count: > 0 } steps } selection) return;
        UndoStep step = steps[^1];
        for (int column = 0; column < step.Width; column++)
            for (int row = 0; row < step.Height; row++)
                level.SetTile(step.X + column, step.Y + row, step.Tiles[row * step.Width + column]);
        window.MarkDirty(step.X, step.Y, step.Width, step.Height);
        bool marked = step.Width < Level || step.Height < Level;
        if (marked) (selection.Left, selection.Top, selection.Right, selection.Bottom) = (step.X, step.Y, step.X + step.Width, step.Y + step.Height);
        selection.Selecting = marked;
        window.UpdateButtons();
        selection.Selected = false;
        window.UpdateButtons();
        steps.RemoveAt(steps.Count - 1);
        window.UpdateButtons();
        mouse.Changed = 1;
    }

    /// <summary>The paste button: pastes, then puts the mouse in the middle of the view (0x51712C).</summary>
    public void Paste()
    {
        if (!window.HasPlayer) return;
        window.PastePiece();
        var (left, width, top, height) = window.PlayerView;
        int x = window.DisplayLeft + left + width / 2;
        window.MoveCursor(x, window.DisplayTop + top + height / 2);
        mouse.Changed = 1;
    }
}

/// <summary>What the editor knows when it decides which buttons work.</summary>
public sealed record EditorSituation(bool HasLevel, bool FirstMode, bool SecondMode, bool Flagged, int PickedKind, bool HasPicked, bool PickedIsBoard, int UndoCount, int ClipWidth, int ClipHeight, bool ClipFlag, int LinkCount, int ObjectCount);

/// <summary>Which of the editor's buttons are enabled; undo, paste, links, those needing only a level, those needing a selection (also in a mode) and the object set ones.</summary>
public sealed record EditorButtonStates(bool Undo, bool Paste, bool Links, bool Common, bool OnSelection, bool OnSelectionInMode, bool Objects)
{
    /// <summary>Works out the states; without a level only the object buttons can stay enabled (original 0x516928).</summary>
    public static EditorButtonStates Of(EditorSituation now)
    {
        bool objects = now.ObjectCount > 0;
        if (!now.HasLevel) return new EditorButtonStates(false, false, false, false, false, false, objects);
        bool mode = now.FirstMode || now.SecondMode;
        bool selection = (mode || now.Flagged || now.PickedKind >= 0 && now.HasPicked) && !now.PickedIsBoard;
        return new EditorButtonStates(now.UndoCount > 0, now.ClipWidth > 0 && now.ClipHeight > 0 || now.ClipFlag, now.LinkCount > 0, true, selection, selection && mode, objects);
    }
}

/// <summary>The steps of leaving play for the level editor.</summary>
public interface IEditorEntry<TLevel> where TLevel : class
{
    bool Online { get; }
    bool Editor { get; }
    void Warn();
    void DropConnection();
    void ResetPlayer();
    string Attribute(int index);
    void ClearAttribute(int index);
    void ResetScale();
    void StopSounds();
    void EnterEditorMode();
    void DropNeighbours();
    object TakeOldLevels();
    void CloseDebugger();
    string PlayerLevel { get; }
    TLevel? FindOpen(string name);
    string NewLevelName(string name);
    void ResetLooks();
    TLevel OpenTab(string name);
    void PlaceCursor(TLevel level);
    void Remember(TLevel level);
    void Release(object oldLevels);
    void ShowEditorControls();
    void Arrange();
}

/// <summary>Entering the level editor.</summary>
public static class EditorEntry
{
    private const int Attributes = 30;
    private const string Tutorial = "offlinetutorial_";

    /// <summary>Refused online or in the editor client. Otherwise play state is cleared and the player's level shown, opening it when needed; with no level, or a tutorial one, a new level and plain looks are used (original 0x51416C).</summary>
    public static void Run<TLevel>(IEditorEntry<TLevel> host) where TLevel : class
    {
        if (host.Online || host.Editor)
        {
            host.Warn();
            return;
        }
        host.DropConnection();
        host.ResetPlayer();
        for (int index = 0; index < Attributes; index++)
            if (host.Attribute(index).Contains(".gani", StringComparison.Ordinal)) host.ClearAttribute(index);
        host.ResetScale();
        host.StopSounds();
        host.EnterEditorMode();
        host.DropNeighbours();
        object old = host.TakeOldLevels();
        host.CloseDebugger();
        string name = host.PlayerLevel;
        TLevel? level = host.FindOpen(name);
        if (level is null)
        {
            if (name.Length == 0 || name.StartsWith(Tutorial, StringComparison.Ordinal))
            {
                name = host.NewLevelName(name);
                for (int index = 0; index < Attributes; index++)
                    if (host.Attribute(index).Length > 0) host.ClearAttribute(index);
                host.ResetLooks();
            }
            level = host.OpenTab(name);
            host.PlaceCursor(level);
        }
        host.Remember(level);
        host.Release(old);
        host.ShowEditorControls();
        host.Arrange();
    }
}

/// <summary>The editor buttons the keys stand for, by the form's field offset.</summary>
public enum EditorButton
{
    Tab = 0x318,
    Script = 0x31C,
    Save = 0x320,
    Undo = 0x328,
    Cut = 0x32C,
    Copy = 0x330,
    Paste = 0x334,
    Clear = 0x338,
    Links = 0x340,
    Level = 0x344,
    Play = 0x348,
}

/// <summary>A level held in memory while it is written again.</summary>
public interface ILevelBuffer : System.IDisposable
{
    void LoadFrom(string path);

    void Clear();

    void SaveTo(string path);
}

/// <summary>A level read only to be written again.</summary>
public interface IRewrittenLevel : System.IDisposable
{
    /// <summary>Original 0x57B060.</summary>
    void LoadFrom(ILevelBuffer buffer);

    /// <summary>Original 0x57B7E8.</summary>
    void SaveTo(ILevelBuffer buffer);
}

/// <summary>What the editor keys ask of the window.</summary>
public interface IEditorKeyWindow
{
    /// <summary>Whether a combo box or the control at offset 0x380 has the keys.</summary>
    bool Typing { get; }

    bool ButtonEnabled(EditorButton button);

    /// <summary>Original 0x5163E4.</summary>
    void ScriptButton();

    /// <summary>Original 0x51712C.</summary>
    void PasteButton();

    /// <summary>Original 0x516890.</summary>
    void LinksButton();

    /// <summary>Original 0x51E704.</summary>
    void PlayButton();

    /// <summary>Original 0x520444.</summary>
    void SaveMapPicture();

    /// <summary>The level names listed by the object at global 0x5930E8, or null without it.</summary>
    IReadOnlyList<string>? LevelNames { get; }

    /// <summary>Original 0x504954.</summary>
    string LevelPath(string name);

    ILevelBuffer NewBuffer();

    IRewrittenLevel NewLevel(string name);
}

/// <summary>The map window's keys while editing.</summary>
public static class EditorKeys
{
    private const int Backspace = 0x08, Insert = 0x2D, Delete = 0x2E, KeyC = 0x43, KeyL = 0x4C, KeyM = 0x4D, KeyN = 0x4E, KeyO = 0x4F;
    private const int KeyP = 0x50, KeyQ = 0x51, KeyS = 0x53, KeyV = 0x56, KeyX = 0x58, KeyZ = 0x5A;

    /// <summary>Presses the button a key stands for (0x5108CC).</summary>
    public static void KeyPressed(IEditorKeyWindow window, IEditorButtons buttons, int key, KeyModifiers modifiers)
    {
        bool free = !window.Typing, shift = modifiers.HasFlag(KeyModifiers.Shift), alt = modifiers.HasFlag(KeyModifiers.Alt), control = modifiers.HasFlag(KeyModifiers.Control);
        bool Enabled(EditorButton button) => window.ButtonEnabled(button);
        switch (key & 0xFFFF)
        {
            case KeyN when control && Enabled(EditorButton.Tab):
                buttons.TabButton();
                break;
            case KeyO when control && Enabled(EditorButton.Script):
                window.ScriptButton();
                break;
            case KeyS when control:
                if (Enabled(EditorButton.Save)) buttons.SaveButton();
                break;
            case KeyS:
                if (Enabled(EditorButton.Level) && free) buttons.LevelButton();
                break;
            case KeyQ when control:
                RewriteLevels(window);
                break;
            case KeyV when control && Enabled(EditorButton.Paste):
                window.PasteButton();
                break;
            case KeyX when control && Enabled(EditorButton.Cut):
                buttons.CutButton();
                break;
            case KeyC when control && Enabled(EditorButton.Copy):
                buttons.CopyButton();
                break;
            case Delete when shift:
                if (Enabled(EditorButton.Cut)) buttons.CutButton();
                break;
            case Delete:
                if (Enabled(EditorButton.Clear)) buttons.ClearButton();
                break;
            case Insert when shift:
                if (Enabled(EditorButton.Paste)) window.PasteButton();
                break;
            case Insert when control && Enabled(EditorButton.Copy):
                buttons.CopyButton();
                break;
            case Backspace when alt && Enabled(EditorButton.Undo):
            case KeyZ when control && Enabled(EditorButton.Undo):
                buttons.UndoButton();
                break;
            case KeyL when Enabled(EditorButton.Links) && free:
                window.LinksButton();
                break;
            case KeyP when Enabled(EditorButton.Play) && free:
                window.PlayButton();
                break;
            case KeyM when free:
                window.SaveMapPicture();
                break;
        }
    }

    private static void RewriteLevels(IEditorKeyWindow window)
    {
        if (window.LevelNames is not { } names) return;
        int count = names.Count;
        for (int i = 0; i < count; i++)
        {
            using ILevelBuffer buffer = window.NewBuffer();
            buffer.LoadFrom(window.LevelPath(names[i]));
            using (IRewrittenLevel level = window.NewLevel(names[i]))
            {
                level.LoadFrom(buffer);
                buffer.Clear();
                level.SaveTo(buffer);
            }
            buffer.SaveTo(window.LevelPath(names[i]));
        }
    }
}

/// <summary>The panels and tool windows that depend on whether the client edits.</summary>
public interface IToolWindows
{
    bool Editor { get; }
    bool HasEditorPanel { get; }
    void DropEditorPanel();
    bool HasFirstLoginPanel { get; }
    bool HasSecondLoginPanel { get; }
    void DropFirstLoginPanel();
    void DropSecondLoginPanel();
    void Create(string window);
    void Translate(string window);
}

/// <summary>Matching the windows to the kind of client.</summary>
public static class EditorWindows
{
    /// <summary>The windows made outside the editor, in order.</summary>
    public static readonly IReadOnlyList<string> Made = new[] { "LinkList", "EditLink", "EditSigns", "AddObject", "EditFlags", "EditBaddy", "EditChest", "NPCScript", "Debugger", "EditCharacter", "TilesArray" };

    /// <summary>The editor drops its panels; otherwise, unless only the first login panel remains, the windows are made and translated and the login panels dropped (original 0x513E88).</summary>
    public static void Match(IToolWindows host)
    {
        if (host.Editor)
        {
            if (host.HasEditorPanel) host.DropEditorPanel();
            if (host.HasSecondLoginPanel) host.DropSecondLoginPanel();
            return;
        }
        if (!host.HasSecondLoginPanel && host.HasFirstLoginPanel) return;
        foreach (string window in Made)
        {
            host.Create(window);
            host.Translate(window);
        }
        if (host.HasFirstLoginPanel) host.DropFirstLoginPanel();
        if (host.HasSecondLoginPanel) host.DropSecondLoginPanel();
    }
}

/// <summary>The pieces of one painted frame of the game window.</summary>
public interface IFrameHost
{
    bool CanDraw { get; }
    int Mode { get; }
    int Width { get; }
    int Height { get; }
    bool Editor { get; }
    int LoadStage { get; }
    int PlayerCount { get; }
    (int Width, int Height)? Logo { get; }
    void ClearAndCentreLogo(int x, int y);
    bool HasStrip { get; }
    void DrawStrip(int x, int y, int width, int height);
    void DrawBoard();
    bool HasBoard { get; }
    bool ShowTraffic { get; }
    bool HasCounter { get; }
    int Traffic { get; }
    (int Width, int Height) Screen { get; }
    void Caption(string text, int x, int y);
    int BoardRight { get; }
    bool AnimationPicked { get; }
    void DrawSurroundings();
    void Clear(int left, int top, int right, int bottom);
    void DrawPalette();
    bool CursorOnTop { get; }
    void DrawCursor();
    bool SelectionShown { get; }
    void DrawSelection();
    void Flip();
}

/// <summary>Painting the game window.</summary>
public static class FramePainting
{
    private const int StripWidth = 40, StripHeight = 44, Stages = 6, Half = 240, Below = 75;

    /// <summary>What is being loaded at a stage (original 0x511254).</summary>
    public static string Loading(int stage, int players) => "Loading " + stage switch { 0 or 1 => "account", 2 => "script flags", 3 => "weapons", 4 => $"player attributes ({players})", 5 => "level data", _ => "" } + "...";

    /// <summary>Mode 0 shows the loading screen or the traffic count; mode 2 draws the board, side area and editor overlays (original 0x511254).</summary>
    public static void Paint(IFrameHost host)
    {
        if (!host.CanDraw) return;
        if (host.Mode == 0) Login(host);
        else if (host.Mode == 2 && host.HasBoard) Play(host);
    }

    private static void Login(IFrameHost host)
    {
        string text = "";
        int x = 0, y = 0;
        if (host.Editor && host.LoadStage < Stages)
        {
            (x, y) = ((host.Width - Half) / 2, host.Height - Below);
            if (host.Logo is { } logo)
            {
                host.ClearAndCentreLogo((host.Width - logo.Width) / 2, (host.Height - logo.Height) / 2);
                (x, y) = ((host.Width - logo.Width) / 2 + 25, (logo.Height + host.Height) / 2 - Below);
            }
            if (host.HasStrip)
                for (int step = 0; step <= host.LoadStage; step++) host.DrawStrip(x + step * StripWidth, y, StripWidth, StripHeight);
            text = Loading(host.LoadStage, host.PlayerCount);
            y -= 25;
        }
        if (host.HasBoard)
        {
            try { host.DrawBoard(); }
            catch (Exception) { }
        }
        if (host.ShowTraffic && host.HasCounter)
        {
            text = "b:" + host.Traffic;
            (x, y) = (host.Screen.Width - 100, host.Screen.Height - 100);
        }
        if (text.Length > 0) host.Caption(text, x, y);
    }

    private static void Play(IFrameHost host)
    {
        if (host.AnimationPicked)
        {
            try { host.DrawBoard(); }
            catch (Exception) { }
            host.DrawSurroundings();
            if (!host.CursorOnTop) host.DrawCursor();
        }
        else host.Clear(0, 0, host.BoardRight, host.Height);
        host.Clear(host.BoardRight, 0, host.Width, host.Height);
        host.DrawPalette();
        if (host.CursorOnTop) host.DrawCursor();
        if (host.SelectionShown) host.DrawSelection();
        host.Flip();
    }
}

/// <summary>The drawing calls of the height markers; colours are 0xBBGGRR.</summary>
public interface IMarkerCanvas
{
    int TextWidth(string text);
    void Fill(int color, int left, int top, int width, int height);
    void Line(int color, int fromX, int fromY, int toX, int toY);
    void Text(int color, int x, int y, string text);
}

/// <summary>The editor's markers showing the ground height every eight tiles.</summary>
public static class HeightMarkers
{
    private const int Step = 8, Tile = 16, Dark = 0x00A0A0, Bright = 0x80FFFF, Last = 2;

    /// <summary>The last marker index along an axis: 8 at the map edge or with no level beyond, else 7 so the next level draws the seam (original 0x511994).</summary>
    public static int LastIndex(int cell, bool hasNeighbour) => cell == Last || !hasNeighbour ? 8 : 7;

    /// <summary>For each marker inside the view, a cross raised by the height with the height written above it over its shadow (original 0x511994).</summary>
    public static void Draw(IMarkerCanvas canvas, int lastColumn, int lastRow, Func<int, int, double> height, Func<int, int, (int X, int Y)> screen, Func<int, int, bool> visible, Func<double, string> number)
    {
        for (int column = 0; column <= lastColumn; column++)
            for (int row = 0; row <= lastRow; row++)
            {
                double z = height(column * Step, row * Step);
                (int x, int y) = screen(column * Step, row * Step);
                if (z > 0) y -= (int)Math.Round(z * Tile);
                if (!visible(x, y)) continue;
                canvas.Fill(Dark, x - 1, y - 6, 3, 13);
                canvas.Fill(Dark, x - 6, y - 1, 13, 3);
                canvas.Line(Bright, x, y - 5, x, y + 5);
                canvas.Line(Bright, x - 5, y, x + 5, y);
                string text = number(z);
                int half = canvas.TextWidth(text) / 2;
                canvas.Text(Bright, x + 1 - half, y - 24, text);
                canvas.Text(Dark, x - half, y - 25, text);
            }
    }
}

/// <summary>The heights of a tile's four corners.</summary>
public readonly record struct CornerHeights(double TopLeft, double TopRight, double BottomLeft, double BottomRight);

/// <summary>The editor's outlines around level links, following the ground; colours are 0xBBGGRR.</summary>
public static class LinkOutlines
{
    private const int Tile = 16, Shadow = 0x0080FF, Bright = 0x00FFFF;

    /// <summary>Draws each border tile's outer edges in view, first one pixel inward as a shadow (original 0x511E54).</summary>
    public static void Draw(int width, int height, Func<int, int, CornerHeights> heights, Func<int, int, (int X, int Y)> screen, (int Left, int Top, int Width, int Height) view, Action<int, (int X, int Y), (int X, int Y)> line)
    {
        for (int column = 0; column < width; column++)
            for (int row = 0; row < height; row++)
            {
                bool left = column == 0, right = column == width - 1, top = row == 0, bottom = row == height - 1;
                if (!left && !right && !top && !bottom) continue;
                CornerHeights z = heights(column, row);
                (int x1, int y) = screen(column, row);
                int x2 = x1 + Tile, topLeft = y - Raise(z.TopLeft), topRight = y - Raise(z.TopRight), bottomLeft = y + Tile - Raise(z.BottomLeft), bottomRight = y + Tile - Raise(z.BottomRight);
                if (x2 < view.Left || x1 >= view.Left + view.Width || Math.Max(bottomLeft, bottomRight) < view.Top || Math.Min(topLeft, topRight) >= view.Top + view.Height) continue;
                foreach ((int color, int inset) in new[] { (Shadow, 1), (Bright, 0) })
                {
                    if (top) line(color, (x2, topRight + inset), (x1, topLeft + inset));
                    if (left) line(color, (x1 + inset, topLeft), (x1 + inset, bottomLeft));
                    if (bottom) line(color, (x1, bottomLeft - inset), (x2, bottomRight - inset));
                    if (right) line(color, (x2 - inset, bottomRight), (x2 - inset, topRight));
                }
            }
    }

    private static int Raise(double height) => (int)Math.Round(height * Tile);
}

/// <summary>The choice boxes filled from files whose names carry a fixed prefix and a three letter extension.</summary>
public static class NamedFileLists
{
    private const int ExtensionLength = 4, FirstPrefix = 6, SecondPrefix = 7, SetPrefix = 7;

    private static void Load(IEnumerable<string> files, int prefix, IList<string> names, Action<string, string> load)
    {
        foreach (string path in files)
        {
            string file = Path.GetFileName(path);
            if (file.Length <= prefix + ExtensionLength) continue;
            string name = file.Substring(prefix, file.Length - prefix - ExtensionLength);
            load(name, path);
            names.Add(name);
        }
    }

    /// <summary>Loads each object set file, keeping those with objects under their name or "Standard", offers the names and chooses "Standard" (original 0x518E64).</summary>
    public static void FillObjectSets<T>(IEnumerable<string> files, Func<string, IReadOnlyList<T>> read, Action<IReadOnlyList<T>> keep, Action<IList<string>> offer, Action<string> choose)
    {
        List<string> names = new();
        foreach (string path in files)
        {
            string file = Path.GetFileName(path);
            IReadOnlyList<T> objects = read(path);
            if (objects.Count == 0) continue;
            keep(objects);
            names.Add(file.Length > SetPrefix + ExtensionLength ? file.Substring(SetPrefix, file.Length - SetPrefix - ExtensionLength) : "Standard");
        }
        offer(names);
        choose("Standard");
    }

    /// <summary>Loads each file with a six letter prefix and offers the names, choosing the first (original 0x5192EC).</summary>
    public static void FillFirst(IEnumerable<string> files, Action<string, string> load, Action<IList<string>> offer, Action<int> choose)
    {
        List<string> names = new();
        Load(files, FirstPrefix, names, load);
        offer(names);
        if (names.Count > 0) choose(0);
    }

    /// <summary>Loads each file with a seven letter prefix and offers the names after a dash, choosing the first (original 0x5194D4).</summary>
    public static void FillAfterDash(IEnumerable<string> files, Action<string, string> load, Action<IList<string>> offer, Action<int> choose)
    {
        List<string> names = new() { "-" };
        Load(files, SecondPrefix, names, load);
        offer(names);
        choose(0);
    }
}

/// <summary>The number carried after a prefix in a file name.</summary>
public static class NumberedNames
{
    /// <summary>The integer following the prefix, or -1 (original 0x5281D4).</summary>
    public static int Number(string file, string prefix, Func<string, string> baseName)
    {
        string name = baseName(file);
        return prefix.Length > 0 && prefix.Length < name.Length && name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(prefix.Length), NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture, out int number) ? number : -1;
    }
}

/// <summary>A named predefined object of the editor.</summary>
public sealed record PredefinedObject(string Name);

/// <summary>A drop-down box of names.</summary>
public interface INameChoice
{
    int Index { get; set; }
    IList<string> Items { get; }
}

/// <summary>The editor's groups of predefined objects and the two boxes that choose from them.</summary>
public sealed class ObjectGroups
{
    private readonly INameChoice groupBox, objectBox;

    public ObjectGroups(INameChoice groupBox, INameChoice objectBox) => (this.groupBox, this.objectBox) = (groupBox, objectBox);

    public List<string> Names { get; } = new();

    public List<List<PredefinedObject>> Groups { get; } = new();

    public List<PredefinedObject> Current { get; private set; } = new();

    public int CurrentIndex { get; private set; }

    /// <summary>The group with the name, ignoring case and outer spaces, or -1 (original 0x518BF8).</summary>
    public int Find(string name, Func<string, string> trim)
    {
        string wanted = trim(name.ToLowerInvariant());
        return Names.FindIndex(listed => listed.ToLowerInvariant() == wanted);
    }

    /// <summary>Makes a group current and lists its objects (original 0x518CD0).</summary>
    public void Select(int group)
    {
        if (group < 0) return;
        Current = Groups[group];
        CurrentIndex = group;
        objectBox.Items.Clear();
        foreach (string name in Current.Select(item => item.Name)) objectBox.Items.Add(name);
        if (objectBox.Items.Count > 0 && objectBox.Index < 0) objectBox.Index = 0;
        if (groupBox.Items.Count > group && groupBox.Index != group) groupBox.Index = group;
    }

    /// <summary>Adds an empty group and selects it (original 0x518DC8).</summary>
    public void Add(string name)
    {
        Groups.Add(new List<PredefinedObject>());
        Names.Add(name);
        groupBox.Items.Add(name);
        Select(Groups.Count - 1);
    }

    /// <summary>The name dialog's group answer: an existing group is selected, otherwise a new one made (part of original 0x4E12A0).</summary>
    public void Choose(string name, Func<string, string> trim)
    {
        int group = Find(name, trim);
        if (group >= 0) Select(group);
        else Add(name);
    }

    /// <summary>The name dialog's answer for a new object: it takes the name and goes in after the chosen one (original 0x4E12A0).</summary>
    public void InsertNamed(PredefinedObject item, string name)
    {
        PredefinedObject named = item with { Name = name };
        int at = objectBox.Index + 1;
        Current.Insert(at, named);
        objectBox.Items.Insert(at, name);
        objectBox.Index = at;
    }

    /// <summary>Deletes the chosen object; with none left the other radio button takes over (original 0x5196C8).</summary>
    public void DeleteChosen(Action redraw, Action chooseOtherObjects, Action updateButtons)
    {
        if (Current.Count == 0) return;
        int at = objectBox.Index;
        Current.RemoveAt(at);
        objectBox.Items.RemoveAt(at);
        if (at > 0) objectBox.Index = at - 1;
        else if (objectBox.Items.Count > 0) objectBox.Index = 0;
        if (Current.Count > 0) redraw();
        else chooseOtherObjects();
        updateButtons();
    }
}

/// <summary>A rectangle copied from a source picture to the window.</summary>
public readonly record struct PanelBlit(int X, int Y, int SourceX, int SourceY, int Width, int Height);

/// <summary>Drawing the editor's palette panel.</summary>
public static class PaletteDrawing
{
    private const int Tile = 16, Page = 1024, PageWidth = 176, ObjectTop = 76, Fit = 11;

    /// <summary>Where a tile sits in the tile picture: sixteen columns a bank, 32 rows, 512 tiles a bank.</summary>
    public static (int X, int Y) Source(int tile) => ((tile % Tile + tile / 512 * Tile) * Tile, tile / Tile % 32 * Tile);

    /// <summary>The visible part of the tile page at the scroll position, redrawing the part past 1024 on its own (original 0x51986C).</summary>
    public static IEnumerable<PanelBlit> TilePage((int X, int Y) origin, int scrollX, int scrollY, int height)
    {
        yield return new(origin.X, origin.Y, scrollX, scrollY, PageWidth, height);
        if (scrollX >= Page || scrollX + PageWidth <= Page) yield break;
        int before = Page - scrollX;
        yield return new(origin.X + before, origin.Y, Page, scrollY, PageWidth - before, height);
    }

    /// <summary>The part of a placed picture inside the scrolled view, or null when it is outside (original 0x51986C).</summary>
    public static PanelBlit? Placed((int X, int Y) origin, int x, int y, int width, int height, int scrollX, int scrollY, int viewHeight)
    {
        int left = x - scrollX, top = y - scrollY, sourceX = 0, sourceY = 0;
        if (left + width <= 0 || left >= PageWidth || top + height <= 0 || top >= viewHeight) return null;
        if (left < 0) (sourceX, width, left) = (-left, width + left, 0);
        if (top < 0) (sourceY, height, top) = (-top, height + top, 0);
        return new(origin.X + left, origin.Y + top, sourceX, sourceY, Math.Min(width, PageWidth - left), Math.Min(height, viewHeight - top));
    }

    /// <summary>The scale of a tile object preview: full size up to eleven columns, otherwise fitted in eighths (original 0x51986C).</summary>
    public static double Scale(int columns) => columns <= Fit ? 1 : Math.Round((double)Fit / columns * 8) / 8;

    /// <summary>Draws a tile object below the combo box, each tile scaled (original 0x51986C).</summary>
    public static void Object((int X, int Y) origin, int columns, int rows, Func<int, int> tileAt, Action<(int X, int Y), int, int, int> draw)
    {
        double scale = Scale(columns);
        int size = (int)Math.Round(Tile * scale);
        for (int column = 0; column < columns; column++)
            for (int row = 0; row < rows; row++) draw(Source(tileAt(columns * row + column)), origin.X + (int)Math.Round(column * Tile * scale), origin.Y + ObjectTop + (int)Math.Round(row * Tile * scale), size);
    }
}

/// <summary>A saved arrangement of tiles offered for placing.</summary>
public interface IStamp
{
    string Name { get; }

    int Width { get; }

    int Height { get; }

    int[] Tiles { get; }
}

/// <summary>What the editor's side panel needs from the window.</summary>
public interface IPaletteWindow
{
    int Mode { get; }

    bool Online { get; }

    /// <summary>Whether the window points at a level (0x51D864).</summary>
    bool HasLevel { get; }

    /// <summary>The checked state of the radio buttons at offsets 0x2FC, 0x300 and 0x304.</summary>
    bool StampsChosen { get; }

    bool TilesChosen { get; }

    bool ObjectsChosen { get; }

    bool Kingdoms { get; }

    bool NewWorld { get; }

    /// <summary>The item chosen in the combo box at offset 0x39C.</summary>
    int StampIndex { get; }

    IStamp StampAt(int index);

    /// <summary>The horizontal scroll bar under the panel's view (offset 0x3A8).</summary>
    int ViewLeft { get; }

    int ViewWidth { get; }

    int ScrollX { get; }

    /// <summary>The vertical scroll bar beside the panel's view (offset 0x3A4).</summary>
    int ViewTop { get; }

    int ViewHeight { get; }

    int ScrollY { get; }

    /// <summary>The areas of the ten object pictures (global 0x592BA0).</summary>
    IReadOnlyList<(int Left, int Top, int Width, int Height)> ObjectPictures { get; }

    /// <summary>The names of the objects pictured (global 0x592700).</summary>
    string ObjectName(int index);

    /// <summary>The translated hints (globals 0x591214 to 0x591220 and 0x591234).</summary>
    string TileHint { get; }

    string NpcHint { get; }

    string ChestHint { get; }

    string StampHint { get; }

    string PlaceHint { get; }

    /// <summary>Sets the text of the status bar at offset 0x36C.</summary>
    void ShowStatus(string text);

    /// <summary>The camera in map pixels (0x51D898, 0x51D8E4).</summary>
    int CameraX { get; }

    int CameraY { get; }

    /// <summary>Where the map is drawn inside the window (offsets 0x414 and 0x418).</summary>
    int ViewOriginX { get; }

    int ViewOriginY { get; }

    MapSelection? Selection { get; }

    /// <summary>Original 0x516928.</summary>
    void UpdateButtons();
}

/// <summary>Picking tiles, stamps and objects from the editor's side panel.</summary>
public sealed class PalettePanel
{
    private const int Tile = 16, Column = 16, Page = 32, DoubleClick = 0x40, EditorView = 2, Icons = 10, StampTop = 0x4C, NewTop = 0xAF, ChestLeft = 0x58, CharacterLeft = 0x2D;
    private const int Baddy = 0, Npc = 1, Character = 2, Chest = 3, NoKind = -1;
    private readonly MapMouse mouse;
    private readonly MapEditing editing;
    private readonly IPaletteWindow window;

    public PalettePanel(MapMouse mouse, MapEditing editing, IPaletteWindow window) => (this.mouse, this.editing, this.window) = (mouse, editing, window);

    private MapSelection Selection => window.Selection ?? new MapSelection { PickedKind = NoKind };

    private void SetSelecting(MapSelection selection, bool value)
    {
        selection.Selecting = value;
        window.UpdateButtons();
    }

    /// <summary>A button pressed over the panel (0x517D34).</summary>
    public void Press(MouseButton button, int shift, int x, int y)
    {
        if (!window.HasLevel) return;
        if (button != MouseButton.Left)
        {
            mouse.Changed = 1;
            return;
        }
        if ((shift & DoubleClick) != 0 && window.TilesChosen)
        {
            ChooseBlankTile(x, y);
            return;
        }
        if (Selection.Selected)
        {
            editing.PlacePiece();
            Selection.Selected = false;
            window.UpdateButtons();
        }
        bool attach = false;
        if (window.StampsChosen && window.StampIndex >= 0)
        {
            if (y >= StampTop) attach = TakeStamp();
        }
        else if (window.TilesChosen) StartTiles(x, y);
        else if (window.ObjectsChosen) attach = TakeObject(x, y);
        if (attach) Attach(x, y);
    }

    private void ChooseBlankTile(int x, int y)
    {
        if (y >= window.ViewHeight) return;
        int across = window.ScrollX + x, down = y + window.ScrollY;
        editing.BlankTile = across / Tile % Column + (down / Tile + across / (Tile * Column) * Page) * Column;
        mouse.DraggingSelection = mouse.StartedOnPanel = false;
        MapSelection selection = Selection;
        selection.Carrying = false;
        SetSelecting(selection, false);
        mouse.Changed = 1;
    }

    private bool TakeStamp()
    {
        IStamp stamp = window.StampAt(window.StampIndex);
        MapSelection selection = Selection;
        selection.Tiles = (int[])stamp.Tiles.Clone();
        (selection.GrabX, selection.GrabY) = ((stamp.Width - 1) * 8, (stamp.Height - 1) * 8);
        (selection.Width, selection.Height) = (stamp.Width, stamp.Height);
        window.ShowStatus(window.StampHint + " " + stamp.Name + " " + window.PlaceHint);
        mouse.Resizing = false;
        selection.Carrying = false;
        selection.PickedKind = NoKind;
        return true;
    }

    private void StartTiles(int x, int y)
    {
        if (x < 0 || window.ViewWidth < x || y < 0 || y > window.ViewHeight) return;
        int across = window.ScrollX + x, down = window.ScrollY + y;
        MapSelection selection = Selection;
        selection.Left = (across + 8) / Tile;
        selection.Right = selection.Left;
        selection.Top = (down + 8) / Tile;
        selection.Bottom = selection.Top;
        mouse.PanelCaptured = true;
        mouse.SelectionPressed = true;
        SetSelecting(selection, false);
    }

    private void Hold(string status, int kind)
    {
        MapSelection selection = Selection;
        selection.Source = null;
        (selection.GrabX, selection.GrabY) = (0, 0);
        window.ShowStatus(status);
        selection.Carrying = true;
        selection.PickedKind = kind;
    }

    private bool TakeObject(int x, int y)
    {
        if (y >= NewTop && x < ChestLeft)
        {
            Hold(window.NpcHint + " " + window.PlaceHint, x < CharacterLeft ? Npc : Character);
            return true;
        }
        if (window.Kingdoms || window.NewWorld) return false;
        if (y >= NewTop && x >= ChestLeft)
        {
            Hold(window.ChestHint + " " + window.PlaceHint, Chest);
            return true;
        }
        IReadOnlyList<(int Left, int Top, int Width, int Height)> pictures = window.ObjectPictures;
        for (int i = 0; i < Icons; i++)
        {
            var (left, top, width, height) = pictures[i];
            if (x < left || left + width <= x || y < top || y >= top + height) continue;
            Selection.Tiles = new[] { i };
            Hold(window.ObjectName(i) + " " + window.PlaceHint, Baddy);
            return true;
        }
        return false;
    }

    /// <summary>The button released after dragging over the panel's tiles (0x51830C).</summary>
    public void Release(int x, int y)
    {
        if (window.Online || window.Mode != EditorView || !window.HasLevel || !mouse.PanelCaptured) return;
        mouse.PanelCaptured = false;
        MapSelection selection = Selection;
        if (selection.Left != selection.Right && selection.Top != selection.Bottom) TakeArea(selection);
        else TakeSingle(selection, x, y);
        mouse.Resizing = false;
        selection.Carrying = false;
        selection.PickedKind = NoKind;
        Attach(x, y);
    }

    private static void TakeArea(MapSelection selection)
    {
        int left = Math.Min(selection.Left, selection.Right), top = Math.Min(selection.Top, selection.Bottom);
        int width = Math.Abs(selection.Left - selection.Right), height = Math.Abs(selection.Top - selection.Bottom);
        int[] tiles = new int[width * height];
        for (int x = left; x < left + width; x++)
            for (int y = top; y < top + height; y++)
                tiles[x - left + (y - top) * width] = (x / Column * Page + y) * Column + x % Column;
        selection.Tiles = tiles;
        selection.GrabX = (selection.Right - left) * Tile - 8;
        selection.GrabY = (selection.Bottom - top) * Tile - 8;
        (selection.Width, selection.Height) = (width, height);
    }

    private void TakeSingle(MapSelection selection, int x, int y)
    {
        int across = (window.ScrollX + x) / Tile, down = (window.ScrollY + y) / Tile, column = across % Column, row = down + across / Column * Page;
        selection.Tiles = new[] { row * Column + column };
        (selection.GrabX, selection.GrabY, selection.Width, selection.Height) = (0, 0, 1, 1);
        window.ShowStatus($"{window.TileHint} ({column}, {row}) {window.PlaceHint}");
    }

    private void Attach(int x, int y)
    {
        mouse.DraggingSelection = mouse.StartedOnPanel = true;
        MapSelection selection = Selection;
        SetSelecting(selection, false);
        selection.PieceX = window.CameraX + (window.ViewLeft + x) - selection.GrabX;
        selection.PieceY = window.CameraY + (y + window.ViewTop) - selection.GrabY;
        selection.PieceX -= window.ViewOriginX;
        selection.PieceY -= window.ViewOriginY;
        selection.PieceX /= Tile;
        selection.PieceY /= Tile;
        mouse.Changed = 1;
    }
}

/// <summary>Following the choice in the animation list.</summary>
public static class PickedAnimation
{
    /// <summary>In mode 2, takes up a newly chosen animation; a choice below zero hides the preview controls; both ask for a redraw (original 0x51FCE0).</summary>
    public static void Follow<T>(int mode, int index, IReadOnlyList<T?> animations, ref T? current, Action<T> take, Action hideControls, Action redraw) where T : class
    {
        if (mode != 2) return;
        if (index >= 0 && index < animations.Count)
        {
            T? chosen = animations[index];
            if (chosen is null || ReferenceEquals(chosen, current)) return;
            current = chosen;
            take(chosen);
        }
        else if (index < 0) hideControls();
        else return;
        redraw();
    }
}

/// <summary>The inverted double frame around a picked object in the editor.</summary>
public static class PickedFrame
{
    private const int Tile = 16, Board = 64;

    /// <summary>Draws two closed outlines, one and two pixels outside the object, when it may be shown; plain objects are 32 pixels square, placed ones use their own size and map cell and a height already taken off y (original 0x512470, 0x512730, 0x512A04).</summary>
    public static void Draw(bool shown, double x, double y, int mapColumn, int mapRow, int scrollX, int scrollY, int left, int top, int width, int height, Action<(int X, int Y)[]> invertedOutline)
    {
        if (!shown) return;
        int px = (int)Math.Round(((mapColumn - 1) * Board + x) * Tile) - scrollX + left, py = (int)Math.Round(((mapRow - 1) * Board + y) * Tile) - scrollY + top;
        for (int ring = 1; ring <= 2; ring++)
        {
            int l = px - ring, t = py - ring, r = px + width + ring - 1, b = py + height + ring - 1;
            invertedOutline(new[] { (l, t), (r, t), (r, b), (l, b), (l, t) });
        }
    }

    /// <summary>Frames the tiles selected in the palette between two corners, shifted by the palette's place and scrolling (original 0x513020).</summary>
    public static void Selection(bool shown, (int Column, int Row) from, (int Column, int Row) to, int left, int top, Action<(int X, int Y)[]> invertedOutline) => Draw(shown, Math.Min(from.Column, to.Column), Math.Min(from.Row, to.Row), 1, 1, 0, 0, left, top, Math.Abs(to.Column - from.Column) * Tile, Math.Abs(to.Row - from.Row) * Tile, invertedOutline);
}

/// <summary>A level that receives a dropped object.</summary>
public interface IDropLevel
{
    /// <summary>The level's place among the neighbours (offsets 0x1C and 0x20).</summary>
    int Column { get; }

    int Row { get; }

    void MarkChanged();

    /// <summary>Adds a baddy or chest to the level's list.</summary>
    void Add(IPlacedObject placed);

    /// <summary>Takes a baddy or chest off the level's list.</summary>
    void Remove(IPlacedObject placed);
}

/// <summary>A baddy, NPC or chest the editor places.</summary>
public interface IPlacedObject : IPickedObject
{
    double X { get; set; }

    double Y { get; set; }

    /// <summary>The neighbour the object was taken from, counted from zero for the one before (offsets 0x1C and 0x20).</summary>
    int AreaColumn { get; set; }

    int AreaRow { get; set; }

    IDropLevel? Home { get; set; }

    /// <summary>A baddy's type (offset 0x70).</summary>
    int BaddyType { get; }

    bool IsLevelObject { get; }

    /// <summary>The level object's own record of its level's place (offsets 0x30 and 0x34).</summary>
    void RecordPlace(int column, int row);

    /// <summary>Moves an NPC to a level (0x557FD0).</summary>
    void EnterLevel(IDropLevel level);

    /// <summary>Sets an NPC's position (0x55FAD4, 0x55FB88).</summary>
    void MoveTo(double x, double y);

    /// <summary>Original 0x558140.</summary>
    void SetScript(string script);

    /// <summary>Original 0x558060.</summary>
    void SetDefaults();
}

/// <summary>A ready made NPC: a script with words to be replaced.</summary>
public interface INpcTemplate
{
    string Script { get; }

    IReadOnlyList<(string Word, string Value)> Replacements { get; }
}

/// <summary>What dropping the carried object needs from the window.</summary>
public interface IDropWindow
{
    /// <summary>Whether the window points at a level (0x51D864).</summary>
    bool HasLevel { get; }

    bool HasPlayer { get; }

    MapSelection? Selection { get; }

    /// <summary>A new NPC without an owner (0x557AD8).</summary>
    IPlacedObject NewNpc();

    /// <summary>A new baddy of the player's (0x524698).</summary>
    IPlacedObject NewBaddy(double x, double y, int type, int power, string firstLine, string secondLine);

    /// <summary>A new chest in the pointed level (0x574C14).</summary>
    IPlacedObject NewChest();

    /// <summary>The template chosen for a scripted NPC (0x52130C).</summary>
    INpcTemplate? ChosenTemplate();

    /// <summary>Original 0x54FD38.</summary>
    string Replace(string text, string word, string value);

    /// <summary>The level holding a tile position around the player (0x52B380).</summary>
    IDropLevel? LevelAt(int x, int y);

    /// <summary>Original 0x4E2918.</summary>
    void EditBaddy(IPlacedObject placed);

    /// <summary>Original 0x4E3214.</summary>
    void EditChest(IPlacedObject placed);

    /// <summary>Original 0x4E4DB0.</summary>
    void EditNpc(IPlacedObject placed);

    /// <summary>Original 0x4E9024.</summary>
    void EditCharacter(IPlacedObject placed);

    /// <summary>Original 0x514C68.</summary>
    void FinishTemplate(IPlacedObject placed);

}

/// <summary>Dropping the object carried over the map.</summary>
public static class PieceDrop
{
    private const int Baddy = 0, Npc = 1, Character = 2, Chest = 3, Template = 4, Redraw = 5, Cancelled = 6, NoKind = -1, LevelSize = 64, FirstPlainType = 4, LastPlainType = 6;

    /// <summary>Puts the carried object where it was let go, making it first when it came from the panel (0x51AC84).</summary>
    public static void Drop(MapMouse mouse, IDropWindow window)
    {
        if (!window.HasLevel) return;
        MapSelection selection = window.Selection ?? new MapSelection { PickedKind = NoKind };
        if (selection.PickedKind == Cancelled)
        {
            Settle(mouse, selection);
            selection.PickedKind = NoKind;
            return;
        }
        int asked = selection.PickedKind;
        bool made = selection.Source is null;
        if (made)
        {
            if (Make(window, selection) is not { } fresh) return;
            (fresh.AreaColumn, fresh.AreaRow) = (1, 1);
        }
        if (selection.Source is IPlacedObject placed)
        {
            Settle(mouse, selection);
            if (selection.PickedKind == Redraw) mouse.Changed = 1;
            else if (window.HasPlayer) Move(window, selection, placed);
        }
        if (!made || selection.Source is not IPlacedObject created) return;
        Settle(mouse, selection);
        Open(window, selection.PickedKind, asked, created);
    }

    private static void Settle(MapMouse mouse, MapSelection selection)
    {
        mouse.DraggingSelection = mouse.StartedOnPanel = false;
        selection.Carrying = false;
    }

    private static IPlacedObject? Make(IDropWindow window, MapSelection selection)
    {
        IPlacedObject fresh;
        int kind = selection.PickedKind;
        if (kind is Npc or Character or Template)
        {
            fresh = window.NewNpc();
            if (kind == Template && window.ChosenTemplate() is { } template)
            {
                string script = template.Script;
                foreach (var (word, value) in template.Replacements) script = window.Replace(script, word, value);
                fresh.SetScript(script);
            }
            else fresh.SetDefaults();
            kind = Npc;
        }
        else if (kind == Baddy)
        {
            fresh = window.NewBaddy(selection.PieceX, selection.PieceY, selection.Tiles[0], -1, "Stop!", "Ouch!");
            fresh.Home = null;
        }
        else if (kind == Chest)
        {
            fresh = window.NewChest();
            fresh.Home = null;
        }
        else return null;
        selection.Source = fresh;
        selection.PickedKind = kind;
        return fresh;
    }

    private static void Move(IDropWindow window, MapSelection selection, IPlacedObject placed)
    {
        int kind = selection.PickedKind;
        IDropLevel? target = window.LevelAt(selection.PieceX + (placed.AreaColumn - 1) * LevelSize, selection.PieceY + (placed.AreaRow - 1) * LevelSize);
        IDropLevel? home = placed.Home;
        if (target is null || home == target)
        {
            if (home is not null && (selection.PieceX != placed.X || selection.PieceY != placed.Y)) home.MarkChanged();
            (placed.X, placed.Y) = (selection.PieceX, selection.PieceY);
            return;
        }
        target.MarkChanged();
        double x = ScriptMath.Modulo(selection.PieceX, LevelSize), y = ScriptMath.Modulo(selection.PieceY, LevelSize);
        if (kind is Baddy or Chest)
        {
            home?.Remove(placed);
            placed.Home = target;
            target.Add(placed);
            (placed.X, placed.Y) = (x, y);
        }
        else if (kind == Npc)
        {
            placed.EnterLevel(target);
            placed.MoveTo(x, y);
        }
        if (placed.IsLevelObject) placed.RecordPlace(target.Column, target.Row);
        target.MarkChanged();
    }

    private static void Open(IDropWindow window, int kind, int asked, IPlacedObject created)
    {
        if (kind == Baddy)
        {
            if (created.BaddyType is < FirstPlainType or > LastPlainType) window.EditBaddy(created);
        }
        else if (kind == Chest) window.EditChest(created);
        else if (kind != Npc) return;
        else if (asked == Npc) window.EditNpc(created);
        else if (asked == Character) window.EditCharacter(created);
        else if (asked == Template) window.FinishTemplate(created);
    }
}

/// <summary>One named value of a table.</summary>
public sealed class NamedValue
{
    public string Value = "";
}

/// <summary>A named table of values shown in the grid.</summary>
public sealed record ValueTable(string Name, IList<NamedValue> Rows);

/// <summary>The grid of named values and the image ordering beside it.</summary>
public static class PropertyTables
{
    private const int MinimumRows = 10;

    /// <summary>The table whose name the box shows (original 0x52130C).</summary>
    public static ValueTable? Chosen(IEnumerable<ValueTable> tables, string name)
    {
        foreach (ValueTable table in tables)
            if (table.Name == name) return table;
        return null;
    }

    /// <summary>A click on the grid: on a row the table has, moves to its value cell and allows editing; elsewhere editing is turned off (original 0x521490).</summary>
    public static void Click(ValueTable? table, int row, Action<int, int> moveTo, Action<bool> editing)
    {
        bool on = table is not null && row >= 0 && row < table.Rows.Count;
        if (on) moveTo(1, row);
        editing(on);
    }

    /// <summary>Lays a table into the two column grid with at least ten rows, blanking the rows past its end (original 0x5213A4).</summary>
    public static void Show(ValueTable? table, Func<ValueTable, int, string> rowName, Action<int> rowCount, Action<int, int, string> cell, Action<ValueTable> describe)
    {
        if (table is null) return;
        int rows = Math.Max(MinimumRows, table.Rows.Count);
        rowCount(rows);
        for (int row = 0; row < rows; row++)
        {
            cell(0, row, row < table.Rows.Count ? rowName(table, row) : "");
            cell(1, row, row < table.Rows.Count ? table.Rows[row].Value : "");
        }
        describe(table);
    }

    /// <summary>Keeps the second column's text of an edited row (original 0x521578, 0x521564).</summary>
    public static void CellEdited(ValueTable? table, int row, Func<int, int, string> cell)
    {
        if (table is not null && row >= 0 && row < table.Rows.Count) table.Rows[row].Value = cell(1, row);
    }

    /// <summary>Orders two images by area: -1 whenever the areas differ, as the original does (original 0x5197F4).</summary>
    public static int CompareAreas(int firstWidth, int firstHeight, int secondWidth, int secondHeight) => firstWidth * firstHeight == secondWidth * secondHeight ? 0 : -1;
}

/// <summary>One recorded tick: position and the sprite and direction packed together.</summary>
public readonly record struct RecordedStep(double X, double Y, int Pose);

/// <summary>Turning a recorded walk into a script.</summary>
public static class RecordedWalk
{
    private const double TicksPerSecond = 20;

    /// <summary>The file written under the program folder.</summary>
    public const string File = @"levels\recordpos.txt";

    /// <summary>Writes the changes from tick to tick, each group after a sleep for the ticks since the last one; the first tick only starts the count (original 0x50FA50).</summary>
    public static string Script(string heading, IReadOnlyList<RecordedStep> steps, Func<double, string> number)
    {
        StringBuilder script = new(heading + "if (playertouchsme && timeout==0) {\n");
        double x = -1, y = -1;
        int sprite = -1, direction = -1, waited = -1;
        foreach (RecordedStep step in steps)
        {
            waited++;
            if (waited <= 0) continue;
            int nextSprite = step.Pose / 4, nextDirection = step.Pose % 4;
            string changes = (step.X != x ? "  x=" + number(step.X) + ";\n" : "") + (step.Y != y ? "  y=" + number(step.Y) + ";\n" : "") + (nextSprite != sprite ? "  sprite=" + number(nextSprite) + ";\n" : "") + (nextDirection != direction ? "  dir=" + number(nextDirection) + ";\n" : "");
            if (changes.Length == 0) continue;
            script.Append("  sleep ").Append(number(waited / TicksPerSecond)).Append(";\n").Append(changes);
            (x, y, sprite, direction, waited) = (step.X, step.Y, nextSprite, nextDirection, 0);
        }
        return script.Append("}").ToString();
    }
}

/// <summary>The editor's inverted outline around the selected board tiles, following the ground.</summary>
public static class SelectionOutline
{
    private const int Tile = 16;

    /// <summary>Draws each outer edge in view twice, on it and one pixel outside; an empty selection side collapses to a line and an empty selection to a point's box (original 0x5132D0).</summary>
    public static void Draw(int width, int height, Func<int, int, CornerHeights> heights, Func<int, int, (int X, int Y)> screen, (int Left, int Top, int Width, int Height) view, Action<(int X, int Y), (int X, int Y)> invertedLine)
    {
        for (int column = -1; column <= width; column++)
            for (int row = -1; row <= height; row++)
            {
                if (column != 0 && column != width - 1 && row != 0 && row != height - 1) continue;
                if ((width > 0 || height > 0) && (column < 0 || (column > 0 && width <= column) || row < 0 || (row > 0 && height <= row))) continue;
                CornerHeights z = heights(column, row);
                (int x1, int y) = screen(column, row);
                int x2 = x1 + Tile, topLeft = y - Raise(z.TopLeft), topRight = y - Raise(z.TopRight), bottomLeft = y + Tile - Raise(z.BottomLeft), bottomRight = y + Tile - Raise(z.BottomRight);
                if (x2 < view.Left || x1 >= view.Left + view.Width || Math.Max(bottomLeft, bottomRight) < view.Top || Math.Min(topLeft, topRight) >= view.Top + view.Height) continue;
                for (int ring = 0; ring <= 1; ring++)
                {
                    if (row == 0 && width > 0) invertedLine((x2, topRight - ring), (x1, topLeft - ring));
                    if (column == 0 && height > 0) invertedLine((x1 - ring, topLeft), (x1 - ring, bottomLeft));
                    if (row == height - 1 && (width > 0 || height == 0)) invertedLine((x1, bottomLeft + ring), (x2, bottomRight + ring));
                    if (column == width - 1 && (height > 0 || width == 0)) invertedLine((x2 + ring, bottomRight), (x2 + ring, topRight));
                }
            }
    }

    private static int Raise(double height) => (int)Math.Round(height * Tile);
}

/// <summary>The frames the editor draws where signs are.</summary>
public static class SignMarkers
{
    private const int Tile = 16, Board = 64, Width = 32, Height = 16;
    private static readonly int[] Reds = { 255, 192, 128 };

    /// <summary>Frames each sign with three nested red rectangles; map column and row count from one, and the view gives its scroll and margin in pixels (original 0x5122C8).</summary>
    public static void Draw(IEnumerable<(int X, int Y)> signs, int mapColumn, int mapRow, int scrollX, int scrollY, int left, int top, Action<int, int, int, int, int> frame)
    {
        foreach ((int signX, int signY) in signs)
        {
            int x = (signX + (mapColumn - 1) * Board) * Tile - scrollX + left, y = (signY + (mapRow - 1) * Board) * Tile - scrollY + top;
            for (int inset = 0; inset < Reds.Length; inset++) frame(Reds[inset], x + inset, y + inset, x + Width - inset, y + Height - inset);
        }
    }
}

/// <summary>Drawing the three by three block of levels around the player.</summary>
public static class SurroundingDrawing
{
    private const int Side = 3, Centre = 1;

    /// <summary>Draws every loaded level of the block, telling its row and column unless the view keeps its own, and leaves the centre chosen (original 0x511884).</summary>
    public static void Draw<T>(T?[,] block, bool keepsPlace, Action<int, int> place, Action<T> draw) where T : class
    {
        place(Centre, Centre);
        for (int row = 0; row < Side; row++)
            for (int column = 0; column < Side; column++)
            {
                if (block[row, column] is not { } level) continue;
                if (!keepsPlace) place(row, column);
                draw(level);
            }
        place(Centre, Centre);
    }
}

/// <summary>The choices made beside the map; each asks for the map to be drawn again.</summary>
public sealed class ToolChoices
{
    public bool HideNpcs { get; private set; }

    public bool ShowTerrainGrid { get; private set; } = true;

    public bool NeedsRedraw { get; set; }

    /// <summary>The "Show terrain grid" box was clicked (original 0x521080).</summary>
    public void ShowTerrainGridClicked(bool isChecked)
    {
        ShowTerrainGrid = isChecked;
        NeedsRedraw = true;
    }

    /// <summary>The "Hide npcs" box was clicked (original 0x5215FC).</summary>
    public void HideNpcsClicked(bool isChecked)
    {
        HideNpcs = isChecked;
        NeedsRedraw = true;
    }

    /// <summary>Selects "Predefined tile object" (original 0x517800).</summary>
    public void ChooseTileObjects(System.Action<bool> checkTileObjects)
    {
        checkTileObjects(true);
        NeedsRedraw = true;
    }
}
