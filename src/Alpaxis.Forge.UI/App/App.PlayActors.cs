using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Engine.Level;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;
using LevelObject = Alpaxis.Forge.Levels.LevelObject;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int ShadowSprite = 0;
	private const int ItemShadowSprite = 42;

	private readonly HashSet<LevelObject> _playOpened = [];
	private readonly Dictionary<(long Image, int Color), PixelImage> _playTints = [];
	private bool _playActing;
	private string[] _playGaniParameters = [];
	private int _playGaniStarts;
	private int _playStrikes;
	private bool _playSaidLock;
	private bool _keyFire;
	private bool _keySword;

	/// <summary>Clears what a play session keeps about its actors.</summary>
	private void ResetPlayActors()
	{
		_playOpened.Clear();
		_playTints.Clear();
		_playCarried = _playActing = _playSaidLock = _keyFire = _keySword = false;
		_playGaniParameters = [];
		_playStrikes = _playPushCount = _playPullCount = 0;
		_playClock = 0;
		_playLedge = new LedgeJump();
	}

	/// <summary>The packed tile number scripts use for a tile of the level, and back.</summary>
	private static int PackTile(int tile) => tile is < 0 or >= 4096 ? Math.Max(0, tile) : tile % 128 / 16 * 512 + tile % 16 + tile / 128 * 16;

	private static int UnpackTile(int tile) => tile >= 4096 ? tile : tile / 512 * 16 + tile % 16 + tile % 512 / 16 * 128;

	/// <summary>Changes a ground tile for the play session and tells the scripts.</summary>
	private void SetPlayTile(LevelDocument level, int x, int y, int tile)
	{
		if (x < 0 || y < 0 || x >= level.Level.Width || y >= level.Level.Height)
			return;
		_scriptTiles.TryAdd((x, y), level.Level.GetTile(0, x, y));
		level.Level.SetTile(0, x, y, tile);
		var section = x / Board.Size * _scriptRows + y / Board.Size;
		if (section < _scriptSections.Count && y / Board.Size < _scriptRows)
			_scriptSections[section].Tiles[y % Board.Size * Board.Size + x % Board.Size] = (ushort)PackTile(tile);
	}

	/// <summary>Opens the unopened chest above the player and takes what it holds.</summary>
	private void OpenPlayChest(LevelDocument level)
	{
		var (x, y) = (PlayTileX + 1.5, PlayTileY + 0.5);
		var chest = level.Level.Objects.Find(item => item.Type == LevelObjectKind.Chest && x >= item.X && x < item.X + 2 && y >= item.Y && y < item.Y + 2);
		if (chest is null || _scriptWorld is not { } world || !_playOpened.Add(chest))
			return;
		PlaySoundNamed("chest.wav", 1);
		var held = NwChest.Items.ToList().IndexOf(chest.ItemName.Trim().ToLowerInvariant());
		if (held >= 0)
			world.Unchest(held, chest.X - world.Corner.Column * Board.Size, chest.Y - world.Corner.Row * Board.Size);
		var section = world.Corner.Column * _scriptRows + world.Corner.Row;
		if (chest.SignIndex >= 0 && section < _scriptSections.Count && chest.SignIndex < _scriptSections[section].Signs.Count)
			OpenPlaySign(_scriptSections[section].Signs[chest.SignIndex].Text);
	}

	/// <summary>Puts what the player is doing into the world before its scripts run.</summary>
	private void EnterPlayWorld(LevelDocument level, OnlineWorld world, bool dress)
	{
		var self = world.Self;
		if (dress)
		{
			var player = PlayPlayer;
			(self.Sword, self.Shield, self.Head, self.Body, self.Nickname) = (player.Sword, player.Shield, player.Head, player.Body, player.Nick);
			self.ShieldPower = player.Shield == "" || player.Shield.Contains("no-shield", StringComparison.OrdinalIgnoreCase) ? 0 : Math.Max(1, self.ShieldPower);
		}
		var (left, top) = (world.Corner.Column * Board.Size, world.Corner.Row * Board.Size);
		(self.Direction, self.Gani) = (_playDir, _playGani.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? _playGani[..^5] : _playGani);
		world.Swimming = PlaySurface(level).Swimming;
		world.Blocked = (x, y) => PlaySolid(level, x + left, y + top);
		world.InWater = (x, y) => level.TileTypeAt((x + left) * 16, (y + top) * 16) == 11;
		world.Animate(self.Gani, AnimationScriptOf, _playGaniStarts, string.Join(',', _playGaniParameters));
		bool[] keys = [_keyUp, _keyLeft, _keyDown, _keyRight, _keyFire, _keySword, _keyGrab];
		for (var index = 0; index < world.KeysDown.Length; index++)
			world.KeysDown[index] = index < keys.Length && keys[index];
		if (_playStrikes > 0)
		{
			_playStrikes--;
			world.StrikeBaddies(_playDir, self.X, self.Y, Math.Max(1, self.SwordPower));
		}
		if (_playMoving && !_playSaidLock)
			world.Touch(_playDir, PlayImageSize, PlayImageOpaque);
	}

	private void FirePlayWeapon(OnlineWorld world)
	{
		(world.Self.X, world.Self.Y, world.Self.Direction) = (PlayTileX - world.Corner.Column * Board.Size, PlayTileY - world.Corner.Row * Board.Size, _playDir);
		_playGrabbing = false;
		world.FireWeapon();
	}

	/// <summary>Shows and plays what the world's scripts, baddies and bombs did in a tick.</summary>
	private void HearPlayWorld(LevelDocument level, OnlineWorld world)
	{
		var (left, top) = (world.Corner.Column * Board.Size, world.Corner.Row * Board.Size);
		var sounds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		while (world.Heard.TryDequeue(out var heard))
			sounds.Add(heard.Name);
		while (world.Detonations.TryDequeue(out var sound))
			sounds.Add(sound);
		if (world.BombSounds > 0)
			sounds.Add("put.wav");
		if (world.Splashes > 0)
			sounds.Add("water.wav");
		if (world.ItemSounds > 0)
			sounds.Add("item.wav");
		(world.BombSounds, world.Splashes, world.ItemSounds) = (0, 0, 0);
		foreach (var sound in sounds)
			if (sound != "")
				PlaySoundNamed(sound, 1);
		while (world.NewFlames.TryDequeue(out var flame))
			for (var corner = 0; corner < 4; corner++)
				BreakPlayLift((flame.X + left + 0.5 + corner % 2) * 16, (flame.Y + top + 0.5 + corner / 2) * 16);
		while (world.Animations.TryDequeue(out var animation))
		{
			var parts = animation.Split(',');
			if (parts[0].Trim() == "")
				continue;
			_playGaniParameters = [.. parts.Skip(1).Select(part => part.Trim())];
			_playActing = true;
			_playGani = "";
			SetPlayGani(parts[0].Trim(), true);
		}
		if (world.Turned is { } turned)
			(_playDir, world.Turned) = (turned & 3, null);
		if (world.CarryTaken)
			(_playCarrying, world.CarryTaken) = ("", false);
		if (world.Frozen > 0)
			world.Frozen--;
		if (world.SparkTicks >= 0)
			world.SparkTicks--;
		if (world.LettersFile != "" && world.LettersFile != _playLettersFile && PlayImage(world.LettersFile) is { } letters)
			(_playLettersFile, _playLetters) = (world.LettersFile, letters);
		while (world.Spoke.TryDequeue(out var line))
			(_playChatMsg, _playChatTimer) = (line, 5);
		if (world.Said is { } said)
		{
			world.Said = null;
			if (!_playSignOpen && OpenPlaySign(said))
				_playSaidLock = true;
		}
		while (world.Warps.TryDequeue(out var warp))
			TriggerPlayLink(new LevelObject { Type = LevelObjectKind.Link, NextLevel = warp.Level, NextX = warp.X.ToString(System.Globalization.CultureInfo.InvariantCulture), NextY = warp.Y.ToString(System.Globalization.CultureInfo.InvariantCulture) });
	}

	/// <summary>Breaks the bush or sign at a point of the level, to grow back later.</summary>
	private bool BreakPlayLift(double x, double y)
	{
		var (found, type) = FindPlayLift(x, y, false);
		if (found is null || type is not ("bush" or "sign"))
			return false;
		var lift = found with { At = _playNow.AddSeconds(12) };
		ApplyPlayLift(lift, lift.Replacement);
		_playLifts.Add(lift);
		SpawnPlayLeaps(lift.X * 16 + 16, lift.Y * 16 + 16, type);
		PlaySoundNamed("crush.wav", 1);
		return true;
	}

	/// <summary>Draws a numbered sprite of a sheet at a place in tiles.</summary>
	private static void DrawPlaySheet(UiContext c, RectI r, LevelDocument level, PixelImage? sheet, int sprite, double x, double y, double zoom, int shift = 0)
	{
		var (sx, sy, width, height) = StateSprites.Source(sprite);
		if (sheet is null || width == 0)
			return;
		var at = new PointI(r.Min.X + level.PanX + (int)(x * 16 * zoom), r.Min.Y + level.PanY + (int)(y * 16 * zoom));
		c.DrawSubImage(sheet, RectI.From(sx + shift, sy, sx + shift + width, sy + height), LevelDocument.ScaledRect(RectI.From(0, 0, width, height), zoom).Add(at), true);
	}

	/// <summary>The baddies, bombs and dropped items of the entered levels, each with its depth.</summary>
	private List<(double Depth, Action Draw)> PlayActors(UiContext c, RectI r, LevelDocument level, double zoom)
	{
		var drawn = new List<(double, Action)>();
		foreach (var world in _scripts?.Worlds ?? [])
		{
			var (left, top) = (world.Corner.Column * Board.Size, world.Corner.Row * Board.Size);
			foreach (var baddy in world.Baddies.Values)
				drawn.Add(((baddy.Y + top + 2) * 16, () => DrawPlayBaddy(c, r, level, zoom, baddy, left, top)));
			foreach (var bomb in world.Bombs)
			{
				drawn.Add(((bomb.Y + top + 2) * 16, () =>
				{
					var (_, _, width, height) = StateSprites.Source(bomb.Picture);
					DrawPlaySheet(c, r, level, PlayImage("sprites.png"), ShadowSprite, bomb.X + left + 0.25, bomb.Y + top + 1.25, zoom);
					DrawPlaySheet(c, r, level, PlayImage(bomb.Kind >= 3 ? "bomb2.png" : "bomb1.png"), bomb.Picture, bomb.X + left + 1 - width / 32.0, bomb.Y + top + 1 - height / 32.0, zoom);
				}));
			}
			foreach (var item in world.Items)
			{
				var (_, _, width, height) = StateSprites.Source(item.Kind);
				if (DroppedItems.Placed(item, (uint)(width / 2 << 6 | height / 2), 0) is not { } spot)
					continue;
				drawn.Add(((item.Y + top + (item.Brief ? 3.5 : 2)) * 16, () =>
				{
					if (!item.Brief)
						DrawPlaySheet(c, r, level, PlayImage("sprites.png"), ItemShadowSprite, spot.Shadow.X + left, spot.Shadow.Y + top, zoom);
					DrawPlaySheet(c, r, level, PlayImage("sprites.png"), item.Kind, spot.Picture.X + left, spot.Picture.Y + top, zoom);
				}));
			}
		}
		return drawn;
	}

	private void DrawPlayBaddy(UiContext c, RectI r, LevelDocument level, double zoom, Actor baddy, int left, int top)
	{
		if (PlayImage(baddy.ImageName) is not null || !Art.TryBaddy(baddy.Kind, out var fallback, out var area))
		{
			baddy.Draw(new Board(), new PlayBaddyCanvas(this, c, r, level, zoom, baddy, left, top));
			return;
		}
		var at = new PointI(r.Min.X + level.PanX + (int)((baddy.X + left) * 16 * zoom), r.Min.Y + level.PanY + (int)((baddy.Y + top) * 16 * zoom));
		c.DrawSubImage(fallback, area, LevelDocument.ScaledRect(area.Sub(area.Min), zoom).Add(at), true);
	}

	/// <summary>Draws the explosions and shots over everything else on the ground.</summary>
	private void DrawPlayBlasts(UiContext c, RectI r, LevelDocument level, double zoom) => c.WithClip(r, () =>
	{
		foreach (var world in _scripts?.Worlds ?? [])
		{
			var (left, top) = (world.Corner.Column * Board.Size, world.Corner.Row * Board.Size);
			foreach (var flame in world.Flames)
				DrawPlaySheet(c, r, level, PlayImage(flame.Power >= 3 ? "bomb2.png" : "bomb1.png"), flame.Sprite, flame.X + left, flame.Y + top, zoom);
			foreach (var shot in world.Shots)
				DrawPlaySheet(c, r, level, PlayImage("sprites.png"), shot.Kind, shot.X + left, shot.Y + top, zoom, shot.PictureShift);
		}
	});

	/// <summary>Draws the pictures, texts and polygons scripts show, those under the player or those over it.</summary>
	private void DrawPlayImages(UiContext c, RectI r, LevelDocument level, double zoom, bool over)
	{
		if (_scriptWorld is not { } world)
			return;
		var (left, top) = (world.Corner.Column * Board.Size, world.Corner.Row * Board.Size);
		foreach (var host in world.DrawnThings.Concat(world.Weapons.Select(weapon => weapon.Thing)).Concat(world.AnimationsRunning).Select(thing => thing.Host))
		{
			foreach (var (number, (picture, x, y)) in host.Images)
			{
				if (host.ImagesUnder.Contains(number) == over)
					continue;
				var screen = host.ImagesOnScreen.Contains(number);
				PointI Place(double px, double py) => screen ? new PointI(r.Min.X + (int)px, r.Min.Y + (int)py) : new PointI(r.Min.X + level.PanX + (int)((px + left) * 16 * zoom), r.Min.Y + level.PanY + (int)((py + top) * 16 * zoom));
				var scale = host.ImageZoom.GetValueOrDefault(number, 1) * (screen ? 1 : zoom);
				var colour = host.ImageColours.TryGetValue(number, out var dye) ? new Rgba(dye.Red, dye.Green, dye.Blue) : White;
				var alpha = host.ImageAlpha.GetValueOrDefault(number, 1);
				if (picture.Length > 0 && PlayImage(picture) is { } image)
				{
					var source = host.ImageParts.TryGetValue(number, out var part) ? RectI.From(part.X, part.Y, part.X + part.Width, part.Y + part.Height) : image.Bounds;
					var at = Place(x, y);
					var grown = (scale - (screen ? 1 : zoom)) / 2;
					var box = RectI.From(0, 0, (int)(source.Dx * scale), (int)(source.Dy * scale)).Add(new PointI(at.X - (int)(grown * source.Dx), at.Y - (int)(grown * source.Dy)));
					c.WithOpacity(alpha, () => c.DrawSubImage(TintPlayImage(image, colour), source, box, true));
				}
				else if (picture.Length == 0 && host.ImagePolygons.TryGetValue(number, out var corners))
				{
					var points = corners.Chunk(2).Where(pair => pair.Length == 2).Select(pair => Place(pair[0], pair[1])).Select(point => ((double)point.X, (double)point.Y)).ToArray();
					if (points.Length > 2)
						c.Frame.Painter.FillPolygon(points, colour.WithAlpha((byte)(Math.Clamp(alpha, 0, 1) * 255)));
				}
				else if ((picture.StartsWith('@') ? picture.Split('@', 4)[^1] : host.ImageTexts.GetValueOrDefault(number)) is { Length: > 0 } text)
				{
					var at = Place(x, y);
					var size = 24 * scale;
					c.WithOpacity(alpha, () => c.TextFont(RectI.From(at.X, at.Y, at.X + 4096, at.Y + (int)(size * 2)), text, size, "Arial", colour, TextAlign.Start));
				}
			}
		}
	}

	private PixelImage TintPlayImage(PixelImage image, Rgba colour)
	{
		if (colour is { R: 255, G: 255, B: 255 })
			return image;
		var key = (image.Id, colour.R << 16 | colour.G << 8 | colour.B);
		if (_playTints.TryGetValue(key, out var tinted))
			return tinted;
		if (_playTints.Count >= 256)
			_playTints.Clear();
		tinted = image.Clone();
		for (var at = 0; at + 3 < tinted.Pixels.Length; at += 4)
			(tinted.Pixels[at], tinted.Pixels[at + 1], tinted.Pixels[at + 2]) = ((byte)(tinted.Pixels[at] * colour.R / 255), (byte)(tinted.Pixels[at + 1] * colour.G / 255), (byte)(tinted.Pixels[at + 2] * colour.B / 255));
		return _playTints[key] = tinted;
	}

	/// <summary>A weapon's icon: its picture, or the item sprite of the built-in weapon when the picture is missing.</summary>
	private (PixelImage Image, RectI Source)? PlayWeaponIcon(string name, string picture)
	{
		if (picture != "" && PlayImage(picture) is { } image)
			return (image, image.Bounds);
		var item = NwChest.Items.ToList().IndexOf(name.Trim().ToLowerInvariant());
		if (item < 0 || PlayImage("sprites.png") is not { } sheet)
			return null;
		var (x, y, width, height) = StateSprites.Source(DroppedItems.EffectOfKind[item]);
		return width == 0 ? null : (sheet, RectI.From(x, y, x + width, y + height));
	}

	/// <summary>Draws one baddy of an entered level.</summary>
	private sealed class PlayBaddyCanvas(ForgeEditor app, UiContext c, RectI r, LevelDocument level, double zoom, Actor baddy, int left, int top) : IActorCanvas
	{
		public int Counter => (int)((c.Frame.Now - DateTime.UnixEpoch).TotalMilliseconds / 50 % 1000000);

		public bool HasPicture(Actor actor) => app.PlayImage("wbow1.png") is not null;

		public IReadOnlyList<int> Sprites(ActorSprites table, int index) => BaddySprites.Of(table, index);

		public int Depth(Board board, double x, double y) => level.TileTypeAt((x + left) * 16, (y + top) * 16) - 6 is >= 0 and <= 3 and var depth ? depth : -1;

		public void Sprite(int id, double x, double y, SpriteOwner owner) => DrawPlaySheet(c, r, level, app.PlayImage(owner == SpriteOwner.Actor ? baddy.ImageName : owner == SpriteOwner.Picture ? "wbow1.png" : "sprites.png"), id, x + left, y + top, zoom);

		public void Text(string text, double x, double y, int color)
		{
			var at = new PointI(r.Min.X + level.PanX + (int)((x + left) * 16 * zoom), r.Min.Y + level.PanY + (int)((y + top) * 16 * zoom));
			var box = RectI.From(at.X - 300, at.Y, at.X + 300, at.Y + 20);
			c.TextFont(box.Add(new PointI(1, 1)), text, 14, "Arial", new Rgba(0, 0, 0), TextAlign.Center);
			c.TextFont(box, text, 14, "Arial", White, TextAlign.Center);
		}
	}
}
