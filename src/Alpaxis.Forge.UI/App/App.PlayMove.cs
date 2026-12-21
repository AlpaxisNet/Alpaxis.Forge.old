using System;
using Alpaxis.Forge.Editing;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>What the player stands on and how fast it lets them walk.</summary>
	private (bool Sitting, bool Swimming, double Speed) PlaySurface(LevelDocument level)
	{
		var tile = level.TileTypeAt(PlayX, PlayY + 7);
		if (level.Terrain() is not null)
			return level.TerrainHeightAt((int)PlayX, (int)(PlayY + 7)) < 0 ? (false, true, 0.6) : (false, false, 1);
		return tile switch
		{
			3 => (true, false, 0.3),
			11 => (false, true, 0.6),
			_ => (false, false, 1),
		};
	}

	/// <summary>How far the terrain raises the player's feet, in level pixels.</summary>
	private double PlayLift(LevelDocument level) => level.Terrain() is null ? 0 : level.TerrainHeightAt((int)PlayX, (int)(PlayY + 23)) * 16;

	private bool CanPlayMove(LevelDocument level, double x, double y) => (_playNoclip || level.CanStandAt(x, y + 7)) && !BlockedByObject(level, x, y);

	/// <summary>Nudges the player a pixel sideways when a corner blocks the step.</summary>
	private bool CornerSlide(LevelDocument level, double stepX, double stepY, bool proactive, double wantX, double wantY)
	{
		static double Sign(double value) => value == 0 ? 0 : Math.CopySign(1, value);
		var sideX = -Sign(stepY);
		var sideY = Sign(stepX);
		var length = Math.Sqrt(stepX * stepX + stepY * stepY);
		if (length == 0)
			return false;
		var dirX = stepX / length;
		var dirY = stepY / length;
		if (proactive && CanPlayMove(level, PlayX + dirX * 9, PlayY + dirY * 9))
			return false;
		double[] directions = [-1, 1];
		var dot = wantX * sideX + wantY * sideY;
		if (dot != 0)
			directions = [Sign(dot)];
		var ahead = Math.Max(length, 1);
		foreach (var direction in directions)
		{
			for (var amount = 1.0; amount <= 3; amount++)
			{
				var x = PlayX + sideX * direction * amount;
				var y = PlayY + sideY * direction * amount;
				if (CanPlayMove(level, x, y) && CanPlayMove(level, x + dirX * ahead, y + dirY * ahead))
				{
					PlayX += sideX * direction;
					PlayY += sideY * direction;
					return true;
				}
			}
		}
		return false;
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

	/// <summary>Starts the push pose after a second of walking into something.</summary>
	private void UpdatePush(bool blocked, double dt)
	{
		if (_playGrabbing)
		{
			_playPushTime = 0;
			_playPushHold = 0;
			_playPushing = false;
		}
		else if (blocked)
		{
			_playPushTime += dt;
			_playPushHold = 0.15;
			_playPushing = _playPushing || _playPushTime > 1;
		}
		else if (_playPushing)
		{
			_playPushHold = Math.Max(0, _playPushHold - dt);
			if (_playPushHold == 0)
			{
				_playPushing = false;
				_playPushTime = 0;
			}
		}
		else
		{
			_playPushTime = 0;
		}
	}

	/// <summary>Picks the animation that fits what the player is doing.</summary>
	private void SelectPlayGani(LevelDocument level, bool pulling)
	{
		var (sitting, swimming, _) = PlaySurface(level);
		if (_playCarrying != "" && (sitting || swimming))
			ThrowPlayObject();
		if (_playAttackTimer > 0 || _playFreezeTimer > 0)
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
		else if (_playPushing)
			name = PGani(3, "push.gani");
		else if (_playMoving)
			name = PGani(1, "walk.gani");
		SetPlayGani(name);
	}
}
