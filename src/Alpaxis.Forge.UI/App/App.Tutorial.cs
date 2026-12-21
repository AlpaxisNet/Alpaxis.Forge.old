using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>One callout of a tutorial.</summary>
/// <param name="Title">The heading.</param>
/// <param name="Text">What it explains.</param>
/// <param name="Targets">The names of the controls it points at; empty for a callout in the middle of the window.</param>
internal sealed record TutorialStep(string Title, string Text, params string[] Targets)
{
	/// <summary>The tab of the right panel that has to be open, or -1.</summary>
	public int RightTab { get; init; } = -1;

	/// <summary>The name of the scrolling area that holds the controls, or empty.</summary>
	public string Inside { get; init; } = "";
}

public sealed partial class ForgeEditor
{
	private const string FolderStep = "mainToolbar:workingDir";
	private static readonly Dictionary<string, TutorialStep[]> Tutorials = new()
	{
		["forge"] =
		[
			new("Welcome to Forge", "A quick look at where everything is. Each editor shows its own tips the first time you open it."),
			new("Start with your files", "Click this folder and choose the one that holds your images, ganis, sounds and levels. Forge finds everything in it by name.", FolderStep),
			new("New and Open", "Make a blank level or gani, open a single file, or pick any gani or level from your folder with the book.", "mainToolbar:new", "mainToolbar:open", "mainToolbar:defaults"),
			new("Save", "Save, Save As and Save All.", "mainToolbar:save", "mainToolbar:saveAs", "mainToolbar:saveAll"),
			new("Tabs", "Everything you open gets a tab. Drag tabs to reorder them.", "tabs"),
			new("More tools", "Particles, Level Generator, Setshape2, Gmap Generator, Code Beautify and the GScript Reference.", "titlebar:tbParticle", "titlebar:tbLevelGen", "titlebar:tbShapes", "titlebar:tbGmap", "titlebar:tbBeautify", "titlebar:tbReference"),
			new("Import Motion", "Turns a video of a person into a gani.", "mainToolbar:importMotion"),
			new("Settings", "Fonts, canvas options and every shortcut. You can start this tutorial again from here.", "mainToolbar:settings"),
		],
		["level"] =
		[
			new("Pick tiles", "Click or drag over the tileset to choose what you draw with.", "tileset.palette") { RightTab = 0 },
			new("Draw them", "Select, Draw, Eraser and Flood Fill.", "levelToolbar:toolSelect", "levelToolbar:toolDraw", "levelToolbar:toolEraser", "levelToolbar:toolFill"),
			new("Brush size", "How many tiles wide and high you draw at once.", "level.control:brushW", "level.control:brushHDown"),
			new("Your level", "Scroll to zoom and drag with the middle button to move around. Double-click an NPC, link or sign to edit it.", "canvas"),
			new("Move and copy", "With Select, drag a box over tiles, then drag it to move them or use these to cut, copy, paste or delete.", "levelToolbar:cut", "levelToolbar:copy", "levelToolbar:paste", "levelToolbar:delete"),
			new("Place objects", "Click a baddy, NPC, character, chest, sign or link, then click where it goes in your level. Right-click cancels.", "builtin.group") { RightTab = 2 },
			new("Links and signs", "Links lead to another level. Select an area, then click Add Link or Add Sign to put one there.", "levelToolbar:editLinks", "levelToolbar:newLink", "levelToolbar:editSigns", "levelToolbar:newSign"),
			new("Tile objects", "Keep tiles you use often, such as a tree or a house. Select them in your level, then click the plus.", "tile.objectAdd") { RightTab = 1 },
			new("Layers", "Add makes a new layer. Click a layer to draw on it.", "layers.add", "layers.list") { RightTab = 3 },
			new("Saved objects", "The .npc files from the objects folder of your files.", "left"),
			new("Try it", "Walk around in your level. F4 starts and stops it too.", "mainToolbar:play"),
		],
		["gani"] =
		[
			new("Sprites", "The pieces your gani is made of. Add them from an image or import them from another gani.", "gani.left"),
			new("Pose a frame", "Drag pieces to move them. Scroll to zoom.", "gani.canvas"),
			new("Direction", "Each direction has its own pose.", "ganiDirectionBar"),
			new("Timeline", "Your frames in order. Click one to edit it, drag it to move it.", "gani.timeline"),
			new("Details", "Settings for the gani, the selected piece and the frame, with its sounds.", "gani.right"),
			new("Export", "Save it as a GIF or video.", "mainToolbar:exportAnim"),
			new("Movie Mode", "Make a scene with characters, texts, sprites and sounds instead. Switching removes the sprites of your frames.", "movieMode"),
		],
		["movie"] =
		[
			new("Add to your scene", "Add a character, text, sprite or sound, or delete the selected one.", "gmAddActor", "gmAddText", "gmAddSprite", "gmAddSound", "gmDeleteItem") { Inside = "gani.right" },
			new("Your scene", "Drag things where you want them. Moving one on a later frame makes it go there.", "ganiMovieCanvas"),
			new("Keys", "A key is a frame where the selected thing changes. Use < and > to go between them, + to add one and - to delete it.", "gmPrevKey", "gmAddKey", "gmDelKey", "gmNextKey") { Inside = "gani.right" },
			new("Timeline", "Every frame of your movie, with the keys marked in color.", "gani.timeline"),
			new("Export", "Save it as a GIF or video.", "mainToolbar:exportAnim"),
		],
		["play"] =
		[
			new("Play mode", "Move with the arrow keys or WASD. Space swings your sword, F uses your weapon or picks things up, {grab} grabs and {qmenu} opens your weapons."),
			new("Stop", "Click here or press Esc to go back to editing.", "mainToolbar:play"),
		],
		["motion"] =
		[
			new("Choose a file", "Pick a video of one person, then a gani or image to use as the character.", "motionFile"),
			new("Your video", "The lines show how the person was read.", "motionVideoPane"),
			new("Result", "The gani as it will look.", "motionResult"),
			new("Sprites and cuts", "Link your own sprites to the limbs, or let Auto Cut cut up one picture.", "motionLinked", "motionCut"),
			new("Timeline", "Step through the video, trim it, and move or remove your changes.", "motionStrip"),
			new("Finish", "Saves the gani and opens it in a tab.", "motionCreate"),
		],
		["particle"] =
		[
			new("Script or visual", "Edit the effect as GS2 or with the visual editor.", "peRaw", "peSync", "peVisual"),
			new("Preview", "Shows your changes live. Scroll to zoom.", "particle.view"),
			new("Pause", "Makes no new particles until you click it again.", "pePause"),
			new("Stop", "Pauses and clears the particles on screen.", "peStop"),
			new("Export", "Save the effect as a GIF, PNG or video.", "peExport"),
		],
		["levelgen"] =
		[
			new("Map size", "How wide and high the grid is that you paint on.", "levelgen:lgW", "levelgen:lgH"),
			new("Paint the map", "Choose a terrain here, then paint it on the grid.", "levelgen.palette"),
			new("Preview", "See how it turns out before you make it.", "levelgen:lgPreview"),
			new("Generate World", "Makes the levels.", "levelgen:lgGenerate"),
		],
		["setshape"] =
		[
			new("Load Image", "Put the picture you are making a shape for under the grid.", "ssLoadImage"),
			new("Tile types", "Choose what a tile does, such as blocking or water.", "setshape.picker"),
			new("Paint the shape", "Paint the types over your image. Scroll to zoom.", "setshape.canvas"),
			new("Pencil and Eraser", "Switch between painting and erasing.", "ssPencil", "ssEraser"),
			new("Generate", "Writes the setshape2 script for your shape.", "ssGenerate"),
			new("Import", "Paste a setshape2 script to go on with its shape.", "ssImport"),
			new("Setimgpart", "Switches to cutting: select a part of your image, then Generate writes the setimgpart script for it.", "ssCut"),
		],
		["script"] =
		[
			new("Write", "Suggestions show as you type. Ctrl+Space opens them too, and Tab takes the selected one.", "script.editor"),
			new("Beautify", "Tidies up the spacing of your script.", "scriptBeautify"),
			new("GScript Reference", "Look up any function.", "scriptReference"),
			new("Copy All", "Copies the whole script.", "scriptCopy"),
			new("Save", "Puts the script back in its NPC.", "scriptSave"),
		],
		["beautify"] =
		[
			new("Input", "Paste your script here.", "beautify.input"),
			new("Options", "Choose the language, what to strip and how to indent.", "dd:bfLang", "bfStripComments", "bfStripSpaces", "bfEnable", "dd:bfIndent"),
			new("Process", "Click to tidy up the script.", "bfRun"),
			new("Output", "The result. Copy puts it on your clipboard.", "beautify.output"),
		],
		["gmap"] =
		[
			new("Gmap Generator", "Makes a map of many levels at once. Prefix is what every level name starts with.", "gmPrefix", "gmTileset"),
			new("Size", "How many levels wide and high the map is, and which one is the center.", "gmW", "gmH", "gmCX", "gmCY"),
			new("Links and terrain", "Add links between neighboring levels, or let Terrain make a landscape.", "gmLinks", "gmTerrain"),
			new("Level names", "Number the levels or use letters.", "gmNumbered", "gmLettered"),
			new("Template", "Pick a level to copy into every level of the map.", "gmTemplate", "gmBrowse", "gmClear"),
			new("Generate", "Makes the levels and the .gmap file.", "gmGenerate"),
		],
		["reference"] =
		[
			new("Search", "Type the name of a function.", "ref.query"),
			new("Results", "Click one to see what it does, with an example.", "ref.results"),
			new("Your own scripts", "My folders searches scripts on your computer instead.", "ref.source:My folders", "ref.source:Functions"),
		],
		["npc"] =
		[
			new("Script", "What the NPC does.", "npcEditor"),
			new("Image", "Click here to pick a picture from your files.", "npc.image"),
			new("Test", "Checks the script for mistakes.", "npc.npcTest"),
			new("Save", "Keeps your changes. Cancel drops them.", "npc.npcSave", "npc.npcCancel"),
		],
		["player"] =
		[
			new("Your look", "The images and colors of your character in play mode.", "player.look"),
			new("Ganis", "The animations your character uses.", "player.ganis"),
			new("Character and Terrain", "Terrain is a second look for terrain maps.", "player.tabs"),
			new("Keep it", "OK saves your changes and closes. Cancel puts everything back.", "player.footer"),
		],
		["mcp"] =
		[
			new("Turn it on", "Lets AI agents use Forge. Check Enabled, then click Apply.", "mcp.enabled", "mcp.apply") { Inside = "mcp.body" },
			new("Connect", "Copy the text for your agent and add it there.", "mcp.copy.claude", "mcp.copy.http", "mcp.copy.stdio") { Inside = "mcp.body" },
			new("Remote Control", "Gives agents the tools of Remote Control too. They act on the live server.", "mcp.rc.enabled", "mcp.rc.apply") { Inside = "mcp.body" },
		],
	};
	private readonly object _tutorialTag = new();
	private readonly HashSet<string> _tutorialsSeen = [];
	private string _tutorial = "";
	private int _tutorialStep;
	private string _tutorialFolder = "";
	private int _tutorialRightTab;
	private object? _tutorialFocus;

	/// <summary>Whether a tutorial callout is on screen.</summary>
	public bool TutorialShown { get; private set; }

	/// <summary>Shows every tutorial again, beginning with the first.</summary>
	public void RestartTutorials()
	{
		_tutorialsSeen.Clear();
		_tutorial = "";
		SaveSettings();
	}

	private string ToolWindow() => _ref.Open ? "reference" : NpcModal is not null ? "npc" : ShowGmap ? "gmap" : McpOpen ? "mcp" : ShowPlayer ? "player" : "";

	private string NextTutorial()
	{
		if (!_tutorialsSeen.Contains("forge"))
			return SmallDialogOpen() || ToolWindow() != "" ? "" : "forge";
		if (ToolWindow() is { Length: > 0 } tool)
			return _tutorialsSeen.Contains(tool) ? "" : tool;
		if (Active < 0 || Active >= Docs.Count)
			return "";
		var name = PlayMode ? "play" : Docs[Active].Kind switch
		{
			DocKind.Level => "level",
			DocKind.Gani when Docs[Active].Gani is { } animation => animation.Movie ? "movie" : "gani",
			DocKind.Motion => "motion",
			DocKind.Particle => "particle",
			DocKind.LevelGen => "levelgen",
			DocKind.Setshape => "setshape",
			DocKind.Script => "script",
			DocKind.Beautify => "beautify",
			_ => "",
		};
		return name == "" || _tutorialsSeen.Contains(name) ? "" : name;
	}

	private void EndTutorial(UiContext c, bool all)
	{
		if (_tutorial == "level")
			RightTab = _tutorialRightTab;
		_tutorialsSeen.UnionWith(all ? Tutorials.Keys : [_tutorial]);
		_tutorial = "";
		c.Frame.Focus(_tutorialFocus);
		SaveSettings();
		c.Invalidate();
	}

	private static RectI TutorialTarget(UiContext c, TutorialStep step, RectI window)
	{
		var found = default(RectI);
		if (step.Inside != "")
			window = c.DebugRects.GetValueOrDefault(step.Inside);
		foreach (var name in step.Targets)
		{
			if (!c.DebugRects.TryGetValue(name, out var rect))
				continue;
			rect = rect.Intersect(window);
			if (rect.Dx <= 0 || rect.Dy <= 0)
				continue;
			found = found.Dx == 0 ? rect : RectI.From(Math.Min(found.Min.X, rect.Min.X), Math.Min(found.Min.Y, rect.Min.Y), Math.Max(found.Max.X, rect.Max.X), Math.Max(found.Max.Y, rect.Max.Y));
		}
		return found;
	}

	/// <summary>Draws the callout of the tutorial that is due, with the control it is about left bright.</summary>
	private void DrawTutorial(UiContext c, RectI window)
	{
		TutorialShown = false;
		var next = NextTutorial();
		if (next == "" || SmallDialogOpen() || _shotOpen || UpdateOpen || Menu != "" || DropdownId != "" || _colorDlg is not null || LinkPickIsOwnedBy(Active))
		{
			if (c.Frame.IsFocused(_tutorialTag))
				c.Frame.Focus(this);
			return;
		}
		if (next != _tutorial)
		{
			if (!c.Frame.IsFocused(_tutorialTag))
				_tutorialFocus = c.Frame.Keys.Focus ?? this;
			(_tutorial, _tutorialStep, _tutorialFolder, _tutorialRightTab) = (next, 0, Assets.Workspace, RightTab);
		}
		var all = Tutorials[next];
		var steps = all.Where(step => step.Targets.Length == 0 || (step.RightTab >= 0 && c.DebugRects.ContainsKey("right.bar")) || TutorialTarget(c, step, window).Dx > 0).ToList();
		var at = steps.FindIndex(step => Array.IndexOf(all, step) >= _tutorialStep);
		if (at < 0)
		{
			EndTutorial(c, false);
			return;
		}
		var shown = steps[at];
		if (shown.RightTab >= 0 && shown.RightTab != RightTab)
		{
			RightTab = shown.RightTab;
			TutorialShown = true;
			c.Invalidate();
			return;
		}
		var folder = shown.Targets is [FolderStep];
		var move = 0;
		if (folder && Assets.Workspace != _tutorialFolder)
			move = 1;
		_tutorialFolder = Assets.Workspace;
		foreach (var key in c.Frame.Keys.TakeKeys(_tutorialTag))
		{
			if (!key.Pressed)
				continue;
			if (key.Name is KeyNames.RightArrow or KeyNames.Return or KeyNames.Enter or KeyNames.Space)
				move = 1;
			else if (key.Name == KeyNames.LeftArrow)
				move = -1;
			else if (key.Name == KeyNames.Escape)
				move = 2;
		}
		TutorialShown = true;
		c.Frame.Focus(_tutorialTag);
		var target = TutorialTarget(c, shown, window);
		var hole = target.Dx == 0 ? RectI.From(window.Min.X, window.Min.Y, window.Min.X, window.Min.Y) : target.Inset(-c.Dp(3));
		var titleHeight = Host.DrawsTitleBar ? c.Dp(_metrics.TitleBarHeight) : 0;
		var edge = Host.CanResize ? c.Dp(6) : 0;
		var body = RectI.From(window.Min.X + edge, window.Min.Y + titleHeight, window.Max.X - edge, window.Max.Y - edge);
		var shade = new Rgba(0, 0, 0, 0x90);
		RectI[] around = [RectI.From(window.Min.X, window.Min.Y, window.Max.X, hole.Min.Y), RectI.From(window.Min.X, hole.Max.Y, window.Max.X, window.Max.Y), RectI.From(window.Min.X, hole.Min.Y, hole.Min.X, hole.Max.Y), RectI.From(hole.Max.X, hole.Min.Y, window.Max.X, hole.Max.Y)];
		for (var index = 0; index < around.Length; index++)
		{
			var part = around[index];
			if (part.Dx <= 0 || part.Dy <= 0)
				continue;
			c.Fill(part, shade);
			if (!folder)
				continue;
			part = RectI.From(Math.Max(part.Min.X, body.Min.X), Math.Max(part.Min.Y, body.Min.Y), Math.Min(part.Max.X, body.Max.X), Math.Min(part.Max.Y, body.Max.Y));
			if (part.Dx > 0 && part.Dy > 0)
				Area("tutorialBlock" + index).Update(c.Frame, part);
		}
		if (!folder)
			Area("tutorialBlock").Update(c.Frame, body);
		var gold = new Rgba(0xff, 0xd1, 0x00);
		if (target.Dx > 0)
			c.Stroke(hole, c.Dp(2), gold);
		var text = folder && _folderProgress != "" ? _folderProgress : shown.Text.Replace("{grab}", FormatBinding(LevelBinding("grab")).ToUpperInvariant(), StringComparison.Ordinal).Replace("{qmenu}", FormatBinding(LevelBinding("qmenu")).ToUpperInvariant(), StringComparison.Ordinal);
		var pad = c.Dp(14);
		var width = Math.Min(c.Dp(330), window.Dx - c.Dp(20));
		var titleSize = c.Measure(shown.Title, 15, c.Metrics.FontName, width - pad * 2, TextAlign.Start).Y;
		var textSize = c.Measure(text, 13, c.Metrics.FontName, width - pad * 2, TextAlign.Start).Y;
		var line = c.Dp(28);
		var box = PlaceTutorial(target.Dx == 0 ? target : hole, window, width, pad * 2 + titleSize + c.Dp(8) + textSize + c.Dp(16) + line, c.Dp(14), out var tip);
		c.MarkRect("tutorial", box);
		c.MarkRect("tutorial.target", target);
		c.Shadow(box);
		c.Fill(box, c.Th.DialogBg);
		c.Stroke(box, 2, gold);
		if (tip.Length > 0)
			c.Painter.FillPolygon(tip, gold);
		Area("tutorialBox").Update(c.Frame, box);
		var (x, y) = (box.Min.X + pad, box.Min.Y + pad);
		c.Text(RectI.From(x, y, box.Max.X - pad, y + titleSize), shown.Title, 15, gold, TextAlign.Start);
		y += titleSize + c.Dp(8);
		c.Text(RectI.From(x, y, box.Max.X - pad, y + textSize), text, 13, c.Th.Text, TextAlign.Start);
		var bottom = box.Max.Y - pad;
		var right = box.Max.X - pad;
		var last = at == steps.Count - 1;
		if (c.Button(Bs("tutorialNext"), RectI.From(right - c.Dp(62), bottom - line, right, bottom), last ? "Done" : "Next", new ButtonOptions { Kind = ButtonKind.Dialog, Active = true }))
			move = 1;
		if (at > 0 && c.Button(Bs("tutorialBack"), RectI.From(right - c.Dp(128), bottom - line, right - c.Dp(66), bottom), "Back", new ButtonOptions { Kind = ButtonKind.Dialog }))
			move = -1;
		if (c.Button(Bs("tutorialSkip"), RectI.From(x, bottom - line, x + c.Dp(110), bottom), "Skip Tutorial", new ButtonOptions { Kind = ButtonKind.Dialog }))
			move = 2;
		if (steps.Count > 1)
			c.Text(RectI.From(right - c.Dp(60), box.Min.Y + pad, right, box.Min.Y + pad + titleSize), (at + 1) + " / " + steps.Count, 11, c.Th.TextDim, TextAlign.End);
		if (move == 2 || (move == 1 && last))
		{
			EndTutorial(c, move == 2);
			return;
		}
		if (move == 0 || at + move < 0)
			return;
		_tutorialStep = Array.IndexOf(all, steps[at + move]);
		if (steps[at + move].RightTab >= 0)
			RightTab = steps[at + move].RightTab;
		c.Invalidate();
	}

	/// <summary>Finds room for a callout beside a control, or inside one that fills the window, and the arrow from it.</summary>
	private static RectI PlaceTutorial(RectI target, RectI window, int width, int height, int gap, out (double X, double Y)[] tip)
	{
		tip = [];
		if (target.Dx == 0)
			return Centered(window, width, height);
		const int Margin = 10;
		var (midX, midY) = (target.Min.X + target.Dx / 2, target.Min.Y + target.Dy / 2);
		var left = Math.Clamp(midX - width / 2, window.Min.X + Margin, Math.Max(window.Min.X + Margin, window.Max.X - width - Margin));
		var top = Math.Clamp(midY - height / 2, window.Min.Y + Margin, Math.Max(window.Min.Y + Margin, window.Max.Y - height - Margin));
		var half = gap * 0.7;
		if (target.Max.Y + gap + height + Margin <= window.Max.Y)
		{
			var y = target.Max.Y + gap;
			tip = [(midX, target.Max.Y), (midX - half, y), (midX + half, y)];
			return RectI.From(left, y, left + width, y + height);
		}
		if (target.Min.Y - gap - height - Margin >= window.Min.Y)
		{
			var y = target.Min.Y - gap;
			tip = [(midX, target.Min.Y), (midX - half, y), (midX + half, y)];
			return RectI.From(left, y - height, left + width, y);
		}
		if (target.Max.X + gap + width + Margin <= window.Max.X)
		{
			var x = target.Max.X + gap;
			tip = [(target.Max.X, midY), (x, midY - half), (x, midY + half)];
			return RectI.From(x, top, x + width, top + height);
		}
		if (target.Min.X - gap - width - Margin >= window.Min.X)
		{
			var x = target.Min.X - gap;
			tip = [(target.Min.X, midY), (x, midY - half), (x, midY + half)];
			return RectI.From(x - width, top, x, top + height);
		}
		return Centered(target, width, height);
	}
}
