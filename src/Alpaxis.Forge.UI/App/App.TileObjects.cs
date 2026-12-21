using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string TileObjectsStore = "tileobjects.json";
	private const int TileDlgNone = 0;
	private const int TileDlgNewGroup = 1;
	private const int TileDlgDeleteGroup = 2;
	private const int TileDlgNewObject = 3;
	private const int TileDlgNoSelection = 4;

	private bool _tileObjInit;
	private Dictionary<string, Dictionary<string, TileObject?>> _tileObjs = [];
	private List<string> _tileGroups = ["Default"];
	private Dictionary<string, List<string>> _tileNames = [];
	private HashSet<string> _tileBuiltin = [];
	private int _tileGroup;
	private string _tileObjName = "";
	private int _tileDlg;
	private readonly InputState _tileDlgName = new();

	private void EnsureTileObjects()
	{
		if (_tileObjInit)
			return;
		_tileObjInit = true;
		var library = TileObjectLibrary.Builtin(Assets) ?? new TileObjectLibrary();
		_tileObjs = library.Groups.ToDictionary(group => group.Key, group => group.Value.ToDictionary(pair => pair.Key, pair => (TileObject?)pair.Value));
		_tileNames = library.ObjectOrder.ToDictionary(pair => pair.Key, pair => pair.Value);
		_tileBuiltin = [];
		foreach (var (group, objects) in _tileObjs)
			foreach (var name in objects.Keys)
				_tileBuiltin.Add(group + "/" + name);
		if (!_tileObjs.ContainsKey("Default"))
			_tileObjs["Default"] = [];
		_tileGroups = ["Default"];
		foreach (var group in library.GroupOrder)
			if (group != "Default" && _tileObjs.ContainsKey(group))
				_tileGroups.Add(group);
		MergeTileObjectStore();
		NormalizeTileSelection();
	}

	private void MergeTileObjectStore()
	{
		if (Host.ReadStore(TileObjectsStore) is not { Length: > 0 } data)
			return;
		TileObjectFile? store;
		try
		{
			store = JsonSerializer.Deserialize(data, ForgeJson.Default.TileObjectFile);
		}
		catch (JsonException)
		{
			return;
		}
		if (store?.Data is null)
			return;
		foreach (var group in store.Order ?? [])
		{
			if (group == "")
				continue;
			EnsureTileGroup(group);
			foreach (var name in store.Objects?.GetValueOrDefault(group) ?? [])
				EnsureTileObjectName(group, name);
			if (store.Data.TryGetValue(group, out var stamps))
			{
				foreach (var (name, stamp) in stamps)
				{
					if (stamp is null)
						continue;
					EnsureTileObjectName(group, name);
					_tileObjs[group][name] = stamp;
				}
			}
		}
		foreach (var (group, stamps) in store.Data)
		{
			EnsureTileGroup(group);
			foreach (var (name, stamp) in stamps)
			{
				if (stamp is null)
					continue;
				EnsureTileObjectName(group, name);
				_tileObjs[group][name] = stamp;
			}
		}
	}

	private void EnsureTileGroup(string name)
	{
		if (name == "")
			return;
		if (!_tileObjs.ContainsKey(name))
		{
			_tileObjs[name] = [];
			if (!_tileGroups.Contains(name))
				_tileGroups.Add(name);
		}
		_tileNames.TryAdd(name, []);
	}

	private void EnsureTileObjectName(string group, string name)
	{
		if (name == "")
			return;
		EnsureTileGroup(group);
		if (!_tileNames[group].Contains(name))
			_tileNames[group].Add(name);
	}

	private void NormalizeTileSelection()
	{
		if (_tileGroups.Count == 0)
			_tileGroups = ["Default"];
		if (!_tileObjs.ContainsKey(_tileGroups[0]))
			_tileObjs[_tileGroups[0]] = [];
		if (_tileGroup < 0 || _tileGroup >= _tileGroups.Count)
			_tileGroup = 0;
		var names = _tileNames.GetValueOrDefault(_tileGroups[_tileGroup]) ?? [];
		if (!names.Contains(_tileObjName))
			_tileObjName = names.Count > 0 ? names[0] : "";
	}

	private TileObject? CurrentTileObject()
	{
		NormalizeTileSelection();
		return _tileObjs.GetValueOrDefault(_tileGroups[_tileGroup])?.GetValueOrDefault(_tileObjName);
	}

	private bool PanelButton(UiContext c, string id, RectI rect, Rgba background, Rgba border, Rgba foreground, string iconName, string label)
	{
		var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
		if (info.Hover)
			background = new Rgba((byte)Math.Min(255, background.R + 16), (byte)Math.Min(255, background.G + 16), (byte)Math.Min(255, background.B + 16));
		c.Bevel(rect, background, border, info.Pressed && info.Hover);
		var icon = iconName == "" ? null : Icon(iconName, foreground);
		var textWidth = label == "" ? 0 : c.Measure(label, 12, "chevyray", 1 << 20, TextAlign.Start).X;
		if (icon is not null)
		{
			var total = label == "" ? 16 : 16 + 4 + textWidth;
			var x = rect.Min.X + (rect.Dx - total) / 2;
			var y = rect.Min.Y + (rect.Dy - 16) / 2;
			c.DrawImage(icon, RectI.From(x, y, x + 16, y + 16), true);
			if (label != "")
				c.TextMid(RectI.From(x + 20, rect.Min.Y, rect.Max.X, rect.Max.Y), label, 12, foreground, TextAlign.Start);
		}
		else if (label != "")
		{
			c.TextMid(rect, label, 12, foreground, TextAlign.Center);
		}
		return info.Clicked;
	}

	private void DrawTileObjectsPanel(UiContext c, RectI r, LevelDocument level)
	{
		EnsureTileObjects();
		NormalizeTileSelection();
		var x = r.Min.X + 8;
		var width = r.Dx - 16;
		var y = r.Min.Y + 8;
		var text = new Rgba(0xe0, 0xe0, 0xe0);
		var label = RectI.From(x, y, x + width, y + 18);
		c.MarkRect("tile.group.label", label);
		c.Text(label, "Group:", 12, text, TextAlign.Start);
		y += 22;
		var groupRow = RectI.From(x, y, x + width, y + 30);
		var groupCombo = RectI.From(groupRow.Min.X, groupRow.Min.Y, groupRow.Min.X + 173, groupRow.Min.Y + 30);
		c.MarkRect("tile.group", groupCombo);
		var group = _tileGroups[_tileGroup];
		DropdownButton(c, "tileObjGroup", groupCombo, group, _tileGroups, _tileGroup, index =>
		{
			_tileGroup = index;
			_tileObjName = "";
			NormalizeTileSelection();
		});
		var addGroup = RectI.From(groupRow.Min.X + 177, groupRow.Min.Y, groupRow.Min.X + 211, groupRow.Min.Y + 30);
		var deleteGroup = RectI.From(groupRow.Min.X + 215, groupRow.Min.Y, groupRow.Min.X + 249, groupRow.Min.Y + 30);
		c.MarkRect("tile.groupAdd", addGroup);
		c.MarkRect("tile.groupDelete", deleteGroup);
		var panelButton = new Rgba(0x35, 0x35, 0x35);
		var buttonBorder = new Rgba(0x1a, 0x1a, 0x1a);
		var buttonText = new Rgba(0xe0, 0xe0, 0xe0);
		if (PanelButton(c, "tileGroupAdd", addGroup, panelButton, buttonBorder, buttonText, "plus", ""))
		{
			_tileDlg = TileDlgNewGroup;
			_tileDlgName.SetText("");
			c.Frame.Focus(_tileDlgName);
		}
		if (PanelButton(c, "tileGroupDelete", deleteGroup, panelButton, buttonBorder, buttonText, "trash", "") && group != "Default")
			_tileDlg = TileDlgDeleteGroup;
		y += 36;
		label = RectI.From(x, y, x + width, y + 18);
		c.MarkRect("tile.object.label", label);
		c.Text(label, "Object:", 12, text, TextAlign.Start);
		y += 22;
		var names = _tileNames.GetValueOrDefault(group) ?? [];
		List<string> items = names.Count == 0 ? ["— empty —"] : names;
		var selected = 0;
		var value = names.Count == 0 ? "— empty —" : "";
		for (var index = 0; index < names.Count; index++)
		{
			if (names[index] == _tileObjName)
			{
				selected = index;
				value = names[index];
			}
		}
		var objectRow = RectI.From(x, y, x + width, y + 32);
		var objectCombo = RectI.From(objectRow.Min.X, objectRow.Min.Y, objectRow.Min.X + 173, objectRow.Min.Y + 32);
		c.MarkRect("tile.object", objectCombo);
		DropdownButton(c, "tileObjName", objectCombo, value, items, selected, index =>
		{
			if (names.Count > 0 && index < names.Count)
				_tileObjName = names[index];
		});
		var addObject = RectI.From(objectRow.Min.X + 177, objectRow.Min.Y, objectRow.Min.X + 211, objectRow.Min.Y + 32);
		var deleteObject = RectI.From(objectRow.Min.X + 215, objectRow.Min.Y, objectRow.Min.X + 249, objectRow.Min.Y + 32);
		c.MarkRect("tile.objectAdd", addObject);
		c.MarkRect("tile.objectDelete", deleteObject);
		if (PanelButton(c, "tileObjAdd", addObject, panelButton, buttonBorder, buttonText, "plus", ""))
		{
			if (Selection.Active)
			{
				_tileDlg = TileDlgNewObject;
				_tileDlgName.SetText("");
				c.Frame.Focus(_tileDlgName);
			}
			else
			{
				_tileDlg = TileDlgNoSelection;
			}
		}
		if (_tileObjName != "" && !_tileBuiltin.Contains(group + "/" + _tileObjName) && PanelButton(c, "tileObjDelete", deleteObject, panelButton, buttonBorder, buttonText, "trash", ""))
			DeleteTileObject();
		y += 38;
		var preview = RectI.From(x, y, x + width, y + 126);
		c.MarkRect("tile.preview", preview);
		DrawTileObjectPreview(c, preview, level, CurrentTileObject());
		y += 132;
		var use = RectI.From(x, y, x + width, y + 22);
		c.MarkRect("tile.useStamp", use);
		if (PanelButton(c, "tileUseObject", use, new Rgba(0x44, 0x72, 0xc4), new Rgba(0x30, 0x60, 0xa0), IconWhite, "", "Use as Stamp"))
			UseTileObjectStamp(level);
		y += 28;
		var export = RectI.From(x, y, x + 123, y + 26);
		var import = RectI.From(x + 127, y, x + 249, y + 26);
		c.MarkRect("tile.export", export);
		c.MarkRect("tile.import", import);
		if (PanelButton(c, "tileExportObjects", export, panelButton, buttonBorder, buttonText, "npc-export", "Export"))
			ExportTileObjects();
		if (PanelButton(c, "tileImportObjects", import, panelButton, buttonBorder, buttonText, "file-import", "Import"))
			ImportTileObjects();
	}

	private void DrawTileObjectPreview(UiContext c, RectI r, LevelDocument level, TileObject? stamp)
	{
		c.Fill(r, new Rgba(0, 0, 0));
		if (stamp is null || level.Tileset is null || stamp.Width <= 0 || stamp.Height <= 0)
			return;
		var scale = Math.Max(1, Math.Min(r.Dx / stamp.Width, r.Dy / stamp.Height));
		var width = stamp.Width * scale;
		var height = stamp.Height * scale;
		var art = RectI.From(r.Min.X + (r.Dx - width) / 2, r.Min.Y + (r.Dy - height) / 2, r.Min.X + (r.Dx - width) / 2 + width, r.Min.Y + (r.Dy - height) / 2 + height);
		c.MarkRect("tile.previewArt", art);
		c.WithClip(r, () =>
		{
			for (var y = 0; y < stamp.Height; y++)
			{
				for (var x = 0; x < stamp.Width; x++)
				{
					var index = 0;
					if (y < stamp.Tiles.Count && x < stamp.Tiles[y].Count)
						index = Math.Max(0, stamp.Tiles[y][x]);
					c.DrawSubImage(level.Tileset, level.TileRect(index), RectI.From(art.Min.X + x * scale, art.Min.Y + y * scale, art.Min.X + (x + 1) * scale, art.Min.Y + (y + 1) * scale), true);
				}
			}
		});
	}

	private void UseTileObjectStamp(LevelDocument level)
	{
		var stamp = CurrentTileObject();
		if (stamp is null || stamp.Width <= 0 || stamp.Height <= 0)
		{
			_status = "No tile object selected";
			return;
		}
		var tiles = new int[stamp.Width * stamp.Height];
		for (var y = 0; y < stamp.Height; y++)
			for (var x = 0; x < stamp.Width; x++)
				tiles[y * stamp.Width + x] = y < stamp.Tiles.Count && x < stamp.Tiles[y].Count ? Math.Max(0, stamp.Tiles[y][x]) : 0;
		_clipboard = new TileClip(stamp.Width, stamp.Height, level.Layer, [tiles]);
		_objClipboard = [];
		_pasteActive = true;
		PendingBuiltin = "";
		_status = "Tile object ready to stamp";
	}

	private void DeleteTileObject()
	{
		var group = _tileGroups[_tileGroup];
		if (_tileObjName == "" || _tileObjs[group].GetValueOrDefault(_tileObjName) is null || _tileBuiltin.Contains(group + "/" + _tileObjName))
			return;
		_tileObjs[group].Remove(_tileObjName);
		_tileNames[group].Remove(_tileObjName);
		_tileObjName = "";
		NormalizeTileSelection();
		SaveTileObjects();
	}

	private void AddTileGroup(string name)
	{
		name = name.Trim();
		if (name == "" || _tileObjs.ContainsKey(name))
			return;
		_tileObjs[name] = [];
		_tileNames[name] = [];
		_tileGroups.Add(name);
		_tileGroup = _tileGroups.Count - 1;
		_tileObjName = "";
		SaveTileObjects();
	}

	private void DeleteTileGroup()
	{
		var group = _tileGroups[_tileGroup];
		if (group == "Default")
			return;
		_tileObjs.Remove(group);
		_tileNames.Remove(group);
		_tileGroups.Remove(group);
		_tileGroup = 0;
		_tileObjName = "";
		NormalizeTileSelection();
		SaveTileObjects();
	}

	private void AddTileObjectFromSelection(string name)
	{
		name = name.Trim();
		var level = ActiveLevel();
		if (name == "" || level is null || !Selection.Active)
			return;
		var (x1, y1, x2, y2) = Selection.Normalized();
		var width = x2 - x1 + 1;
		var height = y2 - y1 + 1;
		var stamp = new TileObject { Width = width, Height = height };
		for (var y = 0; y < height; y++)
		{
			var row = new List<int>(width);
			for (var x = 0; x < width; x++)
				row.Add(level.Level.GetTile(level.Layer, x1 + x, y1 + y));
			stamp.Tiles.Add(row);
		}
		var group = _tileGroups[_tileGroup];
		EnsureTileGroup(group);
		EnsureTileObjectName(group, name);
		_tileObjs[group][name] = stamp;
		_tileObjName = name;
		SaveTileObjects();
		_status = "Saved tile object " + name;
	}

	private void SaveTileObjects()
	{
		var store = new TileObjectFile { Order = _tileGroups, Objects = _tileNames, Data = _tileObjs };
		Host.WriteStore(TileObjectsStore, JsonSerializer.SerializeToUtf8Bytes(store, ForgeJson.Default.TileObjectFile));
	}

	private void ExportTileObjects()
	{
		var output = new Dictionary<string, Dictionary<string, TileObject?>>();
		foreach (var (group, objects) in _tileObjs)
		{
			foreach (var (name, stamp) in objects)
			{
				if (_tileBuiltin.Contains(group + "/" + name))
					continue;
				if (!output.TryGetValue(group, out var target))
					output[group] = target = [];
				target[name] = stamp;
			}
		}
		if (output.Count == 0)
		{
			_status = "No custom tile objects to export";
			return;
		}
		var data = JsonSerializer.SerializeToUtf8Bytes(output, ForgeJsonIndented.Default.DictionaryStringDictionaryStringTileObject);
		Fire(async () =>
		{
			if (await Host.SaveFileAsync("tileobjects.json", data).ConfigureAwait(true) is { } saved)
				_status = "Exported " + saved.Name;
		});
	}

	private void ImportTileObjects() => Fire(async () =>
	{
		if (await Host.PickFileAsync(".json").ConfigureAwait(true) is { } picked)
			MergeTileObjectsJson(picked.Content);
	});

	private void MergeTileObjectsJson(byte[] data)
	{
		try
		{
			var plain = JsonSerializer.Deserialize(data, ForgeJson.Default.DictionaryStringDictionaryStringTileObject);
			if (plain is not null)
			{
				foreach (var (group, objects) in plain)
				{
					EnsureTileGroup(group);
					foreach (var (name, stamp) in objects)
					{
						if (stamp is null)
							continue;
						EnsureTileObjectName(group, name);
						_tileObjs[group][name] = stamp;
						_tileGroup = Math.Max(0, _tileGroups.IndexOf(group));
						_tileObjName = name;
					}
				}
				NormalizeTileSelection();
				SaveTileObjects();
				_status = "Imported tile objects";
				return;
			}
		}
		catch (JsonException)
		{
		}
		try
		{
			var store = JsonSerializer.Deserialize(data, ForgeJson.Default.TileObjectFile);
			if (store?.Data is not null)
			{
				foreach (var group in store.Order ?? [])
					EnsureTileGroup(group);
				foreach (var (group, objects) in store.Data)
				{
					EnsureTileGroup(group);
					foreach (var (name, stamp) in objects)
					{
						if (stamp is null)
							continue;
						EnsureTileObjectName(group, name);
						_tileObjs[group][name] = stamp;
					}
				}
				NormalizeTileSelection();
				SaveTileObjects();
				_status = "Imported tile objects";
				return;
			}
		}
		catch (JsonException)
		{
		}
		_status = "Invalid tile object file";
	}

	private void DrawTileObjectDialog(UiContext c, RectI window)
	{
		if (_tileDlg == TileDlgNone)
			return;
		ModalBlockOnly(c, window);
		int Dp(int value) => c.Dp(value);
		int width = Dp(260), height = Dp(108), titleHeight = Dp(20);
		int padX = Dp(19), titleY = Dp(15), bodyY = Dp(35), buttonY = Dp(69);
		if (_tileDlg is TileDlgDeleteGroup or TileDlgNoSelection)
		{
			width = Dp(280);
			height = Dp(109);
			titleHeight = Dp(19);
			padX = Dp(21);
			titleY = Dp(17);
			bodyY = Dp(36);
			buttonY = Dp(68);
		}
		var r = Centered(window, width, height);
		c.MarkRect("tile.prompt", r);
		c.Fill(r, new Rgba(0x2b, 0x2b, 0x2b));
		c.Stroke(r, 1, new Rgba(0x40, 0x40, 0x40));
		var title = _tileDlg switch
		{
			TileDlgNewGroup => "New Group",
			TileDlgDeleteGroup => "Delete Group",
			TileDlgNewObject => "New Tile Object",
			TileDlgNoSelection => "No Selection",
			_ => "",
		};
		var titleRect = RectI.From(r.Min.X + padX, r.Min.Y + titleY, r.Max.X - padX, r.Min.Y + titleY + titleHeight);
		c.MarkRect("tile.prompt.title", titleRect);
		var light = new Rgba(0xe0, 0xe0, 0xe0);
		c.Text(titleRect, title, 13, light, TextAlign.Start);
		var body = r.Min.Y + bodyY;
		if (_tileDlg == TileDlgDeleteGroup)
		{
			c.Text(RectI.From(r.Min.X + padX, body, r.Max.X - padX, body + Dp(20)), "Delete group \"" + _tileGroups[_tileGroup] + "\"?", 12, light, TextAlign.Start);
		}
		else if (_tileDlg == TileDlgNoSelection)
		{
			c.Text(RectI.From(r.Min.X + padX, body, r.Max.X - padX, body + Dp(20)), "Make a tile selection first.", 12, light, TextAlign.Start);
		}
		else
		{
			var input = RectI.From(r.Min.X + padX, body, r.Max.X - padX, body + Dp(24));
			c.MarkRect("tile.prompt.input", input);
			c.Input(_tileDlgName, input, _tileDlgName.Text, _tileDlg == TileDlgNewObject ? "Object name" : "Group name");
		}
		var okWidth = _tileDlg == TileDlgDeleteGroup ? Dp(61) : Dp(40);
		var ok = RectI.From(r.Max.X - padX - okWidth, r.Min.Y + buttonY, r.Max.X - padX, r.Min.Y + buttonY + Dp(24));
		c.MarkRect("tile.prompt.ok", ok);
		if (c.Button(Bs("tileDlgOK"), ok, _tileDlg == TileDlgDeleteGroup ? "Delete" : "OK", new ButtonOptions { Kind = ButtonKind.Dialog }))
		{
			switch (_tileDlg)
			{
				case TileDlgNewGroup:
					AddTileGroup(_tileDlgName.Text);
					break;
				case TileDlgDeleteGroup:
					DeleteTileGroup();
					break;
				case TileDlgNewObject:
					AddTileObjectFromSelection(_tileDlgName.Text);
					break;
			}
			_tileDlg = TileDlgNone;
		}
		if (_tileDlg is TileDlgDeleteGroup or TileDlgNoSelection)
			return;
		var cancel = RectI.From(ok.Min.X - Dp(8) - Dp(61), ok.Min.Y, ok.Min.X - Dp(8), ok.Max.Y);
		c.MarkRect("tile.prompt.cancel", cancel);
		if (c.Button(Bs("tileDlgCancel"), cancel, "Cancel", new ButtonOptions { Kind = ButtonKind.Dialog }))
			_tileDlg = TileDlgNone;
	}

	private void ModalBlockOnly(UiContext c, RectI window) => Area("modalBlock").Update(c.Frame, window);
}
