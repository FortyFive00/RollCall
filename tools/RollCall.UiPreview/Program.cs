using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina;
using RollCall;
using RollCall.Core;
using RollCall.UI;
using RollCall.UiPreview;

// Draws the real window to PNG files with made-up players, without the game running.
// Usage: RollCall.UiPreview [output folder] [game install folder]
var output = Path.GetFullPath(args.Length > 0 ? args[0] : "artifacts/ui-preview");
var install = args.Length > 1 ? args[1] : @"C:\Program Files (x86)\Steam\steamapps\common\FINAL FANTASY XIV Online";
Directory.CreateDirectory(output);
using var game = new GameData(Path.Combine(install, "game", "sqpack"), new LuminaOptions { PanicOnSheetChecksumMismatch = false });

ImGui.CreateContext();
var io = ImGui.GetIO();
unsafe
{
    io.IniFilename = null;
}

io.DeltaTime = 1f / 60f;
io.MousePos = new Vector2(-10000);
var textures = new Dictionary<ulong, CpuTexture>();
var assets = new PreviewAssets(io, game, textures);

Render("empty", 1080, 700, Source.FreeCompany, GroupBy.None, Scenario.Empty);
Render("everyone-running", 1080, 700, Source.FreeCompany, GroupBy.None, Scenario.Running);
Render("by-house", 1080, 700, Source.Names, GroupBy.FcHouse, Scenario.Done);
Render("by-zone-small", 980, 600, Source.Names, GroupBy.Zone, Scenario.Done);

var small = MainView.MinimizedSize;
Render("minimized-running", (int)small.X, (int)small.Y, Source.Names, GroupBy.None, Scenario.Running, true);
Render("minimized", (int)small.X, (int)small.Y, Source.Names, GroupBy.None, Scenario.Done, true);

void Render(string name, int width, int height, Source source, GroupBy by, Scenario scenario, bool minimized = false)
{
    var search = new FakeSearch();
    var app = new RollCallController(search, search, (_, _) => Task.FromResult(""), new PluginConfig { GroupBy = by, FindHouses = false }, () => { }, a => a(), (_, _) => { });
    if (scenario != Scenario.Empty)
        Fill(app, scenario);
    var view = new MainView(new Kit(assets), app, () => { }, () => { }) { Source = source, Minimized = minimized };
    ImDrawDataPtr data = default;
    for (var frame = 0; frame < 4; frame++)
    {
        io.DisplaySize = new Vector2(width + 32, height + 32);
        ImGui.NewFrame();
        ImGui.SetNextWindowPos(new Vector2(16));
        ImGui.SetNextWindowSize(new Vector2(width, height));
        using (Theme.Push())
        {
            ImGui.Begin($"RollCall###{name}", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize);
            view.Draw();
            ImGui.End();
        }

        ImGui.Render();
        data = ImGui.GetDrawData();
    }

    var raster = new Rasterizer(width + 32, height + 32, new Vector4(0.35f, 0.42f, 0.40f, 1), textures);
    raster.Render(data);
    raster.SavePng(Path.Combine(output, $"{name}.png"));
}

static void Fill(RollCallController app, Scenario scenario)
{
    var mist = new FreeCompany("1", "Lanterns of the Quiet Harbour", "LNTRN", new FcHouse("Ragnarok", "Mist", 25, 49, "Small"));
    var beds = new FreeCompany("2", "Second Breakfast", "2ndBF", new FcHouse("Ragnarok", "The Lavender Beds", 8, 30, "Large"));
    var mist2 = new FreeCompany("3", "Tide Pool", "TIDE", new FcHouse("Ragnarok", "Mist", 25, 12, "Medium"));
    var none = new FreeCompany("4", "Out of Teleport Gil", "BROKE", null);
    (string Name, FreeCompany? Fc, string Zone, string World, string Job, byte Id)[] people =
    [
        ("Alder Finch", mist, "Limsa Lominsa Lower Decks", "Ragnarok", "WHM", 24), ("Brindle Oakes", mist, "Mist", "Ragnarok", "PLD", 19),
        ("Coral Wending", mist2, "Limsa Lominsa Lower Decks", "Omega", "BLM", 25), ("Dorrin Vale", beds, "Tuliyollal", "Ragnarok", "VPR", 41),
        ("Ember Lowell", beds, "", "", "", 0), ("Fennel Marsh", none, "Solution Nine", "Ragnarok", "PCT", 42),
        ("Garnet Hollowaythorne", mist2, "", "", "", 0), ("Hazel Quill", null, "Solution Nine", "Cerberus", "SCH", 28),
        ("Isolde Brack", mist, "Tuliyollal", "Ragnarok", "DRG", 22), ("Juniper Slate", beds, "Limsa Lominsa Lower Decks", "Ragnarok", "SGE", 40),
        ("Kestrel Dunmore", none, "", "", "", 0), ("Linnet Ashby", mist, "The Lavender Beds", "Ragnarok", "WVR", 13),
    ];
    var now = DateTime.UtcNow;
    var players = people.Select(p => app.Roster.Add(p.Name, "Ragnarok")).ToList();
    if (scenario == Scenario.Running)
    {
        app.Queue.Enqueue(players);
        app.Queue.Tick(now);
    }

    for (var i = 0; i < people.Length; i++)
    {
        var p = people[i];
        players[i].SetCompany(p.Fc);
        if (scenario == Scenario.Running && (i == 0 || i > 8))
            continue;
        if (p.Zone.Length > 0)
            players[i].Apply(new PlayerInfo(p.Name, "Ragnarok", p.World, p.Zone, p.Job, p.Fc?.Tag ?? "", p.Id), now);
        else
            players[i].Reset(LookupStatus.NotFound, now);
    }
}

internal enum Scenario
{
    Empty,
    Running,
    Done,
}

internal sealed class FakeSearch : IPlayerSearch, ILoadedLists
{
    public bool IsReady => true;
    public bool Start(string name) => true;
    public SearchState Poll(DateTime now) => SearchState.Waiting;
    public List<PlayerInfo> Read() => [];
    public void Release() { }
    public List<PlayerInfo> ReadLoaded(LoadedList list) => [];
}
