using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Engine.Level;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;
using LevelObject = Alpaxis.Forge.Levels.LevelObject;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private OfflineScripts? _scripts;
	private OnlineWorld? _scriptWorld;
	private List<NwLevel> _scriptSections = [];
	private readonly Dictionary<(int X, int Y), int> _scriptTiles = [];
	private int _scriptRows;
	private bool _playCarried;
	private readonly Dictionary<string, string> _playGaniScripts = [];
	private List<LevelObject>? _playNpcView;
	private RectI _playNpcArea;
	private List<(string Text, double X, double Y)> _playNpcSays = [];

	/// <summary>Cuts the level into the 64 by 64 sections the script engine runs and starts their scripts.</summary>
	private void StartPlayScripts(LevelDocument doc)
	{
		var level = doc.Level;
		var columns = Math.Max(1, level.Width / Board.Size);
		var rows = Math.Max(1, level.Height / Board.Size);
		var sections = new List<NwLevel>();
		for (var column = 0; column < columns; column++)
		{
			for (var row = 0; row < rows; row++)
			{
				var nw = new NwLevel();
				for (var y = 0; y < Board.Size; y++)
					for (var x = 0; x < Board.Size; x++)
						nw.Tiles[y * Board.Size + x] = (ushort)PackTile(level.GetTile(0, column * Board.Size + x, row * Board.Size + y));
				foreach (var item in level.Objects)
				{
					var x = item.X - column * Board.Size;
					var y = item.Y - row * Board.Size;
					if (x < 0 || y < 0 || x >= Board.Size || y >= Board.Size)
						continue;
					if (item.Type == LevelObjectKind.Npc)
						nw.Npcs.Add(new NwNpc(item.Image == "" ? "-" : item.Image, x, y, item.Code));
					else if (item.Type == LevelObjectKind.Baddy)
						nw.Baddies.Add(new NwBaddy((int)x, (int)y, item.BaddyType, item.Verses));
					else if (item.Type == LevelObjectKind.Sign)
						nw.Signs.Add(new NwSign((int)x, (int)y, item.Text));
				}
				sections.Add(nw);
			}
		}
		_scriptRows = rows;
		_scriptSections = sections;
		_scriptTiles.Clear();
		_playGaniScripts.Clear();
		_scripts = new OfflineScripts(sections, rows, name => Assets.ReadWorkspace(name) is { } bytes ? System.Text.Encoding.Latin1.GetString(bytes) : null)
		{
			Sizes = name => (Assets.Image(name) ?? Assets.Image("images/" + name)) is { } image ? (image.Width, image.Height) : null,
		};
		_scripts.AnimationScript = AnimationScriptOf;
		_playNpcView = null;
	}

	private string AnimationScriptOf(string name)
	{
		var file = name.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? name : name + ".gani";
		if (!_playGaniScripts.TryGetValue(file, out var script))
			_playGaniScripts[file] = script = (Assets.ReadWorkspace(file) ?? Assets.Read("ganis/" + file)) is { } bytes ? Alpaxis.Forge.Gani.Animation.Parse(bytes).Script : "";
		return script;
	}

	private void DrawPlayNpcSays(UiContext c, RectI r, LevelDocument level, double zoom)
	{
		foreach (var (text, x, y) in _playNpcSays)
		{
			var sx = r.Min.X + level.PanX + (int)(x * 16 * zoom);
			var sy = r.Min.Y + level.PanY + (int)(y * 16 * zoom) - 20;
			var box = RectI.From(sx - 300, sy, sx + 300, sy + 20);
			c.TextFont(box.Add(new PointI(1, 1)), text, 14, "Arial", new Rgba(0, 0, 0), TextAlign.Center);
			c.TextFont(box, text, 14, "Arial", new Rgba(255, 255, 255), TextAlign.Center);
		}
	}

	private void StopPlayScripts()
	{
		if (PlayingLevel is { } level)
		{
			foreach (var ((tx, ty), tile) in _scriptTiles)
				level.Level.SetTile(0, tx, ty, tile);
			if (_scriptTiles.Count > 0)
				level.Touch();
		}
		_scriptTiles.Clear();
		_scripts = null;
		_playNpcSays = [];
		_scriptWorld = null;
		_playNpcView = null;
		PlayWeapons.Clear();
	}

	/// <summary>Runs one tick of the scripts, baddies and bombs and rebuilds the NPCs shown around the player.</summary>
	private void StepPlayScripts()
	{
		if (_scripts is null || PlayingLevel is not { } level)
			return;
		var x = Math.Max(0, (PlayX - 24) / 16);
		var y = Math.Max(0, (PlayY - 25) / 16);
		if (_scriptWorld is { } previous)
			previous.KeysDown.AsSpan().Fill(false);
		var at = (int)x / Board.Size * _scriptRows + (int)y / Board.Size;
		var before = at >= 0 && at < _scriptSections.Count ? (ushort[])_scriptSections[at].Tiles.Clone() : null;
		var entered = _scripts.Worlds.Count();
		var dress = entered == 0 && _scriptWorld is null;
		if (_scripts.At(x, y) is not { } entering)
			return;
		if (before is not null && _scripts.Worlds.Count() > entered)
			entering.Tiles.AsSpan(0, Board.Size * Board.Size).CopyTo(_scriptSections[at].Tiles);
		EnterPlayWorld(level, entering, dress && !_playCarried);
		var (fromX, fromY) = (entering.Self.X, entering.Self.Y);
		if (_scripts.Step(x, y, out _) is not { } world)
			return;
		world.StepHurt((sx, sy) => world.Blocked(sx, sy));
		(PlayX, PlayY) = (PlayX + (world.Self.X - fromX) * 16, PlayY + (world.Self.Y - fromY) * 16);
		if (before is not null && !before.AsSpan().SequenceEqual(_scriptSections[at].Tiles))
		{
			var cx = (int)x / Board.Size * Board.Size;
			var cy = (int)y / Board.Size * Board.Size;
			var now = _scriptSections[at].Tiles;
			for (var cell = 0; cell < now.Length; cell++)
			{
				if (now[cell] == before[cell])
					continue;
				var key = (cx + cell % Board.Size, cy + cell / Board.Size);
				_scriptTiles.TryAdd(key, level.Level.GetTile(0, key.Item1, key.Item2));
				level.Level.SetTile(0, key.Item1, key.Item2, UnpackTile(now[cell]));
			}
			level.Touch();
		}
		_scriptWorld = world;
		PlayWeapons.Clear();
		foreach (var weapon in world.Weapons)
			PlayWeapons.Add((weapon.Name, weapon.Image));
		if (!_playMenuOpen)
			_playWeaponSel = Math.Max(0, world.SelectedWeapon);
		var column = (int)x / Board.Size;
		var row = (int)y / Board.Size;
		_playNpcArea = RectI.From(column * Board.Size, row * Board.Size, (column + 1) * Board.Size, (row + 1) * Board.Size);
		world.FadeMessages();
		_playNpcSays = [.. world.Npcs.Values.Where(npc => npc.Host.Message != "" && !npc.Host.Hidden).Select(npc => (npc.Host.Message, npc.X + column * Board.Size, npc.Y + row * Board.Size))];
		_playNpcView = [.. world.ViewThings().Select(npc => new LevelObject { Type = LevelObjectKind.Npc, Image = npc.Image == "-" ? "" : npc.Image, Code = npc.Script, X = npc.X + column * Board.Size, Y = npc.Y + row * Board.Size })];
		HearPlayWorld(level, world);
	}
}
