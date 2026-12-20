using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System;
using Alpaxis.Forge.Engine.Crypto;
using Alpaxis.Forge.Engine.Script;

namespace Alpaxis.Forge.Engine.Adventure;

/// <summary>Keeping the ignored, buddy and muted account lists in the program folder.</summary>
public static class AccountLists
{
    /// <summary>Replaces the list's file in the folder with the accounts, one per line; an empty list leaves no file (original 0x560AFC, 0x560BDC, 0x560CBC).</summary>
    public static void Save(string folder, string fileName, IReadOnlyList<string> accounts)
    {
        string path = Path.Combine(folder, fileName);
        if (File.Exists(path)) File.Delete(path);
        if (accounts.Count > 0) File.WriteAllText(path, string.Concat(accounts.Select(account => account + "\r\n")));
    }

    /// <summary>Where the private messages exchanged with an account are kept: "messages_" and the account written with its odd characters escaped, in the "pms" folder (original 0x565458).</summary>
    public static string MessageFile(string folder, string account) => Path.Combine(folder, "pms", "messages_" + TextCodes.Escape(account) + ".txt");

    /// <summary>Appends a message to the history with an account: the "You" or "Opposite" header with the time, a blank line, the lines with "---" written as "----", a blank line and "---" (original 0x564DEC).</summary>
    public static void AppendMessage(string folder, string account, string who, IEnumerable<string> lines, DateTime when)
    {
        string path = MessageFile(folder, account);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, string.Concat(new[] { $"{who} ({when:G}):", "" }.Concat(lines.Select(line => line == "---" ? "----" : line)).Concat(new[] { "", "---" }).Select(line => line + "\r\n")), System.Text.Encoding.Latin1);
    }

    /// <summary>The history with an account as header and text pairs, the newest first and at most fifty; a text's lines are separated by line feeds (original 0x565098).</summary>
    public static List<string> ReadMessages(string folder, string account)
    {
        List<string> pairs = new();
        string path = MessageFile(folder, account);
        if (!File.Exists(path)) return pairs;
        string[] lines = File.ReadAllLines(path, System.Text.Encoding.Latin1);
        for (int start = 0, end = 0; end < lines.Length; end++)
        {
            if (lines[end] != "---") continue;
            if (end >= start + 4) pairs.InsertRange(0, new[] { lines[start], string.Join((char)10, lines.Skip(start + 2).Take(end - start - 3)) });
            start = end + 1;
        }
        if (pairs.Count > 100) pairs.RemoveRange(100, pairs.Count - 100);
        return pairs;
    }

    /// <summary>Deletes the file of the private messages exchanged with an account, when there is one (original 0x565458).</summary>
    public static void DeleteMessages(string folder, string account)
    {
        string path = MessageFile(folder, account);
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Where the profile text of an account is kept: "profile_" and the account with its odd characters escaped, in the "profiles" folder (original 0x5656D0).</summary>
    public static string ProfileFile(string folder, string account) => Path.Combine(folder, "profiles", "profile_" + TextCodes.Escape(account) + ".txt");

    /// <summary>The lines of the profile kept for an account, none when there is no file (original 0x5656D0).</summary>
    public static List<string> LoadProfile(string folder, string account)
    {
        string path = ProfileFile(folder, account);
        return File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
    }

    /// <summary>Keeps the profile lines of an account, replacing the old file; nothing is kept for fewer than ten lines or while the switch at global 0x592800 is set (original 0x565554).</summary>
    public static void SaveProfile(string folder, string account, IReadOnlyList<string> lines, bool blocked)
    {
        if (lines.Count < 10 || blocked) return;
        string path = ProfileFile(folder, account);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);
        File.WriteAllText(path, string.Concat(lines.Select(line => line + "\r\n")));
    }
}

/// <summary>The drawing size and the bar along the bottom of the game window.</summary>
public static class BarPlacement
{
    private const int Width = 640, Height = 480, BarHeight = 24;

    /// <summary>Sizes the drawing surface to the screen when full screen, else 640 by 480, and lays the bar along the bottom (original 0x50E308).</summary>
    public static void Apply(bool fullScreen, int width, int height, Action<int, int> resize, Action<int> barTop, Action<int> barWidth)
    {
        if (fullScreen) resize(width, height);
        else resize(Width, Height);
        barTop(height - BarHeight);
        barWidth(width);
    }
}

/// <summary>The recording device calls.</summary>
public interface IRecorder
{
    void Reset();
    void ClearQueue();
    bool Available { get; set; }
    bool Recording { get; }
    void OpenMixer();
    void Prepare();
    void ResetLevel();
    void SelectDevice();
    void ListInputs();
    void Start();
    void ReleaseSound();
    void FreeLibrary();
}

/// <summary>Stopping, restarting and shutting down sound capture.</summary>
public static class CaptureRestart
{
    /// <summary>Stops recording and drops what is queued (original 0x5239B0).</summary>
    public static void Stop(IRecorder recorder)
    {
        recorder.Reset();
        recorder.ClearQueue();
    }

    /// <summary>Stops, then starts recording again when possible; a device that will not start is marked unavailable (original 0x523944).</summary>
    public static void Restart(IRecorder recorder)
    {
        Stop(recorder);
        if (!recorder.Available || recorder.Recording) return;
        recorder.OpenMixer();
        recorder.Prepare();
        recorder.ResetLevel();
        recorder.SelectDevice();
        recorder.ListInputs();
        recorder.Start();
        if (!recorder.Recording) recorder.Available = false;
    }

    /// <summary>Stops capture, releases the sound pieces and frees the library (original 0x522670).</summary>
    public static void Shutdown(IRecorder recorder)
    {
        Stop(recorder);
        recorder.ReleaseSound();
        recorder.FreeLibrary();
    }
}

/// <summary>The sound capture pieces made on first use.</summary>
public interface ICaptureParts
{
    bool HasCodec { get; }
    void MakeCodec(int quality);
    bool MakeBuffer(int index, int bytes);
    void MakeStream(int rate, int bufferMilliseconds);
    void MakeFilter(float level);
}

/// <summary>Preparing sound capture.</summary>
public static class CaptureSetup
{
    private const float FilterLevel = 0.9f;
    private const int Rate = 4000;
    private static readonly int[] Buffers = { 100000, 20000, 20000 };

    /// <summary>Makes whatever is missing: codec, three buffers, a 4000 Hz stream sized from the delay setting and the filter (original 0x523860).</summary>
    public static int Run(ICaptureParts parts, int quality, int delay, bool hasStream, bool hasFilter)
    {
        if (!parts.HasCodec) parts.MakeCodec(quality);
        for (int index = 0; index < Buffers.Length; index++) parts.MakeBuffer(index, Buffers[index]);
        int milliseconds = (100 - delay) * 10;
        if (!hasStream) parts.MakeStream(Rate, milliseconds);
        if (!hasFilter) parts.MakeFilter(FilterLevel);
        return milliseconds;
    }
}

/// <summary>The pictures and lists the client starts with.</summary>
public interface IClientResources
{
    void ResetWindowState(int viewLeft, int viewTop);
    bool LoadPicture(string file);
    void PrepareTiles();
    bool TilesLoaded { get; }
    void Fail(string title, string message);
    void MakeStateTransparent();
    void MakeBlankPicture();
    IReadOnlyList<string>? ReadAccounts(string file);
    void KeepAccounts(string file, IReadOnlyList<string> accounts);
    void ReadBindings();
    void StartInterface();
}

/// <summary>Loading what the client needs before it can run.</summary>
public static class ClientResources
{
    private const int ViewTop = 0x3D;

    /// <summary>The account lists, kept in lower case.</summary>
    public static readonly IReadOnlyList<string> AccountFiles = new[] { "ignoredaccounts.txt", "buddyaccounts.txt", "mutedaccounts.txt" };

    /// <summary>Loads the pictures, quitting with a message when the tiles are missing, then the account lists, bindings and interface; other failures are passed over (original 0x50DA38).</summary>
    public static bool Load(IClientResources host, string notFoundTitle, string before, string after)
    {
        host.ResetWindowState(0, ViewTop);
        Try(() => host.LoadPicture("sprites.png"));
        Try(host.PrepareTiles);
        if (!host.TilesLoaded)
        {
            host.Fail(notFoundTitle, before + " pics1.png " + after);
            return false;
        }
        Try(() => { if (host.LoadPicture("state.png")) host.MakeStateTransparent(); });
        Try(() => host.LoadPicture("opps.png"));
        Try(() => { host.LoadPicture("bomb1.png"); host.LoadPicture("bomb2.png"); });
        Try(host.MakeBlankPicture);
        foreach (string file in AccountFiles)
            Try(() => { if (host.ReadAccounts(file) is { } accounts) host.KeepAccounts(file, accounts.Select(account => account.ToLowerInvariant()).ToList()); });
        host.ReadBindings();
        host.StartInterface();
        return true;
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception) { }
    }
}

/// <summary>Installing the sign font and sizing the client window.</summary>
public static class ClientStartup
{
    private const string Font = "tempsitc.ttf";
    private const int ButtonFace = unchecked((int)0x8000000F);

    /// <summary>Copies the found font into the Windows fonts folder when it is not there yet, registers it and tells other windows (original 0x50C74C).</summary>
    public static void InstallFont(Func<string, bool> available, Func<string, string> find, string windows, Func<string, bool> exists, Action<string, string> copy, Action<string> register, Action announce)
    {
        if (!available(Font)) return;
        string source = find(Font), target = windows + @"\fonts\" + Font;
        if (exists(target)) return;
        copy(source, target);
        register(target);
        announce();
    }

    /// <summary>The window size around the client area, or null for the whole screen in full screen (original 0x50E258).</summary>
    public static (int Width, int Height)? WindowSize(bool fullScreen, int clientWidth, int clientHeight, int frameWidth, int frameHeight, int caption) => fullScreen ? null : (clientWidth + 2 * frameWidth, clientHeight + 2 * frameHeight + caption);

    /// <summary>The window colour: button face in mode 2, otherwise black (original 0x50E258).</summary>
    public static int WindowColor(int mode) => mode == 2 ? ButtonFace : 0;
}

/// <summary>The game's mode switches, each kept as two disguised copies (form offsets 0x3DC to 0x3E3).</summary>
public sealed class GameModes
{
    private readonly byte[] stored = new byte[8];
    private readonly DelphiRandom random;
    private readonly Action tampered;

    /// <param name="random">The generator that supplies the low bits of each copy.</param>
    /// <param name="tampered">What to do when two copies disagree.</param>
    public GameModes(DelphiRandom random, Action tampered) => (this.random, this.tampered) = (random, tampered);

    /// <summary>The stored bytes, in form offset order.</summary>
    public Span<byte> Stored => stored;

    /// <summary>The six-bit mode number (read 0x516C0C, which compares the first copy with itself; written 0x516BC8).</summary>
    public int Mode
    {
        get => Read(0);
        set => Write(0, 5, value);
    }

    /// <summary>Set when connecting with an account (offset 0x3DD, read 0x516C90, which compares the first copy with itself; written 0x516C48).</summary>
    public bool OnlinePlay
    {
        get => Read(1) == 1;
        set => Write(1, 3, value ? 1 : 0);
    }

    /// <summary>Read 0x516CD0, written 0x516D14.</summary>
    public bool NewWorld
    {
        get => Check(7, 4);
        set => Write(7, 4, value ? 1 : 0);
    }

    /// <summary>Read 0x516D5C, written 0x516DA0.</summary>
    public bool Kingdoms
    {
        get => Check(6, 2);
        set => Write(6, 2, value ? 1 : 0);
    }

    private int Read(int index) => (byte)~stored[index] >> 2;

    private bool Check(int first, int second)
    {
        if (Read(first) != Read(second)) tampered();
        return Read(first) == 1;
    }

    private void Write(int first, int second, int value)
    {
        stored[first] = Disguise(value);
        stored[second] = Disguise(value);
    }

    private byte Disguise(int value) => (byte)~(random.Next(4) + ((value & 0x3F) << 2));
}

/// <summary>The pieces closed when the game window shuts.</summary>
public interface IShutdownSteps
{
    void MarkClosing();
    void FreeBoardPicture();
    void CloseDisplayDevices();
    void ReleaseDrawing();
    void FreeKeyNames();
    void StopTimer();
    void CloseMidi();
    void CloseSound();
    void RestoreFloatingPoint();
}

/// <summary>Shutting the game window down.</summary>
public static class GameShutdown
{
    /// <summary>Closes everything in order (original 0x520354).</summary>
    public static void Run(IShutdownSteps steps)
    {
        steps.MarkClosing();
        steps.FreeBoardPicture();
        steps.CloseDisplayDevices();
        steps.ReleaseDrawing();
        steps.FreeKeyNames();
        steps.StopTimer();
        steps.CloseMidi();
        steps.CloseSound();
        steps.RestoreFloatingPoint();
    }
}

/// <summary>The timer that drives the game.</summary>
public interface IGameTimer
{
    bool ActiveOnly { set; }

    bool Enabled { set; }

    int Interval { set; }

    int FrameRate { set; }

    /// <summary>Calls the window's game tick (0x51F400) on every event.</summary>
    void Attach();
}

/// <summary>What starting the game creates.</summary>
public interface ITimerHost
{
    IGameTimer? Timer { get; }

    /// <summary>Creates the timer and keeps it; null when there is none to be had.</summary>
    IGameTimer? CreateTimer();

    void StartSoundThread();

    void StartServerListThread();
}

/// <summary>Starts the timer and the background threads.</summary>
public static class GameTimerSetup
{
    private const int Interval = 50, FrameRate = 10;

    /// <summary>Does nothing once the timer exists (0x50C878).</summary>
    public static void Start(ITimerHost host)
    {
        if (host.Timer is not null) return;
        if (host.CreateTimer() is { } timer)
        {
            timer.ActiveOnly = false;
            timer.Enabled = false;
            timer.Interval = Interval;
            timer.FrameRate = FrameRate;
            timer.Attach();
        }
        host.StartSoundThread();
        host.StartServerListThread();
    }
}

/// <summary>What opening a level file needs from the editor window.</summary>
public interface ILevelOpener<T> where T : class
{
    bool CanOpen(string file);
    void CloseEditors();
    void EnterFolder(string file);
    void HideTabs();
    T Load(string file);
    void AddTab(T level);
    void ChooseTab(int index);
    void ShowChosen();
    void Enter(T level);
    void Refresh();
}

/// <summary>Opening level files into tabs.</summary>
public static class LevelOpening
{
    /// <summary>Chooses the tab of an open level, else loads the file into a new one and enters it (original 0x51486C).</summary>
    public static void Open<T>(string file, OpenLevels<T> open, ref T? current, ILevelOpener<T> window) where T : class
    {
        if (file.Trim().Length == 0 || !window.CanOpen(file)) return;
        if (open.Find(file) is { } found)
        {
            window.ChooseTab(open.Levels.IndexOf(found));
            window.ShowChosen();
            return;
        }
        window.CloseEditors();
        window.EnterFolder(file);
        window.HideTabs();
        T level = window.Load(file);
        open.Levels.Add(level);
        current = level;
        window.AddTab(level);
        window.ChooseTab(open.Levels.IndexOf(level));
        window.Enter(level);
        window.Refresh();
    }

    /// <summary>Starts an untitled level in the last folder, or in the program's levels folder while that folder is the program's own (original 0x514AC0).</summary>
    public static void New<T>(string lastFolder, string programFolder, OpenLevels<T> open, ref T? current, ILevelOpener<T> window, Func<string, bool> taken) where T : class
    {
        window.CloseEditors();
        window.HideTabs();
        string folder = string.Equals(lastFolder, programFolder, StringComparison.OrdinalIgnoreCase) ? programFolder + "levels\\" : lastFolder;
        T level = window.Load(open.NewPath(folder, taken));
        open.Levels.Add(level);
        current = level;
        window.AddTab(level);
        window.ChooseTab(open.Levels.IndexOf(level));
        window.Enter(level);
        window.Refresh();
    }

    /// <summary>Asks for files starting at the current level's path, or ".nw" in the last folder, and opens each (original 0x5163E4).</summary>
    public static void Ask(string? currentPath, string folder, Func<string, IReadOnlyList<string>?> choose, Action<string> open)
    {
        string start = string.IsNullOrEmpty(currentPath) ? folder + ".nw" : currentPath;
        foreach (string file in choose(start) ?? Array.Empty<string>()) open(file);
    }
}

/// <summary>A level or map that may need writing.</summary>
public interface ISavable
{
    string Path { get; }
    bool Changed { get; set; }
    bool Remote { get; }
    void Save();
}

/// <summary>The save button's work on the current level and its neighbours.</summary>
public static class LevelSaving
{
    /// <summary>Writes each changed or active level that has a local path, then a changed map, and returns the status text; a file that cannot be written is passed over (original 0x51502C).</summary>
    public static string Save(IEnumerable<ISavable> levels, ISavable? active, ISavable? map, Func<string, string> baseName)
    {
        int count = 0;
        foreach (ISavable level in levels)
        {
            if (!level.Changed && !ReferenceEquals(level, active) || level.Path.Length == 0 || level.Remote) continue;
            Write(level);
            count++;
        }
        string status = count + " Level(s) saved";
        if (map is not { Changed: true }) return status;
        map.Save();
        map.Changed = false;
        return status + " + " + baseName(map.Path);
    }

    /// <summary>Asks for a new name, adding ".nw" when it has no extension, drops other loaded levels of that file, renames the active level, retitles the tab and saves (original 0x5164E8).</summary>
    public static void SaveAs<T>(string activePath, string folder, Func<string, string?> choose, Action<string> rename, IList<T> loaded, T active, Func<T, string> pathOf, Func<string, string> baseName, Action<T> free, Action<T, string> setPath, Action<string> retitle, Action save) where T : class
    {
        string? chosen = choose(activePath.Length > 0 ? activePath : folder + ".nw");
        if (chosen is null) return;
        if (System.IO.Path.GetExtension(chosen).Length == 0) chosen += ".nw";
        rename(chosen);
        for (int at = loaded.Count - 1; at >= 0; at--)
        {
            T other = loaded[at];
            if (baseName(pathOf(other)) != baseName(chosen) || ReferenceEquals(other, active)) continue;
            loaded.RemoveAt(at);
            free(other);
        }
        setPath(active, chosen);
        retitle(baseName(chosen));
        save();
    }

    private static void Write(ISavable level)
    {
        try { level.Save(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        level.Changed = false;
    }
}

/// <summary>The local player being made.</summary>
public interface ILocalPlayer
{
    void MakeStores();
    void Place(double x, double y);
    void SetNickname();
    void SetStartLevel();
    void LayOutScreen();
    void ClearState();
    void OpenScriptEngine(string startFile);
    void SetDefaultLooks(int transparent);
    void SetStats(int rupees, int darts, int bombs, int magic, int glove, int swordless, int hearts);
    bool Editor { get; }
    void StartOffline();
    void ClearWeaponSlots();
    void ResetScroll(double unset);
    void StartEditorSession(double x, double y);
    void RestartCapture();
    void Register();
    bool HasBuffer { get; }
    bool DeviceRunning { get; }
    void MakeBuffer();
}

/// <summary>Making the local player.</summary>
public static class LocalPlayerSetup
{
    private const double StartX = 30.5, StartY = 30, Unset = -1001;
    private const int Transparent = 0x12;

    /// <summary>A player at 30.5,30 with five darts, ten bombs, glove power one and three hearts; outside the editor offline play is prepared, in it a fresh session with capture, failures ignored; a missing buffer is made once the device runs (original 0x5289B0).</summary>
    public static void Run(ILocalPlayer player)
    {
        player.MakeStores();
        player.Place(StartX, StartY);
        player.SetNickname();
        player.SetStartLevel();
        player.LayOutScreen();
        player.ClearState();
        player.OpenScriptEngine("");
        player.SetDefaultLooks(Transparent);
        player.SetStats(0, 5, 10, 0, 1, 0, 3);
        if (!player.Editor)
        {
            player.StartOffline();
            player.ClearWeaponSlots();
        }
        player.ResetScroll(Unset);
        if (player.Editor)
        {
            try
            {
                player.StartEditorSession(StartX, StartY);
                player.RestartCapture();
            }
            catch (Exception) { }
        }
        player.Register();
        if (!player.HasBuffer && player.DeviceRunning) player.MakeBuffer();
    }
}

/// <summary>One tick of the recorded walk: two positions and the packed pose.</summary>
public readonly record struct WalkSample(double X, double Y, int Pose);

/// <summary>Everything the main timer drives.</summary>
public interface IMainTick
{
    bool HasBoard { get; }
    bool OptionsShowing { get; }
    void SendVoice();
    bool Online { get; }
    int Interval { get; }
    (long Clock, long Ticks) ReadTime();
    void ReportTimer(long drift);
    void Quit();
    void UpdateSound();
    void ChooseVoiceQuality();
    bool KeyHeld { get; }
    int Mode { get; }
    void HandleKeys();
    bool KeepsMouseButtons { get; }
    void ReleaseMouseButtons();
    bool ReconnectShowing { get; }
    bool DebuggerShowing { get; }
    void MarkDebugged();
    bool Paused { get; }
    void UpdateDownloads();
    void DropFinishedPictures();
    int? PeriodicSlot { get; }
    void Periodic(int slot);
    void Receive();
    bool ProtocolSilent { get; }
    void WarnProtocol();
    (string Message, string Detail)? Disconnect { get; }
    void ShowReconnect(string message, string detail);
    void ForgetPlayers();
    void AdvancePlayers();
    void RunTimers();
    bool Recording { get; }
    WalkSample Sample { get; }
    IList<WalkSample> Walk { get; }
    void SendUpdates();
    void RefreshDebugger();
    bool QuitRequested { get; }
    bool MeasurePainting { get; }
    double Paint();
    void WarnSlowPainting();
    void RefreshPlayerList();
    bool TakeScroll();
    bool TakeMove();
    void StepBoard();
    bool TakeRedraw();
}

/// <summary>The game window's main timer.</summary>
public sealed class MainTick
{
    private const int ClockPeriod = 1000, Tolerance = 100, Strikes = 3, WarnTicks = 1200, WalkLimit = 600, ListPeriod = 10, SlowFrames = 50;
    private const double SlowSeconds = 0.075;
    private int _untilClock, _strikes, _slow, _listTicks;
    private (long Clock, long Ticks) _last;
    private bool _running;

    /// <summary>Ticks the silent protocol warning waits for; negative once given.</summary>
    public int SilentTicks { get; set; }

    /// <summary>Runs one tick; it never reenters and a failure ends only the current tick (original 0x51F400).</summary>
    public void Run(IMainTick host, string defaultMessage)
    {
        if (!host.HasBoard && host.OptionsShowing)
        {
            host.SendVoice();
            return;
        }
        if (host.Online && !CheckClock(host)) return;
        host.UpdateSound();
        host.ChooseVoiceQuality();
        if (host.KeyHeld && host.Mode == 2) host.HandleKeys();
        if (!host.KeepsMouseButtons) host.ReleaseMouseButtons();
        if (_running || host.ReconnectShowing || !host.HasBoard) return;
        _running = true;
        try
        {
            if (host.Mode == 0) Waiting(host, defaultMessage);
            else Playing(host);
        }
        catch (Exception) { }
        finally { _running = false; }
    }

    private bool CheckClock(IMainTick host)
    {
        _untilClock -= host.Interval;
        if (_untilClock > 0) return true;
        _untilClock = ClockPeriod;
        (long clock, long ticks) = host.ReadTime();
        if (_last.Clock != 0 && _last.Ticks != 0)
        {
            long drift = ticks - _last.Ticks - (clock - _last.Clock);
            if (Math.Abs(drift) <= Tolerance) _strikes = 0;
            else if (++_strikes >= Strikes)
            {
                host.ReportTimer(drift);
                host.Quit();
                return false;
            }
        }
        _last = (clock, ticks);
        return true;
    }

    private void Waiting(IMainTick host, string defaultMessage)
    {
        if (host.Online && host.DebuggerShowing) host.MarkDebugged();
        if (!host.Paused)
        {
            host.UpdateDownloads();
            host.DropFinishedPictures();
            if (host.PeriodicSlot is 0 or 10 or 20 or 30) host.Periodic(host.PeriodicSlot.Value);
            if (host.Online)
            {
                host.ForgetPlayers();
                host.Receive();
                if (host.ProtocolSilent && SilentTicks >= WarnTicks)
                {
                    SilentTicks = -1;
                    host.WarnProtocol();
                }
                if (host.Disconnect is { } drop) host.ShowReconnect(drop.Message.Length > 0 ? drop.Message : defaultMessage, drop.Message.Length > 0 ? drop.Detail : "");
                host.AdvancePlayers();
            }
        }
        host.SendVoice();
        host.RunTimers();
        if (!host.Paused && host.Recording)
        {
            host.Walk.Add(host.Sample);
            if (host.Walk.Count > WalkLimit) host.Walk.RemoveAt(0);
        }
        if (host.Online) host.SendUpdates();
        if (host.DebuggerShowing) host.RefreshDebugger();
        if (host.QuitRequested)
        {
            host.Quit();
            return;
        }
        Painting(host);
        if (++_listTicks < ListPeriod) return;
        _listTicks = 0;
        host.RefreshPlayerList();
    }

    private void Painting(IMainTick host)
    {
        if (_slow < 0 || !host.MeasurePainting)
        {
            host.Paint();
            return;
        }
        if (host.Paint() < SlowSeconds) _slow = 0;
        else if (++_slow >= SlowFrames)
        {
            _slow = -1;
            host.WarnSlowPainting();
        }
    }

    private static void Playing(IMainTick host)
    {
        if (host.Mode != 2) return;
        bool redraw = host.TakeScroll();
        redraw |= host.TakeMove();
        host.StepBoard();
        if (host.TakeRedraw() || redraw) host.Paint();
    }
}

/// <summary>The steps of starting over with a fresh board.</summary>
public interface INewBoardHost
{
    bool Closing { get; }
    void StoreState();
    void ClearBoardData();
    void ResetModeAndBoard();
    void ArrangeBars();
    void ArrangeWindow();
    bool DeviceRunning { get; }
    bool FullScreen { get; }
    void FitFullScreen();
    void Recentre();
    bool Editor { get; }
    void StartDevice();
    void Show();
    void MakeBoard();
    void HidePanel();
    void OpenAudio();
    void StartTimer();
}

/// <summary>Starting over with a fresh board.</summary>
public static class NewBoardStart
{
    /// <summary>Unless closing: drops the old board, optionally rearranges, and makes a new one with its device, audio and timer (original 0x50E460).</summary>
    public static void Run(INewBoardHost host, bool arrange)
    {
        if (host.Closing) return;
        host.StoreState();
        host.ClearBoardData();
        host.ResetModeAndBoard();
        if (arrange)
        {
            host.ArrangeBars();
            host.ArrangeWindow();
        }
        if (!host.DeviceRunning && host.FullScreen) host.FitFullScreen();
        host.Recentre();
        if (host.Editor)
        {
            if (!host.DeviceRunning) host.StartDevice();
            host.Show();
        }
        host.MakeBoard();
        host.HidePanel();
        host.OpenAudio();
        if (!host.DeviceRunning) host.StartDevice();
        host.StartTimer();
    }
}

/// <summary>The levels open in the editor's tabs and the names given to new ones.</summary>
public sealed class OpenLevels<T> where T : class
{
    private readonly Func<T, string> _name;
    private readonly Func<string, string> _key;
    private int _next;

    public OpenLevels(Func<T, string> name, Func<string, string> key) => (_name, _key) = (name, key);

    public List<T> Levels { get; } = new();

    /// <summary>Closes the current level's tab, first offering to save its changes; false when the question is cancelled. The tab before it is chosen next (original 0x51FFD0).</summary>
    public bool Close(T current, bool changed, Func<T, bool?> askSave, Action save, Action<int> removeTab, Action<int> show, Action<T> free)
    {
        if (changed)
        {
            bool? answer = askSave(current);
            if (answer is null) return false;
            if (answer.Value) save();
        }
        int at = Levels.IndexOf(current), next = at - 1;
        if (next < 0 && Levels.Count >= 1) next = 0;
        Levels.RemoveAt(at);
        removeTab(at);
        show(next);
        free(current);
        return true;
    }

    /// <summary>Offers to save every changed level before leaving; false when a question is cancelled (original 0x5201B0).</summary>
    public bool MayLeave(Func<T, bool> changed, Func<T, bool?> askSave, Action<T> save)
    {
        foreach (T level in Levels.ToArray())
        {
            if (!changed(level)) continue;
            bool? answer = askSave(level);
            if (answer is null) return false;
            if (answer.Value) save(level);
        }
        return true;
    }

    /// <summary>The open level whose name matches the file's (original 0x513DD8).</summary>
    public T? Find(string file)
    {
        string wanted = _key(file);
        return Levels.Find(level => _key(_name(level)) == wanted);
    }

    /// <summary>The next "newN.nw" path that no file, folder or open level has (original 0x514A00).</summary>
    public string NewPath(string folder, Func<string, bool> taken)
    {
        string path;
        do path = folder + "new" + _next++ + ".nw";
        while (taken(path) || Find(path) is not null);
        return path;
    }
}

/// <summary>Releasing the map the program made for itself.</summary>
public static class OwnedMap
{
    /// <summary>Frees the owned map, forgetting it where it is the current one, then clears the display list if there is one (original 0x50D978).</summary>
    public static void Release<T>(ref T? owned, ref T? current, Action<T> free, Action? clearList) where T : class
    {
        if (owned is not null)
        {
            if (ReferenceEquals(current, owned)) current = null;
            free(owned);
            owned = null;
        }
        clearList?.Invoke();
    }
}

/// <summary>A weapon in the player's list.</summary>
public interface IListedWeapon
{
    /// <summary>The decoded weapon name (0x5426DC).</summary>
    string Name { get; }

    /// <summary>Releases the weapon's script object at offset 8.</summary>
    void FreeScript();
}

/// <summary>What the playing keys need from the player.</summary>
public interface IKeyedPlayer
{
    /// <summary>One while a menu is shown over the game (0x5286DC).</summary>
    int OverlayState { get; }

    int OverlayPage { get; }

    /// <summary>The weapon chosen in the weapon page, or a negative number.</summary>
    int ChosenWeapon { get; }

    IListedWeapon WeaponAt(int index);

    /// <summary>Original 0x5435F0.</summary>
    void OverlayCommand(int command);

    /// <summary>Original 0x541E88.</summary>
    void RemoveWeapon(IListedWeapon weapon);

    /// <summary>The player's feature bits, as enablefeatures sets them.</summary>
    int EnabledFeatures { get; }

    string LevelName { get; }

    double X { get; }

    double Y { get; }

    int ViewWidth { get; }

    int ViewHeight { get; }
}

/// <summary>What the function and Alt keys ask of the rest of the game.</summary>
public interface IPlayCommandHost
{
    IKeyedPlayer? Player { get; }

    /// <summary>Whether the online object exists (global 0x592774).</summary>
    bool Online { get; }

    bool ReconnectShown { get; }

    /// <summary>Tells the server a weapon was deleted (0x547BC0).</summary>
    void ReportDeletedWeapon(IListedWeapon weapon);

    /// <summary>Original 0x4DE454.</summary>
    void ShowOptions();

    /// <summary>Shows the role play window when it has been made.</summary>
    void ShowRolePlayWindow();

    /// <summary>Original 0x51416C.</summary>
    void Disconnect();

    /// <summary>Original 0x4B8F8C.</summary>
    void ShowLevelLoader(string level, double x, double y);

    /// <summary>Original 0x50FF64.</summary>
    void ShowDebugger();

    /// <summary>Original 0x51005C.</summary>
    void ShowPlayerList();

    /// <summary>Sets global byte 0x592984.</summary>
    void RequestReconnect();

    /// <summary>Original 0x4E9394.</summary>
    void ShowLogWindow();

    /// <summary>Original 0x51F01C.</summary>
    void SaveLevelPicture();

    /// <summary>Original 0x51F1F0.</summary>
    void SaveViewPicture(string fileName);

    /// <summary>Global byte 0x59115C.</summary>
    bool HoverText { get; set; }

    /// <summary>Whether the frame and traffic figures are drawn (global byte 0x591140).</summary>
    bool Statistics { get; set; }

    /// <summary>Original 0x50EDA4.</summary>
    void WriteViewScript();

    /// <summary>Frees every recorded step and empties the list at global 0x59A110.</summary>
    void ClearRecording();

    /// <summary>The player's look as script lines (0x50E6D4).</summary>
    string DescribePlayer();

    /// <summary>Global string 0x591250.</summary>
    string RecordedLook { set; }

    /// <summary>Global byte 0x5911B4.</summary>
    bool Recording { set; }

    /// <summary>Original 0x50FA50.</summary>
    void WriteRecording();

    /// <summary>Global 0x592B94.</summary>
    double Zoom { get; set; }

    /// <summary>Frees the picture at offset 0x3E4.</summary>
    void DiscardZoomPicture();

    /// <summary>Makes a new picture at offset 0x3E4 (0x5885F4, 0x58877C).</summary>
    void CreateZoomPicture(int width, int height);
}

/// <summary>The map window's function keys and Alt number keys while playing.</summary>
public static class PlayCommands
{
    private const int Enter = 0x0D, Delete = 0x2E, F1 = 0x70, F2 = 0x71, F4 = 0x73, F5 = 0x74, F6 = 0x75, F7 = 0x76, F8 = 0x77;
    private const int MenuShown = 1, WeaponPage = 2, ChooseCommand = 4, ZoomFeature = 0x4000, LogFeature = 0x8000;
    private const double ZoomStep = 1.125, MaximumZoom = 16, NoZoom = 1, DefaultX = 30.5, DefaultY = 30;

    /// <summary>The function keys, Enter and Delete (0x51009C).</summary>
    public static void FunctionKey(IPlayCommandHost host, int key)
    {
        switch (key & 0xFFFF)
        {
            case F1:
                host.ShowOptions();
                break;
            case F2:
                host.ShowRolePlayWindow();
                break;
            case F4:
                if (!host.ReconnectShown) host.Disconnect();
                break;
            case F5:
                if (host.ReconnectShown) break;
                if (host.Player is { } shown) host.ShowLevelLoader(shown.LevelName, shown.X, shown.Y);
                else host.ShowLevelLoader("", DefaultX, DefaultY);
                break;
            case F6:
                host.ShowDebugger();
                break;
            case F7:
                host.ShowPlayerList();
                break;
            case F8:
                if (host.Online) host.RequestReconnect();
                break;
            case Enter:
                if (WeaponMenu(host) is { } menu) menu.OverlayCommand(ChooseCommand);
                break;
            case Delete:
                DeleteWeapon(host);
                break;
        }
    }

    /// <summary>The number keys held with Alt (0x510330).</summary>
    public static void NumberKey(IPlayCommandHost host, int key)
    {
        switch ((key & 0xFFFF) - '0')
        {
            case 0:
                if (host.Player is { } logging && (logging.EnabledFeatures & LogFeature) > 0) host.ShowLogWindow();
                break;
            case 1:
                host.SaveLevelPicture();
                break;
            case 2:
                host.SaveViewPicture("");
                break;
            case 3:
                host.HoverText = !host.HoverText;
                break;
            case 4:
                host.Statistics = host.Online && !host.Statistics;
                break;
            case 5:
                host.WriteViewScript();
                break;
            case 6:
                if (host.Online) break;
                host.ClearRecording();
                host.RecordedLook = host.DescribePlayer();
                host.Recording = true;
                break;
            case 7:
                host.Recording = false;
                host.WriteRecording();
                break;
            case 8:
                ZoomIn(host);
                break;
            case 9:
                ZoomOut(host);
                break;
        }
    }

    private static IKeyedPlayer? WeaponMenu(IPlayCommandHost host) => host.Player is { OverlayState: MenuShown, OverlayPage: WeaponPage } player ? player : null;

    private static void DeleteWeapon(IPlayCommandHost host)
    {
        if (WeaponMenu(host) is not { } player || player.ChosenWeapon < 0) return;
        IListedWeapon weapon = player.WeaponAt(player.ChosenWeapon);
        string name = weapon.Name;
        if (name.Length > 0 && name[0] is '*' or '-') return;
        if (host.Online) host.ReportDeletedWeapon(weapon);
        player.RemoveWeapon(weapon);
        weapon.FreeScript();
    }

    private static void ZoomIn(IPlayCommandHost host)
    {
        if (host.Player is not { } player || (player.EnabledFeatures & ZoomFeature) <= 0) return;
        if (host.Zoom == NoZoom)
        {
            host.DiscardZoomPicture();
            host.CreateZoomPicture(player.ViewWidth, player.ViewHeight);
        }
        host.Zoom *= ZoomStep;
        if (host.Zoom > MaximumZoom) host.Zoom = MaximumZoom;
    }

    private static void ZoomOut(IPlayCommandHost host)
    {
        if (host.Player is not { } player || (player.EnabledFeatures & ZoomFeature) <= 0) return;
        if (host.Zoom > NoZoom && host.Zoom <= ZoomStep) host.DiscardZoomPicture();
        host.Zoom /= ZoomStep;
        if (host.Zoom < NoZoom) host.Zoom = NoZoom;
    }
}

/// <summary>The editor window's steps from editing into playing.</summary>
public interface IPlayStarter
{
    void WarnUnsaved();
    void SaveAll();
    void ForgetEditedObject();
    void StopScripts();
    void EditMode();
    void ResetSound();
    void ClearView();
    void ResetLevels();
    void ForgetLoadedLevels();
    void UnblockPlayers();
    void ResizeWindow();
    void ResetView();
    void HideEditorControls();
    void EnterLevel();
    void RememberStart();
    void ReleaseForgotten();
}

/// <summary>Starting play on the current level.</summary>
public static class PlayStart
{
    /// <summary>Warns and stays editing when the level has no file name; else saves, resets everything the editor held and enters the level (original 0x51E704).</summary>
    public static void Start(string? currentName, IPlayStarter window)
    {
        if (currentName is null) return;
        if (currentName.Length == 0)
        {
            window.WarnUnsaved();
            return;
        }
        window.SaveAll();
        window.ForgetEditedObject();
        window.StopScripts();
        window.EditMode();
        window.ResetSound();
        window.ClearView();
        window.ResetLevels();
        window.ForgetLoadedLevels();
        window.UnblockPlayers();
        window.ResizeWindow();
        window.ResetView();
        window.HideEditorControls();
        window.EnterLevel();
        window.RememberStart();
        window.ReleaseForgotten();
    }
}

/// <summary>Telling scripted objects that the player has entered.</summary>
public static class PlayerEntersEvent
{
    private const string Name = "playerenters", Weapon = "Control-NPC";

    /// <summary>Raises "playerenters" on the one object, else in play on the "Control-NPC" weapons that are not blocked and on every object of the surrounding levels; the running flag is set in play meanwhile (original 0x514C68).</summary>
    public static void Raise<TObject, TWeapon>(TObject? only, bool playing, IEnumerable<TWeapon>? weapons, Func<TWeapon, string> nameOf, Func<TWeapon, TObject> scriptOf, Func<TObject, bool> blocked, IEnumerable<IEnumerable<TObject>?> grid, Action<bool> running, Action<TObject, string> raise) where TObject : class
    {
        running(playing);
        if (only is not null) raise(only, Name);
        else if (playing && weapons is not null)
        {
            foreach (TWeapon weapon in weapons)
                if (nameOf(weapon) == Weapon && !blocked(scriptOf(weapon))) raise(scriptOf(weapon), Name);
            foreach (IEnumerable<TObject>? level in grid)
                foreach (TObject item in level ?? Array.Empty<TObject>()) raise(item, Name);
        }
        running(false);
    }
}

/// <summary>A player or character drawn in a level that the pointer may rest on.</summary>
public interface IPointedPlayer
{
    /// <summary>The stored position (offsets 4 and 0xC).</summary>
    double X { get; }

    double Y { get; }

    /// <summary>How far the player is drawn above the position (virtual method 0xC).</summary>
    double Lift { get; }

    /// <summary>Offset 0x1C1.</summary>
    bool IsComputer { get; }

    /// <summary>The size of the list held by the object at offset 0x148.</summary>
    int ListedCount { get; }

    /// <summary>Offset 0x128.</summary>
    string Account { get; }
}

/// <summary>What picking a player under the pointer needs from the window.</summary>
public interface IPickingWindow
{
    /// <summary>The own player, when there is one inside a level.</summary>
    IPointedPlayer? Player { get; }

    /// <summary>The world position of the view's corner (player offsets 0x228 and 0x230).</summary>
    double ViewLeft { get; }

    double ViewTop { get; }

    /// <summary>The own player's position read from its protected copy (0x5287B8, 0x5288F8).</summary>
    double PlayerX { get; }

    double PlayerY { get; }

    /// <summary>The mouse position on the display (0x43C618, 0x5866CC).</summary>
    (int X, int Y) CursorOnDisplay { get; }

    /// <summary>The players of the neighbouring level at column and row 0 to 2, or null without that level (offsets 0x2E8 on).</summary>
    IReadOnlyList<IPointedPlayer>? PlayersAround(int column, int row);

    /// <summary>Original 0x4CE248.</summary>
    void ShowProfile(IPointedPlayer player);

    /// <summary>Original 0x548850.</summary>
    void RequestProfile(string account);
}

/// <summary>What the pointer's map position needs from the window.</summary>
public interface IPointerWindow
{
    /// <summary>The mouse position on the screen (0x43C618).</summary>
    (int X, int Y) CursorOnScreen { get; }

    /// <summary>The display's corner (0x586404, 0x586444).</summary>
    int DisplayLeft { get; }

    int DisplayTop { get; }

    /// <summary>The map's corner within the display (player offsets 0x1FC and 0x204).</summary>
    int MapLeft { get; }

    int MapTop { get; }

    /// <summary>Original 0x51DD00.</summary>
    double MapColumn(int pixel);

    /// <summary>Original 0x51DD8C.</summary>
    double MapRow(int pixelX, int pixelY);
}

/// <summary>What lies under the mouse.</summary>
public static class PlayerPicking
{
    private const int LevelSize = 64, PixelsPerTile = 16;
    private const double Inset = 0.5, Right = 2.5, Height = 3;

    private static bool Covers(double left, double top, double x, double y) => left + Inset <= x && left + Right > x && !(y < top) && top + Height > y;

    /// <summary>Opens the profile of the player under the mouse (0x519E38).</summary>
    public static void ShowPointedProfile(IPickingWindow window)
    {
        if (window.Player is not { } own) return;
        (int cursorX, int cursorY) = window.CursorOnDisplay;
        double x = cursorX / (double)PixelsPerTile + window.ViewLeft, y = cursorY / (double)PixelsPerTile + window.ViewTop;
        double lift = own.Lift, top = window.PlayerY - lift;
        if (Covers(window.PlayerX, top, x, y))
        {
            Show(window, own);
            return;
        }
        for (int column = 0; column < 3; column++)
            for (int row = 0; row < 3; row++)
            {
                if (window.PlayersAround(column, row) is not { } players) continue;
                double localX = x - (column - 1) * LevelSize, localY = y - (row - 1) * LevelSize;
                foreach (IPointedPlayer other in players)
                {
                    double otherTop = other.Y - other.Lift;
                    if (!Covers(other.X, otherTop, localX, localY) || (other.IsComputer && other.ListedCount <= 0)) continue;
                    Show(window, other);
                    return;
                }
            }
    }

    private static void Show(IPickingWindow window, IPointedPlayer player)
    {
        window.ShowProfile(player);
        window.RequestProfile(player.Account);
    }

    /// <summary>The map column under the mouse (0x51A18C).</summary>
    public static double PointerColumn(IPointerWindow window) => window.MapColumn(window.CursorOnScreen.X - window.DisplayLeft - window.MapLeft);

    /// <summary>The map row under the mouse (0x51A1D0).</summary>
    public static double PointerRow(IPointerWindow window)
    {
        int row = window.CursorOnScreen.Y - window.DisplayTop - window.MapTop;
        return window.MapRow(window.CursorOnScreen.X - window.DisplayLeft - window.MapLeft, row);
    }
}

/// <summary>The program's own folder and its orderly end.</summary>
public static class ProgramEnding
{
    private const int Wait = 50;

    /// <summary>The folder holding the program, with its closing separator (original 0x5197A4).</summary>
    public static string Folder(string program) => program.Substring(0, program.Length - Path.GetFileName(program).Length);

    /// <summary>Raises the ending flag, stops the workers, waits until they report done and terminates (original 0x519778).</summary>
    public static void End(Action raise, Action stopWorkers, Func<bool> done, Action terminate)
    {
        raise();
        stopWorkers();
        while (!done()) Thread.Sleep(Wait);
        terminate();
    }
}

/// <summary>The background thread that keeps the sound going.</summary>
public static class RepeatingTick
{
    private const int Pause = 50;

    /// <summary>Runs the tick, waits 50 milliseconds and repeats until stopped (original 0x4EAAFC).</summary>
    public static void Run(Action tick, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            tick();
            stop.WaitHandle.WaitOne(Pause);
        }
    }
}

/// <summary>Something the editor can have changed and must write back.</summary>
public interface IChangeable
{
    bool Changed { get; set; }
    string FileName { get; }
    bool Unsaveable { get; }
    void Write();
}

/// <summary>Saving everything that was changed.</summary>
public static class SaveChanged
{
    /// <summary>Puts down a carried piece, writes changed or current levels that have a file, ignoring write failures, then the other changed items (original 0x514E3C).</summary>
    public static void All(bool carrying, Action putDown, IEnumerable<IChangeable> levels, IChangeable? current, IEnumerable<IChangeable> others)
    {
        if (carrying) putDown();
        foreach (IChangeable level in levels)
        {
            if (!level.Changed && !ReferenceEquals(level, current) || level.FileName.Length == 0 || level.Unsaveable) continue;
            try { level.Write(); }
            catch (Exception) { }
            level.Changed = false;
        }
        foreach (IChangeable other in others)
        {
            if (!other.Changed) continue;
            other.Write();
            other.Changed = false;
        }
    }
}

/// <summary>Saving a picture of the game board.</summary>
public static class ScreenCapture
{
    private const string Suggested = "level.png", Filter = "PNG (*.png)|*.png|All file types|*.*", Extension = ".png";

    /// <summary>With a board, copies it and saves to the given file, or to one asked for, adding ".png" to a name without an extension (original 0x51F1F0).</summary>
    public static void Save<TPicture>(bool hasBoard, string file, Func<TPicture> copy, Func<string, string, string?> ask, Action<TPicture, string> save) where TPicture : IDisposable
    {
        if (!hasBoard) return;
        using TPicture picture = copy();
        if (file.Length > 0)
        {
            save(picture, file);
            return;
        }
        if (ask(Suggested, Filter) is not { } chosen) return;
        save(picture, Path.GetExtension(chosen).Length <= 1 ? chosen + Extension : chosen);
    }
}

/// <summary>The board's screen being resized.</summary>
public interface IResizableBoard
{
    int ViewWidth { get; }
    int ViewOffset { get; set; }
    void LayOutScreen();
    void RevalidatePosition();
    void RefreshNeighbours();
    void Recentre();
    bool DeviceRunning { get; }
    bool HasBuffer { get; }
    void ResizeBuffer();
    void RedrawBuffer();
    void Redraw();
}

/// <summary>Fitting the board to a new screen size.</summary>
public static class ScreenResize
{
    /// <summary>Keeps the middle of the view while laying out again, then resizes the drawing buffer or, if asked, only redraws (original 0x50E360).</summary>
    public static void Run(IResizableBoard? board, bool resizeBuffer, bool redraw)
    {
        if (board is null) return;
        board.ViewOffset += board.ViewWidth / 2;
        board.LayOutScreen();
        board.RevalidatePosition();
        board.ViewOffset -= board.ViewWidth / 2;
        board.RefreshNeighbours();
        board.Recentre();
        if (resizeBuffer && board.DeviceRunning && board.HasBuffer)
        {
            board.ResizeBuffer();
            board.RedrawBuffer();
        }
        else if (redraw) board.Redraw();
    }
}

/// <summary>Moving the editor from one scripted object to another by name.</summary>
public static class ScriptedChoice
{
    /// <summary>The newly named object hears "playerenters"; a left object with handlers hears "endedit". True when either has handlers, so the level counts as touched (original 0x5217B8).</summary>
    public static bool Choose<T>(ref T? current, T? named, Func<T, bool> hasHandlers, Action<T, string> raise) where T : class
    {
        T? previous = current;
        current = named;
        if (named is not null) raise(named, "playerenters");
        bool touched = false;
        if (previous is not null && !ReferenceEquals(named, previous))
        {
            touched = hasHandlers(previous);
            raise(previous, "endedit");
        }
        return touched || current is not null && hasHandlers(current);
    }
}

/// <summary>Small steps of the editor window's timers and buttons.</summary>
public static class SmallTicks
{
    /// <summary>Counts a tick and takes one off what is still pending (original 0x524294).</summary>
    public static void Count(ref int ticks, ref int pending)
    {
        ticks++;
        if (pending > 0) pending--;
    }

    /// <summary>Updates the board's screen, then shows its two buttons only while the board's flag is set (original 0x5146F0).</summary>
    public static void RefreshScreenButtons(Action update, Func<bool> flagged, Action<bool> showFirst, Action<bool> showSecond)
    {
        update();
        bool shown = flagged();
        showFirst(shown);
        showSecond(shown);
    }
}

/// <summary>Where the start file says to begin.</summary>
public sealed record StartPoint(string File, double X, double Y, bool Waiting);

/// <summary>The steps of restarting from the start file.</summary>
public interface IStartFileHost : INewBoardHost
{
    void ShowToolWindows();
    void Prepare();
    void ChooseMode(int mode);
    void SetBoardRunning(bool running);
    void PlaceOnBoard(string level, double x, double y);
    void LoadBoard();
    void OpenMidi();
    void OpenMixer();
}

/// <summary>Restarting from the start file.</summary>
public static class StartFileRestart
{
    /// <summary>Makes a new board; a waiting start leaves it idle in mode 0, otherwise the player is put at the start point in mode 2 and the game and audio begin (original 0x50E53C).</summary>
    public static void Run(IStartFileHost host, StartPoint start)
    {
        host.ShowToolWindows();
        host.Prepare();
        if (host.Closing) return;
        host.StoreState();
        host.ClearBoardData();
        string level = Path.GetFileName(start.File);
        host.MakeBoard();
        if (start.Waiting)
        {
            host.ChooseMode(0);
            host.ArrangeBars();
            host.ArrangeWindow();
            host.StartDevice();
            host.SetBoardRunning(false);
            host.HidePanel();
            return;
        }
        host.SetBoardRunning(true);
        host.PlaceOnBoard(level, start.X, start.Y);
        host.ChooseMode(2);
        host.ArrangeBars();
        host.ArrangeWindow();
        host.StartDevice();
        host.LoadBoard();
        host.OpenMidi();
        host.OpenMixer();
        host.StartTimer();
    }
}

/// <summary>The maps listed in loadgmaps.txt beside the program.</summary>
public static class StartupMaps
{
    private const string ListName = "loadgmaps.txt";

    /// <summary>Loads every listed map when the list exists (original 0x50FE90).</summary>
    public static void Load(string folder, Func<string, bool> exists, Func<string, IEnumerable<string>> read, Action<string> load)
    {
        string path = folder + ListName;
        if (!exists(path)) return;
        foreach (string name in read(path)) load(name);
    }
}

/// <summary>Putting stashed values back.</summary>
public static class StashRestore
{
    /// <summary>Moves each of the three stashed values back and empties the stash (original 0x51E9E8).</summary>
    public static void Run<TFirst, TSecond, TThird>(ref TFirst? first, ref TFirst? firstStash, ref TSecond? second, ref TSecond? secondStash, ref TThird? third, ref TThird? thirdStash)
    {
        (first, firstStash) = (firstStash, default);
        (second, secondStash) = (secondStash, default);
        (third, thirdStash) = (thirdStash, default);
    }
}

/// <summary>The side panel controls the two view radio buttons switch.</summary>
public interface IViewChoiceWindow
{
    bool RadioButton1Checked { get; }

    bool RadioButton3Checked { get; }

    bool RadioButton4Checked { get; }

    void ShowInventoryBars(bool shown);

    /// <summary>Selects the first entry of ComboBox4 and applies it (0x5217B8).</summary>
    void ResetLevelFilter();

    void HideFirstCheckBoxes();

    void ShowCheckBox3(bool visible);

    void ShowPanel1(bool visible);

    void ShowPanel3(bool visible);

    void ShowPanel5(bool visible);

    /// <summary>Original 0x5213A4.</summary>
    void RefreshPreview();

    /// <summary>Marks the view to be drawn again (offset 0x480).</summary>
    void Invalidate();
}

/// <summary>The two view radio buttons.</summary>
public static class ViewChoice
{
    /// <summary>RadioButton1Click (0x5176C4).</summary>
    public static void First(IViewChoiceWindow window)
    {
        window.ShowInventoryBars(false);
        window.ResetLevelFilter();
        window.HideFirstCheckBoxes();
        window.ShowCheckBox3(window.RadioButton3Checked);
        window.ShowPanel1(window.RadioButton1Checked);
        window.ShowPanel3(window.RadioButton4Checked);
        window.ShowPanel5(window.RadioButton3Checked);
        window.Invalidate();
        if (window.RadioButton4Checked) window.RefreshPreview();
    }

    /// <summary>RadioButton2Click (0x5177A0).</summary>
    public static void Second(IViewChoiceWindow window)
    {
        window.ShowInventoryBars(true);
        window.ResetLevelFilter();
        window.ShowPanel1(false);
        window.ShowPanel3(false);
        window.ShowPanel5(false);
        window.Invalidate();
    }
}

/// <summary>The steps of making the game window.</summary>
public interface IWindowCreation
{
    void SetNumberFormat(char separator);
    void Randomise();
    string StartFile { get; }
    string ProgramFolder { get; }
    void EnterFolder(string folder);
    void AcceptDrops();
    void SetTitle(string title);
    void InstallFont();
    void ResetState(int zoom, int palette);
    void ResetSelection();
    void ApplyOptions();
    void TakeChecksum();
    void SetScrollPage(string bar, int page);
    void MakeBoardFont(string face, int height, int width);
    void Resize(int width, int height);
    void StartNetwork();
    void WatchIdle();
    void StartTimer();
    void ShowButtons();
}

/// <summary>Making the game window.</summary>
public static class WindowCreation
{
    /// <summary>Works from the start file's folder, else the program's, then dresses the window, resets its state and starts its services (original 0x50CA60).</summary>
    public static void Run(IWindowCreation host, DelphiRandom random)
    {
        host.SetNumberFormat('.');
        host.Randomise();
        host.EnterFolder(host.StartFile.Length > 0 ? Path.GetDirectoryName(host.StartFile) + Path.DirectorySeparatorChar : host.ProgramFolder);
        host.AcceptDrops();
        host.SetTitle(WindowDisguise.Title(random, "G r a a l"));
        host.InstallFont();
        host.ResetState(1, 0x7FF);
        host.ResetSelection();
        host.ApplyOptions();
        host.TakeChecksum();
        foreach ((string bar, int page) in new[] { ("ScriptAcross", 400), ("ScriptDown", 400), ("TilesAcross", 176), ("TilesDown", 288) }) host.SetScrollPage(bar, page);
        host.MakeBoardFont("Courier New", 32, 10);
        host.Resize(640, 480);
        host.StartNetwork();
        host.WatchIdle();
        host.StartTimer();
        host.ShowButtons();
    }
}

/// <summary>The varying title and filler that keep the window and the player record from looking the same twice.</summary>
public static class WindowDisguise
{
    private const char Plain = ' ', Alike = (char)0xA0;
    private const int Pads = 5, Percent = 100, HalfOfThem = 50, FillerStart = 0x4C, FillerSize = 64, Shortest = 5, Spread = 10, FirstFiller = 0x20, FillerRange = 0x80;

    /// <summary>Pads the title with a random number of spaces and swaps about half of all spaces for ones that look alike (original 0x50CD88).</summary>
    public static string Title(DelphiRandom random, string title)
    {
        StringBuilder text = new(title);
        for (uint pad = random.Next(Pads); ; pad--)
        {
            text.Insert(0, Plain);
            if (pad == 0) break;
        }
        for (uint pad = random.Next(Pads); ; pad--)
        {
            text.Append(Plain);
            if (pad == 0) break;
        }
        for (int at = 0; at < text.Length; at++)
            if (text[at] == Plain && random.Next(Percent) < HalfOfThem) text[at] = Alike;
        return text.ToString();
    }

    /// <summary>Fills a record's 64 byte filler with five to fourteen random bytes and zeroes (original 0x50CA08).</summary>
    public static void Fill(DelphiRandom random, Span<byte> record)
    {
        int count = (int)random.Next(Spread) + Shortest;
        for (int at = 0; at < count; at++) record[FillerStart + at] = (byte)(random.Next(FillerRange) + FirstFiller);
        record.Slice(FillerStart + count, FillerSize - count).Clear();
    }
}

/// <summary>The list of window titles gathered from the desktop.</summary>
public static class WindowTitles
{
    /// <summary>Joins the titles that are not empty with commas, each cut to the 255 characters read (original 0x50CE78, 0x50CF54).</summary>
    public static string Join(IEnumerable<string> titles) => string.Join(",", titles.Where(title => title.Length > 0).Select(title => title.Length > 255 ? title[..255] : title));
}
