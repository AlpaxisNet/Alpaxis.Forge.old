using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

/// <summary>The collision types of a level and the connected places a 2x2 player can stand.</summary>
public sealed class McpWalk
{
	/// <summary>Reads the collision types of a level and finds the places a player can stand.</summary>
	/// <param name="ed">The level.</param>
	public McpWalk(LevelDocument ed)
	{
		Width = ed.Level.Width;
		Height = ed.Level.Height;
		Types = new int[Width * Height];
		Region = new int[Width * Height];
		for (var y = 0; y < Height; y++)
		{
			for (var x = 0; x < Width; x++)
				Types[y * Width + x] = ed.TileTypeAt(x * 16 + 8, y * 16 + 8);
		}
		bool Free(int x, int y) => !Blocked(x, y) && !Blocked(x + 1, y) && !Blocked(x, y + 1) && !Blocked(x + 1, y + 1);
		var count = 0;
		for (var start = 0; start < Width * Height; start++)
		{
			if (Region[start] != 0 || !Free(start % Width, start / Width))
				continue;
			count++;
			Region[start] = count;
			var queue = new Stack<int>();
			queue.Push(start);
			while (queue.Count > 0)
			{
				var at = queue.Pop();
				int x = at % Width, y = at / Width;
				foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
				{
					if (Free(nx, ny) && Region[ny * Width + nx] == 0)
					{
						Region[ny * Width + nx] = count;
						queue.Push(ny * Width + nx);
					}
				}
			}
		}
	}

	/// <summary>The width in tiles.</summary>
	public int Width { get; }

	/// <summary>The height in tiles.</summary>
	public int Height { get; }

	/// <summary>The collision type of each tile.</summary>
	public int[] Types { get; }

	/// <summary>The number of the connected place of each tile, or 0.</summary>
	public int[] Region { get; }

	/// <summary>Whether a tile blocks walking.</summary>
	/// <param name="x">The column.</param>
	/// <param name="y">The row.</param>
	public bool Blocked(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height || Types[y * Width + x] == 22 || Types[y * Width + x] == 20;

	/// <summary>The connected place a tile belongs to, or 0.</summary>
	/// <param name="x">The column.</param>
	/// <param name="y">The row.</param>
	public int At(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height ? 0 : Region[y * Width + x];

	/// <summary>The places from which a player reaches a rectangle of tiles.</summary>
	/// <param name="x">The left edge.</param>
	/// <param name="y">The top edge.</param>
	/// <param name="width">The width.</param>
	/// <param name="height">The height.</param>
	public HashSet<int> Touching(double x, double y, int width, int height)
	{
		var found = new HashSet<int>();
		for (var by = (int)Math.Floor(y) - 1; by <= (int)Math.Ceiling(y + height) - 1; by++)
		{
			for (var bx = (int)Math.Floor(x) - 1; bx <= (int)Math.Ceiling(x + width) - 1; bx++)
			{
				if (At(bx, by) is var id && id != 0)
					found.Add(id);
			}
		}
		return found;
	}
}

public sealed partial class ForgeEditor
{
	private const int McpMaxProblems = 60;

	private static readonly Regex McpPlayerAxis = new("^player[xy]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	private static string McpLevelStem(string name)
	{
		name = name.Trim().ToLowerInvariant();
		foreach (var ext in new[] { ".nw", ".graal", ".zelda" })
		{
			if (name.EndsWith(ext, StringComparison.Ordinal))
				return name[..^ext.Length];
		}
		return name;
	}

	/// <summary>Finds the open level a link names, either a tab or a member of an open gmap.</summary>
	private (Doc? Doc, int Ox, int Oy, string Member) McpOpenTarget(string name)
	{
		var baseName = McpLevelStem(name);
		var docs = McpLevels();
		foreach (var d in docs)
		{
			if (d.Level!.GMap is null && McpLevelStem(McpLevelDocName(d)) == baseName)
				return (d, 0, 0, "");
		}
		foreach (var d in docs)
		{
			foreach (var m in d.Level!.Members)
			{
				if (McpLevelStem(m.Name) == baseName)
					return (d, m.X * LevelDocument.MemberSize, m.Y * LevelDocument.MemberSize, m.Name);
			}
		}
		return (null, 0, 0, "");
	}

	private async Task<bool> McpFileKnown(LevelDocument ed, string name)
	{
		if (McpEntryPath(ed) is { Length: > 0 } path && await Storage.ExistsAsync(GoPath.Join(GoPath.Dir(path), name)).ConfigureAwait(true))
			return true;
		return Assets.TryFindWorkspaceFile(name, out _);
	}

	private static string McpPlural(int n) => n == 1 ? "" : "s";

	private static string McpObjectKey(LevelObject o) => string.Join("\u0001", o.X.ToString("R", CultureInfo.InvariantCulture), o.Y.ToString("R", CultureInfo.InvariantCulture), (int)o.Type, o.LayerIndex, o.NextLevel, o.Width, o.Height, o.NextX, o.NextY, o.NextLayer, o.ItemName, o.SignIndex, o.BaddyType, string.Join("\u0002", o.Verses), o.Image, o.Code, o.Text);

	private async Task<SortedDictionary<string, object?>> McpCheckLevel(McpLevelTarget t)
	{
		var ed = t.Ed;
		var lvl = ed.Level;
		var size = LevelDocument.MemberSize;
		int width = lvl.Width, height = lvl.Height;
		var gmap = ed.GMap is not null;
		var name = McpLevelDocName(t.Doc);
		var problems = new List<(string Severity, JsonObject Item)>();
		(string, double, double) Where(double x, double y)
		{
			if (!gmap)
				return (name, x, y);
			var cx = Math.Max(0, Math.Min((int)Math.Floor(x / size), width / size - 1));
			var cy = Math.Max(0, Math.Min((int)Math.Floor(y / size), height / size - 1));
			var inside = name;
			var i = ed.Members.FindIndex(m => m.X == cx && m.Y == cy);
			if (i >= 0)
				inside = ed.Members[i].Name;
			return (inside, x - cx * size, y - cy * size);
		}
		void Report(string severity, string kind, double x, double y, string problem, string fix)
		{
			var (inside, lx, ly) = Where(x, y);
			problems.Add((severity, new JsonObject { ["severity"] = severity, ["kind"] = kind, ["level"] = inside, ["x"] = lx, ["y"] = ly, ["problem"] = problem, ["fix"] = fix }));
		}
		var limit = 4096;
		if (ed.Tileset is not null)
			limit = ed.TileColumns() * (ed.Tileset.Height / 16);
		int unset = 0, outside = 0, firstUnset = -1, firstOutside = -1, outsideTile = 0;
		for (var index = 0; index < lvl.Layers.Count; index++)
		{
			var tiles = lvl.Layers[index].Tiles;
			for (var i = 0; i < tiles.Length; i++)
			{
				var tile = tiles[i];
				if (tile < 0 && index == 0)
				{
					unset++;
					if (firstUnset < 0)
						firstUnset = i;
				}
				else if (tile >= limit)
				{
					outside++;
					if (firstOutside < 0)
						(firstOutside, outsideTile) = (i, tile);
				}
			}
		}
		if (unset > 0)
			Report("warning", "tiles", firstUnset % width, firstUnset / width, N(unset) + " tiles on layer 0 were never set; they are drawn and saved as tile 0.", "Fill them with level_fill_rect (grass is tile 4031) or paint what belongs there.");
		if (outside > 0)
			Report("error", "tiles", firstOutside % width, firstOutside / width, N(outside) + " tiles use an index that is not in the tileset image " + ed.TilesetName + " (first: " + N(outsideTile) + "); they draw as nothing.", "Repaint them with tiles that exist (level_view_tileset shows the tileset).");
		foreach (var m in ed.Members)
		{
			if (m.Level is null)
				Report("error", "gmap", m.X * size, m.Y * size, "Member level " + m.Name + " is not loaded: its file was not found, so this part of the map is empty and will not be saved.", "Put the level file next to the .gmap and reopen it, or rebuild the gmap with gmap_from_levels.");
		}
		McpObjectIds(lvl);
		var walk = new McpWalk(ed);
		var signs = lvl.Objects.Count(o => o.Type == LevelObjectKind.Sign);
		var links = 0;
		var seen = new Dictionary<string, string>();
		foreach (var o in lvl.Objects)
		{
			var key = McpObjectKey(o);
			if (seen.TryGetValue(key, out var first))
				Report("warning", "duplicate", o.X, o.Y, "Two identical " + McpTypeName(o.Type) + " objects are on this tile.", "Delete one with level_delete_objects (ids " + first + " and " + o.Id + ").");
			seen[key] = o.Id;
			if (o.X < 0 || o.Y < 0 || o.X >= width || o.Y >= height)
				Report("error", McpTypeName(o.Type), o.X, o.Y, "This " + McpTypeName(o.Type) + " is outside the level.", "Move it inside with level_update_object or delete it.");
			switch (o.Type)
			{
				case LevelObjectKind.Npc:
					if (o.Image != "" && !Assets.ImageExists("images/" + o.Image) && !await McpFileKnown(ed, o.Image).ConfigureAwait(true))
						Report("error", "npc", o.X, o.Y, "NPC image \"" + o.Image + "\" is not bundled with Forge and not in the workspace folder, so the NPC will be invisible.", "Use an image that exists (app_list_bundled_files, workspace_find_files) or copy the file into the world folder (fs_copy_file) and rescan with workspace_set_directory.");
					if (o.Image == "" && o.Code.Trim() == "")
						Report("warning", "npc", o.X, o.Y, "This NPC has no image and no script, so it does nothing.", "Give it a script or image with level_update_object, or delete it.");
					var errors = ScriptLinter.Lint(o.Code).Where(p => !p.Warning).ToList();
					if (errors.Count > 0)
						Report("error", "script", o.X, o.Y, "The NPC's script has " + N(errors.Count) + " syntax error" + McpPlural(errors.Count) + ": line " + N(errors[0].Line) + ": " + errors[0].Message + ".", "Fix the script (level_get_object id " + o.Id + ", then level_update_object) and run script_check on it.");
					break;
				case LevelObjectKind.Chest:
					if (signs > 0 && o.SignIndex >= signs)
						Report("warning", "chest", o.X, o.Y, "This chest shows sign " + N(o.SignIndex) + ", but the level has only " + N(signs) + " sign" + McpPlural(signs) + " (numbered from 0).", "Set sign_index to an existing sign with level_update_object.");
					break;
				case LevelObjectKind.Sign:
					if (o.Text.Trim() == "")
						Report("warning", "sign", o.X, o.Y, "This sign has no text.", "Give it text with level_update_object or delete it.");
					break;
				case LevelObjectKind.Link:
					links++;
					await McpCheckLevelLink(t.Doc, walk, o, Where, Report).ConfigureAwait(true);
					break;
			}
		}
		var order = new Dictionary<string, int> { ["error"] = 0, ["warning"] = 1, ["info"] = 2 };
		var sorted = problems.OrderBy(p => order[p.Severity]).ToList();
		var errorCount = sorted.Count(p => p.Severity == "error");
		var warningCount = sorted.Count(p => p.Severity == "warning");
		var result = Map(("level", name), ("kind", gmap ? "gmap" : "level"), ("checked", Map(("tiles", width * height * lvl.Layers.Count), ("objects", lvl.Objects.Count), ("links", links))), ("errors", errorCount), ("warnings", warningCount), ("saved", !ed.Dirty && McpEntryPath(ed) != ""), ("problems", sorted.Take(McpMaxProblems).Select(p => (object?)p.Item).ToList()));
		if (sorted.Count > McpMaxProblems)
			result["more_problems"] = sorted.Count - McpMaxProblems;
		if (errorCount == 0 && warningCount == 0)
			result["verdict"] = "No problems found. Check how it looks with level_screenshot, and walk the important routes in play mode.";
		else if (errorCount == 0)
			result["verdict"] = "No errors, " + N(warningCount) + " warning" + McpPlural(warningCount) + ". Read each warning and fix it unless it is what you intend.";
		else
			result["verdict"] = N(errorCount) + " error" + McpPlural(errorCount) + " and " + N(warningCount) + " warning" + McpPlural(warningCount) + ". Fix the errors, then run level_check again.";
		return result;
	}

	private async Task McpCheckLevelLink(Doc doc, McpWalk walk, LevelObject o, Func<double, double, (string, double, double)> where, Action<string, string, double, double, string, string> report)
	{
		var ed = doc.Level!;
		var size = LevelDocument.MemberSize;
		var gmap = ed.GMap is not null;
		int w = Math.Max(o.Width, 1), h = Math.Max(o.Height, 1);
		var target = o.NextLevel.Trim();
		void Fail(string severity, string problem, string fix) => report(severity, "link", o.X, o.Y, problem, fix);
		if (o.X + w > ed.Level.Width || o.Y + h > ed.Level.Height)
			Fail("error", "This link reaches past the edge of the level.", "Shrink or move it with level_update_object.");
		if (gmap && ((int)Math.Floor(o.X / size) != (int)Math.Floor((o.X + (w - 1)) / size) || (int)Math.Floor(o.Y / size) != (int)Math.Floor((o.Y + (h - 1)) / size)))
			Fail("warning", "This link lies across the border between two member levels; it is saved into the level its top-left tile is in and reaches outside that level there.", "Keep a link inside one 64x64 level.");
		if (walk.Touching(o.X, o.Y, w, h).Count == 0)
			Fail("error", "This link to " + Default(target, "(nothing)") + " can never be touched: there is no free 2x2 space for the player on or beside it (it lies inside blocking tiles).", "Move it onto walkable ground, e.g. the row in front of the door (level_get_walkability shows where that is).");
		if (target == "")
		{
			Fail("error", "This link has no target level.", "Set target_level with level_update_object or delete the link.");
			return;
		}
		var isMap = target.EndsWith(".gmap", StringComparison.OrdinalIgnoreCase);
		if (isMap)
			Fail("error", "This link targets the gmap file \"" + target + "\". The game warps to levels, not gmaps.", "Target the member level the player should arrive in, with coordinates inside that level (0-63).");
		if (target.IndexOfAny([' ', '\t']) >= 0)
			Fail("warning", "The target level name \"" + target + "\" contains a space, which link lines in level files cannot carry reliably.", "Rename the level file without spaces.");
		var (destination, ox, oy, member) = McpOpenTarget(target);
		var next = new double[2];
		var placed = true;
		var values = new[] { o.NextX, o.NextY };
		for (var i = 0; i < 2; i++)
		{
			var axis = i == 0 ? "target_x" : "target_y";
			var trimmed = values[i].Trim();
			var number = IsNumber(trimmed);
			next[i] = number ? GoNumber.ParseFloat(trimmed) : 0;
			var inside = number && next[i] >= -1 && next[i] <= size - 1;
			placed = placed && inside;
			if (McpPlayerAxis.IsMatch(trimmed))
			{
				continue;
			}
			if (!number)
			{
				Fail("error", axis + " is \"" + values[i] + "\", which is not a number, \"playerx\" or \"playery\".", "Set " + axis + " with level_update_object.");
			}
			else if (!inside)
			{
				var hint = gmap || member != "" ? " Targets into a gmap are given inside the member level, not in world coordinates." : "";
				Fail("error", axis + " is " + values[i] + ", outside a level (0-63)." + hint, "Set " + axis + " to a position inside " + target + ".");
			}
		}
		if (destination is null)
		{
			if (!isMap && !await McpFileKnown(ed, target).ConfigureAwait(true))
				Fail("error", "The target level \"" + target + "\" does not exist: it is not open, not next to this level's file and not in the workspace folder.", "Create and save that level, or correct target_level.");
			else
				Fail("info", "The target level \"" + target + "\" is not open, so the arrival point could not be checked.", "Open it with level_open and run level_check again.");
			return;
		}
		if (!placed)
			return;
		var dst = destination.Level!;
		var dwalk = destination != doc ? new McpWalk(dst) : walk;
		double ax = ox + next[0] + 0.5, ay = oy + next[1] + 1;
		var blocked = false;
		for (var ty = (int)Math.Floor(ay); ty <= (int)Math.Ceiling(ay + 2) - 1; ty++)
		{
			for (var tx = (int)Math.Floor(ax); tx <= (int)Math.Ceiling(ax + 2) - 1; tx++)
				blocked = blocked || dwalk.Blocked(tx, ty);
		}
		var arrive = Default(member, McpLevelDocName(destination));
		if (blocked)
		{
			Fail("error", "The player arrives in " + arrive + " inside something solid: position " + o.NextX + "," + o.NextY + " puts its 2x2 body on tiles " + G(ax - ox) + "," + G(ay - oy) + ", which are blocked.", "Pick a free 2x2 block next to the door there (level_get_walkability on " + arrive + "); for a block whose top-left tile is (c, r) the target is (c - 0.5, r - 1).");
			return;
		}
		var here = new List<string> { McpLevelStem(McpLevelDocName(doc).EndsWith(".gmap", StringComparison.Ordinal) ? McpLevelDocName(doc)[..^5] : McpLevelDocName(doc)) };
		foreach (var m in ed.Members)
			here.Add(McpLevelStem(m.Name));
		var exits = new List<LevelObject>();
		foreach (var other in dst.Level.Objects)
		{
			var inLevel = member == "" || (other.X >= ox && other.X < ox + size && other.Y >= oy && other.Y < oy + size);
			if (other.Type == LevelObjectKind.Link && inLevel && (destination != doc || !ReferenceEquals(other, o)))
				exits.Add(other);
		}
		var touching = exits.FindIndex(e => ax < e.X + Math.Max(e.Width, 1) + 0.01 && ax + 2 > e.X - 0.01 && ay < e.Y + Math.Max(e.Height, 1) + 0.01 && ay + 2 > e.Y - 0.01);
		if (touching >= 0)
			Fail("warning", "The player arrives in " + arrive + " touching the link at " + G(exits[touching].X - ox) + "," + G(exits[touching].Y - oy) + " there, and may be warped straight on.", "Move the target a tile or two away from that link, further into the level.");
		if (destination == doc)
			return;
		var back = exits.Where(e => here.Contains(McpLevelStem(e.NextLevel))).ToList();
		if (back.Count == 0)
		{
			var (from, _, _) = where(o.X, o.Y);
			Fail("warning", "Nothing in " + arrive + " leads back here: a player who takes this link cannot return.", "Add a link in " + arrive + " that targets " + from + ".");
			return;
		}
		var region = 0;
		foreach (var round in new Func<double, double>[] { v => Math.Floor(v + 0.5), Math.Floor, Math.Ceiling })
		{
			if (region == 0)
				region = dwalk.At((int)round(ax), (int)round(ay));
		}
		if (!back.Any(e => dwalk.Touching(e.X, e.Y, Math.Max(e.Width, 1), Math.Max(e.Height, 1)).Contains(region)))
			Fail("error", "After arriving in " + arrive + " the player cannot walk to the link that leads back: walls or furniture are in the way.", "Clear a path at least 2 tiles wide between the arrival point and that link (level_get_walkability on " + arrive + "), or move one of them.");
	}

	private void RegisterCheckTools(McpRegistry r)
	{
		r.Tool("level_check", async (args, _) => await McpCheckLevel(McpResolve(args.Str("level"))).ConfigureAwait(true));
		r.Tool("script_check", args =>
		{
			var problems = new List<object?>();
			foreach (var p in ScriptLinter.Lint(args.Str("code")))
				problems.Add(Map(("line", p.Line), ("column", p.Column), ("severity", p.Warning ? "warning" : "error"), ("message", p.Message)));
			return Map(("problems", problems));
		});
		r.Tool("script_format", args =>
		{
			var code = args.Str("code");
			if (args.Bool("strip_comments"))
				code = ScriptFormatter.StripComments(code);
			if (args.Bool("strip_blank_lines"))
				code = ScriptFormatter.StripBlankLines(code);
			if (args.BoolOr("beautify", true))
				code = ScriptFormatter.Beautify(code, Default(args.Str("indent"), "2"));
			return code;
		});
	}
}
