using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using RollCall.Core;

namespace RollCall.UI;

public enum Source
{
    FreeCompany,
    Friends,
    Linkshell,
    Duty,
    Names,
    Search,
}

public sealed class MainView(Kit kit, RollCallController app, Action close, Action chooseFile)
{
    private const float SideWidth = 270;
    private const float RowHeight = 48;
    private const uint JobIcons = 62100;

    private static readonly (GroupBy Value, string Label)[] Groups =
    [
        (GroupBy.None, "Everyone"),
        (GroupBy.Status, "Status"),
        (GroupBy.FreeCompany, "FC"),
        (GroupBy.FcHouse, "FC house"),
        (GroupBy.Zone, "Zone"),
        (GroupBy.CurrentWorld, "World"),
        (GroupBy.Job, "Job"),
    ];

    private static readonly string[] GroupLabels = Groups.Select(g => g.Label).ToArray();
    private static readonly string[] SpeedLabels = ["Careful", "Fast", "Fastest"];
    private static readonly string[] Columns = ["PLAYER", "FREE COMPANY", "FC HOUSE", "WHERE THEY ARE", "STATUS"];

    private readonly HashSet<string> closed = [];
    private string link = "";
    private string names = "";
    private string searchText = "";
    private string filter = "";
    private int sort;
    private bool descending;
    private Player? removed;

    public Source Source { get; set; }

    /// <summary>Only a small bar with the progress is shown. Searches go on.</summary>
    public bool Minimized { get; set; }

    public static Vector2 MinimizedSize => new(330, 58);

    public void Draw()
    {
        if (Minimized)
        {
            DrawMinimized();
            return;
        }

        var origin = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var side = Theme.S(SideWidth);
        ImGui.GetWindowDrawList().AddRectFilled(origin + Vector2.One, origin + new Vector2(side, size.Y - 1), Theme.U32(Theme.Side), Theme.S(13), ImDrawFlags.RoundCornersLeft);

        var pad = Theme.S(18);
        Panel("side", origin + new Vector2(pad, pad), new Vector2(side - (pad * 2), size.Y - (pad * 2)), DrawSide);
        Panel("main", origin + new Vector2(side + pad, pad), new Vector2(size.X - side - (pad * 2), size.Y - (pad * 2)), DrawMain);
    }

    private void DrawMinimized()
    {
        var draw = ImGui.GetWindowDrawList();
        var min = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var middle = min.Y + (size.Y / 2);
        var badge = Theme.S(34);
        var corner = new Vector2(min.X + Theme.S(12), middle - (badge / 2));
        draw.AddRectFilled(corner, corner + new Vector2(badge), Theme.U32(Theme.Violet), Theme.S(10));
        kit.DrawIcon(draw, FontAwesomeIcon.Users, corner + new Vector2(badge / 2), Theme.OnViolet);

        var button = Theme.S(34);
        var left = corner.X + badge + Theme.S(12);
        var room = min.X + size.X - Theme.S(10) - (button * 2) - Theme.S(8) - left;
        var queue = app.Queue;
        var players = app.Roster.Players;
        var line = ImGui.GetTextLineHeight();
        if (queue.IsRunning && queue.Total > 0)
        {
            var done = Math.Max(0, queue.Total - queue.Remaining);
            draw.AddText(new Vector2(left, middle - line - Theme.S(1)), Theme.U32(Theme.Text), Kit.Fit($"{done} of {queue.Total} looked up", room));
            Kit.Bar(draw, new Vector2(left, middle + Theme.S(7)), new Vector2(room, Theme.S(4)), (float)done / queue.Total, Theme.Violet);
        }
        else
        {
            var online = players.Count(p => p.Status == LookupStatus.Found);
            draw.AddText(new Vector2(left, middle - line), Theme.U32(Theme.Text), "RollCall");
            draw.AddText(new Vector2(left, middle), Theme.U32(Theme.Faint), Kit.Fit($"{players.Count} players, {online} online", room));
        }

        ImGui.SetCursorScreenPos(new Vector2(min.X + size.X - Theme.S(10) - (button * 2), middle - (button / 2)));
        if (kit.IconButton("restore", FontAwesomeIcon.WindowMaximize, "Open the full window"))
            Minimized = false;
        ImGui.SameLine(0, 0);
        if (kit.IconButton("close", FontAwesomeIcon.Times, "Close"))
            close();
    }

    private static void Panel(string id, Vector2 position, Vector2 size, Action draw, ImGuiWindowFlags flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        ImGui.SetCursorScreenPos(position);
        if (ImGui.BeginChild(id, size, false, flags))
            draw();
        ImGui.EndChild();
    }

    // ---------------------------------------------------------------- left: where players come from

    private void DrawSide()
    {
        var draw = ImGui.GetWindowDrawList();
        var min = ImGui.GetCursorScreenPos();
        var badge = Theme.S(38);
        draw.AddRectFilled(min, min + new Vector2(badge), Theme.U32(Theme.Violet), Theme.S(11));
        kit.DrawIcon(draw, FontAwesomeIcon.Users, min + new Vector2(badge / 2), Theme.OnViolet);
        kit.DrawTitle(draw, min + new Vector2(badge + Theme.S(12), (badge - kit.TitleSize("RollCall").Y) / 2), "RollCall", Theme.Text);
        ImGui.Dummy(new Vector2(1, badge + Theme.S(12)));

        Heading("ADD PLAYERS");
        using (new StyleScope().Var(ImGuiStyleVar.ItemSpacing, Theme.S(8, 2)))
        {
            Nav(Source.FreeCompany, FontAwesomeIcon.Flag, "Free company");
            Nav(Source.Friends, FontAwesomeIcon.UserFriends, "Friends");
            Nav(Source.Linkshell, FontAwesomeIcon.Link, "Linkshell");
            Nav(Source.Duty, FontAwesomeIcon.Dungeon, "Duty");
            Nav(Source.Names, FontAwesomeIcon.List, "List of names");
            Nav(Source.Search, FontAwesomeIcon.Search, "Player search");
        }

        ImGui.Dummy(new Vector2(1, Theme.S(6)));
        DrawSource();

        var bottom = Theme.S(126);
        ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), ImGui.GetWindowHeight() - bottom));
        Heading("SEARCH SPEED");
        var speed = Kit.Segments("speed", SpeedLabels, (int)app.Config.Speed, ImGui.GetContentRegionAvail().X);
        if (speed != (int)app.Config.Speed)
        {
            app.Config.Speed = (SearchSpeed)speed;
            app.SaveConfig();
        }

        ImGui.Dummy(new Vector2(1, Theme.S(4)));
        var houses = app.Config.FindHouses;
        if (Kit.Switch("houses", "Find FC houses", ref houses))
        {
            app.Config.FindHouses = houses;
            app.SaveConfig();
        }

        Kit.Tooltip("Looks up each player's free company and its address on the Lodestone. Works for offline players too.");
    }

    private void Nav(Source source, FontAwesomeIcon icon, string label)
    {
        if (kit.NavItem($"nav{source}", icon, label, Source == source))
            Source = source;
    }

    private static void Heading(string text)
    {
        Kit.Text(text, Theme.Faint);
    }

    private void DrawSource()
    {
        var width = ImGui.GetContentRegionAvail().X;
        switch (Source)
        {
            case Source.FreeCompany:
                Kit.Wrapped("Paste the Lodestone link of any free company.", Theme.Muted);
                ImGui.SetNextItemWidth(width);
                ImGui.InputTextWithHint("##link", "Lodestone link", ref link, 300);
                if (kit.Button("addFc", FontAwesomeIcon.Plus, app.IsDownloading ? "Loading..." : "Add members", width, enabled: !app.IsDownloading && link.Trim().Length > 0))
                    app.AddFreeCompany(link);
                if (kit.Button("addOwn", FontAwesomeIcon.Home, "Add my own FC", width))
                    app.AddLoaded(LoadedList.FreeCompany, "your free company's member list");
                break;

            case Source.Friends:
                app.WatchFriends = true;
                Kit.Wrapped(
                    app.IsFriendWindowOpen ? "Copied from the game's friend list. It stays up to date while that window is open." : "Open the friend list in the game. It is copied here by itself.",
                    Theme.Muted);
                if (kit.Button("addFriends", FontAwesomeIcon.SyncAlt, "Copy again", width, enabled: app.IsFriendWindowOpen))
                    app.AddFriends();
                break;

            case Source.Linkshell:
                Kit.Wrapped("Open the linkshell's member list in the game first.", Theme.Muted);
                if (kit.Button("addLs", FontAwesomeIcon.Plus, "Add linkshell", width))
                    app.AddLoaded(LoadedList.Linkshell, "a linkshell's member list");
                if (kit.Button("addCwls", FontAwesomeIcon.Globe, "Add cross-world", width))
                    app.AddLoaded(LoadedList.CrossWorldLinkshell, "a cross-world linkshell's member list");
                break;

            case Source.Duty:
                if (app.Duty is { } duty)
                {
                    Kit.Wrapped(duty.Name, Theme.Text);
                    Kit.Text(duty.Players.Count == 1 ? "1 player here" : $"{duty.Players.Count} players here", Theme.Muted);
                }
                else
                {
                    Kit.Wrapped("You are not in a duty. PvP is left out.", Theme.Muted);
                }

                if (kit.Button("addDuty", FontAwesomeIcon.Plus, "Add everyone here", width, enabled: app.Duty != null))
                    app.AddDuty();
                var collect = app.Config.CollectDuty;
                if (Kit.Switch("collectDuty", "Add automatically", ref collect))
                {
                    app.Config.CollectDuty = collect;
                    app.SaveConfig();
                }

                Kit.Tooltip("Adds your party, your alliance and everyone else in view as soon as you enter a duty.");
                break;

            case Source.Names:
                Kit.Wrapped("One per line. Add @World if you know it.", Theme.Muted);
                ImGui.InputTextMultiline("##names", ref names, 60000, new Vector2(width, Theme.S(90)));
                if (kit.Button("addNames", FontAwesomeIcon.Plus, "Add names", width, enabled: names.Trim().Length > 0) && app.AddNames(names))
                    names = "";
                break;

            default:
                Kit.Wrapped("Type a first name, or a full name.", Theme.Muted);
                ImGui.SetNextItemWidth(width);
                ImGui.InputTextWithHint("##search", "Name", ref searchText, 31);
                if (kit.Button("search", FontAwesomeIcon.Search, "Search", width, enabled: searchText.Trim().Length > 0 && !app.Queue.IsRunning))
                    app.SearchFor(searchText);
                if (kit.Button("addResults", FontAwesomeIcon.Plus, "Add the game's results", width, enabled: !app.Queue.IsRunning))
                    app.AddLoaded(LoadedList.PlayerSearch, "the player search and run a search");
                break;
        }
    }

    // ---------------------------------------------------------------- right: the players

    private void DrawMain()
    {
        DrawTop();
        ImGui.Dummy(new Vector2(1, Theme.S(4)));
        DrawTools();
        ImGui.Dummy(new Vector2(1, Theme.S(2)));
        if (app.Roster.Players.Count == 0)
            DrawEmpty();
        else
            DrawList();
    }

    private void DrawTop()
    {
        var players = app.Roster.Players;
        var waiting = players.Count(RollCallController.NeedsLookup);
        var draw = ImGui.GetWindowDrawList();
        var min = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var closeSize = Theme.S(34);
        var buttonWidth = Theme.S(170);

        // The numbers, large, with their label underneath.
        var x = min.X;
        x += Stat(draw, new Vector2(x, min.Y), $"{players.Count}", "players", Theme.Text);
        x += Stat(draw, new Vector2(x, min.Y), $"{players.Count(p => p.Status == LookupStatus.Found)}", "online", Theme.Mint);
        var houses = players.Select(p => p.Company).Where(c => c?.House != null).Select(c => c!.Id).Distinct().Count();
        x += Stat(draw, new Vector2(x, min.Y), $"{houses}", "FC houses", Theme.Sand);

        var right = min.X + width - closeSize;
        ImGui.SetCursorScreenPos(new Vector2(right, min.Y));
        if (kit.IconButton("close", FontAwesomeIcon.Times, "Close"))
            close();

        right -= closeSize;
        ImGui.SetCursorScreenPos(new Vector2(right, min.Y));
        if (kit.IconButton("minimize", FontAwesomeIcon.WindowMinimize, "Minimize"))
            Minimized = true;

        ImGui.SetCursorScreenPos(new Vector2(right - buttonWidth - Theme.S(8), min.Y));
        if (app.Queue.IsRunning)
        {
            if (kit.Button("stop", FontAwesomeIcon.Stop, "Stop", buttonWidth))
                app.Stop();
        }
        else if (waiting > 0 || players.Count == 0)
        {
            if (kit.Button("look", FontAwesomeIcon.Search, waiting switch { 0 => "Look up", 1 => "Look up 1 player", _ => $"Look up {waiting} players" }, buttonWidth, primary: true, enabled: waiting > 0))
                app.LookUp(RollCallController.NeedsLookup);
        }
        else if (kit.Button("refresh", FontAwesomeIcon.SyncAlt, "Refresh all", buttonWidth, primary: true))
        {
            app.LookUp(_ => true);
        }

        // Progress, or the last thing worth saying.
        var status = min + new Vector2(0, Theme.S(54));
        ImGui.SetCursorScreenPos(status);
        ImGui.Dummy(new Vector2(width, Theme.S(24)));
        var queue = app.Queue;
        if (queue.IsRunning && queue.Total > 0)
        {
            var done = Math.Max(0, queue.Total - queue.Remaining);
            Kit.Bar(draw, status, new Vector2(width, Theme.S(4)), (float)done / queue.Total, Theme.Violet);
            var left = TimeSpan.FromSeconds(Math.Max(1, queue.Remaining * Math.Max(1, queue.CurrentDelay.TotalSeconds)));
            var time = left.TotalSeconds < 60 ? $"about {(int)left.TotalSeconds} s left" : $"about {Math.Ceiling(left.TotalMinutes)} min left";
            var text = (queue.IsReadingContacts ? "Reading your friends and free company" : queue.IsChecking ? "Checking the search on your own character first" : $"{done} of {queue.Total}, {time}") + (queue.IsSlowed ? " (slowed down: the game is busy)" : "");
            draw.AddText(status + new Vector2(0, Theme.S(9)), Theme.U32(Theme.Muted), text);
        }
        else
        {
            var houseSearch = app.Companies.Remaining;
            var text = app.Message.Length > 0 ? app.Message : houseSearch > 0 ? $"Finding FC houses, {houseSearch} left" : "";
            draw.AddText(status + new Vector2(0, Theme.S(4)), Theme.U32(Theme.Muted), Kit.Fit(text, width));
        }
    }

    private float Stat(ImDrawListPtr draw, Vector2 position, string value, string label, Vector4 color)
    {
        var size = kit.TitleSize(value);
        kit.DrawTitle(draw, position, value, color);
        draw.AddText(position + new Vector2(0, size.Y + Theme.S(1)), Theme.U32(Theme.Faint), label);
        return Math.Max(size.X, ImGui.CalcTextSize(label).X) + Theme.S(28);
    }

    private void DrawTools()
    {
        var any = app.Roster.Players.Count > 0;
        var width = ImGui.GetContentRegionAvail().X;
        var icons = (Theme.S(34) * 2) + Theme.S(4);
        var saveWidth = Theme.S(92);
        var filterWidth = Theme.S(width < Theme.S(740) ? 96 : 130);
        var gap = Theme.S(8);
        var segments = width - icons - saveWidth - filterWidth - (gap * 3);

        var selected = Array.FindIndex(Groups, g => g.Value == app.Config.GroupBy);
        var chosen = Kit.Segments("group", GroupLabels, selected, segments);
        if (chosen != selected)
        {
            app.Config.GroupBy = Groups[chosen].Value;
            app.SaveConfig();
        }

        ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(filterWidth);
        using (new StyleScope().Var(ImGuiStyleVar.FramePadding, new Vector2(Theme.S(11), (Theme.S(34) - ImGui.GetTextLineHeight()) / 2)))
            ImGui.InputTextWithHint("##filter", "Filter", ref filter, 60);

        ImGui.SameLine(0, gap);
        if (kit.Button("save", FontAwesomeIcon.FileExcel, "Save", saveWidth, enabled: any))
            chooseFile();
        Kit.Tooltip("Save as an Excel spreadsheet");
        ImGui.SameLine(0, gap);
        if (kit.IconButton("copy", FontAwesomeIcon.Copy, "Copy the table for Excel or Google Sheets", any))
            ImGui.SetClipboardText(app.CopyText());
        ImGui.SameLine(0, Theme.S(4));
        if (kit.IconButton("clear", FontAwesomeIcon.TrashAlt, "Empty the list", any))
            app.Clear();
    }

    private void DrawEmpty()
    {
        var min = ImGui.GetCursorScreenPos();
        var size = ImGui.GetContentRegionAvail();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + size, Theme.U32(Theme.Card), Theme.S(12));
        var center = min + (size / 2);
        draw.AddCircleFilled(center - new Vector2(0, Theme.S(44)), Theme.S(30), Theme.U32(Theme.Alpha(Theme.Violet, 0.14f)));
        kit.DrawIcon(draw, FontAwesomeIcon.UserPlus, center - new Vector2(0, Theme.S(44)), Theme.Violet);
        const string title = "Nobody here yet";
        const string text = "Add a free company, a linkshell or a list of names on the left.";
        kit.DrawTitle(draw, center + new Vector2(-kit.TitleSize(title).X / 2, 0), title, Theme.Text);
        draw.AddText(center + new Vector2(-ImGui.CalcTextSize(text).X / 2, Theme.S(32)), Theme.U32(Theme.Muted), text);
        ImGui.Dummy(size);
    }

    private void DrawList()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var x = ColumnStarts(width - Theme.S(10));
        DrawColumnHeads(x, width);

        if (ImGui.BeginChild("players", ImGui.GetContentRegionAvail(), false))
        {
            using var spacing = new StyleScope().Var(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            var visible = app.Roster.Players.Where(Matches).ToList();
            if (visible.Count == 0)
                Kit.Text("Nobody matches the filter.", Theme.Muted);
            foreach (var group in Grouping.Build(visible, app.Config.GroupBy))
            {
                if (app.Config.GroupBy != GroupBy.None && !GroupHead(group))
                    continue;
                foreach (var player in Sorted(group.Players))
                    DrawRow(player, x);
                if (app.Config.GroupBy != GroupBy.None)
                    ImGui.Dummy(new Vector2(1, Theme.S(8)));
            }

            if (app.Roster.Players is [var only])
                DrawRestOfCompany(only);
        }

        ImGui.EndChild();
        if (removed != null)
            app.Remove(removed);
        removed = null;
    }

    /// <summary>With a single player in the list, the next step is offered in full rather than as a small icon.</summary>
    private void DrawRestOfCompany(Player player)
    {
        if (player.HomeWorld.Length == 0 || (player.CompanyLookup == CompanyLookup.Done && player.Company == null))
            return;
        ImGui.Dummy(new Vector2(1, Theme.S(12)));
        ImGui.SetCursorPosX(Theme.S(12));
        var label = app.IsDownloading ? "Loading..." : player.Company is { } company ? $"Look up everyone in {company.Name}" : "Look up the rest of their FC";
        if (kit.Button("restOfFc", FontAwesomeIcon.Users, label, enabled: !app.IsDownloading))
            app.AddCompanyOf(player);
    }

    private static float[] ColumnStarts(float width)
    {
        var pad = Theme.S(12);
        float[] shares = [0, 0.255f, 0.455f, 0.655f, 0.875f, 1];
        return shares.Select(s => pad + (s * (width - pad))).ToArray();
    }

    private void DrawColumnHeads(float[] x, float width)
    {
        var min = ImGui.GetCursorScreenPos();
        var height = Theme.S(26);
        var draw = ImGui.GetWindowDrawList();
        for (var i = 0; i < Columns.Length; i++)
        {
            ImGui.SetCursorScreenPos(min + new Vector2(x[i], 0));
            if (ImGui.InvisibleButton($"head{i}", new Vector2(x[i + 1] - x[i], height)))
            {
                descending = sort == i && !descending;
                sort = i;
            }

            var color = ImGui.IsItemHovered() ? Theme.Text : sort == i ? Theme.Muted : Theme.Faint;
            var y = min.Y + ((height - ImGui.GetTextLineHeight()) / 2);
            draw.AddText(new Vector2(min.X + x[i], y), Theme.U32(color), Columns[i]);
            if (sort == i)
            {
                var icon = descending ? FontAwesomeIcon.CaretUp : FontAwesomeIcon.CaretDown;
                kit.DrawIcon(draw, icon, new Vector2(min.X + x[i] + ImGui.CalcTextSize(Columns[i]).X + Theme.S(10), min.Y + (height / 2)), Theme.Violet);
            }
        }

        ImGui.SetCursorScreenPos(min);
        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>Returns whether the group is open.</summary>
    private bool GroupHead(PlayerGroup group)
    {
        var key = $"{app.Config.GroupBy}{group.Name}";
        var size = new Vector2(ImGui.GetContentRegionAvail().X, Theme.S(40));
        var min = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton($"group{key}", size) && !closed.Remove(key))
            closed.Add(key);
        var open = !closed.Contains(key);
        if (!ImGui.IsItemVisible())
            return open;

        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + size, Theme.U32(ImGui.IsItemHovered() ? Theme.Raised : Theme.Card), Theme.S(9));
        var middle = min.Y + (size.Y / 2);
        kit.DrawIcon(draw, open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, new Vector2(min.X + Theme.S(18), middle), Theme.Faint);
        var online = group.Players.Count(p => p.Status == LookupStatus.Found);
        var count = online > 0 ? $"{group.Players.Count} players, {online} online" : group.Players.Count == 1 ? "1 player" : $"{group.Players.Count} players";
        if (group.Players.Count == 1 && online == 1)
            count = "1 player, online";
        var countWidth = ImGui.CalcTextSize(count).X;
        var line = middle - (ImGui.GetTextLineHeight() / 2);
        var unknown = group.Name.StartsWith('(');
        var name = unknown ? char.ToUpperInvariant(group.Name[1]) + group.Name[2..^1] : group.Name;
        draw.AddText(new Vector2(min.X + Theme.S(36), line), Theme.U32(unknown ? Theme.Muted : Theme.Text), Kit.Fit(name, size.X - countWidth - Theme.S(70)));
        draw.AddText(new Vector2(min.X + size.X - countWidth - Theme.S(16), line), Theme.U32(online > 0 ? Theme.Mint : Theme.Faint), count);
        return open;
    }

    private void DrawRow(Player player, float[] x)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, Theme.S(RowHeight));
        var min = ImGui.GetCursorScreenPos();
        var id = $"{player.Name}@{player.HomeWorld}";
        ImGui.InvisibleButton(id, size);
        ImGui.SetItemAllowOverlap();
        DrawRowMenu(id, player);
        if (!ImGui.IsItemVisible())
            return;

        var draw = ImGui.GetWindowDrawList();
        var searching = app.Queue.Current == player;
        var hasButton = player.Company != null;
        if (searching)
            draw.AddRectFilled(min, min + size, Theme.U32(Theme.Alpha(Theme.Violet, 0.1f)), Theme.S(9));
        else if (ImGui.IsItemHovered())
            draw.AddRectFilled(min, min + size, Theme.U32(Theme.Hover), Theme.S(9));

        var avatar = Theme.S(32);
        var corner = min + new Vector2(x[0], (size.Y - avatar) / 2);
        if (player.JobId > 0 && kit.Assets.GetGameIcon(JobIcons + player.JobId) is { } icon)
        {
            draw.AddImageRounded(icon, corner, corner + new Vector2(avatar), Vector2.Zero, Vector2.One, 0xFFFFFFFF, Theme.S(7));
        }
        else
        {
            draw.AddRectFilled(corner, corner + new Vector2(avatar), Theme.U32(Theme.Raised), Theme.S(7));
            var initial = player.Name[..1];
            draw.AddText(corner + ((new Vector2(avatar) - ImGui.CalcTextSize(initial)) / 2), Theme.U32(Theme.Muted), initial);
        }

        var name = avatar + Theme.S(10);
        Cell(draw, min.X + x[0] + name, min.Y, x[1] - x[0] - name, player.Name, player.HomeWorld, Theme.Text);

        var company = player.Company;
        var tag = player.FcTag.Length > 0 ? player.FcTag : company?.Tag ?? "";
        var tagText = tag.Length > 0 ? $"«{tag}»" : "";
        var button = Theme.S(28);
        var nameRoom = x[2] - x[1] - (hasButton ? button : 0);
        if (company != null)
            Cell(draw, min.X + x[1], min.Y, nameRoom, company.Name, tagText, Theme.Text);
        else
            Cell(draw, min.X + x[1], min.Y, x[2] - x[1], tagText.Length > 0 ? tagText : player.CompanyLookup == CompanyLookup.Done ? "None" : "", "", tagText.Length > 0 ? Theme.Text : Theme.Faint);

        if (company?.House is { } house)
            Cell(draw, min.X + x[2], min.Y, x[3] - x[2], house.District, $"Ward {house.Ward}, Plot {house.Plot}", Theme.Sand);
        else if (company != null)
            Cell(draw, min.X + x[2], min.Y, x[3] - x[2], "No house", "", Theme.Faint);

        // The game can leave the zone out, for example on another world.
        var (place, world) = player.Zone.Length > 0 ? (player.Zone, player.CurrentWorld) : (player.CurrentWorld, "");
        Cell(draw, min.X + x[3], min.Y, x[4] - x[3], place, world, Theme.Text);

        var middle = min.Y + (size.Y / 2);
        var color = searching ? Theme.Violet : Theme.Of(player.Status);
        var status = searching ? "Searching" : player.Status == LookupStatus.Failed ? "Failed" : player.Status == LookupStatus.Pending ? "Waiting" : Export.StatusText(player);
        draw.AddCircleFilled(new Vector2(min.X + x[4] + Theme.S(4), middle), Theme.S(4), Theme.U32(color));
        draw.AddText(new Vector2(min.X + x[4] + Theme.S(15), middle - (ImGui.GetTextLineHeight() / 2)), Theme.U32(player.Status == LookupStatus.Found || searching ? color : Theme.Muted), status);
        if (ImGui.GetMousePos().X > min.X + x[4])
        {
            if (player.Status == LookupStatus.NotFound)
                Kit.Tooltip("Offline, or somewhere the game's search does not reach. Friends and members of your FC are found on other worlds too.");
            else if (player.Status == LookupStatus.Offline)
                Kit.Tooltip("Your friend list or FC list shows them offline.");
        }

        if (!hasButton)
            return;
        var next = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vector2(min.X + x[2] - button - Theme.S(8), min.Y + ((size.Y - button) / 2)));
        if (kit.IconButton($"fc{id}", FontAwesomeIcon.UserPlus, "Look up everyone in this free company", !app.IsDownloading, 28))
            app.AddCompanyOf(player);
        ImGui.SetCursorScreenPos(next);
    }

    private void DrawRowMenu(string id, Player player)
    {
        using var padding = new StyleScope().Var(ImGuiStyleVar.WindowPadding, Theme.S(8, 8)).Var(ImGuiStyleVar.ItemSpacing, Theme.S(8, 6));
        if (!ImGui.BeginPopupContextItem($"menu{id}"))
            return;
        if (ImGui.MenuItem("Look up again"))
            app.LookUp(p => p == player);
        if (ImGui.MenuItem("Look up their whole FC"))
            app.AddCompanyOf(player);
        if (ImGui.MenuItem("Copy name"))
            ImGui.SetClipboardText(player.Name);
        if (!app.Queue.IsRunning && ImGui.MenuItem("Remove"))
            removed = player;
        ImGui.EndPopup();
    }

    /// <summary>One or two lines, centred in the row.</summary>
    private static void Cell(ImDrawListPtr draw, float x, float y, float width, string text, string detail, Vector4 color)
    {
        var line = ImGui.GetTextLineHeight();
        var room = width - Theme.S(12);
        var top = y + ((Theme.S(RowHeight) - (detail.Length > 0 ? (line * 2) + Theme.S(1) : line)) / 2);
        if (text.Length > 0)
            draw.AddText(new Vector2(x, MathF.Round(top)), Theme.U32(color), Kit.Fit(text, room));
        if (detail.Length > 0)
            draw.AddText(new Vector2(x, MathF.Round(top + line + Theme.S(1))), Theme.U32(Theme.Faint), Kit.Fit(detail, room));
    }

    private bool Matches(Player p) =>
        filter.Length == 0
        || Enumerable.Range(0, Columns.Length).Any(i => SortKey(p, i).Contains(filter, StringComparison.OrdinalIgnoreCase))
        || p.HomeWorld.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || p.Job.Equals(filter, StringComparison.OrdinalIgnoreCase);

    private IEnumerable<Player> Sorted(List<Player> players)
    {
        // People without a value always go last.
        var ordered = players.OrderBy(p => SortKey(p, sort).Length == 0);
        var sorted = descending
            ? ordered.ThenByDescending(p => SortKey(p, sort), StringComparer.OrdinalIgnoreCase)
            : ordered.ThenBy(p => SortKey(p, sort), StringComparer.OrdinalIgnoreCase);
        return sorted.ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
    }

    private static string SortKey(Player p, int column) => column switch
    {
        0 => p.Name,
        1 => Grouping.FreeCompany(p),
        2 => p.Company?.House is { } h ? $"{h.District} {h.Ward:00} {h.Plot:00}" : "",
        3 => $"{p.Zone} {p.CurrentWorld}".Trim(),
        _ => Export.StatusText(p) is var s && p.Status == LookupStatus.Found ? $"0{s}" : $"1{s}",
    };
}
