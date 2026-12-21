using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Dictionary<string, string> McpAppBundledFolders = new() { ["images"] = "images", ["particle_images"] = "images/particleemu", ["ganis"] = "ganis", ["levels"] = "levels", ["sounds"] = "sounds", ["npcs"] = "objects" };

	private static readonly (string Action, string Label)[] McpAppGaniActions =
	[
		("save", "Save"), ("open", "Open"), ("undo", "Undo"), ("redo", "Redo"), ("play", "Play / Pause"), ("zoomIn", "Zoom In"), ("zoomOut", "Zoom Out"), ("deselect", "Deselect / Close"), ("deletePiece", "Delete Piece"),
		("selectAll", "Select All Sprites"), ("cycleSprite", "Cycle Sprite (Shift = add)"), ("layerUp", "Layer Up"), ("layerDown", "Layer Down"), ("prevFrame", "Previous Frame"), ("nextFrame", "Next Frame"),
		("togglePanels", "Toggle Panels"), ("resetEditor", "Reset Editor"), ("infoDialog", "About / Info"), ("settingsDialog", "Settings"),
	];

	private static readonly string[] McpAppFontStyles = ["normal", "italic", "bold", "bold italic"];

	/// <summary>One setting of the animation editor that the tools read and change.</summary>
	/// <param name="Get">Reads the value.</param>
	/// <param name="Set">Writes a value that passed the check.</param>
	/// <param name="Check">Names the problem of a value, or is empty when it is fine.</param>
	private sealed record McpAppSetting(Func<object?> Get, Action<JsonNode?> Set, Func<JsonNode?, string> Check);

	/// <summary>Converts a stored animation shortcut to the form the tools use.</summary>
	private static string McpAppGaniBinding(string binding)
	{
		var (modifiers, name) = SplitBinding(binding);
		var prefix = binding.EndsWith(name, StringComparison.Ordinal) ? binding[..^name.Length].ToLowerInvariant() : binding.ToLowerInvariant();
		if (modifiers == KeyModifiers.None)
			prefix = "";
		var mapped = name switch
		{
			"Space" => " ",
			"Esc" => "Escape",
			"Del" => "Delete",
			_ => "",
		};
		return prefix + McpAppDefault(mapped, name);
	}

	/// <summary>Converts a shortcut from the form the tools use to the stored one.</summary>
	private static string McpAppStoredBinding(string binding)
	{
		var (modifiers, name) = SplitBinding(binding);
		var prefix = "";
		if (modifiers != KeyModifiers.None)
		{
			var head = binding.EndsWith("+" + name, StringComparison.Ordinal) ? binding[..^(name.Length + 1)] : binding;
			var parts = head.Split('+').Select(part => part == "" ? part : char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant());
			prefix = string.Join('+', parts) + "+";
		}
		if (name == " " || string.Equals(name, "space", StringComparison.OrdinalIgnoreCase))
			name = "Space";
		else if (string.Equals(name, "escape", StringComparison.OrdinalIgnoreCase))
			name = "Esc";
		else if (string.Equals(name, "delete", StringComparison.OrdinalIgnoreCase))
			name = "Del";
		return prefix + name;
	}

	/// <summary>The settings of the level editor the tools show.</summary>
	private SortedDictionary<string, object?> McpAppEditorSettings()
	{
		var output = McpAppMap();
		output["nickFontSize"] = NickFontSize;
		output["chatFontSize"] = ChatFontSize;
		output["uiFont"] = UiFont;
		output["uiFontSize"] = UiFontSize;
		output["uiFontStyle"] = McpAppFontStyles[UiFontStyle % McpAppFontStyles.Length];
		output["uiScale"] = UiScale / 100.0;
		output["voidColor"] = HexColor(VoidColor);
		output["playFlowers"] = PlayFlowers;
		output["objectPickup"] = ObjectPickup;
		return output;
	}

	/// <summary>The settings of the player the tools show.</summary>
	private SortedDictionary<string, object?> McpAppPlayerSettings()
	{
		var colors = new List<object?>();
		foreach (var name in Player.Colors)
		{
			var number = Array.IndexOf(PlayerColorNames, name);
			colors.Add(number > 0 ? number - 1 : null);
		}
		var ganis = new SortedDictionary<string, string>(StringComparer.Ordinal);
		for (var i = 0; i < PlayerGaniNames.Length; i++)
			ganis[PlayerGaniNames[i]] = Player.Ganis[i];
		var output = McpAppMap();
		output["HEAD"] = Player.Head;
		output["BODY"] = Player.Body;
		output["SHIELD"] = Player.Shield;
		output["SWORD"] = Player.Sword;
		output["ATTR1"] = Player.Hat;
		output["nick"] = Player.Nick;
		output["colors"] = colors;
		output["ganis"] = ganis;
		return output;
	}

	/// <summary>The level editor shortcuts as the tools show them.</summary>
	private SortedDictionary<string, string> McpAppLevelKeybinds()
	{
		var output = new SortedDictionary<string, string>(StringComparer.Ordinal);
		foreach (var definition in LevelKeyDefs)
		{
			if (definition.Action != "")
				output[definition.Action] = LevelBinding(definition.Action);
		}
		return output;
	}

	/// <summary>The animation editor shortcuts as the tools show them.</summary>
	private SortedDictionary<string, string> McpAppGaniKeybinds()
	{
		var output = new SortedDictionary<string, string>(StringComparer.Ordinal);
		foreach (var (action, label) in McpAppGaniActions)
		{
			var row = Keybinds.Find(entry => entry.Action == label);
			if (row is not null)
				output[action] = McpAppGaniBinding(row.Key);
		}
		return output;
	}

	/// <summary>A setting that is a flag.</summary>
	private static McpAppSetting McpAppFlag(Func<bool> get, Action<bool> set) => new(() => get(), value => set(value!.GetValue<bool>()), value => value is JsonValue scalar && scalar.TryGetValue<bool>(out _) ? "" : "must be a boolean");

	/// <summary>A setting that is a whole number in a range.</summary>
	private static McpAppSetting McpAppWhole(Func<int> get, Action<int> set, int low, int high) => new(() => get(), value => set((int)value!.GetValue<double>()), value =>
	{
		if (!McpAppIsNumber(value) || value!.GetValue<double>() != Math.Truncate(value.GetValue<double>()) || value.GetValue<double>() < low || value.GetValue<double>() > high)
			return string.Format(CultureInfo.InvariantCulture, "must be a whole number from {0} to {1}", low, high);
		return "";
	});

	/// <summary>A setting that is text.</summary>
	private static McpAppSetting McpAppTextSetting(Func<string> get, Action<string> set, Func<string, string> valid) => new(() => get(), value => set(value!.GetValue<string>()), value => McpAppIsString(value) ? valid(value!.GetValue<string>()) : "must be a string");

	/// <summary>The animation editor settings the tools change, by name.</summary>
	private Dictionary<string, McpAppSetting> McpAppGaniSettings() => new()
	{
		["font"] = McpAppTextSetting(() => UiFont, value => SetUiFont(value, UiFontStyle, UiFontSize), _ => ""),
		["font_size"] = new McpAppSetting(() => UiFontSize, value => SetUiFont("", UiFontStyle, (int)value!.GetValue<double>()), value => McpAppIsNumber(value) && new[] { 8.0, 10, 12, 14, 16, 18, 20 }.Contains(value!.GetValue<double>()) ? "" : "must be one of 8, 10, 12, 14, 16, 18, 20"),
		["font_style"] = McpAppTextSetting(() => McpAppFontStyles[UiFontStyle % McpAppFontStyles.Length], value => SetUiFont("", Array.IndexOf(McpAppFontStyles, value), UiFontSize), value => McpAppFontStyles.Contains(value) ? "" : "must be one of " + string.Join(", ", McpAppFontStyles)),
		["ui_scale"] = new McpAppSetting(() => UiScale / 100.0, value => UiScale = (int)Math.Round(value!.GetValue<double>() * 100, MidpointRounding.AwayFromZero), value => McpAppIsNumber(value) && value!.GetValue<double>() >= 0.5 && value.GetValue<double>() <= 2 ? "" : "must be from 0.5 to 2"),
		["swap_keys"] = McpAppFlag(() => SwapKeys, value => SwapKeys = value),
		["pixel_rendering"] = McpAppFlag(() => PixelPerfect, value => PixelPerfect = value),
		["human2_terrain"] = McpAppFlag(() => Human2Terrain, value => Human2Terrain = value),
		["show_hud"] = McpAppFlag(() => ShowHud, value => ShowHud = value),
		["auto_save"] = McpAppFlag(() => Autosave, value => Autosave = value),
		["show_gani_guides"] = McpAppFlag(() => GaniGuides, value => GaniGuides = value),
		["gif_animations"] = McpAppFlag(() => GifAnimations, value => GifAnimations = value),
		["light_effects"] = McpAppFlag(() => LightEffects, value => LightEffects = value),
		["show_placeholders"] = McpAppFlag(() => ShowPlaceholders, value => ShowPlaceholders = value),
		["timeline_previews"] = McpAppFlag(() => TimelinePreviews, value => TimelinePreviews = value),
		["show_grid"] = McpAppFlag(() => ShowGrid, value => ShowGrid = value),
		["selection_border_color"] = McpAppTextSetting(() => HexColor(SelBorderColor), value =>
		{
			if (ParseHexColor(value, out var color))
				SelBorderColor = color;
		}, McpAppColorProblem),
		["selection_border_thickness"] = McpAppWhole(() => SelBorderWidth, value => SelBorderWidth = value, 1, 10),
		["selection_border_opacity"] = McpAppWhole(() => SelBorderOpacity, value => SelBorderOpacity = value, 0, 100),
	};

	/// <summary>Names the problem of a colour that is not written #rrggbb.</summary>
	private static string McpAppColorProblem(string value) => !ParseHexColor(value, out _) || !value.StartsWith('#') ? "must be a colour like \"#00ff00\"" : "";

	/// <summary>The keys of a map in sorted order, joined.</summary>
	private static string McpAppSortedKeys(IEnumerable<string> keys) => string.Join(", ", keys.Order(StringComparer.Ordinal));

	/// <summary>Validates shortcut changes and reports the clashes they introduce.</summary>
	private static Dictionary<string, string> McpAppCheckBindings(McpArgs changes, Dictionary<string, string> current, Dictionary<string, string> defaults, string field)
	{
		var next = new Dictionary<string, string>(current);
		foreach (var (action, value) in changes.Json)
		{
			if (!current.ContainsKey(action))
				throw McpToolError.Failf("Unknown key binding {0}. Actions: {1}.", action, McpAppSortedKeys(current.Keys));
			if (!McpAppIsString(value))
				throw McpToolError.Failf("{0}.{1} must be a key such as \"F5\", \"ctrl+s\" or \" \" (space); an empty string restores \"{2}\".", field, action, defaults.GetValueOrDefault(action, ""));
			next[action] = McpAppDefault(value!.GetValue<string>(), defaults.GetValueOrDefault(action, ""));
		}
		var clashes = new List<string>();
		foreach (var action in changes.Json.Select(pair => pair.Key))
		{
			foreach (var other in next.Keys)
			{
				if (other != action && string.Equals(next[other], next[action], StringComparison.OrdinalIgnoreCase) && !string.Equals(current[other], current[action], StringComparison.OrdinalIgnoreCase))
					clashes.Add(string.Format(CultureInfo.InvariantCulture, "{0} and {1} ({2})", action, other, next[action]));
			}
		}
		if (clashes.Count > 0)
		{
			clashes.Sort(StringComparer.Ordinal);
			throw McpToolError.Failf("That would give two actions the same key: {0}. Change one of them in the same call.", string.Join("; ", clashes));
		}
		return next;
	}

	/// <summary>Applies the settings a call gives, after checking all of them.</summary>
	private SortedDictionary<string, object?> McpAppUpdateSettings(McpArgs args)
	{
		var scheme = args.Str("color_scheme");
		if (args.Has("color_scheme") && !CodeSchemeNames.Contains(scheme))
			throw McpToolError.Failf("Unknown colour scheme \"{0}\". Schemes: {1}.", scheme, string.Join(", ", CodeSchemeNames));
		var editor = args.Obj("editor").Json;
		var current = McpAppEditorSettings();
		foreach (var (key, value) in editor)
		{
			if (!current.TryGetValue(key, out var old))
				throw McpToolError.Failf("Unknown editor setting {0}. Settings: {1}.", key, McpAppSortedKeys(current.Keys));
			var valid = old switch
			{
				string => McpAppIsString(value),
				bool => value is JsonValue flag && flag.TryGetValue<bool>(out _),
				_ => McpAppIsNumber(value),
			};
			if (!valid)
				throw McpToolError.Failf("{0} has the wrong type (it is {1} now).", key, McpJson.Plain(old));
			if (key == "voidColor" && McpAppColorProblem(value!.GetValue<string>()) != "")
				throw McpToolError.Failf("voidColor {0}.", McpAppColorProblem(value.GetValue<string>()));
			if (key == "uiFontStyle" && !McpAppFontStyles.Contains(value!.GetValue<string>()))
				throw McpToolError.Failf("uiFontStyle must be one of {0}.", string.Join(", ", McpAppFontStyles));
		}
		var player = Player.Copy();
		foreach (var (key, value) in args.Obj("player").Json)
		{
			var isText = McpAppIsString(value);
			var known = key is "HEAD" or "BODY" or "SHIELD" or "SWORD" or "ATTR1" or "nick";
			if (known && isText)
			{
				var text = value!.GetValue<string>();
				switch (key)
				{
					case "HEAD":
						player.Head = text;
						break;
					case "BODY":
						player.Body = text;
						break;
					case "SHIELD":
						player.Shield = text;
						break;
					case "SWORD":
						player.Sword = text;
						break;
					case "ATTR1":
						player.Hat = text;
						break;
					default:
						player.Nick = text;
						break;
				}
			}
			else if (known)
			{
				throw McpToolError.Failf("{0} must be a string.", key);
			}
			else if (key == "colors")
			{
				if (value is not JsonArray list || list.Count > player.Colors.Length)
					throw McpToolError.Failf("colors must be an array of up to {0} colour numbers or null.", player.Colors.Length);
				for (var i = 0; i < list.Count; i++)
				{
					var entry = list[i];
					if (entry is null)
					{
						player.Colors[i] = "";
					}
					else if (McpAppIsNumber(entry) && entry.GetValue<double>() >= 0 && (int)entry.GetValue<double>() < PlayerColorNames.Length - 1)
					{
						player.Colors[i] = PlayerColorNames[(int)entry.GetValue<double>() + 1];
					}
					else
					{
						throw McpToolError.Failf("colors[{0}] must be a colour number from 0 to {1}, or null.", i, PlayerColorNames.Length - 2);
					}
				}
			}
			else if (key == "ganis")
			{
				if (value is not JsonObject ganis)
					throw McpToolError.Failf("ganis must be an object.");
				foreach (var (name, file) in ganis)
				{
					var index = Array.IndexOf(PlayerGaniNames, name);
					if (index < 0 || !McpAppIsString(file))
						throw McpToolError.Failf("ganis takes file names for {0}.", string.Join(", ", PlayerGaniNames));
					player.Ganis[index] = file!.GetValue<string>();
				}
			}
			else
			{
				throw McpToolError.Failf("Unknown player setting {0}. Settings: {1}.", key, McpAppSortedKeys(McpAppPlayerSettings().Keys));
			}
		}
		var levelDefaults = new Dictionary<string, string>();
		foreach (var definition in LevelKeyDefs)
		{
			if (definition.Action != "")
				levelDefaults[definition.Action] = definition.Default;
		}
		var levelKeys = McpAppCheckBindings(args.Obj("keybinds"), new Dictionary<string, string>(McpAppLevelKeybinds()), levelDefaults, "keybinds");
		var ganiDefaults = new Dictionary<string, string>();
		foreach (var (action, label) in McpAppGaniActions)
		{
			var row = Keybinds.Find(entry => entry.Action == label);
			if (row is not null)
				ganiDefaults[action] = McpAppGaniBinding(row.Default);
		}
		var ganiKeys = McpAppCheckBindings(args.Obj("gani_keybinds"), new Dictionary<string, string>(McpAppGaniKeybinds()), ganiDefaults, "gani_keybinds");
		var ganiSettings = McpAppGaniSettings();
		foreach (var (name, value) in args.Obj("gani_editor").Json)
		{
			if (!ganiSettings.TryGetValue(name, out var setting))
				throw McpToolError.Failf("Unknown gani editor setting {0}. Settings: {1}.", name, McpAppSortedKeys(ganiSettings.Keys));
			var problem = setting.Check(value);
			if (problem != "")
				throw McpToolError.Failf("gani_editor.{0} {1}.", name, problem);
		}
		foreach (var (name, value) in args.Obj("gani_editor").Json)
			ganiSettings[name].Set(value);
		foreach (var action in args.Obj("gani_keybinds").Json.Select(pair => pair.Key))
		{
			var label = McpAppGaniActions.First(entry => entry.Action == action).Label;
			foreach (var row in Keybinds)
			{
				if (row.Action == label)
					row.Key = McpAppStoredBinding(ganiKeys[action]);
			}
		}
		if (args.Has("color_scheme"))
			SetCodeScheme(scheme);
		foreach (var (key, value) in editor)
		{
			switch (key)
			{
				case "nickFontSize":
					NickFontSize = (int)value!.GetValue<double>();
					break;
				case "chatFontSize":
					ChatFontSize = (int)value!.GetValue<double>();
					break;
				case "uiFont":
					SetUiFont(value!.GetValue<string>(), UiFontStyle, UiFontSize);
					break;
				case "uiFontSize":
					SetUiFont("", UiFontStyle, (int)value!.GetValue<double>());
					break;
				case "uiFontStyle":
					SetUiFont("", Array.IndexOf(McpAppFontStyles, value!.GetValue<string>()), UiFontSize);
					break;
				case "uiScale":
					UiScale = Math.Clamp((int)Math.Round(value!.GetValue<double>() * 100, MidpointRounding.AwayFromZero), 50, 200);
					break;
				case "voidColor":
					if (ParseHexColor(value!.GetValue<string>(), out var color))
						VoidColor = color;
					break;
				case "playFlowers":
					PlayFlowers = value!.GetValue<bool>();
					break;
				case "objectPickup":
					ObjectPickup = value!.GetValue<bool>();
					break;
			}
		}
		Player = player;
		foreach (var action in args.Obj("keybinds").Json.Select(pair => pair.Key))
			AssignKeybind("level:" + action, levelKeys[action]);
		SaveSettings();
		var output = McpAppMap();
		output["color_scheme"] = CodeScheme;
		output["editor"] = McpAppEditorSettings();
		output["player"] = McpAppPlayerSettings();
		if (args.Has("keybinds"))
			output["keybinds"] = McpAppLevelKeybinds();
		if (args.Has("gani_keybinds"))
			output["gani_keybinds"] = McpAppGaniKeybinds();
		if (args.Has("gani_editor"))
		{
			var values = McpAppMap();
			foreach (var (name, setting) in ganiSettings)
				values[name] = setting.Get();
			output["gani_editor"] = values;
		}
		return output;
	}

	/// <summary>Finds a picture by file path or bundled name.</summary>
	private PixelImage McpAppFindImage(string name)
	{
		if (Path.IsPathRooted(name))
		{
			byte[] data;
			try
			{
				data = File.ReadAllBytes(name);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				throw McpToolError.Failf("No such file: {0}", name);
			}
			return ImageCodec.Decode(data) ?? throw McpToolError.Failf("{0} could not be read as an image.", name);
		}
		foreach (var folder in new[] { "images/", "images/particleemu/" })
		{
			if (Assets.Image(folder + name) is { } image)
				return image;
		}
		throw McpToolError.Failf("No image named \"{0}\" is bundled with Forge or in the workspace folder. app_list_bundled_files and workspace_find_files list what there is.", name);
	}

	/// <summary>Frames a picture with tile coordinates along its top and left edges.</summary>
	private PixelImage McpAppWithGrid(PixelImage source, RectI area, double pixelsPerTile, int step, int dividers)
	{
		const int Margin = 22;
		var size = new PointI(source.Width + Margin, source.Height + Margin);
		return McpAppPaint(size, c =>
		{
			c.Fill(RectI.From(0, 0, size.X, size.Y), new Rgba(0x11, 0x11, 0x11));
			c.DrawImage(source, RectI.From(Margin, Margin, size.X, size.Y), true);
			(Rgba Line, Rgba Text) Style(int n) => dividers > 0 && n % dividers == 0 ? (new Rgba(255, 255, 0, 230), new Rgba(255, 255, 0)) : (new Rgba(255, 255, 255, 71), new Rgba(0xdd, 0xdd, 0xdd));
			for (var column = (area.Min.X + step - 1) / step * step; column <= area.Max.X; column += step)
			{
				var (line, text) = Style(column);
				var x = Margin + (int)Math.Round((column - area.Min.X) * pixelsPerTile, MidpointRounding.AwayFromZero);
				c.Fill(RectI.From(x, Margin - 4, x + 1, size.Y), line);
				if (column < area.Max.X)
					c.Text(RectI.From(x + 2, 4, x + 60, Margin), column.ToString(CultureInfo.InvariantCulture), 10, text, TextAlign.Start);
			}
			for (var row = (area.Min.Y + step - 1) / step * step; row <= area.Max.Y; row += step)
			{
				var (line, text) = Style(row);
				var y = Margin + (int)Math.Round((row - area.Min.Y) * pixelsPerTile, MidpointRounding.AwayFromZero);
				c.Fill(RectI.From(Margin - 4, y, size.X, y + 1), line);
				if (row < area.Max.Y)
					c.Text(RectI.From(0, y + 1, Margin - 2, y + 15), row.ToString(CultureInfo.InvariantCulture), 10, text, TextAlign.End);
			}
		});
	}

	/// <summary>Shows a region of a picture, magnified, with a grid.</summary>
	private McpResult McpAppViewImage(McpArgs args)
	{
		var name = args.Str("image");
		var image = McpAppFindImage(name);
		var x = args.Int("x");
		var y = args.Int("y");
		if (x >= image.Width || y >= image.Height)
			throw McpToolError.Failf("{0} is {1}x{2} pixels; the region starts outside it.", name, image.Width, image.Height);
		var width = Math.Min(args.IntOr("width", image.Width - x), image.Width - x);
		var height = Math.Min(args.IntOr("height", image.Height - y), image.Height - y);
		var scale = args.Int("scale");
		if (scale == 0)
			scale = Math.Max(1, Math.Min(8, 960 / Math.Max(width, height)));
		var grid = args.IntOr("grid", 16);
		var step = 16;
		foreach (var count in new[] { 1, 2, 4, 8 })
		{
			if (count * grid * scale >= 30)
			{
				step = count;
				break;
			}
		}
		var crop = McpAppCrop(image, RectI.From(x, y, x + width, y + height));
		var framed = McpAppWithGrid(McpAppResize(crop, scale, false, new Rgba(0x3a, 0x3a, 0x3a)), RectI.From(x, y, x + width, y + height), scale, grid * step, 0);
		var showing = McpAppMap();
		showing["x"] = x;
		showing["y"] = y;
		showing["width"] = width;
		showing["height"] = height;
		var meta = McpAppMap();
		meta["image"] = name;
		meta["size"] = image.Width.ToString(CultureInfo.InvariantCulture) + "x" + image.Height.ToString(CultureInfo.InvariantCulture);
		meta["showing"] = showing;
		meta["scale"] = scale;
		meta["grid_every_pixels"] = grid * step;
		return McpResult.Parts(meta, McpAppPicture(framed));
	}

	/// <summary>The text of the example style sheet.</summary>
	private string McpAppExampleTheme()
	{
		var data = Assets.Read(ExampleThemeFile) ?? throw McpToolError.Failf("The example theme could not be read: file not found");
		return Encoding.UTF8.GetString(data);
	}

	/// <summary>The server state without its token, as the settings tool shows it.</summary>
	private Dictionary<string, object?> McpAppServerStatus()
	{
		var status = McpAvailable ? McpStatusNow() : null;
		var remote = status?.RemoteControl;
		return new Dictionary<string, object?>
		{
			["enabled"] = status?.Enabled ?? false,
			["running"] = status?.Running ?? false,
			["port"] = status?.Port ?? 0,
			["activePort"] = status?.ActivePort ?? 0,
			["url"] = status?.Url ?? "",
			["token"] = "",
			["frontendReady"] = status?.FrontendReady ?? false,
			["tools"] = status?.Tools ?? 0,
			["client"] = status?.Client ?? "",
			["error"] = status?.Error ?? "",
			["remoteControl"] = new Dictionary<string, object?>
			{
				["enabled"] = remote?.Enabled ?? false,
				["connected"] = remote?.Connected ?? false,
				["busy"] = remote?.Busy ?? false,
				["command"] = remote?.Command ?? "",
				["resolved"] = remote?.Resolved ?? "",
				["tools"] = remote?.Tools,
				["error"] = remote?.Error ?? "",
			},
		};
	}

	/// <summary>Registers the settings, theme, bundled file and image tools.</summary>
	private void McpAppRegisterSettingsTools(McpRegistry registry)
	{
		registry.Tool("app_get_custom_css", args =>
		{
			var output = McpAppMap();
			if (!args.Bool("example"))
			{
				output["source"] = "applied theme";
				output["applied"] = CustomCss != "";
				output["characters"] = Encoding.UTF8.GetByteCount(CustomCss);
				output["css"] = CustomCss;
				return output;
			}
			var css = McpAppExampleTheme();
			output["source"] = "example-theme.css";
			output["characters"] = Encoding.UTF8.GetByteCount(css);
			output["css"] = css;
			return output;
		});
		registry.Tool("app_set_custom_css", args =>
		{
			var css = args.Str("css");
			var example = args.Bool("example");
			if (example && css != "")
				throw McpToolError.Failf("Give css or example, not both.");
			if (!example && !args.Has("css"))
				throw McpToolError.Failf("Give the css to apply (empty to remove the theme), or example: true.");
			if (example)
				css = McpAppExampleTheme();
			SetCustomCss(css);
			var output = McpAppMap();
			output["applied"] = CustomCss != "";
			output["characters"] = Encoding.UTF8.GetByteCount(CustomCss);
			if (example)
				output["source"] = "example-theme.css";
			return output;
		});
		registry.Tool("app_list_bundled_files", args =>
		{
			var kind = args.Str("kind");
			var query = args.Str("query").ToLowerInvariant();
			var files = new List<string>();
			foreach (var file in Assets.ListFiles(McpAppBundledFolders.GetValueOrDefault(kind, "")))
			{
				var name = file[(file.LastIndexOf('/') + 1)..];
				if (name != "index.json" && name.Contains(query, StringComparison.OrdinalIgnoreCase))
					files.Add(name);
			}
			var output = McpAppMap();
			output["kind"] = kind;
			output["count"] = files.Count;
			output["files"] = files;
			return output;
		});
		registry.Tool("app_view_image", McpAppViewImage);
		registry.Tool("app_get_settings", _ =>
		{
			var gani = McpAppMap();
			foreach (var (name, setting) in McpAppGaniSettings())
				gani[name] = setting.Get();
			var css = McpAppMap();
			css["applied"] = CustomCss != "";
			css["characters"] = Encoding.UTF8.GetByteCount(CustomCss);
			var output = McpAppMap();
			output["color_scheme"] = McpAppDefault(CodeScheme, "Default");
			output["color_schemes"] = CodeSchemeNames;
			output["custom_css"] = css;
			output["editor"] = McpAppEditorSettings();
			output["keybinds"] = McpAppLevelKeybinds();
			output["player"] = McpAppPlayerSettings();
			output["gani_editor"] = gani;
			output["gani_keybinds"] = McpAppGaniKeybinds();
			output["mcp"] = McpAppServerStatus();
			return output;
		});
		registry.Tool("app_update_settings", McpAppUpdateSettings);
		McpAppUnlockedAsync(registry, "app_check_for_update", async _ =>
		{
			var current = AppVersion();
			var output = McpAppMap();
			UpdateOffer? offer;
			try
			{
				offer = await Host.CheckForUpdateAsync().ConfigureAwait(true);
			}
			catch (Exception failure) when (failure is not OutOfMemoryException)
			{
				output["current_version"] = current;
				output["update_available"] = false;
				output["could_not_check"] = failure.Message;
				return output;
			}
			var available = offer is not null && offer.Version != "" && IsNewerVersion(offer.Version, current);
			output["current_version"] = current;
			output["update_available"] = available;
			output["latest_version"] = available ? offer!.Version : current;
			return output;
		});
	}
}
