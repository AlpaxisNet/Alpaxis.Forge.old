using System;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Engine.Level;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using LevelObject = Alpaxis.Forge.Levels.LevelObject;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const double PlayTick = 0.05;
	private const double WalkSpeed = 0.5;
	private const double HiddenWalkSpeed = 0.1;
	private const double GridMargin = 0.0625;
	private const int PushTick = 0x1C;
	private const int PushPoseTick = 0x12;
	private const int PushWrapTick = 0x26;
	private const int PullTick = 0x13;

	private static readonly (int X, int Y)[] PlaySteps = [(0, -1), (-1, 0), (0, 1), (1, 0)];

	private static readonly (double X, double Y)[][] WalkProbes =
	[
		[(0.525, 1), (1.475, 1), (1.525, 1), (2.475, 1), (2.525, 1), (0.475, 1)],
		[(0.5, 1.025), (0.5, 1.975), (0.5, 2.025), (0.5, 2.975), (0.5, 3.025), (0.5, 0.975)],
		[(0.525, 3), (1.475, 3), (1.525, 3), (2.475, 3), (2.525, 3), (0.475, 3)],
		[(2.5, 1.025), (2.5, 1.975), (2.5, 2.025), (2.5, 2.975), (2.5, 3.025), (2.5, 0.975)],
	];

	private static readonly (double X, double Y)[] GrabPoints = [(1.5, 0.9), (0, 2), (1.5, 3.1), (3, 2)];
	private static readonly (int X, int Y)[][] PushFreeCells = [[(0, -1), (1, -1)], [(-1, 0), (-1, 1)], [(0, 2), (1, 2)], [(2, 0), (2, 1)]];
	private static readonly (int X, int Y)[][] PullFreeCells = [[(0, 4), (1, 4)], [(4, 0), (4, 1)], [(0, -3), (1, -3)], [(-3, 0), (-3, 1)]];
	private static readonly int[] PushableTiles = [1844, 1972, 1845, 1973];
	private static readonly int[] PullableTiles = [3646, 3774, 3647, 3775];

	private LedgeJump _playLedge = new();
	private double _playClock;
	private double _playFromX;
	private double _playFromY;
	private int _playPushCount;
	private int _playPullCount;
	private bool _playBlocked;

	private double PlayTileX => (PlayX - 24) / 16;

	private double PlayTileY => (PlayY - 25) / 16;

	/// <summary>What the player stands on.</summary>
	private (bool Sitting, bool Swimming) PlaySurface(LevelDocument level)
	{
		if (level.Terrain() is not null)
			return (false, level.TerrainHeightAt((int)PlayX, (int)(PlayY + 7)) < 0);
		var tile = level.TileTypeAt(PlayX, PlayY + 7);
		return (tile == 3, tile == 11);
	}

	/// <summary>How far the terrain raises the player's feet, in level pixels.</summary>
	private double PlayLift(LevelDocument level) => level.Terrain() is null ? 0 : level.TerrainHeightAt((int)PlayX, (int)(PlayY + 23)) * 16;

	private void PlacePlayer(double x, double y) => (PlayX, PlayY) = (x * 16 + 24, y * 16 + 25);

	/// <summary>Where the player is drawn between the last two ticks.</summary>
	private (double X, double Y) ShownPlayPosition()
	{
		if (Math.Abs(PlayX - _playFromX) + Math.Abs(PlayY - _playFromY) > 32)
			return (PlayX, PlayY);
		var part = Math.Clamp(_playClock / PlayTick, 0, 1);
		return (_playFromX + (PlayX - _playFromX) * part, _playFromY + (PlayY - _playFromY) * part);
	}

	/// <summary>Whether something blocks a point of the level, in tiles.</summary>
	private bool PlaySolid(LevelDocument level, double x, double y)
	{
		if (x < 0 || y < 0 || x >= level.Level.Width || y >= level.Level.Height)
			return true;
		if (level.TileTypeAt(x * 16, y * 16) is >= 20 and <= 22)
			return true;
		foreach (var item in level.Level.Objects)
			if (item.Type == LevelObjectKind.Chest && x >= item.X && x < item.X + 2 && y >= item.Y && y < item.Y + 2)
				return true;
		var (column, row) = ((int)x / Board.Size, (int)y / Board.Size);
		if (_scripts?.Worlds.FirstOrDefault(world => world.Corner == (column, row)) is not { } entered)
			return ObjectInBox(level, x * 16, y * 16, x * 16, y * 16) >= 0;
		var (sx, sy) = (x - column * Board.Size, y - row * Board.Size);
		return entered.Bombs.Any(bomb => sx >= bomb.X + 0.25 && sx < bomb.X + 1.75 && sy >= bomb.Y && sy < bomb.Y + 2) || entered.NpcBlocks(sx, sy, PlayImageSize, PlayImageOpaque);
	}

	private (int Width, int Height)? PlayImageSize(string name) => PlayImage(name) is { } image ? (image.Width, image.Height) : null;

	private bool PlayImageOpaque(string name, int x, int y) => PlayImage(name) is { } image && x >= 0 && y >= 0 && x < image.Width && y < image.Height && image.At(x, y).A != 0;

	/// <summary>One tick of walking with the held keys, a jump over a ledge or a pull.</summary>
	private void WalkPlayTick(LevelDocument level)
	{
		(_playFromX, _playFromY) = (PlayX, PlayY);
		_playMoving = _playBlocked = false;
		if (_playLedge.Airborne)
		{
			var (x, y) = _playLedge.Fly();
			PlacePlayer(x, y);
			_playMoving = true;
			return;
		}
		var world = _scriptWorld;
		if (_playSignOpen || _playAttackTimer > 0 || _playFreezeTimer > 0 || world is { Frozen: > 0 } or { DefaultMovement: false } or { HurtTicks: >= 30 } or { Self.HalfHearts: <= 0 })
		{
			_playPushCount = 0;
			return;
		}
		if (_playGrabbing)
		{
			_playPushCount = 0;
			_playPullCount = HoldPlayGrab() ? _playPullCount + 1 : 0;
			if (_playPullCount == PullTick)
			{
				_playPullCount = 0;
				if (MovePlayBlock(level, true))
					PlaySoundNamed("lift.wav", 1);
			}
			return;
		}
		bool[] held = [_keyUp, _keyLeft, _keyDown, _keyRight];
		for (var side = 0; side < 4 && PlayingLevel == level && !_playSignOpen; side++)
			if (held[side])
				WalkPlayStep(level, side);
		if (!_playMoving || !_playBlocked)
			_playPushCount = 0;
		if (PlayingLevel == level && _playLedge.Step(_playPushCount > 0, _playDir, PlayTileX, PlayTileY, (kind, x, y) => level.TileTypeAt(x * 16, y * 16) == kind, (x, y) => PlaySolid(level, x, y)))
		{
			_playPushCount = 0;
			PlaySoundNamed("jump.wav", 1);
		}
	}

	/// <summary>One step in a direction: slides around corners, stops flush with what blocks it and pushes it.</summary>
	private void WalkPlayStep(LevelDocument level, int side)
	{
		_playDir = side;
		_playMoving = true;
		var (dx, dy) = PlaySteps[side];
		var speed = _playHidden ? HiddenWalkSpeed : _scriptWorld is { Self.ShieldPower: >= 3 } ? WalkSpeed * 1.2 : WalkSpeed;
		var x = PlayTileX + dx * speed;
		var y = PlayTileY + dy * speed;
		if (_playNoclip)
		{
			PlacePlayer(Math.Clamp(x, -0.5, level.Level.Width - 2.5), Math.Clamp(y, -1, level.Level.Height - 3));
			CheckPlayLinks(level);
			return;
		}
		var solid = new bool[6];
		for (var probe = 0; probe < 6; probe++)
			solid[probe] = PlaySolid(level, x + WalkProbes[side][probe].X, y + WalkProbes[side][probe].Y);
		var slide = 0.0;
		var blocked = solid[0] || solid[1] || solid[2] || solid[3];
		if (solid[0] && !solid[2] && !solid[3] && !solid[4])
			slide = 0.1;
		else if (!solid[0] && !solid[1] && solid[3] && !solid[5])
			slide = -0.1;
		(x, y) = (x + slide * Math.Abs(dy), y + slide * Math.Abs(dx));
		var pushed = false;
		if (blocked)
		{
			_playBlocked = true;
			if (slide == 0 && _playPushCount == PushTick && !_playHidden)
			{
				PlacePlayer(PlayTileX, PlayTileY);
				pushed = MovePlayBlock(level, false);
				if (pushed)
					PlaySoundNamed("stonemove.wav", 1);
			}
			(x, y) = (x - dx * speed, y - dy * speed);
			switch (side)
			{
				case 0:
					y = Math.Floor(y + 1e-6);
					break;
				case 1:
					x = Math.Floor(x + 0.5 + 1e-6) - 0.5;
					break;
				case 2:
					y = Math.Ceiling(y - 1e-6);
					break;
				case 3:
					x = Math.Ceiling(x + 0.5 - 1e-6) - 0.5;
					break;
			}
			_playPushCount = slide != 0 ? 0 : _playPushCount + 1;
			if (_playPushCount >= PushWrapTick)
				_playPushCount = PushPoseTick;
		}
		if (Math.Abs(y - Math.Round(y)) < GridMargin)
			y = Math.Round(y);
		if (Math.Abs(x + 0.5 - Math.Round(x + 0.5)) < GridMargin)
			x = Math.Round(x + 0.5) - 0.5;
		if (!pushed)
			PlacePlayer(x, y);
		if (side == 0 && !TouchPlaySign(level))
			OpenPlayChest(level);
		TouchPlayNpc(level);
		CheckPlayLinks(level);
	}

	/// <summary>Pushes or pulls the two by two block or the object ahead one tile, taking the player along.</summary>
	private bool MovePlayBlock(LevelDocument level, bool pull)
	{
		var (dx, dy) = PlaySteps[_playDir];
		var (reachX, reachY) = pull ? GrabPoints[_playDir] : (1.5 + dx * 1.5, 2 + dy * 1.5);
		var (tileX, tileY) = ((int)Math.Floor(PlayTileX + reachX), (int)Math.Floor(PlayTileY + reachY));
		var found = Array.IndexOf(pull ? PullableTiles : PushableTiles, level.Level.GetTile(0, tileX, tileY));
		var sign = pull ? -1 : 1;
		if (found < 0)
		{
			if (_scriptWorld is not { } world)
				return false;
			(world.Self.X, world.Self.Y) = (PlayTileX - world.Corner.Column * Board.Size, PlayTileY - world.Corner.Row * Board.Size);
			if ((pull ? world.PullThing(_playDir) : world.PushThing(_playDir)) is not { } step)
				return false;
			PlacePlayer(PlayTileX + step.X, PlayTileY + step.Y);
			return true;
		}
		var (left, top) = (tileX - found / 2, tileY - found % 2);
		foreach (var (cellX, cellY) in (pull ? PullFreeCells : PushFreeCells)[_playDir])
			if (PlaySolid(level, left + cellX, top + cellY))
				return false;
		var block = new int[4];
		for (var cell = 0; cell < 4; cell++)
			block[cell] = level.Level.GetTile(0, left + cell / 2, top + cell % 2);
		var beyond = new int[4];
		for (var cell = 0; cell < 4; cell++)
			beyond[cell] = level.Level.GetTile(0, left + cell / 2 + dx * sign * 2, top + cell % 2 + dy * sign * 2);
		for (var cell = 0; cell < 4; cell++)
			SetPlayTile(level, left + cell / 2, top + cell % 2, beyond[cell]);
		for (var cell = 0; cell < 4; cell++)
			SetPlayTile(level, left + cell / 2 + dx * sign, top + cell % 2 + dy * sign, block[cell]);
		level.Touch();
		PlacePlayer(PlayTileX + dx * sign, PlayTileY + dy * sign);
		return true;
	}

	/// <summary>Keeps a grab while its key is held and reports whether the player is pulling.</summary>
	private bool HoldPlayGrab()
	{
		if (_playGrabbing && !_keyGrab)
			_playGrabbing = false;
		if (!_playGrabbing)
			return false;
		_playDir = _playGrabDir;
		return new[] { _keyDown, _keyRight, _keyUp, _keyLeft }[_playGrabDir];
	}

	/// <summary>Picks the animation that fits what the player is doing.</summary>
	private void SelectPlayGani(LevelDocument level, bool pulling)
	{
		var (sitting, swimming) = PlaySurface(level);
		sitting = sitting && !_playMoving;
		if (_playCarrying != "" && (sitting || swimming))
			ThrowPlayObject();
		if (_scriptWorld is { Self.HalfHearts: <= 0 } or { HurtTicks: >= 30 })
		{
			SetPlayGani(_scriptWorld.Self.HalfHearts <= 0 ? "dead.gani" : "hurt.gani");
			return;
		}
		if (_playMoving && _playLedge is { Airborne: false })
			_playActing = false;
		if (_playAttackTimer > 0 || _playFreezeTimer > 0 || _playActing)
			return;
		var name = PGani(0, "idle.gani");
		if (_playGrabbing && !pulling)
			name = PGani(5, "grab.gani");
		else if (swimming)
			name = "swim.gani";
		else if (_playHidden)
		{
		}
		else if (_playCarrying != "" && _playMoving)
			name = "carry.gani";
		else if (_playCarrying != "")
			name = "carrystill.gani";
		else if (pulling)
			name = PGani(4, "pull.gani");
		else if (sitting)
			name = PGani(2, "sit.gani");
		else if (_playPushCount >= PushPoseTick)
			name = PGani(3, "push.gani");
		else if (_playMoving)
			name = PGani(1, "walk.gani");
		SetPlayGani(name);
	}
}
