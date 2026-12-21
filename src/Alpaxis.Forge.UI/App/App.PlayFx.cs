using System;
using System.Collections.Generic;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Dictionary<string, PointI> PlayLiftCrops = new() { ["bush"] = new(0, 338), ["vase"] = new(64, 340), ["stone"] = new(96, 338), ["blackstone"] = new(96, 370), ["sign"] = new(32, 340) };

	private static readonly Dictionary<string, RectI[]> PlayLeapRects = MakeLeapRects();

	private List<PlayThrown> _playThrows = [];
	private List<PlayLeap> _playLeaps = [];

	/// <summary>An object in flight after a throw.</summary>
	private sealed class PlayThrown
	{
		public string Type = "";
		public double StartX;
		public double StartY;
		public double EndX;
		public double EndY;
		public double Age;
		public double Time;
		public int Direction;
	}

	/// <summary>A fragment flying off a broken object.</summary>
	private sealed class PlayLeap
	{
		public double X;
		public double Y;
		public double Vx;
		public double Vy;
		public double Age;
		public double Life;
		public double Rotation;
		public double Spin;
		public RectI Source;
		public bool Centered;
	}

	private static Dictionary<string, RectI[]> MakeLeapRects()
	{
		static RectI Rect(int x, int y, int w, int h) => RectI.From(x, y, x + w, y + h);
		RectI[] shards = [Rect(56, 82, 16, 14), Rect(72, 82, 16, 14), Rect(56, 96, 16, 14), Rect(72, 96, 16, 14)];
		return new()
		{
			["bush"] = [Rect(35, 8, 9, 8), Rect(44, 0, 15, 16), Rect(60, 0, 16, 16)],
			["vase"] = shards,
			["blackstone"] = shards,
			["sign"] = shards,
			["stone"] = [Rect(24, 82, 16, 16), Rect(40, 82, 16, 16), Rect(24, 98, 16, 16), Rect(40, 98, 16, 16)],
		};
	}

	private void SpawnPlayLeaps(double x, double y, string type)
	{
		if (!PlayLeapRects.TryGetValue(type, out var rects) || rects.Length == 0)
			return;
		if (type != "bush")
		{
			double[][] offsets = [[-16, -16], [0, -16], [-16, 0], [0, 0]];
			double[][] velocities = [[-92, -82], [92, -82], [-82, 76], [82, 76]];
			for (var index = 0; index < rects.Length; index++)
				_playLeaps.Add(new PlayLeap { X = x + offsets[index][0], Y = y + offsets[index][1], Vx = velocities[index][0], Vy = velocities[index][1], Source = rects[index], Life = 0.32 });
			return;
		}
		var random = Random.Shared;
		for (var count = 0; count < 4; count++)
		{
			var angle = random.NextDouble() * Math.PI * 2 - Math.PI;
			var speed = 55 + random.NextDouble() * 60;
			_playLeaps.Add(new PlayLeap
			{
				X = x - 5 + random.NextDouble() * 10,
				Y = y - 4 + random.NextDouble() * 7,
				Vx = Math.Cos(angle) * speed,
				Vy = Math.Sin(angle) * speed - 80 + random.NextDouble() * 50,
				Source = rects[random.Next(rects.Length)],
				Life = 0.24 + random.NextDouble() * 0.12,
				Rotation = random.NextDouble() * Math.PI * 2 - Math.PI,
				Spin = -6 + random.NextDouble() * 12,
				Centered = true,
			});
		}
	}

	private void ThrowPlayObject()
	{
		var level = PlayingLevel;
		if (_playCarrying == "" || _playFreezeTimer > 0 || level is null)
			return;
		double[][] directions = [[0, -0.8], [-1, 0.2], [0, 1.2], [1, 0.2]];
		var d = directions[_playDir];
		var thrown = new PlayThrown { Type = _playCarrying, StartX = PlayX, StartY = PlayY - 32, Direction = _playDir };
		thrown.EndX = thrown.StartX;
		thrown.EndY = thrown.StartY;
		for (var step = 1; step <= 9; step++)
		{
			thrown.EndX = thrown.StartX + d[0] * 16 * step;
			thrown.EndY = thrown.StartY + d[1] * 16 * step;
			var tile = level.TileTypeAt(thrown.EndX, thrown.EndY);
			if (tile is 20 or 22)
				break;
		}
		var reach = Math.Sqrt((thrown.EndX - thrown.StartX) * (thrown.EndX - thrown.StartX) + (thrown.EndY - thrown.StartY) * (thrown.EndY - thrown.StartY));
		thrown.Time = 0.5 * Math.Max(reach / (16 * 9), 1.0 / 9);
		_playThrows.Add(thrown);
		_playCarrying = "";
		SetPlayGani(PGani(0, "idle.gani"));
	}

	private void UpdatePlayEffects(LevelDocument level, double dt)
	{
		var throws = new List<PlayThrown>();
		foreach (var thrown in _playThrows)
		{
			thrown.Age += dt;
			var part = Math.Min(1, thrown.Age / thrown.Time);
			var (x, y) = (thrown.StartX + (thrown.EndX - thrown.StartX) * part, thrown.StartY + (thrown.EndY - thrown.StartY) * part);
			if (_scriptWorld is { } world && world.PeltMonster(x / 16 - world.Corner.Column * 64, y / 16 - world.Corner.Row * 64, thrown.Direction, thrown.Type == "bush" ? 0x105 : 0))
			{
				SpawnPlayLeaps(x, y, thrown.Type);
				PlaySoundNamed("crush.wav", 1);
			}
			else if (thrown.Age < thrown.Time)
			{
				throws.Add(thrown);
			}
			else if (level.TileTypeAt(thrown.EndX, thrown.EndY) == 11)
			{
				PlaySoundNamed("water.wav", 1);
			}
			else
			{
				SpawnPlayLeaps(thrown.EndX, thrown.EndY, thrown.Type);
				PlaySoundNamed("crush.wav", 1);
			}
		}
		_playThrows = throws;
		var leaps = new List<PlayLeap>();
		foreach (var leap in _playLeaps)
		{
			leap.Age += dt;
			leap.X += leap.Vx * dt;
			leap.Y += leap.Vy * dt;
			leap.Vy += 360 * dt;
			leap.Rotation += leap.Spin * dt;
			if (leap.Age < leap.Life)
				leaps.Add(leap);
		}
		_playLeaps = leaps;
	}

	private void DrawPlaySprite(UiContext c, RectI r, LevelDocument level, RectI source, double wx, double wy, double zoom)
	{
		if (Assets.Image("images/sprites.png") is not { } image)
			return;
		var at = new PointI(r.Min.X + level.PanX + (int)(wx * zoom), r.Min.Y + level.PanY + (int)(wy * zoom));
		c.DrawSubImage(image, source, LevelDocument.ScaledRect(RectI.From(0, 0, source.Dx, source.Dy), zoom).Add(at), true);
	}

	private void DrawPlayLiftSprite(UiContext c, RectI r, LevelDocument level, string type, double wx, double wy, double zoom)
	{
		if (PlayLiftCrops.TryGetValue(type, out var at))
			DrawPlaySprite(c, r, level, RectI.From(at.X, at.Y, at.X + 32, at.Y + 32), wx, wy, zoom);
	}

	/// <summary>Where the carried object is drawn, moving up from the ground while it is being lifted.</summary>
	private (double X, double Y) CarriedPosition()
	{
		var x = PlayX - 16;
		var y = PlayY - 45;
		if (_playFreezeTimer <= 0)
			return (x, y);
		double[][] moves = [[-16, -28, -16, -34], [-31, -12, -17, -31], [-16, 0, -16, -26], [-1, -12, -15, -31]];
		var move = moves[_playDir];
		var t = 1 - _playFreezeTimer / 0.2;
		return (PlayX + move[0] + (move[2] - move[0]) * t, PlayY - 23 + move[1] + (move[3] - move[1]) * t);
	}

	/// <summary>Draws the thrown objects and the fragments.</summary>
	private void DrawPlayEffects(UiContext c, RectI canvas, LevelDocument level, double zoom)
	{
		c.WithClip(canvas, () =>
		{
			foreach (var thrown in _playThrows)
			{
				var p = Math.Min(1, thrown.Age / thrown.Time);
				var x = thrown.StartX + (thrown.EndX - thrown.StartX) * p;
				var y = thrown.StartY + (thrown.EndY - thrown.StartY) * p;
				DrawPlaySprite(c, canvas, level, RectI.From(0, 0, 24, 12), x - 12, y + 3, zoom);
				DrawPlayLiftSprite(c, canvas, level, thrown.Type, x - 16, y - Math.Sin(p * Math.PI) * 28 - 16, zoom);
			}
			foreach (var leap in _playLeaps)
			{
				var pivotX = canvas.Min.X + level.PanX + leap.X * zoom;
				var pivotY = canvas.Min.Y + level.PanY + leap.Y * zoom;
				var leapCopy = leap;
				c.Frame.WithRotation(pivotX, pivotY, leap.Rotation, () =>
				{
					var x = leapCopy.X;
					var y = leapCopy.Y;
					if (leapCopy.Centered)
					{
						x -= leapCopy.Source.Dx / 2.0;
						y -= leapCopy.Source.Dy / 2.0;
					}
					DrawPlaySprite(c, canvas, level, leapCopy.Source, x, y, zoom);
				});
			}
		});
	}
}
