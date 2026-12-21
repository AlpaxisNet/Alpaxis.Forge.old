using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Text;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

/// <summary>A tile object found by name in the library.</summary>
/// <param name="Group">The group it is in.</param>
/// <param name="Name">Its name.</param>
/// <param name="Object">The tile object.</param>
public sealed record McpFoundTileObject(string Group, string Name, TileObject Object);

public sealed partial class ForgeEditor
{
	private static readonly Regex McpTilesetNamePattern = new(@"^[\w.\-]+\z", RegexOptions.ECMAScript | RegexOptions.CultureInvariant);

	private McpFoundTileObject McpTileObject(string name, string group)
	{
		EnsureTileObjects();
		foreach (var g in _tileGroups)
		{
			if (group != "" && !string.Equals(g, group, StringComparison.OrdinalIgnoreCase))
				continue;
			if (!_tileNames.TryGetValue(g, out var names) || !_tileObjs.TryGetValue(g, out var objects))
				continue;
			foreach (var n in names)
			{
				if (objects.TryGetValue(n, out var o) && o is not null && string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
					return new McpFoundTileObject(g, n, o);
			}
		}
		var where = group != "" ? " in group \"" + group + "\"" : "";
		throw McpToolError.Failf("No tile object named \"{0}\"{1}. Call level_list_tile_objects for the names.", name, where);
	}

	private static string McpLibraryName(string value, string what)
	{
		var name = value.Trim();
		if (name == "")
			throw McpToolError.Failf("{0} must not be empty.", what);
		if (name.IndexOfAny(['<', '>', '&', '"', '\'', '\\', '\r', '\n']) >= 0)
			throw McpToolError.Failf("{0} \"{1}\" cannot be used: leave out < > & quotes and backslashes.", what, name);
		return name;
	}

	private static List<List<int>> McpTileRows(JsonNode? value, string what)
	{
		var rows = value as JsonArray;
		List<List<int>>? output = [];
		foreach (var row in rows ?? [])
		{
			if (row is not JsonArray cells || cells.Count == 0)
			{
				output = null;
				break;
			}
			var line = new List<int>(cells.Count);
			foreach (var cell in cells)
			{
				if (cell is not JsonValue v || v.GetValueKind() != JsonValueKind.Number || !v.TryGetValue<double>(out var n) || n != Math.Truncate(n) || n < -1 || n > McpMaxTile)
					throw McpToolError.Failf("{0} must hold tile indices from 0 to {1}, or -1 for a tile left as it is.", what, McpMaxTile);
				line.Add((int)n);
			}
			output.Add(line);
		}
		if (output is null || output.Count == 0)
			throw McpToolError.Failf("{0} must be rows of tile indices, at least one row with at least one tile.", what);
		if (output.Count > LevelDocument.MemberSize || output[0].Count > LevelDocument.MemberSize)
			throw McpToolError.Failf("{0} is {1}x{2}; a tile object is at most {3}x{3}.", what, output[0].Count, output.Count, LevelDocument.MemberSize);
		if (output.Any(row => row.Count != output[0].Count))
			throw McpToolError.Failf("{0} has rows of different lengths; every row must have {1} tiles like the first.", what, output[0].Count);
		return output;
	}

	private void McpPutTileObject(string group, string name, List<List<int>> tiles)
	{
		EnsureTileGroup(group);
		EnsureTileObjectName(group, name);
		_tileObjs[group][name] = new TileObject { Width = tiles[0].Count, Height = tiles.Count, Tiles = tiles };
	}

	private void McpDropTileGroup(string group)
	{
		_tileObjs.Remove(group);
		_tileNames.Remove(group);
		_tileGroups.RemoveAll(g => g == group);
	}

	private SortedDictionary<string, SortedDictionary<string, TileObject>> McpUserTileObjects(out int count)
	{
		var data = new SortedDictionary<string, SortedDictionary<string, TileObject>>(StringComparer.Ordinal);
		count = 0;
		foreach (var (g, objects) in _tileObjs)
		{
			foreach (var (n, o) in objects)
			{
				if (_tileBuiltin.Contains(g + "/" + n) || o is null)
					continue;
				if (!data.TryGetValue(g, out var group))
					data[g] = group = new SortedDictionary<string, TileObject>(StringComparer.Ordinal);
				group[n] = o;
				count++;
			}
		}
		return data;
	}

	private static JsonObject McpLibraryJson(SortedDictionary<string, SortedDictionary<string, TileObject>> data)
	{
		var result = new JsonObject();
		foreach (var (group, objects) in data)
		{
			var inner = new JsonObject();
			foreach (var (name, o) in objects)
			{
				var tiles = new JsonArray();
				foreach (var row in o.Tiles)
					tiles.Add((JsonNode)new JsonArray([.. row.Select(tile => (JsonNode?)JsonValue.Create(tile))]));
				inner[name] = new JsonObject { ["width"] = o.Width, ["height"] = o.Height, ["tiles"] = tiles };
			}
			result[group] = inner;
		}
		return result;
	}

	private List<string> McpTilesetUsers(string name)
	{
		var users = new List<string>();
		foreach (var d in McpLevels())
		{
			var used = d.Level!.TilesetName == "" ? "pics1.png" : d.Level.TilesetName;
			if (string.Equals(used, name, StringComparison.OrdinalIgnoreCase))
				users.Add(McpLevelDocName(d));
		}
		return users;
	}

	private static SortedDictionary<string, object?> McpDescribeTiledef(Tiledef d) => Map(("image", d.Image), ("prefix", d.Prefix), ("kind", d.Overlay ? "overlay" : "tileset"), ("x", d.X), ("y", d.Y), ("visible", d.Visible));

	private static List<object?> McpManagedTiledefs(LevelDocument ed)
	{
		var output = new List<object?>();
		for (var i = 0; i < ed.Tiledefs.Count; i++)
		{
			var info = McpDescribeTiledef(ed.Tiledefs[i]);
			info["index"] = i;
			output.Add(info);
		}
		return output;
	}

	private static Tiledef McpBuildTiledef(McpArgs from, Tiledef baseline)
	{
		var result = new Tiledef { Image = baseline.Image, Prefix = baseline.Prefix, Overlay = baseline.Overlay, X = baseline.X, Y = baseline.Y, Visible = baseline.Visible };
		if (from.Has("image"))
			result.Image = from.Str("image").Trim();
		if (from.Has("prefix"))
			result.Prefix = from.Str("prefix");
		if (from.Has("kind"))
			result.Overlay = from.Str("kind") == "overlay";
		result.X = from.IntOr("x", result.X);
		result.Y = from.IntOr("y", result.Y);
		result.Visible = from.BoolOr("visible", result.Visible);
		return result;
	}

	private SortedDictionary<string, object?> McpApplyTiledefs(McpLevelTarget t)
	{
		var before = t.Ed.TilesetName;
		var (applied, missing) = t.Ed.ApplyTiledefs();
		if (t.Ed.TilesetName != before)
			McpCommit(t, false);
		else
			t.Ed.Touch();
		var result = Map(("tiledefs_applied", applied));
		if (missing.Count > 0)
			result["tiledef_warning"] = "The image of a tile definition did not load (" + string.Join(", ", missing) + "): check that it exists in the workspace folder (workspace_find_files).";
		return result;
	}

	private void RegisterTileLibraryTools(McpRegistry r)
	{
		r.Tool("level_list_tile_objects", args =>
		{
			EnsureTileObjects();
			var group = args.Str("group");
			var groups = new SortedDictionary<string, object?>(StringComparer.Ordinal);
			foreach (var g in _tileGroups)
			{
				if (group != "" && !string.Equals(g, group, StringComparison.OrdinalIgnoreCase))
					continue;
				var list = new List<object?>();
				foreach (var n in _tileNames.GetValueOrDefault(g) ?? [])
				{
					var o = _tileObjs.GetValueOrDefault(g)?.GetValueOrDefault(n);
					if (o is null)
						continue;
					if (args.Bool("include_tiles"))
					{
						var info = Map(("name", n), ("width", o.Width), ("height", o.Height), ("tiles", o.Tiles));
						if (_tileBuiltin.Contains(g + "/" + n))
							info["built_in"] = true;
						list.Add(info);
					}
					else
					{
						list.Add(n + " (" + N(o.Width) + "x" + N(o.Height) + ")");
					}
				}
				if (list.Count > 0 || group != "")
					groups[g] = list;
			}
			if (group != "" && groups.Count == 0)
				throw McpToolError.Failf("No tile object group \"{0}\". Groups: {1}.", group, string.Join(", ", _tileGroups));
			return groups;
		});
		r.Tool("level_place_tile_object", args =>
		{
			var t = McpUse(args.Str("level"));
			var list = args.Objects("placements").ToList();
			if (args.Has("name"))
			{
				if (!args.Has("x") || !args.Has("y"))
					throw new McpToolError("Give x and y with name.");
				list.Insert(0, args);
			}
			if (list.Count == 0)
				throw new McpToolError("Give name, x and y, or a placements array.");
			var stamps = new List<McpStamp>();
			foreach (var item in list)
			{
				var found = McpTileObject(item.Str("name"), args.Str("group"));
				var s = new McpStamp { X = item.Int("x"), Y = item.Int("y"), H = found.Object.Tiles.Count, Found = found };
				foreach (var row in found.Object.Tiles)
					s.W = Math.Max(s.W, row.Count);
				McpCheckRegion(t, s.X, s.Y, s.W, s.H);
				stamps.Add(s);
			}
			var layer = args.Int("layer");
			McpLayer(t, layer);
			var ground = McpCommonTile(t, layer);
			var taken = new Dictionary<(int, int), string>();
			t.Ed.Snapshot();
			foreach (var s in stamps)
			{
				for (var row = 0; row < s.Found.Object.Tiles.Count; row++)
				{
					var line = s.Found.Object.Tiles[row];
					for (var column = 0; column < line.Count; column++)
					{
						var tile = line[column];
						if (tile < 0)
							continue;
						var at = (s.X + column, s.Y + row);
						if (taken.TryGetValue(at, out var other))
						{
							if (!s.Overlaps.Contains(other))
								s.Overlaps.Add(other);
						}
						else if (t.Tile(layer, at.Item1, at.Item2) != ground)
						{
							s.Covered++;
						}
						taken[at] = s.Found.Name + " at " + N(s.X) + "," + N(s.Y);
						t.Ed.Level.SetTile(layer, t.Ox + at.Item1, t.Oy + at.Item2, tile);
					}
				}
			}
			McpCommit(t, false);
			var placed = new List<object?>();
			var damaged = false;
			foreach (var s in stamps)
			{
				var output = Map(("name", s.Found.Name), ("x", s.X), ("y", s.Y), ("width", s.W), ("height", s.H));
				if (s.Overlaps.Count > 0)
				{
					output["overlaps"] = s.Overlaps;
					damaged = true;
				}
				if (s.Covered > 0)
				{
					output["replaced_tiles"] = s.Covered;
					damaged = true;
				}
				placed.Add(output);
			}
			var result = Map(("level", t.Label), ("layer", layer), ("placed", placed));
			if (damaged)
				result["warning"] = "`overlaps` lists stamps of this call that share tiles; `replaced_tiles` counts tiles that were not plain ground before (water, cliffs, paths or something placed earlier). Look at a level_screenshot of the area and undo with level_undo if a stamp cut into something.";
			return result;
		});
		r.Tool("level_create_tile_object", args =>
		{
			EnsureTileObjects();
			var name = McpLibraryName(args.Str("name"), "name");
			var group = args.Has("group") ? args.Str("group") : "Default";
			group = McpLibraryName(group, "group");
			if (_tileBuiltin.Contains(group + "/" + name))
				throw McpToolError.Failf("\"{0}\" in group \"{1}\" is a built-in tile object and cannot be replaced. Choose another name or group.", name, group);
			var rect = new[] { args.Has("x"), args.Has("y"), args.Has("width"), args.Has("height") };
			List<List<int>> tiles;
			if (args.Has("tiles"))
			{
				if (rect.Contains(true))
					throw new McpToolError("Give tiles, or a rectangle of a level (x, y, width, height), not both.");
				tiles = McpTileRows(args.Json["tiles"], "tiles");
			}
			else
			{
				if (rect.Contains(false))
					throw new McpToolError("Give the rectangle to save (x, y, width, height), or tiles.");
				var t = McpResolve(args.Str("level"));
				var (x, y, w, h) = McpRegion(t, args);
				var layer = args.Int("layer");
				McpHasLayer(t, layer);
				tiles = McpRows(t, layer, x, y, w, h);
			}
			McpPutTileObject(group, name, tiles);
			SaveTileObjects();
			return Map(("saved", name), ("group", group), ("width", tiles[0].Count), ("height", tiles.Count));
		});
		r.Tool("level_delete_tile_object", args =>
		{
			EnsureTileObjects();
			string name = args.Str("name"), group = args.Str("group");
			if (!args.Has("group"))
				group = "Default";
			var objects = _tileObjs.GetValueOrDefault(group);
			if (args.Bool("whole_group"))
			{
				if (name != "")
					throw new McpToolError("Give name to delete one tile object, or whole_group to delete the group, not both.");
				if (objects is null)
					throw McpToolError.Failf("There is no tile object group \"{0}\". Groups: {1}.", group, string.Join(", ", _tileGroups));
				if (group == "Default")
					throw new McpToolError("The group \"Default\" always exists; delete its tile objects one by one.");
				var removed = objects.Keys.Order(StringComparer.Ordinal).ToList();
				var builtIn = removed.Where(n => _tileBuiltin.Contains(group + "/" + n)).ToList();
				if (builtIn.Count > 0)
				{
					var more = builtIn.Count > 4 ? ", ..." : "";
					throw McpToolError.Failf("\"{0}\" holds built-in tile objects ({1}{2}) and cannot be deleted.", group, string.Join(", ", builtIn.Take(4)), more);
				}
				McpDropTileGroup(group);
				NormalizeTileSelection();
				SaveTileObjects();
				return Map(("deleted_group", group), ("objects_removed", removed));
			}
			if (name == "")
				throw new McpToolError("Give the name of the tile object to delete, or whole_group: true.");
			if (objects is null || !objects.TryGetValue(name, out var existing) || existing is null)
				throw McpToolError.Failf("There is no tile object \"{0}\" in group \"{1}\". level_list_tile_objects shows what exists.", name, group);
			if (_tileBuiltin.Contains(group + "/" + name))
				throw McpToolError.Failf("\"{0}\" in group \"{1}\" is a built-in tile object and cannot be deleted.", name, group);
			objects.Remove(name);
			_tileNames[group].RemoveAll(n => n == name);
			var result = Map(("deleted", name), ("group", group));
			if (objects.Count == 0 && group != "Default")
			{
				McpDropTileGroup(group);
				result["group_removed"] = true;
			}
			NormalizeTileSelection();
			SaveTileObjects();
			return result;
		});
		r.Tool("level_export_tile_objects", async (args, _) =>
		{
			EnsureTileObjects();
			var data = McpUserTileObjects(out var count);
			var target = args.Str("path");
			if (target == "")
				return Map(("groups", data.Count), ("objects", count), ("library", McpLibraryJson(data)));
			target = Absolute(target, "path");
			if (!string.Equals(GoPath.Ext(target), ".json", StringComparison.OrdinalIgnoreCase))
				throw McpToolError.Failf("path must end in .json, got \"{0}\".", GoPath.Base(target));
			using var buffer = new MemoryStream();
			using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
				McpLibraryJson(data).WriteTo(writer);
			await WriteFileAsync(Storage, target, buffer.ToArray()).ConfigureAwait(true);
			return Map(("saved", Slash(target)), ("groups", data.Count), ("objects", count));
		});
		r.Tool("level_import_tile_objects", async (args, _) =>
		{
			EnsureTileObjects();
			var target = args.Str("path");
			if ((target != "") == args.Has("library"))
				throw new McpToolError("Give path or library, one of them.");
			JsonNode? library = args.Has("library") ? args.Json["library"] : null;
			if (target != "")
			{
				target = Absolute(target, "path");
				var data = await Storage.ReadAsync(target).ConfigureAwait(true) ?? throw McpToolError.Failf("No such file: {0}", target);
				try
				{
					library = JsonNode.Parse(data);
				}
				catch (JsonException failure)
				{
					throw McpToolError.Failf("{0} is not valid JSON: {1}", GoPath.Base(target), failure.Message);
				}
			}
			if (library is not JsonObject groups)
				throw new McpToolError("A tile object library is an object of groups, each an object of named tile objects.");
			var incoming = new List<(string Group, string Name, List<List<int>> Tiles)>();
			var skipped = new List<string>();
			var used = new List<string>();
			foreach (var group in groups.Select(pair => pair.Key).Order(StringComparer.Ordinal))
			{
				if (groups[group] is not JsonObject objects)
					throw McpToolError.Failf("Group \"{0}\" must be an object of named tile objects.", group);
				McpLibraryName(group, "A group name");
				foreach (var name in objects.Select(pair => pair.Key).Order(StringComparer.Ordinal))
				{
					McpLibraryName(name, "A tile object name in group \"" + group + "\"");
					if (_tileBuiltin.Contains(group + "/" + name))
					{
						skipped.Add(group + "/" + name);
						continue;
					}
					var tiles = McpTileRows((objects[name] as JsonObject)?["tiles"], "\"" + name + "\" in group \"" + group + "\": tiles");
					incoming.Add((group, name, tiles));
				}
			}
			if (incoming.Count == 0)
			{
				if (skipped.Count > 0)
					throw McpToolError.Failf("Nothing to import: {0} are built-in tile objects.", string.Join(", ", skipped));
				throw new McpToolError("Nothing to import: the library is empty.");
			}
			foreach (var e in incoming)
			{
				McpPutTileObject(e.Group, e.Name, e.Tiles);
				if (!used.Contains(e.Group))
					used.Add(e.Group);
			}
			NormalizeTileSelection();
			SaveTileObjects();
			var result = Map(("imported", incoming.Count), ("groups", used));
			if (skipped.Count > 0)
				result["skipped_built_in"] = skipped;
			return result;
		});
		r.Tool("level_set_tileset", args =>
		{
			var t = McpUse(args.Str("level"));
			EnsureTilesets();
			var name = args.Str("tileset");
			if (!t.Ed.SetTileset(name))
				throw McpToolError.Failf("Tileset image \"{0}\" was not found among the bundled tilesets or in the workspace folder.", name);
			if (args.Has("tileset_type"))
				(t.Ed.Level.TilesetType, t.Ed.TilesetType) = (args.Int("tileset_type"), args.Int("tileset_type"));
			McpCommit(t, false);
			var size = t.Ed.Tileset!;
			return Map(("level", t.Name), ("tileset", name), ("tileset_type", t.Ed.Level.TilesetType), ("image_size", N(size.Width) + "x" + N(size.Height)));
		});
		r.Tool("level_list_tilesets", _ =>
		{
			var list = new List<object?>();
			foreach (var name in TilesetNames())
				list.Add(Map(("name", name), ("kind", BundledTilesets.Contains(name) ? "bundled" : "custom"), ("used_by", McpTilesetUsers(name))));
			return Map(("tilesets", list));
		});
		r.Tool("level_add_tileset", async (args, _) =>
		{
			var target = Absolute(args.Str("path"), "path");
			var name = GoPath.Base(target);
			var ext = GoPath.Ext(target).ToLowerInvariant();
			if (ext is not (".png" or ".gif"))
				throw McpToolError.Failf("A tileset is a .png or .gif image, got \"{0}\".", name);
			if (!McpTilesetNamePattern.IsMatch(name))
				throw McpToolError.Failf("\"{0}\" cannot be used as a tileset name: use letters, digits, dots, dashes and underscores, without spaces. Rename the file.", name);
			if (BundledTilesets.Contains(name.ToLowerInvariant()))
				throw McpToolError.Failf("\"{0}\" is the name of a tileset that ships with the app. Rename the file.", name);
			var data = await Storage.ReadAsync(target).ConfigureAwait(true) ?? throw McpToolError.Failf("No such file: {0}", target);
			McpLevelTarget? t = null;
			if (args.Bool("use"))
				t = McpUse(args.Str("level"));
			var config = ImageCodec.Decode(data) ?? throw McpToolError.Failf("{0} could not be read as an image.", name);
			object remembered = true;
			if (!SetTileset(name, data))
				remembered = "only until the app closes: the image could not be stored. Keep the file in the workspace folder instead.";
			var result = Map(("name", name), ("image_size", N(config.Width) + "x" + N(config.Height)), ("remembered", remembered));
			if (t is not null)
			{
				if (!t.Ed.SetTileset(name))
					throw McpToolError.Failf("{0} could not be used: {1}", name, "the picture does not exist");
				McpCommit(t, false);
				result["used_by"] = t.Name;
			}
			return result;
		});
		r.Tool("level_remove_tileset", args =>
		{
			var names = TilesetNames();
			var wanted = args.Str("name");
			var i = names.FindIndex(n => string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase));
			if (i < 0)
				throw McpToolError.Failf("There is no tileset \"{0}\" in the list. level_list_tilesets shows them.", wanted);
			var name = names[i];
			if (BundledTilesets.Contains(name))
				throw McpToolError.Failf("{0} ships with the app and cannot be removed.", name);
			var users = McpTilesetUsers(name);
			if (users.Count > 0)
			{
				var who = users.Count == 1 ? "that level" : "those levels";
				throw McpToolError.Failf("{0} is used by {1}. Give {2} another tileset first (level_set_tileset).", name, string.Join(", ", users), who);
			}
			var result = Map(("removed", name));
			if (!SetTileset(name, null))
				result["note"] = "It is gone from the list, but the change could not be stored and it may be back when the app is started again.";
			return result;
		});
		r.Tool("level_get_tiledefs", args =>
		{
			var t = McpResolve(args.Str("level"));
			McpObjectIds(t.Ed.Level);
			var scripts = new List<object?>();
			foreach (var d in t.Ed.ScriptTiledefs())
			{
				var info = McpDescribeTiledef(d);
				info.Remove("visible");
				if (!d.Overlay)
				{
					info.Remove("x");
					info.Remove("y");
				}
				info["npc"] = t.Ed.Level.Objects[d.Object].Id;
				info["applies"] = d.Applies;
				scripts.Add(info);
			}
			return Map(("level", t.Label), ("tileset", t.Ed.TilesetName), ("managed", McpManagedTiledefs(t.Ed)), ("from_scripts", scripts));
		});
		r.Tool("level_set_tiledefs", args =>
		{
			var t = McpUse(args.Str("level"));
			var list = new List<Tiledef>(t.Ed.Tiledefs);
			var index = args.IntOr("index", -1);
			var action = args.Str("action");
			switch (action)
			{
				case "add":
					if (args.Str("image").Trim() == "")
						throw new McpToolError("Give the image of the definition to add.");
					list.Add(McpBuildTiledef(args, new Tiledef { Visible = true }));
					break;
				case "update" or "delete":
					if (index < 0 || index >= list.Count)
					{
						if (list.Count == 0)
							throw McpToolError.Failf("{0} has no managed tile definitions.", t.Label);
						throw McpToolError.Failf("Give index from 0 to {0} (level_get_tiledefs lists them).", list.Count - 1);
					}
					if (action == "delete")
					{
						list.RemoveAt(index);
					}
					else
					{
						list[index] = McpBuildTiledef(args, list[index]);
						if (list[index].Image == "")
							throw new McpToolError("The image must not be empty.");
					}
					break;
				case "replace":
					if (!args.Has("tiledefs"))
						throw new McpToolError("Give tiledefs: the new list.");
					list = [];
					foreach (var item in args.Objects("tiledefs"))
					{
						var d = McpBuildTiledef(item, new Tiledef { Visible = true });
						if (d.Image == "")
							throw new McpToolError("Every definition needs an image.");
						list.Add(d);
					}
					break;
				default:
					list = [];
					break;
			}
			EnsureTilesets();
			t.Ed.Tiledefs = list;
			var applied = McpApplyTiledefs(t);
			var result = Map(("level", t.Label), ("tileset", t.Ed.TilesetName), ("managed", McpManagedTiledefs(t.Ed)), ("kept_in", "the editor only; the list is not written to the level file"));
			if (applied.TryGetValue("tiledef_warning", out var warning))
				result["warning"] = warning;
			return result;
		});
	}

	private sealed class McpStamp
	{
		public int X { get; init; }

		public int Y { get; init; }

		public int W { get; set; }

		public int H { get; init; }

		public int Covered { get; set; }

		public required McpFoundTileObject Found { get; init; }

		public List<string> Overlaps { get; } = [];
	}
}
