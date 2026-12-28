using System.IO.Compression;
using System.Xml.Linq;
using RollCall.Core;

namespace RollCall.Core.Tests;

public sealed class ParsingTests
{
    [Fact]
    public void Reads_names_from_plain_lines_worlds_and_spreadsheet_rows()
    {
        var names = NameListParser.Parse("Aria Moon\r\n  - Bo'ran Va-Lee @ Ragnarok\nMember\tCid Vale\tOnline\n\nnot a name\nAria Moon");
        Assert.Equal([new("Aria Moon", ""), new("Bo'ran Va-Lee", "Ragnarok"), new("Cid Vale", "")], names);
    }

    [Theory]
    [InlineData("https://eu.finalfantasyxiv.com/lodestone/freecompany/9000000000000000001/member/", "9000000000000000001")]
    [InlineData(" 9000000000000000001 ", "9000000000000000001")]
    [InlineData("https://eu.finalfantasyxiv.com/lodestone/character/123456/", null)]
    [InlineData("Some FC", null)]
    public void Reads_the_free_company_id(string input, string? id) => Assert.Equal(id, LodestoneParser.ParseId(input));

    [Fact]
    public void Reads_a_lodestone_member_page()
    {
        const string html = """
            <p class="entry__freecompany__name">Moon &amp; Sun</p>
            <li class="btn__pager__current">Page 1 of 3</li>
            <li class="entry"><a href="/lodestone/character/1/" class="entry__bg"><div class="entry__flex"><p class="entry__name">Aria O&#39;Moon</p><p class="entry__world"><i class="xiv-lds xiv-lds-home-world js__tooltip" data-tooltip="Home World"></i>Ragnarok [Chaos]</p>
            <li class="entry"><a href="/lodestone/character/1/" class="entry__bg"><div class="entry__flex"><p class="entry__name">Cid Vale</p><p class="entry__world"><i class="x"></i>Omega [Chaos]</p></div></a></li>
            <a href="/lodestone/crossworld_linkshell/1/" class="entry__link"><p class="entry__name">JellyFish</p><p class="entry__world"><i class="x"></i>Aether</p></a>
            <a href="/lodestone/character/2/" class="entry__link"><p class="entry__name">Side Box</p><p class="entry__world"><i class="x"></i>Jenova [Aether]</p></a>
            """;
        var page = LodestoneParser.ParsePage(html);
        Assert.Equal("Moon & Sun", page.FcName);
        Assert.Equal(3, page.PageCount);
        Assert.Equal([new("Aria O'Moon", "Ragnarok"), new("Cid Vale", "Omega")], page.Members);
    }
}

public sealed class SearchProgressTests
{
    private static readonly DateTime T = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(SearchProgress.NoAnswer, 0, SearchState.Waiting)]
    [InlineData(-1, 0, SearchState.Refused)]
    [InlineData(0, 0, SearchState.Done)]
    [InlineData(12, 10, SearchState.Waiting)]
    [InlineData(12, 12, SearchState.Done)]
    [InlineData(950, 200, SearchState.Done)]
    public void Follows_the_answer(int matches, int entries, SearchState expected) =>
        Assert.Equal(expected, new SearchProgress().Update(matches, entries, T));

    [Fact]
    public void Accepts_fewer_results_only_after_they_stop_arriving()
    {
        var p = new SearchProgress();
        Assert.Equal(SearchState.Waiting, p.Update(12, 0, T));
        Assert.Equal(SearchState.Waiting, p.Update(12, 0, T.AddSeconds(5)));
        Assert.Equal(SearchState.Waiting, p.Update(12, 10, T.AddSeconds(5.5)));
        Assert.Equal(SearchState.Waiting, p.Update(12, 10, T.AddSeconds(7)));
        Assert.Equal(SearchState.Done, p.Update(12, 10, T.AddSeconds(7.6)));
    }
}

public sealed class LookupQueueTests
{
    private readonly FakeSearch search = new();
    private readonly Roster roster = new();
    private readonly LookupQueue queue;
    private DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public LookupQueueTests() => queue = new LookupQueue(roster, search);

    private void Run(double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.5)
        {
            queue.Tick(now);
            now = now.AddSeconds(0.5);
        }
    }

    private static PlayerInfo Info(string name, string world = "Omega", string zone = "Limsa") => new(name, world, "Omega", zone, "WHM", "MOON");

    [Fact]
    public void Looks_up_everyone_in_order_with_the_pause_between()
    {
        search.Answers["Aria Moon"] = [Info("Aria Moonlight"), Info("Aria Moon")];
        queue.Enqueue([roster.Add("Aria Moon"), roster.Add("Cid Vale")]);
        Run(1.5);
        Assert.Equal(["Aria Moon"], search.Started);
        Run(10);
        Assert.Equal(["Aria Moon", "Cid Vale"], search.Started);
        Assert.False(queue.IsRunning);
        Assert.Equal("Limsa", roster.Players[0].Zone);
        Assert.Equal([LookupStatus.Found, LookupStatus.NotFound], roster.Players.Select(p => p.Status));
        Assert.Equal(2, roster.Players.Count);
    }

    [Fact]
    public void Uses_the_world_to_tell_namesakes_apart_and_lists_them_all_without_one()
    {
        search.Answers["Aria Moon"] = [Info("Aria Moon", "Odin", "Gridania"), Info("Aria Moon", "Omega", "Limsa")];
        queue.Enqueue([roster.Add("Aria Moon", "Omega")]);
        Run(3);
        Assert.Equal("Limsa", Assert.Single(roster.Players).Zone);

        roster.Clear();
        queue.Enqueue([roster.Add("Aria Moon")]);
        Run(10);
        Assert.Equal(["Odin", "Omega"], roster.Players.Select(p => p.HomeWorld));
    }

    [Fact]
    public void Stops_after_repeated_refusals()
    {
        search.State = SearchState.Refused;
        queue.Enqueue(Enumerable.Range(0, 10).Select(i => roster.Add($"Aria Moon{(char)('a' + i)}")).ToList());
        Run(200);
        Assert.Equal(["Aria Moona", "Aria Moona", "Aria Moonb"], search.Started);
        Assert.False(queue.IsRunning);
        Assert.StartsWith("Stopped", queue.Message);
    }

    [Fact]
    public void Gives_up_on_a_silent_search()
    {
        search.State = SearchState.Waiting;
        queue.Enqueue([roster.Add("Aria Moon")]);
        Run(60);
        Assert.Equal(LookupStatus.Failed, roster.Players[0].Status);
        Assert.Equal(2, search.Released);
        Assert.False(queue.IsRunning);
    }

    [Fact]
    public void Slows_down_when_refused_and_speeds_up_again()
    {
        search.State = SearchState.Refused;
        queue.Enqueue(Enumerable.Range(0, 12).Select(i => roster.Add($"Aria Moon{(char)('a' + i)}")).ToList());
        Run(0.5);
        Assert.Single(search.Started);
        Run(0.5);
        Assert.Equal(TimeSpan.FromSeconds(4), queue.CurrentDelay);
        search.State = SearchState.Done;
        Run(60);
        Assert.Equal(TimeSpan.FromSeconds(2), queue.CurrentDelay);
        Assert.False(queue.IsRunning);
        Assert.Equal(13, search.Started.Count);
    }

    [Fact]
    public void Repeats_a_search_that_was_interrupted()
    {
        search.State = SearchState.Interrupted;
        queue.Enqueue([roster.Add("Aria Moon")]);
        Run(2);
        search.State = SearchState.Done;
        search.Answers["Aria Moon"] = [Info("Aria Moon")];
        Run(8);
        Assert.Equal(2, search.Started.Count);
        Assert.Equal(LookupStatus.Found, roster.Players[0].Status);
    }

    [Fact]
    public void Waits_while_the_game_is_not_ready_and_stop_releases_the_search()
    {
        search.IsReady = false;
        queue.Enqueue([roster.Add("Aria Moon")]);
        Run(5);
        Assert.Empty(search.Started);
        search.IsReady = true;
        search.State = SearchState.Waiting;
        Run(1);
        queue.Stop();
        Run(10);
        Assert.Single(search.Started);
        Assert.Equal(1, search.Released);
        Assert.False(queue.IsRunning);
    }

    [Fact]
    public void Free_search_adds_every_result()
    {
        search.Answers["Moon"] = [Info("Aria Moon"), Info("Cid Moon")];
        queue.SearchFor("Moon");
        Run(3);
        Assert.Equal(2, roster.Players.Count);
        Assert.Equal("2 players found.", queue.Message);
        Assert.False(queue.IsRunning);
    }

    private sealed class FakeSearch : IPlayerSearch
    {
        public readonly Dictionary<string, List<PlayerInfo>> Answers = [];
        public readonly List<string> Started = [];
        public SearchState State = SearchState.Done;
        public int Released;
        public bool IsReady { get; set; } = true;

        public bool Start(string name)
        {
            Started.Add(name);
            return true;
        }

        public SearchState Poll(DateTime now) => State;
        public List<PlayerInfo> Read() => Answers.GetValueOrDefault(Started[^1]) ?? [];
        public void Release() => Released++;
    }
}

public sealed class OutputTests
{
    private static Roster Sample()
    {
        var roster = new Roster();
        roster.Add("Aria Moon", "Omega").Apply(new("Aria Moon", "Omega", "Odin", "Limsa <Lower> & Co", "WHM", "MOON"), DateTime.UtcNow);
        roster.Add("Bea Moon", "Omega").Apply(new("Bea Moon", "Omega", "Omega", "Gridania", "PLD", "MOON"), DateTime.UtcNow);
        roster.Add("Cid Vale", "Omega").Apply(new("Cid Vale", "Omega", "Omega", "Gridania", "PLD", ""), DateTime.UtcNow);
        roster.Add("Dan Vale", "Omega").SetCompany(new FreeCompany("1", "Vale Family", "VALE", new FcHouse("Omega", "Mist", 25, 49, "Small")));
        return roster;
    }

    [Fact]
    public void Groups_by_free_company_and_zone()
    {
        Assert.Equal(["«MOON» Omega:2", "Vale Family:1", "(no free company):1"],
            Grouping.Build(Sample().Players, GroupBy.FreeCompany).Select(g => $"{g.Name}:{g.Players.Count}"));
        Assert.Equal(["Gridania:2", "Limsa <Lower> & Co:1", "(not looked up yet):1"],
            Grouping.Build(Sample().Players, GroupBy.Zone).Select(g => $"{g.Name}:{g.Players.Count}"));
    }

    [Fact]
    public void Groups_by_the_house_and_drops_a_company_the_game_contradicts()
    {
        var roster = Sample();
        Assert.Equal(["Mist, Ward 25 · Omega:1", "(house not known):3"],
            Grouping.Build(roster.Players, GroupBy.FcHouse).Select(g => $"{g.Name}:{g.Players.Count}"));
        var dan = roster.Players[3];
        dan.Apply(new("Dan Vale", "Omega", "Omega", "Gridania", "PLD", "NEW"), DateTime.UtcNow);
        Assert.Null(dan.Company);
        Assert.Equal("«NEW» Omega", Grouping.FreeCompany(dan));
    }

    [Fact]
    public void Writes_a_workbook()
    {
        using var stream = new MemoryStream();
        Export.WriteXlsx(stream, Sample().Players);
        if (Environment.GetEnvironmentVariable("ROLLCALL_SAMPLE") is { Length: > 0 } path)
            File.WriteAllBytes(path, stream.ToArray());
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
            using (var s = entry.Open())
                XDocument.Load(s);
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var rows = XDocument.Load(sheet).Descendants().Where(e => e.Name.LocalName == "row").ToList();
        Assert.Equal(5, rows.Count);
        Assert.Contains("Limsa <Lower> & Co", rows[1].Value);
    }
}

public sealed class CompanyFinderTests
{
    private const string CompanyPage = """
        <p class="entry__freecompany__gc">Maelstrom</p><p class="entry__freecompany__name">Tom &amp; Co</p>
        <p class="entry__freecompany__gc">
            <i class="xiv-lds" data-tooltip="Home World"></i>Ragnarok [Chaos]
        </p>
        <p class="freecompany__text__tag">«Company Tag»</p><p class="freecompany__text freecompany__text__tag">&laquo;Jelly&raquo;</p>
        <p class="freecompany__estate__text">Plot 49, 25 Ward, The Lavender Beds (Small)</p>
        """;

    private static string Entry(string name, string world, string company) =>
        $"""<div class="entry"><a href="/lodestone/character/1/" class="entry__link"><p class="entry__name">{name}</p><p class="entry__world"><i class="x"></i>{world} [Chaos]</p></a>"""
        + (company.Length > 0 ? $"""<a href="/lodestone/freecompany/{company}/" class="entry__freecompany__link"><span>x</span></a>""" : "") + "</div>";

    [Fact]
    public void Reads_a_company_page()
    {
        var company = LodestoneParser.ParseCompany("5", CompanyPage);
        Assert.Equal(new FreeCompany("5", "Tom & Co", "Jelly", new FcHouse("Ragnarok", "The Lavender Beds", 25, 49, "Small")), company);
        Assert.Null(LodestoneParser.ParseCompany("5", "<p class=\"freecompany__estate__none\">No Estate or Plot</p>").House);
    }

    [Fact]
    public async Task Finds_companies_once_each_and_only_for_the_exact_character()
    {
        var roster = new Roster();
        var players = new[] { roster.Add("Aria Moon", "Ragnarok"), roster.Add("Bea Moon", "Ragnarok"), roster.Add("Cid Vale", "Ragnarok"), roster.Add("Dan Vale") };
        var paths = new List<string>();
        var finder = new CompanyFinder((path, _) =>
        {
            paths.Add(path);
            return Task.FromResult(path.StartsWith("freecompany") ? CompanyPage
                : Entry("Aria Moon", "Odin", "7") + Entry("Aria Moon", "Ragnarok", "5") + Entry("Bea Moon", "Ragnarok", "5") + Entry("Cid Vale", "Ragnarok", ""));
        }, action => action());
        finder.Enqueue(players);
        finder.Enqueue(players);
        await finder.Completion;
        Assert.Equal(4, paths.Count);
        Assert.Equal("5", players[0].Company!.Id);
        Assert.Equal("The Lavender Beds", players[1].Company!.House!.District);
        Assert.Null(players[2].Company);
        Assert.Equal([CompanyLookup.Done, CompanyLookup.Done, CompanyLookup.Done, CompanyLookup.Pending], players.Select(p => p.CompanyLookup));
    }

    [Fact]
    public async Task Stops_when_the_lodestone_keeps_failing()
    {
        var roster = new Roster();
        var calls = 0;
        var finder = new CompanyFinder((_, _) => { calls++; throw new HttpRequestException(); }, action => action());
        finder.Enqueue(Enumerable.Range(0, 9).Select(i => roster.Add($"Aria Moon{(char)('a' + i)}", "Omega")));
        await finder.Completion;
        Assert.Equal(3, calls);
        Assert.Equal(0, finder.Remaining);
        Assert.NotEmpty(finder.Message);
    }
}
