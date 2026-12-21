using System;
using System.IO;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>Gives a paletted PNG picture the palette of another (setbackpal, original 0x4EB764).</summary>
public static class PaletteSwap
{
    private const int Signature = 8, Around = 12;

    /// <summary>The first picture with the second's palette, or null when either is not a paletted PNG.</summary>
    public static byte[]? Apply(byte[] picture, byte[] source)
    {
        (int At, int Length)? into = Palette(picture), from = Palette(source);
        if (into is not { } old || from is not { } fresh) return null;
        using MemoryStream made = new();
        made.Write(picture, 0, old.At);
        made.Write(source, fresh.At, fresh.Length + Around);
        made.Write(picture, old.At + old.Length + Around, picture.Length - old.At - old.Length - Around);
        return made.ToArray();
    }

    private static (int At, int Length)? Palette(byte[] png)
    {
        for (int at = Signature; png.Length > 1 && png[0] == 0x89 && at + Around <= png.Length;)
        {
            int length = png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3];
            if (length < 0 || length > png.Length - at - Around) break;
            if (png.AsSpan(at + 4, 4).SequenceEqual("PLTE"u8)) return (at, length);
            at += length + Around;
        }
        return null;
    }
}
