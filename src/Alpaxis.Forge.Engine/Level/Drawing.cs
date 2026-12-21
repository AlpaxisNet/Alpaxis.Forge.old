using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System;
using System.Linq;
using Alpaxis.Forge.Engine.Script;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>Where the view of the game stands so that the player is in its middle (original 0x52B94C).</summary>
public static class CameraFollow
{
    private const double Tile = 16, Level = 64;

    /// <summary>One direction of the view in tiles: the focus and the half of the view, each rounded down to a pixel with the original's small bias, taken apart; then held inside the level unless a neighbouring level lies before or after it. A view wider than a level keeps the level's far edge from showing a gap when none is before it, and any other keeps the near edge at nothing and the far edge no further than the level less the view.</summary>
    public static double Offset(double focus, double view, bool neighbourBefore, bool neighbourAfter)
    {
        double offset = (RoundToPixel(focus * Tile) - RoundToPixel(view / 2 * Tile)) / Tile;
        if (!neighbourBefore)
        {
            if (view > Level && !neighbourAfter) offset = Math.Max(offset, Level - view);
            else if (offset < 0) offset = 0;
        }
        if (!neighbourAfter)
        {
            if (view > Level && !neighbourBefore) offset = Math.Min(offset, 0);
            else if (Level - view < offset) offset = Level - view;
        }
        return offset;
    }

    private static int RoundToPixel(double value) => Coordinates.Floor(value);
}

/// <summary>A node of the eight way colour tree.</summary>
public sealed class ColorTreeNode
{
    /// <summary>Pixel count and channel sums.</summary>
    public int Count, Red, Green, Blue;
    public readonly ColorTreeNode?[] Children = new ColorTreeNode?[8];
    public readonly bool Leaf;
    public readonly ColorTreeNode? Next;

    /// <summary>A node at the deepest level is a leaf and is counted; others join their level's list of nodes that can be merged (original 0x4E95C0).</summary>
    public ColorTreeNode(int level, int depth, ref int leaves, ColorTreeNode?[] reducible)
    {
        Leaf = level == depth;
        if (Leaf) leaves++;
        else
        {
            Next = reducible[level];
            reducible[level] = this;
        }
    }
}

internal static class Coordinates
{
    /// <summary>Rounds down after a small bias; values outside the integer range give the minimum (0x5045BC).</summary>
    public static int Floor(double value) => ScriptMath.Round(value);
}

/// <summary>Putting level objects in the order they are drawn.</summary>
public static class DepthOrder
{
    /// <summary>The same object is level with itself; otherwise the first keys decide, then the second where those are equal, then the third where those are, and last the objects' identities; minus one, nothing or one (original 0x52A208).</summary>
    public static int Compare<T>(T first, T second, Func<T, double> key, Func<T, double> next, Func<T, double> last, Func<T, long> identity) where T : class
    {
        if (ReferenceEquals(first, second)) return 0;
        double a = key(first), b = key(second);
        if (a == b) (a, b) = (next(first), next(second));
        if (a == b) (a, b) = (last(first), last(second));
        if (a == b) (a, b) = (identity(first), identity(second));
        return a < b ? -1 : a > b ? 1 : 0;
    }
}

/// <summary>Marking cells of a drawn grid to be painted again.</summary>
public static class DirtyCells
{
    /// <summary>For each of the rows by columns cells from a start, skips those the test accepts and marks a sixteen pixel square at the row's place, which for every column of the row is the same one because the original takes its place from the row alone (original 0x52AF28).</summary>
    public static void Mark(int first, int second, int columns, int rows, int offsetFirst, int offsetSecond, Func<int, int, bool> skip, Action<int, int, int, int> mark)
    {
        for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
                if (!skip(first + row, second + column)) mark((first + row - offsetFirst) * 16, (second + row - offsetSecond) * 16, 16, 16);
    }
}

/// <summary>The point above a player that labels and the view hang from.</summary>
public static class FocusPoint
{
    private const double Unset = -1000, Across = 1.5, Down = 3;

    /// <summary>One and a half tiles past the fixed focus, else what the player rides, else the player (original 0x52B820).</summary>
    public static double X(double focus, int column, double? carrier, double drawn) => (focus >= Unset ? focus - (column << 6) : carrier ?? drawn) + Across;

    /// <summary>The same downwards, taking the raised ground off whichever position is used (original 0x52B89C).</summary>
    public static double Y(double focusX, double focusY, int row, Func<double, double, double> height, (double Y, double Lift)? carrier, double drawn, double lift) =>
        (focusY >= Unset ? focusY - (row << 6) - height(focusX + Across, focusY + Down) : carrier is { } ride ? ride.Y - ride.Lift : drawn - lift) + Across;
}

/// <summary>The pieces a bordered box is built from, each at a sprite number and a pixel place.</summary>
public static class FrameLayout
{
    private const int Tile = 16;

    /// <summary>The sprites of a box of the given size in tiles at a place: the four corners (0x60 to 0x63), the top and bottom edges one tile at a time (0x64, 0x65) and the left and right edges two tiles at a time (0x66, 0x67). The two filled inner rectangles the original also paints are left to the renderer (original 0x53A24C).</summary>
    public static List<(int Sprite, int X, int Y)> Pieces(int x, int y, int height, int width)
    {
        List<(int, int, int)> pieces = new();
        int right = x + (width - 1) * Tile, bottom = y + (height - 2) * Tile;
        for (int step = 1; step <= width - 2; step++) pieces.Add((0x64, x + step * Tile, y));
        for (int step = 1; step <= (height - 3) / 2; step++) pieces.Add((0x66, x, y + step * 2 * Tile));
        for (int step = 1; step <= (height - 3) / 2; step++) pieces.Add((0x67, right, y + step * 2 * Tile));
        for (int step = 1; step <= width - 2; step++) pieces.Add((0x65, x + step * Tile, bottom));
        pieces.AddRange(new[] { (0x60, x, y), (0x61, right, y), (0x62, x, bottom), (0x63, right, bottom) });
        return pieces;
    }
}

/// <summary>A piece of the status picture to draw: where it goes on the screen and which part of the picture it is.</summary>
public readonly record struct HudSprite(int X, int Y, int SourceX, int SourceY, int Width, int Height);

/// <summary>A key name written over the display: its size in points, where it goes and whether it is the white one or the black shadow behind it.</summary>
public readonly record struct HudLabel(string Text, int Size, int X, int Y, bool White);

/// <summary>What the heads-up display shows.</summary>
public sealed class HudState
{
    /// <summary>Which parts show: 1 and 2 and 4 and 8 and 16 and 32 and more.</summary>
    public int Parts { get; set; }
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public double Hearts { get; set; }
    public int MaxHearts { get; set; }
    public int Rupees { get; set; }
    public int Bombs { get; set; }
    public int Darts { get; set; }
    public bool WeaponsEnabled { get; set; }
    public int Alignment { get; set; }
    public int MagicPoints { get; set; }
    public bool Marked { get; set; }
    /// <summary>Whether players cannot be hurt here, shown as a crossed out sword.</summary>
    public bool NoKilling { get; set; }
    /// <summary>Whether the level is a sparring zone, shown as its label (level +0x54, 0x53BB28).</summary>
    public bool Sparring { get; set; }
}

/// <summary>Where the parts of the heads-up display go, as the original draws them from its status picture (original 0x53B260).</summary>
public static class HudLayout
{
    private const int Hearts = 0x20, Rupees = 4, Bombs = 8, Darts = 0x10, OffsetX = 0x118, OffsetY = 0x30, DigitWidth = 14, DigitHeight = 16, DigitRow = 0x51, DigitStep = 12;
    private static readonly int[] Rows = { 5, 11, 16, 22, 27 };

    /// <summary>The key names written on the buttons and beside them, each as a black shadow then the white text; a name of two letters is set smaller and one of more smaller still, and moved down by half of what its height falls short of the full size (original 0x53B260, in Helvetica bold).</summary>
    public static List<HudLabel> Labels(HudState state, Func<int, string> keyName, Func<int, int> fontHeight)
    {
        List<HudLabel> labels = new();
        if ((state.Parts & 1) == 0) return labels;
        int x = state.Left + 0xf, y = state.Top + 0xf + 0x11;
        for (int slot = 0; slot < 3; slot++)
        {
            string text = keyName(6 - slot);
            int size = text.Length > 2 ? 0xf : text.Length == 2 ? 0x14 : 0x1a, top = y + (text.Length > 1 ? (0x1a - fontHeight(size)) / 2 : 0);
            labels.Add(new HudLabel(text, size, x + slot * 0x41 + 2, top + 1, false));
            labels.Add(new HudLabel(text, size, x + slot * 0x41 + 1, top, true));
            if (!state.WeaponsEnabled) break;
        }
        if (state.WeaponsEnabled)
        {
            string text = keyName(9);
            labels.Add(new HudLabel(text, 0xa, x + 0x84, state.Top + 0xf + 0xd, false));
            labels.Add(new HudLabel(text, 0xa, x + 0x83, state.Top + 0xf + 0xc, true));
        }
        return labels;
    }

    /// <summary>The hearts, then the rupee, bomb and dart counts, whichever the parts ask for.</summary>
    public static List<HudSprite> Counters(HudState state)
    {
        List<HudSprite> sprites = new();
        if ((state.Parts & 2) > 0) sprites.Add(new HudSprite(state.Left + 0x112, state.Top + 0x1e, 0x50, 0x21, 0x78, 0x10));
        if ((state.Parts & 1) > 0) AddButtons(state, sprites);
        if ((state.Parts & 0x40) > 0) AddAlignment(state, sprites);
        if ((state.Parts & 0x80) > 0 && state.WeaponsEnabled && state.MagicPoints > 0) AddMagic(state, sprites);
        if ((state.Parts & Hearts) > 0) AddHearts(state, sprites);
        if ((state.Parts & Rupees) > 0) AddRupees(state, sprites);
        if ((state.Parts & Bombs) > 0) AddPair(state, state.Bombs, 0x2e, sprites);
        if ((state.Parts & Darts) > 0) AddPair(state, state.Darts, 0x5e, sprites);
        return sprites;
    }

    private static void AddButtons(HudState state, List<HudSprite> sprites)
    {
        sprites.Add(new HudSprite(state.Left + 0xf, state.Top + 0x1e, 0xca, 0, 0x16, 0x21));
        if (!state.WeaponsEnabled) return;
        sprites.Add(new HudSprite(state.Left + 0xf + 0x41, state.Top + 0x1e, 0xca, 0, 0x16, 0x21));
        sprites.Add(new HudSprite(state.Left + 0xf + 0x82, state.Top + 0x1e, 0xca, 0, 0x16, 0x21));
    }

    private static void AddAlignment(HudState state, List<HudSprite> sprites)
    {
        int x = state.Left + 0xf, y = state.Top + 0x41;
        sprites.Add(new HudSprite(x, y, 0, 0x61, 0x82, 0x16));
        sprites.Add(new HudSprite(x + 0x16, y + 6, 0, 0x77, state.Alignment, 0xa));
        if (state.Sparring) sprites.Add(new HudSprite(x + 0x13, y + 3, 0, 0x81, 0x6a, 0x10));
        if (state.NoKilling) sprites.Add(new HudSprite(x + 0x87, y + 4, 0xb0, 0x3c, 0xe, 0xe));
        if (state.Marked) sprites.Add(new HudSprite(x + 0x9a, y + 4, 0xbe, 0x3c, 0xe, 0xe));
    }

    private static void AddMagic(HudState state, List<HudSprite> sprites)
    {
        int x = state.Left + 0xf, y = state.Top + 0x41 + 0x19;
        sprites.Add(new HudSprite(x, y, 0, 0x31, 0x82, 0x16));
        sprites.Add(new HudSprite(x + 0x16, y + 6, 0, 0x47, state.MagicPoints, 0xa));
    }

    private static void AddHearts(HudState state, List<HudSprite> sprites)
    {
        int baseX = state.Width - 0xc6, baseY = 0x18;
        bool few = Rows[0] - 1 >= state.Hearts;
        if (!few && Rows[0] + 1 > state.Hearts) baseY += 10;
        for (int heart = 0; heart < state.MaxHearts; heart++)
        {
            int shown = heart <= state.Hearts - 1 ? 0 : heart < state.Hearts ? 1 : -1;
            if (shown < 0) return;
            if (few)
            {
                sprites.Add(new HudSprite(state.Left + baseX + heart * 45, state.Top + baseY, shown * 40, 0, 40, 44));
                continue;
            }
            int x = heart * 0x23 + baseX, y = baseY;
            for (int row = 4; row >= 0; row--)
            {
                if (heart < Rows[row]) continue;
                x = (heart - Rows[row]) * 0x23 + baseX + Coordinates.Floor((row + 1) * 17.5) - 0x23;
                y = (row + 1) * 20 + baseY;
                break;
            }
            sprites.Add(new HudSprite(state.Left + x, state.Top + y, shown * 31 + 0x50, 0, 31, 33));
        }
    }

    private static void AddRupees(HudState state, List<HudSprite> sprites)
    {
        int[] digits = new int[7];
        int first = 6, rest = state.Rupees;
        for (int at = 6; at >= 0; at--)
        {
            digits[at] = rest % 10;
            if (digits[at] > 0) first = at;
            rest /= 10;
        }
        int shift = (7 - first) * 12 / 2;
        for (int at = first; at < 7; at++) sprites.Add(Digit(digits[at], state.Left + OffsetX - shift + (at - first) * DigitStep, state.Top + OffsetY));
    }

    private static void AddPair(HudState state, int value, int offset, List<HudSprite> sprites)
    {
        sprites.Add(Digit(value / 10, state.Left + OffsetX + offset, state.Top + OffsetY));
        sprites.Add(Digit(value % 10, state.Left + OffsetX + offset + DigitStep, state.Top + OffsetY));
    }

    private static HudSprite Digit(int digit, int x, int y) => new(x, y, digit * DigitWidth, DigitRow, DigitWidth, DigitHeight);
}

/// <summary>What a cached picture's drawing surface says about itself.</summary>
public readonly record struct SurfaceUse(int Kind, int Width, int Height);

/// <summary>A cached picture by name.</summary>
public sealed record CachedImage(string Name, SurfaceUse? Surface, bool FlagA, bool FlagB);

/// <summary>Finding and comparing the pictures already read.</summary>
public static class ImageCache
{
    /// <summary>The first picture whose name is the given one without regard to case (original 0x584AD0).</summary>
    public static CachedImage? Find(IEnumerable<CachedImage> images, string name)
    {
        foreach (CachedImage image in images)
            if (string.Equals(image.Name, name, StringComparison.OrdinalIgnoreCase)) return image;
        return null;
    }

    /// <summary>Whether another picture can share this one's surface: the same name, a surface that is a plain one or unsized, and the same flags (original 0x584BDC).</summary>
    public static bool Shares(CachedImage image, CachedImage? other)
    {
        if (other is null || !string.Equals(image.Name, other.Name, StringComparison.OrdinalIgnoreCase) || image.Surface is not { } surface) return false;
        if (surface.Kind != 1 && (surface.Height != -1 || surface.Width != -1)) return false;
        return image.FlagA == other.FlagA && image.FlagB == other.FlagB;
    }
}

/// <summary>Something drawn in order of its depth, belonging to a place among the surrounding levels.</summary>
public interface ILayered
{
    double Depth { get; }
    (int Column, int Row) Place { get; }
    void Draw();
}

/// <summary>Drawing the things of one band of depths.</summary>
public static class LayerPass
{
    /// <summary>Draws those from the low depth up to but not including the high one, naming each one's place unless on a world map; a failing one is passed over and the middle place is named after (original 0x52A7E4).</summary>
    public static void Draw(IEnumerable<ILayered?> items, double low, double high, bool onMap, Action<int, int> name)
    {
        name(1, 1);
        foreach (ILayered? item in items)
        {
            if (item is null) continue;
            double depth = item.Depth;
            if (depth < low || depth >= high) continue;
            if (!onMap) name(item.Place.Column, item.Place.Row);
            try { item.Draw(); }
            catch (Exception) { }
        }
        name(1, 1);
    }
}

/// <summary>A bordered line of picture font text shown across the view while the player is in a special state.</summary>
public static class MessageBox
{
    private const double Switch = 14.0;
    private const int Upper = 0x80, Lower = 0x100, Rows = 5, FixedWidth = 7, FixedMargin = 0x70;

    /// <summary>The frame and the glyphs of a box: the box sits high when the player stands below fourteen tiles down the view and low otherwise, its text blank, the words, blank, one glyph a tile starting a tile in and sixteen pixels down; a letter with no glyph gives none.</summary>
    private static (List<(int Sprite, int X, int Y)> Frame, List<(int Glyph, int X, int Y)> Glyphs) Build(int x, int widthTiles, double playerScreenY, string words)
    {
        int y = playerScreenY > Switch ? Upper : Lower;
        string padded = " " + words + " ";
        List<(int, int, int)> glyphs = new();
        for (int at = 1; at <= padded.Length; at++)
            if (SpriteFont.Index(padded[at - 1]) is var glyph and >= 0) glyphs.Add((glyph, x + at * 16, y + 0x10));
        return (FrameLayout.Pieces(x, y, Rows, widthTiles), glyphs);
    }

    /// <summary>The box of the fixed seven tiles, centred by the view less 0x70 pixels (original 0x53AADC, whose words are the game's "End").</summary>
    public static (List<(int Sprite, int X, int Y)> Frame, List<(int Glyph, int X, int Y)> Glyphs) Fixed(int viewWidth, double playerScreenY, string words) =>
        Build(Coordinates.Floor((viewWidth - FixedMargin) / 2.0), FixedWidth, playerScreenY, words);

    /// <summary>The box as wide as its words and a blank on each side, centred in the view (original 0x53AC70).</summary>
    public static (List<(int Sprite, int X, int Y)> Frame, List<(int Glyph, int X, int Y)> Glyphs) Fitted(int viewWidth, double playerScreenY, string words)
    {
        int tiles = words.Length + 2 + 2;
        return Build(Coordinates.Floor((viewWidth - tiles * 16) / 2.0), tiles, playerScreenY, words);
    }
}

/// <summary>Small pieces of reading animated picture files.</summary>
public static class PngMath
{
    /// <summary>Of left, up and upper left, the one nearest to left plus up less upper left (original 0x58AE10).</summary>
    public static int Paeth(int left, int up, int upperLeft)
    {
        int guess = left + up - upperLeft, a = Math.Abs(guess - left), b = Math.Abs(guess - up), c = Math.Abs(guess - upperLeft);
        if (b >= a && c >= a) return left;
        return c >= b ? up : upperLeft;
    }

    /// <summary>Undoes one line's filter in place; with no line before, only the left filter applies (original 0x58AE60).</summary>
    public static void Unfilter(int filter, Span<byte> line, ReadOnlySpan<byte> before, int pixel)
    {
        if (filter == 1)
        {
            for (int at = pixel; at < line.Length; at++) line[at] += line[at - pixel];
            return;
        }
        if (before.IsEmpty || filter is < 2 or > 4) return;
        for (int at = 0; at < line.Length; at++)
        {
            int left = at >= pixel ? line[at - pixel] : 0, up = before[at], upperLeft = at >= pixel ? before[at - pixel] : 0;
            line[at] += (byte)(filter == 2 ? up : filter == 3 ? (at >= pixel ? (left + up) >> 1 : up >> 1) : at >= pixel ? Paeth(left, up, upperLeft) : up);
        }
    }

    /// <summary>Bytes of one pixel: the depth, three times for colour pictures, rounded up to whole bytes (the bit count of original 0x58A1F8 as 0x58AE60 rounds it).</summary>
    public static int PixelBytes(int depth, int colourType) => ((colourType == 2 ? depth * 3 : depth) + 7) / 8;

    /// <summary>Original 0x58B100.</summary>
    public static void Write(Span<byte> to, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(to[at..], value);

    /// <summary>Original 0x58A394.</summary>
    public static uint Read(ReadOnlySpan<byte> from, int at) => BinaryPrimitives.ReadUInt32BigEndian(from[at..]);
}

/// <summary>Writes pictures as PNG files.</summary>
public static class PngWriter
{
    private static readonly uint[] Table = MakeTable();

    private static uint[] MakeTable()
    {
        uint[] table = new uint[256];
        for (uint at = 0; at < 256; at++)
        {
            uint value = at;
            for (int bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? value >> 1 ^ 0xEDB88320 : value >> 1;
            table[at] = value;
        }
        return table;
    }

    /// <summary>The check sum of a chunk's name and data (original 0x58B138, 0x58B170, 0x58B1B8).</summary>
    public static uint Check(ReadOnlySpan<byte> data)
    {
        uint value = uint.MaxValue;
        foreach (byte one in data) value = value >> 8 ^ Table[(value ^ one) & 255];
        return ~value;
    }

    /// <summary>A full colour picture from rows of red, green and blue bytes, top row first (original 0x58B1D0).</summary>
    public static byte[] TrueColour(int width, int height, ReadOnlySpan<byte> pixels)
    {
        byte[] lines = new byte[(width * 3 + 1) * height];
        for (int row = 0; row < height; row++) pixels.Slice(row * width * 3, width * 3).CopyTo(lines.AsSpan(row * (width * 3 + 1) + 1));
        return File(width, height, 2, default, lines);
    }

    /// <summary>A palette picture cut from a larger sheet of one byte pixels, with at most 256 colours (original 0x58B4F8).</summary>
    public static byte[] Indexed(int width, int height, ReadOnlySpan<byte> palette, ReadOnlySpan<byte> sheet, int stride, int left, int top)
    {
        byte[] lines = new byte[(width + 1) * height];
        for (int row = 0; row < height; row++) sheet.Slice(left + (top + row) * stride, width).CopyTo(lines.AsSpan(row * (width + 1) + 1));
        return File(width, height, 3, palette[..(Math.Min(palette.Length / 3, 256) * 3)], lines);
    }

    private static byte[] File(int width, int height, byte colourType, ReadOnlySpan<byte> palette, byte[] lines)
    {
        MemoryStream file = new();
        file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        byte[] header = new byte[13];
        PngMath.Write(header, 0, (uint)width);
        PngMath.Write(header, 4, (uint)height);
        (header[8], header[9]) = ((byte)8, colourType);
        Chunk(file, "IHDR"u8, header);
        if (!palette.IsEmpty) Chunk(file, "PLTE"u8, palette);
        MemoryStream packed = new();
        using (ZLibStream stream = new(packed, CompressionLevel.Optimal, true)) stream.Write(lines);
        Chunk(file, "IDAT"u8, packed.ToArray());
        Chunk(file, "IEND"u8, default);
        return file.ToArray();
    }

    private static void Chunk(MemoryStream file, ReadOnlySpan<byte> name, ReadOnlySpan<byte> data)
    {
        byte[] made = new byte[data.Length + 12];
        PngMath.Write(made, 0, (uint)data.Length);
        name.CopyTo(made.AsSpan(4));
        data.CopyTo(made.AsSpan(8));
        PngMath.Write(made, data.Length + 8, Check(made.AsSpan(4, data.Length + 4)));
        file.Write(made);
    }
}

/// <summary>Finding the things of a level at a point.</summary>
public static class PointSearch
{
    /// <summary>The first two by two thing covering the point that is not passed over, or -1 (original 0x57DA18, 0x57DA98).</summary>
    public static int Square<T>(IReadOnlyList<T> things, Func<T, (double X, double Y)> place, Func<T, bool> passed, double x, double y)
    {
        for (int at = 0; at < things.Count; at++)
        {
            if (passed(things[at])) continue;
            (double left, double top) = place(things[at]);
            if (x >= left && x <= left + 2 && y >= top && y <= top + 2) return at;
        }
        return -1;
    }

    /// <summary>The first two wide, one high thing at a whole tile covering the point, or -1 (original 0x57DB18).</summary>
    public static int Wide<T>(IReadOnlyList<T> things, Func<T, (int X, int Y)> place, double x, double y)
    {
        for (int at = 0; at < things.Count; at++)
        {
            (int left, int top) = place(things[at]);
            if (x >= left && x <= left + 2 && y >= top && y <= top + 1) return at;
        }
        return -1;
    }

    /// <summary>Takes away everything within half a tile of the point both ways (original 0x57DB98).</summary>
    public static void RemoveNear<T>(List<T> things, Func<T, (double X, double Y)> place, double x, double y) => things.RemoveAll(thing =>
    {
        (double left, double top) = place(thing);
        return Math.Abs(Half(x) - Half(left)) <= 1 && Math.Abs(Half(y) - Half(top)) <= 1;
    });

    /// <summary>Takes away everything at the same half tile, then reports the spot when asked, found or not (original 0x57F6F0).</summary>
    public static void TakeAndTell<T>(List<T> things, Func<T, (double X, double Y)> place, double x, double y, Action? tell)
    {
        things.RemoveAll(thing => Same(place(thing), x, y));
        tell?.Invoke();
    }

    /// <summary>Takes away everything at the same half tile, reporting once and only when something went (original 0x57FF38).</summary>
    public static void TakeTellingIfFound<T>(List<T> things, Func<T, (double X, double Y)> place, double x, double y, Action? tell)
    {
        if (things.RemoveAll(thing => Same(place(thing), x, y)) > 0) tell?.Invoke();
    }

    private static bool Same((double X, double Y) at, double x, double y) => Half(x) == Half(at.X) && Half(y) == Half(at.Y);

    private static int Half(double value) => Coordinates.Floor(value * 2 + 0.5);
}

/// <summary>A rectangle by its edges: the right and bottom edges are the first column and row outside it.</summary>
public readonly record struct Edges(int Left, int Top, int Right, int Bottom)
{
    /// <summary>The part shared with another rectangle, or nothing when they only touch or are apart.</summary>
    public Edges? Overlap(Edges other)
    {
        Edges shared = new(Math.Max(Left, other.Left), Math.Max(Top, other.Top), Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));
        return shared.Left < shared.Right && shared.Top < shared.Bottom ? shared : null;
    }
}

/// <summary>Taking a rectangle out of a set of rectangles.</summary>
public static class RectRegion
{
    /// <summary>The rectangles left after a hole is cut from each: one that misses the hole stays whole; one that meets it gives up to four strips, the part above, then the part left of the hole, the part right of it and the part below (original 0x5427A8).</summary>
    public static List<Edges> Subtract(IEnumerable<Edges> rectangles, Edges hole)
    {
        List<Edges> left = new();
        foreach (Edges r in rectangles)
        {
            if (r.Overlap(hole) is not { } cut)
            {
                left.Add(r);
                continue;
            }
            if (r.Top < cut.Top) left.Add(new Edges(r.Left, r.Top, r.Right, cut.Top));
            if (r.Left < cut.Left) left.Add(new Edges(r.Left, cut.Top, cut.Left, cut.Bottom));
            if (r.Right > cut.Right) left.Add(new Edges(cut.Right, cut.Top, r.Right, cut.Bottom));
            if (r.Bottom > cut.Bottom) left.Add(new Edges(r.Left, cut.Bottom, r.Right, r.Bottom));
        }
        return left;
    }
}

/// <summary>The colour a script lays over the whole screen.</summary>
public static class ScreenEffect
{
    /// <summary>Adds the colour to what is shown, which keeps one less the alpha of itself, unless all four are zero (original 0x586CB8).</summary>
    public static void Apply(Span<uint> pixels, double red, double green, double blue, double alpha)
    {
        if (red == 0 && green == 0 && blue == 0 && alpha == 0) return;
        static int Part(double value) => (int)(Math.Clamp(value, 0, 1) * 255);
        int r = Part(red), g = Part(green), b = Part(blue), keep = 255 - Part(alpha);
        for (int at = 0; at < pixels.Length; at++)
        {
            uint value = pixels[at];
            int Mix(int shift, int added) => Math.Min(255, added + ((int)(value >> shift & 255) * keep + 127) / 255) << shift;
            pixels[at] = value & 0xFF000000 | (uint)(Mix(16, r) | Mix(8, g) | Mix(0, b));
        }
    }
}

/// <summary>Where a spot of the world lies on the screen.</summary>
public static class ScreenPlace
{
    /// <summary>One direction: the world spot less the map cell's offset of sixty four tiles each, in sixteen pixel tiles rounded down, less the view's start rounded the same way (original 0x53837C).</summary>
    public static int Pixels(double world, int cell, double view) => Coordinates.Floor((world - (cell << 6)) * 16) - Coordinates.Floor(view * 16);

    /// <summary>The offset an item is drawn at by the kind of its owner: one, two and three give sixteen, thirty two and forty eight, any other none (original 0x576E74).</summary>
    public static int ItemOffset(int kind) => kind switch { 1 => 0x10, 2 => 0x20, 3 => 0x30, _ => 0 };

    /// <summary>Both directions at once, the horizontal spot first (original 0x5385EC, which hands the pair on to the sprite drawing with its own four values).</summary>
    public static (int X, int Y) Spot(double worldX, double worldY, double viewX, double viewY, int column, int row) => (Pixels(worldX, column, viewX), Pixels(worldY, row, viewY));
}

/// <summary>Keeping the scrolled part of a picture inside it.</summary>
public static class ScrollClamp
{
    /// <summary>The scroll offset for one direction: no further than the picture's end less the view and not below zero, and a picture smaller than the view is centred, the half rounded toward zero (original 0x5381AC).</summary>
    public static int Offset(int scroll, int picture, int view)
    {
        if (picture - view < scroll) scroll = picture - view;
        if (scroll < 0) scroll = 0;
        return picture < view ? (picture - view) / 2 : scroll;
    }
}

/// <summary>A loaded picture that can take another palette.</summary>
public interface IRepaintable
{
    void UsePalette(byte[] palette);
    void Realize();
}

/// <summary>Spreading a changed palette over the main picture and the level pictures.</summary>
public static class SharedPalette
{
    private static void Paint(IRepaintable picture, byte[] palette)
    {
        picture.UsePalette(palette);
        picture.Realize();
    }

    /// <summary>A script's new palette: loads the named picture's palette when it differs and can be found and read, spreads it, then refreshes (original 0x4EB764).</summary>
    public static void Load(IRepaintable? main, ref string applied, string name, System.Func<string, string> find, System.Func<string, byte[]?> read, IEnumerable<IRepaintable?> others, System.Action refresh)
    {
        if (main is null || applied == name) return;
        string path = find(name);
        if (path.Length == 0 || read(path) is not { } palette) return;
        Apply(main, ref applied, name, palette, others);
        refresh();
    }

    /// <summary>Only when the wanted palette differs from the one applied, repaints the main picture and every loaded one (original 0x514740).</summary>
    public static void Apply(IRepaintable? main, ref string applied, string wanted, byte[] palette, IEnumerable<IRepaintable?> others)
    {
        if (main is null || applied == wanted) return;
        applied = wanted;
        Paint(main, palette);
        foreach (IRepaintable? other in others)
            if (other is not null) Paint(other, palette);
    }
}

/// <summary>What a script-shown thing shows.</summary>
public enum ShowKind { Picture, Animation, Text, Polygon, Particles }

/// <summary>The content of a script-shown thing: only what belongs to its kind is kept.</summary>
public sealed class ShowContent
{
    public ShowKind Kind { get; private set; }

    /// <summary>The picture's name, when a picture.</summary>
    public string Picture { get; private set; } = "";

    public string Animation { get; private set; } = "";

    public string Text { get; private set; } = "";

    public double[]? Points { get; set; }

    public object? Emitter { get; set; }

    public bool Visible { get; private set; } = true;

    /// <summary>Original 0x562124.</summary>
    public void ShowPicture(string name)
    {
        Become(ShowKind.Picture);
        Picture = name;
    }

    /// <summary>Original 0x5621B8.</summary>
    public void ShowAnimation(string name)
    {
        Become(ShowKind.Animation);
        Animation = name;
    }

    /// <summary>Original 0x562214.</summary>
    public void ShowText(string text)
    {
        Become(ShowKind.Text);
        Text = text;
    }

    /// <summary>How a polygon is drawn: two or three, anything else becomes two.</summary>
    public int PolygonStyle { get; private set; } = 2;

    /// <summary>Shows a polygon with a style, keeping only styles two and three (original 0x562358).</summary>
    public void ShowPolygon(int style)
    {
        PolygonStyle = style is 2 or 3 ? style : 2;
        Become(ShowKind.Polygon);
    }

    /// <summary>Drops whatever belongs to other kinds and shows again (original 0x561DC8).</summary>
    public void Become(ShowKind kind)
    {
        Kind = kind;
        if (kind != ShowKind.Text) Text = "";
        if (kind != ShowKind.Animation) Animation = "";
        if (kind != ShowKind.Picture) Picture = "";
        if (kind != ShowKind.Polygon) Points = null;
        if (kind != ShowKind.Particles) Emitter = null;
        Visible = true;
    }
}

/// <summary>The proportional alphabet sign and message text is drawn with (the string at 0x53A8B0).</summary>
public static class SignFont
{
    public const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!?-.,#>()#####\"####':/~&### <####;";
    private static readonly int[] HalfWidths = { 6, 6, 6, 6, 6, 6, 6, 6, 3, 6, 6, 6, 7, 6, 6, 6, 6, 6, 6, 7, 6, 7, 7, 7, 7, 6, 6, 6, 6, 6, 6, 6, 6, 6, 3, 5, 6, 3, 7, 6, 6, 6, 6, 5, 6, 6, 6, 7, 7, 7, 7, 6, 6, 4, 6, 6, 6, 6, 6, 6, 6, 6, 3, 7, 6, 4, 4, 6, 6, 6, 6, 6, 6, 6, 8, 8, 5, 7, 7, 7, 7, 4, 3, 7, 8, 7, 8, 8, 8, 4, 6, 8, 8, 8, 8, 6 };

    /// <summary>How far a glyph moves the pen: twice its entry in the table at 0x5916D4.</summary>
    public static int Advance(int glyph) => 2 * HalfWidths[glyph];

    public static int Index(char character) => Alphabet.IndexOf(character);

    private const string SymbolLetters = "ABXYudlrhxyz4.";
    private static readonly int[] SymbolGlyphs = { 91, 92, 93, 94, 77, 78, 79, 80, 74, 75, 71, 72, 73, 87, 88, 67 }, SymbolStarts = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 15 }, SymbolCounts = { 1, 1, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 2, 1 };

    /// <summary>The glyphs of a line as 0x53A50C picks them: "#" and a symbol letter gives the button glyphs, "#i" and a picture number is passed over, any other "#" is drawn itself.</summary>
    public static List<int> Glyphs(string line)
    {
        List<int> glyphs = new();
        for (int at = 0; at < line.Length; at++)
        {
            if (line[at] != '#')
            {
                if (Index(line[at]) is >= 0 and var glyph) glyphs.Add(glyph);
                continue;
            }
            if (++at >= line.Length) break;
            if (line[at] == 'i') at++;
            else if (SymbolLetters.IndexOf(line[at]) is >= 0 and var symbol) glyphs.AddRange(SymbolGlyphs.AsSpan(SymbolStarts[symbol], SymbolCounts[symbol]).ToArray());
            else
            {
                glyphs.Add(0x56);
                at--;
            }
        }
        return glyphs;
    }
}

/// <summary>The picture font the game writes its message boxes in: letters.png is sixteen glyphs across, each sixteen wide and thirty two tall.</summary>
public static class SpriteFont
{
    public const int GlyphWidth = 16, GlyphHeight = 32, Columns = 16;

    /// <summary>The characters in the order of the glyphs, as the original holds them (the data at 0x53AC0C).</summary>
    public const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!?-.,#>()#####\"###";

    /// <summary>The place of a character among the glyphs, or minus one when it has none (the position in the alphabet less one).</summary>
    public static int Index(char character) => Alphabet.IndexOf(character);

    /// <summary>Where a glyph lies in the picture: its column across sixteen, its row down in steps of thirty two (original 0x538FC0).</summary>
    public static (int X, int Y) Source(int glyph) => (glyph % Columns * GlyphWidth, glyph / Columns * GlyphHeight);
}

/// <summary>Drawing a sprite shifted by the size entry of its table.</summary>
public static class SpriteOffsets
{
    /// <summary>Draws the sprite at a place moved back by the entry's high part for x and its low part for y, each in tiles (original 0x5382C8).</summary>
    public static void Draw(IActorCanvas canvas, SlotList sizes, int id, double x, double y, SpriteOwner owner)
    {
        int entry = sizes.Number(id);
        canvas.Sprite(id, x - (entry >> 6 & 0x3F) * 2 / 16.0 / 2, y - (entry & 0x3F) * 2 / 16.0 / 2, owner);
    }
}

/// <summary>What a named picture of an animation stands for.</summary>
public static class SpriteRole
{
    private static readonly string[] Named = { "BODY", "HEAD", "SHIELD", "SWORD", "HORSE", "SPRITES", "PICS" };

    /// <summary>One for BODY, two for HEAD, three SHIELD, four SWORD, five HORSE, six SPRITES, seven PICS, eight for names starting PARAM, nine for ATTR, else zero (original 0x56C94C).</summary>
    public static int Of(string name)
    {
        int at = Array.IndexOf(Named, name);
        if (at >= 0) return at + 1;
        if (name.StartsWith("PARAM", StringComparison.Ordinal)) return 8;
        return name.StartsWith("ATTR", StringComparison.Ordinal) ? 9 : 0;
    }
}

/// <summary>The shadow colour of text the game draws over the world (original 0x5391C8).</summary>
public static class TextShadow
{
    /// <summary>When the red or the green of a colour (blue in the high byte) is above 0xE0 the red and green go to nothing, else to full; the blue stays.</summary>
    public static int Of(int colour)
    {
        int red = colour & 0xFF, green = colour >> 8 & 0xFF, blue = colour >> 16 & 0xFF;
        return red > 0xE0 || green > 0xE0 ? blue << 16 : blue << 16 | 0xFFFF;
    }
}

/// <summary>The width of a text as the game measures it.</summary>
public static class TextWidth
{
    /// <summary>Reads the font markup in front of the text, sets the surface's font to its name, style bits and the given size, and measures what is left of the text without its trailing blanks (original 0x551658; the setting and measuring are the caller's, for it knows the surface).</summary>
    public static int Of(string text, int size, Action<string, int, int> setFont, Func<string, int> measure)
    {
        (TextStyle style, string rest) = TextStyle.Split(text);
        setFont(style.Font, style.Bits, size);
        return measure(rest.TrimEnd(Blanks));
    }

    /// <summary>The height of a line in the font the markup asks for: the same font setting, then the height of one blank (original 0x551758).</summary>
    public static int LineHeight(string text, int size, Action<string, int, int> setFont, Func<string, int> height)
    {
        (TextStyle style, _) = TextStyle.Split(text);
        setFont(style.Font, style.Bits, size);
        return height(" ");
    }

    private static readonly char[] Blanks = MakeBlanks();

    private static char[] MakeBlanks()
    {
        char[] list = new char[33];
        for (int at = 0; at < list.Length; at++) list[at] = (char)at;
        return list;
    }
}

/// <summary>Breaking a text into lines that fit a width.</summary>
public static class TextWrap
{
    /// <summary>Takes the text a word at a time, a word ending at the first of the break characters or at the end, and joins words on a line until the next would be too wide; the line before it is then given and the word tried again alone. A word too wide by itself is cut where it fits (or after the width in characters when nothing is measured). Lines are given without their leading blanks but with the blank that ended their last word, the last one when the text is spent (original 0x551368; the width of a line is that of its text without leading blanks, trailing blanks counted).</summary>
    public static void Wrap(string text, string breakers, int limit, Func<string, int>? width, Action<string> add)
    {
        string accumulated = "", previous = "";
        while (Trim(text).Length > 0)
        {
            int word = text.Length + 1;
            foreach (char breaker in breakers)
            {
                int at = text.IndexOf(breaker) + 1;
                if (at > 0 && word > at) word = at;
            }
            previous = accumulated;
            accumulated += text[..Math.Min(word, text.Length)];
            string shown = accumulated.TrimStart(Blanks);
            int measured = width is null ? shown.Length : width(shown);
            if (measured > limit)
            {
                if (previous.TrimStart(Blanks).Length <= 0)
                {
                    int cut = limit;
                    if (width is not null)
                    {
                        cut = accumulated.Length - 1;
                        while (cut > 1 && width(accumulated[..cut]) > limit) cut--;
                    }
                    cut = Math.Min(cut, accumulated.Length);
                    previous = accumulated[..cut];
                    text = text[Math.Min(cut, text.Length)..];
                }
                accumulated = "";
            }
            else
            {
                text = text[Math.Min(word, text.Length)..];
                previous = Trim(text).Length > 0 ? "" : accumulated;
            }
            if (previous.TrimStart(Blanks).Length > 0) add(previous.TrimStart(Blanks));
        }
    }

    private static readonly char[] Blanks = BlankList();

    private static char[] BlankList()
    {
        char[] list = new char[33];
        for (int at = 0; at < list.Length; at++) list[at] = (char)at;
        return list;
    }

    private static string Trim(string text) => text.Trim(Blanks);
}

/// <summary>Cutting a changed area of tiles to the part of the map that is shown.</summary>
public static class ViewClip
{
    /// <summary>The area cut to the shown columns and rows, uncut on a terrain map, or nothing when none of it is shown (original 0x52B150).</summary>
    public static (int X, int Y, int Width, int Height)? Area(int x, int y, int width, int height, (int X, int Y, int Width, int Height) shown, bool terrain)
    {
        if (terrain) return (x, y, width, height);
        if (x + width <= shown.X || x >= shown.X + shown.Width || y + height <= shown.Y || y >= shown.Y + shown.Height) return null;
        if (shown.X > x)
        {
            width -= shown.X - x;
            x = shown.X;
        }
        if (shown.X + shown.Width < x + width) width = shown.X + shown.Width - x;
        if (shown.Y > y)
        {
            height -= shown.Y - y;
            y = shown.Y;
        }
        if (shown.Y + shown.Height < y + height) height = shown.Y + shown.Height - y;
        return (x, y, width, height);
    }
}

/// <summary>The top left tile of the drawn view.</summary>
public static class ViewPlacement
{
    private const double Margin = 2;
    private const int Top = 0, Left = 1, Bottom = 2, Right = 3;

    /// <summary>Whether any level lies on the side of the three by three held column by column: top, left, bottom or right (original 0x52B3E0).</summary>
    public static bool HasSide<TLevel>(TLevel?[] around, int side) where TLevel : class
    {
        for (int along = 0; along < 3; along++)
        {
            int column = side == Left ? 0 : side == Right ? 2 : along, row = side == Top ? 0 : side == Bottom ? 2 : along;
            if (around[column * 3 + row] is not null) return true;
        }
        return false;
    }

    /// <summary>Two tiles before the camera, kept inside the middle level on sides with no neighbour; raised ground is never held vertically (original 0x52B25C).</summary>
    public static (int X, int Y) Place(double cameraX, double cameraY, int width, int height, Func<int, bool> neighbour, bool raised)
    {
        int x = Coordinates.Floor(cameraX - Margin), y = Coordinates.Floor(cameraY - Margin);
        if (!neighbour(Left) && x < 0) x = 0;
        if (!neighbour(Right) && Board.Size - width < x) x = Board.Size - width;
        if (raised) return (x, y);
        if (!neighbour(Top) && y < 0) y = 0;
        if (!neighbour(Bottom) && Board.Size - height < y) y = Board.Size - height;
        return (x, y);
    }
}

/// <summary>The positions the game form's view object records while players move.</summary>
public sealed class ViewState
{
    /// <summary>Offset 0x24.</summary>
    public double CameraX { get; set; }

    /// <summary>Offset 0x2C.</summary>
    public double CameraY { get; set; }

    /// <summary>Offset 0x34.</summary>
    public double PlayerX { get; set; }

    /// <summary>Offset 0x3C.</summary>
    public double PlayerY { get; set; }

    /// <summary>While set the camera does not follow outside editor mode (offset 0x44).</summary>
    public bool CameraDetached { get; set; }
}

/// <summary>Places counted over a whole map of levels.</summary>
public static class WorldPlace
{
    /// <summary>A place within a level counted from the map's corner, along either axis (original 0x574C64, 0x574C84).</summary>
    public static double Whole(double within, int level) => (level << 6) + within;

    /// <summary>A place counted from the map's corner made relative to a level's corner; offline play counts from the local player's level (original 0x55FC3C).</summary>
    public static (double X, double Y) Within(double x, double y, (int Column, int Row) level) => (x - (level.Column << 6), y - (level.Row << 6));
}

/// <summary>How a drawn picture combines with what is under it.</summary>
public enum DrawMode
{
    Added,
    Transparent,
    Taken,
}

/// <summary>Where a zoomed piece of a picture lands: the place on screen, the part of the picture and the colour it is multiplied by.</summary>
public readonly record struct ZoomedPiece(double X, double Y, double Width, double Height, double FromX, double FromY, double FromWidth, double FromHeight, double Red, double Green, double Blue, double Alpha, bool Blended);

/// <summary>Placing a picture drawn around its middle with a zoom and a colour.</summary>
public static class ZoomedDraw
{
    /// <summary>Cuts the zoomed piece to the screen; no result when the zoom or alpha is zero, an empty piece when none of it shows (original 0x587010).</summary>
    public static ZoomedPiece? Place(DrawMode mode, double x, double y, double fromX, double fromY, double width, double height, double red, double green, double blue, double alpha, double zoom, int left, int top, int right, int bottom)
    {
        if (zoom == 0 || alpha == 0 || mode is < DrawMode.Added or > DrawMode.Taken) return null;
        x -= (zoom - 1) / 2 * width;
        y -= (zoom - 1) / 2 * height;
        (width, height, fromX, fromY) = (width * zoom, height * zoom, fromX * zoom, fromY * zoom);
        if (x + width <= 0 || right <= x || y + height <= 0 || bottom <= y) return default(ZoomedPiece);
        if (x < 0) (fromX, width, x) = (fromX - x, width + x, 0);
        if (x + width > right) width = right - x;
        if (y < 0) (fromY, height, y) = (fromY - y, height + y, 0);
        if (y + height > bottom) height = bottom - y;
        double strength = mode == DrawMode.Transparent ? 1 : alpha;
        return new ZoomedPiece(x, y, width, height, fromX / zoom, fromY / zoom, width / zoom, height / zoom, red * strength, green * strength, blue * strength, alpha, alpha < 1);
    }
}

/// <summary>The table of sprite pieces: list twenty five of arrays.dat holds one packed number per sprite, whose source on the sprite sheet is read as 0x538520 does (verified by drawing: sprite 136 lands on the green crystal of sprites.png).</summary>
public static class SpriteTable
{
    public const int ListNumber = 24;

    /// <summary>The picture a sprite is cut from in place of the sprite sheet: the bombs have their own two (original 0x5691CF).</summary>
    public static string? OwnSheet(int sprite) => sprite is 0x41 or 0x42 or 0x141 ? "bomb1.png" : sprite is 0x15B or 0x15C ? "bomb2.png" : null;

    /// <summary>The picture an explosion's pieces are cut from, by its power (original 0x576039).</summary>
    public static string FlameSheet(int power) => power >= 3 ? "bomb2.png" : "bomb1.png";

    /// <summary>The source rectangle in pixels: the high byte and bits twelve to twenty three give the left and top in half pixels, bits six to eleven and zero to five the width and height in half pixels.</summary>
    public static (int X, int Y, int Width, int Height) Source(uint entry) => ((int)(entry >> 24) * 2, ((int)(entry >> 12) & 0xFFF) * 2, ((int)(entry >> 6) & 0x3F) * 2, ((int)entry & 0x3F) * 2);

    /// <summary>The table read from the file's lists.</summary>
    public static List<uint> Read(System.IO.Stream stream)
    {
        List<object>? found = null;
        for (int at = 0; at <= ListNumber; at++) found = TileArrays.Read(stream);
        return found?.ConvertAll(item => (uint)(int)item) ?? new List<uint>();
    }
}

/// <summary>Marking the cells whose tiles come from a changed picture.</summary>
public static class ChangedPicture
{
    /// <summary>For every sheet shown of the picture, goes over the 4096 tiles of the level and marks each cell (column, row) whose tile lies wholly inside the sheet's rectangle in the tile picture: a tile's source is its number's low four bits plus sixteen for each 512 in it, times sixteen, across, and its next five bits times sixteen down (original 0x52AA3C).</summary>
    public static void Mark(IEnumerable<(int Left, int Top, int Width, int Height)> sheets, Func<int, int> tileAt, Action<int, int> mark)
    {
        foreach ((int left, int top, int width, int height) in sheets)
            for (int at = 0; at < 4096; at++)
            {
                int tile = tileAt(at);
                (int x, int y) = LevelSnapshot.Source(tile);
                if (x < left || left + width < x + 16 || y < top || top + height < y + 16) continue;
                mark(at % 64, at / 64);
            }
    }
}

/// <summary>Picking an entry of a list shown in a panel by a click.</summary>
public static class ClickPick
{
    /// <summary>Takes the click's place relative to the panel; the entries' rectangles (left, top, right, bottom) are moved down by the scroll before the test, and the first entry whose rectangle holds the place (left and top inclusive, right and bottom not) is the one picked: its text is made the current one and, unless it is disabled, it is also selected; the entries are released at the end and whether one was selected is returned (original 0x543904).</summary>
    public static (int Picked, bool Selected) At<T>(int x, int y, int scroll, IReadOnlyList<T> entries, Func<T, (int Left, int Top, int Right, int Bottom)> rectangle, Func<T, bool> disabled, Action<T> makeCurrent, Action<T> select)
    {
        for (int at = 0; at < entries.Count; at++)
        {
            (int left, int top, int right, int bottom) = rectangle(entries[at]);
            top += scroll;
            bottom += scroll;
            if (x < left || x >= right || y < top || y >= bottom) continue;
            makeCurrent(entries[at]);
            if (disabled(entries[at])) return (at, false);
            select(entries[at]);
            return (at, true);
        }
        return (-1, false);
    }
}

/// <summary>Scrolling a list so that its current entry shows.</summary>
public static class ScrollToCurrent
{
    /// <summary>The scroll for a list in a panel at the given top and of the given height: the first entry whose text is the current one, its top plus the panel's less the middle of the list's shown part (from 0x50 plus 0x20 below the panel's top to 0x10 plus 0x30 above its bottom, the half taken toward zero) is looked at, and a negative difference is the scroll, else none (original 0x542F84).</summary>
    public static int For<T>(int panelTop, int panelHeight, IEnumerable<T> entries, Func<T, string> text, Func<T, int> entryTop, string current)
    {
        int top = panelTop + 0x50 + 0x20, bottom = panelTop + (panelHeight - 0x10) - 0x30;
        int middle = top + (bottom - top) / 2;
        foreach (T entry in entries)
        {
            if (text(entry) != current) continue;
            int value = middle - (entryTop(entry) + panelTop);
            return value < 0 ? value : 0;
        }
        return 0;
    }
}

/// <summary>Laying out the weapon menu.</summary>
public static class WeaponMenu
{
    /// <summary>Builds the entries shown for the group named by the text up to its first slash (the slash kept): the weapons are copied, a folder entry is put in front for each distinct group prefix found in their names (and a back entry for the current group), then every entry that is in the current group and is not a dash is sized (32 by 32 for a folder, else its picture's size), given a cell of its widest part plus two margins by its text height plus its picture height plus three margins, and put in the first free spot of the area from the left plus 32 and the top plus 32 across, 0x800 down, leaving out the room the earlier cells take; returns the placed entries (original 0x542A14).</summary>
    public static List<OwnedWeapon> Layout(string text, IEnumerable<OwnedWeapon> weapons, Edges area, int margin, Func<string, int> textWidth, Func<string, int> textHeight, Func<OwnedWeapon, (int Width, int Height)?> pictureSize, Func<OwnedWeapon> newEntry)
    {
        List<OwnedWeapon> placed = new(), all = new(weapons);
        int slash = text.IndexOf('/') + 1;
        string prefix = slash > 0 ? text[..slash] : "";
        List<string> groups = new();
        foreach (OwnedWeapon weapon in all)
        {
            int at = weapon.Name.IndexOf('/') + 1;
            string group = at > 0 ? weapon.Name[..at] : "";
            if (group.Length > 0 && !groups.Contains(group)) groups.Add(group);
        }
        groups.Sort(StringComparer.Ordinal);
        if (prefix.Length > 0) groups.Insert(0, prefix + "/");
        foreach (string group in groups)
        {
            OwnedWeapon folder = newEntry();
            folder.Marked = false;
            folder.Name = group[..^1];
            folder.Folder = true;
            all.Insert(0, folder);
        }
        foreach (OwnedWeapon entry in all)
        {
            string name = entry.Name;
            if (name.StartsWith('-')) continue;
            int at = name.IndexOf('/') + 1;
            if ((at > 0 ? name[..at] : "") != prefix) continue;
            string shown = name[prefix.Length..];
            if (shown.Length == 0) shown = "Back";
            (entry.IconWidth, entry.IconHeight) = entry.Folder ? (32, 32) : pictureSize(entry) ?? (0, 0);
            int width = Math.Max(entry.IconWidth, textWidth(shown)) + margin * 2, height = textHeight(shown) + entry.IconHeight + margin * 3;
            Edges free = new(area.Left + 32, area.Top + 32, Math.Max(1, area.Right - area.Left - 32 - width), 0x800);
            List<Edges> rest = new() { free };
            foreach (OwnedWeapon earlier in placed) rest = RectRegion.Subtract(rest, new Edges(earlier.Bounds.Left - width, earlier.Bounds.Top - height, earlier.Bounds.Right, earlier.Bounds.Bottom));
            Edges spot = rest[0];
            entry.Bounds = new Edges(spot.Left, spot.Top, spot.Left + width, spot.Top + height);
            placed.Add(entry);
        }
        return placed;
    }

    /// <summary>Handles a key of the weapon menu: with nothing in the text, or no entry named by it, the menu is activated; direction five cuts the text back to before its first slash; for a folder entry with direction four the text gains or loses a trailing slash; any other direction from four up activates; and from zero to three (up, left, down, right) the nearest entry on that side of the current one, whose cell crosses the strip reaching from the current cell to the edge, becomes the text and, unless it is a folder, is selected by its place in the weapon list (original 0x5435F0).</summary>
    public static void Key(int direction, string text, Action<string> setText, IReadOnlyList<OwnedWeapon> placed, Func<OwnedWeapon, int> weaponIndex, Action<int> select, Action activate)
    {
        if (text.Length == 0) return;
        if (direction == 5)
        {
            int slash = text.IndexOf('/') + 1;
            if (slash > 0)
            {
                setText(text[..(slash - 1)]);
                return;
            }
        }
        OwnedWeapon? current = placed.FirstOrDefault(entry => entry.Name == text);
        if (current is null)
        {
            activate();
            return;
        }
        if (current.Folder && direction == 4)
        {
            string name = current.Name;
            setText(name.EndsWith('/') ? name[..^1] : name + "/");
            return;
        }
        if (direction >= 4)
        {
            activate();
            return;
        }
        Edges own = current.Bounds, strip = direction switch { 0 => own with { Top = 0 }, 1 => own with { Left = 0 }, 2 => own with { Bottom = 0x800 }, _ => own with { Right = 0x800 } };
        OwnedWeapon? best = null;
        int bestDistance = 10000;
        foreach (OwnedWeapon entry in placed)
        {
            if (entry == current || strip.Overlap(entry.Bounds) is null) continue;
            int distance = direction switch { 0 => own.Top - entry.Bounds.Bottom, 1 => own.Left - entry.Bounds.Right, 2 => entry.Bounds.Top - own.Bottom, _ => entry.Bounds.Left - own.Right };
            if (distance < bestDistance)
            {
                best = entry;
                bestDistance = distance;
            }
        }
        if (best is null) return;
        setText(best.Name);
        if (!best.Folder) select(weaponIndex(best));
    }
}

/// <summary>Showing what a line of a thing's text asks for.</summary>
public static class ThingShowLine
{
    /// <summary>A line starting "@" shows the rest as text; one starting "ATTR" or "PARAM" is shown as an animation; one starting "#" is a polygon, its comma separated first item the style (kept as it was when it is not a number, and made two unless two or three) and the rest the points, which are set from the numbers that read; one starting "&amp;" starts an animation from the rest; any other line is shown as an animation when it is a whole number and as a picture when it is not (original 0x561E2C).</summary>
    public static void Apply(string text, ref int style, Action<string> showText, Action<string> showAnimation, Action<string> showPicture, Action<int, IReadOnlyList<double?>> showPolygon, Action<string> startAnimation)
    {
        if (text.StartsWith('@')) showText(text[1..]);
        else if (text.StartsWith("ATTR", StringComparison.Ordinal) || text.StartsWith("PARAM", StringComparison.Ordinal)) showAnimation(text);
        else if (text.StartsWith('#'))
        {
            List<string> items = text[1..].Split(',').Select(item => item.Trim().Trim('"')).ToList();
            if (items.Count > 0)
            {
                if (PictureSlots.ToInteger(items[0]) is { } value) style = value;
                if (style is < 2 or > 3) style = 2;
                items.RemoveAt(0);
            }
            showPolygon(style, items.Select(item => double.TryParse(item, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number) ? (double?)number : null).ToList());
        }
        else if (text.StartsWith('&')) startAnimation(text[1..]);
        else if (PictureSlots.ToInteger(text) is not null) showAnimation(text);
        else showPicture(text);
    }
}

/// <summary>Where the view moves to when it follows a target.</summary>
public static class ScrollTarget
{
    /// <summary>The new corner in tiles: the target less two, rounded; across it is held at nothing unless a level lies to the left and kept within the level less the view unless one lies to the right; down likewise when the level is not one that scrolls freely (the original then also blits the old picture across and redraws the uncovered strips, which the toolkit's redraw does) (original 0x52B454).</summary>
    public static (int X, int Y) Next(double targetX, double targetY, int viewWidth, int viewHeight, bool leftNeighbour, bool rightNeighbour, bool upNeighbour, bool downNeighbour, bool freeScroll)
    {
        int x = Coordinates.Floor(targetX - 2.0);
        if (!leftNeighbour && x < 0) x = 0;
        if (!rightNeighbour && 64 - viewWidth < x) x = 64 - viewWidth;
        int y = Coordinates.Floor(targetY - 2.0);
        if (!freeScroll)
        {
            if (!upNeighbour && y < 0) y = 0;
            if (!downNeighbour && 64 - viewHeight < y) y = 64 - viewHeight;
        }
        return (x, y);
    }
}

/// <summary>Working out the corner the view should have.</summary>
public static class ViewCorner
{
    /// <summary>In the first case the position to set is half the view less one and a half tiles plus the corner, each way.</summary>
    public static (double X, double Y) PositionFor((double X, double Y) corner, int viewWidthPixels, int viewHeightPixels) => (viewWidthPixels / 16.0 / 2.0 - 1.5 + corner.X, viewHeightPixels / 16.0 / 2.0 - 1.5 + corner.Y);

    /// <summary>In game kind two outside the editor the corner comes from two objects' own places (sixteenths) and the position is set from it with half the view and one and a half tiles taken off; when the flag for a fixed view is set the corner is nothing across and the given value down; otherwise it follows the focus with <see cref="CameraFollow.Offset"/> across (the left and right neighbours) and down (the up and down neighbours, unless the level scrolls freely); with the smooth mode on (game kind two with its flag, a level, and the mode five) a corner within eight tiles of the present one both ways is left alone, else it is taken and, when smooth, the scroll step and the game's refresh follow (original 0x52B94C).</summary>
    public static (double X, double Y)? Of(double focusX, double focusY, int viewWidthPixels, int viewHeightPixels, bool kindTwo, bool fixedView, double fixedValue, bool editing, (double X, double Y) objectCorner, bool up, bool left, bool down, bool right, bool freeScroll, bool smooth, double currentX, double currentY)
    {
        double width = viewWidthPixels / 16.0, height = viewHeightPixels / 16.0;
        if (kindTwo && !fixedView && !editing) return objectCorner;
        if (fixedView) return (0, fixedValue);
        double x = CameraFollow.Offset(focusX, width, left, right);
        double y = freeScroll ? (Coordinates.Floor(focusY * 16.0) - Coordinates.Floor(height / 2 * 16.0)) / 16.0 : CameraFollow.Offset(focusY, height, up, down);
        if (smooth && Math.Abs(currentX - x) < 8.0 && Math.Abs(currentY - y) < 8.0) return null;
        return (x, y);
    }
}

/// <summary>The message the level shows near the bottom of the view.</summary>
public static class LevelMessage
{
    private const int ViewMargin = 40;

    /// <summary>For a non-empty message: the centre across is half the view's width in tiles (sixteenths of a pixel) plus the scroll across and the level's column in sixty fours; the place down is the view's height less forty pixels in tiles plus the scroll down and the level's row in sixty fours; the text is drawn centred in white there and the width it took is kept; none for an empty message, whose kept width is nothing (original 0x53AE14).</summary>
    public static (double X, double Y)? Place(string message, int viewWidthPixels, int viewHeightPixels, double scrollX, double scrollY, int column, int row) =>
        message.Length == 0 ? null : (viewWidthPixels / 16.0 / 2.0 + scrollX + (column << 6), (viewHeightPixels - ViewMargin) / 16.0 + scrollY + (row << 6));
}

/// <summary>A picture drawn in a level that can be pointed at.</summary>
public sealed record PointablePicture(double X, double Y, uint Packed, bool HasImage, Func<int, int, bool> Opaque);

/// <summary>Finding the picture under a point.</summary>
public static class PictureAt
{
    /// <summary>Nothing while the game blocks it; otherwise the first picture with an image whose packed word (the offset across in eights of the top byte, the offset down in the next twelve bits, the width in six and the height in six, each doubled) holds the point within half its width and height of its place (one and a half across and two down) and whose pixel under the point, counted from sixteenths of a tile and the offsets, is not transparent (original 0x57D17C).</summary>
    public static int Find(bool gameBlocks, IReadOnlyList<PointablePicture> pictures, double x, double y)
    {
        if (gameBlocks) return -1;
        for (int index = 0; index < pictures.Count; index++)
        {
            PointablePicture picture = pictures[index];
            if (!picture.HasImage) continue;
            int offsetX = (int)(picture.Packed >> 24) * 2, offsetY = (int)(picture.Packed >> 12 & 0xFFF) * 2, width = (int)(picture.Packed >> 6 & 0x3F) * 2, height = (int)(picture.Packed & 0x3F) * 2;
            if (Math.Abs(x - (picture.X + 1.5)) > width / 16.0 / 2.0 || Math.Abs(y - (picture.Y + 2.0)) > height / 16.0 / 2.0) continue;
            int pixelY = Coordinates.Floor((y - (picture.Y + 2.0)) * 16.0) + height / 2 + offsetY;
            int pixelX = Coordinates.Floor((x - (picture.X + 1.5)) * 16.0) + width / 2 + offsetX;
            if (!picture.Opaque(pixelX, pixelY)) continue;
            return index;
        }
        return -1;
    }
}

