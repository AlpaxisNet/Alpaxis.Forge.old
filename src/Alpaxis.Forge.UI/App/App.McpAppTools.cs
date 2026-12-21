using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private List<RefFunction>? _mcpAppDefinitions;

	/// <summary>Whether a tab holds changes that are not saved.</summary>
	private static bool McpAppDocUnsaved(Doc doc) => doc.Kind switch
	{
		DocKind.Level => doc.Level is { Dirty: true },
		DocKind.Gani => doc.GaniDirty,
		DocKind.Script => doc.Script is { Dirty: true },
		_ => false,
	};

	/// <summary>Describes every open tab, with the fields in the order the tools write them.</summary>
	private List<object?> McpAppTabs()
	{
		var tabs = new List<object?>();
		for (var i = 0; i < Docs.Count; i++)
		{
			var tab = new Dictionary<string, object?>
			{
				["id"] = McpDocId(Docs[i]),
				["type"] = McpDocType(Docs[i]),
				["name"] = McpAppDocName(Docs[i]),
				["active"] = i == Active,
				["unsaved"] = McpAppDocUnsaved(Docs[i]),
			};
			tabs.Add(tab);
		}
		return tabs;
	}

	/// <summary>Finds a tab by id, name or kind.</summary>
	private int McpAppFindTab(string reference)
	{
		Func<Doc, bool>[] matches =
		[
			doc => McpDocId(doc) == reference,
			doc => string.Equals(McpAppDocName(doc), reference, StringComparison.OrdinalIgnoreCase),
			doc => McpDocType(doc) == reference.ToLowerInvariant(),
		];
		foreach (var match in matches)
		{
			var found = Docs.FindIndex(doc => match(doc));
			if (found >= 0)
				return found;
		}
		var open = Docs.Select(doc => string.Format(CultureInfo.InvariantCulture, "{0} ({1}: {2})", McpDocId(doc), McpDocType(doc), McpAppDocName(doc))).ToList();
		if (open.Count == 0)
			open = ["none"];
		throw McpToolError.Failf("No tab matches \"{0}\". Open tabs: {1}", reference, string.Join(", ", open));
	}

	/// <summary>The home and documents folders of the user.</summary>
	private static (string Home, string Documents) McpAppDocumentsDir()
	{
		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		var documents = "";
		if (home != "")
		{
			documents = Path.Combine(home, "Documents");
			if (!Directory.Exists(documents))
				documents = home;
		}
		return (home, documents);
	}

	/// <summary>Cuts a part out of a picture.</summary>
	private static PixelImage McpAppCrop(PixelImage image, RectI area)
	{
		area = area.Intersect(image.Bounds);
		var output = new PixelImage(Math.Max(1, area.Dx), Math.Max(1, area.Dy), new byte[Math.Max(1, area.Dx) * Math.Max(1, area.Dy) * 4], image.Premultiplied);
		if (area.IsEmpty)
			return output;
		for (var y = 0; y < area.Dy; y++)
			Buffer.BlockCopy(image.Pixels, ((area.Min.Y + y) * image.Width + area.Min.X) * 4, output.Pixels, y * output.Width * 4, area.Dx * 4);
		return output;
	}

	/// <summary>Draws the whole window into a picture and reports the area of the animation canvas.</summary>
	private (PixelImage Image, RectI? GaniCenter) McpAppRenderWindow()
	{
		var size = new PointI(_winW, _winH);
		if (size.X <= 0 || size.Y <= 0)
			size = new PointI(1280, 800);
		RectI? center = null;
		var image = McpAppPaint(size, c =>
		{
			Draw(c);
			if (c.DebugRects.TryGetValue("gani.center", out var found))
				center = found;
		});
		return (image, center);
	}

	/// <summary>Registers a tool that is open to the agent without the lock, and may wait for work.</summary>
	private static void McpAppUnlockedAsync(McpRegistry registry, string name, Func<McpArgs, Task<object?>> run) => registry.Unlocked(name, (args, _) => run(args));

	/// <summary>Closes the dialogs and menus a tool may close.</summary>
	private void McpAppCloseModals()
	{
		ShowAbout = false;
		ShowSettings = false;
		ShowDefaults = false;
		ShowNewFile = false;
		ShowObject = false;
		NpcModal = null;
		ShowPlayer = false;
		ShowConfirm = false;
		ShowParticleExport = false;
		ShowGaniImport = false;
		ShowMotion = false;
		ShowGaniImages = false;
		ShowGaniExport = false;
		_shotOpen = false;
		McpOpen = false;
		DropdownId = "";
		Menu = "";
	}

	/// <summary>Registers the tools that look at and switch the tabs of the editor.</summary>
	private void McpAppRegisterShellTools(McpRegistry registry)
	{
		registry.Tool("app_get_state", _ =>
		{
			var (home, documents) = McpAppDocumentsDir();
			var levels = new List<object?>();
			var animations = new List<object?>();
			for (var i = 0; i < Docs.Count; i++)
			{
				var doc = Docs[i];
				if (doc.Kind == DocKind.Level && doc.Level is not null)
				{
					var entry = McpAppMap();
					entry["index"] = levels.Count;
					entry["name"] = McpAppDocName(doc);
					entry["kind"] = doc.Level.GMap is not null ? "gmap" : "level";
					entry["path"] = doc.Level.Path;
					entry["unsaved"] = doc.Level.Dirty;
					entry["active"] = i == Active;
					entry["size"] = string.Format(CultureInfo.InvariantCulture, "{0}x{1}", doc.Level.Level.Width, doc.Level.Level.Height);
					levels.Add(entry);
				}
				else if (doc.Kind == DocKind.Gani)
				{
					var entry = McpAppMap();
					entry["index"] = animations.Count;
					entry["name"] = doc.Title;
					entry["path"] = doc.GaniPath;
					entry["active"] = i == Active;
					animations.Add(entry);
				}
			}
			var directories = McpAppMap();
			directories["home"] = home;
			directories["documents"] = documents;
			directories["workspace"] = Assets.Workspace;
			var state = McpAppMap();
			state["version"] = AppVersion();
			state["platform"] = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
			state["desktop"] = true;
			state["directories"] = directories;
			state["tabs"] = McpAppTabs();
			state["levels"] = levels;
			state["animations"] = animations;
			return state;
		});
		registry.Tool("app_open_tool", args =>
		{
			var (kind, title, open) = args.Str("tool") switch
			{
				"gani" => (DocKind.Gani, "Gani Editor", ""),
				"particles" => (DocKind.Particle, "ParticleEmu", "Particle Emulator"),
				"setshape" => (DocKind.Setshape, "Setshape2", "Setshape2"),
				"beautify" => (DocKind.Beautify, "Code Beautify", "Code Beautify"),
				"level_generator" => (DocKind.LevelGen, "Level Generator", "Level Generator"),
				_ => (DocKind.Level, "Level Editor", ""),
			};
			if (Active < 0 || Active >= Docs.Count || Docs[Active].Kind != kind)
			{
				var found = Docs.FindLastIndex(doc => doc.Kind == kind);
				if (found >= 0)
				{
					Active = found;
				}
				else if (open != "")
				{
					OpenUtility(kind, open);
				}
				else
				{
					var first = kind == DocKind.Gani ? "gani (gani_new, gani_open)" : "level (level_new, level_open)";
					throw McpToolError.Failf("No {0} tab is open. Create or open a {1} first.", title, first);
				}
			}
			var output = McpAppMap();
			output["opened"] = title;
			output["tabs"] = McpAppTabs();
			return output;
		});
		registry.Tool("app_switch_tab", args =>
		{
			var index = McpAppFindTab(args.Str("tab"));
			Active = index;
			var active = McpAppMap();
			active["id"] = McpDocId(Docs[index]);
			active["type"] = McpDocType(Docs[index]);
			active["name"] = McpAppDocName(Docs[index]);
			var output = McpAppMap();
			output["active"] = active;
			return output;
		});
		registry.Tool("app_close_tab", args =>
		{
			var index = McpAppFindTab(args.Str("tab"));
			var name = McpAppDocName(Docs[index]);
			if (McpAppDocUnsaved(Docs[index]) && !args.Bool("discard_changes"))
				throw McpToolError.Failf("\"{0}\" has unsaved changes. Save it, or pass discard_changes: true.", name);
			McpForgetDoc(Docs[index]);
			CloseDoc(index);
			var output = McpAppMap();
			output["closed"] = name;
			output["tabs"] = McpAppTabs();
			return output;
		});
		McpAppUnlockedAsync(registry, "app_open_file", async args =>
		{
			var target = McpAppAbsolute(args.Str("path"), "path");
			string tool;
			var extension = Path.GetExtension(target).ToLowerInvariant();
			switch (extension)
			{
				case ".gani":
					tool = "gani_open";
					break;
				case ".nw":
				case ".graal":
				case ".zelda":
				case ".gmap":
					tool = "level_open";
					break;
				default:
					throw McpToolError.Failf("Forge cannot open {0} files. Supported: .nw, .graal, .zelda, .gmap, .gani. Use fs_read_file to read other files.", extension);
			}
			if (_mcpAppRegistry is null)
				throw McpToolError.Failf("Internal error in Forge: the tool registry is not set.");
			return await _mcpAppRegistry.CallAsync(tool, new JsonObject { ["path"] = target }).ConfigureAwait(true);
		});
		registry.Tool("app_screenshot", args =>
		{
			if (Active < 0 || Active >= Docs.Count)
				throw McpToolError.Failf("No tab is open.");
			PixelImage image;
			RectI? center;
			try
			{
				(image, center) = McpAppRenderWindow();
			}
			catch (McpToolError failure)
			{
				throw McpToolError.Failf("The window could not be captured: {0}", failure.Message);
			}
			var doc = Docs[Active];
			var area = image.Bounds;
			if (doc.Kind == DocKind.Level && !CanvasRect.IsEmpty)
				area = CanvasRect.Intersect(area);
			else if (center is { } found && doc.Kind == DocKind.Gani)
				area = found.Intersect(area);
			var (part, width, height) = McpAppCanvasImage(McpAppCrop(image, area), args.IntOr("max_size", 1024));
			var meta = McpAppMap();
			meta["tab"] = doc.Title;
			meta["type"] = McpDocType(doc);
			meta["width"] = width;
			meta["height"] = height;
			return McpResult.Parts(meta, part);
		});
		registry.Tool("app_dialogs", args =>
		{
			var dialogs = new List<object?>();
			foreach (var (open, id) in new (bool, string)[]
			{
				(ShowAbout, "about"), (ShowSettings, "settings"), (ShowNewFile, "newFile"), (ShowDefaults, "openDefault"), (ShowGmap, "gmapGenerator"), (ShowPlayer, "player"), (ShowConfirm, "confirm"),
				(ShowParticleExport, "particleExport"), (ShowGaniImport, "ganiImport"), (ShowMotion, "motionImport"), (ShowGaniImages, "ganiImages"), (ShowGaniExport, "ganiExport"), (ShowObject, "levelObject"), (_shotOpen, "screenshotOptions"),
				(McpOpen, "mcpServer"), (NpcModal is not null, "npcEditor"), (_cssEditor is not null, "customCSS"), (_tsDlg is not null, "tilesets"), (_tileDlg != TileDlgNone, "tileObject"), (_ref.Open, "gscriptReference"),
			})
			{
				if (!open)
					continue;
				var entry = McpAppMap();
				entry["id"] = id;
				entry["text"] = id == "confirm" ? _confirmMsg : "";
				dialogs.Add(entry);
			}
			var dismissed = 0;
			if (args.Bool("dismiss"))
			{
				dismissed = dialogs.Count;
				McpAppCloseModals();
				NpcModal = null;
				_tileDlg = TileDlgNone;
				_ref.Open = false;
			}
			var output = McpAppMap();
			output["dialogs"] = dialogs;
			output["dismissed"] = dismissed;
			return output;
		});
	}

	/// <summary>Whether two paths name the same file.</summary>
	private static bool McpAppSameFile(string first, string second) => string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

	/// <summary>Checks that a file exists.</summary>
	private static FileSystemInfo McpAppStat(string target)
	{
		if (File.Exists(target))
			return new FileInfo(target);
		if (Directory.Exists(target))
			return new DirectoryInfo(target);
		throw McpToolError.Failf("No such file: {0}", target);
	}

	/// <summary>Copies a file, creating the folder it goes to.</summary>
	private static void McpAppCopyFile(string from, string to) => File.Copy(from, to, true);

	/// <summary>Registers the file system tools.</summary>
	private void McpAppRegisterFileTools(McpRegistry registry)
	{
		registry.Unlocked("fs_list_directory", args =>
		{
			var target = McpAppAbsolute(args.Str("path"), "path");
			List<FileSystemInfo> list;
			try
			{
				list = [.. new DirectoryInfo(target).EnumerateFileSystemInfos()];
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				throw McpToolError.Failf("Could not list {0}: {1}", target, failure.Message);
			}
			var sorted = list.OrderBy(entry => entry is DirectoryInfo ? 0 : 1).ThenBy(entry => entry.Name, StringComparer.Ordinal).ToList();
			var entries = new List<object?>();
			foreach (var entry in sorted)
			{
				var item = McpAppMap();
				item["name"] = entry.Name;
				if (entry is DirectoryInfo)
				{
					item["type"] = "directory";
				}
				else
				{
					item["type"] = "file";
					item["size"] = ((FileInfo)entry).Length;
				}
				entries.Add(item);
			}
			var output = McpAppMap();
			output["path"] = target;
			output["entries"] = entries;
			return output;
		});
		registry.Unlocked("fs_read_file", args =>
		{
			var target = McpAppAbsolute(args.Str("path"), "path");
			var info = McpAppStat(target);
			if (info is DirectoryInfo)
				throw McpToolError.Failf("{0} is a directory. Use fs_list_directory.", target);
			var size = ((FileInfo)info).Length;
			var limit = (long)args.IntOr("max_bytes", 1 << 20);
			if (size > limit)
				throw McpToolError.Failf("{0} is {1} bytes, over max_bytes ({2}). Raise max_bytes to read it.", target, size, limit);
			byte[] data;
			try
			{
				data = File.ReadAllBytes(target);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				throw McpToolError.Failf("{0}", failure.Message);
			}
			var output = McpAppMap();
			output["path"] = target;
			output["size"] = data.Length;
			if (args.Str("encoding") == "base64")
			{
				output["encoding"] = "base64";
				output["content"] = Convert.ToBase64String(data);
				return output;
			}
			var head = data[..Math.Min(data.Length, 4096)];
			var valid = true;
			try
			{
				_ = new UTF8Encoding(false, true).GetString(head);
			}
			catch (ArgumentException)
			{
				valid = false;
			}
			if (head.Any(value => value < 9) || (!valid && data.Length <= 4096))
				throw McpToolError.Failf("{0} is a binary file. Read it with encoding: \"base64\", or look at an image with app_view_image.", target);
			output["content"] = Encoding.UTF8.GetString(data);
			return output;
		});
		registry.Unlocked("fs_write_file", args =>
		{
			var target = McpAppAbsolute(args.Str("path"), "path");
			var data = args.Str("encoding") == "base64" ? McpAppBase64(args.Str("content")) : Encoding.UTF8.GetBytes(args.Str("content"));
			McpAppWriteFile(target, data);
			var output = McpAppMap();
			output["path"] = target;
			output["size"] = data.Length;
			return output;
		});
		McpAppUnlockedAsync(registry, "fs_search_text", async args =>
		{
			var target = McpAppAbsolute(args.Str("path"), "path");
			var limit = args.IntOr("limit", 40);
			List<TextMatch> matches;
			try
			{
				matches = await ScriptSearch.TextAsync(Storage, target, args.Str("query"), args.Strings("extensions").ToList(), limit).ConfigureAwait(true);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				throw McpToolError.Failf("Could not search {0}: {1}", target, failure.Message);
			}
			var lines = new List<object?>();
			foreach (var match in matches)
			{
				var line = McpAppMap();
				line["file"] = match.Path;
				line["line"] = match.Line;
				line["text"] = match.Text;
				lines.Add(line);
			}
			var output = McpAppMap();
			output["path"] = target;
			output["query"] = args.Str("query");
			output["matches"] = matches.Count;
			output["limit_reached"] = matches.Count >= limit;
			output["lines"] = lines;
			return output;
		});
		registry.Unlocked("fs_make_directory", args =>
		{
			var target = McpAppAbsolute(args.Str("path"), "path");
			try
			{
				Directory.CreateDirectory(target);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
			{
				throw McpToolError.Failf("Could not create {0}: {1}", target, failure.Message);
			}
			var output = McpAppMap();
			output["path"] = target;
			return output;
		});
		(string From, string To, long Size) Pair(McpArgs args)
		{
			var from = McpAppAbsolute(args.Str("from"), "from");
			var to = McpAppAbsolute(args.Str("to"), "to");
			var info = McpAppStat(from);
			if (info is DirectoryInfo)
				throw McpToolError.Failf("{0} is a directory", from);
			try
			{
				var folder = Path.GetDirectoryName(to);
				if (!string.IsNullOrEmpty(folder))
					Directory.CreateDirectory(folder);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
			{
				throw McpToolError.Failf("{0}", failure.Message);
			}
			return (from, to, ((FileInfo)info).Length);
		}
		registry.Unlocked("fs_copy_file", args =>
		{
			var (from, to, size) = Pair(args);
			if (File.Exists(to) && McpAppSameFile(from, to))
				throw McpToolError.Failf("{0} and {1} are the same file", from, to);
			try
			{
				McpAppCopyFile(from, to);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				throw McpToolError.Failf("Could not copy {0} to {1}: {2}", from, to, failure.Message);
			}
			var output = McpAppMap();
			output["path"] = to;
			output["size"] = size;
			return output;
		});
		registry.Unlocked("fs_move_file", args =>
		{
			var (from, to, size) = Pair(args);
			if ((File.Exists(to) || Directory.Exists(to)) && !McpAppSameFile(from, to) && (Directory.Exists(to) || !args.Bool("overwrite")))
				throw McpToolError.Failf("Could not move {0} to {1}: {1} already exists. Pass overwrite: true to replace it.", from, to);
			try
			{
				File.Move(from, to, true);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				try
				{
					McpAppCopyFile(from, to);
					File.Delete(from);
				}
				catch (Exception second) when (second is IOException or UnauthorizedAccessException)
				{
					throw McpToolError.Failf("Could not move {0} to {1}: {2}", from, to, second.Message);
				}
			}
			var output = McpAppMap();
			output["path"] = McpAppSlash(to);
			output["size"] = size;
			return output;
		});
		registry.Unlocked("fs_delete_file", args =>
		{
			var target = McpAppAbsolute(args.Str("path"), "path");
			var info = McpAppStat(target);
			if (info is DirectoryInfo)
				throw McpToolError.Failf("Could not delete {0}: it is a directory", target);
			var length = ((FileInfo)info).Length;
			try
			{
				File.Delete(target);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				throw McpToolError.Failf("Could not delete {0}: {1}", target, failure.Message);
			}
			var output = McpAppMap();
			output["deleted"] = McpAppSlash(target);
			output["size"] = length;
			return output;
		});
	}

	/// <summary>Registers the tools that look things up for scripts.</summary>
	private void McpAppRegisterScriptTools(McpRegistry registry)
	{
		McpAppUnlockedAsync(registry, "script_reference", async args =>
		{
			if (_mcpAppDefinitions is null)
			{
				try
				{
					_mcpAppDefinitions = ScriptReference.Parse(await Host.FetchAsync(ReferenceApi).ConfigureAwait(true));
				}
				catch (Exception failure) when (failure is InvalidOperationException or System.Text.Json.JsonException or IOException or TaskCanceledException or System.Net.Http.HttpRequestException)
				{
					throw McpToolError.Failf("api.gscript.dev could not be reached.");
				}
			}
			var scope = args.Str("scope");
			var found = ScriptReference.Search(_mcpAppDefinitions, args.Str("query")).Where(function => scope == "" || function.Scope == scope).ToList();
			var list = new List<object?>();
			foreach (var function in found.Take(args.IntOr("limit", 10)))
			{
				var entry = new Dictionary<string, object?>
				{
					["name"] = function.Name,
					["params"] = function.Params,
					["returns"] = function.Returns,
					["scope"] = function.Scope,
					["description"] = function.Description,
					["example"] = function.Example,
				};
				list.Add(entry);
			}
			var output = McpAppMap();
			output["source"] = "api.gscript.dev";
			output["matches"] = found.Count;
			output["functions"] = list;
			return output;
		});
		McpAppUnlockedAsync(registry, "script_examples_search", async args =>
		{
			List<string> folders;
			if (args.Str("folder") != "")
				folders = [McpAppAbsolute(args.Str("folder"), "folder")];
			else
				folders = [.. ScriptFolders];
			if (folders.Count == 0)
				throw McpToolError.Failf("No reference folders are set. Pass folder, or add some in the GScript Reference dialog under \"My folders\".");
			var limit = args.IntOr("limit", 20);
			var lines = new List<object?>();
			var failed = new List<(string Folder, string Error)>();
			foreach (var folder in folders)
			{
				List<TextMatch> matches;
				try
				{
					matches = await ScriptSearch.WordsAsync(Storage, folder, args.Str("query").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), [], limit - lines.Count).ConfigureAwait(true);
				}
				catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
				{
					failed.Add((folder, failure.Message));
					continue;
				}
				foreach (var match in matches)
				{
					var text = match.Text.Trim();
					var runes = text.EnumerateRunes().Take(300);
					var line = McpAppMap();
					line["path"] = match.Path;
					line["line"] = match.Line;
					line["text"] = string.Concat(runes.Select(rune => rune.ToString()));
					lines.Add(line);
				}
				if (lines.Count >= limit)
					break;
			}
			if (failed.Count == folders.Count)
				throw McpToolError.Failf("The folders could not be searched: {0}.", string.Join("; ", failed.Select(entry => string.Format(CultureInfo.InvariantCulture, "{0} ({1})", entry.Folder, entry.Error))));
			var note = lines.Count == 0 ? "No line holds every word. Try fewer words." : "Unverified examples. Read around a hit with fs_read_file.";
			var output = McpAppMap();
			output["searched"] = folders;
			output["matches"] = lines.Count;
			output["lines"] = lines;
			output["note"] = note;
			if (failed.Count > 0)
				output["not_searched"] = failed.Select(entry => (object?)new SortedDictionary<string, string>(StringComparer.Ordinal) { ["folder"] = entry.Folder, ["error"] = entry.Error }).ToList();
			return output;
		});
	}
}
