using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const double McpPlayStep = 0.05;

	/// <summary>A level, or one member of a map, that a play call is about.</summary>
	/// <param name="Doc">The tab.</param>
	/// <param name="Level">The level document of the tab.</param>
	/// <param name="Index">The position among the open levels.</param>
	/// <param name="Member">The member of the map, or -1 for the whole level.</param>
	/// <param name="Ox">The left edge in tiles.</param>
	/// <param name="Oy">The top edge in tiles.</param>
	/// <param name="Width">The width in tiles.</param>
	/// <param name="Height">The height in tiles.</param>
	private sealed record McpPlayTarget(Doc Doc, LevelDocument Level, int Index, int Member, int Ox, int Oy, int Width, int Height)
	{
		/// <summary>The name the tools show for the target.</summary>
		public string Label => Member >= 0 ? string.Format(CultureInfo.InvariantCulture, "{0} (in {1})", Level.Members[Member].Name, McpAppDocName(Doc)) : McpAppDocName(Doc);
	}

	/// <summary>The centre in pixels of the box the player collides with.</summary>
	private (double X, double Y) McpPlayBody() => (PlayX, PlayY + 7);

	/// <summary>Rounds to two decimals.</summary>
	private static double McpPlayRound2(double value) => Math.Round(value * 100, MidpointRounding.AwayFromZero) / 100;

	/// <summary>The name of a tile type, or normal.</summary>
	private static string McpPlayTypeName(int kind) => LevelDocument.TileTypeNames.TryGetValue(kind, out var name) && name != "" ? name : "normal";

	/// <summary>Whether play mode is running in a level.</summary>
	private bool McpPlaying() => PlayMode && PlayingLevel is not null;

	/// <summary>Finds the open level a play call names, or the active one, and makes it the shown tab.</summary>
	private McpPlayTarget McpPlayUse(string reference)
	{
		var docs = Docs.Where(doc => doc.Kind == DocKind.Level && doc.Level is not null).ToList();
		if (docs.Count == 0)
			throw McpToolError.Failf("No level is open. Create one with level_new or gmap_new, or open one with level_open.");
		McpPlayTarget Target(int index, int member)
		{
			var level = docs[index].Level!;
			if (member < 0)
				return new McpPlayTarget(docs[index], level, index, -1, 0, 0, level.Level.Width, level.Level.Height);
			var cell = level.Members[member];
			return new McpPlayTarget(docs[index], level, index, member, cell.X * LevelDocument.MemberSize, cell.Y * LevelDocument.MemberSize, LevelDocument.MemberSize, LevelDocument.MemberSize);
		}
		McpPlayTarget? Find(Func<Doc, bool> match)
		{
			var found = docs.FindIndex(doc => match(doc));
			return found >= 0 ? Target(found, -1) : null;
		}
		static string Stem(string name) => name[..(name.Length - Path.GetExtension(name).Length)];
		McpPlayTarget? target;
		if (reference == "")
			target = Find(doc => Active >= 0 && Active < Docs.Count && Docs[Active] == doc) ?? Target(docs.Count - 1, -1);
		else if (int.TryParse(reference, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number >= 0 && number < docs.Count)
			target = Target(number, -1);
		else
			target = Find(doc => string.Equals(McpAppDocName(doc), reference, StringComparison.OrdinalIgnoreCase))
				?? Find(doc => Path.IsPathRooted(doc.Level!.Path) && string.Equals(Path.GetFullPath(doc.Level.Path), Path.GetFullPath(reference), StringComparison.OrdinalIgnoreCase));
		if (target is null)
		{
			for (var i = 0; i < docs.Count && target is null; i++)
			{
				var members = docs[i].Level!.Members;
				var member = members.FindIndex(cell => string.Equals(cell.Name, reference, StringComparison.OrdinalIgnoreCase) || string.Equals(Stem(cell.Name), reference, StringComparison.OrdinalIgnoreCase));
				if (member >= 0)
					target = Target(i, member);
			}
			target ??= Find(doc => string.Equals(Stem(McpAppDocName(doc)), reference, StringComparison.OrdinalIgnoreCase));
		}
		if (target is null)
			throw McpToolError.Failf("No open level matches \"{0}\". Open levels: {1}.", reference, string.Join(", ", docs.Select((doc, index) => index.ToString(CultureInfo.InvariantCulture) + ": " + McpAppDocName(doc))));
		var position = Docs.IndexOf(target.Doc);
		if (Active != position)
		{
			if (PlayMode && PlayingLevel != target.Level)
				throw McpToolError.Failf("Play mode is running in {0}. Stop it with play_stop before working on {1}.", PlayingLevel?.Name ?? "", McpAppDocName(target.Doc));
			Active = position;
			SelectedObject = -1;
			SelectedObjects.Clear();
			Selection = default;
		}
		return target;
	}

	/// <summary>Describes the player and what is around.</summary>
	private SortedDictionary<string, object?> McpPlayState()
	{
		var level = PlayingLevel!;
		var (cx, cy) = McpPlayBody();
		var name = level.Name;
		foreach (var doc in Docs)
		{
			if (doc.Level == level)
				name = McpAppDocName(doc);
		}
		var state = McpAppMap();
		state["playing"] = true;
		state["level"] = name;
		var body = McpAppMap();
		body["x"] = McpPlayRound2(cx / 16 - 1);
		body["y"] = McpPlayRound2(cy / 16 - 1);
		body["width"] = 2;
		body["height"] = 2;
		state["body"] = body;
		var position = McpAppMap();
		position["x"] = McpPlayRound2((PlayX - 24) / 16);
		position["y"] = McpPlayRound2((PlayY - 25) / 16);
		state["position"] = position;
		state["facing"] = McpAniDirections[_playDir & 3];
		state["animation"] = _playGani.EndsWith(".gani", StringComparison.Ordinal) ? _playGani[..^5] : _playGani;
		state["standing_on"] = McpPlayTypeName(level.TileTypeAt(cx, cy));
		if (_playSignOpen)
		{
			var sign = McpAppMap();
			sign["showing"] = _playSignLines.Skip(_playSignPage).Take(Math.Max(0, Math.Min(_playSignPage + 3, _playSignLines.Count) - _playSignPage)).ToList();
			sign["page"] = _playSignPage / 3 + 1;
			sign["pages"] = (_playSignLines.Count + 2) / 3;
			sign["text"] = string.Join('\n', _playSignLines);
			sign["note"] = "The player cannot walk while this is open: play_move with action \"next\" turns the page or closes it.";
			state["sign"] = sign;
		}
		if (_playCarrying != "")
			state["carrying"] = _playCarrying;
		if (_playHidden)
			state["hidden_under"] = _playHiddenType;
		if (_playNoclip)
			state["noclip"] = true;
		if (Player.Nick != "" && _playNickTimer > 0)
			state["nick"] = Player.Nick;
		if (_playChatMsg != "" && _playChatTimer > 0)
			state["chat"] = _playChatMsg;
		if (!level.CanStandAt(cx, cy))
		{
			if (_playNoclip)
				state["inside_wall"] = "The body overlaps a blocking tile, which noclip allows. Walk to free ground before turning noclip off.";
			else
				state["stuck"] = "The body overlaps a blocking tile, so the player cannot move. Start where a 2x2 block of tiles is free (level_get_walkability).";
		}
		foreach (var member in level.Members)
		{
			if ((int)Math.Floor(cx / 16 / LevelDocument.MemberSize) == member.X && (int)Math.Floor(cy / 16 / LevelDocument.MemberSize) == member.Y)
			{
				var inside = McpAppMap();
				inside["name"] = member.Name;
				var local = McpAppMap();
				local["x"] = McpPlayRound2(cx / 16 - 1 - member.X * LevelDocument.MemberSize);
				local["y"] = McpPlayRound2(cy / 16 - 1 - member.Y * LevelDocument.MemberSize);
				inside["body"] = local;
				state["member"] = inside;
			}
		}
		return state;
	}

	/// <summary>Lists the blocking tiles directly ahead of the player in a direction.</summary>
	private List<object?> McpPlayObstacles(string direction)
	{
		var (cx, cy) = McpPlayBody();
		var (stepX, stepY) = direction switch
		{
			"up" => (0.0, -1.0),
			"down" => (0.0, 1.0),
			"left" => (-1.0, 0.0),
			"right" => (1.0, 0.0),
			_ => (0.0, 0.0),
		};
		var found = new List<object?>();
		var seen = new List<(int X, int Y)>();
		foreach (var side in new[] { -0.9, 0, 0.9 })
		{
			var x = cx + stepX * 19.2 + stepY * side * 16;
			var y = cy + stepY * 19.2 + stepX * side * 16;
			var tile = ((int)Math.Floor(x / 16), (int)Math.Floor(y / 16));
			var kind = PlayingLevel!.TileTypeAt(x, y);
			if ((kind == 22 || kind == 20) && !seen.Contains(tile))
			{
				seen.Add(tile);
				var entry = McpAppMap();
				entry["tile"] = new[] { tile.Item1, tile.Item2 };
				entry["type"] = McpPlayTypeName(kind);
				found.Add(entry);
			}
		}
		return found;
	}

	/// <summary>Lets the simulation run for a number of steps.</summary>
	private void McpPlaySettle(int steps)
	{
		for (var i = 0; i < steps; i++)
		{
			if (McpPlaying())
				UpdatePlay(PlayingLevel!, McpPlayStep);
		}
	}

	/// <summary>Holds a direction until the distance is covered, the player stops moving, a sign opens or a link is taken.</summary>
	private void McpPlayWalk(int direction, double tiles)
	{
		var startX = PlayX;
		var startY = PlayY;
		var level = PlayingLevel;
		void Key(bool down)
		{
			switch (direction)
			{
				case 0:
					_keyUp = down;
					break;
				case 1:
					_keyLeft = down;
					break;
				case 2:
					_keyDown = down;
					break;
				case 3:
					_keyRight = down;
					break;
			}
		}
		var still = 0;
		var limit = (int)Math.Ceiling(tiles * 16 / (192 * McpPlayStep)) * 4 + 8;
		for (var step = 0; step < limit && PlayingLevel == level && still < 4; step++)
		{
			var x = PlayX;
			var y = PlayY;
			var walked = Math.Abs(x - startX) + Math.Abs(y - startY);
			if (walked >= tiles * 16 - 0.5)
				break;
			bool Moved() => Math.Abs(PlayX - x) + Math.Abs(PlayY - y) >= 0.01;
			var dt = Math.Min(McpPlayStep, Math.Max(0.005, (tiles * 16 - walked) / 192));
			Key(true);
			UpdatePlay(level!, dt);
			while (!Moved() && dt > 0.004 && PlayingLevel == level && !_playSignOpen)
			{
				dt /= 2;
				UpdatePlay(level!, dt);
			}
			if (Moved())
				still = 0;
			else
				still++;
			if (_playSignOpen)
				break;
		}
		Key(false);
	}

	/// <summary>Performs a play action and says what happened.</summary>
	private string McpPlayAction(string action)
	{
		if (_playSignOpen && action != "next")
			return "nothing: a sign is open. Close it with action \"next\" first";
		if (action == "sword" && _playCarrying != "")
			return string.Format(CultureInfo.InvariantCulture, "nothing: the player is carrying a {0}, and the sword key would throw it. Use action \"throw\"", _playCarrying);
		switch (action)
		{
			case "sword":
				StartPlayAttack();
				McpPlaySettle(5);
				return "swung the sword";
			case "grab":
				TryPlayGrab();
				McpPlaySettle(4);
				return "grabbed";
			case "next":
				if (!_playSignOpen)
					return "no sign is open";
				AdvancePlaySign(false);
				return !_playSignOpen ? "closed the sign" : "turned the page";
			case "lift":
				if (_playCarrying != "")
					return "already carrying a " + _playCarrying;
				if (!ObjectPickup)
					return "picking things up is turned off in the level editor settings (app_update_settings, editor.objectPickup)";
				if (TryLiftPlayObject())
				{
					McpPlaySettle(5);
					return "lifted a " + _playCarrying;
				}
				return "nothing to lift: stand right in front of a bush, vase, stone or sign (a 2x2 tile object of the classic tileset) and face it";
			case "throw":
			{
				if (_playCarrying == "")
					return "nothing is being carried";
				var carried = _playCarrying;
				McpPlaySettle(5);
				ThrowPlayObject();
				return "threw the " + carried;
			}
		}
		var ok = TryPlayHide();
		if (_playHidden)
			return "hiding under the " + _playHiddenType;
		if (ok)
			return "came out of hiding";
		return "nothing to hide under: carry a bush or a stone first";
	}

	/// <summary>Registers the play mode tools.</summary>
	private void McpPlayRegisterTools(McpRegistry registry)
	{
		registry.Tool("play_start", args =>
		{
			if (PlayMode)
				TogglePlay();
			var target = McpPlayUse(args.Str("level"));
			var x = args.NumOr("x", target.Width / 2.0);
			var y = args.NumOr("y", target.Height / 2.0);
			if (x + 2 > target.Width || y + 2 > target.Height)
				throw McpToolError.Failf("Start position {0},{1} leaves no room for the player's 2x2 body inside {2}.", McpAppNumber(x), McpAppNumber(y), target.Label);
			TogglePlay();
			if (!McpPlaying())
				throw McpToolError.Failf("Play mode could not be started in {0}.", target.Label);
			PlayX = (target.Ox + x + 1) * 16;
			PlayY = (target.Oy + y + 1) * 16 - 7;
			for (var i = 0; i < target.Level.Level.Objects.Count; i++)
			{
				var item = target.Level.Level.Objects[i];
				if (item.Type == LevelObjectKind.Link && PlayX + 13 > item.X * 16 && PlayX - 13 < (item.X + Math.Max(1, item.Width)) * 16 && PlayY + 20 > item.Y * 16 && PlayY - 6 < (item.Y + Math.Max(1, item.Height)) * 16)
					_playLinkActive.Add(i);
			}
			return McpPlayState();
		});
		registry.Tool("play_move", args =>
		{
			if (!McpPlaying())
				throw McpToolError.Failf("Play mode is not running. Start it with play_start.");
			var before = McpPlayState();
			var direction = args.Str("direction");
			var tiles = args.NumOr("tiles", 1);
			var action = args.Str("action");
			if (args.Has("noclip"))
				_playNoclip = args.Bool("noclip");
			var reading = _playSignOpen;
			var note = "";
			var startX = PlayX;
			var startY = PlayY;
			var startLevel = PlayingLevel;
			if (direction != "" && reading)
				note = "A sign is open, so the player did not walk. Turn its pages and close it with action \"next\" first.";
			else if (direction != "")
				McpPlayWalk(Array.IndexOf(McpAniDirections, direction), tiles);
			var jumped = PlayingLevel != startLevel || (direction != "" && (Math.Abs(PlayX - startX) + Math.Abs(PlayY - startY)) / 16 > tiles + 3);
			var acted = "";
			if (action != "" && McpPlaying())
				acted = McpPlayAction(action);
			if (args.Has("say") && McpPlaying())
			{
				_playChatText = args.Str("say");
				SubmitPlayChat();
			}
			_keyLeft = false;
			_keyRight = false;
			_keyUp = false;
			_keyDown = false;
			if (!McpPlaying())
			{
				var ended = McpAppMap();
				ended["playing"] = false;
				ended["note"] = "Play mode ended.";
				return ended;
			}
			var after = McpPlayState();
			if (acted != "")
				after["action"] = acted;
			if (note != "")
				after["note"] = note;
			if (jumped)
			{
				after["warped_from"] = before["level"];
				if (before.TryGetValue("member", out var member) && member is SortedDictionary<string, object?> inside)
					after["warped_from"] = inside["name"];
				return after;
			}
			var dx = (PlayX - startX) / 16;
			var dy = (PlayY - startY) / 16;
			var moved = McpAppMap();
			moved["x"] = McpPlayRound2(dx);
			moved["y"] = McpPlayRound2(dy);
			after["moved"] = moved;
			if (direction != "" && !reading && _playSignOpen)
			{
				after["note"] = "The player touched a sign (or an NPC that says something) and is reading it.";
			}
			else if (direction != "" && !reading && tiles > 0 && Math.Abs(dx) + Math.Abs(dy) < tiles - 0.3)
			{
				var blocked = McpPlayObstacles(direction);
				after["blocked"] = true;
				after["blocked_by"] = blocked;
				if (blocked.Count == 0 && !after.ContainsKey("stuck") && !after.ContainsKey("note"))
					after["note"] = "No blocking tile is directly ahead; an NPC or the level edge may be stopping the player.";
			}
			return after;
		});
		registry.Tool("play_get_state", _ =>
		{
			if (!McpPlaying())
			{
				var stopped = McpAppMap();
				stopped["playing"] = false;
				return stopped;
			}
			return McpPlayState();
		});
		registry.Tool("play_stop", _ =>
		{
			if (PlayMode)
			{
				var found = Docs.FindIndex(doc => doc.Level is not null && doc.Level == PlayingLevel);
				if (found >= 0)
					Active = found;
				TogglePlay();
			}
			var output = McpAppMap();
			output["playing"] = false;
			return output;
		});
	}
}
