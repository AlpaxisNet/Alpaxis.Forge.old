using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly byte[][] PlayColorRgb =
	[
		[0, 0, 0], [255, 255, 255], [255, 255, 0], [255, 173, 107], [255, 192, 203],
		[255, 0, 0], [139, 0, 0], [144, 238, 144], [0, 128, 0], [0, 100, 0],
		[173, 216, 230], [0, 0, 255], [0, 0, 139], [139, 69, 19], [255, 215, 0],
		[128, 0, 128], [64, 0, 64], [211, 211, 211], [128, 128, 128], [0, 0, 0],
	];

	private static readonly Rgba NickShadow = new(20, 40, 200);
	private static readonly Rgba White = new(0xff, 0xff, 0xff);

	private GaniDrawer? _playDrawer;
	private bool _keyLeft;
	private bool _keyRight;
	private bool _keyUp;
	private bool _keyDown;
	private bool _keyGrab;
	private bool _playInit;
	private DateTime _playStart;
	private DateTime _playNow;
	private double _playZoom = 1;
	private int _playDir = 2;
	private double _playNickTimer;
	private string _playEmoticon = "";
	private DateTime _playEmoticonUntil;
	private readonly Dictionary<string, List<(PixelImage Frame, int DelayMilliseconds)>> _emoticonFrames = [];
	private bool _playMouseTile;
	private bool _playColDebug;
	private bool _playNoclip;
	private double _playAttackTimer;
	private double _playFreezeTimer;
	private bool _playGrabbing;
	private int _playGrabDir;
	private bool _playPushing;
	private double _playPushTime;
	private double _playPushHold;
	private bool _playMoving;
	private bool _playMoveWasDown;
	private double _playTouchTimer;
	private int _playNpcLock = -1;
	private bool _playChatOpen;
	private string _playChatText = "";
	private List<string> _playChatHistory = [];
	private int _playChatIdx = -1;
	private string _playChatMsg = "";
	private double _playChatTimer;
	private string _playGani = "";
	private int _playFrame;
	private double _playFrameTimer;
	private double _playFlowersTime;
	private double _playWarpCooldown;
	private HashSet<int> _playLinkActive = [];
	private Dictionary<string, Animation?> _playGaniCache = [];

	/// <summary>The animation the player plays: the name of the configured one at an index, or a default.</summary>
	private string PGani(int index, string fallback) => PlayPlayer is var p && index >= 0 && index < p.Ganis.Length && p.Ganis[index] != "" ? p.Ganis[index] : fallback;

	/// <summary>Whether the level dresses the player in the terrain look and animations.</summary>
	private bool TerrainDressed(LevelDocument? level) => Human2Terrain && level?.Terrain() is not null;

	/// <summary>The player settings play mode uses on the level being played.</summary>
	private PlayerSettings PlayPlayer => TerrainDressed(PlayingLevel) ? TerrainPlayer : Player;

	/// <summary>Puts the player's pictures into an animation's defaults and says which parts are left out.</summary>
	private static Dictionary<string, bool> DressPlayer(Animation animation, PlayerSettings player, bool terrain)
	{
		if (player.Head != "")
			animation.Defaults["HEAD"] = player.Head;
		if (player.Body != "")
			animation.Defaults["BODY"] = player.Body;
		if (player.Sword != "")
			animation.Defaults["SWORD"] = player.Sword;
		if (terrain)
		{
			animation.Defaults["ATTR5"] = "klegs0.png";
			animation.Defaults["ATTR6"] = "kmarms100.png";
			if (player.Shield != "")
				animation.Defaults["ATTR4"] = player.Shield;
		}
		else if (player.Shield != "")
			animation.Defaults["SHIELD"] = player.Shield;
		if (player.Hat != "")
			animation.Defaults["ATTR1"] = player.Hat;
		return new Dictionary<string, bool> { ["ATTR1"] = player.Hat == "", ["ATTR2"] = true, ["ATTR3"] = true, ["HORSE"] = true };
	}

	/// <summary>Turns play mode on for the active level, or off.</summary>
	private void EndPlay()
	{
		PlayMode = false;
		StopPlayScripts();
		RestorePlayLifts();
		_playSignOpen = false;
		_playChatOpen = false;
		_playChatMsg = "";
		_keyLeft = _keyRight = _keyUp = _keyDown = false;
	}

	private void TogglePlay()
	{
		if (Active < 0 || Active >= Docs.Count || Docs[Active].Kind != DocKind.Level)
			return;
		PlayMode = !PlayMode;
		if (PlayMode)
		{
			var level = Docs[Active].Level!;
			_playInit = true;
			_playZoom = level.Scale;
			_playDir = 2;
			_playNickTimer = 5;
			_playMouseTile = false;
			PlayBypass = false;
			PlayingLevel = level;
			_playGani = PGani(0, "idle.gani");
			_playFrame = 0;
			_playFrameTimer = 0;
			_playNoclip = false;
			_playAttackTimer = 0;
			_playGrabbing = _playPushing = false;
			_playPushTime = 0;
			_playCarrying = "";
			_playHidden = false;
			_playHiddenType = "";
			_playSignLines = [];
			_playSignPage = 0;
			_playSignOpen = false;
			_playMoveWasDown = false;
			_playTouchTimer = 0;
			_playNpcLock = -1;
			_playLetters = PlayImage("letters.png");
			EnterPlayLetters(level);
			_playChatOpen = false;
			_playChatText = "";
			_playChatHistory = [];
			_playChatIdx = -1;
			_playChatMsg = "";
			_playChatTimer = 0;
			_playLifts = [];
			_playThrows = [];
			_playLeaps = [];
			_playGaniCache = [];
			StartPlayScripts(level);
			_playLinkActive = [];
			_playWarpCooldown = 0;
		}
		else
		{
			StopPlayScripts();
			RestorePlayLifts();
			_playSignOpen = false;
			_playChatOpen = false;
			_playChatMsg = "";
		}
		_keyLeft = _keyRight = _keyUp = _keyDown = false;
	}

	/// <summary>Draws the play screen: the level around the player with its overlays.</summary>
	private void DrawPlay(UiContext c, RectI r)
	{
		_playArea = r;
		var level = PlayingLevel;
		if (level is null)
		{
			PlayMode = false;
			return;
		}
		StepPlay(c, level);
		var zoom = _playZoom <= 0 ? 1 : _playZoom;
		var oldPanX = level.PanX;
		var oldPanY = level.PanY;
		var oldZoom = level.Zoom;
		level.Zoom = zoom;
		var raise = (int)(PlayLift(level) * zoom);
		level.PanX = r.Dx / 2 - LevelDocument.Scaled((int)PlayX, zoom);
		level.PanY = r.Dy / 2 - LevelDocument.Scaled((int)PlayY, zoom) + raise;
		c.Fill(r, VoidColor);
		var option = new RenderOptions
		{
			ShowGrid = level.ShowGrid,
			ShowNpcs = true,
			Selection = default,
			Void = VoidColor,
			PlayFlowers = PlayFlowers,
			FlowerTime = _playFlowersTime,
			GifAnimations = GifAnimations,
			NpcOverride = _playNpcView,
			NpcOverrideArea = _playNpcArea,
			GifTime = (c.Frame.Now - DateTime.UnixEpoch).TotalSeconds,
			NickSize = NickFontSize,
			ChatSize = ChatFontSize,
			ActorDepth = PlayY + 23,
			Actor = () =>
			{
				level.PanY -= raise;
				DrawPlayPlayer(c, r, level, zoom);
				level.PanY += raise;
			},
		};
		Renderer.Render(c, r, level, option);
		DrawPlayEffects(c, r, level, zoom);
		if (_playNickTimer > 0)
			DrawPlayNick(c, r, level, zoom, raise);
		if (_playChatMsg != "")
			DrawPlayChatMessage(c, r, zoom);
		DrawPlayEmoticon(c, r, level, zoom, raise);
		DrawPlayNpcSays(c, r, level, zoom);
		if (ShowHud)
			DrawPlayHud(c, r);
		DrawPlayStatus(c, r, level, zoom);
		if (_scriptWorld is { } scripted)
		{
			var mouse = Area("playMouse").Update(c.Frame, r, PointerCursor.Default);
			scripted.Pointer = ((PlayX - 24) / 16 + (mouse.Position.X - r.Dx / 2) / (16 * zoom) - scripted.Corner.Column * 64, (PlayY - 25) / 16 + (mouse.Position.Y - r.Dy / 2) / (16 * zoom) - scripted.Corner.Row * 64);
			if (mouse.Started)
				scripted.MousePressed(mouse.Button == PointerButtons.Secondary ? "right" : "left");
		}
		var wheel = Area("playCanvas").UpdateWheel(c.Frame, r);
		if (wheel.Y != 0)
			_playZoom = LevelDocument.ZoomStep(zoom, -Math.Sign(wheel.Y));
		level.PanX = oldPanX;
		level.PanY = oldPanY;
		level.Zoom = oldZoom;
	}

	private void DrawPlayNick(UiContext c, RectI r, LevelDocument level, double zoom, int raise)
	{
		var nickBase = NickFontSize <= 0 ? 20 : NickFontSize;
		var nickSize = LevelDocument.Scaled(nickBase, zoom);
		var nick = Player.Nick == "" ? "unknown" : Player.Nick;
		var measured = c.Measure(nick, nickSize, "Tempus Sans ITC", 1 << 20, TextAlign.Start);
		var nx = r.Min.X + level.PanX + (int)(PlayX * zoom) - measured.X / 2;
		var top = r.Min.Y + level.PanY - raise + (int)((PlayY + 25.5) * zoom) - Math.Max(0, measured.Y - nickSize) * 3 / 4;
		var box = RectI.From(nx, top, nx + measured.X + 8, top + measured.Y);
		c.TextFont(RectI.From(box.Min.X + 2, box.Min.Y + 2, box.Max.X + 2, box.Max.Y + 2), nick, nickSize, "Tempus Sans ITC", NickShadow, TextAlign.Start);
		c.TextFont(box, nick, nickSize, "Tempus Sans ITC", White, TextAlign.Start);
		c.TextFont(RectI.From(box.Min.X + 1, box.Min.Y, box.Max.X + 1, box.Max.Y), nick, nickSize, "Tempus Sans ITC", White, TextAlign.Start);
	}

	private void DrawPlayChatMessage(UiContext c, RectI r, double zoom)
	{
		var size = Math.Max(8.0, ChatFontSize * zoom);
		var baseline = r.Min.Y + r.Dy / 2 - LevelDocument.Scaled(23, zoom) - 16;
		var measured = c.Measure(_playChatMsg, size, "Tempus Sans ITC", 1 << 20, TextAlign.Start);
		var ny = baseline - measured.Y;
		var nx = r.Min.X + (r.Dx - measured.X) / 2;
		c.TextFont(RectI.From(nx + 2, ny + 2, nx + measured.X + 2, ny + measured.Y + 2), _playChatMsg, size, "Tempus Sans ITC", NickShadow, TextAlign.Start);
		c.TextFont(RectI.From(nx, ny, nx + measured.X, ny + measured.Y), _playChatMsg, size, "Tempus Sans ITC", White, TextAlign.Start);
	}

	/// <summary>Reads the keys of the frame, then advances play mode by the time since the previous frame.</summary>
	private void StepPlay(UiContext c, LevelDocument level)
	{
		var now = c.Frame.Now;
		_playNow = now;
		if (_playInit)
		{
			_playInit = false;
			var titleHeight = c.DebugRects.TryGetValue("titlebar", out var bar) ? bar.Dy : 0;
			var playHeight = c.Frame.Window.Dy - titleHeight - 83;
			var playWidth = c.Frame.Window.Dx;
			var zoom = level.Scale;
			PlayX = (playWidth / 2 - level.PanX) / zoom + 24;
			PlayY = (playHeight / 2 - level.PanY) / zoom + 25;
			_playStart = now;
			c.Frame.Focus(this);
		}
		else if (c.Frame.Keys.Focus is null)
		{
			c.Frame.Focus(this);
		}
		HandlePlayKeys(c);
		if (!PlayMode)
			return;
		var dt = Math.Max(0, Math.Min(0.1, (now - _playStart).TotalSeconds));
		_playStart = now;
		UpdatePlay(level, dt);
		StepPlayScripts(dt);
	}

	private void HandlePlayKeys(UiContext c)
	{
		foreach (var key in c.Frame.Keys.TakeKeys(this))
			HandlePlayKey(key);
		foreach (var text in c.Frame.Keys.TakeTyped(this))
		{
			if (PlayMode && _playChatOpen)
			{
				foreach (var ch in text)
					if (!char.IsControl(ch))
						_playChatText += ch;
			}
		}
	}

	private void HandlePlayKey(KeyEventData key)
	{
		if ((key.Name is "[" or "{" or "]" or "}") &&(key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Shift)) == (KeyModifiers.Ctrl | KeyModifiers.Shift))
		{
			if (key.Pressed)
				TogglePerfOverlay();
			return;
		}
		if (PlayMode && !_playChatOpen && key.Pressed && (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Shift | KeyModifiers.Alt)) == KeyModifiers.Ctrl && key.Name.Length == 1 && char.IsAsciiLetter(key.Name[0]) && ChooseEmoticon(char.ToLowerInvariant(key.Name[0])) is { } emoticon)
		{
			_playEmoticon = emoticon;
			_playEmoticonUntil = emoticon.EndsWith("stay.png", StringComparison.OrdinalIgnoreCase) || emoticon.EndsWith("stay.mng", StringComparison.OrdinalIgnoreCase) ? DateTime.MaxValue : DateTime.UtcNow.AddSeconds(2.5);
			return;
		}
		if (PlayMode && HandlePlayMenuKey(key))
			return;
		if (HandleLevelKey(key) || HandleGaniKey(key) || HandleToolKey(key))
			return;
		if (_playChatOpen)
		{
			if (key.Pressed)
				HandleChatKey(key);
			return;
		}
		if (key.Pressed)
		{
			if (key.Name == KeyNames.Tab || LevelKeyIs(key, "openChat"))
			{
				OpenPlayChat();
				return;
			}
			if (LevelKeyIs(key, "debugInfo"))
			{
				_playMouseTile = !_playMouseTile;
				return;
			}
			if (LevelKeyIs(key, "debugOverlay"))
			{
				_playColDebug = !_playColDebug;
				return;
			}
			if (LevelKeyIs(key, "editBypass"))
			{
				PlayBypass = !PlayBypass;
				return;
			}
			if (key.Name == "N")
				_playNoclip = !_playNoclip;
			var reading = _playSignOpen;
			if (reading && key.Name == "M")
			{
				ClosePlaySign();
			}
			else if (reading && IsPlayActionKey(key.Name) && !_playMoveWasDown)
			{
				_playMoveWasDown = true;
				AdvancePlaySign(key.Name == KeyNames.UpArrow || key.Name == "W");
			}
			if (!reading && !(LevelKeyIs(key, "hide") && TryPlayHide()) && LevelKeyIs(key, "grab"))
				TryPlayGrab();
			if (key.Name == "F" && !reading)
			{
				_scriptWorld?.FireWeapon();
				if (_playCarrying != "")
					ThrowPlayObject();
				else if (!ObjectPickup || !TryLiftPlayObject())
					TryPlayGrab();
			}
			if (key.Name == KeyNames.Space && !reading)
			{
				if (_playCarrying != "")
					ThrowPlayObject();
				else
					StartPlayAttack();
			}
		}
		if (LevelKeyIs(key, "grab"))
			_keyGrab = key.Pressed;
		switch (key.Name)
		{
			case KeyNames.LeftArrow or "A":
				_keyLeft = key.Pressed;
				break;
			case KeyNames.RightArrow or "D":
				_keyRight = key.Pressed;
				break;
			case KeyNames.UpArrow or "W":
				_keyUp = key.Pressed;
				break;
			case KeyNames.DownArrow or "S":
				_keyDown = key.Pressed;
				break;
		}
		if (!_keyLeft && !_keyRight && !_keyUp && !_keyDown && key.Name != KeyNames.Space && key.Name != "E" && key.Name != "F")
			_playMoveWasDown = false;
		if (!key.Pressed)
			return;
		switch (key.Name)
		{
			case KeyNames.Escape:
				PlayMode = false;
				RestorePlayLifts();
				_keyLeft = _keyRight = _keyUp = _keyDown = false;
				break;
			case "F1":
				var was = ShowAbout;
				CloseModals();
				ShowAbout = !was;
				break;
		}
	}

	private void HandleChatKey(KeyEventData key)
	{
		switch (key.Name)
		{
			case KeyNames.Escape or KeyNames.Tab:
				ClosePlayChat();
				break;
			case KeyNames.Return or KeyNames.Enter:
				SubmitPlayChat();
				break;
			case KeyNames.DeleteBackward:
				if (_playChatText.Length > 0)
				{
					var keep = _playChatText.Length - 1;
					if (keep > 0 && char.IsLowSurrogate(_playChatText[keep]))
						keep--;
					_playChatText = _playChatText[..keep];
				}
				break;
			case KeyNames.UpArrow:
				if (_playChatHistory.Count > 0)
				{
					if (_playChatIdx < _playChatHistory.Count - 1)
						_playChatIdx++;
					_playChatText = _playChatHistory[_playChatIdx];
				}
				break;
			case KeyNames.DownArrow:
				if (_playChatIdx > 0)
				{
					_playChatIdx--;
					_playChatText = _playChatHistory[_playChatIdx];
				}
				else
				{
					_playChatIdx = -1;
					_playChatText = "";
				}
				break;
		}
	}

	private static bool IsPlayActionKey(string name) => name is KeyNames.LeftArrow or KeyNames.RightArrow or KeyNames.UpArrow or KeyNames.DownArrow or "W" or "A" or "S" or "D" or KeyNames.Space or "E" or "F";

	/// <summary>Advances the player, timers and animation of play mode by dt seconds.</summary>
	private void UpdatePlay(LevelDocument level, double dt)
	{
		var speed = 192.0;
		var dx = 0.0;
		var dy = 0.0;
		var pulling = HoldPlayGrab();
		if (!_playSignOpen && _playAttackTimer <= 0 && !_playGrabbing)
		{
			if (_keyLeft)
			{
				dx -= 1;
				_playDir = 1;
			}
			if (_keyRight)
			{
				dx += 1;
				_playDir = 3;
			}
			if (_keyUp)
			{
				dy -= 1;
				_playDir = 0;
			}
			if (_keyDown)
			{
				dy += 1;
				_playDir = 2;
			}
		}
		if (dx != 0 && dy != 0)
		{
			dx *= 0.70710678;
			dy *= 0.70710678;
		}
		var (_, _, surfaceSpeed) = PlaySurface(level);
		speed *= surfaceSpeed;
		dx *= speed * dt;
		dy *= speed * dt;
		_playMoving = dx != 0 || dy != 0;
		if (_playHidden)
		{
			dx *= 0.55;
			dy *= 0.55;
		}
		if (_playFreezeTimer > 0)
		{
			_playFreezeTimer -= dt;
			if (_playFreezeTimer < 0)
				_playFreezeTimer = 0;
		}
		if (_playAttackTimer > 0)
		{
			_playAttackTimer -= dt;
			if (_playAttackTimer <= 0)
				_playAttackTimer = 0;
		}
		var moving = dx != 0 || dy != 0;
		var blocked = false;
		if (moving && !_playSignOpen && _playFreezeTimer <= 0)
		{
			var oldX = PlayX;
			var oldY = PlayY;
			if (dx != 0)
			{
				if (CanPlayMove(level, PlayX + dx, PlayY))
				{
					CornerSlide(level, dx, 0, true, dx, dy);
					PlayX += dx;
				}
				else
				{
					CornerSlide(level, dx, 0, false, dx, dy);
				}
			}
			if (dy != 0)
			{
				if (CanPlayMove(level, PlayX, PlayY + dy))
				{
					CornerSlide(level, 0, dy, true, dx, dy);
					PlayY += dy;
				}
				else if (!CornerSlide(level, 0, dy, false, dx, dy))
				{
					var pixel = Math.CopySign(1, dy);
					for (var step = Math.Abs(dy); step >= 1 && CanPlayMove(level, PlayX, PlayY + pixel); step--)
						PlayY += pixel;
				}
			}
			if (PlayX == oldX && PlayY == oldY)
			{
				_playMoving = false;
				blocked = true;
			}
			PlayX = Math.Clamp(PlayX, 16, level.Level.Width * 16 - 16);
			PlayY = Math.Clamp(PlayY, 16, level.Level.Height * 16 - 16);
			if (dy < 0)
				TouchPlaySign(level);
			TouchPlayNpc(level);
			CheckPlayLinks(level, moving);
		}
		if (_playSignOpen)
			_playMoving = _playGrabbing = _playPushing = pulling = false;
		UpdatePush(blocked, dt);
		UpdatePlayLift(dt);
		SelectPlayGani(level, pulling);
		UpdatePlayEffects(level, dt);
		if (PlayFlowers)
			_playFlowersTime += dt;
		if (!_keyLeft && !_keyRight && !_keyUp && !_keyDown)
		{
			_playMoveWasDown = false;
			if (!_playSignOpen)
				_playNpcLock = -1;
		}
		if (_playNickTimer > 0)
			_playNickTimer -= dt;
		if (_playWarpCooldown > 0)
			_playWarpCooldown -= dt;
		if (_playChatTimer > 0)
		{
			_playChatTimer -= dt;
			if (_playChatTimer <= 0)
				_playChatMsg = "";
		}
		AdvancePlayGani(dt);
	}

	/// <summary>Draws the player on the level, with the object it carries or hides in.</summary>
	private void DrawPlayPlayer(UiContext c, RectI canvas, LevelDocument level, double zoom)
	{
		var animation = PlayGaniAnim();
		if (animation is null)
			return;
		var skip = DressPlayer(animation, PlayPlayer, TerrainDressed(level));
		var sx = canvas.Min.X + level.PanX + (int)((PlayX - 24) * zoom);
		var sy = canvas.Min.Y + level.PanY + (int)((PlayY - 25) * zoom);
		_playSignTop = sy + LevelDocument.Scaled(48, zoom);
		_playDrawer ??= new GaniDrawer(new GaniRenderer(Assets));
		_playDrawer.RenderAt(c, sx, sy, animation, _playFrame, _playDir, zoom, skip);
		if (_playHidden)
		{
			var shake = 0;
			if (_playMoving)
				shake = new[] { -1, 0, 1, 0 }[(int)((long)(c.Frame.Now - DateTime.UnixEpoch).TotalMilliseconds / 70 % 4)];
			DrawPlayLiftSprite(c, canvas, level, _playHiddenType, PlayX - 16 + shake, PlayY - 9, zoom);
		}
		else if (_playCarrying != "")
		{
			var (x, y) = CarriedPosition();
			DrawPlayLiftSprite(c, canvas, level, _playCarrying, x, y, zoom);
		}
	}

	/// <summary>The colours the player's colour names stand for, or null when none is set.</summary>
	public Rgba[]? PlayColors()
	{
		var output = new Rgba[5];
		var any = false;
		for (var index = 0; index < 5 && index < PlayPlayer.Colors.Length; index++)
		{
			var name = (PlayPlayer.Colors[index] ?? "").Trim().ToLowerInvariant();
			if (name == "")
				continue;
			var found = -1;
			for (var candidate = 0; candidate < PlayerColorNames.Length; candidate++)
			{
				if (PlayerColorNames[candidate].ToLowerInvariant() == name)
				{
					found = candidate;
					break;
				}
			}
			if (found > 0 && found < PlayColorRgb.Length)
			{
				var rgb = PlayColorRgb[found];
				output[index] = new Rgba(rgb[0], rgb[1], rgb[2], 255);
				any = true;
			}
		}
		return any ? output : null;
	}

	private Animation? PlayGaniAnim()
	{
		if (_playGani == "")
			_playGani = PGani(0, "idle.gani");
		if (_playGaniCache.TryGetValue(_playGani, out var cached))
			return cached;
		var name = _playGani.EndsWith(".gani", StringComparison.Ordinal) ? _playGani : _playGani + ".gani";
		Animation? animation = null;
		if (Human2Terrain && PlayingLevel?.Terrain() is not null && !name.StartsWith("human2_", StringComparison.Ordinal) && Assets.Read("ganis/human2_" + name) is { } human)
			animation = Animation.Parse(human);
		else if (Assets.Read("ganis/" + name) is { } data)
			animation = Animation.Parse(data);
		if (animation is null && name != "idle.gani" && Assets.Read("ganis/idle.gani") is { } fallback)
			animation = Animation.Parse(fallback);
		_playGaniCache[_playGani] = animation;
		return animation;
	}

	private void SetPlayGani(string name)
	{
		if (_playGani == name)
			return;
		_playGani = name;
		_playFrame = 0;
		_playFrameTimer = 0;
	}

	private void AdvancePlayGani(double dt)
	{
		var animation = PlayGaniAnim();
		if (animation is null || animation.Frames.Count == 0)
			return;
		_playFrameTimer += dt;
		for (var safety = 0; safety < 8; safety++)
		{
			if (_playFrame < 0 || _playFrame >= animation.Frames.Count)
				_playFrame = 0;
			var duration = animation.Frames[_playFrame].Duration / 1000.0;
			if (duration < 1.0 / 120)
				duration = 1.0 / 120;
			if (_playFrameTimer < duration)
				break;
			_playFrameTimer -= duration;
			var next = _playFrame + 1;
			if (next >= animation.Frames.Count)
			{
				if (animation.NextAni != "")
				{
					SetPlayGani(animation.NextAni);
					return;
				}
				if (animation.Loop)
					_playFrame = 0;
			}
			else
			{
				_playFrame = next;
			}
			if (_playFrame >= 0 && _playFrame < animation.Frames.Count && animation.Frames[_playFrame].Sounds.Count > 0)
				PlaySoundNamed(animation.Frames[_playFrame].Sounds[0].FileName, 1);
		}
	}

	/// <summary>Draws the debug overlay and the status line at the bottom left.</summary>
	private string? ChooseEmoticon(char key)
	{
		var prefix = "emoticon_" + key;
		foreach (var file in Assets.ListFiles("images"))
		{
			var name = System.IO.Path.GetFileName(file);
			if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".mng", StringComparison.OrdinalIgnoreCase)))
				return name;
		}
		return null;
	}

	private void DrawPlayEmoticon(UiContext c, RectI r, LevelDocument level, double zoom, int raise)
	{
		if (_playEmoticon == "")
			return;
		if (DateTime.UtcNow >= _playEmoticonUntil)
		{
			_playEmoticon = "";
			return;
		}
		if (!_emoticonFrames.TryGetValue(_playEmoticon, out var frames))
			_emoticonFrames[_playEmoticon] = frames = Assets.Read("images/" + _playEmoticon) is { } bytes ? MngReader.Read(bytes) : [];
		if (frames.Count == 0)
			return;
		var total = 0;
		foreach (var f in frames)
			total += f.DelayMilliseconds;
		var at = (int)(c.Frame.Now - DateTime.UnixEpoch).TotalMilliseconds % Math.Max(1, total);
		var shown = frames[^1].Frame;
		foreach (var f in frames)
		{
			if (at < f.DelayMilliseconds)
			{
				shown = f.Frame;
				break;
			}
			at -= f.DelayMilliseconds;
		}
		var w = LevelDocument.Scaled(shown.Width, zoom);
		var h = LevelDocument.Scaled(shown.Height, zoom);
		var x = r.Min.X + level.PanX + (int)(PlayX * zoom) - w / 2;
		var y = r.Min.Y + level.PanY - raise + (int)((PlayY - 25) * zoom) - h;
		c.DrawSubImage(shown, shown.Bounds, RectI.From(x, y, x + w, y + h), true);
		c.Invalidate();
	}

	private void DrawPlayHud(UiContext c, RectI r)
	{
		if (Assets.Image("images/state.png") is not { } sheet)
			return;
		var self = _scriptWorld?.Self;
		var hud = self is null ? new HudState { Width = r.Dx } : new HudState { Width = r.Dx, Rupees = self.Rupees, Bombs = self.Bombs, Darts = self.Arrows, MaxHearts = self.MaxHearts, Hearts = self.HalfHearts / 2.0 };
		foreach (var p in HudLayout.Counters(hud))
			if (p.Width > 0)
				c.DrawSubImage(sheet, RectI.From(p.SourceX, p.SourceY, p.SourceX + p.Width, p.SourceY + p.Height), RectI.From(r.Min.X + p.X, r.Min.Y + p.Y, r.Min.X + p.X + p.Width, r.Min.Y + p.Y + p.Height), true);
		if (PlayerImage(self?.Sword is { Length: > 0 } worn ? worn : Player.Sword) is { } sword)
		{
			var sx = r.Min.X + 0xf + 0x41 + 0x19;
			var sy = r.Min.Y + 0xf + 0x10;
			c.DrawSubImage(sword, RectI.From(118, 0, 128, 22), RectI.From(sx + 1, sy + 1, sx + 11, sy + 23), true);
			var power = (self?.SwordPower ?? 1).ToString(CultureInfo.InvariantCulture);
			c.TextFont(RectI.From(sx + 21, sy + 1, sx + 61, sy + 25), power, 14, "Arial", new Rgba(0, 0, 0), TextAlign.Start);
			c.TextFont(RectI.From(sx + 20, sy, sx + 60, sy + 24), power, 14, "Arial", new Rgba(255, 255, 255), TextAlign.Start);
		}
		if (_scriptWorld is { SelectedWeapon: >= 0 } held && held.SelectedWeapon < held.Weapons.Count && (Assets.Image("images/" + held.Weapons[held.SelectedWeapon].Image) ?? Assets.Image(held.Weapons[held.SelectedWeapon].Image)) is { } weapon)
			c.DrawImage(weapon, RectI.From(r.Min.X + 0xf + 0x9b, r.Min.Y + 0xf + 0x1e - weapon.Height / 2, r.Min.X + 0xf + 0x9b + weapon.Width, r.Min.Y + 0xf + 0x1e + weapon.Height - weapon.Height / 2), true);
		foreach (var label in HudLayout.Labels(hud, PlayKeyName))
			c.TextFont(RectI.From(r.Min.X + label.X, r.Min.Y + label.Y, r.Min.X + label.X + 200, r.Min.Y + label.Y + label.Size * 2), label.Text, (int)(label.Size * 0.9), "Arial", label.White ? new Rgba(255, 255, 255) : new Rgba(0, 0, 0), TextAlign.Start);
	}

	private void DrawPlayStatus(UiContext c, RectI canvas, LevelDocument level, double zoom)
	{
		var extra = DrawPlayDebug(c, canvas, level, zoom);
		var noclip = _playNoclip ? "ON" : "OFF";
		if (PlayBypass)
			noclip += " EDIT";
		var debug = string.Create(CultureInfo.InvariantCulture, $"tile:{level.TileTypeAt(PlayX, PlayY + 7)} x:{(PlayX - 24) / 16:F2} y:{(PlayY - 25) / 16:F2} noclip:{noclip}") + extra;
		var width = c.Measure(debug, 13, "monospace", 1 << 20, TextAlign.Start).X;
		c.Fill(RectI.From(canvas.Min.X + 6, canvas.Max.Y - 22, canvas.Min.X + 6 + width + 8, canvas.Max.Y - 6), new Rgba(0, 0, 0, 153));
		c.TextFont(RectI.From(canvas.Min.X + 10, canvas.Max.Y - 20, canvas.Max.X, canvas.Max.Y), debug, 13, "monospace", new Rgba(0xaa, 0xee, 0xff), TextAlign.Start);
	}
}
