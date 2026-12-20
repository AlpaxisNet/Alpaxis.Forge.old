using System.Collections.Generic;
using System.IO;
using System.Text;
using System;
using System.Linq;
using Alpaxis.Forge.Engine.Adventure;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>How a character's animation is named to others.</summary>
public static class AniNames
{
    /// <summary>The animation's name, with the frame in brackets while it is held, or nothing without one (original 0x570778).</summary>
    public static string Full(string? animation, bool held, int frame) => animation is null ? "" : held ? animation + "[" + frame.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : animation;

    /// <summary>The animation a character of a kind falls back to: kinds two and six, twelve, thirteen and eighteen each take the name held for them, kind twenty three "bomy_idle", any other none; nothing when the character has no animation (original 0x566208).</summary>
    public static string? Default(int? kind, string forTwoAndSix, string forTwelve, string forThirteen, string forEighteen) => kind switch
    {
        2 or 6 => forTwoAndSix,
        12 => forTwelve,
        13 => forThirteen,
        18 => forEighteen,
        23 => "bomy_idle",
        _ => null,
    };
}

/// <summary>The ascending tile lists the game loads for collision; members carry the kind or the global they come from.</summary>
public sealed class TileLists
{
    public IReadOnlyList<int> Kind3 { get; set; } = System.Array.Empty<int>();

    public IReadOnlyList<int> Kind4 { get; set; } = System.Array.Empty<int>();

    public IReadOnlyList<int> Kind5 { get; set; } = System.Array.Empty<int>();

    public IReadOnlyList<int> Kind11 { get; set; } = System.Array.Empty<int>();

    public IReadOnlyList<int> Kind12 { get; set; } = System.Array.Empty<int>();

    public IReadOnlyList<int> Kind20 { get; set; } = System.Array.Empty<int>();

    public IReadOnlyList<int> OpenTiles { get; set; } = System.Array.Empty<int>();

    /// <summary>The kind 21 tiles of each of the player's tile sets, in any order.</summary>
    public IReadOnlyList<IReadOnlyList<int>> Kind21 { get; set; } = System.Array.Empty<IReadOnlyList<int>>();
}

/// <summary>What collision reads from the running game.</summary>
public sealed class Collision
{
    private readonly GameModes modes;

    public Collision(GameModes modes) => this.modes = modes;

    /// <summary>The local player's surroundings, when there is a player.</summary>
    public Neighbourhood? Local { get; set; }

    /// <summary>The map-wide board, while the player's map is the loaded one (global 0x59A54C).</summary>
    public Board? MapBoard { get; set; }

    /// <summary>Whether the player is on a map, and where (player offsets 0xF8, 0x30, 0x34).</summary>
    public bool OnMap { get; set; }

    public int PlayerColumn { get; set; }

    public int PlayerRow { get; set; }

    public List<Character> MapCharacters { get; } = new();

    public int GameKind { get; set; }

    public TileLists Lists { get; } = new();

    /// <summary>The player's tile set, 0 to 3.</summary>
    public int TileSet { get; set; }

    /// <summary>The height compared with the terrain (global 0x5925F8).</summary>
    public double Height { get; set; }

    /// <summary>Whether characters take part (global byte 0x591694).</summary>
    public bool CheckCharacters { get; set; }

    /// <summary>Whether the object characters depend on exists (global 0x592774).</summary>
    public bool Online { get; set; }

    /// <summary>The first character whose body covers the point (0x58146C).</summary>
    public Character? CharacterAt(Board level, double x, double y)
    {
        if (!CheckCharacters || !Online || level.CharactersPassable) return null;
        bool mapped = Local is not null && OnMap;
        if (mapped)
        {
            x += PlayerColumn << 6;
            y += PlayerRow << 6;
        }
        foreach (Character other in mapped ? MapCharacters : level.Characters)
        {
            if (other.IsPaused || other.IgnoresHits) continue;
            double left = mapped ? (other.Column << 6) + other.X : other.X, top = mapped ? (other.Row << 6) + other.Y : other.Y;
            if (left + 0.5 <= x && left + 2.5 >= x && top + 1 <= y && top + 3 >= y) return other;
        }
        return null;
    }

    /// <summary>Whether the NPC covers the point (0x55B904).</summary>
    public bool NpcCovers(Npc npc, bool skipFlagged, double x, double y)
    {
        if (!npc.Visible && modes.Mode != 2) return false;
        if (skipFlagged && npc.NotBlocking) return false;
        if (npc.IsCharacter) return x >= npc.X + 0.5 && x < npc.X + 2.5 && y >= npc.Y + 1 && y < npc.Y + 3;
        if (npc.Shape == 2) return skipFlagged ? npc.CellAt(x, y) >= 20 : npc.CellAt(x, y) > 1;
        if (modes.Mode == 2 && !npc.Layered && !npc.HasImageHandle && npc.Shape == 0) return x >= npc.X && npc.X + 2.75 > x && y >= npc.Y && npc.Y + 3 > y;
        int column = Coordinates.Floor((x - npc.X) * 16);
        double ground = TerrainHeight(x + (npc.Column << 6), y + (npc.Row << 6));
        if (ground < 0) ground = 0;
        y = npc.Z + (y - ground);
        int row = Coordinates.Floor((y - npc.Y) * 16);
        if (npc.Layered && npc.Shape == 0) return !npc.IsLayerTransparent(column, row);
        bool part = npc.PartWidth > 0 && npc.PartHeight > 0;
        double width = npc.PixelWidth(modes.Mode) / 16.0, height = npc.PixelHeight(modes.Mode) / 16.0;
        if (!(x >= npc.X && npc.X + width > x && y >= npc.Y && npc.Y + height > y)) return false;
        return npc.Shape switch
        {
            0 => !(npc.HasImageHandle && npc.Image is { } image && image.IsTransparent((part ? npc.PartX : 0) + column, (part ? npc.PartY : 0) + row)),
            1 => true,
            _ => false,
        };
    }

    /// <summary>The first NPC covering the point, looking across the map or the neighbouring levels (0x57D38C, 0x57D328).</summary>
    public Npc? NpcAt(Board level, bool skipFlagged, double x, double y)
    {
        if (Local is null || MapBoard is null) return NpcIn(level, skipFlagged, x, y);
        foreach (Npc npc in MapBoard.Npcs)
        {
            if (NpcCovers(npc, skipFlagged, ((level.Column - npc.Column) << 6) + x, ((level.Row - npc.Row) << 6) + y)) return npc;
        }
        if (level != Local.Current) return NpcIn(level, skipFlagged, x, y);
        for (int column = 0; column < 3; column++)
        {
            for (int row = 0; row < 3; row++)
            {
                if (Local.Around[column * 3 + row] is { } other && NpcIn(other, skipFlagged, ((1 - column) << 6) + x, ((1 - row) << 6) + y) is { } found) return found;
            }
        }
        return null;
    }

    /// <summary>The first square covering the point; none in the two special modes (0x57D8F0).</summary>
    public LevelObject? SquareAt(Board level, double x, double y)
    {
        if (modes.Kingdoms || modes.NewWorld) return null;
        foreach (LevelObject square in level.Squares)
        {
            if (x >= square.X && square.X + 2 >= x && y >= square.Y && square.Y + 2 >= y) return square;
        }
        return null;
    }

    /// <summary>The picture each item kind takes from the sheet (table 0x592BA0).</summary>
    public IReadOnlyList<ItemShape> ItemShapes { get; set; } = Array.Empty<ItemShape>();

    /// <summary>The picture the item shapes are cut from, once loaded.</summary>
    public NpcImage? ItemSheet { get; set; }

    /// <summary>The first item with a solid pixel at the point (0x580730).</summary>
    public LevelItem? ItemIn(Board level, double x, double y)
    {
        if (ItemSheet is not { } sheet) return null;
        foreach (LevelItem item in level.Items)
        {
            ItemShape shape = ItemShapes[item.Kind];
            double left = item.X + 1 - shape.OffsetX / 16.0, top = item.Y + 1 - shape.OffsetY / 16.0;
            if (x < left || left + shape.Width / 16.0 <= x || y < top || top + shape.Height / 16.0 <= y) continue;
            if (!sheet.IsTransparent(Coordinates.Floor((x - left) * 16) + shape.SourceX, Coordinates.Floor((y - top) * 16) + shape.SourceY)) return item;
        }
        return null;
    }

    /// <summary>The item at a point, which on the player's own level may lie in a neighbour (0x5808E4).</summary>
    public LevelItem? ItemAt(Board level, bool reach, double x, double y)
    {
        if (reach && Local is not null && level == Local.Current)
        {
            return Local.At(Coordinates.Floor(x), Coordinates.Floor(y)) is { } found ? ItemIn(found, Within(x), Within(y)) : null;
        }
        return level.Owner is null ? ItemIn(level, x, y) : null;
    }

    /// <summary>The square at a point, which on the player's own level may lie in a neighbour (0x580668).</summary>
    public LevelObject? SquareAround(Board level, bool reach, double x, double y)
    {
        if (reach && Local is not null && level == Local.Current)
        {
            return Local.At(Coordinates.Floor(x), Coordinates.Floor(y)) is { } found ? SquareAt(found, Within(x), Within(y)) : null;
        }
        return level.Owner is null ? SquareAt(level, x, y) : null;
    }

    /// <summary>The NPC drawn topmost at a point of the player's level and its neighbours (0x5804C4, 0x57D520, 0x584A60).</summary>
    public Npc? TopNpcAt(double x, double y)
    {
        if (Local is null) return null;
        Npc? best = null;
        double bestOrder = 0;
        for (int column = 0; column < 3; column++)
        {
            for (int row = 0; row < 3; row++)
            {
                if (Local.Around[column * 3 + row] is not { } level) continue;
                foreach (Npc npc in level.Npcs)
                {
                    if (!NpcCovers(npc, false, ((1 - column) << 6) + x, ((1 - row) << 6) + y)) continue;
                    double order = DrawingOrder(npc);
                    if (best is null || order > bestOrder) (best, bestOrder) = (npc, order);
                }
            }
        }
        return best;
    }

    /// <summary>Whether the window may point at things: mode two, a player and a non-empty list at form offset 0x478 (0x51D864).</summary>
    public bool CanPoint(int entries) => Local is not null && modes.Mode == 2 && entries > 0;

    /// <summary>Original 0x51D82C.</summary>
    public LevelItem? PointedItem(int entries, double x, double y) => CanPoint(entries) ? ItemAt(Local!.Current, true, x, y) : null;

    /// <summary>Original 0x51D930.</summary>
    public Npc? PointedNpc(int entries, double x, double y) => CanPoint(entries) ? TopNpcAt(x, y) : null;

    /// <summary>Original 0x51D968.</summary>
    public LevelObject? PointedSquare(int entries, double x, double y) => CanPoint(entries) ? SquareAround(Local!.Current, true, x, y) : null;

    private double DrawingOrder(Npc npc)
    {
        double order = npc.PixelHeight(modes.Mode) / 16.0 + npc.Y + ((npc.OrderRow - 1) << 6);
        return npc.Layer >= 10 ? order + 1000000 + (npc.Layer - 10) * 1000 : npc.Layer * 100000 + order;
    }

    private static double Within(double value) => Math.Max(value - Coordinates.Floor(value / 64) * 64.0, 0);

    /// <summary>The index of the first active door covering the point, or -1 (0x57D988).</summary>
    public int DoorAt(Board level, double x, double y)
    {
        for (int i = 0; i < level.Doors.Count; i++)
        {
            (LevelObject place, bool active) = level.Doors[i];
            if (active && place.X + 0.25 <= x && place.X + 1.75 >= x && y >= place.Y && place.Y + 2 >= y) return i;
        }
        return -1;
    }

    /// <summary>The terrain height at a map position, from the corners around it (0x582054, 0x581EA4).</summary>
    public double TerrainHeight(double x, double y)
    {
        if (Local is null || !Local.Current.HasTerrain) return 0;
        int column = Coordinates.Floor(x), row = Coordinates.Floor(y);
        if (Local.At(column - (PlayerColumn << 6), row - (PlayerRow << 6))?.Heights is not { Length: > 0 } heights) return 0;
        int corner = (row & 63) * 65 + (column & 63);
        double left = (y - row) * (heights[corner + 65] - heights[corner]) + heights[corner];
        double right = (y - row) * (heights[corner + 66] - heights[corner + 1]) + heights[corner + 1];
        return (x - column) * (right - left) + left;
    }

    /// <summary>The map row behind a drawn point: undoes the terrain lift, given a position relative to the player's level (0x51D9A0).</summary>
    public double UnliftedY(double x, double y)
    {
        if (Local is null) return y;
        int column = Coordinates.Floor(x);
        double result = y;
        for (int row = -Board.Size; row < 2 * Board.Size; row++)
        {
            if (Local.At(column, row) is null) continue;
            var (h00, h10, h01, h11) = Corners((Local.Current.Column << 6) + column, (Local.Current.Row << 6) + row);
            double top = (Math.Max(h10, 0) - Math.Max(h00, 0)) * (x - column) + Math.Max(h00, 0);
            double bottom = (Math.Max(h11, 0) - Math.Max(h01, 0)) * (x - column) + Math.Max(h01, 0);
            if (row + 1 - bottom < y || row - top >= y) continue;
            result = bottom - 1 == top ? row : (y - (row - top)) / (row + 1 - bottom - (row - top)) + row;
        }
        return result;
    }

    /// <summary>How much each of the four corner heights at a place changes from the row above to the row below (original 0x581FDC).</summary>
    public (double, double, double, double) Slope(int column, int row)
    {
        (double a0, double b0, double c0, double d0) = Corners(column, row - 1);
        (double a1, double b1, double c1, double d1) = Corners(column, row + 1);
        return (a1 - a0, b1 - b0, c1 - c0, d1 - d0);
    }

    private (double, double, double, double) Corners(int column, int row)
    {
        if (Local is null || !Local.Current.HasTerrain || Local.At(column - (PlayerColumn << 6), row - (PlayerRow << 6))?.Heights is not { Length: > 0 } heights) return default;
        int corner = (row & 63) * 65 + (column & 63);
        return (heights[corner], heights[corner + 1], heights[corner + 65], heights[corner + 66]);
    }

    /// <summary>Whether the point is of the tile kind, by tile, NPC cell or, for kind 11, steep ground (0x580A1C).</summary>
    public bool IsKind(Board level, int kind, double x, double y)
    {
        if (level.Owner is { } owner) return owner.CellAt(x, y) == kind;
        bool found = false;
        if (GameKind is 1 or 2)
        {
            found = TileKinds.Matches(kind, TileReader.AtPoint(level, Local, GameKind, x, y, true));
        }
        else if (GameKind != 5)
        {
            IReadOnlyList<int>? list = kind switch { 3 => Lists.Kind3, 4 => Lists.Kind4, 5 => Lists.Kind5, 11 => Lists.Kind11, 12 => Lists.Kind12, 20 => Lists.Kind20, _ => null };
            if (list is not null) found = TileReader.PointInList(level, Local, GameKind, list, true, x, y);
            else if (kind == 21 && Local is not null)
            {
                int tile = TileReader.AtPoint(level, Local, GameKind, x, y, true);
                if (TileSet >= 0 && TileSet < Lists.Kind21.Count)
                {
                    foreach (int member in Lists.Kind21[TileSet]) found |= member == tile;
                }
            }
        }
        if (!found) found = level.Npcs.Exists(npc => npc.CellAt(x, y) == kind);
        if (!found && kind == 11) found = ClearsStep(Height, TerrainHeight((level.Column << 6) + x, (level.Row << 6) + y));
        return found;
    }

    /// <summary>Whether the point shuts out a mover that only kind 20 tiles would let by: a door or square, or else the edge or tiles of the level itself (original 0x580FD0).</summary>
    public bool ShutsOut(Board level, double x, double y) => !IsKind(level, 20, x, y) && (DoorAt(level, x, y) >= 0 || SquareAt(level, x, y) is not null || EdgeOrTileBlocks(level, false, x, y));

    /// <summary>Whether a mover is stopped: by an object, the cell or ground, or steep ground (original 0x581044).</summary>
    public bool StopsMover(Board level, double x, double y) => NpcAt(level, true, x, y) is not null || CellOrTileBlocks(level, true, x, y) || IsKind(level, 11, x, y);

    /// <summary>For a level standing for an object, whether its cell is closed; otherwise the edge and tile test (original 0x58142C).</summary>
    public bool CellOrTileBlocks(Board level, bool reach, double x, double y) => level.Owner is { } owner ? owner.CellAt(x, y) >= 20 : EdgeOrTileBlocks(level, reach, x, y);

    /// <summary>Whether the point is closed by the board's edge or tiles (0x581294).</summary>
    public bool EdgeOrTileBlocks(Board level, bool reach, double x, double y)
    {
        if (level.Owner is { } owner) return !owner.BoxContains(modes.Mode, x, y) || owner.CellAt(x, y) >= 20;
        if (GameKind == 5)
        {
            bool outside = !(x >= 0 && x < Board.Size && y >= 0 && y < Board.Size);
            if (reach && outside && Local is not null && level == Local.Current && Local.At(Coordinates.Floor(x), Coordinates.Floor(y)) is not null) return false;
            return outside;
        }
        if (GameKind is 1 or 2) return TileKinds.MatchesAlternate(TileReader.AtPoint(level, Local, GameKind, x, y, reach));
        return !TileReader.PointInList(level, Local, GameKind, Lists.OpenTiles, reach, x, y) && !TileReader.PointInList(level, Local, GameKind, Lists.Kind11, reach, x, y);
    }

    /// <summary>Whether anything stands at the point, ignoring the water-like kinds (0x5810A0).</summary>
    public bool IsOccupied(Board level, double x, double y) =>
        CharacterAt(level, x, y) is not null || NpcAt(level, true, x, y) is not null || DoorAt(level, x, y) >= 0 || SquareAt(level, x, y) is not null || EdgeOrTileBlocks(level, true, x, y);

    /// <summary>The test a line of sight uses (0x581128).</summary>
    public bool Blocks(Board level, double x, double y) => IsOccupied(level, x, y) || IsKind(level, 11, x, y) || IsKind(level, 3, x, y) || IsKind(level, 5, x, y);

    /// <summary>The same test without reaching past the edge (0x5811A4).</summary>
    public bool BlocksWithin(Board level, double x, double y) =>
        CharacterAt(level, x, y) is not null || NpcAt(level, true, x, y) is not null || DoorAt(level, x, y) >= 0 || SquareAt(level, x, y) is not null
        || EdgeOrTileBlocks(level, false, x, y) || IsKind(level, 11, x, y) || IsKind(level, 3, x, y) || IsKind(level, 5, x, y);

    /// <summary>Whether height less 0.3 reaches the ground, with 0.3 taken to extended precision as the original does.</summary>
    private static bool ClearsStep(double height, double ground)
    {
        double difference = height - 0.3, restored = difference - height;
        double error = (height - (difference - restored)) + (-0.3 - restored);
        return difference > ground || (difference == ground && error >= 1.1101e-17);
    }

    /// <summary>Every NPC covering the point, looking across the map when the player is in it, then among the neighbours of the player's level or in the level itself (0x57D598, 0x57D520).</summary>
    public List<Npc> NpcsAt(Board level, bool skipFlagged, double x, double y)
    {
        List<Npc> found = new();
        if (Local is null || MapBoard is null)
        {
            found.AddRange(level.Npcs.Where(npc => NpcCovers(npc, skipFlagged, x, y)));
            return found;
        }
        foreach (Npc npc in MapBoard.Npcs)
            if (NpcCovers(npc, skipFlagged, ((level.Column - npc.Column) << 6) + x, ((level.Row - npc.Row) << 6) + y)) found.Add(npc);
        if (level != Local.Current) found.AddRange(level.Npcs.Where(npc => NpcCovers(npc, skipFlagged, x, y)));
        else
            for (int column = 0; column < 3; column++)
                for (int row = 0; row < 3; row++)
                    if (Local.Around[column * 3 + row] is { } other)
                        found.AddRange(other.Npcs.Where(npc => NpcCovers(npc, skipFlagged, ((1 - column) << 6) + x, ((1 - row) << 6) + y)));
        return found;
    }

    private Npc? NpcIn(Board level, bool skipFlagged, double x, double y)
    {
        foreach (Npc npc in level.Npcs)
        {
            if (NpcCovers(npc, skipFlagged, x, y)) return npc;
        }
        return null;
    }
}

/// <summary>The server packets that put a picture or a burst at a place.</summary>
public static class EffectPackets
{
    /// <summary>Reads at least three characters, the place in half tiles, then a number whose low two bits are a style and the rest the time (at most six), then a picture name that gets ".gif" when it is lower case with no folder or extension; the picture is put in the map level and given the time (original 0x54D764).</summary>
    public static void Picture<T>(string body, bool blockedMode, T? mapLevel, Func<T, string, int, double, double, object?> put, Action<object, int> give) where T : class
    {
        if (blockedMode || body.Length < 3 || mapLevel is null) return;
        double x = (body[0] - 32) / 2.0, y = (body[1] - 32) / 2.0;
        int code = body[2] - 32, style = code % 4, time = Math.Min(code / 4, 6);
        string name = body.Length > 3 ? body[3..] : "";
        if (name.Length > 0 && name == WireValues.NameWithoutExtension(name)) name += ".gif";
        if (put(mapLevel, name, style, x, y) is { } thing) give(thing, time);
    }
}

/// <summary>Finding which picture of a list of placed pictures holds a cell.</summary>
public static class SheetFinder
{
    /// <summary>Of the placed pictures that hold the sixteen pixel cell at the spot, the one smaller than the best so far in both width and height wins, the first that holds it winning outright; the result is that picture, or the default when none holds it, and the spot made relative to the picture's place (original 0x52A8DC).</summary>
    public static (T? Picture, int X, int Y) Find<T, TSheet>(int x, int y, IEnumerable<TSheet> sheets, Func<TSheet, (int Width, int Height)?> size, Func<TSheet, int> left, Func<TSheet, int> top, Func<TSheet, T> picture, T? fallback) where TSheet : class
    {
        TSheet? best = null;
        (int Width, int Height) bestSize = default;
        foreach (TSheet sheet in sheets)
        {
            if (size(sheet) is not { } measured) continue;
            if (x < left(sheet) || measured.Width + left(sheet) < x + 16 || y < top(sheet) || measured.Height + top(sheet) < y + 16) continue;
            if (best is null || (measured.Width < bestSize.Width && measured.Height < bestSize.Height))
            {
                best = sheet;
                bestSize = measured;
            }
        }
        return best is null ? (fallback, x, y) : (picture(best), x - left(best), y - top(best));
    }

    /// <summary>What the found picture gives, in its image or its surface form, or nothing when there is no picture (original 0x52A9EC for the image and 0x52AA14 for the surface).</summary>
    public static TOut? Form<T, TOut>(T? picture, Func<T, TOut> convert) where T : class => picture is null ? default : convert(picture);
}

/// <summary>An object written into a snapshot level; a null script leaves it without one.</summary>
public sealed record SnapshotObject(string Image, double X, double Y, string? Script);

/// <summary>A thrown or shot item: its image row and the packed part of it.</summary>
public sealed record SnapshotShot(double X, double Y, uint Packed, int Row);

/// <summary>A bomb lying in the level.</summary>
public sealed record SnapshotBomb(double X, double Y, int Power);

/// <summary>A level object; a non null character script replaces its effects, and a hidden one only contributes its children.</summary>
public sealed record SnapshotSource(bool Included, string Image, double X, double Y, string? CharacterScript, (int X, int Y, int Width, int Height) Part, int Layer, bool NoBlock, double Zoom, int EffectMode, (double Red, double Green, double Blue, double Alpha) Color, IReadOnlyList<SnapshotObject> Children);

/// <summary>The moving things of a level as objects of a saved snapshot.</summary>
public static class SnapshotObjects
{
    private const string Open = "if (created) {\u00A7", End = ";\u00A7";

    /// <summary>The object that keeps showing a shot's picture (original 0x50EDA4).</summary>
    public static SnapshotObject Shot(SnapshotShot shot, Func<double, string> number)
    {
        uint packed = shot.Packed;
        string part = $"{(int)(packed >> 24) * 2 + shot.Row * 32},{(int)((packed >> 12) & 0xFFF) * 2 - 912},{(int)((packed >> 6) & 63) * 2},{(int)(packed & 63) * 2}";
        return new("ss_arrow.png", shot.X, shot.Y, Open + "  setimgpart ss_arrow.png," + part + End + "  drawoverplayer" + End + "  dontblock" + End + "  x = " + number(shot.X) + End + "  y = " + number(shot.Y) + End + "}");
    }

    /// <summary>A bomb that can still be carried (original 0x50EDA4).</summary>
    public static SnapshotObject Bomb(SnapshotBomb bomb) => new("ss_bomb.png", bomb.X, bomb.Y, Open + $"  setimgpart ss_bomb.png,0,{(bomb.Power - 1) * 32},32,32" + End + "  canbecarried" + End + "}");

    /// <summary>A level object with its picture part, layer and effects recreated by script (original 0x50EDA4).</summary>
    public static SnapshotObject From(SnapshotSource source, Func<double, string> number)
    {
        string image = Path.GetFileName(source.Image);
        if (source.CharacterScript is not null) return new(image, source.X, source.Y, source.CharacterScript);
        StringBuilder lines = new();
        if (source.Image.Length > 0 && source.Part.Width > 0 && source.Part.Height > 0) lines.Append($"  setimgpart {source.Image},{source.Part.X},{source.Part.Y},{source.Part.Width},{source.Part.Height}").Append(End);
        string layer = source.Layer switch { -1 => "drawunderplayer", 1 => "drawoverplayer", 2 => "drawovertrees", 9 => "drawaslight", _ => "" };
        if (layer.Length > 0) lines.Append("  ").Append(layer).Append(End);
        if (source.NoBlock) lines.Append("  dontblock").Append(End);
        if (source.Zoom != 1) lines.Append("  setzoomeffect ").Append(number(source.Zoom)).Append(End);
        if (source.EffectMode != 0) lines.Append($"  seteffectmode {source.EffectMode}").Append(End);
        if (source.Color != (1, 1, 1, 1)) lines.Append($"  setcoloreffect {number(source.Color.Red)},{number(source.Color.Green)},{number(source.Color.Blue)},{number(source.Color.Alpha)}").Append(End);
        return new(image, source.X, source.Y, lines.Length > 0 ? Open + lines + "}" : null);
    }

    /// <summary>Every added object in order: shots, bombs, the player, carried items, other characters, the bombs once more, then level objects each followed by its children (original 0x50EDA4).</summary>
    public static List<SnapshotObject> All(IReadOnlyList<SnapshotShot> shots, IReadOnlyList<SnapshotBomb> bombs, SnapshotObject player, IEnumerable<SnapshotObject> carried, IEnumerable<SnapshotObject> characters, IEnumerable<SnapshotSource> objects, Func<double, string> number)
    {
        List<SnapshotObject> all = new();
        foreach (SnapshotShot shot in shots) all.Add(Shot(shot, number));
        foreach (SnapshotBomb bomb in bombs) all.Add(Bomb(bomb));
        all.Add(player);
        all.AddRange(carried);
        all.AddRange(characters);
        foreach (SnapshotBomb bomb in bombs) all.Add(Bomb(bomb));
        foreach (SnapshotSource source in objects)
        {
            if (source.Included) all.Add(From(source, number));
            all.AddRange(source.Children);
        }
        return all;
    }

    /// <summary>Offers "snapshot_" before the level's file name, adds ".nw" to a name without an extension and saves (original 0x50EDA4).</summary>
    public static void Save(string levelFile, Func<string, string?> ask, Action<string> save)
    {
        if (ask("snapshot_" + Path.GetFileName(levelFile)) is { } file) save(Path.GetExtension(file).Length <= 1 ? file + ".nw" : file);
    }
}
