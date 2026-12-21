using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Text;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

/// <summary>A level, or one member level of a gmap, that a tool works on, with the offset of its tiles in the document.</summary>
public sealed class McpLevelTarget
{
	/// <summary>The tab the level is in.</summary>
	public required Doc Doc { get; init; }

	/// <summary>The level document.</summary>
	public required LevelDocument Ed { get; init; }

	/// <summary>The position among the open levels.</summary>
	public int Index { get; init; }

	/// <summary>The column of the first tile of the target in the document.</summary>
	public int Ox { get; set; }

	/// <summary>The row of the first tile of the target in the document.</summary>
	public int Oy { get; set; }

	/// <summary>The width of the target in tiles.</summary>
	public int W { get; set; }

	/// <summary>The height of the target in tiles.</summary>
	public int H { get; set; }

	/// <summary>The index of the member level in the gmap, or -1 for the whole document.</summary>
	public int Member { get; init; } = -1;

	/// <summary>A note about the level that goes with the result, such as a missing tileset.</summary>
	public string Warning { get; set; } = "";

	/// <summary>The name of the document.</summary>
	public string Name => Doc.Title.StartsWith('*') ? Doc.Title[1..] : Doc.Title;

	/// <summary>The name of the target as a message shows it.</summary>
	public string Label => Member >= 0 ? Ed.Members[Member].Name + " (in " + Name + ")" : Name;

	/// <summary>Whether an object lies inside the target.</summary>
	/// <param name="o">The object.</param>
	public bool Holds(LevelObject o) => o.X >= Ox && o.X < Ox + W && o.Y >= Oy && o.Y < Oy + H;

	/// <summary>Reads a tile at a position inside the target.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The column.</param>
	/// <param name="y">The row.</param>
	public int Tile(int layer, int x, int y) => Ed.Level.GetTile(layer, Ox + x, Oy + y);
}

public sealed partial class ForgeEditor
{
	private const int McpMaxTile = 4095;
	private const int McpGrassTile = 4031;
	private const int McpMaxLayers = 8;

	private static readonly Regex McpLevelNamePattern = new(@"\.(nw|graal|zelda)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	/// <summary>Registers the tools that edit levels: files, tiles, objects, pictures, worlds, checks, tile libraries, particles and setshape.</summary>
	/// <param name="registry">The registry the handlers go into.</param>
	public void RegisterLevelTools(McpRegistry registry)
	{
		RegisterLevelFileTools(registry);
		RegisterTileTools(registry);
		RegisterTileLibraryTools(registry);
		RegisterObjectTools(registry);
		RegisterLevelImageTools(registry);
		RegisterWorldTools(registry);
		RegisterShapeTools(registry);
		RegisterCheckTools(registry);
	}

	/// <summary>The set of level tools, for the list of tool sets the editor offers its registry.</summary>
	public IMcpToolSet McpLevelToolSet() => new LevelToolSet(this);

	private sealed class LevelToolSet(ForgeEditor editor) : IMcpToolSet
	{
		public void Register(McpRegistry registry) => editor.RegisterLevelTools(registry);
	}

	private List<Doc> McpLevels() => [.. Docs.Where(doc => doc.Level is not null)];

	private static string McpLevelDocName(Doc doc) => doc.Title.StartsWith('*') ? doc.Title[1..] : doc.Title;

	private static string McpEntryPath(LevelDocument ed) => IsAbsolute(ed.Path) ? ed.Path : "";

	private McpLevelTarget McpResolve(string reference)
	{
		var docs = McpLevels();
		if (docs.Count == 0)
			throw new McpToolError("No level is open. Create one with level_new or gmap_new, or open one with level_open.");
		McpLevelTarget Target(int i, int member)
		{
			var t = new McpLevelTarget { Doc = docs[i], Ed = docs[i].Level!, Index = i, Member = member, W = docs[i].Level!.Level.Width, H = docs[i].Level!.Level.Height };
			if (member >= 0)
			{
				var m = t.Ed.Members[member];
				(t.Ox, t.Oy, t.W, t.H) = (m.X * LevelDocument.MemberSize, m.Y * LevelDocument.MemberSize, LevelDocument.MemberSize, LevelDocument.MemberSize);
			}
			return t;
		}
		McpLevelTarget? Find(Func<Doc, bool> match)
		{
			var i = docs.FindIndex(doc => match(doc));
			return i >= 0 ? Target(i, -1) : null;
		}
		if (reference == "")
		{
			if (Find(doc => Active >= 0 && Active < Docs.Count && Docs[Active] == doc) is { } current)
				return current;
			return Target(docs.Count - 1, -1);
		}
		if (int.TryParse(reference, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= 0 && n < docs.Count)
			return Target(n, -1);
		if (Find(doc => string.Equals(McpLevelDocName(doc), reference, StringComparison.OrdinalIgnoreCase)) is { } byName)
			return byName;
		if (Find(doc => McpEntryPath(doc.Level!) != "" && string.Equals(GoPath.Clean(doc.Level!.Path), GoPath.Clean(reference), StringComparison.OrdinalIgnoreCase)) is { } byPath)
			return byPath;
		for (var i = 0; i < docs.Count; i++)
		{
			var m = docs[i].Level!.Members.FindIndex(member => string.Equals(member.Name, reference, StringComparison.OrdinalIgnoreCase) || string.Equals(Stem(member.Name), reference, StringComparison.OrdinalIgnoreCase));
			if (m >= 0)
				return Target(i, m);
		}
		if (Find(doc => string.Equals(Stem(McpLevelDocName(doc)), reference, StringComparison.OrdinalIgnoreCase)) is { } byStem)
			return byStem;
		var open = docs.Select((doc, i) => N(i) + ": " + McpLevelDocName(doc));
		throw McpToolError.Failf("No open level matches \"{0}\". Open levels: {1}.", reference, string.Join(", ", open));
	}

	/// <summary>Resolves a level, shows its tab and notes a tileset that cannot be found.</summary>
	private McpLevelTarget McpUse(string reference)
	{
		var t = McpResolve(reference);
		var i = Docs.IndexOf(t.Doc);
		if (Active != i)
		{
			if (PlayMode && PlayingLevel != t.Ed)
			{
				var running = PlayingLevel is null ? "" : PlayingLevel.Name;
				throw McpToolError.Failf("Play mode is running in {0}. Stop it with play_stop before working on {1}.", running, t.Name);
			}
			Active = i;
			McpClearSelection();
		}
		if (t.Ed.TilesetName != "" && Assets.Image(GoPath.Join("images", t.Ed.TilesetName)) is null)
			t.Warning = "Tileset image \"" + t.Ed.TilesetName + "\" was not found in the app or the workspace folder, so the level is drawn with another tileset. Set the workspace with workspace_set_directory or pick a tileset with level_set_tileset.";
		return t;
	}

	private void McpClearSelection()
	{
		SelectedObject = -1;
		SelectedObjects.Clear();
		Selection = Selection with { Active = false };
	}

	/// <summary>Finishes an edit: the level is marked unsaved and redrawn.</summary>
	private void McpCommit(McpLevelTarget t, bool objects)
	{
		t.Ed.Dirty = true;
		t.Ed.Touch();
		SyncDocTitles();
		if (objects)
			McpClearSelection();
	}

	private SortedDictionary<string, object?> McpDescribeLevel(McpLevelTarget t)
	{
		var lv = t.Ed.Level;
		var counts = new SortedDictionary<string, object?>(StringComparer.Ordinal);
		foreach (var o in lv.Objects)
		{
			if (t.Member < 0 || t.Holds(o))
			{
				var key = McpTypeName(o.Type);
				counts[key] = (counts.TryGetValue(key, out var seen) ? (int)seen! : 0) + 1;
			}
		}
		var layers = new List<object?>();
		for (var layer = 0; layer < lv.Layers.Count; layer++)
		{
			var n = 0;
			for (var y = 0; y < t.H; y++)
			{
				for (var x = 0; x < t.W; x++)
				{
					if (t.Tile(layer, x, y) >= 0)
						n++;
				}
			}
			layers.Add(Map(("layer", layer), ("visible", layer >= t.Ed.Visible.Length || t.Ed.Visible[layer]), ("tiles", n)));
		}
		string name = t.Name, kind = "level";
		if (t.Member >= 0)
			(name, kind) = (t.Ed.Members[t.Member].Name, "gmap member");
		else if (t.Ed.GMap is not null)
			kind = "gmap";
		var tileset = t.Ed.TilesetName == "" ? "pics1.png" : t.Ed.TilesetName;
		var info = Map(("name", name), ("kind", kind), ("index", t.Index), ("path", Slash(McpEntryPath(t.Ed))), ("unsaved", t.Ed.Dirty), ("active", Active >= 0 && Active < Docs.Count && Docs[Active] == t.Doc), ("width", t.W), ("height", t.H), ("layers", layers), ("tileset", tileset), ("tileset_type", lv.TilesetType), ("objects", counts));
		if (t.Member >= 0)
		{
			info["gmap"] = Map(("name", t.Name), ("offset_x", t.Ox), ("offset_y", t.Oy));
		}
		else if (t.Ed.GMap is { } map)
		{
			var grid = map.Grid();
			var columns = 0;
			foreach (var row in grid)
				columns = Math.Max(columns, row.Count);
			var missing = t.Ed.Members.Where(m => m.Level is null).Select(m => m.Name).ToList();
			info["gmap"] = Map(("columns", columns), ("rows", grid.Count), ("members", grid), ("missing_members", missing), ("terrain", map.HasTerrain));
		}
		else
		{
			info["format"] = lv.SourceFormat == "" ? "nw" : lv.SourceFormat;
		}
		return info;
	}

	private static string McpTypeName(LevelObjectKind kind) => kind switch
	{
		LevelObjectKind.Npc => "npc",
		LevelObjectKind.Link => "link",
		LevelObjectKind.Sign => "sign",
		LevelObjectKind.Chest => "chest",
		LevelObjectKind.Baddy => "baddy",
		_ => kind.ToString().ToLowerInvariant(),
	};

	private void McpUniqueLevelName(string name)
	{
		foreach (var doc in McpLevels())
		{
			if (string.Equals(McpLevelDocName(doc), name, StringComparison.OrdinalIgnoreCase))
				throw McpToolError.Failf("A level named \"{0}\" is already open. Close it first, or choose another name.", name);
		}
	}

	private McpLevelTarget McpAddLevel(LevelDocument ed)
	{
		ed.CenterView(1100, 700);
		AddLevelTab(ed);
		McpClearSelection();
		SyncDocTitles();
		var docs = McpLevels();
		return McpUse(N(docs.IndexOf(Docs[Active])));
	}

	private List<string> McpBundledLevels() => [.. Assets.ListFiles("levels").Where(file => McpLevelNamePattern.IsMatch(file)).Select(GoPath.Base)];

	private object McpOpenBundled(string wanted)
	{
		var names = McpBundledLevels();
		var i = names.FindIndex(n => string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase));
		if (i < 0)
			i = names.FindIndex(n => string.Equals(Stem(n), wanted, StringComparison.OrdinalIgnoreCase));
		if (i < 0)
			throw McpToolError.Failf("No example level \"{0}\" ships with the app. Example levels: {1}.", wanted, string.Join(", ", names));
		var name = names[i];
		var levels = McpLevels();
		for (var n = 0; n < levels.Count; n++)
		{
			var d = levels[n];
			if (McpLevelDocName(d) == name && McpEntryPath(d.Level!) == "" && !d.Level!.Dirty)
			{
				var found = McpUse(N(n));
				return Map(("opened", McpDescribeLevel(found)), ("already_open", true));
			}
		}
		McpUniqueLevelName(name);
		LevelDocument ed;
		try
		{
			ed = LevelDocument.OpenBundled(Assets, Art, name) ?? throw McpToolError.Failf("{0} could not be read: {1}", name, "file does not exist");
		}
		catch (Exception failure) when (failure is LevelFormatException or FormatException or InvalidOperationException or ArgumentException)
		{
			throw McpToolError.Failf("{0} could not be read: {1}", name, failure.Message);
		}
		var t = McpAddLevel(ed);
		var result = Map(("opened", McpDescribeLevel(t)), ("note", "This is a copy of an example that ships with the app: it has no file yet. Save it with level_save and a path to keep changes."));
		if (t.Warning != "")
			result["warning"] = t.Warning;
		return result;
	}

	private SortedDictionary<string, object?> McpOpened(McpLevelTarget t)
	{
		var result = Map(("opened", McpDescribeLevel(t)));
		if (t.Warning != "")
			result["warning"] = t.Warning;
		return result;
	}

	private async Task<List<string>> McpWriteLevel(Doc d, string target)
	{
		var ed = d.Level!;
		var ext = GoPath.Ext(target).TrimStart('.').ToLowerInvariant();
		if (ed.GMap is not null && ext != "gmap")
			throw McpToolError.Failf("{0} is a gmap; save it to a path ending in .gmap. Its member levels are written next to it.", McpLevelDocName(d));
		if (ed.GMap is null && ext is not ("nw" or "graal" or "zelda"))
			throw McpToolError.Failf("Save a level to a path ending in .nw, .graal or .zelda; got \"{0}\".", target);
		var (path, name, format) = (ed.Path, ed.Name, ed.Level.SourceFormat);
		if (ed.GMap is null)
			ed.Level.SourceFormat = ext;
		try
		{
			await ed.SaveAsAsync(Storage, target).ConfigureAwait(true);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
		{
			(ed.Path, ed.Name, ed.Level.SourceFormat) = (path, name, format);
			throw McpToolError.Failf("Could not save {0}: {1}", name, failure.Message);
		}
		var written = new List<string> { GoPath.Base(target) };
		foreach (var m in ed.Members)
		{
			if (m.Level is not null)
				written.Add(m.File());
		}
		SyncDocTitles();
		return written;
	}

	private static bool McpStartsWith(byte[] data, string prefix)
	{
		var bytes = Encoding.ASCII.GetBytes(prefix);
		return data.Length >= bytes.Length && data.AsSpan(0, bytes.Length).SequenceEqual(bytes);
	}

	private async Task<object?> McpOpenLevel(McpArgs args)
	{
		string target = args.Str("path"), bundled = args.Str("bundled");
		if (target != "" && bundled != "")
			throw new McpToolError("Give path or bundled, not both.");
		if (bundled != "")
			return McpOpenBundled(bundled);
		if (target == "")
			return Map(("bundled", McpBundledLevels()), ("note", "Open one with level_open and bundled, or a file of your own with path."));
		target = Absolute(target, "path");
		var levels = McpLevels();
		for (var n = 0; n < levels.Count; n++)
		{
			if (McpEntryPath(levels[n].Level!) != "" && string.Equals(GoPath.Clean(levels[n].Level!.Path), target, StringComparison.OrdinalIgnoreCase))
			{
				var found = McpUse(N(n));
				return Map(("opened", McpDescribeLevel(found)), ("already_open", true));
			}
		}
		var data = await Storage.ReadAsync(target).ConfigureAwait(true) ?? throw McpToolError.Failf("No such file: {0}", target);
		string name = GoPath.Base(target), ext = GoPath.Ext(target).TrimStart('.').ToLowerInvariant();
		if (ext == "gmap" && !McpStartsWith(data, "GRMAP001"))
			throw McpToolError.Failf("{0} is not a gmap: it does not start with GRMAP001.", name);
		if (ext == "nw" && !McpStartsWith(data, "GLEVNW01"))
			throw McpToolError.Failf("{0} is not a .nw level: it does not start with GLEVNW01.", name);
		if (ext is not ("gmap" or "nw" or "graal" or "zelda"))
			throw McpToolError.Failf("The level editor opens .nw, .graal, .zelda and .gmap files, not .{0}.", ext);
		LevelDocument ed;
		try
		{
			ed = await LevelDocument.OpenAsync(Assets, Art, Storage, target).ConfigureAwait(true) ?? throw McpToolError.Failf("No such file: {0}", target);
		}
		catch (Exception failure) when (failure is LevelFormatException or FormatException or InvalidOperationException or ArgumentException or IOException)
		{
			throw McpToolError.Failf("{0} could not be read as a {1} file: {2}", name, ext, failure.Message);
		}
		return McpOpened(McpAddLevel(ed));
	}

	private void RegisterLevelFileTools(McpRegistry r)
	{
		r.Tool("level_new", args =>
		{
			var name = args.Str("name");
			if (!McpLevelNamePattern.IsMatch(name))
				name += ".nw";
			if (name.IndexOfAny([' ', '\t', '\r', '\n', '\\', '/']) >= 0)
			{
				var pieces = name.Split([' ', '\t', '\r', '\n', '\\', '/'], StringSplitOptions.RemoveEmptyEntries);
				throw McpToolError.Failf("\"{0}\" is not usable as a level file name: links cannot name a level with spaces or slashes in it. Use something like \"{1}\".", name, string.Join("_", pieces).ToLowerInvariant());
			}
			McpUniqueLevelName(name);
			var ed = new LevelDocument(Assets, Art) { Name = name };
			ed.Level.SourceFormat = GoPath.Ext(name).TrimStart('.').ToLowerInvariant();
			var fill = args.IntOr("fill_tile", McpGrassTile);
			if (fill >= 0)
				Array.Fill(ed.Level.Layers[0].Tiles, fill);
			var tileset = args.Str("tileset");
			if (tileset != "" && !ed.SetTileset(tileset))
				(ed.TilesetName, ed.Level.TilesetName) = (tileset, tileset);
			ed.Dirty = true;
			ed.Touch();
			var t = McpAddLevel(ed);
			var result = Map(("created", McpDescribeLevel(t)), ("next", "Paint with level_fill_rect, level_set_tiles or level_place_tile_object, add objects with level_add_npc and friends, look at it with level_screenshot, then level_save."));
			if (t.Warning != "")
				result["warning"] = t.Warning;
			return result;
		});
		r.Tool("level_open", async (args, _) => await McpOpenLevel(args).ConfigureAwait(true));
		r.Tool("level_open_text", args =>
		{
			var name = args.Str("name");
			var text = args.Str("text").Replace("\r\n", "\n", StringComparison.Ordinal);
			if (!name.EndsWith(".nw", StringComparison.OrdinalIgnoreCase))
				name += ".nw";
			McpUniqueLevelName(name);
			if (!text.StartsWith("GLEVNW01", StringComparison.Ordinal))
				throw new McpToolError("The text is not a .nw level: it must start with the line GLEVNW01. See the guide \"level-format\".");
			LevelDocument ed;
			try
			{
				ed = LevelDocument.Load(Assets, Art, Encoding.UTF8.GetBytes(text), name);
			}
			catch (Exception failure) when (failure is LevelFormatException or FormatException or InvalidOperationException or ArgumentException)
			{
				throw McpToolError.Failf("{0} could not be read: {1}", name, failure.Message);
			}
			(ed.Path, ed.Dirty) = ("", true);
			return McpOpened(McpAddLevel(ed));
		});
		r.Tool("level_get_info", args => McpDescribeLevel(McpResolve(args.Str("level"))));
		r.Tool("level_get_text", args =>
		{
			var t = McpResolve(args.Str("level"));
			if (t.Ed.GMap is null)
				return Encoding.UTF8.GetString(NwFormat.Encode(t.Ed.Level));
			if (t.Member < 0)
				return Encoding.UTF8.GetString(t.Ed.GMap.SaveText());
			if (t.Ed.Member(t.Member) is { } sub && sub.SourceFormat is "nw" or "")
				return Encoding.UTF8.GetString(NwFormat.Encode(sub));
			throw McpToolError.Failf("{0} is a binary or missing member of {1}; it has no .nw text.", t.Ed.Members[t.Member].Name, t.Name);
		});
		r.Tool("level_save", async (args, _) =>
		{
			var t = McpResolve(args.Str("level"));
			var target = args.Str("path");
			if (target == "")
				target = McpEntryPath(t.Ed);
			if (target == "")
				throw McpToolError.Failf("{0} has never been saved. Pass an absolute path, e.g. \"<folder>/{0}\". app_get_state lists the home, documents and workspace directories.", t.Name);
			target = Absolute(target, "path");
			var written = await McpWriteLevel(t.Doc, target).ConfigureAwait(true);
			return Map(("saved", GoPath.Base(target)), ("folder", Slash(GoPath.Dir(target))), ("files", written));
		});
		r.Tool("level_save_all", async (_, _) =>
		{
			var saved = new List<string>();
			var need = new List<string>();
			foreach (var d in McpLevels())
			{
				var target = McpEntryPath(d.Level!);
				if (!d.Level!.Dirty)
					continue;
				if (target == "")
				{
					need.Add(McpLevelDocName(d));
					continue;
				}
				await McpWriteLevel(d, target).ConfigureAwait(true);
				saved.Add(McpLevelDocName(d));
			}
			return Map(("saved", saved), ("need_path", need));
		});
		r.Tool("level_close", args =>
		{
			var t = McpResolve(args.Str("level"));
			if (t.Ed.Dirty && !args.Bool("discard_changes"))
				throw McpToolError.Failf("{0} has unsaved changes. Save it with level_save, or pass discard_changes: true.", t.Name);
			if (PlayMode && PlayingLevel == t.Ed)
				throw McpToolError.Failf("Play mode is running in {0}. Stop it with play_stop first.", t.Name);
			var name = t.Name;
			CloseDoc(Docs.IndexOf(t.Doc));
			McpClearSelection();
			var open = McpLevels().Select(McpLevelDocName).ToList();
			return Map(("closed", name), ("open_levels", open));
		});
		r.Tool("level_activate", args =>
		{
			var t = McpUse(args.Str("level"));
			var result = Map(("active", McpDescribeLevel(t)));
			if (t.Warning != "")
				result["warning"] = t.Warning;
			return result;
		});
		r.Tool("level_undo", args =>
		{
			var t = McpUse(args.Str("level"));
			Func<bool> step = t.Ed.Undo;
			var key = "undone";
			if (args.Bool("redo"))
				(step, key) = (t.Ed.Redo, "redone");
			var done = 0;
			while (done < args.IntOr("steps", 1) && step())
				done++;
			if (done > 0)
				McpCommit(t, true);
			var (undo, redo) = t.Ed.History();
			return Map(("level", t.Name), (key, done), ("undo_available", undo), ("redo_available", redo));
		});
	}
}
