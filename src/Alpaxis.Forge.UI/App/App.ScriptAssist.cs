using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>Completion and hover help of one script editor.</summary>
public sealed class ScriptAssist
{
	/// <summary>The suggestions of the open completion list.</summary>
	public List<ScriptSuggestion> Items { get; set; } = [];

	/// <summary>Whether the completion list is open.</summary>
	public bool Open { get; set; }

	/// <summary>Whether the list was opened with the key and may start with an empty prefix.</summary>
	public bool ByKey { get; set; }

	/// <summary>The index in the text where the word being completed starts.</summary>
	public int PrefixStart { get; set; }

	/// <summary>The suggestion that is selected.</summary>
	public int Selected { get; set; }

	/// <summary>The first row of the list that is shown.</summary>
	public int Top { get; set; }

	/// <summary>The entry whose help is shown; null when none.</summary>
	public RefFunction? Hover { get; set; }

	/// <summary>Where the pointer was when the help appeared.</summary>
	public PointI Anchor { get; set; }

	/// <summary>The character the pointer has rested on.</summary>
	public int Resting { get; set; } = -1;

	/// <summary>When the pointer came to rest.</summary>
	public DateTime RestingSince { get; set; }

	/// <summary>Whether the help for the resting character was looked up.</summary>
	public bool Looked { get; set; }

	/// <summary>The scroll position seen last.</summary>
	public int Scroll { get; set; }

	/// <summary>The text version seen last.</summary>
	public int Version { get; set; } = -1;

	/// <summary>The caret seen last.</summary>
	public int Caret { get; set; } = -1;

	/// <summary>The placeholders left of the snippet that was inserted last, as ranges of the text.</summary>
	public List<(int Start, int End)> Stops { get; set; } = [];

	/// <summary>The placeholder that is selected.</summary>
	public int Stop { get; set; }

	/// <summary>The length of the text when the placeholders were last adjusted.</summary>
	public int StopLength { get; set; }
}

public sealed partial class ForgeEditor
{
	private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(400);

	private static Rgba CodePaletteFunction(string name) => CodeColorsFor(name).Scopes["function.call"];

	/// <summary>Whether a script editor shows the stock editor colours.</summary>
	private bool DefaultCodeScheme => CodeScheme is "" or "Default";

	/// <summary>Whether a character is inside a comment or string of the script at an offset.</summary>
	private static bool InsideCommentOrString(string text, int caret) => ScriptHighlighter.Highlight(text).Any(token => token.Start < caret && ((token.Scope == "comment" && caret <= token.End) || (token.Scope == "string" && caret < token.End)));

	private static int WordStart(string text, int caret)
	{
		var from = caret;
		while (from > 0 && ScriptReference.IsWordChar(text[from - 1]))
			from--;
		if (from > 0 && text[from - 1] == '$')
			from--;
		return from;
	}

	private static void CloseCompletion(ScriptAssist assist)
	{
		assist.Open = false;
		assist.ByKey = false;
		assist.Items = [];
	}

	private bool ScriptKey(ScriptDoc sd, KeyEventData key)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		var ctrl = (key.Modifiers & KeyModifiers.Ctrl) != 0;
		if (assist.Open)
		{
			switch (key.Name)
			{
				case KeyNames.UpArrow:
					assist.Selected = Math.Max(0, assist.Selected - 1);
					return true;
				case KeyNames.DownArrow:
					assist.Selected = Math.Min(assist.Items.Count - 1, assist.Selected + 1);
					return true;
				case KeyNames.Return or KeyNames.Enter or KeyNames.Tab:
					ConfirmSuggestion(sd, assist.Selected);
					return true;
				case KeyNames.Escape:
					CloseCompletion(assist);
					return true;
			}
		}
		else if (key.Name == KeyNames.Space && ctrl)
		{
			assist.Open = true;
			assist.ByKey = true;
			assist.PrefixStart = WordStart(editor.Text, editor.Caret);
			assist.Selected = 0;
			assist.Top = 0;
			return true;
		}
		else if (key.Name == KeyNames.Tab && assist.Stops.Count > 0 && (key.Modifiers & KeyModifiers.Shift) == 0)
		{
			return NextStop(sd, 1);
		}
		return false;
	}

	private static bool NextStop(ScriptDoc sd, int step)
	{
		var assist = sd.Assist;
		var next = assist.Stop + step;
		if (next < 0 || next >= assist.Stops.Count)
		{
			assist.Stops = [];
			return false;
		}
		assist.Stop = next;
		var (start, end) = assist.Stops[next];
		sd.Editor.Editor.Select(start, end);
		return true;
	}

	private void ConfirmSuggestion(ScriptDoc sd, int index)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		if (index < 0 || index >= assist.Items.Count)
		{
			CloseCompletion(assist);
			return;
		}
		var item = assist.Items[index];
		CloseCompletion(assist);
		var start = assist.PrefixStart;
		var stops = new List<(int Start, int End)>();
		var text = item.NewText;
		var final = -1;
		if (item.Snippet)
		{
			var built = new System.Text.StringBuilder();
			for (var at = 0; at < text.Length; at++)
			{
				if (text[at] == '$' && at + 1 < text.Length && text[at + 1] == '0')
				{
					final = built.Length;
					at++;
				}
				else if (text[at] == '$' && at + 2 < text.Length && text[at + 1] == '{' && char.IsAsciiDigit(text[at + 2]))
				{
					var close = text.IndexOf('}', at);
					var colon = text.IndexOf(':', at);
					if (close < 0 || colon < 0 || colon > close)
					{
						built.Append(text[at]);
						continue;
					}
					var name = text[(colon + 1)..close];
					stops.Add((start + built.Length, start + built.Length + name.Length));
					built.Append(name);
					at = close;
				}
				else
				{
					built.Append(text[at]);
				}
			}
			text = built.ToString();
		}
		editor.Replace(start, editor.Caret, text, false);
		assist.Stops = stops;
		assist.Stop = 0;
		assist.StopLength = editor.Text.Length;
		if (stops.Count > 0)
			editor.Select(stops[0].Start, stops[0].End);
		else if (final >= 0)
			editor.SetCaret(start + final, false);
	}

	/// <summary>Draws a script editor with its scroll bar, reads its input and tells whether the text changed.</summary>
	private bool LayoutScriptEditor(UiContext c, RectI area, ScriptDoc sd)
	{
		var assist = sd.Assist;
		var state = sd.Editor;
		var editor = state.Editor;
		state.KeyHook = key => ScriptKey(sd, key);
		var before = editor.Version;
		var caretBefore = editor.Caret;
		c.WithClip(area, () => c.CodeEditor(state, area));
		var changed = editor.Version != before;
		if (changed)
		{
			assist.Hover = null;
			LoadReference();
			if (assist.Stops.Count > 0)
				AdjustStops(sd);
		}
		if (state.ScrollY != assist.Scroll)
		{
			assist.Scroll = state.ScrollY;
			assist.Hover = null;
		}
		if (state.ContentHeight > area.Dy)
		{
			sd.Scroll.Offset = state.ScrollY;
			ScrollBar(c, "codeScroll", area, sd.Scroll, state.ContentHeight);
			if (sd.Scroll.Offset != state.ScrollY)
				state.ScrollY = sd.Scroll.Offset;
		}
		UpdateCompletion(sd, state.Typed);
		UpdateHover(c, sd, area);
		if (editor.Caret != caretBefore && !changed)
			assist.Hover = null;
		if (changed)
			state.Tokens = ScriptHighlighter.Highlight(editor.Text);
		return changed;
	}

	private static void AdjustStops(ScriptDoc sd)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		var delta = editor.Text.Length - assist.StopLength;
		assist.StopLength = editor.Text.Length;
		if (delta == 0 || assist.Stop >= assist.Stops.Count)
			return;
		var current = assist.Stops[assist.Stop];
		if (editor.Caret < current.Start || editor.Caret > current.End + delta)
		{
			assist.Stops = [];
			return;
		}
		assist.Stops[assist.Stop] = (current.Start, Math.Max(current.Start, current.End + delta));
		for (var later = assist.Stop + 1; later < assist.Stops.Count; later++)
			assist.Stops[later] = (assist.Stops[later].Start + delta, assist.Stops[later].End + delta);
	}

	private void UpdateCompletion(ScriptDoc sd, string typed)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		var text = editor.Text;
		if (typed.Length > 0)
		{
			var single = typed.Length == 1;
			var input = typed[0];
			if (assist.Open)
			{
				if (!single || (input != '$' && !ScriptReference.IsWordChar(input)))
					CloseCompletion(assist);
			}
			else if (single && (input == '$' || ScriptReference.IsWordChar(input)) && (input is '$' or '_' || !InsideCommentOrString(text, editor.Caret)))
			{
				assist.Open = true;
				assist.ByKey = false;
				assist.PrefixStart = WordStart(text, editor.Caret);
				assist.Selected = 0;
				assist.Top = 0;
			}
		}
		if (!assist.Open)
			return;
		if (editor.Caret < assist.PrefixStart || assist.PrefixStart > text.Length)
		{
			CloseCompletion(assist);
			return;
		}
		var prefix = text[assist.PrefixStart..editor.Caret];
		for (var index = 0; index < prefix.Length; index++)
		{
			if (!(ScriptReference.IsWordChar(prefix[index]) || (index == 0 && prefix[index] == '$')))
			{
				CloseCompletion(assist);
				return;
			}
		}
		if (prefix == "" && !assist.ByKey)
		{
			CloseCompletion(assist);
			return;
		}
		LoadReference();
		assist.Items = ScriptReference.Suggest(_ref.Api ?? [], prefix);
		if (assist.Items.Count == 0)
		{
			if (_ref.Api is null && _ref.Loading)
				return;
			CloseCompletion(assist);
			return;
		}
		assist.Selected = Math.Max(0, Math.Min(assist.Items.Count - 1, assist.Selected));
	}

	private void UpdateHover(UiContext c, ScriptDoc sd, RectI area)
	{
		var assist = sd.Assist;
		var state = sd.Editor;
		var pointer = state.Area.LastPos;
		if (assist.Hover is not null && (Math.Abs(pointer.X - assist.Anchor.X) > c.Dp(24) || Math.Abs(pointer.Y - assist.Anchor.Y) > c.Dp(10)))
			assist.Hover = null;
		var index = state.PointerIndex;
		if (index != assist.Resting)
		{
			assist.Resting = index;
			assist.RestingSince = c.Frame.Now;
			assist.Looked = false;
		}
		if (index < 0 || assist.Looked || assist.Open)
			return;
		if (c.Frame.Now - assist.RestingSince < HoverDelay)
		{
			c.Invalidate();
			return;
		}
		assist.Looked = true;
		LoadReference();
		assist.Hover = ScriptReference.FindAt(_ref.Api ?? [], state.Text, index);
		assist.Anchor = pointer;
	}

	private (Rgba Background, Rgba Foreground, Rgba Border, Rgba Selected) PopupColors(UiContext c)
	{
		if (DefaultCodeScheme)
			return (Rgba.Rgb(0x33322b), Rgba.Rgb(0xf8f8f2), Rgba.Rgb(0x555753), Rgba.Rgb(0x444444));
		return (c.Th.MenuBg, c.Th.MenuText, c.Th.BorderHover, c.Th.MenuHover);
	}

	/// <summary>Draws the completion list and the hover help over a script editor.</summary>
	private void DrawScriptPopups(UiContext c, RectI area, ScriptDoc sd)
	{
		var assist = sd.Assist;
		var (background, foreground, border, selected) = PopupColors(c);
		if (assist.Open && assist.Items.Count > 0)
			DrawCompletionList(c, area, sd, background, foreground, border, selected);
		else
			Area("scriptComplete").Reset();
		if (assist.Hover is not null && !assist.Open)
			DrawScriptHover(c, area, assist, background, foreground, border);
	}

	private void DrawCompletionList(UiContext c, RectI area, ScriptDoc sd, Rgba background, Rgba foreground, Rgba border, Rgba selected)
	{
		var assist = sd.Assist;
		var face = c.Metrics.FontName;
		var rowH = c.Measure("Ag", 12, face, 1 << 20, TextAlign.Start).Y + c.Dp(6);
		var size = new PointI(Math.Min(c.Dp(430), area.Dx), Math.Min(c.Dp(200), area.Dy));
		var shown = Math.Max(1, Math.Min(assist.Items.Count, (size.Y - 2) / rowH));
		size = new PointI(size.X, shown * rowH + 2);
		var caret = sd.Editor.CaretRect;
		var prefix = sd.Editor.Text[assist.PrefixStart..Math.Max(assist.PrefixStart, sd.Editor.Editor.Caret)];
		var prefixWidth = prefix == "" ? 0 : c.Measure(prefix, 12, "monospace", 1 << 20, TextAlign.Start).X;
		var x = Math.Max(area.Min.X, Math.Min(caret.Min.X - prefixWidth, area.Max.X - size.X));
		var y = caret.Max.Y + 2;
		if (y + size.Y > area.Max.Y)
			y = Math.Max(area.Min.Y, caret.Min.Y - size.Y - 2);
		var box = RectI.From(x, y, x + size.X, y + size.Y);
		c.MarkRect("scriptComplete", box);
		if (assist.Selected < assist.Top)
			assist.Top = assist.Selected;
		if (assist.Selected >= assist.Top + shown)
			assist.Top = assist.Selected - shown + 1;
		assist.Top = Math.Max(0, Math.Min(assist.Top, assist.Items.Count - shown));
		var info = Area("scriptComplete").Update(c.Frame, box, PointerCursor.Default);
		assist.Top = Math.Max(0, Math.Min(assist.Items.Count - shown, assist.Top + info.ScrollSteps));
		c.Fill(box, background);
		c.WithClip(box, () =>
		{
			for (var row = 0; row < shown; row++)
			{
				var index = assist.Top + row;
				var item = assist.Items[index];
				var line = RectI.From(box.Min.X + 1, box.Min.Y + 1 + row * rowH, box.Max.X - 1, box.Min.Y + 1 + (row + 1) * rowH);
				if (info.Hover && info.Position.Y + box.Min.Y >= line.Min.Y && info.Position.Y + box.Min.Y < line.Max.Y && info.Position.X + box.Min.X >= line.Min.X)
				{
					if (info.Clicked)
					{
						ConfirmSuggestion(sd, index);
						c.Invalidate();
						return;
					}
				}
				if (index == assist.Selected)
					c.Fill(line, selected);
				var description = c.Measure(item.Description, 11, face, 1 << 20, TextAlign.Start).X;
				c.TextMid(RectI.From(line.Min.X + c.Dp(6), line.Min.Y, line.Max.X - c.Dp(6), line.Max.Y), item.Label, 12, foreground, TextAlign.Start);
				if (item.Description != "")
					c.TextMid(RectI.From(Math.Max(line.Min.X + c.Dp(6) + c.Measure(item.Label, 12, face, 1 << 20, TextAlign.Start).X + c.Dp(12), line.Max.X - c.Dp(6) - description), line.Min.Y, line.Max.X - c.Dp(6), line.Max.Y), item.Description, 11, foreground.WithAlpha(0xa0), TextAlign.End);
			}
		});
		c.Stroke(box, 1, border);
	}

	private void DrawScriptHover(UiContext c, RectI area, ScriptAssist assist, Rgba background, Rgba foreground, Rgba border)
	{
		var function = assist.Hover!;
		var pad = c.Dp(8);
		var width = Math.Min(c.Dp(480), area.Dx - 2 * pad);
		var head = function.Signature();
		if (function.Returns != "")
			head += " → " + function.Returns;
		var rows = new List<(string Text, string Face, Rgba Color)>();
		void Add(string text, string face, Rgba color)
		{
			foreach (var line in c.Wrap(text, 12, face, width - 2 * pad))
				rows.Add((line, face, color));
		}
		Add((head + "   " + function.Scope).Trim(), c.Metrics.FontName, foreground);
		if (function.Description != "")
			Add(function.Description, c.Metrics.FontName, foreground);
		if (function.Example != "")
			foreach (var line in function.Example.Replace("\t", "  ", StringComparison.Ordinal).Split('\n'))
				rows.Add((line.TrimEnd('\r'), "monospace", CodePaletteFunction(CodeScheme == "" ? "Default" : CodeScheme)));
		var lineH = c.Measure("Ag", 12, c.Metrics.FontName, 1 << 20, TextAlign.Start).Y + 2;
		rows = rows.Take(Math.Max(1, (area.Dy - 2 * pad) / lineH)).ToList();
		var size = new PointI(width, rows.Count * lineH + 2 * pad);
		var at = new PointI(assist.Anchor.X, assist.Anchor.Y - size.Y - pad);
		if (at.Y < area.Min.Y)
			at = new PointI(at.X, Math.Min(assist.Anchor.Y + pad * 2, area.Max.Y - size.Y));
		at = new PointI(Math.Max(area.Min.X, Math.Min(at.X, area.Max.X - size.X)), at.Y);
		var box = RectI.From(at.X, at.Y, at.X + size.X, at.Y + size.Y);
		c.MarkRect("scriptHover", box);
		c.Fill(box, background);
		c.Stroke(box, 1, border);
		c.WithClip(box, () =>
		{
			for (var index = 0; index < rows.Count; index++)
				c.TextFont(RectI.From(box.Min.X + pad, box.Min.Y + pad + index * lineH, box.Min.X + 4096, box.Min.Y + pad + (index + 1) * lineH), rows[index].Text, 12, rows[index].Face, rows[index].Color, TextAlign.Start);
		});
	}
}
