using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private bool _playMenuOpen;
	private int _playWeaponSel;
	private RectI _playArea;

	/// <summary>The weapons the player holds, by name and picture.</summary>
	public List<(string Name, string Image)> PlayWeapons { get; } = [];

	private string PlayKeyName(int action) => action switch
	{
		6 => FormatBinding(LevelBinding("grab")),
		5 => "Space",
		4 => "F",
		9 => FormatBinding(LevelBinding("qmenu")),
		_ => "",
	};

	private bool HandlePlayMenuKey(KeyEventData key)
	{
		if (!key.Pressed || _playChatOpen || _playSignOpen)
			return false;
		if (LevelKeyIs(key, "qmenu"))
		{
			_playMenuOpen = !_playMenuOpen;
			_keyLeft = _keyRight = _keyUp = _keyDown = false;
			return true;
		}
		if (!_playMenuOpen)
			return false;
		var count = PlayWeapons.Count;
		if (key.Name == KeyNames.Escape)
			_playMenuOpen = false;
		else if (count > 0 && (key.Name == KeyNames.LeftArrow || key.Name == KeyNames.UpArrow || key.Name == "A" || key.Name == "W"))
			_scriptWorld?.SelectWeapon(_playWeaponSel = (_playWeaponSel + count - 1) % count);
		else if (count > 0 && (key.Name == KeyNames.RightArrow || key.Name == KeyNames.DownArrow || key.Name == "D" || key.Name == "S"))
			_scriptWorld?.SelectWeapon(_playWeaponSel = (_playWeaponSel + 1) % count);
		else if (key.Name == KeyNames.Space || key.Name == KeyNames.Return || key.Name == KeyNames.Enter || key.Name == "F")
			_playMenuOpen = false;
		return true;
	}

	private void DrawPlayMenu(UiContext c, RectI window)
	{
		if (!_playMenuOpen || _playLetters is not { } letters)
			return;
		int left = 0x10, top = 0x50, height = (window.Dy - 0x51) / 16, width = (window.Dx - 0x11) / 16;
		void Glyph(int index, int gx, int gy)
		{
			var source = RectI.From(index % 16 * 16, index / 16 * 32, index % 16 * 16 + 16, index / 16 * 32 + 32);
			c.DrawSubImage(letters, source, RectI.From(window.Min.X + gx, window.Min.Y + gy, window.Min.X + gx + 16, window.Min.Y + gy + 32), true);
		}
		int right = left + (width - 1) * 16, bottom = top + (height - 2) * 16;
		for (var step = 1; step <= width - 2; step++)
		{
			Glyph(0x64, left + step * 16, top);
			Glyph(0x65, left + step * 16, bottom);
		}
		for (var step = 1; step <= (height - 3) / 2; step++)
		{
			Glyph(0x66, left, top + step * 32);
			Glyph(0x67, right, top + step * 32);
		}
		Glyph(0x60, left, top);
		Glyph(0x61, right, top);
		Glyph(0x62, left, bottom);
		Glyph(0x63, right, bottom);
		var outer = letters.At(0xfe, 0xdf);
		if (outer.A != 0)
			c.Fill(RectI.From(window.Min.X + left + 16, window.Min.Y + top + 24, window.Min.X + left + (width - 1) * 16, window.Min.Y + top + (height - 2) * 16), outer);
		var inner = letters.At(0xff, 0xdf);
		if (inner.A != 0)
			c.Fill(RectI.From(window.Min.X + left + 24, window.Min.Y + top + 24, window.Min.X + left + (width - 1) * 16 - 8, window.Min.Y + top + (height - 2) * 16 - 8), inner);
		var x = left + 0x30;
		var y = top + 0x30;
		for (var index = 0; index < PlayWeapons.Count; index++)
		{
			var (name, image) = PlayWeapons[index];
			var icon = PlayWeaponIcon(name, image);
			var cell = Math.Max(48, (icon?.Source.Dx ?? 32) + 16);
			if (x + cell > window.Dx - 0x30)
			{
				x = left + 0x30;
				y += 64;
			}
			var box = RectI.From(window.Min.X + x, window.Min.Y + y, window.Min.X + x + cell, window.Min.Y + y + 56);
			if (index == _playWeaponSel)
				c.Fill(box, new Rgba(255, 212, 128));
			if (icon is var (picture, source))
				c.DrawSubImage(picture, source, RectI.From(box.Min.X + (cell - source.Dx) / 2, box.Min.Y + 5, box.Min.X + (cell - source.Dx) / 2 + source.Dx, box.Min.Y + 5 + source.Dy), true);
			c.TextFont(RectI.From(box.Min.X, box.Max.Y - 18, box.Max.X, box.Max.Y), name, 14, "Arial", index == _playWeaponSel ? new Rgba(255, 255, 255) : new Rgba(0, 0, 0), TextAlign.Center);
			x += cell + 8;
		}
	}
}
