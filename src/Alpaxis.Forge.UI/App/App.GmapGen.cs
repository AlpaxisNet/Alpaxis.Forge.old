using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>A file of a generated map.</summary>
/// <param name="Name">The file name.</param>
/// <param name="Content">What it holds.</param>
public sealed record GmapFile(string Name, string Content);

public sealed partial class ForgeEditor
{
	private static readonly Regex GmapTilesetLine = new(@"^TILESET\s", RegexOptions.Multiline | RegexOptions.CultureInvariant);

	private static string GmapCoords(int x, int y, int cx, int cy, bool lettered)
	{
		if (lettered)
		{
			static string Pair(int i) => new string([(char)(97 + i / 26), (char)(97 + i % 26)]);
			return Pair(x - 1) + "-" + Pair(y - 1);
		}
		static int Offset(int v, int center) => v >= center ? v - center : center - v - 1;
		return string.Create(CultureInfo.InvariantCulture, $"{Offset(x, cx):00}-{Offset(y, cy):00}");
	}

	/// <summary>Makes the level files and the map file the generator's fields ask for; throws when the fields do not hold valid values.</summary>
	private static (List<GmapFile> Files, string Prefix) GmapFiles(GmapGenState g)
	{
		var prefix = g.Name.Trim();
		static int Number(string s) => GoNumber.Atoi(s);
		static double Real(string s, double fallback) => GoNumber.TryParseFloat(s.Trim(), out var v) && v != 0 ? v : fallback;
		int w = Number(g.W), h = Number(g.H), cx = Number(g.CX), cy = Number(g.CY);
		if (prefix == "" || w < 1 || h < 1 || cx < 1 || cy < 1)
			throw new InvalidOperationException("Please fill in all fields with valid values.");
		var tileset = g.Tileset.Trim();
		if (tileset == "")
			tileset = g.Terrain ? "picso.png" : "pics1.png";
		string Name(int x, int y) => prefix + "_" + GmapCoords(x, y, cx, cy, !g.Numbered) + ".nw";
		var body = g.Template;
		if (body == "")
		{
			var board = new StringBuilder();
			for (var i = 0; i < 64; i++)
				board.Append(CultureInfo.InvariantCulture, $"BOARD 0 {i} 64 0 ").Append(string.Join("/", System.Linq.Enumerable.Repeat("f", 64))).Append('\n');
			body = board.ToString();
		}
		if (!GmapTilesetLine.IsMatch("GLEVNW01\n" + body))
			body += "TILESET " + tileset + (g.Terrain ? " 5" : "") + "\n";
		var files = new List<GmapFile>();
		var index = new StringBuilder();
		index.Append(CultureInfo.InvariantCulture, $"GRMAP001\nWIDTH {w}\nHEIGHT {h}\nTILESET {tileset}\nLEVELNAMES\n");
		for (var y = 1; y <= h; y++)
		{
			for (var x = 1; x <= w; x++)
			{
				var content = "GLEVNW01\n" + body;
				if (g.Links)
				{
					void Link(bool ok, int dx, int dy, string tail)
					{
						if (ok)
							content += "LINK " + Name(x + dx, y + dy) + " " + tail + "\n";
					}
					Link(x > 1, -1, 0, "0 0 1 64 61 playery");
					Link(x < w, 1, 0, "63 0 1 64 0 playery");
					Link(y > 1, 0, -1, "0 0 64 1 playerx 61");
					Link(y < h, 0, 1, "0 63 64 1 playerx 0");
				}
				index.Append('"').Append(Name(x, y)).Append('"');
				if (x < w)
					index.Append(',');
				files.Add(new GmapFile(Name(x, y), content));
			}
			index.Append('\n');
		}
		index.Append("LEVELNAMESEND\n");
		var text = index.ToString();
		if (g.Terrain)
		{
			var terrain = GMap.Parse(ByteText.Encode(text));
			var seed = (long)Real(g.Seed, 0);
			terrain.MapSeed = unchecked((uint)seed);
			terrain.MapHeight = Real(g.Height, 0);
			terrain.MapChaos = Real(g.Chaos, 0.6);
			terrain.LevelHeight = Real(g.LevH, 0);
			terrain.LevelChaos = Real(g.LevChaos, 0.6);
			terrain.Regenerate(true);
			text = ByteText.Decode(terrain.SaveText());
		}
		files.Add(new GmapFile(prefix + ".gmap", text));
		return (files, prefix);
	}

	private void GenerateGmap(GmapGenState g)
	{
		List<GmapFile> files;
		string prefix;
		try
		{
			(files, prefix) = GmapFiles(g);
		}
		catch (Exception failure) when (failure is InvalidOperationException or LevelFormatException)
		{
			g.Status = failure.Message;
			g.Failed = true;
			return;
		}
		var gmapName = files[^1].Name;
		g.Status = "Generating...";
		g.Failed = false;
		Fire(async () =>
		{
			try
			{
				if (!Host.CanChooseFolder)
				{
					using var archive = new System.IO.MemoryStream();
					using (var writer = new ZipArchive(archive, ZipArchiveMode.Create, true))
					{
						foreach (var file in files)
						{
							using var stream = writer.CreateEntry(file.Name).Open();
							var bytes = ByteText.Encode(file.Content);
							stream.Write(bytes, 0, bytes.Length);
						}
					}
					var saved = await Host.SaveFileAsync(prefix + ".zip", archive.ToArray()).ConfigureAwait(true);
					if (saved is null)
					{
						g.Status = "";
						return;
					}
					g.Status = string.Create(CultureInfo.InvariantCulture, $"Downloaded {prefix}.zip ({files.Count} files).");
					g.Failed = false;
					if (g.OpenAfter)
						OpenGeneratedGmap(ByteText.Encode(files[^1].Content), gmapName, "");
					return;
				}
				var dir = await Host.PickFolderAsync().ConfigureAwait(true);
				if (string.IsNullOrEmpty(dir))
				{
					g.Status = "";
					return;
				}
				foreach (var file in files)
					await Storage.WriteAsync(System.IO.Path.Combine(dir, file.Name), ByteText.Encode(file.Content)).ConfigureAwait(true);
				g.Status = string.Create(CultureInfo.InvariantCulture, $"Saved {files.Count} files to folder.");
				if (g.OpenAfter)
					OpenGeneratedGmap(null, gmapName, System.IO.Path.Combine(dir, gmapName));
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or ArgumentException or LevelFormatException)
			{
				g.Status = failure.Message;
				g.Failed = true;
			}
		});
	}

	private void ChooseGmapTemplate() => Fire(async () =>
	{
		var picked = await Host.PickFileAsync(".nw").ConfigureAwait(true);
		if (picked is null)
			return;
		_tool.GmapGen.TemplateName = picked.Name == "" ? "template.nw" : GoPath.Base(picked.Name);
		_tool.GmapGen.Template = ByteText.Decode(picked.Content);
	});

	private void OpenGeneratedGmap(byte[]? data, string name, string path)
	{
		Fire(async () =>
		{
			LevelDocument? level;
			try
			{
				level = data is null ? await LevelDocument.OpenAsync(Assets, Art, Storage, path).ConfigureAwait(true) : LevelDocument.Load(Assets, Art, data, name);
			}
			catch (Exception failure) when (failure is System.IO.IOException or LevelFormatException)
			{
				_tool.GmapGen.Status = failure.Message;
				_tool.GmapGen.Failed = true;
				return;
			}
			if (level is null)
			{
				_tool.GmapGen.Status = "File not found: " + path;
				_tool.GmapGen.Failed = true;
				return;
			}
			level.CenterView(900, 620);
			AddLevelTab(level);
			ShowGmap = false;
		});
	}

	/// <summary>Draws the dialog of the gmap generator; it can be dragged by its title.</summary>
	public void DrawGmapDialog(UiContext c, RectI window)
	{
		var g = _tool.GmapGen;
		var height = 366;
		if (g.Terrain)
			height += 106;
		var r = Centered(window, 420, height).Add(g.Offset);
		c.MarkRect("gmap.dialog", r);
		c.Fill(r, new Rgba(0x25, 0x25, 0x25));
		c.Stroke(r, 1, new Rgba(0x3a, 0x3a, 0x3a));
		var title = RectI.From(r.Min.X + 1, r.Min.Y + 1, r.Max.X - 1, r.Min.Y + 35);
		c.MarkRect("gmap.title", title);
		c.Fill(title, new Rgba(0x2a, 0x2a, 0x2a));
		c.Fill(RectI.From(title.Min.X, title.Max.Y - 1, title.Max.X, title.Max.Y), new Rgba(0x11, 0x11, 0x11));
		if (Assets.Image("icons/gmapgen.png") is { } mark)
			c.DrawImage(mark, RectI.From(title.Min.X + 15, title.Min.Y + 8, title.Min.X + 31, title.Min.Y + 24), true);
		c.TextMid(RectI.From(title.Min.X + 39, title.Min.Y, title.Max.X - 50, title.Max.Y), "Gmap Generator", 13, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Start);
		var drag = Area("gmTitle").Update(c.Frame, title, PointerCursor.Move);
		var at = drag.Position + title.Min;
		if (drag.Started)
		{
			g.Grab = at - g.Offset;
		}
		else if (drag.Dragging)
		{
			g.Offset = at - g.Grab;
			c.Invalidate();
		}
		var closeR = RectI.From(title.Max.X - 40, title.Min.Y + 6, title.Max.X - 12, title.Min.Y + 27);
		if (Area("gmX").Update(c.Frame, closeR, PointerCursor.Pointer).Clicked)
		{
			ShowGmap = false;
		}
		else
		{
			c.Fill(closeR, new Rgba(0x3a, 0x3a, 0x3a));
			c.DrawIcon(Icon("times", new Rgba(0xdd, 0xdd, 0xdd)), RectI.From(title.Max.X - 35, title.Min.Y + 10, title.Max.X - 23, title.Min.Y + 22));
		}

		if (!g.Ready)
		{
			_tool.GmapGen = g = new GmapGenState { W = "2", H = "2", CX = "1", CY = "1", Tileset = "picso.png", Seed = "1", Height = "4", Chaos = "0.6", LevH = "0", LevChaos = "0.6", Numbered = true, Terrain = g.Terrain, Offset = g.Offset, Grab = g.Grab, Ready = true };
		}
		var bx = r.Min.X + 15;
		var by = r.Min.Y + 49;
		var grey = new Rgba(0xaa, 0xaa, 0xaa);
		var edge = new Rgba(0x3a, 0x3a, 0x3a);
		var dark = new Rgba(0x1a, 0x1a, 0x1a);
		var checkBlue = new Rgba(0x00, 0x75, 0xff);
		void Label(int x, int y, string text) => c.Text(RectI.From(x, y, x + 200, y + 18), text, 12, grey, TextAlign.Start);
		string InputBox(string id, RectI rect, string value, string hint)
		{
			c.MarkRect(id, rect);
			c.Fill(rect, dark);
			c.Stroke(rect, 1, edge);
			return c.Input(Input(id), RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 1, rect.Max.Y - 1), value, hint).Text;
		}
		bool Check(string id, RectI rect, string text, bool value)
		{
			c.MarkRect(id, rect);
			var box = RectI.From(rect.Min.X, rect.Min.Y + (rect.Dy - 13) / 2, rect.Min.X + 13, rect.Min.Y + (rect.Dy - 13) / 2 + 13);
			if (value)
			{
				c.Fill(box, checkBlue);
				c.CheckMark(box, IconWhite);
			}
			else
			{
				c.Fill(box, dark);
				c.Stroke(box, 1, new Rgba(0x55, 0x55, 0x55));
			}
			c.TextMid(RectI.From(box.Max.X + 6, rect.Min.Y, rect.Max.X, rect.Max.Y), text, 12, grey, TextAlign.Start);
			return Area(id).Update(c.Frame, rect, PointerCursor.Pointer).Clicked ? !value : value;
		}
		bool Radio(string id, RectI rect, string text, bool value)
		{
			c.MarkRect(id, rect);
			var box = RectI.From(rect.Min.X, rect.Min.Y + (rect.Dy - 13) / 2, rect.Min.X + 13, rect.Min.Y + (rect.Dy - 13) / 2 + 13);
			c.FillEllipse(box, value ? checkBlue : new Rgba(0x76, 0x76, 0x76));
			c.FillEllipse(box.Inset(1), IconWhite);
			if (value)
				c.FillEllipse(box.Inset(3), checkBlue);
			c.TextMid(RectI.From(box.Max.X + 6, rect.Min.Y, rect.Max.X, rect.Max.Y), text, 12, grey, TextAlign.Start);
			return Area(id).Update(c.Frame, rect, PointerCursor.Pointer).Clicked || value;
		}
		string NumberField(string id, RectI rect, string value, double step, double low)
		{
			c.MarkRect(id, rect);
			c.Fill(rect, dark);
			c.Stroke(rect, 1, edge);
			var typed = c.Input(Input(id), RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 18, rect.Max.Y - 1), value, "").Text;
			if (typed != value)
				value = typed;
			string Spin(double delta)
			{
				var n = GoNumber.ParseFloat(value.Trim());
				var next = GoNumber.FormatPlain(GoMathRoundThousandths(Math.Max(low, n + delta)));
				Input(id).SetText(next);
				return next;
			}
			var up = Area(id + "Up").Update(c.Frame, RectI.From(rect.Max.X - 16, rect.Min.Y + 1, rect.Max.X - 1, rect.Min.Y + rect.Dy / 2), PointerCursor.Pointer);
			var down = Area(id + "Down").Update(c.Frame, RectI.From(rect.Max.X - 16, rect.Min.Y + rect.Dy / 2, rect.Max.X - 1, rect.Max.Y - 1), PointerCursor.Pointer);
			c.TextMid(RectI.From(rect.Max.X - 17, rect.Min.Y, rect.Max.X - 2, rect.Min.Y + rect.Dy / 2), "▲", 9, new Rgba(0xcc, 0xcc, 0xcc), TextAlign.Center);
			c.TextMid(RectI.From(rect.Max.X - 17, rect.Min.Y + rect.Dy / 2, rect.Max.X - 2, rect.Max.Y), "▼", 9, new Rgba(0xcc, 0xcc, 0xcc), TextAlign.Center);
			if (up.Clicked)
				value = Spin(step);
			if (down.Clicked)
				value = Spin(-step);
			return value;
		}

		Label(bx, by, "Prefix");
		Label(bx + 264, by, "Tileset");
		g.Name = InputBox("gmPrefix", RectI.From(bx, by + 21, bx + 252, by + 43), g.Name, "mymap");
		g.Tileset = InputBox("gmTileset", RectI.From(bx + 264, by + 21, bx + 264 + 120, by + 43), g.Tileset, "picso.png");
		var row2 = by + 53;
		const int CellW = 88;
		const int Gap = 12;
		(string Label, string Id)[] columns = [("Width", "gmW"), ("Height", "gmH"), ("Center X", "gmCX"), ("Center Y", "gmCY")];
		for (var i = 0; i < columns.Length; i++)
		{
			var x = bx + i * (CellW + Gap);
			Label(x, row2, columns[i].Label);
			var field = RectI.From(x, row2 + 21, x + 80, row2 + 43);
			switch (i)
			{
				case 0:
					g.W = NumberField(columns[i].Id, field, g.W, 1, 1);
					break;
				case 1:
					g.H = NumberField(columns[i].Id, field, g.H, 1, 1);
					break;
				case 2:
					g.CX = NumberField(columns[i].Id, field, g.CX, 1, 1);
					break;
				default:
					g.CY = NumberField(columns[i].Id, field, g.CY, 1, 1);
					break;
			}
		}
		var row3 = row2 + 53;
		g.Links = Check("gmLinks", RectI.From(bx, row3, bx + 160, row3 + 18), "Add level links", g.Links);
		g.Terrain = Check("gmTerrain", RectI.From(bx + 120, row3, bx + 300, row3 + 18), "Terrain", g.Terrain);
		if (g.Terrain)
		{
			string Field(int column, int line, string text, string id, string value, double step)
			{
				int x = bx + column * 132, y = row3 + 28 + line * 53;
				Label(x, y, text);
				return NumberField(id, RectI.From(x, y + 21, x + 90, y + 43), value, step, -1e12);
			}
			g.Seed = Field(0, 0, "Seed", "gmSeed", g.Seed, 1);
			g.Height = Field(1, 0, "Map height", "gmHeight", g.Height, 0.1);
			g.Chaos = Field(2, 0, "Chaos", "gmChaos", g.Chaos, 0.05);
			g.LevH = Field(0, 1, "Level height", "gmLevHeight", g.LevH, 0.1);
			g.LevChaos = Field(1, 1, "Level chaos", "gmLevChaos", g.LevChaos, 0.05);
			row3 += 106;
		}
		var row4 = row3 + 28;
		g.Numbered = Radio("gmNumbered", RectI.From(bx, row4, bx + 150, row4 + 18), "Numbered (00-01)", g.Numbered);
		var lettered = !g.Numbered;
		lettered = Radio("gmLettered", RectI.From(bx + 164, row4, bx + 330, row4 + 18), "Lettered (aa-aa)", lettered);
		if (lettered)
			g.Numbered = false;
		var row5 = row4 + 28;
		Label(bx, row5, "Template .nw (optional)");
		var templateR = RectI.From(bx, row5 + 21, bx + 242, row5 + 43);
		c.MarkRect("gmTemplate", templateR);
		c.Fill(templateR, dark);
		c.Stroke(templateR, 1, edge);
		c.TextMid(templateR.Inset(6), g.TemplateName == "" ? "no template" : g.TemplateName, 12, new Rgba(0x66, 0x66, 0x66), TextAlign.Start);
		bool Btn(string id, RectI rect, string text)
		{
			c.MarkRect(id, rect);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			var fill = info.Hover ? new Rgba(0x4a, 0x4a, 0x4a) : new Rgba(0x3a, 0x3a, 0x3a);
			c.Bevel(rect, fill, fill, info.Pressed && info.Hover);
			c.TextMid(rect, text, 12, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Center);
			return info.Clicked;
		}
		if (Btn("gmBrowse", RectI.From(bx + 248, row5 + 21, bx + 322, row5 + 43), "Browse"))
			ChooseGmapTemplate();
		if (Btn("gmClear", RectI.From(bx + 328, row5 + 21, bx + 390, row5 + 43), "Clear"))
		{
			g.Template = "";
			g.TemplateName = "";
		}
		var row6 = row5 + 57;
		g.OpenAfter = Check("gmOpenAfter", RectI.From(bx, row6, bx + 300, row6 + 18), "Open in editor after generating", g.OpenAfter);
		var statusColor = new Rgba(0x66, 0xcc, 0x66);
		if (g.Failed)
			statusColor = new Rgba(0xff, 0x66, 0x66);
		else if (g.Status == "Generating...")
			statusColor = grey;
		c.Text(RectI.From(bx, row6 + 28, r.Max.X - 15, row6 + 46), g.Status, 12, statusColor, TextAlign.Start);
		var footerY = row6 + 61;
		c.Fill(RectI.From(bx, footerY - 10, r.Max.X - 15, footerY - 9), new Rgba(0x2a, 0x2a, 0x2a));
		if (Btn("gmGenerate", RectI.From(bx + 237, footerY, bx + 320, footerY + 22), "Generate"))
			GenerateGmap(g);
		if (Btn("gmCancel", RectI.From(bx + 328, footerY, bx + 390, footerY + 22), "Close"))
			ShowGmap = false;
	}

	private static double GoMathRoundThousandths(double value) => Alpaxis.Forge.Numerics.GoMath.Round(value * 1000) / 1000;
}
