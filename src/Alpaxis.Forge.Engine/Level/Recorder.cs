using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>Records the player's walk and writes it as an NPC script (Alt+6 and Alt+7, original 0x50FA50 and 0x50E6D4).</summary>
public sealed class WalkRecorder
{
    private const int Kept = 600, ColourSlots = 8;
    private const double TicksPerSecond = 20;
    private readonly List<(double X, double Y, int Sprite, int Direction)> _steps = new();
    private readonly string _header;

    /// <summary>Starts a recording for the character as it is dressed and placed now.</summary>
    public WalkRecorder(OnlinePlayer self, double x, double y, int sprite, int direction) => _header = Header(self, x, y, sprite, direction);

    /// <summary>Notes where the player is on one tick, forgetting the oldest past the number kept.</summary>
    public void Add(double x, double y, int sprite, int direction)
    {
        _steps.Add((x, y, sprite, direction));
        if (_steps.Count > Kept) _steps.RemoveAt(0);
    }

    private static string Number(double value) => Math.Round(value, 6).ToString(CultureInfo.InvariantCulture);

    private static string Header(OnlinePlayer self, double x, double y, int sprite, int direction)
    {
        StringBuilder text = new("// Graal2002 NPC by Stefan Knorr\nif (created) {\n  // Initialize the attributes\n  showcharacter;\n");
        void Line(string line) => text.Append("  ").Append(line).Append(";\n");
        Line($"setcharprop #3,{self.Head}");
        for (int slot = 0; slot < ColourSlots; slot++)
        {
            int shade = self.Colors is { } worn && slot < worn.Length ? worn[slot] : slot < PlayerPalette.Plain.Length ? PlayerPalette.Plain[slot] : 0;
            Line($"setcharprop #C{slot},{CharacterExport.ColorNames[shade >= 0 && shade < CharacterExport.ColorNames.Length ? shade : 0]}");
        }
        Line($"setcharprop #n,{self.Nickname}");
        Line($"setcharprop #c,{self.Chat}");
        Line($"setcharprop #1,{self.Sword}");
        Line($"swordpower = {Math.Clamp(self.SwordPower, -20, 20)}");
        if (self.Shield.Length > 0) Line($"setcharprop #2,{self.Shield}");
        Line($"shieldpower = {self.ShieldPower}");
        if (self.Horse.Length > 0) Line($"setcharprop #5,{self.Horse}");
        Line($"setcharprop #8,{self.Body}");
        for (int attribute = 0; attribute < self.Attributes.Length; attribute++)
            if (self.Attributes[attribute].Length > 0) Line($"setcharprop #P({attribute + 1}),{self.Attributes[attribute]}");
        Line($"dir = {direction}");
        if (sprite > 0) Line($"sprite = {sprite}");
        else if (self.Gani.Length > 0) Line($"setcharani {self.Gani},");
        if (self.Alignment != 50) Line($"ap = {self.Alignment}");
        Line($"hearts = {Number(self.HalfHearts / 2.0)}");
        Line($"x = {Number(x)}");
        Line($"y = {Number(y)}");
        return text.Append("}\n").ToString();
    }

    /// <summary>The script: the character's setup, then each change of place, way and frame with the pause before it.</summary>
    public string Script()
    {
        StringBuilder text = new(_header);
        text.Append("if (playertouchsme && timeout==0) {\n");
        (double X, double Y, int Sprite, int Direction) last = (-1, -1, -1, -1);
        for (int step = 0, waited = 0; step < _steps.Count; step++, waited++)
        {
            (double X, double Y, int Sprite, int Direction) now = _steps[step];
            if (waited > 0)
            {
                StringBuilder changes = new();
                if (now.X != last.X) changes.Append("  x=").Append(Number(now.X)).Append(";\n");
                if (now.Y != last.Y) changes.Append("  y=").Append(Number(now.Y)).Append(";\n");
                if (now.Sprite != last.Sprite) changes.Append("  sprite=").Append(now.Sprite).Append(";\n");
                if (now.Direction != last.Direction) changes.Append("  dir=").Append(now.Direction).Append(";\n");
                if (changes.Length > 0)
                {
                    text.Append("  sleep ").Append(Number(waited / TicksPerSecond)).Append(";\n").Append(changes);
                    waited = 0;
                }
            }
            last = now;
        }
        return text.Append('}').ToString();
    }
}
