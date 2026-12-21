using System;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The mouse buttons held during an event.</summary>
[Flags]
public enum PointerButtons
{
	/// <summary>None.</summary>
	None = 0,

	/// <summary>The primary button.</summary>
	Primary = 1,

	/// <summary>The secondary button.</summary>
	Secondary = 2,

	/// <summary>The tertiary button.</summary>
	Tertiary = 4,
}

/// <summary>The keyboard modifiers held during an event.</summary>
[Flags]
public enum KeyModifiers
{
	/// <summary>None.</summary>
	None = 0,

	/// <summary>Control, or Command on a Mac.</summary>
	Ctrl = 1,

	/// <summary>Shift.</summary>
	Shift = 2,

	/// <summary>Alt.</summary>
	Alt = 4,
}
