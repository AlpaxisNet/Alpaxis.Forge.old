using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>The state of a script document: the NPC it belongs to and its editor.</summary>
public sealed class ScriptDoc
{
	/// <summary>The level document the NPC is in.</summary>
	public Doc Owner { get; init; } = null!;

	/// <summary>The index of the NPC among the objects of the level.</summary>
	public int Npc { get; init; }

	/// <summary>The editor.</summary>
	public CodeEditorState Editor { get; init; } = null!;

	/// <summary>Completion and hover help of the editor.</summary>
	internal ScriptAssist Assist { get; } = new();

	/// <summary>Whether the text differs from what the NPC holds.</summary>
	public bool Dirty { get; set; }

	/// <summary>The scroll position the scroll bar edits.</summary>
	internal ScrollState Scroll { get; } = new();
}

public sealed partial class ForgeEditor
{
	/// <summary>Opens the script of an NPC in a tab of its own, or shows the tab when it is open.</summary>
	public void OpenScript(Doc owner, int npc)
	{
		if (owner.Level is not { } level || npc < 0 || npc >= level.Level.Objects.Count)
			return;
		for (var index = 0; index < Docs.Count; index++)
		{
			if (Docs[index].Kind == DocKind.Script && Docs[index].Script is { } open && open.Owner == owner && open.Npc == npc)
			{
				Active = index;
				return;
			}
		}
		var item = level.Level.Objects[npc];
		var title = item.Image != "" ? item.Image : "NPC Script";
		var name = string.Create(CultureInfo.InvariantCulture, $"{title} [{npc}]");
		OpenDocument(new Doc { Kind = DocKind.Script, Title = name, Script = new ScriptDoc { Owner = owner, Npc = npc, Editor = NewScriptEditor(item.Code) } });
	}

	/// <summary>The script document of the active tab, with its tab; null when the active tab is none.</summary>
	public ScriptDoc? ActiveScript(out Doc? doc)
	{
		doc = null;
		if (Active < 0 || Active >= Docs.Count)
			return null;
		doc = Docs[Active];
		return doc.Kind == DocKind.Script ? doc.Script : null;
	}

	/// <summary>Draws the script editor screen.</summary>
	private void DrawScript(UiContext c, RectI r)
	{
		var sd = ActiveScript(out var doc);
		if (sd is null || doc is null)
		{
			DrawEmpty(c, r);
			return;
		}
		var y = r.Min.Y;
		var toolbarH = c.Dp(42);
		var tabsH = c.Dp(32);
		var statusH = c.Dp(24);
		c.Fill(RectI.From(r.Min.X, y, r.Max.X, y + toolbarH), c.Th.Panel);
		c.Fill(RectI.From(r.Min.X, y + toolbarH - 1, r.Max.X, y + toolbarH), c.Th.Border);
		var x = r.Min.X + 8;
		var bs = c.Dp(30);
		var y2 = y + (toolbarH - bs) / 2;
		var editor = sd.Editor;
		if (c.Button(Bs("scriptSave"), RectI.From(x, y2, x + bs, y2 + bs), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("save", c.Th.Text), IconSize = 15, Tooltip = "Save (Ctrl+S)" }))
			SaveScriptDoc(doc, sd);
		x += bs + 4;
		if (c.Button(Bs("scriptBeautify"), RectI.From(x, y2, x + bs, y2 + bs), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("code", c.Th.Text), IconSize = 15, Tooltip = "Beautify" }))
		{
			var code = ScriptFormatter.Beautify(editor.Text, "2");
			editor.SetText(code);
			sd.Dirty = true;
			editor.Tokens = ScriptHighlighter.Highlight(code);
		}
		x += bs + 4;
		if (c.Button(Bs("scriptReference"), RectI.From(x, y2, x + bs, y2 + bs), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("book-outline", c.Th.Text), IconSize = 15, SmoothIcon = true, Tooltip = "GScript Reference" }))
			OpenReference();
		x += bs + 4;
		if (c.Button(Bs("scriptCopy"), RectI.From(x, y2, x + bs, y2 + bs), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("copy", c.Th.Text), IconSize = 15, Tooltip = "Copy All" }))
		{
			c.Frame.Keys.ClipboardOut = editor.Text;
			_status = "Script copied";
		}
		x += bs + 4;
		if (c.Button(Bs("scriptClose"), RectI.From(x, y2, x + bs, y2 + bs), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("times", c.Th.Text), IconSize = 15, Tooltip = "Close" }))
		{
			CloseDoc(Active);
			return;
		}
		x += bs + 20;
		c.Text(RectI.From(x, y, r.Max.X - 10, y + toolbarH), doc.Title, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		y += toolbarH;
		DrawDocTabs(c, RectI.From(r.Min.X, y, r.Max.X, y + tabsH));
		y += tabsH;
		if (Active < 0 || Active >= Docs.Count || Docs[Active] != doc)
			return;
		var area = RectI.From(r.Min.X, y, r.Max.X, r.Max.Y - statusH);
		c.MarkRect("script.editor", area);
		c.Fill(area, new Rgba(0x1e, 0x1e, 0x1e));
		if (LayoutScriptEditor(c, area, sd))
		{
			sd.Dirty = true;
			if (!doc.Title.StartsWith('*'))
				doc.Title = "*" + doc.Title;
		}
		var status = RectI.From(r.Min.X, r.Max.Y - statusH, r.Max.X, r.Max.Y);
		c.Fill(status, c.Th.PanelHeader);
		var caretLine = editor.Editor.LineOf(editor.Editor.Caret);
		var caretColumn = editor.Editor.Caret - editor.Editor.LineStarts[caretLine];
		c.Text(RectI.From(status.Min.X + 8, status.Min.Y, status.Max.X - 8, status.Max.Y), string.Create(CultureInfo.InvariantCulture, $"Line {caretLine + 1}, Col {caretColumn + 1}   GS2   {GoPath.Base(doc.Title)}"), c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		if (sd.Dirty)
			c.Text(status, "modified", c.Metrics.SmallSize, c.Th.Warning, TextAlign.End);
		DrawScriptPopups(c, area, sd);
	}

	/// <summary>Stores the text of a script document in its NPC.</summary>
	public void SaveScriptDoc(Doc doc, ScriptDoc sd)
	{
		if (sd.Owner.Level is not { } level)
			return;
		if (sd.Npc < 0 || sd.Npc >= level.Level.Objects.Count)
			return;
		level.Snapshot();
		level.Level.Objects[sd.Npc].Code = sd.Editor.Text;
		level.Dirty = true;
		level.Touch();
		sd.Dirty = false;
		if (doc.Title.StartsWith('*'))
			doc.Title = doc.Title[1..];
		_status = "Script saved";
	}

	/// <summary>Opens the editor of the NPC on a tile; false, with a note in the status bar, when there is none.</summary>
	private bool OpenNpcScriptAt(Alpaxis.Forge.Editing.LevelDocument level, int tileX, int tileY)
	{
		if (Active < 0 || Active >= Docs.Count || Docs[Active].Level is null)
			return false;
		var objects = level.Level.Objects;
		for (var index = 0; index < objects.Count; index++)
		{
			if (objects[index].Type != LevelObjectKind.Npc)
				continue;
			if (ObjectTileMatch(level.Placed(objects[index]), tileX, tileY))
			{
				OpenNpcEditor(Docs[Active], index);
				return true;
			}
		}
		_status = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"No NPC at {tileX}, {tileY}");
		return false;
	}
}
