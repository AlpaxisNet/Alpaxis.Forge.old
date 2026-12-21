using System;
using System.Collections.Generic;
namespace Alpaxis.Forge.Levels;
/// <summary>A key name written over the display: its size in pixels, where it goes and whether it is the white text or the black shadow.</summary>
public readonly record struct HudLabel(string Text, int Size, int X, int Y, bool White);

/// <summary>A piece of the status picture and where it goes.</summary>
public readonly record struct HudSprite(int X, int Y, int SourceX, int SourceY, int Width, int Height);
/// <summary>What the heads-up display shows.</summary>
public sealed class HudState
{
	/// <summary>The parts.</summary>
	public int Parts { get; set; } = 0x3F;
	/// <summary>The width.</summary>
	public int Width { get; set; }
	/// <summary>The hearts.</summary>
	public double Hearts { get; set; } = 3;
	/// <summary>The max hearts.</summary>
	public int MaxHearts { get; set; } = 3;
	/// <summary>The rupees.</summary>
	public int Rupees { get; set; }
	/// <summary>The bombs.</summary>
	public int Bombs { get; set; } = 10;
	/// <summary>The darts.</summary>
	public int Darts { get; set; } = 5;
	/// <summary>The weapons enabled.</summary>
	public bool WeaponsEnabled { get; set; } = true;
	/// <summary>The alignment.</summary>
	public int Alignment { get; set; }
	/// <summary>The magic points.</summary>
	public int MagicPoints { get; set; }
}
/// <summary>Where the parts of the heads-up display go.</summary>
public static class HudLayout
{
	private static readonly int[] Rows = { 5, 11, 16, 22, 27 };
	/// <summary>The key names on the three buttons and beside them, each as a shadow then the white text.</summary>
	public static List<HudLabel> Labels(HudState s, Func<int, string> keyName)
	{
		var l = new List<HudLabel>();
		if ((s.Parts & 1) == 0) return l;
		int x = 0xf, y = 0xf + 0x11;
		for (var slot = 0; slot < 3; slot++)
		{
			var text = keyName(6 - slot);
			int size = text.Length > 2 ? 0xf : text.Length == 2 ? 0x14 : 0x1a, top = y + (text.Length > 1 ? (0x1a - size) / 2 : 0);
			l.Add(new(text, size, x + slot * 0x41 + 2, top + 1, false));
			l.Add(new(text, size, x + slot * 0x41 + 1, top, true));
			if (!s.WeaponsEnabled) break;
		}
		if (s.WeaponsEnabled)
		{
			var text = keyName(9);
			l.Add(new(text, 0xa, x + 0x84, 0xf + 0xd, false));
			l.Add(new(text, 0xa, x + 0x83, 0xf + 0xc, true));
		}
		return l;
	}
	/// <summary>The sprites for the parts the state asks for.</summary>
	public static List<HudSprite> Counters(HudState s)
	{
		var l = new List<HudSprite>();
		if ((s.Parts & 2) > 0) l.Add(new(0x112, 0x1e, 0x50, 0x21, 0x78, 0x10));
		if ((s.Parts & 1) > 0) { l.Add(new(0xf, 0x1e, 0xca, 0, 0x16, 0x21)); if (s.WeaponsEnabled) { l.Add(new(0xf + 0x41, 0x1e, 0xca, 0, 0x16, 0x21)); l.Add(new(0xf + 0x82, 0x1e, 0xca, 0, 0x16, 0x21)); } }
		if ((s.Parts & 0x40) > 0) { l.Add(new(0xf, 0x41, 0, 0x61, 0x82, 0x16)); l.Add(new(0xf + 0x16, 0x41 + 6, 0, 0x77, s.Alignment, 0xa)); }
		if ((s.Parts & 0x80) > 0 && s.WeaponsEnabled && s.MagicPoints > 0) { l.Add(new(0xf, 0x41 + 0x19, 0, 0x31, 0x82, 0x16)); l.Add(new(0xf + 0x16, 0x41 + 0x19 + 6, 0, 0x47, s.MagicPoints, 0xa)); }
		if ((s.Parts & 0x20) > 0) Hearts(s, l);
		if ((s.Parts & 4) > 0) Rupees(s, l);
		if ((s.Parts & 8) > 0) Pair(s.Bombs, 0x2e, l);
		if ((s.Parts & 0x10) > 0) Pair(s.Darts, 0x5e, l);
		return l;
	}
	private static void Hearts(HudState s, List<HudSprite> l)
	{
		int baseX = s.Width - 0xc6, baseY = 0x18;
		var few = Rows[0] - 1 >= s.Hearts;
		if (!few && Rows[0] + 1 > s.Hearts) baseY += 10;
		for (var heart = 0; heart < s.MaxHearts; heart++)
		{
			var shown = heart <= s.Hearts - 1 ? 0 : heart < s.Hearts ? 1 : -1;
			if (shown < 0) return;
			if (few) { l.Add(new(baseX + heart * 45, baseY, shown * 40, 0, 40, 44)); continue; }
			int x = heart * 0x23 + baseX, y = baseY;
			for (var row = 4; row >= 0; row--)
			{
				if (heart < Rows[row]) continue;
				x = (heart - Rows[row]) * 0x23 + baseX + (int)Math.Floor((row + 1) * 17.5) - 0x23;
				y = (row + 1) * 20 + baseY;
				break;
			}
			l.Add(new(x, y, shown * 31 + 0x50, 0, 31, 33));
		}
	}
	private static HudSprite Digit(int d, int x, int y) => new(x, y, d * 14, 0x51, 14, 16);
	private static void Rupees(HudState s, List<HudSprite> l)
	{
		var digits = new int[7];
		int first = 6, rest = s.Rupees;
		for (var at = 6; at >= 0; at--) { digits[at] = rest % 10; if (digits[at] > 0) first = at; rest /= 10; }
		var shift = (7 - first) * 12 / 2;
		for (var at = first; at < 7; at++) l.Add(Digit(digits[at], 0x118 - shift + (at - first) * 12, 0x30));
	}
	private static void Pair(int v, int offset, List<HudSprite> l) { l.Add(Digit(v / 10, 0x118 + offset, 0x30)); l.Add(Digit(v % 10, 0x118 + offset + 12, 0x30)); }
}
