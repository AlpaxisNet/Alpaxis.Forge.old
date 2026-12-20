using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>A level editor shortcut; an entry without an action is a section heading.</summary>
	/// <param name="Action">The action.</param>
	/// <param name="Label">The label.</param>
	/// <param name="Default">The default binding.</param>
	internal sealed record LevelKeyDef(string Action, string Label, string Default);

	/// <summary>The level editor shortcuts.</summary>
	internal static readonly IReadOnlyList<LevelKeyDef> LevelKeyDefs =
	[
		new("", "Editor", ""),
		new("undo", "Undo", "ctrl+z"), new("redo", "Redo", "ctrl+y"), new("save", "Save", "ctrl+s"), new("copy", "Copy", "ctrl+c"), new("cut", "Cut", "ctrl+x"), new("paste", "Paste", "ctrl+v"),
		new("delete", "Delete", "Delete"), new("playMode", "Play Mode", "F4"), new("about", "About", "F1"), new("settings", "Settings", "F2"),
		new("selectTool", "Select Tool", "s"), new("drawTool", "Draw Tool", "d"), new("eraseTool", "Erase Tool", "e"), new("fillTool", "Flood Fill Tool", "f"),
		new("toggleGrid", "Toggle Grid", "g"), new("centerView", "Center View", "c"), new("snapGrid", "Snap to Grid", "m"), new("swapTiles", "Swap Primary/Secondary Tile", "x"),
		new("", "Play Mode", ""),
		new("openChat", "Open Chat", "Enter"), new("debugInfo", "Debug Info", "1"), new("debugOverlay", "Debug Overlay", "2"), new("editBypass", "Edit Bypass", "3"), new("grab", "Grab/Interact", "e"), new("hide", "Hide/Unhide", "e"), new("qmenu", "Weapon Menu", "q"),
	];

	private static readonly Dictionary<string, string> RefKeyNames = new()
	{
		[KeyNames.DeleteForward] = "Delete",
		[KeyNames.DeleteBackward] = "Backspace",
		[KeyNames.Escape] = "Escape",
		[KeyNames.Return] = "Enter",
		[KeyNames.Enter] = "Enter",
		[KeyNames.Space] = " ",
		[KeyNames.Tab] = "Tab",
		[KeyNames.UpArrow] = "ArrowUp",
		[KeyNames.DownArrow] = "ArrowDown",
		[KeyNames.LeftArrow] = "ArrowLeft",
		[KeyNames.RightArrow] = "ArrowRight",
		[KeyNames.Home] = "Home",
		[KeyNames.End] = "End",
		[KeyNames.PageUp] = "PageUp",
		[KeyNames.PageDown] = "PageDown",
	};

	/// <summary>The shortcuts the user changed, by action.</summary>
	public Dictionary<string, string> LevelKeys { get; set; } = [];

	/// <summary>The binding of a level action: the user's, or the default.</summary>
	public string LevelBinding(string action)
	{
		if (LevelKeys.TryGetValue(action, out var binding) && binding != "")
			return binding;
		foreach (var definition in LevelKeyDefs)
			if (definition.Action == action)
				return definition.Default;
		return "";
	}

	/// <summary>The name a key goes by in stored bindings.</summary>
	public static string RefKeyName(string name)
	{
		if (RefKeyNames.TryGetValue(name, out var stored))
			return stored;
		return name.Length == 1 ? name.ToLowerInvariant() : name;
	}

	/// <summary>Writes a key press the way level shortcuts are stored.</summary>
	public static string RefBinding(KeyEventData key)
	{
		var text = "";
		if ((key.Modifiers & KeyModifiers.Ctrl) != 0)
			text += "ctrl+";
		if ((key.Modifiers & KeyModifiers.Shift) != 0)
			text += "shift+";
		if ((key.Modifiers & KeyModifiers.Alt) != 0)
			text += "alt+";
		return text + RefKeyName(key.Name);
	}

	/// <summary>Splits a stored binding into its modifiers and key name.</summary>
	public static (KeyModifiers Modifiers, string Name) SplitBinding(string binding)
	{
		if (binding == "+")
			return (KeyModifiers.None, "+");
		var parts = binding.Split('+');
		var modifiers = KeyModifiers.None;
		for (var index = 0; index < parts.Length - 1; index++)
		{
			modifiers |= parts[index].ToLowerInvariant() switch
			{
				"ctrl" => KeyModifiers.Ctrl,
				"shift" => KeyModifiers.Shift,
				"alt" => KeyModifiers.Alt,
				_ => KeyModifiers.None,
			};
		}
		return (modifiers, parts[^1]);
	}

	/// <summary>Whether a key press is the stored binding.</summary>
	public static bool MatchBinding(KeyEventData key, string binding)
	{
		var (modifiers, name) = SplitBinding(binding);
		if (binding is "+" or "-")
			return key.Name == binding;
		return name != "" && key.Modifiers == modifiers && string.Equals(RefKeyName(key.Name), name, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>Whether a key press runs a level action.</summary>
	public bool LevelKeyIs(KeyEventData key, string action) => MatchBinding(key, LevelBinding(action));

	/// <summary>Formats a binding for display.</summary>
	public static string FormatBinding(string binding)
	{
		if (binding == "")
			return "—";
		var (modifiers, name) = SplitBinding(binding);
		var text = "";
		if ((modifiers & KeyModifiers.Ctrl) != 0)
			text += "Ctrl+";
		if ((modifiers & KeyModifiers.Shift) != 0)
			text += "Shift+";
		if ((modifiers & KeyModifiers.Alt) != 0)
			text += "Alt+";
		if (name == " ")
			return text + "Space";
		if (name.Equals("escape", StringComparison.OrdinalIgnoreCase))
			return text + "Esc";
		if (name.Equals("delete", StringComparison.OrdinalIgnoreCase))
			return text + "Del";
		if (name.Length > 1)
			return text + name[..1].ToUpperInvariant() + name[1..];
		return text + name;
	}

	/// <summary>The hint of a level tool button: its label and key.</summary>
	public string LevelTip(string label, string action) => string.Create(CultureInfo.InvariantCulture, $"{label} ({FormatBinding(LevelBinding(action))})");

	/// <summary>Runs a level editor shortcut; keys that were rebound away from their action are swallowed. Returns whether the key was used.</summary>
	public bool HandleLevelKey(KeyEventData key)
	{
		if (!key.Pressed || Active < 0 || Active >= Docs.Count || Docs[Active].Kind != DocKind.Level || AnyModal() || LinkPickOpen)
			return false;
		var level = Docs[Active].Level!;
		if (PlayMode)
		{
			if (LevelKeyIs(key, "playMode"))
				TogglePlay();
			else if (key.Name != "F4")
				return false;
			return true;
		}
		var run = new Dictionary<string, Action>
		{
			["undo"] = () => level.Undo(),
			["redo"] = () => level.Redo(),
			["save"] = () => SaveActive(),
			["delete"] = () => DeleteSelection(),
			["playMode"] = () => TogglePlay(),
			["copy"] = () => CopySelection(false),
			["cut"] = () => CopySelection(true),
			["paste"] = () => PasteSelection(),
			["about"] = () =>
			{
				CloseModals();
				ShowAbout = true;
			},
			["settings"] = () =>
			{
				CloseModals();
				ShowSettings = true;
			},
			["selectTool"] = () => level.Tool = EditTool.Select,
			["drawTool"] = () => level.Tool = EditTool.Draw,
			["eraseTool"] = () => level.Tool = EditTool.Eraser,
			["fillTool"] = () => level.Tool = EditTool.Fill,
			["toggleGrid"] = () => level.ShowGrid = !level.ShowGrid,
			["centerView"] = () => level.CenterPending = true,
			["snapGrid"] = () => level.Snap = !level.Snap,
			["swapTiles"] = () => SwapSelectedTiles(level),
		};
		foreach (var definition in LevelKeyDefs)
		{
			if (run.TryGetValue(definition.Action, out var action) && LevelKeyIs(key, definition.Action))
			{
				action();
				return true;
			}
		}
		foreach (var definition in LevelKeyDefs)
			if (run.ContainsKey(definition.Action) && MatchBinding(key, definition.Default))
				return true;
		return false;
	}
}
