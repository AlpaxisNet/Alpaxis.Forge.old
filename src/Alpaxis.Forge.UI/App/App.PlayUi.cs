using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Engine.Level;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;
using LevelObject = Alpaxis.Forge.Levels.LevelObject;
using SignText = Alpaxis.Forge.Levels.SignText;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const RegexOptions PlayRegex = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;

	private static readonly Regex TouchFunc = new(@"onPlayerTouchsMe\s*\(\s*\)\s*\{([\s\S]*?)\}", PlayRegex);
	private static readonly Regex TouchIf = new(@"playertouchsme\s*\)?\s*\{?([\s\S]*?)(?:\}|\z)", PlayRegex);
	private static readonly Regex Say2 = new(@"say2\s*(?:\(\s*)?(?:""([\s\S]*?)""|'([\s\S]*?)'|([^;\n)]+))", PlayRegex);
	private static readonly Regex SayIndex = new(@"\bsay\s*(?:\(\s*)?(\d+)\s*\)?\s*;", PlayRegex);
	private static readonly Regex PlayerCode = new(@"#(K\([^)]*\)|[#12358Lacgmn])", RegexOptions.CultureInvariant);
	private static readonly Regex SetLetters = new(@"\bsetletters\s*\(?\s*""?([^;""()]+)", PlayRegex);
	private static readonly Regex EnterBlock = new(@"(?:playerenters|\bcreated|onPlayerEnters\s*\(\s*\)|onCreated\s*\(\s*\))[^{;]*(?:\{[^}]*?)?\bsetletters\b[^;}]*", PlayRegex);

	private static readonly PlayPattern[] PlayPatterns =
	[
		new("bush", [2, 130, 3, 131], [1301, 1429, 1302, 1430]),
		new("bush", [3332, 3460, 3333, 3461], [1301, 1429, 1302, 1430]),
		new("vase", [1308, 1436, 1309, 1437], [1850, 1978, 1851, 1979]),
		new("stone", [258, 386, 259, 387], [2362, 2490, 2363, 2491]),
		new("blackstone", [3742, 3870, 3743, 3871], [2362, 2490, 2363, 2491]),
		new("sign", [16, 144, 17, 145], [2106, 2234, 2107, 2235]),
	];

	private static readonly double[][] Facings = [[0, -1], [-1, 0], [0, 1], [1, 0]];

	private string _playCarrying = "";
	private bool _playHidden;
	private string _playHiddenType = "";
	private List<string> _playSignLines = [];
	private int _playSignPage;
	private bool _playSignOpen;
	private int _playSignTop;
	private PixelImage? _playLetters;
	private string _playLettersFile = "letters.png";
	private List<PlayLiftRecord> _playLifts = [];
	private bool _playLinkLoading;

	/// <summary>A pattern of four tiles that can be lifted and what replaces it.</summary>
	private sealed record PlayPattern(string Type, int[] Pattern, int[] Replacement);

	/// <summary>An object lifted off the level, to be put back after a while.</summary>
	private sealed record PlayLiftRecord(int Layer, int X, int Y, int[] Tiles, int[] Replacement, DateTime At);

	private void OpenPlayChat()
	{
		if (_playChatOpen || !PlayMode)
			return;
		_playChatOpen = true;
		_playChatText = "";
		_playChatIdx = -1;
		_keyLeft = _keyRight = _keyUp = _keyDown = false;
	}

	private void ClosePlayChat()
	{
		_playChatOpen = false;
		_playChatText = "";
		_playChatIdx = -1;
		_keyLeft = _keyRight = _keyUp = _keyDown = false;
	}

	private void SubmitPlayChat()
	{
		var message = _playChatText.Trim();
		ClosePlayChat();
		if (message == "")
			return;
		if (_playChatHistory.Count == 0 || _playChatHistory[0] != message)
		{
			_playChatHistory.Insert(0, message);
			if (_playChatHistory.Count > 30)
				_playChatHistory.RemoveRange(30, _playChatHistory.Count - 30);
		}
		_scriptWorld?.Chatted(message);
		var lower = message.ToLowerInvariant();
		if (lower.StartsWith("setnick ", StringComparison.Ordinal))
		{
			var nick = message["setnick ".Length..].Trim();
			nick = Regex.Replace(nick, @"\(.*\)", "").Trim();
			var runes = nick.EnumerateRunes().ToList();
			if (runes.Count > 30)
				nick = string.Concat(runes.Take(30).Select(rune => rune.ToString()));
			Player.Nick = nick;
			_playNickTimer = 4;
			return;
		}
		if (lower == "showname")
		{
			_playNickTimer = 4;
			return;
		}
		_playChatMsg = message;
		_playChatTimer = 5;
	}

	private static string NpcTouchBody(string code)
	{
		var function = TouchFunc.Match(code);
		if (function.Success)
			return function.Groups[1].Value;
		var condition = TouchIf.Match(code);
		return condition.Success ? condition.Groups[1].Value : "";
	}

	private static (string Text, bool Found) NpcTouchText(LevelDocument level, LevelObject item)
	{
		var body = NpcTouchBody(item.Code);
		if (body == "")
			return ("", false);
		var say = Say2.Match(body);
		if (say.Success)
		{
			var text = say.Groups[1].Value;
			if (text == "")
				text = say.Groups[2].Value;
			if (text == "")
				text = say.Groups[3].Value;
			text = text.Trim();
			text = Regex.Replace(text, "#b", "\n", RegexOptions.IgnoreCase);
			if (text != "")
				return (text, true);
		}
		var indexed = SayIndex.Match(body);
		if (indexed.Success)
		{
			var index = 0;
			foreach (var digit in indexed.Groups[1].Value)
				index = index * 10 + (digit - '0');
			var count = 0;
			foreach (var sign in level.Level.Objects)
			{
				if (sign.Type != LevelObjectKind.Sign)
					continue;
				if (count == index)
					return (sign.Text, true);
				count++;
			}
		}
		return ("", false);
	}

	private bool OpenPlaySign(string text)
	{
		text = ExpandPlayerCodes(text.Replace("\r", "", StringComparison.Ordinal));
		text = text.Replace("#b", "\n", StringComparison.Ordinal).TrimEnd(' ', '\t', '\r', '\n');
		if (text == "")
			return false;
		_playSignLines = [.. text.Split('\n')];
		_playSignPage = 0;
		_playSignOpen = true;
		_playMoveWasDown = true;
		_playTouchTimer = 0.4;
		_playFreezeTimer = 0;
		_playAttackTimer = 0;
		return true;
	}

	/// <summary>Replaces the number sign codes of a sign text with the player's own words.</summary>
	private string ExpandPlayerCodes(string text)
	{
		var words = new Dictionary<string, string>
		{
			["#"] = "#",
			["1"] = Player.Sword,
			["2"] = Player.Shield,
			["3"] = Player.Head,
			["5"] = "",
			["8"] = Player.Body,
			["a"] = "",
			["c"] = _playChatMsg,
			["g"] = "",
			["m"] = _playGani.EndsWith(".gani", StringComparison.Ordinal) ? _playGani[..^5] : _playGani,
			["n"] = Player.Nick,
		};
		if (Active >= 0 && Active < Docs.Count)
			words["L"] = Docs[Active].Title;
		return PlayerCode.Replace(text, match =>
		{
			var code = match.Value;
			if (code[1] == 'K')
			{
				int.TryParse(code[3..^1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
				return ((char)(byte)number).ToString();
			}
			return words.GetValueOrDefault(code[1..], "");
		});
	}

	private void ApplyPlayLetters(string code)
	{
		var match = SetLetters.Match(code);
		if (match.Success && PlayImage(match.Groups[1].Value.Trim()) is { } image)
			_playLetters = image;
	}

	private void EnterPlayLetters(LevelDocument level)
	{
		foreach (var item in level.Level.Objects)
			if (item.Type == LevelObjectKind.Npc)
				ApplyPlayLetters(EnterBlock.Match(item.Code).Value);
	}

	private PixelImage? PlayImage(string name)
	{
		foreach (var path in new[] { "images/" + name, name })
			if (Assets.Image(path) is { } image)
				return image;
		return null;
	}

	private void AdvancePlaySign(bool up)
	{
		if (!_playSignOpen)
			return;
		if (up)
		{
			if (_playSignPage >= 3)
			{
				PlaySoundNamed("nextpage.wav", 1);
				_playSignPage -= 3;
			}
			return;
		}
		if (_playSignPage + 3 < _playSignLines.Count)
		{
			PlaySoundNamed("nextpage.wav", 1);
			_playSignPage += 3;
			return;
		}
		ClosePlaySign();
	}

	private void ClosePlaySign()
	{
		_playSignOpen = false;
		_playSignLines = [];
		_playSignPage = 0;
	}

	/// <summary>Reads the sign half a tile above the player's collision box when the player faces up and that point is blocked.</summary>
	private bool TouchPlaySign(LevelDocument level)
	{
		var x = PlayX;
		var y = PlayY - 17;
		if (_playSignOpen || _playDir != 0)
			return false;
		var sign = FindSignAt(level, x, y);
		var kind = level.TileTypeAt(x, y);
		if (sign is null || (kind != 22 && kind != 20 && ObjectInBox(level, x, y, x, y) < 0))
			return false;
		return OpenPlaySign(sign.Text);
	}

	private static LevelObject? FindSignAt(LevelDocument level, double x, double y)
	{
		foreach (var item in level.Level.Objects)
		{
			if (item.Type != LevelObjectKind.Sign)
				continue;
			var ox = item.X * 16;
			var oy = item.Y * 16;
			if (x >= ox && x <= ox + 32 && y >= oy && y <= oy + 16)
				return item;
		}
		return null;
	}

	private void TryPlayGrab()
	{
		if (!PlayMode || _playSignOpen)
			return;
		var level = PlayingLevel;
		if (level is null)
			return;
		if (PlaySolid(level, PlayTileX + GrabPoints[_playDir].X, PlayTileY + GrabPoints[_playDir].Y))
		{
			SetPlayGani(PGani(5, "grab.gani"));
			_playGrabbing = true;
			_playGrabDir = _playDir;
		}
	}

	private void StartPlayAttack()
	{
		if (_playCarrying != "")
		{
			ThrowPlayObject();
			return;
		}
		if (_playAttackTimer > 0 || _playFreezeTimer > 0 || _playHidden || _playLedge.Airborne || _scriptWorld is { Self.HalfHearts: <= 0 } or { Frozen: > 0 } or { Disarmed: true })
			return;
		_playActing = _playGrabbing = false;
		SetPlayGani(PGani(6, "sword.gani"));
		if (PlayGaniAnim()?.Frames.Exists(frame => frame.Sounds.Count > 0) != true)
			PlaySoundNamed("sword.wav", 1);
		_playAttackTimer = 0.45;
		_playFreezeTimer = 0.15;
		_playStrikes = 3;
		if (_scriptWorld is { } world)
			world.Swing(_playDir, world.Self.X, world.Self.Y);
		TrySlayBush();
	}

	private bool TouchPlayNpc(LevelDocument level)
	{
		if (_playSignOpen || _playTouchTimer > 0)
			return false;
		foreach (var (x, y) in OnlineWorld.TouchSpots[_playDir])
		{
			var index = ObjectInBox(level, (PlayTileX + x) * 16, (PlayTileY + y) * 16, (PlayTileX + x) * 16, (PlayTileY + y) * 16);
			if (index >= 0 && index != _playNpcLock && level.Level.Objects[index].Type == LevelObjectKind.Npc && TouchFunc.IsMatch(level.Level.Objects[index].Code) && SayPlayNpc(level, index))
				return true;
		}
		return false;
	}

	/// <summary>Runs the letters and dialogue of an NPC's touch event and reports whether a sign opened.</summary>
	private bool SayPlayNpc(LevelDocument level, int index)
	{
		ApplyPlayLetters(NpcTouchBody(level.Level.Objects[index].Code));
		var (text, found) = NpcTouchText(level, level.Level.Objects[index]);
		found = found && OpenPlaySign(text);
		if (found)
			_playNpcLock = index;
		return found;
	}

	/// <summary>The index of the first NPC or chest overlapping a box in level pixels, or -1.</summary>
	private int ObjectInBox(LevelDocument level, double px0, double py0, double px1, double py1)
	{
		for (var index = 0; index < level.Level.Objects.Count; index++)
		{
			var item = level.Level.Objects[index];
			if (item.Type != LevelObjectKind.Npc && item.Type != LevelObjectKind.Chest)
				continue;
			var placed = level.Placed(item);
			var ox = placed.X * 16;
			var oy = placed.Y * 16;
			if (placed.Type == LevelObjectKind.Chest)
			{
				if (px1 > ox && px0 < ox + 32 && py1 > oy && py0 < oy + 32)
					return index;
				continue;
			}
			var character = placed.Code.Contains("showcharacter", StringComparison.OrdinalIgnoreCase);
			if (placed.Image == "" && !character)
				continue;
			var shape = ParseNpcShape(placed.Code);
			if (shape.Kind == 2)
			{
				for (var ty = 0; ty < shape.Height; ty++)
				{
					for (var tx = 0; tx < shape.Width; tx++)
					{
						if (ty * shape.Width + tx >= shape.Tiles.Count || shape.Tiles[ty * shape.Width + tx] == 0)
							continue;
						var bx = ox + tx * 16;
						var by = oy + ty * 16;
						if (px1 > bx && px0 < bx + 16 && py1 > by && py0 < by + 16)
							return index;
					}
				}
				continue;
			}
			double boxX;
			double boxY;
			double boxW;
			double boxH;
			if (shape.Kind == 1)
			{
				(boxX, boxY, boxW, boxH) = (ox, oy, shape.Width, shape.Height);
			}
			else if (character)
			{
				(boxX, boxY, boxW, boxH) = (ox + 8, oy + 2, 32, 46);
			}
			else
			{
				var (w, h) = NpcSize(placed);
				(boxX, boxY, boxW, boxH) = (ox, oy, w, h);
			}
			if (px1 > boxX && px0 < boxX + boxW && py1 > boxY && py0 < boxY + boxH)
				return index;
		}
		return -1;
	}

	private List<(double X, double Y)> PlayActionPoints()
	{
		var facing = Facings[_playDir];
		var bx = PlayX + facing[0] * 22;
		var by = PlayY + facing[1] * 22;
		var sx = -facing[1] * 7;
		var sy = facing[0] * 7;
		return [(bx, by), (bx + sx, by + sy), (bx - sx, by - sy)];
	}

	private (PlayLiftRecord? Lift, string Type) FindPlayLift(double wx, double wy, bool bushesOnly)
	{
		var level = PlayingLevel;
		if (level is null)
			return (null, "");
		var tx = (int)(wx / 16);
		var ty = (int)(wy / 16);
		for (var layer = 0; layer < level.Level.Layers.Count; layer++)
		{
			for (var ox = 0; ox < 2; ox++)
			{
				for (var oy = 0; oy < 2; oy++)
				{
					var x = tx - ox;
					var y = ty - oy;
					if (x < 0 || y < 0 || x + 1 >= level.Level.Width || y + 1 >= level.Level.Height)
						continue;
					int[] tiles = [level.Level.GetTile(layer, x, y), level.Level.GetTile(layer, x, y + 1), level.Level.GetTile(layer, x + 1, y), level.Level.GetTile(layer, x + 1, y + 1)];
					foreach (var pattern in PlayPatterns)
					{
						if (bushesOnly && pattern.Type != "bush")
							continue;
						if (tiles.AsSpan().SequenceEqual(pattern.Pattern))
							return (new PlayLiftRecord(layer, x, y, tiles, pattern.Replacement, default), pattern.Type);
					}
				}
			}
		}
		return (null, "");
	}

	private void ApplyPlayLift(PlayLiftRecord lift, int[] tiles)
	{
		var level = PlayingLevel;
		if (level is null)
			return;
		for (var cell = 0; cell < 4; cell++)
			if (lift.Layer == 0)
				SetPlayTile(level, lift.X + cell / 2, lift.Y + cell % 2, tiles[cell]);
			else
				level.Level.SetTile(lift.Layer, lift.X + cell / 2, lift.Y + cell % 2, tiles[cell]);
		level.Touch();
	}

	private bool TryLiftPlayObject()
	{
		if (_playCarrying != "" || _playHidden || _playFreezeTimer > 0)
			return false;
		foreach (var (x, y) in PlayActionPoints())
		{
			var (found, type) = FindPlayLift(x, y, false);
			if (found is null)
				continue;
			var lift = found with { At = _playNow.AddSeconds(12) };
			ApplyPlayLift(lift, lift.Replacement);
			_playLifts.Add(lift);
			_playCarrying = type;
			_playFreezeTimer = 0.2;
			SetPlayGani("lift.gani");
			if (PlayGaniAnim()?.Frames.Exists(frame => frame.Sounds.Count > 0) != true)
				PlaySoundNamed("lift.wav", 1);
			return true;
		}
		return false;
	}

	private void TrySlayBush()
	{
		foreach (var (x, y) in PlayActionPoints())
		{
			var (found, _) = FindPlayLift(x, y, true);
			if (found is null)
				continue;
			var lift = found with { At = _playNow.AddSeconds(12) };
			ApplyPlayLift(lift, lift.Replacement);
			_playLifts.Add(lift);
			SpawnPlayLeaps(lift.X * 16 + 16, lift.Y * 16 + 16, "bush");
			PlaySoundNamed("crush.wav", 1);
			return;
		}
	}

	/// <summary>Follows the link a step ahead of the player's middle; a link at the edge of a level needs the player to face that edge.</summary>
	private void CheckPlayLinks(LevelDocument level)
	{
		if (_playWarpCooldown > 0 || _playLinkLoading)
			return;
		var x = PlayTileX + 1.5 + PlaySteps[_playDir].X;
		var y = PlayTileY + 2 + PlaySteps[_playDir].Y;
		var next = new HashSet<int>();
		for (var index = 0; index < level.Level.Objects.Count; index++)
		{
			var item = level.Level.Objects[index];
			if (item.Type != LevelObjectKind.Link || x < item.X || y < item.Y || x > item.X + Math.Max(1, item.Width) || y > item.Y + Math.Max(1, item.Height))
				continue;
			var (left, top) = (Math.Floor(item.X / Board.Size) * Board.Size, Math.Floor(item.Y / Board.Size) * Board.Size);
			if ((y - top <= 1 && _playDir != 0) || (x - left <= 1 && _playDir != 1) || (y - top >= Board.Size - 1 && _playDir != 2) || (x - left >= Board.Size - 1 && _playDir != 3))
				continue;
			next.Add(index);
			if (_playLinkActive.Contains(index))
				continue;
			TriggerPlayLink(item);
			return;
		}
		_playLinkActive = next;
	}

	private void TriggerPlayLink(LevelObject link)
	{
		var raw = link.NextLevel.Trim();
		if (raw == "")
			return;
		var baseName = raw;
		foreach (var extension in new[] { ".nw", ".graal", ".zelda" })
		{
			if (baseName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
			{
				baseName = baseName[..^extension.Length];
				break;
			}
		}
		string[] candidates = [raw, baseName + ".nw", baseName + ".graal", baseName + ".zelda"];
		LevelDocument? target = null;
		var targetIndex = -1;
		for (var index = 0; index < Docs.Count && target is null; index++)
		{
			var doc = Docs[index];
			if (doc.Level is null)
				continue;
			foreach (var name in new[] { doc.Title, doc.Level.Name, doc.Level.Title })
			{
				var trimmed = name.StartsWith('*') ? name[1..] : name;
				if (candidates.Any(candidate => string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase)))
				{
					target = doc.Level;
					targetIndex = index;
					break;
				}
			}
		}
		var member = default(PointI);
		for (var index = 0; index < Docs.Count; index++)
		{
			var doc = Docs[index];
			if (target is not null || doc.Level is null)
				continue;
			foreach (var cell in doc.Level.Members)
			{
				if (candidates.Any(candidate => string.Equals(cell.File(), candidate, StringComparison.OrdinalIgnoreCase)))
				{
					target = doc.Level;
					targetIndex = index;
					member = new PointI(cell.X * LevelDocument.MemberSize, cell.Y * LevelDocument.MemberSize);
					break;
				}
			}
		}
		if (target is not null)
		{
			ArriveAt(link, target, targetIndex, member);
			return;
		}
		_playLinkLoading = true;
		Fire(async () =>
		{
			try
			{
				var opened = await OpenLinkTargetAsync(candidates).ConfigureAwait(true);
				if (opened is not null)
					ArriveAt(link, opened, Docs.Count - 1, default);
			}
			finally
			{
				_playLinkLoading = false;
			}
		});
	}

	private async System.Threading.Tasks.Task<LevelDocument?> OpenLinkTargetAsync(string[] candidates)
	{
		foreach (var candidate in candidates)
		{
			var path = Assets.TryFindWorkspaceFile(candidate, out var found) ? found : "";
			var found2 = path != "";
			if (PlayingLevel is { } playing && System.IO.Path.IsPathRooted(playing.Path))
			{
				var beside = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(playing.Path) ?? "", candidate);
				if (await Storage.ExistsAsync(beside).ConfigureAwait(true))
				{
					path = beside;
					found2 = true;
				}
			}
			if (!found2)
				continue;
			try
			{
				if (await LevelDocument.OpenAsync(Assets, Art, Storage, path).ConfigureAwait(true) is { } level)
				{
					level.Zoom = _playZoom;
					OpenDocument(new Doc { Kind = DocKind.Level, Title = level.Title, Level = level });
					return level;
				}
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or LevelFormatException)
			{
			}
		}
		foreach (var candidate in candidates)
		{
			if (Assets.Read("levels/" + candidate) is not { } data)
				continue;
			try
			{
				var level = LevelDocument.Load(Assets, Art, data, candidate);
				level.Zoom = _playZoom;
				OpenDocument(new Doc { Kind = DocKind.Level, Title = level.Title, Level = level });
				return level;
			}
			catch (LevelFormatException)
			{
			}
			break;
		}
		return null;
	}

	private void ArriveAt(LevelObject link, LevelDocument target, int targetIndex, PointI member)
	{
		static double Arrive(string to, double current, int cell)
		{
			to = to.Trim();
			if (to.Equals("playerx", StringComparison.OrdinalIgnoreCase) || to.Equals("playery", StringComparison.OrdinalIgnoreCase))
				return current % (LevelDocument.MemberSize * 16) + cell * 16;
			double.TryParse(to, NumberStyles.Float, CultureInfo.InvariantCulture, out var value);
			return (value + cell) * 16;
		}
		var left = _scripts;
		var moved = target != PlayingLevel;
		if (moved)
		{
			RestorePlayLifts();
			StopPlayScripts();
		}
		Active = targetIndex;
		PlayingLevel = target;
		if (moved)
		{
			StartPlayScripts(target);
			if (left is not null)
				_scripts?.Carry(left);
			_playCarried = left is not null;
		}
		PlayX = Arrive(link.NextX, PlayX - 24, member.X) + 24;
		PlayY = Arrive(link.NextY, PlayY - 25, member.Y) + 25;
		PlayX = Math.Clamp(PlayX, 16, target.Level.Width * 16 - 16);
		PlayY = Math.Clamp(PlayY, 9, target.Level.Height * 16 - 23);
		(_playFromX, _playFromY) = (PlayX, PlayY);
		_playWarpCooldown = 0.5;
		_playLinkActive = [];
		_playSignOpen = false;
		_playSignLines = [];
		EnterPlayLetters(target);
	}

	private bool TryPlayHide()
	{
		if (_playHidden)
		{
			_playHidden = false;
			_playCarrying = _playHiddenType;
			_playHiddenType = "";
			SpawnPlayLeaps(PlayX, PlayY + 7, _playCarrying);
			PlaySoundNamed("crush.wav", 1);
			return true;
		}
		if (_playCarrying is "bush" or "stone" or "blackstone")
		{
			_playHidden = true;
			_playHiddenType = _playCarrying;
			_playCarrying = "";
			SpawnPlayLeaps(PlayX, PlayY + 7, _playHiddenType);
			PlaySoundNamed("crush.wav", 1);
			return true;
		}
		return false;
	}

	private void UpdatePlayLift(double dt)
	{
		for (var index = _playLifts.Count - 1; index >= 0; index--)
		{
			var lift = _playLifts[index];
			if (lift.At > _playNow)
				continue;
			ApplyPlayLift(lift, lift.Tiles);
			_playLifts.RemoveAt(index);
		}
		if (_playTouchTimer > 0)
		{
			_playTouchTimer -= dt;
			if (_playTouchTimer < 0)
				_playTouchTimer = 0;
		}
	}

	private void RestorePlayLifts()
	{
		for (var index = _playLifts.Count - 1; index >= 0; index--)
			ApplyPlayLift(_playLifts[index], _playLifts[index].Tiles);
		_playLifts = [];
	}

	/// <summary>Draws the sign panel and the chat bar over the window.</summary>
	private void DrawPlayOverlays(UiContext c, RectI window)
	{
		if (_playSignOpen)
			DrawPlaySignPanel(c, window);
		if (_playChatOpen)
			DrawPlayChatBar(c, window);
	}

	private void DrawPlaySignPanel(UiContext c, RectI window)
	{
		var letters = _playLetters;
		if (letters is null)
			return;
		var baseWidth = (double)c.Dp(384);
		var maxWidth = (double)(window.Dx - c.Dp(32));
		if (maxWidth < baseWidth)
			baseWidth = maxWidth;
		if (baseWidth < 32)
			return;
		var s = baseWidth / 384;
		var height = 144 * s;
		var x = window.Min.X + (window.Dx - baseWidth) / 2;
		var y = (double)Math.Max(window.Min.Y, Math.Min(_playSignTop, window.Max.Y - (int)height));
		var panel = RectI.From((int)x, (int)y, (int)(x + baseWidth), (int)(y + height));
		var info = Area("playSignPanel").Update(c.Frame, panel, PointerCursor.Pointer);
		if (info.Clicked)
		{
			AdvancePlaySign(false);
			if (!_playSignOpen)
				return;
		}
		int Px(double value) => (int)(x + value * s);
		int Py(double value) => (int)(y + value * s);
		Rgba Pixel(int column) => letters.At(column, 223);
		void Glyph(int index, double gx, double gy)
		{
			var source = RectI.From(index % 16 * 16, index / 16 * 32, index % 16 * 16 + 16, index / 16 * 32 + 32);
			c.DrawSubImage(letters, source, RectI.From(Px(gx), Py(gy), Px(gx + 16), Py(gy + 32)), true);
		}
		for (var column = 1; column < 23; column++)
		{
			Glyph(0x64, column * 16, 0);
			Glyph(0x65, column * 16, 112);
		}
		for (var row = 1; row <= 3; row++)
		{
			Glyph(0x66, 0, row * 32);
			Glyph(0x67, 368, row * 32);
		}
		Glyph(0x60, 0, 0);
		Glyph(0x61, 368, 0);
		Glyph(0x62, 0, 112);
		Glyph(0x63, 368, 112);
		var fill = Pixel(254);
		if (fill.A != 0)
			c.Fill(RectI.From(Px(16), Py(24), Px(368), Py(112)), fill);
		fill = Pixel(255);
		if (fill.A != 0)
			c.Fill(RectI.From(Px(24), Py(24), Px(360), Py(104)), fill);
		var shown = _playSignLines.Skip(_playSignPage).Take(Math.Min(3, _playSignLines.Count - _playSignPage)).ToList();
		for (var row = 0; row < shown.Count; row++)
		{
			var line = shown[row];
			var gx = 16.0;
			var gy = 16.0 + row * 32;
			void Draw(int index)
			{
				Glyph(index, gx, gy);
				gx += SignText.Widths[index] * 2;
			}
			for (var i = 0; i < line.Length; i++)
			{
				if (string.CompareOrdinal(line, i, "#i", 0, 2) == 0)
				{
					i++;
					var end = line.IndexOf(')', i);
					if (i + 1 < line.Length && line[i + 1] == '(' && end > 0)
					{
						var items = line.Substring(i + 2, end - (i + 2)).Split(',');
						if (PlayImage(items[0].Trim()) is { } picture)
						{
							var source = picture.Bounds;
							if (items.Length >= 5)
							{
								var n = new int[4];
								for (var j = 0; j < 4; j++)
									int.TryParse(items[j + 1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n[j]);
								source = RectI.From(n[0], n[1], n[0] + n[2], n[1] + n[3]).Intersect(source);
							}
							c.DrawSubImage(picture, source, RectI.From(Px(gx), Py(gy), Px(gx + source.Dx), Py(gy + source.Dy)), true);
							gx += source.Dx;
						}
						i = end;
					}
				}
				else if (line[i] == '#')
				{
					if (i + 1 >= line.Length)
						break;
					var symbol = SignText.Symbols.IndexOf(line[i + 1]);
					if (symbol >= 0)
					{
						foreach (var index in SignText.SymbolGlyphs[symbol])
							Draw(index);
						i++;
					}
					else
					{
						Draw(SignText.HashGlyph);
					}
				}
				else if (SignText.Glyphs.IndexOf(line[i]) is var glyph and >= 0)
				{
					Draw(glyph);
				}
				else
				{
					var rune = Rune.GetRuneAt(line, i);
					if (rune.Value != '\r')
					{
						var text = rune.ToString();
						var colorColumn = Rune.IsUpper(rune) ? 253 : 252;
						var size = 24 * s / c.Frame.PixelsPerDp;
						var width = c.Measure(text, size, Metrics.FontName, 1 << 20, TextAlign.Start).X;
						c.TextFont(RectI.From(Px(gx), Py(gy), Px(gx) + width + 2, Py(gy + 32)), text, size, Metrics.FontName, Pixel(colorColumn), TextAlign.Start);
						gx += width / s;
					}
					i += rune.Utf16SequenceLength - 1;
				}
			}
		}
	}

	private void DrawPlayChatBar(UiContext c, RectI window)
	{
		var width = c.Dp(380);
		if (width > window.Dx - 20)
			width = window.Dx - 20;
		var pad = c.Dp(10);
		var height = c.Dp(28);
		var x = window.Min.X + (window.Dx - width) / 2;
		var y = window.Max.Y - c.Dp(16) - height;
		var r = RectI.From(x, y, x + width, y + height);
		c.Fill(r, new Rgba(0, 0, 0, 140));
		c.Stroke(r, 1, new Rgba(180, 180, 220, 90));
		var text = _playChatText;
		var tr = RectI.From(r.Min.X + pad, r.Min.Y, r.Max.X - pad, r.Max.Y);
		c.WithClip(tr, () =>
		{
			if (text == "")
				c.TextFont(tr, "Say:", 15, "Tempus Sans ITC", new Rgba(255, 255, 255, 130), TextAlign.Start);
			else
				c.TextFont(tr, text, 15, "Tempus Sans ITC", White, TextAlign.Start);
		});
		if ((long)(c.Frame.Now - DateTime.UnixEpoch).TotalMilliseconds / 500 % 2 == 0)
		{
			var tw = c.Measure(text, 15, "Tempus Sans ITC", 1 << 20, TextAlign.Start).X;
			var cx = tr.Min.X + tw;
			c.Fill(RectI.From(cx + 1, tr.Min.Y + 5, cx + 2, tr.Max.Y - 5), White);
		}
	}
}
