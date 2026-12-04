using System.Diagnostics;
using Nexora.Core.Model;
using Nexora.Core.Net;
using Nexora.Core.Protocol;
using Nexora.Core.Songs;

namespace Nexora.Tests;

public class ServiceOrderTests
{
    static ServiceOrderTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

    private static readonly ServiceOrder Sunday = new("Sunday", [
        new("h1", ServiceItemKind.Heading, "Worship"),
        new("s1", ServiceItemKind.Song, "Amazing Grace", "song-1"),
        new("s2", ServiceItemKind.Song, "Grace Found Me", "song-2", "Short"),
        new("h2", ServiceItemKind.Heading, "Word"),
        new("r1", ServiceItemKind.Scripture, "John 3:16-18", "John 3:16-18"),
        new("m1", ServiceItemKind.Media, "Offering video", "t4.mp4"),
    ]);

    [Fact]
    public void Moving_on_skips_headings_and_stops_at_the_ends()
    {
        Assert.Null(Sunday.Current);
        var at = Sunday with { CurrentId = "s2" };
        Assert.Equal("r1", at.Next!.Id);
        Assert.Equal("s1", at.Step(-1)!.Id);
        Assert.Null((Sunday with { CurrentId = "m1" }).Next);
        Assert.Null((Sunday with { CurrentId = "s1" }).Step(-1));
        Assert.Equal(SectionKind.Scripture, at.Next!.Section);
        Assert.Null(Sunday.Items[0].Section);
    }

    [Fact]
    public void A_saved_order_is_kept_sane()
    {
        var messy = new ServiceOrder("  ", [
            new("a", ServiceItemKind.Song, new string('x', 500), "song-1"),
            new("a", ServiceItemKind.Song, "Duplicate id", "song-2"),
            new("", ServiceItemKind.Heading, "No id"),
            .. Enumerable.Range(0, 300).Select(i => new ServiceItem("i" + i, ServiceItemKind.Heading, "H" + i)),
        ], "gone");
        var c = messy.Clamped();
        Assert.Equal(ServiceOrder.Empty.Name, c.Name);
        Assert.Equal(ServiceOrder.MaxItems, c.Items.Count);
        Assert.Single(c.Items, i => i.Id == "a");
        Assert.Equal(120, c.Items[0].Title.Length);
        Assert.Null(c.CurrentId);
        Assert.Equal("s1", (Sunday with { CurrentId = "s1" }).Clamped().CurrentId);
    }

    [Fact]
    public void Media_adjust_is_clamped_and_none_is_none()
    {
        Assert.True(new MediaAdjust().IsNone);
        var a = new MediaAdjust(Rotate: -90, CropLeft: 80, Brightness: 400, Saturation: -300).Clamped();
        Assert.Equal(270, a.Rotate);
        Assert.Equal(40, a.CropLeft);
        Assert.Equal(100, a.Brightness);
        Assert.Equal(-100, a.Saturation);
        Assert.Equal(90, new MediaAdjust(Rotate: 100).Clamped().Rotate);
        Assert.True(a.HasCrop && a.HasColour);
        var (b, c, s) = new MediaAdjust().Vlc();
        Assert.Equal((1f, 1f, 1f), (b, c, s));
        // The colour matrix leaves a picture alone when nothing is changed.
        Assert.Equal([1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0], new MediaAdjust().ColourMatrix().Select(v => MathF.Round(v, 4)).ToArray());
    }

    [Fact]
    public void The_ccli_report_counts_each_song_once_per_day()
    {
        SongUse U(string d, string id, string ccli = "22025") => new(d, id, id == "a" ? "Amazing Grace" : "New Song", "Newton", ccli);
        var uses = new[] { U("2026-11-01", "a"), U("2026-11-08", "a"), U("2026-11-08", "b", ""), U("2026-05-01", "a") };
        var rows = CcliReport.Rows(uses, "2026-10-01");
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows[0].Times);
        Assert.Equal("2026-11-08", rows[0].LastUsed);
        Assert.Equal(3, CcliReport.Rows(uses, "").Single(r => r.Title == "Amazing Grace").Times);
        var csv = CcliReport.Csv(rows, "1234567", "2026-10-01 to 2026-12-04");
        Assert.StartsWith("CCLI Song Number,Title,Author,Digital,Print,Record,Translate,Last used", csv);
        Assert.Contains("\"22025\",\"Amazing Grace\",\"Newton\",2,0,0,0,2026-11-08", csv);
        Assert.Contains("\"CCLI licence\",\"1234567\"", csv);
        Assert.Contains("\"Songs without a CCLI number\",1", csv);
        Assert.Equal(4, CcliReport.DetailCsv(uses, "2026-10-01").Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void An_order_and_an_adjusted_media_file_go_over_the_wire()
    {
        var back = (SaveServiceOrder)Wire.Deserialize(Wire.Serialize(new SaveServiceOrder(Sunday with { CurrentId = "r1" })))!;
        Assert.Equal(Sunday.Items, back.Order.Items);
        Assert.Equal("r1", back.Order.CurrentId);
        var info = new MediaInfo("a.mp4", "A", MediaKind.Video, 10, 1920, 1080, "h264", null, null, Adjust: new MediaAdjust(90, Brightness: 20));
        var bin = (SaveMediaBin)Wire.Deserialize(Wire.Serialize(new SaveMediaBin([info], [], null)))!;
        Assert.Equal(info.Adjust, bin.Items[0].Adjust);
        // Libraries saved before this version still load.
        var old = System.Text.Json.JsonSerializer.Deserialize<MediaInfo>("""{"file":"a.mp4","title":"A","kind":"Video","durationSeconds":1,"width":1,"height":1}""", Wire.Options)!;
        Assert.Null(old.Adjust);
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
    public async Task The_service_order_is_shared_and_moves_for_every_pc()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        var a = f.Client("pc1");
        var b = f.Client("pc2");
        await WaitFor(() => a.Status == ConnectionStatus.Connected && b.Status == ConnectionStatus.Connected);
        Assert.True((await a.LoginAsync(f.Admin.Id, "1111")).Ok);
        Assert.True((await b.LoginAsync(f.Daniel.Id, "2222")).Ok);

        await a.SendAsync(new SaveServiceOrder(Sunday));
        await WaitFor(() => b.Library?.Service?.Items.Count == Sunday.Items.Count);

        await b.SendAsync(new GoToServiceItem("s2"));
        await WaitFor(() => a.Library?.Service?.CurrentId == "s2");

        // Unknown items are ignored; a trainee cannot move the service.
        await b.SendAsync(new GoToServiceItem("nope"));
        var tom = f.Client("pc3");
        await WaitFor(() => tom.Status == ConnectionStatus.Connected);
        Assert.True((await tom.LoginAsync(f.Trainee.Id, "3333")).Ok);
        await tom.SendAsync(new GoToServiceItem("m1"));
        await Task.Delay(300);
        Assert.Equal("s2", a.Library!.Service!.CurrentId);

        // Saving the order again keeps where the service is.
        await a.SendAsync(new SaveServiceOrder(Sunday with { CurrentId = "s2", Name = "Sunday 7 Dec" }));
        await WaitFor(() => b.Library?.Service?.Name == "Sunday 7 Dec");
        Assert.Equal("s2", b.Library!.Service!.CurrentId);
    }
}
