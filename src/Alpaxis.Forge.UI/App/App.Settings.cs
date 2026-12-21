using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>The appearance and names of the player character used in play mode.</summary>
public sealed class PlayerSettings
{
	/// <summary>The head picture.</summary>
	[JsonPropertyName("Head")]
	public string Head { get; set; } = "";

	/// <summary>The body picture.</summary>
	[JsonPropertyName("Body")]
	public string Body { get; set; } = "";

	/// <summary>The shield picture.</summary>
	[JsonPropertyName("Shield")]
	public string Shield { get; set; } = "";

	/// <summary>The sword picture.</summary>
	[JsonPropertyName("Sword")]
	public string Sword { get; set; } = "";

	/// <summary>The hat picture.</summary>
	[JsonPropertyName("Hat")]
	public string Hat { get; set; } = "";

	/// <summary>The nickname.</summary>
	[JsonPropertyName("Nick")]
	public string Nick { get; set; } = "";

	/// <summary>The skin, coat, sleeves, shoes and belt colours.</summary>
	[JsonPropertyName("Colors")]
	public string[] Colors { get; set; } = new string[5];

	/// <summary>The animations of idle, walk, sit, push, pull, grab, sword and sleep.</summary>
	[JsonPropertyName("Ganis")]
	public string[] Ganis { get; set; } = new string[8];

	/// <summary>The settings a fresh install starts with.</summary>
	public static PlayerSettings Default() => new()
	{
		Head = "head0.png",
		Body = "body.png",
		Shield = "no-shield.png",
		Sword = "sword1.png",
		Nick = "unknown",
		Colors = ["", "", "", "", ""],
		Ganis = ["idle.gani", "walk.gani", "sit.gani", "push.gani", "pull.gani", "grab.gani", "sword.gani", "sleep.gani"],
	};

	/// <summary>The settings a fresh install starts with for terrain maps: the human2 look and animations; the hat is the hair.</summary>
	public static PlayerSettings TerrainDefault() => new()
	{
		Head = "khead0.png",
		Body = "kmbody100.png",
		Shield = "bshield0.png",
		Sword = "sword1.png",
		Hat = "khairs0.png",
		Nick = "unknown",
		Colors = ["", "", "", "", ""],
		Ganis = ["human2_idle.gani", "human2_walk.gani", "human2_sit.gani", "human2_push.gani", "human2_pull.gani", "human2_grab.gani", "human2_sword_swing.gani", "sleep.gani"],
	};

	/// <summary>A copy that shares nothing with this one.</summary>
	public PlayerSettings Copy() => new()
	{
		Head = Head,
		Body = Body,
		Shield = Shield,
		Sword = Sword,
		Hat = Hat,
		Nick = Nick,
		Colors = [.. Colors],
		Ganis = [.. Ganis],
	};

	/// <summary>Makes the arrays the right length after a read.</summary>
	internal void Normalize()
	{
		var colors = new string[5];
		var ganis = new string[8];
		for (var index = 0; index < colors.Length; index++)
			colors[index] = index < Colors.Length ? Colors[index] ?? "" : "";
		for (var index = 0; index < ganis.Length; index++)
			ganis[index] = index < Ganis.Length ? Ganis[index] ?? "" : "";
		Colors = colors;
		Ganis = ganis;
	}
}

/// <summary>The stored form of the settings; a value that is missing keeps what the editor has.</summary>
public sealed class SettingsData
{
	/// <summary>The name of the colour scheme.</summary>
	[JsonPropertyName("theme")]
	public string? Theme { get; set; }

	/// <summary>Whether the movie mode prompt is off.</summary>
	[JsonPropertyName("movieAutoOff")]
	public bool? MovieAutoOff { get; set; }

	/// <summary>The size of chat text.</summary>
	[JsonPropertyName("chatFontSize")]
	public int? ChatFontSize { get; set; }

	/// <summary>The size of nicknames.</summary>
	[JsonPropertyName("nickFontSize")]
	public int? NickFontSize { get; set; }

	/// <summary>How translucent tiles are drawn.</summary>
	[JsonPropertyName("tileTranslucency")]
	public int? TileTranslucency { get; set; }

	/// <summary>The zoom speed.</summary>
	[JsonPropertyName("zoomSpeed")]
	public int? ZoomSpeed { get; set; }

	/// <summary>Whether the grid is on.</summary>
	[JsonPropertyName("showGrid")]
	public bool? ShowGrid { get; set; }

	/// <summary>Whether placing snaps to tiles.</summary>
	[JsonPropertyName("snapGrid")]
	public bool? SnapGrid { get; set; }

	/// <summary>Whether levels are saved automatically.</summary>
	[JsonPropertyName("autosave")]
	public bool? Autosave { get; set; }

	/// <summary>Whether inactive layers fade.</summary>
	[JsonPropertyName("fadeLayers")]
	public bool? FadeLayers { get; set; }

	/// <summary>Whether the minimap is shown.</summary>
	[JsonPropertyName("showMinimap")]
	public bool? ShowMinimap { get; set; }

	/// <summary>Whether play mode draws the heads-up display.</summary>
	[JsonPropertyName("showHud")]
	public bool? ShowHud { get; set; }

	/// <summary>Whether terrain maps dress the player in the human2 animations.</summary>
	[JsonPropertyName("human2Terrain")]
	public bool? Human2Terrain { get; set; }

	/// <summary>The canvas background colour as #rrggbb.</summary>
	[JsonPropertyName("voidColor")]
	public string? VoidColor { get; set; }

	/// <summary>The selection border colour as #rrggbb.</summary>
	[JsonPropertyName("selBorderColor")]
	public string? SelBorderColor { get; set; }

	/// <summary>The selection border width.</summary>
	[JsonPropertyName("selBorderWidth")]
	public int? SelBorderWidth { get; set; }

	/// <summary>The selection border opacity in percent.</summary>
	[JsonPropertyName("selBorderOpacity")]
	public int? SelBorderOpacity { get; set; }

	/// <summary>Whether the primary and secondary keys are swapped.</summary>
	[JsonPropertyName("swapKeys")]
	public bool? SwapKeys { get; set; }

	/// <summary>Whether zoomed pictures keep hard pixels.</summary>
	[JsonPropertyName("pixelPerfect")]
	public bool? PixelPerfect { get; set; }

	/// <summary>Whether guides are shown in the animation editor.</summary>
	[JsonPropertyName("showGaniGuides")]
	public bool? GaniGuides { get; set; }

	/// <summary>Whether GIF pictures are animated.</summary>
	[JsonPropertyName("gifAnimations")]
	public bool? GifAnimations { get; set; }

	/// <summary>Whether files in use are reloaded when they change.</summary>
	[JsonPropertyName("autoReload")]
	public bool? AutoReload { get; set; }

	/// <summary>Whether light effects are drawn.</summary>
	[JsonPropertyName("lightEffects")]
	public bool? LightEffects { get; set; }

	/// <summary>Whether NPCs without a picture show a placeholder.</summary>
	[JsonPropertyName("showPlaceholders")]
	public bool? ShowPlaceholders { get; set; }

	/// <summary>Whether the timeline shows previews.</summary>
	[JsonPropertyName("editorTimelinePreviews")]
	public bool? TimelinePreviews { get; set; }

	/// <summary>The animation editor shortcuts by action.</summary>
	[JsonPropertyName("keybinds")]
	public Dictionary<string, string>? Keybinds { get; set; }

	/// <summary>The folders of the script reference.</summary>
	[JsonPropertyName("gscriptReferenceFolders")]
	public List<string>? ScriptFolders { get; set; }

	/// <summary>The level editor shortcuts by action.</summary>
	[JsonPropertyName("levelKeybinds")]
	public Dictionary<string, string>? LevelKeys { get; set; }

	/// <summary>The interface font.</summary>
	[JsonPropertyName("uiFont")]
	public string? UiFont { get; set; }

	/// <summary>The interface font style bits.</summary>
	[JsonPropertyName("uiFontStyle")]
	public int? UiFontStyle { get; set; }

	/// <summary>The interface font size.</summary>
	[JsonPropertyName("uiFontSize")]
	public int? UiFontSize { get; set; }

	/// <summary>The interface scale in percent.</summary>
	[JsonPropertyName("uiScale")]
	public int? UiScale { get; set; }

	/// <summary>Whether flowers are animated in play mode.</summary>
	[JsonPropertyName("playFlowers")]
	public bool? PlayFlowers { get; set; }

	/// <summary>Whether objects can be picked up in play mode.</summary>
	[JsonPropertyName("objectPickup")]
	public bool? ObjectPickup { get; set; }

	/// <summary>The player character.</summary>
	[JsonPropertyName("player")]
	public PlayerSettings? Player { get; set; }

	/// <summary>The player character of play mode in terrain maps.</summary>
	[JsonPropertyName("terrainPlayer")]
	public PlayerSettings? TerrainPlayer { get; set; }

	/// <summary>The custom style sheet.</summary>
	[JsonPropertyName("customCSS")]
	public string? CustomCss { get; set; }

	/// <summary>The working folder.</summary>
	[JsonPropertyName("workingDir")]
	public string? WorkingDir { get; set; }

	/// <summary>The version the user chose not to be offered.</summary>
	[JsonPropertyName("skipUpdate")]
	public string? SkipUpdate { get; set; }

	/// <summary>The tutorials that were finished or skipped.</summary>
	[JsonPropertyName("tutorials")]
	public List<string>? Tutorials { get; set; }
}

/// <summary>The settings file's JSON shape, described at build time.</summary>
[JsonSerializable(typeof(SettingsData))]
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class SettingsJson : JsonSerializerContext
{
}

/// <summary>One line of the shortcut list: a shortcut, or a section heading.</summary>
public sealed class KeybindRow
{
	/// <summary>The label shown; empty means the action.</summary>
	public string Label { get; set; } = "";

	/// <summary>The action, or the heading text of a section.</summary>
	public string Action { get; set; } = "";

	/// <summary>The binding.</summary>
	public string Key { get; set; } = "";

	/// <summary>The default binding.</summary>
	public string Default { get; set; } = "";

	/// <summary>Whether the line is a section heading.</summary>
	public bool Section { get; set; }
}

public sealed partial class ForgeEditor
{
	private const string SettingsStore = "settings.json";
	private const string FileNameStore = "FILENAMECACHE.txt";

	/// <summary>The animation editor shortcuts.</summary>
	public List<KeybindRow> Keybinds { get; } =
	[
		new() { Action = "Save", Key = "Ctrl+s", Default = "Ctrl+s" },
		new() { Action = "Open", Key = "Ctrl+o", Default = "Ctrl+o" },
		new() { Action = "Undo", Key = "Ctrl+z", Default = "Ctrl+z" },
		new() { Action = "Redo", Key = "Ctrl+y", Default = "Ctrl+y" },
		new() { Action = "Play / Pause", Key = "Space", Default = "Space" },
		new() { Action = "Zoom In", Key = "+", Default = "+" },
		new() { Action = "Zoom Out", Key = "-", Default = "-" },
		new() { Action = "Deselect / Close", Key = "Esc", Default = "Esc" },
		new() { Action = "Delete Piece", Key = "Del", Default = "Del" },
		new() { Action = "Select All Sprites", Key = "Ctrl+a", Default = "Ctrl+a" },
		new() { Action = "Cycle Sprite (Shift = add)", Key = "Tab", Default = "Tab" },
		new() { Action = "Layer Up", Key = "]", Default = "]" },
		new() { Action = "Layer Down", Key = "[", Default = "[" },
		new() { Action = "Previous Frame", Key = ",", Default = "," },
		new() { Action = "Next Frame", Key = ".", Default = "." },
		new() { Action = "Toggle Panels", Key = "Alt+z", Default = "Alt+z" },
		new() { Action = "Reset Editor", Key = "Ctrl+r", Default = "Ctrl+r" },
		new() { Action = "About / Info", Key = "F1", Default = "F1" },
		new() { Action = "Settings", Key = "F2", Default = "F2" },
	];

	/// <summary>The player character of play mode.</summary>
	public PlayerSettings Player { get; set; } = PlayerSettings.Default();

	/// <summary>The player character of play mode in terrain maps, when <see cref="Human2Terrain"/> is on.</summary>
	public PlayerSettings TerrainPlayer { get; set; } = PlayerSettings.TerrainDefault();

	/// <summary>The custom style sheet laid over the colour scheme.</summary>
	public string CustomCss { get; set; } = "";

	/// <summary>The version the user chose to skip.</summary>
	public string SkipUpdate { get; set; } = "";

	/// <summary>The name of the palette in force.</summary>
	public string ThemeName { get; private set; } = "";

	/// <summary>Reads a colour written as #rrggbb.</summary>
	public static bool ParseHexColor(string text, out Rgba color)
	{
		color = default;
		text = text.Trim();
		if (text.StartsWith('#'))
			text = text[1..];
		if (text.Length != 6)
			return false;
		if (!byte.TryParse(text.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var red)
			|| !byte.TryParse(text.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var green)
			|| !byte.TryParse(text.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var blue))
			return false;
		color = new Rgba(red, green, blue);
		return true;
	}

	/// <summary>Writes a colour as #rrggbb.</summary>
	public static string HexColor(Rgba color) => string.Create(CultureInfo.InvariantCulture, $"#{color.R:x2}{color.G:x2}{color.B:x2}");

	/// <summary>Maps the name of an interface font to its typeface alias.</summary>
	public static string UiFontAlias(string name) => name switch
	{
		"chevyrayOeuf" => "chevyrayOeuf",
		"Press Start 2P" => "PressStart2P",
		"Silkscreen" => "Silkscreen",
		"Tempus Sans ITC" => "TempusSansITC",
		"Monospace" => "monospace",
		null or "" => "chevyray",
		_ => name,
	};

	/// <summary>Chooses the interface font; a size below 8 keeps the current one.</summary>
	public void SetUiFont(string name, int style, int size)
	{
		if (name != "")
			UiFont = name;
		UiFontStyle = style;
		_metrics = _metrics with { FontStyle = style, FontName = UiFontAlias(UiFont) };
		if (size >= 8)
		{
			UiFontSize = size;
			_metrics = _metrics with { BodySize = size, SmallSize = Math.Max(8, size - 1) };
		}
	}

	/// <summary>Builds the palette of a colour scheme and lays the custom style sheet over it.</summary>
	public void SetTheme(string name)
	{
		var result = ColorScheme.Apply(name);
		_theme = result.Palette;
		if (result.Remap is { } remap)
			_remap = remap;
		ThemeName = _theme.Name;
		if (CustomCss != "")
		{
			var styled = Css.Apply(_theme, CustomCss);
			_theme = styled.Palette;
			if (styled.Remap is { } styledRemap)
				_remap = styledRemap;
		}
		IconWhite = name switch
		{
			"Fusion Light" or "Light Style" => new Rgba(0, 0, 0),
			"Dark Orange" or "Aqua" => _theme.Text,
			_ => new Rgba(0xff, 0xff, 0xff),
		};
	}

	/// <summary>Chooses the colour scheme of the interface and the code editors.</summary>
	public void SetCodeScheme(string name)
	{
		if (name == "")
			name = "Default";
		CodeScheme = name;
		SetTheme(name);
		var colors = CodeColorsFor(name);
		foreach (var entry in _codeStates)
			if (entry.TryGetTarget(out var state))
				state.Colors = colors;
	}

	/// <summary>Reads the settings the editor stored, when there are any.</summary>
	private void LoadSettings()
	{
		if (Host.ReadStore(SettingsStore) is not { Length: > 0 } data)
			return;
		SettingsData? s;
		try
		{
			s = JsonSerializer.Deserialize(data, SettingsJson.Default.SettingsData);
		}
		catch (JsonException)
		{
			return;
		}
		if (s is null)
			return;
		SetCodeScheme(s.Theme ?? CodeScheme);
		if (s.ChatFontSize is > 0)
			ChatFontSize = s.ChatFontSize.Value;
		if (s.NickFontSize is > 0)
			NickFontSize = s.NickFontSize.Value;
		TileTranslucency = s.TileTranslucency ?? TileTranslucency;
		MovieAutoOff = s.MovieAutoOff ?? MovieAutoOff;
		if (s.ZoomSpeed is > 0)
			ZoomSpeed = s.ZoomSpeed.Value;
		ShowGrid = false;
		SnapGrid = s.SnapGrid ?? SnapGrid;
		Autosave = s.Autosave ?? Autosave;
		FadeLayers = s.FadeLayers ?? FadeLayers;
		ShowMinimap = s.ShowMinimap ?? ShowMinimap;
		ShowHud = s.ShowHud ?? ShowHud;
		Human2Terrain = s.Human2Terrain ?? Human2Terrain;
		if (s.VoidColor is not null && ParseHexColor(s.VoidColor, out var voidColor))
			VoidColor = voidColor;
		if (s.SelBorderColor is not null && ParseHexColor(s.SelBorderColor, out var borderColor))
			SelBorderColor = borderColor;
		if (s.SelBorderWidth is > 0)
			SelBorderWidth = s.SelBorderWidth.Value;
		if (s.SelBorderOpacity is > 0)
			SelBorderOpacity = s.SelBorderOpacity.Value;
		SwapKeys = s.SwapKeys ?? SwapKeys;
		PixelPerfect = s.PixelPerfect ?? PixelPerfect;
		GaniGuides = s.GaniGuides ?? GaniGuides;
		GifAnimations = s.GifAnimations ?? GifAnimations;
		AutoReload = s.AutoReload ?? AutoReload;
		LightEffects = s.LightEffects ?? LightEffects;
		ShowPlaceholders = s.ShowPlaceholders ?? ShowPlaceholders;
		TimelinePreviews = s.TimelinePreviews ?? TimelinePreviews;
		ScriptFolders = s.ScriptFolders ?? ScriptFolders;
		LevelKeys = s.LevelKeys ?? LevelKeys;
		PlayFlowers = s.PlayFlowers ?? PlayFlowers;
		ObjectPickup = s.ObjectPickup ?? ObjectPickup;
		if (s.Player is not null)
		{
			s.Player.Normalize();
			Player = s.Player;
		}
		if (s.TerrainPlayer is not null)
		{
			s.TerrainPlayer.Normalize();
			TerrainPlayer = s.TerrainPlayer;
		}
		SetUiFont(s.UiFont ?? "", s.UiFontStyle ?? UiFontStyle, s.UiFontSize ?? 0);
		CustomCss = s.CustomCss ?? CustomCss;
		SkipUpdate = s.SkipUpdate ?? SkipUpdate;
		_tutorialsSeen.UnionWith(s.Tutorials ?? [.. Tutorials.Keys]);
		if (!string.IsNullOrEmpty(s.WorkingDir) && System.IO.Directory.Exists(s.WorkingDir))
			Assets.SetWorkspace(s.WorkingDir);
		SetCodeScheme(CodeScheme);
		if (s.UiScale is > 0)
			UiScale = s.UiScale.Value;
		if (s.Keybinds is not null)
		{
			foreach (var row in Keybinds)
				if (s.Keybinds.TryGetValue(row.Action, out var binding) && binding != "")
					row.Key = binding;
		}
	}

	/// <summary>Writes the settings.</summary>
	private void SaveSettings()
	{
		var keybinds = new Dictionary<string, string>();
		foreach (var row in Keybinds)
			keybinds[row.Action] = row.Key;
		var s = new SettingsData
		{
			Theme = CodeScheme,
			ChatFontSize = ChatFontSize,
			NickFontSize = NickFontSize,
			TileTranslucency = TileTranslucency,
			MovieAutoOff = MovieAutoOff,
			ZoomSpeed = ZoomSpeed,
			ShowGrid = ShowGrid,
			SnapGrid = SnapGrid,
			Autosave = Autosave,
			FadeLayers = FadeLayers,
			ShowMinimap = ShowMinimap,
			ShowHud = ShowHud,
			Human2Terrain = Human2Terrain,
			VoidColor = HexColor(VoidColor),
			SelBorderColor = HexColor(SelBorderColor),
			SelBorderWidth = SelBorderWidth,
			SelBorderOpacity = SelBorderOpacity,
			SwapKeys = SwapKeys,
			PixelPerfect = PixelPerfect,
			GaniGuides = GaniGuides,
			GifAnimations = GifAnimations,
			AutoReload = AutoReload,
			LightEffects = LightEffects,
			ShowPlaceholders = ShowPlaceholders,
			TimelinePreviews = TimelinePreviews,
			ScriptFolders = ScriptFolders,
			Keybinds = keybinds,
			LevelKeys = LevelKeys,
			UiFont = UiFont,
			UiFontStyle = UiFontStyle,
			UiFontSize = UiFontSize,
			UiScale = UiScale,
			PlayFlowers = PlayFlowers,
			ObjectPickup = ObjectPickup,
			Player = Player,
			TerrainPlayer = TerrainPlayer,
			CustomCss = CustomCss,
			WorkingDir = Assets.Workspace,
			SkipUpdate = SkipUpdate,
			Tutorials = [.. _tutorialsSeen],
		};
		Host.WriteStore(SettingsStore, JsonSerializer.SerializeToUtf8Bytes(s, SettingsJson.Default.SettingsData));
	}

	/// <summary>Removes everything the editor stored.</summary>
	private void ClearPersistentSettings()
	{
		Host.WriteStore(SettingsStore, null);
		Host.WriteStore(TileObjectsStore, null);
		Host.WriteStore("levelgen.json", null);
	}

	/// <summary>Puts the settings in force in the open levels and stores them.</summary>
	private void ApplySettings()
	{
		SetTheme(CodeScheme);
		foreach (var doc in Docs)
		{
			if (doc.Level is not { } level)
				continue;
			level.ShowGrid = ShowGrid;
			level.Snap = SnapGrid;
			level.Fade = FadeLayers;
		}
		SaveSettings();
	}

	/// <summary>Gives a shortcut a new binding.</summary>
	private void AssignKeybind(string action, string binding)
	{
		if (action.StartsWith("level:", StringComparison.Ordinal))
		{
			var name = action[6..];
			LevelKeys[name] = binding;
			_status = name + " = " + FormatBinding(binding);
		}
		foreach (var row in Keybinds)
		{
			if (row.Action != action)
				continue;
			row.Key = binding;
			_status = action + " = " + binding;
		}
		_keybindCapture = "";
		SaveSettings();
	}

	/// <summary>Gives a shortcut its default binding back.</summary>
	private void ResetKeybind(string action)
	{
		if (action.StartsWith("level:", StringComparison.Ordinal))
		{
			var name = action[6..];
			LevelKeys.Remove(name);
			_status = "Reset " + name;
		}
		foreach (var row in Keybinds)
		{
			if (row.Action != action)
				continue;
			row.Key = row.Default;
			_status = "Reset " + action;
		}
		_keybindCapture = "";
		SaveSettings();
	}

	/// <summary>The shortcuts the settings list: the animation editor's in that editor, the level editor's elsewhere.</summary>
	private List<KeybindRow> ShownKeybinds()
	{
		if (ActiveGaniDoc() is not null)
			return Keybinds;
		var rows = new List<KeybindRow>();
		foreach (var definition in LevelKeyDefs)
		{
			rows.Add(definition.Action == ""
				? new KeybindRow { Label = definition.Label, Action = definition.Label, Section = true }
				: new KeybindRow { Label = definition.Label, Action = "level:" + definition.Action, Key = FormatBinding(LevelBinding(definition.Action)) });
		}
		return rows;
	}

	/// <summary>Names a key press the way the animation editor's shortcuts are written.</summary>
	private static string KeybindString(KeyEventData key)
	{
		var parts = new List<string>();
		if ((key.Modifiers & KeyModifiers.Ctrl) != 0)
			parts.Add("Ctrl");
		if ((key.Modifiers & KeyModifiers.Alt) != 0)
			parts.Add("Alt");
		if ((key.Modifiers & KeyModifiers.Shift) != 0)
			parts.Add("Shift");
		var name = key.Name;
		switch (key.Name)
		{
			case KeyNames.Space:
				name = "Space";
				break;
			case KeyNames.Escape:
				name = "Esc";
				break;
			case KeyNames.DeleteForward or KeyNames.DeleteBackward:
				name = "Del";
				break;
			case KeyNames.LeftArrow:
				name = "Left";
				break;
			case KeyNames.RightArrow:
				name = "Right";
				break;
			case KeyNames.UpArrow:
				name = "Up";
				break;
			case KeyNames.DownArrow:
				name = "Down";
				break;
			case KeyNames.Return or KeyNames.Enter:
				name = "Enter";
				break;
		}
		if (name.Length == 1 && parts.Count > 0)
			name = name.ToLowerInvariant();
		parts.Add(name);
		return string.Join('+', parts);
	}
}
