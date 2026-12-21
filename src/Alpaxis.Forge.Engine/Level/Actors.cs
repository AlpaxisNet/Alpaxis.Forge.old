using System.Collections.Generic;
using System.Globalization;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Alpaxis.Forge.Engine.Adventure;
using Alpaxis.Forge.Engine.Crypto;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>An object the game animates and lets aim at characters; members without a known name carry their offset.</summary>
public sealed partial class Actor : LevelObject
{
    private const double Unset = 1000;
    internal static readonly double[] Lift = { 0, 1.2, 2.4, 3.6, 4.5, 5.4, 6.2, 6.9, 7.4, 7.8, 8 };

    public int State { get; set; }

    public int Direction { get; set; }

    /// <summary>The animation step (offset 0x7C).</summary>
    public int Step { get; set; }

    /// <summary>Offset 0x80.</summary>
    public int StateTimer { get; set; }

    /// <summary>The aimed character's number, or -1 (offset 0x78).</summary>
    public int TargetId { get; set; }

    /// <summary>The larger axis distance to the aimed character (offset 0xAC).</summary>
    public double TargetDistance { get; set; }

    /// <summary>Whether the actor can be affected now (0x524B74).</summary>
    public bool CanBeAffected => State switch
    {
        3 or 4 or 5 => false,
        6 => StateTimer <= 0 && Step is >= 0x16 and <= 0x24,
        7 => Step is >= 0x11 and <= 0x25,
        _ => true,
    };

    /// <summary>The point used horizontally (0x52535C).</summary>
    public double CenterX => X + 1;

    /// <summary>The point used vertically, raised while in the air (0x525378).</summary>
    public double CenterY => State == 7 && Step is >= 0x11 and <= 0x25 ? Y + 1 - Lift[10 - Math.Abs(Step - 0x1B)] : Y + 1;

    /// <summary>Aims at the nearest visible character and returns the direction to face (0x5269E8).</summary>
    public int Aim(IReadOnlyList<Character>? characters, Player local, ISightSurroundings around)
    {
        double selfX = X + 1, selfY = Y + 1;
        int facing = Direction;
        (TargetId, TargetDistance) = (-1, Unset);
        if (characters is not null)
        {
            foreach (Character other in characters)
            {
                double otherX = other.X + 1.5, otherY = other.Y + 2;
                (double distance, int direction) = Bearing(otherX - selfX, otherY - selfY);
                if (distance >= TargetDistance) continue;
                if (TargetDistance != Unset && !Sight.CanSee(local, around, direction, other.Id, selfX, selfY, otherX, otherY)) continue;
                (TargetId, TargetDistance, facing) = (other.Id, distance, direction);
            }
        }
        double localX = local.ProtectedX + 1.5, localY = local.ProtectedY + 2;
        (double near, int toward) = Bearing(localX - selfX, localY - selfY);
        if (near >= TargetDistance) return facing;
        if (TargetDistance != Unset && !Sight.CanSee(local, around, toward, -1, selfX, selfY, localX, localY)) return facing;
        if (local.Values[8] == 1 && (local.EnabledFeatures & 2) != 0) return facing;
        (TargetId, TargetDistance) = (-1, near);
        return toward;
    }

    private static (double Distance, int Direction) Bearing(double x, double y)
    {
        double across = Math.Abs(x), along = Math.Abs(y);
        int direction = along > across ? (y > 0 ? 2 : 0) : (x > 0 ? 3 : 1);
        return (across > along ? across : along, direction);
    }
}

/// <summary>What hits, touches and the actor tick ask of the rest of the game.</summary>
public interface IActorCombatHost
{
    /// <summary>Whether the online object exists (global 0x592774).</summary>
    bool Online { get; }

    /// <summary>Whether the player leads the level (online offset 0x3EC61); otherwise the server owns the actors.</summary>
    bool IsLevelLeader { get; }

    /// <summary>The global byte 0x591314, which stops a parry from knocking the player back.</summary>
    bool NoRebound { get; }

    /// <summary>Shows the striker's shield spark at the attacker's place after a parry (0x52520E).</summary>
    void Rebound(double x, double y) { }

    void Sound(string name, double x, double y);

    /// <summary>Reports a hit on a server owned actor (0x54759C).</summary>
    void SendHit(int actorId, int power, double x, double y);

    /// <summary>Whether the player can be hurt (0x5422F8).</summary>
    bool CanBeHurt(Player player);

    /// <summary>Hurts the player (0x53442C).</summary>
    void HurtPlayer(Player player, double amount, double x, double y);

    /// <summary>Raises an event for the NPCs (0x5337B0).</summary>
    void RaiseEvent(Player player, int kind);

    /// <summary>Runs the actor's movement state (0x525588).</summary>
    void Move(Actor actor);
}

/// <summary>Hits on actors, actors touching the player, and their tick.</summary>
public sealed class ActorCombat
{
    private const int DeadState = 9;
    private readonly IActorCombatHost host;

    public ActorCombat(IActorCombatHost host) => this.host = host;

    private bool ServerOwned => host.Online && !host.IsLevelLeader;

    /// <summary>A sword strike from a character at a position and facing, which may hit or be parried (0x524BC4).</summary>
    public void Strike(Actor actor, Player local, double attackerX, double attackerY, int facing, int power)
    {
        if (!actor.CanBeAffected) return;
        double tx = attackerX + 1.5, ty = attackerY + 2, cx = actor.CenterX, cy = actor.CenterY, dx = tx - cx, dy = ty - cy, ax = Math.Abs(dx), ay = Math.Abs(dy);
        bool parry = (facing + 2) % 4 == actor.Direction && actor.Kind is 0 or 1 or 2 or 7 && facing switch
        {
            0 => cy + 5 >= ty && cy + 2 < ty && ax <= 2 && cx + 0.5 > tx,
            1 => cx + 5 >= tx && cx + 2 < tx && ay <= 2 && cy - 0.5 < ty,
            2 => cy - 5 <= ty && cy - 2 > ty && ax <= 2 && cx - 0.5 < tx,
            3 => cx - 5 <= tx && cx - 2 > tx && ay <= 2 && cy - 0.5 < ty,
            _ => false,
        };
        bool hit = !parry && facing switch
        {
            0 => cy + 4 >= ty && ty >= cy && ax <= 2,
            1 => cx + 4 >= tx && tx >= cx && ay <= 2,
            2 => cy - 4 <= ty && ty <= cy && ax <= 2,
            3 => cx - 4 <= tx && tx <= cx && ay <= 2,
            _ => false,
        };
        if (!parry && !hit) return;
        Damage(actor, local, hit, parry, power, dx, dy, attackerX, attackerY);
        if (hit && ServerOwned) host.SendHit(actor.Id, power, dx, dy);
    }

    /// <summary>A point hit travelling in a direction; returns whether it struck (0x524FF0).</summary>
    public bool Shot(Actor actor, Player local, int direction, int power, double x, double y)
    {
        if (!actor.CanBeAffected) return false;
        double cx = actor.CenterX, cy = actor.CenterY;
        if (cx - 1 > x || cx + 1 < x || cy - 2 > y || cy + 1 < y) return false;
        double pushX = direction == 1 ? 1 : direction == 3 ? -1 : 0, pushY = direction == 0 ? 1 : direction == 2 ? -1 : 0;
        Damage(actor, local, true, false, power * 2, pushX, pushY, local.ProtectedX, local.ProtectedY);
        if (host.Online) host.SendHit(actor.Id, power * 2, pushX, pushY);
        return true;
    }

    /// <summary>Applies a hit or a parry; the knock back runs against the offset (0x525178).</summary>
    public void Damage(Actor actor, Player local, bool hit, bool parry, int amount, double dx, double dy, double attackerX, double attackerY)
    {
        if (!actor.CanBeAffected) return;
        if (ServerOwned)
        {
            if (!hit) return;
            actor.Power -= amount;
            (actor.State, actor.AwaitingHurtEcho) = (3, true);
            return;
        }
        double speed = 2;
        if (parry)
        {
            (actor.State, speed) = (4, 0.8);
            host.Sound("swordon.wav", attackerX, attackerY);
            if (!host.NoRebound)
            {
                if (local is not null) (local.ReboundState, local.ReboundX, local.ReboundY) = (4, attackerX, attackerY);
                host.Rebound(attackerX, attackerY);
            }
            actor.Blinking = false;
        }
        else
        {
            actor.Blinking = true;
            actor.Power -= amount;
            if (actor.Kind == 4)
            {
                actor.StateTimer = 8;
                return;
            }
            if (actor.Kind == 5)
            {
                (actor.State, actor.Step) = (5, 9);
                actor.Place(actor.X, actor.CenterY - 1);
                return;
            }
            actor.State = 3;
        }
        actor.Step = 8;
        actor.VelocityX = -dx * 2;
        actor.VelocityY = -dy * 2;
        double length = Math.Sqrt(actor.VelocityX * actor.VelocityX + actor.VelocityY * actor.VelocityY);
        if (length > 0) (actor.VelocityX, actor.VelocityY) = (actor.VelocityX * speed / length, actor.VelocityY * speed / length);
        else actor.VelocityX = -speed;
    }

    /// <summary>Hurts the player when the actor is on them (0x5253C8).</summary>
    public void Touch(Actor actor, Player local)
    {
        if (!actor.CanBeAffected || !host.CanBeHurt(local)) return;
        double dx = local.ProtectedX + 1.5 - actor.CenterX, dy = local.ProtectedY + 2 - actor.CenterY;
        if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1) return;
        host.HurtPlayer(local, actor.Kind == 7 ? 1 : 0.5, dx, dy);
        if (!actor.NoticeTextPending && actor.TouchTextPending) (actor.TouchTextPending, actor.Text, actor.TextTimer) = (false, actor.TouchText, 20);
    }

    /// <summary>One game tick of an actor (0x5254F0).</summary>
    public void Tick(Actor actor, Board? level, Player local, Board? playerLevel)
    {
        if (!host.Online || host.IsLevelLeader) host.Move(actor);
        Touch(actor, local);
        if (actor.Kind == 3) actor.Frame = actor.Frame % 2 + 2;
        if (actor.Kind == 6 && actor.Frame < 2) actor.Frame = actor.Frame % 2 + 4;
        if (actor.State == 5 && actor.Step < 0)
        {
            actor.State = DeadState;
            Remove(actor, level, local, playerLevel, true);
        }
        if (actor.TextTimer >= 0) actor.TextTimer--;
    }

    /// <summary>Takes the actor out of its level, raising event 8 when the player's level has none left (0x525B30).</summary>
    public void Remove(Actor actor, Board? level, Player local, Board? playerLevel, bool sound)
    {
        if (sound) host.Sound("compudead.wav", actor.X, actor.Y);
        if (level is not null)
        {
            level.Actors.Remove(actor);
            if (playerLevel == level && level.Actors.Count == 0) host.RaiseEvent(local, 8);
        }
        actor.Removed = true;
    }
}

/// <summary>The sprite tables an actor is drawn from, by the global that holds each.</summary>
public enum ActorSprites
{
    /// <summary>Global 0x5928A0.</summary>
    Special,

    /// <summary>Global 0x59312C, indexed by frame times four plus direction.</summary>
    Walking,

    /// <summary>Global 0x592C98.</summary>
    Dying,
}

/// <summary>What a drawn sprite is tied to (global 0x59276C).</summary>
public enum SpriteOwner
{
    None,
    Actor,
    Picture,
}

/// <summary>The drawing surface and tables an actor needs; each table entry packs sprite, x and y offsets.</summary>
public interface IActorCanvas
{
    /// <summary>The canvas counter at offset 0x258.</summary>
    int Counter { get; }

    /// <summary>Whether the actor has its own picture (offset 0xB8).</summary>
    bool HasPicture(Actor actor);

    IReadOnlyList<int> Sprites(ActorSprites table, int index);

    /// <summary>The water depth at a point (0x580D8C).</summary>
    int Depth(Board level, double x, double y);

    /// <summary>Draws a sprite (0x538348).</summary>
    void Sprite(int id, double x, double y, SpriteOwner owner);

    /// <summary>Draws centred text (0x5391C8).</summary>
    void Text(string text, double x, double y, int color);
}

public sealed partial class Actor
{
    /// <summary>Draws the actor, its shadow or water, its text and its death effect (0x5276FC).</summary>
    public void Draw(Board? level, IActorCanvas canvas)
    {
        if (level is null) return;
        SpriteOwner owner = SpriteOwner.None;
        if (State != 5 || Step >= 4) DrawBody(level, canvas, ref owner);
        if (State != 5 || Step >= 10 || Step < 0) return;
        foreach (int entry in canvas.Sprites(ActorSprites.Dying, 4 - Step / 2)) canvas.Sprite(Id16(entry), X + OffsetX(entry), Y + OffsetY(entry), owner);
    }

    private void DrawBody(Board level, IActorCanvas canvas, ref SpriteOwner owner)
    {
        foreach (int entry in Parts(canvas))
        {
            int id = Id16(entry);
            double x = X + OffsetX(entry), y = Y + OffsetY(entry);
            if ((uint)(id - 0x30) < 4 && Kind != 5) id = NextDirection + 0x30;
            if (JustShot && id is >= 0x6B and < 0x6F) continue;
            if (Kind == 9 && id >= 0x40) continue;
            if (Blinking && (uint)(id - 1) < 0x6A && (canvas.Counter & 1) > 0) continue;
            if (id is >= 0x30 and < 0x40 or >= 0x75 and < 0x83 or >= 0x68 and < 0x6B) owner = SpriteOwner.Actor;
            if (id is >= 0x6F and < 0x73)
            {
                if (!canvas.HasPicture(this)) continue;
                owner = SpriteOwner.Picture;
            }
            canvas.Sprite(id, x, y, owner);
            owner = SpriteOwner.None;
        }
        if (Kind is not (4 or 5))
        {
            int depth = canvas.Depth(level, X + 1, Y + 2);
            int sprite = depth >= 3 ? (canvas.Counter / 2 & 1) + 0x162 : depth >= 2 ? (canvas.Counter / 2 & 1) + 0x96
                : depth >= 1 ? Step % 2 + 0x160 : depth >= 0 ? Step % 2 + 0x16 : depth;
            if (sprite >= 0) canvas.Sprite(sprite, X, Y + 1, owner);
        }
        if (TextTimer >= 0 && Text.Length > 0) canvas.Text(Text, X + 1, Y - 2, 0xFFFFFF);
    }

    private IReadOnlyList<int> Parts(IActorCanvas canvas)
    {
        if (Kind == 4)
        {
            if (Step <= 10) return Array.Empty<int>();
            if (Step is <= 0x10 or > 0x2C) return canvas.Sprites(ActorSprites.Special, (Step - 0xB) % 2);
            if (Step <= 0x15) return canvas.Sprites(ActorSprites.Special, 2);
            if (Step <= 0x20)
            {
                IReadOnlyList<int> walking = canvas.Sprites(ActorSprites.Walking, Frame * 4 + Direction);
                int[] parts = new int[walking.Count];
                for (int i = 0; i < walking.Count - 1; i++) parts[i] = walking[i + 1];
                parts[^1] = canvas.Sprites(ActorSprites.Special, 0)[0];
                return parts;
            }
            return Step <= 0x24 ? canvas.Sprites(ActorSprites.Special, Step <= 0x22 ? 2 : 3) : Array.Empty<int>();
        }
        if (Kind != 5) return canvas.Sprites(ActorSprites.Walking, Frame * 4 + Direction);
        if (State == 5 || Step <= 10) return Array.Empty<int>();
        if (Step is <= 0x10 or > 0x25) return new[] { ((Step % 2 + 0x16) << 16) + 8 };
        int height = Coordinates.Floor(-Lift[10 - Math.Abs(Step - 0x1B)] * 8) & 0xFF;
        return new[] { height + 0x300000, 0x160008 };
    }

    private static int Id16(int entry) => (entry >> 16) & 0xFFFF;

    private static double OffsetX(int entry) => (sbyte)(entry >> 8) / 8.0;

    private static double OffsetY(int entry) => (sbyte)entry / 8.0;
}

public sealed partial class Actor
{
    private static readonly string[] DefaultImages = { "baddygray.png", "baddyblue.png", "baddyred.png", "baddyblue.png", "baddygray.png", "baddyhare.png", "baddyoctopus.png", "baddygold.png", "baddylizardon.png", "baddydragon.png" };
    private static readonly int[] StartPower = { 2, 3, 4, 3, 2, 1, 1, 6, 12, 8 };

    /// <summary>The picture the host shows for the actor (offset 0x30).</summary>
    public string ImageName { get; set; } = "";

    /// <summary>The properties last sent or received (offset 0xD8).</summary>
    public List<string>? SentProperties { get; private set; }

    /// <summary>Sets up an actor of a kind; mode is the game mode and facing the player's (0x524698).</summary>
    public static Actor Create(double x, double y, int kind, int id, string notice, string hit, string touch, string image, int mode, Player local, int facing, DelphiRandom random)
    {
        Actor actor = new() { Id = id, NoticeText = notice, HitText = hit, TouchText = touch, NoticeTextPending = true, HitTextPending = true, TouchTextPending = true, TextTimer = -1, TargetId = -1 };
        actor.Place(x, y);
        actor.Reset(kind, image, mode, random);
        if (mode != 0) return actor;
        bool near = Math.Abs(x - local.ProtectedX) + Math.Abs(y - local.ProtectedY) <= 30;
        actor.Direction = actor.NextDirection = near || actor.Kind == 1 ? (facing + 2) % 4 : local.ProtectedY > y ? 2 : 0;
        return actor;
    }

    /// <summary>Starts the actor over as a kind (0x524880).</summary>
    public void Reset(int kind, string image, int mode, DelphiRandom random)
    {
        Kind = kind;
        ImageName = image.Length > 0 ? image : DefaultImages[kind];
        Power = StartPower[kind];
        State = Frame = Step = 0;
        Direction = NextDirection = 2;
        switch (kind)
        {
            case 4:
                (State, Frame) = (6, 2);
                if (mode == 2) Step = 0x16;
                break;
            case 5:
                (State, HomeX, HomeY) = (7, X, Y);
                if (mode == 0)
                {
                    uint side = random.Next(4);
                    Place(X + (side == 1 ? -4 : side >= 2 ? 4 : 0), Y + (side == 0 ? -4 : 0));
                }
                if (mode == 2) Step = 0x11;
                break;
            case 6:
                Direction = NextDirection = 3;
                Frame = 4;
                Step = (int)random.Next(10) + 20;
                break;
            default:
                Step = (int)random.Next(20) + 40;
                break;
        }
    }

    /// <summary>One property as sent to the server, each number offset by 32 (0x526E8C).</summary>
    public string Property(int index) => index switch
    {
        0 => Code(Id),
        1 => Code(Round(X * 2)),
        2 => Code(Round(Y * 2)),
        3 => Code(Kind),
        4 => Code(Power) + Counted(ImageName == DefaultImages[Kind] ? "" : DefaultImages[Kind]),
        5 => Code(State),
        6 => Code(Step),
        7 => Code((Direction << 2) + NextDirection),
        8 => Counted(NoticeText),
        9 => Counted(HitText),
        10 => Counted(TouchText),
        _ => "",
    };

    /// <summary>Every property, each led by its number (0x527528).</summary>
    public List<string> Properties()
    {
        List<string> all = new();
        for (int i = 0; i < 11; i++) all.Add(Code(i) + Property(i));
        return all;
    }

    /// <summary>The message for what changed since the last call, or null; the first call only remembers (0x5275D0).</summary>
    public string? TakeChanges()
    {
        List<string> now = Properties();
        StringBuilder changes = new();
        for (int i = 0; SentProperties is not null && i < now.Count; i++)
        {
            if (now[i] != SentProperties[i]) changes.Append(now[i]);
        }
        SentProperties = now;
        return changes.Length > 0 ? Property(0) + changes : null;
    }

    /// <summary>Takes properties from the server; remove runs when the state says the actor died (0x5270D4).</summary>
    public void Apply(string data, Action remove)
    {
        while (data.Length > 1)
        {
            int index = data[0] - 32, value = data[1] - 32, used = 1;
            if (index is < 0 or > 10) return;
            switch (index)
            {
                case 0: Id = value; break;
                case 1:
                    Place(Math.Clamp(value / 2.0, 0, 63), Y);
                    HomeX = X;
                    break;
                case 2:
                    Place(X, Math.Clamp(value / 2.0, 0, 63));
                    HomeY = Y;
                    break;
                case 3:
                    Kind = value;
                    if (value == 4) Frame = 2;
                    if (value == 6) Frame = 4;
                    break;
                case 4:
                    Power = value;
                    int length = (data.Length > 2 ? data[2] : 0) - 32;
                    used = length + 2;
                    ImageName = length > 0 ? Copy(data, 4, length) : BaddyPictures.Of(Kind);
                    break;
                case 5:
                    (AwaitingHurtEcho, Blinking) = value == 3 ? (false, true) : (AwaitingHurtEcho, false);
                    if (!AwaitingHurtEcho) State = value;
                    if (value == 2 && NoticeTextPending) (NoticeTextPending, Text, TextTimer) = (false, NoticeText, 20);
                    if (value == 3 && HitTextPending) (HitTextPending, NoticeTextPending, Text, TextTimer) = (false, false, HitText, 20);
                    if (value == 9) remove();
                    break;
                case 6: Step = value; break;
                case 7: (Direction, NextDirection) = ((int)((uint)value >> 2), value & 3); break;
                default:
                    string text = Copy(data, 3, value);
                    if (index == 8) NoticeText = text;
                    else if (index == 9) HitText = text;
                    else TouchText = text;
                    used = value + 1;
                    break;
            }
            if (SentProperties is not null) SentProperties[index] = Code(index) + Property(index);
            if (used < 0) return;
            data = Copy(data, used + 2, data.Length - 1 - used);
        }
    }

    private static string Code(int value) => ((char)(byte)(value + 32)).ToString();

    private static string Counted(string text) => Code(text.Length) + text;

    private static int Round(double value) => (int)Math.Round(value + 0.0001);

    private static string Copy(string text, int index, int count)
    {
        int start = Math.Max(index, 1) - 1;
        return start >= text.Length || count <= 0 ? "" : text.Substring(start, Math.Min(count, text.Length - start));
    }
}

/// <summary>What actor movement asks of the rest of the game.</summary>
public interface IActorHost
{
    /// <summary>Whether the tile or something on it blocks the point (0x5811A4).</summary>
    bool Blocks(Board level, double x, double y);

    /// <summary>Plays a sound at a position (0x522998).</summary>
    void Sound(string name, double x, double y);

    /// <summary>Launches a projectile (0x57F8B0).</summary>
    void Launch(Board level, int sprite, double x, double y, int direction, int extra);

    /// <summary>Adds a level effect (0x57F7C0).</summary>
    void Effect(Board level, int kind, double x, double y);
}

/// <summary>Advances actors one step; point tables are indexed by direction.</summary>
public sealed class ActorMovement
{
    private static readonly (double X, double Y)[] Move = { (0, -0.25), (-0.25, 0), (0, 0.25), (0.25, 0) };
    private static readonly double[][] Body = Edge(0.1, 0.1, 1.9, 1.9);
    private static readonly double[][] Far = Edge(-0.5, -0.5, 2.5, 2.5);
    private static readonly double[][] Near = Edge(-0.1, -0.1, 2.1, 2.1);
    private static readonly int[] Sway = { 1, 1, 0, -1, -1, 0, 1, 1, 0, -1, -1, 0 };
    private static readonly (double X, double Y)[] Throw = { (4, -3), (-8, 5), (4, 12), (17, 5) };
    private static readonly (double X, double Y)[] Muzzle = { (12, -12), (-10, 0), (4, 3), (11, 0) };
    private static readonly (int X, int Y)[] Lead = { (-1, 11), (11, 1), (0, -11), (11, 1) };
    private readonly IActorHost host;
    private readonly ISightSurroundings around;
    private readonly DelphiRandom random;

    public ActorMovement(IActorHost host, ISightSurroundings around, DelphiRandom random) => (this.host, this.around, this.random) = (host, around, random);

    /// <summary>Runs the actor's current state once (0x525588).</summary>
    public void Update(Actor actor, Board? level, Player local)
    {
        if (level is null) return;
        switch (actor.State)
        {
            case 0: Wander(actor, level, local); break;
            case 1:
                actor.Step--;
                if (actor.Step >= 0) actor.NextDirection = (Sway[actor.Step / 4] + actor.Direction + 4) % 4;
                else
                {
                    actor.Direction = actor.NextDirection = (int)random.Next(4);
                    actor.State = 0;
                    actor.Step = (int)random.Next(20) + 40;
                }
                Notice(actor, level, local);
                break;
            case 2:
                if (actor.Step >= 6)
                {
                    actor.Step--;
                    if (!actor.Blinking) actor.Frame = actor.Step % 2;
                    break;
                }
                actor.Blinking = false;
                if (actor.Kind is 3 or 9) Shooter(actor, level, local);
                else Chase(actor, level, local);
                break;
            case 3 or 4: Flung(actor, level, local); break;
            case 5:
                if (actor.Step >= 0) actor.Step--;
                break;
            case 6: Act(actor, level, local); break;
            case 7: Hop(actor); break;
            case 8: Recover(actor, level); break;
        }
    }

    /// <summary>Starts chasing when the aimed character is seen within range (0x525BA4).</summary>
    public void Notice(Actor actor, Board level, Player local)
    {
        int facing = actor.Aim(level.Characters, local, around);
        if (Target(actor, local, 1, 1) is not { } target) return;
        if (!Sees(actor, local, actor.NextDirection, target) || actor.TargetDistance >= 20) return;
        (actor.State, actor.Step) = (2, 0x10);
        actor.Direction = actor.NextDirection = facing;
        actor.StateTimer = actor.ChaseSteps = 0;
        if (!actor.NoticeTextPending) return;
        (actor.NoticeTextPending, actor.Text, actor.TextTimer) = (false, actor.NoticeText, 20);
    }

    /// <summary>Walks towards the aimed character (0x525D00).</summary>
    public void Chase(Actor actor, Board level, Player local)
    {
        actor.Step = (actor.Step + 3) % 4;
        actor.Frame = actor.Step / 2;
        if (actor.Step == 0) host.Sound("steps.wav", actor.X, actor.Y);
        actor.Aim(level.Characters, local, around);
        if (Target(actor, local, 1, 1) is not { } target) return;
        bool seen = Sees(actor, local, actor.Direction, target);
        if (seen) actor.StateTimer = 0;
        else if (++actor.StateTimer > 40) (actor.State, actor.Step) = (1, 0x2C);
        if (actor.State != 2) return;
        double dx = target.X - (actor.X + 1), dy = target.Y - (actor.Y + 1), ax = Math.Abs(dx), ay = Math.Abs(dy);
        (int primary, int secondary) = Headings(dx, dy);
        double ratio = ay > ax ? ax / ay : ax > 0 ? ay / ax : 0;
        int wanted = primary;
        if (ay < 2 && ax < 2 && !seen) primary = actor.Direction;
        bool blocked = Hits(level, actor, Far[primary]), side = Hits(level, actor, Near[secondary]);
        if (wanted != primary && blocked)
        {
            primary = wanted;
            (blocked, side) = (Hits(level, actor, Far[primary]), Hits(level, actor, Near[secondary]));
        }
        actor.Direction = actor.NextDirection = primary;
        double speed = actor.Kind == 8 ? 3 : 2;
        if (!blocked && side) Shift(actor, speed, primary);
        else if (!blocked) actor.Place(Blend(actor.X, speed * Move[primary].X, speed * Move[secondary].X, ratio), Blend(actor.Y, speed * Move[primary].Y, speed * Move[secondary].Y, ratio));
        else if (!side) Shift(actor, speed, secondary);
        if (blocked) Unstick(actor, level);
    }

    /// <summary>Closes in and shoots (0x526374).</summary>
    public void Shooter(Actor actor, Board level, Player local)
    {
        if (actor.Kind == 9)
        {
            actor.Step = (actor.Step + 3) % 4;
            actor.Frame = actor.Step / 2;
        }
        else actor.Frame = 2;
        if (actor.StateTimer > 0)
        {
            if (--actor.StateTimer == 0) actor.Step = 0xC;
            return;
        }
        actor.Direction = actor.NextDirection = actor.Aim(level.Characters, local, around);
        if (Target(actor, local, 1, 1) is not { } target) return;
        if (actor.JustShot)
        {
            actor.JustShot = false;
            if (Sees(actor, local, actor.Direction, target))
            {
                (actor.State, actor.Step) = (1, 0x2C);
                return;
            }
        }
        if (actor.Direction is >= 0 and < 4) target = (target.X + Lead[actor.Direction].X, target.Y + Lead[actor.Direction].Y);
        double dx = target.X - (actor.X + 1), dy = target.Y - (actor.Y + 1), ax = Math.Abs(dx), ay = Math.Abs(dy);
        if ((ax < 1 && ay < 1) || actor.ChaseSteps > 40)
        {
            Shoot(actor, level);
            return;
        }
        actor.ChaseSteps++;
        host.Sound("steps.wav", actor.X, actor.Y);
        (int primary, int secondary) = Headings(dx, dy);
        bool blocked = Hits(level, actor, Far[primary]), side = Hits(level, actor, Near[secondary]);
        double oldX = actor.X, oldY = actor.Y;
        if (!blocked) Approach(actor, primary, ax, ay);
        if (!side) Approach(actor, secondary, ax, ay);
        if (blocked) Unstick(actor, level);
        bool stuck = actor.X == oldX && actor.Y == oldY;
        if (stuck || (actor.Direction is 1 or 3 && ay < 1 && ax >= 11) || (actor.Direction is 0 or 2 && ax < 1 && ay >= 11)) Shoot(actor, level);
    }

    /// <summary>Slides a hit actor and settles it (0x526D14).</summary>
    public void Flung(Actor actor, Board level, Player local)
    {
        if (actor.Step >= 3)
        {
            actor.Place(actor.X + actor.VelocityX, actor.Y + actor.VelocityY);
            bool blocked = false;
            foreach (double[] points in Body) blocked = blocked || Hits(level, actor, points);
            if (blocked) actor.Place(actor.X - actor.VelocityX, actor.Y - actor.VelocityY);
        }
        actor.Step--;
        if (actor.Step > 0)
        {
            if (actor.Step <= 3 && actor.Kind == 6) (actor.State, actor.Step) = (5, 9);
            return;
        }
        if (actor.Power <= 0)
        {
            (actor.State, actor.Step) = (5, 0xE);
            return;
        }
        if (actor.State == 3 && actor.HitTextPending) (actor.HitTextPending, actor.NoticeTextPending, actor.Text, actor.TextTimer) = (false, false, actor.HitText, 20);
        (actor.State, actor.Step) = (2, 0xC);
        actor.NextDirection = actor.Aim(level.Characters, local, around);
        actor.StateTimer = 0;
    }

    /// <summary>Starts the shot after closing in (0x526958).</summary>
    private void Shoot(Actor actor, Board level)
    {
        (actor.StateTimer, actor.JustShot) = (15, true);
        (double x, double y) = Muzzle[actor.Direction];
        host.Launch(level, actor.Direction + 0x6B, x / 8 + actor.X, y / 8 + actor.Y, actor.Direction, actor.Kind == 9 ? 2 : 0);
        actor.ChaseSteps = 0;
    }

    private void Wander(Actor actor, Board level, Player local)
    {
        if (actor.NextDirection != actor.Direction)
        {
            if ((actor.Step & 1) == 0) actor.Direction = actor.NextDirection;
            else actor.Step--;
        }
        else
        {
            actor.Step--;
            if (actor.Kind != 6 && actor.Step % 5 == 0) host.Sound("steps.wav", actor.X, actor.Y);
            if (actor.Step < 0) (actor.State, actor.Step) = actor.Kind == 6 ? (8, 0xD) : (1, 0x2C);
            else actor.Frame = actor.Step % 4 / 2 + (actor.Kind == 6 ? 4 : 0);
            if (actor.State == 0)
            {
                if (Hits(level, actor, Far[actor.Direction]))
                {
                    actor.NextDirection = (actor.Direction + 2) % 4;
                    actor.Direction = actor.Kind == 6 ? actor.NextDirection : (actor.Direction + 3) % 4;
                    if ((actor.Step & 1) == 0) actor.Step--;
                }
                else Shift(actor, actor.Kind is 6 or 8 ? 2 : 1, actor.Direction);
            }
        }
        if (actor.Kind != 6) Notice(actor, level, local);
    }

    private void Act(Actor actor, Board level, Player local)
    {
        actor.Step = (actor.Step + 1) % 0x2B;
        switch (actor.Step)
        {
            case 11: actor.Direction = 2; break;
            case 17: host.Effect(level, 0, Coordinates.Floor(actor.X), Coordinates.Floor(actor.Y)); break;
            case 22: actor.Direction = actor.Aim(level.Characters, local, around); break;
            case 25: Shoot(actor, level); break;
            case 33: (actor.Direction, actor.JustShot) = (2, false); break;
        }
        actor.NextDirection = actor.Direction;
        if (actor.StateTimer <= 0 || --actor.StateTimer > 0) return;
        actor.Blinking = false;
        if (actor.Power <= 0) (actor.State, actor.Step) = (5, 0xE);
    }

    private void Hop(Actor actor)
    {
        actor.Step = (actor.Step + 1) % 0x2E;
        if (actor.Step == 0 && ++actor.StateTimer % 2 == 0)
        {
            actor.Place(actor.HomeX, actor.HomeY);
            switch (random.Next(4))
            {
                case 0: actor.Place(actor.X, actor.Y - 4); break;
                case 1: actor.Place(actor.X - 4, actor.Y); break;
                case 2: actor.Place(actor.X, actor.Y + 4); break;
                case 3: actor.Place(actor.X + 4, actor.Y); break;
            }
        }
        if (actor.Step == 0x10) host.Sound("frog.wav", actor.X, actor.Y);
    }

    private void Recover(Actor actor, Board level)
    {
        switch (--actor.Step)
        {
            case 0:
                actor.Direction = actor.NextDirection = (int)random.Next(4);
                actor.State = 0;
                actor.Step = (int)random.Next(10) + 20;
                break;
            case 2: actor.Frame = 4; break;
            case 6:
                actor.Frame = 7;
                host.Launch(level, 0x83, Throw[actor.Direction].X / 8 + actor.X, Throw[actor.Direction].Y / 8 + actor.Y, actor.Direction, -1);
                break;
            case 10: actor.Frame = 6; break;
        }
    }

    /// <summary>The aimed point from the actor's own reference, or nothing when there is no one to follow.</summary>
    private (double X, double Y)? Target(Actor actor, Player local, double selfX, double selfY)
    {
        if (actor.TargetId < 0)
        {
            if (local.Values[8] == 1 && (local.EnabledFeatures & 2) > 0) return null;
            return (local.ProtectedX + 1.5, local.ProtectedY + 2);
        }
        if (!around.CanLookUp || around.Find(actor.TargetId) is not { } other) return null;
        return (other.X + 1.5, other.Y + 2);
    }

    private bool Sees(Actor actor, Player local, int direction, (double X, double Y) target) =>
        Sight.CanSee(local, around, direction, actor.TargetId, actor.X + 1, actor.Y + 1, target.X, target.Y);

    private static (int Primary, int Secondary) Headings(double dx, double dy) =>
        Math.Abs(dy) > Math.Abs(dx) ? (dy > 0 ? 2 : 0, dx > 0 ? 3 : 1) : (dx > 0 ? 3 : 1, dy > 0 ? 2 : 0);

    private bool Hits(Board level, Actor actor, double[] points)
    {
        for (int i = 0; i < points.Length; i += 2)
        {
            if (host.Blocks(level, actor.X + points[i], actor.Y + points[i + 1])) return true;
        }
        return false;
    }

    private static void Shift(Actor actor, double speed, int direction) => actor.Place(Move[direction].X * speed + actor.X, Move[direction].Y * speed + actor.Y);

    /// <summary>The value plus a step plus a scaled step, rounded once as the original's extended arithmetic does.</summary>
    private static double Blend(double value, double step, double side, double ratio)
    {
        double product = side * ratio, low = Math.FusedMultiplyAdd(side, ratio, -product);
        (double first, double firstError) = Sum(value, step);
        (double second, double secondError) = Sum(first, product);
        return second + (firstError + secondError + low);
    }

    private static (double Total, double Error) Sum(double a, double b)
    {
        double total = a + b, part = total - a;
        return (total, (a - (total - part)) + (b - part));
    }

    private static void Approach(Actor actor, int direction, double ax, double ay)
    {
        if (ax >= 1) actor.Place(2 * Move[direction].X + actor.X, actor.Y);
        if (ay >= 1) actor.Place(actor.X, 2 * Move[direction].Y + actor.Y);
    }

    private void Unstick(Actor actor, Board level)
    {
        actor.Place(Coordinates.Floor(actor.X * 2) / 2.0, Coordinates.Floor(actor.Y * 2) / 2.0);
        for (int i = 0; i < 4; i++)
        {
            if (Hits(level, actor, Body[actor.Direction])) actor.Place(actor.X + (i == 1 ? 0.5 : i == 3 ? -0.5 : 0), actor.Y + (i == 0 ? 0.5 : i == 2 ? -0.5 : 0));
        }
    }

    /// <summary>Three points along each side: top, left, bottom, right.</summary>
    private static double[][] Edge(double left, double top, double right, double bottom) => new[]
    {
        new[] { 0.1, top, 1, top, 1.9, top },
        new[] { left, 0.1, left, 1, left, 1.9 },
        new[] { 0.1, bottom, 1, bottom, 1.9, bottom },
        new[] { right, 0.1, right, 1, right, 1.9 },
    };
}

/// <summary>What the movement code keeps on an actor.</summary>
public sealed partial class Actor
{
    /// <summary>The direction to turn to (offset 0x68).</summary>
    public int NextDirection { get; set; }

    public int Frame { get; set; }

    public int Kind { get; set; }

    public int Power { get; set; }

    /// <summary>Steps taken toward the target (offset 0x84).</summary>
    public int ChaseSteps { get; set; }

    /// <summary>The step of a flung actor (offsets 0x8C and 0x94).</summary>
    public double VelocityX { get; set; }

    public double VelocityY { get; set; }

    /// <summary>Where the actor returns to (offsets 0x9C and 0xA4).</summary>
    public double HomeX { get; set; }

    public double HomeY { get; set; }

    /// <summary>Offset 0xB4.</summary>
    public bool Blinking { get; set; }

    /// <summary>Offset 0xB5.</summary>
    public bool JustShot { get; set; }

    /// <summary>The shown text (offset 0xC8) and the ones for noticing and being hit (0xBC, 0xC0).</summary>
    public string Text { get; set; } = "";

    public string NoticeText { get; set; } = "";

    public string HitText { get; set; } = "";

    /// <summary>Offset 0xCC.</summary>
    public bool NoticeTextPending { get; set; }

    /// <summary>Offset 0xCD.</summary>
    public bool HitTextPending { get; set; }

    public int TextTimer { get; set; }

    /// <summary>The actor's number on the server (offset 0x88).</summary>
    public int Id { get; set; }

    /// <summary>Hurt locally, until the same state arrives (offset 0xB6).</summary>
    public bool AwaitingHurtEcho { get; set; }

    /// <summary>Whether the touch text is still to be shown (offset 0xCE) and that text (0xC4).</summary>
    public bool TouchTextPending { get; set; }

    public string TouchText { get; set; } = "";

    /// <summary>Set once taken out of its level (offset 0x5C).</summary>
    public bool Removed { get; set; }

    /// <summary>Two below the position (0x526E70).</summary>
    public double Bottom => Y + 2;

    /// <summary>Places the actor directly, without moving attached objects.</summary>
    public void Place(double x, double y) => (X, Y) = (x, y);
}

/// <summary>Who is shooting: place, size in pixels, whether it has a picture or is a character.</summary>
public readonly record struct Shooter(double X, double Y, bool HasPicture, bool Character, int Width, int Height);

/// <summary>A shot aimed at the player.</summary>
public static class AimedShot
{
    private const double Pixels = 16, CharacterHeight = 4, Reach = 2, TargetX = 1.5, TargetY = 2, Half = 0.5;

    /// <summary>The start two tiles out from the shooter's middle and the unit direction toward the player, straight down when they coincide (original 0x4EBDD8).</summary>
    public static (double X, double Y, double DirectionX, double DirectionY) Aim(Shooter from, double playerX, double playerY)
    {
        double x = from.X, y = from.Y;
        if (from.HasPicture || from.Character)
        {
            x += from.Width / Pixels / 2;
            y += (from.Character ? CharacterHeight : from.Height / Pixels) / 2;
        }
        double dx = playerX + TargetX - x, dy = playerY + TargetY - y, length = Math.Sqrt(dx * dx + dy * dy);
        (dx, dy) = length != 0 ? (dx / length, dy / length) : (0, 1);
        return (x - Half + Reach * dx, y - Half + Reach * dy, dx, dy);
    }
}

/// <summary>The jump along an arc the player makes in a direction, one step a tick (original 0x53DC6C).</summary>
public static class ArcMove
{
    private static readonly double[] Across = { 1.0, 2.0, 3.0, 3.8, 4.5, 5.2, 5.8, 6.5 };
    private static readonly double[] Sideways = { -0.2, -0.5, 0.0, 0.5, 1.1, 1.7, 2.3, 3.0 };
    private static readonly double[] Down = { -0.2, 0.2, 0.5, 1.5, 2.8, 4.0, 5.4, 7.0 };
    private static readonly double[] Up = { 1.5, 2.7, 3.8, 4.5, 5.0, 5.2, 5.2, 5.0 };

    /// <summary>The place for the step at the number of ticks left (eight to one), from the place the arc began and the direction (0 up, 1 left, 2 down, 3 right); other directions leave the place.</summary>
    public static (double X, double Y) Place(int direction, int ticksLeft, double startX, double startY)
    {
        int step = 8 - ticksLeft;
        return direction switch
        {
            0 => (startX, startY - Up[step]),
            1 => (startX - Across[step], startY + Sideways[step]),
            2 => (startX, startY + Down[step]),
            3 => (startX + Across[step], startY + Sideways[step]),
            _ => (double.NaN, double.NaN),
        };
    }

    /// <summary>Moves the player one step, counts the tick down and, when none is left, asks for the standing state (state 0).</summary>
    public static void Tick(Player player, IPlayerStateHost host, int direction, ref int ticksLeft, double startX, double startY)
    {
        (double x, double y) = Place(direction, ticksLeft, startX, startY);
        if (!double.IsNaN(x))
        {
            player.SetX(x);
            player.SetY(y);
        }
        if (--ticksLeft <= 0) player.RequestState(0, host);
    }
}

/// <summary>Whether something drawn needs the colour blending path.</summary>
public static class Blending
{
    /// <summary>Needed when any of red, green, blue or alpha is below full, zoom differs from one or a draw mode is set; without full blending support only a changed alpha outside mode one counts (original 0x563768, 0x5583C4).</summary>
    public static bool Needed(double red, double green, double blue, double alpha, double zoom, int mode, bool supported)
    {
        bool needed = red < 1 || green < 1 || blue < 1 || alpha < 1 || zoom != 1 || mode > 0;
        return supported ? needed : needed && alpha != 1 && mode != 1;
    }
}

/// <summary>The body picture of a player: a picture whose number is a hundred or more is a custom one.</summary>
public sealed class BodyPicture
{
    private string fileName = "";

    /// <summary>The file name kept when it was not handed to the loader.</summary>
    public string FileName => fileName;

    /// <summary>Whether the last picture was handed straight to the loader.</summary>
    public bool Loaded { get; private set; }

    /// <summary>Whether the last picture has a number below a hundred.</summary>
    public bool Standard { get; private set; } = true;

    /// <summary>Takes the number between "body" and the first dot as the sprite number, then either loads the name or keeps it (original 0x5725B8).</summary>
    public void Set(string name, bool load, Action<string> loader)
    {
        Standard = !IsCustom(name);
        Loaded = load;
        if (load) loader(name);
        else fileName = name;
    }

    /// <summary>Whether the digits between "body" and the first dot are a number of one hundred or more; a malformed number throws.</summary>
    public static bool IsCustom(string name)
    {
        int body = name.IndexOf("body", StringComparison.Ordinal) + 1, dot = name.IndexOf('.') + 1;
        return body > 0 && body + 4 < dot && ParseNumber(name.Substring(body + 3, dot - body - 4)) >= 100;
    }

    private static int ParseNumber(string text)
    {
        text = text.TrimStart(' ');
        if (text.StartsWith('$') || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            string digits = text.Substring(text[0] == '$' ? 1 : 2);
            if (digits.Length == 0 || digits.Length > 8 || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint wide)) throw new FormatException(text);
            return (int)wide;
        }
        if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number)) throw new FormatException(text);
        return number;
    }
}

/// <summary>Where the emoticon is placed against its owner (original 0x52C000, 0x52C03C, used at 0x52BEFD).</summary>
public static class CameraTarget
{
    private const double Across = 2, Up = 5, Riding = 1.7;

    /// <summary>The focused point's, or else two tiles right of the player (original 0x52C000).</summary>
    public static double X(double? focus, double player) => (focus ?? player) + Across;

    /// <summary>The focused point's, or else the player's, five tiles up, and 1.7 more when riding (original 0x52C03C).</summary>
    public static double Y(double? focus, double player, bool riding) => (focus ?? player) - Up - (riding ? Riding : 0);
}

/// <summary>A thrown thing as it leaves the player: where it is, the ground below, what it looks like and where it heads.</summary>
public sealed record ThrownThing(double X, double Y, double Ground, int Sprite, int Content, int Extra, int Speed, int Direction);

/// <summary>The player and what they carry or take hold of.</summary>
public interface ICarrier<TThing> where TThing : class
{
    bool HasLevel { get; }
    double X { get; }
    double Y { get; }
    int Direction { get; }
    int CarriedSprite { get; set; }
    int Content { get; set; }
    int Extra { get; set; }
    bool Carrying { set; }
    bool Online { get; }
    int Pause { set; }
    void Add(ThrownThing thing);
    void ReportThrow();
    TThing? FindAhead(double x, double y, int direction);
    (double X, double Y) PlaceOf(TThing thing);
    void Hold(TThing thing, double offsetX, double offsetY, int state);
    void SetState(int state);
    void Burst(double x, double y);
    void Sound(Cue cue);
}

/// <summary>Sounds the carrying actions make.</summary>
public enum Cue { Throw, Grab, Break }

/// <summary>Throwing, dropping and taking hold.</summary>
public static class Carrying
{
    private const double Aside = 0.5, Above = 1.375, Below = 1, AheadX = 1.5, AheadY = 2, FromY = 1;
    private const int Flight = 9, Taken = 3, Lifting = 8, Lift = 10, Breakable = 0x105;

    /// <summary>Sends the carried thing flying the way the player faces and empties their hands (original 0x532578).</summary>
    public static void Throw<TThing>(ICarrier<TThing> player) where TThing : class
    {
        if (!player.HasLevel) return;
        player.Add(new ThrownThing(player.X + Aside, player.Y - Above, player.Y + Below, player.CarriedSprite, player.Content, player.Extra, Flight, player.Direction));
        player.Carrying = false;
        player.Content = 0;
        player.Extra = 0;
        player.CarriedSprite = -1;
        if (player.Online) player.ReportThrow();
        player.Sound(Cue.Throw);
    }

    /// <summary>Stops carrying; an empty breakable thing bursts at the feet (original 0x532674).</summary>
    public static void Drop<TThing>(ICarrier<TThing> player) where TThing : class
    {
        player.Carrying = false;
        if (player.Content != 0 || player.CarriedSprite != Breakable || !player.HasLevel) return;
        player.Burst(player.X + Aside, player.Y + Below);
        player.Sound(Cue.Break);
    }

    /// <summary>Takes hold of the thing ahead, keeping where it sits relative to the player (original 0x53249C).</summary>
    public static void TakeHold<TThing>(ICarrier<TThing> player) where TThing : class
    {
        if (!player.HasLevel || player.FindAhead(player.X + AheadX, player.Y + AheadY, player.Direction) is not { } thing) return;
        (double x, double y) = player.PlaceOf(thing);
        player.Hold(thing, x - (player.X + Aside), y - (player.Y + FromY), Taken);
        player.SetState(Lifting);
        player.Pause = Lift;
        player.Sound(Cue.Grab);
    }
}

/// <summary>Another being in the level that can be aimed at.</summary>
public class Character : LevelObject
{
    /// <summary>The number it is looked up by (offset 0x11C).</summary>
    public int Id { get; set; }

    /// <summary>The status byte the server sends (offset 0x1BC).</summary>
    public byte StatusBits { get; set; }

    /// <summary>Set when a new position arrives (offset 0x180).</summary>
    public bool HasMoved { get; set; }

    /// <summary>The place of its level in the map (offsets 0x30 and 0x34).</summary>
    public int Column { get; set; }

    public int Row { get; set; }

    /// <summary>The first status bit (offset 0x1C0).</summary>
    public bool IsPaused { get; set; }

    /// <summary>Hits pass until a new position arrives (offset 0x1C2).</summary>
    public bool IgnoresHits { get; set; }
}

/// <summary>What of a character goes into its NPC script; null files are left out.</summary>
public sealed record CharacterLook(string Head, IReadOnlyList<int> Colors, string Name, string Chat, string? Sword, int SwordPower, string? Shield, int ShieldPower, string? Horse, string Body, IReadOnlyList<string> Attributes, int Direction, int Sprite, (string Name, string Parameters)? Animation, int Alignment, double Hearts, double X, double Y);

/// <summary>Writing a character as an NPC script.</summary>
public static class CharacterExport
{
    private const string End = ";\u00A7";
    private const int Colors = 8, DefaultAlignment = 50;
    /// <summary>The colour names a character's parts take, by index.</summary>
    public static readonly string[] ColorNames = { "white", "yellow", "orange", "pink", "red", "darkred", "lightgreen", "green", "darkgreen", "lightblue", "blue", "darkblue", "brown", "cynober", "purple", "darkpurple", "lightgray", "gray", "black", "transparent" };

    /// <summary>The script that rebuilds the character; powers and hearts are left out when asked (original 0x50E6D4).</summary>
    public static string Script(CharacterLook look, bool omitStats, Func<double, string> number, Func<int, string>? colorName = null)
    {
        StringBuilder script = new("// Graal2002 NPC by Stefan Knorr\u00A7if (created) {\u00A7  // Initialize the attributes\u00A7  showcharacter;\u00A7");
        void Line(string start, string value) => script.Append("  ").Append(start).Append(value).Append(End);
        colorName ??= color => ColorNames[color];
        Line("setcharprop #3,", look.Head);
        for (int part = 0; part < Colors; part++) Line($"setcharprop #C{part},", colorName(look.Colors[part]));
        Line("setcharprop #n,", look.Name);
        Line("setcharprop #c,", look.Chat);
        if (look.Sword is not null) Line("setcharprop #1,", look.Sword);
        if (!omitStats) Line("swordpower = ", $"{look.SwordPower}");
        if (look.Shield is not null) Line("setcharprop #2,", look.Shield);
        if (!omitStats) Line("shieldpower = ", $"{look.ShieldPower}");
        if (look.Horse is not null) Line("setcharprop #5,", look.Horse);
        Line("setcharprop #8,", look.Body);
        for (int index = 0; index < look.Attributes.Count; index++)
            if (look.Attributes[index].Length > 0) Line($"setcharprop #P({index + 1}),", look.Attributes[index]);
        Line("dir = ", $"{look.Direction}");
        if (look.Sprite > 0) Line("sprite = ", $"{look.Sprite}");
        else if (look.Animation is { } animation) Line("setcharani ", animation.Name + "," + animation.Parameters);
        if (look.Alignment != DefaultAlignment) Line("ap = ", $"{look.Alignment}");
        if (!omitStats) Line("hearts = ", number(look.Hearts));
        Line("x = ", number(look.X));
        Line("y = ", number(look.Y));
        return script.Append("}\u00A7").ToString();
    }
}

/// <summary>Small things read from a character.</summary>
public static class CharacterFacts
{
    private static readonly int[] AddressSlots = { 2, 0xA, 0xF, 6, 0xD, 4 };

    /// <summary>The network address kept in six slots of six bits, the lowest first (original 0x564A5C).</summary>
    public static uint Address(Func<int, int> slot)
    {
        uint address = 0;
        for (int at = 0; at < AddressSlots.Length; at++) address = unchecked(address + ((uint)slot(AddressSlots[at]) << at * 6));
        return address;
    }

    /// <summary>The direction shown: a carrier in the fourth kind of pose turns one on, the fifth kind turns by half its frame while under eight; none of it applies in the two modes that draw plainly or without a pose (original 0x565C00).</summary>
    public static int ShownFacing(int facing, bool plain, int? poseKind, int carried, int frame)
    {
        if (plain || poseKind is null) return facing;
        if (carried != 0 && poseKind == 4) facing = (facing + 1) % 4;
        if (poseKind == 5 && frame < 8) facing = (facing + frame / 2) % 4;
        return facing;
    }

    /// <summary>The way a pose of the fourth kind is drawn when facing a direction; other poses keep the direction (original 0x565B94).</summary>
    public static int DrawnDirection(int direction, int? poseKind, bool special) => special || poseKind != 4 ? direction : direction switch { 0 => 3, 2 => 1, 1 or 3 => 0, _ => direction };

    /// <summary>The drawing order: by the upper then the lower half of the stored depth, then by number (original 0x5659E4).</summary>
    public static int Compare(double depth, int number, double otherDepth, int otherNumber)
    {
        long bits = BitConverter.DoubleToInt64Bits(depth), other = BitConverter.DoubleToInt64Bits(otherDepth);
        int high = (int)(bits >> 32), otherHigh = (int)(other >> 32), low = (int)bits, otherLow = (int)other;
        if (high != otherHigh) return unchecked(high - otherHigh);
        return low != otherLow ? unchecked(low - otherLow) : unchecked(number - otherNumber);
    }

    /// <summary>The level a character stands on: its carrier object's when that has one, else its own (original 0x568770).</summary>
    public static TLevel? Level<TLevel>(TLevel? carriers, TLevel? own) where TLevel : class => carriers ?? own;

    /// <summary>Changes the switch and tells others when online and it is not the local player's (original 0x5668B4).</summary>
    public static void Switch(ref bool current, bool wanted, bool online, bool local, Action<bool> tell)
    {
        if (current == wanted) return;
        current = wanted;
        if (online && !local) tell(wanted);
    }

    /// <summary>A twentieth of a second more standing still, or none while busy; past three seconds the resting animation is wanted (original 0x5662AC).</summary>
    public static void Rest(ref double still, bool busy, Action settle)
    {
        still = busy ? 0 : still + 0.05;
        if (!busy && still > 3) settle();
    }

    /// <summary>The way a nickname is kept in memory (original 0x564AC8).</summary>
    public static string Disguise(string name) => string.Create(name.Length, name, (made, from) =>
    {
        for (int at = 0; at < made.Length; at++) made[at] = (char)(byte)~(from[at] + 7);
    });

    /// <summary>Where on the sheet the player list's message mark lies, or nothing: an answered one, mass, guild or personal message waiting, else messages kept (original 0x566134).</summary>
    public static (int X, int Y)? MessageMark(string message, bool answered, int kept)
    {
        if (message.Length > 0)
        {
            if (answered) return (0x9E, 0x10);
            if (message.StartsWith("\"Mass message:\"", StringComparison.Ordinal)) return (0x9E, 0);
            return message.StartsWith("\"Guild message:\"", StringComparison.Ordinal) ? (0xAE, 0) : (0x8E, 0x10);
        }
        return kept > 0 ? (0x8E, 0) : null;
    }
}

/// <summary>A character's health and sword strength in its protected slots.</summary>
public static class CharacterHearts
{
    private const int Low = 7, Sword = 8, High = 0x10, Strongest = 3, Otherwise = 2;

    /// <summary>Half hearts split over two slots of six bits (original 0x5648A8).</summary>
    public static double Get(Func<int, int> slot, bool isPlayer, Action emptied)
    {
        double hearts = (slot(Low) + (slot(High) << 6)) / 2.0;
        if (isPlayer && !(hearts > 0)) emptied();
        return hearts;
    }

    /// <summary>Keeps the health, never below nothing, in half hearts (original 0x564828).</summary>
    public static void Set(Action<int, int> slot, bool isPlayer, double hearts, Action emptied)
    {
        int halves = Coordinates.Floor(Math.Max(0, hearts) * 2 + 0.5);
        if (isPlayer && halves <= 0) emptied();
        slot(Low, halves);
        slot(High, halves >>> 6);
    }

    /// <summary>The sword strength, anything out of range counting as two (original 0x564974).</summary>
    public static int SetSword(Action<int, int> slot, int strength)
    {
        if (strength is < 0 or > Strongest) strength = Otherwise;
        slot(Sword, strength);
        return strength;
    }
}

/// <summary>Finding the thing the player stands at and faces.</summary>
public static class FacedObject
{
    private const double CentreX = 1.0, CentreY = 1.25, Reach = 1.5;

    /// <summary>The first free thing within a tile and a half whose middle lies ahead (0 up, 1 left, 2 down, 3 right; any other direction takes it anywhere), or -1 (original 0x57D7B4).</summary>
    public static int Find(IReadOnlyList<(double X, double Y, bool Busy)> things, double x, double y, int direction)
    {
        for (int at = 0; at < things.Count; at++)
        {
            double across = x - (things[at].X + CentreX), down = y - (things[at].Y + CentreY);
            if (things[at].Busy || !(Math.Abs(across) < Reach) || Math.Abs(down) > Reach) continue;
            if (direction switch { 0 => down > 0, 1 => across > 0, 2 => down < 0, 3 => across < 0, _ => true }) return at;
        }
        return -1;
    }
}

/// <summary>Probing the two spots just in front of a place for a direction.</summary>
public static class FacingProbe
{
    /// <summary>The two spots a half tile either side of the line two and a half tiles from the place in the direction (0 up, 1 left, 2 down, 3 right; the listing's second pushed argument is the vertical one, as the call to the NPC search 0x57D38C shows); another direction gives the place twice (original 0x53DA9C).</summary>
    public static ((double X, double Y) First, (double X, double Y) Second) Spots(int direction, double x, double y) => direction switch
    {
        0 => ((x - 0.5, y - 2.5), (x + 0.5, y - 2.5)),
        1 => ((x - 2.5, y - 0.5), (x - 2.5, y + 0.5)),
        2 => ((x - 0.5, y + 2.5), (x + 0.5, y + 2.5)),
        3 => ((x + 2.5, y - 0.5), (x + 2.5, y + 0.5)),
        _ => ((x, y), (x, y)),
    };

    /// <summary>Whether the first spot, or when it hits nothing the second, hits something, which then gets the event (original 0x53DA9C).</summary>
    public static bool Strike(int direction, double x, double y, Func<double, double, bool> hits, Action fire)
    {
        ((double x1, double y1), (double x2, double y2)) = Spots(direction, x, y);
        if (!hits(x1, y1) && !hits(x2, y2)) return false;
        fire();
        return true;
    }
}

/// <summary>Whether a spot lies within reach in front of the player for a direction.</summary>
public static class FacingReach
{
    /// <summary>For a kind from 9 to 13 and a direction (0 up, 1 left, 2 down, 3 right), the spot moved by (1.5, 2) lies within four tiles on the facing side and within two across of the player's own moved place; the result is the offset between the two halved, or nothing (original 0x53E5C8).</summary>
    public static (double X, double Y)? Test(bool blockedMode, int state, int kind, int direction, double playerX, double playerY, double spotX, double spotY)
    {
        if (blockedMode || state == 3 || (uint)(kind - 9) >= 5) return null;
        spotX += 1.5;
        spotY += 2.0;
        double x = playerX + 1.5, y = playerY + 2.0, dx = x - spotX, dy = y - spotY, acrossX = Math.Abs(dx), acrossY = Math.Abs(dy);
        bool within = direction switch
        {
            0 => spotY >= y && y + 4.0 >= spotY && acrossX <= 2.0,
            1 => spotX >= x && x + 4.0 >= spotX && acrossY <= 2.0,
            2 => spotY <= y && y - 4.0 <= spotY && acrossX <= 2.0,
            3 => spotX <= x && x - 4.0 <= spotX && acrossY <= 2.0,
            _ => false,
        };
        return within ? (dx / 2.0, dy / 2.0) : null;
    }
}

/// <summary>A thing that counts down its life and flickers between two tiles at the end.</summary>
public static class FadingThing
{
    private const int Flicker = 0x1E;
    private static readonly int[] Tiles = { 65, 66, 321, 66, 347, 348 };

    /// <summary>One step of the count: the time left, the tile to show once under thirty for kinds one to three, and whether it is spent below zero (original 0x57E208).</summary>
    public static (int Left, int? Tile, bool Spent) Step(int left, int kind)
    {
        left--;
        int? tile = left < Flicker && kind is >= 1 and <= 3 && left >= 0 ? Tiles[(kind - 1) * 2 + left % 2] : null;
        return (left, tile, left < 0);
    }
}

/// <summary>What the ground under a player makes of them.</summary>
public enum Stance { Unchanged, Swim, Sit, Sleep }

/// <summary>Swimming, sitting and sleeping by the tiles under the player.</summary>
public static class Footing
{
    private const int Water = 11, Chair = 3, Bed = 4;

    /// <summary>Water under the feet (tile kind eleven, tested at 0x53EE1C) swims and a chair tile there sits; bed tiles on both sides sleep, moving a player who is only half on them down to a whole row. Riding, carrying or another state prevents each (original 0x53D72C).</summary>
    public static Stance Check(Func<int, double, double, bool> isKind, ref double y, double x, bool free)
    {
        if (!free) return Stance.Unchanged;
        if (isKind(Water, x + 1.5, y + 2)) return Stance.Swim;
        if (isKind(Chair, x + 1.5, y + 2)) return Stance.Sit;
        if (!(isKind(Bed, x + 1, y) || isKind(Bed, x + 1, y + 0.5)) || !(isKind(Bed, x + 1.8, y) || isKind(Bed, x + 1.8, y + 0.5))) return Stance.Unchanged;
        if (!isKind(Bed, x + 1, y) && !isKind(Bed, x + 1.8, y)) y += 0.5;
        y = Math.Round(y);
        return Stance.Sleep;
    }
}

/// <summary>A rectangle of a picture named by kind or file.</summary>
public sealed record GaniSprite(string Image, int X, int Y, int Width, int Height);

/// <summary>A sprite placed in a frame.</summary>
public readonly record struct GaniPiece(int Sprite, int X, int Y);

/// <summary>One step of an animation: its pieces by direction and the extra ticks it waits.</summary>
public sealed class GaniFrame
{
    public List<IReadOnlyList<GaniPiece>> Directions { get; } = new();

    public int Wait { get; set; }

    /// <summary>The sound files the step starts ("PLAYSOUND" lines).</summary>
    public List<string> Sounds { get; } = new();

    /// <summary>Where each sound plays from the owner's place in tiles: 1.5 and 2 unless the line gives both (original 0x56DB37 to 0x56DBA7).</summary>
    public List<(double X, double Y)> SoundPlaces { get; } = new();

    /// <summary>The waits given before each sound in the step, so a sound after WAIT n plays n ticks into it (original +0x18 from the step's wait, 0x56DB28, compared at 0x570A3D).</summary>
    public List<int> SoundTicks { get; } = new();
}

/// <summary>An animation read from a ".gani" file.</summary>
public sealed class Gani
{
    public Dictionary<int, GaniSprite> Sprites { get; } = new();

    public Dictionary<int, List<GaniPiece>> Attached { get; } = new();

    public List<GaniFrame> Frames { get; } = new();

    public Dictionary<string, string> Defaults { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Loop { get; private set; }

    public bool Continuous { get; private set; }

    public bool SingleDirection { get; private set; }

    public string SetBackTo { get; private set; } = "";

    /// <summary>Reads the sprites, attachments, settings and frames, skipping script and movie parts it does not draw (original 0x56D770).</summary>
    public static Gani Read(IEnumerable<string> lines)
    {
        Gani gani = new();
        GaniFrame? frame = null;
        bool animating = false, script = false;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (script) script = line != "SCRIPTEND";
            else if (line.Length == 0) continue;
            else if (animating)
            {
                if (line == "ANIEND")
                {
                    gani.Keep(ref frame);
                    animating = false;
                }
                else if (words[0] == "WAIT")
                {
                    GaniFrame? target = frame is { Directions.Count: > 0 } ? frame : gani.Frames.LastOrDefault();
                    if (target is not null && words.Length > 1) target.Wait += Whole(words[1]);
                }
                else if (words[0] == "PLAYSOUND")
                {
                    GaniFrame? target = frame is { Directions.Count: > 0 } ? frame : gani.Frames.LastOrDefault();
                    if (target is not null && words.Length > 1)
                    {
                        double across = 1.5, down = 2;
                        if (words.Length >= 4 && double.TryParse(words[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x))
                        {
                            across = x;
                            if (double.TryParse(words[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double y)) down = y;
                        }
                        target.Sounds.Add(words[1]);
                        target.SoundPlaces.Add((across, down));
                        target.SoundTicks.Add(target.Wait);
                    }
                }
                else
                {
                    List<GaniPiece> pieces = line.Split(',').Select(part => part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(part => part.Length >= 3).Select(part => new GaniPiece(Whole(part[0]), Whole(part[1]), Whole(part[2]))).Where(piece => gani.Sprites.ContainsKey(piece.Sprite)).ToList();
                    if (pieces.Count == 0) continue;
                    frame ??= new GaniFrame();
                    frame.Directions.Add(pieces);
                    if (frame.Directions.Count >= (gani.SingleDirection ? 1 : 4)) gani.Keep(ref frame);
                }
            }
            else if (words[0] == "SPRITE" && words.Length >= 7) gani.Sprites[Whole(words[1])] = new GaniSprite(words[2], Whole(words[3]), Whole(words[4]), Whole(words[5]), Whole(words[6]));
            else if (words[0] == "ATTACHSPRITE" && words.Length >= 5)
            {
                int parent = Whole(words[1]), child = Whole(words[2]);
                if (!gani.Sprites.ContainsKey(parent) || !gani.Sprites.ContainsKey(child)) continue;
                if (!gani.Attached.TryGetValue(parent, out List<GaniPiece>? list)) gani.Attached[parent] = list = new();
                list.Add(new GaniPiece(child, Whole(words[3]), Whole(words[4])));
            }
            else if (line == "ANI") animating = true;
            else if (line == "SCRIPT") script = true;
            else if (line == "LOOP") gani.Loop = true;
            else if (line == "CONTINUOUS") gani.Continuous = true;
            else if (line == "SINGLEDIRECTION") gani.SingleDirection = true;
            else if (words[0] == "SETBACKTO" && words.Length > 1) gani.SetBackTo = words[1];
            else if (words[0].StartsWith("DEFAULT", StringComparison.Ordinal) && words.Length > 1) gani.Defaults[words[0][7..]] = Path.GetFileName(words[1]);
        }
        return gani;
    }

    private void Keep(ref GaniFrame? frame)
    {
        if (frame is not null && frame.Directions.Count >= (SingleDirection ? 1 : 4)) Frames.Add(frame);
        frame = null;
    }

    private static int Whole(string text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) ? value : 0;
}

/// <summary>The animations read so far, by name, so each file is read once.</summary>
public sealed class GaniCache
{
    private readonly Dictionary<string, Gani> items = new();

    /// <summary>The animation read under the name, or null (original 0x56D6F8).</summary>
    public Gani? Find(string name) => items.GetValueOrDefault(name);

    /// <summary>Keeps an animation under its name.</summary>
    public void Add(string name, Gani gani) => items[name] = gani;

    /// <summary>Forgets every animation.</summary>
    public void Clear() => items.Clear();
}

/// <summary>Damage from standing on harmful ground.</summary>
public static class HazardTick
{
    private const int Harmful = 0xC, Patience = 100;
    private const double Across = 1.5, Down = 2, Damage = -0.5;

    /// <summary>Counts ticks with the feet on kind 12 ground, taking half a heart each time the count passes 100; stepping off starts over (original 0x53DA14).</summary>
    public static void Run(Func<int, double, double, bool>? isKind, double x, double y, ref int ticks, Action<double> change)
    {
        if (isKind is null || !isKind(Harmful, x + Across, y + Down))
        {
            ticks = 0;
            return;
        }
        if (++ticks <= Patience) return;
        change(Damage);
        ticks = 0;
    }
}

/// <summary>Whether a player can be hit.</summary>
public static class HitChecks
{
    /// <summary>Never in the editor, never when its kind is three or its state two or, with a connected client, its flag is set, never of kind ten or with no hearts; then by its state: zero says yes, one says yes unless it is flagged two and either has no owner or the owner is not flagged, anything else says no (original 0x5422EC).</summary>
    public static bool CanBeHit(bool editing, int kind, int state, bool connectedClient, bool flagged, double hearts, bool shielded, bool hasOwner, bool ownerFlag)
    {
        if (editing) return false;
        bool open = kind != 3 && state != 2 && !(connectedClient && flagged);
        if (!open || kind == 10 || hearts <= 0) return false;
        return state == 0 || (state == 1 && (!shielded || (hasOwner && ownerFlag)));
    }
}

/// <summary>What hurting a player reads from and asks of the rest of the game.</summary>
public interface IHurtHost
{
    /// <summary>While set, a player frozen by the server cannot be hurt (0x545E40); false without the online object.</summary>
    bool ServerFreezeShields { get; }

    /// <summary>Ghost mode (0x545ECC); false without the online object.</summary>
    bool GhostMode { get; }

    /// <summary>The player's health (0x5648A8).</summary>
    double Health(Player player);

    /// <summary>Starts the hurt animation (0x56FC58).</summary>
    void StartHurtAnimation(Player player);

    /// <summary>Requests a player state (0x5285F8).</summary>
    void SetState(Player player, int state);

    /// <summary>Changes health by an amount (0x5346A4).</summary>
    void ChangeHealth(Player player, double amount);

    /// <summary>Raises an event for the NPCs (0x5337B0).</summary>
    void RaiseEvent(Player player, int kind);
}

/// <summary>Hurts a player and knocks them back.</summary>
public sealed class Hurt
{
    private readonly GameModes modes;
    private readonly IHurtHost host;

    public Hurt(GameModes modes, IHurtHost host) => (this.modes, this.host) = (modes, host);

    /// <summary>Whether the player can be hurt now (0x5422F8).</summary>
    public bool CanBeHurt(Player player)
    {
        if (modes.Kingdoms || modes.NewWorld) return false;
        int state = player.Values[0x11], mode = player.Values[8];
        if (state == 3 || mode == 2 || (host.ServerFreezeShields && player.FrozenByServer) || state == 10 || !(host.Health(player) > 0)) return false;
        return mode == 0 || (mode == 1 && ((player.EnabledFeatures & 2) <= 0 || player.InSparringZone));
    }

    /// <summary>Applies a hit with a knock back direction (0x53442C).</summary>
    public void Apply(Player player, double amount, double x, double y)
    {
        if (modes.Kingdoms || modes.NewWorld || !CanBeHurt(player) || host.GhostMode) return;
        host.StartHurtAnimation(player);
        host.SetState(player, 3);
        player.HurtTimer = 40;
        host.ChangeHealth(player, -amount);
        if (x == 0 && y == 0) x = 1;
        double length = Math.Sqrt(x * x + y * y);
        (player.HurtAmount, player.KnockX, player.KnockY) = (amount, length > 0 ? x / length : x, length > 0 ? y / length : y);
        host.RaiseEvent(player, 4);
        if (player.CarriedCount is { } count && player.Values[0x1E] == 1 && amount > 0) player.CarriedCount = Math.Clamp(count >= 6 ? 4 : count - 1, 0, 5);
    }
}

/// <summary>Stepping through the things a player can have out.</summary>
public static class ItemCycle
{
    private const int Kinds = 25, Holding = 9;

    /// <summary>The next usable kind after the one held, going once round the given order, or -1 (original 0x537DA8).</summary>
    public static int NextKind(bool frozen, Func<int, bool> usable, int state, int held, IReadOnlyList<int> order)
    {
        if (frozen) return -1;
        bool[] has = new bool[Kinds];
        for (int kind = 0; kind < Kinds; kind++) has[kind] = usable(kind);
        int current = -1;
        for (int at = 0; state == Holding && at < order.Count; at++)
            if (order[at] == held)
            {
                current = at;
                break;
            }
        for (int step = 1; step <= order.Count; step++)
            if (has[order[(current + step) % order.Count]]) return order[(current + step) % order.Count];
        return -1;
    }

    /// <summary>The weapon selected from a wanted place on, passing over hidden ones whose names start with a dash, and its name or nothing (original 0x5380A4).</summary>
    public static (int Index, string Name) Weapon(IReadOnlyList<string> names, int wanted)
    {
        int chosen = wanted;
        for (int step = 0; wanted >= 0 && step < names.Count; step++)
        {
            int at = (wanted + step) % names.Count;
            if (names[at].Length > 0 && names[at][0] == '-') continue;
            chosen = at;
            break;
        }
        return (chosen, chosen >= 0 && chosen < names.Count ? names[chosen] : "");
    }
}

/// <summary>Ending what a player was doing with a thing.</summary>
public static class LeaveAction
{
    private const int Standing = 0, Kept = 2;

    /// <summary>Kinds 2 and 6 stand the player up unless in state 2, kind 8 cuts its pause to one, and the player is then updated (original 0x53DC18).</summary>
    public static void Run(int? kind, int state, Action<int> setState, ref int pause, Action update)
    {
        if (kind is 2 or 6 && state != Kept) setState(Standing);
        else if (kind == 8 && pause > 1) pause = 1;
        update();
    }
}

/// <summary>The ledge or jump kind at a spot, from 0 to 3, or -1 for none.</summary>
public static class Ledges
{
    private const int First = 6, Last = 9, Terrain = 5, Rise = 2;
    private const double Below = 0.3;

    /// <summary>For a level standing for an object, its cell kinds six to nine (original 0x580D8C).</summary>
    public static int OfCell(int cell) => cell is >= First and <= Last ? cell - First : -1;

    /// <summary>By the tile under the spot, then any object cell over it, then ground lower than the given height at some corner while the average is nearly as high.</summary>
    public static int At(int gameKind, int tile, IReadOnlyList<int> jumpTiles, Func<int, bool> cellOfKind, (double A, double B, double C, double D) corners, double height)
    {
        int kind = -1;
        if (gameKind is 1 or 2) kind = TileKinds.Group(tile);
        else if (gameKind != Terrain)
        {
            int at = -1;
            for (int index = 0; index < jumpTiles.Count; index++)
                if (jumpTiles[index] == tile)
                {
                    at = index;
                    break;
                }
            kind = at >= 63 ? 3 : at >= 20 ? 2 : at >= 12 ? 1 : at >= 0 ? 0 : -1;
        }
        for (int cell = Last; cell >= First; cell--)
            if (cellOfKind(cell))
            {
                kind = cell - First;
                break;
            }
        if ((corners.A + corners.B + corners.C + corners.D) / 4 > height - Below && (corners.A < height || corners.B < height || corners.C < height || corners.D < height)) kind = Rise;
        return kind;
    }
}

/// <summary>One picture of an animation with its own palette, transparency and delay.</summary>
public sealed class MngFrame
{
    public int Depth { get; set; } = 8;
    public int ColourType { get; set; } = 3;
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int Delay { get; set; } = 1000;
    public bool Interlaced { get; set; }
    public byte[]? Palette { get; set; }
    public int PaletteCount { get; set; }
    public int? Transparent { get; set; }
    public byte[]? Data { get; set; }

    /// <summary>Bits of one pixel: the depth, three times over for colour pictures (original 0x58A1F8).</summary>
    public int Bits => ColourType == 2 ? Depth * 3 : Depth;
}

/// <summary>An animation of palette pictures read from a PNG or MNG stream (original 0x589FCC, 0x58A338).</summary>
public sealed class MngAnimation
{
    public const int Done = 0, NotAPicture = 2, Unsupported = 3;
    private const int Held = 1024, Colours = 768;
    private static readonly byte[] PngSign = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, MngSign = { 0x8A, 0x4D, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private readonly byte[] _global = new byte[Colours];
    private int _globalCount, _globalTransparent = -1, _loops, _next;

    private MngAnimation()
    {
    }

    public List<MngFrame> Frames { get; } = new();
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int TicksPerSecond { get; private set; } = 100;
    public int Transparent { get; private set; } = -1;
    public bool Playing { get; private set; }
    public byte[] Pixels { get; private set; } = Array.Empty<byte>();
    public byte[] Palette { get; } = new byte[Colours];
    public int PaletteCount { get; private set; }
    public int Stride => (Width + 3) & ~3;

    /// <summary>Reads a whole animation, sizing it by its first picture when the header gives no size.</summary>
    public static MngAnimation Read(byte[] file)
    {
        MngAnimation animation = new();
        int result = animation.Chunks(file);
        if (result != Done) throw new InvalidDataException(result == NotAPicture ? "not a PNG or MNG stream" : "unsupported picture kind");
        if (animation.Width <= 0 && animation.Height <= 0 && animation.Frames.Count > 0) (animation.Width, animation.Height) = (animation.Frames[0].Width, animation.Frames[0].Height);
        animation.Pixels = new byte[Math.Max(0, animation.Stride * animation.Height)];
        animation.Playing = animation.Frames.Count > 0;
        return animation;
    }

    private int Chunks(byte[] file)
    {
        if (file.Length < 8 || !file.AsSpan(0, 8).SequenceEqual(PngSign) && !file.AsSpan(0, 8).SequenceEqual(MngSign)) return NotAPicture;
        int result = Done, delay = 1, usual = 1, waited = 0, closing = 0, mode = 0;
        bool framedFirst = false;
        MngFrame? frame = null;
        MemoryStream packed = new();
        for (long at = 8; at + 8 <= file.Length;)
        {
            long length = PngMath.Read(file, (int)at), start = at + 8;
            if (start + length + 4 > file.Length) break;
            string name = Encoding.Latin1.GetString(file, (int)at + 4, 4).ToUpperInvariant();
            ReadOnlySpan<byte> chunk = file.AsSpan((int)start, (int)Math.Min(length, Held));
            at = start + length + 4;
            if (name == "MHDR")
            {
                if (length >= 4) Width = (int)PngMath.Read(chunk, 0);
                if (length >= 8) Height = (int)PngMath.Read(chunk, 4);
                if (length >= 12) TicksPerSecond = (int)PngMath.Read(chunk, 8);
            }
            else if (name == "FRAM")
            {
                if (Frames.Count == 0) framedFirst = true;
                if (mode == 1) waited += delay;
                delay = usual;
                int kind = chunk.Length > 0 ? chunk[0] : 0;
                if (kind is 1 or 3) mode = 0;
                else if (kind is 2 or 4) mode = 1;
                int zero = chunk.Length > 1 ? chunk[1..].IndexOf((byte)0) : -1, after = zero < 0 ? 2 : zero + 2;
                if (length >= after + 8 && chunk[after] > 0)
                {
                    delay = (int)PngMath.Read(chunk, after + 4);
                    if (chunk[after] == 2) usual = delay;
                }
            }
            else if (name == "TERM")
            {
                if (length >= 10) _loops = unchecked((int)PngMath.Read(chunk, 6) - 1);
            }
            else if (name == "IHDR")
            {
                if (mode == 0) waited += delay;
                if (Frames.Count > 0) Frames[^1].Delay = waited;
                else closing = waited;
                waited = 0;
                frame = new MngFrame();
                if (length >= 4) frame.Width = (int)PngMath.Read(chunk, 0);
                if (length >= 8) frame.Height = (int)PngMath.Read(chunk, 4);
                if (length >= 9) frame.Depth = chunk[8];
                if (length >= 10) frame.ColourType = chunk[9];
                if (length >= 13) frame.Interlaced = chunk[12] > 0;
                Frames.Add(frame);
                packed = new MemoryStream();
                if (frame.ColourType != 3 || frame.Depth is not (4 or 8)) return Unsupported;
            }
            else if (name == "PLTE")
            {
                int count = chunk.Length / 3;
                byte[] read = new byte[Colours];
                chunk[..Math.Min(count * 3, Colours)].CopyTo(read);
                if (frame is not null) (frame.Palette, frame.PaletteCount) = (read, count);
                if (frame is null || _globalCount == 0)
                {
                    _globalCount = PaletteCount = count;
                    read.CopyTo(_global, 0);
                }
            }
            else if (name == "TRNS")
            {
                int clear = chunk.IndexOf((byte)0);
                if (frame is not null) frame.Transparent = clear;
                else _globalTransparent = Transparent = clear;
            }
            else if (name == "IDAT") packed.Write(file, (int)start, (int)length);
            else if (name == "IEND")
            {
                if (frame is not null && packed.Length > 0) frame.Data = Unpack(packed.ToArray(), ((frame.Width * frame.Depth + 7) / 8 + 1) * frame.Height);
                frame = null;
            }
            else if (name == "MEND")
            {
                closing += waited;
                if (framedFirst && mode == 1) closing += delay;
                if (Frames.Count > 0) Frames[^1].Delay = closing;
            }
        }
        return result;
    }

    private static byte[]? Unpack(byte[] packed, int expected)
    {
        if (expected <= 0) return null;
        byte[] made = new byte[expected];
        try
        {
            using ZLibStream stream = new(new MemoryStream(packed), CompressionMode.Decompress);
            int read = stream.ReadAtLeast(made, expected, false);
            return read == expected && stream.ReadByte() < 0 ? made : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Puts the next picture into the pixels and says how long it stays, a thousand once nothing is left (original 0x58ACEC).</summary>
    public int Advance()
    {
        if (_next >= Frames.Count) return 1000;
        MngFrame frame = Frames[_next];
        PaletteCount = frame.Palette is null ? _globalCount : frame.PaletteCount;
        (frame.Palette ?? _global).CopyTo(Palette, 0);
        Decode(frame);
        if (++_next >= Frames.Count)
        {
            if (_loops == 0) Playing = false;
            else if (_loops > 0) _loops--;
            _next = 0;
        }
        int wait = frame.Delay * 100 / TicksPerSecond;
        Transparent = frame.Transparent ?? _globalTransparent;
        if (!Playing) frame.Data = null;
        return wait;
    }

    private void Decode(MngFrame frame)
    {
        int line = (frame.Bits * frame.Width + 7) / 8, pixel = (frame.Bits + 7) / 8;
        if (frame.Data is not { } data || frame.Width <= 0 || frame.Height <= 0 || (line + 1) * frame.Height > data.Length) return;
        byte[] work = (byte[])data.Clone();
        for (int row = 0; row < Math.Min(Height, frame.Height); row++)
        {
            int at = row * (line + 1);
            Span<byte> values = work.AsSpan(at + 1, line);
            PngMath.Unfilter(work[at], values, row == 0 ? default : work.AsSpan(at - line, line), pixel);
            int to = frame.Left + (frame.Top + row) * Stride;
            for (int x = 0; x < (frame.Depth == 4 ? line * 2 : frame.Width) && to + x < Pixels.Length; x++) Pixels[to + x] = frame.Depth == 4 ? (byte)((x & 1) == 0 ? values[x / 2] >> 4 : values[x / 2] & 15) : values[x];
        }
    }

    /// <summary>The current palette as red, green and blue from high to low (original 0x589CF4).</summary>
    public uint[] Shades()
    {
        uint[] made = new uint[Math.Clamp(PaletteCount, 0, Colours / 3)];
        for (int at = 0; at < made.Length; at++) made[at] = (uint)(Palette[at * 3] << 16 | Palette[at * 3 + 1] << 8 | Palette[at * 3 + 2]);
        return made;
    }

    /// <summary>The palette place of a pixel, or -1 outside the picture (original 0x589DAC).</summary>
    public int Index(int x, int y) => x < 0 || x >= Width || y < 0 || y >= Height ? -1 : Pixels[y * Stride + x];

    private int Colour(int place) => Palette[place * 3] | Palette[place * 3 + 1] << 8 | Palette[place * 3 + 2] << 16;

    /// <summary>The colour of a pixel with red lowest, or zero outside the picture (original 0x589DE4).</summary>
    public int ColourAt(int x, int y) => Index(x, y) is var place && place < 0 ? 0 : Colour(place);

    /// <summary>The see-through colour, or zero without one; setting it recolours that palette place (original 0x589E48, 0x589E84).</summary>
    public int TransparentColour
    {
        get => Transparent < 0 ? 0 : Colour(Transparent);
        set
        {
            if (Transparent < 0) return;
            (Palette[Transparent * 3], Palette[Transparent * 3 + 1], Palette[Transparent * 3 + 2]) = ((byte)value, (byte)(value >> 8), (byte)(value >> 16));
        }
    }
}

/// <summary>Something that keeps the movement of this second and of the second before.</summary>
public interface IMotion
{
    /// <summary>The movement of this second (original fields +0x210 and +0x214).</summary>
    (int X, int Y) Current { get; set; }

    /// <summary>The movement of the second before (original fields +0x218 and +0x21C).</summary>
    (int X, int Y) Previous { get; set; }
}

/// <summary>Handing the movement of a second over to the next.</summary>
public static class MotionHandover
{
    /// <summary>When the clock's second differs from the one last seen, remembers it and, for everything in both lists, moves the current movement to the previous one and clears the current one (original 0x551B70).</summary>
    public static void Tick(int second, ref int lastSecond, IEnumerable<IMotion>? everything, IEnumerable<IMotion?>? inLevel)
    {
        if (second == lastSecond) return;
        lastSecond = second;
        foreach (IMotion item in everything ?? System.Array.Empty<IMotion>()) Hand(item);
        foreach (IMotion? item in inLevel ?? System.Array.Empty<IMotion?>())
            if (item is not null) Hand(item);
    }

    private static void Hand(IMotion item)
    {
        item.Previous = item.Current;
        item.Current = (0, 0);
    }
}

/// <summary>A weapon the player owns: its picture, the thing it comes from and whether it shows.</summary>
public sealed class OwnedWeapon
{
    private string stored = "";

    /// <summary>The name, kept in memory with every character disguised (original 0x542640, 0x5426DC).</summary>
    public string Name { get => Shift(stored, value => ~value - 5); set => stored = Shift(value, value => ~(value + 5)); }

    public string Stored => stored;

    /// <summary>The weapon of the name (original 0x5428F0).</summary>
    public static OwnedWeapon? Named(IReadOnlyList<OwnedWeapon> weapons, string name)
    {
        foreach (OwnedWeapon weapon in weapons)
            if (weapon.Name == name) return weapon;
        return null;
    }

    private static string Shift(string text, System.Func<int, int> change) => string.Create(text.Length, (text, change), (made, state) =>
    {
        for (int at = 0; at < made.Length; at++) made[at] = (char)(byte)state.change(state.text[at]);
    });

    public string Image { get; set; } = "";

    public object? Source { get; set; }

    public bool Visible { get; set; } = true;

    /// <summary>Whether the entry is a folder of the weapon menu (offset 0xC).</summary>
    public bool Folder { get; set; }

    /// <summary>Set to false on the folder entries the menu makes (offset 0x28); what else reads it is not traced.</summary>
    public bool Marked { get; set; } = true;

    /// <summary>The picture object of the entry (offset 8).</summary>
    public object? Icon { get; set; }

    /// <summary>The size the entry takes for its picture (offsets 0x20, 0x24).</summary>
    public int IconWidth { get; set; }

    public int IconHeight { get; set; }

    /// <summary>Where the menu put the entry (offsets 0x10 to 0x1C).</summary>
    public Edges Bounds { get; set; }

    /// <summary>The weapon made from the given thing, if one was (original 0x542094).</summary>
    public static OwnedWeapon? From(IReadOnlyList<OwnedWeapon?> weapons, object? source)
    {
        if (source is null) return null;
        foreach (OwnedWeapon? weapon in weapons)
            if (weapon is not null && ReferenceEquals(weapon.Source, source)) return weapon;
        return null;
    }
}

/// <summary>A player in a level; the position also lives in protected form, to 1/65536 and offset by ten.</summary>
public sealed partial class Player : LevelObject
{
    private static readonly int[] XSlots = { 0x17, 7, 0x1C, 0x12 };
    private static readonly int[] YSlots = { 4, 0x14, 0x18, 0 };
    private readonly GameModes modes;

    public Player(ProtectedValues values, GameModes modes) => (Values, this.modes) = (values, modes);

    public ProtectedValues Values { get; }

    /// <summary>The form's view object, when there is one.</summary>
    public ViewState? View { get; set; }

    /// <summary>Offset 0x330.</summary>
    public bool EditorMode { get; set; }

    /// <summary>Set when a script moves the player (offset 0x180).</summary>
    public bool HasMoved { get; set; }

    /// <summary>The bits set by enablefeatures and the pause and map switches (offset 0x278).</summary>
    public int EnabledFeatures { get; set; }

    /// <summary>Set while the server froze the player (offset 0x350).</summary>
    public bool FrozenByServer { get; set; }

    /// <summary>Set by a parry with the point it came from (offsets 0x364, 0x3A0, 0x3A8).</summary>
    public int ReboundState { get; set; }

    public double ReboundX { get; set; }

    public double ReboundY { get; set; }

    /// <summary>Set to 40 when hurt (offset 0x1DC).</summary>
    public int HurtTimer { get; set; }

    /// <summary>The last hurt amount and its normalised direction (offsets 0x388 to 0x398).</summary>
    public double HurtAmount { get; set; }

    public double KnockX { get; set; }

    public double KnockY { get; set; }

    /// <summary>The count of the carried object, 0 to 5 (offset 0xA0).</summary>
    public int? CarriedCount { get; set; }

    /// <summary>Whether the player's level is a sparring zone (level offset 0x54).</summary>
    public bool InSparringZone { get; set; }

    /// <summary>The protected horizontal position (0x5287B8).</summary>
    public double ProtectedX => Decode(XSlots);

    /// <summary>The protected vertical position (0x5288F8).</summary>
    public double ProtectedY => Decode(YSlots);

    /// <summary>Moves horizontally (0x5286E8).</summary>
    public override void SetX(double value)
    {
        Encode(XSlots, value);
        if (modes.Mode == 2 && View is { } view)
        {
            view.PlayerX = value;
            if (EditorMode || !view.CameraDetached) view.CameraX = value;
        }
        base.SetX(value);
    }

    /// <summary>Moves vertically (0x52882C).</summary>
    public override void SetY(double value)
    {
        Encode(YSlots, value);
        if (modes.Mode == 2 && View is { } view)
        {
            view.PlayerY = value;
            if (EditorMode || !view.CameraDetached) view.CameraY = value;
        }
        base.SetY(value);
    }

    private void Encode(int[] slots, double value)
    {
        int fixedPoint = Coordinates.Floor((value + 10) * 65536);
        for (int i = 0; i < slots.Length; i++) Values[slots[i]] = (int)((uint)fixedPoint >> (i * 6));
    }

    private double Decode(int[] slots)
    {
        int fixedPoint = 0;
        for (int i = 0; i < slots.Length; i++) fixedPoint += Values[slots[i]] << (i * 6);
        return fixedPoint / 65536.0 - 10;
    }
}

/// <summary>The player's part of a drawn frame and the shared objects' part of a tick.</summary>
public interface IBoardTick<TEvent, TObject>
{
    void CountFrame();
    void Step();
    bool HasWatcher { get; }
    void Watch();
    List<TEvent> Pending { get; }
    void Deliver(TEvent pending);
    void Recentre();
    bool Redrawing { get; }
    void Redraw();
    void RedrawOverlay();
    bool Online { get; }
    bool Warping { get; set; }
    int Mode { get; }
    void ContinueWarp();
    bool HasLevel { get; }
    int Frame { get; }
    IEnumerable<TObject> Shared { get; }
    bool Unowned(TObject item);
    bool Held(TObject item);
    void Update(TObject item);
}

/// <summary>Running the player's board.</summary>
public static class PlayerBoardTick
{
    private const int Playing = 2;

    /// <summary>Counts and steps, lets the watched animation look on and hands it the waiting events newest first, then recentres and redraws when asked (original 0x53D1F0).</summary>
    public static void Advance<TEvent, TObject>(IBoardTick<TEvent, TObject> board)
    {
        board.CountFrame();
        board.Step();
        if (board.HasWatcher)
        {
            board.Watch();
            for (int at = board.Pending.Count - 1; at >= 0; at--)
            {
                board.Deliver(board.Pending[at]);
                board.Pending.RemoveAt(at);
            }
        }
        board.Recentre();
        if (!board.Redrawing) return;
        board.Redraw();
        board.RedrawOverlay();
    }

    /// <summary>Online: carries on a level change while playing, and on every second frame updates the shared objects nobody owns or holds (original 0x541C9C).</summary>
    public static void Share<TEvent, TObject>(IBoardTick<TEvent, TObject> board)
    {
        if (!board.Online) return;
        if (board.Warping && board.Mode == Playing) board.ContinueWarp();
        else board.Warping = false;
        if (!board.HasLevel || (board.Frame & 1) != 0) return;
        foreach (TObject item in board.Shared)
            if (board.Unowned(item) && !board.Held(item)) board.Update(item);
    }
}

/// <summary>Where a player's body is and what stands just ahead of them.</summary>
public static class PlayerBody
{
    private static readonly (double X, double Y)[] Ahead = { (1.5, 0.9), (0, 2), (1.5, 3.1), (3, 2) };
    private static readonly (double X, double Y)[] Reach = { (1.5, 0), (-0.5, 2), (1.5, 4), (3.5, 2) };

    /// <summary>Whether the player has a level and the spot an arm further the faced way is neither occupied nor steep (original 0x52F790).</summary>
    public static bool ClearBeyond(double x, double y, int direction, Func<double, double, bool>? occupied, Func<double, double, bool> steep)
    {
        (x, y) = (x + Reach[direction].X, y + Reach[direction].Y);
        return occupied is not null && !occupied(x, y) && !steep(x, y);
    }

    /// <summary>Whether the body covers the point, unless the player is out of reach (original 0x52F618).</summary>
    public static bool Covers(double left, double top, bool outOfReach, double x, double y) => !outOfReach && x >= left + 0.5 && x <= left + 2.5 && y >= top + 1 && y <= top + 3;

    /// <summary>Whether the spot ahead in the faced direction is shut: never by a character, else by an object or the ground (original 0x52F6C4).</summary>
    public static bool ShutAhead(double x, double y, int direction, Func<double, double, bool> character, Func<double, double, bool> thing, Func<double, double, bool> ground)
    {
        (x, y) = (x + Ahead[direction].X, y + Ahead[direction].Y);
        return !character(x, y) && (thing(x, y) || ground(x, y));
    }
}

public sealed partial class Player
{
    /// <summary>The selected item (slot 5).</summary>
    public int SelectedItem => Values[5];

    /// <summary>Selects the next item; when there is one, asks for the holding state, sets the default animation and plays the item sound at the player's place; nothing happens in the two special modes; the stored value is six bits wide, so the original's test for a negative value never holds (original 0x536610).</summary>
    public void CycleItem(int nextKind, IPlayerStateHost host, Action setDefaultAnimation, Action<string, double, double> play)
    {
        if (modes.Kingdoms || modes.NewWorld) return;
        SetSelectedItem(nextKind);
        if (SelectedItem < 0) return;
        RequestState(9, host);
        setDefaultAnimation();
        play("item2.wav", ProtectedX + 1.5, ProtectedY + 2);
    }
}

/// <summary>The drawn area of the level: its corner and size in pixels and size in tiles (offsets 0x1FC to 0x220).</summary>
public record struct DrawArea(int Left, int Top, int Width, int Height, int Columns, int Rows);

/// <summary>What a state request asks of the rest of the game.</summary>
public interface IPlayerStateHost
{
    /// <summary>The player's animation number (0x56FA84).</summary>
    int Animation(Player player);

    /// <summary>Whether offset 0x1D8 is set or the number read by 0x56491C is not negative.</summary>
    bool CanChangeState(Player player);

    /// <summary>Prepares for the new state (0x532578).</summary>
    void LeaveState(Player player);
}

public sealed partial class Player
{
    public DrawArea Area { get; private set; }

    /// <summary>Writes the state to slot 17, first leaving the old one unless something holds it (0x5285F8).</summary>
    public void RequestState(int state, IPlayerStateHost host)
    {
        if (!modes.Kingdoms && !modes.NewWorld)
        {
            bool held = (uint)(host.Animation(this) - 23) < 10;
            if (host.CanChangeState(this) && !held && state != 4) host.LeaveState(this);
        }
        Values[0x11] = state;
    }

    /// <summary>Sizes the drawn area from the screen, or from the form's corner in mode 2 (0x528F08).</summary>
    public void SizeArea(bool wholeLevel, int screenWidth, int screenHeight, int formLeft, int formTop)
    {
        if (wholeLevel) Area = new DrawArea(0, 0, 1024, 1024, 64, 64);
        else if (modes.Mode == 0) Area = new DrawArea(0, 0, screenWidth, screenHeight - 24, Tiles(screenWidth), Tiles(screenHeight - 24));
        else if (modes.Mode == 2)
        {
            int width = screenWidth - 222, height = screenHeight - 61;
            Area = new DrawArea(formLeft, formTop, EditorMode ? width : width - 18, EditorMode ? height : height - 19, Tiles(width), Tiles(height));
        }
    }

    private static int Tiles(int pixels) => ((pixels + 15 < 0 ? pixels + 30 : pixels + 15) >> 4) + 4;
}

/// <summary>The player's numbers kept in protected slots of six bits; members without a known name carry their slots.</summary>
public sealed partial class Player
{
    private static readonly int[] BombSlots = { 1, 0xB }, DartSlots = { 0xC, 6 }, FullHeartSlots = { 0x1A, 0xD }, MagicSlots = { 0x13, 0x16 }, HiddenSlots = { 2, 0xE }, RupeeSlots = { 3, 0xA, 0x15, 0x1B };
    private int freezeTime;

    /// <summary>Slots 1 and 11 (0x5282C4, 0x5282EC).</summary>
    public int Bombs { get => Join(BombSlots); set => Split(BombSlots, value); }

    /// <summary>Slots 3, 10, 21 and 27, never below zero (0x528314, 0x528364).</summary>
    public int Rupees { get => Join(RupeeSlots); set => Split(RupeeSlots, value < 0 ? 0 : value); }

    /// <summary>Slots 12 and 6 (0x5283B0, 0x5283D8).</summary>
    public int Darts { get => Join(DartSlots); set => Split(DartSlots, value); }

    /// <summary>Slots 26 and 13 (0x528400, 0x528428).</summary>
    public int FullHearts { get => Join(FullHeartSlots); set => Split(FullHeartSlots, value); }

    /// <summary>Slots 19 and 22 (0x52846C, 0x528494).</summary>
    public int MagicPoints { get => Join(MagicSlots); set => Split(MagicSlots, value); }

    /// <summary>Slots 2 and 14, stored one higher (0x528674, 0x5286A0).</summary>
    public int HiddenTicks { get => Join(HiddenSlots) - 1; set => Split(HiddenSlots, value + 1); }

    /// <summary>Writes slot 15 (0x528450).</summary>
    public void SetGlovePower(int value) => Values[0xF] = value;

    /// <summary>Writes slot 5 (0x5285DC).</summary>
    public void SetSelectedItem(int value) => Values[5] = value;

    /// <summary>Writes slot 8 (0x5286CC).</summary>
    public void SetOverlayState(int value) => Values[8] = value;

    /// <summary>Slot 9 (0x5284BC, 0x5284D4).</summary>
    public bool WeaponsEnabled { get => Values[9] == 1; set => Values[9] = value ? 1 : 0; }

    /// <summary>Slot 16 (0x5284EC, 0x528504).</summary>
    public bool ServerAnnounced { get => Values[0x10] == 1; set => Values[0x10] = value ? 1 : 0; }

    /// <summary>Slot 31 (0x52851C, 0x528534).</summary>
    public bool AwaitingLevel { get => Values[0x1F] == 1; set => Values[0x1F] = value ? 1 : 0; }

    /// <summary>Slot 29 (0x52854C, 0x528564).</summary>
    public bool Carrying { get => Values[0x1D] == 1; set => Values[0x1D] = value ? 1 : 0; }

    /// <summary>Slot 30 (0x52857C, 0x528594).</summary>
    public bool DefaultMovement { get => Values[0x1E] == 1; set => Values[0x1E] = value ? 1 : 0; }

    /// <summary>Slot 25 (0x5285AC, 0x5285C4).</summary>
    public bool HasSpinAttack { get => Values[0x19] == 1; set => Values[0x19] = value ? 1 : 0; }

    /// <summary>The number at offset 0x1F8; a non-negative one clears the flag at 0x350 (0x528968).</summary>
    public void SetFreezeTime(int value)
    {
        freezeTime = value;
        if (value >= 0) FrozenByServer = false;
    }

    /// <summary>Reads offset 0x1F8, reporting a negative one while the flag at 0x350 is set (0x52897C).</summary>
    public int GetFreezeTime(System.Action tampered)
    {
        if (FrozenByServer && freezeTime < 0) tampered();
        return freezeTime;
    }

    private void Split(int[] slots, int value)
    {
        for (int i = 0; i < slots.Length; i++) Values[slots[i]] = (int)((uint)value >> (i * 6));
    }

    private int Join(int[] slots)
    {
        int value = 0;
        for (int i = 0; i < slots.Length; i++) value += Values[slots[i]] << (i * 6);
        return value;
    }
}

/// <summary>The picture number a pose shows at a count of its frames.</summary>
public static class PoseFrame
{
    /// <summary>The number for a kind of pose and its frame; zero without a pose or in the two plain modes (original 0x56FA84).</summary>
    public static int Of(int? kind, int frame, bool plain)
    {
        if (plain || kind is null) return 0;
        return kind.Value switch
        {
            1 => frame,
            2 => frame % 8 + 1,
            3 => 9,
            4 or 5 => frame % 5 + 9,
            6 => frame % 5 + 14,
            7 => 0x13,
            8 => frame + 0x14,
            9 => 0x17,
            10 or 11 => 0x18,
            12 or 13 => frame % 8 + 0x19,
            14 => 0x21,
            15 => 0x22,
            16 => 0x23,
            17 => 0x24,
            18 => frame % 2 + 0x23,
            19 => 0x25,
            20 => 0x26,
            21 => 0x27,
            22 => 0x28,
            _ => 0,
        };
    }
}

/// <summary>The directions as the game numbers them.</summary>
public enum Direction
{
    Up,
    Left,
    Down,
    Right,
}

/// <summary>What the sight test asks of the level around the local player.</summary>
public interface ISightSurroundings
{
    bool HasLevel { get; }

    /// <summary>Whether the object that allows aiming at numbered characters exists (global 0x592774).</summary>
    bool CanLookUp { get; }

    Character? Find(int id);

    bool Blocks(double x, double y);
}

/// <summary>The line of sight between an actor and a character.</summary>
public static class Sight
{
    private const double Range = 20;

    /// <summary>Whether the other point lies in the facing quarter, within range and unobstructed; id -1 means the local player (0x52FA00).</summary>
    public static bool CanSee(Player local, ISightSurroundings around, int direction, int id, double selfX, double selfY, double otherX, double otherY)
    {
        if (id == 0 || !around.HasLevel) return false;
        if (id < 0)
        {
            if (local.Values[0x11] == 0xE && !local.HasMoved) return false;
        }
        else
        {
            if (!around.CanLookUp || around.Find(id) is not { } target) return false;
            if ((target.StatusBits & 2) != 0 && !target.HasMoved) return false;
        }
        double across = Math.Abs(selfX - otherX), along = Math.Abs(selfY - otherY);
        bool outside = (Direction)direction switch
        {
            Direction.Up => otherY >= selfY || across > along,
            Direction.Left => otherX >= selfX || along > across,
            Direction.Down => otherY <= selfY || across > along,
            Direction.Right => otherX <= selfX || along > across,
            _ => false,
        };
        if (outside) return false;
        double distance = across > along ? across : along;
        if (distance == 0) return true;
        if (distance > Range) return false;
        for (int step = 0; step < distance; step++)
        {
            if (around.Blocks((selfX - otherX) * step / distance + otherX, (selfY - otherY) * step / distance + otherY)) return false;
        }
        return true;
    }
}

/// <summary>Answers the sight test from the collision state.</summary>
public sealed class SightSurroundings : ISightSurroundings
{
    private readonly Collision collision;

    public SightSurroundings(Collision collision) => this.collision = collision;

    public bool HasLevel => collision.Local is not null;

    public bool CanLookUp => collision.Online;

    /// <summary>The numbered character on the map or in the player's level (0x543E8C).</summary>
    public Character? Find(int id) => collision.Local is not { } local ? null : (collision.OnMap ? collision.MapCharacters : local.Current.Characters).Find(c => c.Id == id);

    /// <summary>Samples a point of a line of sight, which stops characters counting from then on.</summary>
    public bool Blocks(double x, double y)
    {
        collision.CheckCharacters = false;
        return collision.Local is { } local && collision.Blocks(local.Current, x, y);
    }
}

/// <summary>Looking two probes ahead of a player.</summary>
public static class SpotAhead
{
    private static readonly (double X, double Y)[] Near = { (1.5, 0.5), (0, 2), (1.5, 3.5), (3, 2) };
    private static readonly (double X, double Y)[] Far = { (0, -5), (-6.5, 3), (0, 7), (6.5, 3) };

    /// <summary>Whether the way beyond is free: false without a level or in the special modes; when the near probe lies inside the board and is of tile kind 21, the far probe (offset again by 1.5 and 2) is checked for anything standing there, by the line-of-sight test when the player has the sight flag, else the plain one; the answer is that nothing stands there. False whenever an earlier check fails (original 0x52F838).</summary>
    public static bool Free(bool blockedMode, bool hasLevel, int facing, double x, double y, bool sightFlag, Func<int, double, double, bool> isKind, Func<double, double, bool> sightHit, Func<double, double, bool> plainHit)
    {
        if (blockedMode || !hasLevel || (uint)facing > 3) return false;
        double nearX = x + Near[facing].X, nearY = y + Near[facing].Y;
        if (nearX < 0 || nearX >= 64 || nearY < 0 || nearY >= 64) return false;
        if (!isKind(21, nearX, nearY)) return false;
        double farX = x + 1.5 + Far[facing].X, farY = y + 2 + Far[facing].Y;
        return !(sightFlag ? sightHit(farX, farY) : plainHit(farX, farY));
    }
}

/// <summary>Arriving messages naming a spot: it is applied on the player's board and again on the current level when that differs.</summary>
public static class SpotArrivals
{
    private const int Base = 32;
    private const double Half = 2;

    /// <summary>The spot in the first two characters, counted from a space in half tiles.</summary>
    public static (double X, double Y)? Read(string message) => message.Length < 2 ? null : (((byte)message[0] - Base) / Half, ((byte)message[1] - Base) / Half);

    /// <summary>The same only while neither special mode runs and the player has a level (original 0x54D8EC).</summary>
    public static bool ApplyInPlay<TBoard>(string message, bool special, TBoard? level, TBoard? board, TBoard? current, Action<TBoard, double, double> act) where TBoard : class =>
        !special && level is not null && Apply(message, board, current, act);

    /// <summary>Original 0x54D1D0.</summary>
    public static bool Apply<TBoard>(string message, TBoard? board, TBoard? current, Action<TBoard, double, double> act) where TBoard : class
    {
        if (Read(message) is not { } spot) return false;
        if (board is not null) act(board, spot.X, spot.Y);
        if (current is not null && current != board) act(current, spot.X, spot.Y);
        return true;
    }

    /// <summary>The same with the extra sound a tile past the spot (original 0x54DC30).</summary>
    public static void ApplyWithSound<TBoard>(string message, TBoard? board, TBoard? current, Action<TBoard, double, double> act, Action<string, double, double> sound) where TBoard : class
    {
        if (Apply(message, board, current, act) && Read(message) is { } spot) sound("extra.wav", spot.X + 1, spot.Y + 1);
    }
}

/// <summary>The countdown that fires an NPC's timeout event.</summary>
public static class TimeoutCountdown
{
    /// <summary>Counts one tick down when the cell has an owner map and either the game is not running a level, the player is held, or the cell is not on the player's map, or the map has contents and the cell is flagged; at zero the flag is cleared and the timeout event fires; returns the new count (original 0x55E424).</summary>
    public static int Tick(bool hasMap, bool gameRunning, bool held, bool lockedOut, bool onPlayerMap, bool mapHasContents, bool flagged, int count, Action clearFlag, Action fire)
    {
        if (!hasMap) return count;
        bool counts = !gameRunning || held || lockedOut || !onPlayerMap || (mapHasContents && flagged);
        if (!counts || count <= 0) return count;
        count--;
        if (count <= 0) { clearFlag(); fire(); }
        return count;
    }
}

/// <summary>Telling scripts that a player touched something.</summary>
public static class TouchEvents
{
    private const int UsesTouchesMe = 2, UsesTouchesOther = 4;

    /// <summary>Runs "playertouchsme" in the touched object when its script uses it, then "playertouchsother" in every other object of the global list and of the level that uses that (original 0x5337BC, after its first step 0x533A8C).</summary>
    public static void Fire<T>(T? touched, IEnumerable<T>? everyone, IEnumerable<T>? inLevel, Func<T, int> usage, Action<T, string> run) where T : class
    {
        if (touched is null) return;
        if ((usage(touched) & UsesTouchesMe) > 0) run(touched, "playertouchsme");
        foreach (T other in everyone ?? Array.Empty<T>())
            if (!ReferenceEquals(other, touched) && (usage(other) & UsesTouchesOther) > 0) run(other, "playertouchsother");
        foreach (T other in inLevel ?? Array.Empty<T>())
            if ((usage(other) & UsesTouchesOther) > 0) run(other, "playertouchsother");
    }
}

/// <summary>What wading reads from the local player and asks of the rest of the game.</summary>
public interface IWadingHost
{
    bool Kingdoms { get; }
    bool NewWorld { get; }
    int Mode { get; }
    int State { get; }
    int FreezeTime { get; }
    bool DefaultMovement { get; }
    bool Online { get; }
    bool GhostMode { get; }
    bool HasLevel { get; }
    double X { get; }
    double Y { get; }

    /// <summary>Whether the point is of the tile kind (original 0x580A1C).</summary>
    bool IsKind(int kind, double x, double y);

    /// <summary>A block effect at a spot (original 0x57F7C0).</summary>
    void Effect(int kind, double x, double y);

    /// <summary>Requests a player state (original 0x5285F8).</summary>
    void SetState(int state);

    /// <summary>Starts the wading animation, the deep one over kind twelve tiles (original 0x56FC58).</summary>
    void Wade(bool deep);
}

/// <summary>The local player entering and leaving water.</summary>
public static class Wading
{
    private const int Swimming = 10;

    /// <summary>Starts wading when the feet are on kind eleven ground, splashing once per new spot, and leaves it when they are not (original 0x5333A4).</summary>
    public static void Step(IWadingHost host, ref double lastX, ref double lastY)
    {
        if (host.Kingdoms || host.NewWorld || host.Mode == 2 || host.State is 6 or 2 || host.FreezeTime >= 0 || !host.DefaultMovement || (host.Online && host.GhostMode) || !host.HasLevel) return;
        if (host.IsKind(11, host.X + 1.5, host.Y + 2.0))
        {
            if (host.State != Swimming)
            {
                if (!(host.X == lastX && host.Y == lastY && host.State == 1))
                {
                    (lastX, lastY) = (host.X, host.Y);
                    host.Effect(5, host.X + 0.5, host.Y + 1.0);
                    if (host.State != 1)
                    {
                        host.Effect(5, host.X + 0.3, host.Y + 1.2);
                        host.Effect(5, host.X + 0.7, host.Y + 1.2);
                    }
                }
            }
            host.SetState(Swimming);
            host.Wade(host.IsKind(12, host.X + 1.5, host.Y + 2.0));
        }
        else if (host.State == Swimming)
        {
            host.Effect(5, host.X + 0.5, host.Y + 1.0);
            host.SetState(0);
        }
    }
}

/// <summary>What a new player starts with (original 0x5589F8).</summary>
public static class PlayerDefaults
{
    public const string Sword = "sword1.png", Body = "body.png", Shield = "shield1.png", Head = "head0.png";
    public const int FacingKind = 0x12;

    /// <summary>The five colour names the colour slots start with, read from the table at 0x592FB4.</summary>
    public static readonly string[] Colours = { "orange", "darkred", "black", "darkred", "black" };

    /// <summary>The animation entry of the numbered animation table: twenty eight in water, else the first.</summary>
    public static int AnimationEntry(bool inWater) => inWater ? 28 : 0;
}

/// <summary>An arrow in flight: where it is, two rates it carries, its kind, how long it lives and one more number.</summary>
public sealed class Arrow
{
    public double X { get; init; }
    public double Y { get; init; }
    public double FirstRate { get; init; }
    public double SecondRate { get; init; }
    public int Kind { get; init; }
    public int Life { get; init; }
    public int Value { get; init; }
    public int Hit { get; set; } = -1;
    public int Target { get; set; }
}

/// <summary>Letting an arrow fly.</summary>
public static class ArrowLaunch
{
    private const double SoundOffset = 0.5;

    /// <summary>Plays "arrow.wav" half a tile past the spot, makes the arrow with the given numbers, no hit and no target, and adds it to the owner's list (original 0x57F97C).</summary>
    public static Arrow Fire(double x, double y, double firstRate, double secondRate, int kind, int life, int value, Action<string, double, double> play, Action<Arrow> add)
    {
        play("arrow.wav", x + SoundOffset, y + SoundOffset);
        Arrow arrow = new() { X = x, Y = y, FirstRate = firstRate, SecondRate = secondRate, Kind = kind, Life = life, Value = value };
        add(arrow);
        return arrow;
    }

    /// <summary>The two rates an arrow carries by the way it is shot: direction zero and two give the second the speed negated and as it is, one and three the first (original 0x57F8B0 chooses by direction: zero negates the second, one negates the first, two keeps the second, three keeps the first).</summary>
    public static (double FirstRate, double SecondRate) Rates(int direction, double speed) => direction switch
    {
        0 => (0, -speed),
        1 => (-speed, 0),
        2 => (0, speed),
        3 => (speed, 0),
        _ => (0, 0),
    };

    /// <summary>Lets the arrow fly with the rates its direction gives, then, when asked and a client is connected, tells the server (original 0x57F8B0).</summary>
    public static Arrow Shoot(double x, double y, int direction, double speed, int kind, int life, int value, bool tell, bool connected, Action<string, double, double> play, Action<Arrow> add, Action<Arrow> send)
    {
        (double first, double second) = Rates(direction, speed);
        Arrow arrow = Fire(x, y, first, second, kind, life, value, play, add);
        if (tell && connected) send(arrow);
        return arrow;
    }
}

/// <summary>The pieces of an explosion (original 0x57EAA4).</summary>
public static class ExplosionShape
{
    private static readonly (int X, int Y)[] Directions = { (0, -2), (-2, 0), (0, 2), (2, 0) };
    private static readonly (int Inner, int End)[] Pieces = { (1, 0), (3, 2), (5, 6), (7, 8) };

    /// <summary>The centre piece, number four, then along each of the four directions (up, left, down, right) a piece of the first number at every step from one to one short of the reach and one of the second number at the reach, each with the offset in tiles; the reach is at most fifteen.</summary>
    public static List<(int Piece, int OffsetX, int OffsetY)> Of(int reach)
    {
        reach = Math.Min(reach, 15);
        List<(int, int, int)> list = new() { (4, 0, 0) };
        for (int direction = 0; direction < 4; direction++)
        {
            (int dx, int dy) = Directions[direction];
            for (int step = 1; step < reach; step++) list.Add((Pieces[direction].Inner, dx * step, dy * step));
            list.Add((Pieces[direction].End, dx * reach, dy * reach));
        }
        return list;
    }
}

/// <summary>What a detonating bomb of the level sets off.</summary>
public static class Detonation
{
    /// <summary>The sound file and the place it is played at, one tile across and down from the bomb (thunder for kind three, else bomb), and the explosions made with their reach, kind, place and state: kind two makes four of reach two a tile either way on both axes then one of reach four in the middle, any other kind one of reach two in the middle (original 0x57E890; the bomb is taken out of the level's list by the caller).</summary>
    public static ((string File, double X, double Y) Sound, List<(int Reach, double X, double Y)> Explosions) Of(int kind, double x, double y)
    {
        List<(int, double, double)> list = new();
        if (kind == 2)
        {
            foreach ((double dy, double dx) in new[] { (-2.0, -2.0), (-2.0, 2.0), (2.0, -2.0), (2.0, 2.0) }) list.Add((2, x + dx, y + dy));
            list.Add((4, x, y));
        }
        else list.Add((2, x, y));
        return ((kind == 3 ? "thunder.wav" : "bomb.wav", x + 1.0, y + 1.0), list);
    }
}

/// <summary>Colouring the five player colours of a picture's palette.</summary>
public static class PlayerPalette
{
    private static readonly int[] Slots = { 5, 6, 4, 3, 1 };

    /// <summary>The number of a colour written as its name or number, or nothing.</summary>
    public static int? Number(string colour) => Alpaxis.Forge.Engine.Script.TextCodes.Colour(colour.Trim()) is var named and >= 0 ? named : int.TryParse(colour, out int number) && number >= 0 && number * 3 < Colours.Length ? number : null;

    /// <summary>The colours the shipped body picture is drawn in.</summary>
    public static readonly int[] Plain = { 2, 0, 4, 5, 10 };

    /// <summary>A paletted PNG with the five colours put into its palette, or nothing when it has none to take them.</summary>
    public static byte[]? Recoloured(byte[] png, IReadOnlyList<int> colourNumbers)
    {
        int at = 8;
        while (at + 8 <= png.Length)
        {
            int length = png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3];
            if (png[at + 4] == 'P' && png[at + 5] == 'L' && png[at + 6] == 'T' && png[at + 7] == 'E')
            {
                if (length < 21 || at + 12 + length > png.Length || colourNumbers.Count < 5 || colourNumbers.Any(number => number < 0 || number * 3 + 3 > Colours.Length)) return null;
                byte[] made = (byte[])png.Clone(), palette = png[(at + 8)..(at + 8 + length)];
                Apply(palette, 1, 1, 0, 0, 1, 1, colourNumbers);
                foreach (int slot in Slots)
                    if (palette[slot * 3] == palette[6] && palette[slot * 3 + 1] == palette[7] && palette[slot * 3 + 2] == palette[8]) palette[slot * 3 + 1] ^= 1;
                palette.CopyTo(made, at + 8);
                uint check = 0xFFFFFFFF;
                for (int index = at + 4; index < at + 8 + length; index++)
                {
                    check ^= made[index];
                    for (int bit = 0; bit < 8; bit++) check = (check & 1) != 0 ? check >> 1 ^ 0xEDB88320 : check >> 1;
                }
                for (int index = 0; index < 4; index++) made[at + 8 + length + index] = (byte)(~check >> (24 - index * 8));
                return made;
            }
            at += 12 + length;
        }
        return null;
    }

    private static readonly byte[] Colours = Convert.FromHexString("ffffffffff00ffad6bff8484ff0000ce182984ff8400ff0000c6008484ff0000ff0000c684000000ffffff00ff840084cecece848484000008000000");

    /// <summary>When the rectangle lies inside the picture, puts into palette places five, six, four, three and one (the table at 0x591F38) the colours of the table at 0x591F50 that the five given numbers (the player's colours, kept at 0x59A144) pick, three bytes each, and tells that it did; the picture is then redrawn and its mode field (+0x38) is set to two by the caller (original 0x538420).</summary>
    public static bool Apply(byte[] palette, int width, int height, int x, int y, int rectWidth, int rectHeight, IReadOnlyList<int> colourNumbers)
    {
        if (x < 0 || x + rectWidth > width || y < 0 || y + rectHeight > height) return false;
        for (int at = 0; at < 5; at++) Array.Copy(Colours, colourNumbers[at] * 3, palette, Slots[at] * 3, 3);
        return true;
    }
}

/// <summary>The sound of a step.</summary>
public static class FootstepSound
{
    /// <summary>With the game allowing it: a player riding something makes "water" on even steps in water and "horse2" on even steps out of it; any other player makes "water" on even steps in water, and, out of it, "steps" unless they are in animation kind thirty seven or thirty eight; the sound is that name plus ".wav", played at the player's place (original 0x565DF4).</summary>
    public static string? Name(bool gameBlocks, bool newWorld, int animationKind, bool inWater, bool riding, int step)
    {
        if (gameBlocks || newWorld) return null;
        bool walking = (uint)(animationKind - 0x25) < 2;
        string name = "";
        bool even = (step & 1) == 0;
        if (riding)
        {
            if (even) name = inWater ? "water" : "horse2";
        }
        else if (inWater)
        {
            if (even) name = "water";
        }
        else if (!walking) name = "steps";
        return name.Length == 0 ? null : name + ".wav";
    }
}

/// <summary>A thing that trails behind the player along the places they have been.</summary>
public sealed class TrailFollower
{
    public double X, Y;
    public bool HasPicture, Visible;
    public double PictureWidth, PictureHeight;
    public string Animation = "";
    public int Facing;
}

/// <summary>The trail the player leaves and what follows it.</summary>
public static class FollowTrail
{
    /// <summary>The place is added when the trail is empty or the player has moved from its last point; the trail is cut at its start past four times the followers plus five; each follower k is put at the point nine places back less four for each earlier one (at least the first), moved one and a half across and three down, then, for one with a picture, by half the picture's width and its height, each in sixteenths of a pixel, left and up; a visible one without a picture is put on the point itself, takes the water, moving or still animation from how far it moved (still when it did not) and the direction it moved in or, when still, the player's; a follower with neither is only placed (original 0x53EBDC).</summary>
    public static void Run(List<(double X, double Y)> trail, double playerX, double playerY, int playerFacing, IReadOnlyList<TrailFollower> followers, Func<TrailFollower, bool> inWater, string idle, string moving, string water)
    {
        if (trail.Count == 0 || Math.Abs(playerX - trail[^1].X) > 0 || Math.Abs(playerY - trail[^1].Y) > 0) trail.Add((playerX, playerY));
        if (trail.Count > followers.Count * 4 + 5) trail.RemoveAt(0);
        for (int index = 0; index < followers.Count; index++)
        {
            TrailFollower follower = followers[index];
            (double pointX, double pointY) = trail[Math.Max(trail.Count - 9 - index * 4, 0)];
            double x = pointX + 1.5, y = pointY + 3.0;
            if (follower.HasPicture)
            {
                x -= follower.PictureWidth / 16.0 / 2.0;
                y -= follower.PictureHeight / 16.0;
            }
            else if (follower.Visible)
            {
                x = pointX;
                y = pointY;
                double dx = x - follower.X, dy = y - follower.Y;
                follower.X = x;
                follower.Y = y;
                bool wet = inWater(follower);
                if (dx != 0 || dy != 0)
                {
                    follower.Animation = wet ? water : moving;
                    follower.Facing = Math.Abs(dx) > Math.Abs(dy) ? dx < 0 ? 1 : 3 : dy < 0 ? 0 : 2;
                }
                else
                {
                    follower.Animation = wet ? water : idle;
                    if (playerX == follower.X && playerY == follower.Y) follower.Facing = playerFacing;
                }
                continue;
            }
            follower.X = x;
            follower.Y = y;
        }
    }
}

/// <summary>What a player holds that picking something up changes.</summary>
public sealed class PickupState
{
    public int Rupees, Arrows, Bombs, GloveLevel, SwordPower, ShieldPower, MaxHearts;
    public double Health;
    public string? SwordPicture, ShieldPicture, HeartFlag;
    public double HealthRestored;
    public bool Refilled;
}

/// <summary>Picking up a dropped thing.</summary>
public static class ItemPickup
{
    /// <summary>The effect of the kind (0 to 24): kinds 0, 1, 2 and 19 give one, five, thirty and a hundred rupees; 3 five bombs; 4 five arrows; 5 restores one heart of health (0x5346A4); 6, 16 glove levels two and three where lower; 9, 15 and 17 shield levels one, two and three where lower, with the picture of that name; 10, 13, 18 and 14 sword levels one, two, three and four where lower, with the picture of that name (sword four is kind 14); 11 one more heart container while under twenty, the player filled to them and "gotheart_" plus the level's name flagged; 24 the player's refill; then the pickup effect (0x537E5C, not ported) runs and the rupees are kept to 9999999 and arrows and bombs to 99 (original 0x53791C).</summary>
    public static void Apply(PickupState state, int kind, string levelFile)
    {
        switch (kind)
        {
            case 0: state.Rupees += 1; break;
            case 1: state.Rupees += 5; break;
            case 2: state.Rupees += 0x1E; break;
            case 19: state.Rupees += 0x64; break;
            case 3: state.Bombs += 5; break;
            case 4: state.Arrows += 5; break;
            case 5: state.HealthRestored += 1.0; break;
            case 6: if (state.GloveLevel < 2) state.GloveLevel = 2; break;
            case 16: if (state.GloveLevel < 3) state.GloveLevel = 3; break;
            case 9: Shield(state, 1, "shield1.png"); break;
            case 15: Shield(state, 2, "shield2.png"); break;
            case 17: Shield(state, 3, "shield3.png"); break;
            case 10: Sword(state, 1, "sword1.png"); break;
            case 13: Sword(state, 2, "sword2.png"); break;
            case 18: Sword(state, 3, "sword3.png"); break;
            case 14: Sword(state, 4, "sword4.png"); break;
            case 11:
                if (state.MaxHearts < 20)
                {
                    state.MaxHearts++;
                    state.Health = state.MaxHearts;
                    state.HeartFlag = "gotheart_" + WireValues.FileName(levelFile);
                }
                break;
            case 24: state.Refilled = true; break;
        }
        state.Rupees = Math.Min(state.Rupees, 0x98967F);
        state.Arrows = Math.Min(state.Arrows, 99);
        state.Bombs = Math.Min(state.Bombs, 99);
    }

    private static void Shield(PickupState state, int level, string picture)
    {
        if (state.ShieldPower >= level) return;
        state.ShieldPower = level;
        state.ShieldPicture = picture;
    }

    private static void Sword(PickupState state, int level, string picture)
    {
        if (state.SwordPower >= level) return;
        state.SwordPower = level;
        state.SwordPicture = picture;
    }
}

/// <summary>A thing dropped in a level that a player can pick up.</summary>
public sealed class DroppedItem
{
    public int Kind, Timer, Group;
    public double X, Y;
    public bool Taken, Brief;
    public bool HasPicture;
    public int PictureValue;
}

/// <summary>Dropped things waiting to be picked up.</summary>
public static class DroppedItems
{
    /// <summary>The shadow's and the picture's corners in tiles for an item over ground of the height, centred by its sprite's size entry and hopping while new, or nothing on the blinking ticks before it goes (original 0x5757B4).</summary>
    public static ((double X, double Y) Shadow, (double X, double Y) Picture)? Placed(DroppedItem item, uint entry, double height)
    {
        if (!item.Brief && item.Timer <= 0x24 && item.Timer % 2 != 0) return null;
        double scale = item.Timer < 142.00885142487144 ? 0 : Math.Pow(item.Timer / 164.0, 16), lift = -Math.Abs(Math.Sin(item.Timer / 3.0)) * scale * 3, y = item.Y - height, wide = (entry >> 6 & 0x3F) / 16.0, high = (entry & 0x3F) / 16.0;
        return ((item.X + 0.5, y + 0.5 + high), (item.X + 1.0 - wide, y + 1.0 - high + lift));
    }

    /// <summary>The picture kinds that mean an effect of the pickup, each in the place of its effect number (the table at 0x592E88).</summary>
    public static readonly int[] EffectOfKind = { 136, 137, 138, 67, 143, 139, 145, 351, 65, 350, 314, 315, 321, 323, 322, 324, 325, 328, 329, 330, 331, 332, 333, 334, 349 };

    /// <summary>Each item has its timer lowered. One of the player's group, not yet taken, with a timer below a hundred sixty and within two tiles of the player (their place with one and a half across and two down against the item's place with one more each way) is picked up when pickups are allowed: its effect is the place of its kind in the table, "extra.wav" sounds at it when it has an effect or a picture, then either the pickup is sent (when connected and the effect is sent) and the item removed, or the effect is applied (the sword or shield kind a picture value too); an item whose timer ran out is removed (and sent when connected); one at a hundred forty makes the player's event six run after the pass (original 0x57F028).</summary>
    public static void Tick(List<DroppedItem> items, int playerGroup, double playerX, double playerY, bool pickupsAllowed, bool connected, Func<int, bool> effectIsSent, Action<string, double, double> sound, Action<DroppedItem, int> sendPickup, Action<DroppedItem> sendExpiry, Action<int> apply, Action<DroppedItem> applyPicture, Action eventSix)
    {
        bool blink = false;
        for (int at = 0; at < items.Count;)
        {
            DroppedItem item = items[at];
            item.Timer--;
            if (item.Group == playerGroup && pickupsAllowed && !item.Taken && item.Timer < 0xA0 && Math.Abs(playerX + 1.5 - (item.X + 1.0)) < 2.0 && Math.Abs(playerY + 2.0 - (item.Y + 1.0)) < 2.0)
            {
                int effect = Array.IndexOf(EffectOfKind, item.Kind);
                if (effect >= 0 || item.HasPicture) sound("extra.wav", item.X + 1.0, item.Y + 1.0);
                if (connected && effect >= 0 && effectIsSent(effect)) sendPickup(item, effect);
                else
                {
                    apply(effect);
                    if ((item.Kind == 3 || item.Kind == 8) && item.HasPicture) applyPicture(item);
                }
                items.RemoveAt(at);
                continue;
            }
            if (item.Timer < 0)
            {
                if (connected) sendExpiry(item);
                items.RemoveAt(at);
                continue;
            }
            if (item.Timer == 0x8C) blink = true;
            else at++;
        }
        if (blink) eventSix();
    }
}

/// <summary>A flying shot of a level as the clearing test needs it.</summary>
public sealed class FlyingShot
{
    public double X, Y, SpeedX, SpeedY;
    public int Kind;
}

/// <summary>Clearing the shots a line meets.</summary>
public static class ShotClearing
{
    /// <summary>Walks the shots from the last to the first and removes every one of the kind (kinds 0x6B to 0x6E count as one) whose direction of travel (down the stronger speed, up or across by its sign; none counted as going right or down) is opposite the given direction (0 up, 1 left, 2 down, 3 right) and whose place, taken to the nearest half, lies on the given spot's side of the line: for up on the same across and at or above the spot's down, for left at or left of the across and on the same down, for down on the same across and at or below, for right at or right of the across and on the same down (original 0x57FA4C).</summary>
    public static void Run(IList<FlyingShot> shots, int kind, int direction, double x, double y)
    {
        for (int at = shots.Count - 1; at >= 0; at--)
        {
            FlyingShot shot = shots[at];
            double px = Math.Round(shot.X * 2.0 + 0.0001, MidpointRounding.ToEven) / 2.0, py = Math.Round(shot.Y * 2.0 + 0.0001, MidpointRounding.ToEven) / 2.0;
            int travel = Math.Abs(shot.SpeedX) >= Math.Abs(shot.SpeedY) ? (shot.SpeedX < 0.0 ? 1 : 3) : (shot.SpeedY < 0.0 ? 0 : 2);
            if ((travel + 2 & 3) != direction) continue;
            bool sameKind = kind is >= 0x6B and <= 0x6E ? shot.Kind is >= 0x6B and <= 0x6E : shot.Kind == kind;
            if (!sameKind) continue;
            bool hit = direction switch
            {
                0 => x == px && y <= py,
                1 => x <= px && y == py,
                2 => x == px && y >= py,
                _ => x >= px && y == py,
            };
            if (hit) shots.RemoveAt(at);
        }
    }
}

/// <summary>Moving something that may step into or out of water.</summary>
public static class WaterStep
{
    private const int WaterAnimation = 0x18;

    /// <summary>The thing is moved by the offsets; one that shows (flag +0x1FC) and whose water state (tile kind eleven at its place with one and a half across and two down) changed has its step reset, a splash (block effect five at half a tile across and a tile down) made when it went in, and, when it has an animation, the water animation when it is in water and not yet showing animation 0x18, or the first animation when it is out and still showing it (original 0x5306FC).</summary>
    public static void Move(double x, double y, double offsetX, double offsetY, bool shows, Func<double, double, bool> inWater, Action<double, double> place, Action resetStep, Action<double, double> splash, bool hasAnimation, int animationKind, Action<bool> useWaterName)
    {
        bool before = inWater(x + 1.5, y + 2.0);
        x += offsetX;
        y += offsetY;
        place(x, y);
        if (!shows) return;
        bool after = inWater(x + 1.5, y + 2.0);
        if (before == after) return;
        resetStep();
        if (!before) splash(x + 0.5, y + 1.0);
        if (!hasAnimation) return;
        if (after && animationKind != WaterAnimation) useWaterName(true);
        else if (!after && animationKind == WaterAnimation) useWaterName(false);
    }
}

/// <summary>What changing a player's health needs to know and do.</summary>
public sealed class HealthChangeSteps
{
    public Func<bool> Blocked = () => false;
    public Func<bool> HasCarried = () => false;
    public Action ResetCarried = () => { };
    public Func<int> State = () => 0;
    public Func<int> Features = () => 0;
    public Func<bool> LevelFlagged = () => false;
    public Func<int> Kind = () => 0;
    public Func<int> SlotValue = () => 0;
    public int SlotLimit;
    public Action<int> MarkHurt = _ => { };
    public Func<double> Health = () => 0;
    public Func<int> MaxHearts = () => 0;
    public Action<double> SetHealth = _ => { };
    public Action Die = () => { };
    public Action<int> ResetType = _ => { };
    public Func<bool> CanAct = () => false;
    public Action AfterChange = () => { };
}

/// <summary>Healing or hurting a player.</summary>
public static class HealthChange
{
    /// <summary>Nothing when the game blocks it or the player is blocked; a player carrying nothing first has their carrying reset. A hurt (negative) change is refused unless forced when the player is in state one with feature bit two and a flagged level, or in kind ten; a heal is refused when the slot value is under the limit plus eight and the amount is above nothing, which also refuses any change above nothing at that point. A hurt marks the player hurt; the new health is kept to the heart containers, and at nothing or less the player dies (state cleared, animation reset, event five); then it is set, a hurt in state one resets the type to zero, and a player that can act has the after-change step run (original 0x5346B8).</summary>
    public static void Apply(bool gameBlocks, bool newWorld, bool forced, double amount, HealthChangeSteps steps)
    {
        if (gameBlocks || newWorld || steps.Blocked()) return;
        if (!steps.HasCarried()) steps.ResetCarried();
        if (!forced && ((steps.State() == 1 && (steps.Features() & 2) > 0 && steps.LevelFlagged()) || steps.Kind() == 10) && amount < 0.0) return;
        if (steps.SlotValue() < steps.SlotLimit + 8 && amount > 0.0) return;
        if (amount < 0.0) steps.MarkHurt(-1);
        double health = Math.Min(steps.Health() + amount, steps.MaxHearts());
        if (health <= 0.0) steps.Die();
        steps.SetHealth(health);
        if (amount < 0.0 && steps.State() == 1) steps.ResetType(0);
        if (steps.CanAct()) steps.AfterChange();
    }
}

/// <summary>What a player holds that decides whether a pickup would change anything.</summary>
public sealed class PickupHolding
{
    public int Rupees, Bombs, Arrows, GloveLevel, ShieldPower, SwordPower;
    public double Health;
    public string? ShieldPicture, SwordPicture;
    public bool Special;
}

/// <summary>Whether picking something up would give the player nothing new.</summary>
public static class PickupRedundant
{
    /// <summary>True for kinds 0 to 2 and 19 when the player holds at least that many rupees (one, five, thirty, a hundred), 3 and 4 at least five bombs or arrows, 5 a health of one and a half or more, 6 and 16 a glove of that level; a shield or sword kind when the player's level of it is the item's and the picture is that level's own, or (kinds 9 and 10) when the player's level is outside one to three (zero to four for swords) or their picture is not named for their own level; 24 the player's special state; any other kind false (original 0x536DA4).</summary>
    public static bool Test(int kind, PickupHolding held)
    {
        static bool Starts(string? name, string prefix) => name is not null && name.StartsWith(prefix, StringComparison.Ordinal);
        switch (kind)
        {
            case 0: return held.Rupees >= 1;
            case 1: return held.Rupees >= 5;
            case 2: return held.Rupees >= 0x1E;
            case 19: return held.Rupees >= 0x64;
            case 3: return held.Bombs >= 5;
            case 4: return held.Arrows >= 5;
            case 5: return held.Health >= 1.5;
            case 6: return held.GloveLevel == 2;
            case 16: return held.GloveLevel == 3;
            case 9:
                if (held.ShieldPicture is null) return false;
                if (held.ShieldPower == 1 && Starts(held.ShieldPicture, "shield1.")) return true;
                return held.ShieldPower > 3 || !Starts(held.ShieldPicture, "shield" + held.ShieldPower + ".");
            case 10:
                if (held.SwordPicture is null) return false;
                if (held.SwordPower == 1 && Starts(held.SwordPicture, "sword1.")) return true;
                return held.SwordPower < 0 || held.SwordPower > 4 || !Starts(held.SwordPicture, "sword" + held.SwordPower + ".");
            case 13: return held.SwordPower == 2 && Starts(held.SwordPicture, "sword2.");
            case 14: return held.SwordPower == 4 && Starts(held.SwordPicture, "sword4.");
            case 15: return held.ShieldPower == 2 && Starts(held.ShieldPicture, "shield2.");
            case 17: return held.ShieldPower == 3 && Starts(held.ShieldPicture, "shield3.");
            case 18: return held.SwordPower == 3 && Starts(held.SwordPicture, "sword3.");
            case 24: return held.Special;
            default: return false;
        }
    }
}

/// <summary>A bomb put down in a level.</summary>
public sealed class DroppedBomb
{
    public double X, Y;
    public int Power, Kind, Picture = 0x41, Timer;
    public bool Active;
}

/// <summary>Putting a bomb down.</summary>
public static class BombDrop
{
    private static readonly int[] KindPictures = { 65, 321, 347 };

    /// <summary>When the spot a tile across and down from the place is water (tile kind eleven) a splash (block effect five) is made and nothing else; otherwise "put.wav" sounds there and the bomb is made with the place, the power and the kind, active, with the picture 0x41 or, for kinds one to three, 65, 321 or 347 (the table at 0x592BC8); when it is for the server and its power is above five that is made five less, and when connected the drop is sent (original 0x57FC0C).</summary>
    public static DroppedBomb? Make(double x, double y, int kind, int power, bool forServer, Func<double, double, bool> inWater, Action<double, double> splash, Action<string, double, double> sound, Action<DroppedBomb> add, bool connected, Action<int, int> send)
    {
        if (inWater(x + 1.0, y + 1.0))
        {
            splash(x, y);
            return null;
        }
        sound("put.wav", x + 1.0, y + 1.0);
        DroppedBomb bomb = new() { X = x, Y = y, Power = power, Kind = kind, Active = true };
        if (kind is >= 1 and <= 3) bomb.Picture = KindPictures[kind - 1];
        add(bomb);
        if (forServer && power > 5) power -= 5;
        if (forServer && connected) send(kind, power);
        return bomb;
    }
}

/// <summary>The pieces of a straight beam (original 0x57EC00).</summary>
public static class BeamShape
{
    private static readonly (int X, int Y)[] Directions = { (0, -2), (-2, 0), (0, 2), (2, 0) };
    private static readonly (int Start, int Inner, int End)[] Pieces = { (6, 1, 0), (8, 3, 2), (0, 5, 6), (2, 7, 8) };

    /// <summary>The first piece at the origin, then along the direction (zero up, then left, down and right; the tables at 0x5924EC and 0x59250C) a piece of the second number at every step from one to one short of the length and one of the third number at the length, each with its offset in tiles.</summary>
    public static List<(int Piece, int OffsetX, int OffsetY)> Of(int direction, int length)
    {
        (int dx, int dy) = Directions[direction];
        (int start, int inner, int end) = Pieces[direction];
        List<(int, int, int)> list = new() { (start, 0, 0) };
        for (int step = 1; step < length; step++) list.Add((inner, dx * step, dy * step));
        list.Add((end, dx * length, dy * length));
        return list;
    }
}

/// <summary>A player sliding after being hit.</summary>
public static class KnockbackSlide
{
    private const int Slides = 0x23;

    /// <summary>The offsets, from the player's spot, of the twelve points tested for something in the way (the static table at 0x5920A0, three to a side).</summary>
    public static readonly (double X, double Y)[] Probes =
    {
        (0.6, 1.1), (1.5, 1.1), (2.4, 1.1),
        (0.6, 1.1), (0.6, 2.0), (0.6, 2.9),
        (0.6, 2.9), (1.5, 2.9), (2.4, 2.9),
        (2.4, 1.1), (2.4, 2.0), (2.4, 2.9),
    };

    /// <summary>One step of the slide for a player in the first state who is on a level: the count goes down, at nothing the state returns to the first; while the count stays at thirty five or more the player moves by the slide and is moved back when any probe finds something in the way; below that the slide is cleared (original 0x53DDC0).</summary>
    public static void Step(bool normalState, bool onLevel, ref int count, ref double x, ref double y, ref double slideX, ref double slideY, Func<double, double, bool> occupied, Action backToNormal)
    {
        if (!normalState || !onLevel) return;
        count--;
        if (count <= 0) backToNormal();
        if (count < Slides)
        {
            slideX = slideY = 0;
            return;
        }
        x += slideX;
        y += slideY;
        foreach ((double dx, double dy) in Probes)
        {
            if (!occupied(x + dx, y + dy)) continue;
            x -= slideX;
            y -= slideY;
            return;
        }
    }
}

/// <summary>Telling the things that listen that something happened to a player.</summary>
public static class PlayerEvents
{
    /// <summary>The names of the sixteen events, by bit (the table at 0x592E38).</summary>
    public static readonly string[] Names =
    {
        "playerenters", "playertouchsme", "playertouchsother", "playerchats", "playerhurt", "playerdies", "playerlaysitem", "playerendsreading",
        "compusdied", "emoticon", "mousedown", "mouseup", "mousewheel", "exploded", "wasshot", "waspelt",
    };

    /// <summary>After the player's own step, fires the event of the bit with the text and the number minus one at every thing of the level (unless the first flag asks to leave them out) and every thing of the player's list whose mask has the bit set (original 0x53369C).</summary>
    public static void Fire<T>(int bit, string text, bool leaveLevelOut, IEnumerable<T>? levelThings, IEnumerable<T> playerThings, Func<T, int> mask, Action<T, string, string, int> fire)
    {
        if (!leaveLevelOut && levelThings is not null)
            foreach (T thing in levelThings)
                if ((mask(thing) & (1 << bit)) > 0) fire(thing, Names[bit], text, -1);
        foreach (T thing in playerThings)
            if ((mask(thing) & (1 << bit)) > 0) fire(thing, Names[bit], text, -1);
    }
}

/// <summary>A running animation of a level: which animation it is and how far it has played.</summary>
public sealed class PlayingAnimation
{
    public int Animation, Step;
}

/// <summary>Playing the animations of a level on.</summary>
public static class AnimationPlayback
{
    /// <summary>Each animation moves one step on; one that has then played as many steps as its animation has is removed from the list (original 0x57F2FC).</summary>
    public static void Advance(List<PlayingAnimation> playing, Func<int, int> stepCount)
    {
        for (int at = 0; at < playing.Count;)
        {
            PlayingAnimation one = playing[at];
            one.Step++;
            if (stepCount(one.Animation) <= one.Step) playing.RemoveAt(at);
            else at++;
        }
    }
}

/// <summary>A piece put into a level when a character lets go of what it was holding.</summary>
public sealed class ReleasedPiece
{
    public double X, Y, LowerY;
    public int Direction, Held, Marker, Remaining;
    public int Elapsed;
    public bool Flag;
}

/// <summary>What a character is doing as it lets go of what it holds.</summary>
public sealed class ReleaseSource
{
    public int Held;
    public int Marker;
    public bool HasLevel;
    public int Direction;
    public double X, Y;
    public Action<ReleasedPiece> AddToLevel = _ => { };
    public Action ClearHeld = () => { };
    public Action<bool> Finish = _ => { };
    public bool IsLocal;
}

/// <summary>Letting go of what a character holds.</summary>
public static class HoldRelease
{
    /// <summary>Each direction's step for a thrown thing: across, near and far (the table at 0x58F1A0).</summary>
    public static readonly (double Across, double Near, double Far)[] Offsets = { (0, -0.8, -1), (-1, 0.2, 0), (0, 1.2, 1), (1, 0.2, 0) };

    /// <summary>Unless the kingdoms or new world flag is set: when something is held (the number is not negative, or the marker is set) and the character stands in a level, a piece is made there, put by the direction's offsets times the strength from the character's place (across added to x less a half, near to y less 1.375 and far to y plus one), taking the direction, the number and the marker, nine less the strength remaining; then the marker is cleared, the number set to none, and the character told to go on (to the local setting for the local player and the other for the rest) (original 0x565C80).</summary>
    public static ReleasedPiece? Run(ReleaseSource source, int strength, bool kingdomsOrNewWorld)
    {
        if (kingdomsOrNewWorld) return null;
        ReleasedPiece? piece = null;
        if ((source.Held >= 0 || source.Marker != 0) && source.HasLevel)
        {
            (double across, double near, double far) = Offsets[source.Direction & 3];
            piece = new ReleasedPiece { Direction = source.Direction, X = strength * across + source.X + 0.5, Y = strength * near + source.Y - 1.375, LowerY = strength * far + source.Y + 1.0, Held = source.Held, Marker = source.Marker, Remaining = 9 - strength };
            source.AddToLevel(piece);
        }
        source.ClearHeld();
        source.Finish(source.IsLocal);
        return piece;
    }
}

/// <summary>What gathering the players near the local player asks of a player.</summary>
public readonly record struct NearPlayer<T>(T Player, double X, double Y, bool Hidden, bool Frozen, bool Marked, bool OtherLevelOnly);

/// <summary>Gathering the players within sixteen tiles of the local player.</summary>
public static class NearbyPlayers
{
    /// <summary>With the level list kept (the flag at 0xF8): the players of that list that have none of the three hiding flags and lie within sixteen tiles in both directions of the local player (both positions given with their level corner times 64 added; the three flags are those at 0x1AC, 0x1AD and 0x1AE, and the extra one at 0x12C). Otherwise the players of the nine neighbouring cells, each taken at its cell's place against the local place moved one cell, those with the extra flag only in the middle cell (original 0x543F20).</summary>
    public static List<T> Collect<T>(double localX, double localY, bool listKept, IEnumerable<(int Column, int Row, IEnumerable<NearPlayer<T>> Players)> cells, IEnumerable<NearPlayer<T>> own, double ownCornerX, double ownCornerY)
    {
        List<T> found = new();
        if (listKept)
        {
            foreach (NearPlayer<T> player in own)
            {
                if (player.Hidden || player.Frozen || player.Marked) continue;
                if (Math.Abs(player.X - (localX + ownCornerX)) > 16 || Math.Abs(player.Y - (localY + ownCornerY)) > 16) continue;
                found.Add(player.Player);
            }
            return found;
        }
        foreach ((int column, int row, IEnumerable<NearPlayer<T>> players) in cells)
            foreach (NearPlayer<T> player in players)
            {
                if (player.Hidden || player.Frozen || player.Marked) continue;
                if (player.OtherLevelOnly && (column != 1 || row != 1)) continue;
                if (Math.Abs(column * 64 + player.X - (localX + 64)) > 16 || Math.Abs(row * 64 + player.Y - (localY + 64)) > 16) continue;
                found.Add(player.Player);
            }
        return found;
    }
}

/// <summary>What a blast does to what stands near it.</summary>
public sealed class BlastTargets<T> where T : class
{
    public bool Disabled, HasLevel, Connected;
    public double OwnX, OwnY;
    public Action<double, double, double> HurtSelf = (_, _, _) => { };
    public IEnumerable<(T Thing, double X, double Y, bool Hittable)> Nearby = Array.Empty<(T, double, double, bool)>();
    public Action<T, double, double, int> HurtThing = (_, _, _, _) => { };
    public Action<T, double, double, int> Tell = (_, _, _, _) => { };
    public IEnumerable<(T Thing, bool Free)> Others = Array.Empty<(T, bool)>();
    public Func<T, bool> Accepts = _ => false;
    public Action<T, double> Blow = (_, _) => { };
}

/// <summary>A blast at a place.</summary>
public static class Blast
{
    /// <summary>Unless the kingdoms or new world flag is set and the character is in a level: unless the blast is the character's own, the character (at its protected place moved by 1.5 and 2) is hurt when within two tiles in both directions; then each thing near in the level that is within two tiles (its own place against the blast, and that can be hit) is hurt with twice the strength rounded down and the server told if connected; then the first free thing of the global list that accepts the blast is blown by it, twice the strength (original 0x53E974).</summary>
    public static void Run<T>(BlastTargets<T> targets, bool own, double strength, double x, double y) where T : class
    {
        if (targets.Disabled || !targets.HasLevel) return;
        if (!own)
        {
            double dx = targets.OwnX + 1.5 - x, dy = targets.OwnY + 2.0 - y;
            if (Math.Abs(dx) < 2 && Math.Abs(dy) < 2) targets.HurtSelf(strength, dx, dy);
        }
        int power = Coordinates.Floor(strength * 2);
        foreach ((T thing, double thingX, double thingY, bool hittable) in targets.Nearby)
        {
            double dx = thingX - x, dy = thingY - y;
            if (Math.Abs(dx) >= 2 || Math.Abs(dy) >= 2 || !hittable) continue;
            targets.HurtThing(thing, dx, dy, power);
            if (targets.Connected) targets.Tell(thing, dx, dy, power);
        }
        foreach ((T thing, bool free) in targets.Others)
        {
            if (!free || !targets.Accepts(thing)) continue;
            targets.Blow(thing, strength * 2);
            return;
        }
    }
}

/// <summary>What adding a built in weapon asks of the game.</summary>
public sealed class BuiltInWeaponSteps
{
    public bool Disabled, Blocked;
    public string Script = "";
    public uint ExpectedCheck;
    public string Label = "";
    public Action MarkTampered = () => { };
    public IList<OwnedWeapon> Weapons = new List<OwnedWeapon>();
    public Func<OwnedWeapon, string, string, object> Build = (_, _, _) => new object();
    public Action<OwnedWeapon> Add = _ => { };
    public Action<int> Select = _ => { };
    public Action<int> Tell = _ => { };
    public bool Connected;
}

/// <summary>Giving the player one of the built in weapons.</summary>
public static class BuiltInWeapon
{
    /// <summary>Nothing when the kingdoms or new world flag is set, the script is empty, or the game is blocked; when the check sum of the script differs from the stored one the tamper flag is set instead; otherwise the label with its first letter in upper case names the weapon, and unless the player has one of that name already a new one is made from the script, put in the list, selected as the last, and the server told if connected (original 0x537E5C).</summary>
    public static OwnedWeapon? Run(BuiltInWeaponSteps steps, int index, bool tell)
    {
        if (steps.Disabled || steps.Script.Length == 0 || steps.Blocked) return null;
        if (PngWriter.Check(System.Text.Encoding.Latin1.GetBytes(steps.Script)) != steps.ExpectedCheck)
        {
            steps.MarkTampered();
            return null;
        }
        string name = steps.Label.Length == 0 ? "" : char.ToUpperInvariant(steps.Label[0]) + steps.Label[1..];
        if (OwnedWeapon.Named((IReadOnlyList<OwnedWeapon>)steps.Weapons, name) is not null) return null;
        OwnedWeapon weapon = new() { Name = name };
        steps.Build(weapon, name, steps.Script);
        steps.Add(weapon);
        steps.Select(steps.Weapons.Count - 1);
        if (tell && steps.Connected) steps.Tell(index);
        return weapon;
    }
}

/// <summary>What adding a weapon sent by the server asks of the game.</summary>
public sealed class ServerWeaponSteps
{
    public bool Blocked, KingdomsOrNewWorld;
    public IList<OwnedWeapon> Weapons = new List<OwnedWeapon>();
    public Action<OwnedWeapon, string> Build = (_, _) => { };
    public Action<OwnedWeapon> Add = _ => { };
    public Action<int> Select = _ => { };
    public int ScriptSelection = -1;
    public Action<int> Reselect = _ => { };
    public int StoredSelection;
}

/// <summary>Adding a weapon the server sends.</summary>
public static class ServerWeapon
{
    /// <summary>The text starts with a character giving the length of the weapon's name (minus 32); unless the game is blocked, a text at least that long names the weapon and the rest is its properties; one the player has already is left, otherwise it is built, put in the list and selected as the last; and in the kingdoms or new world kinds with nothing selected the stored selection is applied (original 0x541570).</summary>
    public static OwnedWeapon? Run(ServerWeaponSteps steps, string text)
    {
        if (text.Length == 0 || steps.Blocked) return null;
        int length = text[0] - 32;
        if (text.Length < length + 1) return null;
        string name = text.Substring(1, length), rest = text[(length + 1)..];
        if (OwnedWeapon.Named((IReadOnlyList<OwnedWeapon>)steps.Weapons, name) is not null) return null;
        OwnedWeapon weapon = new() { Name = name };
        steps.Build(weapon, rest);
        steps.Add(weapon);
        steps.Select(steps.Weapons.Count - 1);
        if (steps.KingdomsOrNewWorld && steps.ScriptSelection < 0) steps.Reselect(steps.StoredSelection);
        return weapon;
    }
}

/// <summary>A thing of the game's list as the placing of effects around the player sees it.</summary>
public sealed class EffectThing
{
    public bool Free, Active, Hidden, ShowsPicture;
    public double X, Y;
    public int Kind;
    public double Size;
}

/// <summary>What spreading the effects of the things near a player asks of the game.</summary>
public sealed class EffectSteps<TItem>
{
    public bool Disabled, HasLevel;
    public IReadOnlyList<EffectThing> Things = Array.Empty<EffectThing>();
    public Action<EffectThing> Place = _ => { };
    public IReadOnlyList<TItem> Items = Array.Empty<TItem>();
    public Action<bool> SetBusy = _ => { };
    public Action<TItem> Attach = _ => { };
    public Action<TItem, EffectThing> Apply = (_, _) => { };
    public Action<double, double> Finish = (_, _) => { };
}

/// <summary>Spreading what the things of the game do around a player.</summary>
public static class EffectSpread
{
    /// <summary>Unless the kingdoms or new world flag is set and the player is in a level: each free, active thing not hidden and showing a picture is placed (first pass); then each such thing of kind nine, with the busy flag set, has every item of the level attached to the player and given the effect, and the player finishes at the thing's place moved by 1.5 across and 2 down (original 0x53E3CC).</summary>
    public static void Run<TItem>(EffectSteps<TItem> steps)
    {
        if (steps.Disabled || !steps.HasLevel) return;
        foreach (EffectThing thing in steps.Things) if (thing.Free && thing.Active && !thing.Hidden && thing.ShowsPicture) steps.Place(thing);
        foreach (EffectThing thing in steps.Things)
        {
            if (!thing.Free || !thing.Active || thing.Kind != 9 || thing.Hidden || !thing.ShowsPicture) continue;
            steps.SetBusy(true);
            foreach (TItem item in steps.Items)
            {
                steps.Attach(item);
                steps.Apply(item, thing);
            }
            steps.SetBusy(false);
            steps.Finish(thing.X + 1.5, thing.Y + 2.0);
        }
    }
}

/// <summary>What a thing that is blown away asks of the game.</summary>
public sealed class BlownThing
{
    public bool Disabled, Active, HasOwnerKind;
    public int OwnerKind;
    public double MotionX, MotionY, Power, X, Y;
    public int Stun;
    public bool Hit;
    public Action ShowHurt = () => { };
    public Action<string> RunEvent = _ => { };
}

/// <summary>A thing hit by a blast.</summary>
public static class BlowAway
{
    /// <summary>Not for the kingdoms or new world kinds, a thing that has the owner kind twenty-one or twenty-two while active, or one already moving: the power falls by half the strength rounded down and, if it changed on an active thing and is still above nothing, the stun counter is set to sixty; the thing is marked hit and shown hurt; its motion becomes the way from the given place to the middle of the thing (its place moved by 1.5 across and 2 down), straight down when that is nothing, one tile long, and the event "washitnpc" runs (original 0x55B700).</summary>
    public static void Run(BlownThing thing, double strength, double x, double y)
    {
        bool skip = thing.Active && thing.HasOwnerKind && thing.OwnerKind is 21 or 22;
        if (thing.Disabled || thing.MotionX != 0 || thing.MotionY != 0 || skip) return;
        double before = thing.Power;
        thing.Power = before - Coordinates.Floor(strength) / 2.0;
        if (thing.Power != before && thing.Active)
        {
            if (thing.Power > 0) thing.Stun = 60;
            thing.Hit = true;
            thing.ShowHurt();
        }
        thing.MotionX = thing.X + 1.5 - x;
        thing.MotionY = thing.Y + 2.0 - y;
        if (thing.MotionX == 0 && thing.MotionY == 0) (thing.MotionX, thing.MotionY) = (1, 0);
        double length = Math.Sqrt(thing.MotionX * thing.MotionX + thing.MotionY * thing.MotionY);
        if (length > 0)
        {
            thing.MotionX /= length;
            thing.MotionY /= length;
        }
        thing.RunEvent("washitnpc");
    }
}

/// <summary>What the items a player picks up change.</summary>
public sealed class ItemHolder
{
    public int Rupees, Arrows, Bombs;
    public readonly int[] Levels = new int[5];
    public int LastItem, Timer;
    public double Shown;
    public bool Active;
    public int Stun;
    public double Power;
}

/// <summary>Picking up an item.</summary>
public static class ItemEffects
{
    /// <summary>The item number (one of 0 to 23; the others do nothing) is remembered and the timer set to twenty; a heart (5) adds one to the power and, on an active player, sets the stun counter to sixty and clears the timer, otherwise shows the power; numbers 0 to 4 and 19 add to the rupees (one, five, thirty, a hundred) or the bombs or arrows (five); the rest raise one of the five level numbers to at least a value (original 0x55B3B8, whose level numbers are at offsets 0x22C, 0x230, 0x234, 0x238 and 0x23C).</summary>
    public static void Apply(ItemHolder holder, int item)
    {
        if (item is < 0 or > 23) return;
        holder.LastItem = item;
        holder.Timer = 20;
        switch (item)
        {
            case 0: holder.Rupees++; holder.Shown = holder.Rupees; break;
            case 1: holder.Rupees += 5; holder.LastItem = 0; holder.Shown = holder.Rupees; break;
            case 2: holder.Rupees += 30; holder.LastItem = 0; holder.Shown = holder.Rupees; break;
            case 3: holder.Bombs += 5; holder.Shown = holder.Bombs; break;
            case 4: holder.Arrows += 5; holder.Shown = holder.Arrows; break;
            case 5:
                holder.Power += 1.0;
                if (holder.Active)
                {
                    holder.Stun = 60;
                    holder.Timer = 0;
                }
                else holder.Shown = holder.Power;
                break;
            case 19: holder.Rupees += 100; holder.LastItem = 0; holder.Shown = holder.Rupees; break;
            case 6: AtLeast(holder, 0, 1); break;
            case 7: AtLeast(holder, 4, 1); break;
            case 8: AtLeast(holder, 1, 1); break;
            case 9: AtLeast(holder, 3, 1); break;
            case 10: AtLeast(holder, 2, 1); break;
            case 12: AtLeast(holder, 1, 2); break;
            case 13: AtLeast(holder, 2, 2); break;
            case 14: AtLeast(holder, 2, 4); break;
            case 15: AtLeast(holder, 3, 2); break;
            case 16: AtLeast(holder, 0, 2); break;
            case 17: AtLeast(holder, 3, 3); break;
            case 18: AtLeast(holder, 2, 3); break;
            case 20: AtLeast(holder, 4, 2); break;
            case 21: AtLeast(holder, 4, 3); break;
            case 22: AtLeast(holder, 4, 4); break;
            case 23: AtLeast(holder, 1, 3); break;
        }
    }

    private static void AtLeast(ItemHolder holder, int slot, int level) => holder.Levels[slot] = Math.Max(holder.Levels[slot], level);
}

/// <summary>What one step of an explosion asks of the game.</summary>
public sealed class ExplosionSteps<TThing>
{
    public bool HasPlayer, HasLevel, PlayerCanBeHurt, SameLayer, ConfigOne, ConfigTwo, KingdomsOrNewWorld, Connected, OwnerListed, Tampered;
    public double PlayerX, PlayerY, PlayerPower;
    public Func<double, double, bool> NpcExplodes = (_, _) => false;
    public Action<double, double> RunExploded = (_, _) => { };
    public Action<double, double, double> HurtPlayer = (_, _, _) => { };
    public Action<int> TellKill = _ => { };
    public IReadOnlyList<(TThing Thing, int Kind)> Things = Array.Empty<(TThing, int)>();
    public Action<TThing> Claim = _ => { };
    public Action<TThing, double, double, int, int> Push = (_, _, _, _, _) => { };
}

/// <summary>One step of an explosion.</summary>
public static class ExplosionStep
{
    private static readonly int[] Vector = { 0, 0, 1, 1, 2, 2, 2, 3, 3 };
    private static readonly (int X, int Y)[] Way = { (0, -1), (-1, 0), (0, 1), (1, 0) };

    /// <summary>The sprite of a piece with the time it has left.</summary>
    public static int Frame(int direction, int timer) => Frames[Math.Max(0, direction * 4 + 3 - timer / 3)];
    private static readonly int[] Frames = { 278, 279, 280, 281, 282, 283, 284, 285, 298, 302, 306, 310, 299, 303, 307, 311, 286, 287, 288, 289, 290, 291, 292, 293, 294, 295, 296, 297, 300, 304, 308, 312, 301, 305, 309, 313 };

    /// <summary>The place is the explosion's plus one tile each way. A thing found there that has the flag 0x2000 runs "exploded"; an explosion on the player's layer, with both configuration numbers one and a player that can be hurt who stands within one tile of it (the player's place moved by 1.5 across and 2 down) hurts the player by a half (a whole for kind three) pushed the way of the direction, unless the owner is listed and the player's level is tampered with; when that leaves the power at nothing or less and the owner is listed the server is told. The timer then falls and below zero the step ends (true); otherwise, except in the kingdoms or new world kinds, the frame is taken from the table row of the direction, by three less a third of what is left of the timer, and every thing of the level that is not a kind eight or nine (while the strength is above one) is claimed and pushed (original 0x5761C0). Returns whether the explosion is over.</summary>
    public static bool Run<TThing>(ExplosionSteps<TThing> steps, double x, double y, ref int timer, ref int frame, int direction, int kind, int owner)
    {
        if (!steps.HasPlayer || !steps.HasLevel) return false;
        double centreX = x + 1.0, centreY = y + 1.0;
        if (steps.NpcExplodes(centreX, centreY)) steps.RunExploded(centreX, centreY);
        int vector = Vector[direction];
        if (steps.SameLayer && steps.ConfigOne && steps.ConfigTwo && steps.PlayerCanBeHurt && Math.Abs(centreX - (steps.PlayerX + 1.5)) < 1.0 && Math.Abs(centreY - (steps.PlayerY + 2.0)) < 1.0)
        {
            bool listed = steps.Connected && owner != 0 && steps.OwnerListed;
            if (!(steps.Tampered && listed))
            {
                steps.HurtPlayer(kind == 3 ? 1.0 : 0.5, Way[vector].X, Way[vector].Y);
                if (steps.PlayerPower <= 0 && listed) steps.TellKill(owner);
            }
        }
        if (--timer < 0) return true;
        if (steps.KingdomsOrNewWorld) return false;
        frame = Frame(direction, timer);
        int strength = kind > 1 ? kind - 1 : kind;
        foreach ((TThing thing, int thingKind) in steps.Things)
        {
            if (thingKind is 8 or 9 && strength <= 1) continue;
            steps.Claim(thing);
            steps.Push(thing, centreX, centreY, vector, strength << 2);
        }
        return false;
    }
}

/// <summary>What one step of the player's state asks of the game.</summary>
public sealed class PlayerStateSteps<TThing>
{
    public bool KingdomsOrNewWorld;
    public int State, Timer, Cooldown;
    public double X, Y;
    public Action SpreadEffects = () => { };
    public Action FollowUpWalk = () => { };
    public Action FinishState3 = () => { };
    public Action<bool> SetCarrying = _ => { };
    public Action<int> SetState = _ => { };
    public Action FrontBreak = () => { };
    public IReadOnlyList<TThing> Things = Array.Empty<TThing>();
    public Action<TThing> StrikeThing = _ => { };
    public Action<double, double> StrikeSpot = (_, _) => { };
    public Action StateEleven = () => { };
    public Action StateTwelve = () => { };
}

/// <summary>The per-step handling of the player's state.</summary>
public static class PlayerStateStep
{
    /// <summary>Unless the kingdoms or new world flag is set: the effects around the player are spread; then by the state: two runs its follow-up, three its finish; four counts the timer down and, at nothing, sets the carrying flag and state zero; five wraps the timer into two to nineteen; six ends at a timer of five and thirteen (after breaking what is in front) at thirteen; both, while the timer is one to three, strike every thing of the level as the owner and, at one, the spot 1.5 across and 2 down; the timer then rises; eight counts down to below zero and ends in state zero; eleven and twelve are the throw and carry steps (left to callbacks); finally a cooldown above nothing falls (original 0x53D300).</summary>
    public static void Run<TThing>(PlayerStateSteps<TThing> steps)
    {
        if (steps.KingdomsOrNewWorld) return;
        steps.SpreadEffects();
        switch (steps.State)
        {
            case 2: steps.FollowUpWalk(); break;
            case 3: steps.FinishState3(); break;
            case 4:
                steps.Timer--;
                if (steps.Timer <= 0)
                {
                    steps.SetCarrying(true);
                    steps.SetState(0);
                }
                break;
            case 5:
                if (steps.Timer > 1) steps.Timer = (steps.Timer - 1) % 0x12 + 2;
                break;
            case 6:
            case 13:
                if (steps.State == 6)
                {
                    if (steps.Timer >= 5) steps.SetState(0);
                }
                else
                {
                    steps.FrontBreak();
                    if (steps.Timer >= 0xd) steps.SetState(0);
                }
                if (steps.Timer is >= 1 and <= 3) foreach (TThing thing in steps.Things) steps.StrikeThing(thing);
                if (steps.Timer == 1) steps.StrikeSpot(steps.X + 1.5, steps.Y + 2.0);
                steps.Timer++;
                break;
            case 8:
                if (steps.Timer >= 0) steps.Timer--;
                if (steps.Timer < 0) steps.SetState(0);
                break;
            case 11: steps.StateEleven(); break;
            case 12: steps.StateTwelve(); break;
        }
        if (steps.Cooldown >= 0) steps.Cooldown--;
    }
}

/// <summary>A thing of the game's list as a sword swing sees it.</summary>
public sealed class SwordTarget
{
    public bool Free = true, Active = true, Hit, Immune;
    public double X, Y, Power, MotionX, MotionY;
    public int Stun;
    public Action<double, double> Effect = (_, _) => { };
    public Action<string> RunEvent = _ => { };
}

/// <summary>A swing at the things in front of the player.</summary>
public static class SwordCone
{
    /// <summary>Not in the kingdoms or new world kinds, for a swing kind from nine to thirteen toward a direction, from a place and with the damage: each free, active thing that is not at the origin place itself, has power above nothing, is not already marked hit and not immune, and lies in the cone in front (see FacingReach: within four tiles ahead and two across) loses the damage from its power (not below nothing); when the power changed and the thing is active, a thing still above nothing gets a stun counter of sixty, the swinger's hit mark is raised and the effect and the sound run at the thing's middle, and the event "washitnpc" runs; the thing is then pushed away along the line from the place, one tile long (original 0x53DFC8). Returns whether the swinger's hit mark was raised.</summary>
    public static bool Run(bool kingdomsOrNewWorld, int kind, int direction, double x, double y, double damage, IEnumerable<SwordTarget> things)
    {
        if (kingdomsOrNewWorld || kind is < 9 or > 13) return false;
        bool raised = false;
        foreach (SwordTarget thing in things)
        {
            if (!thing.Free || !thing.Active || thing.X == x && thing.Y == y || thing.Power <= 0 || thing.Hit || thing.Immune) continue;
            if (FacingReach.Test(false, 0, kind, direction, thing.X, thing.Y, x, y) is not { } push) continue;
            double before = thing.Power;
            thing.Power = Math.Max(0, before - damage);
            if (thing.Power != before && thing.Active)
            {
                if (thing.Power > 0) thing.Stun = 60;
                raised = true;
                thing.Effect(thing.X + 1.5, thing.Y + 2.0);
                thing.RunEvent("washitnpc");
            }
            (thing.MotionX, thing.MotionY) = push;
            double length = Math.Sqrt(thing.MotionX * thing.MotionX + thing.MotionY * thing.MotionY);
            if (length > 0)
            {
                thing.MotionX /= length;
                thing.MotionY /= length;
            }
        }
        return raised;
    }
}

/// <summary>A sound a frame plays at a tick.</summary>
public sealed class FrameSound
{
    public int Tick;
    public string Name = "";
    public double OffsetX, OffsetY;
}

/// <summary>One frame of an animation as the player of animations sees it.</summary>
public sealed class FramePlay
{
    public int Wait;
    public List<FrameSound> Sounds = new();
}

/// <summary>Where an animation is.</summary>
public sealed class AnimationState
{
    public int Frame, Tick;
}

/// <summary>Stepping an animation on a thing.</summary>
public static class AnimationStep
{
    /// <summary>For an animation that is not continuous: the frame is kept in range, the tick rises, every sound of the frame due at that tick is played (a name written "PARAM" and a number, or "ATTR" and a number, is replaced by the thing's parameter or attribute of that number, and unless it names a file nothing plays when not online) at the thing's place plus the sound's offset, and when the tick reaches the frame's wait the next frame starts; past the last frame it goes back to the first when the animation loops, goes on to its set-back animation when it has one, or else stays on the last frame (original 0x57086C, without its continuous mode).</summary>
    public static void Run(AnimationState state, IReadOnlyList<FramePlay> frames, bool loops, string setBack, double x, double y, Func<int, string?> parameter, Func<int, string?> attribute, Func<string, string> fileName, bool online, Action<string, double, double> play, Action<string> goTo)
    {
        if (state.Frame < 0) state.Frame = 0;
        if (frames.Count <= state.Frame) state.Frame = frames.Count - 1;
        if (state.Frame < 0) return;
        FramePlay frame = frames[state.Frame];
        state.Tick++;
        foreach (FrameSound sound in frame.Sounds)
        {
            if (state.Tick != sound.Tick) continue;
            string name = sound.Name;
            if (name.StartsWith("PARAM", StringComparison.Ordinal) && int.TryParse(name[5..], out int p) && parameter(p - 1) is { } given) name = given;
            else if (name.StartsWith("ATTR", StringComparison.Ordinal) && int.TryParse(name[4..], out int a) && attribute(a - 1) is { } attr) name = attr;
            string file = fileName(name);
            if (file.Length > 0 || online) play(file.Length > 0 ? file : name, x + sound.OffsetX, y + sound.OffsetY);
        }
        if (state.Tick < frame.Wait) return;
        state.Frame++;
        state.Tick = 0;
        if (state.Frame < frames.Count) return;
        if (loops) state.Frame = 0;
        else if (setBack.Length > 0) goTo(setBack);
        else state.Frame = frames.Count - 1;
    }
}

/// <summary>What one step over the key flags asks of the player and the game.</summary>
public sealed class KeyStepContext
{
    public const int Keys = 11;
    public bool Held, KingdomsOrNewWorld, Connected, TamperFlag, Resting, MovesByDefault, ConnectedBlocked, ThingIsKindNineteen, HasThing;
    public bool[] Down = new bool[Keys];
    public int[] RepeatCounts = new int[Keys];
    public int StateTwo, State, Status278, Counter260, Counter130, HeldCount;
    public Action TakeInputs = () => { };
    public Action<bool> MarkAny = _ => { };
    public Action MarkTampered = () => { };
    public Action<int> SetAnimation = _ => { };
    public Action StopWalking = () => { };
    public Action ClearStep = () => { };
    public Action FootingStep = () => { };
    public Action<int> SetState = _ => { };
    public Action<int> KeyHandler = _ => { };
    public Action LevelEdgeStep = () => { };
    public Action SetCounter130 = () => { };
    public Action ClearText = () => { };
}

/// <summary>The per-step handling of the key flags.</summary>
public static class KeyStep
{
    private const int StandAnimation = 27, IdleAnimation = 16;

    /// <summary>Unless inputs are held back: the flags are copied, whether any is down noted, the inputs taken and a connected player in the tamper state marked. For a player moving by default (and not resting, in a state other than two, outside the two special kinds) a held-to-plain animation is set while a thing of kind nineteen is held, and releasing a direction key stops walking and runs the footing step while releasing the action key in state five clears the state. Each direction key then runs its handler when it is new (in the swing state) or at its repeat count of ten or none, with the level-edge step when the state allows, and the stance counters are tidied; with no direction key and nothing special the idle animation or the held-step handler runs; and the keys from four (seven when not resting) to ten that have just gone down run their handlers (original 0x5348B8).</summary>
    public static void Run(KeyStepContext c)
    {
        if (c.Held) return;
        bool[] before = (bool[])c.Down.Clone();
        c.MarkAny(Array.Exists(before, down => down));
        c.TakeInputs();
        if (c.Connected && c.TamperFlag) c.MarkTampered();
        bool movement = c.MovesByDefault && c.Resting;
        if (!c.KingdomsOrNewWorld && c.StateTwo != 2 && movement)
        {
            if (!(c.StateTwo == 1 && c.Counter260 == 1) && c.HasThing && c.ThingIsKindNineteen) c.SetAnimation(StandAnimation);
            for (int key = 0; key < KeyStepContext.Keys; key++)
            {
                if (!before[key] || c.Down[key]) continue;
                if (key <= 3)
                {
                    c.StopWalking();
                    c.ClearStep();
                    c.FootingStep();
                }
                if (key == 6 && c.State == 5)
                {
                    c.SetState(0);
                    c.StopWalking();
                }
            }
        }
        bool swing = c.StateTwo == 1 && c.Counter260 == 2;
        bool open = !movement;
        bool allowed = c.StateTwo == 1 && (c.Status278 & 2) > 0;
        for (int key = 0; key < 4; key++)
        {
            if (!c.Down[key]) continue;
            if (swing ? before[key] : c.RepeatCounts[key] != 10 && c.RepeatCounts[key] != 0) continue;
            if (c.KingdomsOrNewWorld)
            {
                if (allowed || c.StateTwo == 2 || c.Connected && c.ConnectedBlocked) c.KeyHandler(key);
                if (!allowed) c.LevelEdgeStep();
            }
            else
            {
                if (allowed || c.StateTwo == 2 || !open) c.KeyHandler(key);
                if (!allowed && !open) c.LevelEdgeStep();
            }
            if (c.Counter130 == 0x3d) c.SetCounter130();
            c.ClearText();
        }
        if (!c.KingdomsOrNewWorld)
        {
            bool still = !c.Down[0] && !c.Down[1] && !c.Down[2] && !c.Down[3];
            bool holding = c.StateTwo == 1 && c.Counter260 == 3;
            if (c.StateTwo != 2 && !open && still && !holding)
            {
                if (c.HeldCount > 0) c.KeyHandler(-1);
                else if (c.HeldCount == 0 && c.State != 6) c.SetAnimation(IdleAnimation);
            }
        }
        int first = !c.KingdomsOrNewWorld && !c.Resting ? 7 : 4;
        for (int key = first; key < KeyStepContext.Keys; key++)
            if (c.Down[key] && !before[key]) c.KeyHandler(key);
    }
}

/// <summary>What using up an item asks of the player.</summary>
public sealed class ItemUseContext
{
    public bool KingdomsOrNewWorld;
    public int Rupees, Bombs, Arrows, GlovePower, SwordPowerHeld, ShieldPowerHeld;
    public double Health;
    public bool MovesByDefault, SpinAttack;
    public string? HeldShield, HeldSword;
    public Action<int> TakeRupees = _ => { }, TakeBombs = _ => { }, TakeArrows = _ => { }, SetGlove = _ => { };
    public Action<double> AddHealth = _ => { };
    public Action<int, string> WearShield = (_, _) => { }, WearSword = (_, _) => { };
    public Action UseUpHeld = () => { };
    public Action<bool> SetSpin = _ => { };
}

/// <summary>Using up the item of a number: true when it was taken.</summary>
public static class ItemUse
{
    private static bool Starts(string? name, string prefix) => name is not null && name.StartsWith(prefix, StringComparison.Ordinal);

    /// <summary>Not in the kingdoms or new world kinds and only for items zero to twenty-four: zero, one and two take one, five and thirty rupees (only when held that many) and nineteen a hundred; three takes five bombs and four five arrows; five a heart when health is not below nothing (a heart is taken); six and sixteen use the glove (power two or three) back to one or two; nine and ten wear a held shield or sword that is not the plain one or of a lower number than worn (named "shield" or "sword" followed by the power and a dot), twelve and thirteen..eighteen the numbered shields and swords by their names (sword two, four and three, shield two and three); twenty-four uses the spin attack. The rest take nothing (original 0x5371E0).</summary>
    public static bool Run(ItemUseContext c, int item)
    {
        if (c.KingdomsOrNewWorld || item is < 0 or > 24) return false;
        switch (item)
        {
            case 0: if (c.Rupees < 1) return false; c.TakeRupees(1); return true;
            case 1: if (c.Rupees < 5) return false; c.TakeRupees(5); return true;
            case 2: if (c.Rupees < 30) return false; c.TakeRupees(30); return true;
            case 19: if (c.Rupees < 100) return false; c.TakeRupees(100); return true;
            case 3: if (c.Bombs < 5) return false; c.TakeBombs(5); return true;
            case 4: if (c.Arrows < 5) return false; c.TakeArrows(5); return true;
            case 5: if (c.Health < 0) return false; c.AddHealth(-1.0); return true;
            case 6: if (c.GlovePower != 2) return false; c.SetGlove(1); return true;
            case 16: if (c.GlovePower != 3) return false; c.SetGlove(2); return true;
            case 9:
                if (c.HeldShield is null) return false;
                if (!Starts(c.HeldShield, "shield1.") && c.ShieldPowerHeld <= 3 && !Starts(c.HeldShield, "shield" + c.ShieldPowerHeld + ".")) return false;
                c.WearShield(c.ShieldPowerHeld, c.HeldShield);
                c.UseUpHeld();
                return true;
            case 10:
                if (c.HeldSword is null) return false;
                if (!Starts(c.HeldSword, "sword1.") && c.SwordPowerHeld >= 0 && c.SwordPowerHeld <= 4 && !Starts(c.HeldSword, "sword" + c.SwordPowerHeld + ".")) return false;
                c.WearSword(c.SwordPowerHeld, c.HeldSword);
                c.UseUpHeld();
                return true;
            case 13: return Wear(c, c.HeldSword, 2, "sword2.", false);
            case 14: return Wear(c, c.HeldSword, 4, "sword4.", false);
            case 18: return Wear(c, c.HeldSword, 3, "sword3.", false);
            case 15: return Wear(c, c.HeldShield, 2, "shield2.", true);
            case 17: return Wear(c, c.HeldShield, 3, "shield3.", true);
            case 24: if (!c.SpinAttack) return false; c.SetSpin(false); return true;
            default: return false;
        }
    }

    private static bool Wear(ItemUseContext c, string? held, int power, string prefix, bool shield)
    {
        if ((shield ? c.ShieldPowerHeld : c.SwordPowerHeld) != power || !Starts(held, prefix)) return false;
        if (shield) c.WearShield(power, held!);
        else c.WearSword(power, held!);
        c.UseUpHeld();
        return true;
    }
}
