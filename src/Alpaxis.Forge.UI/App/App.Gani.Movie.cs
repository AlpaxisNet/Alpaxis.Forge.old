using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The text shown for an empty default image of a movie actor.</summary>
	public const string MovieEmptyDefault = "__movie_empty__";

	private static readonly Dictionary<string, List<(string Key, string Value)>> MovieTokenCache = [];

	private static readonly Regex MovieNamedAni = new("^(cn_|idle|walk|walkslow|sit|sleep|carry|carrystill|dead|corpse|sword|grab|read|gnome|knight|vamp|death|graal|warp|burning)", RegexOptions.Compiled);

	private static readonly Dictionary<string, string> MovieDefaultKeys = BuildMovieDefaultKeys();

	private readonly Dictionary<string, Animation?> _movieGanis = [];

	private static Dictionary<string, string> BuildMovieDefaultKeys()
	{
		var result = new Dictionary<string, string> { ["head"] = "HEAD", ["body"] = "BODY", ["sword"] = "SWORD", ["shield"] = "SHIELD", ["horse"] = "HORSE" };
		for (var n = 1; n <= 30; n++)
		{
			foreach (var prefix in new[] { "attr", "param" })
			{
				var key = prefix + n.ToString(CultureInfo.InvariantCulture);
				result[key] = key.ToUpperInvariant();
			}
		}
		return result;
	}

	/// <summary>Splits a comma separated movie state, keeping quoted values whole.</summary>
	public static List<string> SplitMovieTokens(string raw)
	{
		var result = new List<string>();
		var quoted = false;
		var start = 0;
		for (var i = 0; i < raw.Length; i++)
		{
			if (raw[i] == '"')
			{
				quoted = !quoted;
			}
			else if (raw[i] == ',' && !quoted)
			{
				result.Add(raw[start..i]);
				start = i + 1;
			}
		}
		result.Add(raw[start..]);
		return result;
	}

	/// <summary>The key of one token.</summary>
	public static string MovieTokenKey(string token)
	{
		var index = token.IndexOf('=', StringComparison.Ordinal);
		return (index >= 0 ? token[..index] : token).Trim().ToLowerInvariant();
	}

	/// <summary>The value of one token, unquoted.</summary>
	public static string MovieTokenValue(string token)
	{
		var index = token.IndexOf('=', StringComparison.Ordinal);
		if (index < 0)
			return "";
		var value = token[(index + 1)..].Trim();
		if (value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"'))
			value = value[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
		return value;
	}

	/// <summary>Parses a movie state once and reuses the result; callers must not change it.</summary>
	public static List<(string Key, string Value)> MovieTokens(string raw)
	{
		lock (MovieTokenCache)
		{
			if (MovieTokenCache.TryGetValue(raw, out var cached))
				return cached;
			var tokens = SplitMovieTokens(raw).Select(token => (MovieTokenKey(token), MovieTokenValue(token))).ToList();
			if (MovieTokenCache.Count >= 16384)
				MovieTokenCache.Clear();
			MovieTokenCache[raw] = tokens;
			return tokens;
		}
	}

	/// <summary>The value of a key in a movie state.</summary>
	public static string MovieGet(string raw, string key)
	{
		key = key.ToLowerInvariant();
		foreach (var (tokenKey, value) in MovieTokens(raw))
		{
			if (tokenKey == key)
				return value;
		}
		return "";
	}

	/// <summary>Quotes a value when it holds a quote or a comma.</summary>
	public static string MovieQuote(string value) => value.AsSpan().IndexOfAny('"', ',') >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;

	/// <summary>Updates or appends a token, keeping the order of the others.</summary>
	public static string MovieSet(string raw, string key, string value)
	{
		key = key.ToLowerInvariant();
		var tokens = new List<string>();
		foreach (var token in SplitMovieTokens(raw))
		{
			if (token.Trim() == "" || MovieTokenKey(token) == key)
				continue;
			tokens.Add(token.Trim());
		}
		if (value != "")
			tokens.Add(key + "=" + MovieQuote(value));
		return string.Join(',', tokens);
	}

	/// <summary>A flag of a movie state.</summary>
	public static bool MovieBool(string raw, string key, bool fallback)
	{
		var value = MovieGet(raw, key);
		return value == "" ? fallback : value == "true";
	}

	/// <summary>A number of a movie state.</summary>
	public static double MovieFloat(string raw, string key, double fallback)
	{
		var value = MovieGet(raw, key);
		if (value == "")
			return fallback;
		return double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : fallback;
	}

	private static bool MovieOn(string? value) => value is "true" or "1";

	private static string MovieKindLabel(string kind) => kind.ToUpperInvariant() switch
	{
		"TEXT" => "Text",
		"SPRITE" => "Sprite",
		"SOUND" => "Sound",
		_ => "Actor",
	};

	private static string S(Dictionary<string, string> state, string key) => state.GetValueOrDefault(key) ?? "";

	/// <summary>The movie item with an id, or null.</summary>
	public static MovieItem? MovieItemById(Animation? animation, int id) => animation?.MovieItems.Find(item => item.Id == id);

	/// <summary>The selected movie item; the first one when the selection is gone.</summary>
	public static MovieItem? MovieSelectedItem(Animation animation, GaniView view)
	{
		if (view.MovieSel < 0)
			return null;
		var item = MovieItemById(animation, view.MovieSel);
		if (item is null && animation.MovieItems.Count > 0)
		{
			view.MovieSel = animation.MovieItems[0].Id;
			return animation.MovieItems[0];
		}
		return item;
	}

	/// <summary>Adds an actor, text, sprite or sound item at the current frame.</summary>
	public void MovieAddItem(Animation animation, GaniView view, string kind)
	{
		GaniSnapshot(animation, view);
		var id = 0;
		foreach (var item in animation.MovieItems)
		{
			if (item.Id >= id)
				id = item.Id + 1;
		}
		var name = (kind == "TEXT" ? "Text" : "Actor") + id.ToString(CultureInfo.InvariantCulture);
		var state = "name=" + MovieQuote(name) + ",dir=2,layer=1,visible=true";
		if (kind == "TEXT")
		{
			state += ",dx=0,dy=-32,text=text,font=Tempus Sans ITC,color=FFFFFF,zoom=1,wordwrap=true,shaded=true";
		}
		else
		{
			state += ",dx=-16,dy=-24,ani=idle,chat=";
			if (kind == "SPRITE")
				state += ",sprite #=0";
			if (kind == "SOUND")
				state += ",file=";
		}
		animation.MovieItems.Add(new MovieItem { Id = id, Kind = kind, Name = name, Frames = new Dictionary<int, string> { [view.Frame] = state } });
		view.MovieSel = id;
		view.MovieInputs = [];
		animation.Movie = true;
		if (animation.FrameCount <= 0)
			animation.FrameCount = 100;
		GaniDirtyNow();
	}

	/// <summary>Deletes the selected movie item.</summary>
	public void MovieDeleteSelected(Animation animation, GaniView view)
	{
		var item = MovieSelectedItem(animation, view);
		if (item is null)
			return;
		GaniSnapshot(animation, view);
		animation.MovieItems.RemoveAll(each => each.Id == item.Id);
		view.MovieSel = -1;
		GaniDirtyNow();
	}

	/// <summary>Moves to the previous or next key of the selected item.</summary>
	public void MovieKeyNav(Animation animation, GaniView view, int direction)
	{
		var item = MovieSelectedItem(animation, view);
		if (item is null)
			return;
		var ids = item.MovieFrameIds();
		if (direction < 0)
		{
			for (var i = ids.Count - 1; i >= 0; i--)
			{
				if (ids[i] < view.Frame)
				{
					view.Frame = ids[i];
					return;
				}
			}
			return;
		}
		foreach (var id in ids)
		{
			if (id > view.Frame)
			{
				view.Frame = id;
				return;
			}
		}
	}

	/// <summary>Writes a key with the full state at the current frame.</summary>
	public void MovieAddKey(Animation animation, GaniView view)
	{
		var item = MovieSelectedItem(animation, view);
		if (item is null)
			return;
		GaniSnapshot(animation, view);
		var (state, dx, dy) = MovieState(item, view.Frame);
		static string Bool(bool value) => value ? "true" : "false";
		static string Whole(double value) => Math.Round(value, MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture);
		var pairs = new List<(string, string)> { ("visible", Bool(MovieOn(S(state, "visible")))), ("dx", Whole(dx)), ("dy", Whole(dy)), ("layer", FirstNonEmpty(S(state, "layer"), "1")) };
		if (item.Kind.Equals("TEXT", StringComparison.OrdinalIgnoreCase))
		{
			pairs.Add(("text", S(state, "text")));
			pairs.Add(("font", S(state, "font")));
			pairs.Add(("color", FirstNonEmpty(S(state, "color"), "FFFFFF")));
			pairs.Add(("zoom", FirstNonEmpty(S(state, "zoom"), "1")));
			foreach (var key in new[] { "bold", "italic", "centered", "rightaligned", "underline", "strikeout", "wordwrap", "shaded" })
				pairs.Add((key, Bool(MovieOn(S(state, key)))));
		}
		else
		{
			pairs.Add(("ani", S(state, "ani")));
			pairs.Add(("chat", S(state, "chat")));
			pairs.Add(("dir", FirstNonEmpty(S(state, "dir"), "2")));
		}
		switch (item.Kind.ToUpperInvariant())
		{
			case "SPRITE":
				pairs.Add(("sprite #", FirstNonEmpty(S(state, "sprite #"), "0")));
				break;
			case "SOUND":
				pairs.Add(("file", S(state, "file")));
				break;
		}
		var raw = item.Frames.GetValueOrDefault(view.Frame) ?? "";
		foreach (var (key, value) in pairs)
			raw = MovieSet(raw, key, value);
		item.Frames[view.Frame] = raw;
		GaniDirtyNow();
	}

	/// <summary>Deletes the key of the selected item at the current frame.</summary>
	public void MovieDeleteKey(Animation animation, GaniView view)
	{
		var item = MovieSelectedItem(animation, view);
		if (item is null || !item.Frames.ContainsKey(view.Frame))
			return;
		GaniSnapshot(animation, view);
		item.Frames.Remove(view.Frame);
		GaniDirtyNow();
	}

	/// <summary>Asks before switching between sprite mode and movie mode.</summary>
	private void ConfirmAction(string message, Action yes) => AskConfirm(message, false, yes);

	/// <summary>Switches to movie mode, or back to sprite mode, after the user confirms.</summary>
	public void ToggleGaniMovie(Animation animation, GaniView view, Doc doc)
	{
		var toMovie = !animation.Movie;
		var message = toMovie ? "Switching to movie mode will remove all frame sprites. Continue?" : "Switching to sprite mode will remove all actors. Continue?";
		ConfirmAction(message, () =>
		{
			GaniSnapshot(animation, view);
			animation.Movie = toMovie;
			animation.SingleDir = false;
			if (toMovie)
			{
				animation.FrameCount = Math.Max(100, animation.Frames.Count);
				foreach (var frame in animation.Frames)
					frame.Dirs = [[], [], [], []];
				view.Frame = 0;
				view.MovieSel = -1;
				if (view.MovieInputs.TryGetValue("frames", out var input))
					input.SetText(animation.FrameCount.ToString(CultureInfo.InvariantCulture));
				if (animation.MovieItems.Count == 0)
				{
					animation.MovieItems.Add(new MovieItem { Id = 0, Kind = "CHAR", Name = "Actor0", Frames = new Dictionary<int, string> { [0] = "name=Actor0,dir=2,layer=1,visible=true,dx=-16,dy=-24,ani=idle" } });
					view.MovieSel = 0;
				}
			}
			else
			{
				animation.MovieItems = [];
				view.MovieSel = -1;
			}
			MarkGaniDirty(doc);
		});
	}

	private void GaniMoviePrompt(Doc doc)
	{
		var (animation, view, _) = ActiveGani();
		if (animation is not null && view is not null)
			ToggleGaniMovie(animation, view, doc);
	}

	/// <summary>The raw state of an item in force at a frame.</summary>
	public static string MovieStateRaw(MovieItem? item, int frame)
	{
		if (item is null)
			return "";
		if (item.Frames.TryGetValue(frame, out var raw))
			return raw;
		var previous = -1;
		foreach (var id in item.Frames.Keys)
		{
			if (id <= frame && id > previous)
				previous = id;
		}
		return previous >= 0 ? item.Frames[previous] : "";
	}

	/// <summary>The state of an item at a frame: positions are interpolated between neighbouring keys, the rest comes from the key before.</summary>
	public static (Dictionary<string, string> State, double Dx, double Dy) MovieState(MovieItem item, int frame) => MovieStateAt(item, frame);

	/// <summary>The state of an item at a fractional playback frame.</summary>
	public static (Dictionary<string, string> State, double Dx, double Dy) MovieStateAt(MovieItem item, double frame)
	{
		var state = new Dictionary<string, string> { ["visible"] = "false" };
		var previous = new Dictionary<string, int>();
		var next = new Dictionary<string, int>();
		foreach (var id in item.MovieFrameIds())
		{
			foreach (var (key, value) in MovieTokens(item.Frames[id]))
			{
				if (key == "")
					continue;
				if (id <= frame)
				{
					state[key] = value;
					previous[key] = id;
				}
				else if (!next.ContainsKey(key))
				{
					next[key] = id;
				}
			}
		}
		double Between(string key, string source)
		{
			if (!previous.TryGetValue(source, out var from))
				return 0;
			var value = MovieFloat(item.Frames[from], key, 0);
			if (next.TryGetValue(source, out var to))
				value += Math.Floor((frame - from) * (MovieFloat(item.Frames[to], key, 0) - value) / (to - from));
			return value;
		}
		var dx = Between("dx", "dx");
		var dy = Between("dy", "dx");
		if (previous.TryGetValue("zoom", out var zoomFrom))
		{
			var zoom = MovieFloat(item.Frames[zoomFrom], "zoom", 1);
			if (next.TryGetValue("zoom", out var zoomTo))
			{
				zoom += (MovieFloat(item.Frames[zoomTo], "zoom", 1) - zoom) * (frame - zoomFrom) / (zoomTo - zoomFrom);
				state["zoom"] = zoom.ToString("R", CultureInfo.InvariantCulture);
			}
		}
		return (state, dx, dy);
	}

	/// <summary>The animation an actor plays, loaded once; null when there is none.</summary>
	public Animation? MovieAni(string name)
	{
		var key = name.Trim().ToLowerInvariant();
		if (key == "")
			key = "idle";
		if (!key.EndsWith(".gani", StringComparison.Ordinal))
			key += ".gani";
		if (_movieGanis.TryGetValue(key, out var cached))
			return cached;
		Animation? animation = null;
		foreach (var candidate in new[] { key, key.StartsWith("cn_", StringComparison.Ordinal) ? key[3..] : key })
		{
			if (animation is null && Assets.ReadWorkspace(candidate) is { } data)
				animation = Animation.Parse(data);
		}
		if (animation is null && Assets.Read("ganis/" + key) is { } bundled)
			animation = Animation.Parse(bundled);
		if (animation is null && key.StartsWith("cn_", StringComparison.Ordinal) && Assets.Read("ganis/" + key[3..]) is { } trimmed)
			animation = Animation.Parse(trimmed);
		_movieGanis[key] = animation;
		return animation;
	}

	/// <summary>Reads a colour written as hex or as a name.</summary>
	public static Rgba ParseMovieColor(string text)
	{
		text = text.Trim();
		if (text.StartsWith('#'))
			text = text[1..];
		if (text.StartsWith("0x", StringComparison.Ordinal))
			text = text[2..];
		text = text.Trim();
		if (text.Length == 6 && int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
			return new Rgba((byte)(value >> 16), (byte)(value >> 8), (byte)value);
		return text.ToLowerInvariant() switch
		{
			"red" => new Rgba(255, 0, 0),
			"green" => new Rgba(0, 128, 0),
			"blue" => new Rgba(0, 0, 255),
			"yellow" => new Rgba(255, 255, 0),
			"black" => new Rgba(0, 0, 0),
			_ => new Rgba(255, 255, 255),
		};
	}

	private static int MovieDragDirection(int previous, int mx, int my)
	{
		var ax = Math.Abs(mx);
		var ay = Math.Abs(my);
		if (ax < 2 && ay < 2)
			return previous;
		if (ax >= ay + 2)
			return mx < 0 ? 1 : 3;
		if (ay >= ax + 2)
			return my < 0 ? 0 : 2;
		return previous;
	}

	/// <summary>Writes the dragged position, the facing direction and the walk animation.</summary>
	private void MovieDragApply(MovieItem item, GaniView view, PointI pos, double zoom)
	{
		var dx = Math.Floor(0.5 + view.MovieDragBaseX + (pos.X - view.MovieDragStart.X) / zoom);
		var dy = Math.Floor(0.5 + view.MovieDragBaseY + (pos.Y - view.MovieDragStart.Y) / zoom);
		var (state, _, _) = MovieState(item, view.Frame);
		var dir = 2;
		if (state.TryGetValue("dir", out var text))
			int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out dir);
		var mx = (int)(dx - view.MovieDragLastX);
		var my = (int)(dy - view.MovieDragLastY);
		dir = MovieDragDirection(dir, mx, my);
		var ani = S(state, "ani");
		if (!MovieAutoOff && item.Kind.Equals("CHAR", StringComparison.OrdinalIgnoreCase) && (Math.Abs(mx) >= 2 || Math.Abs(my) >= 2))
			ani = "walk";
		if (ani == "")
			ani = "idle";
		var raw = MovieSet(item.Frames.GetValueOrDefault(view.Frame) ?? "", "dx", Math.Round(dx, MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture));
		raw = MovieSet(raw, "dy", Math.Round(dy, MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture));
		raw = MovieSet(raw, "dir", dir.ToString(CultureInfo.InvariantCulture));
		raw = MovieSet(raw, "ani", ani);
		item.Frames[view.Frame] = raw;
		GaniRevision++;
		view.MovieDragLastX = dx;
		view.MovieDragLastY = dy;
	}

	private static int MovieTextSize(Dictionary<string, string> state, int viewZoom)
	{
		var zoom = 1.0;
		if (state.TryGetValue("zoom", out var text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
			zoom = parsed;
		return Math.Max(1, (int)(20 * zoom * viewZoom));
	}

	private static string MovieFontFamily(string font, string fallback)
	{
		switch (font)
		{
			case "":
			case "Tempus Sans ITC":
			case "TempusSansITC":
				return "TempusSansITC";
			case "PressStart2P":
			case "Silkscreen":
			case "chevyray":
			case "chevyrayOeuf":
				return font;
		}
		return fallback == "" ? "TempusSansITC" : fallback;
	}

	/// <summary>The frame of an actor's animation for a movie key, honouring key changes, frame durations, looping and continuous playback.</summary>
	public static int MovieSubFrame(MovieItem? item, Animation? sub, int frame)
	{
		if (sub is null || sub.Frames.Count == 0)
			return 0;
		var ticks = Math.Max(0, frame);
		var baseTime = 0;
		var lastName = "";
		if (item is not null)
		{
			foreach (var id in item.MovieFrameIds())
			{
				if (id > frame)
					break;
				var raw = item.Frames[id];
				if (!MovieTokens(raw).Any(token => token.Key == "ani"))
					continue;
				var name = MovieGet(raw, "ani");
				if (name != lastName || !sub.Continuous)
					baseTime = id;
				lastName = name;
			}
		}
		var index = 0;
		var tick = 0;
		for (var time = baseTime; time < ticks; time++)
		{
			if (index >= sub.Frames.Count)
				break;
			tick++;
			var duration = Math.Max(1, GoMath.RoundToInt(sub.Frames[index].Duration / 50.0));
			if (tick >= duration)
			{
				tick = 0;
				index++;
				if (index >= sub.Frames.Count)
				{
					if (sub.Loop)
					{
						index = 0;
					}
					else
					{
						index = sub.Frames.Count - 1;
						break;
					}
				}
			}
		}
		return index;
	}

	/// <summary>Composes the body, head and shadow sprites when an actor's animation cannot be loaded.</summary>
	private void DrawMovieFallbackActor(Action<Animation, int, int, int, int> render, Animation animation, Dictionary<string, string> state, int frame, int ox, int oy, int dir, int zoom)
	{
		var walkStep = -1;
		if (S(state, "ani").Equals("walk", StringComparison.OrdinalIgnoreCase))
			walkStep = frame / 2 % 5;
		int[] bodies = walkStep >= 0
			? [204 + walkStep * 4 + dir, 260 + walkStep * 4 + dir, 260 + dir, 200 + dir]
			: [200 + dir, 260 + dir, 264 + dir];
		if (MovieShadowSprite(animation) is { } shadow)
			DrawMovieStandalone(render, animation, shadow, ox + 4 * zoom, oy + 34 * zoom, dir, zoom);
		if (MovieSpriteByType(animation, "BODY", dir, bodies) is { } body)
			DrawMovieStandalone(render, animation, body, ox, oy + 16 * zoom, dir, zoom);
		if (MovieSpriteByType(animation, "HEAD", dir, [100 + dir]) is { } head)
			DrawMovieStandalone(render, animation, head, ox, oy, dir, zoom);
	}

	private static Dictionary<string, string>? MovieDefaultOverrides(Dictionary<string, string> state)
	{
		if (state.TryGetValue("playerlook", out var look) && look == "true")
			return null;
		Dictionary<string, string>? result = null;
		foreach (var (key, value) in state)
		{
			if (MovieDefaultKeys.TryGetValue(key, out var name))
			{
				result ??= [];
				result[name] = value == "" ? MovieEmptyDefault : value;
			}
		}
		return result;
	}

	/// <summary>Lets the state of an actor override the default images of its animation; the returned action undoes it.</summary>
	private static Action ApplyMovieDefaults(Animation sub, Dictionary<string, string> state)
	{
		var overrides = MovieDefaultOverrides(state);
		if (overrides is null || overrides.Count == 0)
			return () => { };
		var previous = sub.Defaults;
		var merged = new Dictionary<string, string>(previous);
		foreach (var (key, value) in overrides)
			merged[key] = value;
		sub.Defaults = merged;
		return () => sub.Defaults = previous;
	}

	private static Sprite? MovieSpriteByType(Animation animation, string type, int dir, int[] candidates)
	{
		foreach (var index in candidates)
		{
			if (animation.Sprites.TryGetValue(index, out var sprite))
				return sprite;
		}
		var name = new[] { "up", "left", "down", "right" }[Clamp(dir, 0, 3)];
		Sprite? first = null;
		foreach (var index in animation.Order)
		{
			if (!animation.Sprites.TryGetValue(index, out var sprite) || !sprite.Type.Equals(type, StringComparison.OrdinalIgnoreCase))
				continue;
			first ??= sprite;
			if (sprite.Comment.Contains(name, StringComparison.OrdinalIgnoreCase))
				return sprite;
		}
		return first;
	}

	private static Sprite? MovieShadowSprite(Animation animation)
	{
		if (animation.Sprites.TryGetValue(0, out var zero))
			return zero;
		foreach (var index in animation.Order)
		{
			if (animation.Sprites.TryGetValue(index, out var sprite) && sprite.Comment.Contains("shadow", StringComparison.OrdinalIgnoreCase))
				return sprite;
		}
		return null;
	}

	private void DrawMovieStandalone(Action<Animation, int, int, int, int> render, Animation animation, Sprite sprite, int x, int y, int dir, int zoom)
	{
		if (GaniRenderer.ImageFor(animation, sprite) is null)
			return;
		dir = Clamp(dir, 0, 3);
		var frame = new Alpaxis.Forge.Gani.Frame();
		frame.Dirs[dir] = [new Piece { SpriteIndex = sprite.Index }];
		render(new Animation { Sprites = animation.Sprites, Frames = [frame] }, x, y, dir, zoom);
	}

	private static int MovieSubDir(Animation sub, int dir) => sub.SingleDir ? 0 : dir;

	private static bool MovieBoolFromState(Dictionary<string, string> state, string key, bool fallback) => state.TryGetValue(key, out var value) ? value == "true" : fallback;

	/// <summary>The screen rectangle used to pick a movie item; empty when it is not shown.</summary>
	private RectI MovieItemBounds(UiContext c, Animation animation, MovieItem item, int frame, RectI r, int zoom)
	{
		var (state, dx, dy) = MovieState(item, frame);
		if (state.TryGetValue("visible", out var visible) && visible == "false")
			return default;
		var ox = r.Min.X + r.Dx / 2 + (int)(dx * zoom);
		var oy = r.Min.Y + r.Dy / 2 + (int)(dy * zoom);
		switch (item.Kind.ToUpperInvariant())
		{
			case "TEXT":
				{
					var text = S(state, "text");
					if (text == "")
						return default;
					var px = MovieTextSize(state, zoom);
					var measured = c.Measure(text, px, MovieFontFamily(S(state, "font"), c.Metrics.FontName), 1 << 20, TextAlign.Start);
					var w = Math.Max(1, measured.X);
					var h = Math.Max(px, measured.Y);
					var x0 = ox;
					if (MovieBoolFromState(state, "centered", false))
						x0 = ox - w / 2;
					else if (MovieBoolFromState(state, "rightaligned", false))
						x0 = ox - w;
					var pad = MovieBoolFromState(state, "shaded", true) ? 3 : 1;
					return Rc(x0 - pad, oy - h / 2 - pad, x0 + w + pad + 2, oy - h / 2 - pad + h + pad * 2 + 2);
				}
			case "SPRITE":
				{
					int.TryParse(S(state, "sprite #"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index);
					if (!animation.Sprites.TryGetValue(index, out var sprite))
						return default;
					return Rc(ox, oy, ox + sprite.Width * zoom, oy + sprite.Height * zoom);
				}
		}
		var name = S(state, "ani");
		if (name == "")
			name = "idle";
		var sub = MovieAni(name);
		if (sub is not null && sub.Frames.Count > 0)
		{
			var dir = 2;
			if (state.TryGetValue("dir", out var dirText))
				int.TryParse(dirText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out dir);
			var bounds = sub.FrameBounds(MovieSubFrame(item, sub, frame), MovieSubDir(sub, dir));
			if (!bounds.IsEmpty)
				return Rc(ox + bounds.Min.X * zoom, oy + bounds.Min.Y * zoom, ox + bounds.Max.X * zoom, oy + bounds.Max.Y * zoom);
		}
		return Rc(ox, oy, ox + 32 * zoom, oy + 48 * zoom);
	}

	/// <summary>Paints a movie text key with wrapping, alignment, shading, underline and strikeout.</summary>
	private void DrawMovieTextItem(UiContext c, Dictionary<string, string> state, int ox, int oy, int viewZoom, double scale)
	{
		var text = S(state, "text");
		if (text == "")
			return;
		var px = Math.Max(1, (int)(MovieTextSize(state, viewZoom) * scale));
		var family = MovieFontFamily(S(state, "font"), c.Metrics.FontName);
		var centered = MovieBoolFromState(state, "centered", false);
		var right = MovieBoolFromState(state, "rightaligned", false);
		var lines = new List<string> { text };
		if (MovieBoolFromState(state, "wordwrap", true))
			lines = c.Wrap(text, px, family, Math.Max(1, (int)(240 * viewZoom * scale)));
		var lineHeight = (int)(px * 1.15);
		var firstY = oy - (lines.Count - 1) * lineHeight / 2;
		var color = ParseMovieColor(S(state, "color"));
		var shaded = MovieBoolFromState(state, "shaded", true);
		var underline = MovieBoolFromState(state, "underline", false);
		var strike = MovieBoolFromState(state, "strikeout", false);
		for (var i = 0; i < lines.Count; i++)
		{
			var line = lines[i];
			if (line == "")
				continue;
			var m = c.Measure(line, px, family, 1 << 20, TextAlign.Start);
			var left = ox;
			if (centered)
				left = ox - m.X / 2;
			else if (right)
				left = ox - m.X;
			var top = firstY + i * lineHeight - m.Y / 2;
			var rect = Rc(left, top, left + m.X, top + m.Y);
			if (shaded)
				c.TextFont(Rc(rect.Min.X + 2, rect.Min.Y + 2, rect.Max.X + 2, rect.Max.Y + 2), line, px, family, new Rgba(20, 40, 200), TextAlign.Start);
			c.TextFont(rect, line, px, family, color, TextAlign.Start);
			if (underline)
			{
				var uy = firstY + i * lineHeight + (int)(px * 0.55);
				c.Fill(Rc(left, uy, left + Math.Max(1, m.X), uy + 1), color);
			}
			if (strike)
				c.Fill(Rc(left, firstY + i * lineHeight, left + Math.Max(1, m.X), firstY + i * lineHeight + 1), color);
		}
	}

	private static RectI GaniScaleRect(RectI r, PointI center, double z)
	{
		if (r.IsEmpty)
			return r;
		PointI At(PointI p) => center + new PointI(GaniScaled(p.X - center.X, z), GaniScaled(p.Y - center.Y, z));
		return new RectI(At(r.Min), At(r.Max));
	}

	/// <summary>Draws with everything scaled about a point.</summary>
	private static void ScaledAbout(UiContext c, int cx, int cy, double zoom, Action draw)
		=> c.WithOffset(cx, cy, () => c.WithScale(zoom, () => c.WithOffset(-cx, -cy, draw)));

	private static void DashedBox(UiContext c, RectI r, Rgba color)
	{
		for (var x = r.Min.X; x < r.Max.X; x += 7)
		{
			var x2 = Math.Min(x + 4, r.Max.X);
			c.Fill(Rc(x, r.Min.Y, x2, r.Min.Y + 1), color);
			c.Fill(Rc(x, r.Max.Y - 1, x2, r.Max.Y), color);
		}
		for (var y = r.Min.Y; y < r.Max.Y; y += 7)
		{
			var y2 = Math.Min(y + 4, r.Max.Y);
			c.Fill(Rc(r.Min.X, y, r.Min.X + 1, y2), color);
			c.Fill(Rc(r.Max.X - 1, y, r.Max.X, y2), color);
		}
	}

	private void RenderMovie(UiContext c, RectI r, Animation animation, GaniView view)
	{
		var shown = r.Add(new PointI(view.PanX, view.PanY));
		var cx = shown.Min.X + shown.Dx / 2;
		var cy = shown.Min.Y + shown.Dy / 2;
		c.MarkRect("ganiMovieCanvas", r);
		c.WithClip(r, () => RenderMovieBody(c, r, shown, cx, cy, animation, view));
	}

	private void RenderMovieBody(UiContext c, RectI r, RectI shown, int cx, int cy, Animation animation, GaniView view)
	{
		var zoom = view.Zoom;
		var drawItems = new List<(MovieItem Item, int Layer)>();
		foreach (var item in animation.MovieItems)
		{
			var (state, _, _) = MovieState(item, view.Frame);
			if (state.TryGetValue("visible", out var visible) && visible == "false" && !item.Kind.Equals("SOUND", StringComparison.OrdinalIgnoreCase))
				continue;
			var layer = 0;
			if (state.TryGetValue("layer", out var layerText))
				int.TryParse(layerText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out layer);
			drawItems.Add((item, layer));
		}
		drawItems = [.. drawItems.OrderBy(entry => entry.Layer).ThenBy(entry => entry.Item.Id)];
		double at = view.Frame;
		if (view.Playing)
			at = view.MovieTime;
		var chats = new List<Action>();
		foreach (var (item, _) in drawItems)
		{
			var (state, dx, dy) = MovieStateAt(item, at);
			if (state.TryGetValue("visible", out var visible) && visible == "false" && !item.Kind.Equals("SOUND", StringComparison.OrdinalIgnoreCase))
				continue;
			var chat = S(state, "chat");
			var chatX = cx + (int)dx + 24;
			var chatY = cy + (int)dy - 3;
			if (chat != "" && FirstNonEmpty(item.Kind, "CHAR").Equals("CHAR", StringComparison.OrdinalIgnoreCase))
			{
				chats.Add(() => DrawMovieLabel(c, chat, chatX, chatY, 1, true));
				state.Remove("chat");
			}
			var itemDx = (int)dx;
			var itemDy = (int)dy;
			ScaledAbout(c, cx, cy, zoom, () => DrawMovieItem(c, animation, view, item, state, view.Frame, cx + itemDx, cy + itemDy, 1));
			if (item.Id == view.MovieSel)
			{
				var box = GaniScaleRect(MovieItemBounds(c, animation, item, view.Frame, shown, 1), new PointI(cx, cy), zoom);
				if (!box.IsEmpty)
					DashedBox(c, box, new Rgba(0x00, 0xff, 0x00, 200));
			}
		}
		ScaledAbout(c, cx, cy, zoom, () =>
		{
			foreach (var chat in chats)
				chat();
		});
		var info = Area("ganiMovieCanvas").Update(c.Frame, r, PointerCursor.Default);
		if (info.Scroll.Y != 0)
			view.ZoomStep(-Math.Sign(info.Scroll.Y), info.Position - new PointI(r.Dx / 2, r.Dy / 2));
		if (info.PanStarted || (info.Started && info.Ctrl))
		{
			view.Panning = true;
			view.PanStart = info.Position;
			view.PanBaseX = view.PanX;
			view.PanBaseY = view.PanY;
		}
		if (view.Panning && (info.Panning || info.Dragging))
		{
			view.PanX = view.PanBaseX + info.Position.X - view.PanStart.X;
			view.PanY = view.PanBaseY + info.Position.Y - view.PanStart.Y;
		}
		if (info.PanReleased || info.Released)
			view.Panning = false;
		if (info.Started && !info.Ctrl)
		{
			var pos = info.Position + r.Min;
			var picks = new List<(MovieItem Item, int Layer, int Id)>();
			foreach (var item in animation.MovieItems)
			{
				var (state, _, _) = MovieState(item, view.Frame);
				var layer = 0;
				if (state.TryGetValue("layer", out var layerText))
					int.TryParse(layerText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out layer);
				picks.Add((item, layer, item.Id));
			}
			picks = [.. picks.OrderByDescending(entry => entry.Layer).ThenByDescending(entry => entry.Id)];
			MovieItem? best = null;
			foreach (var pick in picks)
			{
				var box = GaniScaleRect(MovieItemBounds(c, animation, pick.Item, view.Frame, shown, 1), new PointI(cx, cy), zoom);
				if (!box.IsEmpty && pos.In(box))
				{
					best = pick.Item;
					break;
				}
			}
			if (best is not null)
			{
				view.MovieSel = best.Id;
				var (_, dx, dy) = MovieState(best, view.Frame);
				view.MovieDragId = best.Id;
				view.MovieDragBaseX = dx;
				view.MovieDragBaseY = dy;
				view.MovieDragLastX = dx;
				view.MovieDragLastY = dy;
				view.MovieDragStart = pos;
				view.MovieDrag = true;
				view.MovieDragSnapped = false;
			}
			else
			{
				view.MovieSel = -1;
			}
		}
		if (info.Dragging && view.MovieDrag && view.MovieDragId >= 0 && MovieItemById(animation, view.MovieDragId) is { } dragged)
		{
			if (!view.MovieDragSnapped)
			{
				GaniSnapshot(animation, view);
				if (view.UndoDesc.Count > 0)
					view.UndoDesc[^1] = "Move Movie Item";
				view.MovieDragSnapped = true;
			}
			MovieDragApply(dragged, view, info.Position + r.Min, zoom);
			GaniDirtyNow();
		}
		if (info.Released)
		{
			view.MovieDrag = false;
			view.MovieDragId = -1;
		}
	}

	private static readonly Dictionary<string, bool> MovieSkip = new() { ["ATTR1"] = true, ["ATTR2"] = true, ["ATTR3"] = true, ["HORSE"] = true };

	/// <summary>Paints one movie item; a null view draws it without name labels or sounds.</summary>
	private void DrawMovieItem(UiContext c, Animation animation, GaniView? view, MovieItem item, Dictionary<string, string> state, int current, int ox, int oy, int zoom)
	{
		switch (item.Kind.ToUpperInvariant())
		{
			case "TEXT":
				DrawMovieTextItem(c, state, ox, oy, zoom, 1);
				break;
			case "SPRITE":
				{
					int.TryParse(S(state, "sprite #"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index);
					if (!animation.Sprites.TryGetValue(index, out var sprite) || GaniRenderer.ImageFor(animation, sprite) is not { } image)
						return;
					c.DrawSubImage(image, Rc(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Top + sprite.Height), Rc(ox, oy, ox + sprite.Width * zoom, oy + sprite.Height * zoom), true);
					break;
				}
			case "SOUND":
				if (view is { Playing: true })
				{
					var file = MovieSoundAt(item, state, current);
					if (file != "")
					{
						var key = item.Id.ToString(CultureInfo.InvariantCulture) + ":" + current.ToString(CultureInfo.InvariantCulture) + ":" + file;
						if (view.MovieSfx.TryAdd(key, true))
							PlaySoundNamed(file, 1);
					}
				}
				break;
			default:
				{
					var name = FirstNonEmpty(S(state, "ani"), "idle");
					var dir = 2;
					if (state.TryGetValue("dir", out var dirText))
						int.TryParse(dirText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out dir);
					dir = Clamp(dir, 0, 3);
					var sub = MovieAni(name);
					if (sub is null)
					{
						DrawMovieFallbackActor((t, x, y, d, z) => GaniDraw.RenderAt(c, x, y, t, 0, d, z, null), animation, state, current, ox, oy, dir, zoom);
					}
					else
					{
						var frame = MovieSubFrame(item, sub, current);
						if (view is { Playing: true })
							PlayMovieSubSounds(sub, name, frame, item.Id, view);
						var restore = ApplyMovieDefaults(sub, state);
						GaniDraw.RenderAt(c, ox, oy, sub, frame, MovieSubDir(sub, dir), zoom, MovieSkip);
						restore();
					}
					var label = FirstNonEmpty(S(state, "name"), item.Name);
					if (label != "" && view is not null && MovieNamedAni.IsMatch(name.ToLowerInvariant()))
						DrawMovieLabel(c, label, ox + 24 * zoom, oy + 58 * zoom, zoom, false);
					var chat = S(state, "chat");
					if (chat != "")
						DrawMovieLabel(c, chat, ox + 24 * zoom, oy - 3 * zoom, zoom, true);
					break;
				}
		}
	}

	private static void DrawMovieLabel(UiContext c, string label, int x, int y, int zoom, bool above)
	{
		var size = 20 * zoom;
		var m = c.Measure(label, size, "TempusSansITC", 1 << 20, TextAlign.Center);
		var left = x - m.X / 2;
		var top = y - m.Y / 2;
		if (above)
			top = y - m.Y;
		c.TextFont(Rc(left + 2, top + 2, left + m.X + 2, top + m.Y + 2), label, size, "TempusSansITC", new Rgba(20, 40, 200), TextAlign.Center);
		for (var bold = 0; bold < 2; bold++)
			c.TextFont(Rc(left + bold, top, left + bold + m.X, top + m.Y), label, size, "TempusSansITC", new Rgba(255, 255, 255), TextAlign.Center);
	}

	private static string MovieSoundAt(MovieItem item, Dictionary<string, string> state, int frame)
	{
		var ids = item.MovieFrameIds();
		return ids.Count == 0 || frame != ids[0] ? "" : S(state, "file").Trim();
	}

	private static List<string> MovieSubSoundFiles(Animation? sub, int frame)
	{
		var files = new List<string>();
		if (sub is null || frame < 0 || frame >= sub.Frames.Count)
			return files;
		foreach (var sound in sub.Frames[frame].Sounds)
		{
			var tag = Math.Max(1, sound.Tag);
			if (tag > 1 && frame % tag != 0)
				continue;
			if (sound.FileName != "")
				files.Add(sound.FileName);
		}
		return files;
	}

	private void PlayMovieSubSounds(Animation sub, string aniName, int frame, int itemId, GaniView view)
	{
		var files = MovieSubSoundFiles(sub, frame);
		for (var i = 0; i < files.Count; i++)
		{
			var key = string.Join(':', itemId, aniName, frame, i, files[i]);
			if (view.MovieSfx.TryAdd(key, true))
				PlaySoundNamed(files[i], 1);
		}
	}

	private InputState GaniMovieInput(GaniView view, string id)
	{
		if (!view.MovieInputs.TryGetValue(id, out var state))
			view.MovieInputs[id] = state = new InputState();
		return state;
	}

	private static bool MovieEndsEarlier(MovieItem item, int frame, string key)
	{
		if (key is not ("chat" or "text"))
			return false;
		var last = "";
		foreach (var id in item.MovieFrameIds())
		{
			if (id >= frame)
				continue;
			foreach (var token in SplitMovieTokens(item.Frames[id]))
			{
				if (MovieTokenKey(token) == key)
					last = MovieTokenValue(token);
			}
		}
		return last != "";
	}

	/// <summary>Paints a read-only preview of a movie frame at reduced scale in a rectangle.</summary>
	private void DrawMovieThumb(UiContext c, RectI box, Animation animation, int frame)
	{
		if (box.IsEmpty || animation.MovieItems.Count == 0)
			return;
		c.WithClip(box, () =>
		{
			var bounds = default(RectI);
			foreach (var item in animation.MovieItems)
				bounds = bounds.Union(MovieItemBounds(c, animation, item, frame, default, 1));
			if (bounds.IsEmpty)
				return;
			var scale = (float)Math.Min(Math.Min((box.Dx - 4) / (float)bounds.Dx, (box.Dy - 4) / (float)bounds.Dy), 0.75f);
			var centerX = (box.Min.X + box.Max.X) / 2f;
			var centerY = (box.Min.Y + box.Max.Y) / 2f;
			var offsetX = centerX - (bounds.Min.X + bounds.Max.X) / 2f * scale;
			var offsetY = centerY - (bounds.Min.Y + bounds.Max.Y) / 2f * scale;
			PointI At(int x, int y) => new(GoMath.RoundToInt((float)x * scale + offsetX), GoMath.RoundToInt((float)y * scale + offsetY));
			void Paste(Alpaxis.Forge.Imaging.PixelImage image, RectI source, RectI destination)
				=> c.DrawSubImage(image, source, new RectI(At(destination.Min.X, destination.Min.Y), At(destination.Max.X, destination.Max.Y)), true);
			var items = new List<(MovieItem Item, int Layer, Dictionary<string, string> State, double Dx, double Dy)>();
			foreach (var item in animation.MovieItems)
			{
				var (state, dx, dy) = MovieState(item, frame);
				if (state.TryGetValue("visible", out var visible) && visible == "false")
					continue;
				var layer = 0;
				if (state.TryGetValue("layer", out var layerText))
					int.TryParse(layerText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out layer);
				items.Add((item, layer, state, dx, dy));
			}
			items = [.. items.OrderBy(entry => entry.Layer).ThenBy(entry => entry.Item.Id)];
			foreach (var (item, _, state, dx, dy) in items)
			{
				var ox = (int)dx;
				var oy = (int)dy;
				switch (item.Kind.ToUpperInvariant())
				{
					case "TEXT":
						{
							var p = At(ox, oy);
							DrawMovieTextItem(c, state, p.X, p.Y, 1, scale);
							break;
						}
					case "SPRITE":
						{
							var index = 0;
							if (state.TryGetValue("sprite #", out var text))
								int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out index);
							if (!animation.Sprites.TryGetValue(index, out var sprite) || GaniRenderer.ImageFor(animation, sprite) is not { } image)
								continue;
							Paste(image, Rc(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Top + sprite.Height), Rc(ox, oy, ox + sprite.Width, oy + sprite.Height));
							break;
						}
					case "SOUND":
						break;
					default:
						{
							var name = FirstNonEmpty(S(state, "ani"), "idle");
							var dir = 2;
							if (state.TryGetValue("dir", out var dirText))
								int.TryParse(dirText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out dir);
							dir = Clamp(dir, 0, 3);
							var sub = MovieAni(name);
							if (sub is null)
							{
								DrawMovieFallbackActor((t, x, y, d, _) =>
								{
									var (image, area) = GaniRenderer.RenderFrame(t, 0, d, 1);
									if (!area.IsEmpty)
										Paste(image, image.Bounds, area.Add(new PointI(x, y)));
								}, animation, state, frame, ox, oy, dir, 1);
								continue;
							}
							var subFrame = MovieSubFrame(item, sub, frame);
							var ax = ox;
							var ay = oy;
							var bb = sub.FrameBounds(subFrame, dir);
							if (!bb.IsEmpty)
							{
								ax = ox - (bb.Min.X + bb.Dx / 2);
								ay = oy - (bb.Min.Y + bb.Dy / 2);
							}
							var restore = ApplyMovieDefaults(sub, state);
							var (picture, region) = GaniRenderer.RenderFrame(sub, subFrame, dir, 1, MovieSkip);
							if (!region.IsEmpty)
								Paste(picture, picture.Bounds, region.Add(new PointI(ax, ay)));
							restore();
							break;
						}
				}
			}
		});
	}
}
