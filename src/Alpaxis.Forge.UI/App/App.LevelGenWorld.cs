using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.App;

/// <summary>A piece of tiles of a given width that is stamped on the world.</summary>
/// <param name="W">The width in tiles.</param>
/// <param name="T">The tile numbers; <see cref="ForgeEditor.LgSkip"/> leaves a tile as it is.</param>
public readonly record struct LgPattern(int W, int[] T);

/// <summary>The pieces that make up one kind of overlay.</summary>
public sealed class LgOverlayPatterns
{
	/// <summary>The body.</summary>
	public LgPattern Base { get; init; }

	/// <summary>The upper right piece when joined.</summary>
	public LgPattern UrJoined { get; init; }

	/// <summary>The upper right piece when open.</summary>
	public LgPattern UrOpen { get; init; }

	/// <summary>The upper right corner.</summary>
	public LgPattern UrCorner { get; init; }

	/// <summary>The gap at the upper right.</summary>
	public LgPattern UrGap { get; init; }

	/// <summary>The right edge.</summary>
	public LgPattern RightEdge { get; init; }

	/// <summary>The right corner.</summary>
	public LgPattern RightCorner { get; init; }

	/// <summary>The right wall.</summary>
	public LgPattern RightWall { get; init; }

	/// <summary>The right join.</summary>
	public LgPattern RightJoin { get; init; }

	/// <summary>The upper left piece when joined.</summary>
	public LgPattern UlJoined { get; init; }

	/// <summary>The upper left piece when open.</summary>
	public LgPattern UlOpen { get; init; }

	/// <summary>The upper left corner.</summary>
	public LgPattern UlCorner { get; init; }

	/// <summary>The gap at the upper left.</summary>
	public LgPattern UlGap { get; init; }

	/// <summary>The left edge.</summary>
	public LgPattern LeftEdge { get; init; }

	/// <summary>The left corner.</summary>
	public LgPattern LeftCorner { get; init; }

	/// <summary>The left wall.</summary>
	public LgPattern LeftWall { get; init; }

	/// <summary>The left join.</summary>
	public LgPattern LeftJoin { get; init; }

	/// <summary>The centre wall.</summary>
	public LgPattern CenterWall { get; init; }
}

/// <summary>A file of a generated world.</summary>
/// <param name="Name">The file name.</param>
/// <param name="Text">What it holds.</param>
public sealed record LgGenFile(string Name, string Text);

public sealed partial class ForgeEditor
{
	/// <summary>The tile number that leaves a tile as it is.</summary>
	public const int LgSkip = 0xffff;

	private const string LgAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

	private static LgPattern P(int w, params int[] t) => new(w, t);

	private static bool LgNear(LgRgb c, int r, int g, int b) => Math.Abs(c.R - r) + Math.Abs(c.G - g) + Math.Abs(c.B - b) < 32;

	private static string LgLevelName(int col, int row, int cols, int rows)
	{
		var letters = ((char)('a' + col % 26)).ToString();
		if (cols > 26)
			letters = (char)('a' + col / 26 % 26) + letters;
		var pad = rows > 99 ? 3 : rows > 9 ? 2 : 1;
		return letters + (row + 1).ToString("D" + pad.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
	}

	private static string LgLevelStem(string prefix, string name) => prefix.EndsWith('_') || prefix.EndsWith('-') ? prefix + name : prefix + "_" + name;

	private static string LgLevelText(int[] tiles, List<string> links)
	{
		var b = new StringBuilder("GLEVNW01\n");
		for (var y = 0; y < 64; y++)
		{
			b.Append(CultureInfo.InvariantCulture, $"BOARD 0 {y} 64 0 ");
			for (var x = 0; x < 64; x++)
			{
				var tile = 0x7ff;
				var i = y * 64 + x;
				if (i < tiles.Length)
					tile = tiles[i];
				b.Append(LgAlphabet[(tile >> 6) & 63]);
				b.Append(LgAlphabet[tile & 63]);
			}
			b.Append('\n');
		}
		foreach (var link in links)
			b.Append(link).Append('\n');
		return b.ToString();
	}

	private static string LevelGenGmapName(string prefix)
	{
		var b = new StringBuilder();
		foreach (var r in prefix)
		{
			if (r is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
				b.Append(r);
		}
		return b.Length == 0 ? "world" : b.ToString();
	}

	private static int[][] PaintLevelGenWorld(LevelGenState g)
	{
		int w = g.W, h = g.H;
		var world = PaintLevelGenTiles(g);
		int cols = w / 64, rows = h / 64;
		var levels = new int[cols * rows][];
		for (var i = 0; i < levels.Length; i++)
		{
			levels[i] = new int[4096];
			Array.Fill(levels[i], 0x7ff);
		}
		for (var y = 0; y < h; y++)
		{
			for (var x = 0; x < w; x++)
				levels[y / 64 * cols + x / 64][y % 64 * 64 + x % 64] = world[y * w + x];
		}
		return levels;
	}

	/// <summary>Turns the colours of the grid into the tiles of the whole world, one number per pixel of the grid.</summary>
	private static int[] PaintLevelGenTiles(LevelGenState g)
	{
		int w = g.W, h = g.H;
		var source = (LgRgb[])g.Grid.Clone();
		var working = (LgRgb[])source.Clone();
		var world = new int[w * h];
		Array.Fill(world, 0x7ff);
		var grass = new LgRgb(24, 140, 24);
		var mountain = new LgRgb(128, 0, 0);
		var water = new LgRgb(0, 0, 255);
		var trees = new LgRgb(181, 239, 189);
		var sandOverlay = new LgRgb(196, 0, 0);
		bool In(int x, int y) => x >= 0 && y >= 0 && x < w && y < h;
		LgRgb Src(int x, int y) => source[y * w + x];
		int Get(int x, int y) => In(x, y) ? world[y * w + x] : LgSkip;
		void Set(int x, int y, int tile)
		{
			if (In(x, y) && tile != LgSkip)
				world[y * w + x] = tile;
		}
		void Blit(LgPattern p, int x, int y)
		{
			for (var i = 0; i < p.T.Length; i++)
				Set(x + i % p.W, y + i / p.W, p.T[i]);
		}
		bool StampGrass(LgPattern p, int x, int y)
		{
			for (var i = 0; i < p.T.Length; i++)
			{
				if (p.T[i] == LgSkip || Get(x + i % p.W, y + i / p.W) != 0x7ff)
					return false;
			}
			Blit(p, x, y);
			return true;
		}
		bool[][] NewMask(int mw, int mh)
		{
			var mask = new bool[mh][];
			for (var y = 0; y < mh; y++)
				mask[y] = new bool[mw];
			return mask;
		}
		bool[][] BuildMask(LgRgb target, bool cliffPass)
		{
			int mw = (w + 5) / 6, mh = (h + 5) / 6;
			var mask = NewMask(mw, mh);
			bool Valid(LgRgb c) => LgNear(c, grass.R, grass.G, grass.B) || LgNear(c, target.R, target.G, target.B) || (cliffPass && LgNear(c, 0, 106, 0));
			bool Ism(LgRgb c) => LgNear(c, target.R, target.G, target.B);
			for (var x = 0; x < mw; x++)
			{
				for (var y = 0; y < mh; y++)
				{
					int x0 = Math.Min(x * 6 + 2, w - 1), x1 = Math.Min(x * 6 + 7, w - 1);
					int y0 = y * 6, y1 = Math.Min(y * 6 + 5, h - 1);
					LgRgb pa = working[y0 * w + x0], pb = working[y0 * w + x1], pc = working[y1 * w + x0], pd = working[y1 * w + x1];
					mask[y][x] = (Ism(pa) || Ism(pb) || Ism(pc) || Ism(pd)) && Valid(pa) && Valid(pb) && Valid(pc) && Valid(pd);
					if (!mask[y][x])
						continue;
					var fill = pa;
					if (!Ism(pa) && !Ism(pb) && Ism(pc))
						fill = pc;
					int sx = x * 6, ex = Math.Min(x * 6 + 5, w - 1);
					if (cliffPass)
					{
						sx = x0;
						ex = x1;
					}
					for (var py = y * 6; py <= y1; py++)
					{
						for (var px = sx; px <= ex; px++)
							working[py * w + px] = fill;
					}
				}
			}
			return mask;
		}
		void Edge(bool[][] mask, LgPattern[] patterns)
		{
			bool At(int x, int y) => y >= 0 && y < mask.Length && x >= 0 && x < mask[0].Length && mask[y][x];
			int mw = mask[0].Length, mh = mask.Length;
			for (var x = 0; x < mw; x++)
			{
				for (var y = 0; y < mh; y++)
				{
					if (!At(x, y))
						continue;
					bool l = x > 0 && !At(x - 1, y), r = x + 1 < mw && !At(x + 1, y);
					bool nw = x > 0 && y > 0 && !At(x - 1, y - 1), n = y > 0 && !At(x, y - 1), ne = x + 1 < mw && y > 0 && !At(x + 1, y - 1);
					bool sw = x > 0 && y + 1 < mh && !At(x - 1, y + 1), s = y + 1 < mh && !At(x, y + 1), se = x + 1 < mw && y + 1 < mh && !At(x + 1, y + 1);
					if (nw && ne)
						n = true;
					if (nw && sw)
						l = true;
					if (sw && se)
						s = true;
					if (ne && se)
						r = true;
					var count = 0;
					foreach (var v in new[] { l, n, s, r })
					{
						if (v)
							count++;
					}
					void Put(int i) => Blit(patterns[i], x * 6, y * 6);
					if ((s && n) || (r && l) || (l && n && se) || (l && s && ne) || (r && s && nw) || (r && n && sw))
					{
						Put(0);
					}
					else if (count == 2)
					{
						if (l && n)
							Put(5);
						else if (l && s)
							Put(6);
						else if (s && r)
							Put(7);
						else
							Put(8);
					}
					else if (count == 1)
					{
						if ((se && n) || (r && nw))
							Put(8);
						else if ((sw && n) || (ne && l))
							Put(5);
						else if ((nw && s) || (se && l))
							Put(6);
						else if ((ne && s) || (r && sw))
							Put(7);
						else if (n)
							Put(1);
						else if (l)
							Put(2);
						else if (s)
							Put(3);
						else
							Put(4);
					}
					else
					{
						var d = 0;
						foreach (var v in new[] { nw, ne, sw, se })
						{
							if (v)
								d++;
						}
						if (d == 2)
						{
							if (nw && se)
								Put(13);
							else if (ne && sw)
								Put(14);
						}
						else if (d == 1)
						{
							if (nw)
								Put(9);
							else if (sw)
								Put(10);
							else if (se)
								Put(11);
							else
								Put(12);
						}
						else
						{
							Put(15);
						}
					}
				}
			}
		}
		void RenderDetail(Func<LgRgb, bool> matches, int[] patterns, Func<LgRgb, int, int, int, int, bool, int> interior)
		{
			bool Missing(int x, int y) => In(x, y) && !matches(Src(x, y));
			for (var x = 0; x < w; x++)
			{
				for (var y = 0; y < h; y++)
				{
					var c = Src(x, y);
					if (!matches(c))
						continue;
					void Stamp(int i) => Set(x - 2, y, patterns[i]);
					bool l = Missing(x - 1, y), r = Missing(x + 1, y);
					bool nw = Missing(x - 1, y - 1), n = Missing(x, y - 1), ne = Missing(x + 1, y - 1);
					bool sw = Missing(x - 1, y + 1), s = Missing(x, y + 1), se = Missing(x + 1, y + 1);
					if (nw && ne)
						n = true;
					if (nw && sw)
						l = true;
					if (sw && se)
						s = true;
					if (ne && se)
						r = true;
					var count = 0;
					foreach (var v in new[] { l, n, s, r })
					{
						if (v)
							count++;
					}
					if ((n && s) || (l && r) || (l && n && se) || (l && s && ne) || (r && s && nw) || (r && n && sw))
					{
						Stamp(0);
					}
					else if (count == 2)
					{
						if (l && n)
							Stamp(1);
						else if (l && s)
							Stamp(2);
						else if (s && r)
							Stamp(3);
						else
							Stamp(4);
					}
					else if (count == 1)
					{
						if ((n && se) || (r && nw))
							Stamp(4);
						else if ((n && sw) || (l && ne))
							Stamp(1);
						else if ((s && nw) || (l && se))
							Stamp(2);
						else if ((s && ne) || (r && sw))
							Stamp(3);
						else if (n)
							Stamp(interior(c, x, y, 5, 6, true));
						else if (l)
							Stamp(7);
						else if (s)
							Stamp(interior(c, x, y, 8, 9, true));
						else
							Stamp(10);
					}
					else
					{
						var diagonal = 0;
						foreach (var v in new[] { nw, ne, sw, se })
						{
							if (v)
								diagonal++;
						}
						if (diagonal == 2)
						{
							if (nw && se)
								Stamp(15);
							else if (ne && sw)
								Stamp(16);
						}
						else if (diagonal == 1)
						{
							if (nw)
								Stamp(11);
							else if (sw)
								Stamp(12);
							else if (se)
								Stamp(13);
							else
								Stamp(14);
						}
						else
						{
							Stamp(interior(c, x, y, 0, 0, false));
						}
					}
				}
			}
		}
		bool[][] Overlay(LgRgb target)
		{
			int mw = (w + 5) / 6, mh = (h + 5) / 6;
			var mask = NewMask(mw, mh);
			for (var x = 0; x < mw; x++)
			{
				for (var y = 0; y < mh; y++)
				{
					var half = (y & 1) != 0 ? -1 : 0;
					int bx = x * 6 - 1 + half * 3, by = y * 6;
					int cx = bx + 6, cy = by + 2;
					if (cx < 0 || cx >= w || cy < 0 || cy >= h || !LgNear(working[cy * w + cx], target.R, target.G, target.B))
						continue;
					var foreign = false;
					for (var py = 0; py < 10 && !foreign; py++)
					{
						for (var px = 0; px < 8; px++)
						{
							int sx = bx + px + 2, sy = by + py;
							if (sx < 0 || sx >= w || sy < 0 || sy >= h)
								continue;
							var c = working[sy * w + sx];
							if (!LgNear(c, grass.R, grass.G, grass.B) && !LgNear(c, target.R, target.G, target.B))
							{
								foreign = true;
								break;
							}
						}
					}
					mask[y][x] = !foreign;
				}
			}
			return mask;
		}
		var mountainEdges = MountainEdges();
		var waterEdges = WaterEdges();
		Edge(BuildMask(mountain, true), mountainEdges);
		int[] sand = [LgSkip, 0x176, 0x188, 0x169, 0x177, 0x166, 0x167, 0x1a7, 0x178, 0x179, 0x197, 0x186, 0x189, 0x168, 0x187, 0xfe9, 0xff9, 0xf, 0x8, 0x12d, 0xaa, 0xab, 0x12d];
		int[] puddle = [LgSkip, 0x176, 0x188, 0x169, 0x177, 0x1c4, 0x1c5, 0x1d4, 0x1f6, 0x1f7, 0x1bb, 0x1c6, 0x196, 0x1b7, 0x1e7, 0xfe9, 0xff9, 0x1f4, 0x18e];
		for (var x = 0; x < w; x++)
		{
			for (var y = 0; y < h; y++)
			{
				if (LgNear(Src(x, y), 255, 0, 0))
					Set(x - 2, y, 0x10);
			}
		}
		RenderDetail(c => LgNear(c, 150, 110, 0) || LgNear(c, 113, 82, 0) || LgNear(c, 83, 61, 0), sand, (c, x, y, a, b, hasAb) =>
		{
			if (hasAb)
				return (x & 1) != 0 ? b : a;
			if (LgNear(c, 150, 110, 0))
				return 19 + (x & 1) + ((y & 1) << 1);
			return LgNear(c, 113, 82, 0) ? 18 : 17;
		});
		RenderDetail(c => LgNear(c, 0, 255, 255) || LgNear(c, 0, 179, 179), puddle, (c, x, y, a, b, hasAb) =>
		{
			if (hasAb)
				return (x & 1) != 0 ? b : a;
			return LgNear(c, 0, 255, 255) ? 18 : 17;
		});
		for (var x = 0; x + 1 < w; x += 2)
		{
			for (var y = 0; y + 1 < h; y += 2)
			{
				var c = Src(x, y);
				int[] typ, tiles;
				if (LgNear(c, 0, 106, 0))
				{
					typ = [0, 106, 0];
					tiles = [0x1a4, 0x1a5, 0x1b4, 0x1b5];
				}
				else if (LgNear(c, 0, 66, 0))
				{
					typ = [0, 66, 0];
					tiles = [0x2, 0x3, 0x12, 0x13];
				}
				else
				{
					continue;
				}
				var valid = true;
				for (var py = 0; py < 2; py++)
				{
					for (var px = 0; px < 2; px++)
					{
						var q = Src(x + px, y + py);
						if (!LgNear(q, grass.R, grass.G, grass.B) && !LgNear(q, typ[0], typ[1], typ[2]))
							valid = false;
					}
				}
				if (valid)
					StampGrass(P(2, tiles), x - 2, y);
			}
		}
		Edge(BuildMask(water, false), waterEdges);
		void RenderOverlay(bool[][] mask, LgOverlayPatterns s)
		{
			bool At(int x, int y) => y >= 0 && y < mask.Length && x >= 0 && x < mask[0].Length && mask[y][x];
			for (var x = 0; x < mask[0].Length; x++)
			{
				for (var y = 0; y < mask.Length; y++)
				{
					if (!At(x, y))
						continue;
					var half = (y & 1) != 0 ? -1 : 0;
					bool left = At(x - 1, y), right = At(x + 1, y);
					bool ul = At(x + half, y - 1), ur = At(x + half + 1, y - 1);
					bool dl = At(x + half, y + 1), dr = At(x + half + 1, y + 1);
					int bx = x * 6 - 1 + half * 3, by = y * 6;
					Blit(s.Base, bx + 1, by + 1);
					Blit(ur ? s.UrJoined : s.UrOpen, bx + 4, by);
					if (ur && !right)
						Blit(s.UrCorner, bx + 7, by + 1);
					if (!ur && !right)
						Blit(s.UrGap, bx + 7, by + 1);
					if (!right)
					{
						Blit(s.RightEdge, bx + 7, by + 3);
						if (!dr)
							Blit(s.RightCorner, bx + 7, by + 6);
					}
					if (!dr)
						Blit(s.RightWall, bx + 5, by + 6);
					if (dl && !dr)
						Blit(s.RightJoin, bx + 4, by + 6);
					Blit(ul ? s.UlJoined : s.UlOpen, bx + 1, by);
					if (ul && !left)
						Blit(s.UlCorner, bx, by + 1);
					if (!ul && !left)
						Blit(s.UlGap, bx, by + 1);
					if (!left)
					{
						Blit(s.LeftEdge, bx, by + 3);
						if (!dl)
							Blit(s.LeftCorner, bx, by + 6);
					}
					if (!dl)
						Blit(s.LeftWall, bx + 1, by + 6);
					if (!dl && dr)
						Blit(s.LeftJoin, bx + 3, by + 6);
					if (!dl && !dr)
						Blit(s.CenterWall, bx + 3, by + 6);
				}
			}
		}
		RenderOverlay(Overlay(trees), TreePatterns());
		RenderOverlay(Overlay(sandOverlay), SandPatterns());
		return world;
	}

	/// <summary>The pieces of the tree overlay.</summary>
	private static LgOverlayPatterns TreePatterns() => new()
	{
		Base = P(6, 0x19, 0x1a, 0x1b, 0x1c, 0x1d, 0x1e, 0x29, 0x2a, 0x2b, 0x2c, 0x2d, 0x2e, 0x39, 0x3a, 0x3b, 0x3c, 0x3d, 0x3e, 0x49, 0x4a, 0x4b, 0x4c, 0x4d, 0x4e, 0x59, 0x5a, 0x5b, 0x5c, 0x5d, 0x5e),
		UrJoined = P(3, 0x0c, 0xc2, 0xc3),
		UrOpen = P(3, 0x0c, 0x0d, 0x0e),
		UrCorner = P(1, 0xd1, 0xe1),
		UrGap = P(1, 0x1f, 0x2f),
		RightEdge = P(1, 0x3f, 0x4f, 0x5f),
		RightCorner = P(1, 0x6f, 0x7f),
		RightWall = P(2, 0x6d, 0x6e, 0x7d, 0x7e, 0x8d, 0x8e, 0x9d, LgSkip),
		RightJoin = P(1, 0x6c),
		UlJoined = P(3, 0xc0, 0xc1, 0x0b),
		UlOpen = P(3, 0x09, 0x0a, 0x0b),
		UlCorner = P(1, 0xd0, 0xe0),
		UlGap = P(1, 0x18, 0x28),
		LeftEdge = P(1, 0x38, 0x48, 0x58),
		LeftCorner = P(1, 0x68, 0x78),
		LeftWall = P(2, 0x69, 0x6a, 0x79, 0x7a, 0x89, 0x8a, LgSkip, 0x9a),
		LeftJoin = P(1, 0x6b),
		CenterWall = P(2, 0x6b, 0x6c, 0x7b, 0x7c, 0x8b, 0x8c, 0x9b, 0x9c),
	};

	/// <summary>The pieces of the sand overlay.</summary>
	private static LgOverlayPatterns SandPatterns() => new()
	{
		Base = P(6, 0x491, 0x492, 0x493, 0x494, 0x495, 0x496, 0x4a1, 0x4a2, 0x4a3, 0x4a4, 0x4a5, 0x4a6, 0x4b1, 0x4b2, 0x4b3, 0x4b4, 0x4b5, 0x4b6, 0x4c1, 0x4c2, 0x4c3, 0x4c4, 0x4c5, 0x4c6, 0x4d1, 0x4d2, 0x4d3, 0x4d4, 0x4d5, 0x4d6),
		UrJoined = P(3, 0x484, 0xe0e, 0xe0f),
		UrOpen = P(3, 0x484, 0x485, 0x486),
		UrCorner = P(1, 0xe1f, 0xe2f),
		UrGap = P(1, 0x497, 0x4a7),
		RightEdge = P(1, 0x4b7, 0x4c7, 0x4d7),
		RightCorner = P(1, 0x6f, 0x7f),
		RightWall = P(2, 0x4e5, 0x4e6, 0x7d, 0x7e, 0x8d, 0x8e, 0x9d, LgSkip),
		RightJoin = P(1, 0x4e4),
		UlJoined = P(3, 0xe0c, 0xe0d, 0x483),
		UlOpen = P(3, 0x481, 0x482, 0x483),
		UlCorner = P(1, 0xe1e, 0xe2e),
		UlGap = P(1, 0x490, 0x4a0),
		LeftEdge = P(1, 0x4b0, 0x4c0, 0x4d0),
		LeftCorner = P(1, 0x68, 0x78),
		LeftWall = P(2, 0x4e1, 0x4e2, 0x79, 0x7a, 0x89, 0x8a, LgSkip, 0x9a),
		LeftJoin = P(1, 0x4e3),
		CenterWall = P(2, 0x4e3, 0x4e4, 0x5b5, 0x5b6, 0x8b, 0x8c, 0x9b, 0x9c),
	};

	/// <summary>The sixteen edge pieces of mountains.</summary>
	private static LgPattern[] MountainEdges()
	{
		var m = new LgPattern[16];
		m[0] = P(1, LgSkip);
		m[1] = P(6, 0x9e, 0x9f, 0x9e, 0x9f, 0x9e, 0x9f, 0x8f, 0x8f, 0x8f, 0x8f, 0x8f, 0x8f, 0xaf, 0xae, 0xaf, 0xae, 0xaf, 0xae, 0x12e, 0x12f, 0x12e, 0x12f, 0x12e, 0x12f, 0xbf, 0xbe, 0xbf, 0xbe, 0xbf, 0xbe, 0xa8, 0xa8, 0xa8, 0xa8, 0xa8, 0xa8);
		m[2] = P(6, 0xac0, 0x8f, 0xd2, 0xd3, 0xd4, 0xd5, 0xac0, 0x8f, 0xe2, 0xe3, 0xe4, 0xd5, 0xac0, 0x8f, 0xd2, 0xd3, 0xd4, 0xd5, 0xac0, 0x8f, 0xe2, 0xe3, 0xe4, 0xd5, 0xac0, 0x8f, 0xd2, 0xd3, 0xd4, 0xd5, 0xac0, 0x8f, 0xe2, 0xe3, 0xe4, 0xd5);
		m[3] = P(6, 0xa9, 0xa9, 0xa9, 0xa9, 0xa9, 0xa9, 0xb9, 0xba, 0xb9, 0xba, 0xb9, 0xba, 0xc9, 0xca, 0xc9, 0xca, 0xc9, 0xca, 0xf9, 0xfa, 0xf9, 0xfa, 0xf9, 0xfa, 0x8f, 0x8f, 0x8f, 0x8f, 0x8f, 0x8f, 0xad1, 0xad0, 0xad1, 0xad0, 0xad1, 0xad0);
		m[4] = P(6, 0x110, 0x111, 0x112, 0x113, 0x8f, 0x82, 0x110, 0x121, 0x122, 0x123, 0x8f, 0x82, 0x110, 0x111, 0x112, 0x113, 0x8f, 0x82, 0x110, 0x121, 0x122, 0x123, 0x8f, 0x82, 0x110, 0x111, 0x112, 0x113, 0x8f, 0x82, 0x110, 0x121, 0x122, 0x123, 0x8f, 0x82);
		for (var i = 5; i < 15; i++)
			m[i] = P(1, LgSkip);
		m[5] = P(6, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0xc6, LgSkip, LgSkip, LgSkip, LgSkip, 0xf0, 0x8f, LgSkip, LgSkip, LgSkip, 0xf0, 0x8f, 0xf1, LgSkip, LgSkip, 0xf0, 0x8f, 0xf1, 0xf2, LgSkip, 0xf0, 0x8f, 0xf1, 0xf2, 0xf3, 0xf0, 0x8f, 0xf1, 0xf2, 0xf3, 0xf4);
		m[6] = P(6, 0xac1, 0x8f, 0xac2, 0x180, 0xb8, 0xf7, LgSkip, 0xac1, 0x8f, 0xac2, 0x191, 0xb8, LgSkip, LgSkip, 0xac1, 0x8f, 0xac2, 0x180, LgSkip, LgSkip, LgSkip, 0xac1, 0x8f, 0xac2, LgSkip, LgSkip, LgSkip, LgSkip, 0xac1, 0x8f, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0xac1);
		m[7] = P(6, 0xfc, 0xbb, 0xef, 0xac3, 0x8f, 0x92, 0xbb, 0xfe, 0xac3, 0x8f, 0x92, LgSkip, 0xef, 0xac3, 0x8f, 0x92, LgSkip, LgSkip, 0xac3, 0x8f, 0x92, LgSkip, LgSkip, LgSkip, 0x8f, 0x92, LgSkip, LgSkip, LgSkip, LgSkip, 0x92, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip);
		m[8] = P(6, 0xcd, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0x8f, 0x105, LgSkip, LgSkip, LgSkip, LgSkip, 0x104, 0x8f, 0x105, LgSkip, LgSkip, LgSkip, 0x103, 0x104, 0x8f, 0x105, LgSkip, LgSkip, 0x102, 0x103, 0x104, 0x8f, 0x105, LgSkip, 0x101, 0x102, 0x103, 0x104, 0x8f, 0x105);
		m[9] = P(6, 0x8f, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, LgSkip, 0xf2, 0xf3, 0xf4, 0xf5, LgSkip, LgSkip, 0xf3, 0xf4, 0xf5, LgSkip, LgSkip, LgSkip, 0xf4, 0xf5, LgSkip, LgSkip, LgSkip, LgSkip, 0xf5, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip);
		m[10] = P(6, 0xe7, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0xf7, 0xe7, LgSkip, LgSkip, LgSkip, LgSkip, 0xb8, 0xf7, 0xe7, LgSkip, LgSkip, LgSkip, 0x191, 0xb8, 0xf7, 0xe7, LgSkip, LgSkip, 0xac2, 0x180, 0xb8, 0xf7, 0xe7, LgSkip, 0x8f, 0xac2, 0x191, 0xb8, 0xf7, 0xe7);
		m[11] = P(6, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0xec, LgSkip, LgSkip, LgSkip, LgSkip, 0xec, 0xfc, LgSkip, LgSkip, LgSkip, 0xec, 0xfc, 0xbb, LgSkip, LgSkip, 0xec, 0xfc, 0xbb, 0xfe, LgSkip, 0xec, 0xfc, 0xbb, 0xef, 0xac3, 0xec, 0xfc, 0xbb, 0xfe, 0xac3, 0x8f);
		m[12] = P(6, 0x100, 0x101, 0x102, 0x103, 0x104, 0x8f, LgSkip, 0x100, 0x101, 0x102, 0x103, 0x104, LgSkip, LgSkip, 0x100, 0x101, 0x102, 0x103, LgSkip, LgSkip, LgSkip, 0x100, 0x101, 0x102, LgSkip, LgSkip, LgSkip, LgSkip, 0x100, 0x101, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0x100);
		m[13] = P(6, 0x8f, 0xf1, 0xf2, 0xf3, 0xf4, 0xae0, 0xf1, 0xf2, 0xf3, 0xf4, 0xae0, 0xfc, 0xf2, 0xf3, 0xf4, 0xae0, 0xfc, 0xbb, 0xf3, 0xf4, 0xae0, 0xfc, 0xbb, 0xfe, 0xf4, 0xae0, 0xfc, 0xbb, 0xef, 0xac3, 0xae0, 0xfc, 0xbb, 0xfe, 0xac3, 0x8f);
		m[14] = P(6, 0xae1, 0x101, 0x102, 0x103, 0x104, 0x8f, 0xf7, 0xae1, 0x101, 0x102, 0x103, 0x104, 0xb8, 0xf7, 0xae1, 0x101, 0x102, 0x103, 0x191, 0xb8, 0xf7, 0xae1, 0x101, 0x102, 0xac2, 0x180, 0xb8, 0xf7, 0xae1, 0x101, 0x8f, 0xac2, 0x191, 0xb8, 0xf7, 0xae1);
		m[15] = P(1, LgSkip);
		return m;
	}

	/// <summary>The sixteen edge pieces of water.</summary>
	private static LgPattern[] WaterEdges()
	{
		var m = new LgPattern[16];
		m[0] = P(1, LgSkip);
		m[1] = P(6, 0xa9, 0xa9, 0xa9, 0xa9, 0xa9, 0xa9, 0xb9, 0xba, 0xb9, 0xba, 0xb9, 0xba, 0xc9, 0xca, 0xc9, 0xca, 0xc9, 0xca, 0x22e, 0x22f, 0x22e, 0x22f, 0x22e, 0x22f, 0x23e, 0x23f, 0x23e, 0x23f, 0x23e, 0x23f, 0x24e, 0x24f, 0x24e, 0x24f, 0x24e, 0x24f);
		m[2] = P(6, 0x110, 0x111, 0x112, 0x107, 0x108, 0x109, 0x110, 0x121, 0x122, 0x117, 0x118, 0x119, 0x110, 0x111, 0x112, 0x107, 0x108, 0x109, 0x110, 0x121, 0x122, 0x117, 0x118, 0x119, 0x110, 0x111, 0x112, 0x107, 0x108, 0x109, 0x110, 0x121, 0x122, 0x117, 0x118, 0x119);
		m[3] = P(6, 0x10e, 0x10f, 0x10e, 0x10f, 0x10e, 0x10f, 0x11e, 0x11f, 0x11e, 0x11f, 0x11e, 0x11f, 0x12e, 0x12f, 0x12e, 0x12f, 0x12e, 0x12f, 0x98, 0x99, 0x98, 0x99, 0x98, 0x99, 0xbe, 0xbf, 0xbe, 0xbf, 0xbe, 0xbf, 0xa8, 0xa8, 0xa8, 0xa8, 0xa8, 0xa8);
		m[4] = P(6, 0x1cd, 0x1ce, 0x1cf, 0x232, 0x233, 0xd5, 0x1dd, 0x1de, 0x1df, 0x242, 0x243, 0xd5, 0x1cd, 0x1ce, 0x1cf, 0x232, 0x233, 0xd5, 0x1dd, 0x1de, 0x1df, 0x242, 0x243, 0xd5, 0x1cd, 0x1ce, 0x1cf, 0x232, 0x233, 0xd5, 0x1dd, 0x1de, 0x1df, 0x242, 0x243, 0xd5);
		for (var i = 5; i < 9; i++)
			m[i] = P(1, LgSkip);
		m[5] = P(6, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0xec, LgSkip, LgSkip, LgSkip, LgSkip, 0xec, 0xfc, LgSkip, LgSkip, LgSkip, 0xec, 0xfc, 0xbb, LgSkip, LgSkip, 0xec, 0xfc, 0xbb, 0xfe, LgSkip, 0xec, 0xfc, 0xbb, 0xef, 0x126, 0xec, 0xfc, 0xbb, 0xfe, 0x126, 0x127);
		m[6] = P(6, 0x100, 0x101, 0x102, 0x103, 0x131, 0x132, LgSkip, 0x100, 0x101, 0x102, 0x103, 0x131, LgSkip, LgSkip, 0x100, 0x101, 0x102, 0x103, LgSkip, LgSkip, LgSkip, 0x100, 0x101, 0x102, LgSkip, LgSkip, LgSkip, LgSkip, 0x100, 0x101, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0x100);
		m[7] = P(6, 0x3cd, 0x3bd, 0xf2, 0xf3, 0xf4, 0xf5, 0x3bd, 0xf2, 0xf3, 0xf4, 0xf5, LgSkip, 0xf2, 0xf3, 0xf4, 0xf5, LgSkip, LgSkip, 0xf3, 0xf4, 0xf5, LgSkip, LgSkip, LgSkip, 0xf4, 0xf5, LgSkip, LgSkip, LgSkip, LgSkip, 0xf5, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip);
		m[8] = P(6, 0xe7, LgSkip, LgSkip, LgSkip, LgSkip, LgSkip, 0xf7, 0xe7, LgSkip, LgSkip, LgSkip, LgSkip, 0xb8, 0xf7, 0xe7, LgSkip, LgSkip, LgSkip, 0x191, 0xb8, 0xf7, 0xe7, LgSkip, LgSkip, 0x236, 0x180, 0xb8, 0xf7, 0xe7, LgSkip, 0x235, 0x236, 0x191, 0xb8, 0xf7, 0xe7);
		m[9] = P(6, 0xfc, 0xbb, 0xfe, 0x126, 0x127, 0x128, 0xbb, 0xfe, 0x126, 0x127, 0x128, 0x142, 0xfe, 0x126, 0x127, 0x128, 0x142, 0x142, 0x126, 0x127, 0x128, 0x142, 0x142, 0x142, 0x127, 0x128, 0x142, 0x142, 0x142, 0x142, 0x128, 0x142, 0x142, 0x142, 0x142, 0x142);
		m[10] = P(6, 0x133, 0x142, 0x142, 0x142, 0x142, 0x142, 0x132, 0x133, 0x142, 0x142, 0x142, 0x142, 0x131, 0x132, 0x133, 0x142, 0x142, 0x142, 0x103, 0x131, 0x132, 0x133, 0x142, 0x142, 0x102, 0x103, 0x131, 0x132, 0x133, 0x142, 0x101, 0x102, 0x103, 0x131, 0x132, 0x133);
		m[11] = P(6, 0x142, 0x142, 0x142, 0x142, 0x142, 0x3cc, 0x142, 0x142, 0x142, 0x142, 0x3cc, 0x3cd, 0x142, 0x142, 0x142, 0x3cc, 0x3cd, 0x3bd, 0x142, 0x142, 0x3cc, 0x3cd, 0x3bd, 0xf2, 0x142, 0x3cc, 0x3cd, 0x3bd, 0xf2, 0xf3, 0x3cc, 0x3cd, 0x3bd, 0xf2, 0xf3, 0xf4);
		m[12] = P(6, 0x234, 0x235, 0x236, 0x191, 0xb8, 0xf7, 0x142, 0x234, 0x235, 0x236, 0x191, 0xb8, 0x142, 0x142, 0x234, 0x235, 0x236, 0x191, 0x142, 0x142, 0x142, 0x234, 0x235, 0x236, 0x142, 0x142, 0x142, 0x142, 0x234, 0x235, 0x142, 0x142, 0x142, 0x142, 0x142, 0x234);
		m[13] = P(6, 0xfc, 0xbb, 0xfe, 0x126, 0x127, 0x721, 0xbb, 0xfe, 0x126, 0x127, 0x721, 0x3cd, 0xfe, 0x126, 0x127, 0x721, 0x3cd, 0x3bd, 0x126, 0x127, 0x721, 0x3cd, 0x3bd, 0xf2, 0x127, 0x721, 0x3cd, 0x3bd, 0xf2, 0xf3, 0x721, 0x3cd, 0x3bd, 0xf2, 0xf3, 0xf4);
		m[14] = P(6, 0x720, 0x235, 0x236, 0x191, 0xb8, 0xf7, 0x132, 0x720, 0x235, 0x236, 0x191, 0xb8, 0x131, 0x132, 0x720, 0x235, 0x236, 0x191, 0x103, 0x131, 0x132, 0x720, 0x235, 0x236, 0x102, 0x103, 0x131, 0x132, 0x720, 0x235, 0x101, 0x102, 0x103, 0x131, 0x132, 0x720);
		m[15] = P(6, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142, 0x142);
		return m;
	}

	/// <summary>Makes the level files and the map file of a world from the grid.</summary>
	private static (List<LgGenFile> Files, string GmapName) BuildLevelGenFiles(LevelGenState g, string prefix, bool links)
	{
		if (g.W % 64 != 0 || g.H % 64 != 0)
			throw new InvalidOperationException("Map width and height must both be multiples of 64.");
		int cols = g.W / 64, rows = g.H / 64;
		var levels = PaintLevelGenWorld(g);
		var files = new List<LgGenFile>(cols * rows + 1);
		string Stem(int col, int row) => LgLevelStem(prefix, LgLevelName(col, row, cols, rows));
		for (var row = 0; row < rows; row++)
		{
			for (var col = 0; col < cols; col++)
			{
				var name = LgLevelName(col, row, cols, rows);
				var linkLines = new List<string>();
				if (links)
				{
					if (col > 0)
						linkLines.Add($"LINK {Stem(col - 1, row)}.nw 0 0 1 64 61 playery");
					if (col + 1 < cols)
						linkLines.Add($"LINK {Stem(col + 1, row)}.nw 63 0 1 64 0 playery");
					if (row > 0)
						linkLines.Add($"LINK {Stem(col, row - 1)}.nw 0 0 64 1 playerx 61");
					if (row + 1 < rows)
						linkLines.Add($"LINK {Stem(col, row + 1)}.nw 0 63 64 1 playerx 0");
				}
				files.Add(new LgGenFile(LgLevelStem(prefix, name) + ".nw", LgLevelText(levels[row * cols + col], linkLines)));
			}
		}
		var gmapName = LevelGenGmapName(prefix);
		var names = new List<string>();
		for (var row = 0; row < rows; row++)
			names.Add(string.Join(",", Enumerable.Range(0, cols).Select(col => "\"" + Stem(col, row) + ".nw\"")));
		files.Add(new LgGenFile(gmapName + ".gmap", string.Create(CultureInfo.InvariantCulture, $"GRMAP001\r\nWIDTH {cols}\r\nHEIGHT {rows}\r\nLEVELNAMES\r\n") + string.Join("\r\n", names) + "\r\nLEVELNAMESEND\r\n"));
		return (files, gmapName);
	}

	private async System.Threading.Tasks.Task WriteLevelGenFilesAsync(string dir, List<LgGenFile> files)
	{
		foreach (var file in files)
			await Storage.WriteAsync(System.IO.Path.Combine(dir, file.Name), ByteText.Encode(file.Text)).ConfigureAwait(true);
	}

	private static byte[] LevelGenZip(List<LgGenFile> files)
	{
		using var buffer = new MemoryStream();
		using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
		{
			foreach (var file in files)
			{
				var entry = archive.CreateEntry(file.Name);
				using var stream = entry.Open();
				var bytes = ByteText.Encode(file.Text);
				stream.Write(bytes, 0, bytes.Length);
			}
		}
		return buffer.ToArray();
	}
}
