using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;

namespace Alpaxis.Forge.Engine.Script;

/// <summary>The player abilities scripts switch on and off.</summary>
[System.Flags]
public enum PlayerAbilities
{
    None = 0, Map = 1, Pause = 2, SelectWeapons = 4,
}

/// <summary>What scripts ask of the running game.</summary>
public interface IScriptGame
{
    void SetWeapons(bool enabled);
    void StopMusic();
    void UpdateTerrain();
    void TakeHorse(int horse, bool announce);
    void Shoot(int projectile);
    void Play(bool looped, bool second);
    void Show(int kind, bool second);
    void DetachPlayer();
    void StopPlayerKilling();
    bool DefaultMovementLocked();
    bool OnlineMovementLocked();
    void SetDefaultMovement(bool enabled);
    void SetMusicVolume(double left, double right);
    void SetCursor(int cursor);
    void RedrawNpc();
}

/// <summary>Script commands that act on the NPC, the player or the game.</summary>
public static class ScriptActions
{
    private const int ImageKind = 0, TextKind = 2, PolygonKind = 3, AnimationKind = 4;
    private const int Arrow = 0, Fireball = 1, Fireblast = 2, Nuke = 3;

    /// <summary>timereverywhere (original 0x4F0368).</summary>
    public static void TimerEverywhere(ScriptNpc npc) => npc.TimerEverywhere = true;

    /// <summary>timershow (original 0x4F0E34).</summary>
    public static void TimerShow(ScriptNpc npc) => npc.TimerShown = true;

    /// <summary>drawunderplayer (original 0x4F0CEC).</summary>
    public static void DrawUnderPlayer(ScriptNpc npc) => npc.Layer = -1;

    /// <summary>drawoverplayer (original 0x4F0E04).</summary>
    public static void DrawOverPlayer(ScriptNpc npc) => npc.Layer = 1;

    /// <summary>drawaslight (original 0x4F1044).</summary>
    public static void DrawAsLight(ScriptNpc npc) => npc.Layer = 9;

    /// <summary>canbecarried and cannotbecarried (original 0x4F12B8, 0x4F12C8).</summary>
    public static void CanBeCarried(ScriptNpc npc, bool can) => npc.CanBeCarried = can;

    /// <summary>canbepushed and cannotbepushed (original 0x4F12D8, 0x4F12E8).</summary>
    public static void CanBePushed(ScriptNpc npc, bool can) => npc.CanBePushed = can;

    /// <summary>canbepulled and cannotbepulled (original 0x4F12F8, 0x4F1308).</summary>
    public static void CanBePulled(ScriptNpc npc, bool can) => npc.CanBePulled = can;

    /// <summary>enablemap, enablepause and enableselectweapons (original 0x4F1090, 0x4F106C, 0x4F0C50).</summary>
    public static void Enable(ref PlayerAbilities abilities, PlayerAbilities ability) => abilities |= ability;

    /// <summary>disablemap, disablepause and disableselectweapons; each also clears the upper half of the word (original 0x4F107C, 0x4F1058, 0x4F0C60).</summary>
    public static void Disable(ref PlayerAbilities abilities, PlayerAbilities ability) => abilities &= (PlayerAbilities)0xFFFF & ~ability;

    /// <summary>enableweapons and disableweapons (original 0x4F0E14, 0x4F0E24).</summary>
    public static void Weapons(IScriptGame game, bool enabled) => game.SetWeapons(enabled);

    /// <summary>stopmidi (original 0x4F0CE4).</summary>
    public static void StopMidi(IScriptGame game) => game.StopMusic();

    /// <summary>updateterrain (original 0x4F0C74).</summary>
    public static void UpdateTerrain(IScriptGame game) => game.UpdateTerrain();

    /// <summary>takeplayerhorse (original 0x4F0670).</summary>
    public static void TakePlayerHorse(IScriptGame game) => game.TakeHorse(-1, true);

    /// <summary>detachplayer, which only acts on an attached player (original 0x4F0C34).</summary>
    public static void DetachPlayer(IScriptGame game, bool attached) { if (attached) game.DetachPlayer(); }

    /// <summary>noplayerkilling, which only acts while there are other characters (original 0x4F0CFC).</summary>
    public static void NoPlayerKilling(IScriptGame game, bool hasOthers) { if (hasOthers) game.StopPlayerKilling(); }

    /// <summary>enabledefmovement and disabledefmovement, ignored while either lock holds (original 0x4F0A20, 0x4F0A50).</summary>
    public static void DefaultMovement(IScriptGame game, bool enabled)
    {
        if (!game.DefaultMovementLocked() && !game.OnlineMovementLocked()) game.SetDefaultMovement(enabled);
    }

    /// <summary>setmusicvolume (original 0x4F0A80).</summary>
    public static void SetMusicVolume(IScriptGame game, double left, double right) => game.SetMusicVolume(left, right);

    /// <summary>showstats takes a set of eleven bits and ignores anything else (original 0x4EFEEC).</summary>
    public static void ShowStats(double value, ref int shown)
    {
        int stats = ScriptMath.Round(value);
        if (stats >= 0 && stats <= 0x7FF) shown = stats;
    }

    /// <summary>setcursor selects one of the hundred script cursors (original 0x4EF1F4).</summary>
    public static void SetCursor(IScriptGame game, double value)
    {
        int cursor = ScriptMath.Round(value);
        if (cursor >= 0 && cursor < 100) game.SetCursor(-cursor);
    }

    /// <summary>setzoomeffect (original 0x4EF828).</summary>
    public static void SetZoomEffect(IScriptGame game, ScriptNpc npc, double zoom)
    {
        npc.Zoom = zoom;
        game.RedrawNpc();
    }

    /// <summary>shootarrow (original 0x4EE3A8).</summary>
    public static void ShootArrow(IScriptGame game) => game.Shoot(Arrow);

    /// <summary>shootfireball (original 0x4EE3B0).</summary>
    public static void ShootFireball(IScriptGame game) => game.Shoot(Fireball);

    /// <summary>shootfireblast (original 0x4EE3BC).</summary>
    public static void ShootFireblast(IScriptGame game) => game.Shoot(Fireblast);

    /// <summary>shootnuke (original 0x4EE3C8).</summary>
    public static void ShootNuke(IScriptGame game) => game.Shoot(Nuke);

    /// <summary>play (original 0x4EDCDC).</summary>
    public static void Play(IScriptGame game) => game.Play(false, false);

    /// <summary>play2 (original 0x4EDCE8).</summary>
    public static void Play2(IScriptGame game) => game.Play(false, true);

    /// <summary>playlooped (original 0x4EDCF4).</summary>
    public static void PlayLooped(IScriptGame game) => game.Play(true, false);

    /// <summary>showimg and showimg2 (original 0x4EB270, 0x4EB27C).</summary>
    public static void ShowImage(IScriptGame game, bool second) => game.Show(ImageKind, second);

    /// <summary>showani and showani2 (original 0x4EB288, 0x4EB298).</summary>
    public static void ShowAnimation(IScriptGame game, bool second) => game.Show(AnimationKind, second);

    /// <summary>showpoly and showpoly2 (original 0x4EB2A8, 0x4EB2B8).</summary>
    public static void ShowPolygon(IScriptGame game, bool second) => game.Show(PolygonKind, second);

    /// <summary>showtext and showtext2 (original 0x4EB2C8, 0x4EB2D8).</summary>
    public static void ShowText(IScriptGame game, bool second) => game.Show(TextKind, second);
}

/// <summary>The level a script asked the player to move to.</summary>
public sealed class ScriptWarp
{
    public string Level = "";
    public double X, Y;
    public bool Pending;
}

/// <summary>An image set a character wears, as scripts compare and replace it.</summary>
public interface IScriptImage
{
    string Name { get; }
    bool Changed { set; }
    void Load(string name);
}

/// <summary>The connection of a character to the animation it plays.</summary>
public interface IScriptAnimated
{
    bool Attached { get; }
    bool AttachedQuietly { get; }
    bool HasAnimationListener { get; }
    bool HasAnimationView { get; }
    void SetAnimation(string name, string parameters);
    void Announce(string separator);
    void RefreshAnimationView();
    void ClearOwnerAnimation();
}

/// <summary>What commands that change appearance, names and levels ask of the running game.</summary>
public interface IScriptAppearance
{
    double PlayerX { get; }
    double PlayerY { get; }
    void SetPlayerDirection(int direction);
    void SetSwordPower(int power);
    void SetShieldPower(int power);
    void SetSwordImage(string name);
    void SetShieldImage(string name);
    void SetHeadImage(string name);
    void SetPlayerBody(string name, bool announce);
    bool KingdomsMode();
    bool NewWorldMode();
    void SaveLog(string line);
    void ServerWarp(string target);
    void SetVisible(bool visible);
    string ImageName();
    void LoadImage(string name);
    void SetString(string name, string value, bool announce);
    string FileKey(string path);
    string ResolveFile(string name);
    void StopSound(string path);
    void LoadCursor(int slot, string path);
    void SetCursor(int cursor);
    void ReplaceAnimation(int standard, string replacement);
}

/// <summary>Script commands that change how characters look, what they say and where the player is.</summary>
public static class ScriptAppearance
{
    private const int Directions = 4, SaveLogRight = 0x8000, ScriptCursor = 1, StandardAnimations = 31, CharacterAnnouncement = 12;

    /// <summary>setlevel keeps the player's position; a server that refuses warps stops it before the name is read (original 0x4EDFC8).</summary>
    public static void SetLevel(IScriptAppearance world, ScriptWarp warp, bool serverRefuses, Func<string> level)
    {
        if (serverRefuses) return;
        warp.Level = level();
        (warp.X, warp.Y, warp.Pending) = (world.PlayerX, world.PlayerY, true);
    }

    /// <summary>setlevel2 (original 0x4EE064).</summary>
    public static void SetLevel2(ScriptWarp warp, bool serverRefuses, Func<string> level, Func<double> x, Func<double> y)
    {
        if (serverRefuses) return;
        warp.Level = level();
        warp.X = x();
        warp.Y = y();
        warp.Pending = true;
    }

    /// <summary>setplayerdir folds any number onto the four directions, negative ones counting backwards (original 0x4EE0F8).</summary>
    public static void SetPlayerDirection(IScriptAppearance world, double value)
    {
        int direction = ScriptMath.Round(value);
        if (direction < 0) direction = Directions - unchecked(-direction) % Directions;
        if (direction >= Directions) direction %= Directions;
        world.SetPlayerDirection(direction);
    }

    /// <summary>message (original 0x4F00A4).</summary>
    public static void Message(ScriptNpc npc, string text) => (npc.Message, npc.Held) = (text, false);

    /// <summary>setsword sets the power before the image name is read (original 0x4F0108).</summary>
    public static void SetSword(IScriptAppearance world, Func<string> image, double power)
    {
        world.SetSwordPower(ScriptMath.Round(power));
        world.SetSwordImage(image());
    }

    /// <summary>setshield sets the power before the image name is read (original 0x4F017C).</summary>
    public static void SetShield(IScriptAppearance world, Func<string> image, double power)
    {
        world.SetShieldPower(ScriptMath.Round(power));
        world.SetShieldImage(image());
    }

    /// <summary>sethead (original 0x4F0D18).</summary>
    public static void SetHead(IScriptAppearance world, string image) => world.SetHeadImage(image);

    /// <summary>setbow, ignored in the kingdoms and new world modes (original 0x4F01F0).</summary>
    public static void SetBow(IScriptAppearance world, ScriptNpc npc, Func<string> image)
    {
        if (!world.KingdomsMode() && !world.NewWorldMode()) npc.BowImage = image();
    }

    /// <summary>setgender and setchargender: male only for that word, ignoring case and surrounding blanks (original 0x4F0900, 0x4F0990).</summary>
    public static bool IsMale(string gender) => ScriptText.Lower(ScriptText.Trim(gender)) == "male";

    /// <summary>savelog needs the player's log right (original 0x4F05C0).</summary>
    public static void SaveLog(IScriptAppearance world, int rights, Func<string> line)
    {
        if ((rights & SaveLogRight) != 0) world.SaveLog(line());
    }

    /// <summary>serverwarp, which needs a server and a name (original 0x4F0378).</summary>
    public static void ServerWarp(IScriptAppearance world, bool connected, string target)
    {
        string trimmed = ScriptText.Trim(target);
        if (connected && trimmed.Length > 0) world.ServerWarp(trimmed);
    }

    /// <summary>show (original 0x4F03F4).</summary>
    public static void Show(IScriptAppearance world, ScriptNpc npc)
    {
        world.SetVisible(true);
        (npc.HiddenForAll, npc.LocalVisibility) = (true, false);
        world.LoadImage(world.ImageName());
    }

    /// <summary>showlocal (original 0x4F0470).</summary>
    public static void ShowLocal(IScriptAppearance world, ScriptNpc npc)
    {
        world.SetVisible(true);
        npc.LocalVisibility = true;
        world.LoadImage(world.ImageName());
    }

    /// <summary>setstring; a script running for another owner may only write names under this (original 0x4F080C).</summary>
    public static void SetString(IScriptAppearance world, bool onlyOwnNames, string name, Func<string> value)
    {
        if (!onlyOwnNames || name.StartsWith("this.", StringComparison.Ordinal)) world.SetString(name, value(), true);
    }

    /// <summary>setplayerprop and setcharprop write through the message code's writer when it has one (original 0x4F0734, 0x4F07A0).</summary>
    public static void SetProperty(Action<bool, string>? write, bool player, Func<string> value) => write?.Invoke(player, value());

    /// <summary>setletters reloads the letter images when the file differs (original 0x4EFB50).</summary>
    public static void SetLetters(IScriptAppearance world, IScriptImage letters, string name)
    {
        if (world.FileKey(name) == world.FileKey(letters.Name)) return;
        letters.Changed = true;
        letters.Load(name);
    }

    /// <summary>setbody replaces the body when a different file is named (original 0x4EFCA8).</summary>
    public static void SetBody(IScriptAppearance world, IScriptImage body, string name)
    {
        if (name.Length > 0 && world.FileKey(name) != world.FileKey(body.Name)) world.SetPlayerBody(name, true);
    }

    /// <summary>setani; the parameters are read before the name (original 0x4EF8A0).</summary>
    public static void SetAnimation(IScriptAnimated player, string name, string parameters)
    {
        player.SetAnimation(name, parameters);
        if (player.Attached && !player.AttachedQuietly && player.HasAnimationListener) player.Announce("* ");
    }

    /// <summary>setcharani; the parameters are read before the name (original 0x4EF960).</summary>
    public static void SetCharacterAnimation(IScriptAnimated npc, string name, string parameters)
    {
        npc.SetAnimation(name, parameters);
        if (npc.Attached && !npc.AttachedQuietly && npc.HasAnimationListener) npc.Announce(", ");
        if (!npc.Attached || !npc.HasAnimationView) return;
        npc.RefreshAnimationView();
        npc.ClearOwnerAnimation();
    }

    /// <summary>replaceani replaces the first standard animation of exactly that name (original 0x4EF5FC).</summary>
    public static void ReplaceAnimation(IScriptAppearance world, IReadOnlyList<string> standard, string name, Func<string> replacement)
    {
        for (int index = 0; index < StandardAnimations; index++)
            if (standard[index] == name)
            {
                world.ReplaceAnimation(index, ScriptText.Trim(replacement()));
                return;
            }
    }

    /// <summary>stopsound (original 0x4F08A0).</summary>
    public static void StopSound(IScriptAppearance world, string name) => world.StopSound(world.ResolveFile(name));

    /// <summary>setcursor2 loads a cursor file and selects it (original 0x4EF228).</summary>
    public static void SetCursor2(IScriptAppearance world, string name)
    {
        string path = world.ResolveFile(name);
        if (path.Length == 0) return;
        world.LoadCursor(ScriptCursor, path);
        world.SetCursor(ScriptCursor);
    }
}

/// <summary>Script commands that split text into tokens and call into NPCs and weapons.</summary>
public static class ScriptCalls
{
    private const string Delimiters = " ,";

    /// <summary>tokenize: the tokens are replaced by those of the trimmed text (original 0x4EF68C).</summary>
    public static void Tokenize(Action clear, Action<string, string> split, string text)
    {
        clear();
        split(ScriptScenes.Trim(text), Delimiters);
    }

    /// <summary>tokenize2, with further delimiters of the script's own (original 0x4EF710).</summary>
    public static void TokenizeWith(Action clear, Action<string, string> split, string delimiters, string text)
    {
        clear();
        split(ScriptScenes.Trim(text), Delimiters + ScriptScenes.Trim(delimiters));
    }

    /// <summary>callnpc and callweapon: the text names the event and, after a comma, its parameter (original 0x4ECB38, 0x4ECA24).</summary>
    public static void Call<T>(double index, Func<int, T?> find, Func<string> text, Action<T, string, string> call) where T : class
    {
        if (find(ScriptMath.Round(index)) is not { } target) return;
        string name = text(), parameter = "";
        int comma = name.IndexOf(',');
        if (comma >= 0)
        {
            parameter = name[(comma + 1)..];
            name = name[..comma];
        }
        call(target, name, parameter);
    }
}

/// <summary>A variable of an NPC's script, found by name: a number, or an array of numbers (original 0x5530E4 makes one empty).</summary>
public sealed class ScriptCell
{
    /// <summary>Makes an empty variable of the name.</summary>
    public ScriptCell(string name) => Name = name;

    /// <summary>The name it is found by.</summary>
    public string Name { get; }

    /// <summary>Whether it holds an array.</summary>
    public bool IsArray { get; set; }

    /// <summary>Its number when it is not an array.</summary>
    public double Number { get; set; }

    /// <summary>Its numbers when it is an array.</summary>
    public List<double> Elements { get; } = new();

    /// <summary>The place of the first number of an array that lies within a ten-thousandth of the value, or minus one; the entries of a list of expressions are searched the same way by their values (original 0x55DA5C).</summary>
    public static int IndexOf(IEnumerable<double> values, double wanted)
    {
        int at = 0;
        foreach (double value in values)
        {
            if (System.Math.Abs(wanted - value) < 0.0001) return at;
            at++;
        }
        return -1;
    }

    /// <summary>The place of the first element within a ten-thousandth of the value (original 0x55DA5C).</summary>
    public int IndexOf(double wanted) => IndexOf(Elements, wanted);
}

/// <summary>The state of the NPC whose script is running.</summary>
public sealed partial class ScriptNpc
{
    public int Layer;
    public bool NotBlocking, LocalChange, NotBlockingForAll;
    public bool TimerEverywhere, TimerShown, CanBeCarried, CanBePushed, CanBePulled;
    public double Zoom;
    public (int X, int Y, int Width, int Height) Part;
    public int EffectMode;
    public bool IsWeapon, HiddenForAll, LocalVisibility;
    public string Message = "", BowImage = "";
    public bool Held;
    public bool IsCharacter, Destroyed;
    public (double Red, double Green, double Blue, double Alpha) ColorEffect;
    public int ShapeType, ShapeWidth, ShapeHeight, SleepTicks, ResumePosition;
}

/// <summary>Script commands that only write state.</summary>
public static class ScriptCommands
{
    /// <summary>setskincolor, setcoatcolor, setsleevecolor, setshoecolor and setbeltcolor (original 0x4F1318, 0x4F1338, 0x4F1358, 0x4F1378, 0x4F1398).</summary>
    public static void SetColor(double value, out int color) => color = ScriptMath.Round(value);

    /// <summary>dontblocklocal (original 0x4F0714).</summary>
    public static void DontBlockLocal(ScriptNpc npc) => (npc.NotBlocking, npc.LocalChange) = (true, true);

    /// <summary>dontblock (original 0x4F06E8).</summary>
    public static void DontBlock(ScriptNpc npc) => (npc.NotBlocking, npc.NotBlockingForAll, npc.LocalChange) = (true, true, false);

    /// <summary>blockagainlocal (original 0x4F06BC).</summary>
    public static void BlockAgainLocal(ScriptNpc npc) => (npc.Layer, npc.NotBlocking, npc.LocalChange) = (0, false, true);

    /// <summary>blockagain (original 0x4F0684).</summary>
    public static void BlockAgain(ScriptNpc npc) => (npc.Layer, npc.NotBlocking, npc.NotBlockingForAll, npc.LocalChange) = (0, false, false, false);
}

/// <summary>The player as scripts that move the camera or gather followers see it.</summary>
public sealed class ScriptPlayer
{
    public double FocusX, FocusY;
    public List<ScriptNpc> Followers { get; } = new();
}

/// <summary>What visibility, flag and effect commands ask of the running game.</summary>
public interface IScriptWorld
{
    void SetVisible(bool visible);
    void RedrawNpc();
    void VisibilityChanged();
    void SetFlag(string flag);
    void UnsetFlag(string flag);
    void RemoveTileDefinitions(string prefix);
    double PlayerX { get; set; }
    double PlayerY { get; set; }
}

/// <summary>Script commands for visibility, flags, followers and screen effects.</summary>
public static class ScriptEffects
{
    private const double NoFocus = -1001;
    private const int EffectModes = 3;

    /// <summary>set (original 0x4F0D6C).</summary>
    public static void Set(IScriptWorld world, string flag) => world.SetFlag(flag);

    /// <summary>unset (original 0x4F0DB8).</summary>
    public static void Unset(IScriptWorld world, string flag) => world.UnsetFlag(flag);

    /// <summary>removetiledefs (original 0x4F0BE8).</summary>
    public static void RemoveTileDefinitions(IScriptWorld world, string prefix) => world.RemoveTileDefinitions(prefix);

    /// <summary>setshootparams (original 0x4F0620).</summary>
    public static void SetShootParameters(string text, out string parameters) => parameters = text;

    /// <summary>seteffect (original 0x4EEE1C).</summary>
    public static void SetEffect(double red, double green, double blue, double alpha, out (double Red, double Green, double Blue, double Alpha) effect) => effect = (red, green, blue, alpha);

    /// <summary>seteffectmode; anything but the three modes selects the first (original 0x4EF850).</summary>
    public static void SetEffectMode(IScriptWorld world, ScriptNpc npc, double value)
    {
        int mode = ScriptMath.Round(value);
        npc.EffectMode = (uint)mode < EffectModes ? mode : 0;
        world.RedrawNpc();
    }

    /// <summary>hide (original 0x4F0538).</summary>
    public static void Hide(IScriptWorld world, ScriptNpc npc) => Conceal(world, npc, false);

    /// <summary>hidelocal (original 0x4F0578).</summary>
    public static void HideLocal(IScriptWorld world, ScriptNpc npc) => Conceal(world, npc, true);

    private static void Conceal(IScriptWorld world, ScriptNpc npc, bool local)
    {
        if (npc.IsWeapon) return;
        world.SetVisible(false);
        if (!local) npc.HiddenForAll = false;
        npc.LocalVisibility = local;
        world.RedrawNpc();
        world.VisibilityChanged();
    }

    /// <summary>followplayer: the NPC stops blocking and joins the player's followers once, unless the server decides (original 0x4EE660).</summary>
    public static void FollowPlayer(ScriptPlayer player, ScriptNpc npc, bool serverControlled)
    {
        if (serverControlled || player.Followers.Contains(npc)) return;
        ScriptCommands.DontBlock(npc);
        player.Followers.Add(npc);
    }

    /// <summary>resetfocus clears the camera focus and places the player where it already is (original 0x4EFC4C).</summary>
    public static void ResetFocus(IScriptWorld world, ScriptPlayer player)
    {
        player.FocusX = player.FocusY = NoFocus;
        world.PlayerX = world.PlayerX;
        world.PlayerY = world.PlayerY;
    }
}

/// <summary>An NPC that can ride: whether it is shown as a character and the horse it rides.</summary>
public sealed class ScriptRider
{
    public bool IsCharacter;
    public ScriptThing? Horse;
}

/// <summary>What taking a horse asks of the game.</summary>
public interface IHorseWorld
{
    void HorseTakenOnServer(ScriptThing horse);
    void StartRiding(ScriptRider rider);
}

/// <summary>Who a hit lands on.</summary>
public enum HitTargetKind { Other, LocalPlayer, Computer, RemotePlayer }

/// <summary>What hitplayer asks of the game.</summary>
public interface IHitWorld
{
    double PositionX(object target);
    double PositionY(object target);
    void HurtLocal(object target, double power, double fromX, double fromY);
    void HitComputer(object target, double power, double x, double y);
    bool CanBeHit(object target);
    bool SourceInLevel();
    void HitOnServer(object target, bool fromSource, int power, double x, double y);
}

/// <summary>The script commands by which an NPC takes a horse and hits a player.</summary>
public static class ScriptEncounters
{
    private const double HalfHearts = 2.0, BodyCentreX = 1.5, BodyCentreY = 2.0;

    /// <summary>takehorse: a character NPC takes one of the level's horses, outside the kingdoms and new world modes (original 0x4ED9FC).</summary>
    public static void TakeHorse(IHorseWorld world, Func<bool> kingdoms, Func<bool> newWorld, bool inLevel, ScriptRider rider, IList<ScriptThing> horses, Func<double> index, bool server)
    {
        if (kingdoms() || newWorld() || !inLevel || !rider.IsCharacter) return;
        int at = ScriptMath.Round(index());
        if (at < 0 || at >= horses.Count) return;
        rider.Horse = horses[at];
        if (server) world.HorseTakenOnServer(rider.Horse);
        horses.RemoveAt(at);
        world.StartRiding(rider);
    }

    /// <summary>hitplayer: the local player is knocked back from the point, a computer player and a remote player are told of the hit (original 0x4EB978).</summary>
    public static void HitPlayer(IHitWorld world, bool inLevel, Func<double> index, Func<double> x, Func<double> y, Func<double> power, Func<int, (object? Target, HitTargetKind Kind)> find, IReadOnlyList<object> computers)
    {
        if (!inLevel) return;
        int number = ScriptMath.Round(index());
        double fromX = x(), fromY = y();
        var (target, kind) = find(number);
        if (target is null) return;
        if (kind == HitTargetKind.LocalPlayer)
        {
            double hearts = ScriptMath.Round(power()) / HalfHearts;
            double awayX = world.PositionX(target) + BodyCentreX - fromX;
            world.HurtLocal(target, hearts, awayX, world.PositionY(target) + BodyCentreY - fromY);
        }
        else if (kind == HitTargetKind.Computer)
        {
            foreach (object computer in computers)
                if (ReferenceEquals(computer, target))
                {
                    world.HitComputer(computer, power(), fromX, fromY);
                    return;
                }
        }
        else if (kind == HitTargetKind.RemotePlayer && world.CanBeHit(target))
        {
            bool fromSource = world.SourceInLevel();
            int amount = ScriptMath.Round(power());
            world.HitOnServer(target, fromSource, amount, fromX, fromY);
        }
    }
}

/// <summary>The evaluators and assignments the script language itself defines: arithmetic, logic, comparisons, ranges, sets, variables and flags.</summary>
public static class ScriptEvaluators
{
    private const double Closeness = 0.0001;

    /// <summary>Gives each operation of the language the code that computes it (originals 0x4F13B8 to 0x4F1BC8) and each variable operation the code that assigns to it (original 0x4F72BC); operations of the game are given by their original evaluator address in the extra table.</summary>
    public static void Install(IEnumerable<ScriptOperation> operations, ScriptScope scope, IReadOnlyDictionary<int, Func<ScriptNode, double>>? extra = null)
    {
        foreach (ScriptOperation operation in operations)
        {
            if (Language(operation.Name, scope) is { } evaluate) operation.Evaluate = evaluate;
            else if (operation.Evaluator != 0 && extra is not null && extra.TryGetValue(operation.Evaluator, out Func<ScriptNode, double>? game)) operation.Evaluate = game;
            if (operation.Name is "this var" or "level var") operation.Assign = (target, value) => AssignVariable(scope, scope.Find(target, true), target.Parts[0], value);
        }
    }

    private static double Of(ScriptNode node, int part) => ScriptValues.Value(node.Parts[part]);

    private static Func<ScriptNode, double>? Language(string name, ScriptScope scope) => name switch
    {
        "add" => node => ScriptMath.Add(Of(node, 0), Of(node, 1)),
        "subtract" => node => ScriptMath.Subtract(Of(node, 0), Of(node, 1)),
        "multiply" => node => ScriptMath.Multiply(Of(node, 0), Of(node, 1)),
        "divide" => node => ScriptMath.Divide(Of(node, 0), Of(node, 1)),
        "mod" => node => ScriptMath.Modulo(Of(node, 0), Of(node, 1)),
        "power" => node => ScriptMath.Power(Of(node, 0), Of(node, 1)),
        "bool not" => node => ScriptMath.Not(Of(node, 0)),
        "bool or" => node => ScriptMath.Or(Of(node, 0), Of(node, 1)),
        "bool and" => node => ScriptMath.And(Of(node, 0), Of(node, 1)),
        "query" => node => ScriptMath.Choose(node.Parts[0] is null ? null : () => Of(node, 0), () => Of(node, 1), () => Of(node, 2)),
        "==" or "=" => node => Equal(scope, node.Parts[0], node.Parts[1]) ? 1 : 0,
        "!=" or "<>" => node => Equal(scope, node.Parts[0], node.Parts[1]) ? 0 : 1,
        "<=" or "=<" => node => Of(node, 0) - Of(node, 1) < Closeness ? 1 : 0,
        ">=" or "=>" => node => Of(node, 0) - Of(node, 1) > -Closeness ? 1 : 0,
        "<" => node => Of(node, 0) - Of(node, 1) < -Closeness ? 1 : 0,
        ">" => node => Of(node, 0) - Of(node, 1) > Closeness ? 1 : 0,
        "in range0" => node => Within(node, 0),
        "in range1" => node => Within(node, 1),
        "in range2" => node => Within(node, 2),
        "in range3" => node => Within(node, 3),
        "in array" => node => IsIn(scope, node),
        "this var" or "level var" => node => Element(scope.Find(node, false), node.Parts[0]),
        "isthisflagset" => node => ScriptQueries.IsThisFlagSet(() => scope.ThisFlag(node.Argument)),
        "isplayerflagset" => node => ScriptQueries.IsPlayerFlagSet(() => scope.PlayerFlag(node.Argument) ? 0 : -1, () => false),
        _ => null,
    };

    private static double Within(ScriptNode node, int kind) => ScriptValues.IsWithin(Elements(node.Parts[0]!), Of(node, 1), Of(node, 2), (value, low, high) => Intervals.Holds(kind, value, low, high));

    private static IReadOnlyList<Func<double>> Elements(ScriptNode node) => node.IsList && node.Items is { } items ? items.Select(item => (Func<double>)(() => ScriptValues.Value(item))).ToList() : new List<Func<double>> { () => ScriptValues.Value(node) };

    private static double IsIn(ScriptScope scope, ScriptNode node)
    {
        ScriptNode set = node.Parts[1]!;
        if (set.Operation?.Name == "getflagkeys") ScriptValues.Value(set);
        IReadOnlyList<double> members = scope.Find(set, false) is { IsArray: true } array ? array.Elements : set.Items is { } items ? items.Select(ScriptValues.Value).ToList() : new[] { ScriptValues.Value(set) };
        return ScriptValues.IsIn(Elements(node.Parts[0]!), value => members.ToList().FindIndex(member => Math.Abs(member - value) < Closeness));
    }

    /// <summary>A variable's number, or the element an index node names when the variable is an array; nothing found is zero (original 0x4F14F0).</summary>
    public static double Element(ScriptCell? cell, ScriptNode? index) => cell is null ? 0 : ScriptValues.Element(new ScriptVariable(cell.IsArray, cell.Number, cell.Elements), index is null ? null : () => ScriptValues.Value(index));

    /// <summary>Whether two nodes are equal: arrays and lists of the same length element by element, anything else by number, all within a ten thousandth (original 0x55D894).</summary>
    public static bool Equal(ScriptScope scope, ScriptNode? left, ScriptNode? right)
    {
        if (left is null || right is null) return Math.Abs(ScriptValues.Value(left) - ScriptValues.Value(right)) < Closeness;
        IReadOnlyList<double>? one = Members(scope, left), other = Members(scope, right);
        if (one is null || other is null) return Math.Abs(ScriptValues.Value(left) - ScriptValues.Value(right)) < Closeness;
        return one.Count == other.Count && one.Zip(other).All(pair => Math.Abs(pair.First - pair.Second) < Closeness);
    }

    private static IReadOnlyList<double>? Members(ScriptScope scope, ScriptNode node)
    {
        if (node.Parts[0] is null && scope.Find(node, false) is { IsArray: true } array) return array.Elements;
        return node.Items is { } items && node.IsList ? items.Select(ScriptValues.Value).ToList() : null;
    }

    /// <summary>Assigns a value to a variable: a list or an array copies all its elements, a number goes to the index's element of an array or else the variable's number (original 0x55C1A8).</summary>
    public static void AssignVariable(ScriptScope scope, ScriptCell? cell, ScriptNode? index, ScriptNode? value)
    {
        if (cell is null) return;
        if (value?.Operation?.Name == "getflagkeys") ScriptValues.Value(value);
        IReadOnlyList<double>? copy = value is null ? null : Members(scope, value);
        if (copy is not null)
        {
            double[] numbers = copy.ToArray();
            cell.IsArray = true;
            cell.Elements.Clear();
            cell.Elements.AddRange(numbers);
            return;
        }
        double number = ScriptValues.Value(value);
        if (cell.IsArray && index is not null)
        {
            int at = ScriptMath.Round(ScriptValues.Value(index));
            if (at >= 0 && at < cell.Elements.Count) cell.Elements[at] = number;
            return;
        }
        cell.Number = number;
    }
}

/// <summary>Where a loop or branch block of the script ends and restarts.</summary>
public sealed record ScriptBlock(int End, int Restart);

/// <summary>The script interpreter's position and call stack.</summary>
public sealed class ScriptFlow
{
    private const int StackLimit = 10000;

    public int Position;
    public bool Stopped;
    public List<int> Returns { get; } = new();

    /// <summary>callfunction: jumps to a function, unless the target is negative or the stack is full (original 0x4F0F70).</summary>
    public void CallFunction(int target)
    {
        if (target < 0 || Returns.Count >= StackLimit) return;
        Returns.Add(Position);
        Position = target;
    }

    /// <summary>jump: continues at the command's target (original 0x4F1038).</summary>
    public void Jump(int target) => Position = target;

    /// <summary>if: skips to the command's target when the condition is not true (original 0x4F1010).</summary>
    public void If(double condition, int otherwise)
    {
        if (!(condition < 0 || condition > 0)) Position = otherwise;
    }

    /// <summary>return: continues where the last function was called from; with nothing to return to, the script stops (original 0x4F0FB8).</summary>
    public void Return()
    {
        if (Returns.Count == 0)
        {
            Stopped = true;
            return;
        }
        Position = Returns[^1];
        Returns.RemoveAt(Returns.Count - 1);
    }

    /// <summary>break: jumps to the block's end; an index outside the list stops the script and an empty entry does nothing (original 0x4F0EC8).</summary>
    public void Break(IReadOnlyList<ScriptBlock?> blocks, int index) => Leave(blocks, index, false);

    /// <summary>continue: jumps back to where a block restarts (original 0x4F0F1C).</summary>
    public void Continue(IReadOnlyList<ScriptBlock?> blocks, int index) => Leave(blocks, index, true);

    private void Leave(IReadOnlyList<ScriptBlock?> blocks, int index, bool restart)
    {
        if (index < 0 || index >= blocks.Count) Stopped = true;
        else if (blocks[index] is { } block) Position = restart ? block.Restart : block.End;
    }
}

/// <summary>The debugger's hold on running scripts, shared by all of them as in the original (hook at 0x55BE40, buttons at 0x4BDAFC to 0x4BE0F8): while one script is held no other runs a statement.</summary>
public sealed class ScriptDebugger
{
    private enum Press { None, Next, Over }

    private readonly HashSet<(string Source, int Line)> _once = new();
    private readonly HashSet<(object Owner, int Line)> _set = new();
    private (ScriptInterpreter Script, int Line)? _resumed;
    private Press _press;
    private int _shown;

    public static ScriptDebugger Shared { get; } = new();
    public ScriptInterpreter? Held { get; private set; }
    public bool Paused => Held is not null;
    public bool StopNextScript { get; set; }
    public event Action? Changed;

    public static string Key(string script) => script.Replace("\r", "").Replace('\n', '\u00A7');

    public void Next()
    {
        if (Paused) _press = Press.Next;
    }

    /// <summary>Like Next, but runs a call or a whole branch or loop and stops after it.</summary>
    public void Over()
    {
        if (Paused) _press = Press.Over;
    }

    public void Run()
    {
        if (Held is null) return;
        _resumed = (Held, Held.Flow.Position);
        (Held, _press) = (null, Press.None);
        Changed?.Invoke();
    }

    public void StopNextCall(string script)
    {
        if (!_once.Remove((Key(script), 0))) _once.Add((Key(script), 0));
    }

    /// <summary>A click beside a line sets or clears its breakpoint (original 0x4BDA28).</summary>
    public void Toggle(object owner, string script, int line)
    {
        _once.Remove((Key(script), line));
        if (!_set.Remove((owner, line))) _set.Add((owner, line));
        Changed?.Invoke();
    }

    public bool Breaks(object owner, string script, int line) => _once.Contains((Key(script), line)) || _set.Contains((owner, line));

    public bool Allow(ScriptInterpreter script)
    {
        int at = script.Flow.Position;
        if (Paused)
        {
            if (Held != script) return false;
            if (_press == Press.None)
            {
                if (_shown == at) return false;
                _shown = at;
                Changed?.Invoke();
                return false;
            }
            Press press = _press;
            _press = Press.None;
            if (press == Press.Over && script.Past(at) is { } after)
            {
                _once.Add((script.Source, after));
                Run();
                _resumed = null;
            }
            return true;
        }
        if (_resumed == (script, at))
        {
            _resumed = null;
            return true;
        }
        if (!_once.Remove((script.Source, at)) && !_set.Contains((script.Owner ?? script, at)) && !(StopNextScript && at == 0)) return true;
        if (at == 0) StopNextScript = false;
        (Held, _press, _shown) = (script, Press.None, at);
        Changed?.Invoke();
        return false;
    }
}

/// <summary>The expression of a statement that a column points at, which the debugger shows the value of.</summary>
public static class DebuggerWord
{
    private const string Delimiters = ",;:-><|!\"\u00A7$%&/\\=?`\u00B4{}+*~'^  ", Brackets = "()[]";

    /// <summary>Widens from the column, counted from one, to the delimiters around it, taking whole brackets with it (original 0x4BE514).</summary>
    public static string At(string text, int column)
    {
        if (column < 1 || column > text.Length || (Delimiters + Brackets).IndexOf(text[column - 1]) >= 0) return "";
        int start = column, end = column, round = 0, square = 0;
        for (; start > 1; start--)
        {
            char before = text[start - 2];
            round += before == ')' ? 1 : before == '(' ? -1 : 0;
            square += before == ']' ? 1 : before == '[' ? -1 : 0;
            if (round < 0 || square < 0 || round == 0 && square == 0 && Delimiters.IndexOf(before) >= 0) break;
        }
        for (round = 0, square = 0; end < text.Length; end++)
        {
            char after = text[end];
            round += after == '(' ? 1 : after == ')' ? -1 : 0;
            square += after == '[' ? 1 : after == ']' ? -1 : 0;
            if (round < 0 || square < 0 || round == 0 && square == 0 && Delimiters.IndexOf(after) >= 0) break;
        }
        return text.Substring(start - 1, end - start + 1);
    }
}

/// <summary>Runs the compiled statements of a script: conditions, loops, jumps, function calls and the commands the host gives a runner for.</summary>
public sealed class ScriptInterpreter
{
    private readonly ScriptStatementCompiler compiled;
    private readonly IReadOnlyDictionary<int, Action<ScriptStatement>> runners;
    private readonly List<ScriptBlock?> blocks;

    /// <summary>Installs the language's evaluators on the compiled script's operations; runners are given by the original address of each command.</summary>
    public ScriptInterpreter(ScriptStatementCompiler compiled, ScriptScope scope, IReadOnlyDictionary<int, Action<ScriptStatement>> runners, IReadOnlyDictionary<int, Func<ScriptNode, double>>? evaluators = null)
    {
        (this.compiled, this.runners) = (compiled, runners);
        ScriptEvaluators.Install(compiled.Expressions.Operations, scope, evaluators);
        blocks = compiled.Statements.Select(statement => statement.Type is StatementType.For or StatementType.While ? new ScriptBlock(statement.Target, statement.Continue) : null).ToList();
    }

    /// <summary>The position, call stack and stop state.</summary>
    public ScriptFlow Flow { get; } = new();

    /// <summary>Whether the script has nothing more to run: stopped, or past its last statement.</summary>
    public bool Finished => Flow.Stopped || Flow.Position < 0 || Flow.Position >= compiled.Statements.Count;

    /// <summary>Starts at a statement, dropping any calls in progress.</summary>
    public void Begin(int index)
    {
        Flow.Returns.Clear();
        Flow.Stopped = false;
        Flow.Position = index;
    }

    /// <summary>Starts at the user function of the name; false when the script defines none.</summary>
    public bool Begin(string function)
    {
        int index = compiled.Functions.FindIndex(known => known.Name == function);
        if (index < 0) return false;
        Begin(compiled.Functions[index].Where);
        return true;
    }

    /// <summary>Carries on from where a command that paused the script left it.</summary>
    public void Resume(int position)
    {
        Flow.Stopped = false;
        Flow.Position = position;
    }

    /// <summary>Runs the statement at the position; false when there was none to run.</summary>
    public bool Step()
    {
        if (Finished) return false;
        int index = Flow.Position++;
        ScriptStatement statement = compiled.Statements[index];
        switch (statement.Type)
        {
            case StatementType.Jump:
                Flow.Jump(statement.Target);
                break;
            case StatementType.FunctionEnd:
                Flow.Return();
                break;
            case StatementType.Assign:
                ScriptValues.Assign(statement, 0);
                break;
            case StatementType.If or StatementType.While or StatementType.For:
                Flow.If(ScriptValues.Value(statement.Expressions[0]), statement.Target);
                break;
            case StatementType.IfEnd:
                break;
            default:
                Command(statement);
                break;
        }
        return true;
    }

    public ScriptDebugger? Debugger { get; set; }
    public string Source { get; set; } = "";
    public object? Owner { get; set; }
    public bool Waiting { get; private set; }
    public IReadOnlyList<ScriptStatement> Statements => compiled.Statements;

    /// <summary>Where a step over the statement ends, for a call, condition or loop.</summary>
    public int? Past(int index) => index < 0 || index >= compiled.Statements.Count ? null
        : compiled.Statements[index] is var statement && statement.CallName.Length > 0 ? index + 1
        : statement.Type is StatementType.If or StatementType.While or StatementType.For ? statement.Target : null;

    /// <summary>Runs until the script is finished, held by the debugger or has taken the given number of steps; true when it finished.</summary>
    public bool Run(int steps)
    {
        Waiting = false;
        for (; steps > 0 && !Finished; steps--)
        {
            if (Debugger?.Allow(this) == false)
            {
                Waiting = true;
                return false;
            }
            Step();
        }
        return Finished;
    }

    private void Command(ScriptStatement statement)
    {
        if (statement.CallName.Length > 0) Flow.CallFunction(statement.Target);
        else if (statement.Command is not { } word) return;
        else if (word.Name == "break") Flow.Break(blocks, statement.Target);
        else if (word.Name == "return") Flow.Return();
        else if (word.Name == "continue") Flow.Continue(blocks, statement.Target);
        else if (word.Address != 0 && runners.TryGetValue(word.Address, out Action<ScriptStatement>? run)) run(statement);
    }
}

/// <summary>A horse, item, arrow, bomb, explosion or computer player lying in a level.</summary>
public sealed class ScriptThing
{
    public double X, Y, VelocityX, VelocityY;
    public int Kind, Number, Owner;
    public bool ShotByPlayerScript, OwnedByPlayer;
    public ScriptChest? Chest;
}

/// <summary>The content a thrown object turns into.</summary>
public sealed class ScriptChest
{
    public int Kind, Number, Content;
    public bool Hidden;
}

/// <summary>Where the running NPC stands, and its size when it shows a picture or a character.</summary>
public sealed record ScriptBody(double X, double Y, Func<bool> HasPicture, bool IsCharacter, Func<int> Width, Func<int> Height)
{
    private const double PixelsPerTile = 16;

    /// <summary>The size in tiles, or nothing for an NPC without a picture.</summary>
    public (double Width, double Height)? Size() => HasPicture() || IsCharacter ? (Width() / PixelsPerTile, Height() / PixelsPerTile) : null;
}

/// <summary>The sword and shield the player holds, remembered while an item is laid.</summary>
public sealed class ScriptGear
{
    public int ShieldPower, SwordPower;
    public string ShieldImage = "", SwordImage = "";
}

/// <summary>A script line the debugger stops at.</summary>
public sealed class ScriptBreakpoint
{
    public bool Permanent, Temporary;
}

/// <summary>The breakpoints of one script and the NPC stopped at one of them.</summary>
public sealed class ScriptBreakpoints
{
    public List<ScriptBreakpoint?> Lines { get; } = new();
    public ScriptNpc? Stopped;
}

/// <summary>What commands that add, take and remove level objects ask of the running game.</summary>
public interface IScriptItems
{
    double PlayerX { get; }
    double PlayerY { get; }
    int PlayerDirection();
    int ShieldPower();
    int SwordPower();
    string ShieldImage { get; }
    string SwordImage { get; }
    void ArrowOnServer(ScriptThing arrow, int direction);
    void BombRemovedOnServer(ScriptThing bomb);
    void ItemTakenOnServer(ScriptThing item);
    void HorseTakenOnServer(ScriptThing horse);
    void Lay(int item, int look, double x, double y);
    void Receive(int item);
    void Hurt(double amount, double fromX, double fromY);
    void HitComputer(ScriptThing computer, int power, double fromX, double fromY);
    void ComputerHitOnServer(int number, int power, double fromX, double fromY);
    void DropComputer(ScriptThing computer);
    void ResetState();
    void ClearCarryKind();
    void ShowCarryGone();
    void HideNpc();
    void SetUpCharacter();
    void RefreshNpc();
    void SpyFire(int direction, int length, int speed, double x, double y);
    void SpyFireOnServer(int length, int speed);
    void PutBomb(int power, int look, bool playerScript, double x, double y);
    void PlaySound(string name, double x, double y);
    void Explode(int kind, int radius, double x, double y);
    void ExplosionOnServer(int kind, int radius, bool playerScript, double x, double y);
    void PutLeaps(int kind, double x, double y);
    void PutHorse(string image, int variant, double x, double y);
}

/// <summary>Script commands for the objects lying in a level.</summary>
public static class ScriptItems
{
    private const int ItemKinds = 25, LaidLook = 0xA4, FirstTurningArrow = 0x6B, TurningArrows = 4, CarryingThrown = 14, BombLook = 0x3C, HorseVariant = 3, LeapKinds = 6;
    private const int FirstChestCarry = 0x18, ChestCarries = 9, ChestRows = 3, ChestKind = 0x3C, RestrictedMode = 2, ThunderKind = 3;
    private const double TakeReach = 10, TicksPerSecond = 20;

    private static int Index(double value, int count)
    {
        int index = ScriptMath.Round(value);
        return index >= 0 && index < count ? index : -1;
    }

    private static void Remove(bool inLevel, IList<ScriptThing> things, Func<double> index, Action<ScriptThing>? notify)
    {
        if (!inLevel) return;
        int at = Index(index(), things.Count);
        if (at < 0) return;
        notify?.Invoke(things[at]);
        things.RemoveAt(at);
    }

    /// <summary>removebomb (original 0x4EE8E0).</summary>
    public static void RemoveBomb(IScriptItems world, bool inLevel, bool connected, IList<ScriptThing> bombs, Func<double> index) => Remove(inLevel, bombs, index, connected ? world.BombRemovedOnServer : null);

    /// <summary>removearrow (original 0x4EE974).</summary>
    public static void RemoveArrow(bool inLevel, IList<ScriptThing> arrows, Func<double> index) => Remove(inLevel, arrows, index, null);

    /// <summary>removeitem (original 0x4EE9E8).</summary>
    public static void RemoveItem(IScriptItems world, bool inLevel, bool connected, IList<ScriptThing> items, Func<double> index) => Remove(inLevel, items, index, connected ? world.ItemTakenOnServer : null);

    /// <summary>removeexplo (original 0x4EEA7C).</summary>
    public static void RemoveExplosion(bool inLevel, IList<ScriptThing> explosions, Func<double> index) => Remove(inLevel, explosions, index, null);

    /// <summary>removehorse (original 0x4EEAF8).</summary>
    public static void RemoveHorse(IScriptItems world, bool inLevel, bool connected, IList<ScriptThing> horses, Func<double> index) => Remove(inLevel, horses, index, connected ? world.HorseTakenOnServer : null);

    /// <summary>reflectarrow turns an arrow back, or by the facing of the character for an arrow nobody owns (original 0x4EC3E0).</summary>
    public static void ReflectArrow(IScriptItems world, bool inLevel, bool connected, ScriptNpc npc, bool playerScript, IList<ScriptThing> arrows, Func<double> index, Func<int> facing)
    {
        if (!inLevel) return;
        int at = Index(index(), arrows.Count);
        if (at < 0) return;
        ScriptThing arrow = arrows[at];
        double x = arrow.VelocityX, y = arrow.VelocityY;
        int direction = Math.Abs(x) >= Math.Abs(y) ? x >= 0 ? 3 : 1 : y >= 0 ? 2 : 0;
        bool character = arrow.Owner < 0 && npc.IsCharacter;
        int turn = character ? facing() : -1;
        if (!character || turn is 0 or 2) arrow.VelocityY = -y;
        if (!character || turn is 1 or 3) arrow.VelocityX = -x;
        if (arrow.Kind >= FirstTurningArrow && arrow.Kind < FirstTurningArrow + TurningArrows) arrow.Kind = FirstTurningArrow + (direction + 2) % TurningArrows;
        arrow.ShotByPlayerScript = playerScript;
        if (connected) world.ArrowOnServer(arrow, direction);
    }

    /// <summary>explodebomb; the board is the level the NPC is on (original 0x4EEB8C).</summary>
    public static void ExplodeBomb(int? bombs, Func<double> index, Action<int> explode)
    {
        if (bombs is not { } count) return;
        int at = Index(index(), count);
        if (at >= 0) explode(at);
    }

    private static void Remember(IScriptItems world, ScriptGear gear)
    {
        gear.ShieldPower = world.ShieldPower();
        gear.SwordPower = world.SwordPower();
        gear.ShieldImage = world.ShieldImage;
        gear.SwordImage = world.SwordImage;
    }

    /// <summary>lay2, outside the kingdoms and new world modes (original 0x4EEBE4).</summary>
    public static void LayAt(IScriptItems world, Func<bool> kingdoms, Func<bool> newWorld, bool inLevel, ScriptGear gear, double item, Func<double> x, Func<double> y)
    {
        if (kingdoms() || newWorld() || !inLevel) return;
        Remember(world, gear);
        double left = x(), top = y();
        world.Lay(ScriptMath.Round(item), LaidLook, left, top);
    }

    /// <summary>lay puts an item beside the NPC, below it or to a side depending on where the player is (original 0x4EBFF8).</summary>
    public static void Lay(IScriptItems world, bool inLevel, ScriptGear gear, ScriptBody body, double item)
    {
        if (!inLevel) return;
        (double x, double y) = LaySpot(body.X, body.Y, body.Size(), world.PlayerX, world.PlayerY);
        Remember(world, gear);
        world.Lay(ScriptMath.Round(item), LaidLook, x, y);
    }

    /// <summary>Where lay puts its item for a thing of that place and size in tiles, seen from the player.</summary>
    public static (double X, double Y) LaySpot(double left, double top, (double Width, double Height)? size, double playerX, double playerY)
    {
        double x = left, y = top;
        if (size is var (width, height))
        {
            x += width / 2;
            y += height / 2;
            bool below = playerY > y;
            if (below)
            {
                double side = playerX + 1.5;
                if (side < x || side > x) below = (float)((playerY + 2 - y) * width) >= Math.Abs(playerX + 1.5 - x) * height;
            }
            if (below)
            {
                x += width / 2;
                y -= 1;
            }
            else
            {
                x -= 1;
                y += height / 2;
            }
        }
        return (x, y);
    }

    /// <summary>take: the NPC receives the first item of the kind within reach (original 0x4EC1F8).</summary>
    public static void Take(IScriptItems world, bool inLevel, bool connected, ScriptBody body, IList<ScriptThing> items, Func<int, int> typeOfKind, double kind)
    {
        if (!inLevel) return;
        int wanted = ScriptMath.Round(kind);
        double x = body.X, y = body.Y, reach = TakeReach;
        if (body.Size() is var (width, height))
        {
            x += width / 2;
            y += height / 2;
            reach += Math.Sqrt(width * width + height * height) / 2;
        }
        for (int index = 0; index < items.Count; index++)
        {
            ScriptThing item = items[index];
            if (item.Kind != typeOfKind(wanted)) continue;
            double across = item.X - x, down = item.Y - y;
            if (Math.Sqrt(across * across + down * down) > reach) continue;
            world.Receive(wanted);
            if (connected) world.ItemTakenOnServer(item);
            items.RemoveAt(index);
            return;
        }
    }

    /// <summary>take2: the NPC receives the numbered item, outside the kingdoms and new world modes (original 0x4ED8F0).</summary>
    public static void TakeNumbered(IScriptItems world, Func<bool> kingdoms, Func<bool> newWorld, bool inLevel, bool connected, IList<ScriptThing> items, Func<int, int> typeOfKind, Func<double> index)
    {
        if (kingdoms() || newWorld() || !inLevel) return;
        int at = Index(index(), items.Count);
        if (at < 0) return;
        ScriptThing item = items[at];
        for (int kind = 0; kind < ItemKinds; kind++)
            if (item.Kind == typeOfKind(kind))
            {
                world.Receive(kind);
                break;
            }
        if (connected) world.ItemTakenOnServer(item);
        items.RemoveAt(at);
    }

    /// <summary>hurt: half hearts of damage pushing away from the NPC's middle (original 0x4ECF98).</summary>
    public static void Hurt(IScriptItems world, Func<bool> hurtable, ScriptBody body, Func<double> halves)
    {
        if (!hurtable()) return;
        double x = body.X, y = body.Y;
        if (body.Size() is var (width, height))
        {
            x += width / 2;
            y += height / 2;
        }
        double amount = ScriptMath.Round(halves()) / 2.0;
        double across = world.PlayerX + 1.5 - x;
        world.Hurt(amount, across, world.PlayerY + 2 - y);
    }

    /// <summary>hideimg; true when the restricted game mode has to repaint (original 0x4ED2C8).</summary>
    public static bool HideImage(IList<ScriptImage> images, Func<int, ScriptImage?> find, double number, Func<int> gameMode)
    {
        if (find(ScriptMath.Round(number)) is not { } image) return false;
        images.Remove(image);
        return gameMode() == RestrictedMode;
    }

    /// <summary>hideimgs removes every image numbered in the range; true when the restricted game mode has to repaint (original 0x4ED338).</summary>
    public static bool HideImages(IList<ScriptImage> images, double first, double last, Func<int> gameMode)
    {
        int low = ScriptMath.Round(first), high = ScriptMath.Round(last);
        bool repaint = false;
        if (low > high) return false;
        for (int index = images.Count - 1; index >= 0; index--)
        {
            if (images[index].Index < low || images[index].Index > high) continue;
            images.RemoveAt(index);
            repaint |= gameMode() == RestrictedMode;
        }
        return repaint;
    }

    /// <summary>hitcompu hits a computer player from a position; a connected game tells the server unless it blocks that (original 0x4ED3F8).</summary>
    public static void HitComputer(IScriptItems world, bool inLevel, bool tellServer, IList<ScriptThing> computers, Func<double> index, Func<double> power, Func<double> x, Func<double> y)
    {
        if (!inLevel) return;
        int at = Index(index(), computers.Count);
        if (at < 0) return;
        ScriptThing computer = computers[at];
        double across = x() - (computer.X + 1), down = y() - (computer.Y + 1);
        int strength = ScriptMath.Round(power());
        world.HitComputer(computer, strength, across, down);
        if (tellServer) world.ComputerHitOnServer(computer.Number, strength, across, down);
    }

    /// <summary>removecompus (original 0x4EDF84).</summary>
    public static void RemoveComputers(IScriptItems world, bool inLevel, IList<ScriptThing> computers)
    {
        while (inLevel && computers.Count > 0)
        {
            ScriptThing computer = computers[0];
            computer.OwnedByPlayer = true;
            world.DropComputer(computer);
            computers.RemoveAt(0);
        }
    }

    /// <summary>takeplayercarry removes what the player carries (original 0x4ED0E0).</summary>
    public static void TakePlayerCarry(IScriptItems world, Func<int> playerState, ref int carryTicks, ref ScriptThing? carried)
    {
        if (playerState() == CarryingThrown) world.ResetState();
        world.ClearCarryKind();
        carryTicks = 0;
        carried = null;
        world.ShowCarryGone();
    }

    /// <summary>showcharacter turns the NPC into a character once (original 0x4ED7CC).</summary>
    public static void ShowCharacter(IScriptItems world, ScriptNpc npc)
    {
        if (npc.IsCharacter) return;
        world.HideNpc();
        npc.IsCharacter = true;
        world.SetUpCharacter();
        world.RefreshNpc();
    }

    /// <summary>throwcarry: a character carrying a bush or the like throws it, with a chest inside when the table names its look (original 0x4ED810).</summary>
    public static void ThrowCarry(Func<bool> kingdoms, Func<bool> newWorld, ScriptNpc npc, Func<int> carried, Func<ScriptThing?> throwIt, IReadOnlyList<(int First, int Second)> looks, Func<ScriptChest> create)
    {
        if (kingdoms() || newWorld() || !npc.IsCharacter || (uint)(carried() - FirstChestCarry) >= ChestCarries || throwIt() is not { } thrown) return;
        for (int row = 0; row < ChestRows; row++)
        {
            if (thrown.Kind == looks[row].First || thrown.Kind == looks[row].Second)
            {
                ScriptChest chest = create();
                (chest.Kind, chest.Number, chest.Hidden, chest.Content) = (ChestKind, row + 1, true, looks[row].First);
                thrown.Chest = chest;
            }
            if (thrown.Chest is not null) return;
        }
    }

    /// <summary>sleep: the script stops and resumes here after the time; no time ends the pause (original 0x4ED6A8).</summary>
    public static void Sleep(ScriptNpc npc, ScriptFlow flow, double seconds, bool debugging, ScriptBreakpoints breakpoints)
    {
        npc.SleepTicks = ScriptMath.Round((seconds >= 0 ? seconds : 0) * TicksPerSecond);
        if (npc.SleepTicks == 0)
        {
            npc.Held = false;
            return;
        }
        npc.ResumePosition = flow.Position;
        flow.Stopped = true;
        if (!debugging || flow.Position < 0 || flow.Position >= breakpoints.Lines.Count || breakpoints.Lines[flow.Position] is not { } line) return;
        line.Temporary = !line.Permanent;
        breakpoints.Stopped = npc;
    }

    /// <summary>spyfire fires from the player's hand in the direction faced (original 0x4EECB0).</summary>
    public static void SpyFire(IScriptItems world, bool onBoard, bool connected, IReadOnlyList<(double X, double Y)> hands, double length, Func<double> speed)
    {
        int far = ScriptMath.Round(length), fast = ScriptMath.Round(speed());
        if (onBoard)
        {
            double x = world.PlayerX + 0.5 + hands[world.PlayerDirection()].X;
            double y = world.PlayerY + 1 + hands[world.PlayerDirection()].Y;
            world.SpyFire(world.PlayerDirection(), far, fast, x, y);
        }
        if (connected) world.SpyFireOnServer(far, fast);
    }

    /// <summary>putbomb (original 0x4EE3D4).</summary>
    public static void PutBomb(IScriptItems world, bool onBoard, bool playerScript, Func<double> power, Func<double> x, Func<double> y)
    {
        if (!onBoard) return;
        double left = x(), top = y();
        world.PutBomb(ScriptMath.Round(power()), BombLook, playerScript, left, top);
    }

    /// <summary>putexplosion (original 0x4EE444).</summary>
    public static void PutExplosion(IScriptItems world, bool onBoard, bool connected, bool playerScript, Func<double> radius, Func<double> x, Func<double> y)
    {
        if (!onBoard) return;
        int size = ScriptMath.Round(radius());
        double left = x(), top = y();
        world.PlaySound("bomb.wav", left + 1, top + 1);
        world.Explode(1, size, left, top);
        if (connected) world.ExplosionOnServer(1, size, playerScript, left, top);
    }

    /// <summary>putexplosion2, which is heard even without a board (original 0x4EC8D8).</summary>
    public static void PutExplosion2(IScriptItems world, bool onBoard, bool connected, bool playerScript, Func<double> kind, Func<double> radius, Func<double> x, Func<double> y)
    {
        int type = ScriptMath.Round(kind()), size = ScriptMath.Round(radius());
        double left = x(), top = y();
        world.PlaySound(type == ThunderKind ? "thunder.wav" : "bomb.wav", left + 1, top + 1);
        if (onBoard) world.Explode(type, size, left, top);
        if (connected) world.ExplosionOnServer(type, size, playerScript, left, top);
    }

    /// <summary>putleaps: a player owning the level uses its coordinates, anyone else the board's (original 0x4EE53C).</summary>
    public static void PutLeaps(IScriptItems world, bool ownsLevel, ScriptLevelOrigin? level, bool onBoard, Func<double> kind, Func<double> x, Func<double> y)
    {
        if (ownsLevel ? level is null : !onBoard) return;
        int type = ScriptMath.Round(kind());
        if (type < 0 || type >= LeapKinds) return;
        double left = x();
        if (ownsLevel) left = level!.Value.LocalX(left);
        double top = y();
        world.PutLeaps(type, left, ownsLevel ? level!.Value.LocalY(top) : top);
    }

    /// <summary>puthorse, outside the kingdoms and new world modes (original 0x4EE6D0).</summary>
    public static void PutHorse(IScriptItems world, Func<bool> kingdoms, Func<bool> newWorld, bool onBoard, Func<double> x, Func<double> y, Func<string> image)
    {
        if (kingdoms() || newWorld() || !onBoard) return;
        double left = x(), top = y();
        world.PutHorse(image(), HorseVariant, left, top);
    }
}

/// <summary>The arithmetic and logic behind the operators of script expressions.</summary>
public static class ScriptMath
{
    private const double Bias = 0.0001, ExtendedStep = 1.0 / (1UL << 63) / 2;

    /// <summary>Original 0x4F13B8.</summary>
    public static double Add(double left, double right) => left + right;

    /// <summary>Original 0x4F13E4.</summary>
    public static double Subtract(double left, double right) => left - right;

    /// <summary>Original 0x4F1410.</summary>
    public static double Multiply(double left, double right) => left * right;

    /// <summary>Division, giving zero for a zero divisor (original 0x4F143C).</summary>
    public static double Divide(double left, double right) => IsTrue(right) ? left / right : 0;

    /// <summary>The script's integer conversion: down, after a small upward nudge (original 0x5045BC).</summary>
    public static int Round(double value)
    {
        double sum = value + Bias, part = sum - value, error = (value - (sum - part)) + (Bias - part), result = Math.Floor(sum);
        if (result == sum && error < -Math.Abs(sum) * ExtendedStep) result -= 1;
        return result >= int.MinValue && result <= int.MaxValue ? (int)result : int.MinValue;
    }

    /// <summary>Remainder, never negative and zero for a zero divisor (original 0x4F1488, 0x5046D0).</summary>
    public static double Modulo(double left, double right)
    {
        if (!IsTrue(right)) return 0;
        double rest = Math.FusedMultiplyAdd(-(double)Round(left / right), right, left);
        return rest >= 0 ? rest : 0;
    }

    /// <summary>Power; a negative base needs a whole exponent and zero to any power is zero (original 0x4F14BC, 0x54F950).</summary>
    public static double Power(double left, double right)
    {
        if (left > 0) return Math.Pow(left, right);
        if (!IsTrue(left)) return 0;
        if (right < 0 || double.IsNaN(right))
        {
            double inverse = Power(left, -right);
            return IsTrue(inverse) ? 1 / inverse : 0;
        }
        if (right == 0) return 1;
        int whole = Round(right);
        if (whole < right || whole > right) return 0;
        return (whole & 1) != 0 ? -Power(-left, right) : Power(-left, right);
    }

    /// <summary>The conditional: only the chosen branch is evaluated, and a missing condition gives zero (original 0x4F17C8).</summary>
    public static double Choose(Func<double>? condition, Func<double> whenTrue, Func<double> whenFalse) => condition is null ? 0 : IsTrue(condition()) ? whenTrue() : whenFalse();

    /// <summary>A value counts as true unless it is zero or not a number.</summary>
    public static bool IsTrue(double value) => value < 0 || value > 0;

    /// <summary>Original 0x4F1604.</summary>
    public static double Not(double value) => IsTrue(value) ? 0 : 1;

    /// <summary>Original 0x4F1640.</summary>
    public static double Or(double left, double right) => IsTrue(left) || IsTrue(right) ? 1 : 0;

    /// <summary>Original 0x4F1690.</summary>
    public static double And(double left, double right) => IsTrue(left) && IsTrue(right) ? 1 : 0;
}

public sealed partial class ScriptNpc
{
    /// <summary>The compiled script the NPC runs, or null until it is first needed (original field +0x204).</summary>
    public ScriptStatementCompiler? Compiled { get; set; }

    /// <summary>The NPC a weapon belongs to, whose compiled script it shares (original field +0x200).</summary>
    public ScriptNpc? Owner { get; set; }

    private Dictionary<string, ScriptCell>? cells;

    /// <summary>The NPC's variable of the name; one is made empty when it is missing and making is asked for, otherwise null (original 0x55DB04, whose table is a dictionary here).</summary>
    public ScriptCell? Variable(string name, bool makeMissing)
    {
        cells ??= new();
        if (cells.TryGetValue(name, out ScriptCell? cell) || !makeMissing) return cell;
        return cells[name] = new ScriptCell(name);
    }

    /// <summary>The NPC whose expression is being evaluated (original global 0x592234).</summary>
    public static ScriptNpc? Current { get; private set; }

    /// <summary>Evaluates a written expression as this NPC: zero when nothing is compiled, otherwise the number the expression gives while this NPC is the current one (original 0x55D6A8).</summary>
    public double Evaluate(string text)
    {
        if (Compiled is null) return 0;
        ScriptNode node = Compiled.Expressions.Parse(text, false);
        ScriptNpc? previous = Current;
        Current = this;
        try
        {
            return ScriptValues.Value(node);
        }
        finally
        {
            Current = previous;
        }
    }

    private static readonly string Stoppers = " $" + (char)0x80 + "&!?.,;";

    /// <summary>Evaluates the start of a text as this NPC, up to the first space or one of the marks $ &amp; ! ? . , ; (and the euro sign), the rest being left out (original 0x55A968; the original also clears its last error text).</summary>
    public double EvaluateStart(string text)
    {
        int end = text.Length;
        foreach (char stopper in Stoppers)
            if (text.IndexOf(stopper) is var at and >= 0 && at < end) end = at;
        return Evaluate(text[..end]);
    }

    /// <summary>Whether the NPC has something to run: text of its own, or statements in its owner's compiled script (original 0x557A9C).</summary>
    public bool HasCode(string ownText) => ownText.Length > 0 || Owner is { Compiled.Statements.Count: > 0 };

    /// <summary>Compiles the NPC's script the first time it is needed; a weapon (field +0x2F4, taken to be the weapon flag) takes its owner's compiled script instead (original 0x558288).</summary>
    public void EnsureCompiled(Func<string> scriptText)
    {
        if (Compiled is not null) return;
        if (IsWeapon)
        {
            if (Owner is not null) Compiled = Owner.Compiled;
            return;
        }
        Compiled = new ScriptStatementCompiler();
        Compiled.Compile(scriptText());
    }
}

/// <summary>Numbers in script text.</summary>
public static class ScriptNumber
{
    /// <summary>A number as the original writes it into the text of a node: seven digits at most, an exponent as "E15" or "E-5", and zero for one too small for an exponent (original 0x50467C, as its results for sample numbers show).</summary>
    public static string Text(double value)
    {
        string text = value.ToString("G7", CultureInfo.InvariantCulture);
        int exponent = text.IndexOf('E');
        if (exponent < 0) return text;
        if (text[exponent + 1] == '-') return "0";
        return text[..exponent] + "E" + text[(exponent + 2)..].TrimStart('0');
    }

    /// <summary>Reads a decimal number, with an optional sign, fraction and exponent (original 0x409B3C).</summary>
    public static bool TryRead(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}

/// <summary>What the commands that put an opponent into the level ask of the game.</summary>
public interface IOpponentGame
{
    bool Connected { get; }
    bool Blocked { get; }
    string DefaultName(int kind);
    void SendOpponent(int kind, int power, string name, double x, double y);
    void AddOpponent(ScriptOpponent opponent);
}

/// <summary>A computer opponent made by a script.</summary>
public sealed record ScriptOpponent(string Name, int Kind, double X, double Y, int Id, int Power, int Mode, int Frame);

/// <summary>"putcomp" and "putnewcomp".</summary>
public static class ScriptOpponents
{
    private const int FirstFlying = 4, PastFlying = 7, FlyingMode = 2, FlyingFrame = 12;

    private static void Add(IOpponentGame game, string name, int kind, double x, double y, int power, ref int nextId)
    {
        bool flying = kind is >= FirstFlying and < PastFlying;
        game.AddOpponent(new ScriptOpponent(name, kind, x, y, nextId++, power, flying ? FlyingMode : 0, flying ? FlyingFrame : 0));
    }

    /// <summary>"putcomp": asks the server when connected, otherwise adds the named opponent (original 0x4ED13C).</summary>
    public static void PutComp(IOpponentGame game, int kind, double x, double y, int power, string name, ref int nextId)
    {
        if (game.Blocked) return;
        if (game.Connected) game.SendOpponent(kind, power, name, x, y);
        else Add(game, name, kind, x, y, power, ref nextId);
    }

    /// <summary>"putnewcomp": the same without a name or power; the server is told the kind's usual name (original 0x4ECE64).</summary>
    public static void PutNewComp(IOpponentGame game, int kind, double x, double y, ref int nextId)
    {
        if (game.Blocked) return;
        if (game.Connected) game.SendOpponent(kind, 0, game.DefaultName(kind), x, y);
        else Add(game, "", kind, x, y, 0, ref nextId);
    }
}

/// <summary>The script command that gives an NPC a part of a picture.</summary>
public static class ScriptPictureParts
{
    private const int LargestCoordinate = 16000, LargestPart = 220;

    /// <summary>setgifpart: the part is bounded, then kept inside the picture when it has been loaded (original 0x4EDD90).</summary>
    public static void SetPicturePart(Action show, Action<string> load, ScriptNpc npc, Func<(int Width, int Height)?> size, string picture, double x, double y, double width, double height)
    {
        show();
        load(picture);
        npc.IsCharacter = false;
        int left = Math.Clamp(ScriptMath.Round(x), 0, LargestCoordinate), top = Math.Clamp(ScriptMath.Round(y), 0, LargestCoordinate);
        int across = Math.Clamp(ScriptMath.Round(width), 0, LargestPart), down = Math.Clamp(ScriptMath.Round(height), 0, LargestPart);
        if (size() is { } loaded)
        {
            if (left >= loaded.Width) left = 0;
            if (top >= loaded.Height) top = 0;
            across = Math.Min(across, loaded.Width - left);
            down = Math.Min(down, loaded.Height - top);
        }
        npc.Part = (left, top, across, down);
    }
}

/// <summary>An image a script shows: its drawing layer and the part of the picture it takes.</summary>
public sealed class ShownImage
{
    public int Layer, PartX, PartY, PartWidth, PartHeight;
}

/// <summary>Script commands over shown images, tile definitions, speech and links.</summary>
public static class ScriptPictures
{
    private const int HighestVisibility = 20, FirstRaised = 3, Raise = 6, FirstAbsolute = 9, LargestCoordinate = 16000, EditingMode = 2, ReplacementType = 4, SpeechlessAction = 2;

    /// <summary>changeimgvis: low layers are counted from the NPC's, or for a weapon the player's (original 0x4EB4BC).</summary>
    public static void ChangeImageVisibility(double visibility, Func<ShownImage?> find, ScriptNpc npc, int playerLayer, Func<int> mode, Action markChanged)
    {
        int layer = ScriptMath.Round(visibility);
        if (layer < 0 || layer > HighestVisibility) return;
        layer += layer < FirstRaised ? -1 : Raise;
        if (layer < FirstAbsolute) layer += npc.IsWeapon ? playerLayer : npc.Layer;
        if (find() is not { } image) return;
        image.Layer = layer;
        if (mode() == EditingMode) markChanged();
    }

    /// <summary>changeimgpart, keeping the corner on a picture of at most 16000 and the size from going negative (original 0x4ECC20).</summary>
    public static void ChangeImagePart(ShownImage? image, double x, double y, double width, double height)
    {
        if (image is null) return;
        image.PartX = Math.Clamp(ScriptMath.Round(x), 0, LargestCoordinate);
        image.PartY = Math.Clamp(ScriptMath.Round(y), 0, LargestCoordinate);
        image.PartWidth = Math.Max(ScriptMath.Round(width), 0);
        image.PartHeight = Math.Max(ScriptMath.Round(height), 0);
    }

    /// <summary>addtiledef (original 0x4F0AA8).</summary>
    public static void AddTileDefinition(Action<string, string, int, int, int> add, string picture, string levelPrefix, double type) => add(ScriptScenes.Trim(picture), ScriptScenes.Trim(levelPrefix), ScriptMath.Round(type), 0, 0);

    /// <summary>addtiledef2 (original 0x4F0B3C).</summary>
    public static void AddTileDefinitionAt(Action<string, string, int, int, int> add, string picture, string levelPrefix, double x, double y) => add(ScriptScenes.Trim(picture), ScriptScenes.Trim(levelPrefix), ReplacementType, ScriptMath.Round(x), ScriptMath.Round(y));

    /// <summary>openurl2 opens the address in a window of the given size (original 0x4EEF5C).</summary>
    public static void OpenUrlSized(Action<string, int, int> open, string address, double width, double height) => open(address, ScriptMath.Round(width), ScriptMath.Round(height));

    /// <summary>say2 speaks only in a level, outside the speechless action and with something to say (original 0x4EB444).</summary>
    public static void Say(bool inLevel, Func<int> action, Func<string> text, Action<string, bool> speak)
    {
        if (!inLevel || action() == SpeechlessAction) return;
        string words = text();
        if (words.Length > 0) speak(words, true);
    }
}

/// <summary>A rectangle of tiles that can be stamped onto a level, row by row.</summary>
public sealed record TileStamp(int Width, int Height, int[] Tiles);

/// <summary>What placing things from a script asks of the game.</summary>
public interface IPlacementGame
{
    bool Connected { get; }
    void SendNpc(string image, string scriptFile, double x, double y);
    string? ReadScript(string file);
    void AddNpc(string image, string script, double x, double y);
    void SetTile(int position, int tile);
}

/// <summary>The script commands that put an NPC or a tile object into the level.</summary>
public static class ScriptPlacements
{
    private const int LevelSide = 64;

    /// <summary>"putnpc": the server places it when connected; otherwise it is made here, relative to the level's corner in the world (original 0x4EC568).</summary>
    public static void PutNpc(IPlacementGame game, string image, string scriptFile, double x, double y, int levelColumn, int levelRow)
    {
        if (game.Connected) game.SendNpc(image, scriptFile, x, y);
        else game.AddNpc(image, game.ReadScript(scriptFile) ?? "", x - levelColumn * LevelSide, y - levelRow * LevelSide);
    }

    /// <summary>"putobject": offline only, stamps the numbered tile object with its parts outside the level left off (original 0x4ED50C).</summary>
    public static void PutObject(IPlacementGame game, Func<int, TileStamp?> stamps, int index, int x, int y)
    {
        if (game.Connected || stamps(index) is not { } stamp) return;
        for (int column = 0; column < stamp.Width; column++)
            for (int row = 0; row < stamp.Height; row++)
                if (column + x is >= 0 and < LevelSide && row + y is >= 0 and < LevelSide)
                    game.SetTile(column + x + (row + y) * LevelSide, stamp.Tiles[row * stamp.Width + column]);
    }
}

/// <summary>What triggeraction asks of the game and of a server.</summary>
public interface ITriggerTarget
{
    void Trigger(string action, string parameters, double x, double y, int weapon, int mode);
    void Send(ScriptNpc? source, string action, double x, double y, string parameters);
}

/// <summary>Script commands that act through the player: triggering actions and moving the NPC into the inventory.</summary>
public static class ScriptPlayerActions
{
    private const int NoWeapon = -1, ScriptedTrigger = 1, LevelTiles = 64;

    /// <summary>triggeraction; a server is told the place relative to the player's level (original 0x4EC79C).</summary>
    public static void TriggerAction(ITriggerTarget target, ScriptNpc npc, int weapon, double x, double y, string action, string parameters, (int Column, int Row)? server)
    {
        action = ScriptScenes.Trim(action);
        parameters = ScriptScenes.Trim(parameters);
        target.Trigger(action, parameters, x, y, npc.IsWeapon ? weapon : NoWeapon, ScriptedTrigger);
        if (server is { } level) target.Send(npc.IsWeapon ? null : npc, action, x - level.Column * LevelTiles, y - level.Row * LevelTiles, parameters);
    }

    /// <summary>toinventory: a level's NPC becomes a named item; offline it leaves the level and stops its script, on a server a copy is taken (original 0x4ECD34).</summary>
    public static void ToInventory<T>(bool locked, bool inLevel, Func<bool> npcInLevel, Func<string> name, Action<string> setFlag, bool server, Func<T> copy, T npc, Action<T, string> rename, IList<T> inventory, Action<T> detach, ScriptFlow flow)
    {
        if (locked || !inLevel || !npcInLevel()) return;
        string title = name();
        setFlag(title);
        T item = server ? copy() : npc;
        rename(item, title);
        inventory.Add(item);
        if (server) return;
        detach(item);
        flow.Stopped = true;
    }
}

/// <summary>Script conditions answered from the game's flag lists.</summary>
public static class ScriptQueries
{
    /// <summary>isthisflagset: one when the running NPC's list has the name (original 0x4F1570).</summary>
    public static double IsThisFlagSet(Func<bool> npcHasIt) => npcHasIt() ? 1 : 0;

    /// <summary>isplayerflagset: one when the shared list or else the level's list has the name (original 0x4F15B0).</summary>
    public static double IsPlayerFlagSet(Func<int> sharedIndex, Func<bool> levelHasIt) => sharedIndex() >= 0 || levelHasIt() ? 1 : 0;
}

/// <summary>A script word the original registers: its name, what it takes and the address of what runs it in the original.</summary>
public readonly record struct ScriptWord(string Name, string Takes, int Address, int Group, string Text = "")
{
    /// <summary>The kind of command, which says how the compiler reads its parameters.</summary>
    public int Kind { get; init; }

    /// <summary>The command's flags.</summary>
    public int Flags { get; init; }
}

/// <summary>The commands, operations and functions of the script language as the original registers them (generated by csharp/oracle/gen_script_registry.py).</summary>
public static class ScriptRegistry
{
    public static readonly ScriptWord[] Commands =
    {
        new("say ", "R", 0x4EB38C, 0x592200),
        new("lay ", "I", 0x4EBFF8, 0x592200),
        new("take ", "I", 0x4EC1F8, 0x592200),
        new("hurt ", "R", 0x4ECF98, 0x592200),
        new("set ", "M", 0x4F0D6C, 0x592200),
        new("if", "", 0x4F1010, 0x592200) { Kind = 1, Flags = 15 },
        new("play ", "F", 0x4EDCDC, 0x592200) { Kind = 0, Flags = 4 },
        new("unset ", "M", 0x4F0DB8, 0x592200),
        new("setgif ", "F", 0x4EDD00, 0x592200) { Kind = 0, Flags = 9 },
        new("removecompus", "", 0x4EDF84, 0x592200),
        new("setlevel ", "M", 0x4EDFC8, 0x592200),
        new("setskincolor", "C", 0x4F1318, 0x592200),
        new("setcoatcolor", "C", 0x4F1338, 0x592200),
        new("setsleevecolor", "C", 0x4F1358, 0x592200),
        new("setshoecolor", "C", 0x4F1378, 0x592200),
        new("setbeltcolor", "C", 0x4F1398, 0x592200),
        new("setplayerdir", "D", 0x4EE0F8, 0x592200),
        new("putcomp", "BRR", 0x4ECE64, 0x592200),
        new("takeplayercarry", "", 0x4ED0E0, 0x592200),
        new("dontblocklocal", "", 0x4F0714, 0x592200) { Kind = 0, Flags = 8 },
        new("drawoverplayer", "", 0x4F0E04, 0x592200) { Kind = 0, Flags = 9 },
        new("enableweapons", "", 0x4F0E14, 0x592200),
        new("disableweapons", "", 0x4F0E24, 0x592200),
        new("shootarrow", "D", 0x4EE3A8, 0x592200),
        new("shootfireball", "D", 0x4EE3B0, 0x592200),
        new("shootfireblast", "D", 0x4EE3BC, 0x592200),
        new("shootnuke", "D", 0x4EE3C8, 0x592200),
        new("putbomb", "RRR", 0x4EE3D4, 0x592200),
        new("putexplosion ", "RRR", 0x4EE444, 0x592200),
        new("putleaps", "RRR", 0x4EE53C, 0x592200) { Kind = 0, Flags = 4 },
        new("shootball", "", 0x4EBDD8, 0x592200),
        new("timershow", "", 0x4F0E34, 0x592200),
        new("toinventory", "S", 0x4ECD34, 0x592200),
        new("followplayer", "", 0x4EE660, 0x592200),
        new("else", "", 0x0, 0x592200) { Kind = 2, Flags = 15 },
        new("openurl ", "M", 0x4EEF08, 0x592200),
        new("seturllevel", "M", 0x0, 0x592200),
        new("stopmidi", "", 0x4F0CE4, 0x592200) { Kind = 0, Flags = 4 },
        new("blockagainlocal", "", 0x4F06BC, 0x592200),
        new("drawunderplayer", "", 0x4F0CEC, 0x592200) { Kind = 0, Flags = 9 },
        new("puthorse", "MRR", 0x4EE6D0, 0x592200),
        new("canbecarried", "", 0x4F12B8, 0x592200),
        new("cannotbecarried", "", 0x4F12C8, 0x592200),
        new("noplayerkilling", "", 0x4F0CFC, 0x592200),
        new("canbepushed", "", 0x4F12D8, 0x592200),
        new("cannotbepushed", "", 0x4F12E8, 0x592200),
        new("canbepulled", "", 0x4F12F8, 0x592200),
        new("cannotbepulled", "", 0x4F1308, 0x592200),
        new("message", "S", 0x4F00A4, 0x592200) { Kind = 0, Flags = 9 },
        new("setsword", "MR", 0x4F0108, 0x592200),
        new("setshield", "MR", 0x4F017C, 0x592200),
        new("putnewcomp", "BRRMR", 0x4ED13C, 0x592200),
        new("putnpc2", "RRS", 0x0, 0x592200),
        new("destroy", "", 0x4EFDF8, 0x592200),
        new("freezeplayer", "R", 0x4EE780, 0x592200),
        new("sethead", "F", 0x4F0D18, 0x592200),
        new("toweapons", "M", 0x4EBB6C, 0x592200),
        new("showimg2", "RMRRR", 0x4EB27C, 0x592200) { Kind = 0, Flags = 12 },
        new("hideimgs", "RR", 0x4ED338, 0x592200) { Kind = 0, Flags = 12 },
        new("hideimg", "R", 0x4ED2C8, 0x592200) { Kind = 0, Flags = 12 },
        new("hidesword", "R", 0x4EFE54, 0x592200),
        new("for", "", 0x4F0E44, 0x592200) { Kind = 3, Flags = 15 },
        new("hitcompu", "RRRR", 0x4ED3F8, 0x592200),
        new("hitplayer", "RRRR", 0x4EB978, 0x592200),
        new("setbow", "S", 0x4F01F0, 0x592200),
        new("updateboard", "RRRR", 0x4EE828, 0x592200),
        new("putobject", "ORR", 0x4ED50C, 0x592200),
        new("setarray", "RR", 0x4EFD44, 0x592200) { Kind = 0, Flags = 15 },
        new("sleep", "R", 0x4ED6A8, 0x592200) { Kind = 0, Flags = 4 },
        new("while", "", 0x4F0E44, 0x592200) { Kind = 4, Flags = 15 },
        new("hideplayer", "R", 0x4EFD84, 0x592200),
        new("timereverywhere", "", 0x4F0368, 0x592200) { Kind = 0, Flags = 4 },
        new("setminimap", "FFRR", 0x4F02E8, 0x592200) { Kind = 0, Flags = 8 },
        new("setmap", "FFRR", 0x4F0268, 0x592200) { Kind = 0, Flags = 9 },
        new("showcharacter", "", 0x4ED7CC, 0x592200) { Kind = 0, Flags = 9 },
        new("setplayerprop", "MS", 0x4F0734, 0x592200),
        new("setcharprop", "MS", 0x4F07A0, 0x592200) { Kind = 0, Flags = 9 },
        new("showfile", "F", 0x0, 0x592200),
        new("setstring", "SS", 0x4F080C, 0x592200) { Kind = 0, Flags = 5 },
        new("setbackpal", "F", 0x4EB764, 0x592200) { Kind = 0, Flags = 9 },
        new("setletters", "F", 0x4EFB50, 0x592200) { Kind = 0, Flags = 8 },
        new("setgifpart", "FRRRR", 0x4EDD90, 0x592200) { Kind = 0, Flags = 9 },
        new("setfocus", "RR", 0x4EFBF0, 0x592200),
        new("resetfocus", "", 0x4EFC4C, 0x592200),
        new("setbody", "F", 0x4EFCA8, 0x592200),
        new("carryobject", "L", 0x4EFADC, 0x592200) { Kind = 0, Flags = 1 },
        new("throwcarry", "", 0x4ED810, 0x592200),
        new("showlocal", "", 0x4F0470, 0x592200) { Kind = 0, Flags = 8 },
        new("hidelocal", "", 0x4F0578, 0x592200) { Kind = 0, Flags = 8 },
        new("dontblock", "", 0x4F06E8, 0x592200) { Kind = 0, Flags = 8 },
        new("blockagain", "", 0x4F0684, 0x592200) { Kind = 0, Flags = 8 },
        new("setbacktile", "R", 0x4EDB18, 0x592200) { Kind = 0, Flags = 15 },
        new("takeplayerhorse", "", 0x4F0670, 0x592200),
        new("removebomb", "R", 0x4EE8E0, 0x592200),
        new("removearrow", "R", 0x4EE974, 0x592200),
        new("removeitem", "R", 0x4EE9E8, 0x592200),
        new("removeexplo", "R", 0x4EEA7C, 0x592200),
        new("removehorse", "R", 0x4EEAF8, 0x592200),
        new("explodebomb", "R", 0x4EEB8C, 0x592200),
        new("reflectarrow", "R", 0x4EC3E0, 0x592200),
        new("lay2", "IRR", 0x4EEBE4, 0x592200),
        new("take2", "R", 0x4ED8F0, 0x592200),
        new("takehorse", "R", 0x4ED9FC, 0x592200),
        new("playlooped", "F", 0x4EDCF4, 0x592200) { Kind = 0, Flags = 12 },
        new("stopsound", "F", 0x4F08A0, 0x592200) { Kind = 0, Flags = 12 },
        new("changeimgpart", "RRRRR", 0x4ECC20, 0x592200) { Kind = 0, Flags = 4 },
        new("setlevel2", "MRR", 0x4EE064, 0x592200),
        new("hitnpc", "RRRR", 0x4EFA58, 0x592200),
        new("canwarp2", "", 0x0, 0x592200),
        new("setani", "SS", 0x4EF8A0, 0x592200),
        new("setcharani", "SS", 0x4EF960, 0x592200) { Kind = 0, Flags = 9 },
        new("callnpc", "RS", 0x4ECB38, 0x592200),
        new("say2", "S", 0x4EB444, 0x592200),
        new("break", "", 0x4F0EC8, 0x592200) { Kind = 5, Flags = 15 },
        new("continue", "", 0x4F0F1C, 0x592200) { Kind = 5, Flags = 15 },
        new("callweapon", "RS", 0x4ECA24, 0x592200),
        new("spyfire", "RR", 0x4EECB0, 0x592200),
        new("function", "", 0x0, 0x592200) { Kind = 6, Flags = 15 },
        new("return", "", 0x4F0FB8, 0x592200) { Kind = 0, Flags = 15 },
        new("changeimgvis", "RR", 0x4EB4BC, 0x592200) { Kind = 0, Flags = 4 },
        new("setimg ", "F", 0x4EDD00, 0x592200) { Kind = 0, Flags = 9 },
        new("setimgpart", "FRRRR", 0x4EDD90, 0x592200) { Kind = 0, Flags = 9 },
        new("drawovertrees", "", 0x4F1054, 0x592200) { Kind = 0, Flags = 1 },
        new("putexplosion2", "RRRR", 0x4EC8D8, 0x592200),
        new("showstats", "R", 0x4EFEEC, 0x592200),
        new("canwarp", "", 0x0, 0x592200),
        new("setshape ", "RRR", 0x4EEDA8, 0x592200) { Kind = 0, Flags = 9 },
        new("seteffect ", "RRRR", 0x4EEE1C, 0x592200) { Kind = 0, Flags = 8 },
        new("setcoloreffect", "RRRR", 0x4EF7BC, 0x592200) { Kind = 0, Flags = 10 },
        new("setzoomeffect", "R", 0x4EF828, 0x592200) { Kind = 0, Flags = 10 },
        new("drawaslight", "", 0x4F1044, 0x592200) { Kind = 0, Flags = 9 },
        new("changeimgcolors", "RRRRR", 0x4EFF20, 0x592200) { Kind = 0, Flags = 4 },
        new("changeimgzoom", "RR", 0x4EFFB0, 0x592200) { Kind = 0, Flags = 4 },
        new("setgender", "S", 0x4F0900, 0x592200),
        new("setchargender", "S", 0x4F0990, 0x592200) { Kind = 0, Flags = 9 },
        new("join", "S", 0x0, 0x592200),
        new("freezeplayer2", "", 0x0, 0x592200),
        new("unfreezeplayer", "", 0x0, 0x592200),
        new("enabledefmovement", "", 0x4F0A20, 0x592200),
        new("disabledefmovement", "", 0x4F0A50, 0x592200),
        new("setmusicvolume", "RR", 0x4F0A80, 0x592200) { Kind = 0, Flags = 12 },
        new("openurl2 ", "MRR", 0x4EEF5C, 0x592200),
        new("hitobjects", "RRR", 0x4EEE64, 0x592200),
        new("tokenize ", "S", 0x4EF68C, 0x592200) { Kind = 0, Flags = 4 },
        new("tokenize2", "SS", 0x4EF710, 0x592200) { Kind = 0, Flags = 4 },
        new("triggeraction", "RRSS", 0x4EC79C, 0x592200),
        new("move ", "RRRR", 0x4EEFD8, 0x592200),
        new("addtiledef ", "SSR", 0x4F0AA8, 0x592200) { Kind = 0, Flags = 15 },
        new("addtiledef2", "SSRR", 0x4F0B3C, 0x592200) { Kind = 0, Flags = 15 },
        new("removetiledefs", "S", 0x4F0BE8, 0x592200) { Kind = 0, Flags = 15 },
        new("replaceani", "MM", 0x4EF5FC, 0x592200),
        new("attachplayertoobj", "RR", 0x4EF038, 0x592200),
        new("setshape2", "RRR", 0x4EB570, 0x592200) { Kind = 0, Flags = 9 },
        new("detachplayer", "", 0x4F0C34, 0x592200),
        new("enableselectweapons", "", 0x4F0C50, 0x592200),
        new("disableselectweapons", "", 0x4F0C60, 0x592200),
        new("setbacktile2", "RRRRR", 0x4EDB1C, 0x592200) { Kind = 0, Flags = 15 },
        new("setz ", "RRRRRRRR", 0x4EF514, 0x592200) { Kind = 0, Flags = 9 },
        new("updateterrain", "", 0x4F0C74, 0x592200) { Kind = 0, Flags = 9 },
        new("loadmap", "S", 0x4F0C84, 0x592200) { Kind = 0, Flags = 15 },
        new("addstring", "SS", 0x4F10A0, 0x592200),
        new("insertstring", "SRS", 0x4F1104, 0x592200),
        new("removestring", "SS", 0x4F117C, 0x592200),
        new("deletestring", "SR", 0x4F11E0, 0x592200),
        new("play2 ", "FRRR", 0x4EDCE8, 0x592200) { Kind = 0, Flags = 12 },
        new("shoot ", "RRRRRRSS", 0x4EF0C8, 0x592200),
        new("replacestring", "SRS", 0x4F1240, 0x592200),
        new("savelog2", "MS", 0x0, 0x592200) { Kind = 0, Flags = 8 },
        new("setcursor ", "R", 0x4EF1F4, 0x592200),
        new("setcursor2", "F", 0x4EF228, 0x592200),
        new("wraptext ", "RSS", 0x4EF2C4, 0x592200) { Kind = 0, Flags = 12 },
        new("setshootparams ", "S", 0x4F0620, 0x592200),
        new("wraptext2 ", "RRSS", 0x4EF37C, 0x592200) { Kind = 0, Flags = 12 },
        new("serverwarp", "S", 0x4F0378, 0x592200),
        new("disablepause", "", 0x4F1058, 0x592200),
        new("enablepause", "", 0x4F106C, 0x592200),
        new("disablemap", "", 0x4F107C, 0x592200),
        new("enablemap", "", 0x4F1090, 0x592200),
        new("showimg", "RMRR", 0x4EB270, 0x592200) { Kind = 0, Flags = 12 },
        new("seteffectmode", "R", 0x4EF850, 0x592200) { Kind = 0, Flags = 10 },
        new("changeimgmode", "RR", 0x4F001C, 0x592200) { Kind = 0, Flags = 12 },
        new("with", "", 0x0, 0x592200) { Kind = 7, Flags = 15 },
        new("showpoly2", "RR", 0x4EB2B8, 0x592200) { Kind = 0, Flags = 12 },
        new("showani2", "RRRRRS", 0x4EB298, 0x592200) { Kind = 0, Flags = 12 },
        new("showtext2", "RRRRSSS", 0x4EB2D8, 0x592200) { Kind = 0, Flags = 12 },
        new("sendtonc", "S", 0x0, 0x592200),
        new("sendtorc", "S", 0x0, 0x592200),
        new("setpm", "S", 0x0, 0x592200),
        new("sendpm", "S", 0x0, 0x592200),
        new("sendrpgmessage", "S", 0x0, 0x592200),
        new("savelog", "S", 0x4F05C0, 0x592200),
        new("putnpc", "QQRR", 0x4EC568, 0x592200),
        new("showpoly", "RR", 0x4EB2A8, 0x592200) { Kind = 0, Flags = 12 },
        new("showani", "RRRRS", 0x4EB288, 0x592200) { Kind = 0, Flags = 12 },
        new("showtext", "RRRSSS", 0x4EB2C8, 0x592200) { Kind = 0, Flags = 12 },
        new("enablefeatures", "R", 0x4EF488, 0x592200),
        new("show", "", 0x4F03F4, 0x592200) { Kind = 0, Flags = 8 },
        new("hide", "", 0x4F0538, 0x592200) { Kind = 0, Flags = 8 },
        new("callfunction", "", 0x4F0F70, 0x0) { Kind = 8, Flags = 15 },
        new("jump", "", 0x4F1038, 0x0) { Kind = 9, Flags = 15 },
        new("assign", "", 0x55C160, 0x0) { Kind = 10, Flags = 15 },
        new("endif", "", 0x0, 0x0) { Kind = 0, Flags = 15 },
    };

    public static readonly ScriptWord[] Operations =
    {
        new("add", "", 0x4F13B8, 0x0),
        new("subtract", "", 0x4F13E4, 0x0),
        new("multiply", "", 0x4F1410, 0x0),
        new("divide", "", 0x4F143C, 0x0),
        new("mod", "", 0x4F1488, 0x0),
        new("power", "", 0x4F14BC, 0x0),
        new("level var", "", 0x4F14F0, 0x0),
        new("this var", "", 0x4F14F0, 0x0),
        new("isthisflagset", "", 0x4F1570, 0x0),
        new("isplayerflagset", "", 0x4F15B0, 0x0),
        new("bool not", "", 0x4F1604, 0x0),
        new("bool or", "", 0x4F1640, 0x0),
        new("bool and", "", 0x4F1690, 0x0),
        new("in array", "", 0x4F16E0, 0x0),
        new("query", "", 0x4F17C8, 0x0),
        new("in range0", "", 0x4F190C, 0x0),
        new("in range1", "", 0x4F1920, 0x0),
        new("in range2", "", 0x4F1938, 0x0),
        new("in range3", "", 0x4F1950, 0x0),
        new("==", "", 0x4F1A64, 0x592208),
        new("!=", "", 0x4F1AA0, 0x592208),
        new("<=", "", 0x4F1ADC, 0x592208),
        new("=<", "", 0x4F1ADC, 0x592208),
        new(">=", "", 0x4F1B28, 0x592208),
        new("=>", "", 0x4F1B28, 0x592208),
        new("<>", "", 0x4F1AA0, 0x592208),
        new("<", "", 0x4F1B78, 0x592208),
        new(">", "", 0x4F1BC8, 0x592208),
        new("=", "", 0x4F1A64, 0x592208),
        new("board", "[R]", 0x4F1968, 0x592204),
        new("strtofloat", "(S)", 0x4F19DC, 0x592204),
        new("nwday", "", 0x4F7090, 0x592204),
        new("nwweek", "", 0x4F70B0, 0x592204),
        new("nwyear", "", 0x4F70E4, 0x592204),
        new("nwweekday", "", 0x4F70F8, 0x592204),
        new("nwmonth", "", 0x4F7120, 0x592204),
        new("nwtime", "", 0x4F7140, 0x592204),
        new("nwhour", "", 0x4F7168, 0x592204),
        new("nwmin", "", 0x4F717C, 0x592204),
        new("timevar", "", 0x4F1C14, 0x592204),
        new("tiles", "[R,R]", 0x4F1C70, 0x592204),
        new("groundheights", "[R]", 0x4F1D00, 0x592204),
        new("gravity", "", 0x4F1D4C, 0x592204),
        new("focusx", "", 0x4F1D7C, 0x592204),
        new("focusy", "", 0x4F1DD0, 0x592204),
        new("downloadpos", "", 0x4F1E64, 0x592204),
        new("visible", "", 0x4F1EC4, 0x592204),
        new("carrying", "", 0x4F1EF8, 0x592204),
        new("carriesbush", "", 0x4F55F8, 0x592204),
        new("carriessign", "", 0x4F5630, 0x592204),
        new("carriesvase", "", 0x4F5668, 0x592204),
        new("carriesstone", "", 0x4F56A0, 0x592204),
        new("carriesblackstone", "", 0x4F56D8, 0x592204),
        new("carriesnpc", "", 0x4F1F2C, 0x592204),
        new("peltwithbush", "", 0x4F5710, 0x592204),
        new("peltwithsign", "", 0x4F5750, 0x592204),
        new("peltwithvase", "", 0x4F5790, 0x592204),
        new("peltwithstone", "", 0x4F57D0, 0x592204),
        new("peltwithblackstone", "", 0x4F5810, 0x592204),
        new("peltwithnpc", "", 0x4F1F60, 0x592204),
        new("weaponsenabled", "", 0x4F1FA8, 0x592204),
        new("followsplayer", "", 0x4F1FDC, 0x592204),
        new("isweapon", "", 0x4F201C, 0x592204),
        new("wasshooted", "", 0x4F2050, 0x592204),
        new("shotbyplayer", "", 0x4F2098, 0x592204),
        new("shotbybaddy", "", 0x4F20E8, 0x592204),
        new("playeronhorse", "", 0x4F2138, 0x592204),
        new("playerswimming", "", 0x4F216C, 0x592204),
        new("canspin", "", 0x4F21A0, 0x592204),
        new("issparringzone", "", 0x4F21D4, 0x592204),
        new("nopkzone", "", 0x4F2210, 0x592204),
        new("playerhurted", "", 0x4F2254, 0x592204),
        new("isleader", "", 0x4F2298, 0x592204),
        new("isfocused", "", 0x4F1E24, 0x592204),
        new("playerismale", "", 0x4F22D4, 0x592204),
        new("playerisfemale", "", 0x4F2308, 0x592204),
        new("playerreading", "", 0x4F233C, 0x592204),
        new("playermap", "", 0x4F237C, 0x592204),
        new("playerpaused", "", 0x4F23BC, 0x592204),
        new("isonmap", "", 0x4F243C, 0x592204),
        new("lighteffectsenabled", "", 0x4F2470, 0x592204),
        new("playerattached", "", 0x4F249C, 0x592204),
        new("playeronline", "", 0x4F24D4, 0x592204),
        new("leftmousebutton", "", 0x4F2500, 0x592204),
        new("middlemousebutton", "", 0x4F2534, 0x592204),
        new("rightmousebutton", "", 0x4F2568, 0x592204),
        new("compsdead", "", 0x4F259C, 0x592204),
        new("compuscount", "", 0x4F5444, 0x592204),
        new("playerscount", "", 0x4F5478, 0x592204),
        new("bombscount", "", 0x4F54A4, 0x592204),
        new("arrowscount", "", 0x4F54D8, 0x592204),
        new("itemscount", "", 0x4F550C, 0x592204),
        new("exploscount", "", 0x4F5540, 0x592204),
        new("horsescount", "", 0x4F5578, 0x592204),
        new("npcscount", "", 0x4F55AC, 0x592204),
        new("signscount", "", 0x4F55C4, 0x592204),
        new("selectedsword", "", 0x4F7190, 0x592204),
        new("selectedweapon", "", 0x4F71AC, 0x592204),
        new("screenwidth", "", 0x4F71C8, 0x592204),
        new("screenheight", "", 0x4F71E4, 0x592204),
        new("tokenscount", "", 0x4F7200, 0x592204),
        new("paramscount", "", 0x4F7224, 0x592204),
        new("actionplayer", "", 0x4F3FD4, 0x592204),
        new("weaponscount", "", 0x4F7248, 0x592204),
        new("levelorgx", "", 0x4F4048, 0x592204),
        new("levelorgy", "", 0x4F40BC, 0x592204),
        new("waterheight", "", 0x4F7268, 0x592204),
        new("mousex", "", 0x4F7284, 0x592204),
        new("mousey", "", 0x4F72A0, 0x592204),
        new("mousebuttons", "", 0x4F4130, 0x592204),
        new("mousescreenx", "", 0x4F4184, 0x592204),
        new("mousescreeny", "", 0x4F41C4, 0x592204),
        new("mousewheeldelta", "", 0x4F4204, 0x592204),
        new("random", "(R,R)", 0x4F25DC, 0x592204),
        new("sin", "(R)", 0x4F261C, 0x592204),
        new("cos", "(R)", 0x4F263C, 0x592204),
        new("arctan", "(R)", 0x4F265C, 0x592204),
        new("int", "(R)", 0x4F267C, 0x592204),
        new("abs", "(R)", 0x4F26AC, 0x592204),
        new("arraylen", "(R)", 0x4F26C8, 0x592204),
        new("testcompu", "(R,R)", 0x4F2710, 0x592204),
        new("testplayer", "(R,R)", 0x4F2868, 0x592204),
        new("testbomb", "(R,R)", 0x4F4CD8, 0x592204),
        new("testitem", "(R,R)", 0x4F4D6C, 0x592204),
        new("testexplo", "(R,R)", 0x4F4E00, 0x592204),
        new("testhorse", "(R,R)", 0x4F4E94, 0x592204),
        new("testnpc", "(R,R)", 0x4F4F28, 0x592204),
        new("testsign", "(R,R)", 0x4F4FE4, 0x592204),
        new("tiletype", "(R,R)", 0x4F29DC, 0x592204),
        new("onwall", "(R,R)", 0x4F2CCC, 0x592204),
        new("musicpos", "", 0x4F4338, 0x592204),
        new("musiclen", "", 0x4F434C, 0x592204),
        new("playersays", "(S)", 0x4F527C, 0x0),
        new("playersays", "(R,S)", 0x4F527C, 0x0),
        new("playersays2", "(S)", 0x4F5290, 0x0),
        new("playersays2", "(R,S)", 0x4F5290, 0x592204),
        new("strequals", "(S,S)", 0x4F2D28, 0x592204),
        new("strcontains", "(S,S)", 0x4F2DD4, 0x592204),
        new("hasweapon", "(S)", 0x4F2F40, 0x592204),
        new("onwater", "(R,R)", 0x4F2FF4, 0x592204),
        new("keydown", "(R)", 0x4F3084, 0x592204),
        new("startswith", "(S,S)", 0x4F3114, 0x592204),
        new("indexof", "(S,S)", 0x4F31C4, 0x592204),
        new("strlen", "(S)", 0x4F326C, 0x592204),
        new("textwidth", "(R,S,S,S)", 0x4F32E0, 0x592204),
        new("textheight", "(R,S,S)", 0x4F3404, 0x592204),
        new("onmapx", "(S)", 0x4F52A4, 0x592204),
        new("onmapy", "(S)", 0x4F5374, 0x592204),
        new("vecx", "(R)", 0x4F3510, 0x592204),
        new("vecy", "(R)", 0x4F3554, 0x592204),
        new("getz", "(R,R)", 0x4F3598, 0x592204),
        new("ascii", "(S)", 0x4F35CC, 0x592204),
        new("sarraylen", "(S)", 0x4F3650, 0x592204),
        new("lindexof", "(S,S)", 0x4F36B0, 0x592204),
        new("getangle", "(R,R)", 0x4F3734, 0x592204),
        new("getflagkeys", "(S)", 0x4F3818, 0x592204),
        new("imgwidth", "(S)", 0x4F39D4, 0x592204),
        new("imgheight", "(S)", 0x4F3A54, 0x592204),
        new("keycode", "(S)", 0x4F3AD4, 0x592204),
        new("keydown2", "(R,R)", 0x4F3B60, 0x592204),
        new("getdir", "(R,R)", 0x4F3CD4, 0x592204),
        new("exp", "(R)", 0x4F3D70, 0x592204),
        new("log", "(R,R)", 0x4F3DC0, 0x592204),
        new("min", "(R,R)", 0x4F3E28, 0x592204),
        new("max", "(R,R)", 0x4F3E5C, 0x592204),
        new("aindexof", "(R,R)", 0x4F3E90, 0x592204),
        new("worldx", "(R,R)", 0x4F3ED8, 0x592204),
        new("worldy", "(R,R)", 0x4F3F0C, 0x592204),
        new("screenx", "(R,R)", 0x4F3F58, 0x592204),
        new("screeny", "(R,R)", 0x4F3F90, 0x592204),
        new("compus", "[R]N", 0x4F657C, 0x592204, ".x"),
        new("compus", "[R]N", 0x4F65E8, 0x592204, ".y"),
        new("compus", "[R]N", 0x4F6654, 0x592204, ".type"),
        new("compus", "[R]N", 0x4F66BC, 0x592204, ".dir"),
        new("compus", "[R]N", 0x4F6724, 0x592204, ".headdir"),
        new("compus", "[R]N", 0x4F678C, 0x592204, ".power"),
        new("compus", "[R]N", 0x4F67F4, 0x592204, ".mode"),
        new("bombs", "[R]N", 0x4F5920, 0x592204, ".x"),
        new("bombs", "[R]N", 0x4F598C, 0x592204, ".y"),
        new("bombs", "[R]N", 0x4F59F8, 0x592204, ".power"),
        new("bombs", "[R]N", 0x4F5A60, 0x592204, ".time"),
        new("arrows", "[R]N", 0x4F5EF0, 0x592204, ".x"),
        new("arrows", "[R]N", 0x4F5F5C, 0x592204, ".y"),
        new("arrows", "[R]N", 0x4F5FC8, 0x592204, ".dir"),
        new("arrows", "[R]N", 0x4F60D8, 0x592204, ".dx"),
        new("arrows", "[R]N", 0x4F6144, 0x592204, ".dy"),
        new("arrows", "[R]N", 0x4F61B0, 0x592204, ".type"),
        new("arrows", "[R]N", 0x4F6218, 0x592204, ".from"),
        new("items", "[R]N", 0x4F5AD0, 0x592204, ".x"),
        new("items", "[R]N", 0x4F5B3C, 0x592204, ".y"),
        new("items", "[R]N", 0x4F5BA8, 0x592204, ".type"),
        new("items", "[R]N", 0x4F5C40, 0x592204, ".time"),
        new("explos", "[R]N", 0x4F5CB0, 0x592204, ".x"),
        new("explos", "[R]N", 0x4F5D24, 0x592204, ".y"),
        new("explos", "[R]N", 0x4F5D98, 0x592204, ".power"),
        new("explos", "[R]N", 0x4F5E04, 0x592204, ".time"),
        new("explos", "[R]N", 0x4F5E7C, 0x592204, ".dir"),
        new("horses", "[R]N", 0x4F6280, 0x592204, ".x"),
        new("horses", "[R]N", 0x4F62EC, 0x592204, ".y"),
        new("horses", "[R]N", 0x4F6358, 0x592204, ".dir"),
        new("horses", "[R]N", 0x4F63C0, 0x592204, ".bushes"),
        new("horses", "[R]N", 0x4F6430, 0x592204, ".bombs"),
        new("horses", "[R]N", 0x4F64A0, 0x592204, ".bombpower"),
        new("horses", "[R]N", 0x4F6508, 0x592204, ".type"),
        new("x", "", 0x4F685C, 0x592204),
        new("y", "", 0x4F68C4, 0x592204),
        new("width", "", 0x4F692C, 0x592204),
        new("height", "", 0x4F699C, 0x592204),
        new("rupees", "", 0x4F6A0C, 0x592204),
        new("darts", "", 0x4F6A68, 0x592204),
        new("bombs", "", 0x4F6AC4, 0x592204),
        new("hp", "", 0x4F6B20, 0x592204),
        new("hearts", "", 0x4F6B20, 0x592204),
        new("timeout", "", 0x4F6B78, 0x592204),
        new("glovepower", "", 0x4F6BDC, 0x592204),
        new("swordpower", "", 0x4F6C38, 0x592204),
        new("shieldpower", "", 0x4F6C94, 0x592204),
        new("hurtdx", "", 0x4F6CF0, 0x592204),
        new("hurtdy", "", 0x4F6D54, 0x592204),
        new("id", "", 0x4F6DB8, 0x592204),
        new("save", "[2]", 0x4F6E14, 0x592204),
        new("dir", "", 0x4F6EA8, 0x592204),
        new("sprite", "", 0x4F6F10, 0x592204),
        new("ap", "", 0x4F6F78, 0x592204),
        new("z", "", 0x4F6FE0, 0x592204),
        new("anistep", "", 0x4F7038, 0x592204),
        new("getnpc", "(S)", 0x0, 0x592204),
        new("npcs", "[R]", 0x0, 0x592204),
        new("npcs", "[R]N", 0x4F685C, 0x592204, ".x"),
        new("npcs", "[R]N", 0x4F68C4, 0x592204, ".y"),
        new("npcs", "[R]N", 0x4F692C, 0x592204, ".width"),
        new("npcs", "[R]N", 0x4F699C, 0x592204, ".height"),
        new("npcs", "[R]N", 0x4F6A0C, 0x592204, ".rupees"),
        new("npcs", "[R]N", 0x4F6A68, 0x592204, ".darts"),
        new("npcs", "[R]N", 0x4F6AC4, 0x592204, ".bombs"),
        new("npcs", "[R]N", 0x4F6B20, 0x592204, ".hp"),
        new("npcs", "[R]N", 0x4F6B20, 0x592204, ".hearts"),
        new("npcs", "[R]N", 0x4F6B78, 0x592204, ".timeout"),
        new("npcs", "[R]N", 0x4F6BDC, 0x592204, ".glovepower"),
        new("npcs", "[R]N", 0x4F6C38, 0x592204, ".swordpower"),
        new("npcs", "[R]N", 0x4F6C94, 0x592204, ".shieldpower"),
        new("npcs", "[R]N", 0x4F6CF0, 0x592204, ".hurtdx"),
        new("npcs", "[R]N", 0x4F6D54, 0x592204, ".hurtdy"),
        new("npcs", "[R]N", 0x4F6DB8, 0x592204, ".id"),
        new("npcs", "[R]N[R]", 0x4F6E14, 0x592204, ".save"),
        new("npcs", "[R]N", 0x4F6EA8, 0x592204, ".dir"),
        new("npcs", "[R]N", 0x4F6F10, 0x592204, ".sprite"),
        new("npcs", "[R]N", 0x4F6F78, 0x592204, ".ap"),
        new("npcs", "[R]N", 0x4F6FE0, 0x592204, ".z"),
        new("npcs", "[R]N", 0x4F7038, 0x592204, ".anistep"),
        new("signs", "[R]N", 0x4F5850, 0x592204, ".x"),
        new("signs", "[R]N", 0x4F58B8, 0x592204, ".y"),
        new("playerx", "", 0x4F4228, 0x592204),
        new("playery", "", 0x4F42B0, 0x592204),
        new("playerrupees", "", 0x4F4360, 0x592204),
        new("playerdarts", "", 0x4F43C8, 0x592204),
        new("playerbombs", "", 0x4F4430, 0x592204),
        new("playerhp", "", 0x4F4498, 0x592204),
        new("playermaxhp", "", 0x4F44F4, 0x592204),
        new("playerhearts", "", 0x4F4498, 0x592204),
        new("playerfullhearts", "", 0x4F44F4, 0x592204),
        new("playerdir", "", 0x4F455C, 0x592204),
        new("playerglovepower", "", 0x4F45D0, 0x592204),
        new("playerbombpower", "", 0x0, 0x592204),
        new("playershootpower", "", 0x0, 0x592204),
        new("playerswordpower", "", 0x4F4638, 0x592204),
        new("playershieldpower", "", 0x4F46A0, 0x592204),
        new("playerheadset", "", 0x4F4708, 0x592204),
        new("playersprite", "", 0x4F4778, 0x592204),
        new("playerid", "", 0x4F48D4, 0x592204),
        new("playersaysnumber", "", 0x4F4944, 0x592204),
        new("playermp", "", 0x4F499C, 0x592204),
        new("playerap", "", 0x4F4A04, 0x592204),
        new("playerhurtdx", "", 0x4F4A6C, 0x592204),
        new("playerhurtdy", "", 0x4F4AD0, 0x592204),
        new("playerfreezetime", "", 0x4F4B34, 0x592204),
        new("playerhurtpower", "", 0x4F4BB8, 0x592204),
        new("playerattachid", "", 0x4F4C1C, 0x592204),
        new("playerattachtype", "", 0x4F4C70, 0x592204),
        new("playerz", "", 0x4F4844, 0x592204),
        new("playeranistep", "", 0x4F488C, 0x592204),
        new("getplayer", "(S)", 0x0, 0x592204),
        new("players", "[R]", 0x0, 0x592204),
        new("players", "[R]N", 0x4F4228, 0x592204, ".x"),
        new("players", "[R]N", 0x4F42B0, 0x592204, ".y"),
        new("players", "[R]N", 0x4F4360, 0x592204, ".rupees"),
        new("players", "[R]N", 0x4F43C8, 0x592204, ".darts"),
        new("players", "[R]N", 0x4F4430, 0x592204, ".bombs"),
        new("players", "[R]N", 0x4F4498, 0x592204, ".hp"),
        new("players", "[R]N", 0x4F44F4, 0x592204, ".maxhp"),
        new("players", "[R]N", 0x4F4498, 0x592204, ".hearts"),
        new("players", "[R]N", 0x4F44F4, 0x592204, ".fullhearts"),
        new("players", "[R]N", 0x4F455C, 0x592204, ".dir"),
        new("players", "[R]N", 0x4F45D0, 0x592204, ".glovepower"),
        new("players", "[R]N", 0x0, 0x592204, ".bombpower"),
        new("players", "[R]N", 0x0, 0x592204, ".shootpower"),
        new("players", "[R]N", 0x4F4638, 0x592204, ".swordpower"),
        new("players", "[R]N", 0x4F46A0, 0x592204, ".shieldpower"),
        new("players", "[R]N", 0x4F4708, 0x592204, ".headset"),
        new("players", "[R]N", 0x4F4778, 0x592204, ".sprite"),
        new("players", "[R]N", 0x4F48D4, 0x592204, ".id"),
        new("players", "[R]N", 0x4F4944, 0x592204, ".saysnumber"),
        new("players", "[R]N", 0x4F499C, 0x592204, ".mp"),
        new("players", "[R]N", 0x4F4A04, 0x592204, ".ap"),
        new("players", "[R]N", 0x4F4C1C, 0x592204, ".attachid"),
        new("players", "[R]N", 0x4F4C70, 0x592204, ".attachtype"),
        new("players", "[R]N", 0x4F4844, 0x592204, ".z"),
        new("players", "[R]N", 0x4F488C, 0x592204, ".anistep"),
    };

    public static readonly ScriptWord[] Functions =
    {
        new("", "", 0x4F8E48, 0x59220C),
        new("v", "(R)", 0x4F8EE4, 0x59220C),
        new("s", "(S)", 0x4F8F04, 0x59220C),
        new("I", "(S,R)", 0x4F8F54, 0x59220C),
        new("e", "(R,R,S)", 0x4F8FBC, 0x59220C),
        new("t", "(R)", 0x4F9090, 0x59220C),
        new("p", "(R)", 0x4F90E0, 0x59220C),
        new("T", "(S)", 0x4F9130, 0x59220C),
        new("R", "(S)", 0x4F9180, 0x59220C),
        new("L", "", 0x4F9228, 0x59220C),
        new("F", "", 0x4F9244, 0x59220C),
        new("S", "", 0x4F92A4, 0x59220C),
        new("D", "", 0x4F92E8, 0x59220C),
        new("E", "", 0x4F92FC, 0x59220C),
        new("k", "(R)", 0x4F9310, 0x59220C),
        new("K", "(R)", 0x4F9338, 0x59220C),
        new("f", "(R)", 0x4F9378, 0x59220C),
        new("f", "", 0x4F9378, 0x59220C),
        new("w", "(R)", 0x4F940C, 0x59220C),
        new("w", "", 0x4F940C, 0x59220C),
        new("W", "(R)", 0x4F9434, 0x59220C),
        new("W", "", 0x4F9434, 0x59220C),
        new("P1", "(R)", 0x4F9464, 0x59220C),
        new("P1", "", 0x4F9464, 0x59220C),
        new("P2", "(R)", 0x4F9494, 0x59220C),
        new("P2", "", 0x4F9494, 0x59220C),
        new("P3", "(R)", 0x4F94C4, 0x59220C),
        new("P3", "", 0x4F94C4, 0x59220C),
        new("P4", "(R)", 0x4F94F4, 0x59220C),
        new("P4", "", 0x4F94F4, 0x59220C),
        new("P5", "(R)", 0x4F9524, 0x59220C),
        new("P5", "", 0x4F9524, 0x59220C),
        new("P6", "(R)", 0x4F9554, 0x59220C),
        new("P6", "", 0x4F9554, 0x59220C),
        new("P7", "(R)", 0x4F9584, 0x59220C),
        new("P7", "", 0x4F9584, 0x59220C),
        new("P8", "(R)", 0x4F95B4, 0x59220C),
        new("P8", "", 0x4F95B4, 0x59220C),
        new("P9", "(R)", 0x4F95E4, 0x59220C),
        new("P9", "", 0x4F95E4, 0x59220C),
        new("P", "(R,R)", 0x4F9614, 0x59220C),
        new("P", "(R)", 0x4F9614, 0x59220C),
        new("a", "(R)", 0x4F9654, 0x59220C),
        new("a", "", 0x4F9654, 0x59220C),
        new("n", "(R)", 0x4F9690, 0x59220C),
        new("n", "", 0x4F9690, 0x59220C),
        new("g", "(R)", 0x4F96C8, 0x59220C),
        new("g", "", 0x4F96C8, 0x59220C),
        new("c", "(R)", 0x4F9740, 0x59220C),
        new("c", "", 0x4F9740, 0x59220C),
        new("m", "(R)", 0x4F976C, 0x59220C),
        new("m", "", 0x4F976C, 0x59220C),
        new("1", "(R)", 0x4F97A0, 0x59220C),
        new("1", "", 0x4F97A0, 0x59220C),
        new("2", "(R)", 0x4F97D8, 0x59220C),
        new("2", "", 0x4F97D8, 0x59220C),
        new("3", "(R)", 0x4F9810, 0x59220C),
        new("3", "", 0x4F9810, 0x59220C),
        new("5", "(R)", 0x4F9848, 0x59220C),
        new("5", "", 0x4F9848, 0x59220C),
        new("6", "(R)", 0x4F9880, 0x59220C),
        new("6", "", 0x4F9880, 0x59220C),
        new("8", "(R)", 0x4F9904, 0x59220C),
        new("8", "", 0x4F9904, 0x59220C),
        new("C0", "(R)", 0x4F993C, 0x59220C),
        new("C0", "", 0x4F993C, 0x59220C),
        new("C1", "(R)", 0x4F9978, 0x59220C),
        new("C1", "", 0x4F9978, 0x59220C),
        new("C2", "(R)", 0x4F99B4, 0x59220C),
        new("C2", "", 0x4F99B4, 0x59220C),
        new("C3", "(R)", 0x4F99F0, 0x59220C),
        new("C3", "", 0x4F99F0, 0x59220C),
        new("C4", "(R)", 0x4F9A2C, 0x59220C),
        new("C4", "", 0x4F9A2C, 0x59220C),
        new("C5", "(R)", 0x4F9A68, 0x59220C),
        new("C5", "", 0x4F9A68, 0x59220C),
        new("C6", "(R)", 0x4F9AC0, 0x59220C),
        new("C6", "", 0x4F9AC0, 0x59220C),
        new("C7", "(R)", 0x4F9B18, 0x59220C),
        new("C7", "", 0x4F9B18, 0x59220C),
    };
}

/// <summary>A thing lying in a level that a script can remove.</summary>
public sealed record LevelThing(double X, double Y);

/// <summary>Script commands that remove things from the player's level by their index.</summary>
public static class ScriptRemovals
{
    /// <summary>removearrow and removeexplo, which tell nobody (original 0x4EE974, 0x4EEA7C).</summary>
    public static void Remove(IList<LevelThing>? things, double index)
    {
        if (Find(things, index) is { } at) things!.RemoveAt(at);
    }

    /// <summary>removebomb: removed first, then announced to a server (original 0x4EE8E0).</summary>
    public static void RemoveBomb(IList<LevelThing>? bombs, double index, Action<double, double>? announce)
    {
        if (Find(bombs, index) is not { } at) return;
        LevelThing bomb = bombs![at];
        bombs.RemoveAt(at);
        announce?.Invoke(bomb.X, bomb.Y);
    }

    /// <summary>removeitem and removehorse: announced to a server first, then removed (original 0x4EE9E8, 0x4EEAF8).</summary>
    public static void RemoveAnnounced(IList<LevelThing>? things, double index, Action<double, double>? announce)
    {
        if (Find(things, index) is not { } at) return;
        announce?.Invoke(things![at].X, things[at].Y);
        things!.RemoveAt(at);
    }

    private static int? Find(IList<LevelThing>? things, double index)
    {
        if (things is null) return null;
        int at = ScriptMath.Round(index);
        return at >= 0 && at < things.Count ? at : null;
    }
}

/// <summary>The commands that only change the running NPC or its script, by the original address of each command.</summary>
public static class ScriptRunners
{
    /// <summary>The runners for an NPC: blocking, carrying and pushing switches and sleep.</summary>
    public static Dictionary<int, Action<ScriptStatement>> ForNpc(ScriptNpc npc, ScriptFlow flow, ScriptBreakpoints breakpoints, bool debugging = false) => new()
    {
        [0x4F0714] = _ => ScriptCommands.DontBlockLocal(npc),
        [0x4F06E8] = _ => ScriptCommands.DontBlock(npc),
        [0x4F06BC] = _ => ScriptCommands.BlockAgainLocal(npc),
        [0x4F0684] = _ => ScriptCommands.BlockAgain(npc),
        [0x4ED6A8] = statement => ScriptItems.Sleep(npc, flow, ScriptValues.Value(statement.Expressions[0]), debugging, breakpoints),
    };
}

/// <summary>A for loop's count of rounds.</summary>
public sealed class LoopCounter
{
    public double Rounds;
}

/// <summary>Script commands over loops, maps, bombs, character display and shown images.</summary>
public static class ScriptScenes
{
    private const double MostRounds = 10000;
    private const int EditingMode = 2;

    /// <summary>for: leaves the loop when its condition is false, after too many rounds, or after one round while loops are limited (original 0x4F0E44).</summary>
    public static void For(ScriptFlow flow, LoopCounter counter, double condition, bool limited, int after)
    {
        counter.Rounds += 1;
        if (!(condition < 0 || condition > 0) || counter.Rounds > MostRounds || limited && counter.Rounds > 1) flow.Position = after;
    }

    /// <summary>setmap and setminimap (original 0x4F0268, 0x4F02E8).</summary>
    public static void SetMap(Action<string, string, double, double> apply, string image, string text, double x, double y) => apply(image, text, x, y);

    /// <summary>loadmap takes the trimmed name (original 0x4F0C84).</summary>
    public static void LoadMap(Action<string> load, string name) => load(Trim(name));

    /// <summary>explodebomb, ignored without a level or such a bomb (original 0x4EEB8C).</summary>
    public static void ExplodeBomb(int? bombs, double index, Action<int> explode)
    {
        if (bombs is not { } count) return;
        int at = ScriptMath.Round(index);
        if (at >= 0 && at < count) explode(at);
    }

    /// <summary>showcharacter turns the NPC into a character once (original 0x4ED7CC).</summary>
    public static void ShowCharacter(ref bool isCharacter, Action redraw, Action prepare, Action refresh)
    {
        if (isCharacter) return;
        redraw();
        isCharacter = true;
        prepare();
        refresh();
    }

    /// <summary>hideimg removes the NPC's image with the index and marks an edited level changed (original 0x4ED2C8).</summary>
    public static void HideImage<T>(double index, Func<int, T?> find, Action<T> remove, Func<int> mode, Action markChanged) where T : class
    {
        if (find(ScriptMath.Round(index)) is not { } image) return;
        remove(image);
        if (mode() == EditingMode) markChanged();
    }

    private static readonly char[] TrimmedCharacters = BuildTrimmed();

    /// <summary>The runtime's trimming: control characters and spaces at either end.</summary>
    public static string Trim(string text) => text.Trim(TrimmedCharacters);

    private static char[] BuildTrimmed()
    {
        char[] characters = new char[33];
        for (int i = 0; i < characters.Length; i++) characters[i] = (char)i;
        return characters;
    }
}

/// <summary>What a running script reads its variables and flags from: the running NPC's and the level's.</summary>
public sealed class ScriptScope
{
    /// <summary>The running NPC's variable of a name, made when asked to (original 0x55DB04).</summary>
    public Func<string, bool, ScriptCell?> ThisVariable { get; init; } = (_, _) => null;

    /// <summary>The level's variable of a name, made when asked to (original 0x57DE20).</summary>
    public Func<string, bool, ScriptCell?> LevelVariable { get; init; } = (_, _) => null;

    /// <summary>Whether the running NPC has the flag.</summary>
    public Func<string, bool> ThisFlag { get; init; } = _ => false;

    /// <summary>Whether the player's shared flags or the level's have the flag.</summary>
    public Func<string, bool> PlayerFlag { get; init; } = _ => false;

    /// <summary>The variable a node names: nothing without a name or when the node is not a variable (original 0x55DBA4, and with making 0x55DC54).</summary>
    public ScriptCell? Find(ScriptNode node, bool makeMissing)
    {
        if (node.Argument.Length == 0) return null;
        return node.Operation?.Name switch
        {
            "this var" => ThisVariable(node.Argument, makeMissing),
            "level var" => LevelVariable(node.Argument, makeMissing),
            _ => null,
        };
    }
}

/// <summary>An NPC's shape: its size in pixels and the kind of each of its tiles.</summary>
public sealed class NpcShape
{
    public int Mode, Width, Height;
    public double[] Cells = Array.Empty<double>();
}

/// <summary>The script command that gives an NPC a shape of tiles.</summary>
public static class ScriptShapes
{
    private const int TileShape = 2, TileSize = 16;

    /// <summary>setshape2: cells come from a listed set or else a named array; too few of either leaves the NPC without a size (original 0x4EB570).</summary>
    public static void SetTileShape(NpcShape shape, double across, double down, IReadOnlyList<Func<double>>? listed, Func<IReadOnlyList<double>?>? variable)
    {
        shape.Mode = TileShape;
        int width = ScriptMath.Round(across), height = ScriptMath.Round(down), count = width * height;
        shape.Width = width * TileSize;
        shape.Height = height * TileSize;
        if (listed is not null && listed.Count >= count) shape.Cells = listed.Take(count).Select(cell => cell()).ToArray();
        else if (variable?.Invoke() is { } array && array.Count >= count) shape.Cells = array.Take(count).ToArray();
        else
        {
            shape.Cells = Array.Empty<double>();
            shape.Width = shape.Height = 0;
        }
    }
}

/// <summary>Where a level sits on the map grid, in level units of sixty four tiles.</summary>
public readonly record struct ScriptLevelOrigin(int GridX, int GridY)
{
    private const int LevelTiles = 64;
    public double LocalX(double x) => x - GridX * LevelTiles;
    public double LocalY(double y) => y - GridY * LevelTiles;
}

/// <summary>Whose level and ownership a newly shown image takes.</summary>
public enum ScriptImageOwner
{
    Joined, Player, Npc,
}

/// <summary>An image a script shows and changes.</summary>
public sealed class ScriptImage
{
    public int Index, Mode;
    public ScriptImageOwner Owner;
    public double Red, Green, Blue, Alpha, Zoom;
}

/// <summary>The images shown by the running NPC.</summary>
public interface IScriptImages
{
    ScriptImage? Find(int index);
    ScriptImage Create(ScriptImageOwner owner);
    void Add(ScriptImage image);
    void Refresh(ScriptImage image);
}

/// <summary>What commands that act on level objects and timed player states ask of the running game.</summary>
public interface IScriptStage
{
    void Move(int options, double x, double y, double seconds);
    void Shoot(ScriptLevelOrigin origin, string animation, string animationParameters, double x, double y, double z, double angle, double zAngle, double power, string shootParameters, bool playerScript);
    void SetDepth(int x, int y, int width, int height, double first, double second, double third, double fourth);
    void RedrawNpc();
    void ReleaseZoomSurface();
    void Carry(int objectKind);
    void ShowCarried();
    double PlayerX { get; set; }
    double PlayerY { get; set; }
    void HidePlayer(int ticks);
    void Freeze(int ticks);
    void ResetState();
    void DestroyOnServer();
    void RemoveNpc();
    void HitPlayers(double x, double y, double power);
    void HitOnServer(bool byNpc, double x, double y, double power);
    void UpdateBoard(int x, int y, int width, int height);
}

/// <summary>Script commands that move, shoot, hit and change what the level shows.</summary>
public static class ScriptStage
{
    private const int ObjectKinds = 11, LastFeatures = 0xFFFF, KeepZoomFeature = 0x4000, ShapeTypes = 2, ImageModes = 3, RestrictedMode = 2;
    private const double TicksPerSecond = 20, LongestSeconds = 30;

    /// <summary>move (original 0x4EEFD8).</summary>
    public static void Move(IScriptStage stage, double x, double y, double seconds, double options) => stage.Move(ScriptMath.Round(options), x, y, seconds);

    /// <summary>attachplayertoobj: attaches to the first object with the number, only for kind zero and unless already attached to it (original 0x4EF038).</summary>
    public static void AttachPlayerToObject(bool inLevel, Func<double> kind, Func<double> number, int count, Func<int, int> numberOf, int attached, Action<int> attach)
    {
        if (!inLevel) return;
        int wantedKind = ScriptMath.Round(kind()), wanted = ScriptMath.Round(number());
        if (wantedKind != 0) return;
        for (int index = 0; index < count; index++)
            if (numberOf(index) == wanted)
            {
                if (index != attached) attach(index);
                return;
            }
    }

    /// <summary>shoot, in the coordinates of the player's level; a script running for the player marks its projectile (original 0x4EF0C8).</summary>
    public static void Shoot(IScriptStage stage, ScriptLevelOrigin? level, bool localScript, string shootParameters, Func<double> x, Func<double> y, Func<double> z, Func<double> angle, Func<double> zAngle,
        Func<double> power, Func<string> animation, Func<string> animationParameters)
    {
        if (level is not { } origin) return;
        double left = origin.LocalX(x()), top = origin.LocalY(y()), height = z(), direction = angle(), rise = zAngle(), strength = power();
        string parameters = animationParameters(), name = animation();
        stage.Shoot(origin, name, parameters, left, top, height, direction, rise, strength, shootParameters, localScript);
    }

    /// <summary>setz; the size is read first, then the four depths and the position (original 0x4EF514).</summary>
    public static void SetZ(IScriptStage stage, ScriptLevelOrigin? level, Func<double> x, Func<double> y, Func<double> width, Func<double> height, Func<double> first, Func<double> second, Func<double> third, Func<double> fourth)
    {
        if (level is not { } origin) return;
        int wide = ScriptMath.Round(width()), high = ScriptMath.Round(height());
        double one = first(), two = second(), three = third(), four = fourth();
        int top = ScriptMath.Round(origin.LocalY(y())), left = ScriptMath.Round(origin.LocalX(x()));
        stage.SetDepth(left, top, wide, high, one, two, three, four);
    }

    /// <summary>setcoloreffect (original 0x4EF7BC).</summary>
    public static void SetColorEffect(IScriptStage stage, ScriptNpc npc, double red, double green, double blue, double alpha)
    {
        npc.ColorEffect = (red, green, blue, alpha);
        stage.RedrawNpc();
    }

    /// <summary>enablefeatures; without the keep-zoom feature a magnified view returns to normal size (original 0x4EF488).</summary>
    public static void EnableFeatures(IScriptStage stage, double value, ref int features, ref double zoom)
    {
        int wanted = ScriptMath.Round(value);
        if (wanted < 0 || wanted > LastFeatures) return;
        features = wanted;
        if ((wanted & KeepZoomFeature) != 0 || !(zoom > 1)) return;
        zoom = 1;
        stage.ReleaseZoomSurface();
    }

    /// <summary>hitnpc: hits the numbered NPC of the list (original 0x4EFA58).</summary>
    public static void HitNpc(bool inLevel, int count, Func<double> index, Func<int, Action<double, double, double>?> npc, Func<double> power, Func<double> fromX, Func<double> fromY)
    {
        if (!inLevel) return;
        int wanted = ScriptMath.Round(index());
        if (wanted < 0 || wanted >= count || npc(wanted) is not { } hit) return;
        double strength = power(), x = fromX();
        hit(strength, x, fromY());
    }

    /// <summary>carryobject, for a character outside the kingdoms and new world modes (original 0x4EFADC).</summary>
    public static void CarryObject(IScriptStage stage, Func<bool> kingdoms, Func<bool> newWorld, ScriptNpc npc, double kind)
    {
        if (kingdoms() || newWorld() || !npc.IsCharacter) return;
        int wanted = ScriptMath.Round(kind);
        if (wanted < 0 || wanted >= ObjectKinds) return;
        stage.Carry(wanted);
        stage.ShowCarried();
    }

    /// <summary>setfocus sets the camera focus and places the player where it already is (original 0x4EFBF0).</summary>
    public static void SetFocus(IScriptStage stage, ScriptPlayer player, Func<double> x, Func<double> y)
    {
        player.FocusX = x();
        player.FocusY = y();
        stage.PlayerX = stage.PlayerX;
        stage.PlayerY = stage.PlayerY;
    }

    /// <summary>setarray resizes the array the first child names (original 0x4EFD44).</summary>
    public static void SetArray(Func<Action<int>?>? array, Func<double> size)
    {
        if (array?.Invoke() is { } resize) resize(ScriptMath.Round(size()));
    }

    /// <summary>The ticks of a duration held between nothing and thirty seconds.</summary>
    private static int Ticks(double seconds) => ScriptMath.Round((seconds >= 0 ? Math.Min(seconds, LongestSeconds) : 0) * TicksPerSecond);

    /// <summary>hideplayer (original 0x4EFD84).</summary>
    public static void HidePlayer(IScriptStage stage, double seconds) => stage.HidePlayer(Ticks(seconds));

    /// <summary>hidesword (original 0x4EFE54).</summary>
    public static void HideSword(Func<bool> kingdoms, Func<bool> newWorld, Func<double> seconds, ref int hiddenTicks)
    {
        if (!kingdoms() && !newWorld()) hiddenTicks = Ticks(seconds());
    }

    /// <summary>freezeplayer (original 0x4EE780).</summary>
    public static void FreezePlayer(IScriptStage stage, Func<bool> kingdoms, Func<bool> newWorld, Func<double> seconds)
    {
        if (kingdoms() || newWorld()) return;
        stage.Freeze(Ticks(seconds()));
        stage.ResetState();
    }

    /// <summary>destroy removes the running NPC and stops its script, except in the restricted game mode (original 0x4EFDF8).</summary>
    public static void Destroy(IScriptStage stage, int gameMode, bool connected, ScriptNpc npc, ScriptFlow flow)
    {
        if (gameMode == RestrictedMode) return;
        npc.Destroyed = true;
        if (connected) stage.DestroyOnServer();
        stage.RemoveNpc();
        flow.Stopped = true;
    }

    /// <summary>The image of a number; a script running for another owner creates a missing one (original 0x4EAEF8).</summary>
    public static ScriptImage CreateImage(IScriptImages images, bool joined, bool localScript, int index)
    {
        ScriptImageOwner owner = joined ? ScriptImageOwner.Joined : localScript ? ScriptImageOwner.Player : ScriptImageOwner.Npc;
        ScriptImage image = images.Create(owner);
        image.Index = index;
        images.Add(image);
        image.Owner = owner;
        return image;
    }

    private static void ChangeImage(IScriptImages images, bool joined, bool localScript, double number, Action<ScriptImage> change)
    {
        int index = ScriptMath.Round(number);
        ScriptImage? image = images.Find(index) ?? (joined ? CreateImage(images, joined, localScript, index) : null);
        if (image is null) return;
        change(image);
        images.Refresh(image);
    }

    /// <summary>changeimgcolors (original 0x4EFF20).</summary>
    public static void ChangeImageColors(IScriptImages images, bool joined, bool localScript, double number, Func<double> red, Func<double> green, Func<double> blue, Func<double> alpha) =>
        ChangeImage(images, joined, localScript, number, image => (image.Red, image.Green, image.Blue, image.Alpha) = (red(), green(), blue(), alpha()));

    /// <summary>changeimgzoom (original 0x4EFFB0).</summary>
    public static void ChangeImageZoom(IScriptImages images, bool joined, bool localScript, double number, Func<double> zoom) => ChangeImage(images, joined, localScript, number, image => image.Zoom = zoom());

    /// <summary>changeimgmode; anything but the three modes selects the first (original 0x4F001C).</summary>
    public static void ChangeImageMode(IScriptImages images, bool joined, bool localScript, double number, Func<double> mode) => ChangeImage(images, joined, localScript, number, image =>
    {
        int wanted = ScriptMath.Round(mode());
        image.Mode = (uint)wanted < ImageModes ? wanted : 0;
    });

    /// <summary>setshape for the two shape types (original 0x4EEDA8).</summary>
    public static void SetShape(ScriptNpc npc, double type, Func<double> width, Func<double> height)
    {
        int wanted = ScriptMath.Round(type);
        if ((uint)wanted >= ShapeTypes) return;
        npc.ShapeType = wanted;
        npc.ShapeWidth = ScriptMath.Round(width());
        npc.ShapeHeight = ScriptMath.Round(height());
    }

    /// <summary>hitobjects hits locally and tells a server, naming the NPC unless the script runs for the player (original 0x4EEE64).</summary>
    public static void HitObjects(IScriptStage stage, bool localScript, bool connected, double power, double x, double y)
    {
        stage.HitPlayers(power, x, y);
        if (connected) stage.HitOnServer(!localScript, power, x, y);
    }

    /// <summary>updateboard; true when the restricted game mode has to repaint (original 0x4EE828).</summary>
    public static bool UpdateBoard(IScriptStage stage, ScriptLevelOrigin origin, Func<double> x, Func<double> y, Func<double> width, Func<double> height, Func<int> gameMode)
    {
        int wide = ScriptMath.Round(width()), high = ScriptMath.Round(height());
        int top = ScriptMath.Round(origin.LocalY(y())), left = ScriptMath.Round(origin.LocalX(x()));
        stage.UpdateBoard(left, top, wide, high);
        return gameMode() == RestrictedMode;
    }
}

/// <summary>A script variable: a single number, or an array of them.</summary>
public sealed record ScriptVariable(bool IsArray, double Number, IReadOnlyList<double> Elements);

/// <summary>Script operators over arrays, sets and ranges, and releasing a follower.</summary>
public static class ScriptValues
{
    /// <summary>The number a node stands for: nothing is zero, a node whose operation computes its number gives that, any other its stored value (original 0x55DD00).</summary>
    public static double Value(ScriptNode? node) => node is null ? 0 : node.Operation?.Evaluate is { } evaluate ? evaluate(node) : node.Value;

    /// <summary>Carries out an assign statement when its target's operation can take an assignment and, if a mask is given, shares a bit of it with the operation's kind (original 0x55C160).</summary>
    public static void Assign(ScriptStatement statement, int mask)
    {
        if (statement.Expressions[0] is not { Operation: { Assign: { } assign } operation } target || statement.Expressions[1] is not { } value) return;
        if (mask > 0 && (operation.Kind & mask) == 0) return;
        assign(target, value);
    }

    /// <summary>An array's element, or the variable's number without an index; anything missing is zero (original 0x4F14F0).</summary>
    public static double Element(ScriptVariable? variable, Func<double>? index)
    {
        if (variable is null) return 0;
        if (!variable.IsArray || index is null) return variable.Number;
        int at = ScriptMath.Round(index());
        return at >= 0 && at < variable.Elements.Count ? variable.Elements[at] : 0;
    }

    /// <summary>in with a set: one when the value, or every value of a list, is found (original 0x4F16E0).</summary>
    public static double IsIn(IReadOnlyList<Func<double>> values, Func<double, int> find) => values.All(value => find(value()) >= 0) ? 1 : 0;

    /// <summary>in with a range: one when the value, or every value of a list, lies in it (original 0x4F181C).</summary>
    public static double IsWithin(IReadOnlyList<Func<double>> values, double low, double high, Func<double, double, double, bool> within) => values.All(value => within(value(), low, high)) ? 1 : 0;

    /// <summary>Releases a follower of the player; the NPC is marked gone, and releasing the running one stops its script (original 0x4F04E0).</summary>
    public static void ReleaseFollower(ScriptPlayer player, ScriptNpc npc, ScriptNpc running, ScriptFlow flow, Action<ScriptNpc> detach)
    {
        if (!player.Followers.Remove(npc)) return;
        detach(npc);
        npc.Destroyed = true;
        if (npc == running) flow.Stopped = true;
    }
}

/// <summary>The variables a script owner keeps by name, made the first time they are asked for.</summary>
public sealed class ScriptVariables
{
    private readonly Dictionary<string, ScriptCell> cells = new();

    /// <summary>Every variable made, in the order made.</summary>
    public IReadOnlyCollection<ScriptCell> All => cells.Values;

    /// <summary>The variable of the name; one is made empty when it is missing and making is asked for, otherwise null (original 0x57DE20).</summary>
    public ScriptCell? Find(string name, bool makeMissing)
    {
        if (cells.TryGetValue(name, out ScriptCell? cell) || !makeMissing) return cell;
        return cells[name] = new ScriptCell(name);
    }
}

/// <summary>A weapon a player carries and the NPC that runs it.</summary>
public sealed class ScriptWeapon
{
    public string Name = "";
    public ScriptNpc? Npc;
}

/// <summary>What giving a weapon asks of the game.</summary>
public interface IWeaponGame
{
    bool Connected { get; }
    void SendWeapon(string npcImage);
    ScriptNpc Copy(ScriptNpc npc);
    void Drop(ScriptNpc? npc);
    void PlayerEnters(ScriptNpc npc);
    void Shown(int index);
}

/// <summary>The script command that turns an NPC into one of the player's weapons.</summary>
public static class ScriptWeapons
{
    private const char Folder = '/';

    /// <summary>"toweapons": asks the server when connected, otherwise adds or replaces the local weapon (original 0x4EBB6C).</summary>
    public static void ToWeapons(IWeaponGame game, IList<ScriptWeapon> weapons, ScriptNpc npc, string npcImage, string name)
    {
        int at = -1;
        ScriptWeapon? held = null;
        foreach (ScriptWeapon weapon in weapons)
            if (weapon.Name == name) { held = weapon; break; }
        if (game.Connected)
        {
            if (held is null) game.SendWeapon(npcImage);
            return;
        }
        if (held is not null)
        {
            at = weapons.IndexOf(held);
            game.Drop(held.Npc);
            weapons.RemoveAt(at);
        }
        int folder = name.IndexOf(Folder);
        ScriptWeapon added = new() { Name = folder >= 0 ? name.Substring(folder + 1) : name, Npc = game.Copy(npc) };
        game.PlayerEnters(added.Npc);
        if (at >= 0) weapons.Insert(at, added);
        else weapons.Add(added);
        game.Shown(weapons.Count - 1);
    }
}

/// <summary>What the watch text of a name reads from the game.</summary>
public sealed class WatchSource
{
    public Func<string, (int Width, int Height)?> ImageSize = _ => null;
    public Func<string, string> FileName = text => text;
    public IEnumerable<(string Name, Func<string> Text)> Watched = Array.Empty<(string, Func<string>)>();
    public bool HasScript;
    public Func<string, string?> NumberedText = _ => null;
    public Func<string, WatchVariable?> Variable = _ => null;
    public Func<string, bool> ThisHas = _ => false;
    public Func<string, int> ListIndex = _ => -1;
    public Func<string, bool> GlobalHas = _ => false;
    public Action<bool> SetIdle = _ => { };
}

/// <summary>A variable as the watch text sees it: a list of numbers, an array of numbers, or one number.</summary>
public sealed class WatchVariable
{
    public IReadOnlyList<double>? ListValues;
    public IReadOnlyList<double>? ArrayValues;
    public double Value;
}

/// <summary>The text a watched name shows in the debugger.</summary>
public static class WatchText
{
    static string Numbers(IReadOnlyList<double> values) => "{" + string.Join(",", values.Select(v => v.ToString("G15", CultureInfo.InvariantCulture))) + "}";

    /// <summary>Nothing for an empty text or one ending in "()"; the size of a picture named by its file ("image name (width,height)"); nothing for a sound or text file; for anything else that is not a number the line of a watched name, or "name = " followed by the list or array in braces, or the number (with " true" for a flag or name that exists, " (true)" for one and " (false)" for zero) (original 0x55D020).</summary>
    public static string Of(WatchSource source, string text)
    {
        text = text.Trim();
        if (text.Length <= 0 || text.Length >= 2 && text[^2..] == "()") return "";
        if (text.Length >= 4 && text[^4] == '.')
        {
            string extension = text[^4..].ToLowerInvariant();
            if (extension is ".png" or ".mng" or ".gif") return source.ImageSize(text) is { } size ? "image " + source.FileName(text) + " (" + size.Width.ToString(CultureInfo.InvariantCulture) + "," + size.Height.ToString(CultureInfo.InvariantCulture) + ")" : "";
            if (extension is ".wav" or ".txt") return "";
        }
        if (ScriptNumber.TryRead(text, out _)) return "";
        foreach ((string name, Func<string> describe) in source.Watched) if (name.Trim() == text) return describe();
        string result = text + " = ";
        if (!source.HasScript) return result;
        source.SetIdle(false);
        try
        {
            if (text.Contains('#')) return source.NumberedText(text) is { } named ? result + named : result;
            WatchVariable? variable = source.Variable(text);
            if (variable is null) return result;
            if (variable.ListValues is not null) return result + Numbers(variable.ListValues);
            if (variable.ArrayValues is not null) return result + Numbers(variable.ArrayValues);
            double value = variable.Value;
            if (value == 0 && (text.StartsWith("this.", StringComparison.Ordinal) ? source.ThisHas(text[5..]) : source.ListIndex(text) >= 0 || source.GlobalHas(text))) return result + " true";
            result += ScriptNumber.Text(value);
            return value == 1 ? result + " (true)" : value == 0 ? result + " (false)" : result;
        }
        finally { source.SetIdle(true); }
    }
}

/// <summary>An entry of a script's table of names.</summary>
public sealed class NamedSlot<T> where T : class
{
    public string Name = "";
    public bool Flag;
    public T? Value;
}

/// <summary>What the roots of one script scope hold.</summary>
public sealed class ScopeRoots<T> where T : class
{
    public IReadOnlyList<NamedSlot<T>> Names = Array.Empty<NamedSlot<T>>();
    public T? First, Second, Third, Fourth, Fifth;
    public bool FirstMarked;
    public IReadOnlyList<int> FirstValues = Array.Empty<int>();
    public IReadOnlyList<(int Kind, T? Value)> Numbered = Array.Empty<(int, T?)>();
    public IReadOnlyList<(int Kind, T? Value)> Parameters = Array.Empty<(int, T?)>();
}

/// <summary>Finding the object a script reference names.</summary>
public static class ScopeLookup
{
    /// <summary>The scope used is the first one up the chain of owners that is not marked as passing through (or the last); then by the kind of the reference: kind zero finds the entry of the scope's table of names with the lowercase name and the same flag, then the same in the owner's table; one the first root (when it is marked, the flag is raised and its eight values are copied out); two to five the second to fifth roots; six and seven the two global roots; eight the entry numbered by the text after its first five characters, minus one, of the scope's numbered list when that entry has kind one; nine the same in the list of parameters after the first four characters (original 0x572188).</summary>
    public static T? Find<T>(ScopeRoots<T> scope, ScopeRoots<T>? owner, int kind, string text, bool flag, T? globalSix, T? globalSeven, Action<bool, IReadOnlyList<int>> setFirst) where T : class
    {
        setFirst(false, Array.Empty<int>());
        switch (kind)
        {
            case 0:
            {
                string name = text.ToLowerInvariant();
                foreach (NamedSlot<T> slot in scope.Names) if (slot.Name == name && slot.Flag == flag) return slot.Value;
                if (owner is not null) foreach (NamedSlot<T> slot in owner.Names) if (slot.Name == name && slot.Flag == flag) return slot.Value;
                return null;
            }
            case 1:
                if (scope.First is not null && scope.FirstMarked) setFirst(true, scope.FirstValues);
                return scope.First;
            case 2: return scope.Second;
            case 3: return scope.Third;
            case 4: return scope.Fourth;
            case 5: return scope.Fifth;
            case 6: return globalSix;
            case 7: return globalSeven;
            case 8: return Pick(scope.Numbered, text, 5);
            case 9: return Pick(scope.Parameters, text, 4);
            default: return null;
        }
    }

    private static T? Pick<T>(IReadOnlyList<(int Kind, T? Value)> list, string text, int skip) where T : class
    {
        if (text.Length < skip || !int.TryParse(text[skip..], out int number)) return null;
        number--;
        return number >= 0 && number < list.Count && list[number].Kind == 1 ? list[number].Value : null;
    }
}

