using System.Diagnostics;
using System.Net;
using System.Text;
using Nexora.Core.Model;
using Nexora.Core.Net;
using Nexora.Core.Online;
using Nexora.Core.Protocol;
using Nexora.Core.Songs;

namespace Nexora.Tests;

public class PlanningCenterTests
{
    static PlanningCenterTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

    private const string Types = """{"data":[{"type":"ServiceType","id":"77","attributes":{"name":"Sunday Morning"}},{"type":"ServiceType","id":"78","attributes":{"name":"Youth"}}]}""";
    private const string Plans = """{"data":[{"type":"Plan","id":"9001","attributes":{"title":"Grace","dates":"December 7, 2026","sort_date":"2026-12-07T10:00:00Z"}}]}""";
    private const string Items = """
    {"data":[
      {"type":"Item","id":"1","attributes":{"title":"Worship","item_type":"header","description":null}},
      {"type":"Item","id":"2","attributes":{"title":"Amazing Grace","item_type":"song","description":"Choir leads"},
       "relationships":{"song":{"data":{"type":"Song","id":"s1"}},"arrangement":{"data":{"type":"Arrangement","id":"a1"}}}},
      {"type":"Item","id":"3","attributes":{"title":"Grace Found Me","item_type":"song"},
       "relationships":{"song":{"data":{"type":"Song","id":"s2"}},"arrangement":{"data":{"type":"Arrangement","id":"a2"}}}},
      {"type":"Item","id":"4","attributes":{"title":"Unknown Song","item_type":"song"},
       "relationships":{"song":{"data":{"type":"Song","id":"s3"}},"arrangement":{"data":null}}},
      {"type":"Item","id":"5","attributes":{"title":"Scripture Reading: John 3:16-18","item_type":"item"}},
      {"type":"Item","id":"6","attributes":{"title":"Welcome video","item_type":"media"}},
      {"type":"Item","id":"7","attributes":{"title":"Announcements","item_type":"item"}}
    ],
    "included":[
      {"type":"Song","id":"s1","attributes":{"title":"Amazing Grace","author":"John Newton","ccli_number":22025}},
      {"type":"Song","id":"s2","attributes":{"title":"Grace Found Me","author":"A. Writer | B. Writer","copyright":"2026 Grace Music","ccli_number":"7654321"}},
      {"type":"Song","id":"s3","attributes":{"title":"Unknown Song","ccli_number":null}},
      {"type":"Arrangement","id":"a1","attributes":{"name":"Default","lyrics":"","sequence":["V1","C"]}},
      {"type":"Arrangement","id":"a2","attributes":{"name":"Short","lyrics":"VERSE 1\nLost in the dark, I could not see\nYour gentle light came looking for me\n\nCHORUS\nGrace found me, grace set me free\nGrace keeps on running after me","sequence":["Verse 1","Chorus","Chorus"]}}
    ]}
    """;

    private static readonly Song Amazing = new() { Id = "song-amazing", Title = "Amazing Grace (My Chains Are Gone)", Ccli = "22025", Parts = [new SongPart("Verse 1", "Amazing grace")] };

    [Fact]
    public void A_plan_becomes_a_service_order_with_its_songs()
    {
        Assert.Equal(["Sunday Morning", "Youth"], PlanningCenterClient.ParseServiceTypes(Types).Select(t => t.Name));
        Assert.Equal("December 7, 2026", PlanningCenterClient.ParsePlans(Plans).Single().Dates);
        var items = PlanningCenterClient.ParseItems(Items);
        Assert.Equal("22025", items[1].Ccli);
        Assert.Equal("Short", items[2].ArrangementName);

        var bin = new[] { new MediaInfo("welcome.mp4", "Welcome Video", MediaKind.Video, 60, 1920, 1080, "h264", null, null) };
        var r = PlanImport.Build("Sunday Morning, December 7", items, [Amazing], bin);
        var o = r.Order.Items;
        Assert.Equal(ServiceItemKind.Heading, o[0].Kind);
        // Matched by CCLI number even though the titles differ.
        Assert.Equal(("song-amazing", "Choir leads"), (o[1].Ref, o[1].Note));
        // Not in the library: made from the Planning Center words, with its arrangement.
        var made = Assert.Single(r.NewSongs);
        Assert.Equal(("Grace Found Me", "7654321", "A. Writer, B. Writer"), (made.Title, made.Ccli, made.Author));
        Assert.Equal(["Verse 1", "Chorus"], made.Parts.Select(p => p.Label));
        Assert.Equal(["Verse 1", "Chorus", "Chorus"], made.Arrangements.Single(a => a.Name == "Short").Order);
        Assert.Equal((made.Id, "Short"), (o[2].Ref, o[2].Arrangement));
        // No words anywhere: a marked heading and a note.
        Assert.Contains("missing song", o[3].Title);
        Assert.Single(r.Notes);
        Assert.Equal((ServiceItemKind.Scripture, "John 3:16-18"), (o[4].Kind, o[4].Ref));
        Assert.Equal((ServiceItemKind.Media, "welcome.mp4"), (o[5].Kind, o[5].Ref));
        Assert.Equal(ServiceItemKind.Heading, o[6].Kind);
    }

    [Fact]
    public void A_songselect_usr_file_is_read_with_its_details()
    {
        var usr = "[File]\r\nType=SongSelect Import File\r\nVersion=3.0\r\n[S A7654321]\r\nTitle=Grace Found Me\r\nAuthor=A. Writer | B. Writer\r\n" +
                  "Copyright=2026 Grace Music | Admin Music\r\nFields=Verse 1/tChorus\r\nWords=Lost in the dark/nYour gentle light/tGrace found me/nGrace set me free\r\n";
        var dir = Path.Combine(Path.GetTempPath(), "usr-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "grace.usr");
        File.WriteAllText(file, usr);
        var r = SongImport.Load(file);
        var s = Assert.Single(r.Songs);
        Assert.Equal("SongSelect file", r.Format);
        Assert.Equal(("Grace Found Me", "7654321", "A. Writer, B. Writer", "2026 Grace Music, Admin Music"), (s.Title, s.Ccli, s.Author, s.Copyright));
        Assert.Equal(["Verse 1", "Chorus"], s.Parts.Select(p => p.Label));
        Assert.Equal(["Grace found me", "Grace set me free"], s.Parts[1].Lines);
        Directory.Delete(dir, true);
    }

    private sealed class FakePco : HttpMessageHandler
    {
        public string? Auth;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Auth = request.Headers.Authorization?.ToString();
            if (Auth != "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("app:secret")))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            var path = request.RequestUri!.AbsolutePath;
            var body = path.EndsWith("/items") ? Items : path.EndsWith("/plans") ? Plans : Types;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static async Task WaitFor(Func<bool> condition, int ms = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > ms) throw new TimeoutException("Condition not met in time");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task The_live_output_pc_signs_in_and_imports_a_plan()
    {
        var fake = new FakePco();
        await using var f = new ServerFixture();
        f.OnlineHandler = fake;
        await f.RestartAsync();
        var a = f.Client("pc1");
        var d = f.Client("pc2");
        PlanningCenterInfo? info = null;
        a.MessageReceived += m => { if (m is PlanningCenterInfo p) info = p; };
        await WaitFor(() => a.Status == ConnectionStatus.Connected && d.Status == ConnectionStatus.Connected);
        Assert.True((await a.LoginAsync(f.Admin.Id, "1111")).Ok);
        Assert.True((await d.LoginAsync(f.Daniel.Id, "2222")).Ok);

        await a.SendAsync(new AskPlanningCenter("types"));
        await WaitFor(() => info is { Connected: false });

        // A wrong secret is reported; the right one lists the service types.
        await a.SendAsync(new SavePlanningCenter("app", "wrong"));
        await WaitFor(() => info?.Error is not null);
        Assert.Contains("did not accept", info!.Error);
        // Only an admin may change the sign-in.
        await d.SendAsync(new SavePlanningCenter("x", "y"));
        await a.SendAsync(new SavePlanningCenter("app", "secret"));
        await WaitFor(() => info?.Types?.Count == 2);
        Assert.Equal("app", info!.Hint);
        Assert.Equal("app", f.Store.PlanningCenter.AppId);

        await a.SendAsync(new AskPlanningCenter("plans", "77"));
        await WaitFor(() => info?.Plans?.Count == 1);
        await a.SendAsync(new ImportPlan("77", "9001", "Sunday Morning, December 7"));
        await WaitFor(() => info?.Done is not null);
        await WaitFor(() => d.Library?.Service?.Name == "Sunday Morning, December 7");
        Assert.Equal(7, d.Library!.Service!.Items.Count);
        Assert.Contains(f.Store.Songs(), s => s.Title == "Grace Found Me" && s.Ccli == "7654321");
        // The secret never goes to other PCs.
        Assert.DoesNotContain("secret", Wire.Serialize(d.Library!));
    }
}
