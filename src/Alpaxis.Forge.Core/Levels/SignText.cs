using System;
using System.Collections.Generic;
using System.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>The sign font's alphabet: converts sign text to and from the bytes of the legacy level format.</summary>
public static class SignText
{
	/// <summary>The sign font alphabet.</summary>
	public const string Glyphs = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!?-.,#>()#####\"####':/~&### <####;\n";

	/// <summary>The letters that follow a '#' to name a symbol.</summary>
	public const string Symbols = "ABXYudlrhxyz4.";

	/// <summary>The glyph of a '#' that names no symbol.</summary>
	public const int HashGlyph = 86;

	/// <summary>The run of glyphs of each of <see cref="Symbols"/>.</summary>
	public static IReadOnlyList<int[]> SymbolGlyphs { get; } = [[91], [92], [93], [94], [77], [78], [79], [80], [74, 75], [71], [72], [73], [87, 88], [67]];

	/// <summary>The pixel width of each glyph.</summary>
	public static IReadOnlyList<int> Widths { get; } = [6, 6, 6, 6, 6, 6, 6, 6, 3, 6, 6, 6, 7, 6, 6, 6, 6, 6, 6, 7, 6, 7, 7, 7, 7, 6, 6, 6, 6, 6, 6, 6, 6, 6, 3, 5, 6, 3, 7, 6, 6, 6, 6, 5, 6, 6, 6, 7, 7, 7, 7, 6, 6, 4, 6, 6, 6, 6, 6, 6, 6, 6, 3, 7, 6, 4, 4, 6, 6, 6, 6, 6, 6, 6, 8, 8, 5, 7, 7, 7, 7, 4, 3, 7, 8, 7, 8, 8, 8, 4, 6, 8, 8, 8, 8, 6, 2, 0, 0, 0];

	/// <summary>Decodes the bytes of a sign to plain text.</summary>
	public static string Decode(ReadOnlySpan<byte> bytes)
	{
		var text = new StringBuilder();
		for (var index = 0; index < bytes.Length; index++)
		{
			var glyph = bytes[index] - 32;
			if (glyph < 0 || glyph >= Glyphs.Length)
				continue;
			text.Append(Glyphs[glyph]);
			if (Glyphs[glyph] != '#')
				continue;
			var symbol = SymbolIndexOfGlyph(glyph);
			if (symbol < 0)
				continue;
			text.Append(Symbols[symbol]);
			index += SymbolGlyphs[symbol].Length - 1;
		}
		return text.ToString();
	}

	/// <summary>Encodes text with the sign alphabet; characters outside it are dropped.</summary>
	public static byte[] Encode(string text)
	{
		var bytes = new List<byte>();
		for (var index = 0; index < text.Length; index++)
		{
			if (text[index] == '#')
			{
				var symbol = index + 1 < text.Length ? Symbols.IndexOf(text[index + 1]) : -1;
				if (symbol >= 0)
				{
					foreach (var glyph in SymbolGlyphs[symbol])
						bytes.Add((byte)(glyph + 32));
					index++;
				}
				else
				{
					bytes.Add((byte)(HashGlyph + 32));
				}
				continue;
			}
			var position = Glyphs.IndexOf(text[index]);
			if (position >= 0)
				bytes.Add((byte)(position + 32));
		}
		return [.. bytes];
	}

	private static int SymbolIndexOfGlyph(int glyph)
	{
		for (var symbol = 0; symbol < SymbolGlyphs.Count; symbol++)
			if (SymbolGlyphs[symbol][0] == glyph)
				return symbol;
		return -1;
	}
}
