using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Text;
using System;
using ICSharpCode.SharpZipLib.BZip2;
using Alpaxis.Forge.Engine.Crypto;
using Alpaxis.Forge.Engine.Script;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>The server packet that replaces a rectangle of tiles of the player's level.</summary>
public static class BoardRectanglePacket
{
    /// <summary>Reads the first two numbers, the width and the height, then two characters a tile, each less 32, row by row (original 0x54CD08 for the rectangle's own part).</summary>
    public static ushort[][]? Tiles(string body, int start, int width, int height)
    {
        if (body.Length < width * height * 2 + start) return null;
        ushort[][] rows = new ushort[height][];
        for (int row = 0; row < height; row++)
        {
            rows[row] = new ushort[width];
            for (int column = 0; column < width; column++)
            {
                int at = start + (row * width + column) * 2;
                rows[row][column] = (ushort)((body[at] - 32 << 7) + body[at + 1] - 32);
            }
        }
        return rows;
    }

    /// <summary>Reads at least four characters: the two numbers that place the rectangle, its width and height, then the tiles; nothing happens without a level or when the tiles are cut short (original 0x54CD08).</summary>
    public static void Handle(string body, bool hasLevel, Action<int, int, ushort[][]> apply)
    {
        if (body.Length < 4 || !hasLevel) return;
        int first = body[0] - 32, second = body[1] - 32, width = body[2] - 32, height = body[3] - 32;
        if (Tiles(body, 4, width, height) is { } tiles) apply(first, second, tiles);
    }

    /// <summary>Reads at least six characters: the column and row of a level on the map, the two numbers that place the rectangle, its width and height, then the tiles; the level is looked up by the map's name for that cell, and nothing happens when the cell is off the map, has no kept level or the tiles are cut short (original 0x54CEB0).</summary>
    public static void HandleCell<T>(string body, int mapWidth, int mapRows, Func<int, T?> levelAt, Action<T, int, int, ushort[][]> apply) where T : class
    {
        if (body.Length < 6) return;
        int column = body[0] - 32, row = body[1] - 32;
        if (column < 0 || column >= mapWidth || row < 0 || row >= mapRows) return;
        if (levelAt(mapWidth * row + column) is not { } level) return;
        int first = body[2] - 32, second = body[3] - 32, width = body[4] - 32, height = body[5] - 32;
        if (Tiles(body, 6, width, height) is { } tiles) apply(level, first, second, tiles);
    }
}

/// <summary>The server packet that makes a bomb-like thing appear.</summary>
public static class BombPacket
{
    /// <summary>Reads at least five characters: the place in half tiles, a number whose low two bits are the kind, bit 4 asks for a marker first and bit 8 for the thing to belong to the sender, then the picture number and a count less one; the thing is made in the map level, with a flag from the level, and when asked is given to the sender (original 0x54D2F8).</summary>
    public static void Handle<T>(string body, T? mapLevel, bool levelFlag, Action<int, int, double, double> marker, Func<int, int, bool, double, double, int, object?> make, Action<object> give) where T : class
    {
        if (body.Length < 5 || mapLevel is null) return;
        double x = (body[0] - 32) / 2.0, y = (body[1] - 32) / 2.0;
        int code = body[2] - 32, picture = body[3] - 32, count = body[4] - 32 - 1, kind = code & 3;
        if ((code & 4) > 0) marker(kind, picture, x, y);
        if (make(picture, count, levelFlag, x, y, kind) is { } thing && (code & 8) > 0) give(thing);
    }
}

/// <summary>Where a message goes: a line under a code.</summary>
public interface IMessageSink
{
    void Send(int code, string text);
}

/// <summary>Messages told to nearby players directly and, when someone cannot hear that way, through the server.</summary>
public sealed class ClientMessages
{
    private const int Longest = 200, Base = 32;
    private readonly IMessageSink server, nearby;
    private string last = "";

    public ClientMessages(IMessageSink server, IMessageSink nearby) => (this.server, this.nearby) = (server, nearby);

    /// <summary>Whether everything must also go through the server.</summary>
    public bool Forced { get; set; }

    /// <summary>How many directly linked players there are.</summary>
    public int Linked { get; set; }

    /// <summary>The direct-link number of each player on the level, when there is a level.</summary>
    public IReadOnlyList<int>? Others { get; set; }

    /// <summary>True when forced or nobody is linked, or when some player on a populated level has no link (original 0x546978).</summary>
    public bool NeedsServer()
    {
        if (Forced || Linked <= 0) return true;
        if (Others is null || Others.Count == 0) return false;
        foreach (int link in Others)
            if (link <= 0) return true;
        return false;
    }

    /// <summary>Original 0x546AEC.</summary>
    public void Properties(string text) => server.Send(2, text);

    /// <summary>Original 0x546B3C.</summary>
    public void NpcProperties(string text) => server.Send(3, text);

    /// <summary>Says a line of at most 200 characters, its length first (original 0x546DA4).</summary>
    public void Say(string text)
    {
        if (text.Length > Longest) text = text[..Longest];
        server.Send(6, (char)(text.Length + Base) + text);
    }

    /// <summary>Original 0x547228.</summary>
    public void Thrown() => Both(0x12, 0x0B, "");

    /// <summary>A kind and a value packed into one character (original 0x5471AC).</summary>
    public void Packed(int kind, int value) => Both(0x0D, 0x0A, ((char)(byte)(kind * 8 + value + Base)).ToString());

    /// <summary>A named thing at a spot given in half tiles, with anything extra after a comma (original 0x5482B0).</summary>
    public void Placed(string? name, double x, double y, string text, string extra)
    {
        string message = (name ?? "   ") + Half(x) + Half(y) + text;
        if (extra.Length > 0) message += "," + extra;
        Both(0x1A, 0x26, message);
    }

    /// <summary>A bare spot, told while others share the level or everything is forced (original 0x546CA8).</summary>
    public void Spot(double x, double y)
    {
        if (Others is { Count: > 0 } || Forced) Both(0x0B, 5, Near(x, y));
    }

    /// <summary>A spot always told both ways (original 0x546F7C).</summary>
    public void Always(double x, double y) => Each(0x11, 8, Near(x, y), Near(x, y));

    /// <summary>An allowed kind at a spot, told both ways (original 0x547254).</summary>
    public void Item(bool allowed, int kind, double x, double y)
    {
        if (allowed) Each(0x13, 0x0C, Near(x, y) + Letter(kind), Near(x, y) + Letter(kind));
    }

    /// <summary>The same where those nearby are told the spot alone (original 0x547358).</summary>
    public void Taken(bool allowed, int kind, double x, double y)
    {
        if (allowed) Each(0x14, 0x20, Near(x, y), Near(x, y) + Letter(kind));
    }

    /// <summary>A shot: its spot, kind with two marks added as four and eight, a second number and a third counted from one (original 0x547048).</summary>
    public void Shot(double x, double y, int kind, bool first, bool second, int other, int third) =>
        Both(0x0C, 9, Near(x, y) + Letter(kind + (first ? 4 : 0) + (second ? 8 : 0)) + Letter(other) + Letter(third + 1));

    /// <summary>A changed rectangle of the board, each tile as two characters of seven bits (original 0x5469DC).</summary>
    public void BoardChange(int left, int top, int width, int height, IReadOnlyList<int> tiles)
    {
        System.Text.StringBuilder text = new();
        text.Append(Letter(left)).Append(Letter(top)).Append(Letter(width)).Append(Letter(height));
        for (int at = 0; at < width * height; at++) text.Append(Letter(tiles[at] >> 7 & 0x7F)).Append(Letter(tiles[at] & 0x7F));
        server.Send(1, text.ToString());
    }

    /// <summary>Original 0x54754C.</summary>
    public void Line(string text) => server.Send(0x0F, text);

    /// <summary>Two numbers around a pair of offsets kept within four tiles each way, told only when someone shares the level; the original lets the second offset's upper limit also cap the first (original 0x54759C).</summary>
    public void Shifted(int first, int second, double across, double down, bool shared)
    {
        if (!shared) return;
        if (across < -4) across = -4;
        if (down > 4) across = 4;
        if (down < -4) down = -4;
        if (down > 4) down = 4;
        server.Send(0x10, new string(new[] { Letter(first), (char)(byte)(Coordinates.Floor((across + 4) * 16) + Base), (char)(byte)(Coordinates.Floor((down + 4) * 16) + Base), Letter(second) }));
    }

    /// <summary>Original 0x547480.</summary>
    public void Mark(double x, double y) => Each(0x14, 0x0D, Near(x, y), Near(x, y));

    /// <summary>A flag set, except a client one while everything is forced (original 0x54787C).</summary>
    public void SetFlag(string text) => Flag(0x12, text);

    /// <summary>The same for a flag taken away (original 0x547934).</summary>
    public void UnsetFlag(string text) => Flag(0x13, text);

    /// <summary>Original 0x5479F4.</summary>
    public void Pair(int first, int second) => server.Send(0x14, new string(new[] { Letter(first), Letter(second) }));

    /// <summary>A weapon taken: by its name when owned, else by the name of an object that has a number (original 0x547BC0).</summary>
    public void Weapon(OwnedWeapon? owned, int number, string? objectName)
    {
        if (owned is not null) server.Send(0x1D, owned.Name);
        else if (number >= 1 && objectName is not null) server.Send(0x16, objectName);
    }

    /// <summary>A file asked for by its level file name (original 0x547C50).</summary>
    public void Wanted(string name, Func<string, string> fileName) => server.Send(0x17, fileName(name));

    /// <summary>A line told nearby, and to the server when needed (original 0x547D58).</summary>
    public void Chat(string text) => Both(0x0F, 0x18, text);

    /// <summary>Original 0x547DC4.</summary>
    public void Choice(int kind) => server.Send(0x21, new string(new[] { ' ', Letter(kind) }));

    /// <summary>Asks the server for a level it may have changed: the stamp of the copy held, or the number zero in its place when that is not five characters, then the file name (original 0x5462AC).</summary>
    public void LevelCheck(string stamp, string fileName) => server.Send(0x23, (stamp.Length == 5 ? stamp : WireValues.Text(0)) + WireValues.FileName(fileName));

    /// <summary>Asks the server about a file held: the write time of the copy in five characters, then the file name (original 0x547CC4).</summary>
    public void FileCheck(string path, string localPath) => server.Send(0x22, WireValues.Text((uint)FileStamps.Get(localPath)) + WireValues.FileName(path));

    /// <summary>Original 0x547E4C.</summary>
    public void Answer(string text) => server.Send(0x21, "!" + text);

    /// <summary>A spot with two numbers and a text (original 0x547750).</summary>
    public void Marked(double x, double y, int first, int second, string text) => server.Send(0x11, Near(x, y) + Letter(first) + Letter(second) + text);

    /// <summary>Two level file names, each after its length, then a spot (original 0x547A90).</summary>
    public void Route(string from, string to, double x, double y, Func<string, string> fileName)
    {
        (from, to) = (fileName(from), fileName(to));
        server.Send(0x15, Letter(from.Length) + from + Letter(to.Length) + to + Near(x, y));
    }

    /// <summary>Told to those nearby only, cut to 253 characters and dots past 256 (original 0x54870C).</summary>
    public void Whisper(string text) => nearby.Send(0x16, text.Length > 256 ? text[..253] + "..." : text);

    /// <summary>Three half-step numbers and the name of what they come from (original 0x548174).</summary>
    public void Effect(double x, double y, double third, string? source) => Both(0x19, 0x24, new string(new[] { Half(x), Half(y), Half(third) }) + source);

    /// <summary>A kind at a spot, marked with eight when asked, told while others share the level (original 0x5483F8).</summary>
    public void Hit(int what, double x, double y, int kind, bool marked)
    {
        if (Others is { Count: > 0 } || Forced) server.Send(0x1B, Letter(what) + Near(x, y) + Letter(kind + (marked ? 8 : 0)));
    }

    /// <summary>Told only when it differs from the last one told (original 0x548538).</summary>
    public void Changed(string text)
    {
        if (text.Length == 0 || text == last) return;
        server.Send(0x29, text);
        last = text;
    }

    /// <summary>Original 0x5487AC.</summary>
    public void Described(string text) => server.Send(0x0E, text);

    /// <summary>The last text sent by Keep.</summary>
    public string Kept { get; private set; } = "";

    /// <summary>Original 0x548800.</summary>
    public void Request(string text) => server.Send(0x51, text);

    /// <summary>Remembered as well as sent (original 0x548850).</summary>
    public void Keep(string text)
    {
        Kept = text;
        server.Send(0x50, text);
    }

    /// <summary>A description with a yes or no after it (original 0x548C04).</summary>
    public void Switched(string? described, bool on)
    {
        if (described is not null) server.Send(0x2B, described + Letter(on ? 1 : 0));
    }

    /// <summary>A spot, a kind marked with four when asked, then a level file name, told both ways (original 0x546E48).</summary>
    public void AtSpot(string name, int kind, bool marked, double x, double y, Func<string, string> fileName) =>
        Both(0x10, 7, Near(x, y) + Letter(kind + (marked ? 4 : 0)) + fileName(name));

    /// <summary>A spot, a kind marked with eight when asked and a second number, told to the server (original 0x546B8C).</summary>
    public void Struck(double x, double y, int kind, int other, bool marked) => server.Send(4, Near(x, y) + Letter(kind + (marked ? 8 : 0)) + Letter(other));

    /// <summary>Something fired: the source object or blanks, its spot in half tiles and height, direction, climb and speed, then two counted texts (original 0x5488B0).</summary>
    public void Fired(string? source, double x, double y, double height, double angle, double climb, double speed, string name, string detail, string extra)
    {
        if (detail.Length > 0) name += "," + detail;
        string text = (source ?? "   ") + Half(x) + Half(y) + Letter(Coordinates.Floor(height) + 50) + Letter(Round(angle * 220 / (2 * Math.PI))) + Letter(Round((climb + Math.PI / 2) * 220 / Math.PI)) + Letter(Round(speed * 220 / 5)) + Letter(name.Length) + name + Letter(extra.Length) + extra;
        if (NeedsServer()) server.Send(0x28, text);
        nearby.Send(0x1C, text);
    }

    private void Flag(int code, string text)
    {
        if (!Forced || !text.StartsWith("client.", StringComparison.Ordinal)) server.Send(code, text);
    }

    private static char Letter(int value) => (char)(byte)(value + Base);

    private static string Near(double x, double y) => new(new[] { Letter(Round(x * 2)), Letter(Round(y * 2)) });

    private static int Round(double value) => (int)Math.Round(value + 0.0001);

    private void Each(int direct, int relayed, string told, string kept)
    {
        nearby.Send(direct, told);
        server.Send(relayed, kept);
    }

    private static char Half(double position) => (char)(byte)(Coordinates.Floor(position * 2) + Base);

    private void Both(int direct, int relayed, string text)
    {
        nearby.Send(direct, text);
        if (NeedsServer()) server.Send(relayed, text);
    }
}

/// <summary>The sending side of the server connection: lines gathered, packed, framed and written out.</summary>
public sealed class ClientWire
{
    private const int Full = 0x1000, Short = 0x30, Overflowing = 0x40000, Chunk = 0x100, Room = 0x3E800;
    private const uint Seed = 0x4A80B38, Factor = 0x8088405;
    private readonly StringBuilder pending = new();
    private readonly List<byte> output = new();
    private readonly Action overflow;
    private uint key = Seed;

    /// <summary>Starts in the third generation with a random sequence number below 128 (original 0x544198).</summary>
    public ClientWire(int sequence, Action overflow) => (Sequence, this.overflow) = (sequence & 0x7F, overflow);

    /// <summary>The protocol generation; zero picks the packing for each packet and says which in it.</summary>
    public int Generation { get; set; } = 3;

    public int Sequence { get; }

    /// <summary>Whether the next line carries the sequence number.</summary>
    public bool Numbering { get; set; }

    public IReadOnlyList<byte> Output => output;

    private readonly List<byte> input = new();
    private uint incoming = Seed;

    /// <summary>The list server login: the version line with the sequence number, then account and password, each after its length (original 0x544F40).</summary>
    public void LogIn(string account, string password, Action send)
    {
        (Generation, Numbering) = (3, true);
        Add(7, "GNW30123newmain");
        Flush();
        send();
        Generation = 0;
        Add(1, (char)(byte)(account.Length + 32) + account + (char)(byte)(password.Length + 32) + password);
        Flush();
        send();
    }

    /// <summary>The game server login: one packet under code five with the version, then the account and the password each after its length, and the server's replies come with their packing named (original 0x545578).</summary>
    public void LogInGame(string account, string password, Action send)
    {
        (Generation, Numbering) = (3, true);
        Add(5, "GNW03014" + (char)(byte)(account.Length + 32) + account + (char)(byte)(password.Length + 32) + password);
        Flush();
        send();
        Generation = 0;
    }

    /// <summary>Takes received bytes and gives the unscrambled and unpacked body of every complete packet; nothing for one that cannot be unpacked (original 0x544538).</summary>
    public List<byte[]?> Receive(ReadOnlySpan<byte> data)
    {
        input.AddRange(data);
        List<byte[]?> packets = new();
        while (input.Count >= 2)
        {
            int length = input[0] << 8 | input[1];
            if (input.Count < length + 2) break;
            byte[] body = input.GetRange(2, length).ToArray();
            input.RemoveRange(0, length + 2);
            int mode = Generation;
            if (mode == 0 && body.Length > 0) (mode, body) = (body[0], body[1..]);
            if (mode is 2 or 4 or 6) Scramble(body, mode, ref incoming);
            packets.Add(Unpack(mode, body));
        }
        return packets;
    }

    /// <summary>Gathers one line under its code; text with a line break is refused, and a full buffer is packed (original 0x544D40).</summary>
    public void Add(int code, string text)
    {
        if (text.Contains('\n')) return;
        string line = (char)(byte)(code + 32) + (Numbering ? ((char)(byte)(Sequence + 32)).ToString() : "") + text + "\n";
        Numbering = false;
        if (pending.Length + line.Length >= Full) Flush();
        pending.Append(line);
        if (pending.Length >= Full) Flush();
    }

    /// <summary>Packs the gathered lines into one framed packet, scrambling the even packings (original 0x54492C, 0x544BAC).</summary>
    public void Flush()
    {
        if (pending.Length == 0) return;
        byte[] data = Encoding.Latin1.GetBytes(pending.ToString());
        int mode = Generation;
        byte[]? body = null;
        if (Generation == 0)
        {
            if (data.Length >= Full) mode = 6;
            else if (data.Length >= Short) mode = 4;
            else if (Deflate(data) is var packed && data.Length > packed.Length) (mode, body) = (4, packed);
            else mode = 2;
        }
        body ??= mode switch { 3 or 4 => Deflate(data), 5 or 6 => Squeeze(data), _ => data };
        if (mode is 2 or 4 or 6) Scramble(body, mode, ref key);
        int length = body.Length + (Generation == 0 ? 1 : 0);
        output.Add((byte)(length >> 8));
        output.Add((byte)length);
        if (Generation == 0) output.Add((byte)mode);
        output.AddRange(body);
        pending.Clear();
        if (output.Count < Overflowing) return;
        output.Clear();
        overflow();
    }

    /// <summary>Packs what is gathered and writes in pieces of at most 256 bytes until nothing is left or the writer takes none (original 0x544E90).</summary>
    public void Send(Func<byte[], int> write)
    {
        Flush();
        while (output.Count > 0)
        {
            int sent = write(output.GetRange(0, Math.Min(Chunk, output.Count)).ToArray());
            if (sent <= 0) return;
            output.RemoveRange(0, sent);
        }
    }

    /// <summary>Unpacks a received body by its packing, giving nothing when it cannot or would not fit (original 0x5444C0).</summary>
    public static byte[]? Unpack(int mode, byte[] body)
    {
        try
        {
            using Stream? source = mode switch { 1 or 2 => new MemoryStream(body), 3 or 4 => new ZLibStream(new MemoryStream(body), CompressionMode.Decompress), 5 or 6 => new BZip2InputStream(new MemoryStream(body)), _ => null };
            if (source is null) return null;
            byte[] room = new byte[Room + 1];
            int length = source.ReadAtLeast(room, room.Length, false);
            return length > Room ? null : room[..length];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ICSharpCode.SharpZipLib.SharpZipBaseException) { return null; }
    }

    private void Scramble(byte[] body, int mode, ref uint key)
    {
        int words = mode == 2 ? Math.Min((body.Length + 3) >> 2, 12) : Math.Min(body.Length >> 2, 4);
        for (int word = 0; word < words; word++)
        {
            key = unchecked(key * Factor + (uint)Sequence);
            for (int part = 0; part < 4 && word * 4 + part < body.Length; part++) body[word * 4 + part] ^= (byte)(key >> part * 8);
        }
    }

    private static byte[] Deflate(byte[] data)
    {
        using MemoryStream made = new();
        using (ZLibStream packer = new(made, CompressionLevel.Optimal, true)) packer.Write(data);
        return made.ToArray();
    }

    private static byte[] Squeeze(byte[] data)
    {
        using MemoryStream made = new();
        using (BZip2OutputStream packer = new(made, 9) { IsStreamOwner = false }) packer.Write(data, 0, data.Length);
        return made.ToArray();
    }
}

/// <summary>The server packet that makes an explosion.</summary>
public static class ExplosionPacket
{
    /// <summary>Reads at least four characters: the radius, the place in half tiles, then a number whose low three bits are the power (kept from one to three) and whose bit 8 makes the sender the owner; the sender's account is logged, the thunder sound plays for power three and the bomb sound otherwise, a tile and a half in from the place, and the explosion is made when somebody is in a level (original 0x54D53C).</summary>
    public static void Handle(string body, string? senderAccount, bool somebodyInLevel, Action<string> log, Action<string, double, double> play, Action<int, int, double, double, bool> explode)
    {
        if (body.Length < 4) return;
        int radius = body[0] - 32, code = body[3] - 32, power = Math.Clamp(code & 7, 1, 3);
        double x = (body[1] - 32) / 2.0, y = (body[2] - 32) / 2.0;
        if (senderAccount is not null) log($"Added explosion (pow:{power},rad:{radius} from {senderAccount}");
        play(power == 3 ? "thunder.wav" : "bomb.wav", x + 1.0, y + 1.0);
        if (somebodyInLevel) explode(radius, power, x, y, senderAccount is not null && (code & 8) > 0);
    }
}

/// <summary>The files asked of the server: at most four of each kind are out at once, and what has arrived is remembered.</summary>
public sealed class FileRequests
{
    private const int Window = 4;
    private readonly List<string> wanted = new(), updates = new(), arrived = new();
    private readonly Func<string, string> fileName;
    private readonly Action<string> want, update;

    public FileRequests(Func<string, string> fileName, Action<string> want, Action<string> update) => (this.fileName, this.want, this.update) = (fileName, want, update);

    public IReadOnlyList<string> Arrivals => arrived;

    /// <summary>Asks for a missing file unless it is already out for updating or has arrived (original 0x545F58).</summary>
    public void Want(string name) => Queue(name, wanted, updates, want);

    /// <summary>The same for a newer copy of a file already held (original 0x546078).</summary>
    public void Update(string name) => Queue(name, updates, updates, update);

    /// <summary>Takes the file off its queue, sends the one that moves into the window and remembers the arrival (original 0x54617C).</summary>
    public void Arrived(string name)
    {
        name = fileName(name);
        Remove(wanted, name, want);
        Remove(updates, name, update);
        if (!arrived.Contains(name)) arrived.Add(name);
    }

    private void Queue(string name, List<string> own, List<string> other, Action<string> send)
    {
        name = fileName(name);
        if (name.Length == 0 || other.Contains(name) || arrived.Contains(name) || own.Contains(name) || PictureSlots.ToInteger(name) is not null) return;
        own.Add(name);
        if (own.Count <= Window) send(name);
    }

    private static void Remove(List<string> queue, string name, Action<string> send)
    {
        int at = queue.IndexOf(name);
        if (at < 0) return;
        queue.RemoveAt(at);
        if (at < Window && queue.Count >= Window) send(queue[Window - 1]);
    }
}

/// <summary>The time a file was last written, as seconds since the start of 1970.</summary>
public static class FileStamps
{
    /// <summary>The time the file was last written, or zero when there is no such file (original 0x56B518).</summary>
    public static int Get(string path) => File.Exists(path) ? WireValues.Seconds(File.GetLastWriteTimeUtc(path)) : 0;

    /// <summary>Sets the time a file was last written to so many seconds after the start of 1970, when the file exists (original 0x56B5D8).</summary>
    public static void Set(string path, uint seconds)
    {
        if (File.Exists(path)) File.SetLastWriteTimeUtc(path, WireValues.When(seconds));
    }
}

/// <summary>The server packet that changes the ground heights of a level.</summary>
public static class HeightPacket
{
    /// <summary>The height two characters give: the first less 32 and less 50, plus the second less 32 over 128.</summary>
    public static double Height(char whole, char fraction) => whole - 32 - 50 + (fraction - 32) / 128.0;

    /// <summary>Reads at least six characters: the column and row of a level on the map, the place of a block of samples in the nine by nine grid, and how many more across and down; then each sample as two characters. A sample that moves a sixteenth or more makes the level count as changed, which is told to the caller once the block is done; nothing happens unless heights are enabled, the cell is on the map and a level is kept for it (original 0x54CA40).</summary>
    public static bool Handle<T>(string body, bool enabled, int mapWidth, int mapRows, Func<int, T?> levelAt, Func<T, int, int, double> get, Action<T, int, int, double> set, Action<T, int, int, int, int> changed) where T : class
    {
        if (body.Length < 6 || !enabled) return false;
        int column = body[0] - 32, row = body[1] - 32;
        if (column < 0 || column >= mapWidth || row < 0 || row >= mapRows) return false;
        if (levelAt(mapWidth * row + column) is not { } level) return false;
        int left = body[2] - 32, top = body[3] - 32, across = body[4] - 32, down = body[5] - 32;
        if (body.Length < (across + 1) * (down + 1) + 6) return false;
        char At(int place) => place < body.Length ? body[place] : '\0';
        bool moved = false;
        int read = 6;
        for (int j = 0; j <= down; j++)
            for (int i = 0; i <= across; i++)
            {
                double value = Height(At(read), At(read + 1));
                read += 2;
                if (Math.Abs(value - get(level, left + i, top + j)) >= 0.0625) moved = true;
                set(level, left + i, top + j, value);
            }
        if (moved) changed(level, left, top, across, down);
        return moved;
    }
}

/// <summary>The server packet that makes a player lay an item on the ground.</summary>
public static class LaidItemPacket
{
    internal static readonly bool[] Layable = { true, true, true, true, true, true, false, true, true, false, false, false, false, false, false, false, false, false, false, true, false, false, false, false, true };

    /// <summary>Reads at least three characters: the place in half tiles and the item number; only the layable items are made, in the sender's level or the local one, then the item sound plays a tile in and, for a shield or a sword (neither is in the layable table, so that step never runs as the original is built), the thing is given the sender's own picture (original 0x54DA00).</summary>
    public static void Handle(string body, bool blockedMode, bool hasLevel, Func<int, double, double, object?> make, Action<string, double, double> play, Action<object, string> finish)
    {
        if (blockedMode || body.Length < 3) return;
        double x = (body[0] - 32) / 2.0, y = (body[1] - 32) / 2.0;
        int item = body[2] - 32;
        if (item < 0 || item >= ParameterWords.Items.Length || !Layable[item] || !hasLevel) return;
        object? thing = make(item, x, y);
        play("item.wav", x + 1.0, y + 1.0);
        if (thing is not null && ParameterWords.Items[item] is "shield" or "sword") finish(thing, ParameterWords.Items[item]);
    }
}

/// <summary>The scrambling of what is sent directly between players nearby: a count byte in front, then every character xor-ed with the low byte of the two players' numbers xor-ed together.</summary>
public static class NearbyPacket
{
    /// <summary>The packet for a text: nothing when there is no local player; otherwise the count in front of the text, scrambled, and the count raised by one (to 255 and then 0) for the next (original 0x56455C).</summary>
    public static string Encode(ref int count, int peerId, int? localId, string text)
    {
        if (localId is not { } local) return "";
        text = (char)(count & 0xFF) + text;
        count = count + 1 & 0xFF;
        byte key = (byte)(peerId ^ local);
        return string.Concat(text.Select(value => (char)(byte)(key ^ value)));
    }

    /// <summary>The text of a packet: unscrambled, without its count byte; nothing when there is no local player, the packet is empty or its count is the one last seen from that player, which marks a repeat (original 0x56465C).</summary>
    public static string Decode(ref int lastCount, int peerId, int? localId, string packet)
    {
        if (localId is not { } local || packet.Length == 0) return "";
        byte key = (byte)(peerId ^ local);
        string text = string.Concat(packet.Select(value => (char)(byte)(key ^ value)));
        if (text[0] == lastCount) return "";
        lastCount = text[0];
        return text[1..];
    }
}

/// <summary>Telling players on the level directly.</summary>
public static class NearbySend
{
    /// <summary>When direct links are on, makes the line of the code plus 32 as a character and the text, and sends it to every player on the level whose link number is above nothing (original 0x54EA08).</summary>
    public static void ToLinked<T>(bool linksOn, int code, string text, IEnumerable<T>? players, Func<T, int> link, Action<T, string> send)
    {
        if (!linksOn || players is null) return;
        string line = (char)(byte)(code + 32) + text;
        foreach (T player in players)
            if (link(player) > 0) send(player, line);
    }
}

/// <summary>A weapon the player holds: its name and the picture it shows in the heads-up display.</summary>
public sealed class OnlineWeapon
{
    public string Name { get; set; } = "";
    public string Image { get; set; } = "";

    /// <summary>The thing that carries the weapon's script.</summary>
    public OnlineNpc Thing { get; set; } = new();
}

/// <summary>Something a player can be carried by: a player or a thing (+0x38, list +0x184).</summary>
public interface ICarrier
{
    /// <summary>The place across.</summary>
    double X { get; }

    /// <summary>The place down.</summary>
    double Y { get; }

    /// <summary>The players it carries.</summary>
    List<OnlinePlayer> Riders { get; }
}

/// <summary>A thing of the level the server told about: its picture and where it stands, in tiles.</summary>
public sealed class OnlineNpc : ICarrier
{
    /// <summary>The level a server npc numbered 1000 or more was last put in (original 0x557FD0).</summary>
    public string Level { get; set; } = "";

    /// <summary>The players this thing carries (+0x184).</summary>
    public List<OnlinePlayer> Riders { get; } = new();

    /// <summary>The property lines last told to or taken from the server, compared to find what changed (+0x2BC, 0x55A750).</summary>
    public IReadOnlyList<string>? Snapshot { get; set; }

    /// <summary>The horse picture told by property 21, or null.</summary>
    public string? Horse { get; set; }

    /// <summary>What followed the animation name after its comma in property 12.</summary>
    public string AnimationParameters { get; set; } = "";

    /// <summary>The last property 13 value from the server, for its bits 8, 16 and 64.</summary>
    public int ShowBits { get; set; }

    /// <summary>The animation frame property 18 last carried above the direction.</summary>
    public int HeldFrame { get; set; }

    /// <summary>The last property 14 value from the server, for its bits 2, 4 and 8.</summary>
    public int BlockBits { get; set; }

    /// <summary>The parameter texts by number, told by properties 36 to 40 (1 to 5), 44 to 47 (6 to 9) and 53 to 73 (10 to 30).</summary>
    public Dictionary<int, string> Parameters { get; } = new();

    /// <summary>The thing as the property writer reads it (original 0x558B30); kinds the port does not keep stay at their defaults.</summary>
    public ThingState State() => new()
    {
        Image = Image, X = X, Y = Y, Health = Host.HalfHearts / 2.0, Rupees = Host.Rupees, Arrows = Host.Darts, Bombs = Host.Bombs, Glove = Host.GlovePower, BombPower = Host.BombPower,
        SwordPower = Host.SwordPower, ShieldPower = Host.ShieldPower, SwordImage = Sword.Length > 0 ? Sword : null, ShieldImage = Shield.Length > 0 ? Shield : null, Message = Host.Message,
        Colors = Colors ?? new int[5], ReadableName = Nickname, HeadImage = Head.Length > 0 ? Head : null, Clip1 = ClipX, Clip2 = ClipY, Clip3 = ClipWidth, Clip4 = ClipHeight,
        Direction = Host.Facing, AnimationHeld = HeldFrame > 0, AnimationFrame = HeldFrame, Property33 = Host.Alignment, Attribute = slot => slot is >= 0 and < 10 ? Host.Saves[slot] : 0, HurtX = Host.HurtWay.X, HurtY = Host.HurtWay.Y, Block1 = Host.Npc.NotBlocking, Block2 = (BlockBits & 2) != 0, Block4 = (BlockBits & 4) != 0, Block8 = (BlockBits & 8) != 0, VisibilityBit8 = (ShowBits & 8) != 0, VisibilityBit16 = (ShowBits & 16) != 0, VisibilityBit64 = (ShowBits & 64) != 0,
        Shown = !Host.Hidden, Layer = Host.Npc.Layer, HorseImage = Horse, Parameter = slot => Parameters.GetValueOrDefault(slot, ""), HasAnimation = Animation.Length > 0, AnimationName = Animation, AnimationParameters = AnimationParameters, ShapeImage = Body.Length > 0 ? Body : null,
        Packed3 = "" + (char)((Id >> 14) + 32) + (char)((Id >> 7 & 0x7F) + 32) + (char)((Id & 0x7F) + 32),
    };

    /// <summary>The big map column and row the server put the object in (properties 41 and 42, offsets 0x30 and 0x34), or null for the player's own.</summary>
    public int? Column { get; set; }
    public int? Row { get; set; }

    /// <summary>The pictures and texts the server shows for this character (packet 166), with what each shows.</summary>
    public List<LevelOverlay> Overlays { get; } = new();
    public Dictionary<LevelOverlay, string> OverlayPictures { get; } = new();

    /// <summary>The look the server gave a character: body colours, nickname and head.</summary>
    public int[]? Colors { get; set; }
    public string Nickname { get; set; } = "";
    public string Head { get; set; } = "";

    /// <summary>The sword, shield, body and animation the server gave a character.</summary>
    public string Sword { get; set; } = "";
    public string Shield { get; set; } = "";
    public string Body { get; set; } = "";
    public string Animation { get; set; } = "";

    /// <summary>Puts the server's look on the character the script shows.</summary>
    public void Dress()
    {
        if (Host.Figure is not { } figure) return;
        if (Colors is not null) figure.Colors = (int[])Colors.Clone();
        if (Nickname.Length > 0) figure.Nickname = Nickname;
        if (Head.Length > 0) figure.Head = Head;
        if (Sword.Length > 0) figure.Sword = Sword;
        if (Shield.Length > 0) figure.Shield = Shield;
        if (Body.Length > 0) figure.Body = Body;
        if (Animation.Length > 0) figure.Gani = Animation;
    }

    public int Id { get; set; }
    public string Image { get; set; } = "";

    /// <summary>The script the server sent with the thing (property 1: a length of two characters, then the text with section signs for line breaks).</summary>
    public string Script { get; set; } = "";

    /// <summary>Set once its script was exactly "sparringzone", which is then emptied (original +0x1FD, 0x55AF49 to 0x55AF84).</summary>
    public bool SparringZone { get; set; }

    /// <summary>Marks the object a sparring zone and empties its script when the script is exactly that text (original 0x55AF49 to 0x55AF84).</summary>
    public void MarkZone() { if (Script is "sparringzone" or "//#CLIENTSIDE\u00A7sparringzone") (SparringZone, Script) = (true, ""); }

    /// <summary>The script engine of the thing, made when its script arrives.</summary>
    public NpcScriptHost Host { get; } = new();

    /// <summary>Where an offline level file put the thing.</summary>
    public (double X, double Y)? Placed { get; set; }
    /// <summary>Setting it moves the players carried along by their offsets (original 0x564BFC).</summary>
    public double X { get => _x; set { _x = value; foreach (OnlinePlayer carried in Riders) carried.X = value + carried.CarryOffset.X; } }

    /// <summary>The same for the vertical place (original 0x564CF4).</summary>
    public double Y { get => _y; set { _y = value; foreach (OnlinePlayer carried in Riders) carried.Y = value + carried.CarryOffset.Y; } }

    private double _x, _y;
    public int ClipX { get; set; }
    public int ClipY { get; set; }
    public int ClipWidth { get; set; }
    public int ClipHeight { get; set; }
}

/// <summary>One player of the online level and what the server told about them.</summary>
public sealed class OnlinePlayer : ICarrier
{
    /// <summary>The number of the player or thing carrying this player, zero when none (property 42, 0x568046: a number of zero or less releases, a flag byte other than zero leaves it).</summary>
    public int CarriedBy { get; set; }

    /// <summary>The place against the carrier, taken when the carrier is attached (+0x18C, +0x194, 0x5667A6).</summary>
    public (double X, double Y) CarryOffset { get; set; }

    /// <summary>The number of the player's level icon, 1 to 1000 for one (property 14, two base-128 characters; +0x11C, drawn by 0x561944).</summary>
    public int LevelIcon { get; set; }

    /// <summary>The picture of the horse the player rides, empty on foot (property 21).</summary>
    public string Horse { get; set; } = "";
    /// <summary>The numbers of the skin, coat, sleeve, shoe and belt colours, or nothing for the picture's own.</summary>
    public int[]? Colors { get; set; }

    /// <summary>The movement steps still to be walked.</summary>
    public List<PathStep> Path { get; } = new();

    public int Id { get; set; }
    private string _nickname = "";

    /// <summary>The name over the player; a new one is shown again for sixty ticks (original 0x5400C7).</summary>
    public string Nickname { get => _nickname; set { if (value != _nickname) NameTicks = 60; _nickname = value; } }

    /// <summary>The ticks the name stays shown, counted down while not negative (original 0x53CADD).</summary>
    public int NameTicks { get; set; } = 60;

    /// <summary>The ticks the hearts value shows over the player after the hearts change to above zero (original 0x53E2A7).</summary>
    public int HeartTicks { get; set; }
    /// <summary>The animation frame this player's character shows, as last drawn.</summary>
    public int Step { get; set; }

    private int _lastHearts = -1;

    /// <summary>The rating and its deviation (property 36), and the ticks their change stays shown.</summary>
    public int Rating { get; set; } = 1500;
    public int Deviation { get; set; } = 350;
    public int RatingTicks { get; set; } = -1;

    /// <summary>Takes a rating report; a changed rating with a deviation below 350 is shown for sixty ticks (0x567EDE).</summary>
    public void Rate(int rating, int deviation)
    {
        if (deviation < 350 && rating != Rating) RatingTicks = 60;
        (Rating, Deviation) = (rating, deviation);
    }

    /// <summary>Starts the hearts popup when the hearts have changed to above zero, and counts it down.</summary>
    public void StepHearts()
    {
        if (HalfHearts != _lastHearts)
        {
            if (_lastHearts >= 0 && HalfHearts > 0) HeartTicks = 60;
            _lastHearts = HalfHearts;
        }
        if (HeartTicks > 0) HeartTicks--;
    }

    public string Account { get; set; } = "";
    public string Head { get; set; } = "";
    public string Body { get; set; } = "";
    public string Gani { get; set; } = "";
    public int GridX { get; set; }

    /// <summary>Kept out of the list of nearby players by the server (packet 181).</summary>
    public bool Unlisted { get; set; }
    public int GridY { get; set; }
    public int Status { get; set; }
    public bool WeaponsEnabled => (Status & 0x10) != 0;
    public List<string> Said { get; } = new();
    public int MaxHearts { get; set; }
    public int HalfHearts { get; set; }

    /// <summary>Draws left for the health shown above the player, sixty after a changed positive health (+0x14C, 0x566E58).</summary>
    public int HealthTicks { get; set; }
    public int Alignment { get; set; }
    public int MagicPoints { get; set; }
    public int Rupees { get; set; }
    public int Arrows { get; set; }
    public int Glove { get; set; }

    /// <summary>Whether the player counts as male, as at first (original 0x528BF1).</summary>
    public bool Male { get; set; } = true;

    /// <summary>Whether the player has the spin attack (status 25).</summary>
    public bool CanSpin { get; set; }
    public int Bombs { get; set; }
    public string[] Attributes { get; } = Enumerable.Repeat("", 30).ToArray();

    /// <summary>The pictures and texts this player's scripts show to others (packet 32), with what each shows.</summary>
    public List<LevelOverlay> Overlays { get; } = new();
    public Dictionary<LevelOverlay, string> OverlayPictures { get; } = new();
    public string Sword { get; set; } = "";
    public int SwordPower { get; set; }

    /// <summary>The sprite carried over the head, or minus one (property 19).</summary>
    public int Carried { get; set; } = -1;

    /// <summary>The frames left showing the mark of a chat line told to this player (+0x1B0).</summary>
    public int HeardTicks { get; set; }
    public int ShieldPower { get; set; }
    public string Shield { get; set; } = "";
    public string Chat { get; set; } = "";

    /// <summary>The animation step to show and keep, or minus one to let the animation run (a projectile's figure).</summary>
    public int HeldFrame = -1;
    public int ChatTicks { get; set; }

    /// <summary>Draws the chat text still stays at least, sixty when it is said (+0x134, 0x56734A).</summary>
    public int ChatLeast { get; set; } = -1;
    public string Emoticon { get; set; } = "";
    public int EmoticonTicks { get; set; }
    /// <summary>Private messages from this player not yet read, each a comma text (packet 37, original 0x54A24D).</summary>
    public Queue<string> Messages { get; } = new();
    /// <summary>Whether this player's private messages are refused.</summary>
    public bool Ignored { get; set; }
    /// <summary>Whether the server was asked to mute this player.</summary>
    public bool Muted { get; set; }
    /// <summary>Property 33 bit two (+0x12C): heard only from the middle cell of the nearby search.</summary>
    public bool HomeCellOnly { get; set; }
    /// <summary>Property 33 bit eight (+0x1AC): left out of the nearby search.</summary>
    public bool Unheard { get; set; }
    /// <summary>The player list status chosen by this player (property 53).</summary>
    public int ListStatus { get; set; }
    public bool Left { get; set; }
    public string Level { get; set; } = "";

    /// <summary>Setting it keeps the offset against the carrier current and moves everything carried along (original 0x564BFC).</summary>
    public double X
    {
        get => _x;
        set
        {
            _x = value;
            CarryOffset = (Carrier is { } carrier ? value - carrier.X : 0, CarryOffset.Y);
            foreach (OnlinePlayer carried in Riders) carried.X = value + carried.CarryOffset.X;
        }
    }

    /// <summary>The same for the vertical place (original 0x564CF4).</summary>
    public double Y
    {
        get => _y;
        set
        {
            _y = value;
            CarryOffset = (CarryOffset.X, Carrier is { } carrier ? value - carrier.Y : 0);
            foreach (OnlinePlayer carried in Riders) carried.Y = value + carried.CarryOffset.Y;
        }
    }

    private double _x, _y;

    /// <summary>Where the player is drawn: the carrier's place plus the offset rounded to sixteenths, else its own place (+0x19C, 0x564C27, 0x564C68).</summary>
    public (double X, double Y) Drawn => Carrier is { } carrier ? (carrier.X + Alpaxis.Forge.Engine.Script.ScriptMath.Round(CarryOffset.X * 16) / 16.0, carrier.Y + Alpaxis.Forge.Engine.Script.ScriptMath.Round(CarryOffset.Y * 16) / 16.0) : (X, Y);

    /// <summary>The player carrying this one (+0x38).</summary>
    public ICarrier? Carrier { get; set; }

    /// <summary>The carrier number kept when no carrier was found, for a thing that arrives later; -1 when none (+0x188).</summary>
    public int RememberedCarrier { get; set; } = -1;

    /// <summary>The players this one carries (+0x184).</summary>
    public List<OnlinePlayer> Riders { get; } = new();
    public int Direction { get; set; } = 2;
    /// <summary>The height a script gave the player (playerz, kept between -50 and 170), or nothing for the ground's.</summary>
    public double? KeptHeight { get; set; }
}

/// <summary>What the server's packets built up: the level and its board, the players on it and the chat said.</summary>
/// <summary>The lines of an RPG log message.</summary>
public static class RpgLines
{
    /// <summary>A quoted comma list gives one line an item; other text is one line.</summary>
    public static IReadOnlyList<string> Of(string text) => text.StartsWith('"') ? ScriptFlags.Split(text) : new[] { text };
}

public sealed partial class OnlineWorld
{
    private const int Base = 32;
    private int rawLength;

    /// <summary>How far the login has come (original 0x59219C): own properties one, flags two, weapons three, other players four, the level board five, and six once the level is entered.</summary>
    public int Stage { get; private set; }

    private void Reach(int stage)
    {
        if (Stage < stage) Stage = stage;
    }

    public string LevelName { get; private set; } = "";
    public ushort[] Tiles { get; } = new ushort[Board.Size * Board.Size];
    public bool HasBoard { get; private set; }

    /// <summary>The tiles of every level received, by name, as the original keeps each level it is sent (0x56B8B8 at 0x5493ED).</summary>
    public Dictionary<string, ushort[]> Boards { get; } = new(StringComparer.OrdinalIgnoreCase);

    private string? _receiving;

    private readonly Dictionary<string, List<byte[]>> _heldItems = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, List<byte[]>> _heldBaddies = new(StringComparer.OrdinalIgnoreCase);

    private bool _refreshing;

    /// <summary>The five character time the server gave each level (packet 39, kept at +0x0C by 0x57AB64).</summary>
    public Dictionary<string, string> LevelTimes { get; } = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, List<NwLink>> _heldLinks = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, List<ServerSign>> _heldSigns = new(StringComparer.OrdinalIgnoreCase);

    private static List<T> Kept<T>(Dictionary<string, List<T>> held, string level) => held.TryGetValue(level, out List<T>? found) ? found : held[level] = new();

    /// <summary>Asks for each level of the 3x3 cells around the player that is not held (0x52D96C).</summary>
    private void AskAround()
    {
        if (OnBigMap && MapWidth > 0)
            for (int down = -1; down <= 1; down++)
                for (int across = -1; across <= 1; across++)
                    if (Self.GridX + across is >= 0 and var column && column < MapWidth && Self.GridY + down is >= 0 and var row && row * MapWidth + column < MapNames.Length && MapNames[row * MapWidth + column] is { Length: > 0 } beside && !Boards.ContainsKey(beside) && _askedLevels.Add(beside))
                        RequestLevel(35, "     " + beside);
    }

    /// <summary>Moves into a level of the held big map without asking the server, as the warp request sends nothing for a level the map lists (0x5465A7 to 0x5465C6); a board not yet held is taken when it comes, as the neighbours are asked for ahead (0x52DA24).</summary>
    public bool Cross(string level)
    {
        if (!OnBigMap || OnMap(level) < 0) return false;
        if (!Boards.TryGetValue(level, out ushort[]? tiles)) { (_crossing, LevelName, Self.Level) = (level, level, level); AskAround(); return true; }
        _crossing = null;
        tiles.CopyTo(Tiles, 0);
        (LevelName, Self.Level, HasBoard, _receiving) = (level, level, true, null);
        Links.Clear();
        Links.AddRange(Kept(_heldLinks, level));
        Signs.Clear();
        Signs.AddRange(Kept(_heldSigns, level));
        Baddies.Clear();
        foreach (byte[] baddy in Kept(_heldBaddies, level)) if (baddy.Length >= 1) Baddy(baddy[0] - 32, Text(baddy)[1..]);
        _heldBaddies.Remove(level);
        Items.Clear();
        foreach (byte[] item in Kept(_heldItems, level)) Line(item, 0, item.Length);
        _heldItems.Remove(level);
        AskAround();
        return true;
    }

    private string? _crossing;

    private readonly HashSet<string> _askedLevels = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Sends a request to the server: code 35 asks for a level around the player with its five character time, spaces when none is held (0x52D96C, 0x5462AC).</summary>
    public Action<int, string> RequestLevel { get; set; } = (_, _) => { };
    public OnlinePlayer Self { get; } = new();
    public Dictionary<int, OnlinePlayer> Others { get; } = new();
    public Dictionary<int, OnlineNpc> Npcs { get; } = new();
    public List<OnlineWeapon> Weapons { get; } = new();
    public int SelectedWeapon { get; private set; } = -1;

    /// <summary>Whether a horse picture has a visible pixel there.</summary>
    public static Func<string, int, int, bool> HorseSolid { get; set; } = (_, _, _) => true;

    /// <summary>The first horse with a visible pixel at a level place, or -1; the box is its sprite centred 1.5 right and 2 down of the horse (0x57D17C).</summary>
    public int HorseAt(double x, double y)
    {
        for (int at = 0; at < Horses.Count; at++)
        {
            (double left, double top, int direction, string picture) = Horses[at];
            (int column, int row, int width, int height, _, _) = HorseSprites[direction & 3];
            double across = x - (left + 1.5), down = y - (top + 2);
            if (Math.Abs(across) <= width / 32.0 && Math.Abs(down) <= height / 32.0 && HorseSolid(picture, column + width / 2 + (int)Math.Round(across * 16), row + height / 2 + (int)Math.Round(down * 16))) return at;
        }
        return -1;
    }

    /// <summary>The unridden horse of each direction: its place in the picture and its offset in eighths of a tile (arrays.dat list 17, entries 100 to 103, sprites 335 to 338).</summary>
    public static readonly (int X, int Y, int Width, int Height, int Across, int Down)[] HorseSprites = { (0, 0, 48, 64, 0, -1), (0, 64, 96, 64, -14, -6), (48, 0, 48, 64, 0, -4), (0, 128, 96, 64, -10, -6) };

    /// <summary>The picture of the horse the player rides on a server.</summary>
    public string? Mounted { get; set; }

    /// <summary>takeplayerhorse: the ridden horse is gone (original 0x4F0670).</summary>
    public int MountedBushes { get; private set; }

    /// <summary>Counts a bush the ridden horse has eaten, the horse's setter keeping it to five (original 0x53D4D1, 0x576D2C).</summary>
    public void Fed() => MountedBushes = Math.Min(5, MountedBushes + 1);

    /// <summary>The bushes each lying horse carries, by its place.</summary>
    public Dictionary<(double X, double Y), int> HorseBushes { get; } = new();
    private readonly Dictionary<(double X, double Y), (int Bombs, int Power)> _horseLoads = new();

    /// <summary>The run-up of a ride, up to 45 while moving and falling by nine while standing (original +0x35C).</summary>
    public int Run { get; private set; } = -1;

    /// <summary>Tells the server the object the player is attached to, or none: property 42 as a kind and a three character number (original 0x541B48).</summary>
    public void ReportAttach(int? id) => Rearmed.Enqueue((42, id is { } at ? new string(new[] { (char)Base, (char)(Base + (at >> 14)), (char)(Base + (at >> 7 & 0x7F)), (char)(Base + (at & 0x7F)) }) : "    "));

    public void StepRun(bool moving) => Run = moving ? Run is >= 0 and < 0x2D ? Run + 1 : Run : Run > 0 ? Math.Max(Run - (_waterHorse ? 2 : 9), 0) : Run;
    private bool _waterHorse;

    /// <summary>Whether the ridden horse is one that stood in water, which moves only on water (original 0x535B27).</summary>
    public bool WaterHorse => Mounted is not null && _waterHorse;

    /// <summary>Whether a ridden horse still glides on after the direction keys are let go (original 0x53587A).</summary>
    public bool Coasting => Mounted is not null && Run > 0;

    public void TakeMount()
    {
        if (Mounted is null) return;
        Mounted = null;
        Rearmed.Enqueue((21, ((char)Base).ToString()));
    }
    private static readonly (double X, double Y)[] HorseReach = { (1.5, 0.5), (0, 2), (1.5, 3.5), (3, 2) }, Jumps = { (0, -2), (-2, 0), (0, 2), (2, 0) };

    /// <summary>Gets on the horse ahead and tells the server it left the level, packet 17 (original 0x531EA4, 0x546F7C).</summary>
    public void Mount(int facing)
    {
        if (Mounted is not null || Ghost) return;
        int at = HorseAt(Self.X + HorseReach[facing & 3].X, Self.Y + HorseReach[facing & 3].Y);
        if (at < 0) return;
        (double x, double y, int direction, Mounted) = Horses[at];
        Horses.RemoveAt(at);
        (Self.X, Self.Y, Self.Direction) = (x, y, direction & 3);
        (MountedBushes, Run) = (HorseBushes.Remove((x, y), out int carried) ? carried : 0, 0);
        _waterHorse = InWater(x + 1.5, y + 2.0);
        (HorseBombs, HorsePower) = _horseLoads.Remove((x, y), out (int Bombs, int Power) load) ? load : (0, 0);
        FlagReports.Enqueue((17, $"{(char)(Base + (int)Math.Round(x * 2))}{(char)(Base + (int)Math.Round(y * 2))}"));
        Rearmed.Enqueue((21, $"{(char)(Base + Mounted.Length)}{Mounted}"));
    }

    /// <summary>Jumps off to the left of the facing when there is room, leaving the horse and telling the server, packet 16 (original 0x532024, 0x546E48).</summary>
    public bool Dismount(int facing, Func<double, double, bool> shut)
    {
        if (Mounted is null) return false;
        int turned = (facing + 3) & 3;
        double x = Self.X + Jumps[turned].X, y = Self.Y + Jumps[turned].Y;
        foreach ((double across, double down) in new[] { (1.0, 1.5), (1.0, 2.5), (2.0, 1.5), (2.0, 2.5) })
            if (shut(x + across, y + down)) return false;
        Horses.Add((Self.X, Self.Y, facing & 3, Mounted));
        FlagReports.Enqueue((16, $"{(char)(Base + (int)Math.Round(Self.X * 2))}{(char)(Base + (int)Math.Round(Self.Y * 2))}{(char)(Base + (facing & 3) + MountedBushes * 4)}{WireValues.FileName(Mounted)}"));
        HorseBushes[(Self.X, Self.Y)] = MountedBushes;
        if (HorseBombs > 0) _horseLoads[(Self.X, Self.Y)] = (HorseBombs, HorsePower);
        (HorseBombs, HorsePower, _breath) = (0, 0, -1);
        Mounted = null;
        Rearmed.Enqueue((21, ((char)Base).ToString()));
        (Self.X, Self.Y, Self.Direction) = (x, y, turned);
        return true;
    }

    /// <summary>The horses scripts have put into the level; a new one faces direction 3 (0x57FDE0).</summary>
    public List<(double X, double Y, int Direction, string Picture)> Horses { get; } = new();

    /// <summary>The picture of the map the server or a script names (setmap and packet 171, 0x584658).</summary>
    public string MapPicture { get; private set; } = "";

    /// <summary>Packet 25's order to close the client: 1 always, 0 only when the server is this computer (0x549DDB).</summary>
    public int? CloseOrder { get; private set; }

    /// <summary>Keeps the picture of the two files a map is named by; the other, a text, lists its levels.</summary>
    /// <summary>The picture setminimap put in the lower left corner of a big map.</summary>
    public string MiniMap { get; private set; } = "";
    private void SetMiniMap(string first, string second) => MiniMap = first.Trim().EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? second.Trim() : first.Trim();
    public void SetMap(string first, string second) => (MapPicture, MapText) = first.Trim().EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? (second.Trim(), first.Trim()) : (first.Trim(), second.Trim());

    /// <summary>Takes over the map names of the world left behind, which the original keeps across a server move (0x592414, 0x59241C).</summary>
    public void KeepMaps(OnlineWorld left) => (MapPicture, MapText, MiniMap) = (left.MapPicture, left.MapText, left.MiniMap);

    /// <summary>Until a map is named, the held bigmap.txt is used with map.png, and a held minimap.txt brings map2.png (the names at 0x592414 and 0x59241C).</summary>
    public void DefaultMaps(Func<string, bool> held)
    {
        if (MapText.Length == 0 && MapPicture.Length == 0 && held("bigmap.txt")) SetMap("map.png", "bigmap.txt");
        if (MiniMap.Length == 0 && held("minimap.txt")) MiniMap = "map2.png";
    }

    /// <summary>The text listing the levels of the named map, one row to a line.</summary>
    public string MapText { get; private set; } = "";

    /// <summary>The player's place in tiles on a map listed as text, with the map's size in levels, when it lists the player's level.</summary>
    public (double X, double Y, int Across, int Down)? PlaceOnList(IEnumerable<string> lines)
    {
        _listed = lines.Select(line => line.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => name.Trim().Trim('"')).ToArray()).Where(row => row.Length > 0).ToArray();
        return Listed(Self);
    }

    private string[][] _listed = Array.Empty<string[]>();

    private (double X, double Y, int Across, int Down)? Listed(OnlinePlayer player)
    {
        for (int row = 0; row < _listed.Length; row++)
            if (Array.FindIndex(_listed[row], name => name.Equals(player.Level, StringComparison.OrdinalIgnoreCase)) is var column and >= 0) return (column * 64 + player.X, row * 64 + player.Y, _listed.Max(cells => cells.Length), _listed.Length);
        return null;
    }

    /// <summary>Where a player stands on the map picture, as parts of its width and height, when the map places their level.</summary>
    public (double X, double Y)? MapFraction(OnlinePlayer player)
    {
        if (OnBigMap) return MapWidth > 0 ? ((player.GridX * 64 + player.X) / (MapWidth * 64.0), (player.GridY * 64 + player.Y) / (Math.Max(1, MapNames.Length / MapWidth) * 64.0)) : null;
        return Listed(player) is { } place ? (place.X / (place.Across * 64.0), place.Y / (place.Down * 64.0)) : null;
    }

    /// <summary>The weapon first chosen when one was added, which scripts read as selectedsword (+0x374).</summary>
    public int SelectedSword { get; private set; } = -1;

    /// <summary>Text the server sent for the RPG Log window (packet code 179, handler 0x54B696).</summary>
    public List<string> RpgLog { get; } = new();
    public string Notice { get; set; } = "";

    /// <summary>Whether the server marked the player (packet code 174: first byte minus 32 above zero; the flag at 0x27D of the client).</summary>
    public bool Marked { get; set; }
    public string? Disconnected { get; private set; }

    /// <summary>The address the disconnect window offers instead of reconnecting (packet 169, kept at +0x3EC68 and passed to 0x4BADF8).</summary>
    public string UpdateAddress { get; private set; } = "";

    /// <summary>The player's slot 16, set by packet 168 (0x54B2F1 through 0x5284EC); only copied with the player afterwards (0x53CEB2).</summary>
    public bool ServerAnnounced { get; private set; }

    /// <summary>The guarded flag packet 44 sets for the session (0x54A896, 0x545E84; cleared only at start, 0x5456C9), read through 0x545E40.</summary>
    public bool ServerMode { get; private set; }

    private string _mapTarget = "";
    private string _namedLevel = "";

    private int _thingTicks;
    private readonly OverlayReport _pictureReport = new();

    /// <summary>What to tell the server about the pictures the weapons show, the chosen weapon's first.</summary>
    public string PictureReport() => _pictureReport.Write((SelectedWeapon >= 0 && SelectedWeapon < Weapons.Count ? Weapons.Skip(SelectedWeapon).Take(1).Concat(Weapons) : Weapons).Select(weapon => weapon.Thing.Host));

    /// <summary>Every other player tick with a level, tells the server what changed about each thing unless the packet 44 flag holds it back (original 0x541CD4 to 0x541D2D, 0x55A7F8).</summary>
    public void SyncThings()
    {
        if (LevelName.Length == 0 || _thingTicks++ % 2 != 0 || ServerMode) return;
        foreach (OnlineNpc npc in Npcs.Values)
        {
            ThingState state = npc.State();
            npc.Snapshot = ThingChangeSync.Run(npc.Id, false, npc.Snapshot, ThingPropertyWriter.Lines(state), () => state.Packed3, true, text => RequestLevel(3, text));
        }
    }

    /// <summary>Raised with the name and the bytes of a file the server sent.</summary>
    public event Action<string, byte[], int>? FileReceived;

    private FileRequests? _fileRequests;

    private FileRequests Requests => _fileRequests ??= new FileRequests(WireValues.FileName, name => RequestLevel(23, name), name => RequestLevel(34, WireValues.Text((uint)FileStamps.Get(Path.Combine(FileFolder, name))) + name));

    /// <summary>The folder of held files, whose times are sent before a name when a newer copy is asked for (original 0x547CC4, 0x504954, 0x56B518).</summary>
    public string FileFolder { get; set; } = "";

    /// <summary>Queues a request for a missing file (original 0x545F58).</summary>
    public void AskFile(string name) => Requests.Want(name);

    /// <summary>A requested file arrived, was current or is missing (original 0x54617C).</summary>
    public void FileDone(string name) => Requests.Arrived(name);

    /// <summary>Asks the server for a newer copy of a held file (code 34, original 0x546078).</summary>
    public void RenewFile(string name) => Requests.Update(name);

    /// <summary>Raised after anything changed.</summary>
    public event Action? Changed;

    /// <summary>Takes one unpacked packet: lines each opening with a code and ending with a line break, except a raw record whose length the line before it gave.</summary>
    public void Receive(byte[] packet)
    {
        int at = 0;
        while (at < packet.Length)
        {
            int end;
            if (rawLength > 0)
            {
                end = Math.Min(packet.Length, at + rawLength);
                rawLength = 0;
                Line(packet, at, end > at && packet[end - 1] == 10 ? end - 1 : end);
            }
            else
            {
                end = Array.IndexOf(packet, (byte)10, at);
                if (end < 0) end = packet.Length;
                Line(packet, at, end);
                end++;
            }
            at = end;
        }
        Changed?.Invoke();
    }

    /// <summary>The accounts whose private messages are refused (ignoredaccounts.txt).</summary>
    public HashSet<string> IgnoredAccounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the player is ignored, by choice here or by account.</summary>
    public bool Refuses(OnlinePlayer player) => player.Ignored || player.Account.Length > 0 && IgnoredAccounts.Contains(player.Account);

    /// <summary>The accounts listed under Buddies (buddyaccounts.txt).</summary>
    public HashSet<string> BuddyAccounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Profiles the server sent and not yet shown, the account first.</summary>
    public Queue<List<string>> Profiles { get; } = new();

    /// <summary>The server's message of the day, until it is shown (packet 41, original 0x54A599).</summary>
    public string? ServerMessage { get; set; }

    /// <summary>The picture file the server asks the view to be saved as, until it is (packet 184, original 0x54B7CF).</summary>
    public string? Snapshot { get; set; }

    /// <summary>The ticks left for which a refused warp is announced (packet 15, original 0x549A0C, counted down at 0x53CD4F).</summary>
    public int LoadFailed { get; set; }

    /// <summary>Whether the server declared either of its two special world modes (packets 176 and 177, original 0x54B5CD and 0x54B5E0).</summary>
    public bool SpecialWorld { get; private set; }

    /// <summary>A text the server wants shown in the sign box, until it is (packet 153, original 0x54B04F).</summary>
    public string? ServerSign { get; set; }

    /// <summary>A text with the player's message codes replaced, as a gani actor's chat is (original 0x55D7D0 called at 0x5711B5).</summary>
    public string PlayerCodes(string text)
    {
        OnlineNpc reader = new();
        Compile(reader, bindOnly: true);
        return reader.Host.Replaced(text);
    }

    /// <summary>A sign's text as it opens: message codes replaced, then "#b" broken into lines (original 0x52C0A0).</summary>
    public string SignWords(string text)
    {
        OnlineNpc reader = new();
        Compile(reader, bindOnly: true);
        return reader.Host.Replaced(text).Replace("#b", ((char)10).ToString());
    }

    /// <summary>The server the player is to be moved to, until the move is made (packet 178, original 0x54B5F3).</summary>
    public (string Name, string Address, int Port)? Transfer { get; set; }

    /// <summary>Whether the server put the player in ghost mode (packet 170, original 0x54B315).</summary>
    public bool Ghost { get; private set; }

    /// <summary>The words written at the player while in ghost mode (packet 173, original 0x54B50F).</summary>
    public string GhostText { get; private set; } = "";

    /// <summary>The player list statuses: three until the server sends its own (packet 180, original 0x4D1A04 and 0x4D2068).</summary>
    public string[] StatusNames { get; private set; } = { "Online", "Away", "DND" };

    /// <summary>Called for each private message that is kept.</summary>
    public Action<OnlinePlayer, string>? Told { get; set; }

    private static List<string> ProfileLinesOf(string body)
    {
        List<string> lines = new();
        for (int at = 0, length; at < body.Length; at += 1 + length)
        {
            length = Math.Clamp(body[at] - 32, 0, body.Length - at - 1);
            lines.Add(body.Substring(at + 1, length).Trim());
        }
        return lines;
    }

    private List<string> _staffTags = new();

    /// <summary>Whether the nickname, from after its opening bracket when it has one, starts with a staff entry the server sent (packet 47, original 0x4CFC04).</summary>
    public bool IsStaff(string name) => name[(name.IndexOf('(') + 1)..] is var tag && _staffTags.Any(entry => entry.Length > 0 && tag.StartsWith(entry, StringComparison.Ordinal));

    /// <summary>The accounts the server is asked to mute (mutedaccounts.txt).</summary>
    public HashSet<string> MutedAccounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mutes or unmutes a player, telling the server when that changes (code 0x2B, original 0x548C04).</summary>
    public void Mute(OnlinePlayer player, bool muted)
    {
        if (player.Muted == muted) return;
        player.Muted = muted;
        FlagReports.Enqueue((0x2B, new string(new[] { (char)(32 + (player.Id >> 7)), (char)(32 + (player.Id & 0x7F)), muted ? '!' : ' ' })));
    }

    private static bool IgnoredNotice(string text)
    {
        int prefix = text.StartsWith('"') ? text.IndexOf("\",", StringComparison.Ordinal) : -1;
        return (prefix < 0 ? text : text[(prefix + 2)..]) == "\"Your messages are ignored.\"";
    }

    private void Line(byte[] packet, int from, int to)
    {
        if (to <= from) return;
        int code = packet[from] - Base;
        byte[] body = packet[(from + 1)..to];
        if (code is 1 or 2 or 4 or 39 && _namedLevel.Length == 0) return;
        if (_receiving is { } filled && code is 1 or 5)
        {
            if (code == 1 && NwLevelReader.Read(new StringReader("GLEVNW01\nLINK " + Text(body) + "\n")) is { } held) Kept(_heldLinks, filled).AddRange(held.Links);
            if (code == 5 && LevelPackets.Sign(Text(body), SignText.Decode) is { } heldSign) Kept(_heldSigns, filled).Add(heldSign);
            return;
        }
        if (_receiving is { } changed && code == 0 && Boards.TryGetValue(changed, out ushort[]? changedTiles)) BoardUpdates.Apply(changedTiles, Encoding.Latin1.GetString(body));
        if (_receiving is { } itemLevel && code is 22 or 23) { Kept(_heldItems, itemLevel).Add(packet[from..to]); return; }
        if (_receiving is { } baddyLevel && code == 2) { Kept(_heldBaddies, baddyLevel).Add(body); return; }
        if (_receiving is not null && code == 0) return;
        if (code is 11 or 12 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 27 or 32 or 36 or 38 or 40 or 46 or 48 or 175 && !LevelName.Equals(_namedLevel, StringComparison.OrdinalIgnoreCase)) return;
        switch (code)
        {
            case 3: Thing(body); break;
            case 39: if (Text(body).Length == 5 && (_receiving ?? LevelName) is { Length: > 0 } timed) LevelTimes[timed] = Text(body); break;
            case 33: Reach(3); if (!Ghost) Weapon(body); break;
            case 34: Weapons.RemoveAll(weapon => weapon.Name == Text(body)); SelectWeapon(Weapons.Count - 1); break;
            case 1: if (NwLevelReader.Read(new StringReader("GLEVNW01\nLINK " + Text(body) + "\n")) is { } linked) { Links.AddRange(linked.Links); Kept(_heldLinks, LevelName).AddRange(linked.Links); } break;
            case 5: if (LevelPackets.Sign(Text(body), SignText.Decode) is { } sign) { Signs.Add(sign); Kept(_heldSigns, LevelName).Add(sign); } break;
            case 6: _receiving = null; if (Text(body).EndsWith(".gmap", StringComparison.OrdinalIgnoreCase) && Text(body).Equals(LevelName, StringComparison.OrdinalIgnoreCase)) break; _namedLevel = Text(body); if (!ServerMode) _mapTarget = Text(body); if (_askedLevels.Contains(Text(body)) && !Text(body).Equals(LevelName, StringComparison.OrdinalIgnoreCase) && !Text(body).Equals(_warping?.Level, StringComparison.OrdinalIgnoreCase) && _mapArrival is null) { _receiving = Text(body); break; } if (_mapArrival is { } entering) { _mapArrival = null; entering(); } if (_warping is { } coming && coming.Level.Equals(Text(body), StringComparison.OrdinalIgnoreCase)) Arrive(); _snapshotDue |= LevelName.Length == 0 || OnMap(Text(body)) * OnMap(LevelName) < 0; LevelName = Text(body); HasBoard = false; Focus = null; NoKilling = false; Others.Clear(); Npcs.Clear(); Links.Clear(); Signs.Clear(); Items.Clear(); Horses.Clear(); Shots.Clear(); OpenChests.Clear(); Bombs.Clear(); Flames.Clear(); Baddies.Clear(); _refreshing = false; if (Boards.TryGetValue(LevelName, out ushort[]? heldTiles)) { heldTiles.CopyTo(Tiles, 0); (HasBoard, _refreshing) = (true, true); Links.AddRange(Kept(_heldLinks, LevelName)); Signs.AddRange(Kept(_heldSigns, LevelName)); } break;
            case 100: rawLength = Number(body, 3); break;
            case 101:
                Fill(body);
                foreach (OnlineWeapon control in Weapons.Where(weapon => weapon.Name == "Control-NPC").ToList()) control.Thing.Host.Raise("playerenters");
                break;
            case 102: Received(body); break;
            case 30: case 45: FileDone(Text(body)); break;
            case 68: (_largeName, _large) = (Text(body), new MemoryStream()); break;
            case 69:
                if (Text(body) == _largeName) { FileDone(_largeName); FileReceived?.Invoke(_largeName, _large.ToArray(), _largeStamp); (_largeName, _large) = ("", new MemoryStream()); }
                break;
            case 175: if (HasBoard && body.Length >= 2) Shot(body); break;
            case 9: Reach(1); Properties(Self, body, Carrier, SpecialWorld); break;
            case 28: case 43: Reach(code == 28 ? 2 : 3); if (code == 28) ServerFlag(Text(body), true); else if (body.Length > 0) GiveBuiltIn(body[0] - 32); break;
            case 31: ServerFlag(Text(body), false); break;
            case 35: if (body.Length > 0) Alerts.Enqueue(Alpaxis.Forge.Engine.Script.LineMarks.ToLines(Text(body))); break;
            case 0: Leading = false; if (HasBoard) BoardUpdates.Apply(Tiles, Encoding.Latin1.GetString(body)); break;
            case 48:
                if (!HasBoard || body.Length < 2) break;
                _actor = Number(body, 2);
                try { Acted(Encoding.Latin1.GetString(body, 2, body.Length - 2)); }
                finally { _actor = -1; }
                break;
            case 185: if (MapWidth > 0) HeightPacket.Handle(Encoding.Latin1.GetString(body), MapHeights && _mapTarget.EndsWith(".gmap", StringComparison.OrdinalIgnoreCase), MapWidth, MapNames.Length / MapWidth, cell => MapNames[cell] is { Length: > 0 } named ? named : null, (named, x, y) => x is >= 0 and < 9 && y is >= 0 and < 9 && LevelHeights.TryGetValue(named, out double[]? held) ? held[y * 9 + x] : 0, (named, x, y, value) => { if (x is >= 0 and < 9 && y is >= 0 and < 9) (LevelHeights.TryGetValue(named, out double[]? held) ? held : LevelHeights[named] = new double[81])[y * 9 + x] = value; }, (_, _, _, _, _) => HeightsChanged = true); break;
            case 186: if (MapWidth > 0) BoardRectanglePacket.HandleCell(Encoding.Latin1.GetString(body), MapWidth, MapNames.Length / MapWidth, cell => MapNames[cell] is { Length: > 0 } named && Boards.ContainsKey(named) ? named : null, (named, left, top, rows) => { if (named.Equals(LevelName, StringComparison.OrdinalIgnoreCase)) { Patch(left, top, rows); Tiles.CopyTo(Boards[named], 0); } else Patch(Boards[named], left, top, rows); }); break;
            case 7: BoardRectanglePacket.Handle(Encoding.Latin1.GetString(body), HasBoard, Patch); break;
            case 8: Other(body); break;
            case 14: Leading = false; _namedLevel = ""; if (!ServerMode) _mapTarget = ""; Warp(body); break;
            case 13: if (!IgnoreToalls()) Say(body); break;
            case 40: HurtByPlayer(body); break;
            case 16: Disconnected = Text(body); break;
            case 44: ServerMode = true; break;
            case 168: ServerAnnounced = true; break;
            case 169: UpdateAddress = Text(body); break;
            case 17:
                if (SpecialWorld || body.Length < 3) break;
                (double X, double Y) place = ((body[0] - Base) / 2.0, (body[1] - Base) / 2.0);
                int look = body[2] - Base;
                string coat = Text(body[3..]);
                Horses.RemoveAll(horse => (horse.X, horse.Y) == place);
                HorseBushes[place] = Math.Clamp(look >> 2, 0, 5);
                Horses.Add((place.X, place.Y, look & 3, coat.Length > 0 && WireValues.NameWithoutExtension(coat) == coat ? coat + ".gif" : coat));
                break;
            case 18:
                if (!SpecialWorld && body.Length >= 2) Horses.RemoveAll(horse => (horse.X, horse.Y) == ((body[0] - Base) / 2.0, (body[1] - Base) / 2.0));
                break;
            case 184: if (Path.GetExtension(Text(body)) == ".png") Snapshot = WireValues.FileName(Text(body)); break;
            case 15: LoadFailed = 40; break;
            case 154: if (!SpecialWorld) Frozen = 600; break;
            case 155: if (!SpecialWorld) Frozen = 0; break;
            case 176: case 177: SpecialWorld = true; break;
            case 24: MoveNpc(body); break;
            case 150: DeleteNpc(body); break;
            case 156: _mapTarget = Text(body); if (Text(body).EndsWith(".gmap", StringComparison.Ordinal)) BigMap = Text(body); break;
            case 151: foreach (int id in Npcs.Keys.Where(key => key is >= 1 and < 1000).ToList()) Npcs.Remove(id); break;
            case 153: (ServerSign, Run) = (SignWords(Text(body)), 0); break;
            case 178:
            {
                List<string> fields = TilesetList.Fields(Text(body)).ToList();
                if (fields.Count >= 4 && int.TryParse(fields[3], out int port) && port is > 0 and < 65536) Transfer = (fields[1], fields[2], port);
                break;
            }
            case 170:
                if (body.Length == 0) break;
                if (Ghost && body[0] <= Base) HudParts = 0x7FF;
                Ghost = body[0] > Base;
                break;
            case 173: GhostText = Text(body); break;
            case 32: if (body.Length >= 2 && Others.TryGetValue(Number(body, 2), out OnlinePlayer? shower)) OverlayMessage.Apply(Text(body[2..]), 0, 0, shower, shower.Overlays, 0, (overlay, name) => shower.OverlayPictures[overlay] = name, _ => { }); break;
            case 166: if (body.Length >= 3 && Npcs.TryGetValue(Number(body, 3), out OnlineNpc? presenter)) OverlayMessage.Apply(Text(body[3..]), 0, 0, presenter, presenter.Overlays, 0, (overlay, name) => presenter.OverlayPictures[overlay] = name, _ => { }); break;
            case 171: if (Text(body).Split(',') is { Length: >= 2 } named) SetMap(named[0], named[1]); break;
            case 172: if (Text(body).Split(',') is { Length: >= 2 } corner) SetMiniMap(corner[0], corner[1]); break;
            case 25: if (body.Length >= 1 && body[0] - Base is >= 0 and <= 1) CloseOrder = body[0] - Base; break;
            case 181: if (body.Length >= 3 && Others.TryGetValue(Number(body, 2), out OnlinePlayer? veiled)) veiled.Unlisted = body[2] > Base; break;
            case 49:
                Leading = false;
                if (body.Length <= 5) break;
                if (!Text(body[5..]).EndsWith(".gmap", StringComparison.OrdinalIgnoreCase)) Warp(new[] { body[0], body[1] }.Concat(body[5..]).ToArray());
                else
                {
                    (double x, double y, int column, int row, string map) = ((body[0] - Base) / 2.0, (body[1] - Base) / 2.0, Math.Max(0, body[3] - Base), Math.Max(0, body[4] - Base), Text(body[5..]));
                    _namedLevel = "";
                    if (!ServerMode) _mapTarget = "";
                    Respawn = (WireValues.FileName(map), x, y, Respawn?.Facing ?? Self.Direction);
                    _mapArrival = () => { ((Self.X, Self.Y, Self.GridX, Self.GridY), BigMap) = ((x, y, column, row), map); _namedLevel = map; if (!ServerMode) _mapTarget = map; };
                    if (map.Equals(BigMap, StringComparison.OrdinalIgnoreCase) && (column, row) == (Self.GridX, Self.GridY)) { _mapArrival(); _mapArrival = null; }
                }
                break;
            case 165: Stepped(body); break;
            case 41: if (body.Length > 0) ServerMessage = Alpaxis.Forge.Engine.Script.LineMarks.ToLines(Text(body)); break;
            case 75: Profiles.Enqueue(ProfileLinesOf(Text(body))); break;
            case 180: StatusNames = Text(body).Split(','); break;
            case 47: _staffTags = TilesetList.Fields(Text(body)); break;
            case 37: if (body.Length >= 2 && Others.TryGetValue(Number(body, 2), out OnlinePlayer? sender) && !IgnoredNotice(Text(body[2..])))
                {
                    if (!Refuses(sender))
                    {
                        sender.Messages.Enqueue(Text(body[2..]));
                        Told?.Invoke(sender, Text(body[2..]));
                    }
                    else FlagReports.Enqueue((0x1C, new string(new[] { ' ', '!', (char)(32 + (sender.Id >> 7)), (char)(32 + (sender.Id & 0x7F)) }) + "\"Your messages are ignored.\""));
                }
                break;
            case 174: Marked = body.Length > 0 && body[0] - 32 > 0; break;
            case 179: RpgLog.Add(Text(body)); break;
            case 21: if (body.Length >= 2 && Others.TryGetValue(Number(body, 2), out OnlinePlayer? thrower) && thrower.Carried >= 0) Thrown.Enqueue((thrower, 0, 0)); break;
            case 4: if (body.Length >= 3 && body[0] > 32) OpenChests.Add((body[1] - 32, body[2] - 32)); break;
            case 11: if (body.Length >= 6) BombDrop.Make((body[2] - 32) / 2.0, (body[3] - 32) / 2.0, body[4] - 32 & 7, body[5] - 32, false, InWater, (_, _) => Splashes++, (_, _, _) => BombSounds++, Bombs.Add, false, (_, _) => { }); break;
            case 19: if (body.Length >= 7) OtherShot(body[2..], Number(body, 2)); break;
            case 10: Leading |= LevelName.Equals(_namedLevel, StringComparison.OrdinalIgnoreCase); break;
            case 38: if (body.Length >= 2) (_slideX, _slideY) = ((body[0] - 32) / 16.0 - 4, (body[1] - 32) / 16.0 - 4); break;
            case 20: if (body.Length >= 3 && Others.TryGetValue(Number(body, 2), out OnlinePlayer? firer) && (firer.Level.Length == 0 || firer.Level == LevelName)) Beam(firer, (body[2] - 32) / 8); break;
            case 27: if (body.Length >= 4 && Leading) OtherHit(body[0] - 32, body[3] - 32, (body[1] - 96) / 16.0, (body[2] - 96) / 16.0); break;
            case 12: if (body.Length >= 2) { double left = (body[0] - 32) / 2.0, top = (body[1] - 32) / 2.0; Bombs.RemoveAll(bomb => bomb.X == left && bomb.Y == top); } break;
            case 36: if (body.Length >= 6) ExplosionPacket.Handle(Text(body)[2..], null, true, _ => { }, (file, _, _) => Detonations.Enqueue(file), (radius, power, left, top, _) => Explode(radius, left, top, power, Number(body, 2))); break;
            case 2: if (body.Length >= 1) Baddy(body[0] - 32, Text(body)[1..]); break;
            case 22: LaidItemPacket.Handle(Text(body), false, true, (item, x, y) => { Items.Add(new DroppedItem { Kind = DroppedItems.EffectOfKind[item], Timer = 0xA4, X = x, Y = y }); return null; }, (_, _, _) => ItemSounds++, (_, _) => { }); break;
            case 46: HurtFromServer(body); break;
            case 42: if (body.Length >= 4) ServerTime = ((body[0] - 32) << 21) + ((body[1] - 32) << 14) + ((body[2] - 32) << 7) + (body[3] - 32); break;
            case 23: if (body.Length >= 2) { double left = (body[0] - 32) / 2.0, top = (body[1] - 32) / 2.0; Items.RemoveAll(item => item.X == left && item.Y == top); } break;
            case 29: if (body.Length >= 3) Others.Remove(Number(body, 3)); break;
        }
    }

    private void Fill(byte[] body)
    {
        if (body.Length < Tiles.Length * 2) return;
        if (_receiving is { } answered)
        {
            ushort[] tiles = new ushort[Tiles.Length];
            for (int at = 0; at < tiles.Length; at++) tiles[at] = (ushort)(body[at * 2] | body[at * 2 + 1] << 8);
            Boards[answered] = tiles;
            Kept(_heldLinks, answered).Clear();
            Kept(_heldSigns, answered).Clear();
            Kept(_heldBaddies, answered).Clear();
            Kept(_heldItems, answered).Clear();
            if (answered.Equals(_crossing, StringComparison.OrdinalIgnoreCase)) Cross(answered);
            return;
        }
        for (int at = 0; at < Tiles.Length; at++) Tiles[at] = (ushort)(body[at * 2] | body[at * 2 + 1] << 8);
        HasBoard = true;
        if (LevelName.Length > 0) Boards[LevelName] = (ushort[])Tiles.Clone();
        if (_refreshing)
        {
            Links.Clear();
            Signs.Clear();
            Kept(_heldLinks, LevelName).Clear();
            Kept(_heldSigns, LevelName).Clear();
            _refreshing = false;
        }
        AskAround();
        Reach(5);
        Stage = 6;
    }

    private void Received(byte[] body)
    {
        if (body.Length < 6) return;
        int length = Math.Max(0, body[5] - Base), stamp = unchecked((body[0] - Base << 28) + (body[1] - Base << 21) + (body[2] - Base << 14) + (body[3] - Base << 7) + body[4] - Base);
        if (6 + length > body.Length) return;
        string name = Encoding.Latin1.GetString(body, 6, length);
        if (length > 0 && WireValues.NameWithoutExtension(name) == name) name += ".gif";
        if (name == _largeName)
        {
            _largeStamp = stamp;
            _large.Write(body, 6 + length, body.Length - 6 - length);
        }
        else { FileDone(name); FileReceived?.Invoke(name, body[(6 + length)..], stamp); }
    }

    private string _largeName = "";
    private MemoryStream _large = new();
    private int _largeStamp;

    private void Thing(byte[] body)
    {
        if (body.Length < 3) return;
        int id = Number(body, 3);
        if (id <= 0) return;
        if (!Npcs.TryGetValue(id, out OnlineNpc? npc)) Npcs[id] = npc = new OnlineNpc { Id = id };
        else if (id >= 1000 && !SpecialWorld)
            foreach (OnlinePlayer rider in Others.Values.Where(player => player.Carrier == npc).ToList())
            {
                npc.Riders.Remove(rider);
                (rider.Carrier, rider.Carried, rider.Gani) = (null, -1, "idle");
            }
        if (id >= 1000) npc.Level = LevelName;
        ThingProperties(npc, body, 3);
        if (npc.Snapshot is null && !ServerMode) npc.Snapshot = ThingPropertyWriter.Lines(npc.State());
        foreach (OnlinePlayer waiting in Others.Values.Where(player => player.Carrier is null && player.RememberedCarrier == id).ToList())
        {
            (waiting.Carrier, waiting.CarryOffset) = (npc, (waiting.X, waiting.Y));
            if (npc.Column is { } column) waiting.GridX = column;
            if (npc.Row is { } row) waiting.GridY = row;
            npc.Riders.Add(waiting);
            (waiting.X, waiting.Y) = (npc.X + waiting.CarryOffset.X, npc.Y + waiting.CarryOffset.Y);
        }
    }

    /// <summary>A weapon given by code 33: the length of its name, the name, then a thing's properties whose first holds its picture (original 0x541570); names starting with a minus are hidden from the choice.</summary>
    private void Weapon(byte[] body)
    {
        if (body.Length < 1) return;
        int length = body[0] - Base;
        if (length < 0 || body.Length < length + 1) return;
        string name = Encoding.Latin1.GetString(body, 1, length);
        OnlineWeapon weapon = Weapons.Find(known => known.Name == name) ?? new OnlineWeapon { Name = name };
        if (!Weapons.Contains(weapon)) Weapons.Add(weapon);
        OnlineNpc scratch = new();
        _arming = scratch;
        ThingProperties(scratch, body, length + 1);
        _arming = null;
        (weapon.Image, weapon.Thing) = (scratch.Image, scratch);
        SelectWeapon(Weapons.Count - 1);
        if (SelectedSword < 0) SelectedSword = SelectedWeapon;
    }

    /// <summary>A script's assignment to selectedweapon or selectedsword; places outside the list are ignored (0x4F7488, 0x4F7430).</summary>
    public void AssignWeapon(bool sword, double place)
    {
        int at = ScriptMath.Round(place);
        if (at < 0 || at >= Weapons.Count) return;
        if (sword) SelectedSword = at;
        if (!sword || SelectedWeapon < 0) SelectWeapon(at);
        if (SelectedSword < 0) SelectedSword = SelectedWeapon;
    }

    /// <summary>Chooses the first weapon from the place on, wrapping round, whose name does not start with a minus; when every one does, the place itself (original 0x5380A4).</summary>
    public void SelectWeapon(int from)
    {
        SelectedWeapon = from;
        if (from < 0 || Weapons.Count == 0) return;
        for (int step = 0; step < Weapons.Count; step++)
        {
            int at = (from + step) % Weapons.Count;
            if (Weapons[at].Name.Length == 0 || Weapons[at].Name[0] != '-')
            {
                SelectedWeapon = at;
                return;
            }
        }
        SelectedWeapon = from;
    }

    private void ThingProperties(OnlineNpc npc, byte[] body, int at)
    {
        (double fromX, double fromY) = (npc.X, npc.Y);
        int Next() => at < body.Length ? body[at++] - Base : 0;
        string Counted()
        {
            int length = Math.Clamp(Next(), 0, body.Length - at);
            at += length;
            return Encoding.Latin1.GetString(body, at - length, length);
        }
        List<int> told = new();
        while (at < body.Length)
        {
            int property = Next();
            told.Add(property);
            switch (property)
            {
                case 0: { int length = Math.Clamp(Next(), 0, body.Length - at); string image = Encoding.Latin1.GetString(body, at, length); at += length; npc.Image = image.Length > 0 && !image.Contains('.') && image != "#c#" ? image + ".gif" : image; break; }
                case 1: { int length = Math.Clamp(Next() << 7 | Next(), 0, body.Length - at); npc.Script = Encoding.Latin1.GetString(body, at, length); at += length; npc.MarkZone(); Compile(npc); break; }
                case 2: npc.X = Next() / 2.0; break;
                case 3: npc.Y = Next() / 2.0; break;
                case 13:
                {
                    int flags = Next();
                    npc.ShowBits = flags;
                    npc.Host.ServerShows((flags & 1) != 0);
                    if ((flags & 6) != 0) npc.Host.Npc.Layer = (flags & 4) != 0 ? -1 : 1;
                    else if ((flags & 0x20) == 0) npc.Host.Npc.Layer = 0;
                    break;
                }
                case 14: { int blocking = Next(); npc.BlockBits = blocking; bool passable = (blocking & 1) != 0; if (!npc.Host.Npc.LocalChange) npc.Host.Npc.NotBlocking = passable; break; }
                case 4: { int before = npc.Host.HalfHearts; npc.Host.HalfHearts = Next(); if (SpecialWorld) break; if (npc.Host.Figure is { } hurt) { if (npc.Host.HalfHearts > 0) (hurt.HeartTicks, hurt.HalfHearts) = (60, npc.Host.HalfHearts); } else if (npc.Host.HalfHearts != before) npc.Host.Counter = (5, npc.Host.HalfHearts / 2.0, 20); break; }
                case 5: { int before = npc.Host.Rupees; npc.Host.Rupees = Next() << 14 | Next() << 7 | Next(); if (npc.Host.Rupees != before) npc.Host.Counter = (0, npc.Host.Rupees, 20); break; }
                case 6: { int before = npc.Host.Darts; npc.Host.Darts = Next(); if (npc.Host.Darts != before) npc.Host.Counter = (4, npc.Host.Darts, 20); break; }
                case 7: { int before = npc.Host.Bombs; npc.Host.Bombs = Next(); if (npc.Host.Bombs != before) npc.Host.Counter = (3, npc.Host.Bombs, 20); break; }
                case 8: npc.Host.GlovePower = Next(); break;
                case 33: npc.Host.Alignment = Next(); break;
                case 9: npc.Host.BombPower = Next(); break;
                case 41: npc.Column = Next(); foreach (OnlinePlayer rider in npc.Riders) rider.GridX = npc.Column.Value; break;
                case 42: npc.Row = Next(); foreach (OnlinePlayer rider in npc.Riders) rider.GridY = npc.Row.Value; break;
                case 43: { int height = Next() - 50; npc.Host.KeptHeight = height is >= -50 and <= 170 ? height : null; break; }
                case 21: { string horse = Counted(); npc.Horse = horse.Length > 0 ? horse : null; break; }
                case (>= 36 and <= 40) or (>= 44 and <= 47) or (>= 53 and <= 73): npc.Parameters[property <= 40 ? property - 0x24 + 1 : property <= 47 ? property - 0x2C + 6 : property - 0x35 + 10] = Counted(); break;
                case 10: { int power = Next(); npc.Host.SwordPower = power >= 10 ? power - 30 : power; npc.Sword = power >= 10 ? Counted() : power is >= 1 and <= 4 ? $"sword{power}.png" : ""; break; }
                case 11: { int power = Next(); npc.Host.ShieldPower = power >= 10 ? power - 10 : power; npc.Shield = power >= 10 ? Counted() : power is >= 1 and <= 3 ? $"shield{power}.png" : ""; break; }
                case 12: { string animation = Counted(); int comma = animation.IndexOf(','); (npc.Animation, npc.AnimationParameters) = comma < 0 ? (animation, "") : (animation[..comma], animation[(comma + 1)..]); break; }
                case 35: npc.Body = Counted(); break;
                case >= 23 and <= 32: { int saved = body[at - 1] - Base - 23; npc.Host.Saves[saved] = Next(); break; }
                case 15: { string said = Counted(); (npc.Host.Message, npc.Host.MessageTicks) = (said, said.Length > 0 ? 61 : 0); break; }
                case 18: { int value = Next(); npc.HeldFrame = value >> 2; npc.Host.Facing = value & 3; if (npc.Host.Figure is { Gani: "def" } figure && value >> 2 < (AnimationFrames?.Invoke("def") ?? int.MaxValue)) figure.Step = value >> 2; break; }
                case 16: npc.Host.HurtWay = ((Next() - 32) / 32.0, (Next() - 32) / 32.0); break;
                case 17: at += 3; break;
                case 19: npc.Colors = new[] { Next(), Next(), Next(), Next(), Next() }; break;
                case 20: { int length = Math.Clamp(Next(), 0, body.Length - at); npc.Nickname = Encoding.Latin1.GetString(body, at, length); at += length; break; }
                case 22: { int code = Next(); if (code < 100) { npc.Head = $"head{code}.png"; break; } int length = Math.Clamp(code - 100, 0, body.Length - at); npc.Head = Encoding.Latin1.GetString(body, at, length); at += length; break; }
                case 34: npc.ClipX = Math.Clamp(Next() << 7 | Next(), 0, 0x3E80); npc.ClipY = Math.Clamp(Next() << 7 | Next(), 0, 0x3E80); npc.ClipWidth = Math.Clamp(Next(), 0, 220); npc.ClipHeight = Math.Clamp(Next(), 0, 220); break;
                default: at = body.Length; break;
            }
        }
        npc.Dress();
        if (npc != _arming && !npc.Host.Npc.Destroyed && !SpecialWorld && HasBoard && (npc.X != fromX || npc.Y != fromY) && Covers(npc, Self.X + 1.5, Self.Y + 2))
        {
            npc.Host.Raise("playertouchsme");
            foreach (OnlineNpc other in Weapons.Select(weapon => weapon.Thing).Concat(Npcs.Values.Where(thing => thing != npc)).ToList()) other.Host.Raise("playertouchsother");
        }
        if (npc.Snapshot is { } kept)
        {
            List<string> refreshed = kept.ToList();
            ThingState state = npc.State();
            foreach (int property in told) if (property is >= 0 and < 74 && property < refreshed.Count) refreshed[property] = (char)(property + 32) + ThingPropertyWriter.Write(property, state);
            npc.Snapshot = refreshed;
        }
    }

    /// <summary>The links of the level, one per packet 1 (original 0x548FBD).</summary>
    public List<NwLink> Links { get; } = new();

    /// <summary>The signs of the level, one per packet 5.</summary>
    public List<ServerSign> Signs { get; } = new();

    private static int CarriedSprite(int kind)
    {
        if (kind < 0) return -1;
        int sprite = kind == 0 ? 0x41 : kind == 200 ? 0x42 : kind == 201 ? 0xEF : kind + 0x104;
        return PlayerKind.Known.Contains(sprite) ? sprite : PlayerKind.Known[0];
    }

    /// <summary>Players who threw what they carry (packet 21, original 0x54D2BC), for the client to take.</summary>
    public Queue<(OnlinePlayer Player, int Steps, int BombPower)> Thrown { get; } = new();

    /// <summary>The pairs of looks a thrown thing hides a bomb in, the bomb's power being the row plus one and its picture the first (the table at 0x58EEF8).</summary>
    public static readonly (int First, int Second)[] BombLooks = { (65, 66), (321, 66), (347, 348) };

    /// <summary>Puts down the bomb a thrown thing hid where it landed (original 0x57806D).</summary>
    public void PlantThrownBomb(int power, double x, double y) => PutBomb(power, x, y);

    /// <summary>The things lying on the ground (packets 22 and 23).</summary>
    public List<DroppedItem> Items { get; } = new();

    /// <summary>Items laid since the client last played their sound.</summary>
    public int ItemSounds { get; set; }

    /// <summary>The baddies of the level by their numbers (packet 2).</summary>
    public Dictionary<int, Actor> Baddies { get; } = new();

    /// <summary>A sword swing at the baddies: each one hit takes the damage here and gives the message for the server (code 16: number, the offset in sixteenths from four tiles back, the power; 0x54759C).</summary>
    public List<string> StrikeBaddies(int facing, double x, double y, int power)
    {
        BaddyHits hits = new() { Online = !_offline, IsLevelLeader = Leading, Parried = (sparkX, sparkY) => (SparkTicks, SparkAt) = (4, (sparkX, sparkY)), Heard = Detonations.Enqueue };
        ActorCombat combat = new(hits);
        foreach (Actor baddy in Baddies.Values) combat.Strike(baddy, null!, x, y, facing, power);
        return hits.Messages;
    }

    /// <summary>One tick of the sleeping thing scripts.</summary>
    /// <summary>The frames counted so far (the game's counter at +0x258, raised each frame at 0x53D1FC).</summary>
    public int Frames { get; private set; }

    /// <summary>The ticks since dying, counted to thirty (the player field +0x1DC, 0x53CCE3).</summary>
    public int DeadTicks { get; private set; }

    /// <summary>A key on a dead player twenty-eight ticks after dying revives them, the weapon menu key (game key 9) aside, with hearts by their ap: three below twenty, at most five below forty, else all (original 0x534FAB, 0x529284).</summary>
    public bool Revive(bool menuKey)
    {
        if (menuKey || SpecialWorld || Self.HalfHearts > 0 || DeadTicks < 28) return false;
        Self.HalfHearts = 2 * (Self.Alignment < 20 ? 3 : Self.Alignment < 40 ? Math.Min(5, Self.MaxHearts) : Self.MaxHearts);
        (DeadTicks, Self.NameTicks, Wounded, _hurt, Frames, HurtPower, _slideX, _slideY, _lavaTicks, SparkTicks) = (0, 60, true, 0, 0, 0, 0, 0, 0, -1);
        Array.Clear(KeysDown, 0, 10);
        (Self.Status, Disarmed, Frozen, DefaultMovement, CarryTaken, Unseen) = (Self.Status | 0x10, false, 0, true, true, 0);
        (Mounted, SwordHidden, Run, HudParts, Features) = (null, -1, -1, 0x7FF, 0xFFFF);
        if (Respawn is not { } place)
        {
            Self.Direction = 2;
            if (!_offline) (Self.X, Self.Y, Respawn) = (30.5, 30, (LevelName, 30.5, 30, 2));
            return true;
        }
        if (!_offline && ServerMode) return true;
        Self.Direction = place.Facing;
        if (place.Level == LevelName) (Self.X, Self.Y) = (place.X, place.Y);
        else Warps.Enqueue((place.Level, place.X, place.Y));
        return true;
    }

    private int _lavaTicks;

    /// <summary>Showcharacter things in a sword pose hurt the other showcharacter things their swing reaches, on a tick that is not paused and while the player lives (original 0x53CF07, 0x53DF0C, 0x53DFC8).</summary>
    public void StepCharacterSwords()
    {
        if (Self.HalfHearts <= 0 || PauseShown && (Features & 2) != 0 && !Sparring) return;
        List<OnlineNpc> characters = Here.Where(npc => npc.Host.Npc.IsCharacter && npc.Host.Figure is not null).ToList();
        foreach (OnlineNpc swinger in characters)
        {
            OnlinePlayer figure = swinger.Host.Figure!;
            string pose = figure.Gani.Split(',')[0].Trim();
            int kind = NumberedAnimations.Sprite(pose, figure.Step), poseKind = Array.IndexOf(NumberedAnimations.Names, pose.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? pose[..^5].ToLowerInvariant() : pose.ToLowerInvariant());
            if (kind is < 9 or > 13 || (figure.Status & 0x20) != 0) continue;
            int direction = CharacterFacts.ShownFacing(figure.Direction, false, poseKind >= 0 ? poseKind : null, 0, figure.Step);
            List<SwordTarget> targets = new();
            foreach (OnlineNpc npc in characters)
            {
                SwordTarget target = new() { X = npc.X, Y = npc.Y, Power = npc.Host.HalfHearts / 2.0, Immune = (npc.Host.Figure!.Status & 8) != 0 };
                target.Effect = (x, y) => Heard.Enqueue((LevelSteps.LiftSound(npc.Host.Figure!.Male), x, y));
                target.RunEvent = name =>
                {
                    npc.Host.HalfHearts = (int)Math.Round(target.Power * 2);
                    if (target.Stun > 0 && npc.Host.Figure is { } struck) struck.HeartTicks = target.Stun;
                    npc.Host.Raise(name);
                };
                targets.Add(target);
            }
            SwordCone.Run(SpecialWorld, kind, direction, swinger.X, swinger.Y, swinger.Host.SwordPower / 2.0, targets);
            for (int at = 0; at < characters.Count; at++) if (targets[at].MotionX != 0 || targets[at].MotionY != 0) characters[at].Host.HurtWay = (targets[at].MotionX, targets[at].MotionY);
        }
    }

    /// <summary>The ticks a shield spark shows, -1 when none (original +0x364).</summary>
    public int SparkTicks { get; set; } = -1;
    /// <summary>Where the shield spark shows (original +0x3A0, +0x3A8).</summary>
    public (double X, double Y) SparkAt { get; private set; }

    /// <summary>Standing on lava over a hundred ticks takes half a heart and starts the count again; leaving it, or a shown pause, stops the count (original +0x36C, 0x53DA14, 0x53CE4A).</summary>
    public void Burn(bool onLava)
    {
        if (Self.HalfHearts <= 0) return;
        if (!onLava || PauseShown && (Features & 2) != 0 && !Sparring) { _lavaTicks = 0; return; }
        if (++_lavaTicks <= 100) return;
        _lavaTicks = 0;
        if (Ghost) return;
        (Self.HalfHearts, Wounded) = (Self.HalfHearts - 1, true);
    }

    private bool _snapshotDue;

    /// <summary>The level, place and facing taken on entering the first level, where reviving returns to (the player fields 0x3C0, 0x3B8 and 0x3B0, 0x52E1E3, 0x5294F7).</summary>
    public (string Level, double X, double Y, int Facing)? Respawn { get; private set; }

    public void StepScripts()
    {
        Frames++;
        if (_snapshotDue && LevelName.Length > 0) (Respawn, _snapshotDue) = ((LevelName, Self.X, Self.Y, Self.Direction), false);
        DeadTicks = Self.HalfHearts > 0 ? 0 : Math.Min(30, DeadTicks + 1);
        foreach (OnlineNpc npc in Npcs.Values) npc.Host.Tick();
        foreach (OnlineWeapon weapon in Weapons.ToList()) weapon.Thing.Host.Tick();
        if (_animation is { } shown) { OnOwner(shown); shown.Host.Tick(); }
        Enliven();
        StepProjectiles();
        StepFollowers();
    }

    private readonly Dictionary<object, (string Name, OnlineNpc? Runner)> _animatedObjects = new();

    /// <summary>Gives the script of a named animation; objects' animation scripts run only once set.</summary>
    public Func<string, string>? AnimationScript { get; set; }

    /// <summary>Whether the named animation is CONTINUOUS, which keeps its script from restarting when only its parameters change (original 0x56E615, 0x570441).</summary>
    public Func<string, bool>? AnimationContinuous { get; set; }

    /// <summary>The number of frames of the named animation, or nothing when unknown.</summary>
    public Func<string, int?>? AnimationFrames { get; set; }

    /// <summary>The scripts run for objects' animations, whose pictures are drawn with the objects'.</summary>
    public IEnumerable<OnlineNpc> AnimationsRunning => _animatedObjects.Values.Where(entry => entry.Runner is not null).Select(entry => entry.Runner!);

    /// <summary>Sounds objects' animation scripts play, with the place of the object, so they fade with distance.</summary>
    public Queue<(string Name, double X, double Y)> Heard { get; } = new();

    private void Enliven()
    {
        if (AnimationScript is null) return;
        foreach (OnlineNpc npc in Npcs.Values.ToList()) Enliven(npc, npc.Host.Hidden || npc.Host.Figure is null ? "" : npc.Host.Figure.Gani.Trim().Length > 0 ? npc.Host.Figure.Gani : "idle", () => (npc.X, npc.Y), at => npc.Host.Figure?.Attributes[at] ?? "");
        foreach (OnlinePlayer other in Others.Values.ToList()) Enliven(other, other.Level.Length == 0 || other.Level == LevelName ? other.Gani.Trim().Length > 0 ? other.Gani : "idle" : "", () => (other.X, other.Y), at => other.Attributes[at] ?? "");
        foreach (object gone in _animatedObjects.Keys.Where(owner => owner is OnlineNpc npc ? !Npcs.ContainsValue(npc) : !Others.ContainsValue((OnlinePlayer)owner)).ToList())
        {
            Hush(_animatedObjects[gone].Runner);
            _animatedObjects.Remove(gone);
        }
    }

    private readonly Dictionary<OnlineNpc, HashSet<string>> _looped = new();

    /// <summary>Stops every animation script when this world is left, so they start afresh on return.</summary>
    public void Silence()
    {
        foreach ((string _, OnlineNpc? runner) in _animatedObjects.Values) Hush(runner);
        _animatedObjects.Clear();
    }

    private void Hush(OnlineNpc? runner)
    {
        if (runner is null || !_looped.Remove(runner, out HashSet<string>? sounds)) return;
        foreach (string sound in sounds) Loops.Enqueue((false, sound));
    }

    private void Enliven(object owner, string shown, Func<(double X, double Y)> place, Func<int, string> attributes)
    {
        string name = shown.Split(',', '[')[0].Trim();
        if (_animatedObjects.TryGetValue(owner, out (string Name, OnlineNpc? Runner) known) && known.Name == name)
        {
            string parameters = shown.IndexOf(',') is >= 0 and var at ? shown[(at + 1)..] : "";
            if (known.Runner is { } runner) { (runner.X, runner.Y) = place(); (runner.Host.Facing, runner.Column, runner.Row, runner.Host.Npc.Layer) = owner is OnlinePlayer player ? (player.Direction, player.GridX, player.GridY, 0) : (((OnlineNpc)owner).Host.Facing, ((OnlineNpc)owner).Column, ((OnlineNpc)owner).Row, ((OnlineNpc)owner).Host.Npc.Layer); if (parameters != runner.Host.OwnParameters) { runner.Host.OwnParameters = parameters; if (AnimationContinuous?.Invoke(name) != true) runner.Host.Raise("playerenters"); } runner.Host.Tick(); }
            return;
        }
        Hush(known.Runner);
        string text = name.Length > 0 ? AnimationScript!(name) : "";
        _animatedObjects[owner] = (name, text.Length > 0 ? Start(text, place, attributes, shown.IndexOf(',') is >= 0 and var comma ? shown[(comma + 1)..] : "") : null);
    }

    private OnlineNpc Start(string script, Func<(double X, double Y)> place, Func<int, string> attributes, string parameters = "")
    {
        OnlineNpc runner = new() { Script = script };
        (runner.X, runner.Y) = place();
        Compile(runner, bindOnly: true);
        (runner.Host.Player, runner.Host.Attribute, runner.Host.CommandMask) = (place, attributes, () => 4);
        Func<int, (double X, double Y)?> others = runner.Host.PlayerAt;
        runner.Host.PlayerAt = at => at is -1 or 0 ? place() : others(at);
        runner.Host.PlaySound = sound => Heard.Enqueue((sound, place().X, place().Y));
        runner.Host.Sustain = (start, sound) =>
        {
            if (!_looped.TryGetValue(runner, out HashSet<string>? sounds)) _looped[runner] = sounds = new(StringComparer.OrdinalIgnoreCase);
            if (start) sounds.Add(sound);
            else sounds.Remove(sound);
            Loops.Enqueue((start, sound));
        };
        try
        {
            runner.Host.OwnParameters = parameters;
            if (runner.Host.Compile(script)) runner.Host.Raise("playerenters");
        }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or InvalidOperationException or FormatException) { }
        return runner;
    }

    private void OnOwner(OnlineNpc thing) => (thing.X, thing.Y, thing.Host.Facing, thing.Column, thing.Row, thing.Host.Npc.Layer) = (Self.X, Self.Y, Self.Direction, Self.GridX, Self.GridY, 0);

    private OnlineNpc? _animation;
    private int _animationStarts;
    private string _animated = "";

    /// <summary>Runs the SCRIPT section of the animation the player shows, started afresh with "playerenters" when the animation changes.</summary>
    public void Animate(string name, Func<string, string> script, int starts = 0, string arguments = "")
    {
        if (name.Trim().Length == 0) (name, arguments) = ("idle", "");
        if (name.IndexOf(',') is >= 0 and var comma) (name, arguments) = (name[..comma].Trim(), arguments.Length > 0 ? arguments : name[(comma + 1)..]);
        bool restarted = starts != _animationStarts;
        _animationStarts = starts;
        if (name == _animated)
        {
            if (_animation is { } again && (restarted || arguments != again.Host.OwnParameters && AnimationContinuous?.Invoke(name) != true)) { OnOwner(again); again.Host.OwnParameters = arguments; again.Host.Raise("playerenters", arguments); }
            else if (_animation is { } kept) kept.Host.OwnParameters = arguments;
            return;
        }
        _animated = name;
        string text = script(name);
        _animation = text.Length == 0 ? null : new OnlineNpc { Script = text };
        if (_animation is null) return;
        Compile(_animation);
        _animation.Host.OnAMap = () => OnBigMap || OnTerrainMap;
        OnOwner(_animation);
        _animation.Host.OwnParameters = arguments;
        if (arguments.Length > 0) _animation.Host.Raise("playerenters", arguments);
    }

    /// <summary>The heights that part the kinds of terrain, which animation scripts read and may set (groundheights, original 0x4F1D00; defaults from the exe).</summary>
    public double[] GroundHeights { get; } = { 0, 3, 4, 5, 25, 55, 65 };

    /// <summary>Changes one height sample of a level, by the level's column and row, the sample's place in its sixty-five by sixty-five grid and the new height; kept by the client.</summary>
    public Action<int, int, int, double> EditHeight { get; set; } = (_, _, _, _) => { };

    /// <summary>Sets the heights of a rectangle of samples blended between four given heights, along the rows from the first to the third and the second to the fourth (setz, original 0x582824).</summary>
    public void RaiseTerrain(int x0, int y0, int width, int height, double first, double second, double third, double fourth)
    {
        for (int x = x0; x <= x0 + width; x++)
            for (int y = y0; y <= y0 + height; y++)
            {
                int column = x + 64 >> 6, row = y + 64 >> 6;
                if (column is < 0 or > 2 || row is < 0 or > 2 || x is < 0 or > 64 || y is < 0 or > 64) continue;
                double near = height > 0 ? first + (third - first) * (y - y0) / height : (first + third) / 2;
                double far = height > 0 ? second + (fourth - second) * (y - y0) / height : (second + fourth) / 2;
                double value = width > 0 ? near + (far - near) * (x - x0) / width : (near + far) / 2;
                EditHeight(Corner.Column + column - 1, Corner.Row + row - 1, y * 65 + x, value);
            }
    }

    /// <summary>The objects that follow the player (followplayer).</summary>
    public List<OnlineNpc> Followers { get; } = new();

    private readonly List<(double X, double Y)> _path = new();

    /// <summary>Records the player's places and puts each follower on the place the player was four steps further back than the one before it, nine steps back for the first (original 0x53EC00).</summary>
    private void StepFollowers()
    {
        if (_path.Count == 0 || Math.Abs(Self.X - _path[^1].X) > 0 || Math.Abs(Self.Y - _path[^1].Y) > 0) _path.Add((Self.X, Self.Y));
        if (_path.Count > Followers.Count * 4 + 5) _path.RemoveAt(0);
        for (int at = 0; at < Followers.Count; at++)
        {
            OnlineNpc follower = Followers[at];
            (double x, double y) = _path[Math.Max(0, _path.Count - 9 - 4 * at)];
            (int width, int height) = Extent(follower);
            if (follower.Host.Figure is { } figure)
            {
                (double dx, double dy) = (x - follower.X, y - follower.Y);
                if (dx != 0 || dy != 0)
                {
                    follower.Host.Facing = Math.Abs(dx) > Math.Abs(dy) ? dx < 0 ? 1 : 3 : dy < 0 ? 0 : 2;
                    figure.Gani = "walk";
                }
                else
                {
                    figure.Gani = "idle";
                    if (Self.X == follower.X && Self.Y == follower.Y) follower.Host.Facing = Self.Direction;
                }
                if (InWater(x + 1.5, y + 2.0)) figure.Gani = "swim";
                (follower.X, follower.Y) = (x, y);
            }
            else (follower.X, follower.Y) = (x + 1.5 - width / 32.0, y + 3.0 - height / 16.0);
        }
    }

    /// <summary>The projectiles scripts shot that are still flying.</summary>
    public List<Projectile> Projectiles { get; } = new();

    /// <summary>Another player's shot: the first two characters name the shooter, the rest is the throw message (packet 175, original 0x54B554 and 0x54E558; the shot text is split at a comma).</summary>
    private void Shot(byte[] body)
    {
        int number = (body[0] - 32 << 7) + body[1] - 32;
        OnlinePlayer? shooter = Others.Values.FirstOrDefault(other => other.Id == number);
        SpotPlayer? Spot(OnlinePlayer? player) => player is null ? null : new SpotPlayer(player.Id, 0, 0, 0, player.X, player.Y, 0, 0);
        SpotPlayer local = Spot(Self)!;
        ThrowMessage.Handle(Encoding.Latin1.GetString(body, 2, body.Length - 2), Spot(shooter), local, true, at => Spot(Others.Values.FirstOrDefault(other => other.Id == at)),
            (first, second, name, speed, elevation, heading, height, y, x) => ProjectileLaunch.Make(first, second, name, speed, elevation, heading, height, y, x, Projectiles.Add, _ => { }, null), ",");
    }

    /// <summary>The figures drawn for the flying projectiles, kept in step with them.</summary>
    public Dictionary<Projectile, OnlinePlayer> ProjectileFigures { get; } = new();

    private void ShowProjectile(Projectile shot, double ground)
    {
        if (!ProjectileFigures.TryGetValue(shot, out OnlinePlayer? figure)) ProjectileFigures[shot] = figure = new OnlinePlayer();
        (figure.Gani, figure.Direction, figure.X, figure.Y, figure.HeldFrame) = (shot.FirstName.Split(',')[0].Trim(), shot.Kind, shot.X, shot.Y - (shot.Height - ground), ProjectileStep.Tier(shot.VerticalSpeed));
    }

    /// <summary>Shoots a projectile from a place of this level (the shoot command, original 0x4EF0C8).</summary>
    public Projectile Launch(double x, double y, double z, double angle, double zangle, double power, string gani, string parameters, bool fromWeapon = false)
    {
        Projectile shot = ProjectileLaunch.Make(gani, parameters, NpcScriptHost.ShootParams, power, zangle, angle, z, y, x, Projectiles.Add, _ => { }, null);
        shot.FromLocal = fromWeapon;
        if (!_offline) FlagReports.Enqueue((0x28, ShotMessage.Write(0, gani, parameters, NpcScriptHost.ShootParams, power, zangle, angle, z, y, x)));
        return shot;
    }

    private void StepProjectiles()
    {
        if (Projectiles.Count == 0) return;
        double Ground(double x, double y) => Height(Corner.Column * Board.Size + x, Corner.Row * Board.Size + y);
        OnlineNpc? struck = null;
        StrikeWorld strike = new(false, shot => Ground(shot.X, shot.Y), Corner.Column * Board.Size + Self.X, Corner.Row * Board.Size + Self.Y, Ground(Self.X, Self.Y), true, (x, y) => NoKilling ? null : Others.Values.FirstOrDefault(other => (OnBigMap ? other.GridX * 64 + other.X - Corner.Column * Board.Size : other.Level == Self.Level ? other.X : double.NaN) is var left && (OnBigMap ? other.GridY * 64 + other.Y - Corner.Row * Board.Size : other.Y) is var top && (other.Status & 9) == 0 && left + 0.5 <= x && left + 2.5 >= x && top + 1 <= y && top + 3 >= y) is { } hit ? (hit, Ground(hit.X, hit.Y)) : null,
            (x, y) => Here.FirstOrDefault(thing => !thing.Host.Hidden && Covers(thing, x, y)) is { } hit ? (struck = hit, Ground(hit.X, hit.Y), Extent(hit).Height) is var found ? (found.Item2, found.Item3) : null : null, (x, y) => Blocked(x, y), () => { }, _gravity.Value);
        foreach (Projectile shot in Projectiles.ToList())
        {
            struck = null;
            if (!ProjectileStep.Step(shot, strike))
            {
                ShowProjectile(shot, Ground(shot.X, shot.Y));
                continue;
            }
            Projectiles.Remove(shot);
            ProjectileFigures.Remove(shot);
            Land(shot);
        }
    }

    private void Land(Projectile shot)
    {
        RaiseAction(shot.X + 1.5, shot.Y + 2.0, "projectile", shot.Name);
        string value = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Corner.Column * Board.Size + shot.X + 1.5},{Corner.Row * Board.Size + shot.Y + 2.0},{shot.Name}");
        foreach (OnlineWeapon weapon in Weapons.ToList()) weapon.Thing.Host.Raise("actionprojectile2", value);
    }

    /// <summary>The item key: the chosen weapon's script runs "weaponfired" at the player's place (the item branch of original 0x5366BC); the weapon is centred on the player and faces the player's way in the player's map cell first, as for every event of a weapon (0x55AD0D, 0x55AD91, 0x55ADF7).</summary>
    public void FireWeapon()
    {
        if (Disarmed || SelectedWeapon < 0 || SelectedWeapon >= Weapons.Count) return;
        OnlineNpc thing = Weapons[SelectedWeapon].Thing;
        (int width, int height) = Extent(thing);
        (thing.X, thing.Y, thing.Host.Facing, thing.Column, thing.Row, thing.Host.Npc.Layer) = (Self.X + 1.5 - width / 32.0, Self.Y + 2.0 - height / 32.0, Self.Direction, Self.GridX, Self.GridY, 0);
        thing.Host.Raise(Self.Horse.Length > 0 ? "firedonhorse" : "weaponfired");
    }

    /// <summary>One game tick of the baddies as a player who does not lead the level: dead ones go, the rest take their tick (original 0x5254F0).</summary>
    public void StepBaddies()
    {
        BaddyHits host = new() { Online = !_offline, IsLevelLeader = Leading, Heard = _offline ? Detonations.Enqueue : null };
        if (_offline ? _hero is not null : Leading)
        {
            _hero ??= Hero();
            _hero.SetX(Self.X);
            _hero.SetY(Self.Y);
            ActorMovement movement = new(new Roaming(this), new Roaming(this), _chance);
            host.Moved = actor =>
            {
                movement.Update(actor, _ground, _hero);
                if (!_offline && actor.TakeChanges() is { } changed) FlagReports.Enqueue((15, changed));
            };
        }
        ActorCombat combat = new(host);
        foreach ((int id, Actor baddy) in Baddies.ToList())
            if (baddy.State == 5 && baddy.Step < 0)
            {
                Baddies.Remove(id);
                Detonations.Enqueue("compudead.wav");
                if (Baddies.Count == 0) foreach (OnlineNpc npc in Npcs.Values.ToList()) npc.Host.Raise("compusdied");
            }
            else
            {
                double dx = Self.X + 1.5 - baddy.CenterX, dy = Self.Y + 2.0 - baddy.CenterY;
                if (baddy.CanBeAffected && _hurt == 0 && !Swimming && Self.HalfHearts > 0 && Math.Abs(dx) <= 1.0 && Math.Abs(dy) <= 1.0)
                {
                    Hurt(baddy.Kind == 7 ? 1.0 : 0.5, dx, dy);
                    if (!baddy.NoticeTextPending && baddy.TouchTextPending) (baddy.TouchTextPending, baddy.Text, baddy.TextTimer) = (false, baddy.TouchText, 20);
                }
                combat.Tick(baddy, null, null!, null);
                if (!baddy.Removed) continue;
                Baddies.Remove(id);
                if (Baddies.Count == 0) foreach (OnlineNpc npc in Npcs.Values.ToList()) npc.Host.Raise("compusdied");
            }
    }

    private sealed class BaddyHits : IActorCombatHost
    {
        public List<string> Messages { get; } = new();
        public bool Online { get; init; } = true;
        public Action<Actor>? Moved;
        public bool IsLevelLeader { get; init; }
        public Action<double, double>? Parried;
        public bool NoRebound => Parried is null;
        public void Rebound(double x, double y) => Parried?.Invoke(x, y);
        public Action<string>? Heard;
        public void Sound(string name, double x, double y) => Heard?.Invoke(name);
        private static char Offset(double value) => (char)(32 + (int)Math.Floor((Math.Clamp(value, -4.0, 4.0) + 4.0) * 16.0));
        public void SendHit(int actorId, int power, double x, double y) => Messages.Add($"{(char)(32 + actorId)}{Offset(x)}{Offset(y)}{(char)(32 + power)}");
        public bool CanBeHurt(Player player) => false;
        public void HurtPlayer(Player player, double amount, double x, double y) { }
        public void RaiseEvent(Player player, int kind) { }
        public void Move(Actor actor) => Moved?.Invoke(actor);
    }

    private readonly DelphiRandom _chance = new((uint)Environment.TickCount);
    private readonly Board _ground = new();

    /// <summary>Whether the server has made this player the level's leader, who moves its monsters (packet 10).</summary>
    public bool Leading { get; private set; }
    private Player? _hero;

    private Player Hero() => new(new ProtectedValues(_chance, _ => { }), new Alpaxis.Forge.Engine.Adventure.GameModes(_chance, () => { }));

    /// <summary>Puts the level's own monsters into play, for a level no server runs.</summary>
    public void Populate(IReadOnlyList<NwBaddy> monsters)
    {
        _hero = Hero();
        _hero.SetX(Self.X);
        _hero.SetY(Self.Y);
        foreach (NwBaddy monster in monsters)
        {
            int id = Baddies.Count + 1;
            string Verse(int at) => at < monster.Verses.Count ? monster.Verses[at] : "";
            Baddies[id] = Actor.Create(monster.X, monster.Y, Math.Clamp(monster.Kind, 0, 9), id, Verse(0), Verse(1), Verse(2), "", 0, _hero, Self.Direction, _chance);
        }
    }

    private sealed class Roaming(OnlineWorld world) : IActorHost, ISightSurroundings
    {
        public bool HasLevel => true;
        public bool CanLookUp => false;
        public Character? Find(int id) => null;
        public bool Blocks(double x, double y) => world.Blocked(x, y);
        public bool Blocks(Board level, double x, double y) => world.Blocked(x, y);
        public void Sound(string name, double x, double y) => world.Detonations.Enqueue(name);
        public void Effect(Board level, int kind, double x, double y)
        {
            world.Heard.Enqueue(LevelSteps.EffectSound(kind, x, y));
            world.AddLeaps(kind, x, y);
        }
        public void Launch(Board level, int sprite, double x, double y, int direction, int extra)
        {
            (double dx, double dy) = ArrowLaunch.Rates(direction, 1);
            world.Shots.Add(new ShotThing { Kind = sprite, X = x, Y = y, Dx = dx, Dy = dy, Mode = Math.Max(extra, 0), Bounce = -1 });
            world.Detonations.Enqueue("arrow.wav");
        }
    }

    private void Baddy(int id, string properties)
    {
        if (!Baddies.TryGetValue(id, out Actor? actor))
        {
            Baddies[id] = actor = new Actor { Id = id, TextTimer = -1, NoticeTextPending = true, HitTextPending = true, TouchTextPending = true };
            AddLeaps(0, 30.5, 30.0);
            Heard.Enqueue(LevelSteps.EffectSound(0, 30.5, 30.0));
        }
        (bool dead, int kind) = (false, actor.Kind);
        actor.Apply(properties, () => dead = true);
        if (!dead && kind == 9 && actor.Kind != 9) { AddLeaps(0, actor.X, actor.Y); Heard.Enqueue(LevelSteps.EffectSound(0, actor.X, actor.Y)); }
        if (actor.ImageName.Length == 0) actor.ImageName = BaddyPictures.Of(actor.Kind);
        if (dead) Baddies.Remove(id);
    }

    /// <summary>The corners of the chests the server says are already open (packet 4).</summary>
    public HashSet<(int X, int Y)> OpenChests { get; } = new();

    /// <summary>The bombs lying in the level (packets 11 and 12).</summary>
    public List<DroppedBomb> Bombs { get; } = new();

    /// <summary>Whether a place is water, as the client sees the level.</summary>
    public Func<double, double, bool> InWater { get; set; } = (_, _) => false;

    /// <summary>The height below which terrain worlds show water, as scripts set it (waterheight, original 0x4F74FA).</summary>
    public double WaterHeight { get; set; }

    /// <summary>Bombs that fell in water since the client last played their splash.</summary>
    public int Splashes { get; set; }

    /// <summary>Bombs put down since the client last played their sound.</summary>
    public int BombSounds { get; set; }

    /// <summary>The sounds of bombs gone off and of thing scripts, for the client to play.</summary>
    public Queue<string> Detonations { get; } = new();

    /// <summary>The pieces of explosions now showing, each with its place, shape number, time left, sprite, power, owner and the rise a beam adds to its height spot (original 0x57E83D).</summary>
    public List<(double X, double Y, int Piece, int Left, int Sprite, int Power, int Owner, double Rise)> Flames { get; } = new();

    private static readonly (int X, int Y)[] Ways = { (0, -1), (-1, 0), (0, 1), (1, 0) };

    private void Explode(int reach, double x, double y, int power, int owner = -1)
    {
        foreach ((int piece, int across, int down) in ExplosionShape.Of(reach))
        {
            Flames.Add((x + across, y + down, piece, 11, ExplosionStep.Frame(piece, 11), power, owner, 0));
            NewFlames.Enqueue((x + across, y + down, piece));
            foreach ((double dx, double dy) in new[] { (0.5, 0.5), (1.5, 0.5), (0.5, 1.5), (1.5, 1.5) })
                if (BombAt(x + across + dx, y + down + dy) is { } caught) SetOff(caught);
        }
    }

    private static readonly int[] PieceWays = { 0, 0, 1, 1, 2, 2, 2, 3, 3 };
    private static readonly (double X, double Y)[] FireHands = { (0, -2.5), (-2.5, -0.8), (0, 1.2), (2.5, -0.8) };

    /// <summary>A line of flames from a player's hand in the direction faced (original 0x4EECB0, 0x57EC00).</summary>
    private void Beam(OnlinePlayer from, int length)
    {
        if (length < 1 || length > Board.Size / 2) return;
        (double handX, double handY) = FireHands[from.Direction & 3];
        foreach ((int piece, int across, int down) in BeamShape.Of(from.Direction & 3, length))
        {
            (double x, double y) = (from.X + 0.5 + handX + across, from.Y + 1 + handY + down);
            Flames.Add((x, y, piece, 11, ExplosionStep.Frame(piece, 11), 1, -1, 1));
            NewFlames.Enqueue((x, y, piece));
        }
        Detonations.Enqueue("fire.wav");
    }

    private int _breath = -1;

    /// <summary>The fire breaths the ridden horse holds.</summary>
    public int HorseBombs { get; private set; }

    /// <summary>The power of the bomb the horse ate, which sets how far it breathes.</summary>
    public int HorsePower { get; private set; }

    /// <summary>The ridden horse eats a bomb lying ahead, taking three breaths of its power (original 0x530202, 0x530265).</summary>
    public bool EatBomb(int facing, double x, double y)
    {
        if (HorseBombs > 0) return false;
        double atX = Math.Floor(x + BombReach[facing & 3].X), atY = Math.Floor(y + BombReach[facing & 3].Y);
        int at = Bombs.FindIndex(bomb => atX >= bomb.X - 1 && atX < bomb.X + 3 && atY >= bomb.Y - 1 && atY < bomb.Y + 3);
        if (at < 0) return false;
        (HorseBombs, HorsePower) = (3, Bombs[at].Power);
        Bombs.RemoveAt(at);
        return true;
    }

    /// <summary>Spends a breath of the horse's, if it holds one (original 0x536A70).</summary>
    public bool Breathe()
    {
        if (HorseBombs <= 0 || _breath >= 0) return false;
        (HorseBombs, _breath) = (HorseBombs - 1, 0);
        return true;
    }

    /// <summary>One tick of the breath: a growing line of flames for three ticks for each power up to two, then a pause (original 0x53D5F5). True while it lasts.</summary>
    public bool StepBreath(double x, double y, int facing)
    {
        if (_breath < 0) return false;
        int reach = 3 * Math.Min(HorsePower, 2);
        if (_breath >= reach + 10) _breath = -1;
        else if (++_breath <= reach)
        {
            (Self.X, Self.Y, Self.Direction) = (x, y, facing);
            Beam(Self, _breath);
        }
        return _breath >= 0;
    }

    private static readonly (double X, double Y)[] BombReach = { (1.5, 0.0), (-0.5, 2.0), (1.5, 4.0), (3.5, 2.0) };

    private int _hurt;
    private double _slideX, _slideY;

    /// <summary>The ticks left of being hurt, forty from a hit; walking waits until under thirty.</summary>
    public int HurtTicks => _hurt;
    /// <summary>Whether light effects are on: off while "Don't use Direct3D (lights)" is ticked (original 0x4F2473).</summary>
    public static Func<bool> LightsEnabled { get; set; } = () => true;

    /// <summary>The way a hit knocks the player, also set by the server (packet 38).</summary>
    public (double X, double Y) Knock => (_slideX, _slideY);

    /// <summary>The hearts the last hit took (the player's +0x388).</summary>
    public double HurtPower { get; private set; }

    /// <summary>Whether a hit changed the health since the client last told the server.</summary>
    public bool Wounded { get; set; }

    /// <summary>Whether the player is in water, where nothing hurts.</summary>
    public bool Swimming { get; set; }

    /// <summary>Takes health in hearts and knocks the player the given way, unless already hurt, swimming or dead (original 0x53442C).</summary>
    public void Hurt(double hearts, double x, double y)
    {
        if (Ghost || _hurt > 0 || Swimming || Self.HalfHearts <= 0 || ServerMode && Frozen > 0) return;
        Withdraw();
        Self.HalfHearts = Math.Max(0, Self.HalfHearts - (int)Math.Round(hearts * 2));
        if (x == 0 && y == 0) y = 1;
        double length = Math.Sqrt(x * x + y * y);
        (_hurt, _slideX, _slideY, Wounded) = (40, x / length, y / length, true);
        HurtPower = hearts;
        foreach (OnlineNpc npc in Npcs.Values.Concat(Weapons.Select(weapon => weapon.Thing)).ToList())
        {
            npc.Host.Raise("playerhurt");
            if (Self.HalfHearts == 0) npc.Host.Raise("playerdies");
        }
    }

    /// <summary>One tick of being hurt: the slide, stopped by solid ground (original 0x53DDC0).</summary>
    public void StepHurt(Func<double, double, bool> solid)
    {
        if (_hurt <= 0) return;
        double x = Self.X, y = Self.Y;
        KnockbackSlide.Step(true, true, ref _hurt, ref x, ref y, ref _slideX, ref _slideY, solid, () => { });
        (Self.X, Self.Y) = (x, y);
    }

    /// <summary>The pieces just made, for the client to break the ground under them.</summary>
    public Queue<(double X, double Y, int Piece)> NewFlames { get; } = new();

    /// <summary>The flying pieces' parts for each kind and tick, read from arrays.dat.</summary>
    /// <summary>The sprite entries of arrays.dat, which a snapshot reads an arrow's picture from.</summary>
    public static IReadOnlyList<uint> ShotSprites { get; set; } = Array.Empty<uint>();
    public static IReadOnlyList<IReadOnlyList<IReadOnlyList<int>>> LeapTable { get; set; } = Array.Empty<IReadOnlyList<IReadOnlyList<int>>>();

    /// <summary>The flying pieces in the air: where, which kind and which tick they are on (from minus one; original 0x57F7C0).</summary>
    public List<(double X, double Y, int Kind, int Frame)> Leaps { get; } = new();

    /// <summary>Throws the pieces of a kind from a place in the level.</summary>
    public void AddLeaps(int kind, double x, double y)
    {
        if (kind >= 0 && kind < LeapTable.Count) Leaps.Add((x, y, kind, -1));
    }

    /// <summary>Moves every piece on a tick and drops those past their last (original 0x57F2FC).</summary>
    public void StepLeaps()
    {
        for (int at = Leaps.Count - 1; at >= 0; at--)
        {
            (double x, double y, int kind, int frame) = Leaps[at];
            if (++frame >= LeapTable[kind].Count) Leaps.RemoveAt(at);
            else Leaps[at] = (x, y, kind, frame);
        }
    }

    /// <summary>One step of the explosion pieces, removing the spent ones.</summary>
    /// <summary>Counts every player's name timer down by a tick.</summary>
    public void StepNames()
    {
        foreach (OnlinePlayer player in Others.Values.Append(Self))
        {
            if (player.NameTicks >= 0) player.NameTicks--;
            player.StepHearts();
        }
    }

    public void StepFlames()
    {
        for (int at = Flames.Count - 1; at >= 0; at--)
        {
            (double x, double y, int piece, int left, _, int power, int owner, double rise) = Flames[at];
            Here.FirstOrDefault(npc => npc.Host.Active && Covers(npc, x + 1.0, y + 1.0))?.Host.Raise("exploded");
            ShootBaddy(x + 1.0, y + 1.0, piece <= 1 ? 0 : piece <= 3 ? 1 : piece <= 6 ? 2 : 3, 8, true);
            if (Math.Abs(x + 1.0 - (Self.X + 1.5)) < 1.0 && Math.Abs(y + 1.0 - (Self.Y + 2.0)) < 1.0 && !(NoKilling && !_offline && Others.ContainsKey(owner)))
            {
                (int awayX, int awayY) = Ways[piece == 0 || piece == 1 ? 0 : piece <= 3 ? 1 : piece <= 6 ? 2 : 3];
                Hurt(Flames[at].Power == 3 ? 1.0 : 0.5, awayX, awayY);
                if (Others.TryGetValue(owner, out OnlinePlayer? bomber)) KilledBy(bomber);
            }
            if (--left < 0) Flames.RemoveAt(at);
            else Flames[at] = (x, y, piece, left, ExplosionStep.Frame(piece, left), power, owner, rise);
        }
    }

    /// <summary>The arrows in flight.</summary>
    public List<ShotThing> Shots { get; } = new();
    /// <summary>How many horses the level has, as horsescount reads it.</summary>
    public int HorseCount => Horses.Count;

    /// <summary>Flies each arrow one step and removes those that are over.</summary>
    public void StepShots()
    {
        ShotSteps steps = null!;
        ShotThing flying = null!;
        steps = new()
        {
            Sent = kind =>
            {
                if (!_offline && kind is >= 0x6B and < 0x6F)
                    FlagReports.Enqueue((9, new string(new[] { (char)(32 + (int)Math.Round(flying.X * 2)), (char)(32 + (int)Math.Round(flying.Y * 2)), (char)(32 + kind - 0x6B + 8), (char)(32 + kind), (char)(33 + flying.Mode) })));
            },
            Shut = (x, y) => Blocked(x, y),
            ObjectsStrike = (x, y, direction) => ShootBaddy(x, y, direction, 6, false),
            RulesOn = true, PlayerCanBeHit = true, PlayerX = Self.X, PlayerY = Self.Y, PlayerDirection = Self.Direction, PlayerPower = Self.ShieldPower,
            Defending = Self.Gani is "idle" or "walkslow", HurtPlayer = (amount, x, y) => { Hurt(amount, x, y); steps.PlayerHealth = Self.HalfHearts / 2.0; },
            KillReport = () => KilledBy(Others[flying.Owner]),
            Knock = () => (SparkTicks, SparkAt) = (4, (Self.X + (Self.Direction == 1 ? 1 : Self.Direction == 3 ? -1 : 0), Self.Y + (Self.Direction == 0 ? 1 : Self.Direction == 2 ? -1 : 0))),
            Sound = (name, _, _) => Detonations.Enqueue(name),
            NpcShot = (x, y) =>
            {
                OnlineNpc? struck = Here.FirstOrDefault(other => other.Host.Active && Covers(other, x, y));
                if (struck is not null)
                {
                    struck.Host.ShotBy = steps.Striking == 1 ? 1 : 2;
                    struck.Host.Raise("wasshot");
                    struck.Host.ShotBy = 0;
                }
                return struck is not null;
            },
        };
        Shots.RemoveAll(shot => { (flying, steps.EditorOwned, steps.EditorOwnerListed, steps.PlayerHealth) = (shot, !_offline && Others.ContainsKey(shot.Owner), NoKilling, Self.HalfHearts / 2.0); return ShotStep.Run(shot, steps); });
    }

    /// <summary>Counts the bombs down, flickering near the end, and removes the spent ones.</summary>
    public void StepBombs()
    {
        List<DroppedBomb> spent = new();
        foreach (DroppedBomb bomb in Bombs)
        {
            (bomb.Power, int? picture, bool done) = FadingThing.Step(bomb.Power, bomb.Kind);
            bomb.Picture = picture ?? bomb.Picture;
            if (done) spent.Add(bomb);
        }
        foreach (DroppedBomb bomb in spent) SetOff(bomb);
    }

    private void SetOff(DroppedBomb bomb)
    {
        if (!Bombs.Remove(bomb)) return;
        ((string file, _, _), List<(int Reach, double X, double Y)> blasts) = Detonation.Of(bomb.Kind, bomb.X, bomb.Y);
        Detonations.Enqueue(file);
        foreach ((int reach, double left, double top) in blasts) Explode(reach, left, top, Math.Clamp(bomb.Kind, 1, 3));
    }

    private DroppedBomb? BombAt(double x, double y) => Bombs.Find(bomb => bomb.Active && x >= bomb.X + 0.25 && x <= bomb.X + 1.75 && y >= bomb.Y && y <= bomb.Y + 2.0);

    /// <summary>Carries the other players one tick along their movement steps.</summary>
    public void Glide()
    {
        foreach (OnlinePlayer player in Others.Values)
            PathAdvance.Run(player.Path, () => (player.X, player.Y), (x, y) => (player.X, player.Y) = (x, y), facing => player.Direction = facing, player.Level == Self.Level ? (x, y, _) => TileType(Ahead(player, x, y)) == 11 : null, player.Level == Self.Level ? (x, y, _) => Ahead(player, x, y) is var (across, down) && Blocked(across, down) : null, step => player.Gani = NumberedAnimations.Names[step]);
    }

    private (double X, double Y) Ahead(OnlinePlayer player, double x, double y)
    {
        (double across, double down) = (player.Direction & 3) switch { 0 => (1.5, 0.0), 1 => (0.0, 1.5), 2 => (1.5, 3.0), _ => (3.0, 1.5) };
        return (x + across, y + down);
    }

    private int TileType((double X, double Y) point)
    {
        (int column, int row) = ((int)Math.Floor(point.X), (int)Math.Floor(point.Y));
        return column >= 0 && row >= 0 && column < Board.Size && row < Board.Size ? TileKinds.TypeOf(Tiles[row * Board.Size + column]) : -1;
    }

    private void MoveNpc(byte[] body)
    {
        if (body.Length < 3 || !Npcs.TryGetValue(Number(body, 3), out OnlineNpc? npc)) return;
        if (body.Length < 6 || !Text(body[5..]).Equals(LevelName, StringComparison.OrdinalIgnoreCase)) Npcs.Remove(Number(body, 3));
        else (npc.X, npc.Y) = ((body[3] - Base) / 2.0, (body[4] - Base) / 2.0);
    }

    private void DeleteNpc(byte[] body)
    {
        if (body.Length < 5 || body[0] - Base is not (> 0 and var length) || body.Length < 1 + length + 3 || !Text(body[1..(1 + length)]).Equals(LevelName, StringComparison.OrdinalIgnoreCase)) return;
        Npcs.Remove((body[1 + length] - Base << 14) + (body[2 + length] - Base << 7) + body[3 + length] - Base);
    }

    private void Stepped(byte[] body)
    {
        if (body.Length < 3) return;
        int id = (body[0] - Base << 14) + (body[1] - Base << 7) + body[2] - Base;
        if (id > 0) PlayerMovePacket.Handle(id, System.Text.Encoding.Latin1.GetString(body, 3, body.Length - 3), Others.GetValueOrDefault, Others.GetValueOrDefault, (player, step) => PathQueue.Add(player.Path, player.X, player.Y, true, step.X, step.Y, step.SpeedX, step.SpeedY, step.Height, 0, step.Code, 5.0, (x, y) => (player.X, player.Y) = (x, y)));
    }

    /// <summary>The big map a warp named whose level has not been entered yet.</summary>
    public string? BigMap { get; private set; }

    /// <summary>The level names of the big map last entered, row after row, and its width.</summary>
    public string[] MapNames { get; set; } = Array.Empty<string>();

    /// <summary>Whether the big map has a HEIGHTMAP block, which lets packet 185 change ground heights (+0x91, set at 0x58392E).</summary>
    public bool MapHeights { get; private set; }

    /// <summary>Set when packet 185 moved a height by a sixteenth or more (0x54CC6E).</summary>
    public bool HeightsChanged { get; set; }

    /// <summary>The nine by nine ground heights each big map level was given by packet 185, row by row (level +0x50, 0x54CA40).</summary>
    public Dictionary<string, double[]> LevelHeights { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int MapWidth { get; set; }

    public bool OnBigMap { get; set; }
    /// <summary>Whether the player has the big map open, told by the view.</summary>
    public bool MapOpen { get; set; }
    /// <summary>The picture a script gave the tiles the palette of, or nothing.</summary>
    public string BackPalette { get; private set; } = "";

    /// <summary>Whether this offline level is a part of a terrain map, which animation scripts read as isonmap.</summary>
    public bool OnTerrainMap { get; set; }

    /// <summary>Whether the big map lists the current level (player flag +0x158 clear).</summary>
    public bool LevelListed => OnMap(LevelName) >= 0;

    /// <summary>Whether the big map lists the named level (another player's +0x158 clear, 0x566AF4); a player on a .gmap is listed when it is the one held (0x566A5C).</summary>
    public bool Listed(string level) => level.EndsWith(".gmap", StringComparison.OrdinalIgnoreCase) ? level.Equals(BigMap, StringComparison.OrdinalIgnoreCase) : OnMap(level) >= 0;

    private int OnMap(string level) => MapWidth > 0 ? Array.FindIndex(MapNames, name => name.Equals(level.Trim(), StringComparison.OrdinalIgnoreCase)) : -1;

    /// <summary>Gives the edge step the levels around the player's cell of the big map.</summary>
    public void Surround(LevelEdgeSteps steps)
    {
        if (!OnBigMap || MapWidth <= 0) return;
        steps.MapNeighbours = true;
        for (int column = 0; column < 3; column++)
            for (int row = 0; row < 3; row++)
            {
                (int x, int y) = (Self.GridX + column - 1, Self.GridY + row - 1);
                string name = x >= 0 && x < MapWidth && y >= 0 && y * MapWidth + x < MapNames.Length ? MapNames[y * MapWidth + x] : "";
                (steps.NeighbourName[column * 3 + row], steps.NeighbourLoaded[column * 3 + row]) = (name, name.Length > 0);
            }
        for (int side = 0; side < 3; side++) (steps.SideBlocked[side], steps.MiddleBlocked[side]) = (steps.NeighbourLoaded[3 + side], steps.NeighbourLoaded[side * 3 + 1]);
    }

    private string _bigMapFile = "";

    /// <summary>Reads the big map again when a new copy of its file arrives (original 0x51EDFF, 0x583224).</summary>
    public void Renewed(string file)
    {
        if (OnBigMap && WireValues.FileName(file) == WireValues.FileName(_bigMapFile)) BigMap = _bigMapFile;
    }

    /// <summary>Enters the level at the warp's cell once the big map's lines can be read; the cell is kept within the map (original 0x54A9CB).</summary>
    public bool EnterBigMap(IReadOnlyList<string>? lines)
    {
        if (lines is not null && _mapArrival is { } entering) (_mapArrival = null, entering).entering();
        if (BigMap is null || lines is null) return false;
        List<string> text = lines.Select(line => line.Trim()).ToList();
        int Number(string word) => text.Find(line => line.StartsWith(word + " ", StringComparison.Ordinal)) is { } found && int.TryParse(found[word.Length..].Trim(), out int value) ? value : 0;
        int width = Number("WIDTH"), height = Number("HEIGHT"), first = text.IndexOf("LEVELNAMES") + 1, end = text.IndexOf("LEVELNAMESEND");
        if (width > 0 && height > 0 && first > 0 && end >= first)
        {
            string[] names = text.GetRange(first, end - first).SelectMany(line => line.Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(name => name.Trim().Trim('"')).ToArray();
            (Self.GridX, Self.GridY) = (Math.Clamp(Self.GridX, 0, width - 1), Math.Clamp(Self.GridY, 0, height - 1));
            (MapNames, MapWidth, OnBigMap, MapHeights, _bigMapFile) = (names, width, true, text.Contains("HEIGHTMAP"), BigMap);
            if (Self.GridY * width + Self.GridX is var at && at < names.Length && names[at].Length > 0) Self.Level = names[at];
        }
        BigMap = null;
        return true;
    }

    private void Warp(byte[] body)
    {
        if (body.Length < 3) return;
        _warping = ((body[0] - Base) / 2.0, (body[1] - Base) / 2.0, Text(body[2..]));
        Respawn = (WireValues.FileName(_warping.Value.Level), _warping.Value.X, _warping.Value.Y, Respawn?.Facing ?? Self.Direction);
        if (_warping.Value.Level.Equals(LevelName, StringComparison.OrdinalIgnoreCase)) Arrive();
    }

    private (double X, double Y, string Level)? _warping;

    /// <summary>Keeps the place of a warp the client asked for until its level comes, as 0x54634C keeps it in +0x238, +0x240 and +0x284.</summary>
    public void Expect(string level, double x, double y) => _warping = (x, y, level);

    private Action? _mapArrival;

    /// <summary>Puts the player at the place a warp named once its level has come (0x548F52 clears the warping flag, 0x52F1C4 places the player).</summary>
    private void Arrive()
    {
        if (_warping is not { } warp) return;
        (Self.X, Self.Y, Self.Level, OnBigMap, _warping) = (warp.X, warp.Y, warp.Level, false, null);
        _namedLevel = warp.Level;
        if (!ServerMode) _mapTarget = warp.Level;
    }

    private void Other(byte[] body)
    {
        if (body.Length < 2 || Stage < 1) return;
        Reach(4);
        int id = Number(body, 2);
        if (!Others.TryGetValue(id, out OnlinePlayer? player)) Others[id] = player = new OnlinePlayer { Id = id };
        (string before, bool hidden) = (player.Gani, (player.Status & 2) != 0);
        Properties(player, body[2..], Carrier, SpecialWorld, level => level.Equals(LevelName, StringComparison.OrdinalIgnoreCase) && Sparring);
        if (hidden && (player.Status & 2) == 0 && !SpecialWorld && player.Carried == 0x105 && (player.Level.Length == 0 || player.Level == LevelName)) { AddLeaps(0, player.X + 0.5, player.Y + 1.0); Heard.Enqueue(LevelSteps.EffectSound(0, player.X + 0.5, player.Y + 1.0)); }
        if (!player.Left && player.Account.Length > 0 && MutedAccounts.Contains(player.Account)) Mute(player, true);
        if (player.Left) Others.Remove(id);
        else if (player.Gani != before && player.Gani.Split(',')[0] == "sword") StruckBy(player);
    }

    private void StruckBy(OnlinePlayer other)
    {
        if (!NoKilling && !Ghost && other.SwordPower > 0 && (other.Level.Length == 0 || other.Level == LevelName) && FacingReach.Test(false, 0, 9, other.Direction, Self.X, Self.Y, other.X, other.Y) is { } away)
            Hurt(other.SwordPower / 2.0, away.X, away.Y);
    }

    private void HurtFromServer(byte[] body)
    {
        if (body.Length < 5 || !Others.TryGetValue(((body[0] - 32) << 7) + (body[1] - 32), out OnlinePlayer? sender) || NoKilling) return;
        double power = Math.Min((body[2] - 32) / 2.0, 1.0), awayX = Self.X + 1.5 - (body[3] - 32) / 2.0, awayY = Self.Y + 2.0 - (body[4] - 32) / 2.0, dx = sender.X - Self.X, dy = sender.Y - Self.Y;
        if (body.Length >= 8 || dx * dx + dy * dy > 100.0 || Math.Abs(awayX) >= 2.0 || Math.Abs(awayY) >= 2.0) return;
        Hurt(power, awayX, awayY);
        KilledBy(sender);
    }

    private void HurtByPlayer(byte[] body)
    {
        if (NoKilling || body.Length < 5 || !Others.TryGetValue(Number(body, 2), out OnlinePlayer? attacker)) return;
        double awayX = (body[2] - 0x60) / 16.0, awayY = (body[3] - 0x60) / 16.0, dx = attacker.X - Self.X, dy = attacker.Y - Self.Y;
        if (dx * dx + dy * dy > 100.0) return;
        Hurt(Math.Min(1.0, (body[4] - Base) / 2.0), awayX, awayY);
        KilledBy(attacker);
    }

    /// <summary>Tells the server the numbered player killed this one when the hearts are gone (original 0x5487AC).</summary>
    public void ReportKiller(int id)
    {
        if (Others.TryGetValue(id, out OnlinePlayer? killer)) KilledBy(killer);
    }

    private void KilledBy(OnlinePlayer killer)
    {
        if (Self.HalfHearts <= 0) FlagReports.Enqueue((14, new string(new[] { (char)(32 + (killer.Id >> 7)), (char)(32 + (killer.Id & 0x7F)) })));
    }

    /// <summary>Whether the "Ignore toalls" option is set, so lines said to all are dropped (original 0x549721).</summary>
    public Func<bool> IgnoreToalls { get; set; } = () => false;

    private void Say(byte[] body)
    {
        if (body.Length < 3) return;
        int length = body[2] - Base;
        if (length < 0 || !Others.TryGetValue(Number(body, 2), out OnlinePlayer? player)) return;
        string text = Encoding.Latin1.GetString(body, 3, Math.Min(length, body.Length - 3));
        if (player.Said.Count == 0 || player.Said[^1] != text) player.Said.Add(text);
        if (player.Said.Count > 50) player.Said.RemoveAt(0);
    }

    private ICarrier? Carrier(int number) => number == Self.Id ? Self : Others.TryGetValue(number, out OnlinePlayer? player) ? player : Npcs.GetValueOrDefault(number);

    /// <summary>The player properties of a packet: each a code and its value, whose shape the code decides; reading stops at a code that is not known. A carrier is looked up through find.</summary>
    public static void Properties(OnlinePlayer player, byte[] body, Func<int, ICarrier?>? find = null, bool special = false, Func<string, bool>? sparring = null)
    {
        int at = 0;
        int Next() => at < body.Length ? body[at++] - Base : 0;
        string Str(int length)
        {
            length = Math.Clamp(length, 0, body.Length - at);
            string text = Encoding.Latin1.GetString(body, at, length);
            at += length;
            return text;
        }
        string Lead() => Str(Next());
        while (at < body.Length)
        {
            int id = Next();
            switch (id)
            {
                case 0: player.Nickname = Lead(); break;
                case 17: player.Direction = Next() & 3; break;
                case 18: player.Status = Next(); (player.Male, player.CanSpin) = ((player.Status & 4) != 0, (player.Status & 0x40) != 0); break;
                case 1: player.MaxHearts = Next(); break;
                case 2: { int health = Next(); if (health != player.HalfHearts && !special && health > 0) player.HealthTicks = 60; player.HalfHearts = health; break; }
                case 3: player.Rupees = Next() << 14 | Next() << 7 | Next(); break;
                case 4: player.Arrows = Next(); break;
                case 5: player.Bombs = Next(); break;
                case 6: player.Glove = Next(); break;
                case 19: player.Carried = CarriedSprite(Next()); break;
                case 7: case 22: Next(); break;
                case 33: { int bits = Next(); (player.HomeCellOnly, player.Unheard) = ((bits & 2) != 0, (bits & 8) != 0); break; }
                case 26: player.MagicPoints = Next(); break;
                case 32: player.Alignment = Next(); break;
                case 36: { int high = Next(), middle = Next() & 127, low = Next() & 127; player.Rate((high << 5) + (middle >> 2), ((middle & 3) << 7) + low); break; }
                case 24: case 27: case 28: case 29: case 31: at += 3; break;
                case 8: { int power = Next(); player.SwordPower = power >= 10 ? power - 30 : power; if (power >= 10) player.Sword = Lead(); else if (power is >= 1 and <= 4) player.Sword = $"sword{power}.png"; break; }
                case 9: { int power = Next(); player.ShieldPower = power >= 10 ? power - 10 : power; if (power >= 10) player.Shield = Lead(); else if (power is >= 1 and <= 3) player.Shield = $"shield{power}.png"; break; }
                case 10: player.Gani = Lead(); break;
                case 11: { int length = Next() - 100; player.Head = length > 0 ? Str(length) : ""; break; }
                case 12: { string said = Lead(); if (said.Length > 0) (player.Chat, player.ChatTicks, player.ChatLeast) = (said, 61, 60); else if (player.ChatLeast <= 0) player.Chat = ""; else player.ChatTicks = player.ChatLeast; break; }
                case 13: player.Colors = new[] { Next(), Next(), Next(), Next(), Next() }; break;
                case 14: player.LevelIcon = Next() << 7 | Next(); break;
                case 25: at += 2; break;
                case 15: (player.X, player.Status) = (Next() / 2.0, player.Status & ~8); break;
                case 16: (player.Y, player.Status) = (Next() / 2.0, player.Status & ~8); break;
                case 20: player.Level = Lead(); if (sparring?.Invoke(player.Level) == true) player.RatingTicks = 60; break;
                case 21: player.Horse = Lead() is var coat && coat.Length > 0 && Path.GetExtension(coat).Length == 0 ? coat + ".gif" : coat; break;
                case 23: if (Next() > 0) at += 4; break;
                case 30: at += 5; break;
                case 34: player.Account = Lead(); break;
                case 35: player.Body = Lead(); break;
                case (>= 37 and <= 41) or (>= 46 and <= 49) or (>= 54 and <= 74): player.Attributes[id <= 41 ? id - 37 : id <= 49 ? id - 41 : id - 45] = Lead(); break;
                case 52: Lead(); break;
                case 42: { int flag = Next(), number = (Next() << 14) + (Next() << 7) + Next(); if (number <= 0) { player.CarriedBy = 0; player.Carrier?.Riders.Remove(player); (player.Carrier, player.RememberedCarrier) = (null, -1); } else if (flag == 0) { player.CarriedBy = number; if (find?.Invoke(number) is { } carrier && carrier != player && carrier != player.Carrier) { player.Carrier?.Riders.Remove(player); (player.GridX, player.GridY, player.Carrier, player.CarryOffset) = (carrier is OnlinePlayer riding ? riding.GridX : carrier is OnlineNpc { Column: { } column } ? column : player.GridX, carrier is OnlinePlayer under ? under.GridY : carrier is OnlineNpc { Row: { } row } ? row : player.GridY, carrier, (player.X - carrier.X, player.Y - carrier.Y)); if (!carrier.Riders.Contains(player)) carrier.Riders.Add(player); } if (player.Carrier is null) player.RememberedCarrier = number; } break; }
                case 43: player.GridX = Next(); break;
                case 44: player.GridY = Next(); break;
                case 45: Next(); break;
                case 50: Next(); break;
                case 53: player.ListStatus = Next(); break;
                case 51: player.Left = true; break;
                default: return;
            }
        }
    }

    private static int Number(byte[] body, int digits)
    {
        int value = 0;
        for (int at = 0; at < digits && at < body.Length; at++) value = value << 7 | (body[at] - Base) & 127;
        return value;
    }

    private static string Text(byte[] body) => Encoding.Latin1.GetString(body);
}

/// <summary>One step of another player's movement as the server sends it.</summary>
public readonly record struct PlayerStep(double X, double Y, double SpeedX, double SpeedY, double Height, int Code);

/// <summary>The server packet that moves another player along a few steps.</summary>
public static class PlayerMovePacket
{
    /// <summary>The steps a body holds, seven characters each: the place in half tiles, the two speeds in half tiles less fifty, the height in twentieths from two characters, and a code (the last of the original's loop, in the order the original reads them) (original 0x54C860).</summary>
    public static List<PlayerStep> Steps(string body)
    {
        List<PlayerStep> steps = new();
        for (int at = 0; body.Length - at >= 7; at += 7)
            steps.Add(new PlayerStep((body[at] - 32) / 2.0, (body[at + 1] - 32) / 2.0, (body[at + 2] - 32) / 2.0 - 50.0, (body[at + 3] - 32) / 2.0 - 50.0, ((body[at + 4] - 32 << 7) + body[at + 5] - 32) / 20.0, body[at + 6] - 32));
        return steps;
    }

    /// <summary>Finds the player, in the level's list when the number is under a thousand and else in the global one, and gives each step to it; nothing happens when there is no such player (original 0x54C860).</summary>
    public static void Handle<T>(int id, string body, Func<int, T?> inLevel, Func<int, T?> everywhere, Action<T, PlayerStep> move) where T : class
    {
        if ((id < 1000 ? inLevel(id) : everywhere(id)) is not { } player) return;
        foreach (PlayerStep step in Steps(body)) move(player, step);
    }
}

/// <summary>A player's name, place and facing at one moment, as kept in the fields at 0x3C0, 0x3B0, 0x3B8 and 0x368.</summary>
public sealed record PlayerSnapshot(string Name, double X, double Y, int Facing);

public sealed partial class Player
{
    /// <summary>Takes the name, the protected place and the facing as they are now (original 0x52E25C).</summary>
    public PlayerSnapshot Snapshot(string name, int facing) => new(name, ProtectedX, ProtectedY, facing);
}

/// <summary>Keeping the files the server sends in the folders their kind belongs in.</summary>
public static class ReceivedFiles
{
    /// <summary>The folder a received file goes in, from its name in lower case: sounds, maps, or a folder under levels by the look of the name (original 0x5745F4).</summary>
    public static string Folder(string baseFolder, string name)
    {
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension == ".wav") return Path.Combine(baseFolder, "sounds");
        if (extension == ".gmap" || name.Contains("map", StringComparison.Ordinal) && extension is ".txt" or ".gif" or ".png" or ".mng") return Path.Combine(baseFolder, "maps");
        string kind = name.StartsWith("bomy", StringComparison.Ordinal) || name.StartsWith("b_", StringComparison.Ordinal) ? "bomys"
            : extension == ".gani" ? "ganis"
            : name.StartsWith("emoticon", StringComparison.Ordinal) ? "emoticons"
            : name.StartsWith("hat", StringComparison.Ordinal) && name.Length >= 4 && name[3] is >= '0' and <= '9' ? "hats"
            : name.Contains("head", StringComparison.Ordinal) ? "heads"
            : name.Contains("body", StringComparison.Ordinal) ? "bodies"
            : name.Contains("sword", StringComparison.Ordinal) ? "swords"
            : name.Contains("shield", StringComparison.Ordinal) ? "shields"
            : "webgifs";
        return Path.Combine(baseFolder, "levels", kind);
    }

    /// <summary>Writes a received file: where the path names no file yet it moves to its folder, an old file is replaced, and its write time is set to the stamp, or the stamp is taken from the file when it is zero; the new path and stamp are returned (original 0x5745F4).</summary>
    public static (string Path, int Stamp) Save(string baseFolder, string path, byte[] data, int stamp)
    {
        string name = WireValues.FileName(path);
        if (!File.Exists(path))
        {
            path = Path.Combine(Folder(baseFolder, name), name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        File.WriteAllBytes(path, data);
        if (stamp != 0) FileStamps.Set(path, (uint)stamp);
        else stamp = FileStamps.Get(path);
        return (path, stamp);
    }
}

/// <summary>Reads a download reply a byte at a time: headers up to an empty line, then the body.</summary>
public sealed class ReplyReader
{
    private readonly Stream body;
    private bool lineEnded;

    public ReplyReader(Stream body) => this.body = body;

    public bool InBody { get; private set; }

    public long Received { get; private set; }

    /// <summary>Takes bytes while the reader gives one; one means a byte, zero means closed, less than zero means none yet (original 0x54F1AC).</summary>
    public void Pump(Func<(int Result, byte Value)> receive, Action closed)
    {
        lineEnded = false;
        for (;;)
        {
            (int result, byte value) = receive();
            if (result < 0) return;
            if (result == 0)
            {
                closed();
                return;
            }
            Received += result;
            if (InBody) body.WriteByte(value);
            else if (lineEnded && value == '\n') InBody = true;
            else if (value == '\n') lineEnded = true;
            else if (value != '\r') lineEnded = false;
        }
    }
}

/// <summary>The list server's lines: a code and its text.</summary>
public static class ServerListMessage
{
    private const int Base = 32;

    public static int Code(string line) => line.Length == 0 ? -1 : (byte)line[0] - Base;

    /// <summary>The servers of a list line (code 0): a count, then for each its field count and each field after its length (original 0x545188).</summary>
    public static List<IReadOnlyList<string>> Servers(string line)
    {
        int at = 1;
        int Number() => at < line.Length ? (byte)line[at++] - Base : 0;
        List<IReadOnlyList<string>> servers = new();
        for (int count = Number(); count > 0 && at < line.Length; count--)
        {
            List<string> fields = new();
            for (int left = Number(); left > 0 && at < line.Length; left--)
            {
                int length = System.Math.Clamp(Number(), 0, line.Length - at);
                fields.Add(line.Substring(at, length));
                at += length;
            }
            servers.Add(fields);
        }
        return servers;
    }
}

/// <summary>The protected six-bit values of a player known from the server, and the numbers made of several of them.</summary>
public sealed class ServerPlayerValues
{
    public const int Slots = 17;
    private readonly ProtectedValues values;

    public ServerPlayerValues(DelphiRandom random, Action<int> tampered) => values = new ProtectedValues(random, tampered, Slots);

    /// <summary>One value of six bits (original 0x5652D8, 0x56532C).</summary>
    public int this[int slot]
    {
        get => values[slot];
        set => values[slot] = value;
    }

    /// <summary>Twelve bits in slots five and three (original 0x564778, 0x5647A0).</summary>
    public int Wide
    {
        get => values[5] + (values[3] << 6);
        set
        {
            values[5] = value;
            values[3] = (int)((uint)value >> 6);
        }
    }

    /// <summary>Picks the kind of shield from the name of the shield picture: "shield1.", "shield2." and "shield3." give kinds 1 to 3 in slot 0, any other name leaves it (original 0x54220C).</summary>
    public void UseShieldPicture(string fileName)
    {
        for (int kind = 1; kind <= 3; kind++)
            if (fileName.StartsWith($"shield{kind}.", StringComparison.Ordinal)) values[0] = kind;
    }

    /// <summary>Picks the sword number from the name of the sword picture: "sword1." to "sword4." give 1 to 4 as the clamped number of slot twelve, any other name leaves it (original 0x542100).</summary>
    public void UseSwordPicture(string fileName)
    {
        for (int kind = 1; kind <= 4; kind++)
            if (fileName.StartsWith($"sword{kind}.", StringComparison.Ordinal)) Lean = kind;
    }

    /// <summary>A number from minus twenty to twenty kept in slot twelve with twenty added (original 0x5647C8, 0x5647EC).</summary>
    public int Lean
    {
        get => Math.Clamp(values[12] - 20, -20, 20);
        set => values[12] = Math.Clamp(value, -20, 20) + 20;
    }

    /// <summary>Twelve bits in slots eleven and fourteen, kept one higher than the number (original 0x564948, 0x56491C).</summary>
    public int Held
    {
        get => values[11] + (values[14] << 6) - 1;
        set
        {
            values[11] = value + 1;
            values[14] = (int)((uint)(value + 1) >> 6);
        }
    }

    /// <summary>Slot eight held from zero to three (original 0x5649D0).</summary>
    public int Facing => Math.Clamp(values[8], 0, 3);

    /// <summary>Thirty-two bits spread over slots two, ten, fifteen, six, thirteen and four, six bits each and two at the end (original 0x5649EC and its reader).</summary>
    public uint Code
    {
        get => (uint)(values[2] + (values[10] << 6) + (values[15] << 12) + (values[6] << 18) + (values[13] << 24)) + ((uint)values[4] << 30);
        set
        {
            values[2] = (int)value;
            values[10] = (int)(value >> 6);
            values[15] = (int)(value >> 12);
            values[6] = (int)(value >> 18);
            values[13] = (int)(value >> 24);
            values[4] = (int)(value >> 30 & 3);
        }
    }
}

/// <summary>Animation and picture names sent short: common words become a capital letter.</summary>
public static class ShortNames
{
    private static readonly (string Word, char Letter)[] Table =
    {
        ("attack", 'A'), ("bomy_", 'B'), ("carry", 'C'), ("dead", 'D'), ("lava", 'F'), (".gif", 'G'), ("hurt", 'H'), ("idle", 'I'), ("kick", 'K'), ("lift", 'L'), (".mng", 'M'),
        ("still", 'N'), ("human2_", 'O'), (".png", 'P'), ("ride", 'R'), ("sword", 'S'), ("sit", 'T'), ("spin", 'U'), ("swim", 'V'), ("walk", 'W'), ("def", 'X'), ("human_", 'Z'),
    };

    /// <summary>Lowercases, then replaces every listed word in the table's order (original 0x560694).</summary>
    public static string Shorten(string name)
    {
        name = string.Create(name.Length, name, (made, from) =>
        {
            for (int at = 0; at < made.Length; at++) made[at] = from[at] is >= 'A' and <= 'Z' ? (char)(from[at] + 32) : from[at];
        });
        foreach ((string word, char letter) in Table)
            for (int at = name.IndexOf(word, StringComparison.Ordinal); at >= 0; at = name.IndexOf(word, StringComparison.Ordinal)) name = name[..at] + letter + name[(at + word.Length)..];
        return name;
    }

    /// <summary>Writes each listed capital out as its word (original 0x56078C).</summary>
    public static string Expand(string name)
    {
        StringBuilder made = new();
        foreach (char value in name)
        {
            int at = Array.FindIndex(Table, entry => entry.Letter == value);
            if (at >= 0) made.Append(Table[at].Word);
            else made.Append(value);
        }
        return made.ToString();
    }
}

/// <summary>What the game needs to make a projectile from a server packet.</summary>
public interface IShotSpawner
{
    /// <summary>Whether the sender, or the local player when none is named, is in a level (original 0x568770).</summary>
    bool InLevel(object? sender);

    /// <summary>Makes a projectile of the kind, with its parameter, at the place; the result is the thing made, or nothing (original 0x57FC0C).</summary>
    object? Spawn(int kind, int param, double x, double y);

    /// <summary>Makes the thing belong to the sender (original field +0x4C).</summary>
    void BelongTo(object thing, object? sender);
}

/// <summary>The packet that makes a projectile appear.</summary>
public static class ShotPacket
{
    /// <summary>Reads at least four characters: place across and down in half tiles, then a number whose low three bits are the kind and whose bit 8 asks for the thing to belong to the sender, then the parameter, each character less 32 (original 0x54D0E0).</summary>
    public static void Handle(string body, bool blockedMode, object? sender, IShotSpawner game)
    {
        if (blockedMode || body.Length < 4 || !game.InLevel(sender)) return;
        double x = (body[0] - 32) / 2.0, y = (body[1] - 32) / 2.0;
        int flags = body[2] - 32, param = body[3] - 32;
        if (game.Spawn(flags & 7, param, x, y) is { } thing && (flags & 8) > 0) game.BelongTo(thing, sender);
    }
}

/// <summary>Choosing the sound file to play for a sound the game asks for.</summary>
public static class SoundNames
{
    /// <summary>The sound to play: lift.wav gives lift2.wav, unless the flag at offset 0x15A is set, and sword.wav gives axe.wav for sword number 2; both from the "sounds" folder of the program folder, any other name staying as it is (original 0x565FCC).</summary>
    public static string Choose(string baseFolder, string name, bool flagged, int swordNumber)
    {
        string file = WireValues.FileName(name), chosen = name;
        if (!flagged && file == "lift.wav") chosen = Path.Combine(baseFolder, "sounds", "lift2.wav");
        if (swordNumber == 2 && file == "sword.wav") chosen = Path.Combine(baseFolder, "sounds", "axe.wav");
        return chosen;
    }
}

/// <summary>A text kept with the stamp of the news that set it.</summary>
public sealed class StampedText
{
    /// <summary>Makes an entry of the text and stamp.</summary>
    public StampedText(string text, uint stamp) => (Text, Stamp) = (text, stamp);

    /// <summary>The text.</summary>
    public string Text { get; set; }

    /// <summary>The stamp.</summary>
    public uint Stamp { get; set; }

    /// <summary>Takes news of a name: newer than what is held it changes the entry and the stamp, an empty text removes the entry, and the result tells whether anything changed (original 0x56C444).</summary>
    public static bool Update(NameTable<StampedText> table, string name, string text, uint stamp)
    {
        if (table.Find(name, out StampedText? held))
        {
            if (stamp <= held.Stamp) return false;
            held.Stamp = stamp;
            if (held.Text == text) return false;
            if (text.Length > 0) held.Text = text;
            else table.Remove(name);
            return true;
        }
        if (text.Length == 0) return false;
        table.Add(name, new StampedText(text, stamp));
        return true;
    }
}

/// <summary>The server packet that makes another player throw or fire something.</summary>
public static class ThrownPacket
{
    private static readonly (double X, double Y)[] Hands = { (0, -2.5), (-2.5, -0.8), (0, 1.2), (2.5, -0.8) };

    /// <summary>Reads at least one character: the kind in its low three bits and a group in the rest; the thing starts a place in front of the sender, by his facing, half a tile across and a tile down from his own place, and the spawn gets the facing, the group, the place, the sender and the kind (original 0x54D44C).</summary>
    public static void Handle(string body, bool senderInLevel, int facing, double senderX, double senderY, Action<int, int, double, double, int> spawn)
    {
        if (body.Length < 1 || !senderInLevel) return;
        int code = body[0] - 32;
        (double X, double Y) hand = Hands[facing & 3];
        spawn(facing, code / 8, senderX + 0.5 + hand.X, senderY + 1.0 + hand.Y, code % 8);
    }
}

/// <summary>Values as the connection and files name them.</summary>
public static class WireValues
{
    private const int Base = 32, Epoch = 1970;

    /// <summary>The text without spaces and line breaks at its end (original 0x574314).</summary>
    public static string TrimEnd(string text) => text.TrimEnd(' ', '\n', '\r');

    /// <summary>The name without its folders, in lower case (original 0x56B0D4, 0x586804).</summary>
    public static string FileName(string path) => ScriptScan.FileName(path);

    /// <summary>The lower case name without its folders and without anything from the first point on (original 0x56B204).</summary>
    public static string NameWithoutExtension(string path) => FileName(path).Split('.')[0];

    /// <summary>The value written after "key=" on the first line that begins that way, or nothing when there is none (original 0x56CB8C).</summary>
    public static bool TryValue(System.Collections.Generic.IEnumerable<string> lines, string key, out string value)
    {
        string start = key + "=";
        foreach (string line in lines)
            if (line.StartsWith(start, System.StringComparison.Ordinal))
            {
                value = line[start.Length..];
                return true;
            }
        value = "";
        return false;
    }

    /// <summary>The lower case name without its folders and cut where the first ".gif" begins (original 0x56B15C).</summary>
    public static string NameWithoutGif(string path) => FileName(path) is var name && name.IndexOf(".gif", System.StringComparison.Ordinal) is var at and >= 0 ? name[..at] : FileName(path);

    /// <summary>The first item whose file name, without folders and in lower case, is the wanted one, or nothing (original 0x574B6C).</summary>
    public static T? FindByFileName<T>(System.Collections.Generic.IEnumerable<T> items, System.Func<T, string> path, string wanted) where T : class => items.FirstOrDefault(item => FileName(path(item)) == FileName(wanted));

    /// <summary>A 32 bit number in five characters of seven bits, the highest first, or zero for a short text (original 0x56B750).</summary>
    public static uint Number(string text)
    {
        if (text.Length < 5) return 0;
        uint value = 0;
        for (int at = 0; at < 5; at++) value = unchecked((value << 7) + (uint)((byte)text[at] - Base));
        return value;
    }

    /// <summary>A 32 bit number as five characters of seven bits, the highest first, each moved up by 32 (original 0x56B690).</summary>
    public static string Text(uint value) => string.Concat(new[] { 28, 21, 14, 7, 0 }.Select(shift => (char)((value >> shift & 0x7F) + Base)));

    /// <summary>The day's number in the Julian count (original 0x56B2E8).</summary>
    public static int Day(int year, int month, int day)
    {
        int shifted = month > 2 ? month - 3 : month + 9, counted = month > 2 ? year : year - 1;
        return (shifted * 153 + 2) / 5 + (146097 * (counted / 100) >> 2) + (1461 * (counted % 100) >> 2) + day + 1721119;
    }

    /// <summary>The date of a Julian day number (original 0x56B358).</summary>
    public static (int Year, int Month, int Day) Date(int number)
    {
        uint left = unchecked((uint)(number - 1721119) * 4 - 1), century = left / 146097, years = (left % 146097 / 4 * 4 + 3) / 1461, days = ((left % 146097 / 4 * 4 + 3) % 1461 + 4) / 4;
        uint month = (5 * days - 3) / 153, day = (5 * days - 3) % 153 / 5 + 1, year = 100 * century + years;
        return month < 10 ? ((int)year, (int)month + 3, (int)day) : ((int)year + 1, (int)month - 9, (int)day);
    }

    /// <summary>The moment so many seconds after the start of 1970 (original 0x56B48C).</summary>
    public static DateTime When(uint seconds)
    {
        (int year, int month, int day) = Date(Day(Epoch, 1, 1) + (int)(seconds / 86400));
        return new DateTime(year, month, day, (int)(seconds / 3600 % 24), (int)(seconds / 60 % 60), (int)(seconds % 60), DateTimeKind.Utc);
    }

    /// <summary>A text parameter counted from one, from the first list or the second, or empty (original 0x56F8B8).</summary>
    public static string Parameter(bool first, int number, System.Collections.Generic.IReadOnlyList<string?> one, System.Collections.Generic.IReadOnlyList<string?> two)
    {
        System.Collections.Generic.IReadOnlyList<string?> list = first ? one : two;
        return number >= 1 && number <= list.Count && list[number - 1] is { } text ? text : "";
    }

    /// <summary>Seconds since the start of 1970 at this moment, in universal time (original 0x56B7E8).</summary>
    public static int Now() => Seconds(DateTime.UtcNow);

    /// <summary>Seconds since the start of the day in universal time (original 0x56B7FC).</summary>
    public static int SecondsToday() => (int)DateTime.UtcNow.TimeOfDay.TotalSeconds;

    /// <summary>Seconds since the start of 1970 (original 0x56B420).</summary>
    public static int Seconds(DateTime when) => unchecked((Day(when.Year, when.Month, when.Day) - Day(Epoch, 1, 1)) * 86400 + when.Hour * 3600 + when.Minute * 60 + when.Second);

    /// <summary>The place of a file in a list of base names, or -1 (original 0x5825A0).</summary>
    public static int IndexOfFile(System.Collections.Generic.IList<string>? names, string path) => names is null || path.Length == 0 ? -1 : names.IndexOf(FileName(path));

    /// <summary>Whether the extension is ".gif" in any case, which picks the still animation reader over the other (original 0x589BFC).</summary>
    public static bool IsGif(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() == ".gif";

    /// <summary>The same also taking off section signs (original 0x5743C0).</summary>
    public static string TrimEndMarks(string text) => text.TrimEnd(' ', '\u00A7', '\n', '\r');

    /// <summary>The words between spaces, each trimmed of surrounding control characters and spaces (original 0x574228).</summary>
    public static System.Collections.Generic.List<string> Words(string text)
    {
        System.Collections.Generic.List<string> words = new();
        static string Trim(string value)
        {
            int start = 0, end = value.Length;
            while (start < end && value[start] <= ' ') start++;
            while (end > start && value[end - 1] <= ' ') end--;
            return value[start..end];
        }
        text = Trim(text);
        for (int at = text.IndexOf(' '); at >= 0; at = text.IndexOf(' '))
        {
            words.Add(text[..at]);
            text = Trim(text[(at + 1)..]);
        }
        if (text.Length > 0) words.Add(text);
        return words;
    }
}

/// <summary>What another player's hit does to the local player.</summary>
public readonly record struct HitConditions(bool GameBlocks, bool NewWorld, bool HasOther, int OtherState, int? OtherAnimationKind, bool OtherFlag1C3, bool OtherFlag1C1, bool PlayerBlocked, bool PlayerCanBeHit, bool ConnectionBlocks, int PlayerSlotValue, bool HasLevel, bool LevelBlocks, bool SameName);

/// <summary>Taking a hit from another player.</summary>
public static class OtherPlayerHit
{
    /// <summary>Does nothing unless the game allows it (not blocked, not the new world), the other player is in a state from nine to thirteen with no animation of kind three and neither of its two flags (+0x1C3, +0x1C1) set, the local player is not blocked, can be hit, is not in slot value one hundred, has a level that does not block, and the two do not share a name; then the hit is worked out from the other's state, facing, place and its lean halved, and when the local player's health is then not above nothing the other player is told (original 0x54C3AC).</summary>
    public static bool Resolve(HitConditions when, Action applyHit, Func<double> health, Action told)
    {
        if (when.GameBlocks || when.NewWorld || !when.HasOther || (uint)(when.OtherState - 9) >= 5 || when.OtherAnimationKind == 3 || when.OtherFlag1C3 || when.OtherFlag1C1 || when.PlayerBlocked || !when.PlayerCanBeHit || when.ConnectionBlocks || when.PlayerSlotValue == 0x64 || !when.HasLevel || when.LevelBlocks || when.SameName) return false;
        applyHit();
        if (health() > 0) return true;
        told();
        return true;
    }
}

/// <summary>Telling the server a player's look.</summary>
public static class LookReport
{
    /// <summary>The text sent as properties: "J", the player's property forty two, "/", property fifteen, "0" and property sixteen; the picture list kept beside the player (offset 0x338) is also given the three, which is done by the toolkit (original 0x541B48).</summary>
    public static string Text(string property42, string property15, string property16) => "J" + property42 + "/" + property15 + "0" + property16;
}

/// <summary>Everything the player property writer reads of the local player, the helper routines' results being named by what they give.</summary>
public sealed class PlayerWireState
{
    public string ReadableName = "", Chat = "", AnimationName = "", AnimationParameters = "", LevelName = "", MapName = "", TextProperty = "", AttachedPacked = "";
    public int MaxHearts, Arrows, Bombs, Glove, Slot5, SwordPower, ShieldPower, Facing, Slot8, Kind, Status, Rupees, Capability, WorldNumber, Byte53, Level140, ConnectionNumber, CarrierNumber, AnimationKind, AnimationFrame;
    public int LevelColumn = -1, LevelRow = -1;
    public double Health, X, Y, Height;
    public string? SwordImage, ShieldImage, HeadImage, ShapeImage, WorldImage;
    public bool HasShieldImage = true, HasAnimation, NewWorld, HasHeight, Carried, CarrierIsEditorNpc, HasMap, HasLevel, Connected, HasAttachment, Flag33a, Flag33b, Flag33c, Flag33d;
    public int[] Colours = new int[8];
    public Func<string> PackedAttributes = () => "";
    public Func<int, string> Parameter = _ => "";
}

/// <summary>Writing one property of the local player for the server.</summary>
public static class PlayerPropertyWriter
{
    private static readonly int[] HeadFrames = { 0, 4, 5, 4, 3, 2, 1, 2, 3, 6, 7, 8, 9, 10, 11, 12, 13, 11, 12, 14, 15, 16, 17, 23, 18, 19, 20, 19, 18, 21, 22, 21, 18, 24, 25, 26, 27, 28, 29 };

    private static char Code(int value) => (char)(byte)(value + 0x20);

    private static string Counted(string text) => Code(text.Length) + text;

    private static string Three(int value) => "" + Code(value >> 14 & 0x7F) + Code(value >> 7 & 0x7F) + Code(value & 0x7F);

    private static string Equip(int power, int low, int high, string? name, string[] marks, bool withImage)
    {
        int value = Math.Clamp(power + (low == 10 && high == 50 ? 0x1E : 10), low, high);
        if (value == (low == 10 && high == 50 ? 0x1E : 10)) value = 0;
        if (withImage && name is not null)
            for (int mark = 0; mark < marks.Length; mark++)
                if (name.StartsWith(marks[mark], StringComparison.Ordinal)) value = mark + 1;
        string text = Code(value).ToString();
        return value >= 10 ? text + Counted(WireValues.FileName(name ?? "")) : text;
    }

    /// <summary>The text of property id (0 to 76) for the local player; nothing for the numbers the writer does not know (original 0x53EF78).</summary>
    public static string Write(int id, PlayerWireState p)
    {
        switch (id)
        {
            case 0: return Counted(p.ReadableName.Length > 200 ? p.ReadableName[..200] : p.ReadableName);
            case 1: return Code(p.MaxHearts).ToString();
            case 2: return Code(Coordinates.Floor(p.Health * 2.0)).ToString();
            case 3: return Three(p.Rupees);
            case 4: return Code(p.Arrows).ToString();
            case 5: return Code(p.Bombs).ToString();
            case 6: return Code(p.Glove).ToString();
            case 7: return "*";
            case 8: return Equip(p.SwordPower, 10, 50, p.SwordImage, new[] { "sword1.", "sword2.", "sword3.", "sword4." }, true);
            case 9: return Equip(p.ShieldPower, 10, 13, p.ShieldImage, new[] { "shield1.", "shield2.", "shield3." }, p.HasShieldImage);
            case 10:
            {
                string text = "";
                if (p.HasAnimation)
                {
                    text = p.AnimationName;
                    string parameters = p.AnimationParameters.Trim();
                    if (parameters.Length > 0) text += "," + parameters;
                }
                return Counted(text);
            }
            case 11:
            {
                if (p.HeadImage is null) return " ";
                string numbered = WireValues.NameWithoutGif(p.HeadImage);
                if (numbered.Length > 4 && numbered.StartsWith("head", StringComparison.Ordinal) && int.TryParse(numbered.AsSpan(4), System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowLeadingWhite, System.Globalization.CultureInfo.InvariantCulture, out int number) && number >= 0 && number < 100) return Code(number).ToString();
                string name = WireValues.FileName(p.HeadImage);
                if (name.Length > 100) name = name[..100];
                return Code(name.Length + 100) + name;
            }
            case 12: return Counted(p.Chat.Length > 200 ? p.Chat[..200] : p.Chat);
            case 13: return string.Concat(p.Colours.Take(p.NewWorld ? 8 : 5).Select(Code));
            case 14: return p.PackedAttributes();
            case 15: return Code(Coordinates.Floor(p.X * 2.0)).ToString();
            case 16: return Code(Coordinates.Floor(p.Y * 2.0)).ToString();
            case 17:
            {
                int part = 0, frame = p.HasAnimation && p.AnimationKind == 1 ? p.AnimationFrame : 0;
                if (p.Kind == 3) part = 0x80;
                else if (frame >= 0 && frame <= 0x26) part = HeadFrames[frame] << 2;
                return Code(p.Slot8 + part).ToString();
            }
            case 18: return Code(p.Status).ToString();
            case 19: return Code(p.Capability).ToString();
            case 20: return Counted(WireValues.FileName(p.HasMap ? p.MapName : p.LevelName));
            case 21: return Counted(WireValues.FileName(p.WorldImage ?? ""));
            case 22: return Code(p.WorldNumber).ToString();
            case 23: return " ";
            case 24: return p.Connected && p.HasAttachment ? p.AttachedPacked : "   ";
            case 26: return Code(p.Slot5).ToString();
            case 31: return p.Connected ? Three(p.ConnectionNumber) : "   ";
            case 32: return Code(p.Facing).ToString();
            case 33: return Code((p.Flag33a ? 1 : 0) + (p.Flag33b ? 2 : 0) + (p.Flag33c ? 4 : 0) + (p.Flag33d ? 8 : 0)).ToString();
            case 35: return Counted(WireValues.FileName(p.ShapeImage ?? ""));
            case >= 37 and <= 41: return Counted(p.Parameter(id - 0x25 + 1));
            case >= 46 and <= 49: return Counted(p.Parameter(id - 0x2E + 6));
            case >= 54 and <= 74: return Counted(p.Parameter(id - 0x36 + 10));
            case 42:
                if (!p.Carried) return "    ";
                return "" + Code(p.CarrierIsEditorNpc ? 0 : 1) + Code(p.CarrierNumber >> 14) + Code(p.CarrierNumber >> 7 & 0x7F) + Code(p.CarrierNumber & 0x7F);
            case 43: return Code(p.HasLevel && p.LevelColumn >= 0 && p.LevelRow >= 0 ? p.LevelColumn : 0).ToString();
            case 44: return Code(p.HasLevel && p.LevelColumn >= 0 && p.LevelRow >= 0 ? p.LevelRow : 0).ToString();
            case 45:
            {
                int height = -0x33;
                if (p.HasHeight)
                {
                    height = Coordinates.Floor(p.Height);
                    if (height < -0x32) height = -0x32;
                    if (height > 0xAA) height = 0xAA;
                }
                return Code(height + 0x32).ToString();
            }
            case 52: return Counted(p.TextProperty);
            case 53: return Code(p.Byte53).ToString();
            case 75: return "$wind";
            case 76: return "" + Code(p.Level140 >> 14) + Code(p.Level140 >> 7 & 0x7F) + Code(p.Level140 & 0x7F);
            default: return "";
        }
    }
}

/// <summary>Telling other players the local player's state.</summary>
public static class StateBroadcast
{
    private static readonly int[] WithLevel = { 43, 44, 15, 16, 45, 17, 18, 19, 10 };
    private static readonly int[] Plain = { 15, 16, 17, 18, 19, 10 };

    /// <summary>For a player with a carrier or a height flag (message 0x1B) the properties 43, 44, 15, 16, 45, 17, 18 and 19 written one after another then property 10, else (message 0) the properties 15, 16, 17, 18 and 19 then 10; the last one is kept without its first character and put through the name shortener, and added; sent to the one given or, with none, to everyone (original 0x541730).</summary>
    public static void Send(bool connected, bool full, int target, PlayerWireState player, Func<int, string> property, Action<int, string> toOne, Action<int, string> toAll)
    {
        if (!connected) return;
        int[] ids = full ? WithLevel : Plain;
        string text = "";
        for (int at = 0; at < ids.Length - 1; at++) text += property(ids[at]);
        string last = property(ids[^1]);
        text += ShortNames.Shorten(last.Length > 1 ? last[1..] : "");
        int code = full ? 0x1B : 0;
        if (target != 0) toOne(target, (char)(byte)(code + 0x20) + text);
        else toAll(code, text);
    }
}

/// <summary>The message that asks the server to move the player to another level.</summary>
public static class WarpRequest
{
    private static char Code(int value) => (char)(byte)(value + 0x20);

    private static int Nearest(double value) => (int)Math.Round(value + 0.0001, MidpointRounding.ToEven);

    /// <summary>The place kept at least minus two and a half across and minus three down.</summary>
    public static (double X, double Y) Clamp(double x, double y) => (x < -2.5 ? -2.5 : x, y < -3.0 ? -3.0 : y);

    /// <summary>The place in half tiles (across first, then down, a character each) followed by the level's name without folders.</summary>
    public static string Text(string level, double x, double y) => "" + Code(Nearest(x * 2.0)) + Code(Nearest(y * 2.0)) + WireValues.FileName(level);

    /// <summary>A number in five characters: the top four bits of the highest, then the next groups of seven, each plus the plain code; the middle three keep what a byte can hold.</summary>
    public static string Five(uint value) => "" + Code((int)(value >> 28 & 0xF)) + Code((int)(value >> 21)) + Code((int)(value >> 14)) + Code((int)(value >> 7)) + Code((int)(value & 0x7F));

    /// <summary>Asks to go to the level at the place: in the player's own level (with a state below two) it only moves them; otherwise the place is clamped, the player's pending place and level name are kept, the level is found (its pending flag cleared) or made when its file is found and the name it carries has five characters; the place message is sent with code 0x1E and the level's name when the level was made, else alone with code 0, unless the player's world lists the level; the two five character numbers are sent as message 0x27; and for a level made the player is moved into it, with the state broadcast when a world is set, else the place sent to every player in a level among the nine around (original 0x54634C).</summary>
    public static void Run(string level, double x, double y, string ownLevel, int playerState, uint numberA, uint numberB, bool inWorld, bool worldListsLevel, bool levelMade, string madeLevelName, Action<double, double> moveNow, Action<string, double, double> keepPending, Action<int, string> send, Action enterLevel, Action broadcastState, Func<IEnumerable<string>> neighbourNames, IEnumerable<(string Level, Action<string> Send)> players, double playerX, double playerY)
    {
        if (WireValues.FileName(level) == WireValues.FileName(ownLevel) && playerState < 2)
        {
            moveNow(x, y);
            return;
        }
        (x, y) = Clamp(x, y);
        string name = WireValues.FileName(level);
        keepPending(name, x, y);
        string message = Text(level, x, y);
        if (message.Length > 0 && (!inWorld || !worldListsLevel)) send(levelMade ? 0x1E : 0, levelMade ? madeLevelName + message : message);
        send(0x27, Five(numberA) + Five(numberB));
        if (!levelMade) return;
        enterLevel();
        if (inWorld)
        {
            broadcastState();
            return;
        }
        string text = Code(Nearest(playerX * 2.0)).ToString() + Code(Nearest(playerY * 2.0)) + name;
        HashSet<string> near = neighbourNames().Where(item => item.Length > 0).ToHashSet();
        foreach ((string playerLevel, Action<string> reach) in players)
            if (near.Contains(WireValues.FileName(playerLevel))) reach(text);
    }
}

/// <summary>A private message the player sends to others.</summary>
public static class PrivateMessageOut
{
    /// <summary>The recipients and the text of a body that starts with a count (two characters of seven bits) of recipients, each a two character number, then the text; nothing when the body is too short for them or the count is over fifty (original 0x5485B4).</summary>
    public static (IReadOnlyList<int> Recipients, string Text)? Parse(string body)
    {
        if (body.Length < 2) return null;
        int count = (body[0] - 32 << 7) + body[1] - 32;
        if (!(body.Length > count * 2 + 2 && count <= 0x32)) return null;
        List<int> recipients = new();
        for (int at = 0; at < count; at++) recipients.Add((body[at * 2 + 2] - 32 << 7) + body[at * 2 + 3] - 32);
        return (recipients, body.Substring(count * 2 + 2));
    }

    /// <summary>The message is logged for each recipient who is among the players, unless it is the one text the game keeps aside, and in every case the body is sent on with code 0x1C (original 0x5485B4).</summary>
    public static void Run(string body, string keptAside, Func<int, bool> playerNumbered, Action<int, string> log, Action<int, string> send)
    {
        if (Parse(body) is { } message && message.Text != keptAside)
            foreach (int recipient in message.Recipients)
                if (playerNumbered(recipient)) log(recipient, message.Text);
        send(0x1C, body);
    }
}

/// <summary>What sending a directed notice to another player asks of the game.</summary>
public sealed class DirectedNoticeSteps
{
    public bool HasTarget, TargetIsMaximum, HasLevel, Tampered, SameLayer;
    public double TargetX, TargetY, FromX, FromY;
    public int Kind, TargetId;
    public string Extra = "";
    public bool ConnectedDirectly, TargetIsDirect;
    public Action<string> SendDirect = _ => { };
    public Action<int, string> SendRelayed = (_, _) => { };
}

/// <summary>The notice that tells a player which way something came from.</summary>
public static class DirectedNotice
{
    /// <summary>Unless the target is missing or of the largest kind, the player has no level, the check fails or the layers differ: the direction from the given place to the target's middle (its place moved by 1.5 across and 2 down, halved) is made one tile long when longer than nothing and kept within minus four to four on each side; the message is the character 5, the two sides as sixteenths from minus four counted from a space, and the kind counted from a space, followed by the text of the extra object; it is sent directly, and relayed with code 26 behind the target's short number unless a direct connection exists and the target has an address (original 0x547EC8).</summary>
    public static string? Run(DirectedNoticeSteps steps, double x, double y)
    {
        if (!steps.HasTarget || steps.TargetIsMaximum || !steps.HasLevel || steps.Tampered || !steps.SameLayer) return null;
        double across = (steps.TargetX + 1.5 - x) / 2.0, down = (steps.TargetY + 2.0 - y) / 2.0;
        double length = Math.Sqrt(across * across + down * down);
        if (length > 0)
        {
            across /= length;
            down /= length;
        }
        across = Math.Clamp(across, -4.0, 4.0);
        down = Math.Clamp(down, -4.0, 4.0);
        string packet = new string(new[] { (char)(byte)(Coordinates.Floor((across + 4.0) * 16.0) + 32), (char)(byte)(Coordinates.Floor((down + 4.0) * 16.0) + 32), (char)(byte)(steps.Kind + 32) }) + steps.Extra;
        steps.SendDirect("5" + packet);
        if (!steps.ConnectedDirectly || !steps.TargetIsDirect) steps.SendRelayed(26, ObjectIds.WriteShort(steps.TargetId) + packet);
        return packet;
    }
}

/// <summary>What sending the player's changed attributes asks of the game.</summary>
public sealed class AttributeSendSteps
{
    public bool Awaiting, Online, BlockedByServer, SkipOnce;
    public IReadOnlyList<string>? Previous;
    public IReadOnlyList<string> Current = Array.Empty<string>();
    public Action ClearSkip = () => { };
    public Action<string> Send = _ => { };
    public Action<IReadOnlyList<string>> Keep = _ => { };
    public Action MarkSent = () => { };
    public Action BroadcastState = () => { };
    public Action SendFirst = () => { };
    public Func<bool> ThingSync = () => false;
    public Action MarkSkipNext = () => { };
}

/// <summary>Sending the attribute changes of the local player.</summary>
public static class AttributeSend
{
    /// <summary>The ids whose change also makes the player send its state (the table at 0x59297C).</summary>
    public static readonly int[] StateIds = { 43, 44, 15, 16, 45, 17, 18, 19, 10 };

    /// <summary>Nothing while waiting for a level, offline or when the server blocks it; a pending skip is cleared and nothing sent. With earlier attributes held, the entries that changed are joined and sent (the skip then set and the sent mark made), a change in any of the state ids also sending the player's state; the current ones are kept. The first time they are kept and the first full message is sent. Afterwards the thing list is synced, setting the skip when it sent something (original 0x54189C).</summary>
    public static void Run(AttributeSendSteps c)
    {
        if (c.Awaiting || !c.Online || c.BlockedByServer) return;
        if (c.SkipOnce)
        {
            c.ClearSkip();
            return;
        }
        if (c.Previous is { } previous)
        {
            string text = "";
            for (int at = 0; at < c.Current.Count; at++)
                if (at >= previous.Count || c.Current[at] != previous[at]) text += c.Current[at];
            if (text.Length > 0)
            {
                c.Send(text);
                c.MarkSkipNext();
                bool state = false;
                foreach (int id in StateIds) if (id >= previous.Count || id >= c.Current.Count || c.Current[id] != previous[id]) state = true;
                if (state) c.BroadcastState();
            }
            c.Keep(c.Current);
        }
        else
        {
            c.Keep(c.Current);
            c.SendFirst();
        }
        if (c.ThingSync()) c.MarkSkipNext();
    }
}


/// <summary>Targets and tables of the player packet dispatcher 0x54BD00; each target is a ported or callback function.</summary>
public sealed class PlayerPacketSteps
{
    public bool HasPlayer = true;
    public Func<bool> Known = () => false;
    public int[] LongTable = new int[6], WideTable = new int[9];
    public Func<string, string> Decode = s => s;
    public Action<string> Forward = _ => { };
    public Func<bool> SelfIsPlayer = () => false;
    public Action Selected = () => { };
    public Action<string> Plain = _ => { };
    public Action<string> Pair = _ => { };
    public Action<string> Triple = _ => { };
    public Action<string> Direct = _ => { };
    public Func<int> Current = () => 0;
    public int Stored;
    public Action<string> Changed = _ => { };
    public Action<string> Seventeen = _ => { };
    public Action Eighteen = () => { };
    public Action<string> Nineteen = _ => { };
    public Action<string> Twenty = _ => { };
    public Action<string, int> TwentyOne = (_, _) => { };
    public Action<string> Twenty7 = _ => { };
    public Action<string> Twenty8 = _ => { };
    public Action<string> Display = _ => { };
    public int Timeout, Duration;
    public string Name = "";
    public Action<string> Raw = _ => { };
}

/// <summary>The player packet dispatcher 0x54BD00.</summary>
public static class PlayerPacket
{
    public static void Dispatch(string buffer, PlayerPacketSteps s)
    {
        if (!s.HasPlayer || buffer.Length == 0) return;
        bool known = s.Known();
        int id = buffer[0] - 0x20;
        string rest = buffer.Substring(1);
        switch (id)
        {
            case 0: Wide(rest, s, s.LongTable, 5, known); break;
            case 25: Wide(rest, s, s.WideTable, 8, known); break;
            case 11: if (known) s.Plain(rest); break;
            case 12: if (known) s.Pair(rest); break;
            case 13: if (known) s.Triple(rest); break;
            case 15: s.Direct(rest); break;
            case 16: { int now = s.Current(); if (now != s.Stored) { if (known) s.Changed(rest); s.Stored = now; } break; }
            case 17: if (known) s.Seventeen(rest); break;
            case 18: if (known) s.Eighteen(); break;
            case 19: if (known) s.Nineteen(rest); break;
            case 20: if (known) s.Twenty(rest); break;
            case 21: if (known) s.TwentyOne(rest, 0); break;
            case 26: if (known) s.TwentyOne(rest, 1); break;
            case 27: if (known) s.Twenty7(rest); break;
            case 28: if (known) s.Twenty8(rest); break;
            case 22:
                if (rest.Length > 0) { s.Name = rest; s.Timeout = 0x3D; s.Duration = 0x3C; }
                else if (s.Duration <= 0) s.Name = "";
                else s.Timeout = s.Duration;
                break;
            case 23: s.Forward("4" + (char)(rest.Length + 0x20) + rest); break;
            case 24:
                if (rest.Length >= 2) s.Forward("/" + rest[0] + "0" + rest[1] + "4" + (char)(rest.Length - 2 + 0x20) + rest.Substring(2));
                break;
            case 29: if (rest.Length > 0) s.Raw(rest); break;
        }
    }

    private static void Wide(string rest, PlayerPacketSteps s, int[] table, int count, bool known)
    {
        if (rest.Length < count) return;
        string head = "";
        for (int i = 0; i < count; i++) head += (char)(table[i] + 0x20) + rest[i].ToString();
        string tail = s.Decode(rest.Substring(count));
        s.Forward(head + (char)(table[count] + 0x20) + (char)(tail.Length + 0x20) + tail);
        if (known && s.SelfIsPlayer()) s.Selected();
    }
}

/// <summary>Runs the script the server sent with a thing: the script starts again from its first statement each time an event is raised, and conditions on the event's name hold while it runs.</summary>
public sealed class NpcScriptHost
{
    private const int StepLimit = 20000;
    private readonly HashSet<string> events = new();
    private readonly ScriptVariables mine = new(), level = new();

    /// <summary>The object's own "this." variables, which the debugger lists (original +0x208).</summary>
    public IReadOnlyCollection<ScriptCell> Own => mine.All;

    /// <summary>The ten numbers save[0] to save[9] of the object (properties 23 to 32).</summary>
    public double[] Saves { get; } = new double[10];

    /// <summary>The object's own hearts (in halves), money, ammunition and equipment powers (properties 4 to 11).</summary>
    public int HalfHearts, Rupees, Darts, Bombs, GlovePower, SwordPower, ShieldPower, BombPower;

    /// <summary>The object's alignment (property 33).</summary>
    public int Alignment;

    private static int Slot(ScriptNode node) => ScriptMath.Round(ScriptValues.Value(node.Parts[1])) is var at and >= 0 and < 10 ? at : -1;
    private ScriptInterpreter? run;
    private ScriptScope? _scope;
    private Action<ScriptOperation>? _install;

    /// <summary>What the debugger shows for a word of the script, evaluated in this object (original 0x55D020); empty for nothing to show.</summary>
    public string Inspect(string word)
    {
        word = word.Trim();
        if (run is null || _scope is null || word.Length == 0 || word.EndsWith("()", StringComparison.Ordinal) || double.TryParse(word, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) return "";
        if (word.Length >= 4 && word[^4] == '.')
        {
            string kind = word[^4..].ToLowerInvariant(), file = word.ToLowerInvariant();
            if (file.IndexOf("/\\", StringComparison.Ordinal) is var cut and >= 0) file = file[(cut + 2)..];
            if (kind is ".png" or ".mng" or ".gif") return PictureSize(word) is { } size ? $"image {file} ({size.Width},{size.Height})" : "";
            if (kind is ".wav" or ".txt") return "";
        }
        if (word.Contains('#')) return word + " = " + Expand(word);
        static string Number(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if ((mine.Find(word, false) ?? level.Find(word, false)) is { IsArray: true } array) return word + " = {" + string.Join(",", array.Elements.Select(Number)) + "}";
        ScriptStatementCompiler probe = new();
        probe.Expressions.LevelVariables = true;
        probe.Compile("if ((" + word + ")+0) {\u00A7}");
        if (probe.Statements.Count == 0) return word + " = ";
        _ = new ScriptInterpreter(probe, _scope, new Dictionary<int, Action<ScriptStatement>>(), Functions);
        foreach (ScriptOperation operation in probe.Expressions.Operations) _install!(operation);
        double value = ScriptValues.Value(probe.Statements[0].Expressions[0]);
        bool set = value == 0 && (word.StartsWith("this.", StringComparison.Ordinal) ? _scope.ThisFlag(word[5..]) : _scope.PlayerFlag(word));
        return word + " = " + (set ? " true" : Number(value) + (value == 1 ? " (true)" : value == 0 ? " (false)" : ""));
    }
    private (string Event, List<string> Parameters)? _waiting;
    public ScriptDebugger Debugger { get; set; } = ScriptDebugger.Shared;
    public string Compiled => run?.Source ?? "";

    /// <summary>The state the script's commands write.</summary>
    public ScriptNpc Npc { get; } = new();

    /// <summary>Compiles the text (section signs are line breaks); false when it has nothing to run.</summary>
    /// <summary>The events the compiled script names, one bit each in the order of the compiler's event list.</summary>
    public int UsedEvents { get; private set; }

    public bool Compile(string script)
    {
        if (run is not null && Debugger.Held == run) Debugger.Run();
        _waiting = null;
        run = null;
        if (script.Trim().Length == 0) return false;
        SetObject[] objects = TileObjects.ToArray();
        ScriptStatementCompiler compiled = new() { ObjectNames = objects.Select(item => item.Name).ToArray() };
        compiled.Expressions.LevelVariables = true;
        compiled.Compile(script.Replace("\r", "").Replace('\n', '\u00A7'));
        UsedEvents = compiled.Expressions.Flags;
        ScriptScope scope = new() { ThisVariable = mine.Find, LevelVariable = level.Find, ThisFlag = name => events.Contains(name) || Flags.Contains(name), PlayerFlag = name => events.Contains(name) || Flags.Contains(name) || Says(name) };
        Dictionary<int, Action<ScriptStatement>> runners = new();
        _scope = scope;
        run = new ScriptInterpreter(compiled, scope, runners, Functions) { Debugger = Debugger, Source = ScriptDebugger.Key(script), Owner = this };
        runners[0x4ED50C] = statement =>
        {
            if ((int)statement.Value is var at && at >= 0 && at < objects.Length) Stamp(objects[at], Whole(statement, 0), Whole(statement, 1));
        };
        foreach (ScriptOperation operation in compiled.Expressions.Operations) Install(operation);
        _install = Install;
        void Install(ScriptOperation operation)
        {
            switch (operation.Name)
            {
                case "x": (operation.Evaluate, operation.Assign) = (_ => X.Get() + CornerOffset().X, (_, value) => X.Set(ScriptValues.Value(value) - CornerOffset().X)); break;
                case "y": (operation.Evaluate, operation.Assign) = (_ => Y.Get() + CornerOffset().Y, (_, value) => Y.Set(ScriptValues.Value(value) - CornerOffset().Y)); break;
                case "playerrupees":
                    operation.Evaluate = _ => Stats.Rupees;
                    operation.Assign = (_, value) =>
                    {
                        double wanted = ScriptValues.Value(value);
                        if (wanted is < 0 or > 9999999) return;
                        Stats.Rupees = Coordinates.Floor(wanted);
                        Changed(3);
                    };
                    break;
                case "playerhearts" or "playerhp":
                    operation.Evaluate = _ => Stats.HalfHearts / 2.0;
                    operation.Assign = (_, value) =>
                    {
                        if (SpecialWorld() || AwaitingLevel()) return;
                        double wanted = Math.Min(ScriptValues.Value(value), Math.Max(0, Stats.MaxHearts));
                        if ((Swimming() || PausedNow() && !Sparring()) && wanted * 2 < Stats.HalfHearts) return;
                        if (Stats.Alignment < 40 && wanted * 2 > Stats.HalfHearts) return;
                        if (wanted * 2 < Stats.HalfHearts) { HidePlayer(0); Unpause(); }
                        Stats.HalfHearts = Math.Max(0, (int)Math.Round(wanted * 2));
                        if (wanted <= 0) Dying();
                        Changed(2);
                        ClearWeaponImages();
                    };
                    break;
                case "playerdarts":
                    operation.Evaluate = _ => Stats.Arrows;
                    operation.Assign = (_, value) => Count(ScriptValues.Value(value), 4, wanted => Stats.Arrows = wanted);
                    break;
                case "playerbombs":
                    operation.Evaluate = _ => Stats.Bombs;
                    operation.Assign = (_, value) => Count(ScriptValues.Value(value), 5, wanted => Stats.Bombs = wanted);
                    break;
                case "playerfullhearts" or "playermaxhp": operation.Evaluate = _ => Stats.MaxHearts; break;
                case "playerattachid": operation.Evaluate = _ => RideNumber(); break;
                case "players" when operation.Evaluator is 0x4F4778 or 0x4F4C1C or 0x4F4C70 or 0x4F488C:
                {
                    int field = operation.Evaluator;
                    operation.Evaluate = node => PlayerOf(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } asked ? field switch { 0x4F4778 => asked == Stats ? OwnSprite() : SpecialWorld() ? 0 : NumberedAnimations.Sprite(asked.Gani, asked.Step), 0x4F488C when asked != Stats => asked.Step, _ when asked != Stats => 0, 0x4F4C1C => RideNumber(), 0x4F4C70 => Riding() ? 1 : 0, _ => PlayerStep() } : 0;
                    break;
                }
                case "nwhour": operation.Evaluate = _ => 14; break;
                case "nwmin": operation.Evaluate = _ => 0; break;
                case "nwtime": operation.Evaluate = _ => 14 * 60; break;
                case "playerpaused": operation.Evaluate = _ => PausedNow() && !Sparring() ? 1 : 0; break;
                case "getz": operation.Evaluate = node => Height(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])); break;
                case "z": (operation.Evaluate, operation.Assign) = (_ => GuardedCalls.StandingHeight(null, KeptHeight is not null, false, KeptHeight ?? 0, () => Height(X.Get() + CornerOffset().X, Y.Get() + CornerOffset().Y)), (_, value) => KeptHeight = ScriptValues.Value(value) is var z && z is >= -50 and <= 170 ? z : null); break;
                case "playerz": (operation.Evaluate, operation.Assign) = (_ => GuardedCalls.StandingHeight(null, Stats.KeptHeight is not null, false, Stats.KeptHeight ?? 0, () => Height(PlayerAt(0)?.X ?? Player().X, PlayerAt(0)?.Y ?? Player().Y)), (_, value) => Stats.KeptHeight = ScriptValues.Value(value) is var z && z is >= -50 and <= 170 ? z : null); break;
                case "npcs" when operation.Evaluator is 0x4F6FE0: (operation.Evaluate, operation.Assign) = (node => ThingAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } there ? GuardedCalls.StandingHeight(null, HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0])))?.KeptHeight is not null, false, HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0])))?.KeptHeight ?? 0, () => Height(there.X, there.Y)) : 0, (target, value) => { if (HostAt(ScriptMath.Round(ScriptValues.Value(target.Parts[0]))) is { } raised) raised.KeptHeight = ScriptValues.Value(value) is var z && z is >= -50 and <= 170 ? z : null; }); break;
                case "players" when operation.Evaluator is 0x4F4844: operation.Evaluate = node => PlayerAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } there ? Height(there.X, there.Y) : 0; break;
                case "playeranistep": operation.Evaluate = _ => PlayerStep(); break;
                case "followsplayer": operation.Evaluate = _ => Follows() ? 1 : 0; break;
                case "playerattachtype": operation.Evaluate = _ => Riding() ? 1 : 0; break;
                case "playerdir": (operation.Evaluate, operation.Assign) = (_ => Stats.Direction, (_, value) => { int way = ScriptMath.Round(ScriptValues.Value(value)); Stats.Direction = way < 0 ? (4 - -way % 4) % 4 : way % 4; }); break;
                case "playerglovepower": (operation.Evaluate, operation.Assign) = (_ => Stats.Glove, (_, value) => { if (ScriptValues.Value(value) >= 0) Stats.Glove = ScriptMath.Round(ScriptValues.Value(value)); }); break;
                case "npcs" when operation.Evaluator is 0x4F685C or 0x4F68C4:
                {
                    bool down = operation.Evaluator == 0x4F68C4;
                    operation.Evaluate = node => ThingAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } place ? down ? place.Y : place.X : 0;
                    operation.Assign = (target, value) => { if (HostAt(ScriptMath.Round(ScriptValues.Value(target.Parts[0]))) is not { } moved) return; if (ScriptValues.Value(value) is var spot && (OnAMap() || spot is >= 0 and < 64)) (down ? moved.Y : moved.X).Set(spot - (down ? moved.CornerOffset().Y : moved.CornerOffset().X)); moved._moves.Clear(); moved.Unfollow(); };
                    break;
                }
                case "imgwidth" or "imgheight":
                {
                    bool tall = operation.Name == "imgheight";
                    operation.Evaluate = node => PictureSize(Spelled(node.Parts[0]).Trim()) is { } size ? tall ? size.Height : size.Width : 0;
                    break;
                }
                case "width" or "height" or "npcs" when operation.Evaluator is 0x4F692C or 0x4F699C:
                {
                    bool upright = operation.Evaluator == 0x4F699C;
                    operation.Evaluate = node => ThingSize(node.Parts[0] is { } index ? ScriptMath.Round(ScriptValues.Value(index)) : -1) is { } size ? (upright ? size.Height : size.Width) / 16.0 : 0;
                    break;
                }
                case "playeronline": operation.Evaluate = _ => Online() ? 1 : 0; break;
                case "compus" when operation.Evaluator is 0x4F657C or 0x4F65E8 or 0x4F6654 or 0x4F66BC or 0x4F6724 or 0x4F678C or 0x4F67F4:
                {
                    int evaluator = operation.Evaluator;
                    operation.Evaluate = node => ComputerAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } found ? evaluator switch { 0x4F657C => found.X, 0x4F65E8 => found.Y, 0x4F6654 => found.Kind, 0x4F66BC => found.Direction, 0x4F6724 => found.NextDirection, 0x4F678C => found.Power, _ => found.State } : 0;
                    operation.Assign = (target, value) =>
                    {
                        if (ComputerAt(ScriptMath.Round(ScriptValues.Value(target.Parts[0]))) is not { } found) return;
                        double wanted = ScriptValues.Value(value);
                        int whole = ScriptMath.Round(wanted);
                        switch (evaluator)
                        {
                            case 0x4F657C: if (wanted is >= 0 and < 64) found.SetX(wanted); break;
                            case 0x4F65E8: if (wanted is >= 0 and < 64) found.SetY(wanted); break;
                            case 0x4F6654: if (wanted is >= 0 and < 10) found.Kind = whole; break;
                            case 0x4F66BC: if (wanted is >= 0 and < 4) found.Direction = whole; break;
                            case 0x4F6724: if (wanted is >= 0 and < 4) found.NextDirection = whole; break;
                            case 0x4F678C: if (wanted >= 1) found.Power = whole; break;
                            default: if (wanted is >= 0 and < 10) found.State = whole; break;
                        }
                    };
                    break;
                }
                case "signs" when operation.Evaluator is 0x4F5850 or 0x4F58B8:
                {
                    bool across = operation.Evaluator == 0x4F5850;
                    operation.Evaluate = node => SignAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is var found ? across ? found.X : found.Y : 0;
                    break;
                }
                case "bombs" when operation.Evaluator is 0x4F5920 or 0x4F598C or 0x4F59F8 or 0x4F5A60:
                case "items" when operation.Evaluator is 0x4F5AD0 or 0x4F5B3C or 0x4F5BA8 or 0x4F5C40:
                {
                    (bool bombs, int field) = (operation.Name == "bombs", operation.Evaluator);
                    operation.Evaluate = node => LyingAt(bombs, ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } found ? field switch { 0x4F5920 or 0x4F5AD0 => found.X, 0x4F598C or 0x4F5B3C => found.Y, 0x4F59F8 or 0x4F5BA8 => found.Kind, _ => found.Time } : 0;
                    break;
                }
                case "explos" when operation.Evaluator is 0x4F5D98: operation.Evaluate = node => FlamePower(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))); break;
                case "explos" when operation.Evaluator is 0x4F5E7C: operation.Evaluate = node => FlameWay(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))); break;
                case "explos" when operation.Evaluator is 0x4F5CB0 or 0x4F5D24 or 0x4F5E04:
                {
                    int field = operation.Evaluator;
                    operation.Evaluate = node => FlameAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } found ? field switch { 0x4F5CB0 => found.X, 0x4F5D24 => found.Y, _ => found.Time } : 0;
                    break;
                }
                case "gravity": (operation.Evaluate, operation.Assign) = (_ => Gravity.Value, (_, value) => Gravity.Value = ScriptValues.Value(value)); break;
                case "playerhurted": operation.Evaluate = _ => Reeling() ? 1 : 0; break;
                case "playerheadset": (operation.Evaluate, operation.Assign) = (_ => HeadNumber(Worn('3')), (_, value) => { if (ScriptValues.Value(value) is >= 0 and < 100 and var head) Dress(11, "head" + ScriptMath.Round(head).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png"); }); break;
                case "carriesnpc": operation.Evaluate = _ => Worn('6').Length > 0 ? 1 : 0; break;
                case "npcs" when operation.Evaluator is 0x4F6B78 or 0x4F6EA8:
                {
                    bool timed = operation.Evaluator == 0x4F6B78;
                    operation.Evaluate = node => HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } other ? timed ? other._timeout / 20.0 : other.Facing : 0;
                    operation.Assign = (target, value) =>
                    {
                        if (HostAt(ScriptMath.Round(ScriptValues.Value(target.Parts[0]))) is not { } other) return;
                        double wanted = ScriptValues.Value(value);
                        if (timed) other._timeout = ScriptMath.Round(Math.Max(0.0, wanted) * 20.0);
                        else if (wanted is >= 0 and < 4) other.Facing = ScriptMath.Round(wanted);
                    };
                    break;
                }
                case "npcs" when operation.Evaluator == 0x4F6DB8: operation.Evaluate = node => HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0])))?.ThingNumber() ?? 0; break;
                case "npcs" when operation.Evaluator is 0x4F6CF0 or 0x4F6D54:
                {
                    bool across = operation.Evaluator == 0x4F6CF0;
                    operation.Evaluate = node => HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } struck ? across ? struck.HurtWay.X : struck.HurtWay.Y : 0;
                    operation.Assign = (target, value) => { if (HostAt(ScriptMath.Round(ScriptValues.Value(target.Parts[0]))) is { } struck) struck.HurtWay = across ? (Math.Clamp(ScriptValues.Value(value), -1.0, 1.0), struck.HurtWay.Y) : (struck.HurtWay.X, Math.Clamp(ScriptValues.Value(value), -1.0, 1.0)); };
                    break;
                }
                case "npcs" when operation.Evaluator is 0x4F6A0C or 0x4F6A68 or 0x4F6AC4 or 0x4F6B20 or 0x4F6BDC or 0x4F6C38 or 0x4F6C94 or 0x4F6F78:
                {
                    int field = operation.Evaluator;
                    operation.Evaluate = node => HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } owner ? field switch { 0x4F6A0C => owner.Rupees, 0x4F6A68 => owner.Darts, 0x4F6AC4 => owner.Bombs, 0x4F6B20 => owner.HalfHearts / 2.0, 0x4F6BDC => owner.GlovePower, 0x4F6C38 => owner.SwordPower, 0x4F6C94 => owner.ShieldPower, _ => owner.Alignment } : 0;
                    operation.Assign = (target, value) =>
                    {
                        if (HostAt(ScriptMath.Round(ScriptValues.Value(target.Parts[0]))) is not { } owner) return;
                        if (field == 0x4F6B20)
                        {
                            int before = owner.HalfHearts, after = Math.Max(0, ScriptMath.Round(ScriptValues.Value(value) * 2.0));
                            if (SpecialWorld() || after == before) return;
                            owner.HalfHearts = after;
                            if (owner.Figure is not { } figure) { owner.Counter = (5, after / 2.0, 20); return; }
                            if (after < before) owner.PlaySoundAt(figure.Male ? "lift.wav" : "lift2.wav", owner.X.Get() + 1.5, owner.Y.Get() + 2.0);
                            if (after > 0) (figure.HeartTicks, figure.HalfHearts) = (60, after);
                            return;
                        }
                        int count = Math.Max(0, ScriptMath.Round(ScriptValues.Value(value)));
                        switch (field)
                        {
                            case 0x4F6A0C: owner.Rupees = count; break;
                            case 0x4F6A68: owner.Darts = count; break;
                            case 0x4F6AC4: owner.Bombs = count; break;
                            case 0x4F6BDC: owner.GlovePower = count; break;
                            case 0x4F6C38: owner.SwordPower = count; break;
                            case 0x4F6C94: owner.ShieldPower = count; break;
                            default: owner.Alignment = ScriptMath.Round(Math.Clamp(ScriptValues.Value(value), 0.0, 100.0)); break;
                        }
                    };
                    break;
                }
                case "npcs" when operation.Evaluator == 0x4F7038: operation.Evaluate = node => HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0])))?.Figure?.Step ?? 0; break;
                case "npcs" when operation.Evaluator == 0x4F6F10: operation.Evaluate = node => SpecialWorld() ? 0 : HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0])))?.SpriteNumber() ?? 0; operation.Assign = (target, value) => HostAt(ScriptMath.Round(ScriptValues.Value(target.Parts[0])))?.SetSprite(ScriptValues.Value(value)); break;
                case "sprite" when operation.Evaluator == 0x4F6F10: (operation.Evaluate, operation.Assign) = (_ => SpriteNumber(), (_, value) => SetSprite(ScriptValues.Value(value))); break;
                case "npcs" when operation.Evaluator == 0x4F6E14: (operation.Evaluate, operation.Assign) = (node => HostAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } kept && Slot(node) is >= 0 and var slot ? kept.Saves[slot] : 0, (target, value) => { if (HostAt(ScriptMath.Round(ScriptValues.Value(target.Parts[0]))) is { } kept && Slot(target) is >= 0 and var slot) kept.Saves[slot] = ScriptValues.Value(value); }); break;
                case "testbomb" or "testitem":
                {
                    bool bombs = operation.Name == "testbomb";
                    operation.Evaluate = node => LyingUnder(bombs, ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1]));
                    break;
                }
                case "testplayer": operation.Evaluate = node => PlayerUnder(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])); break;
                case "playerscount": operation.Evaluate = _ => PlayerCount(); break;
                case "players" when operation.Evaluator is 0x4F4228 or 0x4F42B0:
                {
                    bool upright = operation.Evaluator == 0x4F42B0;
                    operation.Evaluate = node => PlayerAt(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } place ? upright ? place.Y : place.X : 0;
                    break;
                }
                case "players" when operation.Evaluator is 0x4F4360 or 0x4F43C8 or 0x4F4430 or 0x4F4498 or 0x4F44F4 or 0x4F455C or 0x4F45D0 or 0x4F4638 or 0x4F46A0 or 0x4F499C or 0x4F4A04 or 0x4F4708 or 0x4F48D4 or 0x4F4944:
                {
                    int field = operation.Evaluator;
                    operation.Evaluate = node => PlayerOf(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is { } who ? field switch
                    {
                        0x4F4360 => who.Rupees, 0x4F43C8 => who.Arrows, 0x4F4430 => who.Bombs, 0x4F4498 => who.HalfHearts / 2.0, 0x4F44F4 => who.MaxHearts, 0x4F455C => who.Direction,
                        0x4F45D0 => who.Glove, 0x4F4638 => who.SwordPower, 0x4F46A0 => who.ShieldPower, 0x4F4708 => HeadNumber(who.Head), 0x4F48D4 => who.Id, 0x4F4944 => double.TryParse(who.Chat.Split(' ', '$', '&', '!', '?', '.', ',', ';', '\u20AC')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number) ? number : 0, 0x4F499C => who.MagicPoints, _ => who.Alignment
                    } : 0;
                    break;
                }
                case "waterheight": (operation.Evaluate, operation.Assign) = (_ => WaterLevel(), (_, value) => Flood(ScriptValues.Value(value))); break;
                case "playersprite": (operation.Evaluate, operation.Assign) = (_ => OwnSprite(), (_, value) => PlayerSprite = ScriptMath.Round(ScriptValues.Value(value))); break;
                case "testhorse": operation.Evaluate = node => HorseUnder(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])); break;
                case "hurtdx": operation.Evaluate = _ => HurtWay.X; break;
                case "hurtdy": operation.Evaluate = _ => HurtWay.Y; break;
                case "actionplayer": operation.Evaluate = _ => ActingPlayer(); break;
                case "arrowscount": operation.Evaluate = _ => Arrows().Count; break;
                case "arrows" when operation.Evaluator is 0x4F61B0 or 0x4F6218:
                {
                    bool from = operation.Evaluator == 0x4F6218;
                    operation.Evaluate = node => ScriptMath.Round(ScriptValues.Value(node.Parts[0])) is var at && at >= 0 && at < Arrows().Count ? from ? Arrows()[at].Origin : Arrows()[at].Mode : 0;
                    break;
                }
                case "arrows" when operation.Evaluator is 0x4F5EF0 or 0x4F5F5C or 0x4F5FC8 or 0x4F60D8 or 0x4F6144:
                {
                    int part = operation.Evaluator == 0x4F5FC8 ? 4 : operation.Evaluator == 0x4F5EF0 ? 0 : operation.Evaluator == 0x4F5F5C ? 1 : operation.Evaluator == 0x4F60D8 ? 2 : 3;
                    operation.Evaluate = node => ScriptMath.Round(ScriptValues.Value(node.Parts[0])) is var at && at >= 0 && at < Arrows().Count && Arrows()[at] is var shot ? part == 0 ? shot.X : part == 1 ? shot.Y : part == 2 ? shot.Dx : part == 3 ? shot.Dy : Math.Abs(shot.Dx) >= Math.Abs(shot.Dy) ? shot.Dx < 0 ? 1 : 3 : shot.Dy < 0 ? 0 : 2 : 0;
                    break;
                }
                case "testexplo": operation.Evaluate = node => ExplosionUnder(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])); break;
                case "isleader": operation.Evaluate = _ => Leads() ? 1 : 0; break;
                case "levelorgx": operation.Evaluate = _ => LevelOrigin().X; break;
                case "levelorgy": operation.Evaluate = _ => LevelOrigin().Y; break;
                case "tiletype": operation.Evaluate = node => TileType(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])); break;
                case "playerhurtdx": operation.Evaluate = _ => Knock().X; break;
                case "playerhurtdy": operation.Evaluate = _ => Knock().Y; break;
                case "playerhurtpower": operation.Evaluate = _ => KnockPower(); break;
                case "playerismale": operation.Evaluate = _ => IsMale() ? 1 : 0; break;
                case "playerisfemale": operation.Evaluate = _ => IsMale() ? 0 : 1; break;
                case "exploscount": operation.Evaluate = _ => Explosions(); break;
                case "horsescount": operation.Evaluate = _ => Stable().Count; break;
                case "horses" when operation.Evaluator is 0x4F6430 or 0x4F64A0:
                {
                    bool power = operation.Evaluator == 0x4F64A0;
                    operation.Evaluate = node => HorseLoad(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) is var load && power ? load.Power : load.Bombs;
                    break;
                }
                case "horses" when operation.Evaluator is 0x4F63C0: operation.Evaluate = node => HorseFed(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))); break;
                case "horses" when operation.Evaluator is 0x4F6508: operation.Evaluate = node => HorseSwims(ScriptMath.Round(ScriptValues.Value(node.Parts[0]))) ? 1 : 0; break;
                case "horses" when operation.Evaluator is 0x4F6280 or 0x4F62EC or 0x4F6358:
                {
                    int field = operation.Evaluator;
                    operation.Evaluate = node => ScriptMath.Round(ScriptValues.Value(node.Parts[0])) is var at && at >= 0 && at < Stable().Count ? field == 0x4F6280 ? Stable()[at].X : field == 0x4F62EC ? Stable()[at].Y : Stable()[at].Direction : 0;
                    break;
                }
                case "playeronhorse": operation.Evaluate = _ => OnHorse() ? 1 : 0; break;
                case "playerattached": operation.Evaluate = _ => Riding() ? 1 : 0; break;
                case "peltwithbush" or "peltwithsign" or "peltwithvase" or "peltwithstone" or "peltwithblackstone" or "peltwithnpc":
                    string thrown = operation.Name[8..];
                    operation.Evaluate = _ => PeltedBy == thrown ? 1 : 0;
                    break;
                case "testsign": operation.Evaluate = node => SignUnder(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])); break;
                case "testcompu": operation.Evaluate = node => SpecialWorld() ? -1 : ComputerUnder(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])); break;
                case "onwater": operation.Evaluate = node => WaterAt(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])) ? 1 : 0; break;
                case "nopkzone": operation.Evaluate = _ => Peaceful() ? 1 : 0; break;
                case "issparringzone": operation.Evaluate = _ => Sparring() ? 1 : 0; break;
                case "playerfreezetime": (operation.Evaluate, operation.Assign) = (_ => FreezeTicks() < 0 ? -1 : FreezeTicks() / 20.0, (_, value) => { if (!SpecialWorld()) Freeze(ScriptMath.Round(Math.Clamp(ScriptValues.Value(value), 0.0, 30.0) * 20.0)); }); break;
                case "playersays2": operation.Evaluate = node => node.Parts[1] is { } word && ScriptMath.Round(ScriptValues.Value(node.Parts[0])) is var number && HasWord((number == 0 ? Spoken : PlayerOf(number)?.Chat ?? "").Trim().ToLowerInvariant(), Spelled(word).Trim().ToLowerInvariant()) ? 1 : 0; break;
                case "musiclen" or "musicpos":
                {
                    bool whole = operation.Name == "musiclen";
                    operation.Evaluate = _ => MusicSeconds(whole);
                    break;
                }
                case "playersaysnumber": operation.Evaluate = _ => double.TryParse(Spoken.Split(' ', '$', '&', '!', '?', '.', ',', ';', '\u20AC')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double said) ? said : 0; break;
                case "canspin": operation.Evaluate = _ => Spins() ? 1 : 0; break;
                case "lighteffectsenabled": operation.Evaluate = _ => OnlineWorld.LightsEnabled() ? 1 : 0; break;
                case "wasshooted": operation.Evaluate = _ => ShotBy != 0 ? 1 : 0; break;
                case "shotbyplayer": operation.Evaluate = _ => ShotBy == 1 ? 1 : 0; break;
                case "shotbybaddy": operation.Evaluate = _ => ShotBy == 2 ? 1 : 0; break;
                case "textheight": operation.Evaluate = node => ScriptMath.Round(ScriptValues.Value(node.Parts[0]) * 24); break;
                case "textwidth": operation.Evaluate = node => Math.Round(MeasureText(Spelled(node.Parts[1]).Trim() + "@" + Spelled(node.Parts[2]).Trim() + "@" + Spelled(node.Parts[3]).Trim(), ScriptMath.Round(ScriptValues.Value(node.Parts[0]) * 24))); break;
                case "screenx": operation.Evaluate = node => Math.Round(ScriptValues.Value(node.Parts[0]) * 16 - CameraCorner().X); break;
                case "screeny": operation.Evaluate = node => Math.Round(ScriptValues.Value(node.Parts[1]) * 16 - CameraCorner().Y); break;
                case "worldx": operation.Evaluate = node => (ScriptValues.Value(node.Parts[0]) + CameraCorner().X) / 16; break;
                case "worldy": operation.Evaluate = node => (ScriptValues.Value(node.Parts[1]) + CameraCorner().Y) / 16; break;
                case "keycode": operation.Evaluate = node => Spelled(node.Parts[0]) is { Length: > 0 } typed ? typed[0] is >= 'a' and <= 'z' ? typed[0] - 32 : typed[0] is >= 'A' and <= 'Z' ? typed[0] + 256 : typed[0] is >= '0' and <= '9' or ' ' ? typed[0] : -1 : -1; break;
                case "keydown2": operation.Evaluate = node =>
                {
                    int asked = ScriptMath.Round(ScriptValues.Value(node.Parts[0])), key = asked & 0xFF;
                    bool exact = ScriptMath.Round(ScriptValues.Value(node.Parts[1])) == 0;
                    return VirtualKey(key) && (!exact || VirtualKey(16) == ((asked & 0x100) != 0) && VirtualKey(17) == ((asked & 0x200) != 0) && VirtualKey(18) == ((asked & 0x400) != 0)) ? 1 : 0;
                }; break;
                case "playerreading": operation.Evaluate = _ => Reads() ? 1 : 0; break;
                case "onmapx": operation.Evaluate = node => MapPlace(Spelled(node.Parts[0])).X; break;
                case "onmapy": operation.Evaluate = node => MapPlace(Spelled(node.Parts[0])).Y; break;
                case "groundheights": (operation.Evaluate, operation.Assign) = (node => ScriptMath.Round(ScriptValues.Value(node.Parts[0])) is >= 0 and < 7 and var at ? GroundHeights[at] : 0, (node, value) => { if (ScriptMath.Round(ScriptValues.Value(node.Parts[0])) is >= 0 and < 7 and var at) GroundHeights[at] = ScriptValues.Value(value); }); break;
                case "isonmap": operation.Evaluate = _ => LevelOnMap() ? 1 : 0; break;
                case "nwday" or "nwweek" or "nwweekday" or "nwmonth": operation.Evaluate = _ => 1; break;
                case "testnpc": operation.Evaluate = node => ThingUnder(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])); break;
                case "exp": operation.Evaluate = node => Math.Exp(ScriptValues.Value(node.Parts[0])); break;
                case "log": operation.Evaluate = node => Math.Log(ScriptValues.Value(node.Parts[1])) / Math.Log(ScriptValues.Value(node.Parts[0])) is var made && double.IsFinite(made) ? made : 0; break;
                case "aindexof": operation.Evaluate = node => node.Parts[1] is { } set ? ScriptCell.IndexOf(scope.Find(set, false) is { IsArray: true } held ? held.Elements : set.Items?.Select(ScriptValues.Value) ?? new[] { ScriptValues.Value(set) }, ScriptValues.Value(node.Parts[0])) : -1; break;
                case "anistep": operation.Evaluate = _ => PlayerStep(); break;
                case "playermap": operation.Evaluate = _ => MapOpened() ? 1 : 0; break;
                case "downloadpos": operation.Evaluate = _ => Downloaded(); break;
                case "save":
                    operation.Evaluate = node => Slot(node) is >= 0 and var at ? Saves[at] : 0;
                    operation.Assign = (target, value) => { if (Slot(target) is >= 0 and var at) Saves[at] = ScriptValues.Value(value); };
                    break;
                case "playerswordpower": operation.Evaluate = _ => Stats.SwordPower; break;
                case "playershieldpower": operation.Evaluate = _ => Stats.ShieldPower; break;
                case "playermp": (operation.Evaluate, operation.Assign) = (_ => Stats.MagicPoints, (_, value) => Stats.MagicPoints = ScriptMath.Round(Math.Clamp(ScriptValues.Value(value), 0.0, 100.0))); break;
                case "playerap": (operation.Evaluate, operation.Assign) = (_ => Stats.Alignment, (_, value) => (Stats.Alignment, Stats.NameTicks) = (ScriptMath.Round(Math.Clamp(ScriptValues.Value(value), 0.0, 100.0)), 60)); break;
                case "hasweapon": operation.Evaluate = node => HasWeapon(Written(node)) ? 1 : 0; break;
                case "strequals": operation.Evaluate = node => Texts(Written(node)) is var (first, second) && first == second ? 1 : 0; break;
                case "startswith": operation.Evaluate = node => Texts(Written(node)) is var (prefix, whole) && whole.StartsWith(prefix, StringComparison.Ordinal) ? 1 : 0; break;
                case "strcontains": operation.Evaluate = node => Texts(Written(node)) is var (text, word) && HasWord(text, word) ? 1 : 0; break;
                case "keydown": operation.Evaluate = node => Coordinates.Floor(ScriptValues.Value(node.Parts[0])) is >= 0 and <= 10 and var key && KeyDown(key) ? 1 : 0; break;
                case "onwall": operation.Evaluate = node => OnWall(ScriptValues.Value(node.Parts[0]), ScriptValues.Value(node.Parts[1])) ? 1 : 0; break;
                case "strlen": operation.Evaluate = node => Expand(Written(node)).Trim().Length; break;
                case "strtofloat": operation.Evaluate = node => double.TryParse(Expand(Written(node)).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number) ? number : 0; break;
                case "indexof": operation.Evaluate = node => Texts(Written(node)) is var (part, whole) && part.Length > 0 ? whole.IndexOf(part, StringComparison.Ordinal) : -1; break;
                case "ascii": operation.Evaluate = node => Expand(Written(node)).Trim() is [char first, ..] ? first : 0; break;
                case "tokenscount": operation.Evaluate = _ => _tokens.Length; break;
                case "getflagkeys":
                    operation.Evaluate = node =>
                    {
                        string prefix = Expand(Written(node)), start = prefix.ToLowerInvariant();
                        bool own = start.StartsWith("this.", StringComparison.Ordinal);
                        start = own ? start[5..] : start;
                        System.Collections.Generic.List<string> names = (own ? _ownStrings : Strings).Where(pair => pair.Value.Length > 0 && pair.Key.StartsWith("this.", StringComparison.Ordinal) == own && !pair.Key.StartsWith("local.", StringComparison.Ordinal)).Select(pair => own ? pair.Key[5..] : pair.Key).Where(name => name.StartsWith(start, StringComparison.Ordinal)).ToList();
                        names.Sort(StringComparer.OrdinalIgnoreCase);
                        (node.Items, node.IsList) = (names.Select(name => WholeNumber.TryRead(name.Length > prefix.Length ? name[prefix.Length..] : "", out int number) && number >= 0 ? new ScriptNode(number.ToString(System.Globalization.CultureInfo.InvariantCulture), null, number) : null).OfType<ScriptNode>().ToList(), true);
                        return 0;
                    };
                    break;
                case "weaponsenabled": operation.Evaluate = _ => Stats.WeaponsEnabled ? 1 : 0; break;
                case "isweapon": operation.Evaluate = _ => IsWeapon() ? 1 : 0; break;
                case "playerswimming": operation.Evaluate = _ => Swimming() ? 1 : 0; break;
                case "visible": operation.Evaluate = _ => Hidden ? 0 : 1; break;
                case "npcscount": operation.Evaluate = _ => Counts().Things; break;
                case "selectedsword": (operation.Evaluate, operation.Assign) = (_ => Sword(), (_, value) => Pick(true, ScriptValues.Value(value))); break;
                case "signscount": operation.Evaluate = _ => Counts().Signs; break;
                case "weaponscount": operation.Evaluate = _ => Counts().Weapons; break;
                case "mousex": (operation.Evaluate, operation.Assign) = (_ => Mouse().X, (_, value) => PlaceMouse(ScriptValues.Value(value), Mouse().Y)); break;
                case "mousewheeldelta": operation.Evaluate = _ => WheelDelta(); break;
                case "mousey": (operation.Evaluate, operation.Assign) = (_ => Mouse().Y, (_, value) => PlaceMouse(Mouse().X, ScriptValues.Value(value))); break;
                case "compuscount": operation.Evaluate = _ => Computers(); break;
                case "itemscount": operation.Evaluate = _ => Lying().Items; break;
                case "bombscount": operation.Evaluate = _ => Lying().Bombs; break;
                case "selectedweapon": (operation.Evaluate, operation.Assign) = (_ => Lying().Weapon, (_, value) => Pick(false, ScriptValues.Value(value))); break;
                case "screenwidth": operation.Evaluate = _ => Screen().Width; break;
                case "screenheight": operation.Evaluate = _ => Screen().Height; break;
                case "mousescreenx": operation.Evaluate = _ => Screen().X; break;
                case "mousescreeny": operation.Evaluate = _ => Screen().Y; break;
                case "mousebuttons": operation.Evaluate = _ => Screen().Buttons; break;
                case "leftmousebutton": operation.Evaluate = _ => Screen().Buttons & 1; break;
                case "rightmousebutton": operation.Evaluate = _ => Screen().Buttons >> 1 & 1; break;
                case "middlemousebutton": operation.Evaluate = _ => Screen().Buttons >> 2 & 1; break;
                case "carrying": operation.Evaluate = _ => Held() >= 0 ? 1 : 0; break;
                case "carriesbush": operation.Evaluate = _ => Held() == 261 ? 1 : 0; break;
                case "carriessign": operation.Evaluate = _ => Held() == 267 ? 1 : 0; break;
                case "carriesvase": operation.Evaluate = _ => Held() == 265 ? 1 : 0; break;
                case "carriesstone": operation.Evaluate = _ => Held() == 263 ? 1 : 0; break;
                case "carriesblackstone": operation.Evaluate = _ => Held() == 239 ? 1 : 0; break;
                case "timevar": operation.Evaluate = _ => Clock(); break;
                case "id": operation.Evaluate = _ => ThingNumber(); break;
                case "paramscount": operation.Evaluate = _ => _params.Count; break;
                case "dir": (operation.Evaluate, operation.Assign) = (_ => Facing, (_, value) => Facing = (int)ScriptValues.Value(value) & 3); break;
                case "compsdead": operation.Evaluate = _ => ComputersDead() ? 1 : 0; break;
                case "isfocused": operation.Evaluate = _ => Focused() is null ? 0 : 1; break;
                case "focusx": operation.Evaluate = _ => Focused()?.X ?? Player().X; break;
                case "focusy": operation.Evaluate = _ => Focused()?.Y ?? Player().Y; break;
                case "board": (operation.Evaluate, operation.Assign) = (node => Cell(node) is var at and >= 0 ? TileAt(at) : 0, (node, value) => { if (Cell(node) is var at and >= 0) PutTile(at, ScriptMath.Round(ScriptValues.Value(value))); }); break;
                case "tiles": (operation.Evaluate, operation.Assign) = (node => Spot(node) is var spot and >= 0 ? TileAt(spot) : 0, (node, value) => { if (Spot(node) is var spot and >= 0) PutTile(spot, ScriptMath.Round(ScriptValues.Value(value))); }); break;
                case "arraylen": operation.Evaluate = node => node.Parts[0] is { } array ? scope.Find(array, false) is { IsArray: true } held ? held.Elements.Count : array.Items?.Count ?? 0 : 0; break;
                case "sarraylen": operation.Evaluate = node => Listed(Expand(Written(node))).Count; break;
                case "lindexof": operation.Evaluate = node => Texts(Written(node)) is var (value, list) ? Listed(list).FindIndex(item => string.Equals(item, value, StringComparison.OrdinalIgnoreCase)) : -1; break;
                case "playerx": (operation.Evaluate, operation.Assign) = (_ => PlayerAt(0)?.X ?? Player().X, (_, value) => PlacePlayer(IsWeapon() || OnAMap() ? ScriptValues.Value(value) : Math.Clamp(ScriptValues.Value(value), -1.5, 62.5), double.NaN)); break;
                case "playery": (operation.Evaluate, operation.Assign) = (_ => PlayerAt(0)?.Y ?? Player().Y, (_, value) => PlacePlayer(double.NaN, IsWeapon() || OnAMap() ? ScriptValues.Value(value) : Math.Clamp(ScriptValues.Value(value), -1.0, 62.0))); break;
            }
            if (operation.Name != "players" || operation.Assign is not null || PlainPlayerNames.GetValueOrDefault(operation.Evaluator) is not { } plainName) return;
            ScriptOperation plain = new(plainName, "", plainName, operation.Kind, operation.Evaluator, operation.Parameter);
            Install(plain);
            operation.Assign = plain.Assign;
        }
        foreach (ScriptOperation operation in compiled.Expressions.Operations.Where(operation => operation.Name == "timeout"))
        {
            operation.Evaluate = _ => _timeout / 20.0;
            operation.Assign = (_, value) => _timeout = ScriptMath.Round(Math.Max(0.0, ScriptValues.Value(value)) * 20.0);
        }
        foreach (KeyValuePair<int, Action<ScriptStatement>> pair in ScriptRunners.ForNpc(Npc, run.Flow, new ScriptBreakpoints())) runners[pair.Key] = pair.Value;
        runners[0x4F03F4] = runners[0x4F0470] = _ => (Hidden, _shownByScript) = (false, true);
        runners[0x4F0538] = runners[0x4F0578] = _ => (Hidden, _shownByScript) = (true, true);
        runners[0x4EE3D4] = statement => PutBomb((int)Math.Round(ScriptValues.Value(statement.Expressions[0])), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]));
        runners[0x4EEB8C] = statement => ExplodeBomb((int)Math.Floor(ScriptValues.Value(statement.Expressions[0])));
        runners[0x4EE8E0] = statement => RemoveBomb((int)Math.Floor(ScriptValues.Value(statement.Expressions[0])));
        runners[0x4EB444] = statement => { if (statement.Strings[0]?.Text.Trim() is { Length: > 0 } words) Say(Expand(words)); };
        runners[0x4ED6A8] = statement => ScriptItems.Sleep(Npc, run!.Flow, ScriptValues.Value(statement.Expressions[0]), false, new ScriptBreakpoints());
        runners[0x4EE780] = statement => Freeze(ScriptMath.Round(Math.Clamp(ScriptValues.Value(statement.Expressions[0]), 0.0, 30.0) * 20.0));
        runners[0x4EDCDC] = statement => { if (statement.Strings[0]?.Text.Trim() is { Length: > 0 } file) PlaySound(file); };
        runners[0x4EDCE8] = runners[0x4EDCDC];
        runners[0x4EDCF4] = statement => { if (statement.Strings[0]?.Text.Trim() is { Length: > 0 } file) Sustain(true, file); };
        runners[0x4F08A0] = statement => { if (statement.Strings[0]?.Text.Trim() is { Length: > 0 } file) Sustain(false, file); };
        runners[0x4F0CE4] = _ => Sustain(false, "");
        runners[0x4F1058] = _ => Pausing(false);
        runners[0x4F106C] = _ => Pausing(true);
        runners[0x4EFD84] = statement => HidePlayer(ScriptMath.Round(Math.Clamp(ScriptValues.Value(statement.Expressions[0]), 0.0, 30.0) * 20.0));
        runners[0x4EFDF8] = _ => (Npc.Destroyed, Hidden, run.Flow.Stopped) = (true, true, true);
        runners[0x4EDD00] = statement => (Hidden, Picture, Npc.IsCharacter, Npc.Part) = (false, statement.Strings[0]?.Text.Trim() ?? "", false, (0, 0, 0, 0));
        Action<ScriptStatement> shownPicture = runners[0x4EDD00];
        runners[0x4EDD00] = statement => { Figure = null; shownPicture(statement); };
        runners[0x4ED7CC] = _ => (Figure, Npc.IsCharacter) = (Figure ?? new OnlinePlayer { Gani = "idle", Direction = 2, Sword = "sword1.png", Body = "body.png", Shield = "shield1.png", Head = "head0.png" }, true);
        runners[0x4EF960] = statement => { if (Figure is not null) Figure.Gani = Word(statement, 0); };
        runners[0x4EFADC] = statement =>
        {
            if (Figure is not null && (int)statement.Value is >= 0 and <= 10 and var kind) (Figure.Carried, Figure.Gani) = (new[] { 261, 267, 265, 263, 239, 65, 66, 321, 347, 348, -1 }[kind], kind == 10 ? "idle" : "carrystill");
        };
        runners[0x4F07A0] = statement =>
        {
            if (Figure is null) return;
            string value = Word(statement, 1);
            if (statement.Strings[0]?.Text.Trim() is ['#', 'C', >= '0' and <= '4'] worn)
            {
                if (PlayerPalette.Number(value) is { } shade) (Figure.Colors ??= (int[])PlayerPalette.Plain.Clone())[worn[2] - '0'] = shade;
                return;
            }
            switch (statement.Strings[0]?.Text.Trim())
            {
                case "#1": Figure.Sword = value; break;
                case "#2": Figure.Shield = value; break;
                case "#3": Figure.Head = value; break;
                case "#5": Figure.Horse = value; break;
                case "#8": Figure.Body = value; break;
                case var attribute when AttributeNumber(attribute ?? "") is var number and > 0: Figure.Attributes[number - 1] = value; break;
                case "#n": Figure.Nickname = value; break;
                case "#c": (Message, MessageTicks) = (value.Length > 200 ? value[..200] : value, value.Length > 0 ? 61 : 0); break;
            }
        };
        runners[0x4F0108] = statement => Arm(false, statement.Strings[0]?.Text.Trim() ?? "", Math.Clamp(Coordinates.Floor(ScriptValues.Value(statement.Expressions[0])), -20, 20));
        runners[0x4F017C] = statement => Arm(true, statement.Strings[0]?.Text.Trim() ?? "", Coordinates.Floor(ScriptValues.Value(statement.Expressions[0])));
        runners[0x4EE0F8] = statement => Turn((Coordinates.Floor(ScriptValues.Value(statement.Expressions[0])) % 4 + 4) % 4);
        int Whole(ScriptStatement statement, int at) => ScriptMath.Round(ScriptValues.Value(statement.Expressions[at]));
        runners[0x4ECF98] = statement => Harm(Whole(statement, 0) / 2.0);
        runners[0x4EE444] = statement => Blast(1, Whole(statement, 0), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]));
        runners[0x4EC8D8] = statement => Blast(Whole(statement, 0), Whole(statement, 1), ScriptValues.Value(statement.Expressions[2]), ScriptValues.Value(statement.Expressions[3]));
        runners[0x4F0734] = statement =>
        {
            string code = statement.Strings[0]?.Text.Trim() ?? "";
            if (code == "#c") Speak(Word(statement, 1));
            else if (code is ['#', 'C', >= '0' and <= '4']) { if (PlayerPalette.Number(Word(statement, 1)) is { } shade) Recolour(code[2] - '0', shade); }
            else if (code is "#3" or "#8") Dress(code == "#3" ? 11 : 35, Word(statement, 1));
            else if (AttributeNumber(code) is var number and > 0)
            {
                Dress(number <= 5 ? 36 + number : number <= 9 ? 40 + number : 44 + number, Word(statement, 1));
            }
            else if (code is "#1" or "#2") Repicture(code == "#2", Word(statement, 1));
        };
        runners[0x4EB764] = statement => PaletteChosen(statement.Strings[0]?.Text.Trim() ?? "");
        runners[0x4F02E8] = statement => MapChosen(statement.Strings[0]?.Text.Trim() ?? "", statement.Strings[1]?.Text.Trim() ?? "");
        runners[0x4F0D18] = statement => Dress(11, statement.Strings[0]?.Text.Trim() ?? "");
        runners[0x4EFCA8] = statement => Dress(35, statement.Strings[0]?.Text.Trim() ?? "");
        runners[0x4EEFD8] = statement => Glide(ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]), Whole(statement, 3));
        runners[0x4EDFC8] = statement => { if (!ServerDecides()) Warp(Word(statement, 0), Player().X, Player().Y); };
        runners[0x4ED0E0] = _ => TakeCarry();
        runners[0x4F080C] = statement =>
        {
            if (statement.Strings[0]?.Text.Trim() is not { Length: > 0 } name) return;
            string value = Word(statement, 1), key = name.ToLowerInvariant();
            if (Table(key).GetValueOrDefault(key, "") == value) return;
            if (value.Length > 0) Table(key)[key] = value;
            else Table(key).Remove(key);
            Report(18, name + "=" + value);
        };
        runners[0x4EF68C] = statement => _tokens = Word(statement, 0).Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        runners[0x4EF710] = statement => _tokens = Word(statement, 1).Split((" ," + (statement.Strings[0]?.Text.Trim() ?? "")).ToCharArray(), StringSplitOptions.RemoveEmptyEntries);
        runners[0x4EB270] = statement => Images[Whole(statement, 0)] = (Word(statement, 0), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]));
        runners[0x4EB27C] = runners[0x4EB270];
        runners[0x4EB2C8] = statement =>
        {
            int number = Whole(statement, 0);
            Images[number] = ("", ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]));
            ImageTexts[number] = string.Join('@', Enumerable.Range(0, 3).Select(part => Expand(statement.Strings[part]?.Text.Trim() ?? "")));
        };
        runners[0x4ED2C8] = statement =>
        {
            HideImage(Whole(statement, 0));
        };
        runners[0x4ECC20] = statement => { if (Images.ContainsKey(Whole(statement, 0))) ImageParts[Whole(statement, 0)] = (Whole(statement, 1), Whole(statement, 2), Whole(statement, 3), Whole(statement, 4)); };
        runners[0x4EB38C] = statement => ShowSign(Whole(statement, 0));
        runners[0x4ED338] = statement =>
        {
            int low = Whole(statement, 0), high = Whole(statement, 1);
            foreach (int number in Images.Keys.Where(key => key >= low && key <= high).ToList())
            {
                HideImage(number);
            }
        };
        runners[0x4ECB38] = statement => CallThing(false, Whole(statement, 0), (statement.Strings[0]?.Text ?? "").Split(',', 2)[0].Trim());
        runners[0x4ECA24] = statement => CallThing(true, Whole(statement, 0), (statement.Strings[0]?.Text ?? "").Split(',', 2)[0].Trim());
        runners[0x4F0C50] = _ => Selecting(true);
        runners[0x4F0C60] = _ => Selecting(false);
        runners[0x4EFEEC] = statement => { if (Whole(statement, 0) is >= 0 and <= 0x7FF and var parts) ShowStats(parts); };
        runners[0x4EF488] = statement => { if (Whole(statement, 0) is >= 0 and <= 0xFFFF and var features) EnableFeatures(features); };
        runners[0x4F0CFC] = _ => Peace();
        runners[0x4F0714] = _ => ScriptCommands.DontBlockLocal(Npc);
        runners[0x4F06E8] = _ => ScriptCommands.DontBlock(Npc);
        runners[0x4F0684] = _ => ScriptCommands.BlockAgain(Npc);
        runners[0x4F06BC] = _ => ScriptCommands.BlockAgainLocal(Npc);
        runners[0x4EFBF0] = statement => Look((ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1])));
        runners[0x4EFC4C] = _ => Look(null);
        runners[0x4F0378] = statement => { if (Word(statement, 0) is { Length: > 0 } server) ServerWarp(server); };
        runners[0x4EC79C] = statement => Trigger(ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), Word(statement, 0), Word(statement, 1));
        runners[0x4F0B3C] = statement => TileOverlay(new TilesetDefinition(Word(statement, 1), Word(statement, 0), 4, Whole(statement, 0), Whole(statement, 1)));
        runners[0x4F0AA8] = statement => TileOverlay(new TilesetDefinition(Word(statement, 1), Word(statement, 0), Whole(statement, 0)));
        runners[0x4F0BE8] = statement => TileRemoval(Word(statement, 0));
        runners[0x4EE9E8] = statement => RemoveItem(Whole(statement, 0));
        runners[0x4EB2D8] = runners[0x4EB2C8];
        void Polygon(ScriptStatement statement, int stride)
        {
            if (statement.Expressions[1] is not { } corners) return;
            IReadOnlyList<double> places = scope.Find(corners, false) is { IsArray: true } array ? array.Elements.ToArray() : corners.Items?.Select(ScriptValues.Value).ToArray() ?? Array.Empty<double>();
            if (stride == 3) places = Enumerable.Range(0, places.Count / 3).SelectMany(at => new[] { places[at * 3], places[at * 3 + 1] - places[at * 3 + 2] }).ToArray();
            if (places.Count < 4) return;
            int number = Whole(statement, 0);
            Images[number] = ("", places[0], places[1]);
            ImageTexts.Remove(number);
            ImagePolygons[number] = places;
        }
        runners[0x4EB2A8] = statement => Polygon(statement, 2);
        runners[0x4EB2B8] = statement => Polygon(statement, 3);
        runners[0x4EFF20] = statement =>
        {
            int number = Whole(statement, 0);
            if (!Images.ContainsKey(number)) return;
            byte Part(int at) => (byte)Math.Round(Math.Clamp(ScriptValues.Value(statement.Expressions[at]), 0, 1) * 255);
            ImageColours[number] = (Part(1), Part(2), Part(3));
            ImageAlpha[number] = Math.Clamp(ScriptValues.Value(statement.Expressions[4]), 0, 1);
        };
        runners[0x4EB978] = statement => { if (Whole(statement, 0) == 0) HitSelf(Whole(statement, 1) / 2.0, ScriptValues.Value(statement.Expressions[2]), ScriptValues.Value(statement.Expressions[3])); else HitOther(Whole(statement, 0), Whole(statement, 1), ScriptValues.Value(statement.Expressions[2]), ScriptValues.Value(statement.Expressions[3])); };
        runners[0x4EFA58] = statement =>
        {
            if (HostAt(Whole(statement, 0)) is { HurtWay: (0, 0) } struck && struck.Figure?.Gani is not ("hurt" or "ridehurt" or "dead"))
            {
                (double dx, double dy) = (struck.X.Get() + 1.5 - ScriptValues.Value(statement.Expressions[2]), struck.Y.Get() + 2 - ScriptValues.Value(statement.Expressions[3]));
                double length = Math.Sqrt(dx * dx + dy * dy);
                struck.HurtWay = length > 0 ? (dx / length, dy / length) : (1, 0);
                int before = struck.HalfHearts;
                struck.HalfHearts = Math.Max(0, struck.HalfHearts - ScriptMath.Round(ScriptValues.Value(statement.Expressions[1])));
                if (struck.HalfHearts != before && struck.Figure is { } figure) (figure.Gani, figure.Step, figure.HeartTicks, figure.HalfHearts) = ("hurt", 0, struck.HalfHearts > 0 ? 60 : figure.HeartTicks, struck.HalfHearts);
                CallThing(false, Whole(statement, 0), "washitnpc");
            }
        };
        runners[0x4EEE1C] = statement => ScreenEffect((ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]), ScriptValues.Value(statement.Expressions[3])));
        runners[0x4EF7BC] = statement =>
        {
            double Part(int at) => Math.Clamp(ScriptValues.Value(statement.Expressions[at]), 0, 1);
            (Shade, Solidity) = ((Part(0), Part(1), Part(2)), Part(3));
        };
        runners[0x4EEBE4] = statement => LayItem((int)statement.Value, ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]));
        runners[0x4EBFF8] = statement => LayBeside((int)statement.Value);
        runners[0x4EFFB0] = statement => { if (Images.ContainsKey(Whole(statement, 0))) ImageZoom[Whole(statement, 0)] = Math.Max(ScriptValues.Value(statement.Expressions[1]), 0); };
        runners[0x4EF828] = statement => Zoom = Math.Max(ScriptValues.Value(statement.Expressions[0]), 0);
        runners[0x4EB4BC] = statement =>
        {
            int number = Whole(statement, 0), visibility = Whole(statement, 1);
            if (!Images.ContainsKey(number) || visibility < 0 || visibility > 20) return;
            ImageLayers[number] = visibility;
            if (visibility == 0) ImagesUnder.Add(number);
            else ImagesUnder.Remove(number);
            if (visibility >= 4) ImagesOnScreen.Add(number);
            else ImagesOnScreen.Remove(number);
            if (visibility == 3) ImagesLit.Add(number);
            else ImagesLit.Remove(number);
        };
        runners[0x4EDF84] = _ => RemoveComputers();
        runners[0x4ECD34] = statement => ToInventory(Word(statement, 0));
        runners[0x4EF038] = statement => { if (Whole(statement, 0) == 0) Attach(Whole(statement, 1)); };
        runners[0x4F0C34] = _ => Attach(0);
        runners[0x4EE828] = statement => TellBoard(Whole(statement, 0), Whole(statement, 1), Whole(statement, 2), Whole(statement, 3));
        runners[0x4EFB50] = statement => Lettering(Word(statement, 0).Trim());
        runners[0x4F0900] = statement => Gender(Word(statement, 0).Trim().ToLowerInvariant() == "male");
        runners[0x4F0990] = statement => { if (Figure is not null) Figure.Male = Word(statement, 0).Trim().ToLowerInvariant() == "male"; };
        runners[0x4ED810] = _ => ThrowCarry();
        runners[0x4EF37C] = statement =>
        {
            List<string> lines = new();
            double height = ScriptMath.Round(ScriptValues.Value(statement.Expressions[1]) * 24);
            string body = Word(statement, 1).Trim();
            TextWrap.Wrap(body.StartsWith('@') ? body[1..] : body, " ," + (statement.Strings[0]?.Text.Trim() ?? ""), Whole(statement, 0), line => (int)Math.Round(MeasureText("@@" + line, height)), lines.Add);
            _tokens = lines.ToArray();
        };
        runners[0x4F0368] = _ => TimedEverywhere = true;
        runners[0x4F12B8] = _ => Liftable = true;
        runners[0x4F0E34] = _ => { _showsTimer = true; ShowTimer(); };
        runners[0x4F01F0] = statement => { if (!SpecialWorld()) Bow = Word(statement, 0); };
        runners[0x4F0620] = statement => ShootParams = Word(statement, 0);
        runners[0x4EBDD8] = _ => ShootBall();
        runners[0x4EF514] = statement => SetZ(ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]), ScriptValues.Value(statement.Expressions[3]), ScriptValues.Value(statement.Expressions[4]), ScriptValues.Value(statement.Expressions[5]), ScriptValues.Value(statement.Expressions[6]), ScriptValues.Value(statement.Expressions[7]));
        runners[0x4EE660] = _ => Follow();
        runners[0x4EF0C8] = statement => ShootAt(ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]), ScriptValues.Value(statement.Expressions[3]), ScriptValues.Value(statement.Expressions[4]), ScriptValues.Value(statement.Expressions[5]), Word(statement, 0), Word(statement, 1));
        runners[0x4F0C74] = _ => TerrainStale = true;
        runners[0x4F12D8] = _ => Pushable = true;
        runners[0x4F12E8] = _ => Pushable = false;
        runners[0x4F12F8] = _ => Pullable = true;
        runners[0x4F1308] = _ => Pullable = false;
        runners[0x4EF850] = statement => EffectMode = Whole(statement, 0) is var mode and (1 or 2) ? mode : 0;
        runners[0x4F12C8] = _ => Liftable = false;
        runners[0x4F05C0] = statement => { if (LogEnabled()) AddLog(statement.Strings[0]!.Text); };
        runners[0x4EEF08] = statement => Address(Word(statement, 0).Trim());
        runners[0x4EEF5C] = statement => Address(Word(statement, 0).Trim());
        runners[0x4F107C] = _ => MapAllowing(false);
        runners[0x4F1090] = _ => MapAllowing(true);
        runners[0x4EF2C4] = statement =>
        {
            List<string> lines = new();
            TextWrap.Wrap(Word(statement, 1), " ," + (statement.Strings[0]?.Text.Trim() ?? ""), Whole(statement, 0), null, lines.Add);
            _tokens = lines.ToArray();
        };
        runners[0x4EC1F8] = statement => TakeNear((int)statement.Value);
        runners[0x4EF228] = statement => PointerPicture(Word(statement, 0).Trim());
        runners[0x4EF1F4] = statement => { if (Whole(statement, 0) is >= 0 and < 100 and var shape) PointerPicture("#" + shape); };
        runners[0x4EECB0] = statement => SpyFire(Whole(statement, 0), Whole(statement, 1));
        runners[0x4ED8F0] = statement => TakeItem(Whole(statement, 0));
        runners[0x4EC3E0] = statement => Reflect(Whole(statement, 0));
        runners[0x4EEA7C] = statement => RemoveExplosion(Whole(statement, 0));
        runners[0x4ECE64] = statement => PutComputer((int)statement.Value, ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), "", null);
        runners[0x4ED13C] = statement => PutComputer((int)statement.Value, ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), Word(statement, 0), Whole(statement, 2));
        runners[0x4F00A4] = statement =>
        {
            string line = Word(statement, 0);
            (Message, MessageTicks) = (line.Length > 200 ? line[..200] : line, line.Length > 0 ? 61 : 0);
        };
        runners[0x4EEDA8] = statement => ScriptStage.SetShape(Npc, ScriptValues.Value(statement.Expressions[0]), () => ScriptValues.Value(statement.Expressions[1]), () => ScriptValues.Value(statement.Expressions[2]));
        runners[0x4EB570] = statement =>
        {
            ScriptNode? cells = statement.Expressions[2];
            ScriptShapes.SetTileShape(Shape, ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), cells?.Items?.Select(cell => (Func<double>)(() => ScriptValues.Value(cell))).ToList(), () => cells is not null && scope.Find(cells, false) is { IsArray: true } array ? array.Elements : null);
            (Npc.ShapeType, Npc.ShapeWidth, Npc.ShapeHeight) = (Shape.Mode, Shape.Width, Shape.Height);
        };
        runners[0x4EBB6C] = statement => ToWeapons(Word(statement, 0));
        runners[0x4EFE54] = statement =>
        {
            int ticks = -1;
            ScriptStage.HideSword(() => false, () => false, () => ScriptValues.Value(statement.Expressions[0]), ref ticks);
            HideSword(ticks);
        };
        runners[0x4EF8A0] = statement => PlayerAnimation(Word(statement, 0));
        runners[0x4F1044] = _ => ScriptActions.DrawAsLight(Npc);
        foreach ((int address, int part) in new[] { (0x4F1318, 0), (0x4F1338, 1), (0x4F1358, 2), (0x4F1378, 3), (0x4F1398, 4) }) runners[address] = statement => Recolour(part, (int)statement.Value);
        runners[0x4F001C] = statement => { if (Images.ContainsKey(Whole(statement, 0))) ImageModes[Whole(statement, 0)] = Whole(statement, 1) is var mode && (uint)mode < 3 ? mode : 0; };
        runners[0x4EEE64] = statement => HitAround(ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]));
        runners[0x4EC568] = statement => PutNpc(Word(statement, 0), Word(statement, 1), ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]));
        runners[0x4EF5FC] = statement => { if (Word(statement, 0) is var standard && NumberedAnimations.Names.Contains(standard)) Replacing(standard, Word(statement, 1)); };
        runners[0x4ED3F8] = statement => HitComputer(Whole(statement, 0), Whole(statement, 1), ScriptValues.Value(statement.Expressions[2]), ScriptValues.Value(statement.Expressions[3]));
        runners[0x4EB288] = statement =>
        {
            int number = Whole(statement, 0);
            double x = ScriptValues.Value(statement.Expressions[1]), y = ScriptValues.Value(statement.Expressions[2]);
            Images[number] = ("", x, y);
            ImageAnimations[number] = new OnlinePlayer { X = x, Y = y, Direction = Whole(statement, 3) & 3, Gani = Word(statement, 0).Split(',')[0] };
        };
        foreach (int shows in new[] { 0x4EB270, 0x4EB2C8, 0x4EB288 })
        {
            Action<ScriptStatement> show = runners[shows];
            runners[shows] = statement =>
            {
                ImageTexts.Remove(Whole(statement, 0));
                ImageAnimations.Remove(Whole(statement, 0));
                show(statement);
            };
        }
        foreach ((int raised, int flat) in new[] { (0x4EB27C, 0x4EB270), (0x4EB2D8, 0x4EB2C8), (0x4EB298, 0x4EB288) })
        {
            Action<ScriptStatement> show = runners[flat];
            runners[raised] = statement =>
            {
                show(statement);
                int number = Whole(statement, 0);
                double height = ScriptValues.Value(statement.Expressions[3]);
                if (Images.TryGetValue(number, out var shown)) Images[number] = (shown.Item1, shown.Item2, shown.Item3 - height);
                if (flat != 0x4EB288 || !ImageAnimations.TryGetValue(number, out OnlinePlayer? figure)) return;
                (figure.Y, figure.Direction) = (figure.Y - height, Whole(statement, 4) & 3);
            };
        }
        runners[0x4EFD44] = statement =>
        {
            if (statement.Expressions[0] is not { } named || scope.Find(named, true) is not { } cell) return;
            int size = Math.Max(0, ScriptMath.Round(ScriptValues.Value(statement.Expressions[1])));
            cell.IsArray = true;
            if (cell.Elements.Count > size) cell.Elements.RemoveRange(size, cell.Elements.Count - size);
            else cell.Elements.AddRange(new double[size - cell.Elements.Count]);
        };
        runners[0x4F10A0] = statement => ListChange(statement, true, items => { items.Add(Word(statement, 1)); return true; });
        runners[0x4F1104] = statement => ListChange(statement, true, items => { int at = Whole(statement, 0); items.Insert(at >= 0 && at <= items.Count ? at : items.Count, Word(statement, 1)); return true; });
        runners[0x4F1240] = statement => ListChange(statement, true, items => { int at = Whole(statement, 0); if (at >= 0 && at < items.Count) items[at] = Word(statement, 1); else items.Add(Word(statement, 1)); return true; });
        runners[0x4F117C] = statement => ListChange(statement, false, items => { int at = items.FindIndex(item => string.Equals(item, Word(statement, 1), StringComparison.OrdinalIgnoreCase)); if (at >= 0) items.RemoveAt(at); return at >= 0; });
        runners[0x4F11E0] = statement => ListChange(statement, false, items => { int at = Whole(statement, 0); if (at < 0 || at >= items.Count) return false; items.RemoveAt(at); return true; });
        runners[0x4F0E14] = _ => { Stats.Status |= 0x10; Arming(true); };
        runners[0x4F0E24] = _ => { Stats.Status &= ~0x10; Arming(false); };
        runners[0x4F0A20] = _ => Movement(true);
        runners[0x4F0A50] = _ => Movement(false);
        runners[0x4EE064] = statement => { if (!ServerDecides()) Warp(Word(statement, 0), ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1])); };
        runners[0x4F0D6C] = statement => { if (statement.Strings[0]?.Text.Trim() is { Length: > 0 } flag && Flags.Add(flag)) Report(18, flag); };
        runners[0x4F0DB8] = statement => { if (statement.Strings[0]?.Text.Trim() is { Length: > 0 } flag && Flags.Remove(flag)) Report(19, flag); };
        runners[0x4F0E04] = _ => ScriptActions.DrawOverPlayer(Npc);
        runners[0x4F0CEC] = _ => ScriptActions.DrawUnderPlayer(Npc);
        runners[0x4EE974] = statement => { if (Whole(statement, 0) is >= 0 and var at && at < Arrows().Count) Arrows().RemoveAt(at); };
        foreach ((int address, int mode) in new[] { (0x4EE3A8, 0), (0x4EE3B0, 1), (0x4EE3BC, 2), (0x4EE3C8, 3) })
            runners[address] = statement =>
            {
                PlaySound("arrow.wav");
                Shoot((Coordinates.Floor(ScriptValues.Value(statement.Expressions[0])) % 4 + 4) % 4, mode);
            };
        runners[0x4F0A80] = statement => Loudness(ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]));
        runners[0x4F0268] = statement => MapNamed(Word(statement, 0), Word(statement, 1));
        runners[0x4EEAF8] = statement => Unstabled(ScriptMath.Round(ScriptValues.Value(statement.Expressions[0])));
        runners[0x4F0670] = _ => HorseTaken();
        runners[0x4ED9FC] = statement => { if (Figure is not null && HorseGiven(ScriptMath.Round(ScriptValues.Value(statement.Expressions[0]))) is { } coat) Figure.Horse = coat; };
        runners[0x4EE6D0] = statement => Stabled(Word(statement, 0), ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]));
        runners[0x4EE53C] = statement => { if (Whole(statement, 0) is >= 0 and <= 5 and var kind) { PlaySound(kind == 5 ? "water.wav" : "crush.wav"); PutLeaps(kind, ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2])); } };
        runners[0x4EDD90] = statement => ScriptPictureParts.SetPicturePart(() => Hidden = false, picture => Picture = picture, Npc, () => null, statement.Strings[0]?.Text.Trim() ?? "", ScriptValues.Value(statement.Expressions[0]), ScriptValues.Value(statement.Expressions[1]), ScriptValues.Value(statement.Expressions[2]), ScriptValues.Value(statement.Expressions[3]));
        foreach (int skipped in new[] { 0x4ECD34, 0x4ECE64, 0x4ED13C, 0x4ED810, 0x4ED8F0, 0x4ED9FC, 0x4EE6D0, 0x4EE780, 0x4EEBE4, 0x4EFA58, 0x4EFADC, 0x4EFE54, 0x4F0A20, 0x4F0A50 })
            if (runners.TryGetValue(skipped, out Action<ScriptStatement>? run)) runners[skipped] = statement => { if (!SpecialWorld()) run(statement); };
        foreach ((int address, int flags) in CommandFlags)
            if (runners.TryGetValue(address, out Action<ScriptStatement>? run)) runners[address] = statement => { if (CommandMask() is var mask && (mask <= 0 || (flags & mask) != 0)) run(statement); };
        return true;
    }

    /// <summary>The picture the script gave its thing, or empty.</summary>
    public string Picture { get; private set; } = "";

    /// <summary>Puts a bomb of a kind at a place when the script asks.</summary>
    public Action<int, double, double> PutBomb { get; set; } = (_, _, _) => { };

    /// <summary>Sets off the bomb of a number when the script asks.</summary>
    public Action<int> ExplodeBomb { get; set; } = _ => { };

    /// <summary>Takes away the bomb of a number when the script asks.</summary>
    public Action<int> RemoveBomb { get; set; } = _ => { };

    /// <summary>Opens the message window with the text when the script says it.</summary>
    public Action<string> Say { get; set; } = _ => { };

    /// <summary>Holds the player still for a number of ticks when the script asks.</summary>
    public Action<int> Freeze { get; set; } = _ => { };

    /// <summary>Plays a sound file when the script asks.</summary>
    public Action<string> PlaySound { get; set; } = _ => { };
    /// <summary>Plays a sound heard from a place, faded and panned by its distance (original 0x522998).</summary>
    public Action<string, double, double> PlaySoundAt { get; set; } = (_, _, _) => { };

    /// <summary>The world's terrain kind heights.</summary>
    public double[] GroundHeights { get; set; } = { 0, 3, 4, 5, 25, 55, 65 };

    /// <summary>Starts or stops a looped sound by name; stopping the empty name stops the music (original 0x4EDCF4, 0x4F08A0, 0x4F0CE4).</summary>
    public Action<bool, string> Sustain { get; set; } = (_, _) => { };

    /// <summary>Whether the script allows pausing (original 0x4F1058, 0x4F106C).</summary>
    public Action<bool> Pausing { get; set; } = _ => { };

    /// <summary>Whether the timer goes on while the player is in another level (timereverywhere).</summary>
    public bool TimedEverywhere { get; private set; }

    /// <summary>Whether the player can pick the object up (canbecarried).</summary>
    public bool Liftable { get; private set; }

    /// <summary>Whether the player may push the object (canbepushed, cannotbepushed; the object byte at 0x288).</summary>
    public bool Pushable { get; private set; }

    /// <summary>The bow picture a script chose (setbow, the string at 0x280 of the object that runs the script).</summary>
    public string Bow { get; private set; } = "";

    /// <summary>Set by updateterrain to ask for the terrain under the player to be read again (the player byte at 0x226).</summary>
    public bool TerrainStale { get; set; }

    /// <summary>The parameter text the next shot takes, shared by every script (setshootparams, the global at 0x592CA4).</summary>
    public static string ShootParams { get; private set; } = "";

    /// <summary>Whether the player may pull the object (canbepulled, cannotbepulled; the object byte at 0x287).</summary>
    public bool Pullable { get; private set; }

    /// <summary>The sprite a script forces on the player, 0 for none (playersprite).</summary>
    public int PlayerSprite { get; set; }

    /// <summary>How a see-through colour effect is drawn: 0 added as light, 1 transparency, 2 holes (seteffectmode).</summary>
    public int EffectMode { get; private set; }

    /// <summary>The way a hit sent the object, one tile long (hurtdx, hurtdy).</summary>
    public (double X, double Y) HurtWay { get; set; }
    /// <summary>The value shown over the object after a change: its icon kind (place in the pickup effect table), the value and the ticks left (+0x2A8, +0x2B0, +0x2AC; drawn at 0x55E1EB).</summary>
    public (int Kind, double Value, int Ticks) Counter { get; set; }
    /// <summary>The height a script gave this object (z, kept between -50 and 170), or nothing for the ground's (original 0x4F8A2C).</summary>
    public double? KeptHeight { get; set; }
    public Action<bool> MapAllowing { get; set; } = _ => { };

    /// <summary>Puts another animation in the place of one of the player's standard ones (original 0x4EF5FC).</summary>
    public Action<string, string> Replacing { get; set; } = (_, _) => { };

    /// <summary>Gives one part of the player's body another colour (original 0x4F1318 to 0x4F1398).</summary>
    public Action<int, int> Recolour { get; set; } = (_, _) => { };

    /// <summary>Hits what is near a place with a strength in hearts (original 0x4EEE64, 0x53E974).</summary>
    public Action<double, double, double> HitAround { get; set; } = (_, _, _) => { };
    public Action<int, int, double, double> HitOther { get; set; } = (_, _, _, _) => { };

    /// <summary>The place of the numbered object of the level, and the number of the object at a spot or minus one.</summary>
    public Func<int, (double X, double Y)?> ThingAt { get; set; } = _ => null;
    public Func<int, string> PictureOf { get; set; } = _ => "";
    public Func<int, NpcScriptHost?> HostAt { get; set; } = _ => null;
    public Func<double, double, int> ThingUnder { get; set; } = (_, _) => -1;
    public Func<double, double, int> PlayerUnder { get; set; } = (_, _) => -2;
    public Action<int, int> Shoot { get; set; } = (_, _) => { };
    public Func<List<ShotThing>> Arrows { get; set; } = () => new();
    public Action<int> TakeItem { get; set; } = _ => { };
    public Action ThrowCarry { get; set; } = () => { };

    /// <summary>setminimap: the two files naming the map picture.</summary>
    public Action<string, string> MapChosen { get; set; } = (_, _) => { };

    /// <summary>playermap: whether the big map is open.</summary>
    public Func<bool> MapOpened { get; set; } = () => false;

    /// <summary>downloadpos: the bytes received so far of the file downloading in parts.</summary>
    public Func<int> Downloaded { get; set; } = () => 0;

    /// <summary>setbackpal: the picture whose palette the tiles take.</summary>
    public Action<string> PaletteChosen { get; set; } = _ => { };
    public Action<int> Attach { get; set; } = _ => { };
    public Func<bool> Riding { get; set; } = () => false;
    public Action ShootBall { get; set; } = () => { };
    public Action<double, double, double, double, double, double, double, double> SetZ { get; set; } = (_, _, _, _, _, _, _, _) => { };
    public Action Follow { get; set; } = () => { };

    /// <summary>Takes the object out of the player's followers (0x4F7ED3).</summary>
    public Action Unfollow { get; set; } = () => { };
    public Func<bool> Follows { get; set; } = () => false;
    public Action<double, double, double, double, double, double, string, string> ShootAt { get; set; } = (_, _, _, _, _, _, _, _) => { };
    public Func<double, double, double> Height { get; set; } = (_, _) => 0;
    public Func<int> PlayerStep { get; set; } = () => 0;
    public Func<bool> PausedNow { get; set; } = () => false;
    /// <summary>The picture of the horse the player rides, which text reads as #5.</summary>
    public Func<string> RiddenHorse { get; set; } = () => "";
    public Action ShowTimer { get; set; } = () => { };
    private bool _showsTimer;

    /// <summary>Whether showtimer was run, so the timer is drawn over the object.</summary>
    public bool ShowsTimer => _showsTimer;

    /// <summary>The text drawn over the object: its timeout in whole seconds after timershow, else its message (original 0x55E302).</summary>
    public string Overhead => _showsTimer ? ScriptMath.Round(_timeout / 20.0).ToString(System.Globalization.CultureInfo.InvariantCulture) : Message;
    public Func<bool> LogEnabled { get; set; } = () => true;

    /// <summary>The lines scripts have logged with savelog, at most a thousand (original 0x4E9254).</summary>
    public static List<string> ScriptLog { get; } = new();

    /// <summary>Adds a line to the log, keeping at most a thousand (original 0x4E9254).</summary>
    public static void AddLog(string line)
    {
        ScriptLog.Add(line);
        if (ScriptLog.Count > 1000) ScriptLog.RemoveAt(0);
    }
    public Func<int> ActingPlayer { get; set; } = () => 0;
    public Func<bool> Reeling { get; set; } = () => false;
    public System.Runtime.CompilerServices.StrongBox<double> Gravity { get; set; } = new(2);
    public Func<int, (double X, double Y, double Time)?> FlameAt { get; set; } = _ => null;
    public Func<int, int> FlameWay { get; set; } = _ => 0;
    public Func<int, int> FlamePower { get; set; } = _ => 0;
    public Func<bool, int, (double X, double Y, int Kind, double Time)?> LyingAt { get; set; } = (_, _) => null;
    public Func<int, (double X, double Y)> SignAt { get; set; } = _ => default;
    public Func<bool> OnAMap { get; set; } = () => false;
    /// <summary>Whether the big map lists the current level (the player flag +0x158, 0x52E1B3).</summary>
    public Func<bool> LevelOnMap { get; set; } = () => false;
    /// <summary>Whether the world is one of the two special kinds the original checks at 0x516D5C and 0x516CD0.</summary>
    public Func<bool> SpecialWorld { get; set; } = () => false;

    /// <summary>The bits a command's flags must share for it to run, none when zero: 4 in an animation's script, else 8 for a connected ghost (0x55BD90, tested at 0x55C07F).</summary>
    public Func<int> CommandMask { get; set; } = () => 0;

    private static readonly Dictionary<int, int> CommandFlags = new() { [0x4EB270] = 12, [0x4EB27C] = 12, [0x4EB288] = 12, [0x4EB298] = 12, [0x4EB2A8] = 12, [0x4EB2B8] = 12, [0x4EB2C8] = 12, [0x4EB2D8] = 12, [0x4EB38C] = 0, [0x4EB444] = 0, [0x4EB4BC] = 4, [0x4EB570] = 9, [0x4EB764] = 9, [0x4EB978] = 0, [0x4EBB6C] = 0, [0x4EBDD8] = 0, [0x4EBFF8] = 0, [0x4EC1F8] = 0, [0x4EC3E0] = 0, [0x4EC568] = 0, [0x4EC79C] = 0, [0x4EC8D8] = 0, [0x4ECA24] = 0, [0x4ECB38] = 0, [0x4ECC20] = 4, [0x4ECD34] = 0, [0x4ECE64] = 0, [0x4ECF98] = 0, [0x4ED0E0] = 0, [0x4ED13C] = 0, [0x4ED2C8] = 12, [0x4ED338] = 12, [0x4ED3F8] = 0, [0x4ED50C] = 0, [0x4ED6A8] = 4, [0x4ED7CC] = 9, [0x4ED810] = 0, [0x4ED8F0] = 0, [0x4ED9FC] = 0, [0x4EDB18] = 15, [0x4EDB1C] = 15, [0x4EDCDC] = 4, [0x4EDCE8] = 12, [0x4EDCF4] = 12, [0x4EDD00] = 9, [0x4EDD90] = 9, [0x4EDF84] = 0, [0x4EDFC8] = 0, [0x4EE064] = 0, [0x4EE0F8] = 0, [0x4EE3A8] = 0, [0x4EE3B0] = 0, [0x4EE3BC] = 0, [0x4EE3C8] = 0, [0x4EE3D4] = 0, [0x4EE444] = 0, [0x4EE53C] = 4, [0x4EE660] = 0, [0x4EE6D0] = 0, [0x4EE780] = 0, [0x4EE828] = 0, [0x4EE8E0] = 0, [0x4EE974] = 0, [0x4EE9E8] = 0, [0x4EEA7C] = 0, [0x4EEAF8] = 0, [0x4EEB8C] = 0, [0x4EEBE4] = 0, [0x4EECB0] = 0, [0x4EEDA8] = 9, [0x4EEE1C] = 8, [0x4EEE64] = 0, [0x4EEF08] = 0, [0x4EEF5C] = 0, [0x4EEFD8] = 0, [0x4EF038] = 0, [0x4EF0C8] = 0, [0x4EF1F4] = 0, [0x4EF228] = 0, [0x4EF2C4] = 12, [0x4EF37C] = 12, [0x4EF488] = 0, [0x4EF514] = 9, [0x4EF5FC] = 0, [0x4EF68C] = 4, [0x4EF710] = 4, [0x4EF7BC] = 10, [0x4EF828] = 10, [0x4EF850] = 10, [0x4EF8A0] = 0, [0x4EF960] = 9, [0x4EFA58] = 0, [0x4EFADC] = 1, [0x4EFB50] = 8, [0x4EFBF0] = 0, [0x4EFC4C] = 0, [0x4EFCA8] = 0, [0x4EFD44] = 15, [0x4EFD84] = 0, [0x4EFDF8] = 0, [0x4EFE54] = 0, [0x4EFEEC] = 0, [0x4EFF20] = 4, [0x4EFFB0] = 4, [0x4F001C] = 12, [0x4F00A4] = 9, [0x4F0108] = 0, [0x4F017C] = 0, [0x4F01F0] = 0, [0x4F0268] = 9, [0x4F02E8] = 8, [0x4F0368] = 4, [0x4F0378] = 0, [0x4F03F4] = 8, [0x4F0470] = 8, [0x4F0538] = 8, [0x4F0578] = 8, [0x4F05C0] = 0, [0x4F0620] = 0, [0x4F0670] = 0, [0x4F0684] = 8, [0x4F06BC] = 0, [0x4F06E8] = 8, [0x4F0714] = 8, [0x4F0734] = 0, [0x4F07A0] = 9, [0x4F080C] = 5, [0x4F08A0] = 12, [0x4F0900] = 0, [0x4F0990] = 9, [0x4F0A20] = 0, [0x4F0A50] = 0, [0x4F0A80] = 12, [0x4F0AA8] = 15, [0x4F0B3C] = 15, [0x4F0BE8] = 15, [0x4F0C34] = 0, [0x4F0C50] = 0, [0x4F0C60] = 0, [0x4F0C74] = 9, [0x4F0C84] = 15, [0x4F0CE4] = 4, [0x4F0CEC] = 9, [0x4F0CFC] = 0, [0x4F0D18] = 0, [0x4F0D6C] = 0, [0x4F0DB8] = 0, [0x4F0E04] = 9, [0x4F0E14] = 0, [0x4F0E24] = 0, [0x4F0E34] = 0, [0x4F0E44] = 15, [0x4F0EC8] = 15, [0x4F0F1C] = 15, [0x4F0F70] = 15, [0x4F0FB8] = 15, [0x4F1010] = 15, [0x4F1038] = 15, [0x4F1044] = 9, [0x4F1054] = 1, [0x4F1058] = 0, [0x4F106C] = 0, [0x4F107C] = 0, [0x4F1090] = 0, [0x4F10A0] = 0, [0x4F1104] = 0, [0x4F117C] = 0, [0x4F11E0] = 0, [0x4F1240] = 0, [0x4F12B8] = 0, [0x4F12C8] = 0, [0x4F12D8] = 0, [0x4F12E8] = 0, [0x4F12F8] = 0, [0x4F1308] = 0, [0x4F1318] = 0, [0x4F1338] = 0, [0x4F1358] = 0, [0x4F1378] = 0, [0x4F1398] = 0, [0x55C160] = 15 };
    public Func<string, (int X, int Y)> MapPlace { get; set; } = _ => (-1, -1);
    public Func<bool> Reads { get; set; } = () => false;
    public Func<int, bool> VirtualKey { get; set; } = _ => false;
    public Func<(double X, double Y)> CameraCorner { get; set; } = () => default;
    public Action<string> Address { get; set; } = _ => { };
    public Action<int> TakeNear { get; set; } = _ => { };
    public Action<(double Red, double Green, double Blue, double Alpha)> ScreenEffect { get; set; } = _ => { };
    public Action<string> PointerPicture { get; set; } = _ => { };
    public Action<int, int> SpyFire { get; set; } = (_, _) => { };

    /// <summary>How wide text written as "font@style@text" is at a line height in pixels.</summary>
    public static Func<string, double, double> MeasureText { get; set; } = (_, _) => 0;

    /// <summary>The named tile objects putobject can lay.</summary>
    public static IReadOnlyList<SetObject> TileObjects { get; set; } = Array.Empty<SetObject>();

    /// <summary>Reads every object set of the program folder.</summary>
    public static Func<bool, double> MusicSeconds { get; set; } = _ => 0;

    public static void LoadTileObjects(string folder)
    {
        string sets = System.IO.Path.Combine(folder, "tileobjects");
        string arrays = System.IO.Path.Combine(folder, "arrays.dat");
        if (System.IO.File.Exists(arrays))
        {
            using System.IO.FileStream stream = System.IO.File.OpenRead(arrays);
            OnlineWorld.LeapTable = TileArrays.Leaps(stream);
            using System.IO.FileStream again = System.IO.File.OpenRead(arrays);
            OnlineWorld.ShotSprites = SpriteTable.Read(again);
        }
        if (System.IO.Directory.Exists(sets)) TileObjects = System.IO.Directory.EnumerateFiles(sets, "objects*.txt").Order(StringComparer.OrdinalIgnoreCase).SelectMany(file => ObjectSetText.Read(System.IO.File.ReadAllLines(file, Encoding.Latin1), "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/")).ToList();
    }

    public Action<SetObject, int, int> Stamp { get; set; } = (_, _, _) => { };
    public Action<int, double, double> PutLeaps { get; set; } = (_, _, _) => { };
    public Func<int> RideNumber { get; set; } = () => 0;
    public Func<bool> Spins { get; set; } = () => false;
    public Func<int> FreezeTicks { get; set; } = () => 0;
    public Func<bool> Peaceful { get; set; } = () => false;
    public Func<bool> Sparring { get; set; } = () => false;
    public Func<double, double, bool> WaterAt { get; set; } = (_, _) => false;
    public Func<double> WaterLevel { get; set; } = () => 0;
    public Action<double> Flood { get; set; } = _ => { };
    public Func<double, double, int> ComputerUnder { get; set; } = (_, _) => -1;
    public Func<double, double, int> SignUnder { get; set; } = (_, _) => -1;
    public string PeltedBy { get; set; } = "";

    /// <summary>While "wasshot" runs: 1 for the player's shot, 2 for any other.</summary>
    public int ShotBy { get; set; }
    public Func<int> Explosions { get; set; } = () => 0;
    public Action<int, int, int, int> TellBoard { get; set; } = (_, _, _, _) => { };
    public Action<string> Lettering { get; set; } = _ => { };
    public Func<bool> IsMale { get; set; } = () => true;
    public Action<bool> Gender { get; set; } = _ => { };
    public Action<int> Reflect { get; set; } = _ => { };
    public Func<double, double, int> ExplosionUnder { get; set; } = (_, _) => -1;
    public Action<int> RemoveExplosion { get; set; } = _ => { };
    public Action<int, double, double, string, int?> PutComputer { get; set; } = (_, _, _, _, _) => { };
    public Action<double, double> Loudness { get; set; } = (_, _) => { };
    public Func<int> PlayerCount { get; set; } = () => 1;
    public Func<int, (double X, double Y)?> PlayerAt { get; set; } = _ => null;
    public Func<int, OnlinePlayer?> PlayerOf { get; set; } = _ => null;
    public Func<bool, double, double, int> LyingUnder { get; set; } = (_, _, _) => -1;
    public Func<bool> Online { get; set; } = () => false;
    public Func<bool> Leads { get; set; } = () => true;
    public Func<(double X, double Y)> Knock { get; set; } = () => (0, 0);
    public Func<double> KnockPower { get; set; } = () => 0;
    /// <summary>Whether the local player is in the hurt state (mode 3 of 0x528668).</summary>
    public Func<bool> Hurting { get; set; } = () => false;

    /// <summary>The local player's old sprite number: zero on special worlds, else 39 while hurt and 40 with no hearts left (original 0x4F4778).</summary>
    private int OwnSprite() => SpecialWorld() ? 0 : Stats.HalfHearts <= 0 ? 40 : Hurting() ? 39 : NumberedAnimations.Sprite(Stats.Gani, PlayerStep());
    public Action<string, double, double> Stabled { get; set; } = (_, _, _) => { };
    public Action<int> Unstabled { get; set; } = _ => { };
    public Func<int, string?> HorseGiven { get; set; } = _ => null;
    public Func<int, int> HorseFed { get; set; } = _ => 0;
    public Func<int, (int Bombs, int Power)> HorseLoad { get; set; } = _ => default;
    public Func<int, bool> HorseSwims { get; set; } = _ => false;
    public Func<bool> OnHorse { get; set; } = () => false;
    public Action HorseTaken { get; set; } = () => { };
    public Func<double, double, int> HorseUnder { get; set; } = (_, _) => -1;
    public Func<IReadOnlyList<(double X, double Y, int Direction, string Picture)>> Stable { get; set; } = () => Array.Empty<(double, double, int, string)>();
    public Action<string, string> MapNamed { get; set; } = (_, _) => { };
    public Func<int> Sword { get; set; } = () => -1;
    public Action<bool, double> Pick { get; set; } = (_, _) => { };
    public Func<double, double, int> TileType { get; set; } = (_, _) => -1;
    public Func<(double X, double Y)> LevelOrigin { get; set; } = () => (0, 0);
    public Func<int, Actor?> ComputerAt { get; set; } = _ => null;
    public Func<int, (int Width, int Height)?> ThingSize { get; set; } = _ => null;
    public Func<string, (int Width, int Height)?> PictureSize { get; set; } = _ => null;

    /// <summary>Makes an object from a picture and a script file at a place of the world (original 0x4EC568).</summary>
    public Action<string, string, double, double> PutNpc { get; set; } = (_, _, _, _) => { };

    /// <summary>Hides the player for a number of ticks when the script asks.</summary>
    public Action<int> HidePlayer { get; set; } = _ => { };

    private int _timeout;

    /// <summary>The seconds left before the timeout event.</summary>
    public double TimeoutLeft => _timeout / 20.0;

    /// <summary>The thing's place across, as the script reads and writes it.</summary>
    public (Func<double> Get, Action<double> Set) X { get; set; } = (() => 0, _ => { });

    /// <summary>The thing's place down.</summary>
    public (Func<double> Get, Action<double> Set) Y { get; set; } = (() => 0, _ => { });

    /// <summary>The player's place.</summary>
    public Func<(double X, double Y)> Player { get; set; } = () => (0, 0);
    /// <summary>Moves the local player across or down; NaN leaves that coordinate (playerx and playery assignments, original 0x4F7814 and 0x4F78D4).</summary>
    public Action<double, double> PlacePlayer { get; set; } = (_, _) => { };
    /// <summary>The game's frame counter (+0x258).</summary>
    public Func<int> Frames { get; set; } = () => 0;
    /// <summary>Raises "playerdies" on every object and weapon (0x5337B0 with event five).</summary>
    public Action Dying { get; set; } = () => { };
    /// <summary>Closes the pause menu (0x5286CC with zero).</summary>
    public Action Unpause { get; set; } = () => { };
    /// <summary>How far the current level lies into the big map, in tiles.</summary>
    public Func<(double X, double Y)> CornerOffset { get; set; } = () => (0, 0);

    private static readonly Dictionary<int, string> PlainPlayerNames = new() { [0x4F4228] = "playerx", [0x4F42B0] = "playery", [0x4F4360] = "playerrupees", [0x4F43C8] = "playerdarts", [0x4F4430] = "playerbombs", [0x4F4498] = "playerhearts", [0x4F455C] = "playerdir", [0x4F45D0] = "playerglovepower", [0x4F4708] = "playerheadset", [0x4F4778] = "playersprite", [0x4F499C] = "playermp", [0x4F4A04] = "playerap", [0x4F4844] = "playerz" };

    private static double Angle(double dx, double dy)
    {
        if (dx == 0) return dy > 0 ? 3 * Math.PI / 2 : Math.PI / 2;
        double angle = Math.Atan(-dy / dx) + (dx < 0 ? Math.PI : 0);
        return angle < 0 ? angle + 2 * Math.PI : angle;
    }

    private static (int X, int Y) Heading(double direction) => Coordinates.Floor(direction) switch { 0 => (0, -1), 1 => (-1, 0), 2 => (0, 1), 3 => (1, 0), _ => (0, 0) };

    private static double Part(ScriptNode node, int at) => ScriptValues.Value(node.Parts[at]);

    private static readonly Dictionary<int, Func<ScriptNode, double>> Functions = new()
    {
        [0x4F3510] = node => Heading(Part(node, 0)).X,
        [0x4F3554] = node => Heading(Part(node, 0)).Y,
        [0x4F3CD4] = node => Math.Abs(Part(node, 0)) > Math.Abs(Part(node, 1)) ? (Part(node, 0) >= 0 ? 3 : 1) : Part(node, 1) >= 0 ? 2 : 0,
        [0x4F3734] = node => Angle(Part(node, 0), Part(node, 1)),
        [0x4F25DC] = node => Part(node, 0) + Random.Shared.NextDouble() * (Part(node, 1) - Part(node, 0)),
        [0x4F261C] = node => Math.Sin(Part(node, 0)),
        [0x4F263C] = node => Math.Cos(Part(node, 0)),
        [0x4F265C] = node => Math.Atan(Part(node, 0)),
        [0x4F267C] = node => Coordinates.Floor(Part(node, 0)),
        [0x4F26AC] = node => Math.Abs(Part(node, 0)),
        [0x4F3E28] = node => Math.Min(Part(node, 0), Part(node, 1)),
        [0x4F3E5C] = node => Math.Max(Part(node, 0), Part(node, 1)),
    };

    /// <summary>The flags set by scripts, shared by the things of the world.</summary>
    public HashSet<string> Flags { get; set; } = new();

    /// <summary>Gives the player a shield (true) or sword with its picture and power.</summary>
    public Action<bool, string, int> Arm { get; set; } = (_, _, _) => { };

    private void Count(double wanted, int property, Action<int> set)
    {
        if (wanted is < 0 or > 99) return;
        set(Coordinates.Floor(wanted));
        Changed(property);
    }

    /// <summary>The player whose rupees and hearts the script reads and writes.</summary>
    public OnlinePlayer Stats { get; set; } = new();

    /// <summary>Told the number of the player property the script changed.</summary>
    public Action<int> Changed { get; set; } = _ => { };

    private bool Says(string test)
    {
        bool whole = test.StartsWith("playersays2(", StringComparison.Ordinal);
        if (!test.EndsWith(')') || !whole && !test.StartsWith("playersays(", StringComparison.Ordinal)) return false;
        (string said, string wanted) = (Spoken, test[(whole ? 12 : 11)..^1]);
        if (wanted.Split(',', 2) is [var first, var rest] && int.TryParse(first, out int number)) (said, wanted) = (number == 0 ? Spoken : PlayerOf(number)?.Chat ?? "", rest);
        return whole ? HasWord(said.Trim().ToLowerInvariant(), wanted.Trim().ToLowerInvariant()) : string.Equals(said.Trim(), wanted.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether the player holds the weapon of that name.</summary>
    public Func<string, bool> HasWeapon { get; set; } = _ => false;

    private static string Written(ScriptNode node)
    {
        string all = (node.Argument.Length > 0 ? node.Argument : node.Text).Trim();
        while (all.Length > 1 && all[0] == '(' && ScriptScan.Closer(all) == all.Length) all = all[1..^1].Trim();
        int open = all.IndexOf('('), close = all.LastIndexOf(')');
        return open >= 0 && close > open ? all[(open + 1)..close].Trim() : (node.Parts[0]?.Text ?? "").Trim();
    }

    private (string, string)? Texts(string both)
    {
        if (both.Split(',', 2) is not [string first, string second]) return null;
        return (Expand(first).Trim().ToLowerInvariant(), Expand(second).Trim().ToLowerInvariant());
    }

    private string[] _tokens = Array.Empty<string>();

    private static string ColourName(OnlinePlayer? who, int slot) => who is not null && (who.Colors ?? PlayerPalette.Plain)[slot] is var shade && shade >= 0 && shade < CharacterExport.ColorNames.Length ? CharacterExport.ColorNames[shade] : "";

    private static int AttributeNumber(string code) => code.StartsWith("#P", StringComparison.Ordinal) && int.TryParse(code[2..], out int number) && number is >= 1 and <= 30 ? number : 0;

    public Action<int, string> Keep { get; set; } = (_, _) => { };

    private static string Guild(string nickname) => nickname.IndexOf('(') is >= 0 and var open && nickname.IndexOf(')', open) is var shut && shut > open ? nickname[(open + 1)..shut] : "";

    private static int HeadNumber(string head) => System.Text.RegularExpressions.Regex.Match(head, @"^head(\d{1,9})", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } found ? int.Parse(found.Groups[1].Value) : -1;

    /// <summary>The text with its message codes replaced (original 0x55D7D0).</summary>
    public string Replaced(string text) => Expand(text);

    private string Expand(string text)
    {
        for (int at = text.IndexOf("#t(", StringComparison.Ordinal); at >= 0 && text.IndexOf(')', at) is var end && end > at; at = text.IndexOf("#t(", StringComparison.Ordinal))
            text = text[..at] + (int.TryParse(text[(at + 3)..end].Trim(), out int token) && token >= 0 && token < _tokens.Length ? _tokens[token].Replace("#t(", "") : "") + text[(end + 1)..];
        for (int at = text.IndexOf("#p(", StringComparison.Ordinal); at >= 0 && text.IndexOf(')', at) is var last && last > at; at = text.IndexOf("#p(", StringComparison.Ordinal))
            text = text[..at] + (int.TryParse(text[(at + 3)..last].Trim(), out int part) && part >= 0 && part < _params.Count ? _params[part].Replace("#p(", "") : "") + text[(last + 1)..];
        foreach (char code in "1238")
            if (text.Contains("#" + code, StringComparison.Ordinal)) text = text.Replace("#" + code, Worn(code));
        if (text.Contains("#w", StringComparison.Ordinal) && !text.Contains("#w(", StringComparison.Ordinal)) text = text.Replace("#w", WeaponName(-1));
        if (text.Contains("#L", StringComparison.Ordinal) || text.Contains("#F", StringComparison.Ordinal)) { string file = Path.GetFileName(LevelFile()); text = text.Replace("#L", file).Replace("#F", file); }
        for (int attribute = 30; attribute >= 1 && text.Contains("#P", StringComparison.Ordinal); attribute--) text = text.Replace("#P" + attribute, Attribute(attribute - 1));
        text = text.Replace("#c", Spoken).Replace("#a", Stats.Account).Replace("#n", Stats.Nickname);
        for (int slot = 0; slot < 5 && text.Contains("#C", StringComparison.Ordinal); slot++) text = text.Replace("#C" + slot, Worn((char)('A' + slot)));
        if (text.Contains("#f", StringComparison.Ordinal) && !text.Contains("#f(", StringComparison.Ordinal)) text = text.Replace("#f", Worn('f'));
        if (text.Contains("#5", StringComparison.Ordinal)) text = text.Replace("#5", RiddenHorse());
        if (text.Contains("#6", StringComparison.Ordinal)) text = text.Replace("#6", Worn('6'));
        if (text.Contains("#m", StringComparison.Ordinal)) text = text.Replace("#m", Worn('m'));
        if (text.Contains("#g", StringComparison.Ordinal)) text = text.Replace("#g", Guild(Stats.Nickname));
        for (int at = text.IndexOf("#s(", StringComparison.Ordinal); at >= 0 && text.IndexOf(')', at) is var close && close > at; at = text.IndexOf("#s(", StringComparison.Ordinal))
            text = text[..at] + StringNamed(text[(at + 3)..close]).Replace("#s(", "") + text[(close + 1)..];
        return text;
    }

    /// <summary>The named strings of scripts, shared by the things of the world.</summary>
    public Dictionary<string, string> Strings { get; set; } = new();

    private readonly Dictionary<string, string> _ownStrings = new();

    /// <summary>The object's own "this." strings (original +0x20C, 0x551C50).</summary>
    public IReadOnlyDictionary<string, string> OwnStrings => _ownStrings;

    private string StringNamed(string name) => name.Trim().ToLowerInvariant() is var key ? Table(key).GetValueOrDefault(key, "") : "";

    private Dictionary<string, string> Table(string key) => key.StartsWith("this.", StringComparison.Ordinal) ? _ownStrings : Strings;

    private static bool HasWord(string text, string word)
    {
        for (int at = word.Length > 0 ? text.IndexOf(word, StringComparison.Ordinal) : -1; at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
            if ((at == 0 || ScriptScan.Separators.Contains(text[at - 1])) && (at + word.Length >= text.Length || ScriptScan.Separators.Contains(text[at + word.Length]))) return true;
        return false;
    }

    /// <summary>Whether the game key of that number (0 to 10) is held.</summary>
    public Func<int, bool> KeyDown { get; set; } = _ => false;

    private bool OnWall(double x, double y)
    {
        bool was = Npc.NotBlocking;
        Npc.NotBlocking = true;
        try { return Solid(x, y); }
        finally { Npc.NotBlocking = was; }
    }

    /// <summary>Whether something blocks the spot.</summary>
    public Func<double, double, bool> Solid { get; set; } = (_, _) => false;

    /// <summary>Puts a line over the player's head.</summary>
    public Action<string> Speak { get; set; } = _ => { };

    /// <summary>Changes the player's head (property 11) or body (property 35) picture.</summary>
    public Action<int, string> Dress { get; set; } = (_, _) => { };

    private readonly List<MoveStep> _moves = new();

    private void Glide(double dx, double dy, double seconds, int options)
    {
        (double x, double y) = _moves.Count > 0 ? (_moves[^1].TargetX, _moves[^1].TargetY) : (X.Get(), Y.Get());
        _moves.Add(new MoveStep { StartX = x, StartY = y, Dx = dx, Dy = dy, Time = seconds, TargetX = x + dx, TargetY = y + dy, Flags = options });
    }

    /// <summary>The thing's size in pixels, which places the point a move tries for walls and water (0x55885C).</summary>
    public Func<(int Width, int Height)> BodySize { get; set; } = () => (0, 0);

    private void StepMoves()
    {
        (int wide, int tall) = BodySize();
        MoveQueueSteps steps = new() { WidthTiles = wide / 16.0, HeightTiles = tall / 16.0, X = X.Get(), Y = Y.Get(), Epsilon = 0.0001, Queue = _moves, Facing = Facing, Flagged = Figure is not null, Bomy = Figure?.Gani.StartsWith("bomy_", StringComparison.Ordinal) == true, Animate = (name, index) => { if (Figure is not null) Figure.Gani = name ?? NumberedAnimations.Names[index]; }, Face = way => Facing = way, Blocked = OnWall, HasOwner = true, OwnerBlocked = (x, y) => TileType(x, y) == 11, Script = name => Raise(name) };
        MoveQueue.Run(steps);
        X.Set(steps.X);
        Y.Set(steps.Y);
    }

    /// <summary>Takes away what the player carries.</summary>
    public Action TakeCarry { get; set; } = () => { };

    /// <summary>The pictures the script shows, by their numbers: the file and the place in the level.</summary>
    public SortedDictionary<int, (string Picture, double X, double Y)> Images { get; } = new();

    /// <summary>Removes one shown image, text or polygon with its settings (0x4ED2C8).</summary>
    private void HideImage(int number)
    {
        Images.Remove(number);
        ImageModes.Remove(number);
        ImagePolygons.Remove(number);
        ImageTexts.Remove(number);
        ImageAnimations.Remove(number);
        ImageColours.Remove(number);
        ImageParts.Remove(number);
        ImageAlpha.Remove(number);
        ImageZoom.Remove(number);
        ImageLayers.Remove(number);
        ImagesUnder.Remove(number);
        ImagesOnScreen.Remove(number);
    }

    /// <summary>Removes every image, text and polygon the object shows, with their settings (0x529170).</summary>
    public void ClearImages()
    {
        foreach (int number in Images.Keys.Concat(ImageTexts.Keys).Concat(ImagePolygons.Keys).ToList())
        {
            HideImage(number);
        }
    }

    /// <summary>The parts of shown pictures that were chosen: left, top, width and height in pixels.</summary>
    public Dictionary<int, (int X, int Y, int Width, int Height)> ImageParts { get; } = new();

    /// <summary>Opens the level's sign of that number.</summary>
    public Action<int> ShowSign { get; set; } = _ => { };

    /// <summary>Runs an event in the numbered weapon (true) or thing of the level.</summary>
    public Action<bool, int, string> CallThing { get; set; } = (_, _, _) => { };

    /// <summary>Allows or stops the choosing of weapons.</summary>
    public Action<bool> Selecting { get; set; } = _ => { };

    /// <summary>Takes the features a script leaves enabled.</summary>
    public Action<int> EnableFeatures { get; set; } = _ => { };

    /// <summary>Chooses which parts of the status display are drawn.</summary>
    public Action<int> ShowStats { get; set; } = _ => { };

    /// <summary>Whether this script is a held weapon's.</summary>
    public Func<bool> IsWeapon { get; set; } = () => false;

    /// <summary>Whether the player is swimming.</summary>
    public Func<bool> Swimming { get; set; } = () => false;

    /// <summary>Whether a warp is waiting for its level (player slot 31, 0x528534).</summary>
    public Func<bool> AwaitingLevel { get; set; } = () => false;

    /// <summary>Whether the server runs the session (packet 44, read through 0x545E40).</summary>
    public Func<bool> ServerDecides { get; set; } = () => false;

    /// <summary>What the timeout countdown 0x55E424 tests: a client, server mode, leading, the object in the player's level, and other players there.</summary>
    public Func<(bool Client, bool ServerMode, bool Leading, bool InLevel, bool Shared)> TimeoutState { get; set; } = () => (false, false, false, false, false);

    /// <summary>Removes the images every weapon shows when default movement is on (0x529170 at the end of 0x5346A4).</summary>
    public Action ClearWeaponImages { get; set; } = () => { };

    /// <summary>How many things, signs and weapons there are.</summary>
    public Func<(int Things, int Signs, int Weapons)> Counts { get; set; } = () => (0, 0, 0);

    /// <summary>The notches the mouse wheel has turned in all, downward counting up.</summary>
    public Func<int> WheelDelta { get; set; } = () => 0;

    /// <summary>The place in the level under the mouse.</summary>
    public Func<(double X, double Y)> Mouse { get; set; } = () => (0, 0);

    /// <summary>Puts the mouse over a place in the level (the mousex and mousey setters, original 0x4F7504).</summary>
    public Action<double, double> PlaceMouse { get; set; } = (_, _) => { };

    /// <summary>Stops players hurting each other in this level.</summary>
    public Action Peace { get; set; } = () => { };

    /// <summary>Holds the view on a place, or with nothing returns it to the player.</summary>
    public Action<(double X, double Y)?> Look { get; set; } = _ => { };

    /// <summary>Asks to be moved to another server by name.</summary>
    public Action<string> ServerWarp { get; set; } = _ => { };

    /// <summary>Tells the server an action happened at a place, with its parameters.</summary>
    public Action<double, double, string, string> Trigger { get; set; } = (_, _, _, _) => { };

    /// <summary>Lays a picture over part of the tile sheet.</summary>
    public Action<TilesetDefinition> TileOverlay { get; set; } = _ => { };

    /// <summary>Drops the tile sheet definitions whose level start begins with the text.</summary>
    public Action<string> TileRemoval { get; set; } = _ => { };

    /// <summary>Takes away the numbered thing lying in the level.</summary>
    public Action<int> RemoveItem { get; set; } = _ => { };

    /// <summary>How many baddies the level has.</summary>
    public Func<int> Computers { get; set; } = () => 0;

    /// <summary>How many things and bombs lie in the level, and the chosen weapon's number.</summary>
    public Func<(int Items, int Bombs, int Weapon)> Lying { get; set; } = () => (0, 0, 0);

    /// <summary>The view's size, the mouse's place in it and the held buttons: one bit each for left, right and middle.</summary>
    public Func<(double Width, double Height, double X, double Y, int Buttons)> Screen { get; set; } = () => (0, 0, 0, 0, 0);

    /// <summary>How solid shown pictures were made, from 0 to 1.</summary>
    public Dictionary<int, double> ImageAlpha { get; } = new();

    /// <summary>The sprite of what the player carries, or less than zero for nothing.</summary>
    public Func<int> Held { get; set; } = () => -1;

    /// <summary>Hurts the player by hearts, knocked away from a point.</summary>
    public Action<double, double, double> HitSelf { get; set; } = (_, _, _) => { };

    /// <summary>How solid the thing itself is drawn, from 0 to 1.</summary>
    public double Solidity { get; private set; } = 1;

    /// <summary>What setcoloreffect multiplies the picture's red, green and blue by.</summary>
    public (double Red, double Green, double Blue) Shade { get; private set; } = (1, 1, 1);

    /// <summary>Puts the numbered item down at a place.</summary>
    public Action<int, double, double> LayItem { get; set; } = (_, _, _) => { };

    /// <summary>Puts the numbered item down beside this thing.</summary>
    public Action<int> LayBeside { get; set; } = _ => { };

    /// <summary>Told when a script turns weapons on or off.</summary>
    public Action<bool> Arming { get; set; } = _ => { };

    /// <summary>How far shown pictures are zoomed about their middles.</summary>
    public Dictionary<int, double> ImageZoom { get; } = new();

    /// <summary>How far the thing itself is zoomed about its middle.</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>The layers changeimgvis gave shown pictures.</summary>
    public Dictionary<int, int> ImageLayers { get; } = new();

    /// <summary>The shown pictures drawn under the players.</summary>
    public HashSet<int> ImagesUnder { get; } = new();

    /// <summary>The shown pictures placed in screen pixels.</summary>
    public HashSet<int> ImagesOnScreen { get; } = new();

    /// <summary>The pictures put on the light layer, whose colours add to what is below (changeimgvis 3, original layer 9).</summary>
    public HashSet<int> ImagesLit { get; } = new();

    /// <summary>The server's clock.</summary>
    public Func<int> Clock { get; set; } = () => 0;

    /// <summary>The shown texts as "font@style@text", sharing their numbers and places with the shown pictures.</summary>
    public Dictionary<int, string> ImageTexts { get; } = new();

    /// <summary>How shown images are laid over the picture: 0 added, 1 transparent, 2 taken away.</summary>
    public Dictionary<int, int> ImageModes { get; } = new();

    /// <summary>The corners, as x and y pairs, of the shown images that are filled polygons.</summary>
    public Dictionary<int, IReadOnlyList<double>> ImagePolygons { get; } = new();

    /// <summary>The colours given to shown pictures and texts.</summary>
    public Dictionary<int, (byte Red, byte Green, byte Blue)> ImageColours { get; } = new();

    /// <summary>Takes every baddy out of the level.</summary>
    public Action RemoveComputers { get; set; } = () => { };

    /// <summary>The thing's own number (original +0x11C).</summary>
    public Func<int> ThingNumber { get; set; } = () => 0;

    /// <summary>Tells the server a flag changed: 18 for set, 19 for unset; names of the thing's own or local tables are not told (original 0x551CF4, 0x54787C).</summary>
    public Action<int, string> FlagChanged { get; set; } = (_, _) => { };

    private string Word(ScriptStatement statement, int part) => Spelled(statement.Strings[part]).Trim();

    private string Spelled(ScriptNode? node) => node is null ? "" : node.Items is { } items && node.IsList ? string.Concat(items.Select(Spelled))
        : node.Operation?.Name == "v" && node.Parts[0] is { } number ? ScriptNumber.Text(ScriptValues.Value(number))
        : node.Operation?.Name == "T" && node.Parts[0] is { } padded ? Spelled(padded).Trim()
        : node.Operation?.Name == "I" && node.Parts[0] is { } list && node.Parts[1] is { } place ? Item(Spelled(list), ScriptMath.Round(ScriptValues.Value(place)))
        : node.Operation?.Name == "e" && node.Parts[0] is { } start && node.Parts[1] is { } length && node.Parts[2] is { } whole ? Cut(Spelled(whole), ScriptMath.Round(ScriptValues.Value(start)), ScriptMath.Round(ScriptValues.Value(length)))
        : node.Operation?.Name == "K" && node.Parts[0] is { } code ? ((char)(ScriptMath.Round(ScriptValues.Value(code)) & 0xFF)).ToString()
        : node.Operation?.Name == "R" && node.Parts[0] is { } choices ? ScriptFlags.Split(Spelled(choices)) is { Count: > 0 } options ? options[Random.Shared.Next(options.Count)] : ""
        : node.Operation?.Name == "f" && node.Parts.Length > 0 && node.Parts[0] is { } pictured ? PictureOf(ScriptMath.Round(ScriptValues.Value(pictured)))
        : node.Operation?.Name is "a" or "n" or "c" or "m" or "g" or "1" or "2" or "3" or "8" && node.Parts.Length > 0 && node.Parts[0] is { } whose && ScriptMath.Round(ScriptValues.Value(whose)) == 0 ? Expand("#" + node.Operation.Name)
        : node.Operation?.Name == "c" && node.Parts.Length > 0 && node.Parts[0] is { } speaker && ScriptMath.Round(ScriptValues.Value(speaker)) == -1 ? Message
        : node.Operation?.Name is "a" or "n" or "c" or "m" or "g" or "1" or "2" or "3" or "8" && node.Parts.Length > 0 && node.Parts[0] is { } numbered && ScriptMath.Round(ScriptValues.Value(numbered)) is > 0 and var other ? PlayerOf(other) is not { } who ? ""
            : node.Operation.Name switch { "a" => who.Account, "n" => who.Nickname, "c" => who.Chat, "m" => who.Gani, "g" => Guild(who.Nickname), "1" => who.Sword, "2" => who.Shield, "3" => who.Head, _ => who.Body }
        : node.Operation?.Name is { Length: 2 } part && part[0] == 'C' && part[1] is >= '0' and <= '4' && node.Parts.Length > 0 && node.Parts[0] is { } painted ? ColourName(PlayerOf(ScriptMath.Round(ScriptValues.Value(painted))), part[1] - '0')
        : node.Operation?.Name == "P" && node.Parts.Length > 0 && node.Parts[0] is { } slotted && ScriptMath.Round(ScriptValues.Value(slotted)) is >= 1 and <= 30 and var slot ? Attribute(slot - 1)
        : node.Operation?.Name == "k" && node.Parts[0] is { } key ? KeyName(ScriptMath.Round(ScriptValues.Value(key)))
        : node.Operation?.Name == "w" && node.Parts[0] is { } held ? WeaponName(ScriptMath.Round(ScriptValues.Value(held)))
        : Expand(node.Text);

    private System.Collections.Generic.List<string> Listed(string list) => ScriptFlags.Split(StringNamed(list));

    private string Item(string list, int at) => ScriptFlags.Split(StringNamed(list)) is { } items && at >= 0 && at < items.Count ? items[at] : "";

    private static string Cut(string text, int start, int length)
    {
        start = Math.Clamp(start, 0, text.Length);
        if (length < 0) length = text.Length;
        return text.Substring(start, Math.Min(length, text.Length - start));
    }

    private void ListChange(ScriptStatement statement, bool create, Func<System.Collections.Generic.List<string>, bool> change)
    {
        string name = statement.Strings[0]?.Text.Trim() ?? "", key = name.ToLowerInvariant();
        if (name.Length == 0) return;
        bool found = Table(key).TryGetValue(key, out string? text);
        if (!found && !create) return;
        System.Collections.Generic.List<string> items = found ? ScriptFlags.Split(text!) : new();
        if (!change(items)) return;
        Table(key)[key] = ScriptFlags.Join(items);
        Report(18, name + "=" + Table(key)[key]);
    }

    private void Report(int code, string text)
    {
        if ((!ServerDecides() || text.StartsWith("client.", StringComparison.Ordinal)) && !text.StartsWith("local.", StringComparison.Ordinal) && !text.StartsWith("this.", StringComparison.Ordinal)) FlagChanged(code, text);
    }

    /// <summary>The words above the thing (original +0x88, at most 200 characters).</summary>
    public string Message { get; set; } = "";

    /// <summary>The steps the words are still shown (original +0x130).</summary>
    public int MessageTicks { get; set; }

    /// <summary>The person the thing shows itself as after showcharacter.</summary>
    public OnlinePlayer? Figure { get; set; }

    /// <summary>The old sprite number of this object's character animation at its current step; zero without one (original 0x4F6F10).</summary>
    /// <summary>Puts a character into the old sprite animation "def" at the given step: 0 to 38, or 39 and 40 (original 0x4F871C through 0x56FC00); nothing on special worlds.</summary>
    /// <summary>The number of frames of a named animation, or nothing when it is not loaded.</summary>
    public Func<string, int?> GaniFrames { get; set; } = _ => null;

    public void SetSprite(double wanted)
    {
        if (Figure is not { } figure || SpecialWorld() || !(wanted is >= 0 and <= 38 || ScriptMath.Round(wanted) is 39 or 40)) return;
        int before = SpriteNumber();
        if (ScriptMath.Round(wanted) == 9) PlaySoundAt(SwordPower == 2 ? "axe.wav" : "sword.wav", X.Get() + 1.5, Y.Get() + 2);
        if (ScriptMath.Round(wanted) == 33 && Bow.Length > 0) { figure.Gani = NumberedAnimations.Names[15] + "," + Bow; return; }
        figure.Gani = "def";
        if (ScriptMath.Round(wanted) < (GaniFrames("def") ?? int.MaxValue)) figure.Step = ScriptMath.Round(wanted);
        if (figure.Step is 23 or 39 || figure.Step == 20 && before != 20 && Frames() % 5 == 0) PlaySoundAt(LevelSteps.LiftSound(figure.Male), X.Get() + 1.5, Y.Get() + 2);
    }

    public int SpriteNumber() => Figure is { } figure ? NumberedAnimations.Sprite(figure.Gani, figure.Step) : 0;

    /// <summary>The way the thing faces: 0 up, 1 left, 2 down, 3 right.</summary>
    public int Facing { get; set; } = 2;

    /// <summary>The tiles given by setshape2.</summary>
    public NpcShape Shape { get; } = new();

    /// <summary>Asks for the thing to be given to the player as the weapon of this name (original 0x4EBB6C).</summary>
    public Action<string> ToWeapons { get; set; } = _ => { };
    public Action<string> ToInventory { get; set; } = _ => { };

    /// <summary>Hides the player's sword for a number of ticks.</summary>
    public Action<int> HideSword { get; set; } = _ => { };

    /// <summary>Starts an animation on the player (original 0x4EF8A0).</summary>
    public Action<string> PlayerAnimation { get; set; } = _ => { };

    /// <summary>Whether the player's level has no baddies left (original 0x4F259C).</summary>
    public Func<bool> ComputersDead { get; set; } = () => false;

    /// <summary>The place the view is held on, if any.</summary>
    public Func<(double X, double Y)?> Focused { get; set; } = () => null;

    /// <summary>Hits a baddy by its place in the list, with a power, from a spot (original 0x4ED3F8).</summary>
    public Action<int, int, double, double> HitComputer { get; set; } = (_, _, _, _) => { };

    /// <summary>The shown animations, sharing their numbers with the shown pictures.</summary>
    public Dictionary<int, OnlinePlayer> ImageAnimations { get; } = new();

    /// <summary>The player's sword (#1), shield (#2), head (#3) or body (#8) picture.</summary>
    public Func<char, string> Worn { get; set; } = _ => "";

    /// <summary>Gives the sword (false) or shield (true) another picture, keeping its power.</summary>
    public Action<bool, string> Repicture { get; set; } = (_, _) => { };

    /// <summary>The name of the key bound to a game action (#k).</summary>
    public Func<int, string> KeyName { get; set; } = _ => "";

    /// <summary>The name of the player's weapon at a place, or of the chosen one for -1 (#w, original 0x4F940C).</summary>
    public Func<int, string> WeaponName { get; set; } = _ => "";

    /// <summary>The player's level's file name (#L, original 0x4F9228).</summary>
    public Func<string> LevelFile { get; set; } = () => "";

    /// <summary>The player's attribute picture at a place from 0 (#P1 to #P5, original 0x4F9464).</summary>
    public Func<int, string> Attribute { get; set; } = _ => "";

    /// <summary>The tile at a place of the player's level, rows of 64 (board[], original 0x4F1968).</summary>
    public Func<int, int> TileAt { get; set; } = _ => 0;

    /// <summary>Changes the tile at a place of the player's level.</summary>
    public Action<int, int> PutTile { get; set; } = (_, _) => { };

    private static int Cell(ScriptNode node) => node.Parts[0] is { } index && ScriptMath.Round(ScriptValues.Value(index)) is var at && at >= 0 && at < 0x1000 ? at : -1;

    private static int Spot(ScriptNode node) => node.Parts[0] is { } across && node.Parts[1] is { } down && ScriptMath.Round(ScriptValues.Value(across)) is var x && x >= 0 && x < 64 && ScriptMath.Round(ScriptValues.Value(down)) is var y && y >= 0 && y < 64 ? y * 64 + x : -1;

    /// <summary>What the player last said.</summary>
    public string Spoken { get; set; } = "";

    /// <summary>Hurts the player by hearts, away from the thing.</summary>
    public Action<double> Harm { get; set; } = _ => { };

    /// <summary>Sets off an explosion of a kind and reach at a place.</summary>
    public Action<int, int, double, double> Blast { get; set; } = (_, _, _, _) => { };

    /// <summary>Turns the player to face a direction.</summary>
    public Action<int> Turn { get; set; } = _ => { };

    /// <summary>Turns walking by the arrow keys on or off.</summary>
    public Action<bool> Movement { get; set; } = _ => { };

    /// <summary>Takes the player to a level and place.</summary>
    public Action<string, double, double> Warp { get; set; } = (_, _, _) => { };

    /// <summary>Whether the script hid its thing.</summary>
    public bool Hidden { get; private set; }

    private bool _shownByScript;

    /// <summary>Takes the server's display flag unless the script has shown or hidden its thing (property 13, original 0x559DBF).</summary>
    public void ServerShows(bool shown)
    {
        if (!_shownByScript && !Npc.Destroyed) Hidden = !shown;
    }

    /// <summary>Whether a script was compiled.</summary>
    public bool Active => run is not null;

    /// <summary>The number a variable of the script holds, or NaN.</summary>
    public double Number(string name) => mine.Find(name, false)?.Number ?? double.NaN;

    /// <summary>One tick of a sleeping script, which goes on after its sleep when the time is up (twenty ticks a second).</summary>
    public void Tick()
    {
        if (run is null || Npc.Destroyed) return;
        if (_waiting is { } held)
        {
            _params = held.Parameters;
            Advance(held.Event);
            return;
        }
        if (Debugger.Paused) return;
        if (_moves.Count > 0) StepMoves();
        (bool client, bool serverMode, bool leading, bool inLevel, bool shared) = TimeoutState();
        bool fired = false;
        _timeout = TimeoutCountdown.Tick(true, client, serverMode, leading, inLevel, shared, TimedEverywhere, _timeout, () => { }, () => fired = true);
        if (fired) Raise("timeout");
        if (Npc.SleepTicks <= 0 || --Npc.SleepTicks > 0) return;
        run.Flow.Stopped = false;
        run.Flow.Position = Npc.ResumePosition;
        Advance("");
    }

    /// <summary>Raises an event: the script runs from its start with the event's condition true.</summary>
    private List<string> _params = new();

    /// <summary>Raises an action's event with its value split into the parameters scripts read (original 0x55AED7).</summary>
    public bool Raise(string name, string value)
    {
        List<string> before = _params;
        _params = ParameterList.Split(value.Length == 0 && OwnParameters is { } own ? own : value, ",");
        try { return Run(name); }
        finally { _params = before; }
    }

    /// <summary>The parameters an object owned by a player falls back on when its event brings none (+0x50, original 0x55AEE1); none for other objects.</summary>
    public string? OwnParameters { get; set; }

    /// <summary>Raises an event with no value: the parameters are cleared, or for an owned object set to its own (original 0x55AEC0 to 0x55AF17).</summary>
    public bool Raise(string name) => Raise(name, "");

    private bool Run(string name)
    {
        if (run is null || Npc.Destroyed || Debugger.Paused) return false;
        events.Add(name);
        run.Begin(0);
        Advance(name);
        return true;
    }

    private void Advance(string name)
    {
        run!.Run(StepLimit);
        _waiting = run.Waiting ? (name, _params) : null;
        if (run.Finished && Debugger.Held == run) Debugger.Run();
        if (_waiting is null) events.Remove(name);
    }
}

public sealed partial class OnlineWorld
{
    /// <summary>The bombs scripts put down, as the text to send under code 4 (original 0x546B8C).</summary>
    public Queue<string> BombsToSend { get; } = new();

    /// <summary>The text a script asked to show, until the client takes it.</summary>
    public string? Said { get; set; }

    /// <summary>The ticks the player is still held by a script.</summary>
    public int Frozen { get; set; }

    /// <summary>The ticks the player is still hidden by a script.</summary>
    public int Unseen { get; set; }

    private readonly HashSet<string> _flags = new();

    /// <summary>Places scripts asked to take the player to (setlevel2, original 0x4EE064).</summary>
    public Queue<(string Level, double X, double Y)> Warps { get; } = new();

    /// <summary>The sword and shield properties still to be told to the server.</summary>
    public Queue<(int Id, string Value)> Rearmed { get; } = new();

    private int _reportedStatus = -1;

    private (int X, int Y) _reportedCell = (-1, -1);

    /// <summary>Sends the big map cell, properties 43 and 44, when it changes.</summary>
    public void ReportCell()
    {
        if (!OnBigMap || (Self.GridX, Self.GridY) == _reportedCell) return;
        _reportedCell = (Self.GridX, Self.GridY);
        Rearmed.Enqueue((43, ((char)(Self.GridX + 32)).ToString()));
        Rearmed.Enqueue((44, ((char)(Self.GridY + 32)).ToString()));
    }

    /// <summary>Sends the status property when it changes: paused adds one, male four (original 0x53F799).</summary>
    public void ReportStatus(bool paused, bool hiding = false)
    {
        int status = Self.Status & ~0x6F | (paused ? 1 : 0) | (Unseen > 0 || hiding ? 2 : 0) | (Self.Male ? 4 : 0) | (Self.HalfHearts <= 0 && DeadTicks >= 28 ? 8 : 0) | (SwordHidden >= 0 ? 0x20 : 0) | (Self.CanSpin ? 0x40 : 0);
        if (status == _reportedStatus) return;
        _reportedStatus = status;
        Rearmed.Enqueue((18, ((char)(status + 32)).ToString()));
    }

    /// <summary>Whether the arrow keys walk the player; scripts turn this off and on.</summary>
    public bool DefaultMovement { get; private set; } = true;

    /// <summary>The direction a script turned the player to, for the client to take.</summary>
    public int? Turned { get; set; }

    /// <summary>Marks the players a voice block is sent to for ten frames: those of the nine neighbouring cells within sixteen tiles each way (original 0x548B9C-0x548BBC, 0x543F20).</summary>
    public void Whispered()
    {
        foreach (OnlinePlayer other in NearbyPlayers.Collect(Self.X, Self.Y, false, Others.Values.Where(other => (other.Level.Length == 0 || other.Level == LevelName || other.GridX != Self.GridX || other.GridY != Self.GridY) && Math.Abs(other.GridX - Self.GridX) <= 1 && Math.Abs(other.GridY - Self.GridY) <= 1).GroupBy(other => (other.GridX - Self.GridX + 1, other.GridY - Self.GridY + 1)).Select(cell => (cell.Key.Item1, cell.Key.Item2, cell.Select(other => new NearPlayer<OnlinePlayer>(other, other.X, other.Y, other.Unlisted, other.Unheard, other.Muted, other.HomeCellOnly)))), [], 0, 0)) other.HeardTicks = 10;
    }

    /// <summary>The player said a line: every thing hears it and runs "playerchats".</summary>
    public void Chatted(string line)
    {
        foreach (OnlineNpc npc in Npcs.Values.ToList())
        {
            npc.Host.Spoken = line;
            npc.Host.Raise("playerchats");
        }
    }

    private int _wheel;

    /// <summary>The wheel turned a notch, 1 downward: every thing and weapon runs "mousewheel" (original 0x521928).</summary>
    public void Wheeled(int notch)
    {
        _wheel += notch;
        foreach (OnlineNpc npc in Listeners()) npc.Host.Raise("mousewheel");
    }

    private List<OnlineNpc> Listeners() => Npcs.Values.Concat(Weapons.Select(weapon => weapon.Thing)).Distinct().ToList();

    /// <summary>A mouse button went down over the game, "left", "right", "middle" or "double" for a double click (original 0x51A45A, 0x51E246).</summary>
    public void MousePressed(string button)
    {
        foreach (OnlineNpc npc in Listeners()) npc.Host.Raise("mousedown", button);
    }

    /// <summary>A character was typed: scripts run "keypressed" with its key code and the character (original 0x521C64).</summary>
    public void KeyTyped(int code, char character)
    {
        foreach (OnlineNpc npc in Listeners()) npc.Host.Raise("keypressed", $"{code},{character}");
    }

    /// <summary>The features scripts leave enabled, all of them at first (enablefeatures).</summary>
    public int Features { get; private set; } = 0xFFFF;

    /// <summary>Whether a script asked for the timeout seconds to be shown (timershow, the player byte at 0x2BA).</summary>
    public bool TimerShown { get; private set; }

    /// <summary>The terrain height at a place, kept by the client (the global height function at 0x582054).</summary>
    public Func<double, double, double> Height { get; set; } = (_, _) => 0;

    /// <summary>The animation frame of the local player, kept by the client (playeranistep, the player field at 0x44).</summary>
    public int PlayerFrame { get; set; }

    /// <summary>Whether the pause box is shown over the game, kept by the client (the menu-shown state at 0x5286DC).</summary>
    public bool PauseShown { get; set; }

    /// <summary>Whether Ctrl and a letter may show an emoticon (original 0x52BDA0).</summary>
    public bool CanEmote => (Features & 0x1000) != 0;

    /// <summary>Whether players' names are drawn under them (original 0x539D69, 0x569ABF).</summary>
    public bool NamesShown => (Features & 0x200) != 0;

    /// <summary>Whether the weapon menu may open, the weapon be switched with a key and the chat line be entered (original 0x534F53, 0x535590, 0x534D36).</summary>
    public bool MenuAllowed => (Features & 4) != 0;
    public bool SwitchAllowed => (Features & 0x20) != 0;
    public bool ChatAllowed => (Features & 0x40) != 0;

    /// <summary>Whether the pause key may pause (original 0x534FEE).</summary>
    public bool PauseAllowed => (Features & 2) != 0 && !_pauseDisabled && !Sparring;

    private bool _pauseDisabled;

    /// <summary>Looped sounds and music stops scripts asked for, for the client to take.</summary>
    public Queue<(bool Start, string Name)> Loops { get; } = new();

    /// <summary>The music volume a script asked for, left and right from 0 to 1, for the client to set.</summary>
    public (double Left, double Right)? MusicVolume { get; set; }

    /// <summary>The animations scripts put in the place of the player's standard ones.</summary>
    public Dictionary<string, string> Replaced { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The player chose an emoticon: every thing and weapon runs "emoticon" (original 0x52BE49).</summary>
    public void EmoticonChosen()
    {
        foreach (OnlineNpc npc in Listeners()) npc.Host.Raise("emoticon");
    }

    /// <summary>A mouse button was let go over the game (original 0x51D693).</summary>
    public void MouseReleased()
    {
        foreach (OnlineNpc npc in Listeners()) npc.Host.Raise("mouseup");
    }

    /// <summary>Which of the eleven game keys are held.</summary>
    public bool[] KeysDown { get; } = new bool[11];

    /// <summary>Whether the board or a thing blocks the spot, as the client sees it.</summary>
    public Func<double, double, bool> Blocked { get; set; } = (_, _) => false;

    /// <summary>Lines scripts gave the player to say, still to be told to the server.</summary>
    public Queue<string> Spoke { get; } = new();

    /// <summary>Set when a script took what the player carries, for the client to let go.</summary>
    public bool CarryTaken { get; set; }

    private readonly Dictionary<string, string> _strings = new();

    private int _calls;

    /// <summary>Whether the player may choose weapons; scripts turn this off and on.</summary>
    public bool CanSelectWeapons { get; private set; } = true;

    /// <summary>The parts of the status display to draw, one bit each (the player's word at +0x274).</summary>
    public int HudParts { get => Ghost ? 0x500 : _hudParts; private set => _hudParts = value; }
    private int _hudParts = 0x7FF;

    /// <summary>The place in the level under the mouse, as the client last saw it.</summary>
    public (double X, double Y) Pointer { get; set; }

    /// <summary>Told when a script moves the mouse to a place of the level.</summary>
    public Action<double, double>? MouseMoved { get; set; }

    /// <summary>Whether this level stops players hurting each other.</summary>
    public bool NoKilling { get; private set; }

    /// <summary>Set when a level script moved the player, which unlike a weapon's move does not raise the moved flag +0x180 (0x4F7829 to 0x4F784D).</summary>
    public bool QuietlyPlaced { get; set; }
    /// <summary>Whether an object marked as a sparring zone makes the level one (original 0x55AF49).</summary>
    public bool Sparring => Here.Any(Zone);

    private static bool Zone(OnlineNpc npc) => npc.SparringZone;

    /// <summary>The place a script holds the view on.</summary>
    public (double X, double Y)? Focus { get; private set; }

    private string _warpedTo = "";

    /// <summary>Server names waiting to be asked for with code 41, each only when it differs from the last (original 0x548538).</summary>
    public Queue<string> ServerWarps { get; } = new();

    /// <summary>Action lines waiting to be sent with code 38.</summary>
    public Queue<string> Triggers { get; } = new();

    /// <summary>An action line: the thing's number in three characters (spaces for none), the place in half tiles, the action and, after a comma, its parameters (original 0x5482B0).</summary>
    public static string TriggerLine(int id, double x, double y, string action, string parameters) =>
        new string(new[] { (char)((id >> 14) + 32), (char)(((id >> 7) & 0x7F) + 32), (char)((id & 0x7F) + 32), (char)(byte)(ScriptMath.Round(x * 2) + 32), (char)(byte)(ScriptMath.Round(y * 2) + 32) }) + action + (parameters.Length > 0 ? "," + parameters : "");

    /// <summary>The tile sheet definitions scripts added; kind four ones lay a picture at a pixel place of the sheet.</summary>
    public List<TilesetDefinition> TileDefinitions { get; } = new();

    /// <summary>Places of removed things waiting to be told to the server with code 13, in half tiles.</summary>
    public Queue<string> Removed { get; } = new();

    /// <summary>One tick of the dropped things told to the server where one takes them: the ones walked onto are taken and the old ones go (original 0x57F028).</summary>
    public void StepItems() => DroppedItems.Tick(Items, 0, Self.X, Self.Y, Self.HalfHearts > 0, !_offline, effect => effect is <= 5 or 7 or 8 or 19 or 24, (name, _, _) => Detonations.Enqueue(name),
        (item, effect) => FlagReports.Enqueue((0x20, new string(new[] { (char)(32 + (int)Math.Round(item.X * 2 + 0.0001)), (char)(32 + (int)Math.Round(item.Y * 2 + 0.0001)), (char)(32 + effect) }))), _ => { }, Gain, _ => { }, () => { });

    /// <summary>Takes what a chest holds and shows it above the chest for a moment (original 0x531A88).</summary>
    public void Unchest(int item, double x, double y)
    {
        Gain(item);
        if (item >= 0 && item < DroppedItems.EffectOfKind.Length) Items.Add(new DroppedItem { Kind = DroppedItems.EffectOfKind[item], Timer = 0x18, X = x, Y = y - 1, Taken = true, Brief = true });
    }

    /// <summary>Takes what a dropped thing or a chest holds, by its item number.</summary>
    public void Gain(int effect)
    {
        PickupState state = new() { Rupees = Self.Rupees, Arrows = Self.Arrows, Bombs = Self.Bombs, GloveLevel = Self.Glove, SwordPower = Self.SwordPower, ShieldPower = Self.ShieldPower, MaxHearts = Self.MaxHearts, Health = Self.HalfHearts / 2.0 };
        ItemPickup.Apply(state, effect, LevelName);
        GiveBuiltIn(effect, true);
        (Self.Rupees, Self.Arrows, Self.Bombs, Self.Glove) = (state.Rupees, state.Arrows, state.Bombs, state.GloveLevel);
        (Self.SwordPower, Self.ShieldPower, Self.MaxHearts) = (state.SwordPower, state.ShieldPower, state.MaxHearts);
        Self.HalfHearts = Math.Min(state.MaxHearts * 2, (int)Math.Round((state.Health + state.HealthRestored) * 2));
        if (state.Refilled) Self.CanSpin = true;
        if (state.SwordPicture is { } sword) Self.Sword = sword;
        if (state.ShieldPicture is { } shield) Self.Shield = shield;
    }

    /// <summary>The picture signs and menus are lettered with, as a script last chose it.</summary>
    public string LettersFile { get; set; } = "letters.png";

    /// <summary>The mouse pointer file a script chose (setcursor2), empty for the usual pointer.</summary>
    public string CursorFile { get; set; } = "";

    private static readonly (double X, double Y)[] LiftReach = { (1.5, 0), (-0.5, 2), (1.5, 4), (3.5, 2) };

    private static readonly (double X, double Y)[] PushReach = { (1.5, 0.5), (0, 2), (1.5, 3.5), (3, 2) };
    private static readonly (int X, int Y)[] PushStep = { (0, -1), (-1, 0), (0, 1), (1, 0) };

    private static readonly (double X, double Y)[] PullReach = { (1.5, 0.9), (0, 2), (1.5, 3.1), (3, 2) };
    private static readonly (int X, int Y)[][] PullBehind = { new[] { (0, 3), (1, 3) }, new[] { (3, 0), (3, 1) }, new[] { (0, -3), (1, -3) }, new[] { (-3, 0), (-3, 1) } };

    private bool EdgeFree(OnlineNpc thing, int way)
    {
        (int width, int height) = Extent(thing);
        (double wide, double high) = (width / 16.0, height / 16.0);
        bool free = true;
        if (way % 2 == 0) for (double x = thing.X; x < thing.X + wide; x++) free &= !Blocked(x, way == 0 ? thing.Y - 1 : thing.Y + high);
        else for (double y = thing.Y; y < thing.Y + high; y++) free &= !Blocked(way == 1 ? thing.X - 1 : thing.X + wide, y);
        return free;
    }

    private (int X, int Y)? Shift(OnlineNpc thing, int way, int sign, string eventName)
    {
        (int stepX, int stepY) = (PushStep[way].X * sign, PushStep[way].Y * sign);
        (thing.X, thing.Y) = (thing.X + stepX, thing.Y + stepY);
        (Self.X, Self.Y) = (Self.X + stepX, Self.Y + stepY);
        thing.Host.Raise(eventName);
        return (stepX, stepY);
    }

    /// <summary>Pushes the pushable object ahead of the player one tile when the tiles beyond it are free; gives the step the player takes with it (original 0x53085C, 0x5306FC).</summary>
    public (int X, int Y)? PushThing(int direction)
    {
        int way = direction & 3;
        (double dx, double dy) = PushReach[way];
        if (Here.FirstOrDefault(entry => !entry.Host.Hidden && Covers(entry, Self.X + dx, Self.Y + dy)) is not { } found || !found.Host.Pushable || !EdgeFree(found, way)) return null;
        bool wet = InWater(found.X + 1.5, found.Y + 2.0);
        (int X, int Y)? step = Shift(found, way, 1, "waspushed");
        if (!found.Host.Hidden && InWater(found.X + 1.5, found.Y + 2.0) != wet) Cross(found, !wet);
        return step;
    }

    private void Cross(OnlineNpc character, bool entered)
    {
        if (entered)
        {
            AddLeaps(5, character.X + 0.5, character.Y + 1.0);
            Heard.Enqueue(LevelSteps.EffectSound(5, character.X + 0.5, character.Y + 1.0));
        }
        if (character.Host.Npc.IsCharacter && character.Host.Figure is { } figure && (entered ? figure.Gani != "dead" : figure.Gani == "dead")) figure.Gani = entered ? "swim" : "idle";
    }

    /// <summary>Pulls the pullable object ahead of the player one tile toward the player when the tiles behind the player and beyond the object are free; gives the step the player takes back (original 0x531110).</summary>
    public (int X, int Y)? PullThing(int direction)
    {
        int way = direction & 3;
        (double dx, double dy) = PullReach[way];
        if (Here.FirstOrDefault(entry => !entry.Host.Hidden && Covers(entry, Self.X + dx, Self.Y + dy)) is not { } found || !found.Host.Pullable) return null;
        (int column, int row) = ((int)Math.Floor(Self.X + dx), (int)Math.Floor(Self.Y + dy));
        if (PullBehind[way].Any(offset => Blocked(column + offset.X, row + offset.Y)) || !EdgeFree(found, way ^ 2)) return null;
        return Shift(found, way, -1, "pulled");
    }

    /// <summary>The object in the player's hands, off the level until it is thrown.</summary>
    public OnlineNpc? CarriedThing { get; private set; }

    /// <summary>Picks up the liftable object just ahead of the player (original 0x530640).</summary>
    public bool LiftThing(int direction)
    {
        (double dx, double dy) = LiftReach[direction & 3];
        if (CarriedThing is not null || Npcs.FirstOrDefault(entry => !entry.Value.Host.Hidden && Covers(entry.Value, Self.X + dx, Self.Y + dy)) is not { Value: { } found } || !found.Host.Liftable) return false;
        CarriedThing = found;
        Npcs.Remove(Npcs.First(entry => entry.Value == found).Key);
        return true;
    }

    /// <summary>The objects to draw: those on the level and the one in the player's hands.</summary>
    public IEnumerable<OnlineNpc> DrawnThings => CarriedThing is null ? Here : Here.Append(CarriedThing);

    /// <summary>The npcs of the level the player is in: those numbered below 1000 and the server's others last sent in it.</summary>
    public IEnumerable<OnlineNpc> Here => Npcs.Values.Where(npc => npc.Id < 1000 || npc.Level.Equals(LevelName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts the carried object above the carry base place, centred on it (original 0x5690E5 to 0x569150).</summary>
    public void PlaceCarried(double x, double y)
    {
        if (CarriedThing is not { } thing) return;
        (int width, int height) = Extent(thing);
        (thing.X, thing.Y) = (x + 1 - width / 32.0, y + 2 - height / 16.0);
    }

    /// <summary>Puts the carried object down where its flight ended and tells it that it was thrown (original 0x577E7B).</summary>
    public void LandThing(double x, double y)
    {
        if (CarriedThing is not { } thing) return;
        (int width, int height) = Extent(thing);
        (thing.X, thing.Y) = width > 0 ? (x + 1 - width / 32.0, y + 2.75 - height / 16.0) : (x, y + 0.75);
        int free = 0;
        while (Npcs.ContainsKey(free)) free++;
        Npcs[free] = thing;
        CarriedThing = null;
        thing.Host.Raise("wasthrown");
    }

    private readonly System.Runtime.CompilerServices.StrongBox<double> _gravity = new(2);

    /// <summary>Whether a sign or message box is open.</summary>
    public bool Reading { get; set; }

    /// <summary>The Windows key numbers held down, for keydown2.</summary>
    public HashSet<int> VirtualDown { get; } = new();

    /// <summary>The level pixel at the view's top left corner, as last drawn.</summary>
    public (double X, double Y) Camera { get; set; }

    /// <summary>The address a script asked to open, until the player has been offered it (openurl).</summary>
    public string OfferedAddress { get; set; } = "";

    /// <summary>The colour a script lays over the whole view (seteffect), kept until the connection ends.</summary>
    public (double Red, double Green, double Blue, double Alpha) Effect { get; set; }

    private (OnlineNpc Carrier, double X, double Y)? _ride;

    /// <summary>How far the object the player is attached to has moved since last asked (original 0x5666A8, 0x566844).</summary>
    public (double X, double Y) TakeRide()
    {
        if (_ride is not { } ride) return (0, 0);
        if (!Npcs.ContainsValue(ride.Carrier))
        {
            _ride = null;
            if (!_offline) ReportAttach(null);
            return (0, 0);
        }
        _ride = (ride.Carrier, ride.Carrier.X, ride.Carrier.Y);
        return (ride.Carrier.X - ride.X, ride.Carrier.Y - ride.Y);
    }

    /// <summary>Turns the numbered arrow back and tells the server (original 0x4EC3E0, 0x547048).</summary>
    public void ReflectArrow(int index)
    {
        if (index < 0 || index >= Shots.Count) return;
        ShotThing arrow = Shots[index];
        int way = Math.Abs(arrow.Dx) >= Math.Abs(arrow.Dy) ? arrow.Dx < 0 ? 1 : 3 : arrow.Dy < 0 ? 0 : 2;
        (arrow.Dx, arrow.Dy) = (-arrow.Dx, -arrow.Dy);
        if (arrow.Kind is >= 0x6B and < 0x6F) arrow.Kind = 0x6B + (way + 2) % 4;
        if (!_offline) FlagReports.Enqueue((9, new string(new[] { (char)(32 + (int)Math.Round(arrow.X * 2)), (char)(32 + (int)Math.Round(arrow.Y * 2)), (char)(32 + way + 4 + (arrow.Origin == 1 ? 8 : 0)), (char)(32 + arrow.Kind), (char)(33 + arrow.Mode) })));
    }

    /// <summary>Tells the server the tiles of an area of the board, cut to the board (original 0x4EE828).</summary>
    public void ReportBoard(int left, int top, int width, int height)
    {
        int right = Math.Min(Board.Size, left + width), bottom = Math.Min(Board.Size, top + height);
        (left, top) = (Math.Max(0, left), Math.Max(0, top));
        if (_offline || right <= left || bottom <= top) return;
        StringBuilder text = new();
        foreach (int value in new[] { left, top, right - left, bottom - top }) text.Append((char)(32 + value));
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++) text.Append((char)(32 + (Tiles[y * Board.Size + x] >> 7 & 0x7F))).Append((char)(32 + (Tiles[y * Board.Size + x] & 0x7F)));
        FlagReports.Enqueue((1, text.ToString()));
    }

    /// <summary>Takes the numbered dropped thing for the player from anywhere (original 0x4ED8F0).</summary>
    public void Take(int index)
    {
        if (index < 0 || index >= Items.Count) return;
        if (Array.IndexOf(DroppedItems.EffectOfKind, Items[index].Kind) is >= 0 and var effect) Gain(effect);
        RemoveItem(index);
    }

    /// <summary>take2: the numbered dropped thing goes to the running object, which gains its rupees, bombs, darts or heart and shows the new count for 20 ticks (original 0x4ED8F0, 0x55B3B8); not on special worlds or without a level.</summary>
    public void Take(int index, NpcScriptHost taker)
    {
        if (SpecialWorld || !HasBoard || index < 0 || index >= Items.Count) return;
        if (Array.IndexOf(DroppedItems.EffectOfKind, Items[index].Kind) is >= 0 and var effect)
        {
            ItemHolder holder = new() { Rupees = taker.Rupees, Bombs = taker.Bombs, Arrows = taker.Darts, Power = taker.HalfHearts / 2.0 };
            (holder.Levels[0], holder.Levels[1], holder.Levels[2], holder.Levels[3]) = (taker.GlovePower, taker.BombPower, taker.SwordPower, taker.ShieldPower);
            ItemEffects.Apply(holder, effect);
            (taker.Rupees, taker.Bombs, taker.Darts, taker.HalfHearts, taker.GlovePower, taker.BombPower, taker.SwordPower, taker.ShieldPower) = (holder.Rupees, holder.Bombs, holder.Arrows, (int)Math.Round(holder.Power * 2), holder.Levels[0], holder.Levels[1], holder.Levels[2], holder.Levels[3]);
            if (effect == 5 && taker.Figure is { } figure) (figure.HeartTicks, figure.HalfHearts) = (60, taker.HalfHearts);
            else if (holder.Timer > 0) taker.Counter = (holder.LastItem, holder.Shown, holder.Timer);
        }
        RemoveItem(index);
    }

    /// <summary>Removes the numbered dropped thing and queues its place for the server (original 0x4EE9E8, 0x547480).</summary>
    public void RemoveItem(int index)
    {
        if (index < 0 || index >= Items.Count) return;
        Removed.Enqueue(new string(new[] { (char)((int)(Items[index].X * 2) + 32), (char)((int)(Items[index].Y * 2) + 32) }));
        Items.RemoveAt(index);
    }

    /// <summary>The view and mouse as the client last saw them.</summary>
    public (double Width, double Height, double X, double Y, int Buttons) View { get; set; }

    /// <summary>The sprite of what the player carries, as the client last told.</summary>
    public int Holding { get; set; } = -1;

    /// <summary>Tells held weapons near the place and things covering it that the action happened there (original 0x53E7A8).</summary>
    public void RaiseAction(double x, double y, string action, string parameters)
    {
        if (_calls >= 16) return;
        _calls++;
        try { ActionCall.Raise(true, 0, -1, Self.X, Self.Y, x, y, action, parameters, true, Weapons.Select(weapon => (object?)weapon.Thing).ToList(), Npcs.Values.Select(thing => ((object)thing, false, 0, 0)).ToList(), (thing, left, top) => Covers((OnlineNpc)thing, left, top), (thing, name, value, _) => ((OnlineNpc)thing).Host.Raise(name, value)); }
        finally { _calls--; }
    }

    /// <summary>Lines of items put down, waiting to be sent with code 12.</summary>
    public Queue<string> Laid { get; } = new();

    private static readonly int[] OfferOrder = { 0, 1, 2, 19, 3, 4, 5, 6, 16, 8, 12, 23, 7, 20, 21, 22, 9, 15, 17, 10, 13, 18, 14, 24 };

    /// <summary>The item held up to be dropped, or -1.</summary>
    public int Offered { get; private set; } = -1;

    private static readonly Dictionary<int, (bool Sword, int Power)> Arms = new() { [13] = (true, 2), [14] = (true, 4), [18] = (true, 3), [15] = (false, 2), [17] = (false, 3) };

    private bool Wears((bool Sword, int Power) arm) => (arm.Sword ? Self.SwordPower : Self.ShieldPower) == arm.Power && (arm.Sword ? Self.Sword : Self.Shield).StartsWith($"{(arm.Sword ? "sword" : "shield")}{arm.Power}.", StringComparison.OrdinalIgnoreCase);

    private static bool Own(string picture, int power, bool sword) => picture.Length > 0 && (power == 1 && picture.StartsWith(sword ? "sword1." : "shield1.", StringComparison.OrdinalIgnoreCase) || power > (sword ? 4 : 3) || sword && power < 0 || !picture.StartsWith($"{(sword ? "sword" : "shield")}{power}.", StringComparison.OrdinalIgnoreCase));

    private bool Spare(int item) => item == 9 ? Own(Self.Shield, Self.ShieldPower, false) : item == 10 ? Own(Self.Sword, Self.SwordPower, true) : Arms.TryGetValue(item, out (bool Sword, int Power) arm) ? Wears(arm) : item switch { 0 => Self.Rupees >= 1, 1 => Self.Rupees >= 5, 2 => Self.Rupees >= 30, 19 => Self.Rupees >= 100, 3 => Self.Bombs >= 5, 4 => Self.Arrows >= 5, 5 => Self.HalfHearts >= 3, 6 => Self.Glove == 2, 16 => Self.Glove == 3, 24 => Self.CanSpin, _ => false };

    /// <summary>Holds up the next item the player can spare: rupees, bombs, darts or a heart (original 0x536610, 0x5371E0).</summary>
    public bool Offer()
    {
        Offered = ItemCycle.NextKind(false, Spare, Offered >= 0 ? 9 : 0, Offered, OfferOrder);
        if (Offered >= 0) Detonations.Enqueue("item2.wav");
        return Offered >= 0;
    }

    /// <summary>Puts the offered item two or three tiles ahead and takes it from the player (original 0x535405).</summary>
    public void DropOffered(int direction)
    {
        int item = Offered;
        Offered = -1;
        if (item < 0 || !Spare(item)) return;
        (double aheadX, double aheadY) = (direction & 3) switch { 0 => (0.0, -3.0), 1 => (-2.0, 0.0), 2 => (0.0, 2.0), _ => (2.0, 0.0) };
        if (item is 9 or 10 || Arms.ContainsKey(item))
        {
            bool armed = Arms.TryGetValue(item, out (bool Sword, int Power) arm);
            if (!armed) arm = (item == 10, 0);
            if (!armed && arm.Sword) (Self.SwordPower, Self.Sword) = (0, "");
            else if (!armed) (Self.ShieldPower, Self.Shield) = (0, "");
            else if (arm.Sword) (Self.SwordPower, Self.Sword) = (arm.Power - 1, $"sword{arm.Power - 1}.png");
            else (Self.ShieldPower, Self.Shield) = (arm.Power - 1, $"shield{arm.Power - 1}.png");
            int property = arm.Sword ? 8 : 9;
            Rearmed.Enqueue((property, PlayerPropertyWriter.Write(property, new PlayerWireState { SwordPower = Self.SwordPower, SwordImage = Self.Sword, ShieldPower = Self.ShieldPower, ShieldImage = Self.Shield })));
            Detonations.Enqueue("item.wav");
            return;
        }
        LayItem(item, Self.X + 0.5 + aheadX, Self.Y + 1.0 + aheadY);
        Self.Rupees -= item switch { 0 => 1, 1 => 5, 2 => 30, 19 => 100, _ => 0 };
        if (item == 3) Self.Bombs -= 5;
        if (item == 4) Self.Arrows -= 5;
        if (item is 6 or 16) Self.Glove = item == 6 ? 1 : 2;
        if (item == 5) Self.HalfHearts -= 2;
        if (item == 24)
        {
            Self.CanSpin = false;
            ReportStatus((Self.Status & 1) != 0);
            Detonations.Enqueue("item.wav");
            return;
        }
        int told = item switch { 3 => 5, 4 => 4, 5 => 2, 6 or 16 => 6, _ => 3 };
        Rearmed.Enqueue((told, PlayerPropertyWriter.Write(told, new PlayerWireState { Rupees = Self.Rupees, Arrows = Self.Arrows, Bombs = Self.Bombs, Health = Self.HalfHearts / 2.0, Glove = Self.Glove })));
        Detonations.Enqueue("item.wav");
    }

    /// <summary>Puts the offered item away.</summary>
    public void Withdraw() => Offered = -1;

    /// <summary>Puts a layable item in the level and queues its place and number for the server (original 0x57F440, 0x547254).</summary>
    public void LayItem(int item, double x, double y)
    {
        if (item < 0 || item >= LaidItemPacket.Layable.Length || !LaidItemPacket.Layable[item]) return;
        Items.Add(new DroppedItem { Kind = DroppedItems.EffectOfKind[item], Timer = 0xA4, X = x, Y = y });
        Laid.Enqueue(new string(new[] { (char)((int)(x * 2) + 32), (char)((int)(y * 2) + 32), (char)(item + 32) }));
    }

    /// <summary>The pixel size of a picture, when the client has it.</summary>
    public Func<string, (int Width, int Height)?> Sizes { get; set; } = _ => null;

    /// <summary>Whether a script has turned weapons off.</summary>
    public bool Disarmed { get; private set; }

    /// <summary>The time the server last sent with code 42 (original 0x54A7BF).</summary>
    public int ServerTime { get; private set; }

    /// <summary>A flag the server set with code 28 or unset with code 31: a bare name is a flag scripts test, "name=value" a string they read, an empty value removing it (original 0x551E68, 0x551CF4).</summary>
    private void ServerFlag(string flag, bool set)
    {
        flag = flag.Trim();
        if (flag.Length == 0) return;
        if (flag.IndexOf('=') is var equals && equals >= 0)
        {
            string name = flag[..equals].Trim().ToLowerInvariant();
            if (set && equals + 1 < flag.Length) _strings[name] = flag[(equals + 1)..];
            else _strings.Remove(name);
            return;
        }
        if (set) _flags.Add(flag);
        else _flags.Remove(flag);
    }

    /// <summary>Whether the named flag is set.</summary>
    public bool HasFlag(string flag) => _flags.Contains(flag);

    /// <summary>Lays a changed rectangle from code 7 into the board, leaving out what falls outside it.</summary>
    private void Patch(int left, int top, ushort[][] rows) => Patch(Tiles, left, top, rows);

    private static void Patch(ushort[] tiles, int left, int top, ushort[][] rows)
    {
        for (int row = 0; row < rows.Length; row++)
            for (int column = 0; column < rows[row].Length; column++)
                if (left + column is >= 0 and < Board.Size && top + row is >= 0 and < Board.Size) tiles[(top + row) * Board.Size + left + column] = rows[row][column];
    }

    /// <summary>An action from code 48, past the sender's number: "clientside" tells the held weapon the value names, any other is raised at the place (original 0x54DD5C).</summary>
    private int _actor = -1;

    private void Acted(string line)
    {
        if (line.Length < 6) return;
        string[] parts = line[5..].Split(',', 3);
        if (parts[0] == "clientside")
        {
            if (parts.Length > 1) Weapons.Find(weapon => weapon.Name == parts[1])?.Thing.Host.Raise("actionclientside", parts.Length > 2 ? parts[2] : "");
            return;
        }
        RaiseAction((line[3] - 32) / 2.0, (line[4] - 32) / 2.0, parts[0], line[5..].Split(',', 2) is { Length: 2 } named ? named[1] : "");
    }

    /// <summary>Every named string the scripts have set (the debugger lists them).</summary>
    public IEnumerable<KeyValuePair<string, string>> Strings => _strings;

    /// <summary>The value of a named string.</summary>
    public string StringValue(string name) => _strings.GetValueOrDefault(name, "");

    /// <summary>The server's messages waiting to be shown in a box (code 35, original 0x54A16B).</summary>
    public Queue<string> Alerts { get; } = new();

    /// <summary>Flag changes and requests waiting to be sent to the server.</summary>
    public Queue<(int Code, string Text)> FlagReports { get; } = new();

    /// <summary>The ticks the player's sword stays hidden, -1 when shown (original +0x358).</summary>
    public int SwordHidden { get; set; } = -1;

    /// <summary>The animations scripts started on the player, waiting to be played.</summary>
    public Queue<string> Animations { get; } = new();

    private void HitBaddy(int at, int power, double x, double y)
    {
        if (at < 0 || at >= Baddies.Count) return;
        Actor baddy = Baddies.Values.ElementAt(at);
        double across = x - (baddy.X + 1), down = y - (baddy.Y + 1);
        BaddyHits hits = new();
        new ActorCombat(hits).Damage(baddy, null!, true, false, power, across, down, x, y);
        hits.SendHit(baddy.Id, power, across, down);
        foreach (string message in hits.Messages) FlagReports.Enqueue((16, message));
    }

    /// <summary>Gives the names of the keys bound to the game actions.</summary>
    public Func<int, string> KeyNames { get; set; } = _ => "";

    private void OtherShot(byte[] body, int owner)
    {
        (double dx, double dy) = ArrowLaunch.Rates(body[2] - 32 & 3, 1);
        Shots.Add(new ShotThing { X = (body[0] - 32) / 2.0, Y = (body[1] - 32) / 2.0, Kind = body[3] - 32, Mode = body[4] - 33, Dx = dx, Dy = dy, Bounce = -1, Origin = NoKilling ? 1 : 0, Owner = owner });
        Detonations.Enqueue("arrow.wav");
    }

    /// <summary>A thrown thing at the point: the object there runs "waspelt" and stops it (original 0x577A14).</summary>
    public bool Pelt(double x, double y, int kind)
    {
        OnlineNpc? struck = Here.FirstOrDefault(npc => npc.Host.Active && Covers(npc, x, y));
        if (struck is not null) struck.Host.PeltedBy = kind switch { 261 => "bush", 267 => "sign", 265 => "vase", 263 => "stone", 239 => "blackstone", _ => "" };
        struck?.Host.Raise("waspelt");
        return struck is not null;
    }

    /// <summary>A thrown thing hurting the monster at the point; the thing of picture 261 does a third as much.</summary>
    public bool PeltMonster(double x, double y, int direction, int kind) => ShootBaddy(x, y, direction, kind == 0x105 ? 2 : 6, false);

    private void OtherHit(int id, int power, double across, double down)
    {
        foreach (Actor struck in Baddies.Values.Where(baddy => baddy.Id == id)) new ActorCombat(new BaddyHits { Online = true, IsLevelLeader = true }).Damage(struck, null!, true, false, power, across, down, 0, 0);
    }

    private bool ShootBaddy(double x, double y, int direction, int amount, bool blast)
    {
        Actor? struck = Baddies.Values.FirstOrDefault(baddy => baddy.CanBeAffected && !(blast && baddy.Kind is 8 or 9) && Math.Abs(baddy.CenterX - x) <= 1 && baddy.CenterY - 2 <= y && baddy.CenterY + 1 >= y);
        if (struck is null) return false;
        double across = direction == 1 ? 1 : direction == 3 ? -1 : 0, down = direction == 0 ? 1 : direction == 2 ? -1 : 0;
        BaddyHits hits = new() { Online = !_offline, IsLevelLeader = Leading, Heard = _offline ? Detonations.Enqueue : null };
        new ActorCombat(hits).Damage(struck, null!, true, false, amount, across, down, x, y);
        hits.SendHit(struck.Id, amount, across, down);
        foreach (string message in hits.Messages) FlagReports.Enqueue((16, message));
        return true;
    }

    private void PutBomb(int kind, double x, double y, bool weapon = false) => BombDrop.Make(x, y, kind, 60, true, InWater, (_, _) => Splashes++, (_, _, _) => BombSounds++, Bombs.Add, true,
        (sentKind, count) => BombsToSend.Enqueue($"{(char)(32 + (int)Math.Round(x * 2 + 0.0001))}{(char)(32 + (int)Math.Round(y * 2 + 0.0001))}{(char)(32 + sentKind + (weapon ? 8 : 0))}{(char)(32 + count)}"));

    private OnlineNpc? _arming;

    private void Compile(OnlineNpc npc, bool created = false, bool bindOnly = false)
    {
        if (npc == _arming && !bindOnly) (npc.X, npc.Y, npc.Column, npc.Row) = (Self.X + 1.5 - Extent(npc).Width / 2 / 16.0, Self.Y + 2.0 - Extent(npc).Height / 2 / 16.0, Corner.Column, Corner.Row);
        npc.Host.PutBomb = (kind, x, y) => PutBomb(kind, x, y, Weapons.Exists(weapon => weapon.Thing == npc));
        npc.Host.TileAt = at => HasBoard ? Tiles[at] : 0;
        npc.Host.PutTile = (at, tile) => { if (HasBoard) Tiles[at] = (ushort)tile; };
        npc.Host.Attribute = at => Self.Attributes[at] ?? "";
        npc.Host.Keep = (at, value) => Self.Attributes[at] = value;
        npc.Host.LevelFile = () => LevelName;
        npc.Host.WeaponName = at => (at < 0 ? SelectedWeapon : at) is var chosen && chosen >= 0 && chosen < Weapons.Count ? Weapons[chosen].Name : "";
        npc.Host.KeyName = action => KeyNames(action);
        npc.Host.Repicture = (shield, picture) => npc.Host.Arm(shield, picture, shield ? Self.ShieldPower : Self.SwordPower);
        npc.Host.Worn = code => code == '6' ? CarriedThing is { } hauled ? WireValues.FileName(hauled.Host.Picture.Length > 0 ? hauled.Host.Picture : hauled.Image) : "" : code == 'f' ? WireValues.FileName(npc.Host.Picture.Length > 0 ? npc.Host.Picture : npc.Image) : code is >= 'A' and <= 'E' ? (Self.Colors ?? PlayerPalette.Plain)[code - 'A'] is var shade && shade >= 0 && shade < CharacterExport.ColorNames.Length ? CharacterExport.ColorNames[shade] : "" : code == 'm' ? Self.Gani : code == '1' ? Self.Sword : code == '2' ? Self.Shield : code == '3' ? Self.Head : Self.Body;
        npc.Host.HitComputer = HitBaddy;
        npc.Host.PictureSize = name => Sizes(name);
        npc.Host.BodySize = () => npc.Host.Shape.Width > 0 && npc.Host.Shape.Height > 0 ? (npc.Host.Shape.Width, npc.Host.Shape.Height) : Extent(npc);
        npc.Host.Arrows = () => Shots;
        npc.Host.TakeItem = index => Take(index, npc.Host);
        npc.Host.GroundHeights = GroundHeights;
        npc.Host.ThrowCarry = () =>
        {
            if (SpecialWorld || !npc.Host.Npc.IsCharacter || npc.Host.Figure is not { Carried: >= 0 } figure) return;
            if (NumberedAnimations.Sprite(figure.Gani.Split(',')[0].Trim(), figure.Step) is >= 24 and <= 32) { Thrown.Enqueue((figure, 1, Array.FindIndex(BombLooks, look => look.First == figure.Carried || look.Second == figure.Carried) + 1)); figure.Gani = "idle"; }
        };
        npc.Host.PlayerStep = () => PlayerFrame;
        npc.Host.Follows = () => Followers.Contains(npc);
        npc.Host.Unfollow = () => Followers.Remove(npc);
        npc.Host.ServerDecides = () => !_offline && ServerMode;
        npc.Host.TimeoutState = () => (!_offline, ServerMode, Leading, Npcs.Values.Contains(npc), Others.Values.Any(other => other.Level == LevelName));
        npc.Host.AwaitingLevel = () => _warping is not null || _mapArrival is not null;
        npc.Host.ClearWeaponImages = () => { if (DefaultMovement) foreach (OnlineWeapon weapon in Weapons) weapon.Thing.Host.ClearImages(); };
        npc.Host.Follow = () => { if (_offline && !Followers.Contains(npc)) { ScriptCommands.DontBlock(npc.Host.Npc); Followers.Add(npc); } };
        npc.Host.SetZ = (x, y, width, height, first, second, third, fourth) => RaiseTerrain((int)Math.Round(x - Corner.Column * Board.Size), (int)Math.Round(y - Corner.Row * Board.Size), (int)Math.Round(width), (int)Math.Round(height), first, second, third, fourth);
        npc.Host.ShootBall = () =>
        {
            (double x, double y) = (npc.X, npc.Y);
            (int width, int height) = Extent(npc);
            if (width > 0 || height > 0 || npc.Host.Figure is not null)
                (x, y) = (x + width / 16.0 / 2, y + (npc.Host.Figure is not null ? 4.0 : height / 16.0) / 2);
            (double dx, double dy) = (Self.X + 1.5 - x, Self.Y + 2.0 - y);
            double length = Math.Sqrt(dx * dx + dy * dy);
            (dx, dy) = length == 0 ? (0, 1) : (dx / length, dy / length);
            (x, y) = (x - 0.5, y - 0.5);
            Shots.Add(new ShotThing { Kind = 0x83, Team = -1, X = 2 * dx + x, Y = 2 * dy + y, Dx = dx, Dy = dy, Bounce = -1 });
        };
        npc.Host.ShootAt = (x, y, z, angle, zangle, power, gani, parameters) => Launch(x - Corner.Column * Board.Size, y - Corner.Row * Board.Size, z, angle, zangle, power, gani, parameters, Weapons.Exists(weapon => weapon.Thing == npc));
        npc.Host.Height = (x, y) => Height(x, y);
        npc.Host.PausedNow = () => PauseShown && (Features & 2) != 0;
        npc.Host.ShowTimer = () => TimerShown = true;
        npc.Host.LogEnabled = () => (Features & 0x8000) != 0;
        npc.Host.ActingPlayer = () => _actor < 0 || _actor == Self.Id ? 0 : Others.Values.Where(other => !other.Unlisted && (other.Level.Length == 0 || other.Level == LevelName)).ToList().FindIndex(other => other.Id == _actor) is >= 0 and var found ? found + 1 : -2;
        npc.Host.Stamp = (stamp, x, y) =>
        {
            if (!_offline) return;
            for (int column = 0; column < stamp.Width; column++)
                for (int row = 0; row < stamp.Height; row++)
                    if (column + x is >= 0 and < Board.Size && row + y is >= 0 and < Board.Size) Tiles[column + x + (row + y) * Board.Size] = (ushort)stamp.Tiles[row * stamp.Width + column];
        };
        npc.Host.Reeling = () => HurtTicks >= 30;
        npc.Host.Gravity = _gravity;
        npc.Host.FlameAt = number =>
        {
            if (number < 0 || number >= Flames.Count) return null;
            (double x, double y, _, int left, _, _, _, _) = Flames[number];
            return (x, y, left / 20.0);
        };
        npc.Host.FlameWay = number => number >= 0 && number < Flames.Count && Flames[number].Piece is >= 0 and < 9 and var piece ? PieceWays[piece] : 0;
        npc.Host.FlamePower = number => number >= 0 && number < Flames.Count ? Flames[number].Power : 0;
        npc.Host.LyingAt = (bombs, number) => number < 0 || number >= (bombs ? Bombs.Count : Items.Count) ? null
            : bombs ? (Bombs[number].X, Bombs[number].Y, Bombs[number].Power, Bombs[number].Timer / 20.0) : (Items[number].X, Items[number].Y, Math.Max(0, Array.IndexOf(DroppedItems.EffectOfKind, Items[number].Kind)), Items[number].Timer / 20.0);
        npc.Host.SignAt = number => number >= 0 && number < Signs.Count ? (Signs[number].X, Signs[number].Y) : default;
        npc.Host.OnAMap = () => OnBigMap || OnTerrainMap;
        npc.Host.LevelOnMap = () => OnMap(LevelName) >= 0;
        npc.Host.SpecialWorld = () => SpecialWorld;
        npc.Host.CommandMask = () => Ghost ? 8 : 0;
        npc.Host.MapPlace = level => OnMap(level) is >= 0 and var found ? (found % MapWidth, found / MapWidth) : (-1, -1);
        npc.Host.Reads = () => Reading;
        npc.Host.VirtualKey = VirtualDown.Contains;
        npc.Host.CameraCorner = () => Camera;
        npc.Host.Address = address => OfferedAddress = address;
        npc.Host.ScreenEffect = effect => Effect = effect;
        npc.Host.PointerPicture = name => CursorFile = name;
        npc.Host.SpyFire = (length, speed) =>
        {
            Beam(Self, length);
            if (!_offline) FlagReports.Enqueue((13, ((char)(32 + (speed + length * 8 & 0xFF))).ToString()));
        };
        npc.Host.Reflect = ReflectArrow;
        npc.Host.Spins = () => Self.CanSpin;
        npc.Host.FreezeTicks = () => Frozen;
        npc.Host.Peaceful = () => NoKilling;
        npc.Host.Sparring = () => Sparring;
        (npc.Host.WaterLevel, npc.Host.Flood) = (() => WaterHeight, value => WaterHeight = value);
        npc.Host.WaterAt = (x, y) => InWater(x - Corner.Column * Board.Size, y - Corner.Row * Board.Size);
        npc.Host.ComputerUnder = (x, y) => Baddies.Values.ToList().FindIndex(baddy => baddy.CanBeAffected && Math.Abs(x - baddy.CenterX) <= 1 && Math.Abs(y - baddy.CenterY) <= 1);
        npc.Host.SignUnder = (x, y) => PointSearch.Wide(Signs, sign => ((int)sign.X, (int)sign.Y), x - Corner.Column * Board.Size, y - Corner.Row * Board.Size);
        npc.Host.Riding = () => _ride is not null;
        npc.Host.RideNumber = () => _ride?.Carrier.Id ?? 0;
        npc.Host.Explosions = () => Flames.Count;
        npc.Host.PutLeaps = (kind, x, y) => AddLeaps(kind, x - Corner.Column * Board.Size, y - Corner.Row * Board.Size);
        npc.Host.Attach = id =>
        {
            bool was = _ride is not null;
            _ride = Npcs.TryGetValue(id, out OnlineNpc? carrier) ? (carrier, carrier.X, carrier.Y) : null;
            if (!_offline && (was || _ride is not null)) ReportAttach(_ride is null ? null : id);
        };
        npc.Host.TellBoard = (x, y, width, height) => ReportBoard(x - Corner.Column * Board.Size, y - Corner.Row * Board.Size, width, height);
        npc.Host.Lettering = file => LettersFile = file;
        npc.Host.IsMale = () => Self.Male;
        npc.Host.Gender = male => Self.Male = male;
        npc.Host.ExplosionUnder = (x, y) =>
        {
            (x, y) = (x - Corner.Column * Board.Size, y - Corner.Row * Board.Size);
            return Flames.FindIndex(flame => x >= flame.X && x <= flame.X + 2 && y >= flame.Y && y <= flame.Y + 2);
        };
        npc.Host.RemoveExplosion = at => { if (at >= 0 && at < Flames.Count) Flames.RemoveAt(at); };
        npc.Host.Shoot = (direction, mode) =>
        {
            bool upright = direction is 0 or 2;
            double x = npc.X - (upright ? 0.3125 : 0.9375), y = npc.Y - (upright ? 0.9375 : 0.3125);
            bool held = npc.Host.Figure is not null || Weapons.Exists(weapon => weapon.Thing == npc);
            double width = held ? 3 : Extent(npc).Width / 16.0, height = held ? 3 : Extent(npc).Height / 16.0;
            x += direction == 1 ? 0 : direction == 3 ? width : width / 2;
            y += direction == 0 ? 0 : direction == 2 ? height : height / 2;
            (double dx, double dy) = ArrowLaunch.Rates(direction, 1);
            Shots.Add(new ShotThing { Kind = 0x6B + direction, X = x, Y = y, Dx = dx, Dy = dy, Mode = mode, Bounce = -1, Origin = Weapons.Exists(weapon => weapon.Thing == npc) ? 1 : 0 });
            if (!_offline && (Weapons.Exists(weapon => weapon.Thing == npc) || !ServerMode))
                FlagReports.Enqueue((9, new string(new[] { (char)(32 + (int)Math.Round(x * 2)), (char)(32 + (int)Math.Round(y * 2)), (char)(32 + direction + (Weapons.Exists(weapon => weapon.Thing == npc) ? 8 : 0)), (char)(32 + 0x6B + direction), (char)(33 + mode) })));
        };
        npc.Host.Loudness = (left, right) => MusicVolume = (Math.Clamp(left, 0, 1), Math.Clamp(right, 0, 1));
        List<OnlinePlayer> Present() => Others.Values.Where(other => !other.Unlisted && (other.Level.Length == 0 || other.Level == LevelName)).ToList();
        npc.Host.PlayerCount = () => 1 + Present().Count + Npcs.Values.Count(thing => thing.Host.Figure is not null);
        npc.Host.PlayerOf = at => at is -1 or 0 ? Self : at > 0 && Present() is var listed && at <= listed.Count ? listed[at - 1] : null;
        npc.Host.PlayerAt = at =>
        {
            (double X, double Y)? place = at is -1 or 0 ? (Self.X, Self.Y) : at > 0 && Present() is var others && at <= others.Count ? (others[at - 1].X, others[at - 1].Y) : null;
            return place is { } found ? (found.X + Corner.Column * Board.Size, found.Y + Corner.Row * Board.Size) : null;
        };
        npc.Host.PlayerUnder = (x, y) =>
        {
            (x, y) = (x - Corner.Column * Board.Size, y - Corner.Row * Board.Size);
            if (PlayerBody.Covers(Self.X, Self.Y, false, x, y)) return 0;
            return Present().FindIndex(other => PlayerBody.Covers(other.X, other.Y, false, x, y)) is >= 0 and var found ? found + 1 : -2;
        };
        npc.Host.LyingUnder = (bombs, x, y) =>
        {
            (x, y) = (x - Corner.Column * Board.Size, y - Corner.Row * Board.Size);
            return bombs ? Bombs.FindIndex(bomb => bomb.X + 0.25 <= x && bomb.X + 1.75 >= x && y >= bomb.Y && bomb.Y + 2 >= y) : Items.FindIndex(item => x >= item.X && x <= item.X + 2 && y >= item.Y && y <= item.Y + 2);
        };
        npc.Host.Online = () => !_offline;
        npc.Host.Leads = () => _offline || Leading;
        npc.Host.Knock = () => Knock;
        npc.Host.Hurting = () => _hurt > 0;
        npc.Host.KnockPower = () => HurtPower;
        npc.Host.Sword = () => Math.Min(SelectedSword, Weapons.Count - 1);
        npc.Host.Pick = AssignWeapon;
        npc.Host.Stabled = (picture, x, y) =>
        {
            HorseBushes[(x, y)] = InWater(x + 1.5, y + 2.0) ? 5 : 0;
            Horses.Add((x, y, 3, picture));
        };
        npc.Host.HorseLoad = at => at >= 0 && at < Horses.Count && _horseLoads.TryGetValue((Horses[at].X, Horses[at].Y), out (int Bombs, int Power) load) ? load : default;
        npc.Host.HorseFed = at => at >= 0 && at < Horses.Count && HorseBushes.TryGetValue((Horses[at].X, Horses[at].Y), out int held) ? held : 0;
        npc.Host.HorseSwims = at => at >= 0 && at < Horses.Count && InWater(Horses[at].X + 1.5, Horses[at].Y + 2.0);
        npc.Host.Stable = () => Horses;
        npc.Host.HorseUnder = HorseAt;
        npc.Host.OnHorse = () => Mounted is not null;
        npc.Host.RiddenHorse = () => Mounted ?? "";
        npc.Host.HorseTaken = TakeMount;
        npc.Host.HorseGiven = at =>
        {
            if (at < 0 || at >= Horses.Count) return null;
            (double x, double y, _, string coat) = Horses[at];
            Horses.RemoveAt(at);
            HorseBushes.Remove((x, y));
            _horseLoads.Remove((x, y));
            return coat;
        };
        npc.Host.Unstabled = at => { if (at >= 0 && at < Horses.Count) Horses.RemoveAt(at); };
        npc.Host.MapNamed = SetMap;
        npc.Host.TileType = (x, y) =>
        {
            (x, y) = (Math.Floor(x) - Corner.Column * Board.Size, Math.Floor(y) - Corner.Row * Board.Size);
            return x >= 0 && y >= 0 && x < Board.Size && y < Board.Size ? TileKinds.TypeOf(Tiles[(int)y * Board.Size + (int)x]) : -1;
        };
        npc.Host.LevelOrigin = () => (Corner.Column * Board.Size, Corner.Row * Board.Size);
        npc.Host.ComputerAt = at => at >= 0 && at < Baddies.Count ? Baddies.Values.ElementAt(at) : null;
        npc.Host.ThingSize = at => at < 0 ? Extent(npc) : Numbered(at) is { } measured ? Extent(measured) : null;
        OnlineNpc? Numbered(int number) => ObjectRefs.FromRelative(npc, number, Npcs.Values.ToList());
        npc.Host.HostAt = at => Numbered(at)?.Host;
        npc.Host.ThingAt = at => Numbered(at) is { } thing ? (thing.X + (thing.Column ?? Corner.Column) * Board.Size, thing.Y + (thing.Row ?? Corner.Row) * Board.Size) : null;
        npc.Host.CornerOffset = () => ((npc.Column ?? Corner.Column) * Board.Size, (npc.Row ?? Corner.Row) * Board.Size);
        npc.Host.PictureOf = at => Numbered(at) is { } shown ? WireValues.FileName(shown.Host.Picture.Length > 0 ? shown.Host.Picture : shown.Image) : "";
        npc.Host.ThingUnder = (x, y) => ObjectRefs.RelativeNumber(npc, Npcs.Values.FirstOrDefault(thing => Covers(thing, x - Corner.Column * Board.Size, y - Corner.Row * Board.Size)), Npcs.Values.ToList());
        npc.Host.Recolour = (part, colour) =>
        {
            int[] colors = (int[])(Self.Colors ?? PlayerPalette.Plain).Clone();
            colors[part] = colour;
            Self.Colors = colors;
            if (!_offline) Rearmed.Enqueue((13, string.Concat(colors.Select(shade => (char)(shade + 32)))));
        };
        npc.Host.HitOther = (number, halves, x, y) =>
        {
            if (!_offline && npc.Host.PlayerOf(number) is { } who) DirectedNotice.Run(new DirectedNoticeSteps { HasTarget = true, HasLevel = true, SameLayer = true, TargetX = who.X, TargetY = who.Y, TargetId = who.Id, Kind = halves, SendRelayed = (code, told) => FlagReports.Enqueue((code, told)) }, x, y);
        };
        npc.Host.HitAround = (strength, x, y) =>
        {
            if (!Weapons.Exists(weapon => weapon.Thing == npc) && Math.Abs(Self.X + 1.5 - x) < 2 && Math.Abs(Self.Y + 2.0 - y) < 2) Hurt(strength, Self.X + 1.5 - x, Self.Y + 2.0 - y);
            for (int at = Baddies.Count - 1; at >= 0; at--)
                if (Baddies.Values.ElementAt(at) is var baddy && Math.Abs(baddy.X - x) < 2 && Math.Abs(baddy.Y - y) < 2) HitBaddy(at, (int)Math.Floor(strength * 2), x, y);
            foreach (OnlineNpc struck in Here.Where(other => other.Host.Active && Covers(other, x, y)).ToList())
                if (Sent(struck.Host, x, y)) struck.Host.Raise("washitnpc");
            if (_offline) return;
            char Half(double value) => (char)(byte)((int)Math.Floor(value * 2) + 32);
            int source = Weapons.Exists(weapon => weapon.Thing == npc) ? 0 : npc.Id;
            FlagReports.Enqueue((0x24, new string(new[] { Half(strength), Half(x), Half(y) }) + (source > 0 ? ObjectIds.Write(source) : "")));
        };
        npc.Host.Focused = () => Focus;
        npc.Host.ComputersDead = () => HasBoard && Baddies.Count == 0;
        npc.Host.PlayerAnimation = name => { if (name.Length > 0) Animations.Enqueue(name); };
        npc.Host.HideSword = ticks => SwordHidden = ticks;
        npc.Host.ToInventory = name => Arm(name, npc);
        npc.Host.ToWeapons = name =>
        {
            if (_offline) { Arm(name, npc); return; }
            if (npc.Id > 0 && !Weapons.Any(weapon => weapon.Name == name)) FlagReports.Enqueue((0x21, new string(new[] { '!', (char)((npc.Id >> 14) + 32), (char)(((npc.Id >> 7) & 0x7F) + 32), (char)((npc.Id & 0x7F) + 32) })));
        };
        npc.Host.FlagChanged = (code, text) => FlagReports.Enqueue((code, text));
        npc.Host.ThingNumber = () => npc.Id;
        npc.Host.RemoveComputers = () => Baddies.Clear();
        npc.Host.PutComputer = (kind, x, y, image, power) =>
        {
            if (kind is < 0 or > 9) return;
            if (!_offline)
            {
                int[] strengths = { 2, 3, 4, 3, 2, 1, 1, 6, 12, 8 };
                FlagReports.Enqueue((0x11, new string(new[] { (char)(32 + (int)Math.Round(x * 2)), (char)(32 + (int)Math.Round(y * 2)), (char)(32 + kind), (char)(32 + (power ?? strengths[kind])) }) + image));
                return;
            }
            if (_hero is null) return;
            int id = Baddies.Count == 0 ? 1 : Baddies.Keys.Max() + 1;
            Actor made = Baddies[id] = Actor.Create(x, y, kind, id, "", "", "", image, 0, _hero, Self.Direction, _chance);
            if (power is { } given) made.Power = given;
            if (kind is < 4 or >= 7) (made.State, made.Step, made.Frame) = (2, 12, 0);
        };
        npc.Host.Clock = () => _offline ? (int)Math.Floor((DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 0x3A799DEE) / 5.0) : ServerTime;
        npc.Host.Arming = on => Disarmed = !on;
        npc.Host.LayBeside = item =>
        {
            (int Width, int Height)? pixels = npc.ClipWidth > 0 && npc.ClipHeight > 0 ? (npc.ClipWidth, npc.ClipHeight) : Sizes(npc.Host.Picture.Length > 0 ? npc.Host.Picture : npc.Image);
            (double x, double y) = ScriptItems.LaySpot(npc.X, npc.Y, pixels is { } known ? (known.Width / 16.0, known.Height / 16.0) : null, Self.X, Self.Y);
            LayItem(item, x, y);
        };
        npc.Host.LayItem = LayItem;
        npc.Host.HitSelf = (hearts, x, y) => Hurt(hearts, Self.X + 1.5 - x, Self.Y + 2.0 - y);
        npc.Host.Held = () => Holding;
        npc.Host.Screen = () => View;
        npc.Host.Lying = () => (Items.Count, Bombs.Count, SelectedWeapon);
        npc.Host.Computers = () => Baddies.Count;
        npc.Host.RemoveItem = RemoveItem;
        npc.Host.TakeNear = wanted =>
        {
            (double width, double height) = (Extent(npc).Width / 16.0, Extent(npc).Height / 16.0);
            double x = npc.X + width / 2, y = npc.Y + height / 2, reach = 10 + Math.Sqrt(width * width + height * height) / 2;
            if (HasBoard && wanted >= 0 && wanted < DroppedItems.EffectOfKind.Length && Items.FindIndex(item => item.Kind == DroppedItems.EffectOfKind[wanted] && Math.Sqrt((item.X - x) * (item.X - x) + (item.Y - y) * (item.Y - y)) <= reach) is >= 0 and var found)
            {
                if (SpecialWorld) RemoveItem(found);
                else Take(found, npc.Host);
            }
        };
        npc.Host.TileRemoval = prefix => TileDefinitions.RemoveAll(entry => prefix.Length == 0 || entry.Pattern.StartsWith(prefix, StringComparison.Ordinal));
        npc.Host.TileOverlay = added => TilesetRegistry.Add(TileDefinitions, added);
        npc.Host.Trigger = (x, y, action, parameters) =>
        {
            RaiseAction(x, y, action, parameters);
            Triggers.Enqueue(TriggerLine(npc.Id, x, y, action, parameters));
        };
        npc.Host.ServerWarp = server =>
        {
            if (server != _warpedTo) ServerWarps.Enqueue(_warpedTo = server);
        };
        npc.Host.Look = place => Focus = place;
        npc.Host.Peace = () => NoKilling = true;
        npc.Host.Mouse = () => Pointer;
        npc.Host.PlaceMouse = (x, y) => MouseMoved?.Invoke(x, y);
        npc.Host.WheelDelta = () => _wheel;
        npc.Host.IsWeapon = () => Weapons.Exists(weapon => weapon.Thing == npc);
        npc.Host.Swimming = () => Swimming;
        npc.Host.Counts = () => (Npcs.Count, Signs.Count, Weapons.Count);
        npc.Host.ShowStats = parts => HudParts = parts;
        npc.Host.Selecting = allowed => CanSelectWeapons = allowed;
        npc.Host.EnableFeatures = features => Features = features;
        npc.Host.CallThing = (weapon, number, name) =>
        {
            OnlineNpc? called = weapon ? number >= 0 && number < Weapons.Count ? Weapons[number].Thing : null : Numbered(number);
            if (called is not null && _calls < 16)
            {
                _calls++;
                try { called.Host.Raise(name); }
                finally { _calls--; }
            }
        };
        npc.Host.ShowSign = number => { if (number >= 0 && number < Signs.Count) Said = Signs[number].Text; };
        npc.Host.Strings = _strings;
        npc.Host.TakeCarry = () => CarryTaken = true;
        npc.Host.Dress = (property, picture) =>
        {
            if (picture.Length > 100 || picture.Length == 0 && property < 37) return;
            if (property >= 37) Self.Attributes[property <= 41 ? property - 37 : property <= 49 ? property - 41 : property - 45] = picture;
            else if (property == 11) Self.Head = picture;
            else Self.Body = picture;
            Rearmed.Enqueue((property, (char)(Base + (property == 11 ? 100 : 0) + picture.Length) + picture));
        };
        npc.Host.Speak = line =>
        {
            (Self.Chat, Self.ChatTicks) = (line, line.Length > 0 ? 61 : 0);
            Spoke.Enqueue(line);
        };
        npc.Host.Solid = (x, y) => Blocked(x, y);
        npc.Host.KeyDown = key => !npc.Host.PausedNow() && KeysDown[key];
        npc.Host.MapChosen = SetMiniMap;
        npc.Host.PaletteChosen = name => BackPalette = name;
        npc.Host.MapOpened = () => MapOpen;
        npc.Host.Downloaded = () => _largeName.Length > 0 ? (int)_large.Length : 0;
        npc.Host.HasWeapon = name => Weapons.Exists(weapon => weapon.Name == name);
        npc.Host.Harm = hearts => Hurt(hearts, Self.X + 1.5 - (npc.X + npc.ClipWidth / 32.0), Self.Y + 2.0 - (npc.Y + npc.ClipHeight / 32.0));
        npc.Host.Blast = (kind, reach, x, y) =>
        {
            Detonations.Enqueue(kind == 3 ? "thunder.wav" : "bomb.wav");
            Explode(reach, x, y, Math.Clamp(kind, 1, 3));
            if (!_offline && (ServerMode || Others.Values.Any(other => other.Level == LevelName))) FlagReports.Enqueue((0x1B, new string(new[] { (char)(32 + reach), (char)(32 + (int)Math.Round(x * 2)), (char)(32 + (int)Math.Round(y * 2)), (char)(32 + kind + (npc.Host.IsWeapon() ? 8 : 0)) })));
        };
        npc.Host.Turn = direction => Turned = direction;
        npc.Host.Movement = on => DefaultMovement = on;
        npc.Host.Stats = Self;
        npc.Host.GaniFrames = name => AnimationFrames?.Invoke(name);
        npc.Host.Changed = id =>
        {
            if (id == 2) Wounded = true;
            else Rearmed.Enqueue((id, PlayerPropertyWriter.Write(id, new PlayerWireState { Rupees = Self.Rupees, Arrows = Self.Arrows, Bombs = Self.Bombs })));
        };
        npc.Host.Arm = (shield, picture, power) =>
        {
            if (shield) (Self.Shield, Self.ShieldPower) = (picture, power);
            else (Self.Sword, Self.SwordPower) = (picture, power);
            int id = shield ? 9 : 8;
            Rearmed.Enqueue((id, PlayerPropertyWriter.Write(id, new PlayerWireState { SwordPower = Self.SwordPower, SwordImage = Self.Sword, ShieldPower = Self.ShieldPower, ShieldImage = Self.Shield })));
        };
        npc.Host.Warp = (level, x, y) => Warps.Enqueue((level, x, y));
        npc.Host.Flags = _flags;
        (npc.Host.X, npc.Host.Y) = ((() => npc.X, value => npc.X = value), (() => npc.Y, value => npc.Y = value));
        npc.Host.Player = () => (Self.X, Self.Y);
        npc.Host.Frames = () => Frames;
        npc.Host.Unpause = () => PauseShown = false;
        npc.Host.Dying = () => { foreach (OnlineNpc thing in Npcs.Values.Concat(Weapons.Select(weapon => weapon.Thing)).ToList()) thing.Host.Raise("playerdies"); };
        npc.Host.PlacePlayer = (x, y) =>
        {
            (Self.X, Self.Y) = (double.IsNaN(x) ? Self.X : x - Corner.Column * Board.Size, double.IsNaN(y) ? Self.Y : y - Corner.Row * Board.Size);
            QuietlyPlaced |= !Weapons.Exists(weapon => weapon.Thing == npc);
        };
        npc.Host.HidePlayer = ticks => Unseen = ticks;
        npc.Host.PlaySound = Detonations.Enqueue;
        npc.Host.PlaySoundAt = (sound, x, y) => Heard.Enqueue((sound, x, y));
        npc.Host.Sustain = (start, name) => Loops.Enqueue((start, name));
        npc.Host.Pausing = allowed => _pauseDisabled = !allowed;
        npc.Host.MapAllowing = allowed => Features = allowed ? Features | 1 : Features & ~1;
        npc.Host.PutNpc = (image, file, x, y) =>
        {
            if (_offline) { _put.Add((image, ReadScript(file) ?? "", x - Corner.Column * Board.Size, y - Corner.Row * Board.Size)); return; }
            (image, file) = (WireValues.FileName(image), WireValues.FileName(file));
            FlagReports.Enqueue((0x15, (char)(image.Length + 32) + image + (char)(file.Length + 32) + file + (char)((int)Math.Round(x * 2) + 32) + (char)((int)Math.Round(y * 2) + 32)));
        };
        npc.Host.Replacing = (standard, name) => Replaced[standard] = name.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;
        npc.Host.Freeze = ticks => Frozen = ticks;
        npc.Host.Say = words => Said = words;
        npc.Host.RemoveBomb = at => { if (at >= 0 && at < Bombs.Count) Bombs.RemoveAt(at); };
        npc.Host.ExplodeBomb = at => { if (at >= 0 && at < Bombs.Count) SetOff(Bombs[at]); };
        if (bindOnly) return;
        if (npc == _arming) npc.Host.Facing = Self.Direction is >= 0 and <= 3 ? Self.Direction : 2;
        if (npc == _arming && npc.Host.KeptHeight is not null) npc.Host.KeptHeight = GuardedCalls.StandingHeight(null, Self.KeptHeight is not null, false, Self.KeptHeight ?? 0, () => Height(Self.X + Corner.Column * Board.Size, Self.Y + Corner.Row * Board.Size));
        try
        {
            if (!npc.Host.Compile(npc.Script)) return;
            if ((npc.Host.UsedEvents & 1 << 15) != 0) npc.Host.PeltedBy = "";
            if (created) npc.Host.Raise("created");
            npc.Host.Raise("playerenters");
            if (!_offline && Zone(npc)) (Self.RatingTicks, Respawn) = (60, (LevelName, Self.X, Self.Y, Self.Direction));
        }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or InvalidOperationException or FormatException) { }
    }

    /// <summary>The sword swing on the spots ahead of the player: the first thing covering a spot, or else the second, gets the event "washit" (original 0x53DA9C and 0x57D38C; the cover test is the thing's rectangle only).</summary>
    private static bool Sent(NpcScriptHost struck, double fromX, double fromY)
    {
        (double dx, double dy) = (struck.X.Get() + 1.5 - fromX, struck.Y.Get() + 2 - fromY);
        double length = Math.Sqrt(dx * dx + dy * dy);
        struck.HurtWay = length > 0 ? (dx / length, dy / length) : (0, 1);
        return true;
    }

    public bool Swing(int direction, double x, double y)
    {
        double px = x + 1.5, py = y + 2.0;
        return FacingProbe.Strike(direction, px, py, (sx, sy) => Here.FirstOrDefault(npc => npc.Host.Active && Covers(npc, sx, sy)) is { } hit && Sent(hit.Host, px, py) && hit.Host.Raise("washit"), () => { });
    }

    /// <summary>Whether a shown, blocking thing has a solid pixel at the point (the image case of original 0x55B904).</summary>
    public bool NpcBlocks(double x, double y, Func<string, (int Width, int Height)?> size, Func<string, int, int, bool> opaque) => Here.Any(npc => !npc.Host.Npc.NotBlocking && Solid(npc, x, y, size, opaque));

    /// <summary>The two spots ahead of a walking player, from the player's corner, facing up, left, down and right.</summary>
    public static readonly (double X, double Y)[][] TouchSpots =
    {
        new[] { (1.05, 0.5), (1.95, 0.5) }, new[] { (0.0, 2.45), (0.0, 1.55) }, new[] { (1.95, 3.5), (1.05, 3.5) }, new[] { (3.0, 1.55), (3.0, 2.45) },
    };

    /// <summary>Runs "playertouchsme" in each thing at the two spots ahead of the walking player and "playertouchsother" in the rest (original 0x53389C and 0x5337BC).</summary>
    public void Touch(int direction, Func<string, (int Width, int Height)?> size, Func<string, int, int, bool> opaque)
    {
        if (Ghost) return;
        foreach (OnlineNpc touched in Here.Where(npc => TouchSpots[direction & 3].Any(spot => Solid(npc, Self.X + spot.X, Self.Y + spot.Y, size, opaque))).ToList())
        {
            touched.Host.Raise("playertouchsme");
            foreach (OnlineNpc other in Weapons.Select(weapon => weapon.Thing).Concat(Npcs.Values.Where(npc => npc != touched)).ToList()) other.Host.Raise("playertouchsother");
        }
    }

    private static bool Solid(OnlineNpc npc, double x, double y, Func<string, (int Width, int Height)?> size, Func<string, int, int, bool> opaque)
    {
        if (npc.Host.Hidden || npc.Host.Npc.Destroyed) return false;
        if (Shaped(npc, x, y, 20) is { } inside) return inside;
        if (x < npc.X || y < npc.Y) return false;
        string picture = npc.Host.Picture.Length > 0 ? npc.Host.Picture : npc.Image;
        (int left, int top, int width, int height) = npc.Host.Picture.Length > 0 ? npc.Host.Npc.Part : (npc.ClipX, npc.ClipY, npc.ClipWidth, npc.ClipHeight);
        if (size(picture) is not { } whole) return false;
        if (width <= 0 || height <= 0) (left, top, width, height) = (0, 0, whole.Width, whole.Height);
        int column = (int)((x - npc.X) * 16), row = (int)((y - npc.Y) * 16);
        return column < width && row < height && left + column < whole.Width && top + row < whole.Height && opaque(picture, left + column, top + row);
    }

    private static bool? Shaped(OnlineNpc npc, double x, double y, int least) => npc.Host.Npc.IsCharacter ? x >= npc.X + 0.5 && x < npc.X + 2.5 && y >= npc.Y + 1 && y < npc.Y + 3
        : npc.Host.Npc.ShapeType == 1 ? x >= npc.X && x < npc.X + npc.Host.Npc.ShapeWidth / 16.0 && y >= npc.Y && y < npc.Y + npc.Host.Npc.ShapeHeight / 16.0
        : npc.Host.Npc.ShapeType == 2 ? Cell(npc, (int)Math.Floor(x - npc.X), (int)Math.Floor(y - npc.Y)) >= least : null;

    private static int Cell(OnlineNpc npc, int column, int row) => column >= 0 && column < npc.Host.Shape.Width / 16 && row >= 0 && row < npc.Host.Shape.Height / 16 ? (int)Math.Floor(npc.Host.Shape.Cells[npc.Host.Shape.Width / 16 * row + column]) : 0;

    /// <summary>The text drawn over an object when no value popup shows: its timer while showtimer is on, else a non-character's message with feature 0x80 (original 0x55E302 to 0x55E3D5).</summary>
    public string OverheadOf(OnlineNpc npc) => npc.Host.Counter is { Ticks: > 0 } ? "" : npc.Host.ShowsTimer ? npc.Host.Overhead : !npc.Host.Npc.IsCharacter && (Features & 0x80) != 0 ? npc.Host.Overhead : "";

    /// <summary>An object's size in pixels: its clip when set, else its picture's.</summary>
    public (int Width, int Height) Extent(OnlineNpc npc) => npc.ClipWidth > 0 && npc.ClipHeight > 0 ? (npc.ClipWidth, npc.ClipHeight) : Sizes(npc.Host.Picture.Length > 0 ? npc.Host.Picture : npc.Image) ?? (16, 16);

    private bool Covers(OnlineNpc npc, double x, double y) => Shaped(npc, x, y, 2) ?? x >= npc.X && x < npc.X + Extent(npc).Width / 16.0 && y >= npc.Y && y < npc.Y + Extent(npc).Height / 16.0;
}

/// <summary>What the baddy update packet (id 2 of the server packet dispatcher 0x548C90) asks of the game.</summary>
public sealed class BaddyPacketSteps
{
    public bool HasLevel = true, Blocked, CurrentIsLevel;
    public int SpecialKind;
    public Func<int, int?> FindKind = _ => null;
    public Func<int, string, bool> Apply = (_, _) => false;
    public Func<int, int> KindOf = _ => 0;
    public Action<int> Remove = _ => { }, Create = _ => { }, Effect = _ => { };
    public Action<int, string> CreateAndApply = (_, _) => { };
}

/// <summary>Packet 2 of the dispatcher (0x548FF9): a baddy's properties.</summary>
public static class BaddyPacket
{
    /// <summary>With a level, not blocked (0x516D5C or 0x516CD0) and a non-empty text: the first character is the baddy's number and the rest its properties (0x5270D4); a known baddy that died (+0x5C) is removed; one whose kind was the special kind (global 0x5926A8) and no longer is, in the level the player stands in, gets the effect 0x57F7C0; an unknown baddy is created (0x524698), listed with its owner (+0xD4), given the effect when the level is the current one, and its properties applied, and freed when it died.</summary>
    public static void Run(string text, BaddyPacketSteps s)
    {
        if (!s.HasLevel || s.Blocked || text.Length == 0) return;
        int id = text[0] - 0x20;
        string rest = text.Substring(1);
        if (s.FindKind(id) is { } oldKind)
        {
            bool dead = s.Apply(id, rest);
            if (dead) { s.Remove(id); return; }
            if (oldKind == s.SpecialKind && s.KindOf(id) != s.SpecialKind && s.CurrentIsLevel) s.Effect(id);
            return;
        }
        s.Create(id);
        if (s.CurrentIsLevel) s.Effect(id);
        s.CreateAndApply(id, rest);
    }
}

/// <summary>A chest sent by packet 4 of the server packet dispatcher.</summary>
public sealed record ServerChest(bool Opened, int X, int Y, int Kind, int Link);

/// <summary>A sign sent by packet 5 of the server packet dispatcher.</summary>
public sealed record ServerSign(int X, int Y, string Text);

/// <summary>Packets 4 and 5 of the dispatcher (0x549211 and 0x5492FD).</summary>
public static class LevelPackets
{
    /// <summary>A chest: the first character above zero means opened, then its place across and down; an unopened one needs five characters (kind and link) and is dropped otherwise; null for a text shorter than three. The caller needs a level and neither blocking check.</summary>
    public static ServerChest? Chest(string text)
    {
        if (text.Length < 3) return null;
        bool opened = text[0] - 0x20 > 0;
        int x = text[1] - 0x20, y = text[2] - 0x20;
        if (opened) return new ServerChest(true, x, y, 0, 0);
        if (text.Length < 5) return null;
        return new ServerChest(false, x, y, text[3] - 0x20, text[4] - 0x20);
    }

    /// <summary>A sign: its place across and down then the text from the third character on (decoded by 0x574068, here through the given decoder); null for a text shorter than two.</summary>
    public static ServerSign? Sign(string text, Func<string, string> decode) => text.Length < 2 ? null : new ServerSign(text[0] - 0x20, text[1] - 0x20, decode(text.Length > 2 ? text.Substring(2) : ""));
}

/// <summary>What packet 8 of the server packet dispatcher (0x549424) asks of the game.</summary>
public sealed class OtherPlayerSteps
{
    public int Stage;
    public Func<int, bool> Known = _ => false;
    public Func<int, string, bool> Apply = (_, _) => false;
    public Action<int> Remove = _ => { }, Create = _ => { }, Announce = _ => { }, Left = _ => { };
    public Func<int, string, bool> CreateAndApply = (_, _) => false;
    public Func<int> PlayerCount = () => 0;
    public bool WarnedAboutCrowd;
    public Action WarnCrowd = () => { };
}

/// <summary>Packet 8 of the dispatcher: another player's properties.</summary>
public static class OtherPlayerPacket
{
    /// <summary>A text shorter than two or a stage below one ends it; the stage is raised to four; the player's number is two base-128 characters (first shifted seven) and the properties follow (0x566C6C). A known player that left (+0x118) is announced as left (0x4E9254) and freed; an unknown one is created (0x563F4C with the number, time stamp +0x17C from 0x56B7E8, listed in 0x59A47C), its properties applied, freed when it left or else announced (0x4D0494 and the message); with more than eight players listed and nothing warned yet, a message box (0x44ED0C) is shown and the warning flag 0x592AA0 set. Returns the new stage.</summary>
    public static int Run(string text, OtherPlayerSteps s)
    {
        if (text.Length < 2 || s.Stage < 1) return s.Stage;
        int stage = Math.Max(s.Stage, 4);
        int id = (text[0] - 0x20 << 7) + (text[1] - 0x20);
        string rest = text.Substring(2);
        if (s.Known(id))
        {
            if (s.Apply(id, rest)) { s.Left(id); s.Remove(id); }
            return stage;
        }
        s.Create(id);
        if (s.CreateAndApply(id, rest)) s.Remove(id);
        else s.Announce(id);
        if (s.PlayerCount() + 1 > 8 && !s.WarnedAboutCrowd) s.WarnCrowd();
        return stage;
    }
}

/// <summary>Packets 9 and 10 of the server packet dispatcher (0x549628 and 0x549654).</summary>
public static class OwnPacketFlags
{
    /// <summary>Packet 9: the stage 0x59219C is raised to at least one, the text goes to the own property parser (0x53FE74) and the form flag +0x3EC63 is cleared. Returns the new stage.</summary>
    public static int Own(int stage, string text, Action<string> parse, ref bool formFlag3Ec63)
    {
        stage = Math.Max(stage, 1);
        parse(text);
        formFlag3Ec63 = false;
        return stage;
    }

    /// <summary>Packet 10: the form flag +0x3EC61 is raised when the current player is in the level the packet concerns (0x5921AC).</summary>
    public static bool Level(bool currentPlayerInLevel, bool flag3Ec61) => currentPlayerInLevel || flag3Ec61;
}

/// <summary>Packet 13 of the server packet dispatcher (0x549710): a line for one player's history.</summary>
public static class PlayerHistoryPacket
{
    /// <summary>Two base-128 characters name the player, a length byte and that many characters are the line; null for a text shorter than three or a negative length.</summary>
    public static (int Player, string Line)? Read(string text)
    {
        if (text.Length < 3) return null;
        int length = text[2] - 0x20;
        if (length < 0) return null;
        return ((text[0] - 0x20 << 7) + (text[1] - 0x20), text.Substring(3, Math.Min(length, text.Length - 3)));
    }

    /// <summary>The line is added unless it equals the last one, then the oldest lines are dropped while there are more than fifty; the caller skips players whose flag +0x15B is set.</summary>
    public static void Keep(List<string> history, string line)
    {
        if (history.Count <= 0 || history[^1] != line) history.Add(line);
        while (history.Count > 0x32) history.RemoveAt(0);
    }
}

/// <summary>What packets 15 to 23 of the server packet dispatcher ask of the game.</summary>
public sealed class LevelEventSteps
{
    public bool InLevel = true;
    public Action<int> Glow = _ => { };
    public Action<string> FormText = _ => { }, Seventeen = _ => { }, Eighteen = _ => { }, TwentyThree = _ => { };
    public Action<int, string> FromPlayer = (_, _) => { }, FromPlayerTwenty = (_, _) => { };
    public Action<int> TwentyOne = _ => { };
    public Action<int?, string> TwentyTwo = (_, _) => { };
}

/// <summary>Packets 15 to 23 of the dispatcher (0x549A0C to 0x549C39): level events passed on to their handlers.</summary>
public static class LevelEventPackets
{
    private static int Number(string text, int at) => (text[at] - 0x20 << 7) + (text[at + 1] - 0x20);

    public static void Run(int code, string text, LevelEventSteps s)
    {
        if (code == 15) { s.Glow(0x28); return; }
        if (code == 16) { s.FormText(text); return; }
        if (!s.InLevel) return;
        switch (code)
        {
            case 17: s.Seventeen(text); break;
            case 18: s.Eighteen(text); break;
            case 19: if (text.Length >= 2) s.FromPlayer(Number(text, 0), text.Substring(2)); break;
            case 20: if (text.Length >= 3) s.FromPlayerTwenty(Number(text, 0), text.Substring(2)); break;
            case 21: if (text.Length >= 2) s.TwentyOne(Number(text, 0)); break;
            case 22: s.TwentyTwo(text.Length >= 5 ? Number(text, 3) : null, text); break;
            case 23: s.TwentyThree(text); break;
        }
    }
}

/// <summary>What packets 28 to 32 of the server packet dispatcher ask of the game.</summary>
public sealed class FlagPacketSteps
{
    public int Stage;
    public bool InLevel = true;
    public Action<string> SetFlag = _ => { }, Named = _ => { }, UnsetFlag = _ => { };
    public Action<int> PlayerGone = _ => { };
    public Action<int, string> ToPlayer = (_, _) => { };
}

/// <summary>Packets 28 to 32 of the dispatcher (0x549F6E to 0x54A111): flags, a player removed, a named entry and a text for one player.</summary>
public static class FlagPackets
{
    /// <summary>Returns the stage after the packet; only packet 28 raises it, to at least two.</summary>
    public static int Run(int code, string text, FlagPacketSteps s)
    {
        switch (code)
        {
            case 28:
                s.SetFlag(text);
                return Math.Max(s.Stage, 2);
            case 29:
                if (text.Length >= 3) s.PlayerGone((text[0] - 0x20 << 14) + (text[1] - 0x20 << 7) + (text[2] - 0x20));
                break;
            case 30: if (text.Length > 0) s.Named(text); break;
            case 31: s.UnsetFlag(text); break;
            case 32:
                if (s.InLevel && text.Length >= 2) s.ToPlayer((text[0] - 0x20 << 7) + (text[1] - 0x20), text.Substring(2));
                break;
        }
        return s.Stage;
    }
}
