namespace Alpaxis.Forge.UI.App;

/// <summary>The script of a new character NPC.</summary>
internal static class CharacterScript
{
	/// <summary>The script text.</summary>
	internal const string Text = @"// NPC Created by Stefan Knorr
function onCreated() {
    // Initialize the attributes
    showcharacter();
    this.nick = ""Bob"";
    this.headimg = ""head0.png"";
    this.shieldimg = ""shield1.png"";
    this.bodyimg = ""body.png"";
    this.colors[0] = ""orange"";
    this.colors[1] = ""white"";
    this.colors[2] = ""blue"";
    this.colors[3] = ""red"";
    this.colors[4] = ""black"";
    shieldpower = 1;
    this.dir = 2;
}";
}
