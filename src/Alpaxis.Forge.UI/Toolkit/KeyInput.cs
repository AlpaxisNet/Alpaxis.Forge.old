using System;
using System.Collections.Generic;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The names keys go by: letters and digits as themselves, the rest as the symbols below.</summary>
public static class KeyNames
{
	/// <summary>The escape key.</summary>
	public const string Escape = "⎋";

	/// <summary>The return key.</summary>
	public const string Return = "⏎";

	/// <summary>The enter key of a numeric pad.</summary>
	public const string Enter = "⌤";

	/// <summary>The backspace key.</summary>
	public const string DeleteBackward = "⌫";

	/// <summary>The delete key.</summary>
	public const string DeleteForward = "⌦";

	/// <summary>The left arrow.</summary>
	public const string LeftArrow = "←";

	/// <summary>The right arrow.</summary>
	public const string RightArrow = "→";

	/// <summary>The up arrow.</summary>
	public const string UpArrow = "↑";

	/// <summary>The down arrow.</summary>
	public const string DownArrow = "↓";

	/// <summary>The home key.</summary>
	public const string Home = "⇱";

	/// <summary>The end key.</summary>
	public const string End = "⇲";

	/// <summary>The page up key.</summary>
	public const string PageUp = "⇞";

	/// <summary>The page down key.</summary>
	public const string PageDown = "⇟";

	/// <summary>The tab key.</summary>
	public const string Tab = "Tab";

	/// <summary>The space bar.</summary>
	public const string Space = "Space";
}

/// <summary>A key going down or up.</summary>
/// <param name="Name">The name of the key.</param>
/// <param name="Pressed">True for down, false for up.</param>
/// <param name="Modifiers">The modifiers held.</param>
public readonly record struct KeyEventData(string Name, bool Pressed, KeyModifiers Modifiers);

/// <summary>The keyboard side of a frame: key events, typed text and pasted text, handed to whatever has the focus.</summary>
public sealed class KeyInput
{
	private readonly List<KeyEventData> _keys = [];
	private readonly List<string> _typed = [];
	private readonly List<string> _pasted = [];
	private List<KeyEventData> _frameKeys = [];
	private List<string> _frameTyped = [];
	private List<string> _framePasted = [];

	/// <summary>The part that has the focus.</summary>
	public object? Focus { get; set; }

	/// <summary>Text to put on the clipboard after the frame.</summary>
	public string? ClipboardOut { get; set; }

	/// <summary>Queues a key event.</summary>
	public void PostKey(KeyEventData data) => _keys.Add(data);

	/// <summary>Queues typed text.</summary>
	public void PostText(string text) => _typed.Add(text);

	/// <summary>Queues text pasted from the clipboard.</summary>
	public void PostPaste(string text) => _pasted.Add(text);

	/// <summary>Whether anything waits for the next frame.</summary>
	public bool HasPending => _keys.Count > 0 || _typed.Count > 0 || _pasted.Count > 0;

	/// <summary>Moves what was queued into the frame that starts.</summary>
	public void BeginFrame()
	{
		_frameKeys = [.. _keys];
		_frameTyped = [.. _typed];
		_framePasted = [.. _pasted];
		_keys.Clear();
		_typed.Clear();
		_pasted.Clear();
		ClipboardOut = null;
	}

	/// <summary>Takes the key events of the frame if the tag has the focus.</summary>
	public List<KeyEventData> TakeKeys(object tag)
	{
		if (!ReferenceEquals(Focus, tag))
			return [];
		var taken = _frameKeys;
		_frameKeys = [];
		return taken;
	}

	/// <summary>Takes the typed text of the frame if the tag has the focus.</summary>
	public List<string> TakeTyped(object tag)
	{
		if (!ReferenceEquals(Focus, tag))
			return [];
		var taken = _frameTyped;
		_frameTyped = [];
		return taken;
	}

	/// <summary>Takes the pasted text of the frame if the tag has the focus.</summary>
	public List<string> TakePasted(object tag)
	{
		if (!ReferenceEquals(Focus, tag))
			return [];
		var taken = _framePasted;
		_framePasted = [];
		return taken;
	}

	/// <summary>Gives back key events that were taken but not used.</summary>
	public void Return(IEnumerable<KeyEventData> keys) => _frameKeys.InsertRange(0, keys);
}
