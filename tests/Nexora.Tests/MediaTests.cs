using System.Diagnostics;
using Nexora.Core.Live;
using Nexora.Core.Model;
using Nexora.Core.Net;
using Nexora.Core.Protocol;
using Nexora.Server;

namespace Nexora.Tests;

/// <summary>Media &amp; Playback: a shared media bin on the Live Output PC, driven from any PC with the Media role.</summary>
public class MediaTests
{
    static MediaTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

    private static async Task WaitFor(Func<bool> condition, int ms = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > ms) throw new TimeoutException("Condition not met in time");
            await Task.Delay(10);
        }
    }

    private static async Task<NexoraClient> SignedIn(ServerFixture f, string pc, UserInfo user, string pin)
    {
        var c = f.Client(pc);
        await WaitFor(() => c.Status == ConnectionStatus.Connected);
        var r = await c.LoginAsync(user.Id, pin);
        Assert.True(r.Ok, r.Error);
        return c;
    }

    private static string TempFile(string name, int bytes, byte fill = 1)
    {
        var dir = Path.Combine(Path.GetTempPath(), "nexora-media-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, Enumerable.Repeat(fill, bytes).ToArray());
        return path;
    }

    private static MediaPlay Play(MediaInfo m, bool audience, bool stage) =>
        new(m, true, DateTime.UtcNow, 0, false, 0, 0, 100, null, false, 42, audience, stage);

    [Fact]
    public void Media_is_its_own_section_for_the_Media_role_and_Live_Output()
    {
        Assert.Contains(Sections.Pickable, s => s.Kind == SectionKind.Media);
        Assert.True(Sections.UserMayOpen(Role.Media, SectionKind.Media));
        Assert.True(Sections.UserMayOpen(Role.LiveOutput, SectionKind.Media));
        Assert.False(Sections.UserMayOpen(Role.Scripture, SectionKind.Media));
        Assert.False(Sections.Get(SectionKind.Media).ToScreens);
    }

    [Fact]
    public void Kinds_come_from_the_file_name()
    {
        Assert.Equal(MediaKind.Video, LiveServer.MediaKindOf("Welcome.MP4"));
        Assert.Equal(MediaKind.Video, LiveServer.MediaKindOf("loop.webm"));
        Assert.Equal(MediaKind.Video, LiveServer.MediaKindOf("party.gif"));
        Assert.Equal(MediaKind.Image, LiveServer.MediaKindOf("notice.png"));
        Assert.Equal(MediaKind.Audio, LiveServer.MediaKindOf("walk in.mp3"));
        Assert.Null(LiveServer.MediaKindOf("notes.docx"));
        Assert.Equal("Sunday_ welcome_.mp4", LiveServer.CleanMediaName("Sunday: welcome?.MP4"));
    }

    [Fact]
    public void A_sound_file_ends_like_a_video()
    {
        var song = new MediaInfo("song.mp3", "Song", MediaKind.Audio, 10, 0, 0, "mp3", null, null);
        var start = DateTime.UtcNow;
        var p = new MediaPlay(song, true, start, 0, false, 0, 0, 100, null, false, 1);
        Assert.False(p.Finished(start.AddSeconds(5)));
        Assert.True(p.Finished(start.AddSeconds(11)));
        Assert.Equal(5, p.Left(start.AddSeconds(5)), 1);
    }

    [Fact]
    public async Task A_Media_PC_adds_files_and_every_PC_sees_the_bin()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");
        await using var daniel = await SignedIn(f, "pc1", f.Daniel, "2222");

        var info = await mary.AddMediaAsync(TempFile("Welcome.mp4", 5000), "Sunday");
        Assert.Equal("Welcome.mp4", info.File);
        Assert.Equal("Sunday", info.Folder);
        Assert.True(File.Exists(Path.Combine(f.Dir, "videos", "Welcome.mp4")));
        await WaitFor(() => daniel.Library?.MediaBin?.Any(m => m.File == "Welcome.mp4" && m.Folder == "Sunday") == true);

        // The same file again is stored once; a different file with the same name gets its own.
        var again = await mary.AddMediaAsync(TempFile("Welcome.mp4", 5000), null);
        Assert.Equal("Welcome.mp4", again.File);
        var other = await mary.AddMediaAsync(TempFile("Welcome.mp4", 7000), null);
        Assert.Equal("Welcome (2).mp4", other.File);
        await WaitFor(() => daniel.Library?.MediaBin?.Count == 2);
        // Adding a file again keeps the folder it was put in.
        Assert.Equal("Sunday", daniel.Library!.MediaBin!.First(m => m.File == "Welcome.mp4").Folder);

        await Assert.ThrowsAsync<InvalidOperationException>(() => mary.AddMediaAsync(TempFile("notes.docx", 10), null));
    }

    [Fact]
    public async Task Without_the_Media_role_nothing_is_added_or_played()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var daniel = await SignedIn(f, "pc1", f.Daniel, "2222");
        await Assert.ThrowsAsync<InvalidOperationException>(() => daniel.AddMediaAsync(TempFile("x.mp4", 100), null));

        Notice? notice = null;
        daniel.NoticeReceived += n => notice = n;
        await daniel.SendAsync(new MediaCommand(Play(new MediaInfo("x.mp4", "X", MediaKind.Video, 5, 0, 0, null, null, null), true, false)));
        await WaitFor(() => notice is not null);
        Assert.DoesNotContain(daniel.Snapshot.Frames, fr => fr.Items.Any(i => i.Content.Media is not null));
    }

    [Fact]
    public async Task Media_goes_to_the_stage_the_audience_or_both()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");
        var clip = await mary.AddMediaAsync(TempFile("clip.mp4", 3000), null);
        bool On(ScreenKind kind) => mary.Snapshot.Screens.Where(s => s.Kind == kind)
            .All(s => mary.Snapshot.FrameFor(s.Id)!.Items.Any(i => i.Content.Media is not null));
        bool Off(ScreenKind kind) => mary.Snapshot.Screens.Where(s => s.Kind == kind)
            .All(s => mary.Snapshot.FrameFor(s.Id)!.Items.All(i => i.Content.Media is null));

        await mary.SendAsync(new MediaCommand(Play(clip, audience: false, stage: true)));
        await WaitFor(() => On(ScreenKind.Stage) && Off(ScreenKind.Audience) && Off(ScreenKind.Broadcast));

        await mary.SendAsync(new MediaCommand(Play(clip, audience: true, stage: true)));
        await WaitFor(() => On(ScreenKind.Stage) && On(ScreenKind.Audience) && On(ScreenKind.Broadcast));

        await mary.SendAsync(new MediaCommand(Play(clip, audience: true, stage: false)));
        await WaitFor(() => Off(ScreenKind.Stage) && On(ScreenKind.Audience));

        await mary.SendAsync(new MediaCommand(null));
        await WaitFor(() => Off(ScreenKind.Stage) && Off(ScreenKind.Audience));
    }

    [Fact]
    public async Task Folders_playlist_and_removal_are_shared()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");
        var a = await mary.AddMediaAsync(TempFile("a.mp4", 1000), null);
        var b = await mary.AddMediaAsync(TempFile("b.mp3", 1000), null);
        Assert.Equal(MediaKind.Audio, b.Kind);
        await WaitFor(() => mary.Library?.MediaBin?.Count == 2);

        await mary.SendAsync(new SaveMediaBin([a with { Folder = "Offering", Title = "Offering loop" }, b], [b.File, a.File]));
        await WaitFor(() => mary.Library?.MediaPlaylist?.SequenceEqual([b.File, a.File]) == true);
        var saved = mary.Library!.MediaBin!.First(m => m.File == a.File);
        Assert.Equal("Offering", saved.Folder);
        Assert.Equal("Offering loop", saved.Title);

        // A file playing now is not removed; the other one is, with its file.
        await mary.SendAsync(new MediaCommand(Play(a, true, false)));
        await WaitFor(() => mary.Snapshot.Frames.Any(fr => fr.Items.Any(i => i.Content.Media is not null)));
        await mary.SendAsync(new SaveMediaBin([], [], [a.File, b.File]));
        await WaitFor(() => mary.Library?.MediaBin?.Count == 1);
        Assert.Equal(a.File, mary.Library!.MediaBin!.Single().File);
        Assert.False(File.Exists(Path.Combine(f.Dir, "videos", b.File)));
        Assert.Equal([], mary.Library.MediaPlaylist);
    }

    [Fact]
    public async Task Picking_a_file_opens_it_on_the_output_engine()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var engine = f.Client("live", ClientKind.OutputEngine);
        MediaPreload? got = null;
        engine.MessageReceived += m => { if (m is MediaPreload p) got = p; };
        await WaitFor(() => engine.Status == ConnectionStatus.Connected);
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");
        await mary.SendAsync(new MediaPreload("clip.mp4"));
        await WaitFor(() => got is not null);
        Assert.Equal("clip.mp4", got!.File);
    }
}
