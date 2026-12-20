using Avalonia.Input;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Maps the keys of the window system to the names of <see cref="KeyNames"/>.</summary>
public static class KeyMap
{
	/// <summary>The name of a key, or null for one that has none.</summary>
	public static string? Name(Key key)
	{
		if (key >= Key.A && key <= Key.Z)
			return ((char)('A' + (key - Key.A))).ToString();
		if (key >= Key.D0 && key <= Key.D9)
			return ((char)('0' + (key - Key.D0))).ToString();
		if (key >= Key.NumPad0 && key <= Key.NumPad9)
			return ((char)('0' + (key - Key.NumPad0))).ToString();
		if (key >= Key.F1 && key <= Key.F24)
			return "F" + (key - Key.F1 + 1);
		return key switch
		{
			Key.Escape => KeyNames.Escape,
			Key.Return => KeyNames.Return,
			Key.Back => KeyNames.DeleteBackward,
			Key.Delete => KeyNames.DeleteForward,
			Key.Left => KeyNames.LeftArrow,
			Key.Right => KeyNames.RightArrow,
			Key.Up => KeyNames.UpArrow,
			Key.Down => KeyNames.DownArrow,
			Key.Home => KeyNames.Home,
			Key.End => KeyNames.End,
			Key.PageUp => KeyNames.PageUp,
			Key.PageDown => KeyNames.PageDown,
			Key.Tab => KeyNames.Tab,
			Key.Space => KeyNames.Space,
			Key.OemOpenBrackets => "[",
			Key.OemCloseBrackets => "]",
			Key.OemComma => ",",
			Key.OemPeriod => ".",
			Key.OemMinus => "-",
			Key.OemPlus => "=",
			Key.OemSemicolon => ";",
			Key.OemQuotes => "'",
			Key.OemQuestion => "/",
			Key.OemPipe => "\\",
			Key.OemTilde => "`",
			Key.Add => "+",
			Key.Subtract => "-",
			Key.Multiply => "*",
			Key.Divide => "/",
			Key.Decimal => ".",
			Key.Insert => "Insert",
			_ => null,
		};
	}
}
