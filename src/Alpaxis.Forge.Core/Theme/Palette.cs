namespace Alpaxis.Forge.Theme;

/// <summary>One complete set of design tokens: every colour the interface draws with.</summary>
public sealed record Palette
{
	/// <summary>The name the palette is selected by.</summary>
	public string Name { get; set; } = "";

	/// <summary>The Window bg colour.</summary>
	public Rgba WindowBg { get; set; } = Rgba.Rgb(0x1a1a1a);
	/// <summary>The Title bar colour.</summary>
	public Rgba TitleBar { get; set; } = Rgba.Rgb(0x1e1e1f);
	/// <summary>The Title text colour.</summary>
	public Rgba TitleText { get; set; } = Rgba.Rgb(0xc8c8cc);
	/// <summary>The Chrome text colour.</summary>
	public Rgba ChromeText { get; set; } = Rgba.Rgb(0x9a9a9e);
	/// <summary>The Chrome hover colour.</summary>
	public Rgba ChromeHover { get; set; } = Rgba.Rgb(0x3a3a3e);
	/// <summary>The Close hover colour.</summary>
	public Rgba CloseHover { get; set; } = Rgba.Rgb(0xc42b1c);
	/// <summary>The Title border colour.</summary>
	public Rgba TitleBorder { get; set; } = Rgba.Rgb(0x111111);
	/// <summary>The Panel colour.</summary>
	public Rgba Panel { get; set; } = Rgba.Rgb(0x2b2b2b);
	/// <summary>The Panel header colour.</summary>
	public Rgba PanelHeader { get; set; } = Rgba.Rgb(0x353535);
	/// <summary>The Panel dark colour.</summary>
	public Rgba PanelDark { get; set; } = Rgba.Rgb(0x1a1a1a);
	/// <summary>The Panel raised colour.</summary>
	public Rgba PanelRaised { get; set; } = Rgba.Rgb(0x404040);
	/// <summary>The Border colour.</summary>
	public Rgba Border { get; set; } = Rgba.Rgb(0x0a0a0a);
	/// <summary>The Border light colour.</summary>
	public Rgba BorderLight { get; set; } = Rgba.Rgb(0x404040);
	/// <summary>The Border hover colour.</summary>
	public Rgba BorderHover { get; set; } = Rgba.Rgb(0x555555);
	/// <summary>The Text colour.</summary>
	public Rgba Text { get; set; } = Rgba.Rgb(0xe0e0e0);
	/// <summary>The Text dim colour.</summary>
	public Rgba TextDim { get; set; } = Rgba.Rgb(0x888888);
	/// <summary>The Text faint colour.</summary>
	public Rgba TextFaint { get; set; } = Rgba.Rgb(0x666666);
	/// <summary>The Text on colour.</summary>
	public Rgba TextOn { get; set; } = Rgba.Rgb(0xffffff);
	/// <summary>The Accent colour.</summary>
	public Rgba Accent { get; set; } = Rgba.Rgb(0x4a9eff);
	/// <summary>The Accent hover colour.</summary>
	public Rgba AccentHover { get; set; } = Rgba.Rgb(0x3a74a6);
	/// <summary>The Accent dark colour.</summary>
	public Rgba AccentDark { get; set; } = Rgba.Rgb(0x2a6496);
	/// <summary>The Tab text colour.</summary>
	public Rgba TabText { get; set; } = Rgba.Rgb(0x888888);
	/// <summary>The Tab active text colour.</summary>
	public Rgba TabActiveText { get; set; } = Rgba.Rgb(0xe0e0e0);
	/// <summary>The Tab hover bg colour.</summary>
	public Rgba TabHoverBg { get; set; } = Rgba.Rgb(0xffffff, 0x0d);
	/// <summary>The Tab active bg colour.</summary>
	public Rgba TabActiveBg { get; set; } = Rgba.Rgb(0x2b2b2b);
	/// <summary>The Canvas void colour.</summary>
	public Rgba CanvasVoid { get; set; } = Rgba.Rgb(0x006400);
	/// <summary>The Canvas grid colour.</summary>
	public Rgba CanvasGrid { get; set; } = Rgba.Rgb(0x000000);
	/// <summary>The Scroll track colour.</summary>
	public Rgba ScrollTrack { get; set; } = Rgba.Rgb(0x1a1a1a);
	/// <summary>The Scroll thumb colour.</summary>
	public Rgba ScrollThumb { get; set; } = Rgba.Rgb(0x555555);
	/// <summary>The Dialog bg colour.</summary>
	public Rgba DialogBg { get; set; } = Rgba.Rgb(0x2b2b2b);
	/// <summary>The Dialog title colour.</summary>
	public Rgba DialogTitle { get; set; } = Rgba.Rgb(0x1e1e1e);
	/// <summary>The Error colour.</summary>
	public Rgba Error { get; set; } = Rgba.Rgb(0xff6b6b);
	/// <summary>The Success colour.</summary>
	public Rgba Success { get; set; } = Rgba.Rgb(0x44ff88);
	/// <summary>The Warning colour.</summary>
	public Rgba Warning { get; set; } = Rgba.Rgb(0xffcc44);
	/// <summary>The Tooltip bg colour.</summary>
	public Rgba TooltipBg { get; set; } = Rgba.Rgb(0x1a1a1a);
	/// <summary>The Tooltip text colour.</summary>
	public Rgba TooltipText { get; set; } = Rgba.Rgb(0xe0e0e0);
	/// <summary>The Tooltip border colour.</summary>
	public Rgba TooltipBorder { get; set; } = Rgba.Rgb(0x555555);
	/// <summary>The Selection bg colour.</summary>
	public Rgba SelectionBg { get; set; } = Rgba.Rgb(0x2a6496);
	/// <summary>The Selection fg colour.</summary>
	public Rgba SelectionFg { get; set; } = Rgba.Rgb(0xffffff);
	/// <summary>The Slider track colour.</summary>
	public Rgba SliderTrack { get; set; } = Rgba.Rgb(0x2b2d31);
	/// <summary>The Slider thumb colour.</summary>
	public Rgba SliderThumb { get; set; } = Rgba.Rgb(0x2b2d31);
	/// <summary>The Input bg colour.</summary>
	public Rgba InputBg { get; set; } = Rgba.Rgb(0x1a1a1a);
	/// <summary>The Input text colour.</summary>
	public Rgba InputText { get; set; } = Rgba.Rgb(0xe0e0e0);
	/// <summary>The Input border colour.</summary>
	public Rgba InputBorder { get; set; } = Rgba.Rgb(0x404040);
	/// <summary>The Input focus colour.</summary>
	public Rgba InputFocus { get; set; } = Rgba.Rgb(0x4a9eff);
	/// <summary>The Placeholder colour.</summary>
	public Rgba Placeholder { get; set; } = Rgba.Rgb(0x666666);
	/// <summary>The Checkbox mark colour.</summary>
	public Rgba CheckboxMark { get; set; } = Rgba.Rgb(0xe0e0e0);
	/// <summary>The Menu bg colour.</summary>
	public Rgba MenuBg { get; set; } = Rgba.Rgb(0x2b2b2b);
	/// <summary>The Menu hover colour.</summary>
	public Rgba MenuHover { get; set; } = Rgba.Rgb(0x404040);
	/// <summary>The Menu text colour.</summary>
	public Rgba MenuText { get; set; } = Rgba.Rgb(0xe0e0e0);
	/// <summary>The Menu border colour.</summary>
	public Rgba MenuBorder { get; set; } = Rgba.Rgb(0x404040);
	/// <summary>The Frame bg colour.</summary>
	public Rgba FrameBg { get; set; } = Rgba.Rgb(0x8b0000);
	/// <summary>The Frame selected colour.</summary>
	public Rgba FrameSelected { get; set; } = Rgba.Rgb(0x006400);
	/// <summary>The Frame multi colour.</summary>
	public Rgba FrameMulti { get; set; } = Rgba.Rgb(0x00456b);
	/// <summary>The Divider colour.</summary>
	public Rgba Divider { get; set; } = Rgba.Rgb(0x404040);
	/// <summary>The Ruler bg colour.</summary>
	public Rgba RulerBg { get; set; } = Rgba.Rgb(0x808080);
	/// <summary>The Ruler tick colour.</summary>
	public Rgba RulerTick { get; set; } = Rgba.Rgb(0xe0e0e0);
	/// <summary>The Ruler text colour.</summary>
	public Rgba RulerText { get; set; } = Rgba.Rgb(0xffffff);
	/// <summary>The Sprite bg colour.</summary>
	public Rgba SpriteBg { get; set; } = Rgba.Rgb(0x353535);
	/// <summary>The Sprite selected colour.</summary>
	public Rgba SpriteSelected { get; set; } = Rgba.Rgb(0x00ff00);

	/// <summary>The stock palette.</summary>
	public static Palette Default { get; } = new() { Name = "Default" };

	/// <summary>The bundled example palette; the tokens it does not set are transparent black.</summary>
	public static Palette Neon { get; } = Default with
	{
		Name = "Neon Synthwave",
		FrameBg = default,
		FrameSelected = default,
		FrameMulti = default,
		Divider = default,
		RulerBg = default,
		RulerTick = default,
		RulerText = default,
		SpriteBg = default,
		SpriteSelected = default,
		WindowBg = Rgba.Rgb(0x0a0010),
		TitleBar = Rgba.Rgb(0x0d001a),
		TitleText = Rgba.Rgb(0xcc88ff),
		ChromeText = Rgba.Rgb(0x9966cc),
		ChromeHover = Rgba.Rgb(0x330066),
		CloseHover = Rgba.Rgb(0x6b1a1a),
		TitleBorder = Rgba.Rgb(0xff00ff),
		Panel = Rgba.Rgb(0x0d0020),
		PanelHeader = Rgba.Rgb(0x080018),
		PanelDark = Rgba.Rgb(0x080015),
		PanelRaised = Rgba.Rgb(0x1a003a),
		Border = Rgba.Rgb(0x330055),
		BorderLight = Rgba.Rgb(0x660099),
		BorderHover = Rgba.Rgb(0xff00ff),
		Text = Rgba.Rgb(0xe0d0ff),
		TextDim = Rgba.Rgb(0xaa66ff),
		TextFaint = Rgba.Rgb(0x9966cc),
		TextOn = Rgba.Rgb(0x000000),
		Accent = Rgba.Rgb(0xff00ff),
		AccentHover = Rgba.Rgb(0xcc00ff),
		AccentDark = Rgba.Rgb(0x9900ff),
		TabText = Rgba.Rgb(0x9966cc),
		TabActiveText = Rgba.Rgb(0xff88ff),
		TabHoverBg = Rgba.Rgb(0xff00ff, 0x18),
		TabActiveBg = Rgba.Rgb(0x1a0035),
		CanvasVoid = Rgba.Rgb(0x050010),
		CanvasGrid = Rgba.Rgb(0x440066),
		ScrollTrack = Rgba.Rgb(0x0a0015),
		ScrollThumb = Rgba.Rgb(0x9900ff),
		DialogBg = Rgba.Rgb(0x0d0020),
		DialogTitle = Rgba.Rgb(0x110022),
		Error = Rgba.Rgb(0xff4466),
		Success = Rgba.Rgb(0x44ff88),
		Warning = Rgba.Rgb(0xffcc44),
		TooltipBg = Rgba.Rgb(0x1a0030),
		TooltipText = Rgba.Rgb(0xff88ff),
		TooltipBorder = Rgba.Rgb(0xff00ff),
		SelectionBg = Rgba.Rgb(0x550088),
		SelectionFg = Rgba.Rgb(0xffffff),
		SliderTrack = Rgba.Rgb(0x2b2d31),
		SliderThumb = Rgba.Rgb(0xcc00ff),
		InputBg = Rgba.Rgb(0x1a003a),
		InputText = Rgba.Rgb(0xe0c0ff),
		InputBorder = Rgba.Rgb(0x550088),
		InputFocus = Rgba.Rgb(0xff00ff),
		Placeholder = Rgba.Rgb(0x9966cc),
		CheckboxMark = Rgba.Rgb(0xff44ff),
		MenuBg = Rgba.Rgb(0x0d0020),
		MenuHover = Rgba.Rgb(0x1a0035),
		MenuText = Rgba.Rgb(0xcc88ff),
		MenuBorder = Rgba.Rgb(0x660099),
	};
}
