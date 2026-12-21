using System.Collections.Generic;
using System;

namespace Alpaxis.Forge.Engine.PlayerList;

/// <summary>The fields of a player object the list reads.</summary>
public sealed class ListedPlayer
{
    /// <summary>The name as the object stores it (offset 0x114).</summary>
    public string EncodedName { get; set; } = "";

    /// <summary>The name the buddy, ignore and mute lists are keyed by (offset 0x128).</summary>
    public string Account { get; set; } = "";

    /// <summary>Whether the player is muted (offset 0x1AD).</summary>
    public bool Muted { get; set; }

    /// <summary>Online, away or do not disturb, as chosen in the list (offset 0x144).</summary>
    public int OnlineStatus { get; set; }

    /// <summary>The name carries a staff tag (offset 0x119).</summary>
    public bool IsStaff { get; set; }

    /// <summary>Offset 0x15B.</summary>
    public bool IsIgnored { get; set; }

    /// <summary>Offset 0x15D.</summary>
    public bool IsBuddy { get; set; }

    /// <summary>What the player sent and has not been read (offset 0x174).</summary>
    public string PendingMessage { get; set; } = "";

    /// <summary>Stored private messages not yet shown (offset 0x170).</summary>
    public System.Collections.Generic.List<string> Messages { get; } = new();

    /// <summary>When it was last read (offset 0x17C).</summary>
    public uint LastMessageTime { get; set; }

    /// <summary>Returns the readable name; characters stand for bytes (0x564B64).</summary>
    public string Name => string.Create(EncodedName.Length, EncodedName, static (target, source) =>
    {
        for (int i = 0; i < source.Length; i++) target[i] = (char)(byte)(~source[i] - 7);
    });
}

/// <summary>Where the status box and the two controls under it go in the bottom panel (0x4D1D90).</summary>
public readonly record struct PanelLayout(int FirstWidth, int SecondLeft, int SecondWidth, int ComboWidth, int ControlTop, int PanelHeight)
{
    public static PanelLayout For(int panelWidth, int comboLeft, int comboHeight, int controlHeight)
    {
        int first = (panelWidth - 4) / 2, second = first + 2;
        return new PanelLayout(first, second, panelWidth - 2 - second, panelWidth - 2 - comboLeft, comboHeight, comboHeight + controlHeight + 2);
    }
}

/// <summary>The handlers of the player list window.</summary>
public sealed class PlayerListForm
{
    private const int Separators = 5, Return = 13;
    private readonly IPlayerListView view;
    private readonly IPlayerListHost host;

    public PlayerListForm(IPlayerListView view, IPlayerListHost host)
    {
        this.view = view;
        this.host = host;
        Rows = new PlayerRows(view);
    }

    public PlayerRows Rows { get; }

    /// <summary>Set once markers are switched on (offset 0x30C).</summary>
    public bool Marking { get; private set; }

    /// <summary>Set while the rows are being sorted (offset 0x30D).</summary>
    public bool Sorting { get; private set; }

    private bool Shown => view.Visible || host.KeepOrdered;

    /// <summary>Appends the five separator rows (0x4D1F50).</summary>
    public void AddSeparators()
    {
        for (int i = 0; i < Separators; i++) Rows.Items.Add(new PlayerListItem(null) { FixedGroup = i });
    }

    /// <summary>Adds a player who is not listed yet (0x4D0494).</summary>
    public void AddPlayer(ListedPlayer? player)
    {
        if (player is null || host.Suppressed || host.IsComputer(player) || Rows.IndexOf(player) >= 0) return;
        Rows.Add(new PlayerListItem(player), Shown, host.NamesFirst, host.Local);
        if (view.Visible) ShowOnlineCount();
    }

    /// <summary>Takes a player off the list (0x4D05FC).</summary>
    public void RemovePlayer(ListedPlayer? player)
    {
        if (player is null || host.Suppressed || host.IsComputer(player)) return;
        int index = Rows.IndexOf(player);
        if (index < 0) return;
        view.Delete(index);
        Rows.Items.RemoveAt(index);
        if (view.Visible) ShowOnlineCount();
    }

    /// <summary>Re-places or redraws a changed player's row (0x4D0584).</summary>
    public void PlayerChanged(ListedPlayer? player, bool redraw, bool regroup, bool resort)
    {
        if (!Shown || player is null || host.Suppressed || host.IsComputer(player)) return;
        int index = Rows.IndexOf(player);
        if (index < 0) return;
        if (regroup || resort) Place(index);
        else if (redraw && view.Visible) view.Redraw(index, index);
    }

    /// <summary>Regroups and sorts every row (0x4D03A0, 0x4D0128).</summary>
    public void Resort(bool sort)
    {
        Sorting = true;
        if (!sort || !Shown || host.Suppressed) return;
        try
        {
            foreach (PlayerListItem? item in Rows.Items) item!.Group = PlayerOrder.Group(item, host.Local);
            PlayerOrder.Sort(Rows.Items, (a, b) => PlayerOrder.Compare(a!, b!, host.NamesFirst));
            if (view.Visible) view.Invalidate();
            Sorting = false;
        }
        catch (Exception)
        {
        }
    }

    /// <summary>The players of the selected rows (0x4D07EC).</summary>
    public List<ListedPlayer> SelectedPlayers()
    {
        List<ListedPlayer> players = new();
        foreach (PlayerListItem item in SelectedRows())
        {
            if (item.Player is { } player) players.Add(player);
        }
        return players;
    }

    /// <summary>Fills, sorts and lays out the window as it appears (0x4D0714).</summary>
    public PanelLayout Showing(int panelWidth, int comboLeft, int comboHeight, int buttonHeight)
    {
        view.SetItemCount(Rows.Items.Count);
        Resort(true);
        ListResized();
        ShowOnlineCount();
        return PanelLayout.For(panelWidth, comboLeft, comboHeight, buttonHeight);
    }

    /// <summary>Opens or focuses a message window for the selection (0x4D0874).</summary>
    public void Message()
    {
        if (view.SelectedIndex < 0) return;
        List<ListedPlayer> players = SelectedPlayers();
        string joined = "";
        foreach (ListedPlayer player in players) joined += host.Identifier(player);
        int half = joined.Length / 2;
        string identifiers = new string(new[] { (char)(byte)((half >> 7) + 0x20), (char)((half & 0x7F) + 0x20) }) + joined;
        if (host.FocusMessage(identifiers)) return;
        ListedPlayer? first = players.Count > 0 ? players[0] : null;
        if (identifiers.Length > 4) host.OpenMessage(identifiers, null, "to selected");
        else if (first is not null) host.OpenMessage(identifiers, first, first.Name);
    }

    /// <summary>Shows what a player sent and puts the row back in its place (0x4D0BF8).</summary>
    public void ReadPending(ListedPlayer? player)
    {
        if (player is null) return;
        host.ShowPending(player);
        player.PendingMessage = "";
        player.LastMessageTime = host.Now();
        PlayerChanged(player, false, false, true);
    }

    /// <summary>A double click reads what the player sent, or writes to them (0x4D0C38).</summary>
    public void DoubleClick()
    {
        int index = view.ItemAtCursor();
        if (PlayerAt(index) is not { } player) return;
        view.Select(index);
        if (player.PendingMessage.Length > 0) ReadPending(player);
        else Message();
    }

    /// <summary>Enter does the same for the selected row (0x4D1A48).</summary>
    public void KeyDown(int key)
    {
        if (key != Return) return;
        int index = view.SelectedIndex;
        if (index < 0 || index >= Rows.Items.Count) return;
        if (Rows.Items[index]?.Player is { PendingMessage.Length: > 0 } player)
        {
            view.SetImage(index, 0);
            ReadPending(player);
        }
        else Message();
    }

    /// <summary>Switches the markers of players with something pending, or already marked (0x4D0CFC).</summary>
    public void ToggleMarkers()
    {
        Marking = !Marking;
        if (Sorting) Resort(true);
        if (!view.Visible) return;
        int first = -1, last = -1;
        for (int i = 0; i < Rows.Items.Count; i++)
        {
            if (Rows.Items[i] is not { Player: { } player } item || (player.PendingMessage.Length == 0 && !item.Marked)) continue;
            item.Marked = !item.Marked;
            if (first < 0 || first > i) first = i;
            if (i > last) last = i;
        }
        if (first >= 0) view.Redraw(first, last);
    }

    /// <summary>A right press selects the row, ticks what the whole selection shares and opens the menu (0x4D0AB4).</summary>
    public void MouseDown(bool right, int x, int y)
    {
        if (!right) return;
        int index = view.ItemAt(x, y);
        if (index < 0) return;
        view.Select(index);
        List<ListedPlayer> players = SelectedPlayers();
        if (players.Count == 0) return;
        view.SetChecked(PlayerMenu.Ignore, players.TrueForAll(p => p.IsIgnored));
        view.SetChecked(PlayerMenu.Buddy, players.TrueForAll(p => p.IsBuddy));
        view.SetChecked(PlayerMenu.Mute, players.TrueForAll(p => p.Muted));
        view.ShowMenu(x, y);
    }

    /// <summary>Ignores or stops ignoring the selection (0x4D12A4).</summary>
    public void ToggleIgnore()
    {
        if (view.SelectedIndex < 0) return;
        view.SetChecked(PlayerMenu.Ignore, !view.IsChecked(PlayerMenu.Ignore));
        bool ignoredChanged = false, buddiesChanged = false;
        foreach (PlayerListItem item in SelectedRows())
        {
            if (item.Player is not { } player) continue;
            player.IsIgnored = view.IsChecked(PlayerMenu.Ignore);
            player.IsBuddy = false;
            int index = host.Ignored.IndexOf(Lower(player.Account));
            if (player.IsIgnored)
            {
                host.Silence(player);
                player.PendingMessage = "";
                if (index < 0)
                {
                    host.Ignored.Add(Lower(player.Account));
                    ignoredChanged = true;
                }
                int buddy = host.Buddies.IndexOf(Lower(player.Account));
                if (buddy >= 0)
                {
                    host.Buddies.Delete(buddy);
                    buddiesChanged = true;
                }
                host.DiscardFile(player);
            }
            else if (index >= 0)
            {
                host.Ignored.Delete(index);
                ignoredChanged = true;
            }
            Place(Rows.Items.IndexOf(item));
        }
        if (ignoredChanged) host.Ignored.Save();
        if (buddiesChanged) host.Buddies.Save();
    }

    /// <summary>Makes the selection buddies, or stops that (0x4D1B74).</summary>
    public void ToggleBuddy()
    {
        if (view.SelectedIndex < 0) return;
        view.SetChecked(PlayerMenu.Buddy, !view.IsChecked(PlayerMenu.Buddy));
        bool buddiesChanged = false, ignoredChanged = false;
        foreach (PlayerListItem item in SelectedRows())
        {
            if (item.Player is not { } player) continue;
            player.IsBuddy = view.IsChecked(PlayerMenu.Buddy);
            player.IsIgnored = false;
            int index = host.Buddies.IndexOf(Lower(player.Account));
            if (player.IsBuddy)
            {
                if (index < 0)
                {
                    host.Buddies.Add(Lower(player.Account));
                    buddiesChanged = true;
                }
                int ignored = host.Ignored.IndexOf(Lower(player.Account));
                if (ignored >= 0)
                {
                    host.Ignored.Delete(ignored);
                    ignoredChanged = true;
                }
            }
            else if (index >= 0)
            {
                host.Buddies.Delete(index);
                buddiesChanged = true;
            }
            Place(Rows.Items.IndexOf(item));
        }
        if (buddiesChanged) host.Buddies.Save();
        if (ignoredChanged) host.Ignored.Save();
    }

    /// <summary>Mutes or unmutes the selection (0x4D2898, 0x5668B4).</summary>
    public void ToggleMute()
    {
        if (view.SelectedIndex < 0) return;
        view.SetChecked(PlayerMenu.Mute, !view.IsChecked(PlayerMenu.Mute));
        bool changed = false;
        foreach (PlayerListItem item in SelectedRows())
        {
            if (item.Player is not { } player) continue;
            bool muted = view.IsChecked(PlayerMenu.Mute);
            if (player.Muted != muted)
            {
                player.Muted = muted;
                host.MuteChanged(player);
            }
            int index = host.Muted.IndexOf(Lower(player.Account));
            if (player.Muted && index < 0) host.Muted.Add(Lower(player.Account));
            else if (!player.Muted && index >= 0) host.Muted.Delete(index);
            else continue;
            changed = true;
        }
        if (changed) host.Muted.Save();
    }

    /// <summary>Shows the history of the first selected player (0x4D1AE0).</summary>
    public void History()
    {
        if (view.SelectedIndex < 0) return;
        if (SelectedPlayers() is { Count: > 0 } players) host.ShowHistory(players[0]);
    }

    /// <summary>Shows and asks for the profile of the first selected player (0x4D1E78).</summary>
    public void Profile()
    {
        if (view.SelectedIndex < 0 || SelectedPlayers() is not { Count: > 0 } players) return;
        if (host.ShowProfile(players[0])) host.RequestProfile(players[0].Account);
    }

    /// <summary>The first row from <paramref name="start"/>, wrapping, whose name begins with the text, or -1 (0x4D1F78).</summary>
    public int Find(string text, int start)
    {
        string wanted = Lower(text);
        for (int i = 0; i < Rows.Items.Count; i++)
        {
            int index = (start + i) % Rows.Items.Count;
            if (wanted.Length > 0 && Rows.Items[index]?.Player is { } player && Lower(player.Name).StartsWith(wanted, StringComparison.Ordinal)) return index;
        }
        return -1;
    }

    /// <summary>The status chosen in the box (global 0x590DC4).</summary>
    public int ChosenStatus { get; private set; }

    /// <summary>The status box keeps the choice and gives it to the local player (0x4D24F4).</summary>
    public void StatusChosen(int index)
    {
        ChosenStatus = index;
        if (host.Local is { } local) local.OnlineStatus = index;
    }

    /// <summary>The height of a status box item (0x4D2630).</summary>
    public static int StatusItemHeight => 16;

    /// <summary>Keeps the one column as wide as the list (0x4D1968).</summary>
    public void ListResized() => view.SetColumnWidth(view.ListClientWidth);

    private void Place(int index) => Rows.Place(index, Shown, view.Visible, host.NamesFirst, host.Local);

    private void ShowOnlineCount() => view.SetOnlineText($"--- {Rows.Items.Count - Separators} online ---");

    private ListedPlayer? PlayerAt(int index) => index >= 0 && index < Rows.Items.Count ? Rows.Items[index]?.Player : null;

    private List<PlayerListItem> SelectedRows()
    {
        List<PlayerListItem> rows = new();
        for (int i = 0; i < view.Count; i++)
        {
            if (view.IsSelected(i) && i < Rows.Items.Count && Rows.Items[i] is { } item) rows.Add(item);
        }
        return rows;
    }

    private static string Lower(string text) => string.Create(text.Length, text, static (target, source) =>
    {
        for (int i = 0; i < source.Length; i++) target[i] = source[i] is >= 'A' and <= 'Z' ? (char)(source[i] + 32) : source[i];
    });
}

/// <summary>One row of the player list (0x4CFCD4).</summary>
public sealed class PlayerListItem
{
    public PlayerListItem(ListedPlayer? player) => Player = player;

    public ListedPlayer? Player { get; }

    /// <summary>When not negative, decides the group alone (offset 4).</summary>
    public int FixedGroup { get; set; } = -1;

    /// <summary>Set while the row's marker is toggled on (offset 0x10).</summary>
    public bool Marked { get; set; }

    /// <summary>The rows are ordered by this first (offset 0xC).</summary>
    public int Group { get; set; }
}

/// <summary>The check boxes of the list's context menu.</summary>
public enum PlayerMenu
{
    Ignore,
    Buddy,
    Mute,
}

/// <summary>What a platform's player list window does.</summary>
public interface IPlayerListView : IPlayerRowView
{
    /// <summary>Whether the window itself is showing.</summary>
    bool Visible { get; }

    int Count { get; }

    /// <summary>The index of the selected item, or -1 when none is.</summary>
    int SelectedIndex { get; }

    bool IsSelected(int index);

    void Select(int index);

    void SetImage(int index, int image);

    /// <summary>The item under a point of the list, or -1.</summary>
    int ItemAt(int x, int y);

    /// <summary>The item under the mouse pointer, or -1.</summary>
    int ItemAtCursor();

    void Redraw(int first, int last);

    void Invalidate();

    void SetItemCount(int count);

    void SetOnlineText(string text);

    bool IsChecked(PlayerMenu menu);

    void SetChecked(PlayerMenu menu, bool value);

    /// <summary>Opens the context menu at a point of the list.</summary>
    void ShowMenu(int x, int y);

    int ListClientWidth { get; }

    void SetColumnWidth(int width);
}

/// <summary>The saved account names of one kind.</summary>
public interface INameList
{
    int IndexOf(string name);

    void Add(string name);

    void Delete(int index);

    void Save();
}

/// <summary>What the player list needs from the rest of the client.</summary>
public interface IPlayerListHost
{
    ListedPlayer? Local { get; }

    bool NamesFirst { get; }

    /// <summary>While set, players are neither added, removed nor updated (global 0x592AA0).</summary>
    bool Suppressed { get; }

    /// <summary>Keeps the rows ordered while the window is hidden (global 0x5930E0).</summary>
    bool KeepOrdered { get; }

    INameList Ignored { get; }

    INameList Buddies { get; }

    INameList Muted { get; }

    /// <summary>Whether the object is of the computer player class.</summary>
    bool IsComputer(ListedPlayer player);

    /// <summary>The identifier a message window is keyed by (0x5644FC).</summary>
    string Identifier(ListedPlayer player);

    /// <summary>Brings the message window with these identifiers forward, if one is open.</summary>
    bool FocusMessage(string identifiers);

    void OpenMessage(string identifiers, ListedPlayer? player, string caption);

    /// <summary>Opens the window showing what the player sent.</summary>
    void ShowPending(ListedPlayer player);

    uint Now();

    /// <summary>Clears what is held for a newly ignored player (offset 0x170).</summary>
    void Silence(ListedPlayer player);

    /// <summary>Deletes the file kept for a newly ignored player (0x565458).</summary>
    void DiscardFile(ListedPlayer player);

    void MuteChanged(ListedPlayer player);

    void ShowHistory(ListedPlayer player);

    /// <summary>Shows the profile window; false when there is none.</summary>
    bool ShowProfile(ListedPlayer player);

    void RequestProfile(string account);
}

/// <summary>How the player list groups and orders its rows.</summary>
public static class PlayerOrder
{
    private const int NoGroup = 10;

    /// <summary>The group of a row, seen by the local player (0x4CFD0C).</summary>
    public static int Group(PlayerListItem? item, ListedPlayer? local)
    {
        if (item is null) return NoGroup;
        if (item.FixedGroup >= 0) return item.FixedGroup << 2;
        ListedPlayer? player = item.Player;
        if (player is null) return NoGroup;
        int group = !player.IsIgnored && player.IsStaff ? 2
            : player.IsBuddy ? 6
            : player.IsIgnored ? 18
            : local is not null && SharesTag(local.Name, player.Name) ? NoGroup
            : 14;
        return player.PendingMessage.Length > 0 ? group : group + 1;
    }

    /// <summary>Whether the other name contains the first name's parenthesised tag (0x543DA8).</summary>
    public static bool SharesTag(string name, string other)
    {
        int open = name.IndexOf('(');
        if (open < 0) return false;
        int close = name.IndexOf(')', open);
        return close - open >= 2 && other.Contains(name[open..(close + 1)], StringComparison.Ordinal);
    }

    /// <summary>Compares names ignoring the case of ASCII letters (0x4CFE0C).</summary>
    public static int CompareNames(ListedPlayer first, ListedPlayer second) => CompareNames(first.Name, second.Name);

    /// <summary>Compares two names with only A to Z lowered, character by character (0x4CFE0C).</summary>
    public static int CompareNames(string first, string second) => Math.Sign(string.CompareOrdinal(Lower(first), Lower(second)));

    /// <summary>Puts the larger number first (0x4CFED4).</summary>
    public static int CompareMessageTimes(ListedPlayer first, ListedPlayer second) => second.LastMessageTime.CompareTo(first.LastMessageTime);

    /// <summary>Orders by group, then by name and number in the chosen precedence (0x4CFF34).</summary>
    public static int Compare(PlayerListItem first, PlayerListItem second, bool namesFirst)
    {
        if (first.Group != second.Group) return unchecked(first.Group - second.Group);
        if (first.Player is not { } a || second.Player is not { } b) return 0;
        int result = namesFirst ? CompareNames(a, b) : Math.Sign(CompareMessageTimes(a, b));
        if (result != 0) return result;
        return namesFirst ? Math.Sign(CompareMessageTimes(a, b)) : CompareNames(a, b);
    }

    /// <summary>The merge sort of the rows, taking the left row on ties (0x4CFF9C).</summary>
    public static void Sort<T>(List<T> rows, Comparison<T> compare)
    {
        int half = rows.Count / 2;
        List<T> left = rows.GetRange(0, half), right = rows.GetRange(half, rows.Count - half);
        if (left.Count > 1) Sort(left, compare);
        if (right.Count > 1) Sort(right, compare);
        rows.Clear();
        int i = 0, j = 0;
        while (i < left.Count && j < right.Count) rows.Add(compare(left[i], right[j]) > 0 ? right[j++] : left[i++]);
        rows.AddRange(left.GetRange(i, left.Count - i));
        rows.AddRange(right.GetRange(j, right.Count - j));
    }

    private static string Lower(string text) => string.Create(text.Length, text, static (target, source) =>
    {
        for (int i = 0; i < source.Length; i++) target[i] = source[i] is >= 'A' and <= 'Z' ? (char)(source[i] + 32) : source[i];
    });
}

/// <summary>What a player row shows of its player.</summary>
public sealed record RowPlayer(string Name, string Message, bool Marked, bool Flashing);

/// <summary>The drawing calls of a player list row.</summary>
public interface IPlayerRowCanvas
{
    int TextWidth(string text);
    void Fill(int background, int ink);
    void Line(int color, int fromX, int toX, int y);
    void Text(int x, int y, string text);
    void MessageIcon(int x, int y, int sourceX, int sourceY);
    void StatusIcon(int x, int y);
    void DottedOutline((int X, int Y)[] points);
}

/// <summary>Drawing a row of the player list.</summary>
public static class PlayerRowDrawing
{
    private const int Highlight = unchecked((int)0x8000000D), HighlightText = unchecked((int)0x8000000E), WindowText = unchecked((int)0x80000008), Shadow = unchecked((int)0x80000010), Light = unchecked((int)0x80000014), FocusPen = unchecked((int)0x80000012), MarkedSelected = 0xFFC0FF, MarkedInk = 0x0000FF;
    private static readonly string[] Groups = { "GPs", "Buddies", "Guild", "Normal", "Ignore" };

    /// <summary>A group number from 0 to 4 draws a ruled, centred heading; otherwise the player's name with a message or status icon (original 0x4D14E4).</summary>
    public static void Row(IPlayerRowCanvas canvas, int group, RowPlayer? player, bool showMessages, bool selected, bool focused, int listColor, int left, int top, int right, int bottom)
    {
        bool heading = group >= 0 && group < Groups.Length;
        string text = heading ? Groups[group] : player?.Name ?? "";
        bool waiting = !heading && player is not null && player.Message.Length > 0 && showMessages;
        if (player is not null && selected) canvas.Fill(Highlight, player.Marked ? MarkedSelected : HighlightText);
        else canvas.Fill(listColor, player is { Marked: true } ? MarkedInk : WindowText);
        int x = (left + 24) & ~1;
        if (heading)
        {
            canvas.Line(Shadow, left, right, top + 8);
            canvas.Line(Light, left, right, top + 9);
            int half = canvas.TextWidth(text) / 2, middle = (left + right) / 2;
            (left, right) = (middle - half - 2, middle + half + 2);
            x = left + 2;
        }
        canvas.Text(x, top + 1, text);
        int icon = (left + 4) & ~1;
        if (waiting)
        {
            (int sourceX, int sourceY) = player!.Flashing || player.Message.StartsWith("\"Mass message:\"", StringComparison.Ordinal) ? (0x9E, player.Flashing ? 16 : 0) : player.Message.StartsWith("\"Guild message:\"", StringComparison.Ordinal) ? (0xAE, 0) : (0x8E, 16);
            canvas.MessageIcon(icon, top + 1, sourceX, sourceY);
        }
        else if (!heading && player is not null) canvas.StatusIcon(icon, top + 1);
        if (player is not null && focused) canvas.DottedOutline(new[] { (left, top), (right - 1, top), (right - 1, bottom - 1), (left, bottom - 1), (left, top) });
    }
}

/// <summary>The visible list that follows the ordered rows.</summary>
public interface IPlayerRowView
{
    void Insert(int index);

    void Add();

    /// <summary>Moves a row, keeping whether it is selected.</summary>
    void Move(int from, int to);

    void Delete(int index);
}

/// <summary>The rows behind the player list.</summary>
public sealed class PlayerRows
{
    private readonly IPlayerRowView view;

    public PlayerRows(IPlayerRowView view) => this.view = view;

    public List<PlayerListItem?> Items { get; } = new();

    /// <summary>Adds a row; when ordering is on, at its sorted place and with a matching view row (0x4D0134).</summary>
    public void Add(PlayerListItem item, bool ordered, bool namesFirst, ListedPlayer? local)
    {
        if (!ordered)
        {
            Items.Add(item);
            return;
        }
        item.Group = PlayerOrder.Group(item, local);
        for (int i = 0; i < Items.Count; i++)
        {
            if (PlayerOrder.Compare(item, Items[i]!, namesFirst) > 0) continue;
            Items.Insert(i, item);
            view.Insert(i);
            return;
        }
        Items.Add(item);
        view.Add();
    }

    /// <summary>Regroups the row at <paramref name="index"/> and, when shown, moves it to its sorted place (0x4D0220, 0x4D0250).</summary>
    public void Place(int index, bool shown, bool visible, bool namesFirst, ListedPlayer? local)
    {
        if (index < 0 || index >= Items.Count || Items[index] is not { } item) return;
        item.Group = PlayerOrder.Group(item, local);
        if (!shown) return;
        int target = 0;
        while (target < Items.Count && (Items[target] == item || PlayerOrder.Compare(item, Items[target]!, namesFirst) > 0)) target++;
        if (target > index) target--;
        if (target == index) return;
        Items.RemoveAt(index);
        Items.Insert(target, item);
        if (visible) view.Move(index, target);
    }

    /// <summary>The first row of the player, or -1 (0x4D0454).</summary>
    public int IndexOf(ListedPlayer? player)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i] is { } item && item.Player == player) return i;
        }
        return -1;
    }
}

/// <summary>Repainting a range of player list rows.</summary>
public static class RowRepaint
{
    /// <summary>With a top item, draws the rows of the range that are in view (original 0x4D252C).</summary>
    public static void Range(int? top, int visible, int from, int to, Action<int> draw)
    {
        if (top is not { } first) return;
        for (int row = Math.Max(from, first), last = Math.Min(to, first + visible); row <= last; row++) draw(row);
    }
}

/// <summary>Drawing a row of the status choice box.</summary>
public static class StatusChoiceDrawing
{
    private const int TextIndent = 24, IconIndent = 4;

    /// <summary>Writes the status name, translated when it is a known one, with its icon before it, and a dotted outline when focused (original 0x4D2640).</summary>
    public static void Row(string name, int index, int left, int top, int right, int bottom, bool focused, IReadOnlyList<(string Name, string Translation)> translations, Action<int, int, string> text, Action<int, int, int> icon, Action<(int X, int Y)[]> dottedOutline)
    {
        string shown = name;
        foreach ((string known, string translation) in translations)
        {
            if (!string.Equals(name, known, StringComparison.OrdinalIgnoreCase)) continue;
            shown = translation;
            break;
        }
        text((left + TextIndent) & ~1, top + 1, shown);
        icon(index, (left + IconIndent) & ~1, top + 1);
        if (focused) dottedOutline(new[] { (left, top), (right - 1, top), (right - 1, bottom - 1), (left, bottom - 1), (left, top) });
    }
}

/// <summary>The tag filter a message passes before its HTML view (original 0x4CBEA0 area, tag table 0x590C9C).</summary>
public static class MessageHtml
{
    private static readonly string[] Tags = { "IMG", "A", "B", "BODY", "BIG", "BLOCKQUOTE", "BR", "CAPTION", "CENTER", "CODE", "DEV", "FONT", "FORM", "H1", "H2", "H3", "H4", "H5", "H6", "HR", "HTML", "I", "INPUT", "LI", "MARQUEE", "OL", "OPTION", "P", "PRE", "SELECT", "SMALL", "SPAN", "STRIKE", "STYLE", "SUB", "SUP", "TABLE", "TBODY", "TD", "TEXTAREA", "TFOOT", "TH", "THEAD", "TR", "TT", "U", "UL" };

    private static readonly string[] Prefixes = { "http://", "www." };

    /// <summary>Where a pattern first appears outside tags, or -1 (original 0x4CB710).</summary>
    private static int Find(string pattern, string text)
    {
        int offset = 0;
        while (true)
        {
            int found = text.IndexOf(pattern, StringComparison.Ordinal), tag = text.IndexOf('<');
            if (tag < 0 || tag >= found) return found >= 0 ? found + offset : -1;
            offset += tag;
            text = text[tag..];
            int end = text.IndexOf('>');
            if (end < 0) return -1;
            text = text[(end + 1)..];
            offset += end + 1;
        }
    }

    /// <summary>Makes each web address outside tags a link opening a new window, shown without its http:// (original 0x4CB830).</summary>
    public static string Link(string text)
    {
        string result = "", rest = text;
        while (true)
        {
            int start = rest.Length;
            foreach (string prefix in Prefixes) if (Find(prefix, rest) is >= 0 and var at && at < start) start = at;
            if (start >= rest.Length) return result + rest;
            result += rest[..start];
            rest = rest[start..];
            if (!rest.StartsWith("http://", StringComparison.Ordinal)) rest = "http://" + rest;
            int end = rest.IndexOfAny(",;!\"(){[]}<> ".ToCharArray());
            if (end < 0) end = rest.Length;
            string address = rest[..end];
            rest = rest[end..];
            result += "<a href=\"" + address + "\" target=_blank>" + address[7..] + "</a>";
        }
    }

    /// <summary>The smilies of smiliesdef.txt lines "text,file": the trimmed text and the found path of the trimmed file; lines without a comma are skipped (original 0x4CAE9C).</summary>
    public static List<(string Text, string File)> Smilies(IEnumerable<string> lines, Func<string, string> path)
    {
        List<(string Text, string File)> smilies = new();
        foreach (string line in lines)
            if (line.IndexOf(',') is > 0 and var comma) smilies.Add((line[..comma].Trim(), path(line[(comma + 1)..].Trim())));
        return smilies;
    }

    /// <summary>Puts each smiley's picture in place of its text, the earliest first (original 0x4CBA84).</summary>
    public static string Pictures(string text, IReadOnlyList<(string Text, string File)> smilies)
    {
        string result = "", rest = text;
        while (true)
        {
            int start = rest.Length, width = 0;
            string file = "";
            foreach ((string shown, string picture) in smilies)
                if (shown.Length > 0 && rest.IndexOf(shown, StringComparison.Ordinal) is >= 0 and var at && at < start) (start, width, file) = (at, shown.Length, picture);
            if (file.Length == 0) return result + rest;
            result += rest[..start] + "<img src=\"file://" + file + "\">";
            rest = rest[(start + width)..];
        }
    }

    /// <summary>The page the message view is written: the lines linked, filtered and given smilies, each ended by a break, in the game font (original 0x4CC278).</summary>
    public static string Page(IEnumerable<string> lines, string font, bool images, IReadOnlyList<(string Text, string File)> smilies)
    {
        string page = "<font face=\"" + font + "\">\n";
        foreach (string line in lines) page += Pictures(Filter(Link(line), images), smilies) + "<br>\n";
        return page + "</font>\n";
    }

    /// <summary>Keeps the text and the listed tags (IMG only when images are allowed); an unclosed tag drops the rest and an unlisted one ends the text there.</summary>
    public static string Filter(string text, bool images)
    {
        string result = "", rest = text;
        while (rest.Length > 0)
        {
            int open = rest.IndexOf('<');
            if (open < 0) return result + rest;
            result += rest[..open];
            rest = rest[(open + 1)..];
            int close = rest.IndexOf('>');
            if (close < 0) return result;
            string tag = rest[..close].Trim(), name = tag.ToUpperInvariant();
            rest = rest[(close + 1)..];
            int space = name.IndexOf(' ');
            if (space > 0) name = name[..space];
            bool kept = false;
            for (int at = images ? 0 : 1; at < Tags.Length && !kept; at++) kept = name == Tags[at] || name == "/" + Tags[at];
            if (!kept) return result;
            result += "<" + tag + ">";
        }
        return result;
    }
}
