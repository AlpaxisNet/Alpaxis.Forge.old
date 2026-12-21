using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text;
using System;
using Alpaxis.Forge.Engine.Crypto;
using Alpaxis.Forge.Engine.Script;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>The board steps of a scripted level change.</summary>
public interface IWarpBoard
{
    void Enter(string level, bool flag, bool inverse);
    void Resume();
    int State { set; }
    int Pending { get; set; }
    void Refresh();
}

/// <summary>Changing level from a script.</summary>
public static class ArrayWarp
{
    /// <summary>Enters the level, resumes in state 3, clears a negative pending value and refreshes (original 0x4EB2E8).</summary>
    public static void Run(string level, bool flag, IWarpBoard board)
    {
        board.Enter(level, flag, !flag);
        board.Resume();
        board.State = 3;
        if (board.Pending < 0) board.Pending = 0;
        board.Refresh();
    }
}

/// <summary>Finding what a picture name that begins with ATTR points at.</summary>
public static class AttributeLookup
{
    /// <summary>For a name beginning "ATTR" and then a number, the target of that numbered entry (counted from one) of the list, when the entry exists, is of kind two and its target does not carry this thing's own key; otherwise nothing. A number that does not read stops the search (original 0x5724AC; the caller first climbs to the root owner whose list it passes).</summary>
    public static T? Target<TEntry, T>(string? name, IReadOnlyList<TEntry?> entries, Func<TEntry, int> kind, Func<TEntry, T> target, Func<T, int> key, int ownKey) where TEntry : class where T : class
    {
        if (name is null || !name.StartsWith("ATTR", StringComparison.Ordinal)) return null;
        if (!int.TryParse(name[4..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) return null;
        int at = number - 1;
        if (at < 0 || at >= entries.Count || entries[at] is not { } entry || kind(entry) != 2) return null;
        T found = target(entry);
        return key(found) == ownKey ? null : found;
    }
}

/// <summary>What a picture attribute of a player holds (read by 0x56F4E0).</summary>
public enum AttributeKind { None, Number, Image, Animation, Other }

/// <summary>The value of one of a player's five picture attributes.</summary>
public readonly record struct AttributeValue(AttributeKind Kind, int Number, string Image, string Animation, string Parameters)
{
    /// <summary>A number reads as a number; a name ending .gif, .png or .mng is an image; where animations are allowed a name with ".gani" in it followed by nothing or by a comma and parameters is an animation and its parameters; anything else is something the game does not use.</summary>
    public static AttributeValue Parse(string text, bool noAnimation = false)
    {
        if (text.Length == 0) return new(AttributeKind.None, 0, "", "", "");
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) return new(AttributeKind.Number, number, "", "", "");
        string extension = Path.GetExtension(text).ToLowerInvariant();
        if (extension is ".gif" or ".png" or ".mng") return new(AttributeKind.Image, 0, text, "", "");
        if (noAnimation) return new(AttributeKind.Other, 0, "", "", "");
        int at = text.IndexOf(".gani", StringComparison.Ordinal) + 1;
        if (at <= 0) return new(AttributeKind.Other, 0, "", "", "");
        string rest = text[(at + 4)..].Trim();
        if (rest.Length > 0 && rest[0] != ',') return new(AttributeKind.Other, 0, "", "", "");
        return new(AttributeKind.Animation, 0, "", text[..(at - 1)], rest.Length > 0 ? rest[1..].Trim() : "");
    }
}

/// <summary>An entry of the events an owner listens to: the group it belongs to, a number, and the names of its events.</summary>
public sealed class EventEntry
{
    public string Group { get; init; } = "";
    public int Number { get; init; }
    public List<string> Names { get; } = new();
}

/// <summary>Registering an event of a script owner.</summary>
public static class EventRegistry
{
    /// <summary>The event "created" is never registered. Otherwise the entry of the same group and number takes the name when it lacks it, and when it already holds "timeout" the name is taken only while the owner has no timeout set; with no such entry a new one is made with the name (original 0x55AB18).</summary>
    public static void Add(List<EventEntry> entries, string name, string group, int number, bool ownerHasTimeout)
    {
        if (name == "created") return;
        foreach (EventEntry entry in entries)
        {
            if (entry.Group != group || entry.Number != number) continue;
            if (entry.Names.Contains("timeout") && ownerHasTimeout) continue;
            if (!entry.Names.Contains(name)) entry.Names.Add(name);
            return;
        }
        EventEntry made = new() { Group = group, Number = number };
        made.Names.Add(name);
        entries.Add(made);
    }
}

/// <summary>Small calls that run only when their condition holds.</summary>
public static class GuardedCalls
{
    /// <summary>When the cell has a map, prepares it and then applies the value to it (original 0x52F5F8).</summary>
    public static void ApplyToMap<T>(T? map, int value, Action<T> prepare, Action<T, int> apply) where T : class
    {
        if (map is null) return;
        prepare(map);
        apply(map, value);
    }

    /// <summary>Refreshes the screen when the flag is set or the display mode is two (original 0x55FE3C).</summary>
    public static void RefreshWhen(bool flag, int mode, Action refresh)
    {
        if (flag || mode == 2) refresh();
    }

    /// <summary>Passes the two values on only when a connection is open (original 0x54EED4).</summary>
    public static void ForwardWhenConnected<TA, TB>(bool connected, TA a, TB b, Action<TA, TB> forward)
    {
        if (connected) forward(a, b);
    }

    /// <summary>Drops the owned object unless the cell borrows it, then clears the cell and resets the other index; returns minus one for the index (original 0x558310).</summary>
    public static int Release<T>(ref T? owned, bool borrowed, Action clear, Action resetOther) where T : class
    {
        if (!borrowed && owned is not null) owned = null;
        clear();
        resetOther();
        return -1;
    }

    /// <summary>Runs the action on every item of the list in order (original 0x57EDA4).</summary>
    public static void ForEach<T>(System.Collections.Generic.IEnumerable<T> items, Action<T> action)
    {
        foreach (T item in items) action(item);
    }

    /// <summary>Runs the action on the attached object when the kind is four and one is attached (original 0x562C48).</summary>
    public static void WhenKindFour<T>(int kind, T? attached, Action<T> action) where T : class
    {
        if (kind == 4 && attached is not null) action(attached);
    }

    /// <summary>Picks the value of a thing: nothing for no thing; the stored value for a thing of kind four unless it is locked, else nothing; any other kind asks the fallback (original 0x56929C).</summary>
    public static int Pick(bool hasThing, int kind, bool locked, int stored, Func<int> fallback) => !hasThing ? 0 : kind == 4 ? (locked ? 0 : stored) : fallback();

    /// <summary>When a value is given and the cell is not locked, resets the cell and then applies the value (original 0x568E44).</summary>
    public static void ResetThenApply<T>(T? value, bool locked, Action reset, Action<T> apply) where T : class
    {
        if (value is null || locked) return;
        reset();
        apply(value);
    }

    /// <summary>When the state is one, sets the first flag off, notifies the game when it is present and flagged, then starts the wading check (original 0x534CAC).</summary>
    public static void LeaveState(int state, Action clearFlag, bool gamePresent, bool gameFlagged, Action notify, Action wading)
    {
        if (state != 1) return;
        clearFlag();
        if (gamePresent && gameFlagged) notify();
        wading();
    }

    /// <summary>Runs the inherited step and then the action on every child (original 0x565B58).</summary>
    public static void BaseThenChildren<T>(Action inherited, IEnumerable<T> children, Action<T> action)
    {
        inherited();
        foreach (T child in children) action(child);
    }

    /// <summary>When neither block holds, prepares and then takes the index if a list exists and the index lies within it; returns the index kept (original 0x56FC00).</summary>
    public static int SelectWithin(bool blockedFirst, bool blockedSecond, Action prepare, int? count, int index, int current)
    {
        if (blockedFirst || blockedSecond) return current;
        prepare();
        return count is { } size && index >= 0 && index < size ? index : current;
    }

    /// <summary>Runs the inherited step, then the action on every child of every item that has any (original 0x52A760 and 0x533C00).</summary>
    public static void BaseThenNested<T, TChild>(Action inherited, IEnumerable<T> items, Func<T, IEnumerable<TChild>?> childrenOf, Action<TChild> action)
    {
        inherited();
        foreach (T item in items)
            if (childrenOf(item) is { } children)
                foreach (TChild child in children) action(child);
    }

    /// <summary>Runs the inherited step, then the action on the attached object when there is one (original 0x55FAB8).</summary>
    public static void BaseThenAttached<T>(Action inherited, T? attached, Action<T> action) where T : class
    {
        inherited();
        if (attached is not null) action(attached);
    }

    /// <summary>When the thing has a source, finds its name and hands the name and the kept value on (original 0x570814).</summary>
    public static void NameWhenSourced<TValue>(bool sourced, Func<string> name, TValue kept, Action<string, TValue> hand)
    {
        if (sourced) hand(name(), kept);
    }

    /// <summary>When the owner exists and its flag differs from the one now computed, refreshes, then unless the flag is set and the global is off, applies the name (original 0x558450).</summary>
    public static void SyncFlag(bool flag, bool? ownerFlag, bool global, Action refresh, Func<string> name, Action<string> apply)
    {
        if (ownerFlag is not { } owner || owner == flag) return;
        refresh();
        if (flag && !global) return;
        apply(name());
    }

    /// <summary>Walks the list from the end and removes and frees every entry whose key begins with the name, or every entry when the name is empty, then runs the two refresh steps (original 0x52D89C).</summary>
    public static void RemoveMatching<T>(IList<T> list, string name, Func<T, string> key, Action<T> free, Action first, Action second)
    {
        for (int at = list.Count - 1; at >= 0; at--)
        {
            T entry = list[at];
            if (name.Length > 0 && !key(entry).StartsWith(name, StringComparison.Ordinal)) continue;
            list.RemoveAt(at);
            free(entry);
        }
        first();
        second();
    }

    /// <summary>Unless either block holds, finds what the thing belongs to and, when found, makes it point back at the thing (original 0x54D2BC).</summary>
    public static void PointBack<T, TOwner>(bool blockedFirst, bool blockedSecond, T? thing, Func<T, TOwner?> find, Action<TOwner, T> set) where T : class where TOwner : class
    {
        if (blockedFirst || blockedSecond || thing is null) return;
        if (find(thing) is { } owner) set(owner, thing);
    }

    /// <summary>Lists the thing unless it is of the one kind kept out of the list, runs the inherited step, then the action on each child (original 0x565AFC).</summary>
    public static void ListThenChildren<TChild>(bool keptOut, Action list, Action inherited, IEnumerable<TChild> children, Action<TChild> action)
    {
        if (!keptOut) list();
        inherited();
        foreach (TChild child in children) action(child);
    }

    /// <summary>Syncs the flag with the owner's as the earlier sync does, then marks the game when the display mode is two (original 0x5637EC).</summary>
    public static void SyncFlagThenMark(bool flag, bool ownerFlag, bool global, Action refresh, Func<string> name, Action<string> apply, int mode, Action mark)
    {
        SyncFlag(flag, ownerFlag, global, refresh, name, apply);
        if (mode == 2) mark();
    }

    /// <summary>Adds the thing to the first list, to the second when it is flagged, then to the third or the fourth by the choice, and runs the listing step of its base (original 0x55FA68).</summary>
    public static void AddToLists<T>(T thing, bool flagged, bool choice, ICollection<T> first, ICollection<T> second, ICollection<T> third, ICollection<T> fourth, Action inherited)
    {
        first.Add(thing);
        if (flagged) second.Add(thing);
        (choice ? third : fourth).Add(thing);
        inherited();
    }

    /// <summary>When something is held, marks it, gives it the text and then refreshes (original 0x5423C8).</summary>
    public static void MarkAndSet<T>(T? held, string text, Action<T> mark, Action<T, string> set, Action refresh) where T : class
    {
        if (held is null) return;
        mark(held);
        set(held, text);
        refresh();
    }

    /// <summary>When the thing is active: with no picture and a flag set, finds its name and applies it, otherwise resets it (original 0x5584E4).</summary>
    public static void ApplyNameOrReset(bool active, bool hasPicture, bool flag, Func<string> name, Action<string> apply, Action reset)
    {
        if (!active) return;
        if (!hasPicture && flag) apply(name());
        else reset();
    }

    /// <summary>The entry of a list a value points at: when something is given its value rounded down and kept inside the list, else the selected place when there is one; nothing when out of range (original 0x55E5B0).</summary>
    public static T? Chosen<T>(bool given, double value, int selected, IReadOnlyList<T> list) where T : class
    {
        int at = given ? Coordinates.Floor(value) : selected;
        return at >= 0 && at < list.Count ? list[at] : null;
    }

    /// <summary>Takes the thing out of its owner's list and out of the second list some owners keep, forgets the owner and the link, and when the thing is of the one kind runs its leaving step (original 0x566844).</summary>
    public static void Detach<T>(T thing, T? owner, ICollection<T> ownerList, ICollection<T>? secondList, bool ofKind, Action leave) where T : class
    {
        if (owner is not null)
        {
            ownerList.Remove(thing);
            secondList?.Remove(thing);
        }
        if (ofKind) leave();
    }

    /// <summary>With a text given: runs the first step, and unless the thing is of either of the two kinds gives the text to each child in turn while the sizes added so far stay under sixteen thousand and three hundred and eighty four (a child of kind four counts 0x2000, any other its width times its height); a child that would not fit is skipped and later ones may still fit (original 0x565A44).</summary>
    public static void ShareText<T>(string? text, Action first, bool skipChildren, IEnumerable<T> children, Func<T, int> size, Action<T, string> give)
    {
        if (text is null) return;
        first();
        if (skipChildren) return;
        int total = 0;
        foreach (T child in children)
        {
            int each = size(child);
            if (total + each >= 0x4000) continue;
            total += each;
            give(child, text);
        }
    }

    /// <summary>Of the pictures held by a thing, then by each entry of its first list, then (when its owner allows) by each entry of its second list, adds every one that exists and is active (original 0x572818).</summary>
    public static void AddActive<T>(T? own, IEnumerable<T?> first, bool secondAllowed, IEnumerable<T?> second, Func<T, bool> active, Action<T> add) where T : class
    {
        void Each(T? picture)
        {
            if (picture is not null && active(picture)) add(picture);
        }
        Each(own);
        foreach (T? picture in first) Each(picture);
        if (!secondAllowed) return;
        foreach (T? picture in second) Each(picture);
    }

    /// <summary>When a level object exists: adds every one of the first list unless a client is connected, an object is set and it is another one than this; then adds every picture of the second list that exists and is active (original 0x57E164).</summary>
    public static void AddAll<T>(bool levelExists, bool addFirst, IEnumerable<T> first, IEnumerable<T?> second, Func<T, bool> active, Action<T> add) where T : class
    {
        if (!levelExists) return;
        if (addFirst)
            foreach (T item in first) add(item);
        foreach (T? picture in second)
            if (picture is not null && active(picture)) add(picture);
    }

    /// <summary>With a picture holder present: a name given sets the holder's flag from the owner and the holder's name, and no name clears the holder and its text; either way the owner's own step then runs (original 0x558558).</summary>
    public static void SetPictureName<T>(T? holder, string name, Func<bool> flag, Action<T, bool> setFlag, Action<T, string> setName, Action<T> clear, Action after) where T : class
    {
        if (holder is not null)
        {
            if (name.Length > 0)
            {
                setFlag(holder, flag());
                setName(holder, name);
            }
            else clear(holder);
        }
        after();
    }

    /// <summary>Attaches the thing when its level exists, then, when it has no picture and its flag is set, applies the name it works out (original 0x541D3C).</summary>
    public static void AttachThenName(bool levelExists, Action attach, bool hasPicture, bool flag, Func<string> name, Action<string> apply)
    {
        if (levelExists) attach();
        if (!hasPicture && flag) apply(name());
    }

    /// <summary>Runs the inherited step, makes the drawing surface, keeps it, sizes it as the first count times sixteen by the second count times sixteen, and runs the closing step (original 0x52967C).</summary>
    public static void MakeSurface<T>(int first, int second, Action inherited, Func<T> create, Action<T> keep, Action<T, int, int> size, Action closing)
    {
        inherited();
        T surface = create();
        keep(surface);
        size(surface, first << 4, second << 4);
        closing();
    }

    /// <summary>Runs the given steps one after the other; the original's routine at 0x57F3FC does so for nine fixed steps of an object's setup, 0x529200 for two.</summary>
    public static void RunInOrder(params Action[] steps)
    {
        foreach (Action step in steps) step();
    }

    /// <summary>Unless the editor is open, makes a record of the owner, fills its four values and its kind of sixty eight with nothing in its two links, adds it to the owner's list and gives its place there; in the editor minus one (original 0x57FD68).</summary>
    public static int AddRecord<T>(bool editing, Func<T> create, int first, int second, int third, int fourth, Action<T, int, int, int, int> fill, Func<T, int> addToList)
    {
        if (editing) return -1;
        T record = create();
        fill(record, first, second, third, fourth);
        return addToList(record);
    }

    /// <summary>Unless the text starts with an at sign: keeps the flag the owner works out, makes the picture holder when there is none, and with a text gives the holder the flag and the name, without one clears the holder and its text (original 0x562510).</summary>
    public static void SetHolderName<T>(string text, Func<bool> flag, Action<bool> keep, Func<T> holder, Action<T, bool> setFlag, Action<T, string> setName, Action<T> clear) where T : class
    {
        if (text.StartsWith('@')) return;
        bool value = flag();
        keep(value);
        T held = holder();
        if (text.Length > 0)
        {
            setFlag(held, value);
            setName(held, text);
        }
        else clear(held);
    }

    /// <summary>Unless the editor is open and only when the first flag is set, runs the action on every thing of the list that is not carried, exists, is shown and is not hidden (original 0x53DF0C).</summary>
    public static void ForEachShown<T>(bool editing, bool enabled, IEnumerable<T> things, Func<T, bool> carried, Func<T, bool> shown, Func<T, bool> hidden, Action<T> action)
    {
        if (editing || !enabled) return;
        foreach (T thing in things)
            if (!carried(thing) && shown(thing) && !hidden(thing)) action(thing);
    }

    /// <summary>The height a thing stands at: its owner's when it has one; the value it keeps when both its flags are set; otherwise the ground height at its world spot, the larger of that and the kept value when the first flag is set and of that and nothing if not (original 0x574CA4; the larger is the library's maximum at 0x423010).</summary>
    public static double StandingHeight(double? ownerHeight, bool keepsOwn, bool fixedValue, double kept, Func<double> ground)
    {
        if (ownerHeight is { } own) return own;
        if (keepsOwn && fixedValue) return kept;
        double height = ground();
        return Math.Max(keepsOwn ? kept : 0, height);
    }

    /// <summary>When running, counts one down and sets the done flag when it reaches nothing; returns whether it is done (original 0x58503C).</summary>
    public static bool CountDown(bool running, ref int count, ref bool done)
    {
        if (!running) return done;
        count--;
        if (count <= 0) done = true;
        return done;
    }
}

/// <summary>A yes or no kept twice, each copy disguised with noise in its low bits, so that tampering shows.</summary>
public sealed class GuardedFlag
{
    private readonly Func<int, int> random;
    private readonly Action tampered;
    private readonly int shift;
    private byte first = 0xFF, second = 0xFF;

    public GuardedFlag(Func<int, int> random, Action tampered, int shift = 2) => (this.random, this.tampered, this.shift) = (random, tampered, shift);

    /// <summary>Reading compares the two copies and reports a mismatch (original 0x545E40, 0x545E84, 0x545ECC, 0x545F10; four bits of noise at 0x57DD44, 0x57DD88).</summary>
    public bool Value
    {
        get
        {
            int one = (byte)~first >> shift, two = (byte)~second >> shift;
            bool value = one == 1;
            if (two != (value ? 1 : 0)) tampered();
            return value;
        }
        set
        {
            int bits = (value ? 1 : 0) << shift, range = 1 << shift;
            first = (byte)~(random(range) + bits);
            second = (byte)~(random(range) + bits);
        }
    }

    /// <summary>The two stored copies.</summary>
    public (byte First, byte Second) Stored { get => (first, second); set => (first, second) = value; }
}

/// <summary>A number kept twice, shifted, noised and inverted, so that tampering shows.</summary>
public sealed class GuardedNumber
{
    private const int Usual = 0x113;
    private readonly Func<int, int> random;
    private readonly Action tampered;
    private readonly int offset, highest;
    private int first, second;

    /// <summary>The horse keeps one number with offset 0x321 held from zero to five, and one with 0x1F5 (original 0x576D2C, 0x576D78, 0x576DBC, 0x576DF8).</summary>
    public GuardedNumber(Func<int, int> random, Action tampered, int offset = Usual, int highest = int.MaxValue)
    {
        (this.random, this.tampered, this.offset, this.highest) = (random, tampered, offset, highest);
        Value = 0;
    }

    /// <summary>Reading compares the copies and reports a mismatch (original 0x575998, 0x5759D4).</summary>
    public int Value
    {
        get
        {
            int one = (int)((uint)~first >> 2) - offset, two = (int)((uint)~second >> 2) - offset;
            if (two != one) tampered();
            return one;
        }
        set
        {
            int shifted = unchecked(((highest == int.MaxValue ? value : Math.Clamp(value, 0, highest)) + offset) << 2);
            first = ~unchecked(random(4) + shifted);
            second = ~unchecked(shifted + random(4));
        }
    }

    /// <summary>The stored copies.</summary>
    public (int First, int Second) Stored { get => (first, second); set => (first, second) = value; }
}

/// <summary>An object's script, kept in memory with every character disguised.</summary>
public sealed class HiddenScript
{
    /// <summary>What is kept.</summary>
    public string Stored { get; private set; } = "";

    /// <summary>The script as written (original 0x5581F8).</summary>
    public string Text => Shift(Stored, value => ~value - 5);

    /// <summary>Takes a new script and reports it, unless there is nothing compiled to tell or the object is a weapon (original 0x558140).</summary>
    public void Set(string text, bool compiled, bool weapon, Action changed)
    {
        Stored = Shift(text, value => ~(value + 5));
        if (compiled && !weapon) changed();
    }

    private static string Shift(string text, Func<int, int> change) => string.Create(text.Length, (text, change), (made, state) =>
    {
        for (int at = 0; at < made.Length; at++) made[at] = (char)(byte)state.change(state.text[at]);
    });
}

/// <summary>The text a three part name is joined into.</summary>
public static class JoinedText
{
    /// <summary>Starts empty; when either of the first two parts has text, adds the first part and an at sign; when the second has text, adds it and an at sign; then adds the third part (original 0x562270; the pieces of a concatenation are taken in the order they were pushed).</summary>
    public static string Of(string first, string second, string third)
    {
        string text = "";
        if (first.Length > 0 || second.Length > 0) text += first + "@";
        if (second.Length > 0) text += second + "@";
        return text + third;
    }
}

/// <summary>Counts while someone nearby is linked directly.</summary>
public sealed class LinkedClock
{
    /// <summary>Below zero the clock is off.</summary>
    public int Count { get; set; }

    /// <summary>Advances when any of the players around (the world map's on a map, else the level's) has a direct link (original 0x54EF70).</summary>
    public void Tick(IEnumerable<int>? links)
    {
        if (Count >= 0 && links is not null && links.Any(link => link > 0)) Count++;
    }
}

/// <summary>An NPC's single image: palette indexes in rows padded to four bytes.</summary>
public sealed class NpcImage
{
    public int Width { get; set; }

    public int Height { get; set; }

    public byte[]? Pixels { get; set; }

    public int TransparentIndex { get; set; }

    /// <summary>Whether a pixel is transparent; points without pixels count as such (0x589D70).</summary>
    public bool IsTransparent(int x, int y) => Pixels is null || x < 0 || x >= Width || y < 0 || y >= Height || Pixels[x + y * ((Width + 3) & ~3)] == TransparentIndex;
}

/// <summary>An NPC as collision sees it.</summary>
public class Npc : LevelObject
{
    /// <summary>The level's place in the map, in levels (offsets 0x30 and 0x34).</summary>
    public int Column { get; set; }

    public int Row { get; set; }

    /// <summary>The map row used for drawing order, from one (offset 0x20).</summary>
    public int OrderRow { get; set; }

    /// <summary>The drawing layer (offset 0x24).</summary>
    public int Layer { get; set; }

    /// <summary>Offset 0x8C.</summary>
    public bool Visible { get; set; }

    /// <summary>Set by dontblock, cleared by blockagain (offset 0x2B8).</summary>
    public bool NotBlocking { get; set; }

    /// <summary>Shown as a character, with its two by two body (offset 0x1FC).</summary>
    public bool IsCharacter { get; set; }

    /// <summary>0 uses the image, 1 a solid box and 2 per-tile cells (offset 0x264).</summary>
    public int Shape { get; set; }

    public int ShapeWidth { get; set; }

    public int ShapeHeight { get; set; }

    public double[]? ShapeCells { get; set; }

    public int PartX { get; set; }

    public int PartY { get; set; }

    public int PartWidth { get; set; }

    public int PartHeight { get; set; }

    /// <summary>Whether the image object has a handle (0x558644).</summary>
    public bool HasImageHandle { get; set; }

    public NpcImage? Image { get; set; }

    /// <summary>Whether the NPC is drawn from layered animation data (offset 0x40).</summary>
    public bool Layered { get; set; }

    /// <summary>The height the object reports for itself.</summary>
    public virtual double Z { get; set; }

    /// <summary>Whether the layered picture is transparent at a pixel; supplied by the animation code.</summary>
    public virtual bool IsLayerTransparent(int x, int y) => true;

    /// <summary>The middle across, in tiles (original 0x55DD70).</summary>
    public double MiddleX(int mode) => X + PixelWidth(mode) / 16.0 / 2;

    /// <summary>The lower edge, in tiles, which the drawing order uses (original 0x55DD40).</summary>
    public double FootY(int mode) => Y + PixelHeight(mode) / 16.0;

    /// <summary>The width in pixels (0x55885C).</summary>
    public int PixelWidth(int mode) => IsCharacter ? 48 : Shape > 0 ? ShapeWidth : PartWidth > 0 && PartHeight > 0 ? PartWidth : Image is not null ? Image.Width : Layered ? 48 : mode == 2 ? 45 : 0;

    /// <summary>The height in pixels (0x5588DC).</summary>
    public int PixelHeight(int mode) => IsCharacter ? 48 : Shape > 0 ? ShapeHeight : PartWidth > 0 && PartHeight > 0 ? PartHeight : Image is not null ? Image.Height : Layered || mode == 2 ? 48 : 0;

    /// <summary>The kind in the cell under a point, or 0 (0x55BCC8, 0x553238).</summary>
    public int CellAt(double x, double y)
    {
        if (Shape != 2) return 0;
        int column = Coordinates.Floor(x - X), row = Coordinates.Floor(y - Y);
        if (column < 0 || ShapeWidth / 16.0 <= column || row < 0 || ShapeHeight / 16.0 <= row || ShapeCells is null) return 0;
        int index = ShapeWidth / 16 * row + column;
        return Coordinates.Floor(index >= 0 && index < ShapeCells.Length ? ShapeCells[index] : 0);
    }

    /// <summary>Whether a point lies in the NPC's rectangle (0x55BC20, 0x49ABAC).</summary>
    public bool BoxContains(int mode, double x, double y)
    {
        double left = IsCharacter ? X + 0.5 : X, top = IsCharacter ? Y + 1 : Y;
        double width = IsCharacter ? 2 : PixelWidth(mode) / 16.0, height = IsCharacter ? 2 : PixelHeight(mode) / 16.0;
        return x >= left && left + width > x && y >= top && top + height > y;
    }
}

/// <summary>What the character editor's fields hold; empty texts and zero choices leave their parts out.</summary>
public sealed record NpcDesign(string? Head, IReadOnlyList<string> Colors, string Nickname, string Shield, string Horse, int Weapon, int Direction, bool Carried, string SwordPower, bool HurtBySword, bool HurtByObjects, string Hearts, int WalkMode, string HuntSpeed, string Left, string Right, string Top, string Bottom, string Speed, bool AttackAll, string Message, bool Respawns, string RespawnTime);

/// <summary>The script the character editor writes for its NPC.</summary>
public static class NpcScript
{
    private const string End = ";\u00A7", Close = "}\u00A7", DefaultHead = "head0.png", RideStill = "  setcharani ridestill,;\u00A7", Stand = "  setcharani idle,;\u00A7";
    private const string Header = "// Graal2002 NPC by Stefan Knorr\u00A7if (created) {\u00A7  // Initialize the attributes\u00A7  showcharacter;\u00A7";
    private const string Enters = "if (playerenters || wasthrown) {\u00A7  // Initialize the this. variables\u00A7";
    private const string Respawning = "  if (hearts<=0) {\u00A7    this.mode = 5; // RESPAWN\u00A7    this.runcounter = 0;\u00A7    timeout = 5;\u00A7  } else {\u00A7    this.mode = 0;\u00A7    setcharani idle,;\u00A7    this.runcounter = int(random(10,40));\u00A7  }\u00A7";
    private const string Idle = "  this.mode = 0;\u00A7  setcharani idle,;\u00A7  this.runcounter = int(random(10,40));\u00A7";
    private const string WalkStart = "\u00A7// Walking stuff\u00A7if (timeout && this.mode==0) { // WALKING\u00A7";
    private const string Walk = "  newx = x + vecx(dir)*this.speed;\u00A7  newy = y + vecy(dir)*this.speed;\u00A7  this.runcounter--;\u00A7  if (this.walkmode==1) { // RANDOM\u00A7    if (this.runcounter>0) {\u00A7      testx = newx + 1.5 + vecx(dir);\u00A7      testy = newy + 2 + vecy(dir);\u00A7      if (onwall(testx,testy)) {\u00A7        dir = (dir+2)%4;\u00A7        this.runcounter = int(random(0,60));\u00A7      } else {\u00A7        x = newx;\u00A7        y = newy;\u00A7      }\u00A7    } else {\u00A7      this.runcounter = int(random(10,40));\u00A7      dir = (dir+1+int(random(0,2))*2)%4;\u00A7    }\u00A7  } else if (this.walkmode==2) { // LEFTRIGHT\u00A7    if (dir!=1 && dir!=3) dir = 3;\u00A7    else {\u00A7      x = newx;\u00A7      y = newy;\u00A7      if ((dir==1 && x<=this.x1) || (dir==3 && x>=this.x2))\u00A7        dir = (dir+2)%4;\u00A7    }\u00A7  } else if (this.walkmode==3) { // UPDOWN\u00A7    if (dir!=0 && dir!=2) dir = 2;\u00A7    else {\u00A7      x = newx;\u00A7      y = newy;\u00A7      if ((dir==0 && y<=this.y1) || (dir==2 && y>=this.y2))\u00A7        dir = (dir+2)%4;\u00A7    }\u00A7  } else if (this.walkmode==4) { // RECTANGLE\u00A7    x = newx;\u00A7    y = newy;\u00A7    if ((dir==0 && y<=this.y1) || (dir==1 && x<=this.x1) ||\u00A7        (dir==2 && y>=this.y2) || (dir==3 && x>=this.x2))\u00A7      dir = (dir+3)%4;\u00A7  }\u00A7  if (this.walkmode>1 && this.runcounter<=0)\u00A7    this.runcounter = 20;\u00A7  message;\u00A7  timeout = 0.05;\u00A7}\u00A7";
    private const string SwordStart = "\u00A7// Sword attacking stuff\u00A7if (timeout && (this.mode==0 || this.mode==2)) {\u00A7  // Look for players\u00A7  mindist = 1000;\u00A7  for (i=0; i<playerscount; i++)\u00A7      if (players[i].hearts>0";
    private const string PlayersOnly = " && players[i].id>=0";
    private const string Seek = ") {\u00A7    dx = players[i].x - x;\u00A7    dy = players[i].y - y;\u00A7    if (abs(dx)>abs(dy)) {\u00A7      if (dx>0) pdir=3; else pdir=1;\u00A7    } else {\u00A7      if (dy>0) pdir=2; else pdir=0;\u00A7    }\u00A7    if (pdir==dir) {\u00A7      dist = (dx*dx+dy*dy)^0.5;\u00A7      if (dist<mindist) {\u00A7        cansee = 1;\u00A7        if (abs(dx)>abs(dy)) k = int(abs(dx));\u00A7        else k = int(abs(dy));\u00A7        for (j=0; j<=k-2; j++)\u00A7          if (onwall(x+1.5+dx*j/k,y+2+dy*j/k)) cansee = 0;\u00A7        if (cansee!=0) {\u00A7          mindist = dist;\u00A7          aimplayer = i;\u00A7          this.aimx = players[i].x;\u00A7          this.aimy = players[i].y;\u00A7        }\u00A7      }\u00A7    }\u00A7  }\u00A7  if (mindist<=3) {\u00A7    this.runcounter = -1;\u00A7    this.mode = 3; // SLAYING\u00A7    setcharani sword,;\u00A7    timeout = 0.05;\u00A7  } else if (mindist<20) {\u00A7    if (this.mode!=2) message ";
    private const string Hunt = "    this.runcounter = 100;\u00A7    this.mode = 2; // HUNTING\u00A7  } else timeout = 0.05;\u00A7}\u00A7";
    private const string Slay = "if (timeout && this.mode==3) { // SLAYING\u00A7  this.runcounter++;\u00A7  if (this.runcounter>4) {\u00A7    this.runcounter = 100;\u00A7    this.mode = 2; // HUNTING\u00A7    setcharani idle,;\u00A7  }\u00A7  message;\u00A7  timeout = 0.05;\u00A7}\u00A7if (timeout && this.mode==2) { // HUNTING\u00A7  setcharani walk,;\u00A7  this.runcounter--;\u00A7  if (this.runcounter>0 && aimplayer<playerscount && players[aimplayer].hearts>0) {\u00A7    // Get new direction\u00A7    dx = players[aimplayer].x-x;\u00A7    dy = players[aimplayer].y-y;\u00A7    if (abs(dx)>abs(dy)) {\u00A7      if (dx>0) dir=3; else dir=1;\u00A7    } else {\u00A7      if (dy>0) dir=2; else dir=0;\u00A7    }\u00A7\u00A7    // Test if we can do a step\u00A7    dx = this.aimx-x;\u00A7    dy = this.aimy-y;\u00A7    if (abs(dx)<=1 && abs(dy)<=1) {\u00A7      this.aimx = players[aimplayer].x;;\u00A7      this.aimy = players[aimplayer].y;\u00A7      dx = this.aimx-x;\u00A7      dy = this.aimy-y;\u00A7    }\u00A7    if (abs(dx)>abs(dy)) {\u00A7      if (dx>0) testdir=3; else testdir=1;\u00A7    } else {\u00A7      if (dy>0) testdir=2; else testdir=0;\u00A7    }\u00A7    len = (dx*dx+dy*dy)^0.5;\u00A7    addx = (dx/len)*this.huntspeed;\u00A7    addy = (dy/len)*this.huntspeed;\u00A7    testx = x + 1.5;\u00A7    testy = y + 2;\u00A7    if (!onwall(testx+addx,testy+addy)) {\u00A7      // Do a step\u00A7      x += addx;\u00A7      y += addy;\u00A7   } else if (!onwall(testx+addx,testy)) x += addx;\u00A7   else if (!onwall(testx,testy+addy)) y += addy;\u00A7  } else {\u00A7    this.mode = 0; // WALKING\u00A7    this.walkmode = 1; // RANDOM\u00A7    this.runcounter = int(random(10,40));\u00A7    setcharani idle,;\u00A7    dir = (dir+2)%4;\u00A7    message;\u00A7  }\u00A7  timeout = 0.05;\u00A7}\u00A7";
    private const string Struck = "\u00A7// Hurting stuff\u00A7if (washit && this.mode!=1 && hearts>0) {\u00A7  dx = x-playerx;\u00A7  dy = y-playery;\u00A7  len = (dx*dx+dy*dy)^0.5;\u00A7  hurtdx = dx/len;\u00A7  hurtdy = dy/len;\u00A7  setcharani hurt,;\u00A7  hideimg 1;\u00A7  hearts -= playerswordpower/2;\u00A7}\u00A7";
    private const string Pelted = "if ((exploded || waspelt || wasshot) &&\u00A7    this.mode!=1 && hearts>0 && isleader) {\u00A7  hurtdx = -vecx(dir)*0.2;\u00A7  hurtdy = -vecy(dir)*0.2;\u00A7  setcharani hurt,;\u00A7  if (peltwithsign || peltwithvase || peltwithstone || peltwithnpc) hearts -= 1;\u00A7  else if (peltwithblackstone) hearts -= 1.5;\u00A7  else hearts -= 0.5;\u00A7}\u00A7";
    private const string Hurt = "if ((hurtdx!=0 || hurtdy!=0) && isleader && this.mode!=4) {\u00A7  this.hurtdx = hurtdx;\u00A7  this.hurtdy = hurtdy;\u00A7  hurtdx = 0;\u00A7  hurtdy = 0;\u00A7  if (hearts<=0) {\u00A7    this.mode = 4; // DYING\u00A7    message;\u00A7    setcharani dead,;\u00A7    timeout = 1.2;\u00A7  } else {\u00A7    this.mode = 1; // HURTED\u00A7    this.runcounter = 20;\u00A7    setcharani hurt,;\u00A7    timeout = 0.05;\u00A7  }\u00A7}\u00A7if (timeout && this.mode==1) { // HURTED\u00A7  this.runcounter--;\u00A7  if (this.runcounter>10) {\u00A7    testx = x + 1.5 + this.hurtdx*2;\u00A7    testy = y + 2 + this.hurtdy*2;\u00A7    if (!onwall(testx,testy)) {\u00A7      x += this.hurtdx;\u00A7      y += this.hurtdy;\u00A7    }\u00A7  }\u00A7  if (this.runcounter<=0) {\u00A7    if (swordpower>0) this.mode = 2; // HUNTING\u00A7    else this.mode = 0; // WALKING\u00A7    this.runcounter = 100;\u00A7";
    private const string Recovered = "  }\u00A7  timeout = 0.05;\u00A7";
    private const string Respawn = "}\u00A7if (timeout && this.mode==5) { // RESPAWN\u00A7  this.mode = 0;\u00A7  this.runcounter = int(random(10,40));\u00A7  timeout  = 0.05;\u00A7";
    private const string Dying = "}\u00A7if (timeout && this.mode==4) { // DYING\u00A7  i = random(0,100);\u00A7  if (i<10) lay greenrupee;\u00A7  else if (i<15) lay bluerupee;\u00A7  else if (i<30) lay heart;\u00A7";
    private const string Revive = "  this.mode = 5; // RESPAWN\u00A7  timeout = ";

    /// <summary>The script a new NPC starts with: a comment naming the account when there is one, then empty created and touched sections (original 0x558060).</summary>
    public static string Starting(string account) => string.Concat(account.Length > 0 ? $"// NPC made by {account}{Mark}" : "", "if (created) {", Mark, "}", Mark, "if (playertouchsme) {", Mark, "}");

    private const char Mark = (char)0xA7;

    /// <summary>Appearance, behaviour setup, then walking, sword and damage handling as chosen (original 0x4E5CC8).</summary>
    public static string Build(NpcDesign npc)
    {
        StringBuilder script = new(Header);
        void Set(string start, string value) => script.Append(start).Append(value).Append(End);
        Set("  setcharprop #3,", npc.Head ?? DefaultHead);
        for (int part = 0; part < npc.Colors.Count; part++) Set($"  setcharprop #C{part},", npc.Colors[part]);
        if (npc.Nickname.Length > 0) Set("  setcharprop #n,", npc.Nickname);
        if (npc.Shield.Length > 0)
        {
            Set("  setcharprop #2,", npc.Shield);
            script.Append("  shieldpower = 1;\u00A7");
        }
        bool riding = npc.Horse.Length > 0 && npc.Weapon == 0, hurt = npc.HurtBySword || npc.HurtByObjects, walks = npc.WalkMode > 0;
        if (riding)
        {
            Set("  setcharprop #5,", npc.Horse);
            script.Append(RideStill);
        }
        Set("  dir = ", $"{npc.Direction}");
        if (npc.Carried) script.Append("  canbecarried;\u00A7");
        if (npc.Weapon > 0) Set("  swordpower = ", npc.SwordPower);
        if (hurt)
        {
            script.Append("  hurtdx = 0;\u00A7  hurtdy = 0;\u00A7");
            Set("  hearts = ", npc.Hearts);
        }
        script.Append(Close);
        if (hurt || walks || npc.Weapon > 0)
        {
            script.Append(Enters);
            if (npc.Weapon > 0) Set("  message;\u00A7  this.huntspeed = ", npc.HuntSpeed);
            script.Append("  timeout = 0.05;\u00A7");
            if (walks)
            {
                Set("  this.walkmode = ", $"{npc.WalkMode}");
                Set("  if (wasthrown && this.walkmode>1) this.walkmode = 1;\u00A7  this.x1 = ", npc.Left);
                Set("  this.x2 = ", npc.Right);
                Set("  this.y1 = ", npc.Top);
                Set("  this.y2 = ", npc.Bottom);
                Set("  this.speed = ", npc.Speed);
            }
            script.Append(hurt ? Respawning : Idle).Append(Close);
        }
        if (walks) script.Append(WalkStart).Append(riding ? "  sprite = 35 + (this.runcounter/2)%2;\u00A7" : "  setcharani walk,;\u00A7").Append(Walk);
        if (npc.Weapon == 1)
        {
            script.Append(SwordStart).Append(npc.AttackAll ? "" : PlayersOnly);
            Set(Seek, npc.Message);
            script.Append(Hunt).Append(Slay);
        }
        if (npc.HurtBySword) script.Append(Struck);
        if (npc.HurtByObjects) script.Append(Pelted);
        if (!hurt) return script.ToString();
        script.Append(Hurt).Append("  ").Append(riding ? RideStill : Stand).Append(Recovered);
        if (npc.Respawns)
        {
            script.Append(Respawn);
            Set("  hearts = ", npc.Hearts);
            script.Append(riding ? RideStill : Stand);
            if (walks) Set("  this.walkmode = ", $"{npc.WalkMode}");
        }
        script.Append(Dying);
        if (npc.Respawns) Set(Revive, npc.RespawnTime);
        return script.Append(Close).ToString();
    }
}

/// <summary>The kinds of moving things that say where their middle is.</summary>
public enum MovingKind
{
    EditorChest,
    Leap,
    Bomb,
    Explosion,
    Ball,
    Horse,
    Flying,
    Carry,
}

/// <summary>The middle of a moving thing, counted from its corner in tiles.</summary>
public static class ObjectCentre
{
    /// <summary>Original 0x575B60, 0x575E10, 0x575F70, 0x5760F4, 0x5764A8, 0x5769D8, 0x576E3C, 0x5777C8.</summary>
    public static double X(MovingKind kind, double left) => left + (kind == MovingKind.Horse ? 1.5 : 1);

    /// <summary>A carried thing counts from its height field, an explosion also adds a fiftieth of its age (original 0x575B7C, 0x575E2C, 0x575F8C, 0x576110, 0x5764C4, 0x5769F4, 0x576E58, 0x5777E4).</summary>
    public static double Y(MovingKind kind, double top, int age = 0) => top + (kind == MovingKind.Horse ? 3 : 2) + (kind == MovingKind.Explosion ? age / 50.0 : 0);

    /// <summary>The middle of a thing one tile wide (original 0x575764).</summary>
    public static double WideX(double left) => left + 1;

    /// <summary>The middle of a thing counted from its top: 3.5 below it when the thing's flag at field +0x48 is set, otherwise 2 (original 0x575780).</summary>
    public static double WideY(double top, bool flagged) => top + (flagged ? 3.5 : 2);
}

/// <summary>How an object's number is written in messages.</summary>
public static class ObjectIds
{
    /// <summary>Three characters: what is above fourteen bits, then two groups of seven, each counted from a space (original 0x55895C).</summary>
    public static string Write(int id) => new(new[] { (char)(byte)(((uint)id >> 14) + 32), (char)(byte)((id >> 7 & 0x7F) + 32), (char)(byte)((id & 0x7F) + 32) });

    /// <summary>The short form: two groups of seven (original 0x5644FC).</summary>
    public static string WriteShort(int id) => new(new[] { (char)(byte)((id >> 7) + 32), (char)(byte)((id & 0x7F) + 32) });
}

/// <summary>How scripts name other objects by number: minus one is the object itself or its owner, zero the owner or the local player, and above that a place in the list of players.</summary>
public static class ObjectRefs
{
    /// <summary>The thing a script expression names: no expression names the owner, or the local player without one; otherwise the expression's value is rounded and resolved as a number (original 0x55E570).</summary>
    public static T? FromNode<T>(T self, Alpaxis.Forge.Engine.Script.ScriptNode? node, T? owner, T local, IList<T>? players) where T : class =>
        node is null ? owner ?? local : Resolve(self, Alpaxis.Forge.Engine.Script.ScriptMath.Round(Alpaxis.Forge.Engine.Script.ScriptValues.Value(node)), owner, local, players);

    /// <summary>The number naming the other thing, minus two when nothing is named or it is not known (original 0x55E52C).</summary>
    public static int NumberOf<T>(T self, T? other, T? owner, T local, IList<T>? players) where T : class
    {
        if (other is null) return -2;
        if (other == self || other == owner) return -1;
        if (other == local) return 0;
        return players is null ? -2 : players.IndexOf(other);
    }

    /// <summary>The thing a number names, or nothing (original 0x55E4D0).</summary>
    public static T? Resolve<T>(T self, int number, T? owner, T local, IList<T>? players) where T : class
    {
        if (number == -1) return owner ?? self;
        if (number == 0) return owner ?? local;
        return players is not null && number >= 0 && number < players.Count ? players[number] : null;
    }

    /// <summary>A number counted from the thing itself as zero, then the others in list order with the thing left out, or minus one (original 0x55E684).</summary>
    public static int RelativeNumber<T>(T self, T? other, IList<T> list) where T : class
    {
        if (other is null) return -1;
        int own = list.IndexOf(self);
        if (self == other) return own < 0 ? -1 : 0;
        int there = list.IndexOf(other);
        if (there < 0) return there;
        return own > there ? there + 1 : there;
    }

    /// <summary>The inverse of RelativeNumber (original 0x55E630).</summary>
    public static T? FromRelative<T>(T self, int number, IList<T> list) where T : class
    {
        if (number == -1) return self;
        int own = list.IndexOf(self), place = number;
        if (own >= 0)
        {
            if (number == 0) return self;
            if (own >= number) place = number - 1;
        }
        return place >= 0 && place < list.Count ? list[place] : null;
    }
}

/// <summary>Forgetting a level object everywhere it is held.</summary>
public static class ObjectRemoval
{
    /// <summary>Takes the object out of every list, and what it carries along out of the shared list given for that; a held reference to it is cleared (original 0x541DAC).</summary>
    public static void Run<T>(T item, T? carried, IEnumerable<ICollection<T>?> lists, ICollection<T>? shared, ref T? followed, ref T? selected) where T : class
    {
        foreach (ICollection<T>? list in lists) list?.Remove(item);
        if (shared is not null)
        {
            shared.Remove(item);
            if (carried is not null) shared.Remove(carried);
        }
        if (ReferenceEquals(followed, item)) followed = null;
        if (ReferenceEquals(selected, item)) selected = null;
    }
}

/// <summary>Finding the object that belongs to something.</summary>
public static class ObjectSearch
{
    /// <summary>The first with the owner among the world map's objects while the player is on a map, else among those of the player's level (original 0x543E88).</summary>
    public static T? ByOwner<T>(bool onMap, IReadOnlyList<T>? map, IReadOnlyList<T>? level, Func<T, bool> owned) where T : class
    {
        IReadOnlyList<T>? list = onMap ? map : level;
        for (int at = 0; list is not null && at < list.Count; at++)
            if (owned(list[at])) return list[at];
        return null;
    }
}

/// <summary>A named block of tiles kept in an object set.</summary>
public sealed record SetObject(string Name, int Width, int Height, int[] Tiles);

/// <summary>The "GOBJSET01" text form of object sets; each tile is two characters of the sixty four letter alphabet.</summary>
public static class ObjectSetText
{
    private const string Header = "GOBJSET01", Start = "OBJECT", End = "OBJECTEND";

    /// <summary>Writes the objects as lines (original 0x518FDC).</summary>
    public static List<string> Write(IEnumerable<SetObject> objects, string alphabet)
    {
        List<string> lines = new() { Header };
        foreach (SetObject item in objects)
        {
            lines.Add("");
            lines.Add($"{Start} {item.Width} {item.Height} {item.Name}");
            for (int y = 0; y < item.Height; y++)
                lines.Add(string.Concat(Enumerable.Range(y * item.Width, item.Width).Select(at => $"{alphabet[(item.Tiles[at] >> 6) & 63]}{alphabet[item.Tiles[at] & 63]}")));
            lines.Add(End);
        }
        return lines;
    }

    private static int Number(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0 ? value : 0;

    private static void Row(SetObject item, int y, string line, string alphabet)
    {
        for (int x = 0; x < item.Width; x++)
        {
            int high = alphabet.IndexOf(line[x * 2]), low = alphabet.IndexOf(line[x * 2 + 1]);
            if (high < 0 || low < 0) return;
            item.Tiles[y * item.Width + x] = (high << 6) + low;
        }
    }

    /// <summary>Reads the objects that reach their end line; text without the header holds none (original 0x5187C0).</summary>
    public static List<SetObject> Read(IReadOnlyList<string> lines, string alphabet)
    {
        List<SetObject> objects = new();
        if (lines.Count == 0 || lines[0] != Header) return objects;
        SetObject? current = null;
        int y = 0;
        foreach (string line in lines.Skip(1))
        {
            if (current is not null)
            {
                if (line.Trim() == End)
                {
                    objects.Add(current);
                    current = null;
                    continue;
                }
                if (current.Height > y && line.Length >= current.Width * 2)
                {
                    Row(current, y++, line, alphabet);
                    continue;
                }
            }
            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 4 || words[0] != Start) continue;
            int width = Number(words[1]), height = Number(words[2]);
            current = new SetObject(string.Join(' ', words.Skip(3)), width, height, new int[width * height]);
            y = 0;
        }
        return objects;
    }
}

/// <summary>A player's six-bit values, each disguised twice: once in order and once in reverse.</summary>
public sealed class ProtectedValues
{
    public const int Count = 34;
    private readonly byte[] values;
    private readonly byte[] mirror;
    private readonly int size;
    private readonly DelphiRandom random;
    private readonly Action<int> tampered;

    /// <param name="random">The generator that supplies the low bits of each copy.</param>
    /// <param name="tampered">Receives the index whose copies disagree.</param>
    public ProtectedValues(DelphiRandom random, Action<int> tampered, int size = Count) => (this.random, this.tampered, this.size, values, mirror) = (random, tampered, size, new byte[size], new byte[size]);

    public Span<byte> Stored => values;

    public Span<byte> Mirror => mirror;

    /// <summary>Reads a value and checks its copies (0x5390B8).</summary>
    public int this[int index]
    {
        get
        {
            int value = (byte)~values[index] >> 2;
            if ((byte)~mirror[size - 1 - index] >> 2 != value) tampered(index);
            return value;
        }
        set
        {
            values[index] = Disguise(value);
            mirror[size - 1 - index] = Disguise(value);
        }
    }

    private byte Disguise(int value) => (byte)~(random.Next(4) + ((value & 0x3F) << 2));
}

/// <summary>Finding the thing a reference points at.</summary>
public static class ReferenceLookup
{
    /// <summary>The direct target when there is one; else the thing named by the entry the first one-based index picks from the first list, and when that finds nothing the one the second index picks from the second list; an entry counts only when its kind is zero and its name is looked up with the finder (original 0x571F44).</summary>
    public static T? Find<T, TEntry>(T? direct, int first, int second, IReadOnlyList<TEntry?> firstList, IReadOnlyList<TEntry?> secondList, Func<TEntry, int> kind, Func<TEntry, string> name, Func<string, T?> finder) where T : class where TEntry : class
    {
        if (direct is not null) return direct;
        return Pick(first, firstList, kind, name, finder) ?? Pick(second, secondList, kind, name, finder);
    }

    /// <summary>The same lookup, run only while the thing has a place to look in; without one the direct target stands, found or not (original 0x571E58).</summary>
    public static T? FindWithin<T, TEntry>(bool hasFinder, T? direct, int first, int second, IReadOnlyList<TEntry?> firstList, IReadOnlyList<TEntry?> secondList, Func<TEntry, int> kind, Func<TEntry, string> name, Func<string, T?> finder) where T : class where TEntry : class =>
        hasFinder ? Find(direct, first, second, firstList, secondList, kind, name, finder) : direct;

    /// <summary>What a script name points at while there is a place to look: "PARAM" and a number picks that numbered parameter, "ATTR" and a number that numbered attribute, each only when it is of kind zero, and the finder is asked for its key; any other name is read as a number and asked for directly; a number that does not read, or an entry that is missing, finds nothing (original 0x571FD4).</summary>
    public static T? FindNamed<T, TEntry>(bool hasFinder, string? name, IReadOnlyList<TEntry?> parameters, IReadOnlyList<TEntry?> attributes, Func<TEntry, int> kind, Func<TEntry, int> key, Func<int, T?> finder) where T : class where TEntry : class
    {
        if (!hasFinder || string.IsNullOrEmpty(name)) return null;
        bool isParameter = name.StartsWith("PARAM", StringComparison.Ordinal), isAttribute = !isParameter && name.StartsWith("ATTR", StringComparison.Ordinal);
        string digits = isParameter ? name[5..] : isAttribute ? name[4..] : name;
        if (!int.TryParse(digits, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int number)) return null;
        if (!isParameter && !isAttribute) return finder(number);
        IReadOnlyList<TEntry?> list = isParameter ? parameters : attributes;
        int at = number - 1;
        return at >= 0 && at < list.Count && list[at] is { } entry && kind(entry) == 0 ? finder(key(entry)) : null;
    }

    private static T? Pick<T, TEntry>(int index, IReadOnlyList<TEntry?> list, Func<TEntry, int> kind, Func<TEntry, string> name, Func<string, T?> finder) where T : class where TEntry : class
    {
        int at = index - 1;
        return index >= 1 && at >= 0 && at < list.Count && list[at] is { } entry && kind(entry) == 0 ? finder(name(entry)) : null;
    }
}

/// <summary>Moving a thing from one parent to another.</summary>
public static class Reparenting
{
    /// <summary>Gives the thing a new parent: nothing changes when the parent is the same and already lists the thing; otherwise it leaves the old parent's children and joins the new one's, taking the new parent as its map when that is a map, and else clearing the map and taking over the two sizes the parent holds (original 0x557FD0). The result is the parent and the map the thing now has.</summary>
    public static (T? Parent, T? Map) Set<T>(T thing, T? current, T? value, Func<T, List<T>> children, Func<T, bool> isMap, Action<T> takeFirstSize, Action<T> takeSecondSize) where T : class
    {
        if (value is not null && ReferenceEquals(value, current) && children(value).Contains(thing)) return (current, isMap(value) ? value : default);
        if (current is not null) children(current).Remove(thing);
        if (value is null) return (null, null);
        children(value).Add(thing);
        if (isMap(value)) return (value, value);
        takeFirstSize(value);
        takeSecondSize(value);
        return (value, null);
    }
}

/// <summary>The flags scripts keep: the player's, and each object's under "this.".</summary>
public sealed class ScriptFlags
{
    private const string Local = "this.";

    public NameTable<string> Global { get; } = new();

    /// <summary>The running object's flags, when one runs.</summary>
    public NameTable<string>? Own { get; set; }

    /// <summary>Told "name" or "name=value" when a player's flag changes online.</summary>
    public Action<string>? Changed { get; set; }

    /// <summary>Told when a player's flag is taken away.</summary>
    public Action<string>? Removed { get; set; }

    /// <summary>Takes a flag away, telling for a player's one when asked (original 0x551F14).</summary>
    public bool Unset(string name, bool tell)
    {
        (NameTable<string>? table, string key) = Resolve(name);
        if (table is null || !table.Remove(key)) return false;
        if (tell && table == Global) Removed?.Invoke(key);
        return true;
    }

    /// <summary>The names starting with the prefix that have a value, sorted without regard to case (original 0x552020, 0x56C588).</summary>
    public System.Collections.Generic.List<string> Names(string prefix)
    {
        (NameTable<string>? table, string start) = Resolve(prefix);
        System.Collections.Generic.List<string> names = new();
        if (table is null) return names;
        foreach ((string name, string value) in table.All())
            if (value.Length > 0 && name.StartsWith(start, StringComparison.Ordinal)) names.Add(name);
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>The table a name lives in and the name within it; no table for "this." without an object (original 0x551C50).</summary>
    public (NameTable<string>? Table, string Name) Resolve(string name) => name.StartsWith(Local, StringComparison.Ordinal) ? (Own, name[Local.Length..]) : (Global, name);

    /// <summary>The flag's value, or the fallback without a table (original 0x551DE4, 0x56C520).</summary>
    public string Get(string name, string fallback = "")
    {
        (NameTable<string>? table, string key) = Resolve(name);
        if (table is null) return fallback;
        return table.Find(key, out string value) ? value : "";
    }

    /// <summary>Gives a flag a value, an empty one removing it (original 0x551CF4, 0x56C37C).</summary>
    public bool Set(string name, string value, bool tell)
    {
        (NameTable<string>? table, string key) = Resolve(name);
        if (table is null) return false;
        bool found = table.Find(key, out string old);
        if (found && old == value || !found && value.Length == 0) return false;
        if (found) table.Remove(key);
        if (value.Length > 0) table.Add(key, value);
        if (tell && table == Global) Changed?.Invoke(key + "=" + value);
        return true;
    }

    /// <summary>A "name=value" text sets; a bare name is only added when missing (original 0x551E68, 0x56C1F4).</summary>
    public bool Take(string text, bool tell)
    {
        (NameTable<string>? table, string key) = Resolve(text);
        if (table is null) return false;
        int split = key.IndexOf('=');
        bool changed = split >= 0 ? Set(text[..(text.Length - key.Length + split)], key[(split + 1)..], false) : table.AddIfAbsent(key, "");
        if (changed && tell && table == Global) Changed?.Invoke(text);
        return changed;
    }

    /// <summary>How many items the flag's list has (original 0x55277C).</summary>
    public int Count(string name) => List(name)?.Count ?? 0;

    /// <summary>Replaces an item that exists (original 0x552844).</summary>
    public void SetItem(string name, int at, string value)
    {
        if (List(name) is not { } items || at < 0 || at >= items.Count) return;
        items[at] = value;
        (NameTable<string>? table, string key) = Resolve(name);
        table!.Remove(key);
        table.Add(key, Join(items));
    }

    /// <summary>Puts a value at the end of the flag's list, making the flag when missing (original 0x5520A4).</summary>
    public void AddItem(string name, string value) => Change(name, true, items =>
    {
        items.Add(value);
        return true;
    });

    /// <summary>Puts a value before a place, or at the end when there is no such place (original 0x5521E4).</summary>
    public void InsertItem(string name, int at, string value) => Change(name, true, items =>
    {
        items.Insert(at >= 0 && at <= items.Count ? at : items.Count, value);
        return true;
    });

    /// <summary>Replaces the item at a place, or adds at the end when there is no such place (original 0x552348).</summary>
    public void PutItem(string name, int at, string value) => Change(name, true, items =>
    {
        if (at >= 0 && at < items.Count) items[at] = value;
        else items.Add(value);
        return true;
    });

    /// <summary>Takes out the first item of the value, any case (original 0x5524AC).</summary>
    public void RemoveItem(string name, string value) => Change(name, false, items =>
    {
        int at = items.FindIndex(item => string.Equals(item, value, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) items.RemoveAt(at);
        return at >= 0;
    });

    /// <summary>Takes out the item at a place (original 0x552620).</summary>
    public void DeleteItem(string name, int at) => Change(name, false, items =>
    {
        if (at < 0 || at >= items.Count) return false;
        items.RemoveAt(at);
        return true;
    });

    private void Change(string name, bool create, Func<System.Collections.Generic.List<string>, bool> change)
    {
        if (name.Length == 0) return;
        (NameTable<string>? table, string key) = Resolve(name);
        if (table is null) return;
        bool found = table.Find(key, out string text);
        if (!found && !create) return;
        System.Collections.Generic.List<string> items = found ? Split(text) : new();
        if (!change(items)) return;
        string made = Join(items);
        table.Remove(key);
        table.Add(key, made);
        if (table == Global) Changed?.Invoke(key + "=" + made);
    }

    /// <summary>The first place of the value in the flag's list, any case, or -1 (original 0x552930).</summary>
    public int IndexOf(string name, string value) => List(name)?.FindIndex(item => string.Equals(item, value, StringComparison.OrdinalIgnoreCase)) ?? -1;

    private System.Collections.Generic.List<string>? List(string name)
    {
        if (name.Length == 0) return null;
        (NameTable<string>? table, string key) = Resolve(name);
        return table is not null && table.Find(key, out string value) && value.Length > 0 ? Split(value) : null;
    }

    internal static System.Collections.Generic.List<string> Split(string text)
    {
        System.Collections.Generic.List<string> items = new();
        int at = 0;
        void Spaces()
        {
            while (at < text.Length && text[at] <= ' ') at++;
        }
        Spaces();
        while (at < text.Length)
        {
            System.Text.StringBuilder item = new();
            if (text[at] == '"')
            {
                for (at++; at < text.Length; at++)
                {
                    if (text[at] != '"') item.Append(text[at]);
                    else if (at + 1 < text.Length && text[at + 1] == '"') item.Append(text[at++]);
                    else
                    {
                        at++;
                        break;
                    }
                }
            }
            else
                while (at < text.Length && text[at] > ' ' && text[at] != ',') item.Append(text[at++]);
            items.Add(item.ToString());
            Spaces();
            if (at >= text.Length || text[at] != ',') continue;
            at++;
            Spaces();
            if (at >= text.Length) items.Add("");
        }
        return items;
    }

    internal static string Join(System.Collections.Generic.List<string> items)
    {
        if (items.Count == 1 && items[0].Length == 0) return "\"\"";
        return string.Join(',', items.ConvertAll(item => item.AsSpan().IndexOfAny('"', ',', ' ') < 0 && !HasControl(item) ? item : '"' + item.Replace("\"", "\"\"") + '"'));
    }

    private static bool HasControl(string item)
    {
        foreach (char value in item)
            if (value < ' ') return true;
        return false;
    }
}

/// <summary>Where a shot ordered by a script starts, which way it goes and what it looks like.</summary>
public sealed record Shot(int Direction, double X, double Y, int Sprite, bool FromNpc, bool Announced);

/// <summary>Working out a scripted shot.</summary>
public static class ScriptedShot
{
    private const double Near = 0.3125, Far = 0.9375, Tile = 16;
    private const int FirstSprite = 0x6B;

    /// <summary>Wraps the direction into 0 to 3 and places the shot at the shooter's spot; a sized shooter shoots from the matching edge of its box (original 0x4EE14C).</summary>
    public static Shot Resolve(int direction, double x, double y, bool sized, int width, int height, bool fromNpc, bool recorded)
    {
        int facing = ((direction % 4) + 4) % 4;
        bool upright = facing % 2 == 0;
        x -= upright ? Near : Far;
        y -= upright ? Far : Near;
        if (sized)
        {
            double across = width / Tile, down = height / Tile;
            x += facing == 3 ? across : facing == 1 ? 0 : across / 2;
            y += facing == 2 ? down : facing == 0 ? 0 : down / 2;
        }
        return new Shot(facing, x, y, facing + FirstSprite, fromNpc, fromNpc || !recorded);
    }
}

/// <summary>Where a script's warp leads: the level, the spot in tiles and the cell of the map it starts from.</summary>
public sealed record Warp(string Level, double X, double Y, double Z, int ColumnOffset, int RowOffset);

/// <summary>Working out a warp ordered by a level script.</summary>
public static class ScriptedWarp
{
    private const double TileSize = 16, Half = 2;

    /// <summary>Keeps an address as written, else finds the level's file, falling back to the written name when online; with no spot given it aims at the middle of the view (original 0x4EDB20).</summary>
    public static Warp Resolve(string name, bool marked, bool online, Func<string, string> find, (double X, double Y, double Z)? spot, int viewWidth, int viewHeight, double viewX, double viewY, int columnOffset, int rowOffset)
    {
        string level = name.Contains("://", StringComparison.Ordinal) ? name : find(name);
        if (level.Length == 0 && online) level = name;
        (double x, double y, double z) = spot ?? (viewWidth / TileSize / Half + viewX, viewHeight / TileSize / Half + viewY, 1.0);
        return new Warp(marked ? "+" + level : level, x, y, z, columnOffset, rowOffset);
    }
}

/// <summary>A level object that shows itself as a character: its animation and the pictures it sets.</summary>
public sealed record ShownCharacter(string Animation, IReadOnlyDictionary<string, string> Looks)
{
    private static readonly Regex Painted = new(@"\bsetcharprop\s+#C([0-4])\s*,\s*([^;]+);");

    /// <summary>The body's five colour numbers, or nothing for the picture's own.</summary>
    public int[]? Colors { get; init; }

    private static readonly Regex Animated = new(@"\bsetcharani\s+([^,;\[\s]+)"), Dressed = new(@"\bsetcharprop\s+#([38])\s*,\s*([^;]+);");

    /// <summary>Reads what an object shows from the statements it runs when created, or nothing when it shows no character.</summary>
    public static ShownCharacter? Read(string script)
    {
        Match animation = Animated.Match(script);
        if (!animation.Success || !script.Contains("showcharacter")) return null;
        Dictionary<string, string> looks = new() { ["SPRITES"] = "sprites.png" };
        foreach (Match dressed in Dressed.Matches(script)) looks[dressed.Groups[1].Value == "3" ? "HEAD" : "BODY"] = dressed.Groups[2].Value.Trim();
        int[]? colors = null;
        foreach (Match painted in Painted.Matches(script))
            if (PlayerPalette.Number(painted.Groups[2].Value) is { } shade) (colors ??= (int[])PlayerPalette.Plain.Clone())[painted.Groups[1].Value[0] - '0'] = shade;
        return new ShownCharacter(animation.Groups[1].Value, looks) { Colors = colors };
    }
}

/// <summary>The object a script show command fills in.</summary>
public interface IShownImage
{
    void SetPolygon(string points, int dimensions);
    void SetImage(string name);
    void SetText(string text, string font, string style);
    void SetCharacterText(string text);
    void Place(double x, double y);
    void Finish(double? height, bool inFrontOfOwner);
}

/// <summary>The script commands that show an image, polygon or text by index.</summary>
public static class ShownImage
{
    private const int Text = 2, Polygon = 3, Character = 4;
    private const double Directions = 4;

    /// <summary>The remainder used for a character's direction, never below zero (original 0x5046D0).</summary>
    public static double Wrap(double value, double step) => step == 0 ? 0 : Math.Max(0, value - Math.Floor(value / step) * step);

    /// <summary>Finds or makes the object for the rounded index and fills it by kind; polygons keep their place, depth arguments are read when present, characters stay at the owner's layer (original 0x4EAF6C).</summary>
    public static void Show(int kind, bool withDepth, double index, IDictionary<int, IShownImage> objects, Func<IShownImage> make, Func<int, double> number, Func<int, string> text, Action redraw)
    {
        int key = (int)Math.Round(index);
        if (!objects.TryGetValue(key, out IShownImage? shown)) objects[key] = shown = make();
        if (kind == Polygon) shown.SetPolygon(text(1), withDepth ? 3 : 2);
        else
        {
            string main = text(0);
            if (kind == Character) shown.SetCharacterText($"{(int)Math.Round(Wrap(number(withDepth ? 3 : 2), Directions))},{main}");
            else if (kind == Text) shown.SetText(main, text(1), text(2));
            else shown.SetImage(main);
            shown.Place(number(0), number(1));
        }
        shown.Finish(withDepth ? number(2) : null, kind != Character);
        redraw();
    }
}

/// <summary>Where a script-shown thing stands in the level, in tiles.</summary>
public static class ShownPlace
{
    private const double Tile = 16;

    /// <summary>The least and greatest of one coordinate among the points, zero for fewer than two (original 0x5627DC, 0x562884).</summary>
    public static (double Least, double Greatest) Span(IReadOnlyList<double>? values, int stride, int axis)
    {
        double least = 0, greatest = 0;
        if (values is null || stride <= 0 || values.Count / stride < 2) return (least, greatest);
        for (int point = 0; point < values.Count / stride; point++)
        {
            double value = values[point * stride + axis];
            if (point == 0 || value < least) least = value;
            if (point == 0 || value > greatest) greatest = value;
        }
        return (least, greatest);
    }

    /// <summary>The middle across: of the points, or of a picture so wide; relative to the level on a world map (original 0x562A48).</summary>
    public static double Middle(ShowKind kind, IReadOnlyList<double>? points, int stride, double x, int pixelWidth, int? mapColumn)
    {
        double middle = kind == ShowKind.Polygon ? Sum(Span(points, stride, 0)) / 2 : pixelWidth / Tile / 2 + x;
        return middle - (mapColumn ?? 0) * Board.Size;
    }

    /// <summary>The lowest edge, which the drawing order uses (original 0x562AD8).</summary>
    public static double Foot(ShowKind kind, IReadOnlyList<double>? points, int stride, double y, int pixelHeight, int? mapRow)
    {
        double foot = kind == ShowKind.Polygon ? Span(points, stride, 1).Greatest : pixelHeight / Tile + y;
        return foot - (mapRow ?? 0) * Board.Size;
    }

    /// <summary>The drawn width: the set size scaled, else the source picture's width scaled, else nothing (original 0x562770).</summary>
    public static int ScaledWidth(int width, int height, double scale, int? sourceWidth) => width > 0 && height > 0 ? Coordinates.Floor(width * scale) : sourceWidth is { } source ? Coordinates.Floor(source * scale) : 0;

    /// <summary>Moves attached things by the owner's step, snapped to sixteenths from the owner's new place, for the horizontal axis (original 0x55FAD4) and the vertical one (original 0x55FB88).</summary>
    public static void FollowOwner(IList<double> xs, double ownerBefore, double ownerNow)
    {
        for (int index = 0; index < xs.Count; index++) xs[index] = Coordinates.Floor((xs[index] + (ownerNow - ownerBefore) - ownerNow) * Tile) / Tile + ownerNow;
    }

    /// <summary>The drawn width in pixels by kind; thirty-two when a picture has no source or an animation is not found (original 0x562640).</summary>
    public static int PixelWidth(ShowKind kind, int width, int height, double scale, int? sourceWidth, int textHeight, int textLength, bool animationsLoaded, int? animationWidth, IReadOnlyList<double>? points, int stride)
    {
        if (width > 0 && height > 0) return Coordinates.Floor(width * scale);
        return kind switch
        {
            ShowKind.Picture => sourceWidth is { } source ? Coordinates.Floor(source * scale) : 32,
            ShowKind.Animation => animationsLoaded ? animationWidth ?? 32 : 0,
            ShowKind.Text => Coordinates.Floor(textHeight / 2.0 * scale) * textLength,
            ShowKind.Polygon => Coordinates.Floor((Span(points, stride, 0).Greatest - Span(points, stride, 0).Least) * Tile),
            _ => 48
        };
    }

    /// <summary>The drawn height in pixels by kind, with the same fallbacks as the width (original 0x562930).</summary>
    public static int PixelHeight(ShowKind kind, int width, int height, double scale, int? sourceHeight, int textHeight, bool animationsLoaded, int? animationHeight, IReadOnlyList<double>? points, int stride)
    {
        if (width > 0 && height > 0) return Coordinates.Floor(height * scale);
        return kind switch
        {
            ShowKind.Picture => sourceHeight is { } source ? Coordinates.Floor(source * scale) : 32,
            ShowKind.Animation => animationsLoaded ? animationHeight ?? 32 : 0,
            ShowKind.Text => Coordinates.Floor(textHeight * scale),
            ShowKind.Polygon => Coordinates.Floor((Span(points, stride, 1).Greatest - Span(points, stride, 1).Least) * Tile),
            _ => 48
        };
    }

    private static double Sum((double Least, double Greatest) span) => span.Least + span.Greatest;
}

/// <summary>Where a drawn object's middle and foot are, and a level's place in a map.</summary>
public static class SurfacePlace
{
    private const double Tile = 16;

    /// <summary>The middle of the picture across, or one tile in without one (original 0x5853A0).</summary>
    public static double Middle(double x, int? width) => width is { } pixels ? x + pixels / Tile / 2 : x + 1;

    /// <summary>The picture's lower edge, or two tiles down without one (original 0x5853F0).</summary>
    public static double Foot(double y, int? height) => height is { } pixels ? y + pixels / Tile : y + 2;

    /// <summary>The thing's own first source when it stands alone, else its parent's, nothing without a parent (original 0x585368).</summary>
    public static T? ActiveSource<T>(bool standsAlone, T? own, T? parent) where T : class => standsAlone ? own : parent;

    /// <summary>The thing's own second source when it stands alone, else its parent's, nothing without a parent (original 0x585384).</summary>
    public static T? SecondarySource<T>(bool standsAlone, T? own, T? parent) where T : class => standsAlone ? own : parent;

    /// <summary>Counts down a picture's remaining ticks and reports when it is spent (part of original 0x58503C).</summary>
    public static bool Expire(bool timed, ref int ticks) => timed && --ticks <= 0;

    /// <summary>The column and row of a level listed at an index of a map so wide, nothing when it is not listed (part of original 0x582624).</summary>
    public static (int Column, int Row)? InMap(int index, int width) => index < 0 || width <= 0 ? null : (index % width, index / width);
}

/// <summary>Switches that start a countdown when turned on.</summary>
public sealed class TimedFlags
{
    private const int Ticks = 10;
    private readonly bool[] on;
    private readonly int[] left;

    public TimedFlags(int count) => (on, left) = (new bool[count], new int[count]);

    public bool this[int at] => on[at];

    public int Left(int at) => left[at];

    /// <summary>Takes every switch from the inputs unless they are held back (original 0x534888).</summary>
    public void Read(bool heldBack, System.Func<int, bool> input)
    {
        if (heldBack) return;
        for (int at = 0; at < on.Length; at++) Set(at, input(at));
    }

    /// <summary>Turning on gives ten ticks; turning off leaves the count (original 0x534870).</summary>
    public void Set(int at, bool value)
    {
        on[at] = value;
        if (value) left[at] = Ticks;
    }
}

/// <summary>The window's access to its view object, which does nothing while there is none.</summary>
public static class ViewAccess
{
    /// <summary>Original 0x516E9C.</summary>
    public static void SetCameraX(ViewState? view, double x)
    {
        if (view is not null) view.CameraX = x;
    }

    /// <summary>Original 0x516EBC.</summary>
    public static void SetCameraY(ViewState? view, double y)
    {
        if (view is not null) view.CameraY = y;
    }

    /// <summary>Original 0x516EDC.</summary>
    public static bool CameraDetached(ViewState? view) => view?.CameraDetached ?? false;

    /// <summary>Original 0x516F00.</summary>
    public static void SetPlayerX(ViewState? view, double x)
    {
        if (view is not null) view.PlayerX = x;
    }

    /// <summary>Original 0x516F20.</summary>
    public static void SetPlayerY(ViewState? view, double y)
    {
        if (view is not null) view.PlayerY = y;
    }
}

/// <summary>What the view test needs of a thing in a level: its kind, the thing that owns it, the level it was placed in and the id it carries (the original object fields +0x70, +0x2c, +0x38 and +0xf8; the last is only tested for being set, its meaning is not traced).</summary>
public class ViewedThing
{
    public bool IsPlayer { get; init; }
    public bool IsProjectile { get; init; }
    public bool IsEditorNpc { get; init; }
    public ViewedThing? Owner { get; init; }
    public object? Level { get; init; }
    public int Group { get; init; }
    public bool Flagged { get; init; }
}

/// <summary>The level a view is looking at: the group it is in, the editor's selection list (field +0xf8 and its list at +0x2c), the list of things shown (+0x2a0) and the nine neighbouring levels (+0x2e8).</summary>
public class ViewedLevel
{
    public object? Id { get; init; }
    public int Group { get; init; }
    public bool Selecting { get; init; }
    public List<ViewedThing>? Selection { get; init; }
    public List<ViewedThing> Shown { get; init; } = new();
    public object?[] Neighbours { get; init; } = new object?[9];
}

/// <summary>The test of which things the view takes into account.</summary>
public static class ViewTest
{
    /// <summary>Whether a thing is taken into account for the view: players and projectiles always, everything when the game kind is two, otherwise by the selection or shown list when the editor is selecting, or by its level being the current level or one of its nine neighbours (original 0x56F940).</summary>
    public static bool Counts(ViewedThing thing, int gameKind, ViewedLevel? level)
    {
        if (thing.IsPlayer || thing.IsProjectile || gameKind == 2) return true;
        if (level is null) return false;
        ViewedThing owner = thing.Owner ?? thing;
        if (level.Selecting)
        {
            if (owner.IsEditorNpc)
            {
                if (level.Selection is { } selection && selection.Contains(owner)) return true;
            }
            else return level.Shown.Contains(owner) || (owner.Group != 0 && owner.Group == level.Group);
        }
        if (thing.Flagged || owner.Level is null) return false;
        return ReferenceEquals(owner.Level, level.Id) || level.Neighbours.Any(cell => ReferenceEquals(cell, owner.Level));
    }
}

/// <summary>A picture attached to a slot: its name and loading (the object made by 0x584B74).</summary>
public interface IAttachedPicture
{
    string Name { get; set; }
    bool Loading { get; set; }
    void Load(string name);
}

/// <summary>An animation attached to a slot (the object made by 0x56EC20): started with its file and its parameters, and linked to the player that owns it.</summary>
public interface IAttachedAnimation
{
    int Number { get; set; }
    void Start(string file, string parameters);
    void Attach(object player);
}

/// <summary>One entry of a player attached picture list: the text given, what it turned out to be (nothing or a number, a picture, an animation) and the object made for it.</summary>
public class PictureSlot
{
    public string Name = "";
    public int Kind;
    public int Number = -1;
    public IAttachedPicture? Picture;
    public IAttachedAnimation? Animation;
}

/// <summary>Setting the entries of a player's attached picture lists.</summary>
public static class PictureSlots
{
    /// <summary>Reads a number the way the original's string to integer does (decimal with a sign, or hexadecimal after $ or 0x), or nothing when the text is not one.</summary>
    public static int? ToInteger(string text)
    {
        text = text.TrimStart(' ');
        bool negative = text.StartsWith('-');
        string body = negative || text.StartsWith('+') ? text[1..] : text;
        if (body.StartsWith('$') && int.TryParse(body.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int hex)) return negative ? -hex : hex;
        if (body.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && int.TryParse(body.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hex)) return negative ? -hex : hex;
        return body.Length > 0 && body.All(char.IsAsciiDigit) && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) ? value : null;
    }

    /// <summary>The part of a file name from its last point, as the original's extension routine gives it (nothing when there is no point after the last folder separator).</summary>
    public static string Extension(string name)
    {
        int stop = name.LastIndexOfAny(new[] { (char)92, ':', '.' });
        return stop >= 0 && name[stop] == '.' ? name[stop..] : "";
    }

    /// <summary>Sets slot number index (counting from one) of the list to the text: a number, a picture (.gif, .png, .mng; loaded at once when the player is in view or forced, else only named) or, in the second list, an animation written "name.gani,parameters"; an object the new kind does not need is dropped (original 0x56F4E0).</summary>
    public static void Set(IList<PictureSlot> list, bool firstList, bool force, bool inView, int index, string name, Func<IAttachedPicture> newPicture, Func<IAttachedAnimation> newAnimation, Action<IAttachedAnimation> addAnimation, Action<IAttachedAnimation> removeAnimation, object player)
    {
        index--;
        if (index < 0 || index >= list.Count) return;
        PictureSlot slot = list[index];
        slot.Name = name;
        if (name.Length == 0)
        {
            slot.Kind = 0;
            slot.Number = -1;
        }
        else if (ToInteger(name) is { } number)
        {
            slot.Number = number;
            slot.Kind = 0;
        }
        else
        {
            slot.Number = -1;
            string extension = Extension(name).ToLowerInvariant();
            if (extension is ".gif" or ".png" or ".mng")
            {
                slot.Kind = 1;
                slot.Picture ??= newPicture();
                if (WireValues.FileName(slot.Picture.Name) != WireValues.FileName(name))
                {
                    if (force || inView)
                    {
                        slot.Picture.Loading = true;
                        slot.Picture.Load(name);
                    }
                    else slot.Picture.Name = name;
                }
            }
            else if (!firstList)
            {
                int at = name.IndexOf(".gani", StringComparison.Ordinal) + 1;
                if (at > 0)
                {
                    string rest = name[(at + 4)..].Trim();
                    if (rest.Length == 0 || rest[0] == ',')
                    {
                        slot.Kind = 2;
                        if (rest.Length > 0) rest = rest[1..].Trim();
                        if (slot.Animation is null)
                        {
                            slot.Animation = newAnimation();
                            addAnimation(slot.Animation);
                        }
                        slot.Animation.Start(name[..(at - 1)], rest);
                        slot.Animation.Attach(player);
                    }
                }
            }
        }
        if (slot.Picture is not null && slot.Kind != 1) slot.Picture = null;
        if (slot.Animation is not null && slot.Kind != 2)
        {
            removeAnimation(slot.Animation);
            slot.Animation = null;
        }
    }
}

/// <summary>What the thing property writer reads of a thing: raw field values, and the results of the helper routines it calls (named by their original addresses).</summary>
public sealed class ThingState
{
    public bool NoImage;
    public string Image = "";
    public double X, Y;
    public double Health;
    public int Rupees, Arrows, Bombs, Glove, BombPower;
    public int SwordPower, ShieldPower;
    public string? SwordImage, ShieldImage;
    public bool HasAnimation;
    public string AnimationName = "";
    public string AnimationParameters = "";
    public bool AnimationHeld;
    public int AnimationFrame;
    public bool Shown, VisibilityBit8, VisibilityBit16, VisibilityBit64;
    public int Layer;
    public bool Block1, Block2, Block4, Block8;
    public string Message = "";
    public double HurtX, HurtY;
    public string Packed3 = "";
    public int Direction;
    public int[] Colors = new int[5];
    public string ReadableName = "";
    public string? HorseImage, HeadImage;
    public Func<int, double> Attribute = _ => 0;
    public int Property33;
    public int Clip1, Clip2, Clip3, Clip4;
    public string? ShapeImage;
    public Func<int, string> Parameter = _ => "";
}

/// <summary>Writing one property of a thing as the original does when it tells the server or lists the thing (a character for the property's kind and the value after it).</summary>
public static class ThingPropertyWriter
{
    private static char Code(int value) => (char)(byte)(value + 0x20);

    private static string Counted(string text) => Code(text.Length) + text;

    private static int Nearest(double value) => (int)Math.Round(value + 0.0001, MidpointRounding.ToEven);

    private static string Place(double value) => Code(Nearest(value >= 0 ? (value > 63.0 ? 62.0 : value) * 2.0 : 0)).ToString();

    private static string Equipment(int power, int low, int high, int none, string? image)
    {
        int value = Math.Clamp(power + none, low, high);
        if (value == none) value = 0;
        string text = Code(value).ToString();
        return value >= 10 ? text + Counted(WireValues.FileName(image ?? "")) : text;
    }

    /// <summary>The text of property id (0 to 73) for the thing; nothing for the numbers the writer does not know (original 0x558B30).</summary>
    public static string Write(int id, ThingState thing)
    {
        switch (id)
        {
            case 0: return Counted(thing.NoImage ? "#c#" : WireValues.FileName(thing.Image));
            case 1: return "  ";
            case 2: return Place(thing.X);
            case 3: return Place(thing.Y);
            case 4: return Code(Coordinates.Floor(thing.Health * 2.0)).ToString();
            case 5: return "" + Code(thing.Rupees >> 14 & 0x7F) + Code(thing.Rupees >> 7 & 0x7F) + Code(thing.Rupees & 0x7F);
            case 6: return Code(thing.Arrows).ToString();
            case 7: return Code(thing.Bombs).ToString();
            case 8: return Code(thing.Glove).ToString();
            case 9: return Code(thing.BombPower).ToString();
            case 10: return Equipment(thing.SwordPower, 10, 50, 0x1E, thing.SwordImage);
            case 11: return Equipment(thing.ShieldPower, 10, 13, 10, thing.ShieldImage);
            case 12:
            {
                string text = "";
                if (thing.HasAnimation)
                {
                    text = thing.AnimationName;
                    string parameters = thing.AnimationParameters.Trim();
                    if (parameters.Length > 0) text += "," + parameters;
                }
                return Counted(text);
            }
            case 13: return Code((thing.Shown ? 1 : 0) + (thing.Layer == 1 ? 2 : 0) + (thing.Layer == -1 ? 4 : 0) + (thing.VisibilityBit8 ? 8 : 0) + (thing.VisibilityBit16 ? 0x10 : 0) + (thing.VisibilityBit64 ? 0x40 : 0)).ToString();
            case 14: return Code((thing.Block1 ? 1 : 0) + (thing.Block2 ? 2 : 0) + (thing.Block4 ? 4 : 0) + (thing.Block8 ? 8 : 0)).ToString();
            case 15: return Counted(thing.Message.Length > 200 ? thing.Message[..200] : thing.Message);
            case 16: return "" + (char)(byte)Coordinates.Floor(thing.HurtX * 32.0 + 64.0) + (char)(byte)Coordinates.Floor(thing.HurtY * 32.0 + 64.0);
            case 17: return thing.Packed3;
            case 18: return Code(thing.Direction + (thing.AnimationHeld ? thing.AnimationFrame * 4 : 0)).ToString();
            case 19: return string.Concat(thing.Colors.Select(Code));
            case 20: return Counted(thing.ReadableName);
            case 21: return thing.HorseImage is null ? " " : Counted(WireValues.FileName(thing.HorseImage));
            case 22: return Head(thing.HeadImage);
            case >= 23 and <= 32: return Code(Math.Clamp(Coordinates.Floor(thing.Attribute(id - 0x17)), 0, 0xDC)).ToString();
            case 33: return Code(thing.Property33).ToString();
            case 34: return "" + Code(thing.Clip1 >> 7 & 0x7F) + Code(thing.Clip1 & 0x7F) + Code(thing.Clip2 >> 7 & 0x7F) + Code(thing.Clip2 & 0x7F) + Code(thing.Clip3) + Code(thing.Clip4);
            case 35: return Counted(WireValues.FileName(thing.ShapeImage ?? ""));
            case >= 36 and <= 40: return Counted(thing.Parameter(id - 0x24 + 1));
            case >= 44 and <= 47: return Counted(thing.Parameter(id - 0x2C + 6));
            case >= 53 and <= 73: return Counted(thing.Parameter(id - 0x35 + 10));
            default: return "";
        }
    }

    private static string Head(string? image)
    {
        if (image is null) return " ";
        string numbered = WireValues.NameWithoutGif(image), name = WireValues.FileName(image);
        if (numbered.Length > 4 && numbered.StartsWith("head", StringComparison.Ordinal) && int.TryParse(numbered.AsSpan(4), NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture, out int number) && number >= 0 && number < 100) return Code(number).ToString();
        if (name.Length > 100) name = name[..100];
        return Code(name.Length + 100) + name;
    }

    /// <summary>The lines of all seventy four properties of a thing, each the property's number as a character and the written value (original 0x55A750).</summary>
    public static List<string> Lines(ThingState thing) => Enumerable.Range(0, 74).Select(id => "" + Code(id) + Write(id, thing)).ToList();
}

/// <summary>Starting the animation a thing is given as written text.</summary>
public static class AnimationStart
{
    /// <summary>Splits "number,file,parameters": a first part that is a whole number (the number is then kept, and anything else there is dropped), then the file up to the next comma and the parameters after it (original 0x56237C).</summary>
    public static (int? Number, string File, string Parameters) Parse(string text)
    {
        int? number = null;
        int comma = text.IndexOf(',') + 1;
        if (comma > 0)
        {
            number = PictureSlots.ToInteger(text[..(comma - 1)]);
            text = text[comma..];
        }
        comma = text.IndexOf(',') + 1;
        if (comma == 0) comma = text.Length + 1;
        return (number, text[..(comma - 1)], comma < text.Length ? text[comma..] : "");
    }

    /// <summary>Sets the kind to four, clears what was shown, makes the animation when there is none, stores the number when one was given and starts the animation with the file and parameters.</summary>
    public static void Set(ref int kind, Action clear, ref IAttachedAnimation? animation, Func<IAttachedAnimation> create, string text)
    {
        kind = 4;
        clear();
        animation ??= create();
        (int? number, string file, string parameters) = Parse(text);
        if (number is { } value) animation.Number = value;
        animation.Start(file, parameters);
    }
}

/// <summary>Telling things nearby that something was done at a place.</summary>
public static class ActionCall
{
    /// <summary>When there is a level: unless the player's own number is the given one, the things the player carries (those with an object) hear "action" plus the name, the value and the number when the player, with one and a half across and two down, is within two tiles of the place on both axes; and, when asked, every level thing with no owner that covers the place (taken from its own corner) hears it too (original 0x53E7A8).</summary>
    public static void Raise(bool hasLevel, int ownNumber, int number, double ownX, double ownY, double x, double y, string name, string value, bool things, IEnumerable<object?> carried, IEnumerable<(object Thing, bool HasOwner, int Column, int Row)> levelThings, Func<object, double, double, bool> covers, Action<object, string, string, int> hear)
    {
        if (!hasLevel) return;
        string text = "action" + name;
        if (ownNumber != number && Math.Abs(ownX + 1.5 - x) < 2.0 && Math.Abs(ownY + 2.0 - y) < 2.0)
            foreach (object? item in carried)
                if (item is not null) hear(item, text, value, number);
        if (!things) return;
        foreach ((object thing, bool hasOwner, int column, int row) in levelThings)
            if (!hasOwner && covers(thing, x - (column << 6), y - (row << 6))) hear(thing, text, value, number);
    }
}

/// <summary>Where a player stands, as the action message needs it.</summary>
public sealed record SpotPlayer(int Number, int Group, int Column, int Row, double X, double Y, double OffsetX, double OffsetY);

/// <summary>The message another player sends to set off an action.</summary>
public static class ActionMessage
{
    /// <summary>Reads the number (three characters of seven bits), the place in half tiles (two characters) and the text "name,value" after six characters; a name of "clientside" (only from no sender) is told to the carried weapon the value's first part names, with the rest as the value, and the number minus one; any other name is told, through the action call, to what is near the place, the sender being the player with the number when it is above nothing (placed by its own corner, its picture's half width and height and the distance from the local player kept within a hundred squared) or else the given sender when it shares the local player's group (original 0x54DD5C).</summary>
    public static void Handle(string body, SpotPlayer? sender, SpotPlayer local, bool localHasLevel, bool localBlocked, Func<int, SpotPlayer?> playerNumbered, Func<string, bool> carriedWeapon, Action<string, string> clientside, Action<string, string, int, double, double> action)
    {
        if (body.Length < 6 || !localHasLevel || localBlocked) return;
        int number = (body[0] - 32 << 14) + (body[1] - 32 << 7) + body[2] - 32;
        double x = (body[3] - 32) / 2.0, y = (body[4] - 32) / 2.0;
        string text = body[5..], value = "";
        int comma = text.IndexOf(',') + 1;
        if (comma > 0)
        {
            value = text[comma..];
            text = text[..(comma - 1)];
        }
        if (text == "clientside")
        {
            if (sender is not null) return;
            string weapon = value;
            comma = value.IndexOf(',') + 1;
            if (comma > 0)
            {
                weapon = value[..(comma - 1)];
                value = value[comma..];
            }
            else value = "";
            if (carriedWeapon(weapon)) clientside(value, weapon);
            return;
        }
        int id = -1;
        double dx, dy;
        if (number > 0)
        {
            if (playerNumbered(number) is not { } found) return;
            x += found.Column << 6;
            y += found.Row << 6;
            dx = local.X + 1.5 - (found.X + found.OffsetX);
            dy = local.Y + 2.0 - (found.Y + found.OffsetY);
        }
        else
        {
            if (sender is null || sender.Group != local.Group) return;
            id = sender.Number;
            x += sender.Column << 6;
            y += sender.Row << 6;
            dx = sender.X - local.X;
            dy = sender.Y - local.Y;
        }
        if (dx * dx + dy * dy > 100.0) return;
        action(text, value, id, x, y);
    }
}

/// <summary>The message another player sends to hurt the local player.</summary>
public static class HurtMessage
{
    /// <summary>Reads the hurt message: in the first form (the byte flag set) the power in half units and the knock back as the place in half tiles taken from the local player's (one and a half across, two down), in the second the knock back in sixteenths from 0x60 then the power; the power is kept to one at most. With a number (three more characters, six in all) the sender is the player holding it and its place is its corner plus half its picture; without one the sender is the one given, which must not be blocked in slot one hundred or by its level, may hurt at most once a second (the seconds of the day kept in its +0x1EC), must not share a name with the local player and must be in its group. The sender must be within ten tiles (a hundred squared), and in the first form the knock back within two on both axes; then the local player is hurt, and when the sender was the one given and the local player's health is not above nothing the sender is told (original 0x54E184).</summary>
    public static void Handle(string body, bool firstForm, SpotPlayer local, bool localHasLevel, bool localBlocked, bool localCanBeHurt, bool localSlotBlocks, bool levelBlocks, SpotPlayer? sender, Func<SpotPlayer, bool> senderAllowed, Func<int, (SpotPlayer Player, double Width, double Height)?> playerNumbered, Action<double, double, double> hurt, Func<double> health, Action told)
    {
        if (body.Length < 3 || !localHasLevel || localBlocked || !localCanBeHurt) return;
        double power, knockX, knockY;
        if (firstForm)
        {
            power = (body[0] - 32) / 2.0;
            knockX = local.X + 1.5 - (body[1] - 32) / 2.0;
            knockY = local.Y + 2.0 - (body[2] - 32) / 2.0;
        }
        else
        {
            knockX = (body[0] - 0x60) / 16.0;
            knockY = (body[1] - 0x60) / 16.0;
            power = (body[2] - 32) / 2.0;
        }
        if (power > 1.0) power = 1.0;
        bool numbered = false;
        double dx, dy;
        if (body.Length >= 6)
        {
            int number = (body[3] - 32 << 14) + (body[4] - 32 << 7) + body[5] - 32;
            if (playerNumbered(number) is not { } found) return;
            numbered = true;
            dx = found.Player.X + found.Width / 32.0 - (local.X + 1.5);
            dy = found.Player.Y + found.Height / 32.0 - (local.Y + 2.0);
        }
        else
        {
            if (sender is null || localSlotBlocks || levelBlocks || !senderAllowed(sender)) return;
            dx = sender.X - local.X;
            dy = sender.Y - local.Y;
        }
        if (dx * dx + dy * dy > 100.0) return;
        if (firstForm && (Math.Abs(knockX) >= 2.0 || Math.Abs(knockY) >= 2.0)) return;
        hurt(power, knockX, knockY);
        if (!numbered && health() <= 0) told();
    }
}

/// <summary>A thing flying through a level: its place and height, heading, the horizontal and vertical speeds, whether it is flat and the name it was given (the object made by 0x5731E8).</summary>
public sealed class Projectile
{
    public double X, Y, Height, Heading, HorizontalSpeed, VerticalSpeed;
    public bool Flat;
    public string Name = "";
    public string FirstName = "", SecondName = "";
    public object? Owner;
    public int Frame, Kind, LevelColumn, LevelRow;
    /// <summary>HasParent is true when the part it hangs on exists and holds nothing at its +0x2C; FromLocal is its byte at +0x124.</summary>
    public bool HasParent, FromLocal;
}

/// <summary>Making a projectile.</summary>
public static class ProjectileLaunch
{
    private const double Quarter = Math.PI / 2;

    /// <summary>Makes the projectile at the place with the heading kept in a whole turn and the elevation kept between a quarter turn down and up; the speed is five when it is five or more and none when below nothing; the horizontal and vertical speeds are the cosine and sine of the elevation times the speed as given (before that limiting), and it is flat when the limited speed is nothing. It is added to the level's list, started with the two names, set going by the caller's start routine and, when asked and connected, sent (original 0x580008).</summary>
    public static Projectile Make(string firstName, string secondName, string name, double speed, double elevation, double heading, double height, double y, double x, Action<Projectile> added, Action<Projectile> start, Action<Projectile>? send)
    {
        heading = ScriptMath.Modulo(heading, 2 * Math.PI);
        if (elevation > Quarter) elevation = Quarter;
        if (elevation < -Quarter) elevation = -Quarter;
        double given = speed;
        if (speed >= 5.0) speed = 5.0;
        if (speed < 0.0) speed = 0.0;
        Projectile made = new() { X = x, Y = y, Height = height, Heading = heading, HorizontalSpeed = Math.Cos(elevation) * given, VerticalSpeed = Math.Sin(elevation) * given, Flat = speed == 0.0, Name = name, FirstName = firstName, SecondName = secondName };
        added(made);
        start(made);
        send?.Invoke(made);
        return made;
    }
}

/// <summary>Where the automapping paints the game view into the map bitmap (original 0x52EC30 to 0x52EEBE).</summary>
public static class AutoMap
{
    /// <summary>The picture of one map cell is this many pixels across and down (0x52F07E).</summary>
    public const int PartSize = 56;

    /// <summary>The file a cell's part picture is kept in: the maps folder's parts folder, then the map file's name up to its first dot, then the cell's level name and ".png" (original 0x5785BC).</summary>
    public static string PartFile(string folder, string mapFile, string levelName)
    {
        string name = Path.GetFileName(mapFile.Replace((char)92, '/'));
        int dot = name.IndexOf('.');
        return Path.Combine(folder, "maps", "parts", dot >= 1 ? name[..dot] : name, levelName + ".png");
    }

    /// <summary>The cells, by their number along each row from the top, that already have a part file when the map loads (original 0x5787D4).</summary>
    public static List<int> ExistingCells(int cellsAcross, int cellsDown, Func<int, int, bool> exists)
    {
        List<int> cells = new();
        for (int row = 0; row < cellsDown; row++)
            for (int column = 0; column < cellsAcross; column++)
                if (exists(column, row)) cells.Add(row * cellsAcross + column);
        return cells;
    }

    /// <summary>A loaded part is drawn into the map bitmap only when it is exactly one cell's size; where it goes is the cell's place scaled to the bitmap (original 0x578914 to 0x578AD3).</summary>
    public static (int X, int Y)? PartPlace(int cell, int cellsAcross, int partWidth, int partHeight, int cellsDown, int bitmapWidth, int bitmapHeight)
    {
        if (partWidth != ScriptMath.Round((double)bitmapWidth / cellsAcross) || partHeight != ScriptMath.Round((double)bitmapHeight / cellsDown)) return null;
        return (bitmapWidth * (cell % cellsAcross) / cellsAcross, bitmapHeight * (cell / cellsAcross) / cellsDown);
    }

    /// <summary>The map picture's scroll along one side: as asked for but no further than the picture shows beyond the view and not below nothing, and a picture smaller than the view sits in the middle of it (original 0x5381AC).</summary>
    public static int ClampScroll(int wanted, int bitmap, int view)
    {
        int scroll = Math.Max(Math.Min(wanted, bitmap - view), 0);
        return bitmap < view ? (bitmap - view) / 2 : scroll;
    }

    /// <summary>Where the map opens scrolled to: the player's place scaled to the picture, less half the view (original 0x53C2F4 caller, KeyDown map branch).</summary>
    public static int OpenScroll(double world, int cells, int bitmap, int view) => ClampScroll((int)Math.Floor((double)bitmap * world / (cells * 64)) - view / 2, bitmap, view);

    /// <summary>The view is painted again only once its place has moved eight tiles across or down from where it was last painted.</summary>
    public static bool Moved(int lastX, int lastY, int x, int y) => Math.Abs(x - lastX) >= 8 || Math.Abs(y - lastY) >= 8;

    /// <summary>The rectangle of the map bitmap the whole view is stretched into: the place scaled by the bitmap's size over the map's size in tiles, and the view's size in whole tiles scaled the same way.</summary>
    public static (int X, int Y, int Width, int Height) Target(int worldX, int worldY, double viewWidth, double viewHeight, int cellsAcross, int cellsDown, int bitmapWidth, int bitmapHeight)
    {
        int Scale(long value, int bitmap, int cells) => (int)(value * bitmap / (cells * 64L));
        return (Scale(worldX, bitmapWidth, cellsAcross), Scale(worldY, bitmapHeight, cellsDown), Scale(ScriptMath.Round(viewWidth / 16), bitmapWidth, cellsAcross), Scale(ScriptMath.Round(viewHeight / 16), bitmapHeight, cellsDown));
    }
}

/// <summary>Writing the message a shot is sent with (original 0x5488B0, read back by ThrowMessage).</summary>
public static class ShotMessage
{
    /// <summary>The number of the shooter in three characters (spaces for none), the place in half tiles, the height plus fifty, the heading in two hundred and twentieths of a turn, the elevation in two hundred and twentieths of a half turn from straight down, the speed in two hundred and twentieths of five, then the length and the gani (with the parameters after a comma) and the length and the shoot text.</summary>
    public static string Write(int number, string gani, string parameters, string text, double speed, double elevation, double heading, double height, double y, double x)
    {
        static char Code(double value) => (char)(32 + (int)Math.Round(value, MidpointRounding.ToEven));
        string head = number > 0 ? new string(new[] { (char)(32 + (number >> 14)), (char)(32 + (number >> 7 & 0x7F)), (char)(32 + (number & 0x7F)) }) : "   ";
        string first = parameters.Length > 0 ? gani + "," + parameters : gani;
        return head + Code(x * 2) + Code(y * 2) + (char)(32 + 0x32 + (int)height) + Code(heading * 220 / (2 * Math.PI)) + Code((Math.PI / 2 + elevation) * 220 / Math.PI) + Code(speed * 220 / 5) + (char)(32 + first.Length) + first + (char)(32 + text.Length) + text;
    }
}

/// <summary>The message another player sends to throw something.</summary>
public static class ThrowMessage
{
    /// <summary>Reads the number (three characters of seven bits), the place in half tiles, the height less fifty, the heading in two hundred and twentieths of a turn, the elevation in two hundred and twentieths of a half turn less a quarter turn, the speed in two hundred and twentieths of five, then the first name (counted by a character, split at the separator into the two names) and a further counted name; the place is moved into the local player's level through the player holding the number or else the given sender (which must share the local player's group), and the projectile is made, owned by the sender when there was no number (original 0x54E558).</summary>
    public static void Handle(string body, SpotPlayer? sender, SpotPlayer local, bool localHasLevel, Func<int, SpotPlayer?> playerNumbered, Func<string, string, string, double, double, double, double, double, double, Projectile> make, string separator)
    {
        if (body.Length < 10 || !localHasLevel) return;
        int number = (body[0] - 32 << 14) + (body[1] - 32 << 7) + body[2] - 32;
        double x = (body[3] - 32) / 2.0, y = (body[4] - 32) / 2.0, height = body[5] - 32 - 0x32;
        double heading = (body[6] - 32) * (2 * Math.PI) / 220.0, elevation = (body[7] - 32) * Math.PI / 220.0 - Math.PI / 2, speed = (body[8] - 32) * 5 / 220.0;
        int length = Math.Max(body[9] - 32, 0);
        string first = length > body.Length - 10 ? body[10..] : body.Substring(10, length), second = "";
        string rest = body[Math.Min(10 + length, body.Length)..];
        int at = first.IndexOf(separator, StringComparison.Ordinal) + 1;
        if (at >= 1)
        {
            second = first[(at - 1 + separator.Length)..];
            first = first[..(at - 1)];
        }
        string name = "";
        if (rest.Length > 0)
        {
            int count = Math.Max(rest[0] - 32, 0);
            name = rest.Substring(1, Math.Min(count, rest.Length - 1));
        }
        SpotPlayer? origin = number > 0 ? playerNumbered(number) : sender;
        if (origin is null || (number <= 0 && origin.Group != local.Group)) return;
        x += (origin.Column << 6) - (local.Column << 6);
        y += (origin.Row << 6) - (local.Row << 6);
        Projectile made = make(first, second, name, speed, elevation, heading, height, y, x);
        if (sender is not null && number <= 0) made.Owner = sender;
    }
}

/// <summary>Where the things a projectile can strike are, as the step needs them.</summary>
public sealed record StrikeWorld(bool EditorView, Func<Projectile, double> Ground, double LocalWorldX, double LocalWorldY, double LocalHeight, bool HasLocal, Func<double, double, (object Who, double Height)?> CharacterAt, Func<double, double, (double Height, double Size)?> ThingAt, Func<double, double, bool> SomethingAt, Action Animate, double Gravity = 2);

/// <summary>One tick of a projectile.</summary>
public static class ProjectileStep
{
    /// <summary>The animation step a fall speed gives, from zero when rising fast to six when falling fast.</summary>
    public static int Tier(double speed) => speed >= 0.8 ? 0 : speed >= 0.5 ? 1 : speed >= 0.2 ? 2 : speed >= -0.2 ? 3 : speed >= -0.6 ? 4 : speed >= -1.2 ? 5 : 6;

    /// <summary>Takes the facing from the heading (a quarter each way around the right, down, left and up, the facing three outside forty five to three hundred fifteen degrees), moves along the heading by the horizontal speed (one when flat); a flat one is out when its spot with one and a half across and two down leaves the level (or minus sixty four to a hundred twenty eight when the editor looks), any other falls by a tenth a tick (its height being set to the ground, asked of the projectile itself, plus its fall speed) and is out when it then sinks to that ground (which depends on the height just set) or the ground is above a hundred seventy; the frame is advanced when the part it hangs on allows and it has not reached the tier its fall speed gives; then, while still in, it strikes the local player, the character at its spot (other than its owner) or a thing there when it is within one below to three above their height (and within two tiles of the local player), and a flat one stops at something standing there while the ground is no higher than three; true when it is out or has struck (original 0x57325C).</summary>
    public static bool Step(Projectile projectile, StrikeWorld world)
    {
        int degrees = Coordinates.Floor(projectile.Heading * 180.0 / Math.PI);
        projectile.Kind = degrees < 45 || degrees >= 315 ? 3 : degrees >= 225 ? 2 : degrees >= 135 ? 1 : 0;
        double speed = projectile.Flat ? 1.0 : projectile.HorizontalSpeed;
        projectile.X += Math.Cos(projectile.Heading) * speed;
        projectile.Y -= Math.Sin(projectile.Heading) * speed;
        bool gone;
        if (projectile.Flat)
        {
            projectile.VerticalSpeed = 0;
            double x = projectile.X + 1.5, y = projectile.Y + 2.0;
            gone = world.EditorView ? !(x >= -64.0 && x < 128.0 && y >= -64.0 && y < 128.0) : !(x >= 0.0 && x < 64.0 && y >= 0.0 && y < 64.0);
        }
        else
        {
            projectile.VerticalSpeed -= world.Gravity / 20.0;
            double before = world.Ground(projectile);
            projectile.Height = before + projectile.VerticalSpeed;
            gone = (projectile.VerticalSpeed < 0 && before + projectile.VerticalSpeed + 0.1 <= world.Ground(projectile)) || world.Ground(projectile) > 170.0;
        }
        if (!projectile.HasParent || Tier(projectile.VerticalSpeed) > projectile.Frame) world.Animate();
        double height = world.Ground(projectile);
        if (!gone && world.HasLocal && !projectile.FromLocal)
        {
            double dx = projectile.LevelColumn * 64 + projectile.X - world.LocalWorldX, dy = projectile.LevelRow * 64 + projectile.Y - world.LocalWorldY;
            gone = Math.Abs(dx) < 2.0 && Math.Abs(dy) < 2.0 && world.LocalHeight - 1.0 <= height && height <= world.LocalHeight + 3.0;
        }
        if (!gone && world.CharacterAt(projectile.X + 1.5, projectile.Y + 2.0) is { } character && !ReferenceEquals(character.Who, projectile.Owner))
            gone = character.Height - 1.0 <= height && height <= character.Height + 3.0;
        if (!gone && world.ThingAt(projectile.X + 1.5, projectile.Y + 2.0) is { } thing)
            gone = thing.Height - 1.0 <= height && height <= thing.Height + thing.Size / 16.0;
        if (!gone && projectile.Flat && world.Ground(projectile) <= 3.0) gone = world.SomethingAt(projectile.X + 1.5, projectile.Y + 2.0);
        return gone;
    }
}

/// <summary>A shape or text a level holds, as its message sets it (the object made at 0x561C54).</summary>
public sealed class LevelOverlay
{
    public int Number, Layer, Mode;
    public object? Owner;
    public double X, Y, Height;
    public bool HeightSet, HeightFixed;
    public int ClipLeft, ClipTop, ClipWidth, ClipHeight;
    public double Red, Green, Blue, Alpha, Strength;
    public int Level;
    public int CellColumn, CellRow;
}

/// <summary>Reading the message that sets a level's overlays.</summary>
public static class OverlayMessage
{
    private static int Next(string text, int at) => at < text.Length ? text[at] - 32 : 0;

    /// <summary>The body is a run of records, each a number (a character less forty two) followed by properties: a leading record of minus one (taken once) means every overlay not named is dropped at the end; each property is a code from zero to eight and its value: 0 a counted text (empty removes the overlay, else the overlay is made if needed, placed at the owner's height and given the text), 3 the layer less one, 1 and 2 the place (in twos of tiles from the layer ten up, else in halves of a tile from the owner's corner), 7 the height less fifty (and marks it set and fixed), 4 the clip (zero clears; one reads two numbers of fourteen bits then two of seven, kept to 0x3E80 and 0xDC), 5 four values in two hundredths for the colour, 6 the strength in tenths and 8 the level, the last three telling the overlay to refresh; reading stops at a code of ten or more (original 0x5687A4).</summary>
    public static void Apply(string body, int ownerColumn, int ownerRow, object owner, List<LevelOverlay> overlays, double ownerHeight, Action<LevelOverlay, string> setText, Action<LevelOverlay> changed)
    {
        bool first = true, replace = false;
        List<LevelOverlay> named = new();
        while (body.Length > 0)
        {
            int number = body[0] - 10 - 32;
            if (number == -1 && first)
            {
                replace = true;
                first = false;
                body = body[1..];
                continue;
            }
            first = false;
            body = body[1..];
            if (body.Length == 0) break;
            LevelOverlay? overlay = overlays.FirstOrDefault(item => item.Number == number);
            while (body.Length > 0)
            {
                int code = body[0] - 32;
                if (code >= 10) break;
                if (body.Length < 2)
                {
                    body = "";
                    break;
                }
                int used = 1;
                switch (code)
                {
                    case 0:
                    {
                        used = Math.Max(Next(body, 1), 0);
                        string text = body.Substring(2, Math.Min(used, body.Length - 2));
                        used++;
                        if (text.Length == 0)
                        {
                            if (overlay is not null) overlays.Remove(overlay);
                            overlay = null;
                            break;
                        }
                        if (overlay is null)
                        {
                            overlay = new LevelOverlay { Owner = owner, Number = number, Height = ownerHeight };
                            overlays.Add(overlay);
                        }
                        setText(overlay, text);
                        named.Add(overlay);
                        break;
                    }
                    case 3:
                        if (overlay is not null) overlay.Layer = Next(body, 1) - 1;
                        break;
                    case 1 or 2:
                        if (overlay is null) break;
                        double v;
                        if (overlay.Layer >= 10)
                        {
                            v = Next(body, 1) * 2;
                            if (code == 1) overlay.X = v; else overlay.Y = v;
                        }
                        else
                        {
                            v = Next(body, 1) / 2.0;
                            if (code == 1) overlay.X = ownerColumn * 64 + v; else overlay.Y = ownerRow * 64 + v;
                        }
                        break;
                    case 7:
                        if (overlay is null) break;
                        overlay.Height = Next(body, 1) - 0x32;
                        overlay.HeightSet = overlay.HeightFixed = true;
                        break;
                    case 4:
                        if (overlay is null) break;
                        int kind = Next(body, 1);
                        if (kind == 0) overlay.ClipLeft = overlay.ClipTop = overlay.ClipWidth = overlay.ClipHeight = 0;
                        else if (kind == 1)
                        {
                            used = 7;
                            if (body.Length < 8) break;
                            overlay.ClipLeft = Math.Clamp((Next(body, 2) << 7) + Next(body, 3), 0, 0x3E80);
                            overlay.ClipTop = Math.Clamp((Next(body, 4) << 7) + Next(body, 5), 0, 0x3E80);
                            overlay.ClipWidth = Math.Clamp(Next(body, 6), 0, 0xDC);
                            overlay.ClipHeight = Math.Clamp(Next(body, 7), 0, 0xDC);
                        }
                        break;
                    case 5:
                        if (overlay is null) break;
                        used = 4;
                        if (body.Length < 5) break;
                        overlay.Red = Next(body, 1) / 200.0;
                        overlay.Green = Next(body, 2) / 200.0;
                        overlay.Blue = Next(body, 3) / 200.0;
                        overlay.Alpha = Next(body, 4) / 200.0;
                        if (overlay.Mode == 0) changed(overlay);
                        break;
                    case 6:
                        if (overlay is null) break;
                        overlay.Strength = Next(body, 1) / 10.0;
                        if (overlay.Mode == 0) changed(overlay);
                        break;
                    case 8:
                        if (overlay is null) break;
                        overlay.Level = Next(body, 1);
                        if (overlay.Mode == 0) changed(overlay);
                        break;
                }
                body = body[Math.Min(used + 1, body.Length)..];
            }
        }
        if (replace)
            for (int at = overlays.Count - 1; at >= 0; at--)
                if (!named.Contains(overlays[at])) overlays.RemoveAt(at);
    }
}

/// <summary>Writing the own player's shared pictures, the weapons' numbers under 200: changes since the last report, and everything again every hundredth time (original 0x540B08, 0x563104).</summary>
public sealed class OverlayReport
{
    private const int Shared = 200, Again = 100, LayerBase = 33, NumberBase = 42, ScreenLayers = 10;
    private const string NoClip = " ";
    private static readonly string Plain = new((char)232, 4), Unzoomed = ((char)42).ToString();
    private readonly record struct Shown(string Image, double X, double Y, int Layer, string Clip, string Colour, string Zoom, int Mode);
    private readonly List<(int Number, Shown Now)> _sent = new();
    private int _countdown;

    public string Write(IEnumerable<NpcScriptHost> weapons)
    {
        List<(int Number, Shown Now)> current = new();
        foreach (NpcScriptHost host in weapons)
            foreach (int number in host.Images.Keys)
                if (number is >= 0 and < Shared && current.All(item => item.Number != number)) current.Add((number, Read(host, number)));
        if (_sent.Count == 0 && current.Count > 0) _countdown = 0;
        bool full = --_countdown < 0;
        if (full) _countdown = Again;
        System.Text.StringBuilder message = new(full ? ")" : "");
        if (!full)
            foreach ((int number, Shown last) in _sent)
            {
                int at = current.FindIndex(item => item.Number == number);
                string changes = at < 0 ? "  " : Properties(current[at].Now, last);
                if (changes.Length > 0) message.Append((char)(number + NumberBase)).Append(changes);
            }
        foreach ((int number, Shown now) in current)
            if (full || _sent.All(item => item.Number != number)) message.Append((char)(number + NumberBase)).Append(Properties(now, null));
        _sent.Clear();
        _sent.AddRange(current);
        return message.ToString();
    }

    private static Shown Read(NpcScriptHost host, int number)
    {
        (string picture, double x, double y) = host.Images[number];
        string image = host.ImageAnimations.TryGetValue(number, out OnlinePlayer? figure) ? $"&{figure.Direction},{figure.Gani}"
            : host.ImagePolygons.TryGetValue(number, out IReadOnlyList<double>? places) ? "#2" + string.Concat(places.Select(place => "," + (Math.Round(place * 16) / 16).ToString(System.Globalization.CultureInfo.InvariantCulture)))
            : host.ImageTexts.TryGetValue(number, out string? text) ? "@" + text : picture;
        string clip = host.ImageParts.TryGetValue(number, out var part) && part.Width > 0 && part.Height > 0
            ? new string(new[] { '!', (char)(32 + (part.X >> 7 & 127)), (char)(32 + (part.X & 127)), (char)(32 + (part.Y >> 7 & 127)), (char)(32 + (part.Y & 127)), (char)(32 + Math.Min(part.Width, 220)), (char)(32 + Math.Min(part.Height, 220)) }) : NoClip;
        (byte red, byte green, byte blue) = host.ImageColours.TryGetValue(number, out var colour) ? colour : ((byte)255, (byte)255, (byte)255);
        double alpha = host.ImageAlpha.TryGetValue(number, out double solid) ? solid : 1;
        string colours = new(new[] { (char)(32 + Math.Round(red / 255.0 * 200)), (char)(32 + Math.Round(green / 255.0 * 200)), (char)(32 + Math.Round(blue / 255.0 * 200)), (char)(32 + Math.Round(alpha * 200)) });
        double zoom = host.ImageZoom.TryGetValue(number, out double times) ? times : 1;
        return new(image, x, y, host.ImageLayers.TryGetValue(number, out int layer) ? layer : 1, clip, colours, ((char)(32 + Math.Min(Math.Round(zoom * 10), 200))).ToString(), host.ImageModes.GetValueOrDefault(number));
    }

    private static string Properties(Shown now, Shown? last)
    {
        System.Text.StringBuilder text = new();
        if (last?.Image != now.Image) text.Append(' ').Append((char)(32 + Math.Min(now.Image.Length, 223))).Append(now.Image.AsSpan(0, Math.Min(now.Image.Length, 223)));
        if (now.Layer != (last?.Layer ?? 1)) text.Append('#').Append((char)(LayerBase + now.Layer));
        if (last is not { } was || Math.Round(was.X * 2) != Math.Round(now.X * 2)) text.Append('!').Append(Place(now.X, now.Layer));
        if (last is not { } held || Math.Round(held.Y * 2) != Math.Round(now.Y * 2)) text.Append('"').Append(Place(now.Y, now.Layer));
        if (now.Clip != (last?.Clip ?? NoClip)) text.Append('$').Append(now.Clip);
        if (now.Colour != (last?.Colour ?? Plain)) text.Append('%').Append(now.Colour);
        if (now.Zoom != (last?.Zoom ?? Unzoomed)) text.Append('&').Append(now.Zoom);
        if (last is null && now.Mode != 0) text.Append('(').Append((char)(32 + now.Mode));
        return text.ToString();
    }

    private static char Place(double value, int layer) => (char)(32 + (layer >= ScreenLayers ? Math.Round(Math.Clamp(value, 0, 440) / 2) : Math.Round(Math.Clamp(value, -2, 64) * 2)));
}

/// <summary>A level or player the removal of a thing has to clear it from: the lists it may be in, and the things it owns that point back at it.</summary>
public sealed class ThingHolder
{
    public ICollection<object>? Things, Carried;
    public List<(object Owner, Action Free)>? Owned;
}

/// <summary>Forgetting a thing everywhere.</summary>
public static class ThingForget
{
    /// <summary>Takes the thing out of the global list, then for each level out of its two lists and its owned entries that name it, for each player out of their two lists; for each player whose current thing is it, that is cleared, the name reset and the weapon list's entry made from it removed, and the two selections kept inside the weapon list (the fix is given the last place when the list is no longer than the selection's limit, else minus one for the routine's default); any other holder pointing at it is cleared, it is taken out of every list through the object removal and its own world is cleared (original 0x541E88).</summary>
    public static void Run(object thing, ICollection<object> global, IEnumerable<ThingHolder> levels, IEnumerable<ThingHolder> players, IEnumerable<(Func<object?> Current, Action Clear, Action ResetName, ICollection<OwnedWeapon> Weapons, int FirstLimit, int SecondLimit, Action<int> FixFirst, Action<int> FixSecond)> owners, IEnumerable<(Func<object?> Current, Action Clear)> holders, Action<object> removal, Action clearWorld)
    {
        global.Remove(thing);
        foreach (ThingHolder level in levels)
        {
            level.Things?.Remove(thing);
            level.Carried?.Remove(thing);
            if (level.Owned is { } owned)
                for (int at = 0; at < owned.Count;)
                    if (ReferenceEquals(owned[at].Owner, thing))
                    {
                        owned[at].Free();
                        owned.RemoveAt(at);
                    }
                    else at++;
        }
        foreach (ThingHolder player in players)
        {
            player.Things?.Remove(thing);
            player.Carried?.Remove(thing);
        }
        foreach ((Func<object?> current, Action clear, Action resetName, ICollection<OwnedWeapon> weapons, int firstLimit, int secondLimit, Action<int> fixFirst, Action<int> fixSecond) in owners)
        {
            if (ReferenceEquals(current(), thing))
            {
                clear();
                resetName();
            }
            OwnedWeapon? made = weapons.FirstOrDefault(weapon => ReferenceEquals(weapon.Source, thing));
            if (made is not null) weapons.Remove(made);
            fixFirst(weapons.Count <= firstLimit ? weapons.Count - 1 : -1);
            fixSecond(weapons.Count <= secondLimit ? weapons.Count - 1 : -1);
        }
        foreach ((Func<object?> current, Action clear) in holders)
            if (ReferenceEquals(current(), thing)) clear();
        removal(thing);
        clearWorld();
    }
}

/// <summary>The little picture a player can show over their head.</summary>
public static class Emoticon
{
    /// <summary>The first name of the list, in its order, that starts "emoticon_" plus the lower case character, or nothing (original 0x52BD70).</summary>
    public static string? Choose(char key, IEnumerable<string> names)
    {
        string prefix = "emoticon_" + char.ToLowerInvariant(key);
        return names.FirstOrDefault(name => WireValues.FileName(name).StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Puts the picture over the player: when the player's features allow it (bit 0x1000), the overlay is made if there is none, owned by the player and given the name, placed at the player's cell corner plus the head offsets, at the player's height with the height marked set, its state cleared, and the player's emoticon timer set to fifty (original 0x52BE8C).</summary>
    public static LevelOverlay? Show(int features, LevelOverlay? existing, object player, string name, int column, int row, double offsetX, double offsetY, double height, Action<LevelOverlay, string> setPicture, out int timer)
    {
        timer = 0;
        if ((features & 0x1000) <= 0) return existing;
        LevelOverlay overlay = existing ?? new LevelOverlay();
        overlay.Owner = player;
        setPicture(overlay, name);
        overlay.X = column * 64 + offsetX;
        overlay.Y = row * 64 + offsetY;
        overlay.Height = height;
        overlay.HeightSet = true;
        overlay.Mode = 0;
        timer = 0x32;
        return overlay;
    }
}

/// <summary>Getting off what a player carries or rides.</summary>
public static class Dismount
{
    private static readonly (double X, double Y)[] Steps = { (0, -2), (-2, 0), (0, 2), (2, 0) };

    /// <summary>With something carried and a level: when asked to discard it, it is simply let go; otherwise it is put at the player's place, given the player's slot and level, added to the level's list when missing and, when connected, announced; then the player's link number is made minus one and the carried thing cleared; when the player can then move, a direction of nothing or more sets their facing and moves them two tiles that way (up, left, down, right) before the animation is reset (original 0x532024).</summary>
    public static void Run(bool hasCarried, bool hasLevel, bool discard, int direction, bool canMove, Action<bool> drop, Action<double, double> move, Action<int> face, double x, double y, Action<double, double> moveTo, Action resetAnimation)
    {
        if (!hasCarried || !hasLevel) return;
        drop(discard);
        if (!canMove) return;
        if (direction >= 0)
        {
            face(direction);
            moveTo(x + Steps[direction].X, y + Steps[direction].Y);
        }
        resetAnimation();
    }
}

/// <summary>Things a player touches with their front.</summary>
public static class FrontTouch
{
    private static readonly (double X, double Y)[] First = { (1.05, 0.5), (0.0, 2.45), (1.95, 3.5), (3.0, 1.55) };
    private static readonly (double X, double Y)[] Second = { (1.95, 0.5), (0.0, 1.55), (1.05, 3.5), (3.0, 2.45) };

    /// <summary>For the spot a facing (up, left, down, right) reaches with each of its two feelers, the things found at the first and then those at the second not already found are put together; each of them whose touching flag (+0x2B9) is not set is told it was touched; then every thing of the game has its flag set when it is among those found (original 0x53389C).</summary>
    public static void Run<T>(int facing, double x, double y, Func<double, double, IReadOnlyList<T>> thingsAt, Func<T, bool> touching, Action<T> touched, IEnumerable<T> everything, Action<T, bool> setTouching)
    {
        List<T> found = new(thingsAt(x + First[facing].X, y + First[facing].Y));
        foreach (T thing in thingsAt(x + Second[facing].X, y + Second[facing].Y))
            if (!found.Contains(thing)) found.Add(thing);
        foreach (T thing in found)
            if (!touching(thing)) touched(thing);
        foreach (T thing in everything) setTouching(thing, found.Contains(thing));
    }
}

/// <summary>A level and where it lies on the map, as the spot test needs it.</summary>
public sealed record SpotLevel(object Identity, int Column, int Row, bool IsMapLevel, IReadOnlyList<SpotLevel?> Neighbours);

/// <summary>Whether a spot is taken.</summary>
public static class SpotBlocked
{
    /// <summary>With a level and the thing's own level: the thing's blocking flag is raised and the re-entry guard set while the test runs; when the thing's level is the one given as the map's the spot is looked up in the neighbour (of nine, column by column) whose column and row are those of the spot in sixty fours, else in the thing's level itself, each time as a spot relative to that level's corner; afterwards, when nothing blocked, the thing may block (its flag +0x1FC) and shares the level's group, the second test of the levels decides (original 0x55F7BC).</summary>
    public static bool Test(SpotLevel? level, SpotLevel? ownerLevel, bool mapIsOwners, double x, double y, bool thingMayBlock, bool sameGroup, Func<SpotLevel, double, double, bool> blockedIn, Func<bool> secondTest)
    {
        if (level is null || ownerLevel is null) return false;
        bool blocked = false;
        if (mapIsOwners)
        {
            int column = Coordinates.Floor(x / 64.0), row = Coordinates.Floor(y / 64.0);
            foreach (SpotLevel? near in level.Neighbours)
                if (near is not null && near.Column == column && near.Row == row)
                {
                    if (blockedIn(near, x - near.Column * 64, y - near.Row * 64)) blocked = true;
                    break;
                }
        }
        else if (blockedIn(ownerLevel, x - ownerLevel.Column * 64, y - ownerLevel.Row * 64)) blocked = true;
        if (!blocked && thingMayBlock && sameGroup && secondTest()) blocked = true;
        return blocked;
    }
}

/// <summary>Starting to grab or lift.</summary>
public static class GrabStart
{
    /// <summary>What starting a grab does: nothing unless the player can act, is not in state ten without carrying anything, has a value in the lean slot and is not already in state thirteen; otherwise the flag +0x1DC is cleared, the state becomes thirteen (and the slot is kept for the link) when it was six, can lift and has no link yet, else six, and the animation is the third name when carrying, the fourth when it has just become state thirteen and the first otherwise (of the table at 0x592694, indices five, six and four) (original 0x52FBE0).</summary>
    public static (int State, bool KeepSlot, int AnimationIndex)? Run(bool canAct, int state, bool carrying, bool hasLean, bool canLift, int link)
    {
        if (!canAct || (state == 10 && !carrying) || !hasLean || state == 13) return null;
        bool toThirteen = state == 6 && canLift && link < 0;
        int animation = carrying ? 5 : toThirteen ? 6 : 4;
        return (toThirteen ? 13 : 6, toThirteen, animation);
    }
}

/// <summary>One leg of a thing's queued movement.</summary>
public sealed class PathStep
{
    public double StartX, StartY, DeltaX, DeltaY, EndX, EndY, Speed, Extra;
    public bool Done;
    public int Kind;
}

/// <summary>Queueing movement for a thing.</summary>
public static class PathQueue
{
    /// <summary>When not told to start from the given place, the place is the thing's own plus every queued leg's deltas; a leg of kind with its two low bits zero, or of one a distance (across plus down) of more than the limit (five, read from 0x55F160) from the thing when they are one, or any when a hundred are queued, first clears the queue and puts the thing at the place; then the leg is made with its end the place plus its deltas, not done, and queued (original 0x55F018).</summary>
    public static PathStep Add(List<PathStep> queue, double thingX, double thingY, bool fromGivenPlace, double x, double y, double deltaX, double deltaY, double speed, double extra, int kind, double limit, Action<double, double> clearAndPlace)
    {
        if (!fromGivenPlace)
        {
            x = thingX;
            y = thingY;
            foreach (PathStep step in queue)
            {
                x += step.DeltaX;
                y += step.DeltaY;
            }
        }
        bool reset = (kind & 3) == 0;
        if ((kind & 3) == 1 && Math.Abs(x - thingX) + Math.Abs(y - thingY) > limit) reset = true;
        if (queue.Count >= 100) reset = true;
        if (reset)
        {
            queue.Clear();
            clearAndPlace(x, y);
        }
        PathStep made = new() { StartX = x, StartY = y, DeltaX = deltaX, DeltaY = deltaY, EndX = x + deltaX, EndY = y + deltaY, Speed = speed, Extra = extra, Kind = kind };
        queue.Add(made);
        return made;
    }
}

/// <summary>Moving a thing along its queued legs.</summary>
public static class PathAdvance
{
    private const double TickTime = 0.05, Finished = 0.0001;
    private const int Turns = 0x10, StopsAtWater = 0x20, StopsAtWalls = 4;

    /// <summary>One tick of the first leg: it starts at its start, covers an equal share of what is left for each remaining twentieth of a second, turns the thing the way it goes when the kind asks, and ends at its end (original 0x55F164; a leg of kind 0x40 then sets a player's numbered animation: idle when it stopped or the queue ran out, walkslow under half a tile a tick, else walk).</summary>
    public static void Run(List<PathStep> queue, Func<(double X, double Y)> place, Action<double, double> move, Action<int> face, Func<double, double, int, bool>? water = null, Func<double, double, int, bool>? wall = null, Action<int>? animate = null)
    {
        if (queue.Count == 0) return;
        (double X, double Y) before = place();
        PathStep leg = queue[0];
        if (!leg.Done)
        {
            move(leg.StartX, leg.StartY);
            leg.Done = true;
        }
        int ticks = Coordinates.Floor(leg.Speed / TickTime);
        if (ticks <= 0) leg.Speed = 0;
        else
        {
            double across = leg.DeltaX / ticks, down = leg.DeltaY / ticks;
            if ((leg.Kind & Turns) != 0) face(Math.Abs(across) > Math.Abs(down) ? across < 0 ? 1 : 3 : down < 0 ? 0 : 2);
            (double X, double Y) at = place();
            int way = Math.Abs(across) > Math.Abs(down) ? across < 0 ? 1 : 3 : down < 0 ? 0 : 2;
            if ((leg.Kind & StopsAtWater) != 0 && water?.Invoke(at.X + across, at.Y + down, way) == true || (leg.Kind & StopsAtWalls) != 0 && wall?.Invoke(at.X + across, at.Y + down, way) == true)
            {
                queue.Clear();
                Animated(leg, queue, before, place(), animate);
                return;
            }
            move(at.X + across, at.Y + down);
            leg.DeltaX -= across;
            leg.DeltaY -= down;
            leg.Speed -= TickTime;
        }
        if (leg.Speed < Finished)
        {
            move(leg.EndX, leg.EndY);
            queue.RemoveAt(0);
        }
        Animated(leg, queue, before, place(), animate);
    }

    private static void Animated(PathStep leg, List<PathStep> queue, (double X, double Y) before, (double X, double Y) after, Action<int>? animate)
    {
        if ((leg.Kind & 0x40) == 0 || animate is null) return;
        (double movedX, double movedY) = (Math.Abs(before.X - after.X), Math.Abs(before.Y - after.Y));
        animate(queue.Count == 0 || movedX < Finished && movedY < Finished ? 0 : movedX < 0.5 && movedY < 0.5 ? 2 : 1);
    }
}

/// <summary>Telling the server what changed about a thing.</summary>
public static class ThingChangeSync
{
    /// <summary>For a thing with a number above nothing that the game is not holding back: with no earlier snapshot the current lines are kept; otherwise the lines that differ from the earlier ones are put together, and when any, property seventeen is added and the text sent when connected; the current lines then replace the snapshot, which is returned (original 0x55A7F8).</summary>
    public static IReadOnlyList<string>? Run(int number, bool heldBack, IReadOnlyList<string>? snapshot, IReadOnlyList<string> current, Func<string> propertySeventeen, bool connected, Action<string> send)
    {
        if (number <= 0 || heldBack) return snapshot;
        if (snapshot is null) return current;
        string changed = "";
        for (int at = 0; at < current.Count; at++)
            if (at >= snapshot.Count || snapshot[at] != current[at]) changed += current[at];
        if (changed.Length > 0)
        {
            changed += propertySeventeen();
            if (connected) send(changed);
        }
        return current;
    }
}

/// <summary>What a thing riding on another keeps of it.</summary>
public sealed class RideOffset
{
    public double OffsetX, OffsetY;
    public int Number = -1;
}

/// <summary>Putting a player or thing on a carrier.</summary>
public static class RideAttach
{
    /// <summary>Nothing without a carrier or when it is the one already carrying; otherwise the old carrier is left, the thing takes the carrier's cell, a player's map move is tried first and the places of the globals used when it moved, the thing joins the carrier's list when not in it, and its offset is the carrier's own when it was riding this carrier's number (its place added to the carrier's), else the difference between its place and the carrier's; its place is set again, the carrier's helper made when it has none, and a player is announced and its state broadcast while another thing joins the helper's list (original 0x5666A8).</summary>
    public static void Run<T>(T? carrier, T? current, RideOffset ride, int carrierNumber, double thingX, double thingY, double carrierX, double carrierY, bool isPlayer, Action leaveCurrent, Action takeCarrierCell, Func<bool> mapMove, Action placeFromGlobals, Action<T> join, Action<double, double> setPlace, Action makeHelper, Action announce, Action broadcast, Action joinHelper) where T : class
    {
        if (carrier is null || ReferenceEquals(carrier, current)) return;
        if (current is not null) leaveCurrent();
        takeCarrierCell();
        if (isPlayer && mapMove()) placeFromGlobals();
        join(carrier);
        if (ride.Number == carrierNumber)
        {
            ride.OffsetX = thingX;
            ride.OffsetY = thingY;
            setPlace(carrierX + ride.OffsetX, carrierY + ride.OffsetY);
        }
        else
        {
            ride.OffsetX = thingX - carrierX;
            ride.OffsetY = thingY - carrierY;
            setPlace(thingX, thingY);
        }
        makeHelper();
        if (isPlayer)
        {
            announce();
            broadcast();
        }
        else joinHelper();
    }
}

/// <summary>Putting an overlay in a draw list.</summary>
public static class OverlayCollect
{
    /// <summary>With a list: an overlay of mode four hands its work to its child (none: nothing), which is given the overlay's height, marked set, put in the cell its place falls in (the place divided by sixty four and rounded) and given the place less that cell's corner and the overlay's layer, and collects itself; any other overlay is added to the list itself (original 0x562B58).</summary>
    public static void Add(List<LevelOverlay>? list, LevelOverlay overlay, LevelOverlay? child, Action<LevelOverlay, List<LevelOverlay>> collectChild)
    {
        if (list is null) return;
        if (overlay.Mode == 4)
        {
            if (child is null) return;
            child.Height = overlay.Height;
            child.HeightSet = true;
            child.CellColumn = Coordinates.Floor(overlay.X / 64.0);
            child.CellRow = Coordinates.Floor(overlay.Y / 64.0);
            child.X = overlay.X - (child.CellColumn << 6);
            child.Y = overlay.Y - (child.CellRow << 6);
            child.Layer = overlay.Layer;
            collectChild(child, list);
        }
        else list.Add(overlay);
    }
}

/// <summary>Gathering a player's drawn overlays.</summary>
public static class PlayerOverlays
{
    /// <summary>The player's own overlays are added first; then, for each weapon that has an object, each overlay of that object's list is added; then the player's emoticon overlay when it has one; and in game kind two with an extra overlay holder, each of its overlays (original 0x52A640).</summary>
    public static void Collect<T>(List<T> into, Action<List<T>> addOwn, IEnumerable<IEnumerable<T>?> weaponOverlays, T? emoticon, int gameKind, IEnumerable<T>? extra, Action<List<T>, T> add) where T : class
    {
        addOwn(into);
        foreach (IEnumerable<T>? overlays in weaponOverlays)
            if (overlays is not null)
                foreach (T overlay in overlays) add(into, overlay);
        if (emoticon is not null) into.Add(emoticon);
        if (gameKind == 2 && extra is not null)
            foreach (T overlay in extra) add(into, overlay);
    }
}

/// <summary>Picking something up to carry it.</summary>
public static class GrabCarry
{
    private static readonly (double X, double Y)[] Reach = { (1.5, 0.5), (0.0, 2.0), (1.5, 3.5), (3.0, 2.0) };

    /// <summary>Only when the player is not blocked, is in state zero, one or ten, carries nothing, has a level and is not held back: the picture under the spot a facing reaches (up, left, down, right; from the table at 0x591AF4: one and a half across and half a tile down, none across and two down, one and a half and three and a half, three and two) is found in the level's list and taken from it; true then (original 0x531EA4, the choice of what is carried and its place being the caller's).</summary>
    public static bool Run(bool blocked, int state, bool carrying, bool hasLevel, bool heldBack, int facing, double x, double y, Func<double, double, int> pictureAt, Action<int> take)
    {
        if (blocked || (state != 0 && state != 10 && state != 1) || carrying || !hasLevel || heldBack) return false;
        int index = pictureAt(x + Reach[facing].X, y + Reach[facing].Y);
        if (index < 0) return false;
        take(index);
        return true;
    }
}

/// <summary>A thing carrying others, as the draw gathering sees it.</summary>
public sealed class CarrierDraw<T> where T : class
{
    public IEnumerable<Action<List<T>>> ChildOverlays = Array.Empty<Action<List<T>>>();
    public bool ShowsItself;
    public Action<List<T>> AddSelf = _ => { };
    public bool HasCarriedLevel;
    public Action<List<T>> CollectCarriedLevel = _ => { };
    public Action<IList<T>, int> SetLayersFrom = (_, _) => { };
    public int Layer, Column, Row;
    public IEnumerable<(Action<List<T>> Collect, Action<int, int, int> Set, bool IsEditorNpc, bool IsLocal)> Riders = Array.Empty<(Action<List<T>>, Action<int, int, int>, bool, bool)>();
}

/// <summary>Gathering what a thing and what it carries draw.</summary>
public static class CarrierCollect
{
    /// <summary>Each of the thing's child overlays adds itself; unless the thing shows itself (the flag +0x8C) or the game kind is two nothing more; otherwise the thing adds itself, what it carries in a level of its own is gathered and everything that came from it is put one layer above the thing, and each rider (when only the fixed parts are not wanted, or the rider is an editor thing) other than the local player adds itself, takes the layer above the thing's and its cell (original 0x55F950).</summary>
    public static void Run<T>(List<T>? into, CarrierDraw<T> carrier, int gameKind, bool fixedOnly) where T : class
    {
        if (into is null) return;
        foreach (Action<List<T>> child in carrier.ChildOverlays) child(into);
        if (!carrier.ShowsItself && gameKind != 2) return;
        carrier.AddSelf(into);
        if (carrier.HasCarriedLevel)
        {
            int before = into.Count;
            carrier.CollectCarriedLevel(into);
            carrier.SetLayersFrom(into, before);
        }
        foreach ((Action<List<T>> collect, Action<int, int, int> set, bool isEditorNpc, bool isLocal) in carrier.Riders)
        {
            if (fixedOnly && !isEditorNpc) continue;
            if (!isLocal) collect(into);
            set(carrier.Layer + 1, carrier.Column, carrier.Row);
        }
    }
}

/// <summary>A piece of a picture sheet: its size and where it starts on the sheet.</summary>
public readonly record struct SheetPiece(int Width, int Height, int Left, int Top);

/// <summary>One placed piece of a thing, with the piece it shows.</summary>
public sealed class PlacedPiece
{
    public int X, Y;
    public SheetPiece? Piece;
}

/// <summary>What the pixel test of a thing asks of it.</summary>
public sealed class PixelSource
{
    public int Kind;
    public SheetPiece? Frame;
    public bool Grouped;
    public IReadOnlyList<(PixelSource Child, int X, int Y)> Children = Array.Empty<(PixelSource, int, int)>();
    public IReadOnlyList<PlacedPiece> Pieces = Array.Empty<PlacedPiece>();
    public bool HasLook;
    public Func<SheetPiece, Func<int, int, bool>?> Opaque = _ => null;
}

/// <summary>Whether a spot of a thing's picture is not transparent.</summary>
public static class PixelHit
{
    /// <summary>True unless a picture the thing shows is transparent at the spot (x and y counted from the thing's corner): a thing of the first kind looks at its current piece (when the spot is inside it); one without a kind but with a look looks at every child with the child's place taken off when the look is grouped, otherwise at each placed piece that covers the spot, the caller giving no pieces when the thing's look index is out of range (original 0x572FAC).</summary>
    public static bool Test(PixelSource thing, int x, int y)
    {
        if (thing.Kind != 0)
        {
            if (thing.Kind != 1 || thing.Frame is not { } frame || x < 0 || y < 0 || x >= frame.Width || y >= frame.Height) return true;
            return thing.Opaque(frame) is not { } test || test(frame.Left + x, frame.Top + y);
        }
        if (!thing.HasLook) return true;
        if (thing.Grouped)
        {
            foreach ((PixelSource child, int left, int top) in thing.Children) if (!Test(child, x - left, y - top)) return false;
            return true;
        }
        foreach (PlacedPiece placed in thing.Pieces)
        {
            if (placed.Piece is not { } piece || placed.X > x || placed.Y > y || placed.X + piece.Width <= x || placed.Y + piece.Height <= y) continue;
            if (thing.Opaque(piece) is { } test && !test(x - placed.X + piece.Left, y - placed.Y + piece.Top)) return false;
        }
        return true;
    }
}

/// <summary>A thing lying in a level that can be picked up by touching its place.</summary>
public sealed class LyingThing
{
    public bool Present;
    public double X, Y;
    public int Held;
}

/// <summary>What picking something up in front of the player asks of the game.</summary>
public sealed class LiftContext
{
    public double OwnX, OwnY;
    public int Direction, Strength;
    public bool HasLevel, InOwnLevel;
    public Func<int, int, int> TileAt = (_, _) => 0;
    public IReadOnlyList<int[,]> Patterns = Array.Empty<int[,]>();
    public IReadOnlyList<int> PatternHeld = Array.Empty<int>();
    public Action<int, int, int> ReplaceTiles = (_, _, _) => { };
    public Action<int> SetHeld = _ => { };
    public IList<LyingThing> Lying = new List<LyingThing>();
    public Action<LyingThing> TakeLying = _ => { };
    public Func<double, double, object?> FindThing = (_, _) => null;
    public Func<object, bool> Liftable = _ => false;
    public Action<object> Lift = _ => { };
}

/// <summary>Picking up what is in front of the player.</summary>
public static class LiftFront
{
    private static readonly (double X, double Y)[] Reach = { (1.5, 0), (-0.5, 2), (1.5, 4), (3.5, 2) };

    /// <summary>The spot in front (the protected place moved by the direction's reach, rounded down) is looked at: inside the level of the player, a two by two group of tiles equal to one of the patterns up to the strength plus one, taken from any of its four corners, is replaced and the held number set from the pattern; otherwise a lying thing whose two by two cell holds the spot is taken; otherwise a liftable thing found at the exact spot is lifted. True when something was taken (original 0x530310).</summary>
    public static bool Run(LiftContext context)
    {
        if (!context.HasLevel) return false;
        (double reachX, double reachY) = Reach[context.Direction & 3];
        int x = Coordinates.Floor(context.OwnX + reachX), y = Coordinates.Floor(context.OwnY + reachY);
        if (x >= 0 && x < 64 && y >= 0 && y < 64)
        {
            if (context.InOwnLevel)
            {
                int tile = context.TileAt(x, y);
                for (int index = 0; index <= context.Strength + 1 && index < context.Patterns.Count; index++)
                    for (int a = 0; a < 2; a++)
                        for (int b = 0; b < 2; b++)
                        {
                            if (context.Patterns[index][a, b] != tile) continue;
                            bool whole = true;
                            for (int column = 0; column < 2; column++)
                                for (int row = 0; row < 2; row++)
                                {
                                    int at = x - a + column, down = y - b + row;
                                    if (at < 0 || at >= 64 || down < 0 || down >= 64 || context.TileAt(at, down) != context.Patterns[index][column, row]) whole = false;
                                }
                            if (!whole) continue;
                            context.ReplaceTiles(index, x - a, y - b);
                            context.SetHeld(context.PatternHeld[index]);
                            return true;
                        }
            }
            for (int at = 0; at < context.Lying.Count; at++)
            {
                LyingThing thing = context.Lying[at];
                if (!thing.Present || x < thing.X || x >= thing.X + 2 || y < thing.Y || y >= thing.Y + 2) continue;
                context.TakeLying(thing);
                context.SetHeld(thing.Held);
                context.Lying.RemoveAt(at);
                return true;
            }
        }
        if (context.FindThing(context.OwnX + reachX, context.OwnY + reachY) is { } found && context.Liftable(found))
        {
            context.Lift(found);
            return true;
        }
        return false;
    }
}

/// <summary>What copying a thing needs.</summary>
public sealed class ThingCopySteps<T> where T : class
{
    public Func<T> Create = () => throw new InvalidOperationException();
    public Action<T> CopyPlace = _ => { };
    public Action<T> CopySize = _ => { };
    public Func<object?> SourceLevel = () => null;
    public Func<object?> GameLevel = () => null;
    public Action<T, object> SetLevel = (_, _) => { };
    public Action<T> Prepare = _ => { };
    public Action<T> CopyProperties = _ => { };
    public Action<T> CopyBounds = _ => { };
    public Action<T> CopyScript = _ => { };
    public Action<T> ClearName = _ => { };
    public bool HasPlayer;
    public Action<T> RunScript = _ => { };
    public Action<bool> SetRunning = _ => { };
    public bool IsMultiplayerKind;
}

/// <summary>Making a copy of a thing.</summary>
public static class ThingCopy
{
    /// <summary>A new thing takes the place and size of the source and, when asked, the level of the source (or the game's current one if the source has none); then its properties, bounds and script, and its name is cleared; when asked and a player exists, the copy's own script is run with the running flag set while the game kind is two (original 0x5586CC).</summary>
    public static T Run<T>(ThingCopySteps<T> steps, bool withLevel) where T : class
    {
        T copy = steps.Create();
        steps.CopyPlace(copy);
        steps.CopySize(copy);
        if (withLevel && (steps.SourceLevel() ?? steps.GameLevel()) is { } level) steps.SetLevel(copy, level);
        steps.Prepare(copy);
        steps.CopyProperties(copy);
        steps.CopyBounds(copy);
        steps.CopyScript(copy);
        steps.ClearName(copy);
        if (withLevel && steps.HasPlayer)
        {
            steps.SetRunning(steps.IsMultiplayerKind);
            steps.RunScript(copy);
            steps.SetRunning(false);
        }
        return copy;
    }
}

/// <summary>An overlay picture of a level as the script text writer sees it.</summary>
public sealed class OverlayLook
{
    public double X, Y, Zoom = 1;
    public int Layer, EffectMode;
    public string Image = "";
    public int PartLeft, PartTop, PartWidth, PartHeight;
    public double Red = 1, Green = 1, Blue = 1, Alpha = 1;
}

/// <summary>Writing the script a thing made from an overlay picture runs.</summary>
public static class OverlayScript
{
    private const string Break = "\u00A7";

    /// <summary>The script for a thing made from an overlay (only for layers below ten): "if (created) {", then "dontblock;", the place as "x = ...;" and "y = ...;", "setimgpart" with the picture and its four numbers when the part has width and height, the layer's draw line (below the player for minus one, over the player for one, over the trees for two, as a light for nine), "setzoomeffect" when the zoom is not one, "seteffectmode" when the mode is not zero, "setcoloreffect" with the four colour factors unless all are one, and the closing brace; lines are joined by the section sign (original 0x563880).</summary>
    public static string Write(OverlayLook look)
    {
        string text = "if (created) {" + Break + "  dontblock;" + Break + "  x = " + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(look.X) + ";" + Break + "  y = " + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(look.Y) + ";" + Break;
        if (look.PartWidth > 0 && look.PartHeight > 0) text += "  setimgpart " + look.Image + "," + look.PartLeft + "," + look.PartTop + "," + look.PartWidth + "," + look.PartHeight + ";" + Break;
        text += look.Layer switch { -1 => "  drawunderplayer;" + Break, 1 => "  drawoverplayer;" + Break, 2 => "  drawovertrees;" + Break, 9 => "  drawaslight;" + Break, _ => "" };
        if (look.Zoom != 1.0) text += "  setzoomeffect " + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(look.Zoom) + ";" + Break;
        if (look.EffectMode != 0) text += "  seteffectmode " + look.EffectMode + ";" + Break;
        if (look.Red != 1.0 || look.Green != 1.0 || look.Blue != 1.0 || look.Alpha != 1.0)
            text += "  setcoloreffect " + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(look.Red) + "," + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(look.Green) + "," + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(look.Blue) + "," + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(look.Alpha) + ";" + Break;
        return text + "}";
    }
}

/// <summary>A part carried by a thing, placed from the thing when the draw list is gathered.</summary>
public sealed class CarriedPart
{
    public int OffsetX, OffsetY, CornerX, CornerY, Layer;
    public double X, Y, Height;
    public bool Shown, Visible;
    public Action<List<object>> Collect = _ => { };
}

/// <summary>Gathering a thing and the parts it carries into a draw list.</summary>
public static class PartsCollect
{
    /// <summary>The thing is added to the list and its own extra collector runs; each part of the first list is put at the thing's place plus its offset in sixteenths, given the thing's height, level corner and layer, marked shown and visible, and collected; when the thing has a look that groups its parts, each part of the second list is the same without taking the layer (original 0x5726E0).</summary>
    public static void Run(object thing, List<object> list, double x, double y, double height, int cornerX, int cornerY, int layer, IReadOnlyList<CarriedPart> parts, bool groupsParts, IReadOnlyList<CarriedPart> groupedParts, Action<List<object>>? own)
    {
        list.Add(thing);
        own?.Invoke(list);
        foreach (CarriedPart part in parts) Place(part, list, x, y, height, cornerX, cornerY, layer, true);
        if (!groupsParts) return;
        foreach (CarriedPart part in groupedParts) Place(part, list, x, y, height, cornerX, cornerY, layer, false);
    }

    private static void Place(CarriedPart part, List<object> list, double x, double y, double height, int cornerX, int cornerY, int layer, bool takeLayer)
    {
        part.X = part.OffsetX / 16.0 + x;
        part.Y = part.OffsetY / 16.0 + y;
        part.Height = height;
        part.Shown = part.Visible = true;
        part.CornerX = cornerX;
        part.CornerY = cornerY;
        if (takeLayer) part.Layer = layer;
        part.Collect(list);
    }
}

/// <summary>A thing that flies and bounces off walls and the player.</summary>
public sealed class BouncingThing
{
    public double X, Y, VelocityX, VelocityY;
    public int Kind, Steps, Counter;
}

/// <summary>The leather ball lying in three of the levels, which a walking player kicks (original 0x52E973, 0x5324A4).</summary>
public sealed class KickBall
{
    public const int Picture = 0x44;
    public BouncingThing Thing { get; } = new() { X = 31, Y = 31, Kind = Picture };

    /// <summary>The ball of a level that has one.</summary>
    public static KickBall? Of(string level) => new[] { "level1.graal", "YoshiClanR2.zelda", "YoshiClanFields.zelda" }.Contains(level, StringComparer.OrdinalIgnoreCase) ? new() : null;

    /// <summary>Sends a resting ball faced by the player away from them for three speeds.</summary>
    public bool Kick(double x, double y, int facing)
    {
        if (FacedObject.Find(new[] { (Thing.X, Thing.Y, Thing.Steps > 0) }, x + 1.5, y + 2.0, facing) < 0) return false;
        (Thing.VelocityX, Thing.VelocityY, Thing.Steps, Thing.Counter) = (Thing.X - (x + 0.5), Thing.Y - (y + 1.0), 3, 0);
        return true;
    }

    /// <summary>One tick of rolling, bouncing off walls and the player.</summary>
    public void Step(double x, double y, Func<double, double, bool> blocked) => BounceStep.Run(Thing, true, new BounceTarget(x, y, true, true), blocked);
}

/// <summary>The player a bouncing thing can bounce off.</summary>
public readonly record struct BounceTarget(double X, double Y, bool SameLayer, bool Active);

/// <summary>One step of a bouncing thing.</summary>
public static class BounceStep
{
    private const double Scale = 0.3;

    /// <summary>Does nothing without a player or a level or with no steps left. Otherwise the speed is the velocity's length over 0.3; for each remaining step the place moves by the velocity over that speed and the first thing hit stops the loop: a wall at the left or right edge of the thing (the spot a tile down from its place, or two across and a tile down) turns the sideways speed round, one at the top or bottom turns the other, and the player, when on its layer, active and within one and a half tiles (middle of the player against the thing's place plus one), sends the velocity off along the line between them when the thing is a kind from nine up or has fewer than three steps left. The velocity is kept and the place moves by it over the speed times the steps; the counter rises and when it reaches four times the steps it clears and the steps fall by one (original 0x576618).</summary>
    public static void Run(BouncingThing thing, bool hasLevel, BounceTarget? player, Func<double, double, bool> blocked)
    {
        if (player is null || !hasLevel || thing.Steps <= 0) return;
        double vx = thing.VelocityX, vy = thing.VelocityY, speed = Math.Sqrt(vx * vx + vy * vy) / Scale, x = thing.X, y = thing.Y;
        for (int step = thing.Steps; step > 0; step--)
        {
            x += vx / speed;
            y += vy / speed;
            if (vx < 0 && blocked(x + 0.0, y + 1.0) || vx > 0 && blocked(x + 2.0, y + 1.0))
            {
                vx = -vx;
                break;
            }
            if (vy < 0 && blocked(x + 1.0, y + 0.0) || vy > 0 && blocked(x + 1.0, y + 2.0))
            {
                vy = -vy;
                break;
            }
            if (!player.Value.SameLayer || !player.Value.Active) continue;
            double dx = player.Value.X + 1.5 - (x + 1.0), dy = player.Value.Y + 2.0 - (y + 1.0);
            if (Math.Sqrt(dx * dx + dy * dy) > 1.5 || thing.Kind < 9 && thing.Steps >= 3) continue;
            double along = (dx * vx + dy * vy) / (dx * dx + dy * dy), across = (dy * vx - dx * vy) / (dx * dx + dy * dy);
            if (along > 0)
            {
                (vx, vy) = (-dx * along + dy * across, -dy * along - dx * across);
                break;
            }
        }
        thing.VelocityX = vx;
        thing.VelocityY = vy;
        thing.X += vx / speed * thing.Steps;
        thing.Y += vy / speed * thing.Steps;
        thing.Counter++;
        if (thing.Steps * 4 <= thing.Counter)
        {
            thing.Counter = 0;
            thing.Steps--;
        }
    }
}

/// <summary>What the editor notes in a script's comment lines say.</summary>
public sealed class EditorNote
{
    public string Name = "", Second = "";
    public int Number;
    public double First, Last;
    public bool HasRange;
}

/// <summary>Reading the editor's lines out of a script.</summary>
public static class EditorLines
{
    /// <summary>Every line starting "//#EDIT" is taken out of the script: the rest after the first seven characters, trimmed and split into words, gives a note with the first word, the second word, the third as a whole number (nothing when it is not one) and, with five or more words, the fourth and fifth as numbers (a note whose numbers cannot be read keeps none of them); a line starting "//#COMMENTS" is taken out and its text after the first eleven characters, trimmed, becomes the comment (original 0x575438).</summary>
    public static (List<EditorNote> Notes, string Comment) Read(List<string> lines)
    {
        List<EditorNote> notes = new();
        string comment = "";
        for (int at = 0; at < lines.Count;)
        {
            string line = lines[at];
            if (line.StartsWith("//#EDIT", StringComparison.Ordinal))
            {
                lines.RemoveAt(at);
                List<string> words = ScriptSplit(line.Length > 7 ? line[7..].Trim() : "");
                if (words.Count > 0)
                {
                    EditorNote note = new() { Name = words[0] };
                    if (words.Count >= 2) note.Second = words[1];
                    if (words.Count >= 3 && int.TryParse(words[2], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int number)) note.Number = number;
                    if (words.Count >= 5 && double.TryParse(words[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double first) && double.TryParse(words[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double last)) (note.First, note.Last, note.HasRange) = (first, last, true);
                    notes.Add(note);
                }
            }
            else if (line.StartsWith("//#COMMENTS", StringComparison.Ordinal))
            {
                lines.RemoveAt(at);
                comment = line.Length > 11 ? line[11..].Trim() : "";
            }
            else at++;
        }
        return (notes, comment);
    }

    private static List<string> ScriptSplit(string text) => Alpaxis.Forge.Engine.Level.WireValues.Words(text);
}

/// <summary>What spawning a thing into a level asks of the game.</summary>
public sealed class SpawnSteps<TThing> where TThing : class
{
    public bool Disabled, Connected;
    public Action<double, double> Register = (_, _) => { };
    public Func<TThing> Create = () => throw new InvalidOperationException();
    public Action<TThing, double, double, int> Place = (_, _, _, _) => { };
    public Action<TThing> ResetPhase = _ => { };
    public Func<double, double, bool> BlockedAt = (_, _) => false;
    public Action<TThing, bool> Mark = (_, _) => { };
    public Action<TThing, string> Start = (_, _) => { };
    public Action<TThing> AddToLevel = _ => { };
    public Action<string, int, double, double> Tell = (_, _, _, _) => { };
}

/// <summary>Putting a thing into a level.</summary>
public static class LevelSpawn
{
    /// <summary>Not in the kingdoms or new world kinds: the place is registered with the level, the thing is made, given the place and the kind number, its phase reset (to the first, then to nothing), and marked when the spot 1.5 across and 2 down of the place is blocked (the second phase then five); it is started with the name, put in the level's list and, when asked and connected, the server is told (original 0x57FDE0).</summary>
    public static TThing? Run<TThing>(SpawnSteps<TThing> steps, string name, int kind, double x, double y, bool tell) where TThing : class
    {
        if (steps.Disabled) return null;
        steps.Register(x, y);
        TThing thing = steps.Create();
        steps.Place(thing, x, y, kind);
        steps.ResetPhase(thing);
        steps.Mark(thing, steps.BlockedAt(x + 1.5, y + 2.0));
        steps.Start(thing, name);
        steps.AddToLevel(thing);
        if (tell && steps.Connected) steps.Tell(name, kind, x, y);
        return thing;
    }
}

/// <summary>What dropping an item into a level asks of the game.</summary>
public sealed class ItemDropSteps<TThing, TEffect> where TThing : class where TEffect : class
{
    public bool Disabled, Connected, HasPlayer;
    public IReadOnlyList<string> ItemNames = Array.Empty<string>();
    public IReadOnlyList<int> Sprites = Array.Empty<int>();
    public int ShieldPower, SwordPower;
    public string ShieldImage = "", SwordImage = "";
    public Func<TThing> Create = () => throw new InvalidOperationException();
    public Action<TThing, int, double, double, int> Place = (_, _, _, _, _) => { };
    public Func<TThing, int> SpriteOf = _ => 0;
    public Action<TThing, int> SetSprite = (_, _) => { };
    public Action<TThing, int> SetPower = (_, _) => { };
    public Func<TEffect> CreateEffect = () => throw new InvalidOperationException();
    public Action<TThing, TEffect, string> Attach = (_, _, _) => { };
    public Action<TThing> AddToLevel = _ => { };
    public Action<int, double, double> Tell = (_, _, _) => { };
}

/// <summary>Dropping an item into a level.</summary>
public static class ItemDrop
{
    /// <summary>Not in the kingdoms or new world kinds and only for items zero to twenty-four: the item is made from its sprite at the place with the given number (shown when below a hundred); a bomb sprite (0x41 or 0x141) gets an effect from "bomb1.png"; when asked with a player present, an item named "shield" takes, unless the player's shield is the plain one, the shield sprite, power and image, and one named "sword" the same for the sword (sprite eight), and a name found makes an effect from that image; the server is told when connected and the thing put in the level's list (original 0x57F440).</summary>
    public static TThing? Run<TThing, TEffect>(ItemDropSteps<TThing, TEffect> steps, int item, int number, double x, double y, bool tell) where TThing : class where TEffect : class
    {
        if (steps.Disabled || item < 0 || item > 0x18) return null;
        TThing thing = steps.Create();
        steps.SetSprite(thing, steps.Sprites[item]);
        steps.Place(thing, item, x, y, number);
        if (steps.SpriteOf(thing) is 0x41 or 0x141) steps.Attach(thing, steps.CreateEffect(), "bomb1.png");
        if (tell && steps.HasPlayer)
        {
            string name = "";
            if (steps.ItemNames[item] == "shield" && !(steps.ShieldPower == 1 && steps.ShieldImage.ToLowerInvariant() == "shield1.png"))
            {
                steps.SetSprite(thing, 3);
                steps.SetPower(thing, steps.ShieldPower);
                name = steps.ShieldImage;
            }
            else if (steps.ItemNames[item] == "sword" && !(steps.SwordPower == 1 && steps.SwordImage.ToLowerInvariant() == "sword1.png"))
            {
                steps.SetSprite(thing, 8);
                steps.SetPower(thing, steps.SwordPower);
                name = steps.SwordImage;
            }
            if (name.Length > 0) steps.Attach(thing, steps.CreateEffect(), name);
        }
        if (steps.Connected) steps.Tell(item, x, y);
        steps.AddToLevel(thing);
        return thing;
    }
}

/// <summary>What putting a carried thing down in front of the player asks of the game.</summary>
public sealed class PlaceCarriedContext
{
    public bool HasLevel, HasCarried, InOwnLevel;
    public int CarriedKind, Direction;
    public double OwnX, OwnY;
    public Func<int, int, int> TileAt = (_, _) => 0;
    public int[,] Pattern = new int[2, 2];
    public IList<LyingThing> Lying = new List<LyingThing>();
    public Action<double, double> PlaceAt = (_, _) => { };
    public Action<LyingThing> TakeLying = _ => { };
    public Action Settle = () => { };
}

/// <summary>Putting a carried thing down.</summary>
public static class PlaceCarried
{
    private static readonly (double X, double Y)[] Reach = { (1.5, 0), (-0.5, 2), (1.5, 4), (3.5, 2) };

    /// <summary>When the player carries a thing whose kind is not above nothing: the spot in front (the protected place moved by the direction's reach, rounded down) is looked at; inside the level, if the first tile pattern fits whole around the spot from any corner, the carried thing is put at the spot less that corner and the player moved to match; otherwise a lying thing whose cell holds the spot (a place from one less to three more on each side) is taken. Either way the player settles into state eleven with the timer at fifteen and true is returned (original 0x52FF24).</summary>
    public static bool Run(PlaceCarriedContext context)
    {
        if (!context.HasLevel || !context.HasCarried || context.CarriedKind > 0) return false;
        (double reachX, double reachY) = Reach[context.Direction & 3];
        int x = Coordinates.Floor(context.OwnX + reachX), y = Coordinates.Floor(context.OwnY + reachY);
        if (x < 0 || x >= 64 || y < 0 || y >= 64) return false;
        if (context.InOwnLevel)
        {
            int tile = context.TileAt(x, y);
            for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                {
                    if (context.Pattern[a, b] != tile) continue;
                    bool whole = true;
                    for (int column = 0; column < 2; column++)
                        for (int row = 0; row < 2; row++)
                        {
                            int at = x - a + column, down = y - b + row;
                            if (at < 0 || at >= 64 || down < 0 || down >= 64 || context.TileAt(at, down) != context.Pattern[column, row]) whole = false;
                        }
                    if (!whole) continue;
                    context.PlaceAt(x - a, y - b);
                    context.Settle();
                    return true;
                }
        }
        for (int at = 0; at < context.Lying.Count; at++)
        {
            LyingThing thing = context.Lying[at];
            if (!thing.Present || x < thing.X - 1.0 || x >= thing.X + 3.0 || y < thing.Y - 1.0 || y >= thing.Y + 3.0) continue;
            context.TakeLying(thing);
            context.Lying.RemoveAt(at);
            context.Settle();
            return true;
        }
        return false;
    }
}

/// <summary>A part of a thing's record the property text writer reads.</summary>
public sealed class FieldSource
{
    public int Mode, Count, Step, LevelKind, Direction, Width, Height, Layer, Extra;
    public string Name = "", Picture = "", Flat = "", Flat2 = "";
    public IReadOnlyList<double> Values = Array.Empty<double>();
    public string? OwnerName, OwnerExtra;
    public int OwnerNumber;
    public bool HasOwner;
    public double X, Y, LevelX, LevelY, Lift, Fade, Red, Green, Blue, Alpha, Zoom;
    public int Corner1, Corner2;
}

/// <summary>Writing one numbered field of a thing as the text the server gets (the counted text of 0x563104).</summary>
public static class FieldText
{
    private static char Gchar(int value) => (char)(byte)(value + 0x20);

    private static int Nearest(double value) => (int)Math.Round(value + 0.0001, MidpointRounding.ToEven);

    /// <summary>Field zero is the text of the thing's image or script by its mode (one the name, two "@" and the picture, three a list "#count" with each value floored to sixteenths after a comma, four the owner's "&amp;number,name" and its extra after a comma, else the plain name), written as a length character and the text; one and two the place across and down, from zero to 440 halved for the larger levels, or less the level corner from minus two to 64 doubled; three the kind plus one; four the six characters of the two part sizes (each as two seven bit groups, the size and the layer characters after the marker text); five the four colour factors times 200; six the zoom times ten, at most 200; seven the lift; eight the direction (original 0x563104).</summary>
    public static string Of(FieldSource t, int field)
    {
        switch (field)
        {
            case 0:
            {
                string text = t.Mode switch
                {
                    1 => t.Name,
                    2 => "@" + t.Picture,
                    3 => t.Count / Math.Max(1, t.Step) >= 2 ? "#" + t.Step + string.Concat(t.Values.Select(v => "," + Alpaxis.Forge.Engine.Script.ScriptNumber.Text(Coordinates.Floor(v * 16.0) / 16.0))) : "",
                    4 => t.HasOwner ? "&" + t.OwnerNumber + "," + t.OwnerName + (t.OwnerExtra is { Length: > 0 } extra ? "," + extra : "") : "",
                    _ => t.Flat,
                };
                return Gchar(text.Length) + text;
            }
            case 1 or 2:
            {
                double value;
                if (t.LevelKind >= 10)
                {
                    value = field == 1 ? t.X : t.Y;
                    return Gchar(Nearest(Math.Clamp(value, 0, 440.0) / 2.0)).ToString();
                }
                value = field == 1 ? t.X - t.LevelX : t.Y - t.LevelY;
                return Gchar(Nearest(Math.Clamp(value, -2.0, 64.0) * 2.0)).ToString();
            }
            case 3: return Gchar(t.LevelKind + 1).ToString();
            case 4:
                if (t.Width <= 0 || t.Height <= 0) return " ";
                int width = Math.Min(t.Width, 0xdc), height = Math.Min(t.Height, 0xdc);
                return "!" + Gchar(t.Corner1 >> 7 & 0x7f) + Gchar(t.Corner1 & 0x7f) + Gchar(t.Corner2 >> 7 & 0x7f) + Gchar(t.Corner2 & 0x7f) + Gchar(width) + Gchar(height);
            case 5: return string.Concat(new[] { t.Red, t.Green, t.Blue, t.Alpha }.Select(v => Gchar(Coordinates.Floor(v * 200.0))));
            case 6: return Gchar(Math.Min(Coordinates.Floor(t.Zoom * 10.0), 200)).ToString();
            case 7: return Gchar(Nearest(t.Lift) + 0x32).ToString();
            case 8: return Gchar(t.Direction).ToString();
            default: return "";
        }
    }
}

/// <summary>What finding or making a thing by its server number asks of the game.</summary>
public sealed class ServerThingSteps<TThing, TPlayer> where TThing : class where TPlayer : class
{
    public bool HasLevel, KingdomsOrNewWorld, Ghost;
    public Func<int, TThing?> FindInLevel = _ => null;
    public Func<int, TThing?> FindGlobal = _ => null;
    public Func<int, TThing> Create = _ => throw new InvalidOperationException();
    public Action<TThing> AddGlobal = _ => { };
    public Action<TThing> AttachToLevel = _ => { };
    public Action<TThing> AddToLevelList = _ => { };
    public Action<TThing, string> ApplyProperties = (_, _) => { };
    public Func<TThing, string> NameText = _ => "";
    public Action<TThing, string> SetName = (_, _) => { };
    public Func<TThing, bool> HasChangeSync = _ => false;
    public Action<TThing> SyncChange = _ => { };
    public IReadOnlyList<TPlayer> Players = Array.Empty<TPlayer>();
    public Func<TPlayer, TThing, bool> HoldsThing = (_, _) => false;
    public Action<TPlayer> ReleaseThing = _ => { };
    public Func<TPlayer, int> RiddenId = _ => -1;
    public Func<TPlayer, bool> IsLocalKind = _ => false;
    public Action<TPlayer, TThing> Ride = (_, _) => { };
}

/// <summary>Finding or making a thing the server names by number.</summary>
public static class ServerThing
{
    /// <summary>A number under a thousand names a thing of the level: one found is given the text, else one is made, attached and given the text and then its name, and the change is synced unless it has its own (when not a ghost). From a thousand up the global list is searched: one found is attached to the level and, outside the two special kinds, every player holding it lets it go before it takes the text; otherwise one is made, listed globally and in the level, given the text and name, synced as above, and every other-kind player whose ridden number is this one takes it as their ride (original 0x54C560).</summary>
    public static void Run<TThing, TPlayer>(ServerThingSteps<TThing, TPlayer> s, int id, string text) where TThing : class where TPlayer : class
    {
        if (id < 1000)
        {
            if (!s.HasLevel) return;
            if (s.FindInLevel(id) is { } known)
            {
                s.ApplyProperties(known, text);
                return;
            }
            TThing made = s.Create(id);
            s.AttachToLevel(made);
            if (text.Length > 0) s.ApplyProperties(made, text);
            Finish(s, made);
            return;
        }
        if (s.FindGlobal(id) is { } global)
        {
            if (s.HasLevel) s.AttachToLevel(global);
            if (!s.KingdomsOrNewWorld)
                foreach (TPlayer player in s.Players) if (s.HoldsThing(player, global)) s.ReleaseThing(player);
            s.ApplyProperties(global, text);
            return;
        }
        TThing thing = s.Create(id);
        s.AddGlobal(thing);
        if (s.HasLevel)
        {
            s.AttachToLevel(thing);
            s.AddToLevelList(thing);
        }
        if (text.Length > 0) s.ApplyProperties(thing, text);
        Finish(s, thing);
        foreach (TPlayer player in s.Players) if (!s.IsLocalKind(player) && s.RiddenId(player) == id) s.Ride(player, thing);
    }

    private static void Finish<TThing, TPlayer>(ServerThingSteps<TThing, TPlayer> s, TThing thing) where TThing : class where TPlayer : class
    {
        string name = s.NameText(thing);
        if (name.Length > 0) s.SetName(thing, name);
        if (!s.HasChangeSync(thing) && !s.Ghost) s.SyncChange(thing);
    }
}

/// <summary>Which kind of animation a name is.</summary>
public static class AnimationKinds
{
    private static readonly (int Kind, int[] Entries)[] Order =
    {
        (2, new[] { 1, 2 }), (3, new[] { 3 }), (4, new[] { 4, 5 }), (5, new[] { 6 }), (6, new[] { 7 }), (7, new[] { 8 }), (8, new[] { 9 }), (9, new[] { 10 }), (10, new[] { 11 }), (11, new[] { 12 }),
        (12, new[] { 13 }), (13, new[] { 14 }), (14, new[] { 15 }), (15, new[] { 16 }), (16, new[] { 17 }), (17, new[] { 18 }), (18, new[] { 19 }), (19, new[] { 20 }), (20, new[] { 21 }), (21, new[] { 22, 23 }),
        (22, new[] { 24 }), (24, new[] { 28, 29 }), (25, new[] { 25, 26 }),
    };

    /// <summary>The kind number of an animation name: one for "def"; two to twenty-five (taken in the order the original tests them: two to twenty-two, then twenty-four, then twenty-five) when the name equals any of the listed entries of the table of default names or of the numbered table (the entries of the original's table at 0x593068 and 0x592694 given in the same place of both), then twenty-three for "bomy_walk" (the string at 0x56D654, passed in); otherwise zero (original 0x56D084).</summary>
    public static int Of(string name, IReadOnlyList<string> defaults, IReadOnlyList<string> numbered, string twentyThree)
    {
        if (name == "def") return 1;
        foreach ((int kind, int[] entries) in Order)
            foreach (int entry in entries)
                if (entry < defaults.Count && name == defaults[entry] || entry < numbered.Count && name == numbered[entry]) return kind;
        return name == twentyThree ? 23 : 0;
    }
}

/// <summary>What the last send of a thing's fields held.</summary>
public sealed class ThingSnapshot
{
    public double X, Y, Lift;
    public int Kind;
    public string Text4 = "", Text5 = "", Text6 = "";
}

/// <summary>The changes of a thing since its last send, as the server text.</summary>
public static class ThingDiffText
{
    /// <summary>For each field that differs from the snapshot the field's marker character and its text (from <see cref="FieldText"/>) are added in this order: kind (marker '#'), place across ('!', compared as twice the place rounded to nearest), place down ('"'), lift ("'"), then the three texts of fields four, five and six ('$', '%' and '&amp;'); field eight has no marker here (original 0x540B08, the diff part).</summary>
    public static string Of(FieldSource thing, ThingSnapshot last, Func<int, string> field, double x, double y, double lift, int kind)
    {
        string text = "";
        int Nearest(double value) => (int)Math.Round(value * 2.0 + 0.0001, MidpointRounding.ToEven);
        if (kind != last.Kind) text += "#" + field(3);
        if (Nearest(x) != Nearest(last.X)) text += "!" + field(1);
        if (Nearest(y) != Nearest(last.Y)) text += "\"" + field(2);
        if (Nearest(lift) != Nearest(last.Lift)) text += "'" + field(7);
        string four = field(4), five = field(5), six = field(6);
        if (four != last.Text4) text += "$" + four;
        if (five != last.Text5) text += "%" + five;
        if (six != last.Text6) text += "&" + six;
        return text;
    }
}

/// <summary>The counters of a thing that the property text sets.</summary>
public sealed class ThingCounters
{
    public int Rupees, Bombs, Arrows, Eight, Nine;
    public int FlashMode, FlashTimer;
    public double FlashValue;
}

/// <summary>Reading the counter properties of a thing's text.</summary>
public static class CounterProperties
{
    private static int Digit(string text, int at) => at < text.Length ? text[at] - 0x20 : 0;

    /// <summary>The property starting at the text's first character: id five is the first counter from three base-128 digits, six and seven are single digit counters, eight and nine single digit values with no flash. A changed counter starts its flash (the mode zero, four or three, the value shown and the timer at twenty). Returns how many characters after the id were taken (three for id five, else one), as the original sets them (original 0x55955C, ids 5 to 9).</summary>
    public static int Read(ThingCounters thing, string text)
    {
        int id = text[0] - 0x20;
        switch (id)
        {
            case 5:
            {
                int old = thing.Rupees;
                thing.Rupees = Digit(text, 1) << 14 | Digit(text, 2) << 7 | Digit(text, 3);
                if (thing.Rupees != old) Flash(thing, 0, thing.Rupees);
                return 3;
            }
            case 6:
            {
                int old = thing.Bombs;
                thing.Bombs = Digit(text, 1);
                if (thing.Bombs != old) Flash(thing, 4, thing.Bombs);
                return 1;
            }
            case 7:
            {
                int old = thing.Arrows;
                thing.Arrows = Digit(text, 1);
                if (thing.Arrows != old) Flash(thing, 3, thing.Arrows);
                return 1;
            }
            case 8: thing.Eight = Digit(text, 1); return 1;
            case 9: thing.Nine = Digit(text, 1); return 1;
            default: return 1;
        }
    }

    private static void Flash(ThingCounters thing, int mode, int value) => (thing.FlashMode, thing.FlashValue, thing.FlashTimer) = (mode, value, 20);
}


/// <summary>Callbacks for the image name property of the thing property parser.</summary>
public sealed class ImagePropertySteps
{
    public Func<string> CurrentImage = () => "";
    public Action Prepare = () => { };
    public Action<string> Assign = _ => { };
    public Action MarkChanged = () => { };
}

/// <summary>Reads the image name property (id 2) of a thing.</summary>
public static class ImageProperty
{
    public static int Read(string text, ImagePropertySteps steps)
    {
        int length = Math.Max(0, (text[1] - 0x20 << 7) + (text[2] - 0x20));
        if (steps.CurrentImage().Length <= 0)
        {
            steps.Prepare();
            steps.Assign(text.Substring(3, Math.Min(length, text.Length - 3)));
            steps.MarkChanged();
        }
        return length + 2;
    }
}

/// <summary>Callbacks for the picture property of the thing property parser.</summary>
public sealed class PictureSteps
{
    public bool Marked;
    public bool Sized;
    public Func<string, string> Normalise = s => s;
    public Action Reset = () => { };
    public Action Apply = () => { };
    public Action Refresh = () => { };
    public Action<string> SetBuiltIn = _ => { };
    public Action<string> SetFile = _ => { };
}

/// <summary>Reads the picture property (id 1) of a thing.</summary>
public static class PictureProperty
{
    public static int Read(string text, bool builtInSet, PictureSteps steps)
    {
        int length = Math.Max(0, text[1] - 0x20);
        string name = text.Substring(2, Math.Min(length, text.Length - 2));
        if (name == "#c#")
        {
            if (!steps.Marked) { steps.Reset(); steps.Marked = true; steps.Apply(); steps.Refresh(); }
        }
        else
        {
            if (name.Length > 0 && steps.Normalise(name) == name) name += ".gif";
            if (builtInSet) steps.SetBuiltIn(name); else steps.SetFile(name);
        }
        return length + 1;
    }
}

/// <summary>State and callbacks for the health property of the thing property parser.</summary>
public sealed class HealthSteps
{
    public double Health;
    public bool Flagged;
    public int HurtTimeout, FlashMode, FlashTimer;
    public double FlashValue;
    public Func<bool> Blocked = () => false;
}

/// <summary>Reads the health property (id 4) of a thing.</summary>
public static class HealthProperty
{
    public static int Read(string text, HealthSteps thing)
    {
        double old = thing.Health;
        thing.Health = (text[1] - 0x20) / 2.0;
        if (thing.Blocked()) return 1;
        if (thing.Flagged) { if (thing.Health > 0) thing.HurtTimeout = 60; }
        else if (thing.Health != old) (thing.FlashMode, thing.FlashValue, thing.FlashTimer) = (5, thing.Health, 20);
        return 1;
    }
}

/// <summary>Callbacks for the two paired stat properties (handler slots 0x5597C4 and 0x559899) of the thing property parser.</summary>
public sealed class StatSteps
{
    public double X, Y;
    public Action<double> Set = _ => { };
    public Action Refresh = () => { };
    public Func<bool> Blocked = () => false;
    public Func<bool> HasOwner = () => false;
    public Func<bool> OwnerKindIsOne = () => true;
    public Func<double, double, bool> Probe = (_, _) => false;
    public Action<int> Release = _ => { };
    public Func<bool> Tracking = () => false;
    public Action Notify = () => { };
}

/// <summary>Reads one stat byte, halves it and runs the shared follow-up.</summary>
public static class StatProperty
{
    public static int Read(string text, StatSteps steps)
    {
        steps.Set((text[1] - 0x20) / 2.0);
        steps.Refresh();
        if (steps.Blocked() || !steps.HasOwner() || !steps.OwnerKindIsOne()) return 1;
        if (steps.Probe(steps.X + 1.5, steps.Y + 2.0)) steps.Release(-1);
        if (steps.Tracking()) steps.Notify();
        return 1;
    }
}

/// <summary>Callbacks for the weapon picture property of the thing property parser.</summary>
public sealed class WeaponPictureSteps
{
    public int Kind;
    public Func<string, string> Normalise = s => s;
    public Action<string> Apply = _ => { };
}

/// <summary>Reads the weapon picture property (id 10, 0x559B73) and the shield picture property (id 11, 0x559C5D) of a thing.</summary>
public static class WeaponPictureProperty
{
    public static int Read(string text, WeaponPictureSteps steps) => ReadNamed(text, steps, 30, "sword", 4);
    public static int ReadShield(string text, WeaponPictureSteps steps) => ReadNamed(text, steps, 10, "shield", 3);
    private static int ReadNamed(string text, WeaponPictureSteps steps, int offset, string prefix, int built)
    {
        int kind = text[1] - 0x20, consumed = 1;
        string name = "";
        if (kind >= 10)
        {
            kind -= offset;
            int length = Math.Max(0, text[2] - 0x20);
            if (length > 0)
            {
                name = text.Substring(3, Math.Min(length, text.Length - 3));
                if (name.Length > 0 && steps.Normalise(name) == name) name += ".gif";
            }
            consumed = length + 2;
        }
        else if (kind >= 1 && kind <= built) name = $"{prefix}{kind}.png";
        steps.Kind = kind;
        steps.Apply(name);
        return consumed;
    }
}

/// <summary>Reads the comma separated pair property (id 12, handler 0x559D35) of a thing.</summary>
public static class PairProperty
{
    public static int Read(string text, Action<string, string> apply)
    {
        int length = Math.Max(0, text[1] - 0x20);
        string body = text.Substring(2, Math.Min(length, text.Length - 2));
        int comma = body.IndexOf(',') + 1;
        if (comma == 0) comma = body.Length + 1;
        apply(body.Substring(0, comma - 1), body.Substring(Math.Min(comma, body.Length)));
        return length + 1;
    }
}

/// <summary>Flag fields of the thing property parser's flag properties (ids 13 and 14).</summary>
public sealed class ThingFlags
{
    public bool Solid, Pinned, Sticky, Marked, Visible, Flat, Under, Over, VisibleCopy, SolidLocked, VisibleLocked, Attached;
    public int Direction;
    public Action<bool> Notify = _ => { };
    public Action EnterSet = () => { };
}

/// <summary>Reads the movement flag property (id 13, handler 0x559DBF) and the display flag property (id 14, handler 0x559E63).</summary>
public static class FlagProperties
{
    public static int ReadMovement(string text, ThingFlags thing)
    {
        int bits = text[1] - 0x20;
        bool was = thing.Attached;
        thing.Solid = (bits & 1) != 0;
        if ((bits & 2) != 0) thing.Direction = 1;
        if ((bits & 4) != 0) thing.Direction = -1;
        thing.Pinned = (bits & 8) != 0;
        thing.Sticky = (bits & 0x10) != 0;
        thing.Marked = (bits & 0x40) != 0;
        if ((bits & 0x26) == 0) thing.Direction = 0;
        if (!thing.SolidLocked) thing.Notify(thing.Solid);
        if (!was && thing.Attached) thing.EnterSet();
        return 1;
    }

    public static int ReadDisplay(string text, ThingFlags thing)
    {
        int bits = text[1] - 0x20;
        thing.Visible = (bits & 1) != 0;
        thing.Flat = (bits & 2) != 0;
        thing.Under = (bits & 4) != 0;
        thing.Over = (bits & 8) != 0;
        if (!thing.VisibleLocked) thing.VisibleCopy = thing.Visible;
        return 1;
    }
}

/// <summary>Reads the small fixed-size properties: text (id 15, 0x559EB7), offsets (id 16, 0x559EE6) and the three byte skip (id 17, 0x559F2C).</summary>
public static class SmallProperties
{
    public static int ReadText(string text, out string value)
    {
        int length = Math.Max(0, text[1] - 0x20);
        value = text.Substring(2, Math.Min(length, text.Length - 2));
        return length + 1;
    }

    public static int ReadOffsets(string text, out double x, out double y)
    {
        x = (text[1] - 0x40) / 32.0;
        y = (text[2] - 0x40) / 32.0;
        return 2;
    }

    public static int Skip() => 3;
}

/// <summary>Callbacks for the frame property of the thing property parser.</summary>
public sealed class FrameSteps
{
    public bool OwnerKindIsOne;
    public int OwnerCount, Index;
    public Action<int> SetPhase = _ => { };
}

/// <summary>Reads the frame property (id 18, handler 0x559F38) of a thing.</summary>
public static class FrameProperty
{
    public static int Read(string text, FrameSteps thing)
    {
        int value = text[1] - 0x20, index = value / 4;
        if (thing.OwnerKindIsOne && index >= 0 && thing.OwnerCount > index) thing.Index = index;
        thing.SetPhase(value % 4);
        return 1;
    }
}

/// <summary>Reads the colour list property (id 19, handler 0x559F90) and the named text property (id 20, handler 0x559FDD) of a thing.</summary>
public static class ListProperties
{
    public static int ReadColours(string text, bool wide, int[] values)
    {
        int count = wide ? 8 : 5;
        for (int i = 0; i < count; i++) values[i] = text[i + 1] - 0x20;
        return count;
    }

    public static int ReadNamed(string text, Action<string> apply)
    {
        int length = Math.Max(0, text[1] - 0x20);
        apply(text.Substring(2, Math.Min(length, text.Length - 2)));
        return length + 1;
    }
}

/// <summary>Callbacks for the object-name properties (ids 21 and 22) of the thing property parser.</summary>
public sealed class NamedObjectSteps
{
    public Func<bool> Blocked = () => false;
    public Func<string, string> Normalise = s => s;
    public bool Exists;
    public Action Free = () => { };
    public Action Create = () => { };
    public Action<string> Apply = _ => { };
}

/// <summary>Reads the hat property (id 21, handler 0x55A013) and the head property (id 22, handler 0x55A118) of a thing.</summary>
public static class NamedObjectProperties
{
    public static int ReadHat(string text, NamedObjectSteps steps)
    {
        int length = Math.Max(0, text[1] - 0x20);
        if (steps.Blocked()) return length + 1;
        string name = "";
        if (length > 0)
        {
            name = text.Substring(2, Math.Min(length, text.Length - 2));
            if (name.Length > 0 && steps.Normalise(name) == name) name += ".gif";
        }
        if (name.Length <= 0) { if (steps.Exists) steps.Free(); return length + 1; }
        if (!steps.Exists) steps.Create();
        steps.Apply(name);
        return length + 1;
    }

    public static int ReadHead(string text, NamedObjectSteps steps)
    {
        int value = text[1] - 0x20, consumed = 1;
        string name;
        if (value < 0) name = "head0.png";
        else if (value < 100) name = $"head{value}.png";
        else
        {
            value -= 100;
            name = text.Substring(2, Math.Min(value, text.Length - 2));
            if (name.Length > 0 && steps.Normalise(name) == name) name += ".png";
            consumed = value + 1;
        }
        if (!steps.Exists) steps.Create();
        steps.Apply(name);
        return consumed;
    }
}

/// <summary>Bounds of the thing property parser's rectangle property.</summary>
public sealed class ThingBounds { public int X, Y, Width, Height; }

/// <summary>Reads the percent property (id 33, 0x55A209), the bounds property (id 34, 0x55A231), the indexed text properties (ids 36 to 40, 44 to 47 and 53 to 73) and the file property (id 35, 0x55A33B).</summary>
public static class PlacedProperties
{
    private static int Digit(string text, int at) => text[at] - 0x20;

    public static int ReadPercent(string text) => Math.Clamp(Digit(text, 1), 0, 100);

    public static int ReadBounds(string text, ThingBounds bounds)
    {
        bounds.X = Math.Clamp((Digit(text, 1) << 7) + Digit(text, 2), 0, 0x3E80);
        bounds.Y = Math.Clamp((Digit(text, 3) << 7) + Digit(text, 4), 0, 0x3E80);
        bounds.Width = Math.Clamp(Digit(text, 5), 0, 0xDC);
        bounds.Height = Math.Clamp(Digit(text, 6), 0, 0xDC);
        return 6;
    }

    public static int ReadIndexed(string text, int id, Action<string, int> apply)
    {
        int length = Math.Max(0, Digit(text, 1));
        int slot = id <= 40 ? id - 0x24 + 1 : id <= 47 ? id - 0x2C + 6 : id - 0x35 + 10;
        apply(text.Substring(2, Math.Min(length, text.Length - 2)), slot);
        return length + 1;
    }

    public static int ReadFile(string text, Func<string, string> normalise, Action<string> apply)
    {
        int length = Math.Max(0, Digit(text, 1));
        string name = text.Substring(2, Math.Min(length, text.Length - 2));
        if (name.Length > 0 && normalise(name) == name) name += ".gif";
        apply(name);
        return length + 1;
    }
}

/// <summary>Reads the angle property (id 43, 0x55A4DA) and the indexed value properties (ids 23 to 32, 0x55A1DD) of a thing.</summary>
public static class ValueProperties
{
    public static int ReadAngle(string text, out bool set, out double value)
    {
        value = text[1] - 0x20 - 0x32;
        set = value >= -50.0 && value <= 170.0;
        return 1;
    }

    public static int ReadIndexed(string text, int id, Action<int, double> apply)
    {
        apply(id - 0x17, text[1] - 0x20);
        return 1;
    }
}

/// <summary>Callbacks for the owner list properties (ids 41 and 42) of the thing property parser.</summary>
public sealed class OwnerListSteps
{
    public Action<int> Apply = _ => { };
    public Func<bool> Listed = () => false;
}

/// <summary>Reads the owner list properties (ids 41 and 42, handlers 0x55A46E and 0x55A4A6) and drives the whole property loop of 0x55955C.</summary>
public static class ThingPropertyLoop
{
    public static int ReadOwnerList(string text, OwnerListSteps steps, out bool listed)
    {
        steps.Apply(text[1] - 0x20);
        listed = steps.Listed();
        return 1;
    }

    public static void Run(string text, Func<int, string, int> handle, Action<int, int> log, Action<bool> finish, Func<int, bool> listed)
    {
        bool refresh = false;
        while (text.Length - 1 > 0)
        {
            int id = text[0] - 0x20;
            if (ThingPropertySlots.For(id) == ThingPropertySlots.Exit) break;
            int consumed = handle(id, text);
            if ((id == 41 || id == 42) && listed(id)) refresh = true;
            log(id, consumed);
            text = consumed + 1 >= text.Length ? "" : text.Substring(consumed + 1);
        }
        finish(refresh);
    }
}

/// <summary>The id to handler dispatch of 0x55955C: byte table at 0x5595BF over the jump table at 0x559609.</summary>
public static class ThingPropertySlots
{
    public const int Exit = 0x55A587;

    private static readonly int[] Handlers = { 0x559691, 0x559743, 0x5597C4, 0x559899, 0x55996E, 0x559A2D, 0x559AA3, 0x559AF6, 0x559B49, 0x559B5E, 0x559B73, 0x559C5D, 0x559D35, 0x559DBF, 0x559E63, 0x559EB7, 0x559EE6, 0x559F2C, 0x559F38, 0x559F90, 0x559FDD, 0x55A013, 0x55A118, 0x55A1DD, 0x55A209, 0x55A231, 0x55A33B, 0x55A3A4, 0x55A3E6, 0x55A42A, 0x55A46E, 0x55A4A6, 0x55A4DA };

    public static int For(int id) => id < 0 || id > 0x49 ? Exit : id <= 22 ? Handlers[id] : id <= 32 ? 0x55A1DD : id <= 40 ? (id == 33 ? 0x55A209 : id == 34 ? 0x55A231 : id == 35 ? 0x55A33B : 0x55A3A4) : id <= 43 ? Handlers[id - 41 + 30] : id <= 47 ? 0x55A3E6 : id <= 52 ? Exit : 0x55A42A;
}

/// <summary>State and callbacks the thing property parser 0x55955C works on.</summary>
public sealed class ThingPropertyContext
{
    public ThingCounters Counters = new();
    public ImagePropertySteps Image = new();
    public PictureSteps Picture = new();
    public bool BuiltInSet;
    public HealthSteps Health = new();
    public StatSteps StatA = new(), StatB = new();
    public WeaponPictureSteps Weapon = new(), Shield = new();
    public Action<string, string> Pair = (_, _) => { };
    public ThingFlags Flags = new();
    public string Text = "";
    public double OffsetX, OffsetY;
    public FrameSteps Frame = new();
    public int[] Colours = new int[8];
    public bool WideColours;
    public Action<string> Named = _ => { };
    public NamedObjectSteps Hat = new(), Head = new();
    public Action<int, double> Indexed = (_, _) => { };
    public int Percent;
    public ThingBounds Bounds = new();
    public Func<string, string> Normalise = s => s;
    public Action<string> File = _ => { };
    public Action<string, int> SlotText = (_, _) => { };
    public bool AngleSet;
    public double Angle;
    public OwnerListSteps OwnerA = new(), OwnerB = new();
    public Func<int, bool> Listed = _ => false;
    public Action<int, int> Log = (_, _) => { };
    public Action<bool> Finish = _ => { };
}

/// <summary>The thing property parser 0x55955C: runs the property loop and routes each id to its handler.</summary>
public static class ThingPropertyParser
{
    public static void Parse(string text, ThingPropertyContext c) => ThingPropertyLoop.Run(text, (id, t) => Handle(id, t, c), c.Log, c.Finish, c.Listed);

    public static int Handle(int id, string t, ThingPropertyContext c)
    {
        switch (id)
        {
            case 0: return PictureProperty.Read(t, c.BuiltInSet, c.Picture);
            case 1: return ImageProperty.Read(t, c.Image);
            case 2: return StatProperty.Read(t, c.StatA);
            case 3: return StatProperty.Read(t, c.StatB);
            case 4: return HealthProperty.Read(t, c.Health);
            case >= 5 and <= 9: return CounterProperties.Read(c.Counters, t);
            case 10: return WeaponPictureProperty.Read(t, c.Weapon);
            case 11: return WeaponPictureProperty.ReadShield(t, c.Shield);
            case 12: return PairProperty.Read(t, c.Pair);
            case 13: return FlagProperties.ReadMovement(t, c.Flags);
            case 14: return FlagProperties.ReadDisplay(t, c.Flags);
            case 15: return SmallProperties.ReadText(t, out c.Text);
            case 16: return SmallProperties.ReadOffsets(t, out c.OffsetX, out c.OffsetY);
            case 17: return SmallProperties.Skip();
            case 18: return FrameProperty.Read(t, c.Frame);
            case 19: return ListProperties.ReadColours(t, c.WideColours, c.Colours);
            case 20: return ListProperties.ReadNamed(t, c.Named);
            case 21: return NamedObjectProperties.ReadHat(t, c.Hat);
            case 22: return NamedObjectProperties.ReadHead(t, c.Head);
            case >= 23 and <= 32: return ValueProperties.ReadIndexed(t, id, c.Indexed);
            case 33: c.Percent = PlacedProperties.ReadPercent(t); return 1;
            case 34: return PlacedProperties.ReadBounds(t, c.Bounds);
            case 35: return PlacedProperties.ReadFile(t, c.Normalise, c.File);
            case >= 36 and <= 40: case >= 44 and <= 47: case >= 53 and <= 73: return PlacedProperties.ReadIndexed(t, id, c.SlotText);
            case 41: return ThingPropertyLoop.ReadOwnerList(t, c.OwnerA, out _);
            case 42: return ThingPropertyLoop.ReadOwnerList(t, c.OwnerB, out _);
            case 43: return ValueProperties.ReadAngle(t, out c.AngleSet, out c.Angle);
            default: return 1;
        }
    }
}

/// <summary>A chest of the level as read by the put-back routine 0x531A88.</summary>
public sealed class ChestInfo
{
    public int Kind, Link;
    public double X, Y;
    public bool Opened;
}

/// <summary>Callbacks for the put-back routine 0x531A88.</summary>
public sealed class PutBackSteps
{
    public bool InLevel = true, Blocked;
    public double X, Y;
    public int[] Replacement = new int[4];
    public int[] Marks = { 0, 0 };
    public Func<int, int> TileAt = _ => 0;
    public Action<int, int> SetTile = (_, _) => { };
    public Action<int, int, int, int> Refresh = (_, _, _, _) => { };
    public bool Editor;
    public Action<int, int> EditorPlace = (_, _) => { };
    public Func<string> LevelFile = () => "";
    public Action<string> Send = _ => { };
    public Action<string, double, double> Sound = (_, _, _) => { };
    public Func<ChestInfo?> FindChest = () => null;
    public Action<int, int, double, double> Drop = (_, _, _, _) => { };
    public Action<int> Remember = _ => { };
    public int LinkedCount;
    public Func<int, int> LinkedValue = _ => 0;
    public Action<int, bool> Overlay = (_, _) => { };
    public Action<int> Retarget = _ => { };
    public Action<int> Finish = _ => { };
}

/// <summary>The put-back routine 0x531A88: a thing standing on a marked tile pair restores the tiles, or opens a chest.</summary>
public static class PutBack
{
    public static bool Run(PutBackSteps s)
    {
        if (!s.InLevel || s.Blocked) return false;
        int x = (int)Math.Floor(s.X + 1.5), y = (int)Math.Floor(s.Y + 0.5);
        if (x < 0 || x >= 0x40 || y < 0 || y >= 0x40) return false;
        int tile = s.TileAt((y << 6) + x);
        for (int k = 0; k < 2; k++)
        {
            if (tile != s.Marks[k]) continue;
            for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) s.SetTile(((y - 1 + j) << 6) + x - k + i, s.Replacement[i * 2 + j]);
            s.Refresh(x - k, y - 1, 2, 2);
            Announce(s, x - k, y - 1);
            s.Sound("chest.wav", s.X + 1.5, s.Y + 2.0);
            return true;
        }
        return OpenChest(s);
    }

    private static void Announce(PutBackSteps s, int x, int y)
    {
        if (s.Editor) s.EditorPlace(x, y);
        else s.Send("#co#" + x + "#" + y + "#" + s.LevelFile());
    }

    private static bool OpenChest(PutBackSteps s)
    {
        ChestInfo? chest = s.FindChest();
        if (chest is null || chest.Opened) return false;
        s.Sound("chest.wav", s.X + 1.5, s.Y + 2.0);
        s.Drop(chest.Kind, 0x18, chest.X, chest.Y - 1.0);
        chest.Opened = true;
        int cx = (int)Math.Floor(chest.X), cy = (int)Math.Floor(chest.Y);
        if (s.Editor) s.EditorPlace(cx, cy);
        else { s.Remember(chest.Kind); s.Send("#co#" + cx + "#" + cy + "#" + s.LevelFile()); }
        if (chest.Link >= 0 && chest.Link < s.LinkedCount)
        {
            s.Overlay(s.LinkedValue(chest.Link), true);
            s.Retarget(1);
            s.Finish(3);
        }
        return true;
    }
}

/// <summary>An entry of a script object's run list (+0x29c) in the script pass 0x533C84.</summary>
public sealed class PassEntry { public bool Touch; }

/// <summary>A level object taking part in the script pass 0x533C84.</summary>
public sealed class PassObject
{
    public List<PassEntry> Entries = new();
    public List<PassObject> Children = new();
    public bool Dead;
}

/// <summary>Callbacks and globals of the script pass 0x533C84.</summary>
public sealed class ScriptPassSteps
{
    public bool Edit, EditBusy, Stopped;
    public PassObject? EditCurrent;
    public List<PassObject> Objects = new();
    public Func<bool> Pending = () => false;
    public Action<PassObject, PassEntry> Run = (_, _) => { };
    public Action<PassObject> Touch = _ => { };
    public Action Finish = () => { };
    public Action Dispatch = () => { };
}

/// <summary>The script pass over the level objects 0x533C84.</summary>
public static class ScriptPass
{
    public static void Run(ScriptPassSteps s, PassObject self, bool objects, bool children)
    {
        if (s.Stopped) return;
        List<PassObject> queue = new();
        for (int p = 0; p < 2; p++)
        {
            if (p == 0 && s.Edit && s.EditBusy) continue;
            if (p == 1 && s.Edit && !s.EditBusy) continue;
            if (p == 0 || objects)
                foreach (PassObject o in s.Objects)
                {
                    bool touches = p == 0 && o.Entries.Exists(e => e.Touch);
                    if (touches) queue.Insert(0, o); else queue.Add(o);
                }
            if (p == 0 || children) queue.AddRange(self.Children);
            if (!s.Edit && p == 1) foreach (PassObject o in queue) s.Touch(o);
            int at = 0;
            while (at < queue.Count)
            {
                PassObject o = queue[at];
                if ((s.Edit && o != s.EditCurrent) || o.Entries.Count <= 0) { at++; continue; }
                for (int k = o.Entries.Count - 1; k >= 0; k--)
                {
                    PassEntry e = o.Entries[k];
                    s.Run(o, e);
                    if (o.Dead) break;
                    if (s.Pending()) { o.Entries.RemoveAt(k); break; }
                    if (s.Edit) { s.EditBusy = p == 1; return; }
                    o.Entries.RemoveAt(k);
                }
                if (s.Pending()) { s.Edit = false; s.Dispatch(); return; }
                if (o.Dead) queue.Remove(o); else at++;
            }
        }
        if (!s.Edit && objects) s.Finish();
    }
}

/// <summary>One queued movement step of a thing (the records of the list at +0x2a4 read by 0x55F164).</summary>
public sealed class MoveStep
{
    public double StartX, StartY, Dx, Dy, Time, TargetX, TargetY;
    public int Flags;
    public bool Started;
}

/// <summary>State and callbacks of the movement queue step 0x55F164.</summary>
public sealed class MoveQueueSteps
{
    public double X, Y, Epsilon;
    public int Column, Row, Facing;
    public bool Flagged, HasOwner;
    public List<MoveStep> Queue = new();
    public double WidthTiles, HeightTiles;
    public Func<double, double, bool> Blocked = (_, _) => false;
    public Func<double, double, bool> OwnerBlocked = (_, _) => false;
    public Action<int> Face = _ => { };
    public Action<string> Script = _ => { };
    public Action<string?, int> Animate = (_, _) => { };
    public bool Bomy;
}

/// <summary>The movement queue step 0x55F164.</summary>
public static class MoveQueue
{
    public static void Run(MoveQueueSteps s)
    {
        if (s.Queue.Count == 0) return;
        MoveStep step = s.Queue[0];
        if (!step.Started) { s.X = step.StartX; s.Y = step.StartY; step.Started = true; }
        bool turns = (step.Flags & 0x40) != 0;
        (double beforeX, double beforeY) = (s.X, s.Y);
        bool script = false, finished = false;
        int count = (int)Math.Floor(step.Time / 0.05);
        if (count <= 0) { step.Time = 0; }
        else
        {
            double dx = step.Dx / count, dy = step.Dy / count;
            if ((step.Flags & 0x10) != 0) s.Face(Math.Abs(dx) > Math.Abs(dy) ? dx >= 0 ? 3 : 1 : dy >= 0 ? 2 : 0);
            bool blocked = false;
            double nx = s.X + dx, ny = s.Y + dy;
            if ((step.Flags & 0x24) != 0)
            {
                (double ax, double ay) = s.Flagged ? Flagged(s.Facing) : Plain(s);
                nx += ax;
                ny += ay;
                if ((step.Flags & 4) != 0 && s.Blocked(s.Column * 64 + nx, s.Row * 64 + ny)) blocked = true;
                if ((step.Flags & 0x20) != 0 && s.HasOwner && s.OwnerBlocked(nx, ny)) blocked = true;
            }
            if (blocked) { script = (step.Flags & 8) != 0; finished = true; s.Queue.Clear(); }
            else { s.X += dx; s.Y += dy; step.Dx -= dx; step.Dy -= dy; step.Time -= 0.05; }
        }
        if (!finished && step.Time < s.Epsilon)
        {
            script = (step.Flags & 8) != 0;
            s.X = step.TargetX;
            s.Y = step.TargetY;
            s.Queue.RemoveAt(0);
        }
        if (script) s.Script("movementfinished");
        if (!turns || !s.Flagged) return;
        if (s.HasOwner && s.OwnerBlocked(s.X + 1.5, s.Y + 2.0)) { s.Animate(s.Bomy ? "bomy_kick" : null, 0x70 / 4); return; }
        double movedX = Math.Abs(beforeX - s.X), movedY = Math.Abs(beforeY - s.Y);
        if (s.Queue.Count <= 0 || (movedX < s.Epsilon && movedY < s.Epsilon)) s.Animate(s.Bomy ? "bomy_idle" : null, 0);
        else if (movedX < 0.5 && movedY < 0.5) s.Animate(s.Bomy ? "bomy_walk" : null, 2);
        else s.Animate(s.Bomy ? "bomy_walk" : null, 1);
    }

    private static (double, double) Flagged(int facing) => facing switch { 0 => (1.5, 1.0), 1 => (0.5, 1.5), 2 => (1.5, 3.0), _ => (2.5, 1.5) };

    private static (double, double) Plain(MoveQueueSteps s) => s.Facing switch { 0 => (s.WidthTiles / 2.0, 0), 1 => (0, s.HeightTiles / 2.0), 2 => (s.WidthTiles / 2.0, s.HeightTiles), _ => (s.WidthTiles, s.HeightTiles / 2.0) };
}

/// <summary>A numbered part of a thing as listed by the thing list sync 0x540B08 (the +0x54 number).</summary>
public sealed class SyncPart { public int Id, Kind, Wide, Tall, Extra; public double X, Y, Height, Spare60, Spare68, Spare70, Spare78, Spare80; }

/// <summary>A thing with parts (the list at +0x148 of its object) in the thing list sync 0x540B08.</summary>
public sealed class SyncSource { public List<SyncPart> Parts = new(); }

/// <summary>The first half of the thing list sync 0x540B08: which numbered parts are to be told to the server, and whether the 100-step resend is due.</summary>
public static class ThingSyncCollect
{
    public static List<SyncPart> Parts(SyncPart? overlay, SyncSource? selected, SyncSource? extra, IEnumerable<SyncSource> owned)
    {
        List<SyncPart> told = new();
        if (overlay is not null) told.Add(overlay);
        List<SyncSource> sources = new();
        if (selected is not null) sources.Add(selected);
        if (extra is not null) sources.Add(extra);
        foreach (SyncSource source in owned) if (!sources.Contains(source)) sources.Add(source);
        foreach (SyncSource source in sources)
            foreach (SyncPart part in source.Parts)
                if (part.Id >= 0 && part.Id < 200 && !told.Exists(known => known.Id == part.Id)) told.Add(part);
        return told;
    }

    public static bool ResendDue(bool hadList, int toldCount, ref int counter)
    {
        if (!hadList && toldCount > 0) counter = 0;
        if (--counter >= 0) return false;
        counter = 100;
        return true;
    }
}

/// <summary>What the thing list sync remembers of a part between calls (the records of the list at +0x33C).</summary>
public sealed class SyncRecord { public int Id, Kind; public string Text0 = "", Text4 = "", Text5 = "", Text6 = ""; public double X, Y, Height; }

/// <summary>The second half of the thing list sync 0x540B08: the text that tells the server what changed.</summary>
public static class ThingSync
{
    private static int Twice(double value) => (int)Math.Round(value * 2.0 + 0.0001, MidpointRounding.ToEven);

    public static string Build(IReadOnlyList<SyncPart> told, List<SyncRecord> stored, bool resend, Func<SyncPart, int, string> field)
    {
        string total = resend ? ")" : "";
        if (!resend)
            foreach (SyncRecord record in stored)
            {
                bool seen = false;
                foreach (SyncPart part in told)
                {
                    if (part.Id != record.Id) continue;
                    seen = true;
                    string acc = "", text0 = field(part, 0);
                    if (text0 != record.Text0) acc += " " + text0;
                    if (part.Kind != record.Kind) acc += "#" + field(part, 3);
                    if (Twice(part.X) != Twice(record.X)) acc += "!" + field(part, 1);
                    if (Twice(part.Y) != Twice(record.Y)) acc += "\"" + field(part, 2);
                    if (Twice(part.Height) != Twice(record.Height)) acc += "'" + field(part, 7);
                    string t4 = field(part, 4), t5 = field(part, 5), t6 = field(part, 6);
                    if (t4 != record.Text4) acc += "$" + t4;
                    if (t5 != record.Text5) acc += "%" + t5;
                    if (t6 != record.Text6) acc += "&" + t6;
                    if (acc.Length > 0) total += (char)(record.Id + 10 + 0x20) + acc;
                    break;
                }
                if (!seen) total += (char)(record.Id + 10 + 0x20) + "  ";
            }
        foreach (SyncPart part in told)
        {
            if (!resend && stored.Exists(record => record.Id == part.Id)) continue;
            string acc = " " + field(part, 0);
            if (part.Kind != 1) acc += "#" + field(part, 3);
            acc += "!" + field(part, 1) + "\"" + field(part, 2);
            if (part.Height != 0.0) acc += "'" + field(part, 7);
            if (part.Wide > 0 && part.Tall > 0) acc += "$" + field(part, 4);
            if (part.Spare60 != 0.0 || part.Spare68 != 0.0 || part.Spare70 != 0.0 || part.Spare78 != 0.0) acc += "%" + field(part, 5);
            if (part.Spare80 != 0.0) acc += "&" + field(part, 6);
            if (part.Extra != 0) acc += "(" + field(part, 8);
            total += (char)(part.Id + 10 + 0x20) + acc;
        }
        return total;
    }

    /// <summary>The whole sync 0x540B08: whether anything was sent.</summary>
    public static bool Run(bool editor, SyncPart? overlay, SyncSource? selected, SyncSource? extra, IEnumerable<SyncSource> owned, List<SyncRecord> stored, ref int counter, Func<SyncPart, int, string> field, Action<string> send)
    {
        if (!editor) return false;
        List<SyncPart> told = ThingSyncCollect.Parts(overlay, selected, extra, owned);
        bool resend = ThingSyncCollect.ResendDue(stored.Count > 0, told.Count, ref counter);
        string total = Build(told, stored, resend, field);
        Remember(told, stored, field);
        if (total.Length <= 0) return false;
        send(total);
        return true;
    }

    public static void Remember(IReadOnlyList<SyncPart> told, List<SyncRecord> stored, Func<SyncPart, int, string> field)
    {
        stored.Clear();
        foreach (SyncPart part in told) stored.Add(new SyncRecord { Id = part.Id, Text0 = field(part, 0), X = part.X, Y = part.Y, Height = part.Height, Kind = part.Kind, Text4 = field(part, 4), Text5 = field(part, 5), Text6 = field(part, 6) });
    }
}

/// <summary>Everything the item, attack and action key handler 0x5366BC asks of the rest of the game.</summary>
public sealed class KeyPressSteps
{
    public bool Blocked, HasOwner = true, EditorBusy, Carrying, AttackHeld, CarryObject, WeaponsEnabled;
    public int State, Direction, Selected, WeaponCount, Features, GrabState;
    public double X, Y;
    public bool CanCycle = true, SpecialCarry;
    public Func<double, double, bool> Shut = (_, _) => false;
    public Func<double, double, bool> OwnerShut = (_, _) => false;
    public Func<int> HeldCount = () => 0;
    public Action<int> SetState = _ => { };
    public Action<int> SetAnimation = _ => { };
    public Action<int> SetStep = _ => { };
    public Action ThrowCarried = () => { }, Grab = () => { }, StopThrow = () => { }, CycleItem = () => { }, PopHeld = () => { }, Fire = () => { };
    public Func<bool> LiftFront = () => false, PushAhead = () => false, PlaceCarried = () => false, CanGrab = () => false;
    public Action<int, bool> PutDown = (_, _) => { };
    public Action<int> SelectWeapon = _ => { };
    public Func<bool> FiredName = () => false, WeaponReady = () => false;
    public int[] CarryKinds = new int[3];
    public Func<int> CarryKind = () => 0;
    public Action<string> WeaponEvent = _ => { };
    public Action<double, double> WeaponPlace = (_, _) => { };
    public Action<bool> Probing = _ => { };
}

/// <summary>The item, attack and action key handler 0x5366BC.</summary>
public static class ItemKeys
{
    private static readonly (double X, double Y)[] Around = { (0, -2), (-2, 0), (0, 2), (2, 0) };

    public static void Press(int key, KeyPressSteps s)
    {
        if (s.Blocked || !s.HasOwner || s.EditorBusy) return;
        if (key == 5) Attack(s);
        else if (key == 6) Action(s);
        else if (key == 4) Item(s);
    }

    private static void Attack(KeyPressSteps s)
    {
        if (!s.Carrying) { s.Grab(); return; }
        s.ThrowCarried();
        if (s.State == 1 || s.State == 0xE) s.SetState(0);
    }

    private static void Action(KeyPressSteps s)
    {
        if (s.CarryObject)
        {
            int at = (s.Direction + 3) % 4;
            double px = s.X + 1.5 + Around[at].X, py = s.Y + 2.0 + Around[at].Y;
            s.Probing(true);
            bool shut = s.OwnerShut(px - 0.5, py - 0.5) || s.OwnerShut(px - 0.5, py + 0.5) || s.OwnerShut(px + 0.5, py - 0.5) || s.OwnerShut(px + 0.5, py + 0.5);
            s.Probing(false);
            if (!shut) s.PutDown(at, false);
            return;
        }
        if (s.Carrying)
        {
            if (s.State == 0xE) { s.StopThrow(); return; }
            s.ThrowCarried();
            if (s.State == 1) s.SetState(0);
            return;
        }
        if (s.State == 5 || s.State == 4 || s.State == 0xA) return;
        if (s.LiftFront()) { s.SetState(4); s.SetAnimation(10); s.SetStep(5); }
        else if (s.PushAhead()) { s.SetState(5); s.SetStep(1); s.SetAnimation(8); }
        else if (s.AttackHeld && s.CanGrab() && (s.Features & 0x10) > 0) s.CycleItem();
    }

    private static void Item(KeyPressSteps s)
    {
        if (s.CarryObject && !s.OwnerShut(s.X + 1.5, s.Y + 2.0))
        {
            int count = s.HeldCount();
            if (count > 0) { s.SetState(0xC); s.SetStep(0); s.PopHeld(); s.SetAnimation(0x44 / 4); return; }
            if (s.PlaceCarried()) return;
            if (s.WeaponsEnabled && s.Selected >= 0 && s.WeaponReady()) { s.WeaponPlace(s.X + 1.5, s.Y + 2.0); s.WeaponEvent("firedonhorse"); }
            return;
        }
        if (s.Carrying)
        {
            if (s.State == 0xE) { s.StopThrow(); return; }
            if (s.GrabState != 0) s.SetState(0xE);
            else for (int i = 0; i < 3; i++) if (s.CarryKind() == s.CarryKinds[i]) s.SetState(0xE);
            if (s.State == 0xE) s.SetAnimation(0x30 / 4);
            return;
        }
        if (!s.WeaponsEnabled) return;
        if (s.AttackHeld && s.WeaponCount > 0 && (s.Features & 0x20) > 0) { s.SelectWeapon((s.Selected + 1) % s.WeaponCount); return; }
        if (s.OwnerShut(s.X + 1.5, s.Y + 2.0)) return;
        if (s.Selected >= 0 && s.WeaponReady()) { s.WeaponPlace(s.X + 1.5, s.Y + 2.0); s.WeaponEvent("weaponfired"); }
    }
}

/// <summary>State and callbacks for the first part of the key-down handler 0x534CF0: the chat key and the paged message box.</summary>
public sealed class KeyDownHeadSteps
{
    public int Mode, Page, Features;
    public bool HasLevel = true, ChatActive, MessageOpen, MessageBusy;
    public string Message = "";
    public double X, Y;
    public Action ChatOff = () => { }, ChatOn = () => { }, CloseMessage = () => { };
    public Action<string, double, double> Play = (_, _, _) => { };
}

/// <summary>The chat key and the message box paging of 0x534CF0: true when the key was used up here.</summary>
public static class KeyDownHead
{
    public static bool Run(int key, KeyDownHeadSteps s)
    {
        if (s.Mode == 3 || !s.HasLevel) return true;
        if (key == 8)
        {
            if (s.ChatActive) s.ChatOff();
            else if ((s.Features & 0x40) > 0) s.ChatOn();
            return true;
        }
        if (s.ChatActive) return true;
        if (!s.MessageOpen) return false;
        if (s.MessageBusy) return true;
        if (key == 7) { s.CloseMessage(); return true; }
        int lines = 1 + s.Message.Count(letter => letter == '\n');
        if (key == 0)
        {
            if (s.Page < 3) return true;
            s.Page -= 3;
            s.Play("nextpage.wav", s.X + 1.5, s.Y + 2.0);
        }
        else if (lines >= s.Page + 3)
        {
            s.Page += 3;
            s.Play("nextpage.wav", s.X + 1.5, s.Y + 2.0);
        }
        else s.CloseMessage();
        return true;
    }
}

/// <summary>State and callbacks of the key-down handler 0x534CF0 beyond its head.</summary>
public sealed class KeyDownSteps
{
    public int Mode, Page, Features, State, StateTimer, Direction, SelectedItem, WeaponCount, SelectedWeapon, LevelValue, Row, Column, FreezeTime;
    public bool EditorActive, EditorExists, Blocked, DefaultMovement, AttackHeld, Carried, ItemAllowed, CanCycle, CanGrab, MapReady, Cursor, FlagOwner, LevelMarked;
    public bool[] ItemUsable = new bool[64];
    public int MapWidth, MapHeight, MapCellsAcross, MapCellsDown, ViewWidth, ViewHeight, CursorX, CursorY, OwnerKind;
    public double X, Y;
    public Action<int> SetMode = _ => { }, SetState = _ => { }, MenuKey = _ => { }, Editor = _ => { }, SelectWeapon = _ => { }, SelectItem = _ => { }, SetAnimation = _ => { }, FlagOff = _ => { };
    public Action Revive = () => { }, Wading = () => { }, CloseMap = () => { }, PauseOff = () => { }, CycleItem = () => { }, Refresh = () => { }, HideMap = () => { }, Key = () => { };
    public Func<int> NextItem = () => 0;
    public Func<int, bool> UseItem = _ => false;
    public Action<int, double, double> DropItem = (_, _, _) => { };
    public Action<string, double, double> Play = (_, _, _) => { };
    public Action<int> ItemKey = _ => { };
    public Action<int> EditorKey = _ => { };
}

/// <summary>The rest of the key-down handler 0x534CF0: the editor, the weapon menu, the pause and map states and the game keys.</summary>
public static class KeyDown
{
    private static readonly (double X, double Y)[] Drop = { (0, -3), (-2, 0), (0, 2), (2, 0) };

    public static void Run(int key, KeyDownSteps s)
    {
        if (s.EditorExists && s.EditorActive)
        {
            if (s.Mode == 1) s.SetMode(0);
            s.EditorKey(key);
            return;
        }
        if (!s.Blocked)
        {
            if (key == 9)
            {
                if (s.Mode == 1 && s.Page == 2) { s.SetMode(0); return; }
                if (s.Mode != 0 && s.Mode != 1) return;
                if ((s.Features & 4) > 0) { s.SetMode(1); s.Page = 2; }
                return;
            }
            if (s.Mode == 1 && s.Page == 2) { s.MenuKey(key); return; }
            if ((s.Mode == 2 && s.StateTimer >= 0x1C) || s.Mode == 4) { s.Revive(); return; }
            if (key == 10)
            {
                if (s.State == 0xB) return;
                if (s.Mode == 0)
                {
                    if ((s.Features & 2) <= 0 || s.LevelMarked) return;
                    s.SetMode(1);
                    s.Page = 0;
                    if (s.State == 9) s.SetState(0);
                    return;
                }
                s.PauseOff();
                return;
            }
            if (s.Mode == 2) return;
        }
        if (key == 7) { MapKey(s); return; }
        if (s.Mode == 1)
        {
            if (s.Page != 1) return;
            if (key == 0) s.CursorY -= 8;
            else if (key == 1) s.CursorX -= 8;
            else if (key == 2) s.CursorY += 8;
            else if (key == 3) s.CursorX += 8;
            s.Refresh();
            return;
        }
        if (s.Blocked) return;
        if (s.State == 9) { Holding(key, s); return; }
        if ((s.State == 3 && s.StateTimer >= 0x1E) || s.State is 2 or 4 or 0xB or 0xC) return;
        if (s.Mode != 0 && (s.Mode != 1 || (s.Features & 2) > 0)) return;
        if (!s.DefaultMovement)
        {
            if (key == 6 && s.AttackHeld && s.CanGrab && (s.Features & 0x10) > 0) s.CycleItem();
            if (key == 4 && s.AttackHeld && s.WeaponCount > 0 && (s.Features & 0x20) > 0) s.SelectWeapon((s.SelectedWeapon + 1) % s.WeaponCount);
            return;
        }
        if (!((s.State == 6 || s.State == 0xD) && !s.Carried)) s.EditorKey(key);
        if (key >= 4 && key <= 6) s.ItemKey(key);
        if (!s.Carried) s.Wading();
    }

    /// <summary>The whole handler 0x534CF0: the head, then the rest.</summary>
    public static void Handle(int key, KeyDownHeadSteps head, KeyDownSteps body)
    {
        if (!KeyDownHead.Run(key, head)) Run(key, body);
    }

    private static void MapKey(KeyDownSteps s)
    {
        if (s.Mode == 1)
        {
            if (s.Page != 1) return;
            s.SetMode(0);
            s.HideMap();
            if (s.Blocked || !s.DefaultMovement || s.FreezeTime >= 0 || !s.FlagOwner || s.OwnerKind != 0x19) return;
            s.SetAnimation(0x6C / 4);
            return;
        }
        if ((s.Features & 1) <= 0 || !s.MapReady || s.MapCellsAcross <= 0 || s.MapCellsDown <= 0) return;
        if (s.Column >= 0)
        {
            s.CursorX = (int)Math.Floor((double)s.MapWidth * s.Column / (s.MapCellsAcross << 6)) - s.ViewWidth / 2;
            s.CursorY = (int)Math.Floor((double)s.MapHeight * s.Row / (s.MapCellsDown << 6)) - s.ViewHeight / 2;
            s.Refresh();
        }
        else
        {
            s.CursorX = (s.MapWidth - s.ViewWidth) / 2;
            s.CursorY = (s.MapHeight - s.ViewHeight) / 2;
        }
        s.SetMode(1);
        s.Page = 1;
        if (s.Blocked || !s.DefaultMovement || s.FreezeTime >= 0 || !s.FlagOwner) return;
        if (s.OwnerKind == 0 || s.OwnerKind == 2 || s.OwnerKind == 0x13) s.SetAnimation(0x64 / 4);
    }

    private static void Holding(int key, KeyDownSteps s)
    {
        if (key == 6)
        {
            if (s.AttackHeld)
            {
                s.SelectItem(s.NextItem());
                s.Play("item2.wav", s.X + 1.5, s.Y + 2.0);
                return;
            }
            if (s.ItemUsable[s.SelectedItem] && s.UseItem(s.SelectedItem))
            {
                double x = s.X + 0.5 + Drop[s.Direction & 3].X, y = s.Y + 1.0 + Drop[s.Direction & 3].Y;
                s.DropItem(s.SelectedItem, x, y);
                s.Play("item.wav", s.X + 1.5, s.Y + 2.0);
            }
        }
        s.SetState(0);
        s.Wading();
    }
}

/// <summary>A thing in flight after being thrown (the records stepped by 0x577A14).</summary>
public sealed class FlyingThing
{
    public int Kind, Timer, Direction, Team, Owner = -1, BombPower;
    public double X, Y, GroundY;
    public bool HasCarried, Marked, HasSpawn, IsThing;
}

/// <summary>What the flight step 0x577A14 reads of the player and asks of the level.</summary>
public sealed class FlightSteps
{
    public bool HasPlayer = true, HasLevel = true, TeamMatch, RulesOn, PlayerCanBeHit, EditorOwned, LevelOwnedFlag;
    public double PlayerX, PlayerY, PlayerHealth;
    public Func<int, bool> HasNeighbour = _ => false;
    public Action<int> MoveToNeighbour = _ => { };
    public Func<double, double, bool> Shut = (_, _) => false;
    public Func<double, double, bool> OwnerShut = (_, _) => false;
    public Func<double, double, bool> NpcStruck = (_, _) => false;
    public Func<double, double, int, bool> ObjectsStrike = (_, _, _) => false;
    public Action<double, double, double> HurtPlayer = (_, _, _) => { };
    public Action<int, int> HurtDirection = (_, _) => { };
    public Action KillReport = () => { };
    public Action<int, double, double> Effect = (_, _, _) => { };
    public Action PlaceCarried = () => { }, Dropped = () => { }, Spawn = () => { };
    public Func<bool> CarriedHasImage = () => false, CarriedIsPlayer = () => false;
    public Action<double, double> PlaceImageCarried = (_, _) => { }, PlacePlayerCarried = (_, _) => { }, PlaceOtherCarried = (_, _) => { };
    public Func<int, bool> KindIsHit = _ => false;
}

/// <summary>The flight step of a thrown thing 0x577A14: true when it has landed or struck something.</summary>
public static class FlightStep
{
    private static readonly (double X, double Y, double Ground)[] Move = { (0, -0.8, -1.0), (-1.0, 0.2, 0.0), (0.0, 1.2, 1.0), (1.0, 0.2, 0.0) };
    private static readonly (int X, int Y)[] Push = { (0, -1), (-1, 0), (0, 1), (1, 0) };

    public static bool Run(FlyingThing t, FlightSteps s)
    {
        if (!s.HasPlayer || !s.HasLevel) return false;
        t.Timer--;
        (double dx, double dy, double dg) = Move[t.Direction & 3];
        t.X += dx;
        t.Y += dy;
        t.GroundY += dg;
        bool ended = false;
        if (!t.HasCarried && EdgeCross(t, s)) return false;
        ended = s.Shut(t.X + 1.0, t.GroundY + 1.0);
        if (!ended && s.NpcStruck(t.X + 1.0, t.GroundY + 1.0)) ended = true;
        if (!ended) ended = s.ObjectsStrike(t.X + 1.0, t.Y + 1.0, t.Direction);
        if (s.TeamMatch && s.RulesOn && !ended && s.PlayerCanBeHit && !t.Marked && Math.Abs(t.X - (s.PlayerX + 0.5)) < 2.0 && Math.Abs(t.GroundY - (s.PlayerY + 1.0)) < 2.0)
        {
            if (!(s.EditorOwned && s.LevelOwnedFlag))
            {
                double amount = s.PlayerHealth == 1.0 ? 0.5 : 1.0;
                s.HurtPlayer(amount, Push[t.Direction & 3].X, Push[t.Direction & 3].Y);
                if (s.PlayerHealth <= 0.0 && s.EditorOwned) s.KillReport();
            }
            ended = true;
        }
        if (t.Timer > 0 && !ended) return false;
        int code;
        if (t.HasCarried)
        {
            code = s.OwnerShut(t.X + 1.0, t.Y + 1.0) ? 5 : -1;
            if (s.CarriedHasImage()) s.PlaceImageCarried(t.X + 1.0, t.Y);
            else if (s.CarriedIsPlayer()) s.PlacePlayerCarried(t.X, t.GroundY);
            else s.PlaceOtherCarried(t.X, t.Y);
            t.HasCarried = false;
            s.Dropped();
        }
        else
        {
            code = s.OwnerShut(t.X + 1.0, t.Y + 1.0) ? 5 : t.Kind == 0x105 ? 0 : t.Kind == 0x10B ? 3 : 2;
            if (s.KindIsHit(t.Kind) && t.HasSpawn) { code = -1; s.Spawn(); t.HasSpawn = false; }
        }
        if (code >= 0) s.Effect(code, t.X, t.GroundY);
        return true;
    }

    private static bool EdgeCross(FlyingThing t, FlightSteps s)
    {
        int d = t.Direction;
        bool cross = (t.X <= -1.0 && d == 1) || (t.Y <= -1.0 && d == 0) || (t.X >= 63.0 && d == 3) || (t.Y >= 63.0 && d == 2);
        if (!cross || !s.HasNeighbour(d)) return false;
        if (d == 0) t.Y += 64.0; else if (d == 1) t.X += 64.0; else if (d == 2) t.Y -= 64.0; else t.X -= 64.0;
        s.MoveToNeighbour(d);
        return true;
    }
}

/// <summary>A shot in flight (the arrow, bomb-less projectile records stepped by 0x576EFC).</summary>
public sealed class ShotThing
{
    public int Kind, Team, Bounce, Origin, Mode, Owner = -1;
    public double X, Y, Dx, Dy;
    /// <summary>How far right in the sprite sheet its picture sits: 32 pixels a mode for fire, blast and nuke shots (original 0x576E82).</summary>
    public int PictureShift => Mode is >= 1 and <= 3 ? Mode * 32 : 0;
}

/// <summary>What the shot step 0x576EFC reads of the player and asks of the level.</summary>
public sealed class ShotSteps
{
    public bool HasPlayer = true, HasLevel = true, RulesOn, PlayerCanBeHit, Defending, Blocked, EditorOwned, EditorOwnerListed;
    public int PlayerTeam, PlayerDirection, PlayerPower;
    public double PlayerX, PlayerY, PlayerHealth, Width = 1, Height = 1;
    public Func<int, bool> HasNeighbour = _ => false;
    public Action<int> MoveToNeighbour = _ => { };
    public Func<double, double, bool> Shut = (_, _) => false;
    public Func<double, double, int, bool> ObjectsStrike = (_, _, _) => false;
    public Func<double, double, bool> NpcShot = (_, _) => false;
    public int Striking;
    public IReadOnlyList<(double X, double Y)> Reflectors = Array.Empty<(double, double)>();
    public Action<double, double, double> HurtPlayer = (_, _, _) => { };
    public Action KillReport = () => { }, Knock = () => { };
    public Action<string, double, double> Sound = (_, _, _) => { };
    public Action<int, double, double> Effect = (_, _, _) => { };
    public Action<double, double> Explode = (_, _) => { };
    public Action<int> Sent = _ => { };
}

/// <summary>The shot step 0x576EFC: true when the shot is over.</summary>
public static class ShotStep
{
    public static bool Run(ShotThing t, ShotSteps s)
    {
        if (!s.HasPlayer || !s.HasLevel) return false;
        double w = s.Width, h = s.Height;
        int heading = Math.Abs(t.Dx) > Math.Abs(t.Dy) ? (t.Dx < 0 ? 1 : 3) : (t.Dy < 0 ? 0 : 2);
        t.X += t.Dx;
        t.Y += t.Dy;
        if ((t.X < -2.0 && heading == 1) || (t.Y < -2.0 && heading == 0) || (t.X >= 64.0 && heading == 3) || (t.Y >= 64.0 && heading == 2))
        {
            if (!s.HasNeighbour(heading)) return true;
            if (heading == 0) t.Y += 64.0; else if (heading == 1) t.X += 64.0; else if (heading == 2) t.Y -= 64.0; else t.X -= 64.0;
            s.MoveToNeighbour(heading);
            return false;
        }
        bool arrow = t.Kind >= 0x6B && t.Kind < 0x6F;
        if (t.Bounce >= 0)
        {
            t.Kind = Math.Abs(t.Kind % 4) + 0x6B;
            if (--t.Bounce < 0) return true;
        }
        bool over = false;
        if (t.Team == s.PlayerTeam && s.RulesOn && t.Bounce < 0 && t.Origin == 0 && s.PlayerCanBeHit
            && t.X + w > s.PlayerX + 0.5 && s.PlayerX + 2.5 > t.X && t.Y + h > s.PlayerY + 1.0 && s.PlayerY + 3.0 > t.Y)
        {
            if (s.PlayerDirection == (heading + 2) % 4 && s.Defending && s.PlayerPower >= 1 && t.Mode < 2)
            {
                s.Knock();
                if (s.PlayerPower == 1)
                {
                    if (arrow) { t.Bounce = 3; t.Dx = -t.Dx; t.Dy = -t.Dy; s.Sound("arrowon.wav", t.X + 0.5, t.Y + 0.5); }
                    else { if (t.Kind == 0x83) s.Effect(4, t.X, t.Y); return true; }
                }
                else if (s.PlayerPower >= 2)
                {
                    if (s.PlayerDirection == 0 || s.PlayerDirection == 2) t.Dy = -t.Dy; else t.Dx = -t.Dx;
                    if (arrow) t.Kind = (heading + 2) % 4 + 0x6B;
                    s.Sent(t.Kind);
                }
            }
            else
            {
                if (!(s.EditorOwned && s.EditorOwnerListed))
                {
                    double amount = t.Mode == 1 || t.Mode == 3 ? 1.0 : 0.5;
                    s.HurtPlayer(amount, t.Dx, t.Dy);
                    if (s.PlayerHealth <= 0.0 && s.EditorOwned) s.KillReport();
                }
                if (t.Kind == 0x83) s.Effect(4, t.X, t.Y);
                over = true;
            }
        }
        if (!over && !s.Blocked && t.Origin == 1 && t.Bounce < 0 && s.ObjectsStrike(t.X + w / 2.0, t.Y + h / 2.0, heading)) over = true;
        if (!over && t.Bounce < 0 && !(t.Kind == 0x83 && t.Origin != 1) && (s.Striking = t.Origin) >= 0 && s.NpcShot(t.X + w / 2.0, t.Y + h / 2.0))
        {
            if (!arrow) over = true;
            else { t.Bounce = 3; t.Dx = -t.Dx; t.Dy = -t.Dy; }
        }
        if (!over && t.Mode >= 2 && s.Shut(t.X + w / 2.0, t.Y + h / 2.0)) over = true;
        if (!over)
        {
            if (arrow && t.Mode < 2)
                foreach ((double rx, double ry) in s.Reflectors)
                    if (t.X + w > rx && rx + 2.0 > t.X && t.Y + h > ry && ry + 2.0 > t.Y) { t.Mode = 2; break; }
            return false;
        }
        if (t.Mode >= 2) { s.Sound("bomb.wav", t.X + w / 2.0, t.Y + h / 2.0); s.Explode(t.X + w / 2.0, t.Y + h / 2.0); }
        return true;
    }
}

/// <summary>What the tile part of the pull routine 0x531110 asks of the level and the player.</summary>
public sealed class TilePullSteps
{
    public int Direction, CellX, CellY;
    public double PlayerX, PlayerY;
    public Func<int, int, int> Tile = (_, _) => 0;
    public Action<int, int, int> SetTile = (_, _, _) => { };
    public Func<int, int, int> GroupTile = (_, _) => 0;
    public Func<int, int, bool> Free = (_, _) => false;
    public Action<int, int, int, int> Refresh = (_, _, _, _) => { };
    public Action<int, int, int[]> Undo = (_, _, _) => { };
    public Action<double, double> MovePlayer = (_, _) => { };
}

/// <summary>The tile-block branch of the pull routine 0x531110: a block of two by two tiles that matches a stored group is shifted one tile toward the player.</summary>
public static class TilePull
{
    private static readonly (int X, int Y)[] Step = { (0, -1), (-1, 0), (0, 1), (1, 0) };
    private static readonly int[] Probe = { 0, 4, 1, 4, 4, 0, 4, 1, 0, -3, 1, -3, -3, 0, -3, 1 };

    public static bool Run(TilePullSteps s)
    {
        int d = s.Direction & 3;
        (int ox, int oy) = Step[d];
        for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                if (s.Tile(s.CellX, s.CellY) != s.GroupTile(a, b)) continue;
                int bx = s.CellX - a, by = s.CellY - b;
                bool ok = true;
                for (int k = 0; k < 2 && ok; k++) ok = s.Free(Probe[d * 4 + k * 2] + bx, Probe[d * 4 + k * 2 + 1] + by);
                if (!ok) return false;
                int[] saved = new int[4];
                for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) saved[i * 2 + j] = s.Tile(bx + i, by + j);
                for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) s.SetTile(bx + i, by + j, s.Tile(bx + i - 2 * ox, by + j - 2 * oy));
                for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) s.SetTile(bx + i - ox, by + j - oy, saved[i * 2 + j]);
                s.Refresh(bx - 1, by - 1, 4, 4);
                int[] block = new int[16];
                for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) block[4 * j + i] = s.Tile(bx - 1 + i, by - 1 + j);
                s.Undo(bx - 1, by - 1, block);
                s.MovePlayer(s.PlayerX - ox, s.PlayerY - oy);
                return true;
            }
        return false;
    }
}

/// <summary>What the NPC branch of the pull routine 0x531110 asks of the level and the player.</summary>
public sealed class NpcPullSteps
{
    public int Direction;
    public double PlayerX, PlayerY, NpcX, NpcY, NpcWidth, NpcHeight;
    public int CellX, CellY;
    public Func<double, double, bool> Shut = (_, _) => false;
    public Action<bool> Marked = _ => { };
    public Action<int, int> MoveNpc = (_, _) => { };
    public Action<double, double> MovePlayer = (_, _) => { };
    public Action<string> Event = _ => { };
}

/// <summary>The NPC branch of the pull routine 0x531110: a pullable NPC is dragged one step when nothing blocks its far side.</summary>
public static class NpcPull
{
    private static readonly (int X, int Y)[] Step = { (0, -1), (-1, 0), (0, 1), (1, 0) };
    private static readonly int[] Probe = { 0, 3, 1, 3, 3, 0, 3, 1, 0, -3, 1, -3, -3, 0, -3, 1 };

    public static bool Run(NpcPullSteps s)
    {
        int d = s.Direction & 3;
        s.Marked(true);
        bool free = true;
        for (int k = 0; k < 2 && free; k++) free = !s.Shut(Probe[d * 4 + k * 2] + s.CellX, Probe[d * 4 + k * 2 + 1] + s.CellY);
        double wide = s.NpcWidth / 16.0, high = s.NpcHeight / 16.0;
        if (d == 0) for (double x = s.NpcX; free && s.NpcX + wide > x; x += 1.0) free = !s.Shut(x, s.NpcY + high);
        else if (d == 1) for (double y = s.NpcY; free && s.NpcY + high > y; y += 1.0) free = !s.Shut(s.NpcX + wide, y);
        else if (d == 2) for (double x = s.NpcX; free && s.NpcX + wide > x; x += 1.0) free = !s.Shut(x, s.NpcY - 1.0);
        else for (double y = s.NpcY; free && s.NpcY + high > y; y += 1.0) free = !s.Shut(s.NpcX - 1.0, y);
        s.Marked(false);
        if (!free) return false;
        (int ox, int oy) = Step[d];
        s.MoveNpc(-ox, -oy);
        s.MovePlayer(s.PlayerX - ox, s.PlayerY - oy);
        s.Event("waspulled");
        return true;
    }
}

/// <summary>The pull routine 0x531110: tells the server, then pulls a tile block when the player is in the level that owns it, else an NPC.</summary>
public static class Pull
{
    public static bool Run(bool hasOwner, int cellX, int cellY, bool ownerIsLevel, Action<int> send, Func<bool> tiles, Func<bool> npc)
    {
        if (!hasOwner || cellX < 0 || cellX >= 0x40 || cellY < 0 || cellY >= 0x40) return false;
        send(0);
        if (ownerIsLevel && tiles()) return true;
        return npc();
    }
}

/// <summary>The push routine 0x53085C, the mirror of the pull: a tile block or an NPC in front is shoved one step away from the player.</summary>
public static class PushRoutine
{
    private static readonly (int X, int Y)[] Step = { (0, -1), (-1, 0), (0, 1), (1, 0) };
    private static readonly int[] Probe = { 0, -1, 1, -1, -1, 0, -1, 1, 0, 2, 1, 2, 2, 0, 2, 1 };

    public static bool Tiles(TilePullSteps s)
    {
        int d = s.Direction & 3;
        (int ox, int oy) = Step[d];
        for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                if (s.Tile(s.CellX, s.CellY) != s.GroupTile(a, b)) continue;
                int bx = s.CellX - a, by = s.CellY - b;
                bool ok = true;
                for (int k = 0; k < 2 && ok; k++) ok = s.Free(Probe[d * 4 + k * 2] + bx, Probe[d * 4 + k * 2 + 1] + by);
                if (!ok) return false;
                int[] saved = new int[4];
                for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) saved[i * 2 + j] = s.Tile(bx + i, by + j);
                for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) s.SetTile(bx + i, by + j, s.Tile(bx + i + 2 * ox, by + j + 2 * oy));
                for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) s.SetTile(bx + i + ox, by + j + oy, saved[i * 2 + j]);
                s.Refresh(bx - 1, by - 1, 4, 4);
                int[] block = new int[16];
                for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) block[4 * j + i] = s.Tile(bx - 1 + i, by - 1 + j);
                s.Undo(bx - 1, by - 1, block);
                s.MovePlayer(s.PlayerX + ox, s.PlayerY + oy);
                return true;
            }
        return false;
    }

    public static bool Npc(NpcPullSteps s)
    {
        int d = s.Direction & 3;
        s.Marked(true);
        bool free = true;
        double wide = s.NpcWidth / 16.0, high = s.NpcHeight / 16.0;
        if (d == 0) for (double x = s.NpcX; free && s.NpcX + wide > x; x += 1.0) free = !s.Shut(x, s.NpcY - 1.0);
        else if (d == 1) for (double y = s.NpcY; free && s.NpcY + high > y; y += 1.0) free = !s.Shut(s.NpcX - 1.0, y);
        else if (d == 2) for (double x = s.NpcX; free && s.NpcX + wide > x; x += 1.0) free = !s.Shut(x, s.NpcY + high);
        else for (double y = s.NpcY; free && s.NpcY + high > y; y += 1.0) free = !s.Shut(s.NpcX + wide, y);
        s.Marked(false);
        if (!free) return false;
        (int ox, int oy) = Step[d];
        s.MoveNpc(ox, oy);
        s.MovePlayer(s.PlayerX + ox, s.PlayerY + oy);
        s.Event("waspushed");
        return true;
    }

    public static bool Run(bool hasOwner, int cellX, int cellY, bool ownerIsLevel, Action<int> send, Func<bool> tiles, Func<bool> npc)
    {
        if (!hasOwner || cellX < 0 || cellX >= 0x40 || cellY < 0 || cellY >= 0x40) return false;
        send(0);
        if (ownerIsLevel && tiles()) return true;
        return npc();
    }
}

/// <summary>The first simple handlers of the own player property parser 0x53FE74 (ids 1 to 4): each returns the characters consumed.</summary>
public static class OwnPropertyHandlers
{
    /// <summary>Id 1 (0x54010D): the byte minus 0x20 from one to twenty goes to the slot set by 0x528400.</summary>
    public static int Slot(string text, Action<int> set)
    {
        int value = text[1] - 0x20;
        if (value > 0 && value <= 0x14) set(value);
        return 1;
    }

    /// <summary>Id 2 (0x540137): the byte minus 0x20 over the divisor at 0x540A30 minus the current health, applied through 0x5346A4.</summary>
    public static int HealthChange(string text, double divisor, double health, Action<double> apply)
    {
        apply((text[1] - 0x20) / divisor - health);
        return 1;
    }

    /// <summary>Id 3 (0x54016E): three characters make a number (first shifted by 14, second by 7); one to 9999999 goes to 0x528314; consumed three.</summary>
    public static int Rupees(string text, Action<int> set)
    {
        int value = (text[1] - 0x20 << 14) + (text[2] - 0x20 << 7) + (text[3] - 0x20);
        if (value >= 0 && value <= 9999999) set(value);
        return 3;
    }

    /// <summary>Id 4 (0x5401B8): the byte minus 0x20 from zero to 99 goes to 0x5283B0.</summary>
    public static int Count(string text, Action<int> set)
    {
        int value = text[1] - 0x20;
        if (value >= 0 && value <= 0x63) set(value);
        return 1;
    }
}

/// <summary>Handlers 5 to 12 and the generic one of the own player property parser 0x53FE74.</summary>
public static class OwnPropertyMore
{
    /// <summary>Id 5 (0x5401E2): 0 to 99 into 0x5282C4.</summary>
    public static int Five(string text, Action<int> set)
    {
        int value = text[1] - 0x20;
        if (value >= 0 && value <= 0x63) set(value);
        return 1;
    }

    /// <summary>Id 6 (0x54020C): the byte minus 0x20 into 0x528450.</summary>
    public static int Six(string text, Action<int> set)
    {
        set(text[1] - 0x20);
        return 1;
    }

    /// <summary>Id 7 (0x540223): values 1 to 4 start the built-in weapon 8, 3 to 6 the built-in weapon 12 and 3 also weapon 0x17 (0x537E5C with the flag set).</summary>
    public static int Seven(string text, Action<int> builtIn)
    {
        int value = text[1] - 0x20;
        if (value >= 1 && value <= 4) builtIn(8);
        if (value >= 2 && value <= 5) builtIn(0xC);
        if (value == 3) builtIn(0x17);
        return 1;
    }

    /// <summary>Ids 8 and 9 (0x540278): a byte of ten or more is followed by a length byte; the text from the second character on, as long as that plus two, goes to 0x566C6C.</summary>
    public static int EightNine(string text, Action<string> apply)
    {
        int consumed = 1;
        if (text[1] - 0x20 >= 10) consumed = Math.Max(0, text[2] - 0x20) + 2;
        apply(Slice(text, 1, consumed + 1));
        return consumed;
    }

    /// <summary>The generic handler (0x5402C3): a length byte, the text after the id of that length plus one goes to 0x566C6C.</summary>
    public static int Generic(string text, Action<string> apply)
    {
        int consumed = Math.Max(0, text[1] - 0x20) + 1;
        apply(Slice(text, 1, consumed + 1));
        return consumed;
    }

    /// <summary>Id 11 (0x5402FC): a byte of a hundred or more means a length of that minus a hundred plus one.</summary>
    public static int Eleven(string text, Action<string> apply)
    {
        int consumed = 1, value = text[1] - 0x20;
        if (value >= 100) consumed = value - 100 + 1;
        apply(Slice(text, 1, consumed + 1));
        return consumed;
    }

    private static string Slice(string text, int from, int count) => from >= text.Length ? "" : text.Substring(from, Math.Min(count, text.Length - from));
}

/// <summary>Handlers 12 to 20 of the own player property parser 0x53FE74.</summary>
public static class OwnPropertyTail
{
    private static int Length(string text) => Math.Max(0, text[1] - 0x20);

    private static string Slice(string text, int from, int count) => from >= text.Length ? "" : text.Substring(from, Math.Min(count, text.Length - from));

    /// <summary>Id 12 (0x540337): the chat text after a length byte replaces the text at +0x88 when it differs and starts the sixty step display (+0x130).</summary>
    public static int Chat(string text, ref string current, ref int timer)
    {
        int length = Length(text);
        string value = Slice(text, 2, length);
        if (value != current) { current = value; timer = 0x3C; }
        return length + 1;
    }

    /// <summary>Id 13 (0x540392): five bytes, or eight when 0x516CD0 holds, each minus 0x20 into the dword array at +0xA8.</summary>
    public static int Colours(string text, bool wide, int[] values)
    {
        int count = wide ? 8 : 5;
        for (int i = 0; i < count; i++) values[i] = text[i + 1] - 0x20;
        return count;
    }

    /// <summary>Id 14 (0x5403DF): two base-128 characters into +0x11C, then 0x560D9C; consumed two.</summary>
    public static int Image(string text, out int number)
    {
        number = (text[1] - 0x20 << 7) + (text[2] - 0x20);
        return 2;
    }

    /// <summary>Ids 15 and 16 (0x540411 and 0x54044E): the byte over 2.0 (0x540A30), plus the owner thing coordinate when there is an owner, sets x or y.</summary>
    public static double Offset(string text, double divisor, double? ownerCoordinate) => (text[1] - 0x20) / divisor + (ownerCoordinate ?? 0.0);

    /// <summary>Id 18 (0x5404AF): bit four sets +0x15A, bit eight calls 0x5286CC(2), bit 0x10 sets 0x5284BC and bit 0x40 sets 0x5285AC.</summary>
    public static int Flags(string text, out bool four, out bool eight, out bool sixteen, out bool sixtyFour)
    {
        int bits = text[1] - 0x20;
        (four, eight, sixteen, sixtyFour) = ((bits & 4) != 0, (bits & 8) != 0, (bits & 0x10) != 0, (bits & 0x40) != 0);
        return 1;
    }

    /// <summary>Id 20 (0x5404F6): a length byte then a file name for +0x120 through 0x56B0D4.</summary>
    public static int FileName(string text, Func<string, string> fileName, out string value)
    {
        int length = Length(text);
        value = fileName(Slice(text, 2, length));
        return length + 1;
    }
}

/// <summary>Handlers 21 to 24 of the own player property parser 0x53FE74.</summary>
public static class OwnPropertyObjects
{
    /// <summary>Id 21 (0x54053C): a length byte and a name (".gif" appended when 0x56B204 returns it unchanged, nothing when the length is zero); consumed length plus one. Does nothing while 0x516D5C or 0x516CD0 hold (the length is still consumed).</summary>
    public static int Name(string text, bool blocked, Func<string, string> normalise, out string? name)
    {
        int length = Math.Max(0, text[1] - 0x20);
        name = null;
        if (blocked) return length + 1;
        if (length <= 0) { name = ""; return 1; }
        string value = text.Substring(2, Math.Min(length, text.Length - 2));
        if (value.Length > 0 && normalise(value) == value) value += ".gif";
        name = value;
        return length + 1;
    }

    /// <summary>Id 22 (0x5406C2): the byte minus 0x20 is set on the object at +0xA0 through 0x576D2C, capped at six and not below zero (read back through 0x576D78).</summary>
    public static int Power(string text, int current, Action<int> set)
    {
        int value = text[1] - 0x20;
        if (value > 6) value = 6;
        if (value < 0) value = 0;
        set(value);
        return 1;
    }

    /// <summary>Id 23 (0x540724): a byte above zero means five more characters, handed with it to 0x566C6C; consumed five.</summary>
    public static int Packed(string text, Action<string> apply)
    {
        if (text[1] - 0x20 <= 0) return 1;
        apply(text.Substring(1, Math.Min(6, text.Length - 1)));
        return 5;
    }

    /// <summary>Id 24 (0x540761): three characters (shifts 14, 7, 0) name the carried thing; when it differs from the one at +0x1D8 the carried thing is dropped; consumed three.</summary>
    public static int Carried(string text, bool blocked, int? current, out int number, out bool drop)
    {
        number = (text[1] - 0x20 << 14) + (text[2] - 0x20 << 7) + (text[3] - 0x20);
        drop = !blocked && current is { } known && known != number;
        return 3;
    }
}

/// <summary>Handlers 25 to 52 of the own player property parser 0x53FE74 and its loop end.</summary>
public static class OwnPropertyRest
{
    /// <summary>Ids that leave the loop at once (the jump table sends 33, 50, 51 and 53 to the end).</summary>
    public static bool Leaves(int id) => id == 33 || id == 50 || id == 51 || id == 53 || id > 74 || id < 0;

    /// <summary>The fixed lengths of the ids that only skip: 25 two, 27 to 29 and 31 three, 30 five (ids 26 and 32 consume one after their effect).</summary>
    public static int? Skip(int id) => id switch { 25 => 2, 27 or 28 or 29 or 31 => 3, 30 => 5, _ => null };

    /// <summary>Ids 26 and 32 (0x540823 and 0x540889): a byte from 0 to 100 goes to 0x52846C or 0x564778 (the latter also sets the display timer +0x25C to sixty); consumed one.</summary>
    public static int Percent(string text, Action<int> set)
    {
        int value = text[1] - 0x20;
        if (value >= 0 && value <= 0x64) set(value);
        return 1;
    }

    /// <summary>Id 34 (0x5408BD) and id 52 (0x54094D): a length byte; consumed length plus one, the text itself is ignored.</summary>
    public static int Length(string text) => Math.Max(0, text[1] - 0x20) + 1;

    /// <summary>Ids 36 and 42 (0x5408D7 and 0x5408FF): three or four characters after the id handed with it to 0x566C6C; consumed three or four.</summary>
    public static int Fixed(string text, int count, Action<string> apply)
    {
        apply(text.Substring(1, Math.Min(count + 1, text.Length - 1)));
        return count;
    }

    /// <summary>Ids 43 and 44 (0x540927 and 0x54093A): the byte minus 0x20 becomes the cell column or row (+0x30 or +0x34) and the level changed flag is set (0x5330C4 runs at the end).</summary>
    public static int Cell(string text, out int value)
    {
        value = text[1] - 0x20;
        return 1;
    }
}

/// <summary>Everything the own player property parser 0x53FE74 changes, as callbacks.</summary>
public sealed class OwnPropertySteps
{
    public Action<int> SetSlot1 = _ => { }, SetSlot3 = _ => { }, SetSlot4 = _ => { }, SetSlot5 = _ => { }, SetSlot6 = _ => { }, SetPercent26 = _ => { }, SetPercent32 = _ => { }, SetPower = _ => { }, SetCell30 = _ => { }, SetCell34 = _ => { };
    public Action<int> BuiltIn = _ => { };
    public Action<double> HealthChange = _ => { };
    public double Health;
    public Action<string> Apply = _ => { }, Text = _ => { };
    public Func<string, string> Normalise = s => s;
    public bool Blocked, WideColours;
    public int[] Colours = new int[8];
    public string Chat = "";
    public int ChatTimer;
    public Action<int> Image = _ => { };
    public Action<double> MoveX = _ => { }, MoveY = _ => { };
    public double? OwnerX, OwnerY;
    public Action<bool, bool, bool, bool> Flags = (_, _, _, _) => { };
    public Action<string> FileName = _ => { }, Name = _ => { };
    public int? CarriedNumber;
    public Action<int> Carried = _ => { };
    public Action<string?> HatName = _ => { };
    public bool LevelChanged;
    public Action<int, string> Report = (_, _) => { };
    public Action End = () => { };
}

/// <summary>The own player property parser 0x53FE74: walks the text and runs the handler of each property id.</summary>
public static class OwnPropertyParser
{
    public static void Run(string text, OwnPropertySteps s)
    {
        while (text.Length - 1 > 0)
        {
            int id = text[0] - 0x20;
            if (OwnPropertyRest.Leaves(id)) break;
            int consumed = Handle(id, text, s);
            s.Report(id, text);
            text = consumed + 1 >= text.Length ? "" : text.Substring(consumed + 1);
        }
        s.End();
    }

    private static int Handle(int id, string t, OwnPropertySteps s)
    {
        if (OwnPropertyRest.Skip(id) is { } skip) return skip;
        switch (id)
        {
            case 0: { int n = OwnPropertyRest.Length(t); s.Name(Slice(t, 2, n - 1)); return n; }
            case 1: return OwnPropertyHandlers.Slot(t, s.SetSlot1);
            case 2: return OwnPropertyHandlers.HealthChange(t, 2.0, s.Health, s.HealthChange);
            case 3: return OwnPropertyHandlers.Rupees(t, s.SetSlot3);
            case 4: return OwnPropertyHandlers.Count(t, s.SetSlot4);
            case 5: return OwnPropertyMore.Five(t, s.SetSlot5);
            case 6: return OwnPropertyMore.Six(t, s.SetSlot6);
            case 7: return OwnPropertyMore.Seven(t, s.BuiltIn);
            case 8: case 9: return OwnPropertyMore.EightNine(t, s.Apply);
            case 11: return OwnPropertyMore.Eleven(t, s.Apply);
            case 12: return OwnPropertyTail.Chat(t, ref s.Chat, ref s.ChatTimer);
            case 13: return OwnPropertyTail.Colours(t, s.WideColours, s.Colours);
            case 14: { int c = OwnPropertyTail.Image(t, out int number); s.Image(number); return c; }
            case 15: s.MoveX(OwnPropertyTail.Offset(t, 2.0, s.OwnerX)); return 1;
            case 16: s.MoveY(OwnPropertyTail.Offset(t, 2.0, s.OwnerY)); return 1;
            case 17: case 19: case 45: s.Apply(Slice(t, 1, 2)); return 1;
            case 18: { int c = OwnPropertyTail.Flags(t, out bool a, out bool b, out bool d, out bool e); s.Flags(a, b, d, e); return c; }
            case 20: { int c = OwnPropertyTail.FileName(t, f => f, out string value); s.FileName(value); return c; }
            case 21: { int c = OwnPropertyObjects.Name(t, s.Blocked, s.Normalise, out string? hat); if (hat is not null) s.HatName(hat); return c; }
            case 22: return OwnPropertyObjects.Power(t, 0, s.SetPower);
            case 23: return OwnPropertyObjects.Packed(t, s.Apply);
            case 24: { int c = OwnPropertyObjects.Carried(t, s.Blocked, s.CarriedNumber, out int number, out bool drop); if (drop) s.Carried(number); return c; }
            case 26: return OwnPropertyRest.Percent(t, s.SetPercent26);
            case 32: return OwnPropertyRest.Percent(t, s.SetPercent32);
            case 34: case 52: return OwnPropertyRest.Length(t);
            case 36: return OwnPropertyRest.Fixed(t, 3, s.Apply);
            case 42: return OwnPropertyRest.Fixed(t, 4, s.Apply);
            case 43: { int c = OwnPropertyRest.Cell(t, out int v); s.SetCell30(v); s.LevelChanged = true; return c; }
            case 44: { int c = OwnPropertyRest.Cell(t, out int v); s.SetCell34(v); s.LevelChanged = true; return c; }
            default: return OwnPropertyMore.Generic(t, s.Apply);
        }
    }

    private static string Slice(string text, int from, int count) => from >= text.Length ? "" : text.Substring(from, Math.Max(0, Math.Min(count, text.Length - from)));
}

/// <summary>A link record of the level scanned by the edge step (name +4, rectangle +8 to +0x14, target texts +0x18 and +0x1C).</summary>
public sealed record EdgeLinkRecord(string Name, int X, int Y, int Width, int Height, string XText, string YText);

/// <summary>State and callbacks of the level edge step 0x5326F4.</summary>
public sealed class LevelEdgeSteps
{
    public bool HasLevel = true, AwaitingLevel, MapMode, MapNeighbours, Editor, SeesMapCell;
    public int Frozen, Mode, Direction;
    public bool ModeTwoReady;
    public double X, Y;
    public string[] NeighbourName = new string[9];
    public bool[] NeighbourLoaded = new bool[9];
    public bool[] SideBlocked = new bool[3];
    public bool[] MiddleBlocked = new bool[3];
    public string Left = "", Right = "", Up = "", Down = "";
    public bool LeftBlocked, RightBlocked, UpBlocked, DownBlocked;
    public IReadOnlyList<EdgeLinkRecord> Links = Array.Empty<EdgeLinkRecord>();
    public Func<string, double> Evaluate = _ => 0;
    public Func<bool> EvaluationFailed = () => false;
    public Action<string, double, double> Warp = (_, _, _) => { };
}

/// <summary>The level edge step 0x5326F4: finds which level the player has walked into and warps there.</summary>
public static class LevelEdge
{
    private static readonly (double X, double Y)[] Ahead = { (1.5, 1.0), (0.5, 2.0), (1.5, 3.0), (2.5, 2.0) };

    public static void Run(LevelEdgeSteps s)
    {
        if (!s.HasLevel || s.AwaitingLevel || s.Frozen != 0) return;
        if (s.Mode == 2 && !s.ModeTwoReady) return;
        double x = s.X, y = s.Y;
        if (s.MapNeighbours)
        {
            (int column, int row) = EdgeCell.Choose(s.X, s.Y, (c, r) => s.NeighbourLoaded[c * 3 + r], r => s.SideBlocked[r], c => s.MiddleBlocked[c]);
            if (!(column == 1 && row == 1) && s.NeighbourLoaded[column * 3 + row])
            {
                s.Warp(s.NeighbourName[column * 3 + row], x - (column - 1) * 64, y - (row - 1) * 64);
                return;
            }
        }
        int d = s.Direction & 3;
        double px = s.X + Ahead[d].X, py = s.Y + Ahead[d].Y;
        foreach (EdgeLinkRecord link in s.Links)
        {
            EdgeLinkArea area = new(link.X, link.Y, link.Width, link.Height);
            if (link.X == 0 && link.Width == 1 && link.Name == s.Left)
            {
                if (s.MapNeighbours) continue;
                if (!((px <= 0.0 && d == 1) || s.X < -2.5) && (s.LeftBlocked || !area.Contains(px, py))) continue;
                s.Warp(s.Left, s.X + 64.0, y);
                return;
            }
            if (link.X == 63 && link.Width == 1 && link.Name == s.Right)
            {
                if (s.MapNeighbours) continue;
                if (!((px >= 64.0 && d == 3) || s.X > 63.5) && (s.RightBlocked || !area.Contains(px, py))) continue;
                s.Warp(s.Right, s.X - 64.0, y);
                return;
            }
            if (link.Y == 0 && link.Height == 1 && link.Name == s.Up)
            {
                if (s.MapNeighbours) continue;
                if (!((py <= 0.0 && d == 0) || s.Y < -3.0) && (s.UpBlocked || !area.Contains(px, py))) continue;
                s.Warp(s.Up, x, s.Y + 64.0);
                return;
            }
            if (link.Y == 63 && link.Height == 1 && link.Name == s.Down)
            {
                if (s.MapNeighbours) continue;
                if (!((py >= 64.0 && d == 2) || s.Y > 63.0) && (s.DownBlocked || !area.Contains(px, py))) continue;
                s.Warp(s.Down, x, s.Y - 64.0);
                return;
            }
            if (py <= 1.0 && d != 0) continue;
            if (px <= 1.0 && d != 1) continue;
            if (py >= 63.0 && d != 2) continue;
            if (px >= 63.0 && d != 3) continue;
            if (!area.Contains(px, py)) continue;
            double tx = s.Evaluate(link.XText);
            if (s.EvaluationFailed()) tx = s.X;
            double ty = s.Evaluate(link.YText);
            if (s.EvaluationFailed()) ty = s.Y;
            s.Warp(link.Name, tx, ty);
            return;
        }
    }
}

/// <summary>What the warp tail of the level edge step (0x532DB3 onward) asks of the game.</summary>
public sealed class EdgeTailSteps
{
    public bool Editor, MapObject;
    public int Mode;
    public Action<string, double, double> EditorWarp = (_, _, _) => { };
    public Func<string, bool> FileKnown = _ => true;
    public Func<string, bool> MapKnows = _ => true;
    public Action<string> LoadLevel = _ => { };
    public Func<double, double, double> Remainder = ShownImage.Wrap;
    public Action<double> SetX = _ => { }, SetY = _ => { };
    public Action FlagSet = () => { }, ModeTwoRefresh = () => { };
    public Action<string, double, double> LevelWarp = (_, _, _) => { };
}

/// <summary>The warp tail of 0x5326F4.</summary>
public static class EdgeTail
{
    public static void Run(string name, double x, double y, EdgeTailSteps s)
    {
        if (name.Length <= 0) return;
        if (s.Editor) { s.EditorWarp(name, x, y); return; }
        if (s.Mode != 0 && !s.FileKnown(name)) return;
        if (s.Mode == 2 && s.MapObject && !s.MapKnows(name))
        {
            s.LoadLevel(name);
            s.SetX(s.Remainder(x, 64.0));
            s.SetY(s.Remainder(y, 64.0));
            s.FlagSet();
            return;
        }
        s.LevelWarp(name, x, y);
        if (s.Mode == 2) s.ModeTwoRefresh();
    }
}

/// <summary>The stages of the per-step player routine 0x53C960; each field is the stage function or state it reads (addresses are in the handoff notes).</summary>
public sealed class PlayerRoundSteps
{
    public double Health;
    public int Mode, Features, Counter, Timer25C, TextTimer, EmoticonTimer, FreezeTime, Timer358, Timer268, Timer354, Timer1DC, HeldKind, Direction, LevelFlag54;
    public bool HasLevel = true, Blocked, EditMode, EditorFlag, AwaitingLevel, KeyMoved, DefaultMovement, GlowFlag, ShadowFlag, HasText, HasEditor, HasHeld, OverlayStays, HasOverlay, Ghost, MapKeyReady, SecondSwitch;
    public bool[] Cells = new bool[9];
    public Action<int> SetMode = _ => { }, SetState = _ => { }, SetFreeze = _ => { }, Resync = _ => { };
    public Action NoticeEditor = () => { }, ClearText = () => { }, MoveOverlay = () => { }, FreeOverlay = () => { }, Virtual = () => { }, KeyStep = () => { }, KeyMove = () => { }, StateStep = () => { }, Poll = () => { }, Settle = () => { }, ObjectsStep = () => { };
    public Action Ladder = () => { }, PutBack = () => { }, Standing = () => { }, EdgeScan = () => { }, Hold = () => { }, Blast = () => { }, Finish = () => { }, Shadow = () => { }, FlaggedShadow = () => { }, Sprite = () => { }, Items = () => { }, ClearMapPage = () => { };
    public Action<double> Pulse = _ => { };
    public Action<string> Animate = _ => { };
    public Action<bool, bool> Scripts = (_, _) => { };
    public Action<bool> Layer = _ => { };
    public Action<int, int> TouchCell = (_, _) => { };
    public Action CellsDone = () => { };
    public Func<int> ThingCount = () => 0;
    public Action<int> ThingStep = _ => { };
    public Action SlotCountdown = () => { };
}

/// <summary>The per-step player routine 0x53C960: its stages in the order and under the conditions of the listing.</summary>
public static class PlayerRound
{
    public static void Run(PlayerRoundSteps s)
    {
        if (!(s.Health > 0.0)) s.SetMode(2);
        bool paused = !s.Blocked && ((s.Mode == 1 && (s.Features & 2) > 0 && (!s.HasLevel || s.LevelFlag54 == 0)) || s.Mode >= 2);
        int first = s.Direction;
        s.KeyMoved = false;
        s.Resync(0);
        if (s.HasHeld) s.Blast();
        if (!s.EditMode)
        {
            s.Counter++;
            if (s.Timer25C >= 0) s.Timer25C--;
            if (s.TextTimer >= 0 && s.TextTimer <= 0x3C) s.TextTimer--;
            if (s.TextTimer <= 0) { if (s.HasText && s.HasEditor) s.NoticeEditor(); s.ClearText(); }
            if (s.EmoticonTimer > 0)
            {
                bool count = true;
                if (s.HasOverlay) { if (s.OverlayStays) count = false; s.MoveOverlay(); }
                if (count) s.EmoticonTimer--;
            }
            if (s.EmoticonTimer <= 0) s.FreeOverlay();
            if (s.Mode == 3 || s.AwaitingLevel) return;
            if (!paused)
            {
                if (s.FreezeTime >= 0) s.SetFreeze(s.FreezeTime - 1);
                if (s.Timer358 >= 0) s.Timer358--;
                s.SlotCountdown();
            }
            s.Virtual();
            if (s.Mode == 2)
            {
                if (s.Blocked) s.KeyStep();
                else
                {
                    if (s.Timer1DC < 0x1E) s.Timer1DC++;
                    if (s.Timer1DC >= 0x1E) s.KeyStep();
                    if (s.KeyMoved) s.KeyMove();
                }
                s.Sprite();
            }
            else
            {
                s.KeyStep();
                if (s.KeyMoved) s.KeyMove();
                if (!s.HasLevel) return;
                if (!paused) s.StateStep();
                if (s.Timer268 > 0) s.Timer268--;
                if (s.Timer268 <= 0) s.GlowFlag = false;
                s.Poll();
                if ((!paused || s.EditorFlag) && s.Counter % 2 == 0) s.ObjectsStep();
                s.Settle();
                if (!s.Blocked)
                {
                    if (s.HeldKind == 0x14) { if (++s.Timer354 > 0x64) { s.Timer354 = 0; s.Pulse(0.5); } }
                    else s.Timer354 = 0;
                    if (!paused) s.Hold();
                }
            }
            for (int i = 0, n = s.ThingCount(); i < n; i++) s.ThingStep(i);
        }
        s.Resync(2);
        if (s.Mode == 2) s.Scripts(false, false);
        else s.Scripts(!paused || s.EditorFlag, !paused);
        s.Resync(3);
        if (!s.EditMode)
        {
            if (s.Blocked) { if (s.HasLevel) s.EdgeScan(); }
            else if (!s.DefaultMovement)
            {
                if (s.KeyMoved || s.Direction != first)
                {
                    s.SetState(0);
                    if (s.Direction == 0) { s.Ladder(); s.PutBack(); }
                    s.Standing();
                }
                s.EdgeScan();
            }
            if (s.Ghost) s.Animate("ghostani");
            s.Sprite();
            s.Layer(true);
            if (s.SecondSwitch) s.Layer(false);
            s.Shadow();
            if (s.ShadowFlag) s.FlaggedShadow();
            s.Items();
            if (s.Counter % 3 == 0)
            {
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (s.Cells[i * 3 + j]) s.TouchCell(i, j);
                s.CellsDone();
            }
            if (s.Mode == 0 && s.MapKeyReady && (!s.HasLevel || s.LevelFlag54 == 0) && !s.Blocked && (s.Features & 2) > 0) { s.SetMode(1); s.ClearMapPage(); }
        }
        s.Resync(4);
        s.Finish();
    }
}

/// <summary>Handlers 2, 8 and 9 of the player property setter 0x566C6C.</summary>
public static class PlayerPropertySetter
{
    /// <summary>Id 2 (0x566E58): the byte over 2.0 is the new health; when it differs and neither blocking check holds, a lower health with a current player shows the hurt effect (0x53EB90, 0x522A50 at x+1.5 and y+2.0 of the player (0x56867C and 0x568678, read with the oracle)), a positive health starts the hurt timer +0x14C at sixty; the health is then set (0x564828). Consumed one.</summary>
    public static int Health(string text, double current, bool blocked, bool hasCurrentPlayer, Action hurtEffect, Action startHurtTimer, Action<double> set)
    {
        double value = (text[1] - 0x20) / 2.0;
        if (current == value) return 1;
        if (!blocked)
        {
            if (current > value && hasCurrentPlayer) hurtEffect();
            if (value > 0.0) startHurtTimer();
        }
        set(value);
        return 1;
    }

    /// <summary>Id 8 (0x566F20): the sword picture, laid out as the thing parser's weapon picture (kinds from ten subtract 30) and then the sword power through 0x5647C8.</summary>
    public static int Sword(string text, WeaponPictureSteps steps, Action<int> setPower)
    {
        int consumed = WeaponPictureProperty.Read(text, steps);
        setPower(steps.Kind);
        return consumed;
    }

    /// <summary>Id 9 (0x567034): the shield picture (kinds from ten subtract ten), as the thing parser's shield picture, and the shield power through the matching setter.</summary>
    public static int Shield(string text, WeaponPictureSteps steps, Action<int> setPower)
    {
        int consumed = WeaponPictureProperty.ReadShield(text, steps);
        setPower(steps.Kind);
        return consumed;
    }
}

/// <summary>Handlers 11, 12 and 13 of the player property setter 0x566C6C.</summary>
public static class PlayerPropertyLook
{
    /// <summary>Id 11 (0x5671E2): the head picture, laid out as the thing parser's head property; the picture is applied and the editor object told when it exists.</summary>
    public static int Head(string text, NamedObjectSteps steps) => NamedObjectProperties.ReadHead(text, steps);

    /// <summary>Id 12 (0x5672F6): the chat text after a length byte; a non-empty text replaces the text at +0x88 and starts the display (+0x130 = 0x3D, duration +0x134 = 0x3C); an empty one clears the text when the duration is used up, else keeps showing it for that duration.</summary>
    public static int Chat(string text, ref string current, ref int timer, ref int duration)
    {
        int length = Math.Max(0, text[1] - 0x20);
        string value = text.Length > 2 ? text.Substring(2, Math.Min(length, text.Length - 2)) : "";
        if (value.Length > 0) { current = value; timer = 0x3D; duration = 0x3C; }
        else if (duration <= 0) current = "";
        else timer = duration;
        return length + 1;
    }

    /// <summary>Id 13 (0x56737E): five bytes, or eight when 0x516CD0 holds, each minus 0x20 into +0xA8; a text too short for them leaves the loop (false).</summary>
    public static bool Colours(string text, bool wide, int[] values, out int consumed)
    {
        int count = wide ? 8 : 5;
        consumed = count;
        if (text.Length < count + 1) return false;
        for (int i = 0; i < count; i++) values[i] = text[i + 1] - 0x20;
        return true;
    }
}

/// <summary>Handlers 15, 16, 18 and 45 of the player property setter 0x566C6C.</summary>
public static class PlayerPropertyPlace
{
    /// <summary>Ids 15 and 16 (0x5673DE and 0x5674AE): the byte over 2.0 plus the owner thing's x (+4) or y (+0xC) when there is an owner; a changed value is set (0x564BFC or 0x564CF4) with the nearby flags cleared (+0x1C2, the two layer calls, +0x154 incremented modulo two, +0x180 set) and, for an owner of kind one known to the current player, 0x565DF4 runs. Returns the new coordinate and whether it changed.</summary>
    public static (double Value, bool Changed) Coordinate(string text, double? ownerCoordinate, double current)
    {
        double value = (text[1] - 0x20) / 2.0 + (ownerCoordinate ?? 0.0);
        return (value, value != current);
    }

    /// <summary>Id 18 (0x5676AA): the flag bits 1, 2, 4, 8 and 0x20 go to +0x1C0, +0x1C1, +0x15A, +0x1C2 and +0x1C3 (the whole value to +0x1BC).</summary>
    public static int Flags(string text, out int bits, out bool a, out bool b, out bool c, out bool d, out bool e)
    {
        bits = text[1] - 0x20;
        (a, b, c, d, e) = ((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0, (bits & 0x20) != 0);
        return 1;
    }

    /// <summary>Id 45 (0x56757E): the byte minus 0x20 minus 0x32 as a double; within the range of the thing parser's angle property it is set at +0x14 and +0x28 becomes one, else +0x28 becomes zero.</summary>
    public static int Angle(string text, out bool set, out double value) => ValueProperties.ReadAngle(text, out set, out value);
}

/// <summary>Handlers 17, 20, 21 and 23 of the player property setter 0x566C6C.</summary>
public static class PlayerPropertyShape
{
    /// <summary>Id 17 (0x5675CF): the byte minus 0x20 is a direction (low two bits, set through 0x564974, a negative current direction reset to zero) and an animation number (the value shifted right by two); animation 32 raises the flag +0x1E0 (and for the current player fires 0x53442C with the stored throw numbers), any other clears it and searches the table of 39 numbers at 0x592C48 for it, putting its index in +0x44 when the owner kind is one and the index is below the owner's list length. Returns the direction and the animation number.</summary>
    public static (int Direction, int Animation) DirectionAndAnimation(string text)
    {
        int value = text[1] - 0x20;
        return (value & 3, (value < 0 ? value + 3 : value) >> 2);
    }

    /// <summary>Index of an animation number in the table of 39, or minus one.</summary>
    public static int IndexOf(IReadOnlyList<int> table, int animation)
    {
        for (int i = 0; i < table.Count && i < 0x27; i++) if (table[i] == animation) return i;
        return -1;
    }

    /// <summary>Id 20 (0x567900): a length byte and a file name for +0x120 (through 0x56B0D4), then 0x5668F4 places the player; consumed length plus one.</summary>
    public static int FileName(string text, Func<string, string> fileName, out string value)
    {
        int length = Math.Max(0, text[1] - 0x20);
        value = fileName(text.Length > 2 ? text.Substring(2, Math.Min(length, text.Length - 2)) : "");
        return length + 1;
    }

    /// <summary>Id 23 (0x567A62): a byte above zero starts a five character record handed on (consumed five), else only the id is consumed.</summary>
    public static int Record(string text) => text[1] - 0x20 > 0 ? 5 : 1;
}

/// <summary>Handlers 30 to 33 of the player property setter 0x566C6C.</summary>
public static class PlayerPropertyNumbers
{
    /// <summary>Id 30 (0x567C57): five characters make a 32 bit number (shifts 28, 21, 14, 7 and 0) for 0x5649EC; a text shorter than six leaves the loop (false); consumed five.</summary>
    public static bool Wide(string text, out int value)
    {
        value = 0;
        if (text.Length < 6) return false;
        value = (text[1] - 0x20 << 28) + (text[2] - 0x20 << 21) + (text[3] - 0x20 << 14) + (text[4] - 0x20 << 7) + (text[5] - 0x20);
        return true;
    }

    /// <summary>Id 31 (0x567CC0): three characters (shifts 14, 7 and 0) into +0x124; a text shorter than four leaves the loop (false); consumed three.</summary>
    public static bool Triple(string text, out int value)
    {
        value = 0;
        if (text.Length < 4) return false;
        value = (text[1] - 0x20 << 14) + (text[2] - 0x20 << 7) + (text[3] - 0x20);
        return true;
    }

    /// <summary>Id 32 (0x567D09): the byte minus 0x20 is set through 0x564778 and read back (0x5647A0) capped at 100 and not below zero.</summary>
    public static int Percent(string text) => Math.Clamp(text[1] - 0x20, 0, 100);

    /// <summary>Id 33 (0x567D50): bit two goes to +0x12C and bit eight to +0x1AC; consumed one.</summary>
    public static (bool Two, bool Eight) Switches(string text)
    {
        int bits = text[1] - 0x20;
        return ((bits & 2) != 0, (bits & 8) != 0);
    }
}

/// <summary>Handlers 35 to 41, 46 to 49 and 54 to 74 of the player property setter 0x566C6C.</summary>
public static class PlayerPropertyTexts
{
    /// <summary>Id 35 (0x567E65): a length byte and a name (".gif" appended when 0x56B204 returns it unchanged) handed to 0x5725B8 with the flag from 0x56F940; consumed length plus one.</summary>
    public static int Named(string text, Func<string, string> normalise, out string name)
    {
        int length = Math.Max(0, text[1] - 0x20);
        name = text.Length > 2 ? text.Substring(2, Math.Min(length, text.Length - 2)) : "";
        if (name.Length > 0 && normalise(name) == name) name += ".gif";
        return length + 1;
    }

    /// <summary>Id 36 (0x567EDE): four characters; x is the first shifted by five plus the second (low seven bits) over four, y is the second's low two bits shifted by seven plus the third's low seven bits (+0x1C4 and +0x1C8); a y below 350 with a changed x starts the sixty step timer +0x150; a text shorter than four leaves the loop (null); consumed three.</summary>
    public static (int X, int Y)? Position(string text)
    {
        if (text.Length < 4) return null;
        int x = (text[1] - 0x20 << 5) + (((text[2] - 0x20) & 0x7F) >> 2);
        int y = (((text[2] - 0x20) & 3) << 7) + ((text[3] - 0x20) & 0x7F);
        return (x, y);
    }

    /// <summary>The slot an indexed text goes to (0x56F4E0): ids 37 to 41 give one to five, 46 to 49 six to nine and 54 to 74 ten to thirty.</summary>
    public static int Slot(int id) => id <= 41 ? id - 0x25 + 1 : id <= 49 ? id - 0x2E + 6 : id - 0x36 + 10;

    /// <summary>The text of an indexed property: a length byte and that many characters; consumed length plus one.</summary>
    public static int Indexed(string text, out string value)
    {
        int length = Math.Max(0, text[1] - 0x20);
        value = text.Length > 2 ? text.Substring(2, Math.Min(length, text.Length - 2)) : "";
        return length + 1;
    }
}

/// <summary>What the carrier property (id 42) of the player property setter 0x566C6C asks of the game.</summary>
public sealed class CarrierSteps
{
    public bool HasCarrier;
    public Func<int, bool> AttachPlayer = _ => false;
    public Func<int, bool> AttachOther = _ => false;
    public Action Release = () => { };
    public Action<int> Remember = _ => { };
}

/// <summary>Id 42 of the player property setter (0x568046): who carries this player.</summary>
public static class PlayerCarrier
{
    /// <summary>A flag byte and three characters (shifts 14, 7, 0) make a number; a number of zero or less releases the player (0x566844); with the flag byte zero the number is looked up among the players (list 0x5928BC, id at +0x11C) and then the other things (list 0x5927C0, its list +0x28) and attached through 0x5666A8; a number with no carrier found is kept at +0x188. A text shorter than five leaves the loop (false); consumed four.</summary>
    public static bool Run(string text, CarrierSteps s)
    {
        if (text.Length < 5) return false;
        int flag = text[1] - 0x20;
        int number = (text[2] - 0x20 << 14) + (text[3] - 0x20 << 7) + (text[4] - 0x20);
        if (number <= 0) { s.Release(); return true; }
        if (flag != 0) return true;
        if (!s.AttachPlayer(number)) s.AttachOther(number);
        if (!s.HasCarrier) s.Remember(number);
        return true;
    }
}

/// <summary>Handlers 43, 52, 53, 75 and 76 of the player property setter 0x566C6C.</summary>
public static class PlayerPropertyTail
{
    /// <summary>Id 43 (0x568169): the byte minus 0x20 goes to +0x30 (the cell column; id 44 at 0x5681EF does the same for +0x34 as the thing parser does); consumed one.</summary>
    public static int Cell(string text, out int value)
    {
        value = text[1] - 0x20;
        return 1;
    }

    /// <summary>Ids 52 and 75 (0x5684EB and 0x568557): a length byte and a text for +0x138 or +0x13C; consumed length plus one.</summary>
    public static int Text(string text, out string value)
    {
        int length = Math.Max(0, text[1] - 0x20);
        value = text.Length > 2 ? text.Substring(2, Math.Min(length, text.Length - 2)) : "";
        return length + 1;
    }

    /// <summary>Id 53 (0x568523): the byte minus 0x20 goes to +0x144 (and the editor form is told); consumed one.</summary>
    public static int Flag(string text, out int value)
    {
        value = text[1] - 0x20;
        return 1;
    }

    /// <summary>Id 76 (0x56858C): three characters (shifts 14, 7, 0) into +0x140; a text shorter than four leaves the loop (false); consumed three.</summary>
    public static bool Number(string text, out int value)
    {
        value = 0;
        if (text.Length < 4) return false;
        value = (text[1] - 0x20 << 14) + (text[2] - 0x20 << 7) + (text[3] - 0x20);
        return true;
    }
}

/// <summary>What the carried player property (id 24) of the player property setter 0x566C6C asks of the game.</summary>
public sealed class CarryingSteps
{
    public bool Blocked;
    public int? HeldId;
    public Action ForgetHeld = () => { };
    public Func<int, bool> HoldPlayer = _ => false;
}

/// <summary>Id 24 of the player property setter (0x567A7E): which player this player carries.</summary>
public static class PlayerCarrying
{
    /// <summary>A text shorter than four leaves the loop (false); otherwise three characters (shifts 14, 7, 0) are the carried player's number; unless blocked (0x516D5C or 0x516CD0) a different carried player is forgotten, and a positive number is searched in the player list (0x5928BC, id +0x11C) and held (the held player is removed from every level thing list in 0x59270C, a previous carrier of it let go through 0x564948 and 0x56FC58 and the other players carrying it released through 0x56FCA8). Consumed three.</summary>
    public static bool Run(string text, CarryingSteps s)
    {
        if (text.Length < 4) return false;
        if (s.Blocked) return true;
        int number = (text[1] - 0x20 << 14) + (text[2] - 0x20 << 7) + (text[3] - 0x20);
        if (s.HeldId is { } held && held != number) s.ForgetHeld();
        if (number > 0) s.HoldPlayer(number);
        return true;
    }
}

/// <summary>What the kind property (id 19) of the player property setter asks of the game.</summary>
public sealed class KindSteps
{
    public bool Blocked, IsCurrentPlayer;
    public Action<int> Set = _ => { };
    public Func<int> Get = () => 0;
    public Action DefaultAnimation = () => { };
    public Action<int> Carry = _ => { };
}

/// <summary>Id 19 of the player property setter (0x5677D9): the player kind.</summary>
public static class PlayerKind
{
    /// <summary>The kinds the table at 0x592D3C holds (eleven numbers, read from the exe).</summary>
    public static readonly int[] Known = { 261, 267, 265, 263, 239, 65, 66, 321, 347, 348, -1 };

    /// <summary>Unless blocked the byte minus 0x20 is set (0x564948) and read back (0x56491C): a non-negative kind is mapped (0 to 0x41, 200 to 0x42, 201 to 0xEF, else kind plus 0x104) and set again, and a kind not in the table of eleven is replaced by its first entry; a negative one gives the current player the default animation (0x56FC58) and clears the carry (0x52854C(0)). Consumed one.</summary>
    public static int Run(string text, KindSteps s)
    {
        if (s.Blocked) return 1;
        s.Set(text[1] - 0x20);
        int kind = s.Get();
        if (kind < 0)
        {
            if (s.IsCurrentPlayer) { s.DefaultAnimation(); s.Carry(0); }
            return 1;
        }
        s.Set(kind == 0 ? 0x41 : kind == 0xC8 ? 0x42 : kind == 0xC9 ? 0xEF : kind + 0x105 - 1);
        int now = s.Get();
        if (!Array.Exists(Known, known => known == now)) s.Set(Known[0]);
        return 1;
    }
}

/// <summary>Ids 43 and 44 of the player property setter (0x568169 and 0x5681EF): the cell on the world map.</summary>
public static class PlayerCell
{
    /// <summary>Sets the column (id 43) or row (id 44) from the byte minus 0x20 and, when the map object exists and both values are not negative, clamps the column to zero to width minus one and the row to zero to height minus one (map +0x84 and +0x88) before the player is placed (0x5668F4). Returns whether the player is to be placed.</summary>
    public static bool Set(bool column, int value, ref int cellColumn, ref int cellRow, int? mapWidth, int? mapHeight)
    {
        if (column) cellColumn = value; else cellRow = value;
        if (mapWidth is null || mapHeight is null || cellColumn < 0 || cellRow < 0) return false;
        cellColumn = Math.Min(Math.Max(cellColumn, 0), mapWidth.Value - 1);
        cellRow = Math.Min(Math.Max(cellRow, 0), mapHeight.Value - 1);
        return true;
    }
}

/// <summary>Id 34 of the player property setter (0x567D78): the account class of a player by name.</summary>
public static class PlayerNameClass
{
    /// <summary>A length byte and a name for +0x128 (consumed length plus one); the lowercased name is looked up in three lists: found in the first (0x59A4A8) sets +0x15B off and +0x15D on, else in the second (0x59A4A4) sets +0x15B on and clears the object +0x170 and text +0x174, else both off; found in the third (0x59A4AC) raises the flag set through 0x5668B4.</summary>
    public static int Run(string text, Func<string, bool> inFirst, Func<string, bool> inSecond, Func<string, bool> inThird, out string name, out (bool B15B, bool B15D, bool ClearSecond, bool Third) result)
    {
        int length = Math.Max(0, text[1] - 0x20);
        name = text.Length > 2 ? text.Substring(2, Math.Min(length, text.Length - 2)) : "";
        result = (false, false, false, false);
        if (name.Length > 0)
        {
            string lower = name.ToLowerInvariant();
            if (inFirst(lower)) result = (false, true, false, false);
            else if (inSecond(lower)) result = (true, false, true, false);
            result.Third = inThird(lower);
        }
        return length + 1;
    }
}

/// <summary>What the join property (id 50) of the player property setter asks of the game.</summary>
public sealed class JoinSteps
{
    public bool HasCurrent, EditorObject, CurrentHasMap, LevelIsCurrentLevel, LevelHasPlayer, ListedInMap, HasCarried;
    public Action ClearText = () => { }, PlaceFromMap = () => { }, PlaceFromLevel = () => { }, AddToMapList = () => { }, TellCurrent = () => { }, Announce = () => { }, RemoveFromMapList = () => { }, Leave = () => { }, ReleaseCarried = () => { };
    public bool GlobalLevelExists;
}

/// <summary>Id 50 of the player property setter (0x568281): another player appears in or leaves the current level.</summary>
public static class PlayerJoin
{
    /// <summary>Does nothing without a current player or the editor object, or when neither the map object nor the global level matches the current level; a byte above zero clears the text (+0x88) and, with the map object, names the player from the map (0x57DCB0, 0x56B0D4 into +0x120), places it (0x5668F4), adds it to the map list when missing, tells the current player (0x541730) and runs the virtual +0x24; without the map object a player the level does not list (+0x3C) is named from the level and placed; a byte of zero or less removes the player from the map list (virtual +0x2C) and releases what it carries (0x5585EC). Consumed one.</summary>
    public static int Run(string text, JoinSteps s)
    {
        if (!s.HasCurrent || !s.EditorObject) return 1;
        if (!s.CurrentHasMap && !(s.GlobalLevelExists && s.LevelIsCurrentLevel)) return 1;
        if (text[1] - 0x20 > 0)
        {
            s.ClearText();
            if (s.CurrentHasMap)
            {
                s.PlaceFromMap();
                if (!s.ListedInMap) s.AddToMapList();
                s.TellCurrent();
                s.Announce();
            }
            else if (!s.LevelHasPlayer) s.PlaceFromLevel();
            return 1;
        }
        if (s.CurrentHasMap) { s.RemoveFromMapList(); s.Leave(); }
        if (s.HasCarried) s.ReleaseCarried();
        return 1;
    }
}

/// <summary>What the leave property (id 51) of the player property setter asks of the game.</summary>
public sealed class LeaveSteps
{
    public bool Blocked, HasHeld, InCurrentLevelList, HasLevel, HasMap, HasForm, CurrentHasLevel;
    public Action DropHeld = () => { }, ReleaseHeld = () => { }, RemoveFromLevel = () => { }, RemoveFromMap = () => { }, RemoveFromCurrentList = () => { }, Notify = () => { }, RemoveFromPlayers = () => { }, TellForm = () => { }, MarkChanged = () => { }, LowerHeld = () => { };
}

/// <summary>Id 51 of the player property setter (0x5683EB): a player leaves.</summary>
public static class PlayerLeave
{
    /// <summary>Unless blocked, a carried thing is put down (its y raised by 1.5, 0x55FB88) and either handed to the current player when the current player's level lists the leaver (0x541D3C) or released (0x5585EC); then the leaver is taken out of its level list, the map list, the current player's list (virtual +0x2C told), the global players (0x592BA4) and the form (0x4D05FC), and the changed flag +0x118 is set. Consumed one.</summary>
    public static int Run(LeaveSteps s)
    {
        if (!s.Blocked && s.HasHeld)
        {
            s.LowerHeld();
            if (s.CurrentHasLevel && s.InCurrentLevelList) s.DropHeld(); else s.ReleaseHeld();
        }
        if (s.HasLevel) s.RemoveFromLevel();
        if (s.HasMap) s.RemoveFromMap();
        s.RemoveFromCurrentList();
        s.Notify();
        s.RemoveFromPlayers();
        if (s.HasForm) s.TellForm();
        s.MarkChanged();
        return 1;
    }
}

/// <summary>The state and callbacks the player property setter 0x566C6C works on; each id's helper takes its own part.</summary>
public sealed class PlayerPropertySteps
{
    public double Health;
    public bool Blocked, HasCurrentPlayer, Wide;
    public Action HurtEffect = () => { }, StartHurtTimer = () => { };
    public Action<double> SetHealth = _ => { };
    public WeaponPictureSteps Sword = new(), Shield = new();
    public Action<int> SetSwordPower = _ => { }, SetShieldPower = _ => { };
    public Action<string, string> Pair = (_, _) => { };
    public NamedObjectSteps Head = new(), Hat = new();
    public string Chat = "";
    public int ChatTimer, ChatDuration;
    public int[] Colours = new int[8];
    public double? OwnerX, OwnerY;
    public double X, Y;
    public Action<double> SetX = _ => { }, SetY = _ => { };
    public Action<int, int> DirectionAnimation = (_, _) => { };
    public Action<bool, bool, bool, bool, bool> Flags = (_, _, _, _, _) => { };
    public KindSteps Kind = new();
    public Action<string> FileName = _ => { }, Name = _ => { };
    public Func<string, string> Normalise = s => s;
    public Action<string> Record = _ => { };
    public CarryingSteps Carrying = new();
    public CarrierSteps Carrier = new();
    public Action<int> WideNumber = _ => { }, TripleNumber = _ => { }, Percent = _ => { };
    public Action<bool, bool> Switches = (_, _) => { };
    public Func<string, bool> InFirst = _ => false, InSecond = _ => false, InThird = _ => false;
    public Action<string, bool, bool, bool, bool> NameClass = (_, _, _, _, _) => { };
    public Action<string> NamedPicture = _ => { };
    public Action<int, int> Position = (_, _) => { };
    public Action<int, string> IndexedText = (_, _) => { };
    public Action<double, bool> Angle = (_, _) => { };
    public JoinSteps Join = new();
    public LeaveSteps Leave = new();
    public Action<string, int> Text = (_, _) => { };
    public Action<int> Flag = _ => { }, CellColumn = _ => { }, CellRow = _ => { }, LongNumber = _ => { };
    public Action End = () => { };
}

/// <summary>The player property setter 0x566C6C: walks the text and routes each property id to its handler.</summary>
public static class PlayerPropertyParser
{
    public static void Run(string text, PlayerPropertySteps s)
    {
        while (text.Length > 0)
        {
            int id = text[0] - 0x20;
            if ((text.Length < 2 && id != 0x33) || id > 0x4C) break;
            int? consumed = Handle(id, text, s);
            if (consumed is null) break;
            text = consumed.Value + 1 >= text.Length ? "" : text.Substring(consumed.Value + 1);
        }
        s.End();
    }

    private static int? Handle(int id, string t, PlayerPropertySteps s)
    {
        switch (id)
        {
            case 0: { int n = Math.Max(0, t[1] - 0x20) + 1; s.Name(t.Length > 2 ? t.Substring(2, Math.Min(n - 1, t.Length - 2)) : ""); return n; }
            case 2: return PlayerPropertySetter.Health(t, s.Health, s.Blocked, s.HasCurrentPlayer, s.HurtEffect, s.StartHurtTimer, s.SetHealth);
            case 8: return PlayerPropertySetter.Sword(t, s.Sword, s.SetSwordPower);
            case 9: return PlayerPropertySetter.Shield(t, s.Shield, s.SetShieldPower);
            case 10: return PairProperty.Read(t, s.Pair);
            case 11: return PlayerPropertyLook.Head(t, s.Head);
            case 12: return PlayerPropertyLook.Chat(t, ref s.Chat, ref s.ChatTimer, ref s.ChatDuration);
            case 13: return PlayerPropertyLook.Colours(t, s.Wide, s.Colours, out int c13) ? c13 : null;
            case 15: { (double v, bool changed) = PlayerPropertyPlace.Coordinate(t, s.OwnerX, s.X); if (changed) s.SetX(v); return 1; }
            case 16: { (double v, bool changed) = PlayerPropertyPlace.Coordinate(t, s.OwnerY, s.Y); if (changed) s.SetY(v); return 1; }
            case 17: { (int d, int a) = PlayerPropertyShape.DirectionAndAnimation(t); s.DirectionAnimation(d, a); return 1; }
            case 18: { int c = PlayerPropertyPlace.Flags(t, out _, out bool a, out bool b, out bool d, out bool e, out bool f); s.Flags(a, b, d, e, f); return c; }
            case 19: return PlayerKind.Run(t, s.Kind);
            case 20: { int c = PlayerPropertyShape.FileName(t, f => f, out string v); s.FileName(v); return c; }
            case 21: { int c = OwnPropertyObjects.Name(t, s.Blocked, s.Normalise, out string? hat); if (hat is not null) s.NamedPicture(hat); return c; }
            case 23: { int c = PlayerPropertyShape.Record(t); if (c > 1) s.Record(t.Substring(1, Math.Min(5, t.Length - 1))); return c; }
            case 24: return PlayerCarrying.Run(t, s.Carrying) ? 3 : null;
            case 30: { if (!PlayerPropertyNumbers.Wide(t, out int v)) return null; s.WideNumber(v); return 5; }
            case 31: { if (!PlayerPropertyNumbers.Triple(t, out int v)) return null; s.TripleNumber(v); return 3; }
            case 32: s.Percent(PlayerPropertyNumbers.Percent(t)); return 1;
            case 33: { (bool a, bool b) = PlayerPropertyNumbers.Switches(t); s.Switches(a, b); return 1; }
            case 34: { int c = PlayerNameClass.Run(t, s.InFirst, s.InSecond, s.InThird, out string n, out var r); s.NameClass(n, r.B15B, r.B15D, r.ClearSecond, r.Third); return c; }
            case 35: { int c = PlayerPropertyTexts.Named(t, s.Normalise, out string n); s.NamedPicture(n); return c; }
            case 36: { if (PlayerPropertyTexts.Position(t) is not { } p) return null; s.Position(p.X, p.Y); return 3; }
            case >= 37 and <= 41: case >= 46 and <= 49: case >= 54 and <= 74: { int c = PlayerPropertyTexts.Indexed(t, out string v); s.IndexedText(PlayerPropertyTexts.Slot(id), v); return c; }
            case 42: return PlayerCarrier.Run(t, s.Carrier) ? 4 : null;
            case 43: { int c = PlayerPropertyTail.Cell(t, out int v); s.CellColumn(v); return c; }
            case 44: { int c = PlayerPropertyTail.Cell(t, out int v); s.CellRow(v); return c; }
            case 45: { int c = PlayerPropertyPlace.Angle(t, out bool set, out double v); s.Angle(v, set); return c; }
            case 50: return PlayerJoin.Run(t, s.Join);
            case 51: return PlayerLeave.Run(s.Leave);
            case 52: case 75: { int c = PlayerPropertyTail.Text(t, out string v); s.Text(v, id); return c; }
            case 53: { int c = PlayerPropertyTail.Flag(t, out int v); s.Flag(v); return c; }
            case 76: { if (!PlayerPropertyTail.Number(t, out int v)) return null; s.LongNumber(v); return 3; }
            default: return null;
        }
    }
}

/// <summary>The player's jump over a ledge: the walking count, the test for a ledge ahead and the arc.</summary>
public sealed class LedgeJump
{
    private const int First = 0x12, Wrap = 0x26, Ticks = 8, Edge = 21;
    private static readonly (double X, double Y)[] Ahead = { (1.5, 0.5), (0, 2), (1.5, 3.5), (3, 2) }, Landing = { (0, -5), (-6.5, 3), (0, 7), (6.5, 3) };
    private int _strides, _left, _direction;
    private (double X, double Y) _from;

    private static readonly double[] Sideways = { 1, 1.5, 2, 2.5, 3, 3, 3, 3 };

    /// <summary>Where the shadow under the jump is drawn while two to eight ticks are left, one tile right of the place and at the take-off height moved by the way (original 0x56959B to 0x569675).</summary>
    public (double X, double Y)? Shadow(double x) => _left is < 2 or > 8 ? null : (x + 1, _from.Y + 2.375 + _direction switch { 0 => -(9 - _left) / 8.0 * 5, 2 => 7, _ => Sideways[8 - _left] });

    /// <summary>Whether a jump is under way.</summary>
    public bool Airborne => _left > 0;

    /// <summary>The next place of the jump under way, one of eight (original 0x53DC6C).</summary>
    public (double X, double Y) Fly() => ArcMove.Place(_direction, _left--, _from.X, _from.Y);

    /// <summary>Counts one tick of walking or standing and starts a jump over a ledge tile ahead when the landing is free: on the eighteenth walking tick and every twentieth after (original 0x5360DC, 0x52F838).</summary>
    public bool Step(bool walking, int direction, double x, double y, Func<int, double, double, bool> kind, Func<double, double, bool> shut)
    {
        _strides = walking ? _strides + 1 : 0;
        if (_strides >= Wrap) _strides = First;
        if (_strides != First || direction is < 0 or > 3) return false;
        double atX = x + Ahead[direction].X, atY = y + Ahead[direction].Y;
        if (atX < 0 || atY < 0 || !kind(Edge, atX, atY) || shut(x + 1.5 + Landing[direction].X, y + 2 + Landing[direction].Y)) return false;
        (_left, _direction, _from, _strides) = (Ticks, direction, (x, y), 0);
        return true;
    }
}

/// <summary>The numbered animation names the game copies from the table at 0x592278 into 0x59A4B8 (31 names, read from the exe).</summary>
public static class NumberedAnimations
{
    public static readonly string[] Names = { "idle", "walk", "walkslow", "kick", "sword", "ridesword", "spin", "push", "grab", "pull", "lift", "carrystill", "hiddenstill", "carry", "hidden", "shoot", "ridestill", "ridefire", "rideeat", "ride", "sit", "sleep", "hurt", "ridehurt", "dead", "maps1", "maps2", "maps3", "swim", "lava", "carried" };

    /// <summary>The old sprite number playersprite reads for the animation worn and its step; zero for one outside the first 23 names (original 0x56FA84).</summary>
    public static int Sprite(string animation, int step)
    {
        int at = Array.IndexOf(Names, animation.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? animation[..^5].ToLowerInvariant() : animation.ToLowerInvariant());
        return at switch { 1 => step, 2 => step % 8 + 1, 3 => 9, 4 or 5 => step % 5 + 9, 6 => step % 5 + 14, 7 => 19, 8 => step + 20, 9 => 23, 10 or 11 => 24, 12 or 13 => step % 8 + 25, 14 => 33, 15 => 34, 16 => 35, 17 => 36, 18 => step % 2 + 35, 19 => 37, 20 => 38, 21 => 39, 22 => 40, _ => 0 };
    }
}

/// <summary>Pushing and grabbing as the move routine 0x535680 and the action key 0x5366BC set them.</summary>
public sealed class ShoveState
{
    private int blocked, pulled;
    /// <summary>The step on which the move routine runs the pull (the counter at 0x13, original 0x53591B).</summary>
    public bool Pulls => pulled == 0x13;
    public bool Grabbing { get; private set; }
    /// <summary>The step on which the move routine runs the push (the counter at 0x1C, original 0x535CE9).</summary>
    public bool Shoves => blocked == 0x1C;

    /// <summary>Whether the push animation shows: 18 or more steps against shut ground (original 0x53620A).</summary>
    public bool Pushing => blocked >= 0x12;

    /// <summary>Forgets grabbing, pulling and the steps of pushing, as reviving does (original 0x5292CE).</summary>
    public void Reset() => (Grabbing, pulled, blocked) = (false, 0, 0);

    /// <summary>The action key goes down or up: grabbing starts when the spot ahead is shut and ends with the key.</summary>
    public void Action(bool down, bool shutAhead) => (Grabbing, pulled) = (down && shutAhead, 0);

    /// <summary>One step: the animation to hold, or nothing. While grabbing, walking away from the faced side pulls; walking into shut ground without sliding for 18 steps pushes; a pause holds the pull (state 5 of 0x53D300).</summary>
    public string Step(int facing, int? walking, bool stopped, bool paused = false)
    {
        if (Grabbing)
        {
            blocked = 0;
            if (!paused) pulled = pulled > 0 ? (pulled - 1) % 0x12 + 2 : walking == (facing + 2) % 4 ? 2 : 0;
            return NumberedAnimations.Names[pulled > 0 ? 9 : 8];
        }
        blocked = walking is not null && stopped ? blocked + 1 : 0;
        if (blocked >= 0x26) blocked = 0x12;
        return blocked >= 0x12 ? NumberedAnimations.Names[7] : "";
    }
}

/// <summary>The collision core of the player move routine 0x535680: the six probe points of a direction, the sliding nudge and the step back.</summary>
public static class MoveCollision
{
    /// <summary>The step of each direction (table 0x591C34, read from the exe): up, left, down, right.</summary>
    public static readonly (double X, double Y)[] Step = { (0, -0.5), (-0.5, 0), (0, 0.5), (0.5, 0) };

    private static readonly (double X, double Y)[][] Probes =
    {
        new[] { (0.525, 1.0), (1.475, 1.0), (1.525, 1.0), (2.475, 1.0), (2.525, 1.0), (0.475, 1.0) },
        new[] { (0.5, 1.025), (0.5, 1.975), (0.5, 2.025), (0.5, 2.975), (0.5, 3.025), (0.5, 0.975) },
        new[] { (0.525, 3.0), (1.475, 3.0), (1.525, 3.0), (2.475, 3.0), (2.525, 3.0), (0.475, 3.0) },
        new[] { (2.5, 1.025), (2.5, 1.975), (2.5, 2.025), (2.5, 2.975), (2.5, 3.025), (2.5, 0.975) },
    };

    private static readonly (double X, double Y)[][] Nudge =
    {
        new[] { (0.1, 0.0), (-0.1, 0.0) },
        new[] { (0.0, 0.1), (0.0, -0.1) },
        new[] { (0.1, 0.0), (-0.1, 0.0) },
        new[] { (0.0, 0.1), (0.0, -0.1) },
    };

    /// <summary>The six probe points of a direction around a place (tables 0x591C74), the first four deciding whether the step is blocked.</summary>
    public static (double X, double Y)[] ProbePoints(int direction, double x, double y)
    {
        (double X, double Y)[] table = Probes[direction & 3], points = new (double, double)[6];
        for (int i = 0; i < 6; i++) points[i] = (x + table[i].X, y + table[i].Y);
        return points;
    }

    /// <summary>Resolves a step: the place steps by the direction's step times the speed; the first probe solid with the third, fourth and fifth open nudges it by the first sliding offset (0x591DF4), and the second probe open with the fourth solid and the sixth open by the second; a step with any of the first four probes still solid is taken back. Returns the new place and whether a nudge was applied.</summary>
    public static (double X, double Y, bool Slid, bool Blocked) Resolve(int direction, double speed, double x, double y, Func<double, double, bool> solid)
    {
        int d = direction & 3;
        double cx = x + Step[d].X * speed, cy = y + Step[d].Y * speed;
        bool[] p = new bool[6];
        for (int i = 0; i < 6; i++) { (double px, double py) = (cx + Probes[d][i].X, cy + Probes[d][i].Y); p[i] = solid(px, py); }
        bool slid = false;
        if (p[0] && !p[2] && !p[3] && !p[4]) { cx += Nudge[d][0].X; cy += Nudge[d][0].Y; slid = true; }
        else if (!p[0] && !p[1] && p[3] && !p[5]) { cx += Nudge[d][1].X; cy += Nudge[d][1].Y; slid = true; }
        bool blocked = p[0] || p[1] || p[2] || p[3];
        if (blocked) { cx -= Step[d].X * speed; cy -= Step[d].Y * speed; }
        return (cx, cy, slid, blocked);
    }
}

/// <summary>The speed part of the player move routine 0x535680 (listing 0x535722 to 0x53584B; constants read with the oracle).</summary>
public static class MoveSpeed
{
    /// <summary>The sound a moving horse makes on a tick: at a gallop "horse" each time it covers 32 tiles' worth of speed, otherwise "horse2" every eighth tick, "water" for either in water (original 0x536326, 0x536391).</summary>
    public static string? Hooves(int tick, int run, double speed, bool water)
    {
        bool gallop = run >= 45 && speed >= 1.2;
        return tick % (gallop ? (int)Math.Round(32 / speed) : 8) != 0 ? null : water ? "water.wav" : gallop ? "horse.wav" : "horse2.wav";
    }

    /// <summary>One normally; unless blocked (0x516D5C or 0x516CD0): with an object at +0xA0 (power read through 0x576D78, the power over five, one when five or more) 0.8 plus that power times 1.15, 0.6 or 0.2 when the run counter +0x35C is at least 0x2D, 0x1E or 0x0F (and nothing below that); without one, 0.2 in state fourteen, else 0.4 for the held kind twenty, else 1.2 when the shield power (slot zero, 0x564820) is three or more.</summary>
    public static double Of(bool blocked, bool hasObject, int objectPower, int runCounter, int state, bool heldKindTwenty, int shieldPower)
    {
        double speed = 1.0;
        if (blocked) return speed;
        if (hasObject)
        {
            double power = objectPower >= 5 ? 1.0 : objectPower / 5.0;
            speed = 0.8;
            if (runCounter >= 0)
            {
                if (runCounter >= 0x2D) speed += power * 1.15;
                else if (runCounter >= 0x1E) speed += power * 0.6;
                else if (runCounter >= 0x0F) speed += power * 0.2;
            }
            return speed;
        }
        if (state == 0xE) return 0.2;
        if (heldKindTwenty) return 0.4;
        return shieldPower >= 3 ? 1.2 : speed;
    }
}

/// <summary>The snapping of the player move routine 0x535680 (listing 0x535D76 to 0x536027, constants 0.5, 1.0, 1.5, 0.0625 and 0.9375 read with the oracle): a step keeps the place on the grid of the owner offset.</summary>
public static class MoveSnap
{
    /// <summary>The fractional part (0x50460C: the value minus its floor, never below zero).</summary>
    public static double Frac(double value) => Math.Max(0.0, value - Math.Floor(value));

    /// <summary>The owner offset (ox, oy): the fractional parts of the place over the owner thing's origin (+0x18C and +0x194), zero without an owner.</summary>
    public static (double X, double Y) Offset(double x, double y, (double X, double Y)? ownerOrigin) => ownerOrigin is { } o ? (Frac(x - o.X), Frac(y - o.Y)) : (0.0, 0.0);

    /// <summary>After a step in a direction (0 up, 1 left, 2 down, 3 right): a place off the grid in the step's axis is moved on to the next grid line (up and down on the offset y, left and right on the offset x plus a half), then, in both axes, a place within a sixteenth of a grid line is put on it.</summary>
    public static (double X, double Y) Run(int direction, double x, double y, (double X, double Y) offset)
    {
        (double ox, double oy) = offset;
        switch (direction & 3)
        {
            case 0:
                if (Frac(y - oy) > 0.0) y = Math.Floor(y - oy) + oy;
                break;
            case 1:
                if (Frac(x - ox + 0.5) > 0.0) x = Math.Floor(x - ox + 0.5) + ox - 0.5;
                break;
            case 2:
                if (Frac(y - oy) > 0.0) y = Math.Floor(y - oy + 1.0) + oy;
                break;
            default:
                if (Frac(x - ox + 0.5) > 0.0) x = Math.Floor(x - ox + 1.5) + ox - 0.5;
                break;
        }
        double fy = y - (Math.Floor(y - oy) + oy);
        if (fy < 0.0625 || fy > 0.9375) y = Math.Floor(y - oy + 0.0625) + oy;
        double sx = x + 0.5, fx = sx - (Math.Floor(sx - ox) + ox);
        if (fx < 0.0625 || fx > 0.9375) x = Math.Floor(sx - ox + 0.0625) + ox - 0.5;
        return (x, y);
    }
}
