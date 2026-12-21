using System;
using System.Globalization;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Drawing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] PlayerGaniNames = ["idle", "walk", "sit", "push", "pull", "grab", "sword", "sleep"];

	private static readonly string[] PlayerColorNames =
	[
		"", "white", "yellow", "orange", "pink", "red", "darkred", "lightgreen", "green", "darkgreen", "lightblue", "blue", "darkblue",
		"brown", "cynober", "purple", "darkpurple", "lightgray", "gray", "black",
	];

	private int _playerTab;
	private PlayerSettings _playerBackup = PlayerSettings.Default();
	private PlayerSettings _terrainBackup = PlayerSettings.TerrainDefault();
	private readonly System.Collections.Generic.Dictionary<string, Animation?> _playerPreviews = [];

	/// <summary>Whether the player settings dialog is open.</summary>
	public bool ShowPlayer { get; set; }

	/// <summary>Opens the player settings dialog; Cancel puts the values back as they are now.</summary>
	private void OpenPlayerSettings()
	{
		_playerBackup = Player.Copy();
		_terrainBackup = TerrainPlayer.Copy();
		ShowPlayer = true;
	}

	private PixelImage? PlayerImage(string name)
	{
		foreach (var candidate in new[] { name, "images/" + name, "ganis/" + name })
			if (Assets.Image(candidate) is { } image)
				return image;
		return null;
	}

	private void DrawPlayerSettings(UiContext c, RectI window)
	{
		var w = c.Dp(560);
		var h = Math.Min(c.Dp(500), window.Dy - 20);
		var left0 = window.Min.X + (window.Dx - w) / 2;
		var r = RectI.From(left0, window.Min.Y + 80, left0 + w, window.Min.Y + 80 + h);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.PanelDark);
		var title = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Min.Y + 36);
		c.Fill(title, c.Th.PanelHeader);
		DialogHeading(c, title, "pencil", "Player Settings", c.Metrics.BodySize);
		if (Area("pcClose").Update(c.Frame, RectI.From(title.Max.X - 32, title.Min.Y, title.Max.X, title.Max.Y), PointerCursor.Pointer).Clicked)
		{
			(Player, TerrainPlayer) = (_playerBackup, _terrainBackup);
			ShowPlayer = false;
		}
		else
		{
			c.DrawIcon(Icon("times", c.Th.TextDim), RectI.From(title.Max.X - 28, title.Min.Y + 11, title.Max.X - 14, title.Min.Y + 25));
		}
		var content = RectI.From(r.Min.X + 2, title.Max.Y, r.Max.X - 2, r.Max.Y - 48);
		c.Fill(content, c.Th.DialogBg);
		string[] tabNames = ["Character", "Terrain"];
		var tabX = title.Max.X - 40 - c.Dp(90) * tabNames.Length;
		c.MarkRect("player.tabs", RectI.From(tabX, title.Min.Y + 4, tabX + c.Dp(90) * tabNames.Length - 2, title.Max.Y));
		for (var index = 0; index < tabNames.Length; index++)
		{
			var tr = RectI.From(tabX + index * c.Dp(90), title.Min.Y + 4, tabX + (index + 1) * c.Dp(90) - 2, title.Max.Y);
			var tabInfo = Area("pcTab" + index).Update(c.Frame, tr, PointerCursor.Pointer);
			c.TextMid(tr, tabNames[index], 12, c.Tab(tr, _playerTab == index, tabInfo.Hover), TextAlign.Center);
			if (tabInfo.Clicked)
				_playerTab = index;
		}
		if (_playerTab == 1)
			TerrainPlayer = DrawPlayerTab(c, content, TerrainPlayer, "pt", true);
		else
			Player = DrawPlayerTab(c, content, Player, "pc", false);
		var footer = RectI.From(r.Min.X + 2, r.Max.Y - 46, r.Max.X - 2, r.Max.Y - 2);
		c.MarkRect("player.footer", RectI.From(footer.Max.X - 190, footer.Min.Y + 8, footer.Max.X - 10, footer.Min.Y + 30));
		bool Button(string id, string label, RectI rect, Rgba bg, Rgba fg)
		{
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			var fill = info.Hover ? Lighter(bg, 18) : bg;
			c.Bevel(rect, fill, fill, info.Pressed && info.Hover);
			c.TextMid(rect, label, c.Metrics.BodySize, fg, TextAlign.Center);
			return info.Clicked;
		}
		if (Button("pcReset", "Reset", RectI.From(footer.Min.X + 12, footer.Min.Y + 8, footer.Min.X + 85, footer.Min.Y + 30), new Rgba(0x33, 0x33, 0x33), c.Th.Text))
		{
			if (_playerTab == 1)
				TerrainPlayer = PlayerSettings.TerrainDefault();
			else
				Player = PlayerSettings.Default();
			_playGaniCache = [];
		}
		if (_playerTab == 1)
		{
			var box = RectI.From(footer.Min.X + 100, footer.Min.Y + 11, footer.Min.X + 116, footer.Min.Y + 27);
			c.MarkRect("player.check:human2", box);
			c.Fill(box, Human2Terrain ? new Rgba(0x4a, 0x9e, 0xff) : c.Th.InputBg);
			if (Human2Terrain)
				c.CheckMark(box, IconWhite);
			else
				c.Stroke(box, 1, c.Th.BorderHover);
			var label = RectI.From(box.Max.X + 8, footer.Min.Y + 8, footer.Max.X - 196, footer.Min.Y + 30);
			c.TextMid(label, "Use in terrain maps", 12, new Rgba(0xaa, 0xaa, 0xaa), TextAlign.Start);
			if (Area("pc_human2").Update(c.Frame, RectI.From(box.Min.X, label.Min.Y, label.Max.X, label.Max.Y), PointerCursor.Pointer).Clicked)
			{
				Human2Terrain = !Human2Terrain;
				_playGaniCache = [];
			}
		}
		if (Button("pcApply", "Apply", RectI.From(footer.Max.X - 190, footer.Min.Y + 8, footer.Max.X - 125, footer.Min.Y + 30), new Rgba(0x44, 0x44, 0x44), c.Th.Text))
		{
			SaveSettings();
			_status = "Player settings applied";
		}
		if (Button("pcOK", "OK", RectI.From(footer.Max.X - 120, footer.Min.Y + 8, footer.Max.X - 65, footer.Min.Y + 30), new Rgba(0x44, 0x72, 0xc4), c.Th.TextOn))
		{
			SaveSettings();
			ShowPlayer = false;
		}
		if (Button("pcCancel", "Cancel", RectI.From(footer.Max.X - 60, footer.Min.Y + 8, footer.Max.X - 10, footer.Min.Y + 30), new Rgba(0x44, 0x44, 0x44), c.Th.Text))
		{
			(Player, TerrainPlayer) = (_playerBackup, _terrainBackup);
			ShowPlayer = false;
		}
	}

	/// <summary>Draws one tab of the player settings: the look, the colours, the animations and a preview of the idle animation.</summary>
	private PlayerSettings DrawPlayerTab(UiContext c, RectI content, PlayerSettings player, string id, bool terrain)
	{
		var colW = c.Dp(200);
		var rightW = c.Dp(172);
		var left = RectI.From(content.Min.X, content.Min.Y, content.Min.X + colW, content.Max.Y);
		var mid = RectI.From(left.Max.X, content.Min.Y, content.Max.X - rightW, content.Max.Y);
		var right = RectI.From(mid.Max.X, content.Min.Y, content.Max.X, content.Max.Y);
		c.MarkRect("player.look", left);
		c.MarkRect("player.ganis", mid);
		c.Fill(right, new Rgba(0x1e, 0x1e, 0x1e));
		c.Fill(RectI.From(left.Max.X - 1, content.Min.Y, left.Max.X, content.Max.Y), c.Th.PanelDark);
		c.Fill(RectI.From(mid.Max.X - 1, content.Min.Y, mid.Max.X, content.Max.Y), c.Th.PanelDark);
		var dim = new Rgba(0xaa, 0xaa, 0xaa);
		var heading = new Rgba(0x88, 0x88, 0x88);
		var edge = new Rgba(0x55, 0x55, 0x55);
		string Field(int x, int y, int width, string label, string field, string value)
		{
			c.TextMid(RectI.From(x, y, x + 56, y + 26), label, 12, dim, TextAlign.Start);
			var ir = RectI.From(x + 58, y, x + width, y + 26);
			c.Fill(ir, c.Th.InputBg);
			c.Stroke(ir, 1, edge);
			return c.Input(Input(id + "_" + field), RectI.From(ir.Min.X + 4, ir.Min.Y + 2, ir.Max.X - 4, ir.Max.Y - 2), value, "").Text;
		}
		var px = left.Min.X + 10;
		var py = left.Min.Y + 10;
		c.Text(RectI.From(px, py, left.Max.X - 8, py + 16), "APPEARANCE", 11, heading, TextAlign.Start);
		py += 20;
		var lw = left.Dx - 20;
		player.Head = Field(px, py, lw, "HEAD", "head", player.Head);
		py += 30;
		player.Body = Field(px, py, lw, "BODY", "body", player.Body);
		py += 30;
		player.Shield = Field(px, py, lw, "SHIELD", "shield", player.Shield);
		py += 30;
		player.Sword = Field(px, py, lw, "SWORD", "sword", player.Sword);
		py += 30;
		player.Hat = Field(px, py, lw, terrain ? "HAIR" : "HAT", "hat", player.Hat);
		py += 30;
		player.Nick = Field(px, py, lw, "Nick", "nick", player.Nick);
		py += 36;
		c.Text(RectI.From(px, py, left.Max.X - 8, py + 16), "COLORS", 11, heading, TextAlign.Start);
		py += 20;
		string[] colorLabels = ["Skin", "Coat", "Sleeves", "Shoes", "Belt"];
		for (var index = 0; index < 5; index++)
		{
			c.TextMid(RectI.From(px, py, px + 56, py + 24), colorLabels[index], 12, dim, TextAlign.Start);
			var selected = Math.Max(0, Array.IndexOf(PlayerColorNames, player.Colors[index]));
			var slot = index;
			DropdownButton(c, string.Create(CultureInfo.InvariantCulture, $"{id}_color{index}"), RectI.From(px + 58, py, px + lw, py + 24), PlayerColorNames[selected], PlayerColorNames, selected, choice => player.Colors[slot] = PlayerColorNames[choice]);
			py += 28;
		}
		var mx = mid.Min.X + 10;
		var my = mid.Min.Y + 10;
		c.Text(RectI.From(mx, my, mid.Max.X - 8, my + 16), "GANIS", 11, heading, TextAlign.Start);
		my += 20;
		var mlw = mid.Dx - 20;
		for (var index = 0; index < 8; index++)
		{
			var name = PlayerGaniNames[index];
			c.TextMid(RectI.From(mx, my, mx + 46, my + 26), char.ToUpperInvariant(name[0]) + name[1..], 12, dim, TextAlign.Start);
			var ir = RectI.From(mx + 48, my, mx + mlw - 28, my + 26);
			c.Fill(ir, c.Th.InputBg);
			c.Stroke(ir, 1, edge);
			var (text, _) = c.Input(Input(string.Create(CultureInfo.InvariantCulture, $"{id}_gani{index}")), RectI.From(ir.Min.X + 4, ir.Min.Y + 2, ir.Max.X - 4, ir.Max.Y - 2), player.Ganis[index], "");
			if (text != player.Ganis[index])
			{
				player.Ganis[index] = text;
				_playGaniCache = [];
			}
			if (c.Button(Bs(string.Create(CultureInfo.InvariantCulture, $"{id}_play{index}")), RectI.From(mx + mlw - 24, my, mx + mlw, my + 26), "▶", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 }))
				_status = "Preview " + player.Ganis[index];
			my += 30;
		}
		var pr = RectI.From(right.Min.X + 12, right.Min.Y + 34, right.Min.X + 12 + 148, right.Min.Y + 34 + 148);
		c.Fill(pr, new Rgba(0x11, 0x11, 0x11));
		c.Stroke(pr, 1, c.Th.Border);
		c.Text(RectI.From(right.Min.X + 10, right.Min.Y + 10, right.Max.X - 8, right.Min.Y + 26), "PREVIEW", 10, heading, TextAlign.Start);
		if (PlayerPreview(player.Ganis[0]) is { } animation)
		{
			var skip = DressPlayer(animation, player, terrain);
			_playDrawer ??= new GaniDrawer(new GaniRenderer(Assets));
			c.WithClip(pr, () => _playDrawer.RenderAt(c, pr.Min.X + (pr.Dx - 96) / 2, pr.Min.Y + (pr.Dy - 96) / 2, animation, 0, 2, 2, skip));
		}
		c.Text(RectI.From(right.Min.X + 6, pr.Max.Y + 4, right.Max.X - 6, pr.Max.Y + 20), player.Ganis[0], 11, heading, TextAlign.Center);
		c.Button(Bs(id + "ZoomOut"), RectI.From(right.Min.X + 40, pr.Max.Y + 24, right.Min.X + 62, pr.Max.Y + 46), "-", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 });
		c.Button(Bs(id + "ZoomIn"), RectI.From(right.Min.X + 108, pr.Max.Y + 24, right.Min.X + 130, pr.Max.Y + 46), "+", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 });
		return player;
	}

	/// <summary>The animation of a name for the preview, read once.</summary>
	private Animation? PlayerPreview(string name)
	{
		if (name == "")
			return null;
		var file = name.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? name : name + ".gani";
		if (_playerPreviews.TryGetValue(file, out var cached))
			return cached;
		var bytes = Assets.ReadWorkspace(file) ?? Assets.Read("ganis/" + file);
		return _playerPreviews[file] = bytes is null ? null : Animation.Parse(bytes);
	}
}
