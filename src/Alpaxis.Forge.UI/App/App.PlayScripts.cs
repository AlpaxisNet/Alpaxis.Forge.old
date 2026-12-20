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
	private double _scriptClock;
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
						nw.Tiles[y * Board.Size + x] = (ushort)Math.Max(0, level.GetTile(0, column * Board.Size + x, row * Board.Size + y));
				foreach (var item in level.Objects)
				{
					var x = item.X - column * Board.Size;
					var y = item.Y - row * Board.Size;
					if (x < 0 || y < 0 || x >= Board.Size || y >= Board.Size)
						continue;
					if (item.Type == LevelObjectKind.Npc)
						nw.Npcs.Add(new NwNpc(item.Image == "" ? "-" : item.Image, x, y, item.Code));
					else if (item.Type == LevelObjectKind.Sign)
						nw.Signs.Add(new NwSign((int)x, (int)y, item.Text));
				}
				sections.Add(nw);
			}
		}
		_scriptRows = rows;
		_scriptSections = sections;
		_scriptTiles.Clear();
		_scripts = new OfflineScripts(sections, rows, name => Assets.ReadWorkspace(name) is { } bytes ? System.Text.Encoding.Latin1.GetString(bytes) : null)
		{
			Sizes = name => (Assets.Image(name) ?? Assets.Image("images/" + name)) is { } image ? (image.Width, image.Height) : null,
		};
		_scripts.AnimationScript = AnimationScriptOf;
		_scriptClock = 0;
		_playNpcView = null;
	}

	private string AnimationScriptOf(string name)
	{
		var file = name.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? name : name + ".gani";
		return (Assets.ReadWorkspace(file) ?? Assets.Read("ganis/" + file)) is { } bytes ? Alpaxis.Forge.Gani.Animation.Parse(bytes).Script : "";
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

	/// <summary>Ticks the scripts at twenty times a second and rebuilds the NPCs they show around the player.</summary>
	private void StepPlayScripts(double dt)
	{
		if (_scripts is null)
			return;
		_scriptClock += dt;
		if (_scriptClock < 0.05)
			return;
		_scriptClock = Math.Min(_scriptClock - 0.05, 0.1);
		var x = Math.Max(0, (PlayX - 24) / 16);
		var y = Math.Max(0, (PlayY - 25) / 16);
		if (_scriptWorld is { } previous)
			previous.KeysDown.AsSpan().Fill(false);
		if (_scripts.At(x, y) is { } entering)
		{
			entering.KeysDown[0] = _keyUp;
			entering.KeysDown[1] = _keyLeft;
			entering.KeysDown[2] = _keyDown;
			entering.KeysDown[3] = _keyRight;
		}
		var at = (int)x / Board.Size * _scriptRows + (int)y / Board.Size;
		var before = at >= 0 && at < _scriptSections.Count ? (ushort[])_scriptSections[at].Tiles.Clone() : null;
		if (_scripts.Step(x, y, out var retiled) is not { } world)
			return;
		if (retiled && before is not null && PlayingLevel is { } target)
		{
			var cx = (int)x / Board.Size * Board.Size;
			var cy = (int)y / Board.Size * Board.Size;
			var now = _scriptSections[at].Tiles;
			for (var cell = 0; cell < now.Length; cell++)
			{
				if (now[cell] == before[cell])
					continue;
				var key = (cx + cell % Board.Size, cy + cell / Board.Size);
				_scriptTiles.TryAdd(key, target.Level.GetTile(0, key.Item1, key.Item2));
				target.Level.SetTile(0, key.Item1, key.Item2, now[cell]);
			}
			target.Touch();
		}
		_scriptWorld = world;
		PlayWeapons.Clear();
		foreach (var weapon in world.Weapons)
			PlayWeapons.Add((weapon.Name, weapon.Image));
		if (!_playMenuOpen)
			_playWeaponSel = Math.Max(0, world.SelectedWeapon);
		var column = (int)x / Board.Size;
		var row = (int)y / Board.Size;
		var view = world.ViewLevel();
		_playNpcArea = RectI.From(column * Board.Size, row * Board.Size, (column + 1) * Board.Size, (row + 1) * Board.Size);
		world.FadeMessages();
		_playNpcSays = [.. world.Npcs.Values.Where(npc => npc.Host.Message != "" && !npc.Host.Hidden).Select(npc => (npc.Host.Message, npc.X + column * Board.Size, npc.Y + row * Board.Size))];
		_playNpcView = [.. view.Npcs.Select(npc => new LevelObject { Type = LevelObjectKind.Npc, Image = npc.Image == "-" ? "" : npc.Image, Code = npc.Script, X = npc.X + column * Board.Size, Y = npc.Y + row * Board.Size })];
	}
}
