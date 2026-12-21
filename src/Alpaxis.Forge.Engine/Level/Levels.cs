using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Alpaxis.Forge.Engine.Script;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>A level's 64 by 64 tiles and the things in it.</summary>
public sealed class Board
{
    public const int Size = 64;

    public ushort[] Tiles { get; } = new ushort[Size * Size];

    /// <summary>The NPC this board stands for, whose shape then replaces the tiles (offset 0x18).</summary>
    public Npc? Owner { get; set; }

    /// <summary>Set once the editor changed a tile.</summary>
    public bool Changed { get; set; }

    public int Column { get; set; }

    public int Row { get; set; }

    /// <summary>The 65 by 65 corner heights, when the level has them (offset 0x48).</summary>
    public double[]? Heights { get; set; }

    /// <summary>Whether heights apply while the player is here (offset 0x4D).</summary>
    public bool HasTerrain { get; set; }

    public List<Npc> Npcs { get; } = new();

    /// <summary>The pictured things at offset 0x5C.</summary>
    public List<LevelItem> Items { get; } = new();

    public List<Actor> Actors { get; } = new();

    /// <summary>The objects at offset 0x60, each blocking a two by two square.</summary>
    public List<LevelObject> Squares { get; } = new();

    /// <summary>The objects at offset 0x7C and whether each is active (offset 0x48).</summary>
    public List<(LevelObject Place, bool Active)> Doors { get; } = new();

    public List<Character> Characters { get; } = new();

    /// <summary>Whether characters here never block (offset 5).</summary>
    public bool CharactersPassable { get; set; }
}

/// <summary>The local player's level and the three by three levels around it, indexed by column then row.</summary>
public sealed class Neighbourhood
{
    public Neighbourhood(Board current) => Current = current;

    public Board Current { get; }

    public Board?[] Around { get; } = new Board?[9];

    /// <summary>The level holding a tile position relative to the middle one (0x52B380).</summary>
    public Board? At(int x, int y)
    {
        if (x < -Board.Size || x >= 2 * Board.Size || y < -Board.Size || y >= 2 * Board.Size) return null;
        return Around[Part(x) * 3 + Part(y)];
    }

    private static int Part(int value) => value < 0 ? 0 : value < Board.Size ? 1 : 2;
}

/// <summary>Reads tiles for collision.</summary>
public static class TileReader
{
    /// <summary>The tile at a position, reaching into neighbours when reading the player's level (0x5802DC).</summary>
    public static int At(Board level, Neighbourhood? local, int gameKind, int x, int y, bool reach)
    {
        int missing = gameKind == 0 ? 0x278 : 0x20;
        if (reach && local is not null && level == local.Current)
        {
            return local.At(x, y) is { } other ? other.Tiles[(x & 63) + (y & 63) * Board.Size] : missing;
        }
        return level.Owner is not null || x is < 0 or >= Board.Size || y is < 0 or >= Board.Size ? missing : level.Tiles[y * Board.Size + x];
    }

    /// <summary>Sets a tile, reaching into the neighbour when writing the player's level; an object's level and places outside are left. Editing marks the level changed (original 0x5803D8).</summary>
    public static void Set(Board level, Neighbourhood? local, int x, int y, ushort tile, bool reach, bool editing)
    {
        if (reach && local is not null && level == local.Current)
        {
            if (local.At(x, y) is { } other) Put(other, (x & 63) + (y & 63) * Board.Size, tile, editing);
        }
        else if (level.Owner is null && x is >= 0 and < Board.Size && y is >= 0 and < Board.Size) Put(level, y * Board.Size + x, tile, editing);
    }

    private static void Put(Board level, int at, ushort tile, bool editing)
    {
        if (editing && level.Tiles[at] != tile) level.Changed = true;
        level.Tiles[at] = tile;
    }

    /// <summary>The tile under a point (0x5803A0).</summary>
    public static int AtPoint(Board level, Neighbourhood? local, int gameKind, double x, double y, bool reach) =>
        At(level, local, gameKind, Coordinates.Floor(x), Coordinates.Floor(y), reach);

    /// <summary>Whether the tile under a point is in the list; without leaving, points outside the level never are (0x5809AC).</summary>
    public static bool PointInList(Board level, Neighbourhood? local, int gameKind, IReadOnlyList<int> sorted, bool mayLeave, double x, double y)
    {
        int column = Coordinates.Floor(x), row = Coordinates.Floor(y);
        if (!mayLeave && (column is < 0 or >= Board.Size || row is < 0 or >= Board.Size)) return false;
        return TileKinds.Contains(sorted, At(level, local, gameKind, column, row, true));
    }
}

/// <summary>Taking tiles of a board from the server's news of changed rectangles.</summary>
public static class BoardUpdates
{
    /// <summary>Replaces the whole board from 8192 bytes of little-endian tiles, then varies the tiles as a loaded board is; the whole board counts as changed (original 0x52F168).</summary>
    public static void Load(ushort[] tiles, System.ReadOnlySpan<byte> data, int mode, int kind)
    {
        for (int at = 0; at < tiles.Length; at++) tiles[at] = (ushort)(data[at * 2] | data[at * 2 + 1] << 8);
        TileVariants.Apply(tiles, mode, kind);
    }

    /// <summary>Applies each rectangle the text carries (left, top, width and height, then two characters a tile, each less 32) and returns the rectangles; a rectangle cut short ends the text, and a tile that falls off the board is dropped (original 0x52EA74).</summary>
    public static List<(int Left, int Top, int Width, int Height)> Apply(ushort[] tiles, string message)
    {
        List<(int, int, int, int)> changed = new();
        while (message.Length >= 4)
        {
            int left = message[0] - 32, top = message[1] - 32, width = message[2] - 32, height = message[3] - 32;
            if (message.Length < width * height * 2 + 4)
            {
                message = "";
                break;
            }
            for (int across = 0; across < width; across++)
                for (int down = 0; down < height; down++)
                {
                    int at = (down * width + across) * 2 + 4, index = left + across + (top + down << 6);
                    if (index >= 0 && index < tiles.Length) tiles[index] = (ushort)((message[at] - 32 << 7) + message[at + 1] - 32);
                }
            changed.Add((left, top, width, height));
            message = message[(width * height * 2 + 4)..];
        }
        return changed;
    }
}

/// <summary>Opening a level by name: the offline tutorial levels come from the program itself, others from their files.</summary>
public static class BuiltInLevels
{
    private const string Prefix = "offlinetutorial";
    private static readonly string[] Files = { "offlinetutorial_a-1.graal", "offlinetutorial_a-2.graal", "offlinetutorial_a-3.graal", "offlinetutorial_b-1.graal", "offlinetutorial_b-2.graal", "offlinetutorial_b-3.graal", "offlinetutorial_c-1.graal", "offlinetutorial_c-2.graal", "offlinetutorial_c-3.graal" };
    private static readonly string[] Resources = { "TUTORIALA1", "TUTORIALA2", "TUTORIALA3", "TUTORIALB1", "TUTORIALB2", "TUTORIALB3", "TUTORIALC1", "TUTORIALC2", "TUTORIALC3" };

    /// <summary>The name of the built-in resource holding the level, or nothing when it is not one of the nine.</summary>
    public static string? ResourceOf(string level)
    {
        int at = Array.IndexOf(Files, WireValues.FileName(level));
        return at < 0 ? null : Resources[at];
    }

    /// <summary>The stream of the level: its built-in resource when offline and named for the tutorial, else its file when there is one (original 0x52C66C).</summary>
    public static Stream? Open(string level, bool offline, Func<string, Stream?> resource, Func<string, Stream?> file)
    {
        if (offline && WireValues.FileName(level).StartsWith(Prefix, StringComparison.Ordinal) && ResourceOf(level) is { } name)
        {
            try
            {
                if (resource(name) is { } built) return built;
            }
            catch (IOException) { }
        }
        return file(level);
    }
}

/// <summary>Setting the column or the row a level cell sits at on its map.</summary>
public static class CellPlacement
{
    /// <summary>Sets the number on the cell and on each of its children and on the follower it has; when the cell lies on the local player's map within one column and one row of the player's own cell and is not yet listed among that map's neighbours, it is listed; then the cell is laid out again and redrawn (original 0x55FCBC for the column and 0x55FD7C for the row).</summary>
    public static void Set(int value, Action<int> own, IEnumerable<Action<int>> children, Action<int>? follower, Func<bool> shouldList, Action list, Action layout, Action redraw)
    {
        own(value);
        foreach (Action<int> child in children) child(value);
        follower?.Invoke(value);
        if (shouldList()) list();
        layout();
        redraw();
    }

    /// <summary>Whether a cell is within one of the player's cell in both directions: the column and the row each differ by at most one (the test the original makes before listing a neighbour).</summary>
    public static bool Near(int playerColumn, int playerRow, int column, int row) => Math.Abs(playerColumn - column) <= 1 && Math.Abs(playerRow - row) <= 1;

    /// <summary>The cells of a map within one column and one row of the player's cell, when the map has columns and rows and the player is on a level; otherwise none (original 0x582B64, which first empties or makes the list).</summary>
    public static List<T> NeighboursOf<T>(IEnumerable<T> cells, Func<T, int> column, Func<T, int> row, int playerColumn, int playerRow, bool mapHasSize, bool playerOnLevel)
    {
        List<T> near = new();
        if (!mapHasSize || !playerOnLevel) return near;
        foreach (T cell in cells)
            if (Near(playerColumn, playerRow, column(cell), row(cell))) near.Add(cell);
        return near;
    }
}

/// <summary>The player facing a door.</summary>
public interface IDoorEntrant<TLink> where TLink : class
{
    bool Frozen { get; }
    bool OnCurrentLevel { get; }
    double X { get; }
    double Y { get; }
    TLink? LinkAt(double x, double y);
    bool Occupied(double x, double y);
    void Open(TLink link);
    void SetState(int state);
    int Pause { set; }
    int Counter { get; set; }
    void Leave();
}

/// <summary>Going through the door above the player.</summary>
public static class DoorEntry
{
    private const double Across = 1.5, Down = 0.5;
    private const int Entering = 1, Rest = 3;

    /// <summary>Opens the link at the player's head when that spot is occupied, then rests and leaves (original 0x533288).</summary>
    public static bool Try<TLink>(IDoorEntrant<TLink> player) where TLink : class
    {
        if (player.Frozen || !player.OnCurrentLevel) return false;
        double x = player.X + Across, y = player.Y + Down;
        if (player.LinkAt(x, y) is not { } link || !player.Occupied(x, y)) return false;
        player.Open(link);
        player.SetState(Entering);
        player.Pause = Rest;
        if (player.Counter >= 0) player.Counter = 0;
        player.Leave();
        return true;
    }
}

/// <summary>The names whose flags are on, each marked with its place.</summary>
public static class FlaggedNames
{
    private const int Base = 0x20;

    /// <summary>Each flagged place as a character counted from a space, followed by its name (original 0x540A44).</summary>
    public static List<string> List(IReadOnlyList<bool> flags, Func<int, string> name)
    {
        List<string> lines = new();
        for (int at = 0; at < flags.Count; at++)
            if (flags[at]) lines.Add((char)(Base + at) + name(at));
        return lines;
    }
}

/// <summary>Reading a height between the samples of a grid whose cells are 64 units wide.</summary>
public static class GridHeights
{
    /// <summary>The height at a place: zero without cells or when switched off; otherwise the two samples either side of the place on its row, mixed by how far across the cell it is (original 0x582120).</summary>
    public static double Sample(int columns, int rows, bool enabled, ReadOnlySpan<double> samples, double x, double y)
    {
        if (columns <= 0 || rows <= 0 || !enabled) return 0;
        int cell = Math.Clamp(ScriptMath.Round(x / 64), 0, columns - 1);
        double across = x - cell * 64;
        if (across < 0) across = 0;
        if (across > 64) across = 64;
        int row = Math.Clamp(ScriptMath.Round(y), 0, rows * 64), at = (columns + 1) * row + cell;
        double first = samples[at], second = samples[at + 1];
        return first + (second - first) * across / 64;
    }
}

/// <summary>The nine by nine heights a level's ground is edited through.</summary>
public sealed class HeightSamples
{
    private const int Side = 9, Step = 8, Full = 65;
    private readonly double[] samples = new double[Side * Side];

    public double this[int column, int row] => samples[row * Side + column];

    /// <summary>Whether a sample was set since loading.</summary>
    public bool Changed { get; private set; }

    /// <summary>Takes every eighth height of the level's ground, or all zero without one (original 0x5781A8).</summary>
    public void Load(IReadOnlyList<double>? heights)
    {
        Array.Clear(samples);
        if (heights is not { Count: >= Full * Full }) return;
        for (int row = 0; row < Side; row++)
            for (int column = 0; column < Side; column++) samples[row * Side + column] = heights[(row * Full + column) * Step];
    }

    /// <summary>Sets the sample at a place given as fractions of the level (original 0x578220).</summary>
    public void Set(double x, double y, double height)
    {
        samples[Math.Clamp(Coordinates.Floor(y * Step), 0, Step) * Side + Math.Clamp(Coordinates.Floor(x * Step), 0, Step)] = height;
        Changed = true;
    }
}

/// <summary>Things kept in order of a number each carries, found again by it.</summary>
public sealed class IdList<T> where T : class
{
    private readonly List<T> items = new();
    private readonly Func<T, int> id;

    public IdList(Func<T, int> id) => this.id = id;

    public int Count => items.Count;

    public T this[int at] => items[at];

    /// <summary>The thing with the number, or nothing (original 0x563D90).</summary>
    public T? Find(int wanted)
    {
        int low = 0, high = items.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) >> 1, found = id(items[middle]);
            if (found == wanted) return items[middle];
            if (found > wanted) high = middle - 1;
            else low = middle + 1;
        }
        return null;
    }

    /// <summary>Puts a thing in its place by number; one with a number already there is refused (original 0x563E28).</summary>
    public void Add(T item)
    {
        int low = 0, high = items.Count;
        while (low < high)
        {
            int middle = (low + high) >> 1, found = id(items[middle]);
            if (found == id(item)) throw new InvalidOperationException("List entry already exists");
            if (found > id(item)) high = middle;
            else low = middle + 1;
        }
        items.Insert(low, item);
    }
}

/// <summary>Picking, among entries that carry a number and a keyed value, the entry just at or below a number and the first one above it.</summary>
public static class KeyedNeighbours
{
    /// <summary>Over the entries that have the key, the last one whose number is at most the limit and the first one whose number is above it; either is null when there is none (original 0x56CD5C).</summary>
    public static (T? AtOrBelow, T? Above) Find<T>(IEnumerable<T> entries, int limit, string key, Func<T, int> number, Func<T, IEnumerable<string>> lines) where T : class
    {
        T? below = null, above = null;
        foreach (T entry in entries)
        {
            if (!WireValues.TryValue(lines(entry), key, out _)) continue;
            if (number(entry) <= limit) below = entry;
            else above ??= entry;
        }
        return (below, above);
    }
}

/// <summary>Levels kept from a server, and who is in one as it opens.</summary>
public static class LevelCache
{
    /// <summary>The kept code of a level: the one for the variant, else the plain one, else empty (original 0x579FE4).</summary>
    public static string Code(string folder, string server, string level, string variant, Func<string, bool> exists)
    {
        string name = WireValues.FileName(level), directory = Path.Combine(folder, "weblevels", server), made = Path.Combine(directory, name + "-" + variant + ".code");
        if (exists(made)) return made;
        made = Path.Combine(directory, name + ".code");
        return exists(made) ? made : "";
    }

    /// <summary>The characters belonging to a level: those naming it, or standing on its piece of their map; none for a nameless level (original 0x579EDC).</summary>
    public static IEnumerable<T> Residents<T>(string level, IEnumerable<T> characters, Func<T, string> named, Func<T, string?> piece)
    {
        string name = WireValues.FileName(level);
        return name.Length == 0 ? Enumerable.Empty<T>() : characters.Where(one => named(one) == name || piece(one) == name);
    }
}

/// <summary>A level read back from the cache: the stamp the cache file carries and the level.</summary>
public sealed record CachedLevel(string Stamp, NwLevel Level);

/// <summary>Reading a level the client kept in its cache folder (original 0x57A128).</summary>
public static class LevelCacheFile
{
    private const string Magic = "GWEBL001";
    private const int Bias = 32;

    /// <summary>The number the original keeps for a level's file name, made by multiplying the characters together from a fixed start (original 0x57A128, first loop).</summary>
    public static uint Key(string levelName)
    {
        uint key = 0x4A80B38;
        foreach (char value in levelName) key = (uint)(byte)value * key;
        return key;
    }

    /// <summary>Reads the cached level, or null when the file is not the cache of this level for this server and cache version; the level's file name is in lower case.</summary>
    public static CachedLevel? Read(byte[] data, string server, int version, string levelName)
    {
        if (data.Length < Magic.Length || Encoding.Latin1.GetString(data, 0, Magic.Length) != Magic) return null;
        int at = Magic.Length;
        if (Text(data, ref at) != server) return null;
        if (at + 2 > data.Length) return null;
        int stored = (data[at] - Bias << 7) + data[at + 1] - Bias;
        at += 2;
        if (stored != version && !(stored == 1 && version == 0x49)) return null;
        if (at + 5 > data.Length) return null;
        string stamp = Encoding.Latin1.GetString(data, at, 5);
        at += 5;
        if (Text(data, ref at) != levelName || at + 8 > data.Length) return null;
        string signature = Encoding.Latin1.GetString(data, at, 8);
        if (signature is not ("Z3-V1.03" or "Z3-V1.04" or "GR-V1.00" or "GR-V1.01" or "GR-V1.02" or "GR-V1.03" or "GR-V1.04")) return null;
        byte[] packed = data[at..];
        if (signature == "GR-V1.04") packed[7] = (byte)'3';
        if (PackedLevelReader.Read(packed, out int end) is not { } level) return null;
        Heights(level, Encoding.Latin1.GetString(packed, end, packed.Length - end));
        return new CachedLevel(stamp, level);
    }

    /// <summary>Writes the level in the form the cache keeps it: the header, the tiles, the links, empty baddy, NPC and chest parts, the signs and, when the level has heights, the heights (original 0x57AB64 and 0x57AAB0).</summary>
    public static byte[] Write(NwLevel level, string server, int version, string levelName, string stamp)
    {
        StringBuilder text = new(Magic);
        text.Append((char)(server.Length + Bias)).Append(server).Append((char)((version >> 7 & 0x7F) + Bias)).Append((char)((version & 0x7F) + Bias)).Append(stamp).Append((char)(levelName.Length + Bias)).Append(levelName);
        text.Append(level.Heights is null ? "GR-V1.03" : "GR-V1.04");
        List<byte> bytes = new(Encoding.Latin1.GetBytes(text.ToString()));
        bytes.AddRange(PackedTiles.Write(level.Tiles));
        StringBuilder rest = new();
        foreach (NwLink link in level.Links) rest.Append(link.ToLine()).Append('\n');
        rest.Append("#\n").Append(new string((char)255, 3)).Append('\n').Append("#\n").Append("#\n");
        foreach (NwSign sign in level.Signs) rest.Append((char)(sign.X + Bias)).Append((char)(sign.Y + Bias)).Append(SignText.Encode(sign.Text)).Append('\n');
        rest.Append('\n');
        if (level.Heights is { } heights)
        {
            rest.Append("HEIGHTS\n");
            for (int row = 0; row < 9; row++)
                rest.Append(string.Join(",", Enumerable.Range(0, 9).Select(column => ScriptNumber.Text(heights[row * 9 + column])))).Append('\n');
            rest.Append("HEIGHTSEND\n");
        }
        bytes.AddRange(Encoding.Latin1.GetBytes(rest.ToString()));
        return bytes.ToArray();
    }

    private static string Text(byte[] data, ref int at)
    {
        if (at >= data.Length) return "\0";
        int length = data[at] - Bias;
        at++;
        if (length < 0 || at + length > data.Length) return "\0";
        string text = Encoding.Latin1.GetString(data, at, length);
        at += length;
        return text;
    }

    private static void Heights(NwLevel level, string rest)
    {
        bool inside = false;
        int row = 0;
        foreach (string raw in rest.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0) return;
            if (inside)
            {
                if (line.Trim() == "HEIGHTSEND")
                {
                    inside = false;
                    continue;
                }
                if (level.Heights is { } heights && row <= 8)
                {
                    string[] items = line.Split(',');
                    for (int column = 0; column <= Math.Min(8, items.Length - 1); column++)
                        heights[row * 9 + column] = double.TryParse(items[column].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
                }
                row++;
            }
            else if (line == "HEIGHTS")
            {
                inside = true;
                row = 0;
                level.Heights ??= new double[81];
            }
        }
    }
}

/// <summary>Dropping what the loaded levels keep running.</summary>
public static class LevelEffects
{
    /// <summary>Releases every running item of every loaded level and empties their lists (original 0x529170).</summary>
    public static void Clear<T>(IEnumerable<IList<T>?> levels, Action<T> free)
    {
        foreach (IList<T>? items in levels)
        {
            if (items is null) continue;
            foreach (T item in items) free(item);
            items.Clear();
        }
    }
}

/// <summary>A pictured thing lying in a level (offsets 4, 0xC and 0x70).</summary>
public sealed record LevelItem(double X, double Y, int Kind);

/// <summary>Where an item kind's picture lies on the sheet, in pixels, and how far it is shifted.</summary>
public readonly record struct ItemShape(int SourceX, int SourceY, int Width, int Height, int OffsetX, int OffsetY);

/// <summary>Something placed in a level, which carries its attached objects along when it moves.</summary>
public class LevelObject
{
    public double X { get; protected set; }

    public double Y { get; protected set; }

    public LevelObject? Parent { get; set; }

    public List<LevelObject> Children { get; } = new();

    /// <summary>The offset from the parent (offsets 0x18C and 0x194).</summary>
    public double RelativeX { get; set; }

    public double RelativeY { get; set; }

    /// <summary>The position with the parent offset cut to sixteenths (offsets 0x19C and 0x1A4).</summary>
    public double SnappedX { get; private set; }

    public double SnappedY { get; private set; }

    /// <summary>Moves horizontally (0x564BFC).</summary>
    public virtual void SetX(double value)
    {
        X = value;
        RelativeX = Parent is null ? 0 : X - Parent.X;
        SnappedX = Parent is null ? value : Coordinates.Floor(RelativeX * 16) / 16.0 + Parent.X;
        foreach (LevelObject child in Children) child.SetX(X + child.RelativeX);
    }

    /// <summary>Moves vertically (0x564CF4).</summary>
    public virtual void SetY(double value)
    {
        Y = value;
        RelativeY = Parent is null ? 0 : Y - Parent.Y;
        SnappedY = Parent is null ? value : Coordinates.Floor(RelativeY * 16) / 16.0 + Parent.Y;
        foreach (LevelObject child in Children) child.SetY(Y + child.RelativeY);
    }
}

/// <summary>Drawing a whole level into one picture.</summary>
public static class LevelSnapshot
{
    private const int Side = 64, Tile = 16;

    /// <summary>Where a tile sits in the tile picture, in pixels: sixteen columns a bank, thirty two rows, 512 tiles a bank.</summary>
    public static (int X, int Y) Source(int tile) => ((tile % Tile + tile / 512 * Tile) * Tile, tile / Tile % 32 * Tile);

    /// <summary>Renders the level 1024 pixels square, then asks where to save it, offering "level.png" and adding ".png" to a name with no extension (original 0x51F01C).</summary>
    public static void Export<T>(bool ready, System.Func<T> render, System.Func<string, string, string?> ask, Action<T, string> save, Action<T> free)
    {
        if (!ready) return;
        T picture = render();
        try
        {
            if (ask("level.png", "PNG (*.png)|*.png|All file types|*.*") is { } file) save(picture, System.IO.Path.GetExtension(file).Length == 0 ? file + ".png" : file);
        }
        finally { free(picture); }
    }

    /// <summary>Copies all 4096 tiles, then draws the level's objects over them into the same picture (original 0x51EF24).</summary>
    public static void Draw(Func<int, int> tileAt, Action<int, int, int, int> copy, Action drawObjects)
    {
        for (int column = 0; column < Side; column++)
            for (int row = 0; row < Side; row++)
            {
                (int x, int y) = Source(tileAt(row * Side + column));
                copy(column * Tile, row * Tile, x, y);
            }
        drawObjects();
    }
}

/// <summary>Stepping every level around the player.</summary>
public static class LevelSteps
{
    /// <summary>The level beside the given place of the three by three: up, left, down or right of it, nothing outside (original 0x580218).</summary>
    public static TLevel? Beside<TLevel>(TLevel?[]? around, int column, int row, int direction) where TLevel : class
    {
        if (direction == 0) row--;
        else if (direction == 1) column--;
        else if (direction == 2) row++;
        else if (direction == 3) column++;
        return around is null || column is < 0 or > 2 || row is < 0 or > 2 ? null : around[column * 3 + row];
    }

    /// <summary>Advances each running effect a step and drops the finished ones, the one after a dropped one included (original 0x57F2FC).</summary>
    public static void Advance<T>(System.Collections.Generic.List<T> effects, Func<T, int> step, Func<T, int> length)
    {
        for (int at = 0; at < effects.Count;)
            if (step(effects[at]) >= length(effects[at])) effects.RemoveAt(at);
            else at++;
    }

    /// <summary>Updates in order and drops those that report being done, the next taking the place (original 0x57E278).</summary>
    public static void DropDone<T>(System.Collections.Generic.List<T> things, Func<T, bool> done)
    {
        for (int at = 0; at < things.Count;)
            if (done(things[at])) things.RemoveAt(at);
            else at++;
    }

    /// <summary>The same from the last to the first (original 0x57EDD0, 0x57EE14).</summary>
    public static void DropDoneFromLast<T>(System.Collections.Generic.List<T> things, Func<T, bool> done)
    {
        for (int at = things.Count - 1; at >= 0; at--)
            if (done(things[at])) things.RemoveAt(at);
    }

    /// <summary>The sound of lifting something, the heavy one or the other (original 0x53EB90).</summary>
    public static string LiftSound(bool heavy) => heavy ? "lift.wav" : "lift2.wav";

    /// <summary>A block effect at a spot: kind five sounds of water, any other of crushing, a tile past the spot (original 0x57F7C0).</summary>
    public static (string Sound, double X, double Y) EffectSound(int kind, double x, double y) => (kind == 5 ? "water.wav" : "crush.wav", x + 1, y + 1);

    /// <summary>The column and row of a level among the three by three held column by column, or -1 each (original 0x580280).</summary>
    public static (int Column, int Row) Place<TLevel>(TLevel?[]? around, TLevel level) where TLevel : class
    {
        int at = around is null ? -1 : Array.IndexOf(around, level);
        return at < 0 ? (-1, -1) : (at / 3, at % 3);
    }

    /// <summary>Steps each present level of the three by three, naming its place while it runs, then the middle place is named again and the world map level steps too (original 0x53D298).</summary>
    public static void Run<TLevel>(TLevel?[] around, TLevel? map, Action<int, int> name, Action<TLevel> step) where TLevel : class
    {
        for (int column = 0; column < 3; column++)
            for (int row = 0; row < 3; row++)
                if (around[column * 3 + row] is { } level)
                {
                    name(column, row);
                    step(level);
                }
        name(1, 1);
        if (map is not null) step(map);
    }
}

/// <summary>Where a new warp field leads the player by default.</summary>
public static class LinkDefaults
{
    private const int Far = 63;

    /// <summary>The player's own coordinates, except that a field on an edge arrives at the opposite one (original 0x574D5C).</summary>
    public static (string X, string Y) Destination(int x, int y, int width, int height)
    {
        if (x == Far) return ("0", "playery");
        if (y == Far) return ("playerx", "0");
        return (x == 0 && width == 1 ? "61" : "playerx", y == 0 && height == 1 ? "61" : "playery");
    }
}

/// <summary>The maps already read, found again by base file name.</summary>
public sealed class LoadedMaps<TMap> where TMap : class
{
    private readonly List<TMap> maps = new();
    private readonly Func<TMap, string> name;
    private readonly Func<string, TMap?> read;

    public LoadedMaps(Func<TMap, string> name, Func<string, TMap?> read) => (this.name, this.read) = (name, read);

    public int Count => maps.Count;

    /// <summary>The map of that base name, reading it when none is loaded (original 0x5843D0).</summary>
    public TMap? Get(string path)
    {
        string wanted = WireValues.FileName(path);
        foreach (TMap map in maps)
            if (WireValues.FileName(name(map)) == wanted) return map;
        if (read(wanted) is not { } made) return null;
        maps.Add(made);
        return made;
    }
}

/// <summary>The picture of a whole large map, put together from the pieces of its levels.</summary>
public sealed class MapOverview
{
    private const int Smallest = 8, Largest = 56, AtOnce = 100;
    private readonly string _folder, _map;
    private readonly IReadOnlyList<string> _names;

    public MapOverview(string folder, string map, int columns, int rows, IReadOnlyList<string> names) => (_folder, _map, Columns, Rows, _names) = (folder, map, columns, rows, names);

    public int Columns { get; }
    public int Rows { get; }
    public MngAnimation? Loaded { get; private set; }
    public (int Width, int Height) Size { get; private set; }
    public bool Usable { get; private set; }
    public List<int> Waiting { get; } = new();

    /// <summary>Whether each level gets from eight to fifty six pixels of the picture both ways.</summary>
    public bool Fits(int width, int height) => width >= Columns * Smallest && width <= Columns * Largest && height >= Rows * Smallest && height <= Rows * Largest;

    /// <summary>Loads the map's picture or asks for it, starts a blank one when allowed and none loads, and lists the pieces to put in (original 0x578B30).</summary>
    public void Load(string image, Func<string, string?> find, Action<string> request, bool blank, string? level, Func<string, bool> exists)
    {
        if (Loaded is null)
        {
            if (find(image) is { } file)
            {
                try
                {
                    Loaded = MngAnimation.Read(File.ReadAllBytes(file));
                    Loaded.Advance();
                }
                catch (Exception error) when (error is IOException or InvalidDataException) { Loaded = null; }
            }
            else request(WireValues.FileName(image));
        }
        Size = Loaded is { } picture ? (picture.Width, picture.Height) : blank ? (Columns * Largest, Rows * Largest) : (0, 0);
        Usable = Fits(Size.Width, Size.Height);
        List(level, exists);
    }

    /// <summary>Lets the picture go and forgets the waiting pieces (original 0x578DF8).</summary>
    public void Drop()
    {
        (Size, Usable) = ((0, 0), false);
        Waiting.Clear();
    }

    /// <summary>Lists the levels whose piece is at hand, those nearest the player's level first (original 0x5787D4).</summary>
    public void List(string? level, Func<string, bool> exists)
    {
        List<int> found = Enumerable.Range(0, Math.Max(0, Columns * Rows)).Where(place => Piece(place) is var file && file.Length > 0 && exists(file)).ToList();
        int centre = level is null ? -1 : _names.ToList().FindIndex(name => string.Equals(name, WireValues.FileName(level), StringComparison.OrdinalIgnoreCase));
        if (centre >= 0) found = found.OrderBy(place => place, Comparer<int>.Create((one, other) => MapParts.Nearer(one, other, Columns, centre % Columns, centre / Columns))).ToList();
        Waiting.Clear();
        Waiting.AddRange(found);
    }

    /// <summary>Puts in up to a hundred waiting pieces of the right size at their places, deleting each file once tried (original 0x578914).</summary>
    public void Compose(Func<string, MngAnimation> load, Action<MngAnimation, int, int> put, Action<string> delete)
    {
        if (!Usable || Columns <= 0 || Rows <= 0) return;
        int width = (Size.Width + Columns - 1) / Columns, height = (Size.Height + Rows - 1) / Rows;
        for (int left = AtOnce; left > 0 && Waiting.Count > 0; left--)
        {
            int place = Waiting[0];
            Waiting.RemoveAt(0);
            try
            {
                string file = Piece(place);
                MngAnimation piece = load(file);
                if (piece.Width == width && piece.Height == height) put(piece, Size.Width * (place % Columns) / Columns, Size.Height * (place / Columns) / Rows);
                delete(file);
            }
            catch (Exception error) when (error is IOException or InvalidDataException) { }
        }
    }

    private string Piece(int place) => MapParts.File(_folder, _map, place % Columns, place / Columns, Columns, Rows, _names);
}

/// <summary>The picture pieces a large map is shown from.</summary>
public static class MapParts
{
    /// <summary>The kept item whose name matches a path's base name. With hidden names the wanted name is hidden and compared with the stored names, and empty or invalid items met on the way are dropped from the list; otherwise each stored name is revealed and compared by base name (original 0x56B8B8).</summary>
    public static T? FindKept<T>(List<T?> items, string path, bool hiddenNames, Func<T, bool> valid, Func<T, string> stored) where T : class
    {
        string name = WireValues.FileName(path);
        if (name.Length == 0) return null;
        if (hiddenNames)
        {
            name = Hide(name);
            for (int at = 0; at < items.Count;)
            {
                T? item = items[at];
                if (item is null || !valid(item))
                {
                    items.RemoveAt(at);
                    continue;
                }
                if (stored(item) == name) return item;
                at++;
            }
            return null;
        }
        foreach (T? item in items)
            if (item is not null && WireValues.FileName(Reveal(stored(item))) == name) return item;
        return null;
    }

    /// <summary>The name of the level at a column and row of a map: the prefix, an underscore, the column in letters (two once the map is 26 or more wide), a dash, the row from one and padded with zeros to the digits the map's height needs, then the suffix (original 0x5830C8).</summary>
    public static string LevelName(string prefix, string suffix, int columns, int rows, int column, int row)
    {
        string letters = ((char)('a' + column % 26)).ToString();
        if (columns >= 26) letters = (char)('a' + column / 26 % 26) + letters;
        string number = (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (rows >= 10 && number.Length < 2) number = "0" + number;
        if (rows >= 100 && number.Length < 3) number = "0" + number;
        return prefix + "_" + letters + "-" + number + suffix;
    }

    /// <summary>A name hidden: each character raised by five and inverted (original 0x56B828).</summary>
    public static string Hide(string name) => string.Create(name.Length, name, static (made, from) =>
    {
        for (int at = 0; at < made.Length; at++) made[at] = (char)(byte)~(from[at] + 5);
    });

    /// <summary>A name kept hidden: each character inverted and lowered by five (original 0x57DCB0).</summary>
    public static string Reveal(string hidden) => string.Create(hidden.Length, hidden, static (made, from) =>
    {
        for (int at = 0; at < made.Length; at++) made[at] = (char)(byte)(~from[at] - 5);
    });

    /// <summary>The picture of the piece at a place: maps, parts, the map's name up to its first point, then the listed name; empty outside the map (original 0x5785BC).</summary>
    public static string File(string folder, string map, int x, int y, int width, int height, IReadOnlyList<string> names)
    {
        if (x < 0 || x >= width || y < 0 || y >= height || y * width + x >= names.Count) return "";
        string name = WireValues.FileName(map);
        int point = name.IndexOf('.');
        return Path.Combine(folder, "maps", "parts", point >= 0 ? name[..point] : name, names[y * width + x] + ".png");
    }

    /// <summary>Orders two places, numbered row by row, by their steps to a centre; zero without a width (original 0x578750).</summary>
    public static int Nearer(int one, int other, int width, int centreX, int centreY)
    {
        if (width <= 0) return 0;
        int Steps(int place) => Math.Abs(centreX - place % width) + Math.Abs(centreY - place / width);
        return Steps(one) - Steps(other);
    }
}

/// <summary>How a map's terrain is made: corner heights row by row, a seed per level and the nine by nine samples of levels that have them.</summary>
public sealed record MapTerrain(int Seed, double Base, bool EvenBorders, double Height, double Chaos, double LevelHeight, double LevelChaos, IReadOnlyList<double> Corners, IReadOnlyList<int> Seeds, IReadOnlyDictionary<int, double[]> Samples);

/// <summary>What a large map file holds; level names are listed row by row unless the map is generated.</summary>
public sealed record MapText(int Columns, int Rows, string Generated, IReadOnlyList<string> Names, string Image, string SmallImage, bool NoAutoMapping, MapTerrain? Terrain)
{
    private const int Samples = 9;

    /// <summary>The lines of the file (original 0x578E2C).</summary>
    public List<string> ToLines()
    {
        List<string> lines = new() { "GRMAP001", "WIDTH " + Columns, "HEIGHT " + Rows };
        if (Generated.Length > 0) lines.Add("GENERATED " + Generated);
        else if (Names.Count >= Columns * Rows)
        {
            lines.Add("LEVELNAMES");
            for (int row = 0; row < Rows; row++) lines.Add(ScriptFlags.Join(Names.Skip(row * Columns).Take(Columns).ToList()));
            lines.Add("LEVELNAMESEND");
        }
        if (Terrain is { } made) lines.AddRange(new[] { "GENSEED " + made.Seed, "GENBASE " + Number(made.Base), "GENEVENBORDERS " + (made.EvenBorders ? "true" : "false"), "GENHEIGHT " + Number(made.Height), "GENCHAOS " + Number(made.Chaos), "LEVHEIGHT " + Number(made.LevelHeight), "LEVCHAOS " + Number(made.LevelChaos) });
        lines.Add("MAPIMG " + Image);
        lines.Add("MINIMAPIMG " + SmallImage);
        if (NoAutoMapping) lines.Add("NOAUTOMAPPING");
        if (Terrain is not { } terrain) return lines;
        lines.AddRange(new[] { "", "HEIGHTMAP" });
        for (int row = 0; row <= Rows; row++) lines.Add(string.Join(',', terrain.Corners.Skip(row * (Columns + 1)).Take(Columns + 1).Select(Number)));
        lines.AddRange(new[] { "HEIGHTMAPEND", "", "RANDOMSEEDS" });
        for (int row = 0; row < Rows; row++) lines.Add(string.Join(',', terrain.Seeds.Skip(row * Columns).Take(Columns)));
        lines.AddRange(new[] { "RANDOMSEEDSEND", "" });
        for (int place = 0; place < Columns * Rows; place++)
        {
            if (place >= Names.Count || !terrain.Samples.TryGetValue(place, out double[]? samples)) continue;
            lines.Add($"HEIGHTS {Names[place]} 8 8");
            for (int row = 0; row < Samples; row++) lines.Add(string.Join(',', samples.Skip(row * Samples).Take(Samples).Select(Number)));
            lines.Add("HEIGHTSEND");
        }
        return lines;
    }

    private static string Number(double value) => value.ToString("G15", CultureInfo.InvariantCulture);
}

/// <summary>The local player's level position and the map it belongs to, as the view reads them.</summary>
public readonly record struct ViewOrigin(int Column, int Row, bool Alone, (int Width, int Height)? Map);

/// <summary>The arithmetic between level positions and the drawn map.</summary>
public static class MapView
{
    private const int Tile = 16, Level = 64, FullView = 2, LevelPixels = Level * Tile;

    /// <summary>The camera's pixel position on one axis: the player's in mode two, else the scroll bar's (0x51D898, 0x51D8E4).</summary>
    public static int Camera(double? player, int mode, int scroll) => player is { } position && mode == FullView ? Coordinates.Floor(position * Tile) : scroll;

    /// <summary>A map position's pixel column relative to the player (0x51DB94).</summary>
    public static int ScreenX(double x, double playerX, ViewOrigin origin)
    {
        double local = x - origin.Column * Level;
        if (!origin.Alone && origin.Map is { } map) local += (map.Width - 1) * Level;
        return unchecked(Coordinates.Floor(local * Tile) - Coordinates.Floor(playerX * Tile));
    }

    /// <summary>A map position's pixel row relative to the player, lifted by the terrain there (0x51DC3C).</summary>
    public static int ScreenY(double y, double terrain, double playerY, ViewOrigin origin)
    {
        double local = y - terrain - origin.Row * Level;
        if (!origin.Alone && origin.Map is { } map) local += (map.Height - 1) * Level;
        return unchecked(Coordinates.Floor(local * Tile) - Coordinates.Floor(playerY * Tile));
    }

    /// <summary>The part of the player's drawn area that is shown, around the camera when zoomed (0x5296C0).</summary>
    public static (int Left, int Top, int Width, int Height) ViewRect(double zoom, int viewWidth, int viewHeight, double cameraX, double cameraY, double playerX, double playerY)
    {
        if (zoom == 1) return (0, 0, viewWidth, viewHeight);
        int width = (int)Math.Round(viewWidth / zoom + 0.0001) & 0xFFFE, height = (int)Math.Round(viewHeight / zoom + 0.0001) & 0xFFFE;
        int left = (int)Math.Round((cameraX - playerX) * Tile + 0.0001) - width / 2, top = (int)Math.Round((cameraY - playerY) * Tile + 0.0001) - height / 2;
        return (Math.Min(Math.Max(left, 0), viewWidth - width), Math.Min(Math.Max(top, 0), viewHeight - height), width, height);
    }

    /// <summary>The map column under a pixel column of the window (0x51DD00).</summary>
    public static double MapX(int pixel, (int Left, int Top, int Width, int Height) view, int viewWidth, double playerX, int column) =>
        column * Level + playerX + ((double)view.Width / viewWidth * pixel + view.Left) / Tile;

    /// <summary>The map row under a pixel of the window, following the terrain (0x51DD8C).</summary>
    public static double MapY(int pixelX, int pixelY, (int Left, int Top, int Width, int Height) view, int viewWidth, int viewHeight, double playerX, double playerY, int row, Collision collision)
    {
        double x = ((double)view.Width / viewWidth * pixelX + view.Left) / Tile + playerX;
        double y = ((double)view.Height / viewHeight * pixelY + view.Top) / Tile + playerY;
        return row * Level + collision.UnliftedY(x, y);
    }

    /// <summary>The scroll positions that put the centre in the middle of the view; both axes share one limit (0x52161C).</summary>
    public static (int X, int Y) CentredScroll(double centreX, double centreY, int viewWidth, int viewHeight, int barHeight)
    {
        int limit = LevelPixels - barHeight;
        int x = Coordinates.Floor((centreX - (viewWidth / 16.0 / 2.0 - 1.5)) * Tile), y = Coordinates.Floor((centreY - (viewHeight / 16.0 / 2.0 - 1.5)) * Tile);
        return (Math.Min(Math.Max(x, 0), limit), Math.Min(limit, Math.Max(y, 0)));
    }
}

/// <summary>The rectangle that still has to be redrawn.</summary>
public sealed class DirtyArea
{
    public bool Set { get; private set; }

    public int X { get; private set; }

    public int Y { get; private set; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>Grows the rectangle to cover another one (0x51DE80).</summary>
    public void Add(int x, int y, int width, int height)
    {
        if (Set)
        {
            Width = Math.Max(X + Width, x + width) - Math.Min(x, X);
            Height = Math.Max(Y + Height, y + height) - Math.Min(y, Y);
            X = Math.Min(X, x);
            Y = Math.Min(Y, y);
        }
        else (X, Y, Width, Height) = (x, y, width, height);
        Set = true;
    }
}

/// <summary>Values kept under names in hashed chains; the order of listing follows the buckets, the newest first in each.</summary>
public sealed class NameTable<T>
{
    private const int FirstBits = 5, MoreBits = 3;
    private List<(string Name, T Value)>[] buckets = System.Array.Empty<List<(string, T)>>();
    private int bits;

    public int Count { get; private set; }

    /// <summary>The hash: each character mixed with seventeen times the hash so far, cut to the table (original 0x56BD50).</summary>
    public static int Hash(string name, int size)
    {
        uint hash = 0x1505;
        foreach (char value in name) hash = unchecked((byte)value ^ (hash + (hash << 4)));
        return (int)(hash & (uint)(size - 1));
    }

    /// <summary>Original 0x56BDCC.</summary>
    public bool Find(string name, out T value)
    {
        value = default!;
        if (buckets.Length == 0) return false;
        foreach ((string Name, T Value) item in buckets[Hash(name, buckets.Length)])
            if (item.Name == name)
            {
                value = item.Value;
                return true;
            }
        return false;
    }

    /// <summary>Adds even when the name is there already, growing eightfold when full (original 0x56BE40, 0x56BC60).</summary>
    public void Add(string name, T value)
    {
        if (Count >= buckets.Length) Grow();
        buckets[Hash(name, buckets.Length)].Insert(0, (name, value));
        Count++;
    }

    /// <summary>The value of the name, adding the empty one first when asked to (original 0x56C16C, 0x553AE4).</summary>
    public T? Entry(string name, bool create, Func<T> empty)
    {
        if (Find(name, out T found)) return found;
        if (!create) return default;
        T made = empty();
        Add(name, made);
        return made;
    }

    /// <summary>Adds only a name not yet there (original 0x56C2B4).</summary>
    public bool AddIfAbsent(string name, T value)
    {
        if (Contains(name)) return false;
        Add(name, value);
        return true;
    }

    /// <summary>Original 0x56C328.</summary>
    public bool Contains(string name) => Find(name, out _);

    /// <summary>Takes out the newest of the name (original 0x56BECC, 0x56BE8C).</summary>
    public bool Remove(string name)
    {
        if (buckets.Length == 0) return false;
        List<(string Name, T Value)> chain = buckets[Hash(name, buckets.Length)];
        int at = chain.FindIndex(item => item.Name == name);
        if (at < 0) return false;
        chain.RemoveAt(at);
        Count--;
        return true;
    }

    /// <summary>Original 0x56BF2C.</summary>
    public List<(string Name, T Value)> All()
    {
        List<(string, T)> all = new();
        foreach (List<(string, T)> chain in buckets) all.AddRange(chain);
        return all;
    }

    private void Grow()
    {
        List<(string Name, T Value)> kept = All();
        bits = bits == 0 ? FirstBits : bits + MoreBits;
        buckets = new List<(string, T)>[1 << bits];
        for (int at = 0; at < buckets.Length; at++) buckets[at] = new();
        foreach ((string name, T value) in kept) buckets[Hash(name, buckets.Length)].Insert(0, (name, value));
    }
}

/// <summary>A table of thirty one strings the game keeps by number.</summary>
public static class NamedStrings
{
    public const int Count = 31;

    /// <summary>For a number from nothing to thirty, when the text differs from the one held: keeps it and tells every entry of the list (original 0x56D660).</summary>
    public static void Set<T>(string[] table, int number, string text, IEnumerable<T> entries, Action<T> changed)
    {
        if (number < 0 || number >= Count || table[number] == text) return;
        table[number] = text;
        foreach (T entry in entries) changed(entry);
    }
}

/// <summary>Numbers kept under names, the first one given for a name staying.</summary>
public sealed class NamedValues
{
    private readonly List<(string Name, int Value)> items = new();

    /// <summary>The number kept under the name, or -1 (original 0x543CA4).</summary>
    public int Get(string name)
    {
        foreach ((string Name, int Value) item in items)
            if (item.Name == name) return item.Value;
        return -1;
    }

    /// <summary>Keeps the number unless the name already answers (original 0x543D30).</summary>
    public void Add(string name, int value)
    {
        if (Get(name) == -1) items.Add((name, value));
    }
}

/// <summary>A resizable run of numbers, at most ten thousand long.</summary>
public sealed class NumberArray
{
    private const int Most = 10000;
    private double[] values = Array.Empty<double>();

    public int Length => values.Length;

    /// <summary>Keeps what fits and zeroes what is new; lengths out of range are ignored (original 0x5531BC).</summary>
    public void Resize(int length)
    {
        if (length is >= 0 and <= Most && length != values.Length) Array.Resize(ref values, length);
    }

    /// <summary>Sets a place that exists (original 0x55326C).</summary>
    public void Set(int at, double value)
    {
        if (at >= 0 && at < values.Length) values[at] = value;
    }

    /// <summary>Original 0x55319C.</summary>
    public void Clear() => values = Array.Empty<double>();

    /// <summary>The value at a place, or zero outside.</summary>
    public double this[int at] => at >= 0 && at < values.Length ? values[at] : 0;
}

/// <summary>A link to another level; the new position is kept as written.</summary>
public sealed record NwLink(string Level, int X, int Y, int Width, int Height, string NewX, string NewY)
{
    /// <summary>The link as a level file writes it: destinations lose their spaces and commas become points (original 0x575188).</summary>
    public string ToLine() => Level + string.Create(System.Globalization.CultureInfo.InvariantCulture, $" {X} {Y} {Width} {Height} {NewX.Replace(" ", "")} {NewY.Replace(" ", "")}").Replace(',', '.');
}

/// <summary>A sign and its text.</summary>
public sealed record NwSign(int X, int Y, string Text);

/// <summary>A chest, the item in it and its sign.</summary>
public sealed record NwChest(int X, int Y, int Item, int Sign)
{
    /// <summary>The names of the things a chest can hold, by number (original 0x4E2FB4).</summary>
    public static IReadOnlyList<string> Items { get; } = new[]
    {
        "greenrupee", "bluerupee", "redrupee", "bombs", "darts", "heart", "glove1", "bow", "bomb", "shield", "sword", "fullheart", "superbomb",
        "battleaxe", "goldensword", "mirrorshield", "glove2", "lizardshield", "lizardsword", "goldrupee", "fireball", "fireblast", "nukeshot", "joltbomb", "spinattack",
    };

    /// <summary>The chest as a level file writes it, the item by name (original 0x575D68).</summary>
    public string ToLine(System.Collections.Generic.IReadOnlyList<string> items) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{X} {Y} {items[Item]} {Sign}");
}

/// <summary>A scripted object; an empty image means none.</summary>
public sealed record NwNpc(string Image, double X, double Y, string Script);

/// <summary>A baddy, its kind and up to three verses.</summary>
public sealed record NwBaddy(int X, int Y, int Kind, IReadOnlyList<string> Verses);

/// <summary>Tiles written out for scripts (original 0x521D98).</summary>
public static class TileArrayText
{
    /// <summary>The tiles as one comma separated line, and as a braced array with one line a row and each tile padded to five characters.</summary>
    public static (string Line, string Array) Of(IReadOnlyList<IReadOnlyList<ushort>> rows)
    {
        System.Text.StringBuilder line = new(), array = new();
        for (int row = 0; row < rows.Count; row++)
            for (int column = 0; column < rows[row].Count; column++)
            {
                if (line.Length > 0) line.Append(',');
                if (array.Length > 0) array.Append(',');
                if (column == 0 && row > 0) array.Append("\r\n");
                string tile = "0x" + rows[row][column].ToString("X", System.Globalization.CultureInfo.InvariantCulture);
                line.Append(tile);
                array.Append(tile.PadRight(5));
            }
        return (line.ToString(), rows.Count > 0 && rows[0].Count > 1 ? "{\r\n" + array + "\r\n}" : "{" + array + "}");
    }
}

/// <summary>The flickering picture a gani's own script shows: a part of a sheet beside the object, a random column and the next row each time.</summary>
public sealed record GaniFlicker(string Image, double X, double Y, int Columns, int Rows, int Width, int Height, double Seconds)
{
    /// <summary>The numbered sound the script plays: the name before the number, how many there are, and the seconds counted between plays.</summary>
    public (string Name, int Choices, double Every) Sound { get; init; } = ("", 0, 0);

    /// <summary>Reads the "showimg", "changeimgpart", counter and timeout lines, or nothing when the script has no such picture.</summary>
    public static GaniFlicker? Read(IEnumerable<string> lines)
    {
        string script = string.Join(' ', lines);
        System.Text.RegularExpressions.Match part = System.Text.RegularExpressions.Regex.Match(script, @"changeimgpart \s*(\d+),int\(random\(0,(\d+)\)\)\*(\d+),this\.cnt\*(\d+),(\d+),(\d+)"), rows = System.Text.RegularExpressions.Regex.Match(script, @"this\.cnt\+1\)%(\d+)");
        if (!part.Success || !rows.Success) return null;
        System.Text.RegularExpressions.Match shown = System.Text.RegularExpressions.Regex.Match(script, "showimg " + part.Groups[1].Value + @",([^,;]+),playerx([-+]\d*\.?\d+),playery([-+]\d*\.?\d+);"), pause = System.Text.RegularExpressions.Regex.Match(script, @"timeout = (\d*\.?\d+)");
        double Number(string text) => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        System.Text.RegularExpressions.Match sound = System.Text.RegularExpressions.Regex.Match(script, @"play ([^ ;#]+)#v\(int\(random\(0,(\d+)\)\)\)\.wav"), every = System.Text.RegularExpressions.Regex.Match(script, @"this\.soundc>=(\d*\.?\d+)");
        return shown.Success ? new(shown.Groups[1].Value, Number(shown.Groups[2].Value), Number(shown.Groups[3].Value), (int)Number(part.Groups[2].Value), (int)Number(rows.Groups[1].Value), (int)Number(part.Groups[5].Value), (int)Number(part.Groups[6].Value), pause.Success ? Number(pause.Groups[1].Value) : 0.2) { Sound = sound.Success && every.Success ? (sound.Groups[1].Value, (int)Number(sound.Groups[2].Value), Number(every.Groups[1].Value)) : ("", 0, 0) } : null;
    }
}

/// <summary>The movie a character carries beside itself: one picture and one text that move between key frames.</summary>
public sealed class GaniAttachment
{
    private readonly List<(int Frame, double X, double Y)> _picture = new(), _text = new();
    private readonly List<(int Frame, bool Shown)> _pictureShown = new(), _textShown = new();
    private readonly List<(int Frame, string File)> _sounds = new();
    private int _soundFrame = -1;
    private string _soundFile = "";

    public string Image { get; private set; } = "";
    public (int X, int Y, int Width, int Height) Source { get; private set; }
    public string Text { get; private set; } = "";
    public string Font { get; private set; } = "";
    public int Size { get; private set; }
    public int Colour { get; private set; }
    /// <summary>The text actor's bold, italic, underline, strikeout, shaded, centered and rightaligned values.</summary>
    public bool Bold { get; private set; }
    public bool Italic { get; private set; }
    public bool Underline { get; private set; }
    public bool Strikeout { get; private set; }
    public bool Shaded { get; private set; }
    public bool Centered { get; private set; }
    public bool RightAligned { get; private set; }
    /// <summary>The text actor's zoom value, one when not given.</summary>
    public double Zoom { get; private set; } = 1;
    /// <summary>The picture actor's zoom value, one when not given.</summary>
    public double PictureZoom { get; private set; } = 1;
    /// <summary>The actor's layer against its owner's: the layer value less one when it is 0 to 3, else 0 (original 0x570F4C-0x570F73).</summary>
    public int Layer { get; private set; }

    /// <summary>The layer at a frame, from the last key frame at or before it that gives one from 0 to 3, else the one read first.</summary>
    public int LayerAt(int frame) => WholeNumber.TryRead(LooksAt(frame).GetValueOrDefault("layer"), out int level) && level is >= 0 and <= 3 ? _layerNow = level - 1 : _layerNow;
    private int _layerNow;
    /// <summary>Whether this is a CHAR actor, a character the gani shows beside its owner.</summary>
    public bool IsCharacter { get; private set; }
    /// <summary>A CHAR actor's values as last given by a key frame: ani, head, body, sword, shield, horse, chat and dir (original 0x5710C6-0x5713B7).</summary>
    public Dictionary<string, string> CharacterLooks { get; } = new();
    private readonly List<(int Frame, string Name, string Value)> _looks = new();
    private readonly List<(int Frame, string Image, (int X, int Y, int Width, int Height) Source)> _pieces = new();

    /// <summary>The picture actor's sprite at a frame: the one of the last key frame at or before it that names one, else the first given.</summary>
    public (string Image, (int X, int Y, int Width, int Height) Source) PieceAt(int frame) => _pieces.LastOrDefault(piece => piece.Frame <= frame % Frames) is { Image: not null } found ? _pieceNow = (found.Image, found.Source) : _pieceNow;
    private (string Image, (int X, int Y, int Width, int Height) Source) _pieceNow = ("", default);

    /// <summary>A text actor's text at a frame: the one of the last key frame at or before it that names one, else the last one taken, none at first (original 0x5717D4).</summary>
    public string WordsAt(int frame) => LooksAt(frame).TryGetValue("text", out string? words) ? _wordsNow = words : _wordsNow;
    private string _wordsNow = "";

    /// <summary>A CHAR actor's values at a frame: for each name the value of the last key frame at or before it that gives one.</summary>
    public Dictionary<string, string> LooksAt(int frame)
    {
        Dictionary<string, string> looks = new();
        foreach ((int at, string name, string value) in _looks) if (at <= frame % Frames) looks[name] = value;
        foreach ((string name, string value) in _kept) looks.TryAdd(name, value);
        _kept = looks.Where(pair => pair.Key != "chat").ToDictionary(pair => pair.Key, pair => pair.Value);
        return looks;
    }
    private Dictionary<string, string> _kept = new();
    public int Frames { get; private set; } = 1;

    /// <summary>Reads the sprite, the frame count, the key frames of the sprite and text actors and the sound actors; nothing when none is there.</summary>
    /// <summary>Each actor of the gani read on its own with the lines outside the actors (original 0x570CAC runs every actor of the list).</summary>
    public static List<GaniAttachment> ReadAll(IEnumerable<string> lines)
    {
        List<string> shared = new(), actor = new();
        List<GaniAttachment> found = new();
        bool inside = false;
        foreach (string line in lines)
        {
            string word = line.TrimStart().Split(' ', '\t')[0];
            if (word == "ACTOR") (inside, actor) = (true, new() { line });
            else if (word == "ACTOREND" && inside) { inside = false; if (Read(shared.Concat(actor)) is { } read) found.Add(read); }
            else (inside ? actor : shared).Add(line);
        }
        return found;
    }

    public static GaniAttachment? Read(IEnumerable<string> lines)
    {
        GaniAttachment movie = new();
        Dictionary<int, (string, int, int, int, int)> sprites = new();
        List<(int, double, double)>? keys = null;
        List<(int, bool)>? shown = null;
        bool sound = false;
        foreach (string line in lines)
        {
            string[] words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            if (words[0] == "SPRITE" && words.Length >= 7) sprites[int.Parse(words[1])] = (words[2], int.Parse(words[3]), int.Parse(words[4]), int.Parse(words[5]), int.Parse(words[6]));
            else if (words[0] == "FRAMES") movie.Frames = Math.Max(1, int.Parse(words[1]));
            else if (words[0] == "ACTOR" && words.Length > 1 && words[1] == "CHAR") (keys, shown, sound, movie.IsCharacter) = (movie._picture, movie._pictureShown, false, true);
            else if (words[0] == "ACTOR") (keys, shown, sound) = words[1] == "SOUND" ? (new List<(int, double, double)>(), null, true) : words[1] == "TEXT" ? (movie._text, movie._textShown, false) : (movie._picture, movie._pictureShown, false);
            else if (words[0] == "FRAME" && keys is not null && words.Length >= 3)
            {
                Dictionary<string, string> values = line.TrimStart()[(line.TrimStart().IndexOf(words[1], 5, StringComparison.Ordinal) + words[1].Length)..].Trim().Split(',').Select(pair => pair.Split('=', 2)).Where(pair => pair.Length == 2).ToDictionary(pair => pair[0], pair => pair[1]);
                double Number(string name) => values.TryGetValue(name, out string? text) && WholeNumber.TryRead(text, out int whole) ? whole : 0;
                double Decimal(string name) => values.TryGetValue(name, out string? text) && double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) ? value : 0;
                if (sound && keys.Count == 0) movie._soundFrame = int.Parse(words[1]);
                if (sound && values.TryGetValue("file", out string? played)) movie._sounds.Add((int.Parse(words[1]), played.Trim()));
                if (sound || values.ContainsKey("dx")) keys.Add((int.Parse(words[1]), Number("dx"), Number("dy")));
                if (values.TryGetValue("visible", out string? visible)) shown?.Add((int.Parse(words[1]), visible.ToLowerInvariant() == "true"));
                if (!movie.IsCharacter && values.TryGetValue("sprite #", out string? chosen) && int.TryParse(chosen.Trim(), out int number) && sprites.TryGetValue(number, out (string, int, int, int, int) piece)) movie._pieces.Add((int.Parse(words[1]), piece.Item1, (piece.Item2, piece.Item3, piece.Item4, piece.Item5)));
                if (values.TryGetValue("sprite #", out string? sprite) && sprites.TryGetValue(int.Parse(sprite), out (string, int, int, int, int) found)) (movie.Image, movie.Source) = (found.Item1, (found.Item2, found.Item3, found.Item4, found.Item5));
                if (!movie.IsCharacter) foreach (string name in new[] { "text", "color", "font", "zoom", "layer", "bold", "italic", "underline", "strikeout", "shaded", "centered", "rightaligned", "wordwrap" }) if (values.TryGetValue(name, out string? said)) movie._looks.Add((int.Parse(words[1]), name, said.Trim()));
                if (values.TryGetValue("text", out string? words2)) (movie.Text, movie.Font, movie.Size, movie.Colour) = (words2, values.GetValueOrDefault("font", ""), 24, Convert.ToInt32(values.GetValueOrDefault("color", "FFFFFF"), 16));
                if (values.ContainsKey("text")) (movie.Bold, movie.Italic, movie.Underline, movie.Strikeout, movie.Shaded, movie.Centered, movie.RightAligned) = (Flag(values, "bold"), Flag(values, "italic"), Flag(values, "underline"), Flag(values, "strikeout"), Flag(values, "shaded"), Flag(values, "centered"), Flag(values, "rightaligned"));
                if (values.TryGetValue("layer", out string? layer) && int.TryParse(layer.Trim(), out int level) && level is >= 0 and <= 3) movie.Layer = level - 1;
                if (movie.IsCharacter) foreach (string name in new[] { "ani", "head", "body", "sword", "shield", "horse", "chat", "dir", "playerlook", "layer" }.Concat(values.Keys.Where(key => System.Text.RegularExpressions.Regex.IsMatch(key, "^(attr|param)[0-9]+$")))) if (values.TryGetValue(name, out string? look)) { movie.CharacterLooks[name] = look.Trim(); movie._looks.Add((int.Parse(words[1]), name, look.Trim())); }
                if (values.ContainsKey("text") && values.ContainsKey("zoom")) movie.Zoom = Decimal("zoom");
                if (!sound && keys == movie._picture && values.ContainsKey("zoom")) movie.PictureZoom = Decimal("zoom");
            }
        }
        return movie.Text.Length > 0 || movie.Image.Length > 0 || movie._sounds.Count > 0 || movie.IsCharacter ? movie : null;
    }

    /// <summary>Where the picture is at a frame, between the key frames around it.</summary>
    public (double X, double Y) PictureAt(int frame) => At(_picture, frame % Frames);

    /// <summary>Where the text is at a frame.</summary>
    public (double X, double Y) TextAt(int frame) => At(_text, frame % Frames);

    /// <summary>Whether the picture shows at a frame: the visible value of the last key frame at or before it that names one, hidden when none does (original 0x571020-0x571063).</summary>
    public bool PictureShown(int frame) => Shown(_pictureShown, frame % Frames);

    /// <summary>Whether the text shows at a frame, the same way.</summary>
    public bool TextShown(int frame) => Shown(_textShown, frame % Frames);

    private static bool Flag(Dictionary<string, string> values, string name) => values.TryGetValue(name, out string? text) && text.ToLowerInvariant() == "true";

    /// <summary>The sound a sound actor plays at a frame: on its first key frame only, the file the latest earlier key named, so none on the first time through (original 0x570F90 to 0x571019, file kept at 0x5717A5).</summary>
    public IEnumerable<string> SoundsAt(int frame)
    {
        string played = frame % Frames == _soundFrame ? _soundFile : "";
        if (_sounds.LastOrDefault(sound => sound.Frame <= frame % Frames) is { File: not null } named) _soundFile = named.File;
        return played.Length > 0 ? new[] { played } : Array.Empty<string>();
    }

    private static bool Shown(List<(int Frame, bool Shown)> keys, int frame) => keys.LastOrDefault(key => key.Frame <= frame).Shown;

    private static (double, double) At(List<(int Frame, double X, double Y)> keys, int frame)
    {
        if (keys.Count == 0) return default;
        int next = keys.FindIndex(key => key.Frame > frame);
        if (next <= 0) return next < 0 ? (keys[^1].X, keys[^1].Y) : default;
        (int Frame, double X, double Y) from = keys[next - 1], to = keys[next];
        return (from.X + Coordinates.Floor((frame - from.Frame) * (to.X - from.X) / (to.Frame - from.Frame)), from.Y + Coordinates.Floor((frame - from.Frame) * (to.Y - from.Y) / (to.Frame - from.Frame)));
    }
}

/// <summary>A stretch of rich text in one look; the size is in half points and the colour is 0xRRGGBB, or -1 for the reader's own.</summary>
public sealed record RichRun(string Text, string Font, int Size, bool Bold, bool Italic, bool Underline, int Color);

/// <summary>Reading a rich text file.</summary>
public static class RichText
{
    private static readonly HashSet<string> Hidden = new() { "fonttbl", "colortbl", "stylesheet", "info", "pict", "listtable", "listoverridetable", "rsidtbl", "themedata", "datastore", "latentstyles", "header", "footer" };
    private static readonly Dictionary<string, string> Symbols = new() { ["par"] = "\n", ["line"] = "\n", ["tab"] = "\t", ["lquote"] = "\u2018", ["rquote"] = "\u2019", ["ldblquote"] = "\u201C", ["rdblquote"] = "\u201D", ["bullet"] = "\u2022", ["endash"] = "\u2013", ["emdash"] = "\u2014" };
    private const string Tokens = @"\\'([0-9a-fA-F]{2})|\\([a-zA-Z]+)(-?\d+)? ?|\\([^a-zA-Z])|([{}])|[\r\n]+|([^\\{}\r\n]+)";

    public static string Plain(string rich) => string.Concat(Runs(rich).Select(run => run.Text));

    /// <summary>Groups that only describe the document are left out; breaks, tabs, escaped characters and each stretch's font, size, weight, slant, underline and colour are kept.</summary>
    public static IReadOnlyList<RichRun> Runs(string rich)
    {
        Dictionary<int, string> fonts = new();
        foreach (System.Text.RegularExpressions.Match font in System.Text.RegularExpressions.Regex.Matches(rich, @"\{\\f(\d+)(?:\\[a-z]+-?\d* ?|\{[^{}]*\})*([^\\{};]+);\}")) fonts.TryAdd(int.Parse(font.Groups[1].Value), font.Groups[2].Value.Trim());
        List<int> colors = new();
        System.Text.RegularExpressions.Match table = System.Text.RegularExpressions.Regex.Match(rich, @"\{\\colortbl([^{}]*)\}");
        if (table.Success)
            foreach (string entry in table.Groups[1].Value.Split(';'))
            {
                int Part(string name) => System.Text.RegularExpressions.Regex.Match(entry, @"\\" + name + @"(\d+)") is { Success: true } part ? int.Parse(part.Groups[1].Value) : 0;
                colors.Add(entry.Contains("\\red") ? Part("red") << 16 | Part("green") << 8 | Part("blue") : -1);
            }
        int standard = System.Text.RegularExpressions.Regex.Match(rich, @"\\deff(\d+)") is { Success: true } chosen ? int.Parse(chosen.Groups[1].Value) : 0;
        RichRun plain = new("", fonts.GetValueOrDefault(standard, ""), 24, false, false, false, -1), look = plain;
        List<RichRun> runs = new();
        System.Text.StringBuilder words = new();
        Stack<(bool Hidden, RichRun Look)> outer = new();
        bool hidden = false;
        void Flush()
        {
            if (words.Length > 0) runs.Add(look with { Text = words.ToString() });
            words.Clear();
        }
        void Set(RichRun next)
        {
            if (next != look) Flush();
            look = next;
        }
        foreach (System.Text.RegularExpressions.Match part in System.Text.RegularExpressions.Regex.Matches(rich, Tokens))
        {
            string word = part.Groups[2].Value, number = part.Groups[3].Value;
            if (part.Groups[5].Value == "{") outer.Push((hidden, look));
            else if (part.Groups[5].Value == "}" && outer.Count > 0)
            {
                (hidden, RichRun before) = outer.Pop();
                Set(before);
            }
            else if (part.Groups[4].Value == "*" || Hidden.Contains(word)) hidden = true;
            else if (hidden) continue;
            else if (part.Groups[1].Success) words.Append((char)Convert.ToInt32(part.Groups[1].Value, 16));
            else if (Symbols.TryGetValue(word, out string? symbol)) words.Append(symbol);
            else if (part.Groups[4].Value is "\\" or "{" or "}") words.Append(part.Groups[4].Value);
            else if (part.Groups[6].Success) words.Append(part.Groups[6].Value);
            else if (word == "plain") Set(plain);
            else if (word == "b") Set(look with { Bold = number != "0" });
            else if (word == "i") Set(look with { Italic = number != "0" });
            else if (word is "ul" or "ulnone") Set(look with { Underline = word == "ul" && number != "0" });
            else if (word == "fs" && int.TryParse(number, out int size)) Set(look with { Size = size });
            else if (word == "f" && int.TryParse(number, out int face)) Set(look with { Font = fonts.GetValueOrDefault(face, plain.Font) });
            else if (word == "cf" && int.TryParse(number, out int color)) Set(look with { Color = color >= 0 && color < colors.Count ? colors[color] : -1 });
        }
        Flush();
        return runs;
    }
}

/// <summary>A predefined NPC: what it says of itself and the values to fill in.</summary>
public sealed record PredefinedNpc(string Comment, IReadOnlyList<(string Name, string Value)> Values)
{
    /// <summary>The template's script with each value written where its name stands as a word (original 0x54FD38).</summary>
    public static string Fill(string script, IEnumerable<(string Name, string Value)> values) => values.Aggregate(script, (text, value) => Alpaxis.Forge.Engine.Script.ScriptScan.ReplaceWord(text, value.Name, value.Value));

    /// <summary>The picture a script's first "setimg" names, or nothing.</summary>
    public static string Image(string script) => System.Text.RegularExpressions.Regex.Match(script, @"setimg\s+([^;]+);").Groups[1].Value.Trim();

    /// <summary>Reads the "//#COMMENTS" and "//#EDIT name value" lines of a template.</summary>
    public static PredefinedNpc Read(IEnumerable<string> lines)
    {
        List<string> comments = new();
        List<(string, string)> values = new();
        foreach (string line in lines)
            if (line.StartsWith("//#COMMENTS ", StringComparison.Ordinal)) comments.Add(line[12..].Trim());
            else if (line.StartsWith("//#EDIT ", StringComparison.Ordinal) && line[8..].Trim().Split(' ', 2) is var parts && parts[0].Length > 0) values.Add((parts[0], parts.Length > 1 ? parts[1].Trim() : ""));
        return new PredefinedNpc(string.Join(" ", comments), values);
    }
}

/// <summary>Where each baddy's picture and the chest lie in opps.png, and the point of it set one tile past the object's place (table at 0x58EA60, drawing at 0x512E10).</summary>
public static class OpponentPictures
{
    /// <summary>The ten baddies: place, size and anchor.</summary>
    public static readonly IReadOnlyList<(int X, int Y, int Width, int Height, int AnchorX, int AnchorY)> Baddies = new[]
    {
        (0, 0, 44, 66, 22, 30), (44, 0, 44, 66, 22, 30), (88, 0, 44, 64, 22, 32), (132, 0, 44, 50, 22, 30), (0, 66, 52, 58, 36, 34),
        (52, 66, 24, 26, 12, 10), (52, 92, 32, 34, 16, 18), (84, 64, 44, 66, 22, 30), (132, 50, 44, 65, 22, 30), (132, 115, 44, 56, 22, 30),
    };

    /// <summary>Whether placing a baddy of the kind opens its dialog (original 0x51B1BE).</summary>
    public static bool Speaks(int kind) => kind is < 4 or >= 7;

    /// <summary>Whether the point is on the chest's part of the picture (original 0x517D34).</summary>
    public static bool Chest(double x, double y) => y >= 0xAF && x >= 0x58;

    /// <summary>The character figure beside the new NPC's outline (original 0x517D34).</summary>
    public static bool Character(double x, double y) => y >= 0xAF && x >= 0x2D && x < 0x58;

    /// <summary>Whether the point is on the new object's part of the picture (original 0x517D34).</summary>
    public static bool NewNpc(double x, double y) => y >= 0xAF && x < 0x2D;

    /// <summary>The names the editor gives the ten baddies.</summary>
    public static readonly IReadOnlyList<string> Names = new[] { "Gray Soldier", "Blue Soldier", "Red Soldier", "Shooting Soldier", "Swamp Soldier", "Frog", "Spider", "Golden Warrior", "Lizardon", "Dragon" };

    /// <summary>The baddy whose picture holds the point, or minus one.</summary>
    public static int At(double x, double y)
    {
        for (int kind = 0; kind < Baddies.Count; kind++)
            if (x >= Baddies[kind].X && x < Baddies[kind].X + Baddies[kind].Width && y >= Baddies[kind].Y && y < Baddies[kind].Y + Baddies[kind].Height) return kind;
        return -1;
    }
}

/// <summary>What a level file holds.</summary>
public sealed class NwLevel
{
    public ushort[] Tiles { get; } = new ushort[Board.Size * Board.Size];
    public double[]? Heights { get; set; }
    public List<NwLink> Links { get; } = new();
    public List<NwSign> Signs { get; } = new();
    public List<NwChest> Chests { get; } = new();
    public List<NwNpc> Npcs { get; } = new();
    public List<NwBaddy> Baddies { get; } = new();

    /// <summary>Makes this level hold what the other one holds.</summary>
    public void Take(NwLevel other)
    {
        Array.Copy(other.Tiles, Tiles, Tiles.Length);
        Heights = other.Heights;
        Links.Clear();
        Links.AddRange(other.Links);
        Signs.Clear();
        Signs.AddRange(other.Signs);
        Chests.Clear();
        Chests.AddRange(other.Chests);
        Npcs.Clear();
        Npcs.AddRange(other.Npcs);
        Baddies.Clear();
        Baddies.AddRange(other.Baddies);
    }
}

/// <summary>Reading the text level format.</summary>
public static class NwLevelReader
{
    private const string Magic = "GLEVNW01", Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    private const int HeightSide = 9;
    private static readonly string[] BaddyNames = { "graysoldier", "bluesoldier", "redsoldier", "shootingsoldier", "swampsoldier", "frog", "octopus", "goldenwarrior", "lizardon", "dragon" };

    /// <summary>Reads a level, skipping lines it cannot use; null when the text does not start with the format's mark (original 0x57B060, 0x57BD18).</summary>
    public static NwLevel? Read(TextReader reader)
    {
        if (reader.ReadLine() is not { } first || !first.StartsWith(Magic, StringComparison.Ordinal)) return null;
        NwLevel level = new();
        while (reader.ReadLine() is { } line)
        {
            List<string> words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (words.Count == 0) continue;
            string kind = words[0];
            words.RemoveAt(0);
            if (kind == "BOARD") Tiles(level, words);
            else if (kind == "LINK") Link(level, words);
            else if (kind == "SIGN") Sign(level, words, reader);
            else if (kind == "CHEST") Chest(level, words);
            else if (kind == "NPC") Npc(level, words, reader);
            else if (kind == "BADDY") Baddy(level, words, reader);
            else if (kind == "HEIGHTS") Heights(level, reader);
        }
        return level;
    }

    private static bool Whole(string text, out int value) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    private static bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static void Tiles(NwLevel level, List<string> words)
    {
        if (words.Count < 5 || !Whole(words[0], out int x) || !Whole(words[1], out int y) || !Whole(words[2], out int width)) return;
        string cells = words[4];
        if (x < 0 || x >= Board.Size || y < 0 || y >= Board.Size || width <= 0 || x + width > Board.Size || cells.Length < width * 2) return;
        for (int at = 0; at < width; at++)
        {
            int high = Alphabet.IndexOf(cells[at * 2]), low = Alphabet.IndexOf(cells[at * 2 + 1]);
            if (high < 0 || low < 0) return;
            level.Tiles[x + at + y * Board.Size] = (ushort)(high * 64 + low);
        }
    }

    internal static void Link(NwLevel level, List<string> words)
    {
        if (words.Count < 5) return;
        int[] area = new int[4];
        for (int at = 0; at < area.Length; at++) area[at] = Number(words[at + 1], out double value) ? (int)value : 0;
        string newX = words.Count > 5 ? words[5] : "-1", newY = words.Count > 6 ? words[6] : "-1";
        level.Links.Add(new NwLink(Path.GetFileName(words[0]), area[0], area[1], area[2], area[3], newX == "-1" ? "playerx" : newX, newY == "-1" ? "playery" : newY));
    }

    private static string Block(TextReader reader, string end)
    {
        StringBuilder text = new();
        while (reader.ReadLine() is { } line && line.ToUpperInvariant() != end) text.Append(line).Append('\n');
        return text.ToString().TrimEnd('\n');
    }

    private static void Sign(NwLevel level, List<string> words, TextReader reader)
    {
        bool placed = words.Count >= 2;
        int x = 0, y = 0;
        if (placed)
        {
            Whole(words[0], out x);
            Whole(words[1], out y);
        }
        string text = Block(reader, "SIGNEND");
        if (placed) level.Signs.Add(new NwSign(x, y, text));
    }

    private static void Chest(NwLevel level, List<string> words)
    {
        if (words.Count < 4) return;
        int[] values = new int[4];
        for (int at = 0; at < values.Length; at++) values[at] = Whole(words[at], out int value) ? value : at == 2 ? Math.Max(0, NwChest.Items.ToList().IndexOf(words[at].ToLowerInvariant())) : 0;
        level.Chests.Add(new NwChest(values[0], values[1], values[2], values[3]));
    }

    private static void Npc(NwLevel level, List<string> words, TextReader reader)
    {
        string script = Block(reader, "NPCEND");
        if (words.Count < 3) return;
        Number(words[1], out double x);
        Number(words[2], out double y);
        level.Npcs.Add(new NwNpc(words[0] == "-" ? "" : words[0], x, y, script));
    }

    private static void Baddy(NwLevel level, List<string> words, TextReader reader)
    {
        List<string> verses = new();
        while (reader.ReadLine() is { } line && line.ToUpperInvariant() != "BADDYEND")
            if (verses.Count < 3) verses.Add(line);
        if (words.Count < 3) return;
        Whole(words[0], out int x);
        Whole(words[1], out int y);
        if (!Whole(words[2], out int kind)) kind = 0;
        int named = Array.IndexOf(BaddyNames, words[2]);
        level.Baddies.Add(new NwBaddy(Math.Clamp(x, 0, 64), Math.Clamp(y, 0, 64), Math.Clamp(named >= 0 ? named : kind, 0, 9), verses));
    }

    private static void Heights(NwLevel level, TextReader reader)
    {
        level.Heights ??= new double[HeightSide * HeightSide];
        for (int row = 0; reader.ReadLine() is { } line && line.ToUpperInvariant() != "HEIGHTSEND"; row++)
        {
            if (row >= HeightSide) continue;
            string[] values = line.Split(',');
            for (int column = 0; column < Math.Min(HeightSide, values.Length); column++)
                if (Number(values[column].Trim(), out double value)) level.Heights[row * HeightSide + column] = value;
        }
    }
}

/// <summary>Writing the text level format that NwLevelReader reads.</summary>
public static class NwLevelWriter
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    private const int HeightSide = 9;

    /// <summary>The lines of the file (see Text).</summary>
    public static List<string> Lines(NwLevel level, IReadOnlyList<string> items, bool withChestsAndBaddies = true) => Text(level, items, withChestsAndBaddies).TrimEnd('\n').Split('\n').ToList();

    /// <summary>The whole file: the mark, the board rows that are not empty, the heights, the links, the signs, the chests and baddies unless left out, then the NPCs (original 0x57C888).</summary>
    public static string Text(NwLevel level, IReadOnlyList<string> items, bool withChestsAndBaddies = true)
    {
        StringBuilder text = new("GLEVNW01\n");
        for (int row = 0; row < Board.Size; row++)
        {
            StringBuilder cells = new();
            bool any = false;
            for (int column = 0; column < Board.Size; column++)
            {
                int tile = level.Tiles[row * Board.Size + column];
                cells.Append(Alphabet[tile / 64 % 64]).Append(Alphabet[tile % 64]);
                any |= tile != 0;
            }
            if (any) text.Append($"BOARD 0 {row} {Board.Size} 0 {cells}\n");
        }
        if (level.Heights is { Length: HeightSide * HeightSide } heights)
        {
            text.Append("HEIGHTS\n");
            for (int row = 0; row < HeightSide; row++) text.Append(string.Join(",", heights.Skip(row * HeightSide).Take(HeightSide).Select(ScriptNumber.Text))).Append('\n');
            text.Append("HEIGHTSEND\n");
        }
        foreach (NwLink link in level.Links) text.Append("LINK ").Append(link.ToLine()).Append('\n');
        foreach (NwSign sign in level.Signs) text.Append($"SIGN {sign.X} {sign.Y}\n{sign.Text.TrimEnd(' ', '\n', '\r')}\nSIGNEND\n");
        if (withChestsAndBaddies)
        {
            foreach (NwChest chest in level.Chests) text.Append("CHEST ").Append(chest.ToLine(items)).Append('\n');
            foreach (NwBaddy baddy in level.Baddies)
            {
                string[] verses = baddy.Verses.Concat(Enumerable.Repeat("", 3)).Take(3).ToArray();
                text.Append($"BADDY {baddy.X} {baddy.Y} {baddy.Kind}\n{verses[0]}\n{verses[1]}\n{verses[2]}\nBADDYEND\n");
            }
        }
        foreach (NwNpc npc in level.Npcs)
        {
            string image = ScriptScan.FileName(npc.Image);
            text.Append($"NPC {(image.Length == 0 ? "-" : image)} {ScriptNumber.Text(npc.X)} {ScriptNumber.Text(npc.Y)}\n{LineMarks.ToLines(npc.Script).TrimEnd(' ', '\n', '\r')}\nNPCEND\n");
        }
        return text.ToString();
    }
}

/// <summary>Reading the packed level formats "GR-V1.00" to "GR-V1.03" (.graal) and "Z3-V1.0x" (.zelda).</summary>
public static class PackedLevelReader
{
    private const string Family = "GR-V1.0", Older = "Z3-V1.0";
    private const int Header = 8, Bias = 32;

    /// <summary>Reads a level, or null when the bytes are not a packed level (original 0x57B060, 0x57B218).</summary>
    public static NwLevel? Read(byte[] data) => Read(data, out _);

    /// <summary>The same, also telling where the level ends in the bytes.</summary>
    public static NwLevel? Read(byte[] data, out int end)
    {
        string magic = Encoding.Latin1.GetString(data, 0, Math.Min(Header, data.Length));
        bool graal = magic.Length == Header && magic.StartsWith(Family, StringComparison.Ordinal) && magic[^1] is >= '0' and <= '3';
        end = 0;
        if (!graal && !(magic.Length == Header && magic.StartsWith(Older, StringComparison.Ordinal))) return null;
        int version = graal ? magic[^1] - '0' : -1, at = Header;
        NwLevel level = new();
        at = Tiles(level.Tiles, data, at, version >= 2 ? 13 : 12);
        while (Line(data, ref at) is { Length: > 0 } link && link != "#") NwLevelReader.Link(level, link.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList());
        Baddies(level, data, ref at);
        if (graal)
            while (Line(data, ref at) is { Length: > 0 } npc && npc != "#") Npc(level, npc);
        if (version >= 1)
            while (Line(data, ref at) is { Length: > 0 } chest && chest != "#")
                if (chest.Length >= 4) level.Chests.Add(new NwChest(chest[0] - Bias, chest[1] - Bias, chest[2] - Bias, chest[3] - Bias));
        while (Line(data, ref at) is { Length: >= 2 } sign) level.Signs.Add(new NwSign(sign[0] - Bias, sign[1] - Bias, SignText.ExpandKeys(SignText.Decode(sign[2..]))));
        end = Math.Min(at, data.Length);
        return level;
    }

    /// <summary>Unpacks the 4096 tiles from codes of the given width, low bits first; a set top bit announces a run of one tile or of an alternating pair, and the position after them is returned (original 0x573C2C).</summary>
    public static int Tiles(ushort[] tiles, byte[] data, int at, int width)
    {
        int held = 0, bits = 0, count = 1, first = -1, place = 0;
        bool pairs = false;
        while (place < tiles.Length)
        {
            while (bits < width)
            {
                held |= (at < data.Length ? data[at] : 0) << bits;
                at++;
                bits += 8;
            }
            int code = held & ((1 << width) - 1);
            held >>= width;
            bits -= width;
            if ((code & (1 << (width - 1))) != 0)
            {
                pairs |= (code & 0x100) != 0;
                count = code & 0xFF;
            }
            else if (count == 1) tiles[place++] = (ushort)code;
            else if (pairs && first < 0) first = code;
            else
            {
                for (; count > 0 && place < tiles.Length; count--)
                {
                    if (pairs)
                    {
                        tiles[place++] = (ushort)first;
                        if (place >= tiles.Length) break;
                    }
                    tiles[place++] = (ushort)code;
                }
                (count, first, pairs) = (1, -1, false);
            }
            if (at > data.Length + 4) break;
        }
        return Math.Min(at, data.Length);
    }

    private static string? Line(byte[] data, ref int at)
    {
        if (at >= data.Length) return null;
        int end = Array.IndexOf(data, (byte)'\n', at);
        if (end < 0) end = data.Length;
        string line = Encoding.Latin1.GetString(data, at, end - at).TrimEnd('\r');
        at = end + 1;
        return line;
    }

    private static void Baddies(NwLevel level, byte[] data, ref int at)
    {
        while (at < data.Length)
        {
            List<byte> line = new();
            while (at < data.Length)
            {
                byte next = data[at++];
                if (next == '\n' && line.Count >= 3) break;
                line.Add(next);
            }
            if (line.Count < 3 || line[0] > 127) return;
            string[] verses = Encoding.Latin1.GetString(line.Skip(3).ToArray()).Split('\\');
            level.Baddies.Add(new NwBaddy(line[0], line[1], line[2], verses.Take(3).ToList()));
        }
    }

    private static void Npc(NwLevel level, string line)
    {
        if (line.Length < 2) return;
        string rest = line[2..];
        int mark = rest.IndexOf('#');
        if (mark < 0) return;
        level.Npcs.Add(new NwNpc(rest[..mark] == "-" ? "" : rest[..mark], line[0] - Bias, line[1] - Bias, rest[(mark + 1)..].TrimEnd(' ', (char)0xA7, '\n', '\r')));
    }
}

/// <summary>Writing the packed level format "GR-V1.03" that PackedLevelReader reads (original 0x57B7E8).</summary>
public static class PackedLevelWriter
{
    private const int Bias = 32;

    /// <summary>The bytes of the file: the tiles, the links, the baddies, the NPCs, the chests and the signs, each part ended as the reader expects; chests and baddies can be left out.</summary>
    public static byte[] Write(NwLevel level, bool withChestsAndBaddies = true)
    {
        List<byte> bytes = new(Encoding.Latin1.GetBytes("GR-V1.03"));
        bytes.AddRange(PackedTiles.Write(level.Tiles));
        StringBuilder text = new();
        foreach (NwLink link in level.Links) text.Append(link.ToLine()).Append('\n');
        text.Append("#\n");
        bytes.AddRange(Encoding.Latin1.GetBytes(text.ToString()));
        if (withChestsAndBaddies)
            foreach (NwBaddy baddy in level.Baddies)
            {
                string[] verses = baddy.Verses.Concat(Enumerable.Repeat("", 3)).Take(3).ToArray();
                bytes.AddRange(new[] { (byte)baddy.X, (byte)baddy.Y, (byte)baddy.Kind });
                bytes.AddRange(Encoding.Latin1.GetBytes(baddy.Kind is >= 4 and < 7 ? "\\\\\n" : verses[0] + "\\" + verses[1] + "\\" + verses[2] + "\n"));
            }
        bytes.AddRange(new byte[] { 0xFF, 0xFF, 0xFF, 0x0A });
        foreach (NwNpc npc in level.Npcs)
        {
            bytes.AddRange(new[] { (byte)(Round(npc.X) + Bias), (byte)(Round(npc.Y) + Bias) });
            bytes.AddRange(Encoding.Latin1.GetBytes(ScriptScan.FileName(npc.Image) + "#" + LineMarks.FromLines(npc.Script) + "\n"));
        }
        bytes.AddRange(Encoding.Latin1.GetBytes("#\n"));
        if (withChestsAndBaddies)
            foreach (NwChest chest in level.Chests)
            {
                bytes.AddRange(new[] { (byte)(chest.X + Bias), (byte)(chest.Y + Bias), (byte)(chest.Item + Bias), (byte)(chest.Sign + Bias) });
                bytes.Add((byte)'\n');
            }
        bytes.AddRange(Encoding.Latin1.GetBytes("#\n"));
        foreach (NwSign sign in level.Signs)
        {
            bytes.AddRange(new[] { (byte)(sign.X + Bias), (byte)(sign.Y + Bias) });
            bytes.AddRange(Encoding.Latin1.GetBytes(SignText.Encode(sign.Text) + "\n"));
        }
        return bytes.ToArray();
    }

    /// <summary>The bytes to save under the file name: the text format for a name ending in ".nw", the packed format otherwise.</summary>
    public static byte[] Save(NwLevel level, string fileName, IReadOnlyList<string> items, bool withChestsAndBaddies = true) =>
        System.IO.Path.GetExtension(fileName).ToLowerInvariant() == ".nw" ? Encoding.Latin1.GetBytes(NwLevelWriter.Text(level, items, withChestsAndBaddies)) : Write(level, withChestsAndBaddies);

    private static int Round(double value) => (int)System.Math.Floor(value + 0.5);
}

/// <summary>Packing a level's tiles into thirteen bit codes.</summary>
public static class PackedTiles
{
    private const int Count = 4096, LastRunStart = 0xFFC, Longest = 0x40, Run = 0x1000, Pair = 0x1100, Width = 13;

    /// <summary>Writes runs of one tile or of an alternating pair as a count and the tiles, other tiles alone, low bits first (original 0x573A14).</summary>
    public static byte[] Write(IReadOnlyList<ushort> tiles)
    {
        List<int> codes = new();
        for (int at = 0; at < Count;)
        {
            int tile = tiles[at];
            if (at > LastRunStart)
            {
                codes.Add(tile & 0xFFF);
                at++;
            }
            else if (tiles[at + 1] == tile)
            {
                int length = 2;
                for (at += 2; length < Longest && at < Count && tiles[at] == tile; at++) length++;
                codes.Add(Run | length);
                codes.Add(tile & 0xFFF);
            }
            else if (tiles[at + 2] == tile && tiles[at + 3] == tiles[at + 1])
            {
                int other = tiles[at + 1], length = 2;
                for (at += 4; length < Longest && at < Count - 1 && tiles[at] == tile && tiles[at + 1] == other; at += 2) length++;
                codes.Add(Pair | length);
                codes.Add(tile & 0xFFF);
                codes.Add(other & 0xFFF);
            }
            else
            {
                codes.Add(tile & 0xFFF);
                at++;
            }
        }
        List<byte> packed = new();
        int held = 0, bits = 0;
        foreach (int code in codes)
        {
            held += (code & 0x1FFF) << bits;
            for (bits += Width; bits >= 8; bits -= 8, held >>= 8) packed.Add((byte)held);
        }
        if (bits > 0) packed.Add((byte)held);
        return packed.ToArray();
    }
}

/// <summary>Names, each with a number beside it, kept by position.</summary>
public sealed class PairedList
{
    private readonly List<(string Name, int Value)> items = new();

    public int Count => items.Count;

    /// <summary>Original 0x552FF0.</summary>
    public void Add(string name, int value) => items.Add((name, value));

    /// <summary>The number at a position, or zero outside (original 0x553080).</summary>
    public int Value(int at) => at >= 0 && at < items.Count ? items[at].Value : 0;

    /// <summary>The name at a position, or empty outside (original 0x5530A8).</summary>
    public string Name(int at) => at >= 0 && at < items.Count ? items[at].Name : "";

    /// <summary>Original 0x552F94.</summary>
    public void Clear() => items.Clear();
}

/// <summary>The character codes of signs in packed levels.</summary>
public static class SignText
{
    private const string Characters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!?-.,#>()#####\"####':/~&### <####;", Letters = "ABXYudlrhxyz4.";
    private static readonly int[] Codes = { 91, 92, 93, 94, 77, 78, 79, 80, 74, 75, 71, 72, 73, 87, 88, 67 }, Offsets = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 15 };
    private static readonly int[] Symbols = { 0x5B, 0x5C, 0x5D, 0x5E, 0x4D, 0x4E, 0x4F, 0x50, 0x4A, 0x47, 0x48, 0x49, 0x57, 0x43 }, Lengths = { 1, 1, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 2, 1 };

    /// <summary>Turns codes (each offset by 32) into text, symbol codes becoming "#" and a letter (original 0x574068).</summary>
    public static string Decode(string codes)
    {
        StringBuilder text = new();
        for (int at = 0; at < codes.Length; at++)
        {
            int code = codes[at] - 32;
            if (code < 0 || code >= Characters.Length) continue;
            if (Characters[code] != '#')
            {
                text.Append(Characters[code]);
                continue;
            }
            int symbol = Array.IndexOf(Symbols, code);
            text.Append('#');
            if (symbol < 0) continue;
            text.Append(Letters[symbol]);
            at += Lengths[symbol] - 1;
        }
        return text.ToString();
    }

    /// <summary>Turns text into codes, each offset by 32: a "#" and letter become the symbol's codes, other unknown characters turn into "#K(number)" first (original 0x573D84).</summary>
    public static string Encode(string text)
    {
        int end = text.Length;
        while (end >= 1 && text[end - 1] is ' ' or '\r' or '\n') end--;
        if (end >= 1) text = text[..end];
        StringBuilder made = new();
        for (int at = 1; at <= text.Length; at++)
        {
            char value = text[at - 1];
            if (value == '#')
            {
                if (++at > text.Length) break;
                value = text[at - 1];
                int symbol = Letters.IndexOf(value);
                if (symbol >= 0)
                    for (int part = 0; part < Lengths[symbol]; part++) made.Append((char)(Codes[Offsets[symbol] + part] + 32));
                else
                {
                    made.Append('v');
                    if (value == '#') made.Append('v');
                    else at--;
                }
            }
            else if (Characters.IndexOf(value) is var place and >= 0) made.Append((char)(place + 32));
            else
            {
                text = text[..(at - 1)] + "#K(" + (byte)value + ")" + text[at..];
                at--;
            }
        }
        return made.ToString();
    }

    /// <summary>Replaces each "#K(number)" with the character of that number, dropping one that is not a number (original 0x55EB1C).</summary>
    public static string ExpandKeys(string text)
    {
        for (int at = text.IndexOf("#K(", StringComparison.Ordinal); at >= 0; at = text.IndexOf("#K(", StringComparison.Ordinal))
        {
            int close = text.IndexOf(')', at);
            if (close < 0) break;
            string character = int.TryParse(text.AsSpan(at + 3, close - at - 3), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ? ((char)(byte)number).ToString() : "";
            text = text[..at] + character + text[(close + 1)..];
        }
        return text;
    }
}

/// <summary>A fixed run of slots holding either numbers or things.</summary>
public sealed class SlotList
{
    private readonly object?[] slots;

    /// <summary>Original 0x57446C.</summary>
    public SlotList(int length, bool numbers) => (slots, HoldsNumbers) = (new object?[length], numbers);

    public bool HoldsNumbers { get; }

    public int Length => slots.Length;

    /// <summary>The number in a slot, or -1 outside or when things are held (original 0x574500).</summary>
    public int Number(int at) => HoldsNumbers && at >= 0 && at < slots.Length ? slots[at] as int? ?? 0 : -1;

    /// <summary>The thing in a slot, or nothing outside or when numbers are held (original 0x574538).</summary>
    public object? Thing(int at) => !HoldsNumbers && at >= 0 && at < slots.Length ? slots[at] : null;

    public void Set(int at, object? value) => slots[at] = value;

    /// <summary>A list of rows, each a list of numbers: the number at a row and column is the first plus the row plus sixteen times the column (original 0x56BA74).</summary>
    public static SlotList Grid(int first, int rows, int columns)
    {
        SlotList grid = new(rows, false);
        for (int row = 0; row < rows; row++) grid.Set(row, new SlotList(columns, true));
        for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++) ((SlotList)grid.Thing(row)!).Set(column, first + row + column * 16);
        return grid;
    }
}

/// <summary>Listing the entries of a hash table by key.</summary>
public static class SortedEntries
{
    /// <summary>Walks every bucket chain and puts each entry before the first listed entry whose key is greater, or at the end when none is (original 0x56BF7C).</summary>
    public static List<T> Of<T>(IEnumerable<IEnumerable<T>> buckets, Func<T, string> key)
    {
        List<T> list = new();
        foreach (IEnumerable<T> chain in buckets)
            foreach (T entry in chain)
            {
                int at = list.FindIndex(listed => string.CompareOrdinal(key(listed), key(entry)) > 0);
                if (at < 0) list.Add(entry); else list.Insert(at, entry);
            }
        return list;
    }

    /// <summary>A string list of the table's entries, walking each bucket's chain: an entry with a first text is written as that text, an equals sign and its second text, else as its second text alone (original 0x56C62C).</summary>
    public static List<string> Lines<T>(IEnumerable<IEnumerable<T>> buckets, Func<T, string> first, Func<T, string> second)
    {
        List<string> lines = new();
        foreach (IEnumerable<T> chain in buckets)
            foreach (T entry in chain)
                lines.Add(first(entry).Length > 0 ? first(entry) + "=" + second(entry) : second(entry));
        return lines;
    }
}

/// <summary>A world map's heights: corner heights and seeds per level, with 9 by 9 samples where given.</summary>
public sealed class TerrainMap
{
    private const int Cells = 64, Side = Cells + 1, Samples = 9, Spacing = 8;
    private readonly Dictionary<string, (int Column, int Row, double[] Samples)> _levels = new(StringComparer.OrdinalIgnoreCase);
    private double[] _corners = Array.Empty<double>(), _across = Array.Empty<double>(), _down = Array.Empty<double>();
    private uint[] _seeds = Array.Empty<uint>();
    private double _height, _chaos;

    /// <summary>The name of the level at a column and row, or nothing.</summary>
    public string NameAt(int column, int row) => _levels.FirstOrDefault(level => level.Value.Column == column && level.Value.Row == row).Key ?? "";
    private uint _seed;

    public int Width { get; private set; }

    public int Rows { get; private set; }

    /// <summary>One level without hills, for a level that stands alone.</summary>
    public static TerrainMap Flat()
    {
        TerrainMap map = Read(new[] { "GRMAP001", "WIDTH 1", "HEIGHT 1", "HEIGHTMAP", "0,0,0,0", "HEIGHTMAPEND", "RANDOMSEEDS", "0", "RANDOMSEEDSEND" });
        map.Level = true;
        return map;
    }

    /// <summary>Whether this is a lone level, which has no heights to edit.</summary>
    public bool Level { get; private set; }

    /// <summary>Reads a "GRMAP001" map and lays out the lines between its levels (original 0x583224, 0x582248).</summary>
    public static TerrainMap Read(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0 || !lines[0].StartsWith("GRMAP001", StringComparison.Ordinal)) throw new InvalidDataException("Not a world map");
        TerrainMap map = new();
        for (int at = 1; at < lines.Count; at++)
        {
            string[] words = lines[at].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            if (words[0] == "WIDTH") map.Width = (int)Real(words[1]);
            else if (words[0] == "HEIGHT") map.Rows = (int)Real(words[1]);
            else if (words[0] == "GENSEED") map._seed = (uint)(long)Real(words[1]);
            else if (words[0] == "LEVHEIGHT") map._height = Real(words[1]);
            else if (words[0] == "LEVCHAOS") map._chaos = Real(words[1]);
            else if (words[0] == "HEIGHTMAP") map._corners = Block(lines, ref at, "HEIGHTMAPEND");
            else if (words[0] == "RANDOMSEEDS") map._seeds = Block(lines, ref at, "RANDOMSEEDSEND").Select(value => (uint)(long)value).ToArray();
            else if (words[0] == "HEIGHTS" && words.Length > 1)
            {
                double[] samples = Block(lines, ref at, "HEIGHTSEND");
                if (samples.Length == Samples * Samples && Place(words[1]) is { } place) map._levels[words[1]] = (place.Column, place.Row, samples);
            }
        }
        if (map.Width <= 0 || map.Rows <= 0 || map._corners.Length < (map.Width + 1) * (map.Rows + 1) || map._seeds.Length < map.Width * map.Rows) throw new InvalidDataException("Incomplete world map");
        map.Lines();
        return map;
    }

    /// <summary>Whether a spot of a level's 65 by 65 heights lies deep enough below the water level to swim in (original 0x580D24).</summary>
    public static bool Under(double[] heights, double x, double y, double water)
    {
        int column = (int)x, row = (int)y, corner = row * 65 + column;
        double left = (y - row) * (heights[corner + 65] - heights[corner]) + heights[corner], right = (y - row) * (heights[corner + 66] - heights[corner + 1]) + heights[corner + 1];
        return (x - column) * (right - left) + left <= water - 0.3;
    }

    /// <summary>The 65 by 65 corner heights of the level at a grid place: its edges, a seeded subdivision inside them, then the samples worked in (original 0x581A04).</summary>
    public double[] Heights(int column, int row)
    {
        double[] heights = new double[Side * Side];
        int stride = Width * Cells + 1;
        for (int at = 0; at < Side; at++)
        {
            heights[at] = _across[column * Cells + at + stride * row];
            heights[Cells * Side + at] = _across[column * Cells + at + stride * (row + 1)];
            heights[at * Side] = _down[(row * Cells + at) * (Width + 1) + column];
            heights[at * Side + Cells] = _down[(row * Cells + at) * (Width + 1) + column + 1];
        }
        Fill(new DelphiSequence(_seeds[row * Width + column]), heights, 0, 0, Cells, Cells, _height * _chaos);
        foreach ((int Column, int Row, double[] Samples) level in _levels.Values)
            if (level.Column == column && level.Row == row) Correct(heights, level.Samples);
        return heights;
    }

    private static (int Column, int Row)? Place(string name)
    {
        int dash = name.LastIndexOf('-'), mark = name.LastIndexOf('_'), dot = name.LastIndexOf('.');
        if (mark < 0 || dash <= mark + 1 || dot <= dash) return null;
        int column = 0;
        foreach (char letter in name[(mark + 1)..dash]) column = column * 26 + (char.ToLowerInvariant(letter) - 'a');
        return int.TryParse(name[(dash + 1)..dot], out int row) ? (column, row - 1) : null;
    }

    private static double Real(string text) => double.Parse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static double[] Block(IReadOnlyList<string> lines, ref int at, string end)
    {
        List<double> values = new();
        for (at++; at < lines.Count && lines[at].Trim() != end; at++) values.AddRange(lines[at].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Real));
        return values.ToArray();
    }

    private void Lines()
    {
        int stride = Width * Cells + 1;
        _across = new double[stride * (Rows + 1)];
        _down = new double[(Rows * Cells + 1) * (Width + 1)];
        for (int x = 0; x <= Width; x++)
            for (int y = 0; y <= Rows; y++) _across[x * Cells + stride * y] = _down[y * Cells * (Width + 1) + x] = _corners[(Width + 1) * y + x];
        DelphiSequence random = new(_seed);
        for (int x = 0; x <= Width; x++)
            for (int y = 0; y <= Rows; y++)
            {
                if (x < Width) Line(random, _across, stride, x * Cells, y, (x + 1) * Cells, y, _height);
                if (y < Rows) Line(random, _down, Width + 1, x, y * Cells, x, (y + 1) * Cells, _height);
            }
    }

    private void Line(DelphiSequence random, double[] values, int stride, int fromX, int fromY, int toX, int toY, double spread)
    {
        if (toX - fromX <= 1 && toY - fromY <= 1) return;
        int x = (fromX + toX) / 2, y = (fromY + toY) / 2;
        values[y * stride + x] = (random.Next() - 0.5) * 2 * spread + (values[fromY * stride + fromX] + values[toY * stride + toX]) / 2;
        Line(random, values, stride, fromX, fromY, x, y, spread * _chaos);
        Line(random, values, stride, x, y, toX, toY, spread * _chaos);
    }

    private void Fill(DelphiSequence random, double[] heights, int fromX, int fromY, int toX, int toY, double spread)
    {
        if (toX - fromX <= 1 && toY - fromY <= 1) return;
        int x = (fromX + toX) / 2, y = (fromY + toY) / 2;
        Line(random, heights, Side, fromX, y, toX, y, spread);
        Line(random, heights, Side, x, fromY, x, y, spread * _chaos);
        Line(random, heights, Side, x, y, x, toY, spread * _chaos);
        Fill(random, heights, fromX, fromY, x, y, spread * _chaos);
        Fill(random, heights, x, fromY, toX, y, spread * _chaos);
        Fill(random, heights, fromX, y, x, toY, spread * _chaos);
        Fill(random, heights, x, y, toX, toY, spread * _chaos);
    }

    private static void Correct(double[] heights, double[] samples)
    {
        for (int across = 0; across < Samples - 1; across++)
            for (int down = 0; down < Samples - 1; down++)
            {
                int left = across * Spacing, top = down * Spacing, right = across < Samples - 2 ? left + Spacing - 1 : Cells, bottom = down < Samples - 2 ? top + Spacing - 1 : Cells;
                double a = samples[down * Samples + across], b = samples[down * Samples + across + 1], c = samples[(down + 1) * Samples + across], d = samples[(down + 1) * Samples + across + 1];
                if (a == b && a == c && a == d)
                {
                    for (int y = top; y <= bottom; y++)
                        for (int x = left; x <= right; x++) heights[y * Side + x] = a;
                    continue;
                }
                a -= heights[top * Side + left];
                b -= heights[top * Side + left + Spacing];
                c -= heights[(top + Spacing) * Side + left];
                d -= heights[(top + Spacing) * Side + left + Spacing];
                for (int y = top; y <= bottom; y++)
                {
                    double from = (c - a) * (y - top) / Spacing + a, to = (d - b) * (y - top) / Spacing + b;
                    for (int x = left; x <= right; x++) heights[y * Side + x] += (to - from) * (x - left) / Spacing + from;
                }
            }
    }

    private sealed class DelphiSequence
    {
        private uint _seed;

        public DelphiSequence(uint seed) => _seed = seed;

        public double Next()
        {
            _seed = unchecked(_seed * 0x08088405 + 1);
            return _seed / 4294967296.0;
        }
    }
}

/// <summary>Values at a tile's corners: top left, top right, bottom left, bottom right.</summary>
public readonly record struct TileCorners(double TopLeft, double TopRight, double BottomLeft, double BottomRight)
{
    public double Sum => TopLeft + TopRight + BottomLeft + BottomRight;
}

/// <summary>Painting raised ground: textures picked by height, water by depth and light by slope.</summary>
public static class TerrainPaint
{
    private const int Tile = 16, Block = 256, HeightScale = 24 * 16, SlopeScale = 32 * 16, Water = 0;
    private static readonly double[] Bands = { 0, 3, 4, 5, 25, 55, 65 };
    private static readonly (int X, int Y)[] Edges = { (7, 8), (0, 0), (2, 0), (1, 0), (0, 2), (0, 1), (3, 0), (4, 2), (2, 2), (4, 0), (2, 1), (3, 2), (1, 2), (4, 1), (3, 1), (1, 1) };

    /// <summary>The sheet position for ground without a tile of its own: a transition where a band's height crosses the tile, else one of its plain or decorated tiles (original 0x582438).</summary>
    public static (int X, int Y) Pick(TileCorners heights, int column, int row)
    {
        int x = 0, y = 0;
        for (int band = Bands.Length - 1; band >= 0; band--)
        {
            double level = Bands[band];
            int mask = (heights.BottomRight >= level ? 1 : 0) | (heights.BottomLeft >= level ? 2 : 0) | (heights.TopRight >= level ? 4 : 0) | (heights.TopLeft >= level ? 8 : 0);
            if (mask == 0) continue;
            if (mask < 15) return ((band >> 1) * Block + 128 + Edges[mask].X * Tile, (band & 1) * Block + Edges[mask].Y * Tile);
            (x, y) = ((band + 1 >> 1) * Block, (band + 1 & 1) * Block);
            break;
        }
        int variation = (int)Math.Floor((heights.Sum - Math.Floor(heights.Sum)) * 1000) & 0xFF;
        return variation < 63 ? (x + ((variation + 1) & 7) * Tile, y + ((variation + 1) >> 3) * Tile) : (x + (column & 3) * Tile, y + 64 + (row & 3) * Tile);
    }

    /// <summary>Shades a tile's pixels and stretches each column between its raised edges; pixels are 0xRRGGBB values and a zero source takes the ground's own texture (original 0x587AD8).</summary>
    public static void Draw(uint[] sheet, int sheetWidth, (int X, int Y) source, TileCorners heights, TileCorners slopes, int column, int row, uint[] target, int width, int left, int top)
    {
        if (source == (0, 0)) source = Pick(heights, column, row);
        int h00 = Fixed(heights.TopLeft, HeightScale), h10 = Fixed(heights.TopRight, HeightScale), h01 = Fixed(heights.BottomLeft, HeightScale), h11 = Fixed(heights.BottomRight, HeightScale);
        int s00 = Fixed(slopes.TopLeft, SlopeScale), s10 = Fixed(slopes.TopRight, SlopeScale), s01 = Fixed(slopes.BottomLeft, SlopeScale), s11 = Fixed(slopes.BottomRight, SlopeScale);
        bool wet = Math.Min(Math.Min(h00, h10), Math.Min(h01, h11)) < Water, sunk = Math.Max(Math.Max(h00, h10), Math.Max(h01, h11)) < Water;
        Span<uint> shaded = stackalloc uint[Tile * Tile];
        for (int line = 0; line < Tile; line++)
        {
            int near = h00 + ((h01 - h00) * line >> 4), far = h10 + ((h11 - h10) * line >> 4);
            int dim = s00 + ((s01 - s00) * line >> 4), faded = s10 + ((s11 - s10) * line >> 4);
            for (int step = 0; step < Tile; step++)
            {
                int height = near + ((far - near) * step >> 4);
                bool under = wet && height < Water;
                uint pixel = under && !sunk ? sheet[((source.Y & 0xFF) + 48 + line) * sheetWidth + (source.X & 0xFF) + step] : sheet[(source.Y + line) * sheetWidth + source.X + step];
                int red = (int)(pixel >> 16 & 0xFF), green = (int)(pixel >> 8 & 0xFF), blue = (int)(pixel & 0xFF);
                if (under)
                {
                    int depth = Water - height, tint = depth >= 0xC00 ? 0xC0 : depth >> 4 & 0xFF;
                    if (depth < 0x180) tint += (depth >> 1 & 0xFF) - 0xC0;
                    (red, green, blue) = (Math.Clamp(red - tint, 0, 255), Math.Clamp(green - tint, 0, 255), tint < -15 ? 255 : 0xF0 - tint & 0xFF);
                }
                else
                {
                    int shade = Math.Clamp(((dim + ((faded - dim) * step >> 4)) >> 4) + 32, 0, 63);
                    (red, green, blue) = (Math.Max(red - shade, 0), Math.Max(green - shade, 0), Math.Max(blue - shade, 0));
                }
                shaded[line * Tile + step] = (uint)(red << 16 | green << 8 | blue);
            }
        }
        int rows = target.Length / width;
        for (int step = 0; step < Tile; step++)
        {
            double upper = top - (heights.TopLeft + (heights.TopRight - heights.TopLeft) * step / Tile) * Tile;
            double lower = top + Tile - (heights.BottomLeft + (heights.BottomRight - heights.BottomLeft) * step / Tile) * Tile;
            int first = (int)Math.Floor(upper), end = (int)Math.Floor(lower);
            if (end <= first) continue;
            int advance = (int)Math.Floor(Tile / (lower - upper) * 256), at = first < 0 ? -first * advance : 0;
            for (int line = Math.Max(first, 0); line < Math.Min(end, rows); line++, at += advance) target[line * width + left + step] = shaded[Math.Min(at >> 8, Tile - 1) * Tile + step];
        }
    }

    private static int Fixed(double value, int scale) => (int)Math.Floor(value * scale);
}

/// <summary>The nested lists of tile numbers kept in "arrays.dat".</summary>
public static class TileArrays
{
    /// <summary>The next big-endian number (original 0x50AF2C).</summary>
    public static uint Number(Stream stream)
    {
        byte[] bytes = new byte[4];
        stream.ReadExactly(bytes);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    /// <summary>The next list: its kind in the upper half of the heading and its length in the lower, holding numbers or further lists; an unknown kind reads as nothing (original 0x50AF64).</summary>
    public static List<object>? Read(Stream stream)
    {
        uint heading = Number(stream);
        if (heading >> 16 > 1) return null;
        List<object> list = new();
        for (int at = 0; at < (int)(heading & 0xFFFF); at++) list.Add(heading >> 16 == 0 ? (int)Number(stream) : Read(stream)!);
        return list;
    }

    /// <summary>The flying pieces of putleaps: for each of the six kinds, the packed parts of each tick (list twenty of the file; the original's loader 0x50B0F4 reads it nineteenth after the first). Each part is a sprite number in the upper half, then a signed byte across and a signed byte down in eighths of a tile (original 0x575E48).</summary>
    public static IReadOnlyList<IReadOnlyList<IReadOnlyList<int>>> Leaps(Stream stream)
    {
        List<object>? list = null;
        for (int at = 0; at <= 19; at++) list = Read(stream);
        return list is null ? Array.Empty<IReadOnlyList<IReadOnlyList<int>>>() : list.Select(kind => (IReadOnlyList<IReadOnlyList<int>>)((List<object>)kind).Select(frame => (IReadOnlyList<int>)((List<object>)frame).Cast<int>().ToArray()).ToArray()).ToArray();
    }

    /// <summary>The first two lists of the file: the tiles a player walks over, and the steep ones.</summary>
    public static (IReadOnlyList<int> Open, IReadOnlyList<int> Steep) Walkable(Stream stream) => (Numbers(Read(stream)), Numbers(Read(stream)));

    private static IReadOnlyList<int> Numbers(List<object>? list) => list?.ConvertAll(item => item is int number ? number : throw new InvalidDataException("Expected numbers")) ?? new List<int>();
}

/// <summary>Marking the connected run of one tile, for filling.</summary>
public static class TileFill
{
    private const int Side = Board.Size;

    /// <summary>Marks every cell of the start's tile joined to it up, left, down or right (original 0x581650).</summary>
    public static void Mark(IReadOnlyList<ushort> tiles, bool[] marks, int column, int row)
    {
        int tile = tiles[row * Side + column];
        Stack<int> open = new();
        marks[row * Side + column] = true;
        open.Push(row * Side + column);
        while (open.Count > 0)
        {
            int at = open.Pop(), x = at % Side, y = at / Side;
            foreach (int next in new[] { y > 0 ? at - Side : -1, x > 0 ? at - 1 : -1, y < Side - 1 ? at + Side : -1, x < Side - 1 ? at + 1 : -1 })
            {
                if (next < 0 || marks[next] || tiles[next] != tile) continue;
                marks[next] = true;
                open.Push(next);
            }
        }
    }
}

/// <summary>The tile tests behind level collision; kinds carry the numbers the collision code passes.</summary>
public static class TileKinds
{
    /// <summary>Whether a tile is of the kind in the built-in tile ranges; other kinds never match.</summary>
    public static bool Matches(int kind, int tile) => kind switch
    {
        3 => tile is >= 0x140 and < 0x180,
        4 => tile is >= 0x180 and < 0x190,
        5 => tile is >= 0x190 and < 0x1A0,
        11 => tile is >= 0x40 and < 0x120,
        12 => tile is >= 0xC0 and < 0x120,
        20 => tile is >= 0x200 and < 0x300,
        21 => tile % 16 >= 8 && tile / 16 is >= 0x1E and < 0x20,
        _ => false,
    };

    /// <summary>The number a script's tiletype gives for a tile (original 0x4F29DC).</summary>
    public static int TypeOf(int tile)
    {
        if (MatchesAlternate(tile)) return Matches(20, tile) ? 20 : Matches(21, tile) ? 21 : 22;
        if (InMidBand(tile)) return 2;
        foreach (int kind in new[] { 3, 4, 5, 11, 12 }) if (Matches(kind, tile)) return kind;
        return Group(tile) is >= 0 and var group ? 6 + group : 0;
    }

    /// <summary>Whether a tile lies in the band from 0x120 up to 0x140 (original 0x5738F4).</summary>
    public static bool InMidBand(int tile) => tile is >= 0x120 and < 0x140;

    /// <summary>The further range test used for the other tile layout (0x57385C).</summary>
    public static bool MatchesAlternate(int tile)
    {
        int column = tile % 16, row = tile / 16;
        return tile == 0x20 || (column >= 2 && row is >= 0x1A and < 0x1C) || row is >= 0x1E and < 0x30 || row is >= 0x54 and < 0x60 || row is >= 0x74 and < 0x80
            || (row >= 0x80 && (row / 16 & 1) != 0);
    }

    /// <summary>How deep a tile stands, by its place in list seven of arrays.dat: 0 before the twelfth, 1 before the twentieth, 2 before the sixty-third, then 3; -1 outside it (original 0x580D8C).</summary>
    public static int Depth(IReadOnlyList<int> list, int tile)
    {
        int at = 0;
        while (at < list.Count && list[at] != tile) at++;
        return at == list.Count ? -1 : at >= 0x3F ? 3 : at >= 0x14 ? 2 : at >= 0xC ? 1 : 0;
    }

    /// <summary>The special group of a tile of the other layout, from 0 to 4, or -1 (original 0x573958).</summary>
    public static int Group(int tile)
    {
        int column = tile % 16, row = tile / 16;
        if (tile is >= 0x320 and < 0x340) return 1;
        if (tile is >= 0x340 and < 0x390) return 2;
        if (tile is >= 0x390 and < 0x3B0) return 3;
        if (tile is >= 0x3B0 and < 0x3E0) return 4;
        return column < 2 && row is >= 0x1A and < 0x1C || tile is >= 0x300 and < 0x320 ? 0 : -1;
    }

    /// <summary>Searches an ascending tile list (0x56BA04).</summary>
    public static bool Contains(IReadOnlyList<int> sorted, int tile)
    {
        if (sorted.Count == 0) return false;
        int low = 0, high = sorted.Count - 1;
        do
        {
            int middle = (int)((uint)(low + high) >> 1);
            if (sorted[middle] <= tile) low = middle;
            else high = middle;
            if (sorted[low] == tile) return true;
        }
        while (high - low - 1 > 0);
        return sorted[high] == tile;
    }
}

/// <summary>Giving the tiles of a freshly loaded board their varied looks, each use taking the next of four variants.</summary>
public static class TileVariants
{
    private static readonly int[] Replacements = { 16, 2101, 2102, 2103 };

    /// <summary>Varies the board unless the mode is 2 and returns the places of the tiles it changed. For tile kinds 1 and 2 a tile with a non-zero low part and a high part under four takes the next variant as its high part; for kind 0 a tile 16 takes the next of four replacements; other kinds change nothing (original 0x57CF04).</summary>
    public static List<int> Apply(ushort[] tiles, int mode, int kind)
    {
        List<int> changed = new();
        if (mode == 2) return changed;
        int variant = 0;
        for (int at = 0; at < tiles.Length; at++)
        {
            if (kind is 1 or 2)
            {
                int low = tiles[at] % 16, high = tiles[at] / 16;
                if (low < 1 || high >= 4) continue;
                tiles[at] = (ushort)((variant << 4) + low);
            }
            else if (kind == 0 && tiles[at] == 0x10) tiles[at] = (ushort)Replacements[variant];
            else continue;
            variant = (variant + 1) & 3;
            changed.Add(at);
        }
        return changed;
    }
}

/// <summary>Filling a block of a map's ground heights by blending four given values.</summary>
public static class TerrainBlend
{
    private const int Stride = 65;

    /// <summary>Fills the block from the start of the first axis, for the length of the first axis, and of the second axis; each spot's cell is found among the three by three of the map from its place plus sixty four divided by sixty four (toward zero), and a spot outside them or in a cell with no heights is left alone. Along the second axis the values run from the third to the first given at the one end (and from the fourth to the second at the other), and along the first axis from the first blend to the second; with no length the two ends are averaged (original 0x582824).</summary>
    public static void Fill(int startFirst, int startSecond, int lengthFirst, int lengthSecond, double a, double b, double c, double d, Func<int, int, double[]?> cellHeights)
    {
        for (int first = startFirst; first <= startFirst + lengthFirst; first++)
            for (int second = startSecond; second <= startSecond + lengthSecond; second++)
            {
                int column = (first + 0x40) / 64, row = (second + 0x40) / 64;
                if (column < 0 || column > 2 || row < 0 || row > 2) continue;
                if (cellHeights(column, row) is not { Length: > 0 } heights) continue;
                double near, far;
                if (lengthSecond > 0)
                {
                    near = (b - d) * (second - startSecond) / lengthSecond + d;
                    far = (a - c) * (second - startSecond) / lengthSecond + c;
                }
                else
                {
                    near = (d + b) / 2;
                    far = (c + a) / 2;
                }
                double value = lengthFirst > 0 ? (far - near) * (first - startFirst) / lengthFirst + near : (near + far) / 2;
                heights[second * Stride + first] = value;
            }
    }
}

/// <summary>The world map a level sits on: whether it is a picture map (field +0x90), its width in levels (+0x84), its text (+0xa0) and its level file names (+0x8c).</summary>
public class WorldMap
{
    public string Name { get; init; } = "";
    public bool Picture { get; init; }
    public int Width { get; init; }
    public string Text { get; init; } = "";
    public IList<string> Names { get; init; } = new List<string>();
    public int Height { get; init; }
}

/// <summary>Working out where a level lies in the world.</summary>
public static class WorldLocation
{
    /// <summary>The position of the level's corner in the world, for the current map (first) or the other map: its place in the map's list of names (or row times width plus column for a picture map), split by the width into a column and a row, each times sixty four plus the level's own offset; minus one and minus one when the level is not in the map; nothing when the level's flag for that map is set (original 0x5657F4).</summary>
    public static (int X, int Y)? Of(bool first, bool flagged, WorldMap? map, int otherWidth, IList<string> otherNames, string name, int column, int row, double offsetX, double offsetY)
    {
        if (flagged) return null;
        int index, width;
        if (first)
        {
            width = map?.Width ?? 0;
            index = map is null ? -1 : map.Picture ? map.Width * row + column : WireValues.IndexOfFile(map.Names, name);
        }
        else
        {
            width = otherWidth;
            index = map is { Picture: true } && map.Text.Length > 0 ? otherWidth * row + column : WireValues.IndexOfFile(otherNames, name);
        }
        if (index < 0) return (-1, -1);
        return (Coordinates.Floor(index % width * 64 + offsetX), Coordinates.Floor(index / width * 64 + offsetY));
    }
}

/// <summary>A level in the game's lists with the fields the start position code reads and writes: its file (+0x120), the name of the world it belongs to (+0xf4), the world it hangs under (+0xf8), where it starts (+0x160, +0x164) and whether it is outside the current world (+0x158).</summary>
public class PlacedLevel
{
    public string File = "";
    public string World = "";
    public object? Parent;
    public int StartX, StartY;
    public bool OutsideWorld;
    public (int Column, int Row)? Board;
    public int Column, Row;
}

/// <summary>The world the game is in: what a level's parent is compared with, its name (original 0x57DCB0) and the files it holds.</summary>
public class CurrentWorld
{
    public object Identity = new();
    public string Name = "";
    public IList<string> Names = new List<string>();
    public string Text = "";
}

/// <summary>Giving levels their start position when the game changes level.</summary>
public static class StartPositions
{
    /// <summary>Sets the current level's start to the pending position and marks it outside the world when it is neither under the current world nor named in it (everything is outside with no world), then does the same for each level of the list, which is outside unless its world name is the current one's or its file is named in it; place works out each one's own place in the world afterwards (original 0x5840DC).</summary>
    public static void Set(PlacedLevel? level, IEnumerable<PlacedLevel> others, int x, int y, CurrentWorld? world, Action<PlacedLevel> place)
    {
        if (level is null) return;
        level.StartX = x;
        level.StartY = y;
        level.OutsideWorld = world is null || (!ReferenceEquals(level.Parent, world.Identity) && WireValues.IndexOfFile(world.Names, level.File) < 0);
        place(level);
        foreach (PlacedLevel other in others)
        {
            other.StartX = x;
            other.StartY = y;
            other.OutsideWorld = world is null || (WireValues.FileName(world.Name) != other.World && WireValues.IndexOfFile(world.Names, other.File) < 0);
            place(other);
        }
    }
}

/// <summary>Placing a level in the map it belongs to.</summary>
public static class WorldAttach
{
    /// <summary>When the level has a board and the current map is a picture map that lists its file, the level takes the map's name, hangs under the map and gets its board's column and row; when that world is the one the connection is in, the board is also handed to the selection (and to the second slot unless the connection says otherwise) before the map is told; any other level loses its world and position (original 0x52DCDC).</summary>
    public static void Set(PlacedLevel level, WorldMap? map, object mapIdentity, string? connectedWorld, Func<bool> connectionBlocks, Action<(int Column, int Row)> selectBoard, Action<(int Column, int Row)> trackBoard, Action<WorldMap> mapChanged)
    {
        if (level.Board is { } board && map is { Picture: true } && map.Names.Any(name => string.Equals(name, WireValues.FileName(level.File), StringComparison.OrdinalIgnoreCase)))
        {
            level.World = map.Name;
            level.Parent = mapIdentity;
            level.Column = board.Column;
            level.Row = board.Row;
            if (connectedWorld is not null && WireValues.FileName(level.World) == connectedWorld)
            {
                selectBoard(board);
                if (!connectionBlocks()) trackBoard(board);
            }
            mapChanged(map);
        }
        else
        {
            level.World = "";
            level.Parent = null;
            level.Column = 0;
            level.Row = 0;
        }
    }
}

/// <summary>What changing the current world touches in the rest of the game.</summary>
public interface IWorldChange
{
    void Touch(CurrentWorld world);
    void Leave(CurrentWorld world);
    void RefreshLevels();
    void ReadText();
    void SetStarts();
    void Announce(string message);
}

/// <summary>Choosing the world a level file belongs to.</summary>
public static class WorldChoice
{
    private static bool Lists(CurrentWorld world, string name) => world.Names.Any(entry => string.Equals(entry, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Finds the world listing the file (the default world first, then the others in order, then the default world anyway) and makes it the current one when it is not already: the old one is left, every level refreshed, the world's text read when it has any, the start positions set and "Set map " plus the world's name announced; true when the world changed (original 0x584488).</summary>
    public static bool Select(string file, CurrentWorld? defaultWorld, IEnumerable<CurrentWorld> others, ref CurrentWorld? current, IWorldChange host)
    {
        string name = WireValues.FileName(file);
        CurrentWorld? found = defaultWorld is not null && Lists(defaultWorld, name) ? defaultWorld : others.FirstOrDefault(world => Lists(world, name));
        found ??= defaultWorld;
        if (found is null) return false;
        host.Touch(found);
        if (ReferenceEquals(found, current)) return false;
        if (current is not null) host.Leave(current);
        current = found;
        host.RefreshLevels();
        if (current.Text.Length > 0) host.ReadText();
        host.SetStarts();
        host.Announce("Set map " + WireValues.FileName(current.Name));
        return true;
    }
}

/// <summary>Where the picture of a level's marker is cut from: the world's own picture whole (Sheet is then the world's place in the list), or a cell of one of the shared sheets.</summary>
public readonly record struct LevelIconSource(bool OwnPicture, int Sheet, int X, int Y, int Width, int Height);

/// <summary>The marker picture of a level on a map.</summary>
public static class LevelIcon
{
    /// <summary>Nothing for a level number outside one to a thousand; the world's own sixteen by sixteen picture when the level has a world place from one up (or from zero when it is not flagged) that the list holds; otherwise the cell of the sheet found by dividing the number less one by a hundred and forty four (nothing past the last sheet): in small form a twelve pixel cell in rows of nine starting a hundred and ninety two across, else a sixteen pixel cell in rows of twelve (original 0x561944).</summary>
    public static LevelIconSource? Source(int number, int worldPlace, bool flagged, int worldCount, int sheetCount, bool small)
    {
        if (number < 1 || number > 1000) return null;
        if ((worldPlace >= 1 || !flagged) && worldPlace < worldCount) return new LevelIconSource(true, worldPlace, 0, 0, 16, 16);
        int index = number - 1, sheet = index / 144, cell = index % 144;
        if (sheet > sheetCount - 1) return null;
        return small ? new LevelIconSource(false, sheet, cell % 9 * 12 + 192, cell / 9 * 12, 12, 12) : new LevelIconSource(false, sheet, cell % 12 * 16, cell / 12 * 16, 16, 16);
    }
}

/// <summary>The tiles a paste replaced, kept so it can be undone: where it went, its size and the tiles that were there (the object made at 0x56A560).</summary>
public sealed class TilePasteRecord
{
    public object? Level;
    public int X, Y, Width, Height;
    public int[] Replaced = Array.Empty<int>();
}

/// <summary>Putting a block of tiles into the level being edited.</summary>
public static class TilePaste
{
    /// <summary>Pastes the block (a list of columns of tiles) at the place in the current level's tiles, keeping the tiles it covered, and returns that record, or nothing when there is no level to paste into; the level is the one given, else (when the paste is not direct) the selected one when it is not the current level, which makes the paste silent, else the current one. When something changed and the paste is not silent the changed area is told to the editor (as world coordinates: the level's corner less the current level's, times sixty four, plus the place), and the record is sent on when the connection holds a game and the paste is direct (original 0x5340C8).</summary>
    public static TilePasteRecord? Paste(object? level, bool direct, object? selected, object? current, IReadOnlyList<IReadOnlyList<int>> block, int x, int y, Func<object?, (int Column, int Row)> corner, (int Column, int Row) currentCorner, Func<int, int> tileAt, Action<int, int> setTile, Action<int, int, int, int> changed, Action<TilePasteRecord>? send)
    {
        bool loud = true;
        if (level is null)
        {
            if (!direct && selected is not null && !ReferenceEquals(selected, current))
            {
                level = selected;
                loud = false;
            }
            else if ((level = current) is null) return null;
        }
        int width = block.Count, height = block[0].Count;
        TilePasteRecord record = new() { Level = level, X = x, Y = y, Width = width, Height = height, Replaced = new int[width * height] };
        bool different = false;
        for (int column = 0; column < width; column++)
            for (int row = 0; row < height; row++)
            {
                int at = x + column + (y + row << 6), old = tileAt(at);
                if (old != block[column][row]) different = true;
                setTile(at, block[column][row]);
                record.Replaced[row * width + column] = old;
            }
        if (different && loud)
        {
            (int levelColumn, int levelRow) = corner(level);
            changed(x + (levelColumn - currentCorner.Column << 6), y + (levelRow - currentCorner.Row << 6), width, height);
            if (send is not null && direct) send(record);
        }
        return record;
    }
}

/// <summary>A thing made by a spawn: where it is, its height, its kind, the picture the kind gives it and who made it (the object made by 0x574C14).</summary>
public sealed class SpawnedThing
{
    public double X, Y, Height;
    public int Kind, Mode = 0xB, Picture;
    public object? Owner;
    public int State;
}

/// <summary>The pairs of tile blocks a spawn looks for and puts in their place.</summary>
public sealed record SpawnPatterns(IReadOnlyList<IReadOnlyList<IReadOnlyList<int>>> First, IReadOnlyList<IReadOnlyList<IReadOnlyList<int>>> FirstReplacement, IReadOnlyList<IReadOnlyList<IReadOnlyList<int>>> Second, IReadOnlyList<IReadOnlyList<IReadOnlyList<int>>> SecondReplacement);

/// <summary>Making a thing of a kind at a place in the level.</summary>
public static class ThingSpawn
{
    private static readonly (double X, double Y)[] Corners = { (0.5, 0.5), (1.5, 0.5), (0.5, 1.5), (1.5, 1.5) };

    private static IReadOnlyList<IReadOnlyList<int>> Square(int first) => new[] { new[] { first, first + 16 }, new[] { first + 1, first + 17 } };

    /// <summary>Whether the two by two block of tiles at the corner is the pattern.</summary>
    public static bool Matches(Func<int, int> tileAt, IReadOnlyList<IReadOnlyList<int>> pattern, int x0, int y0) => Block(tileAt, pattern, x0, y0);

    private static bool Block(Func<int, int> tileAt, IReadOnlyList<IReadOnlyList<int>> pattern, int x0, int y0)
    {
        for (int column = 0; column < 2; column++)
            for (int row = 0; row < 2; row++)
            {
                int x = x0 + column, y = y0 + row;
                if (x < 0 || x >= 64 || y < 0 || y >= 64 || tileAt(y << 6 | x) != pattern[column][row]) return false;
            }
        return true;
    }

    /// <summary>For the four spots a tile and a half from the place, the bomb found there is set off and, in the level being looked at, a block of tiles breaking in the game kinds one and two (a two by two block of the two rows of tiles sixteen apart from tile row 0x1A or 0x1B, not the fifth of their pairs, is swapped for the block two rows on and an effect of the kind its pair gives is made) or, in game kind zero, a block of the first set of patterns, then of the second, swapped for its replacement with an effect (kind three for the first of the second set, else two); then, when the level holds fewer than 0x400 things, the new thing is made with the picture its kind gives (original 0x57E2C0).</summary>
    public static SpawnedThing? Make(int kind, object? owner, double z, double y, double x, int gameKind, bool inView, SpawnPatterns patterns, IReadOnlyList<int> breakEffects, IReadOnlyList<int> pictures, int thingCount, Func<double, double, int> bombAt, Action<int> detonate, Func<int, int> tileAt, Action<IReadOnlyList<IReadOnlyList<int>>, int, int> paste, Action<int, int, int> effect)
    {
        foreach ((double dx, double dy) in Corners)
        {
            int bomb = bombAt(x + dx, y + dy);
            if (bomb >= 0) detonate(bomb);
            if (!inView) continue;
            int tx = Coordinates.Floor(x + dx), ty = Coordinates.Floor(y + dy);
            if (tx < 0 || tx >= 64 || ty < 0 || ty >= 64) continue;
            int tile = tileAt(ty << 6 | tx);
            if (gameKind is 1 or 2)
            {
                int low = tile % 16, high = tile >> 4, half = low / 2;
                if (high < 0x1A || high > 0x1B || half == 5) continue;
                int x0 = tx - (low & 1), y0 = ty - (high & 1);
                if (!Block(tileAt, Square(low & 14 | (high & ~1) << 4), x0, y0)) continue;
                paste(Square(low & 14 | ((high & ~1) + 2) << 4), x0, y0);
                effect(breakEffects[half], x0, y0);
            }
            else if (gameKind == 0)
            {
                for (int set = 0; set < 2; set++)
                    for (int column = 0; column < 2; column++)
                        for (int row = 0; row < 2; row++)
                            if (patterns.First[set][column][row] == tile && Block(tileAt, patterns.First[set], tx - column, ty - row))
                            {
                                paste(patterns.FirstReplacement[set], tx - column, ty - row);
                                effect(set, tx - column, ty - row);
                                row = 2;
                            }
                for (int set = 1; set < 4; set++)
                    for (int column = 0; column < 2; column++)
                        for (int row = 0; row < 2; row++)
                            if (patterns.Second[set][column][row] == tile && Block(tileAt, patterns.Second[set], tx - column, ty - row))
                            {
                                paste(patterns.SecondReplacement[set], tx - column, ty - row);
                                effect(set == 1 ? 3 : 2, tx - column, ty - row);
                                row = 2;
                            }
            }
        }
        if (thingCount >= 0x400) return null;
        return new SpawnedThing { X = x, Y = y, Height = y + z, Kind = kind, Picture = pictures[kind * 2], Owner = owner };
    }
}

/// <summary>A character breaking the block in front of them.</summary>
public static class FrontBreak
{
    private static readonly (double X, double Y)[] Reach = { (1.5, 0.0), (-0.5, 2.0), (1.5, 4.0), (3.5, 2.0) };

    /// <summary>The bush a ridden horse can eat ahead (the first cut pattern), with the place the horse takes to eat it (original 0x52FF24).</summary>
    public static (int X, int Y, double ToX, double ToY)? Bush(int facing, double x, double y, SpawnPatterns patterns, Func<int, int> tileAt)
    {
        int tx = Coordinates.Floor(Reach[facing].X + x), ty = Coordinates.Floor(Reach[facing].Y + y);
        if (tx < 0 || tx >= 64 || ty < 0 || ty >= 64) return null;
        for (int column = 0; column < 2; column++)
            for (int row = 0; row < 2; row++)
                if (ThingSpawn.Matches(tileAt, patterns.First[0], tx - column, ty - row))
                    return (tx - column, ty - row, tx - column + 1 - Reach[facing].X, ty - row + 1 - Reach[facing].Y);
        return null;
    }

    /// <summary>For a character in the level being looked at, the tile at the spot in front of them (by facing: up, left, down, right; offsets from the table at 0x591934) is looked up in the first set of patterns, and the first pattern whose two by two block is there whole is swapped for its replacement and an effect of the pattern's number is made at its corner; nothing more is looked at after one swap (original 0x52FCF8).</summary>
    public static (int Set, int X, int Y)? Break(bool inView, int facing, double x, double y, SpawnPatterns patterns, Func<int, int> tileAt, Action<IReadOnlyList<IReadOnlyList<int>>, int, int> paste, Action<int, int, int> effect)
    {
        if (!inView) return null;
        int tx = Coordinates.Floor(Reach[facing].X + x), ty = Coordinates.Floor(Reach[facing].Y + y);
        if (tx < 0 || tx >= 64 || ty < 0 || ty >= 64) return null;
        int tile = tileAt(ty << 6 | tx);
        for (int set = 0; set < 2; set++)
            for (int column = 0; column < 2; column++)
                for (int row = 0; row < 2; row++)
                    if (patterns.First[set][column][row] == tile && ThingSpawn.Matches(tileAt, patterns.First[set], tx - column, ty - row))
                    {
                        paste(patterns.FirstReplacement[set], tx - column, ty - row);
                        effect(set, tx - column, ty - row);
                        return (set, tx - column, ty - row);
                    }
        return null;
    }
}

/// <summary>Moving a player into the level of the map cell they stand on.</summary>
public static class WorldCellSwitch
{
    /// <summary>When the player has a level, a world map and a cell of it (column and row inside its width and height), and the file named at that cell is not the one the player is in: the place in that level is worked out (the player's place, with the level's corner added and the player's cell taken off, only when asked relative; else the place as it is), and then either only kept (the file name, and the two places) when asked to, or sent to the server when connected, or switched locally; true when a cell was found (original 0x5330C4).</summary>
    public static bool Switch(bool hasLevel, WorldMap? map, int column, int row, string currentFile, bool relative, bool keepOnly, bool connected, double x, double y, int levelColumn, int levelRow, Action<string, double, double> keep, Action<string, double, double> send, Action<string, double, double> local)
    {
        if (!hasLevel || map is null || column < 0 || column >= map.Width || row < 0 || row >= map.Height) return false;
        string file = map.Names[map.Width * row + column];
        if (file == currentFile) return false;
        if (relative)
        {
            x = x + (levelColumn << 6) - (column << 6);
            y = y + (levelRow << 6) - (row << 6);
        }
        if (keepOnly) keep(file, x, y);
        else if (connected) send(file, x, y);
        else local(file, x, y);
        return true;
    }
}

/// <summary>The levels around the one a player is in.</summary>
public static class NeighbourNames
{
    /// <summary>The nine names held column by column (the column to the left first, each from the row above to the row below), empty at first and, while there is a world map that may be used (a map only counts when its picture flag is set when the first condition holds, and when its second flag is set when that one holds) and the player's file is listed in it, the file at each of the eight cells around its place that lies inside the map; the middle one is the player's own file in lower case without folders; for each name found the level of that name is looked up, and the flag is set when one was (original 0x52C94C).</summary>
    public static (string[] Names, object?[] Levels, bool Found) Of(string ownFile, WorldMap? map, bool firstCondition, bool secondCondition, bool mapSecondFlag, Func<string, object?> levelNamed)
    {
        string[] names = new string[9];
        Array.Fill(names, "");
        object?[] levels = new object?[9];
        bool found = false;
        if (map is not null && (!firstCondition || map.Picture) && (!secondCondition || mapSecondFlag))
        {
            int index = WireValues.IndexOfFile(map.Names, ownFile);
            if (index >= 0)
            {
                int column = index % map.Width, row = index / map.Width;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int x = column + dx, y = row + dy;
                        if (x >= 0 && x < map.Width && y >= 0 && y < map.Height) names[(dx + 1) * 3 + dy + 1] = map.Names[map.Width * y + x];
                    }
            }
            for (int cell = 0; cell < 9; cell++)
                if (names[cell].Length > 0)
                {
                    levels[cell] = levelNamed(names[cell]);
                    found = true;
                }
        }
        names[4] = WireValues.FileName(ownFile);
        return (names, levels, found);
    }
}

/// <summary>Finding a level's file on disk.</summary>
public static class LocalFile
{
    /// <summary>With nothing for an empty name; the name without folders in lower case is the file itself when that exists (made a full path) or else the file the game's folder table gives for it when that exists; nothing otherwise (original 0x504954).</summary>
    public static string Find(string name, Func<string, bool> exists, Func<string, string> expand, Func<string, string> tableFile)
    {
        name = WireValues.FileName(name);
        if (name.Length == 0) return "";
        if (exists(name)) return expand(name);
        string found = tableFile(name);
        return found.Length > 0 && exists(found) ? found : "";
    }
}

/// <summary>Refreshing the levels held around a player's level.</summary>
public static class NeighbourRefresh
{
    /// <summary>The cells (nine, column by column) are first emptied, the levels already known by name put back (the second argument), then each still empty cell with a name is filled by making the level from its name (nothing when it cannot be); the levels that were held before and are not now are unloaded and have each of their things told to leave and each of their lists told to leave; those now held and not before have their things and lists told to come in (original 0x52D96C).</summary>
    public static void Run<T>(T?[] cells, IReadOnlyList<string> names, IReadOnlyList<T?> known, Func<string, T?> create, Action<T> unload, Action<T> leave, Action<T> enter) where T : class
    {
        List<T> before = cells.OfType<T>().ToList();
        for (int cell = 0; cell < 9; cell++) cells[cell] = known[cell];
        for (int cell = 0; cell < 9; cell++)
            if (cells[cell] is null && names[cell].Length > 0) cells[cell] = create(names[cell]);
        List<T> now = cells.OfType<T>().ToList();
        foreach (T level in before)
            if (!now.Contains(level))
            {
                unload(level);
                leave(level);
            }
        foreach (T level in now)
            if (!before.Contains(level)) enter(level);
    }
}

/// <summary>One tile set definition: the start of the level names it applies to, the picture it gives and the game kind.</summary>
public sealed record TilesetDefinition(string Pattern, string Picture, int Kind, int ThirdNumber = 0, int FourthNumber = 0);

/// <summary>Choosing a level's tile set.</summary>
public static class TilesetChoice
{
    /// <summary>The name in lower case without folders; the game kind is first made zero, then each definition whose kind is below three or five, and whose pattern starts the name (or is empty), and which is not kind two and has a longer pattern than any before, gives its picture and its kind; when the kind ends different from what it was, the default tile is 0x7FF for kind zero and zero otherwise; the picture of the longest match, or nothing (original 0x52D37C).</summary>
    public static string Pick(string name, IEnumerable<TilesetDefinition> definitions, ref int kind, int previousKind, out int? defaultTile)
    {
        name = WireValues.FileName(name);
        kind = 0;
        string picture = "";
        int best = -1;
        foreach (TilesetDefinition definition in definitions)
        {
            if (definition.Kind >= 3 && definition.Kind != 5) continue;
            if (!(name.StartsWith(definition.Pattern, StringComparison.Ordinal) || definition.Pattern.Length <= 0)) continue;
            if (definition.Pattern.Length > best && definition.Kind != 2)
            {
                picture = definition.Picture;
                best = definition.Picture.Length;
                kind = definition.Kind;
            }
        }
        defaultTile = kind == previousKind ? null : kind == 0 ? 0x7FF : 0;
        return picture;
    }
}

/// <summary>Telling the server which part of the board changed.</summary>
public static class BoardAreaChange
{
    /// <summary>The area (left, top, width, height) cut to the sixty four by sixty four board; nothing when it lies wholly outside it (original 0x5342CC, which also redraws the area through the toolkit).</summary>
    public static (int Left, int Top, int Width, int Height)? Clip(int left, int top, int width, int height)
    {
        if (width + left <= 0 || left >= 64 || height + top <= 0 || top >= 64) return null;
        if (left < 0)
        {
            width += left;
            left = 0;
        }
        if (width + left > 64) width = 64 - left;
        if (top < 0)
        {
            height += top;
            top = 0;
        }
        if (height + top > 64) height = 64 - top;
        return (left, top, width, height);
    }

    /// <summary>The tiles of the cut area, row after row, as the server is sent them.</summary>
    public static int[] Tiles((int Left, int Top, int Width, int Height) area, Func<int, int> tileAt)
    {
        int[] tiles = new int[area.Width * area.Height];
        for (int column = 0; column < area.Width; column++)
            for (int row = 0; row < area.Height; row++) tiles[row * area.Width + column] = tileAt(area.Left + column + (area.Top + row << 6));
        return tiles;
    }
}

/// <summary>The file that lists the tile set definitions.</summary>
public static class TilesetFile
{
    /// <summary>The name of the file: "tiledefs" plus the game's name plus ".txt"; when that is not found on disk, the game's folder plus "levels", "tiledefs" and the name, each part set apart by a backslash (original 0x52CDE8).</summary>
    public static string Name(string game, Func<string, string> find, string gameFolder)
    {
        string name = "tiledefs" + game + ".txt", found = find(name);
        return found.Length > 0 ? found : gameFolder + "levels" + (char)92 + "tiledefs" + (char)92 + name;
    }

    /// <summary>One line for each definition: its picture, pattern, kind and two more numbers, separated by commas (original 0x52CDE8).</summary>
    public static IEnumerable<string> Lines(IEnumerable<TilesetDefinition> definitions) =>
        definitions.Select(definition => string.Join(",", definition.Picture, definition.Pattern, definition.Kind, definition.ThirdNumber, definition.FourthNumber));
}

/// <summary>Opening a level from an entry of the recent list.</summary>
public static class EntryLoad
{
    /// <summary>Only in game kind two and with an entry: the file is the resolved path or else the entry's own text, and must exist; the place is each coordinate's expression of the entry, or the player's own place when the connection's marker text is set; the file is loaded; and unless the player is already being moved (the flag +0x330) the player is put at the place kept within a level (a remainder of sixty four), the view corner is recomputed and the game redrawn; the game's flag +0x480 is set and true returned (original 0x532F3C).</summary>
    public static bool Run(bool kindTwo, bool hasEntry, string resolved, string entryName, Func<string, bool> exists, double entryX, double entryY, bool markerSet, double playerX, double playerY, bool moving, Action<string> load, Action<double, double> setPlace, Action recompute, Action redraw, Action setFlag)
    {
        if (!kindTwo || !hasEntry) return false;
        string file = resolved.Length - 1 < 0 ? entryName : resolved;
        if (!exists(file)) return false;
        double x = markerSet ? playerX : entryX, y = markerSet ? playerY : entryY;
        load(file);
        if (!moving)
        {
            setPlace(Alpaxis.Forge.Engine.Script.ScriptMath.Modulo(x, 64.0), Alpaxis.Forge.Engine.Script.ScriptMath.Modulo(y, 64.0));
            recompute();
            redraw();
        }
        setFlag();
        return true;
    }
}

/// <summary>One tick of the things of a level.</summary>
public static class LevelTick
{
    /// <summary>With a local player: each thing of the level (its own list when it has one, else its sibling list) has its countdown (+0x2AC) lowered while above nothing and is then updated; and unless the level is flagged (+0x18), when the player's world is set and this level is a map level, or when no world is set, each thing of the level's other list is updated too (original 0x57F34C).</summary>
    public static void Run<T>(bool hasPlayer, IEnumerable<T> things, Func<T, int> countdown, Action<T, int> setCountdown, Action<T> update, bool flagged, bool worldSet, bool isMapLevel, IEnumerable<T> others)
    {
        if (!hasPlayer) return;
        foreach (T thing in things)
        {
            int left = countdown(thing);
            if (left > 0) setCountdown(thing, left - 1);
            update(thing);
        }
        if (flagged) return;
        if (!worldSet || isMapLevel)
            foreach (T thing in others) update(thing);
    }
}

/// <summary>Entering a level offline.</summary>
public static class OfflineEntry
{
    /// <summary>Nothing while connected or when the game is in the mode that blocks it; otherwise the player's level name and the four place numbers are kept, and a level already loaded under that name is entered; else the level file, when it reads, is entered (the name kept as the resolved path, or the file name when that is empty); else in game kind two a new level made of the bare header "GLEVNW01" is entered (original 0x52C7CC).</summary>
    public static void Run(bool connected, bool blocked, string name, Func<string, object?> loaded, Func<string, object?> readFile, Func<string, string> resolve, int gameKind, Action<string> keepName, Action<object?, object?> enter, Func<object> bareHeaderLevel)
    {
        if (connected || blocked) return;
        keepName(name);
        if (loaded(name) is { } existing)
        {
            enter(null, existing);
            return;
        }
        if (readFile(name) is { } stream)
        {
            string path = resolve(name);
            keepName(path.Length > 0 ? path : WireValues.FileName(name));
            enter(stream, null);
            return;
        }
        if (gameKind == 2) enter(bareHeaderLevel(), null);
    }
}

/// <summary>A player entering a level.</summary>
public static class LevelEntry
{
    private static readonly string[] Headers = { "Z3-V1.03", "Z3-V1.04", "GR-V1.00", "GR-V1.01", "GR-V1.02", "GR-V1.03", "GLEVNW01" };

    /// <summary>Whether the first eight characters of a level file are one of the headers the game reads (original 0x52E29C).</summary>
    public static bool KnownHeader(string header) => Headers.Contains(header, StringComparer.Ordinal);

    /// <summary>Does nothing without a level or stream, while connected or while the mode that blocks it is on; a stream with an unknown header only marks the player's load failed (flag +0x225) and sets a counter of forty; otherwise the player is reset, their things are taken off the old level, the level file name kept, the player's link cleared, and the level made (the given one, else a new one made from the stream after the tile set is reloaded in game kind two) and added to the game; the things are attached to it, the level change run with the old file name, the view and level list brought up to date (the part this does not do), and the player's after-load step run; finally a level whose file is one of the three listed names is given a block effect at thirty one by thirty one tiles (original 0x52E29C).</summary>
    public static bool Run(bool haveLevelOrStream, bool connected, bool blocked, string? header, Action markFailed, Action resetPlayer, Action detachThings, Action<string> keepOldName, Func<object?> givenLevel, Func<object> makeLevelFromStream, Action<object> addToGame, Action attachThings, Action levelChange, Action refreshView, Action afterLoad, IEnumerable<string> listedNames, string fileName, Action<double, double> blockEffect)
    {
        if (!haveLevelOrStream || connected || blocked) return false;
        if (header is not null && !KnownHeader(header))
        {
            markFailed();
            return false;
        }
        resetPlayer();
        detachThings();
        keepOldName(fileName);
        object level = givenLevel() ?? makeLevelFromStream();
        addToGame(level);
        attachThings();
        levelChange();
        refreshView();
        afterLoad();
        string own = WireValues.FileName(fileName);
        foreach (string name in listedNames)
            if (own == WireValues.FileName(name)) blockEffect(31.0, 31.0);
        return true;
    }
}

/// <summary>Following the player from the level they left into the one they entered.</summary>
public static class LevelShift
{
    /// <summary>Whether the game keeps its smooth view (the editor view, the map view or the flag at +0x439 set, and the view not locked).</summary>
    public static bool Smooth(bool editorView, bool mapView, bool flag439, bool locked) => (editorView || mapView || flag439) && !locked;

    /// <summary>Where the level the player left lies among the nine held around the new one (column by column), as the shift in pixels to add to everything kept in the old level's own coordinates: a column and a row less one, each times sixty four; nothing when it is not among them (original 0x52E29C, the part from 0x52E6D0 to 0x52E924).</summary>
    public static (int X, int Y)? Of<T>(IReadOnlyList<T?> cells, T previous) where T : class
    {
        for (int column = 0; column < 3; column++)
            for (int row = 0; row < 3; row++)
                if (ReferenceEquals(cells[column * 3 + row], previous)) return ((column - 1) << 6, (row - 1) << 6);
        return null;
    }
}

/// <summary>The steps of a player entering a level the server sent, each done by the game.</summary>
public sealed class ServerEntrySteps
{
    public Action<string> Log = _ => { };
    public Action ResetPlayer = () => { };
    public Func<double> Health = () => 1;
    public Action<double> SetHealth = _ => { };
    public Action FreeOldLevelLists = () => { };
    public Func<object?> LevelNamed = () => null;
    public Func<object> MakeLevel = () => new object();
    public Action<object> AddToGame = _ => { };
    public Action<object> InitLevel = _ => { };
    public Action<object> CopyFieldToPlayer = _ => { };
    public Action<object> MakeCurrent = _ => { };
    public Action<object> ClearLevelLists = _ => { };
    public Action<object> ForgetStrayThings = _ => { };
    public Action<object, byte[]> CopyTiles = (_, _) => { };
    public Action<object> AfterTiles = _ => { };
    public Action ResetMapMarkers = () => { };
    public Action<object, byte[]> ParseFromStream = (_, _) => { };
    public Action<object> ResetThings = _ => { };
    public Action<string, bool> LevelChange = (_, _) => { };
    public Action RefreshPlayers = () => { };
}

/// <summary>A player entering a level the server sent.</summary>
public static class ServerLevelEntry
{
    /// <summary>Says "Player enters level " plus the new file name; resets the player; gives them half a heart when they have none; keeps the old file name; frees the old level's lists; finds the level by name or makes it and adds it to the game; copies a field of it to the player; makes it the current one when it is the game's named one; with data from the server, clears the level's lists, forgets the things the player does not hold, copies its 8192 bytes of tiles, runs the after-tiles step and marks the map's origin unset, else reads the level from the stream; then resets the things, runs the level change with the old file name and refreshes every player (original 0x52F1C4).</summary>
    public static void Run(string newFile, string oldFile, byte[]? fromServer, byte[] stream, bool isGameNamed, ServerEntrySteps steps)
    {
        steps.Log("Player enters level " + newFile);
        steps.ResetPlayer();
        if (steps.Health() <= 0.0) steps.SetHealth(0.5);
        steps.FreeOldLevelLists();
        object level = steps.LevelNamed() ?? MakeAndInit(steps);
        steps.CopyFieldToPlayer(level);
        if (isGameNamed) steps.MakeCurrent(level);
        if (fromServer is not null)
        {
            steps.ClearLevelLists(level);
            steps.ForgetStrayThings(level);
            steps.CopyTiles(level, fromServer);
            steps.AfterTiles(level);
            steps.ResetMapMarkers();
        }
        else steps.ParseFromStream(level, stream);
        steps.ResetThings(level);
        steps.LevelChange(oldFile, fromServer is not null);
        steps.RefreshPlayers();
    }

    private static object MakeAndInit(ServerEntrySteps steps)
    {
        object made = steps.MakeLevel();
        steps.AddToGame(made);
        steps.InitLevel(made);
        return made;
    }
}

/// <summary>The steps of a player changing level, each done by the game.</summary>
public sealed class LevelChangeSteps
{
    public Func<(int Column, int Row)?> MapPosition = () => null;
    public Action<int, int> ShiftPendingPlace = (_, _) => { };
    public Func<bool> ChooseWorld = () => false;
    public Action ClearWorldList = () => { };
    public Action RefreshNeighbours = () => { };
    public Action DropCarrierIfStray = () => { };
    public Action AttachToWorld = () => { };
    public Action<bool> TellWorldChange = _ => { };
    public Action ResetFocus = () => { };
    public Action FollowPendingPlace = () => { };
    public Action PlaceAtPending = () => { };
    public Action RefreshView = () => { };
    public Action RefreshPlayerAndThings = () => { };
    public Action ResetPlayerState = () => { };
    public Action GameLevelRefresh = () => { };
    public Action AnnouncePresence = () => { };
    public Func<bool> ReloadTileset = () => false;
    public Action RestoreView = () => { };
    public Action SetFileFlags = () => { };
    public Func<string, int> IndexInWorld = _ => -1;
    public Func<string, int> IndexInOtherList = _ => -1;
    public Action SendFileMessage = () => { };
}

/// <summary>A player changing level.</summary>
public static class LevelChange
{
    /// <summary>Takes the old file name without folders; the player's place on the map, when it is on one, shifts the pending view corner by its column and row less one each way; the world is chosen again (clearing its list when it changed), the neighbours refreshed, a carrier that is a level thing is dropped, the player attached to the new world and the things of both told, the focus unset, the pending place followed or set, the view refreshed and the things refreshed, the player's state reset, the game told (in game kind two, else when the world changed the player is announced), the tile set reloaded and the view restored when the map position was lost or this is a forced change or the world changed; the two file flags are set from the file's place in the world and the other list; and, when the old name is empty or the files lie on different sides of them, the file message is sent (original 0x52DE20).</summary>
    public static void Run(string oldFile, bool forced, int gameKind, bool worldChangedAtStart, LevelChangeSteps steps, string currentFile, bool globalFlag)
    {
        oldFile = WireValues.FileName(oldFile);
        bool found = false;
        if (steps.MapPosition() is { } position && position.Column >= 0 && position.Row >= 0)
        {
            found = true;
            steps.ShiftPendingPlace(position.Column - 1 << 6, position.Row - 1 << 6);
        }
        bool worldChanged = steps.ChooseWorld();
        if (worldChanged) steps.ClearWorldList();
        steps.RefreshNeighbours();
        steps.DropCarrierIfStray();
        steps.AttachToWorld();
        steps.TellWorldChange(worldChangedAtStart);
        steps.ResetFocus();
        steps.FollowPendingPlace();
        steps.PlaceAtPending();
        steps.RefreshView();
        steps.RefreshPlayerAndThings();
        steps.ResetPlayerState();
        if (gameKind == 2) steps.GameLevelRefresh();
        else if (!worldChangedAtStart) steps.AnnouncePresence();
        bool tilesChanged = steps.ReloadTileset();
        if (!tilesChanged && (!found || forced || worldChanged) && !globalFlag) steps.RestoreView();
        steps.SetFileFlags();
        int own = steps.IndexInWorld(currentFile);
        bool send = oldFile.Length <= 0 || own * steps.IndexInOtherList(oldFile) < 0;
        if (send) steps.SendFileMessage();
    }
}

/// <summary>The lists of a level whose members are drawn, in the order the original collects them.</summary>
public sealed class LevelDrawLists<T>
{
    public IEnumerable<T> List7C = Array.Empty<T>(), List70 = Array.Empty<T>(), List80 = Array.Empty<T>(), List6C = Array.Empty<T>(), List74 = Array.Empty<T>(), List78 = Array.Empty<T>(), List64 = Array.Empty<T>(), List60 = Array.Empty<T>(), List5C = Array.Empty<T>(), List68 = Array.Empty<T>();
    public IEnumerable<Action<List<T>>> Collectors = Array.Empty<Action<List<T>>>();
}

/// <summary>Gathering what a level draws.</summary>
public static class LevelDrawList
{
    /// <summary>Unless only the fixed parts are wanted, the lists at +0x7C and +0x70 are added, every member of the list at +0x40 adds itself, and then the lists at +0x80, +0x6C, +0x74 and +0x78; in every case the lists at +0x64, +0x60, +0x5C and +0x68 follow (original 0x57DEB4).</summary>
    public static void Collect<T>(List<T> into, bool fixedOnly, LevelDrawLists<T> lists)
    {
        if (!fixedOnly)
        {
            into.AddRange(lists.List7C);
            into.AddRange(lists.List70);
            foreach (Action<List<T>> collect in lists.Collectors) collect(into);
            into.AddRange(lists.List80);
            into.AddRange(lists.List6C);
            into.AddRange(lists.List74);
            into.AddRange(lists.List78);
        }
        into.AddRange(lists.List64);
        into.AddRange(lists.List60);
        into.AddRange(lists.List5C);
        into.AddRange(lists.List68);
    }
}

/// <summary>Gathering everything of a level for a draw pass.</summary>
public static class SceneCollect
{
    /// <summary>The level's own draw lists are gathered first; then nothing more when the local player has a world and the game kind is zero; otherwise each thing of the level's list adds itself, and, when not drawing only the fixed parts and the local player's features hold bit 0x400, each other player of the level that is not carried adds itself too (original 0x57E074).</summary>
    public static void Run<T>(List<T> into, bool fixedOnly, Action<List<T>, bool> collectLevel, bool playerHasWorld, int gameKind, IEnumerable<Action<List<T>>> things, bool showPlayers, IEnumerable<(T Player, bool IsLocal, bool Carried, Action<List<T>> Add)> players)
    {
        collectLevel(into, fixedOnly);
        if (playerHasWorld && gameKind == 0) return;
        foreach (Action<List<T>> add in things) add(into);
        if (fixedOnly || !showPlayers) return;
        foreach ((T _, bool isLocal, bool carried, Action<List<T>> add) in players)
            if (!isLocal && !carried) add(into);
    }
}

/// <summary>The projectiles of a level flying.</summary>
public static class ProjectileFlight
{
    /// <summary>Walks the level's projectile list from the last to the first: one that has not struck stays; one that has is, when the local player exists, announced to the things nearby as "projectile" with its name as the value, at its place (one and a half across and two down, plus the level's corner in sixty fours), the number being its owner's when the owner is among the players (else minus one) and the things included only when there is no owner; the message 0x11 is sent with its place as seven digit text, then the same, then its name, set apart by commas; and it is removed from the list (original 0x57EE58).</summary>
    public static void Run<T>(IList<T> projectiles, Func<T, bool> struck, bool hasLocal, Func<T, int?> ownerNumber, Func<T, (double X, double Y)> place, Func<T, string> name, Func<T, bool> hasOwner, int levelColumn, int levelRow, Action<string, string, double, double, int, bool> action, Action<int, string> send)
    {
        for (int at = projectiles.Count - 1; at >= 0; at--)
        {
            T projectile = projectiles[at];
            if (!struck(projectile)) continue;
            if (hasLocal)
            {
                (double px, double py) = place(projectile);
                double x = px + 1.5 + (levelColumn << 6), y = py + 2.0 + (levelRow << 6);
                action("projectile", name(projectile), x, y, ownerNumber(projectile) ?? -1, !hasOwner(projectile));
                send(0x11, Alpaxis.Forge.Engine.Script.ScriptNumber.Text(x) + "," + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(y) + "," + name(projectile));
            }
            projectiles.RemoveAt(at);
        }
    }
}

/// <summary>Adding a tile set definition.</summary>
public static class TilesetRegistry
{
    /// <summary>Nothing when an identical definition (picture, pattern, kind and both numbers) is already listed; otherwise every definition with the same pattern is removed (for kind four only those of kind four with the same two numbers), the new one is added, and true says the file must be written and the tile set reloaded (original 0x52D724).</summary>
    public static bool Add(List<TilesetDefinition> definitions, TilesetDefinition added)
    {
        if (definitions.Contains(added)) return false;
        definitions.RemoveAll(entry => entry.Pattern == added.Pattern && (added.Kind != 4 || (entry.Kind == 4 && entry.ThirdNumber == added.ThirdNumber && entry.FourthNumber == added.FourthNumber)));
        definitions.Add(added);
        return true;
    }
}

/// <summary>The tiles that change by themselves.</summary>
public static class AnimatedTiles
{
    /// <summary>The four pairs of the table at 0x592E10: tile 16 becomes 2101, 2101 becomes 2102, 2102 becomes 2103 and 2103 becomes 16.</summary>
    public static readonly (int From, int To)[] Cycle = { (16, 2101), (2101, 2102), (2102, 2103), (2103, 16) };

    /// <summary>For each tile place the level lists: in game kinds one and two a tile whose column (its low four bits) is at least one and whose row (the rest) is below four becomes the next row (round the four), the column kept; in game kind zero a tile equal to the first of one of four pairs becomes the second of that pair; the changed place is redrawn at its place in the level's cell (original 0x57CFF0).</summary>
    public static void Tick(IEnumerable<int> places, int gameKind, IReadOnlyList<(int From, int To)> pairs, Func<int, int> tileAt, Action<int, int> setTile, Action<int> changed)
    {
        foreach (int place in places)
        {
            int tile = tileAt(place);
            if (gameKind is 1 or 2)
            {
                int column = tile % 16, row = tile >> 4;
                if (column < 1 || row >= 4) continue;
                setTile(place, (row + 1 & 3) * 16 + column);
                changed(place);
            }
            else if (gameKind == 0)
            {
                foreach ((int from, int to) in pairs)
                    if (tile == from)
                    {
                        setTile(place, to);
                        changed(place);
                        break;
                    }
            }
        }
    }
}

/// <summary>A level the game is to go to: the two names and the position times 64 rounded down.</summary>
public sealed class LevelTarget
{
    public string Name = "", Second = "";
    public int X, Y;
}

/// <summary>Setting the level to go to.</summary>
public static class LevelTargets
{
    /// <summary>When the name is a usable file name: tells the server (if connected) the name, stores both names and the position times 64 rounded down (the first number from the third value, the second from the fourth) and goes on with the level change; otherwise, when connected and the name differs from the stored one, tells the server it was refused (original 0x584658 for the current target and 0x584750 for the next, which store into the second set of globals and go on with 0x582E68).</summary>
    public static void Set(LevelTarget target, bool usable, bool connected, string name, string second, double x, double y, Action<string> tell, Action<string> refuse, Action proceed)
    {
        if (usable)
        {
            if (connected) tell(name);
            (target.Name, target.Second) = (name, second);
            target.X = Coordinates.Floor(x * 64);
            target.Y = Coordinates.Floor(y * 64);
            proceed();
        }
        else if (connected && target.Name != name) refuse(name);
    }
}

/// <summary>Reading the tile set definition file.</summary>
public static class TilesetList
{
    /// <summary>The fields of a line as the string list splits a comma text: a comma or any character up to the space ends a field, and a field may be quoted with double quotes (a doubled quote stands for one).</summary>
    public static List<string> Fields(string line)
    {
        List<string> fields = new();
        int at = 0;
        while (at < line.Length)
        {
            while (at < line.Length && line[at] > ' ' && line[at] <= ' ') at++;
            if (at >= line.Length) break;
            System.Text.StringBuilder field = new();
            if (line[at] == '"')
            {
                at++;
                while (at < line.Length)
                {
                    if (line[at] == '"')
                    {
                        if (at + 1 < line.Length && line[at + 1] == '"') { field.Append('"'); at += 2; continue; }
                        at++;
                        break;
                    }
                    field.Append(line[at++]);
                }
            }
            else while (at < line.Length && line[at] != ',' && !(line[at] > ' ' && line[at] <= ' ')) field.Append(line[at++]);
            while (at < line.Length && line[at] > ' ' && line[at] <= ' ') at++;
            fields.Add(field.ToString());
            if (at < line.Length && line[at] == ',') { at++; if (at >= line.Length) fields.Add(""); }
        }
        return fields;
    }

    /// <summary>Each line of three or more fields becomes a definition (pattern, picture, the kind as a whole number, and with five or more fields the third and fourth numbers); a line whose numbers cannot be read adds nothing (original 0x52CB90, which reads the file named by the game and the file name suffix ".txt" with "tiledefs" before it).</summary>
    public static List<TilesetDefinition> Read(IEnumerable<string> lines)
    {
        List<TilesetDefinition> definitions = new();
        foreach (string line in lines)
        {
            List<string> fields = Fields(line);
            if (fields.Count < 3) continue;
            if (!int.TryParse(fields[2].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int kind)) continue;
            int third = 0, fourth = 0;
            if (fields.Count >= 5 && (!int.TryParse(fields[3].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out third) || !int.TryParse(fields[4].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out fourth))) continue;
            definitions.Add(new TilesetDefinition(fields[0], fields[1], kind, third, fourth));
        }
        return definitions;
    }
}

/// <summary>What recording a sample over the nine levels around the player asks of the game.</summary>
public sealed class SampleSpread<TCell>
{
    public bool HasGame, InPlayersLevel;
    public int Column, Row;
    public Func<int, int, TCell?> Cell = (_, _) => default;
    public Action<TCell, double, double> Record = (_, _, _) => { };
    public Action<TCell> Refresh = _ => { };
}

/// <summary>Recording a sample where a place falls.</summary>
public static class SampleSpreading
{
    /// <summary>When the game exists, the level has a position in the world (neither number below zero), it is the level of the player and the place lies from minus 56 to 120 in both directions: each of the nine neighbouring levels the place also falls into (the place moved by one level less the cell's row and column, from zero to 64) records the sample at the place as a fraction of the level (making the level's sample holder first if it has none, and passing the two whole numbers given), and is refreshed (original 0x5829AC).</summary>
    public static void Run<TCell>(SampleSpread<TCell> spread, double x, double y) where TCell : class
    {
        if (!spread.HasGame || spread.Column < 0 || spread.Row < 0 || !spread.InPlayersLevel) return;
        if (x < -56 || x > 120 || y < -56 || y > 120) return;
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
            {
                double across = (1 - row) * 64 + x, down = (1 - column) * 64 + y;
                if (across < 0 || across > 64 || down < 0 || down > 64) continue;
                if (spread.Cell(row, column) is not { } cell) continue;
                spread.Record(cell, across / 64, down / 64);
                spread.Refresh(cell);
            }
    }
}

/// <summary>A level as the placing in the world map sees it.</summary>
public sealed class MapPlacement
{
    public int Column, Row;
    public bool Marked, Changed, MarkedBusy;
    public object? Held;
    public List<(int Column, int Row)> Members = new();
}

/// <summary>What the world map offers when a level is placed in it.</summary>
public sealed class MapSteps
{
    public bool IsExcluded, HasMap, MapMarked, InNetworkKind, BusyZero;
    public int Width;
    public Func<int> IndexOfLevel = () => -1;
    public Func<int, object?> SlotAt = _ => null;
    public Action<int> ClearSlot = _ => { };
    public Action RegisterLevel = () => { };
    public Action Attach = () => { };
}

/// <summary>Putting a level at its place in the world map.</summary>
public static class MapPlace
{
    /// <summary>Nothing for a level of the excluded class. With a world map present, the level's name is looked up in the map's list: when found its column and row are the index modulo and divided by the map's width and its mark is the map's; a loaded level waiting in that slot is taken (replacing one already held) and the slot emptied, the level is marked changed and, in the network kind, registered with the game if it is not already; a marked level that is not busy is attached to the map. A level not found is unmarked and placed at the first column and row; every member of the level is then given the column and row (original 0x582624).</summary>
    public static void Run(MapPlacement level, MapSteps steps)
    {
        if (steps.IsExcluded) return;
        int index = -1;
        if (steps.HasMap)
        {
            index = steps.IndexOfLevel();
            if (index >= 0)
            {
                level.Column = index % steps.Width;
                level.Row = index / steps.Width;
                level.Marked = steps.MapMarked;
                int slot = steps.Width * level.Row + level.Column;
                if (steps.SlotAt(slot) is { } waiting)
                {
                    level.Held = waiting;
                    steps.ClearSlot(slot);
                    level.Changed = true;
                    if (steps.InNetworkKind) steps.RegisterLevel();
                }
                if (level.Marked && steps.BusyZero) steps.Attach();
            }
        }
        if (index < 0)
        {
            level.Marked = false;
            level.Column = level.Row = 0;
        }
        for (int at = 0; at < level.Members.Count; at++) level.Members[at] = (level.Column, level.Row);
    }
}

/// <summary>One drawable gathered into the frame's list, with the place of the level it belongs to.</summary>
public sealed class Gathered
{
    public int Column, Row;
}

/// <summary>What gathering the whole frame's draw list asks of the game.</summary>
public sealed class FrameGather<TLevel, TThing> where TLevel : class where TThing : class
{
    public Func<int, int, TLevel?> LevelAt = (_, _) => null;
    public TLevel? OwnLevel;
    public bool EditorHidden, OwnDrawn, MapMode;
    public Action<TLevel, List<Gathered>> CollectLevel = (_, _) => { };
    public Action<List<Gathered>> CollectOwn = _ => { };
    public IReadOnlyList<(TLevel? Level, bool Held, int CornerX, int CornerY, Action<List<Gathered>> Collect)> Instances = Array.Empty<(TLevel?, bool, int, int, Action<List<Gathered>>)>();
    public int OwnCornerX, OwnCornerY;
    public (int Left, int Top, int Right, int Bottom) View;
    public IReadOnlyList<(TThing Thing, bool Free, bool Hidden, (int Left, int Top, int Right, int Bottom) Box, int CornerX, int CornerY, Action<List<Gathered>> Collect)> Things = Array.Empty<(TThing, bool, bool, (int, int, int, int), int, int, Action<List<Gathered>>)>();
    public Action<List<Gathered>> Sort = _ => { };
}

/// <summary>Gathering the draw list of the frame.</summary>
public static class FrameGathering
{
    /// <summary>For each of the nine cells around the own level (the middle one always, the others when a level lies there and the editor view is not hidden) the level's drawables are collected, the own level adding its player's when drawn; every drawable added gets the cell's column and row. In map mode each held level instance (unless the editor view is hidden) collects and gets its corner plus one less the own corner. Then each free, shown thing near the view (within four tiles to the sides and ten below) collects, getting its corner plus one less the own. The list is sorted last (original 0x52A2E0).</summary>
    public static List<Gathered> Run<TLevel, TThing>(FrameGather<TLevel, TThing> frame) where TLevel : class where TThing : class
    {
        List<Gathered> list = new();
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
            {
                TLevel? level = frame.LevelAt(column, row);
                if (!(column == 1 && row == 1) && (level is null || frame.EditorHidden)) continue;
                int before = list.Count;
                if (level is not null) frame.CollectLevel(level, list);
                if (!frame.EditorHidden && ReferenceEquals(level, frame.OwnLevel) && frame.OwnDrawn) frame.CollectOwn(list);
                for (int at = before; at < list.Count; at++) (list[at].Column, list[at].Row) = (column, row);
            }
        if (frame.MapMode)
        {
            if (!frame.EditorHidden)
                foreach ((TLevel? level, bool held, int cornerX, int cornerY, Action<List<Gathered>> collect) in frame.Instances)
                {
                    if (level is null || held) continue;
                    int before = list.Count;
                    collect(list);
                    for (int at = before; at < list.Count; at++) (list[at].Column, list[at].Row) = (cornerX + 1 - frame.OwnCornerX, cornerY + 1 - frame.OwnCornerY);
                }
            foreach ((TThing _, bool free, bool hidden, (int Left, int Top, int Right, int Bottom) box, int cornerX, int cornerY, Action<List<Gathered>> collect) in frame.Things)
            {
                if (!free || hidden) continue;
                if (box.Left - 4 > frame.View.Right || box.Right + 4 < frame.View.Left || box.Top - 4 > frame.View.Bottom || box.Bottom + 10 < frame.View.Top) continue;
                int before = list.Count;
                collect(list);
                for (int at = before; at < list.Count; at++) (list[at].Column, list[at].Row) = (cornerX + 1 - frame.OwnCornerX, cornerY + 1 - frame.OwnCornerY);
            }
        }
        frame.Sort(list);
        return list;
    }
}

/// <summary>What opening a world map by name asks of the game.</summary>
public sealed class MapOpenSteps<TWorld> where TWorld : class
{
    public TWorld? Current;
    public Func<TWorld, string> NameOf = _ => "";
    public Func<string, string> LowerName = name => name.ToLowerInvariant();
    public Func<string, string> LocalPath = name => name;
    public Func<string, IReadOnlyList<string>?> ReadFields = _ => null;
    public Func<IReadOnlyList<string>, TWorld> Build = _ => throw new InvalidOperationException();
    public Action<TWorld, string, string> Name = (_, _, _) => { };
    public Action<TWorld> Release = _ => { };
    public Action<string> Log = _ => { };
    public bool HasPlayer, ReservedKind;
    public Func<string> SecondName = () => "";
    public Action ChooseWorld = () => { };
    public Action Attach = () => { };
    public Action StartPositions = () => { };
    public Action RefreshNeighbours = () => { };
    public Action ScrollCorner = () => { };
    public Action Finish = () => { };
}

/// <summary>Opening the world map of a level name.</summary>
public static class MapOpen
{
    /// <summary>Nothing when the map held already has the lowercase name; otherwise the map file named by the local path is read (a missing file leaves the map as it was), the old map freed, a new one built from its fields, given the lowercase name and the second name, and made current, with the line "Loaded &amp; set map NAME (img: SECOND)" logged. Then, with a player in a game kind other than two, the chosen world, the attach, the start positions, the neighbour refresh, the corner scroll and the finishing call run in that order, errors being swallowed (original 0x582C18).</summary>
    public static void Run<TWorld>(MapOpenSteps<TWorld> steps, string name, string second) where TWorld : class
    {
        string lower = steps.LowerName(name);
        if (steps.Current is { } held && steps.NameOf(held) == lower) return;
        if (steps.ReadFields(steps.LocalPath(name)) is { } fields)
        {
            if (steps.Current is { } old) steps.Release(old);
            TWorld map = steps.Build(fields);
            steps.Name(map, lower, second);
            steps.Current = map;
            steps.Log("Loaded & set map " + steps.NameOf(map) + " (img: " + steps.SecondName() + ")");
        }
        if (!steps.HasPlayer || steps.ReservedKind) return;
        try
        {
            steps.ChooseWorld();
            steps.Attach();
            steps.StartPositions();
            steps.RefreshNeighbours();
            steps.ScrollCorner();
            steps.Finish();
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NullReferenceException) { }
    }
}

/// <summary>What opening the minimap asks of the game.</summary>
public sealed class MinimapSteps
{
    public bool HasWorld;
    public string WorldText = "", WorldName = "", WorldCells = "", FileName = "", Name = "";
    public int WorldColumns, WorldRows, ConfiguredColumns;
    public IReadOnlyList<string>? Lines;
    public Func<string, IReadOnlyList<string>?> ReadFields = _ => null;
    public Action<IReadOnlyList<string>> SetLines = _ => { };
    public Action ClearLines = () => { };
    public Action<int, int> SetSize = (_, _) => { };
    public Action<string> ShowName = _ => { };
    public Action Rebuild = () => { };
    public Action<string> Log = _ => { };
    public Func<string, string> LowerName = name => name.ToLowerInvariant();
}

/// <summary>Opening the minimap.</summary>
public static class MinimapOpen
{
    /// <summary>With a world map that has a cell text, the cells are taken from the world (its columns and rows, its name shown, the vertical place set to rows times 64) and the picture rebuilt, logging \"Loaded minimap from\" and the lowercase name; without one the named file is read and, when it has lines and the configured column count is above nothing, its lines become the cells (rows are the count over the columns) with the picture rebuilt and "Loaded minimap" and the lowercase name logged; otherwise the cells are cleared (or an empty list made) and the size is one by one (original 0x582E68).</summary>
    public static (int Columns, int Rows) Run(MinimapSteps steps)
    {
        if (steps.HasWorld && steps.WorldText.Length > 0)
        {
            steps.SetLines(steps.WorldCells.Split((char)10));
            steps.ShowName(steps.WorldText);
            steps.SetSize(steps.WorldColumns, steps.WorldRows);
            steps.Rebuild();
            steps.Log("Loaded minimap from " + steps.LowerName(steps.WorldName));
            return (steps.WorldColumns, steps.WorldRows);
        }
        if (steps.FileName.Length > 0)
        {
            IReadOnlyList<string>? fields = steps.ReadFields(steps.FileName);
            if (fields is not null && steps.ConfiguredColumns > 0)
            {
                steps.SetLines(fields);
                int rows = fields.Count / steps.ConfiguredColumns;
                steps.SetSize(steps.ConfiguredColumns, rows);
                steps.ShowName(steps.Name);
                steps.Rebuild();
                steps.Log("Loaded minimap " + steps.LowerName(steps.FileName));
                return (steps.ConfiguredColumns, rows);
            }
            if (steps.Lines is not null) steps.ClearLines();
            steps.SetSize(1, 1);
            return (1, 1);
        }
        return (0, 0);
    }
}

/// <summary>A player as the placing of the pending level target sees it.</summary>
public sealed class TargetedPlayer
{
    public int TargetX, TargetY;
    public bool OffMap;
    public string Level = "", MapName = "";
    public Action Update = () => { };
}

/// <summary>Giving the players the place of the pending level target.</summary>
public static class TargetPlacement
{
    /// <summary>The local player takes the target place and is off the map when its level is not in the map's list; each other player takes the target place too and is not off the map when the world has a map in view and its name equals the player's own map name, else off the map when its level is not in the list; each is then updated (original 0x58426C).</summary>
    public static void Run(TargetedPlayer? local, IEnumerable<TargetedPlayer> others, int targetX, int targetY, bool hasMapInView, string mapName, Func<string, bool> inList)
    {
        if (local is not null)
        {
            (local.TargetX, local.TargetY) = (targetX, targetY);
            local.OffMap = !inList(local.Level);
            local.Update();
        }
        foreach (TargetedPlayer other in others)
        {
            (other.TargetX, other.TargetY) = (targetX, targetY);
            other.OffMap = hasMapInView && mapName == other.MapName ? false : !inList(other.Level);
            other.Update();
        }
    }
}

/// <summary>An overlay picture written inline in a level message.</summary>
public sealed class MessageOverlay
{
    public string Image = "";
    public int Index, Layer = 10;
    public int? Left, Top, Width, Height;
}

/// <summary>Taking the inline pictures out of a level message.</summary>
public static class MessageOverlays
{
    /// <summary>The text is made ready (variables replaced when asked, "#b" turned into breaks and the further conversion); then each "#i" cuts the text: what came before stays in the shown text, and when a bracket follows the picture it describes is taken from inside it (its first word the image name, and with five or more comma separated words the four whole numbers after it as the part's left, top, width and height in the order second, third, fourth and fifth... placed as given by the original's call), the shown text getting "#i" and the character for the number of pictures so far; the rest goes on. What is left is added and becomes the message text (original 0x52C0A0).</summary>
    public static (string Text, List<MessageOverlay> Overlays) Parse(string text, bool substitute, Func<string, string> replace, Func<string, string> breaks, Func<string, string> convert, Func<string, int> closer)
    {
        List<MessageOverlay> overlays = new();
        if (text.Length == 0) return ("", overlays);
        if (substitute) text = replace(text);
        text = convert(breaks(text));
        string shown = "";
        for (int marker = text.IndexOf("#i", StringComparison.Ordinal) + 1; marker > 0; marker = text.IndexOf("#i", StringComparison.Ordinal) + 1)
        {
            if (marker >= text.Length) break;
            shown += text[..(marker - 1)];
            text = text[(marker + 1)..];
            int end = 0;
            if (text.Length >= 2 && text[0] == '(' && closer(text) is int found and > 0)
            {
                end = found;
                string inner = text.Substring(1, found - 2);
                MessageOverlay overlay = new() { Index = overlays.Count };
                if (inner.IndexOf(',') + 1 > 0)
                {
                    List<string> words = TilesetList.Fields(inner);
                    if (words.Count >= 1) inner = words[0].Trim();
                    if (words.Count >= 5 && int.TryParse(words[1], out int left) && int.TryParse(words[2], out int top) && int.TryParse(words[3], out int width) && int.TryParse(words[4], out int height)) (overlay.Left, overlay.Top, overlay.Width, overlay.Height) = (left, top, width, height);
                }
                overlay.Image = inner;
                shown += "#i" + (char)(overlays.Count + 32);
                overlays.Add(overlay);
            }
            text = text[end..];
        }
        return (shown + text, overlays);
    }
}

/// <summary>Which of the nine cells around the own level a place beyond its edge falls into.</summary>
public static class EdgeCell
{
    /// <summary>Across and down each become zero below the level, two from sixty-four on and one between; a corner whose level is not loaded takes the middle across when the level on the left or right (the one in the middle row, given by the side test) exists, or else the middle down when the level above or below it does. The result is the cell (from the first part of 0x5326F4); the middle cell means the place is inside.</summary>
    public static (int Column, int Row) Choose(double x, double y, Func<int, int, bool> loaded, Func<int, bool> sideLoaded, Func<int, bool> columnLoaded)
    {
        int column = x < 0.0 ? 0 : x >= 64.0 ? 2 : 1, row = y < 0.0 ? 0 : y >= 64.0 ? 2 : 1;
        if (column != 1 && row != 1 && !loaded(column, row))
        {
            if (sideLoaded(row)) column = 1;
            else if (columnLoaded(column)) row = 1;
        }
        return (column, row);
    }
}

/// <summary>The rectangle of a level link (position, then size, in tiles).</summary>
public readonly record struct EdgeLinkArea(int X, int Y, int Width, int Height)
{
    /// <summary>Whether the place lies within the rectangle, edges included (the test the four edge blocks of 0x5326F4 repeat: the link's left at most the place across, its right at least the place, and the same down).</summary>
    public bool Contains(double x, double y) => X <= x && X + Width >= x && Y <= y && Y + Height >= y;
}

/// <summary>What running the level's "#co#" tile paste lines asks of the game.</summary>
public sealed class TilePasteLines
{
    public string LevelName = "";
    public IReadOnlyList<string> Lines = Array.Empty<string>();
    public Func<int, int> TileAt = _ => 0;
    public int OpenTile2, OpenTile3;
    public Func<int, int, int> PatternTile = (_, _) => 0;
    public Action<int, int> SetTile = (_, _) => { };
    public Action<int, int, int, int> Refresh = (_, _, _, _) => { };
    public Func<double, double, bool> MarkSquare = (_, _) => false;
    public Action<string> RunLine = _ => { };
}

/// <summary>Running the tile paste lines of a level.</summary>
public static class TilePasteRun
{
    private static int Number(string text) => int.TryParse(text.Trim(), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int value) ? value : 0;

    /// <summary>Each line is "x#y#level name" (the line's text after its own tag): the two numbers are read (zero when not numbers) and the rest compared to the level's lowercase name; for a matching line, when the tile below the place (one down) equals the second open tile or the one beside it equals the third, the two by two tiles of the pattern are written at the place and the area refreshed; otherwise the square found at the place moved by a half is marked, and without one the line is run as an event (original 0x53217C).</summary>
    public static void Run(TilePasteLines c)
    {
        foreach (string line in c.Lines)
        {
            int first = line.IndexOf('#') + 1;
            if (first <= 0) continue;
            string rest = line[first..];
            int x = Number(line[..(first - 1)]);
            int second = rest.IndexOf('#') + 1;
            if (second <= 0) continue;
            int y = Number(rest[..(second - 1)]);
            if (rest[second..] != c.LevelName) continue;
            int below = (y + 1) * 64 + x;
            if (c.TileAt(below) == c.OpenTile2 || c.TileAt(below + 1) == c.OpenTile3)
            {
                for (int across = 0; across < 2; across++)
                    for (int down = 0; down < 2; down++) c.SetTile(x + across + (y + down) * 64, c.PatternTile(across, down));
                c.Refresh(x, y, 2, 2);
            }
            else if (!c.MarkSquare(x + 0.5, y + 0.5)) c.RunLine(line);
        }
    }
}

/// <summary>The line the game keeps of a tile group put back, so the level can repeat it.</summary>
public static class TilePasteLineText
{
    /// <summary>"#co#" then the place across, "#", the place down, "#" and the level's lowercase name (the text 0x531A88 appends offline after putting a group back; online the place goes to the server instead).</summary>
    public static string Line(int x, int y, string lowerName) => "#co#" + x + "#" + y + "#" + lowerName;
}

/// <summary>What placing a player in the level its name gives asks of the game.</summary>
public sealed class PlayerPlacement<TLevel, TMap> where TLevel : class where TMap : class
{
    public string LevelName = "", Extension = "";
    public TLevel? OldLevel, LocalLevel;
    public TMap? OldMap, LocalMap;
    public Action<TLevel> RemoveFromLevel = _ => { };
    public Action<TMap> RemoveFromMap = _ => { };
    public Func<string, TMap?> FindMap = _ => null;
    public Func<string, TLevel?> FindLevel = _ => null;
    public Func<TMap, int, int, string?> MapCellName = (_, _, _) => null;
    public Func<TMap, (int Width, int Height)> MapSize = _ => (0, 0);
    public Func<string, bool> InMapList = _ => false;
    public bool HasMapInView, Online, LevelCarriesStates;
    public int PlaceX, PlaceY;
    public Action<TLevel> AddToLevel = _ => { };
    public Action<TLevel> TellNeighbours = _ => { };
    public Action<TLevel> SetTimeout = _ => { };
    public Action AfterPlacing = () => { };
    public Action RefreshHeld = () => { };
    public bool HoldsThing;
}

/// <summary>The result of placing a player.</summary>
public sealed class PlacementResult<TLevel, TMap> where TLevel : class where TMap : class
{
    public TLevel? Level;
    public TMap? Map;
    public bool OffLocalMap, OutsideMapList;
    public int PlaceX, PlaceY;
}

/// <summary>Placing a player in the level or map its name gives.</summary>
public static class PlayerPlace
{
    /// <summary>The player leaves the old level's and the old map's list; a name with the extension ".gmap" names a map, whose cell at the place (kept inside the map's size, below zero becoming zero) names the level, the flags then being "not the local player's map" and "level not in the map list"; any other name names a level directly (no map, the place zero), "off the map" when there is no map in view or the name is not in the map list; the level takes the player into its list unless it already has it, a connected player tells the nine neighbours' states when the level is a neighbour, the level's timeout is set when it asks, and the placing finishes (original 0x5668F4).</summary>
    public static PlacementResult<TLevel, TMap> Run<TLevel, TMap>(PlayerPlacement<TLevel, TMap> c) where TLevel : class where TMap : class
    {
        PlacementResult<TLevel, TMap> result = new();
        if (c.OldLevel is not null) c.RemoveFromLevel(c.OldLevel);
        if (c.OldMap is not null) c.RemoveFromMap(c.OldMap);
        if (c.Extension == ".gmap")
        {
            result.Map = c.FindMap(c.LevelName);
            if (result.Map is null) return result;
            (int width, int height) = c.MapSize(result.Map);
            result.PlaceX = Math.Clamp(c.PlaceX, 0, Math.Max(0, width - 1));
            result.PlaceY = Math.Clamp(c.PlaceY, 0, Math.Max(0, height - 1));
            string? cell = c.MapCellName(result.Map, result.PlaceX, result.PlaceY);
            result.Level = cell is null ? null : c.FindLevel(cell);
            if (result.Level is not null) c.AddToLevel(result.Level);
            result.OffLocalMap = !ReferenceEquals(c.LocalMap, result.Map);
            result.OutsideMapList = cell is null || !c.InMapList(cell);
            return result;
        }
        result.Level = c.FindLevel(c.LevelName);
        result.OffLocalMap = !c.HasMapInView || !c.InMapList(c.LevelName);
        result.OutsideMapList = !c.InMapList(c.LevelName);
        if (result.Level is null) return result;
        c.AddToLevel(result.Level);
        if (c.Online && c.LocalLevel is not null) c.TellNeighbours(result.Level);
        if (c.LevelCarriesStates) c.SetTimeout(result.Level);
        c.AfterPlacing();
        if (c.HoldsThing && ReferenceEquals(c.LocalLevel, result.Level)) c.RefreshHeld();
        return result;
    }
}


/// <summary>The picture each baddy kind takes (the table of ten name pointers at 0x58F08C, read from the exe).</summary>
public static class BaddyPictures
{
    private static readonly string[] Names = { "baddygray.png", "baddyblue.png", "baddyred.png", "baddyblue.png", "baddygray.png", "baddyhare.png", "baddyoctopus.png", "baddygold.png", "baddylizardon.png", "baddydragon.png" };

    public static string Of(int kind) => Names[Math.Clamp(kind, 0, Names.Length - 1)];
}

/// <summary>Reads a whole number as Delphi's StrToInt does: leading spaces, a sign, or $ for hexadecimal (original 0x408D7C).</summary>
public static class WholeNumber
{
    /// <summary>Whether the text is such a number, and its value.</summary>
    public static bool TryRead(string? text, out int value)
    {
        string number = (text ?? "").TrimStart();
        return number.StartsWith('$') ? int.TryParse(number[1..], System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out value) : int.TryParse(number, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out value);
    }
}
