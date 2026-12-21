using System.Collections.Generic;
using System.Linq;
using System;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>The scripts of the offline levels, each level run by the same engine as an online one and made when first entered.</summary>
public sealed class OfflineScripts
{
    private readonly IReadOnlyList<NwLevel> _levels;
    private readonly int _rows;
    private readonly Dictionary<int, OnlineWorld> _worlds = new();
    private OnlineWorld? _last;

    private readonly Func<string, string?> _read;

    /// <summary>The pixel size of a picture by name, for the levels made from now on.</summary>
    public Func<string, (int Width, int Height)?> Sizes { get; set; } = _ => null;

    /// <summary>The script an animation carries by its name, run for each object that shows it.</summary>
    public Func<string, string>? AnimationScript { get; set; }

    public OfflineScripts(IReadOnlyList<NwLevel> levels, int rows, Func<string, string?>? read = null) => (_levels, _rows, _read) = (levels, rows, read ?? (_ => null));

    /// <summary>Keeps what stays with the player from another set of levels.</summary>
    public void Carry(OfflineScripts left, bool keepSettings = true) => (_last, _keepSettings) = (left._last, keepSettings);

    private bool _keepSettings = true;

    /// <summary>One tick of the scripts at the player's place; tiles the scripts changed are written to the level and reported.</summary>
    public OnlineWorld? Step(double x, double y, out bool retiled)
    {
        retiled = false;
        int at = (int)x / Board.Size * _rows + (int)y / Board.Size;
        bool made = _worlds.ContainsKey(at);
        if (At(x, y) is not { } world) return null;
        ushort[] tiles = _levels[at].Tiles;
        if (made) tiles.CopyTo(world.Tiles, 0);
        world.StepScripts();
        foreach (OnlineNpc npc in _worlds.Values.Where(other => other != world).SelectMany(other => other.Npcs.Values).Where(npc => npc.Host.TimedEverywhere).ToList()) npc.Host.Tick();
        world.Place();
        world.StepFlames();
        world.StepLeaps();
        world.StepBombs();
        world.StepShots();
        world.StepBaddies();
        world.StepItems();
        if (retiled = !tiles.AsSpan().SequenceEqual(world.Tiles)) world.Tiles.CopyTo(tiles, 0);
        return world;
    }

    private static OnlineWorld Peopled(OnlineWorld world, NwLevel level)
    {
        (world.Self.ShieldPower, world.Self.SwordPower, world.Self.Sword, world.Self.Status) = (1, 1, "sword1.png", world.Self.Status | 0x10);
        (world.Self.Arrows, world.Self.Bombs, world.Self.Glove, world.Self.MaxHearts, world.Self.HalfHearts) = (5, 10, 1, 3, 6);
        world.Populate(level.Baddies);
        world.GiveBuiltIn(7);
        world.GiveBuiltIn(8);
        return world;
    }

    /// <summary>The world of the level at the player's place, with the player put at that place within it.</summary>
    public OnlineWorld? At(double x, double y)
    {
        int column = (int)x / Board.Size, row = (int)y / Board.Size, at = column * _rows + row;
        if (x < 0 || y < 0 || row >= _rows || at >= _levels.Count) return null;
        bool made = _worlds.TryGetValue(at, out OnlineWorld? world);
        world ??= Peopled(_worlds[at] = new() { Corner = (column, row), ReadScript = _read, Sizes = Sizes, AnimationScript = AnimationScript }, _levels[at]);
        (world.Self.X, world.Self.Y) = (x - column * Board.Size, y - row * Board.Size);
        if (_last is not null && _last != world) world.Take(_last, _keepSettings);
        _last = world;
        if (!made) world.Enter(_levels[at]);
        world.Place();
        return world;
    }
}

public sealed partial class OnlineWorld
{
    /// <summary>The level as it looks now, its objects and bombs rewritten to redraw themselves (original 0x50EDA4).</summary>
    public NwLevel ViewLevel()
    {
        NwLevel level = new();
        Tiles.AsSpan(0, Math.Min(Tiles.Length, level.Tiles.Length)).CopyTo(level.Tiles);
        level.Links.AddRange(Links);
        level.Signs.AddRange(Signs.Select(sign => new NwSign((int)sign.X, (int)sign.Y, sign.Text)));
        foreach (OnlineNpc npc in Npcs.Values.Where(npc => !npc.Host.Hidden && !npc.Host.Npc.Destroyed))
        {
            (int X, int Y, int Width, int Height) part = npc.Host.Picture.Length > 0 ? npc.Host.Npc.Part : (npc.ClipX, npc.ClipY, npc.ClipWidth, npc.ClipHeight);
            SnapshotObject shown = SnapshotObjects.From(new SnapshotSource(true, npc.Host.Picture.Length > 0 ? npc.Host.Picture : npc.Image, npc.X, npc.Y, npc.Host.Npc.IsCharacter ? npc.Script : null, part, npc.Host.Npc.Layer, npc.Host.Npc.NotBlocking, npc.Host.Zoom, npc.Host.EffectMode, (npc.Host.Shade.Red, npc.Host.Shade.Green, npc.Host.Shade.Blue, npc.Host.Solidity), Array.Empty<SnapshotObject>()), Alpaxis.Forge.Engine.Script.ScriptNumber.Text);
            level.Npcs.Add(new NwNpc(shown.Image.Length > 0 ? shown.Image : "-", shown.X, shown.Y, (shown.Script ?? "").Replace('\u00A7', '\n')));
        }
        foreach (DroppedBomb bomb in Bombs)
        {
            SnapshotObject shown = SnapshotObjects.Bomb(new SnapshotBomb(bomb.X, bomb.Y, bomb.Power));
            level.Npcs.Add(new NwNpc(shown.Image, shown.X, shown.Y, shown.Script!.Replace('\u00A7', '\n')));
        }
        return level;
    }

    /// <summary>The character a script keeps on the object the level file put at the spot, and the way it faces.</summary>
    public (OnlinePlayer Figure, int Facing)? FigureAt(double x, double y) => Npcs.Values.FirstOrDefault(npc => npc.Placed == (x, y))?.Host is { Figure: { } figure } host ? (figure, host.Facing) : null;

    /// <summary>The animation that character has, or nothing for the standing one.</summary>
    public string AnimationAt(double x, double y) => Npcs.Values.FirstOrDefault(npc => npc.Placed == (x, y))?.Host.Figure?.Gani.Split(',', '[')[0].Trim() is { } name && name != "idle" ? name : "";

    /// <summary>The characters scripts show on objects the level file did not draw as one, with their places on the level.</summary>
    public IEnumerable<(OnlinePlayer Figure, double X, double Y, int Facing)> ExtraFigures(Func<double, double, bool> drawn) =>
        Npcs.Values.Where(npc => npc.Host.Figure is not null && !npc.Host.Hidden && !npc.Host.Npc.Destroyed && !(npc.Placed is { } at && drawn(at.X, at.Y))).Select(npc => (npc.Host.Figure!, npc.X, npc.Y, npc.Host.Facing));

    /// <summary>Counts the lines objects say down by one tick.</summary>
    public void FadeMessages()
    {
        foreach (OnlineNpc npc in Npcs.Values)
            if (npc.Host.MessageTicks > 0 && --npc.Host.MessageTicks == 0) npc.Host.Message = "";
    }

    /// <summary>Where the object the level file put at the spot is now, or nothing when a script hid or destroyed it.</summary>
    public (double X, double Y)? ShownAt(double x, double y) => Npcs.Values.FirstOrDefault(npc => npc.Placed == (x, y)) is not { } npc ? (x, y) : npc.Host.Hidden || npc.Host.Npc.Destroyed ? null : (npc.X, npc.Y);

    /// <summary>Takes over what stays with the player on moving between levels.</summary>
    public void Take(OnlineWorld left, bool keepSettings = true)
    {
        if (keepSettings)
        {
            foreach ((string standard, string name) in left.Replaced) Replaced[standard] = name;
            (HudParts, Disarmed, Self.Status) = (left.HudParts, left.Disarmed, left.Self.Status);
        }
        (CursorFile, Effect) = (left.CursorFile, left.Effect);
        _offline = true;
        (Self.Rupees, Self.Arrows, Self.Bombs, Self.Glove) = (left.Self.Rupees, left.Self.Arrows, left.Self.Bombs, left.Self.Glove);
        (Self.MaxHearts, Self.HalfHearts, Self.SwordPower, Self.ShieldPower) = (left.Self.MaxHearts, left.Self.HalfHearts, left.Self.SwordPower, left.Self.ShieldPower);
        (Self.CanSpin, Self.Male, Self.Sword, Self.Shield, LettersFile) = (left.Self.CanSpin, left.Self.Male, left.Self.Sword, left.Self.Shield, left.LettersFile);
        Weapons.Clear();
        Weapons.AddRange(left.Weapons);
        foreach (OnlineWeapon weapon in Weapons) Compile(weapon.Thing, bindOnly: true);
        SelectWeapon(left.SelectedWeapon);
    }

    private bool _offline;
    private readonly List<(string Image, string Script, double X, double Y)> _put = new();

    /// <summary>The level's column and row in the offline world.</summary>
    public (int Column, int Row) Corner { get; set; }

    /// <summary>Reads a script file objects are put with.</summary>
    public Func<string, string?> ReadScript { get; set; } = _ => null;

    /// <summary>Adds the objects scripts put since the last time.</summary>
    public void Place()
    {
        (string Image, string Script, double X, double Y)[] waiting = _put.ToArray();
        _put.Clear();
        foreach ((string image, string script, double x, double y) in waiting)
        {
            int id = Npcs.Count == 0 ? 1 : Npcs.Keys.Max() + 1;
            OnlineNpc npc = Npcs[id] = new() { Id = id, Placed = (double.NaN, double.NaN), Image = image == "-" ? "" : image, X = x, Y = y, Script = script.Replace("\r", "").Replace('\n', '\u00A7') };
            Compile(npc, true);
        }
    }

    /// <summary>Gives the built in weapon of an item number, with the script the original carries for it (original 0x537E5C).</summary>
    public void GiveBuiltIn(int item, bool tell = false)
    {
        string bow(string picture, string shot) => $"if (weaponfired && playerdarts>0) {{  freezeplayer 0.3;  setani shoot,{picture};  timeout = 0.25; }}\u00A7if (timeout) {{  shoot{shot} playerdir;  playerdarts--;}}";
        string bomb(int kind) => $"if (weaponfired && playerbombs>0) {{  if (playerdir=0) putbomb {kind},playerx+0.5,playery-1;  if (playerdir=1) putbomb {kind},playerx-1.5,playery+1;  if (playerdir=2) putbomb {kind},playerx+0.5,playery+2.5;  if (playerdir=3) putbomb {kind},playerx+2.5,playery+1;  playerbombs--;}}";
        (string Name, string Image, string Script)? built = item switch
        {
            7 => ("Bow", "wbowi1.png", bow("wbow1.png", "arrow")),
            8 => ("Bomb", "wbomb1.png", bomb(1)),
            12 => ("Superbomb", "wbomb2.png", bomb(2)),
            20 => ("Fireball", "wbowi2.png", bow("wbow2.png", "fireball")),
            21 => ("Fireblast", "wbowi3.png", bow("", "fireblast")),
            22 => ("Nukeshot", "wbowi4.png", bow("wbow4.png", "nuke")),
            23 => ("Joltbomb", "wbomb3.png", bomb(3)),
            _ => null,
        };
        if (built is not { } weapon || Weapons.Exists(known => known.Name == weapon.Name)) return;
        Arm(weapon.Name, new OnlineNpc { Image = weapon.Image, Script = weapon.Script });
        if (tell && !_offline) FlagReports.Enqueue((0x21, new string(new[] { ' ', (char)(32 + item) })));
    }

    private void Arm(string name, OnlineNpc giver)
    {
        if (name.Length == 0 || Weapons.Exists(known => known.Name == name)) return;
        OnlineWeapon weapon = new() { Name = name, Image = giver.Image, Thing = new() { Image = giver.Image, Script = giver.Script } };
        Weapons.Add(weapon);
        Compile(weapon.Thing);
        SelectWeapon(Weapons.Count - 1);
    }

    /// <summary>Fills an offline world with a level's tiles, signs and objects and runs their scripts' entry.</summary>
    public void Enter(NwLevel level)
    {
        level.Tiles.AsSpan(0, Math.Min(level.Tiles.Length, Tiles.Length)).CopyTo(Tiles);
        HasBoard = true;
        _offline = true;
        Signs.AddRange(level.Signs.Select(sign => new ServerSign(sign.X, sign.Y, sign.Text)));
        foreach ((NwNpc placed, int at) in level.Npcs.Select((npc, at) => (npc, at)))
        {
            OnlineNpc npc = Npcs[at + 1] = new() { Id = at + 1, Placed = (placed.X, placed.Y), Image = placed.Image == "-" ? "" : placed.Image, X = placed.X, Y = placed.Y, Script = placed.Script.Replace("\r", "").Replace('\n', '\u00A7') };
            Compile(npc, true);
        }
    }
}
