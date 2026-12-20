using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.TextEditing;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The state of a single-line text field.</summary>
public sealed class InputState
{
	private bool _started;

	/// <summary>The text, caret and history.</summary>
	public TextEditorModel Editor { get; } = new() { SingleLine = true };

	/// <summary>The pointer area of the field.</summary>
	public PointerArea Area { get; } = new();

	/// <summary>How far the text is scrolled to the left, in pixels.</summary>
	public int ScrollX { get; set; }

	/// <summary>Set when Return was pressed in the field; the owner clears it.</summary>
	public bool Submitted { get; set; }

	/// <summary>Whether the field was given its text.</summary>
	internal bool Started => _started;

	/// <summary>The text of the field.</summary>
	public string Text => Editor.Text;

	/// <summary>Gives the field its text.</summary>
	public void SetText(string text)
	{
		_started = true;
		Editor.SingleLine = true;
		Editor.SetText(text);
	}

	internal void Start(string text)
	{
		if (_started)
			return;
		SetText(text);
	}
}

public sealed partial class UiContext
{
	/// <summary>Whether a text field has the keyboard.</summary>
	public bool Focused(InputState state) => Frame.IsFocused(state);

	/// <summary>Draws a text field in the body size and returns its text.</summary>
	public (string Text, bool Ok) Input(InputState state, RectI rect, string text, string hint) => InputSized(state, rect, text, hint, Metrics.BodySize, 8);

	/// <summary>Draws a text field with a font size and a text inset and returns its text.</summary>
	public (string Text, bool Ok) InputSized(InputState state, RectI rect, string text, string hint, double size, int inset)
	{
		state.Start(text);
		var info = state.Area.Update(Frame, rect, PointerCursor.Text);
		var editor = state.Editor;
		var focused = Frame.IsFocused(state);
		var lineHeight = Measure("Ag", size, Metrics.FontName, 1 << 20, TextAlign.Start).Y;
		if (lineHeight < 1)
			lineHeight = Sp(size);
		if (lineHeight + 2 > rect.Dy)
			lineHeight = Math.Max(1, rect.Dy - 2);
		var top = rect.Min.Y + (rect.Dy - (lineHeight + 2)) / 2;
		if (top < rect.Min.Y + 3)
			top = rect.Min.Y + 3;
		var inner = RectI.From(rect.Min.X + inset, top, rect.Max.X - inset, top + lineHeight + 2);
		if (info.Started)
		{
			Frame.Focus(state);
			focused = true;
		}
		if (focused)
			ReadKeys(state, inner.Dx);
		var shape = FieldFont(size);
		if (info.Started || info.Dragging)
		{
			var at = IndexAt(editor.Text, shape, info.Position.X - (inner.Min.X - rect.Min.X) + state.ScrollX);
			if (info.Started && info.Double)
				editor.SelectWordAt(at);
			else if (info.Started)
				editor.SetCaret(at, info.Shift);
			else
				editor.SetCaret(at, true);
		}
		Sunken(rect, Th.InputBg, Th.BorderLight, Th.Border);
		if (info.Hover || focused)
			Stroke(rect, 1, Th.InputFocus);
		var caretX = CaretX(editor.Text, editor.Caret, shape);
		if (caretX - state.ScrollX > inner.Dx - 1)
			state.ScrollX = caretX - inner.Dx + 1;
		if (caretX - state.ScrollX < 0)
			state.ScrollX = caretX;
		var textWidth = editor.Text == "" ? 0 : Painter.MeasureText(editor.Text, shape, 1 << 20, TextAlign.Start).X;
		if (textWidth - state.ScrollX < inner.Dx && state.ScrollX > 0)
			state.ScrollX = Math.Max(0, textWidth - inner.Dx + 1);
		Frame.WithClip(inner, () =>
		{
			if (editor.Text == "" && hint != "")
				Text(inner, hint, size, Th.Placeholder, TextAlign.Start);
			if (focused && editor.HasSelection)
			{
				var left = inner.Min.X - state.ScrollX + CaretX(editor.Text, editor.SelectionStart, shape);
				var right = inner.Min.X - state.ScrollX + CaretX(editor.Text, editor.SelectionEnd, shape);
				Painter.Fill(RectI.From(left, inner.Min.Y, right, inner.Max.Y), Map(Th.SelectionBg));
			}
			if (editor.Text != "")
				DrawRawAt(editor.Text, size, Th.InputText, inner.Min.X - state.ScrollX, inner.Min.Y);
			if (focused)
				Painter.Fill(RectI.From(inner.Min.X - state.ScrollX + caretX, inner.Min.Y, inner.Min.X - state.ScrollX + caretX + 1, inner.Max.Y), Map(Th.InputText));
		});
		return (editor.Text, true);
	}

	internal FontSpec FieldFont(double size) => new(Metrics.FontName, Math.Max(1, Sp(size)));

	internal int CaretX(string text, int index, FontSpec font) => index <= 0 || text == "" ? 0 : Painter.MeasureText(text[..Math.Min(index, text.Length)], font, 1 << 20, TextAlign.Start).X;

	internal int IndexAt(string text, FontSpec font, int x)
	{
		if (x <= 0 || text == "")
			return 0;
		var previous = 0;
		for (var index = 1; index <= text.Length; index++)
		{
			var width = CaretX(text, index, font);
			if (x < (previous + width) / 2)
				return index - 1;
			previous = width;
		}
		return text.Length;
	}

	internal void DrawRawAt(string text, double size, Rgba color, int x, int y) => Frame.WithOffset(x, y, () => Painter.DrawText(text, FieldFont(size), Map(color), 1 << 20, TextAlign.Start));

	private void ReadKeys(InputState state, int width)
	{
		var editor = state.Editor;
		foreach (var key in Frame.Keys.TakeKeys(state))
		{
			if (!key.Pressed)
				continue;
			var ctrl = (key.Modifiers & KeyModifiers.Ctrl) != 0;
			var shift = (key.Modifiers & KeyModifiers.Shift) != 0;
			switch (key.Name)
			{
				case KeyNames.LeftArrow:
					editor.MoveLeft(shift, ctrl);
					break;
				case KeyNames.RightArrow:
					editor.MoveRight(shift, ctrl);
					break;
				case KeyNames.Home:
					editor.Home(shift, true);
					break;
				case KeyNames.End:
					editor.End(shift, true);
					break;
				case KeyNames.DeleteBackward:
					if (ctrl)
						editor.DeleteWordBackward();
					else
						editor.Backspace();
					break;
				case KeyNames.DeleteForward:
					if (ctrl)
						editor.DeleteWordForward();
					else
						editor.DeleteForward();
					break;
				case KeyNames.Return or KeyNames.Enter:
					state.Submitted = true;
					break;
				case KeyNames.Escape:
					Frame.Focus(null);
					break;
				case "A" when ctrl:
					editor.SelectAll();
					break;
				case "C" when ctrl:
					if (editor.HasSelection)
						Frame.Keys.ClipboardOut = editor.SelectedText;
					break;
				case "X" when ctrl:
					if (editor.HasSelection)
						Frame.Keys.ClipboardOut = editor.Cut();
					break;
				case "Z" when ctrl:
					if (shift)
						editor.Redo();
					else
						editor.Undo();
					break;
				case "Y" when ctrl:
					editor.Redo();
					break;
			}
		}
		foreach (var typed in Frame.Keys.TakeTyped(state))
			editor.Insert(typed);
		foreach (var pasted in Frame.Keys.TakePasted(state))
			editor.Insert(pasted);
	}
}
