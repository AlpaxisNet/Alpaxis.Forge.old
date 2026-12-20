using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static Rgba Hex(uint value) => Rgba.Rgb(value);

	private static bool Inside(PointI point, RectI rect) => point.X >= rect.Min.X && point.X < rect.Max.X && point.Y >= rect.Min.Y && point.Y < rect.Max.Y;

	private bool RefButton(UiContext c, string id, RectI rect, string label, Rgba background)
	{
		c.MarkRect(id, rect);
		var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
		c.Fill(rect, background);
		c.Fill(RectI.From(rect.Min.X, rect.Max.Y - 1, rect.Max.X, rect.Max.Y), Hex(0x0a0a0a));
		c.Fill(RectI.From(rect.Max.X - 1, rect.Min.Y, rect.Max.X, rect.Max.Y), Hex(0x0a0a0a));
		c.Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Max.X, rect.Min.Y + 1), Hex(0x555555));
		c.Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Min.X + 1, rect.Max.Y), Hex(0x555555));
		c.TextMid(rect, label, 12, Hex(0xdddddd), TextAlign.Center);
		return info.Clicked;
	}

	private void CloseReference(UiContext c)
	{
		_ref.Open = false;
		c.Frame.Focus(null);
	}

	/// <summary>Draws the reference window over the screen while it is open.</summary>
	public void DrawReference(UiContext c, RectI window)
	{
		var s = _ref;
		if (!s.Open)
			return;
		var size = new PointI(Math.Min(c.Dp(900), window.Dx * 94 / 100), Math.Min(c.Dp(600), window.Dy * 88 / 100));
		if (!s.Placed)
		{
			s.Placed = true;
			s.Pos = new PointI(window.Min.X + (window.Dx - size.X) / 2, window.Min.Y + (window.Dy - size.Y) / 2);
		}
		s.Pos = new PointI(Clamp(s.Pos.X, window.Min.X, Math.Max(window.Min.X, window.Max.X - size.X)), Clamp(s.Pos.Y, window.Min.Y, Math.Max(window.Min.Y, window.Max.Y - size.Y)));
		var r = RectI.From(s.Pos.X, s.Pos.Y, s.Pos.X + size.X, s.Pos.Y + size.Y);
		c.MarkRect("ref.dialog", r);
		Area("ref.box").Update(c.Frame, r, PointerCursor.Default);
		c.Fill(r, Hex(0x252525));
		c.Stroke(r, 1, Hex(0x3a3a3a));
		var title = RectI.From(r.Min.X + 1, r.Min.Y + 1, r.Max.X - 1, r.Min.Y + c.Dp(34));
		c.MarkRect("ref.title", title);
		c.Fill(title, Hex(0x2a2a2a));
		c.Fill(RectI.From(title.Min.X, title.Max.Y - 1, title.Max.X, title.Max.Y), Hex(0x111111));
		var drag = Area("ref.drag").Update(c.Frame, title, PointerCursor.Move);
		if (drag.Started)
		{
			s.Dragging = true;
			s.Grab = drag.Position;
		}
		if (s.Dragging && drag.Dragging)
			s.Pos += drag.Position - s.Grab;
		if (drag.Released)
			s.Dragging = false;
		c.DrawIconSmooth(Icon("book-outline", Hex(0xdddddd)), RectI.From(title.Min.X + c.Dp(10), title.Min.Y + c.Dp(10), title.Min.X + c.Dp(24), title.Min.Y + c.Dp(24)));
		c.TextMid(RectI.From(title.Min.X + c.Dp(30), title.Min.Y, title.Max.X - c.Dp(50), title.Max.Y), "GScript Reference", 13, Hex(0xdddddd), TextAlign.Start);
		if (RefButton(c, "ref.close", RectI.From(title.Max.X - c.Dp(34), title.Min.Y + c.Dp(6), title.Max.X - c.Dp(10), title.Min.Y + c.Dp(28)), "×", Hex(0x3a3a3a)))
		{
			CloseReference(c);
			return;
		}
		var bar = RectI.From(r.Min.X + 1, title.Max.Y, r.Max.X - 1, title.Max.Y + c.Dp(45));
		c.Fill(RectI.From(bar.Min.X, bar.Max.Y - 1, bar.Max.X, bar.Max.Y), Hex(0x111111));
		var x = bar.Max.X - c.Dp(10);
		var sources = new[] { "My folders", "Functions" };
		for (var index = 0; index < sources.Length; index++)
		{
			var label = sources[index];
			var width = c.Measure(label, 12, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(26);
			var button = RectI.From(x - width, bar.Min.Y + c.Dp(8), x, bar.Max.Y - c.Dp(9));
			x -= width;
			var background = Hex(0x3a3a3a);
			var folders = index == 0;
			if (s.FolderSearch == folders)
				background = Hex(0x4169a8);
			if (RefButton(c, "ref.source:" + label, button, label, background))
			{
				s.FolderSearch = folders;
				RunReferenceSearch();
			}
		}
		var input = Input("ref.query");
		var field = RectI.From(bar.Min.X + c.Dp(9), bar.Min.Y + c.Dp(8), x - c.Dp(8), bar.Max.Y - c.Dp(9));
		c.MarkRect("ref.query", field);
		if (c.Frame.IsFocused(input))
		{
			var pending = c.Frame.Keys.TakeKeys(input);
			var escape = pending.Any(key => key.Pressed && key.Name == KeyNames.Escape);
			c.Frame.Keys.Return(pending.Where(key => key.Name != KeyNames.Escape));
			if (escape)
			{
				CloseReference(c);
				return;
			}
		}
		var query = c.InputSized(input, field, s.Seen, "Search functions", 12, c.Dp(8)).Text;
		if (s.Focus)
		{
			s.Focus = false;
			c.Frame.Focus(input);
		}
		if (query != "" && RefButton(c, "ref.clear", RectI.From(field.Max.X - c.Dp(24), field.Min.Y + 2, field.Max.X - 2, field.Max.Y - 2), "×", Hex(0x1a1a1a)))
		{
			input.SetText("");
			query = "";
			s.Seen = "";
			c.Frame.Focus(input);
			RunReferenceSearch();
		}
		if (query != s.Seen)
		{
			s.Seen = query;
			s.Due = c.Frame.Now + TimeSpan.FromMilliseconds(200);
		}
		if (s.Due != default)
		{
			if (c.Frame.Now < s.Due)
				c.Invalidate();
			else
				RunReferenceSearch();
		}
		var list = RectI.From(r.Min.X + 1, bar.Max.Y, Math.Min(r.Min.X + 1 + c.Dp(300), r.Max.X - 1), r.Max.Y - 1);
		c.MarkRect("ref.results", list);
		c.Fill(list, Hex(0x1c1c1c));
		DrawReferenceRows(c, list);
		c.Fill(RectI.From(list.Max.X, list.Min.Y, list.Max.X + 1, list.Max.Y), Hex(0x111111));
		DrawReferenceDetail(c, RectI.From(list.Max.X + 1 + c.Dp(14), list.Min.Y + c.Dp(12), r.Max.X - 1 - c.Dp(14), r.Max.Y - 1 - c.Dp(12)));
	}

	private void DrawReferenceRows(UiContext c, RectI list)
	{
		var s = _ref;
		int Height(RefRow row) => row.Kind switch
		{
			RefRowKind.Heading => c.Dp(24),
			RefRowKind.Function or RefRowKind.Match => c.Dp(45),
			RefRowKind.Folders => c.Dp(33),
			_ => c.Measure(row.Label, 12, c.Metrics.FontName, list.Dx - c.Dp(20), TextAlign.Start).Y + c.Dp(16),
		};
		var total = s.Rows.Sum(Height);
		var area = Area("ref.list");
		var info = area.Update(c.Frame, list, PointerCursor.Default);
		s.Scroll = Clamp(s.Scroll + info.Scroll.Y, 0, Math.Max(0, total - list.Dy));
		var y = list.Min.Y - s.Scroll;
		RefRow? clicked = null;
		c.WithClip(list, () =>
		{
			for (var index = 0; index < s.Rows.Count; index++)
			{
				var row = s.Rows[index];
				var rr = RectI.From(list.Min.X, y, list.Max.X, y + Height(row));
				y = rr.Max.Y;
				if (rr.Max.Y < list.Min.Y || rr.Min.Y > list.Max.Y)
					continue;
				c.MarkRect(string.Create(CultureInfo.InvariantCulture, $"ref.row:{index}"), rr);
				var over = info.Hover && Inside(area.LastPos, rr);
				var clickable = row.Kind is RefRowKind.Function or RefRowKind.Match or RefRowKind.Folders;
				if (over && row.Kind is RefRowKind.Function or RefRowKind.Match)
					c.Fill(rr, Hex(0x333333));
				var inner = RectI.From(rr.Min.X + c.Dp(10), rr.Min.Y + c.Dp(6), rr.Max.X - c.Dp(10), rr.Max.Y - c.Dp(4));
				void Line(RectI rect, string text, double size, Rgba color) => c.WithClip(rect, () => c.Text(RectI.From(rect.Min.X, rect.Min.Y, rect.Min.X + 4000, rect.Max.Y), text, size, color, TextAlign.Start));
				switch (row.Kind)
				{
					case RefRowKind.Heading:
						c.Fill(rr, Hex(0x202020));
						Line(RectI.From(inner.Min.X, rr.Min.Y + c.Dp(5), inner.Max.X, rr.Max.Y), row.Label, 11, Hex(0xaaaaaa));
						break;
					case RefRowKind.Note:
						c.Text(RectI.From(inner.Min.X, rr.Min.Y + c.Dp(8), inner.Max.X, rr.Max.Y), row.Label, 12, Hex(0x777777), TextAlign.Start);
						break;
					case RefRowKind.Error:
						c.Text(RectI.From(inner.Min.X, rr.Min.Y + c.Dp(8), inner.Max.X, rr.Max.Y), row.Label, 11, Hex(0xff7b72), TextAlign.Start);
						break;
					case RefRowKind.Folders:
						Line(RectI.From(inner.Min.X, rr.Min.Y + c.Dp(8), inner.Max.X, rr.Max.Y), row.Label, 12, Hex(0x9cdcfe));
						break;
					default:
						Line(RectI.From(inner.Min.X, inner.Min.Y, inner.Max.X, inner.Min.Y + c.Dp(18)), row.Label, 12, row.Kind == RefRowKind.Match ? Hex(0xce9178) : Hex(0x9cdcfe));
						Line(RectI.From(inner.Min.X, inner.Min.Y + c.Dp(19), inner.Max.X, inner.Max.Y), row.Sub, 11, Hex(0x888888));
						break;
				}
				if (row.Kind is not (RefRowKind.Heading or RefRowKind.Note))
					c.Fill(RectI.From(rr.Min.X, rr.Max.Y - 1, rr.Max.X, rr.Max.Y), Hex(0x101010));
				if (clickable && info.Clicked && Inside(info.Position + list.Min, rr))
					clicked = row;
			}
		});
		if (clicked is not null)
		{
			switch (clicked.Kind)
			{
				case RefRowKind.Function:
					ShowReferenceFunction(clicked.Function!);
					break;
				case RefRowKind.Match:
					ShowReferenceFile(clicked.Match!);
					break;
				default:
					ShowReferenceFolders();
					break;
			}
			c.Invalidate();
		}
		if (total > list.Dy)
			s.Scroll = Clamp(c.Scrollbar(Bs("ref.scroll"), RectI.From(list.Max.X - c.Dp(8), list.Min.Y, list.Max.X, list.Max.Y), s.Scroll, total, list.Dy), 0, total - list.Dy);
	}

	private void DrawReferenceViewer(UiContext c, CodeEditorState? state, RectI rect)
	{
		if (state is null || rect.Dx <= 0 || rect.Dy <= 0)
			return;
		c.MarkRect("ref.code", rect);
		c.WithClip(rect, () => c.CodeEditor(state, rect));
	}

	private void DrawReferenceDetail(UiContext c, RectI r)
	{
		var s = _ref;
		if (r.Dx < c.Dp(40))
			return;
		c.WithClip(r.Inset(-1), () =>
		{
			var y = r.Min.Y;
			void Text(string value, double size, Rgba color) => y += c.Text(RectI.From(r.Min.X, y, r.Max.X, r.Max.Y), value, size, color, TextAlign.Start).Y;
			switch (s.Detail)
			{
				case RefDetail.Intro:
					Text("Look up GameScript functions at api.gscript.dev, or search folders of your own scripts.", 12, Hex(0x777777));
					break;
				case RefDetail.Function:
					{
						var function = s.Function;
						Text(function.Signature(), 14, Hex(0x9cdcfe));
						var info = function.Scope;
						if (function.Returns != "")
						{
							info = "returns " + function.Returns;
							if (function.Scope != "")
								info += " · " + function.Scope;
						}
						y += c.Dp(4);
						Text(info, 12, Hex(0xaaaaaa));
						y += c.Dp(10);
						var footer = r.Max.Y - c.Dp(18);
						var limit = footer - y - c.Dp(8);
						if (s.Code is not null)
							limit = limit * 55 / 100;
						if (s.Description is { } description)
						{
							description.Colors = new CodeColors { Background = Hex(0x252525), Foreground = Hex(0xdddddd), Selection = c.Th.SelectionBg, Line = Hex(0x252525).WithAlpha(0) };
							var lineHeight = Math.Max(1, (int)Math.Round(c.Sp(description.Size) * description.LineHeight, MidpointRounding.AwayFromZero));
							var lines = c.Wrap(function.Description, 12, c.Metrics.FontName, r.Dx - 8).Count;
							var height = Math.Min(lines * lineHeight, Math.Max(0, limit));
							var box = RectI.From(r.Min.X, y, r.Max.X, y + height);
							if (height > 0)
								c.WithClip(box, () => c.CodeEditor(description, box));
							y += height;
						}
						if (s.Code is not null)
						{
							y += c.Dp(12);
							Text("Example", 12, Hex(0xaaaaaa));
							y += c.Dp(4);
							var br = RectI.From(r.Min.X, y, r.Max.X, Math.Min(footer - c.Dp(8), y + (function.Example.Count(ch => ch == '\n') + 2) * c.Dp(17) + c.Dp(16)));
							if (br.Dy > c.Dp(20))
							{
								c.Fill(br, Hex(0x141414));
								c.Stroke(br, 1, Hex(0x333333));
								DrawReferenceViewer(c, s.Code, br.Inset(c.Dp(8)));
							}
						}
						c.Text(RectI.From(r.Min.X, footer, r.Max.X, r.Max.Y), "From api.gscript.dev", 12, Hex(0x777777), TextAlign.Start);
						break;
					}
				case RefDetail.File:
					Text(s.Match.Path, 13, Hex(0xce9178));
					y += c.Dp(4);
					Text(string.Create(CultureInfo.InvariantCulture, $"line {s.Match.Line} · from your own folders, not verified"), 12, Hex(0xaaaaaa));
					y += c.Dp(10);
					DrawReferenceViewer(c, s.Code, RectI.From(r.Min.X, y, r.Max.X, r.Max.Y));
					if (RefButton(c, "ref.copyPath", RectI.From(r.Max.X - c.Dp(90), r.Min.Y + c.Dp(18), r.Max.X, r.Min.Y + c.Dp(42)), "Copy path", Hex(0x3a3a3a)))
						c.Frame.Keys.ClipboardOut = s.Match.Path;
					break;
				case RefDetail.Folders:
					{
						Text("My folders", 13, Hex(0xdcdcaa));
						y += c.Dp(6);
						Text("Folders on this computer to search for examples, one per line: a checkout of a script repository whose refs/ folder holds real scripts, or your own server's scripts. Nothing in them is verified.", 12, Hex(0xaaaaaa));
						y += c.Dp(8);
						var field = RectI.From(r.Min.X, y, r.Max.X, Math.Min(r.Max.Y, y + c.Dp(110)));
						c.MarkRect("ref.folders", field);
						c.Fill(field, Hex(0x1a1a1a));
						c.Stroke(field, 1, Hex(0x3a3a3a));
						if (s.Folders is { } folders)
						{
							folders.Colors = new CodeColors { Background = Hex(0x1a1a1a), Foreground = Hex(0xdddddd), Selection = c.Th.SelectionBg, Line = Hex(0x1a1a1a).WithAlpha(0) };
							var inner = field.Inset(c.Dp(6));
							c.WithClip(inner, () => c.CodeEditor(folders, inner));
						}
						y = field.Max.Y + c.Dp(8);
						var save = RectI.From(r.Min.X, y, r.Min.X + c.Dp(62), y + c.Dp(25));
						if (RefButton(c, "ref.saveFolders", save, "Save", Hex(0x3a3a3a)))
							SaveReferenceFolders();
						c.TextMid(RectI.From(save.Max.X + c.Dp(8), save.Min.Y, r.Max.X, save.Max.Y), s.Note, 12, Hex(0x888888), TextAlign.Start);
						break;
					}
			}
		});
	}
}
