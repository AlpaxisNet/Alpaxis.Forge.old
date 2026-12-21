using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Draws a code editor that shows text but cannot be changed: it can be selected, scrolled and copied.</summary>
	private static void ReadOnlyCodeEditor(UiContext c, CodeEditorState state, RectI rect)
	{
		if (c.Frame.IsFocused(state))
		{
			var kept = c.Frame.Keys.TakeKeys(state).Where(key => key.Name is KeyNames.LeftArrow or KeyNames.RightArrow or KeyNames.UpArrow or KeyNames.DownArrow or KeyNames.Home or KeyNames.End or KeyNames.PageUp or KeyNames.PageDown || ((key.Modifiers & KeyModifiers.Ctrl) != 0 && key.Name is "A" or "C")).ToList();
			c.Frame.Keys.Return(kept);
			c.Frame.Keys.TakeTyped(state);
			c.Frame.Keys.TakePasted(state);
		}
		c.CodeEditor(state, rect);
	}

	private void DrawBeautify(UiContext c, RectI r)
	{
		var b = _tool.Beautify;
		if (!b.Init || b.Input is null || b.Output is null)
		{
			b.Init = true;
			b.Input = NewScriptEditor("1");
			b.Output = NewScriptEditor("");
			b.StripComments = true;
			b.EnableBeautify = true;
		}
		var input = b.Input;
		var output = b.Output;
		c.Fill(r, c.Th.WindowBg);
		const int FooterH = 40;
		var footer = RectI.From(r.Min.X, r.Max.Y - FooterH, r.Max.X, r.Max.Y);
		var body = RectI.From(r.Min.X, r.Min.Y, r.Max.X, footer.Min.Y);
		var mid = body.Min.X + body.Dx / 2;
		var inRect = RectI.From(body.Min.X + 8, body.Min.Y + 16, mid - 4, footer.Min.Y - 16);
		var outRect = RectI.From(mid + 8, body.Min.Y + 16, body.Max.X - 8, footer.Min.Y - 16);
		RectI Pane(RectI rect, string title, bool copyButton)
		{
			c.Fill(rect, c.Th.InputBg);
			c.Stroke(rect, 1, c.Th.Border);
			var hdr = RectI.From(rect.Min.X, rect.Min.Y, rect.Max.X, rect.Min.Y + 25);
			c.Fill(hdr, c.Th.Panel);
			c.Fill(RectI.From(hdr.Min.X, hdr.Max.Y - 1, hdr.Max.X, hdr.Max.Y), c.Th.Border);
			c.TextMid(RectI.From(hdr.Min.X + 8, hdr.Min.Y, hdr.Max.X - 70, hdr.Max.Y), title, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			if (copyButton && c.Button(Bs("bfCopyOutput"), RectI.From(hdr.Max.X - 62, hdr.Min.Y + 2, hdr.Max.X - 4, hdr.Max.Y - 2), "Copy", new ButtonOptions { Kind = ButtonKind.Small, PadX = 4 }))
			{
				var text = output.Text;
				if (text != "")
				{
					c.Frame.Keys.ClipboardOut = text;
					_status = "Beautified script copied";
				}
			}
			return RectI.From(rect.Min.X + 1, hdr.Max.Y, rect.Max.X - 1, rect.Max.Y - 1);
		}
		c.MarkRect("beautify.input", inRect);
		c.MarkRect("beautify.output", outRect);
		var inBody = Pane(inRect, "Input", false);
		var outBody = Pane(outRect, "Output", true);
		if (b.Script is null || !ReferenceEquals(b.Script.Editor, input))
			b.Script = new ScriptDoc { Owner = new Doc(), Editor = input };
		LayoutScriptEditor(c, inBody, b.Script);
		output.Colors = CodeColorsFor(CodeScheme);
		ReadOnlyCodeEditor(c, output, outBody);

		c.Fill(footer, c.Th.PanelHeader);
		c.Fill(RectI.From(footer.Min.X, footer.Min.Y, footer.Max.X, footer.Min.Y + 1), c.Th.Border);
		var fy = footer.Min.Y + 7;
		string[] langs = ["GameScript", "JavaScript"];
		var sel = b.Language % langs.Length;
		DropdownButton(c, "bfLang", RectI.From(footer.Min.X + 8, fy, footer.Min.X + 110, fy + 26), langs[sel], langs, sel, i => b.Language = i);
		var cx = footer.Min.X + 122;
		b.StripComments = c.Checkbox(Bs("bfStripComments"), RectI.From(cx, fy, cx + 130, fy + 26), "Strip Comments", b.StripComments);
		cx += 130;
		b.StripSpaces = c.Checkbox(Bs("bfStripSpaces"), RectI.From(cx, fy, cx + 126, fy + 26), "Strip Spaces", b.StripSpaces);
		cx += 126;
		b.EnableBeautify = c.Checkbox(Bs("bfEnable"), RectI.From(cx, fy, cx + 132, fy + 26), "Beautify Code", b.EnableBeautify);
		cx += 138;
		string[] indents = ["2 Spaces", "4 Spaces", "Tab"];
		var indentChoice = b.IndentMode % indents.Length;
		DropdownButton(c, "bfIndent", RectI.From(cx, fy, cx + 92, fy + 26), indents[indentChoice], indents, indentChoice, i => b.IndentMode = i);
		if (c.Button(Bs("bfRun"), RectI.From(cx + 100, fy, cx + 166, fy + 26), "Process", new ButtonOptions { Kind = ButtonKind.Small, PadX = 8 }))
		{
			var code = input.Text;
			if (b.StripComments)
				code = ScriptFormatter.StripComments(code);
			if (b.StripSpaces)
				code = ScriptFormatter.StripBlankLines(code);
			if (b.EnableBeautify)
				code = ScriptFormatter.Beautify(code, new[] { "2", "4", "tab" }[indentChoice]);
			output.SetText(code);
			output.Tokens = ScriptHighlighter.Highlight(code);
		}
		if (c.Button(Bs("bfClear"), RectI.From(cx + 174, fy, cx + 238, fy + 26), "Clear", new ButtonOptions { Kind = ButtonKind.Small, PadX = 8 }))
		{
			input.SetText("");
			input.Tokens = [];
			output.SetText("");
			output.Tokens = [];
		}
	}
}
