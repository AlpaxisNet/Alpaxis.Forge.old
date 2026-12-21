using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Text;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

/// <summary>An NPC template from a library or a folder.</summary>
/// <param name="Name">The name.</param>
/// <param name="Path">The file it came from, or empty.</param>
/// <param name="Image">The image.</param>
/// <param name="Description">What the comment line of the script says.</param>
/// <param name="Code">The script.</param>
public sealed record McpNpc(string Name, string Path, string Image, string Description, string Code);

public sealed partial class ForgeEditor
{
	private static readonly Regex McpNpcComments = new(@"//#COMMENTS (.*)", RegexOptions.CultureInvariant);
	private static readonly Regex McpHasTiledef = new("addtiledef", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	private static readonly Dictionary<LevelObjectKind, string[]> McpObjectFields = new()
	{
		[LevelObjectKind.Npc] = ["image", "script"],
		[LevelObjectKind.Link] = ["width", "height", "target_level", "target_x", "target_y", "target_layer"],
		[LevelObjectKind.Sign] = ["text"],
		[LevelObjectKind.Chest] = ["item", "sign_index"],
		[LevelObjectKind.Baddy] = ["baddy_type", "verses"],
	};

	private int _mcpObjectSerial;

	private void McpObjectIds(Level lv)
	{
		var seen = new HashSet<string>();
		foreach (var o in lv.Objects)
		{
			if (o.Id == "" || seen.Contains(o.Id))
			{
				_mcpObjectSerial++;
				o.Id = "obj_" + N(_mcpObjectSerial);
			}
			seen.Add(o.Id);
		}
	}

	private static SortedDictionary<string, object?> McpDescribeObject(McpLevelTarget t, LevelObject o, bool script)
	{
		var result = Map(("id", o.Id), ("type", McpTypeName(o.Type)), ("x", o.X - t.Ox), ("y", o.Y - t.Oy));
		switch (o.Type)
		{
			case LevelObjectKind.Npc:
				result["image"] = o.Image;
				if (script)
				{
					result["script"] = o.Code;
					break;
				}
				var lines = 0;
				var preview = "";
				if (o.Code != "")
					lines = o.Code.Count(ch => ch == '\n') + 1;
				foreach (var line in o.Code.Split('\n'))
				{
					if (line.Trim() != "")
					{
						preview = line;
						break;
					}
				}
				result["script_lines"] = lines;
				result["script_preview"] = preview;
				break;
			case LevelObjectKind.Link:
				result["width"] = Math.Max(1, o.Width);
				result["height"] = Math.Max(1, o.Height);
				result["target_level"] = o.NextLevel;
				result["target_x"] = Default(o.NextX, "0");
				result["target_y"] = Default(o.NextY, "0");
				if (o.NextLayer != 0)
					result["target_layer"] = o.NextLayer;
				break;
			case LevelObjectKind.Sign:
				result["text"] = o.Text;
				break;
			case LevelObjectKind.Chest:
				result["item"] = Default(o.ItemName, "greenrupee");
				result["sign_index"] = o.SignIndex;
				break;
			case LevelObjectKind.Baddy:
				result["baddy_type"] = o.BaddyType;
				result["verses"] = o.Verses.ToList();
				break;
		}
		if (o.LayerIndex != 0)
			result["layer"] = o.LayerIndex;
		return result;
	}

	private int McpFindObject(McpLevelTarget t, string id)
	{
		McpObjectIds(t.Ed.Level);
		var i = t.Ed.Level.Objects.FindIndex(o => o.Id == id);
		if (i < 0)
			throw McpToolError.Failf("No object with id \"{0}\" in {1}. Call level_list_objects for the ids.", id, t.Name);
		var o = t.Ed.Level.Objects[i];
		if (t.Member >= 0 && !t.Holds(o))
		{
			var home = "";
			foreach (var m in t.Ed.Members)
			{
				if ((int)o.X / 64 == m.X && (int)o.Y / 64 == m.Y)
					home = "; it is in " + m.Name;
			}
			throw McpToolError.Failf("Object \"{0}\" is not in {1}{2}. Pass that level, or the gmap, as level.", id, t.Label, home);
		}
		return i;
	}

	private static void McpCheckPosition(McpLevelTarget t, double x, double y)
	{
		if (x < 0 || y < 0 || x >= t.W || y >= t.H)
			throw McpToolError.Failf("Position {0},{1} is outside {2}, which is {3}x{4} tiles.", GoNumber.FormatPlain(x), GoNumber.FormatPlain(y), t.Label, t.W, t.H);
	}

	private static bool McpLegacy(McpLevelTarget t) => t.Ed.Level.SourceFormat is "graal" or "zelda";

	private SortedDictionary<string, object?> McpAddObject(McpLevelTarget t, LevelObject o)
	{
		McpCheckPosition(t, o.X, o.Y);
		if ((o.LayerIndex != 0 || o.NextLayer != 0) && McpLegacy(t))
			throw McpToolError.Failf("{0} is a .{1} level, which cannot store an object's layer. Leave layer at 0, or use a .nw level.", t.Label, t.Ed.Level.SourceFormat);
		if (t.Ed.Level.SourceFormat == "zelda" && o.Type is LevelObjectKind.Npc or LevelObjectKind.Chest)
			throw new McpToolError(".zelda levels cannot hold NPCs or chests. Use a .nw level.");
		McpObjectIds(t.Ed.Level);
		t.Ed.Snapshot();
		o.X += t.Ox;
		o.Y += t.Oy;
		t.Ed.Level.AddObject(o);
		McpObjectIds(t.Ed.Level);
		McpCommit(t, true);
		return McpDescribeObject(t, t.Ed.Level.Objects[^1], false);
	}

	private static void McpCheckLink(McpArgs args)
	{
		if (args.Has("target_level"))
		{
			var target = args.Str("target_level");
			if (target.Trim() == "")
				throw new McpToolError("target_level is empty.");
			if (target.EndsWith(".gmap", StringComparison.OrdinalIgnoreCase))
				throw McpToolError.Failf("A link targets a level, not a gmap: name the member level of {0} to arrive in, with coordinates inside that level (0-63).", target);
		}
		foreach (var (key, word) in new[] { ("target_x", "playerx"), ("target_y", "playery") })
		{
			var value = args.Str(key).Trim();
			if (!args.Has(key) || string.Equals(value, word, StringComparison.OrdinalIgnoreCase))
				continue;
			if (!IsNumber(value))
				throw McpToolError.Failf("{0} must be a number or \"{1}\", got \"{2}\".", key, word, value);
			var n = GoNumber.ParseFloat(value);
			if (n < -1 || n > 63)
				throw McpToolError.Failf("{0} is {1}, outside a level (0-63). A target inside a gmap is given in the member level's own coordinates.", key, value);
		}
	}

	private static void McpCheckChest(string item)
	{
		if (!ChestItems.Contains(item))
			throw McpToolError.Failf("Unknown chest item \"{0}\". Items: {1}.", item, string.Join(", ", ChestItems));
	}

	private static string McpScript(string code) => code.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');

	private static string[] McpVerses(McpArgs args)
	{
		var verses = args.Strings("verses");
		if (verses.Count > 3)
			throw McpToolError.Failf("A baddy has three verses (attacking, hurt, hurting the player); got {0}.", verses.Count);
		var result = new string[3] { "", "", "" };
		for (var i = 0; i < verses.Count; i++)
			result[i] = verses[i];
		return result;
	}

	private static McpNpc? McpParseNpc(string file, string text)
	{
		if (!text.StartsWith("NPC", StringComparison.Ordinal))
			return null;
		var (image, code) = ParseNpcFile(text);
		var description = "";
		if (McpNpcComments.Match(code) is { Success: true } m)
			description = m.Groups[1].Value.Trim();
		return new McpNpc(Stem(GoPath.Base(file)), "", image, description, code);
	}

	private List<McpNpc> McpNpcLibrary()
	{
		var list = new List<McpNpc>();
		foreach (var file in Assets.ListFiles("objects"))
		{
			if (Assets.Read(file) is { } data && string.Equals(GoPath.Ext(file), ".npc", StringComparison.OrdinalIgnoreCase) && McpParseNpc(file, Encoding.UTF8.GetString(data)) is { } npc)
				list.Add(npc);
		}
		if (!list.Any(n => string.Equals(n.Name, "character", StringComparison.OrdinalIgnoreCase)))
			list.Add(new McpNpc("Character", "", "", "A character that looks like a player (showcharacter), named Bob: change the nick, head, body and colours in its script", CharacterScript.Text));
		return list;
	}

	private async Task<List<McpNpc>> McpNpcFolder(string folder)
	{
		folder = Absolute(folder, "folder");
		if (!await Storage.IsFolderAsync(folder).ConfigureAwait(true))
			throw McpToolError.Failf("Could not read {0}: open {0}: no such file or directory", folder);
		var list = new List<McpNpc>();
		foreach (var name in await Storage.ListAsync(folder).ConfigureAwait(true))
		{
			var path = GoPath.Join(folder, name);
			if (!string.Equals(GoPath.Ext(name), ".npc", StringComparison.OrdinalIgnoreCase) || await Storage.IsFolderAsync(path).ConfigureAwait(true))
				continue;
			if (await Storage.ReadAsync(path).ConfigureAwait(true) is { } data && McpParseNpc(path, Encoding.UTF8.GetString(data)) is { } npc)
				list.Add(npc with { Path = Slash(path) });
		}
		return list;
	}

	private async Task<McpNpc> McpNpcTemplate(string name)
	{
		if (IsAbsolute(name))
		{
			var data = await Storage.ReadAsync(name).ConfigureAwait(true) ?? throw McpToolError.Failf("No such .npc file: {0}", name);
			return McpParseNpc(name, Encoding.UTF8.GetString(data)) ?? throw McpToolError.Failf("{0} is not a .npc file: it does not start with NPC001.", GoPath.Base(name));
		}
		var names = new List<string>();
		foreach (var npc in McpNpcLibrary())
		{
			if (string.Equals(npc.Name, name, StringComparison.OrdinalIgnoreCase))
				return npc;
			names.Add(npc.Name);
		}
		throw McpToolError.Failf("No NPC template \"{0}\". Templates: {1}.", name, string.Join(", ", names));
	}

	private void RegisterObjectTools(McpRegistry r)
	{
		r.Tool("level_list_objects", args =>
		{
			var t = McpResolve(args.Str("level"));
			McpObjectIds(t.Ed.Level);
			var objects = new List<object?>();
			foreach (var o in t.Ed.Level.Objects)
			{
				if (t.Holds(o) && (!args.Has("type") || McpTypeName(o.Type) == args.Str("type")))
					objects.Add(McpDescribeObject(t, o, args.Bool("include_scripts")));
			}
			return Map(("level", t.Label), ("count", objects.Count), ("objects", objects));
		});
		r.Tool("level_get_object", args =>
		{
			var t = McpResolve(args.Str("level"));
			var i = McpFindObject(t, args.Str("id"));
			return McpDescribeObject(t, t.Ed.Level.Objects[i], true);
		});
		void Add(string name, Func<McpArgs, Task<LevelObject>> build)
		{
			r.Tool(name, async (args, _) =>
			{
				var t = McpUse(args.Str("level"));
				var o = await build(args).ConfigureAwait(true);
				o.X = args.Num("x");
				o.Y = args.Num("y");
				o.LayerIndex = args.Int("layer");
				if (o.Type == LevelObjectKind.Link)
					McpCheckRegion(t, (int)o.X, (int)o.Y, o.Width, o.Height);
				var added = McpAddObject(t, o);
				if (o.Type == LevelObjectKind.Npc && McpHasTiledef.IsMatch(o.Code))
				{
					foreach (var (key, value) in McpApplyTiledefs(t))
						added[key] = value;
				}
				return added;
			});
		}
		Add("level_add_npc", async args =>
		{
			var baseNpc = new McpNpc("", "", "", "", "");
			if (args.Str("template") is { Length: > 0 } template)
				baseNpc = await McpNpcTemplate(template).ConfigureAwait(true);
			var o = new LevelObject { Type = LevelObjectKind.Npc, Image = baseNpc.Image, Code = baseNpc.Code };
			if (args.Has("image"))
				o.Image = args.Str("image");
			if (args.Has("script"))
				o.Code = args.Str("script");
			o.Code = McpScript(o.Code);
			return o;
		});
		Add("level_add_link", args =>
		{
			string Text(string key) => Default(args.Str(key), "30");
			McpCheckLink(args);
			return Task.FromResult(new LevelObject { Type = LevelObjectKind.Link, NextLevel = args.Str("target_level"), Width = args.IntOr("width", 2), Height = args.IntOr("height", 1), NextX = Text("target_x"), NextY = Text("target_y"), NextLayer = args.Int("target_layer") });
		});
		Add("level_add_sign", args =>
		{
			if (args.Str("text").Trim() == "")
				throw new McpToolError("The sign text is empty.");
			return Task.FromResult(new LevelObject { Type = LevelObjectKind.Sign, Text = args.Str("text").Replace("\r\n", "\n", StringComparison.Ordinal) });
		});
		Add("level_add_chest", args =>
		{
			var item = Default(args.Str("item"), "greenrupee");
			McpCheckChest(item);
			return Task.FromResult(new LevelObject { Type = LevelObjectKind.Chest, ItemName = item, SignIndex = args.Int("sign_index") });
		});
		Add("level_add_baddy", args => Task.FromResult(new LevelObject { Type = LevelObjectKind.Baddy, BaddyType = args.Int("baddy_type"), Verses = McpVerses(args) }));
		r.Tool("level_update_object", args =>
		{
			var t = McpUse(args.Str("level"));
			var i = McpFindObject(t, args.Str("id"));
			var o = t.Ed.Level.Objects[i];
			var allowed = McpObjectFields[o.Type].Append("layer").ToList();
			if ((args.Int("layer") != 0 || args.Int("target_layer") != 0) && McpLegacy(t))
				throw McpToolError.Failf("{0} is a .{1} level, which cannot store an object's layer.", t.Label, t.Ed.Level.SourceFormat);
			var given = new List<string>();
			var wrong = new List<string>();
			foreach (var (key, _) in args.Json)
			{
				if (key is "level" or "id" or "x" or "y")
					continue;
				given.Add(key);
				if (!allowed.Contains(key))
					wrong.Add(key);
			}
			if (wrong.Count > 0)
			{
				wrong.Sort(StringComparer.Ordinal);
				throw McpToolError.Failf("A {0} has no {1}. Its fields are: x, y, {2}.", McpTypeName(o.Type), string.Join(", ", wrong), string.Join(", ", allowed));
			}
			if (args.Has("item"))
				McpCheckChest(args.Str("item"));
			if (given.Count == 0 && !args.Has("x") && !args.Has("y"))
				throw McpToolError.Failf("Nothing to change: give x, y or one of this {0}'s fields ({1}).", McpTypeName(o.Type), string.Join(", ", allowed));
			if (o.Type == LevelObjectKind.Link)
				McpCheckLink(args);
			if (args.Has("text") && args.Str("text").Trim() == "")
				throw new McpToolError("The sign text is empty; delete the sign with level_delete_objects instead.");
			var verses = McpVerses(args);
			var x = args.NumOr("x", o.X - t.Ox);
			var y = args.NumOr("y", o.Y - t.Oy);
			McpCheckPosition(t, x, y);
			t.Ed.Snapshot();
			var before = o.Code;
			o.X = t.Ox + x;
			o.Y = t.Oy + y;
			if (args.Has("image"))
				o.Image = args.Str("image");
			if (args.Has("target_level"))
				o.NextLevel = args.Str("target_level");
			if (args.Has("target_x"))
				o.NextX = args.Str("target_x");
			if (args.Has("target_y"))
				o.NextY = args.Str("target_y");
			if (args.Has("item"))
				o.ItemName = args.Str("item");
			if (args.Has("script"))
				o.Code = McpScript(args.Str("script"));
			if (args.Has("text"))
				o.Text = args.Str("text").Replace("\r\n", "\n", StringComparison.Ordinal);
			if (args.Has("verses"))
				o.Verses = verses;
			o.Width = args.IntOr("width", o.Width);
			o.Height = args.IntOr("height", o.Height);
			o.SignIndex = args.IntOr("sign_index", o.SignIndex);
			o.BaddyType = args.IntOr("baddy_type", o.BaddyType);
			o.LayerIndex = args.IntOr("layer", o.LayerIndex);
			o.NextLayer = args.IntOr("target_layer", o.NextLayer);
			t.Ed.Level.Objects[i] = o;
			McpCommit(t, true);
			var described = McpDescribeObject(t, o, false);
			if (o.Type == LevelObjectKind.Npc && (McpHasTiledef.IsMatch(o.Code) || McpHasTiledef.IsMatch(before)))
			{
				foreach (var (key, value) in McpApplyTiledefs(t))
					described[key] = value;
			}
			return described;
		});
		r.Tool("level_delete_objects", args =>
		{
			var t = McpUse(args.Str("level"));
			var region = args.Has("x") || args.Has("y") || args.Has("width") || args.Has("height");
			if (!args.Has("ids") && !args.Has("type") && !region)
				throw new McpToolError("Give ids, a type, or a region (x, y, width, height). To delete everything in a level, pass the region covering it.");
			int x = args.Int("x"), y = args.Int("y"), w = args.Int("width"), h = args.Int("height");
			if (region)
			{
				if (!args.Has("x") || !args.Has("y") || !args.Has("width") || !args.Has("height"))
					throw new McpToolError("A region needs x, y, width and height.");
				McpCheckRegion(t, x, y, w, h);
			}
			var ids = args.Strings("ids");
			McpObjectIds(t.Ed.Level);
			foreach (var id in ids)
				McpFindObject(t, id);
			bool Doomed(LevelObject o) => t.Holds(o) && (!args.Has("ids") || ids.Contains(o.Id)) && (!args.Has("type") || McpTypeName(o.Type) == args.Str("type")) && (!region || (o.X >= t.Ox + x && o.X < t.Ox + x + w && o.Y >= t.Oy + y && o.Y < t.Oy + y + h));
			var types = new SortedDictionary<string, object?>(StringComparer.Ordinal);
			var count = 0;
			var tiledefs = false;
			foreach (var o in t.Ed.Level.Objects)
			{
				if (!Doomed(o))
					continue;
				var key = McpTypeName(o.Type);
				types[key] = (types.TryGetValue(key, out var seen) ? (int)seen! : 0) + 1;
				count++;
				tiledefs = tiledefs || (o.Type == LevelObjectKind.Npc && McpHasTiledef.IsMatch(o.Code));
			}
			if (count == 0)
				return Map(("level", t.Label), ("deleted", 0));
			t.Ed.Snapshot();
			t.Ed.Level.Objects = [.. t.Ed.Level.Objects.Where(o => !Doomed(o))];
			McpCommit(t, true);
			var result = Map(("level", t.Label), ("deleted", count), ("types", types));
			if (tiledefs)
			{
				foreach (var (key, value) in McpApplyTiledefs(t))
					result[key] = value;
			}
			return result;
		});
		r.Tool("npc_library_list", async (args, _) =>
		{
			var list = McpNpcLibrary();
			if (args.Str("folder") is { Length: > 0 } folder)
				list = await McpNpcFolder(folder).ConfigureAwait(true);
			var output = new List<object?>();
			foreach (var npc in list)
			{
				var item = Map(("name", npc.Name), ("image", npc.Image), ("description", npc.Description));
				if (npc.Path != "")
					item["path"] = npc.Path;
				if (args.BoolOr("include_scripts", true))
					item["script"] = npc.Code;
				output.Add(item);
			}
			return output;
		});
		r.Tool("level_export_npc", async (args, _) =>
		{
			var t = McpResolve(args.Str("level"));
			var i = McpFindObject(t, args.Str("id"));
			var o = t.Ed.Level.Objects[i];
			if (o.Type != LevelObjectKind.Npc)
				throw McpToolError.Failf("Object {0} is a {1}, not an NPC.", o.Id, McpTypeName(o.Type));
			var target = Absolute(args.Str("path"), "path");
			if (!string.Equals(GoPath.Ext(target), ".npc", StringComparison.OrdinalIgnoreCase))
				throw McpToolError.Failf("path must end in .npc, got \"{0}\".", GoPath.Base(target));
			var text = "NPC001\n";
			var lines = 0;
			if (o.Image != "")
				text += "IMAGE " + o.Image + "\n";
			text += "SCRIPTINGLANGUAGE GScript\n\nSERVERCODE\n";
			if (o.Code != "")
			{
				text += o.Code + "\n";
				lines = o.Code.Count(ch => ch == '\n') + 1;
			}
			await WriteFileAsync(Storage, target, Encoding.UTF8.GetBytes(text + "SERVERCODEEND\n")).ConfigureAwait(true);
			return Map(("saved", Slash(target)), ("image", o.Image), ("script_lines", lines));
		});
	}
}
