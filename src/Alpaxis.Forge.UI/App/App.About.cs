using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>One release in the changelog.</summary>
public sealed class ChangelogEntry
{
	/// <summary>The version.</summary>
	[JsonPropertyName("version")]
	public string Version { get; set; } = "";

	/// <summary>The date.</summary>
	[JsonPropertyName("date")]
	public string Date { get; set; } = "";

	/// <summary>The area of the program the release is about.</summary>
	[JsonPropertyName("tag")]
	public string Tag { get; set; } = "";

	/// <summary>The changes.</summary>
	[JsonPropertyName("changes")]
	public List<string> Changes { get; set; } = [];
}

/// <summary>The JSON shape of the changelog, described at build time.</summary>
[JsonSerializable(typeof(List<ChangelogEntry>))]
internal sealed partial class ChangelogJson : JsonSerializerContext
{
}

public sealed partial class ForgeEditor
{
	private const double ChangelogHeaderH = 20.796875;
	private const double ChangelogHeaderPad = 6.0;
	private const double ChangelogHeaderGap = 8.0;
	private const double ChangelogRule = 1.0;
	private const double ChangelogLineH = 19.1875;
	private const double ChangelogItemGap = 4.0;
	private const double ChangelogEntryGap = 20.0;

	private readonly ScrollState _aboutScroll = new();
	private List<ChangelogEntry>? _changelog;
	private ChangelogLayout? _changelogLayout;

	/// <summary>The tab of the about dialog.</summary>
	public int AboutTab { get; set; }

	/// <summary>The releases listed in the changelog; false when it cannot be read.</summary>
	private bool TryChangelog(out List<ChangelogEntry> entries)
	{
		if (_changelog is null)
		{
			try
			{
				_changelog = Assets.Changelog() is { } data ? JsonSerializer.Deserialize(data, ChangelogJson.Default.ListChangelogEntry) : null;
			}
			catch (JsonException)
			{
				_changelog = null;
			}
			if (_changelog is null)
			{
				entries = [];
				return false;
			}
		}
		entries = _changelog;
		return true;
	}

	/// <summary>The version of the newest release in the changelog.</summary>
	public string AppVersion() => TryChangelog(out var entries) && entries.Count > 0 ? entries[0].Version : "";

	private ChangelogLayout? ChangelogLayoutFor(UiContext c, int width)
	{
		const double Size = 12;
		if (_changelogLayout is { } cached && cached.Width == width && cached.Font == c.Metrics.FontName)
			return cached;
		if (!TryChangelog(out var entries))
			return null;
		var layout = new ChangelogLayout { Width = width, Font = c.Metrics.FontName };
		var headerH = ChangelogHeaderH + ChangelogHeaderPad + ChangelogRule;
		var y = 0.0;
		foreach (var entry in entries)
		{
			layout.Rows.Add(new ChangelogRow { Kind = 0, Y = y, H = headerH, Version = entry.Version, Tag = entry.Tag, Date = entry.Date });
			y += headerH + ChangelogHeaderGap;
			for (var index = 0; index < entry.Changes.Count; index++)
			{
				var lines = c.WrapFast(entry.Changes[index], Size, c.Metrics.FontName, width);
				for (var line = 0; line < lines.Count; line++)
				{
					layout.Rows.Add(new ChangelogRow { Kind = 1, Y = y, H = ChangelogLineH, Text = lines[line], Bullet = line == 0 });
					y += ChangelogLineH;
				}
				if (index != entry.Changes.Count - 1)
					y += ChangelogItemGap;
			}
			y += ChangelogEntryGap;
		}
		layout.Height = y;
		_changelogLayout = layout;
		return layout;
	}

	private static Rgba ChangelogTagColor(string tag) => tag switch
	{
		"Level Editor" => new Rgba(0x4a, 0x9e, 0xff),
		"Gani Editor" => new Rgba(0x56, 0xd3, 0x64),
		"Gmap Generator" => new Rgba(0xff, 0xa6, 0x57),
		"Setshape2" => new Rgba(0xff, 0x7b, 0x72),
		_ => new Rgba(0xc7, 0x92, 0xea),
	};

	private void DrawAbout(UiContext c, RectI window)
	{
		ModalBlockOnly(c, window);
		var w = c.Dp(600);
		var h = c.Dp(420);
		w = Math.Min(w, window.Dx * 92 / 100);
		h = Math.Min(h, window.Dy * 80 / 100);
		var r = Centered(window, w, h);
		c.MarkRect("about.box", r);
		c.Shadow(r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.PanelDark);
		var titleH = c.Dp(40);
		var title = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Min.Y + 2 + titleH);
		c.Fill(title, c.Th.DialogTitle);
		c.DrawImage(Assets.Favicon(), RectI.From(title.Min.X + 14, title.Min.Y + 7, title.Min.X + 32, title.Min.Y + 25), true);
		c.Text(RectI.From(title.Min.X + 40, title.Min.Y + 10, title.Min.X + 180, title.Min.Y + 28), "Alpaxis Forge", 12, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Start);
		string[] tabs = ["About", "Changelog"];
		int[] tabWidths = [67, 93];
		var tx = title.Max.X;
		for (var index = tabs.Length - 1; index >= 0; index--)
			tx -= tabWidths[index];
		c.Fill(RectI.From(title.Min.X, title.Max.Y - 1, title.Max.X, title.Max.Y), c.Th.BorderHover);
		for (var index = 0; index < tabs.Length; index++)
		{
			var tr = RectI.From(tx, title.Min.Y + 4, tx + tabWidths[index] - 2, title.Max.Y);
			var info = Area("aboutTab:" + tabs[index]).Update(c.Frame, tr, PointerCursor.Pointer);
			c.TextMid(tr, tabs[index], 12, c.Tab(tr, AboutTab == index, info.Hover), TextAlign.Center);
			if (info.Clicked)
				AboutTab = index;
			tx += tabWidths[index];
		}
		var content = RectI.From(r.Min.X + 2, title.Max.Y, r.Max.X - 2, r.Max.Y - 57);
		c.MarkRect("about.content", content);
		c.Fill(RectI.From(content.Min.X, content.Max.Y, content.Max.X, content.Max.Y + 1), new Rgba(0x0a, 0x0a, 0x0a));
		c.WithClip(content, () =>
		{
			if (AboutTab == 0)
			{
				DrawAboutPage(c, content);
				return;
			}
			var layout = ChangelogLayoutFor(c, content.Dx - 50);
			if (layout is null)
			{
				c.Text(content, "Changelog unavailable", 12, c.Th.Error, TextAlign.Start);
				return;
			}
			var info = Area("changelogScroll").Update(c.Frame, content, PointerCursor.Default);
			if (info.Scroll.Y != 0)
				_aboutScroll.Offset += info.Scroll.Y;
			var maxScroll = Math.Max(0, (int)Math.Ceiling(layout.Height + 40 - content.Dy));
			_aboutScroll.Clamp(maxScroll);
			if (maxScroll > 0)
			{
				var track = RectI.From(content.Max.X - 10, content.Min.Y, content.Max.X, content.Max.Y);
				c.MarkRect("changelog.scrollbar", track);
				_aboutScroll.Offset = c.Scrollbar(Bs("changelogBar"), track, _aboutScroll.Offset, maxScroll + content.Dy, content.Dy);
				_aboutScroll.Clamp(maxScroll);
			}
			var x0 = content.Min.X + 20;
			var x1 = content.Max.X - 30;
			c.MarkRect("changelog.frame", RectI.From(x0, content.Min.Y + 20, x1, content.Max.Y));
			var y0 = content.Min.Y + 20 - (double)_aboutScroll.Offset;
			var textColor = new Rgba(0xc0, 0xc0, 0xc0);
			foreach (var row in layout.Rows)
			{
				var y = y0 + row.Y;
				if (y + row.H < content.Min.Y || y > content.Max.Y)
					continue;
				var yi = (int)Math.Round(y, MidpointRounding.AwayFromZero);
				if (row.Kind == 0)
				{
					var version = "v" + row.Version;
					c.Text(RectI.From(x0, yi + 2, x1, yi + 22), version, 13, new Rgba(0x56, 0x9c, 0xd6), TextAlign.Start);
					var vw = c.Measure(version, 13, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
					var space = c.Measure(" ", 13, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
					var tag = "(" + row.Tag + ")";
					c.Text(RectI.From(x0 + vw + space, yi + 4, x1, yi + 22), tag, 12, ChangelogTagColor(row.Tag), TextAlign.Start);
					var tw = c.Measure(tag, 12, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
					c.Text(RectI.From(x0 + vw + space + tw + space, yi + 4, x1, yi + 22), row.Date, 12, new Rgba(0x66, 0x66, 0x66), TextAlign.Start);
					var ruleY = (int)Math.Round(y0 + row.Y + ChangelogHeaderH + ChangelogHeaderPad, MidpointRounding.AwayFromZero);
					c.Fill(RectI.From(x0, ruleY, x1, ruleY + 1), new Rgba(0x3a, 0x3a, 0x3a));
					continue;
				}
				if (row.Bullet)
				{
					var bx = x0 + 7;
					var by = yi + 7;
					c.Fill(RectI.From(bx + 1, by, bx + 2, by + 1), textColor);
					c.Fill(RectI.From(bx, by + 1, bx + 3, by + 2), textColor);
					c.Fill(RectI.From(bx + 1, by + 2, bx + 2, by + 3), textColor);
				}
				c.Text(RectI.From(x0 + 20, yi + 2, x0 + 20 + 100000, yi + 22), row.Text, 12, textColor, TextAlign.Start);
			}
		});
		var closeR = RectI.From(r.Max.X - 84, r.Max.Y - 44, r.Max.X - 18, r.Max.Y - 14);
		c.MarkRect("about.close", closeR);
		if (c.Button(Bs("aboutClose"), closeR, "Close", new ButtonOptions { Kind = ButtonKind.Dialog }))
			ShowAbout = false;
	}

	private void DrawAboutPage(UiContext c, RectI content)
	{
		var x = content.Min.X + 20;
		var width = content.Dx - 40;
		var y = (double)(content.Min.Y + 20);
		var textColor = new Rgba(0xe0, 0xe0, 0xe0);
		int Lines(string text)
		{
			var paragraphs = c.WrapFast(text, 12, c.Metrics.FontName, width);
			foreach (var line in paragraphs)
			{
				var yi = (int)Math.Round(y, MidpointRounding.AwayFromZero) + 1;
				c.Text(RectI.From(x, yi, x + 100000, yi + 20), line, 12, textColor, TextAlign.Start);
				y += ChangelogLineH;
			}
			return paragraphs.Count;
		}
		string[] paragraphTexts =
		[
			"A suite of tools for game development — includes a .gani animation editor, .nw/.graal/.zelda level editor, Gmap Generator, and Setshape2 editor.",
			"Part of Preagonal — preserving the game for future generations.",
		];
		for (var index = 0; index < paragraphTexts.Length; index++)
		{
			var start = (int)Math.Round(y, MidpointRounding.AwayFromZero);
			Lines(paragraphTexts[index]);
			c.MarkRect(string.Create(CultureInfo.InvariantCulture, $"about.p{index + 1}"), RectI.From(x, start, content.Max.X - 20, (int)Math.Round(y, MidpointRounding.AwayFromZero)));
			y += 12;
		}
		var borderY = (int)Math.Round(y, MidpointRounding.AwayFromZero);
		c.MarkRect("about.rule", RectI.From(x, borderY, content.Max.X - 20, borderY + 1));
		c.Fill(RectI.From(x, borderY, content.Max.X - 20, borderY + 1), new Rgba(0x0a, 0x0a, 0x0a));
	}

	private sealed class ChangelogRow
	{
		public int Kind;
		public double Y;
		public double H;
		public string Text = "";
		public string Version = "";
		public string Tag = "";
		public string Date = "";
		public bool Bullet;
	}

	private sealed class ChangelogLayout
	{
		public int Width;
		public string Font = "";
		public List<ChangelogRow> Rows = [];
		public double Height;
	}
}
