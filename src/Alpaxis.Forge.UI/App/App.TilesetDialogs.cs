using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>One tile definition in the file the dialog imports and exports.</summary>
public sealed class TiledefEntry
{
	/// <summary>The picture.</summary>
	[JsonPropertyName("img")]
	public string Img { get; set; } = "";

	/// <summary>The level name prefix.</summary>
	[JsonPropertyName("levelstart")]
	public string LevelStart { get; set; } = "";

	/// <summary>The type: 2 for an overlay.</summary>
	[JsonPropertyName("type")]
	public int Type { get; set; }

	/// <summary>The x position of an overlay.</summary>
	[JsonPropertyName("x")]
	public int X { get; set; }

	/// <summary>The y position of an overlay.</summary>
	[JsonPropertyName("y")]
	public int Y { get; set; }

	/// <summary>Whether the definition is in force; absent means yes.</summary>
	[JsonPropertyName("visible")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public bool? Visible { get; set; }
}

/// <summary>The JSON shape of a tile definition list, described at build time.</summary>
[JsonSerializable(typeof(List<TiledefEntry>))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class TiledefJson : JsonSerializerContext
{
}

public sealed partial class ForgeEditor
{
	private TilesetDialogState? _tsDlg;

	private static byte[] MarshalTiledefs(List<Tiledef> definitions)
	{
		var list = definitions.Select(definition => new TiledefEntry
		{
			Img = definition.Image,
			LevelStart = definition.Prefix,
			Type = definition.Overlay ? 2 : 0,
			X = definition.X,
			Y = definition.Y,
			Visible = definition.Visible,
		}).ToList();
		return JsonSerializer.SerializeToUtf8Bytes(list, TiledefJson.Default.ListTiledefEntry);
	}

	private static List<Tiledef> ParseTiledefs(byte[] data)
	{
		var list = JsonSerializer.Deserialize(data, TiledefJson.Default.ListTiledefEntry) ?? throw new JsonException("no list");
		return [.. list.Select(entry => new Tiledef { Image = entry.Img, Prefix = entry.LevelStart, Overlay = entry.Type == 2, X = entry.X, Y = entry.Y, Visible = entry.Visible ?? true })];
	}

	/// <summary>Adds a picture the user chose to the tilesets and switches the level to it.</summary>
	private void AddTilesetFile(LevelDocument level, string name, byte[] content)
	{
		if (ImageCodec.Decode(content) is null)
		{
			_status = name + " could not be read as an image";
			return;
		}
		if (Array.IndexOf(BundledTilesets, name.ToLowerInvariant()) >= 0)
			Assets.SetCustomImage(name, content);
		else if (!SetTileset(name, content))
			_status = name + " is loaded until the app closes: it could not be stored";
		if (!level.SetTileset(name))
			_status = name + " could not be used: the picture was not found";
	}

	private readonly Dictionary<string, string> _tilesetSources = [];

	private readonly Dictionary<string, DateTime> _tilesetStamps = [];
	private DateTime _filePollAt;

	private string TilesetPath(string name) => _tilesetSources.TryGetValue(name.ToLowerInvariant(), out var source) && System.IO.File.Exists(source) ? source : Assets.TryFindWorkspaceFile(name, out var found) ? found : "";

	/// <summary>Once a second, reloads the files in use whose modified time changed.</summary>
	private void PollFileChanges()
	{
		var now = DateTime.UtcNow;
		if (!AutoReload || now - _filePollAt < TimeSpan.FromSeconds(1))
			return;
		_filePollAt = now;
		var changed = Assets.PollChanges();
		foreach (var doc in Docs)
		{
			if (doc.Level is not { } level || level.TilesetName == "")
				continue;
			var path = TilesetPath(level.TilesetName);
			if (path == "")
				continue;
			var stamp = System.IO.File.GetLastWriteTimeUtc(path);
			var known = _tilesetStamps.TryGetValue(path, out var before);
			if (((known && before != stamp) || changed.Contains(level.TilesetName, StringComparer.OrdinalIgnoreCase)) && !RefreshTileset(level))
				stamp = default;
			_tilesetStamps[path] = stamp;
		}
		if (changed.Count > 0)
			_status = "Reloaded " + string.Join(", ", changed);
	}

	/// <summary>Reloads the picture of the level's tileset; false when its file could not be read.</summary>
	private bool RefreshTileset(LevelDocument level)
	{
		var name = level.TilesetName;
		var path = TilesetPath(name);
		if (path != "")
		{
			if (AssetCatalog.TryReadFile(path) is not { } content)
			{
				_status = name + " is in use by another program";
				return false;
			}
			AddTilesetFile(level, name, content);
		}
		Assets.ForgetImages(name);
		level.ReloadTileset();
		_status = "Refreshed " + name;
		return true;
	}

	/// <summary>Removes the level's tileset from the stored ones.</summary>
	private void DeleteTileset(LevelDocument level)
	{
		var name = level.TilesetName;
		if (Array.IndexOf(BundledTilesets, name) >= 0)
		{
			_status = name + " comes from the working directory";
			return;
		}
		SetTileset(name, null);
		level.SetTileset(TilesetNames()[0]);
		_status = "Removed " + name;
	}

	private void MoveTileset(string name, int step)
	{
		var names = TilesetNames();
		var index = names.IndexOf(name);
		var other = index + step;
		if (index >= 0 && other >= 0 && other < names.Count)
		{
			(names[index], names[other]) = (names[other], names[index]);
			TilesetOrder = names;
		}
	}

	/// <summary>Makes a folder the one files are looked for in.</summary>
	public void SetWorkingDirectory(string folder)
	{
		if (folder == "")
			return;
		Assets.SetWorkspace(folder);
		EnsureTilesets();
		Fire(async () =>
		{
			foreach (var doc in Docs)
			{
				if (doc.Level is not { } level)
					continue;
				await level.LoadMembersAsync(Storage).ConfigureAwait(true);
				level.ReloadTileset();
			}
		});
		_libraryAt = default;
		_status = "Working directory: " + GoPath.Base(folder);
		SaveSettings();
	}

	private void ApplyDialogTiledefs()
	{
		var level = _tsDlg!.Level;
		var (_, missing) = level.ApplyTiledefs();
		level.Touch();
		if (missing.Count > 0)
			_status = "Tile definition image not found: " + string.Join(", ", missing);
	}

	private void OpenTiledefForm(int index, Tiledef start) => _tsDlg!.Form = new TiledefForm { Index = index, Visible = start.Visible, Overlay = start.Overlay, Start = start };

	private List<string> TiledefImages(List<string> custom)
	{
		var seen = new HashSet<string>();
		var names = new List<string>();
		foreach (var file in Assets.WorkspaceFiles().Concat(Assets.ListFiles("images")).Concat(custom))
		{
			var name = GoPath.Base(file);
			if (GoPath.Ext(name).ToLowerInvariant() is ".png" or ".gif" or ".bmp" or ".jpg" or ".jpeg" or ".mng" && seen.Add(name))
				names.Add(name);
		}
		names.Sort((x, y) => string.CompareOrdinal(x.ToLowerInvariant(), y.ToLowerInvariant()));
		return names;
	}

	/// <summary>Opens the dialog that orders the tilesets.</summary>
	private void OpenTilesetOrderDialog(LevelDocument level) => _tsDlg = new TilesetDialogState { Order = true, Level = level };

	/// <summary>Opens the dialog of the level's tile definitions.</summary>
	private void OpenTileDefinitions(LevelDocument level) => _tsDlg = new TilesetDialogState { Level = level, Sel = -1, Script = -1 };

	private void DrawTilesetDialog(UiContext c, RectI window)
	{
		if (_tsDlg is null)
			return;
		ModalBlockOnly(c, window);
		if (_tsDlg.Order)
		{
			DrawTilesetOrder(c, window);
			return;
		}
		DrawTiledefs(c, window);
		if (_tsDlg is { Form: { } form })
		{
			Area("tiledefBlock").Update(c.Frame, window, PointerCursor.Default);
			if (form.Picking)
				DrawTiledefPicker(c, window);
			else
				DrawTiledefForm(c, window);
		}
	}

	private void DrawTilesetOrder(UiContext c, RectI window)
	{
		var d = _tsDlg!;
		var r = Centered(window, c.Dp(300), c.Dp(300));
		var body = DialogFrame(c, r, "tilesetOrderDialog", "Order Tilesets", "sync");
		var list = RectI.From(body.Min.X, body.Min.Y, body.Max.X - c.Dp(40), body.Max.Y - c.Dp(40));
		c.Fill(list, c.Th.InputBg);
		var names = TilesetNames();
		var rowH = c.Dp(24);
		d.Scroll = Math.Max(0, Math.Min(d.Scroll + d.Wheel.Update(c.Frame, list).Y, names.Count * rowH - list.Dy));
		for (var index = 0; index < names.Count; index++)
		{
			var row = RectI.From(list.Min.X, list.Min.Y + index * rowH - d.Scroll, list.Max.X, list.Min.Y + (index + 1) * rowH - d.Scroll);
			if (row.Min.Y < list.Min.Y || row.Max.Y > list.Max.Y)
				continue;
			var id = "tsOrder:" + index.ToString(CultureInfo.InvariantCulture);
			c.MarkRect(id, row);
			var info = Area(id).Update(c.Frame, row, PointerCursor.Pointer);
			if (names[index] == d.Level.TilesetName)
				c.Fill(row, new Rgba(0x2a, 0x4a, 0x6a));
			c.TextMid(RectI.From(row.Min.X + c.Dp(10), row.Min.Y, row.Max.X, row.Max.Y), names[index], 12, c.Th.Text, TextAlign.Start);
			if (info.Clicked)
				d.Level.SetTileset(names[index]);
		}
		var x = list.Max.X + c.Dp(6);
		(string Id, string Icon, string Tip, int Step)[] specs = [("tsOrderUp", "chevron-up", "Move Up", -1), ("tsOrderDown", "chevron-down", "Move Down", 1)];
		for (var index = 0; index < specs.Length; index++)
		{
			var spec = specs[index];
			var br = RectI.From(x, list.Min.Y + c.Dp(8 + index * 34), x + c.Dp(28), list.Min.Y + c.Dp(36 + index * 34));
			c.MarkRect(spec.Id, br);
			if (c.Button(Bs(spec.Id), br, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(spec.Icon, IconWhite), IconSize = 16, Tooltip = spec.Tip }))
				MoveTileset(d.Level.TilesetName, spec.Step);
		}
		if (DialogButton(c, "tsOrderClose", RectI.From(body.Max.X - c.Dp(80), body.Max.Y - c.Dp(32), body.Max.X - c.Dp(8), body.Max.Y - c.Dp(8)), "Close"))
			_tsDlg = null;
	}

	private void DrawTiledefs(UiContext c, RectI window)
	{
		var d = _tsDlg!;
		var r = Centered(window, c.Dp(560), c.Dp(324));
		var body = DialogFrame(c, r, "tiledefDialog", "Tile Definitions", "code");
		var widths = new[] { 56, 0, 130, 70, 36, 36 };
		widths[1] = body.Dx - c.Dp(56 + 130 + 70 + 36 + 36);
		RectI[] Cells(int y, int h)
		{
			var x = body.Min.X;
			var cells = new List<RectI>();
			for (var index = 0; index < widths.Length; index++)
			{
				var width = index != 1 ? c.Dp(widths[index]) : widths[index];
				cells.Add(RectI.From(x + c.Dp(6), y, x + width - c.Dp(2), y + h));
				x += width;
			}
			return [.. cells];
		}
		var headH = c.Dp(22);
		var rowH = c.Dp(22);
		c.Fill(RectI.From(body.Min.X, body.Min.Y, body.Max.X, body.Min.Y + headH), c.Th.PanelHeader);
		string[] heads = ["Visible", "Image", "Prefix", "Type", "X", "Y"];
		var headCells = Cells(body.Min.Y, headH);
		for (var index = 0; index < headCells.Length; index++)
			c.TextMid(headCells[index], heads[index], 11, c.Th.TextDim, TextAlign.Start);
		var list = RectI.From(body.Min.X, body.Min.Y + headH, body.Max.X, body.Max.Y - c.Dp(44));
		c.Fill(list, c.Th.InputBg);
		var scripts = d.Level.ScriptTiledefs().Where(script => script.Applies).ToList();
		var count = d.Level.Tiledefs.Count + scripts.Count;
		d.Scroll = Math.Max(0, Math.Min(d.Scroll + d.Wheel.Update(c.Frame, list).Y, count * rowH - list.Dy));
		for (var index = 0; index < count; index++)
		{
			var row = RectI.From(list.Min.X, list.Min.Y + index * rowH - d.Scroll, list.Max.X, list.Min.Y + (index + 1) * rowH - d.Scroll);
			if (row.Min.Y < list.Min.Y || row.Max.Y > list.Max.Y)
				continue;
			var n = index - d.Level.Tiledefs.Count;
			Tiledef definition;
			var foreground = c.Th.Text;
			bool selected;
			var id = "tiledef:" + index.ToString(CultureInfo.InvariantCulture);
			if (n < 0)
			{
				definition = d.Level.Tiledefs[index];
				selected = index == d.Sel;
			}
			else
			{
				definition = scripts[n];
				foreground = c.Th.TextDim;
				selected = n == d.Script;
			}
			c.MarkRect(id, row);
			var info = Area(id).Update(c.Frame, row, PointerCursor.Pointer);
			if (selected)
				c.Fill(row, new Rgba(0x3a, 0x4a, 0x5a));
			var cells = Cells(row.Min.Y, rowH);
			string kind = "Default";
			string x = "-";
			string y = "-";
			if (definition.Overlay)
			{
				kind = "Overlay";
				x = definition.X.ToString(CultureInfo.InvariantCulture);
				y = definition.Y.ToString(CultureInfo.InvariantCulture);
			}
			string[] texts = [definition.Image, definition.Prefix, kind, x, y];
			for (var column = 0; column < texts.Length; column++)
				c.TextMid(cells[column + 1], texts[column], 11, foreground, TextAlign.Start);
			if (n < 0)
			{
				var box = RectI.From(cells[0].Min.X + c.Dp(10), row.Min.Y, cells[0].Min.X + c.Dp(26), row.Max.Y);
				var visible = c.Checkbox(Bs("tiledefVisible:" + index.ToString(CultureInfo.InvariantCulture)), box, "", definition.Visible);
				if (visible != definition.Visible)
				{
					d.Level.Tiledefs[index].Visible = visible;
					ApplyDialogTiledefs();
				}
			}
			else
			{
				c.TextMid(cells[0], "NPC", 11, foreground, TextAlign.Start);
			}
			if (info.Clicked || info.Double)
			{
				if (n < 0)
				{
					d.Sel = index;
					d.Script = -1;
				}
				else
				{
					d.Sel = -1;
					d.Script = n;
				}
			}
			if (info.Double)
				OpenTiledefForm(n < 0 ? index : -1, definition);
		}
		var bx = body.Min.X + c.Dp(8);
		bool Button(string id, string label)
		{
			var br = RectI.From(bx, body.Max.Y - c.Dp(34), bx + c.Dp(68), body.Max.Y - c.Dp(8));
			bx += c.Dp(74);
			return DialogButton(c, id, br, label);
		}
		var hasSelection = d.Sel >= 0 && d.Sel < d.Level.Tiledefs.Count;
		if (Button("tiledefAdd", "Add"))
			OpenTiledefForm(-1, new Tiledef { Visible = true });
		if (Button("tiledefEdit", "Edit") && hasSelection)
			OpenTiledefForm(d.Sel, d.Level.Tiledefs[d.Sel]);
		if (Button("tiledefImport", "Import"))
		{
			Fire(async () =>
			{
				if (await Host.PickFileAsync(".json").ConfigureAwait(true) is not { } picked)
					return;
				try
				{
					var definitions = ParseTiledefs(picked.Content);
					if (_tsDlg == d)
					{
						d.Level.Tiledefs = definitions;
						d.Sel = -1;
						ApplyDialogTiledefs();
					}
				}
				catch (JsonException)
				{
					_status = picked.Name + " is not a tile definition list";
				}
			});
		}
		if (Button("tiledefExport", "Export"))
			ExportFile("tiledefs.json", MarshalTiledefs(d.Level.Tiledefs));
		if (Button("tiledefDelete", "Delete") && hasSelection)
		{
			var kept = new List<Tiledef>(d.Level.Tiledefs);
			kept.RemoveAt(d.Sel);
			d.Level.Tiledefs = kept;
			d.Sel = Math.Min(d.Sel, kept.Count - 1);
			ApplyDialogTiledefs();
		}
		if (DialogButton(c, "tiledefClose", RectI.From(body.Max.X - c.Dp(76), body.Max.Y - c.Dp(34), body.Max.X - c.Dp(8), body.Max.Y - c.Dp(8)), "Close"))
			_tsDlg = null;
	}

	private void DrawTiledefForm(UiContext c, RectI window)
	{
		var d = _tsDlg!;
		var f = d.Form!;
		var r = Centered(window, c.Dp(440), c.Dp(200));
		var body = DialogFrame(c, r, "tiledefForm", "Edit Tile Definition", "pencil");
		RectI Row(int index) => RectI.From(body.Min.X + c.Dp(14), body.Min.Y + c.Dp(12 + index * 36), body.Max.X - c.Dp(14), body.Min.Y + c.Dp(38 + index * 36));
		void Label(RectI at, int x, string text) => c.TextMid(RectI.From(at.Min.X + c.Dp(x), at.Min.Y, at.Min.X + c.Dp(x + 60), at.Max.Y), text, 12, c.Th.TextDim, TextAlign.Start);
		var first = Row(0);
		var second = Row(1);
		var third = Row(2);
		Label(first, 0, "Image:");
		var (name, _) = c.Input(f.ImageInput, RectI.From(first.Min.X + c.Dp(60), first.Min.Y, first.Max.X - c.Dp(76), first.Max.Y), f.Start.Image, "");
		if (DialogButton(c, "tiledefBrowse", RectI.From(first.Max.X - c.Dp(68), first.Min.Y, first.Max.X, first.Max.Y), "Browse"))
		{
			f.Images = TiledefImages(CustomTilesetNames());
			f.Picking = true;
			f.Scroll = 0;
		}
		Label(second, 0, "Prefix:");
		var (prefix, _) = c.Input(f.PrefixInput, RectI.From(second.Min.X + c.Dp(60), second.Min.Y, second.Max.X, second.Max.Y), f.Start.Prefix, "");
		Label(third, 0, "Type:");
		string[] kinds = ["0 - Default Style", "2 - Overlay"];
		var kind = f.Overlay ? 1 : 0;
		DropdownButton(c, "tiledefType", RectI.From(third.Min.X + c.Dp(60), third.Min.Y, third.Min.X + c.Dp(220), third.Max.Y), kinds[kind], kinds, kind, index => f.Overlay = index == 1);
		Label(third, 232, "X:");
		var (xs, _) = c.Input(f.XInput, RectI.From(third.Min.X + c.Dp(252), third.Min.Y, third.Min.X + c.Dp(308), third.Max.Y), f.Start.X.ToString(CultureInfo.InvariantCulture), "");
		Label(third, 320, "Y:");
		var (ys, _) = c.Input(f.YInput, RectI.From(third.Min.X + c.Dp(340), third.Min.Y, third.Max.X, third.Max.Y), f.Start.Y.ToString(CultureInfo.InvariantCulture), "");
		var ok = RectI.From(body.Max.X - c.Dp(164), body.Max.Y - c.Dp(34), body.Max.X - c.Dp(94), body.Max.Y - c.Dp(8));
		if (DialogButton(c, "tiledefOK", ok, "OK"))
		{
			name = name.Trim();
			if (name != "")
			{
				var definition = new Tiledef { Image = name, Prefix = prefix.Trim(), Overlay = f.Overlay, X = GoNumber.Atoi(xs.Trim()), Y = GoNumber.Atoi(ys.Trim()), Visible = f.Visible };
				if (f.Index >= 0 && f.Index < d.Level.Tiledefs.Count)
					d.Level.Tiledefs[f.Index] = definition;
				else
					d.Level.Tiledefs.Add(definition);
				ApplyDialogTiledefs();
			}
			d.Form = null;
		}
		if (DialogButton(c, "tiledefCancel", ok.Add(new PointI(c.Dp(78), 0)), "Cancel"))
			d.Form = null;
	}

	private void DrawTiledefPicker(UiContext c, RectI window)
	{
		var f = _tsDlg!.Form!;
		var r = Centered(window, c.Dp(320), window.Dy * 70 / 100);
		var body = DialogFrame(c, r, "tiledefPicker", "Pick Image", "folder-open");
		var (filter, changed) = c.Input(f.FilterInput, RectI.From(body.Min.X + c.Dp(8), body.Min.Y + c.Dp(6), body.Max.X - c.Dp(8), body.Min.Y + c.Dp(32)), "", "Filter...");
		if (changed)
			f.Scroll = 0;
		var rows = f.Images.Where(image => image.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
		var list = RectI.From(body.Min.X, body.Min.Y + c.Dp(38), body.Max.X, body.Max.Y - c.Dp(40));
		var rowH = c.Dp(24);
		f.Scroll = Math.Max(0, Math.Min(f.Scroll + f.Wheel.Update(c.Frame, list).Y, rows.Count * rowH - list.Dy));
		for (var index = f.Scroll / rowH; index < rows.Count; index++)
		{
			var row = RectI.From(list.Min.X, list.Min.Y + index * rowH - f.Scroll, list.Max.X - c.Dp(10), list.Min.Y + (index + 1) * rowH - f.Scroll);
			if (row.Min.Y >= list.Max.Y)
				break;
			if (row.Min.Y < list.Min.Y || row.Max.Y > list.Max.Y)
				continue;
			var id = "tiledefPick:" + index.ToString(CultureInfo.InvariantCulture);
			c.MarkRect(id, row);
			var info = Area(id).Update(c.Frame, row, PointerCursor.Pointer);
			if (info.Hover)
				c.Fill(row, new Rgba(0x3a, 0x4a, 0x5a));
			c.TextMid(RectI.From(row.Min.X + c.Dp(10), row.Min.Y, row.Max.X, row.Max.Y), rows[index], 12, c.Th.Text, TextAlign.Start);
			if (info.Clicked)
			{
				f.ImageInput.SetText(rows[index]);
				f.Picking = false;
			}
		}
		f.Scroll = c.Scrollbar(Bs("tiledefPickScroll"), RectI.From(list.Max.X - c.Dp(10), list.Min.Y, list.Max.X, list.Max.Y), f.Scroll, rows.Count * rowH, list.Dy);
		if (DialogButton(c, "tiledefPickCancel", RectI.From(body.Max.X - c.Dp(80), body.Max.Y - c.Dp(32), body.Max.X - c.Dp(8), body.Max.Y - c.Dp(8)), "Cancel"))
			f.Picking = false;
	}

	private sealed class TilesetDialogState
	{
		public bool Order;
		public LevelDocument Level = null!;
		public int Sel;
		public int Script;
		public int Scroll;
		public WheelArea Wheel = new();
		public TiledefForm? Form;
	}

	private sealed class TiledefForm
	{
		public int Index;
		public bool Visible;
		public bool Overlay;
		public bool Picking;
		public InputState ImageInput = new();
		public InputState PrefixInput = new();
		public InputState XInput = new();
		public InputState YInput = new();
		public InputState FilterInput = new();
		public Tiledef Start = new();
		public List<string> Images = [];
		public int Scroll;
		public WheelArea Wheel = new();
	}
}
