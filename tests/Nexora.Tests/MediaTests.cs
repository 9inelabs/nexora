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

/// <summary>Live Stream Input: HQ's link saved once in the media bin, pulled by the Live Output PC.</summary>
public class StreamTests
{
    static StreamTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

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

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc123", true, "YouTube")]
    [InlineData("https://youtu.be/abc123", true, "YouTube")]
    [InlineData("https://www.facebook.com/hq/videos/123", true, "Facebook")]
    [InlineData("https://cdn.example.org/live/index.m3u8", false, "HLS")]
    [InlineData("https://cdn.example.org/live/index.m3u8?token=1", false, "HLS")]
    [InlineData("rtmp://live.example.org/app/key", false, "RTMP")]
    [InlineData("rtsp://192.168.1.20:554/stream1", false, "RTSP")]
    [InlineData("srt://10.0.0.5:9000", false, "SRT")]
    [InlineData("https://example.org/watch-live", true, "Web page")]
    public void Links_are_read_or_played_as_they_are(string url, bool read, string kind)
    {
        Assert.Null(StreamLinks.Problem(url));
        Assert.Equal(read, StreamLinks.NeedsReading(url));
        Assert.Equal(kind, StreamLinks.Describe(url));
    }

    [Theory]
    [InlineData("")]
    [InlineData("youtube.com/live")]
    [InlineData("file:///C:/secret.mp4")]
    [InlineData("https://a b.com/x")]
    [InlineData("javascript:alert(1)")]
    public void Bad_links_are_refused_in_plain_words(string url) => Assert.NotNull(StreamLinks.Problem(url));

    [Fact]
    public void A_stream_never_ends_by_itself()
    {
        var hq = new MediaInfo("stream-1", "HQ", MediaKind.Stream, 0, 0, 0, "YouTube", null, null, null, new LiveLink("https://youtu.be/x"));
        var p = new MediaPlay(hq, true, DateTime.UtcNow.AddHours(-3), 0, false, 0, 0, 100, null, false, 1);
        Assert.False(p.Finished(DateTime.UtcNow));
        Assert.Equal(0, p.Left(DateTime.UtcNow));
        Assert.True(hq.HasSound);
    }

    [Fact]
    public async Task A_Media_PC_saves_HQs_link_once_and_every_PC_sees_it()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");
        await using var daniel = await SignedIn(f, "pc1", f.Daniel, "2222");

        await mary.SendAsync(new SaveStream(null, "HQ Sunday service", new LiveLink(" https://www.youtube.com/@hq/live ", 720, 6000), "Sunday"));
        await WaitFor(() => daniel.Library?.MediaBin?.Any(m => m.IsStream) == true);
        var hq = daniel.Library!.MediaBin!.Single(m => m.IsStream);
        Assert.StartsWith("stream-", hq.File);
        Assert.Equal("HQ Sunday service", hq.Title);
        Assert.Equal("YouTube", hq.Codec);
        Assert.Equal("Sunday", hq.Folder);
        Assert.Equal(new LiveLink("https://www.youtube.com/@hq/live", 720, 6000), hq.Stream);

        // Changing it keeps the same entry (and its place in the playlist).
        await mary.SendAsync(new SaveMediaBin(mary.Library!.MediaBin!, [hq.File]));
        await WaitFor(() => mary.Library?.MediaPlaylist?.Contains(hq.File) == true);
        await mary.SendAsync(new SaveStream(hq.File, "HQ", new LiveLink("https://cdn.example.org/hq/index.m3u8", 4321, 99999), "Sunday"));
        await WaitFor(() => mary.Library?.MediaBin?.Single(m => m.IsStream).Title == "HQ");
        var changed = mary.Library!.MediaBin!.Single(m => m.IsStream);
        Assert.Equal(hq.File, changed.File);
        Assert.Equal("HLS", changed.Codec);
        Assert.Equal(1080, changed.Stream!.MaxHeight);
        Assert.Equal(15000, changed.Stream.BufferMs);
        Assert.Contains(hq.File, mary.Library.MediaPlaylist!);

        // Removing a stream has no file to delete.
        var removedFiles = new List<string>();
        f.RemovedMedia = removedFiles;
        await mary.SendAsync(new SaveMediaBin([], [], [hq.File]));
        await WaitFor(() => mary.Library?.MediaBin?.Any(m => m.IsStream) == false);
        Assert.Empty(removedFiles);
    }

    [Fact]
    public async Task Bad_links_and_PCs_without_the_Media_role_are_refused()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");
        await using var daniel = await SignedIn(f, "pc1", f.Daniel, "2222");
        Notice? notice = null;
        mary.NoticeReceived += n => notice = n;
        await mary.SendAsync(new SaveStream(null, "HQ", new LiveLink("youtube.com/live"), null));
        await WaitFor(() => notice is not null);
        Assert.Contains("https://", notice!.Text);

        Notice? denied = null;
        daniel.NoticeReceived += n => denied = n;
        await daniel.SendAsync(new SaveStream(null, "HQ", new LiveLink("https://youtu.be/x"), null));
        await WaitFor(() => denied is not null);
        await Task.Delay(200);
        Assert.DoesNotContain(mary.Library?.MediaBin ?? [], m => m.IsStream);
    }

    [Fact]
    public async Task A_stream_plays_with_the_link_from_the_bin_and_is_opened_on_the_engine_when_picked()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var engine = f.Client("live", ClientKind.OutputEngine);
        MediaPreload? got = null;
        engine.MessageReceived += m => { if (m is MediaPreload p) got = p; };
        await WaitFor(() => engine.Status == ConnectionStatus.Connected);
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");
        await mary.SendAsync(new SaveStream(null, "HQ", new LiveLink("https://cdn.example.org/hq/index.m3u8", 720), null));
        await WaitFor(() => mary.Library?.MediaBin?.Any(m => m.IsStream) == true);
        var hq = mary.Library!.MediaBin!.Single(m => m.IsStream);

        await mary.SendAsync(new MediaPreload(hq.File));
        await WaitFor(() => got is not null);
        Assert.Equal(hq, got!.Stream);

        // A PC cannot slip in another address: the bin's link is the one that plays.
        var forged = hq with { Stream = new LiveLink("rtmp://elsewhere/x") };
        await mary.SendAsync(new MediaCommand(new MediaPlay(forged, true, DateTime.UtcNow, 0, false, 0, 0, 100, null, false, 7)));
        await WaitFor(() => mary.Snapshot.Frames.Any(fr => fr.Items.Any(i => i.Content.Media is not null)));
        var playing = mary.Snapshot.Frames.SelectMany(fr => fr.Items).First(i => i.Content.Media is not null).Content.Media!;
        Assert.Equal(hq.Stream, playing.Media.Stream);

        // Changing the link while it plays: the screens and the engine take the new one.
        got = null;
        await mary.SendAsync(new SaveStream(hq.File, "HQ", new LiveLink("https://cdn.example.org/hq/backup.m3u8", 480), null));
        await WaitFor(() => mary.Snapshot.Frames.SelectMany(fr => fr.Items).Any(i => i.Content.Media?.Media.Stream?.MaxHeight == 480));
        await WaitFor(() => got is not null);
        Assert.Equal("https://cdn.example.org/hq/backup.m3u8", got!.Stream!.Stream!.Url);

        // One that is not in the bin does not play.
        await mary.SendAsync(new MediaCommand(null));
        await WaitFor(() => mary.Snapshot.Frames.All(fr => fr.Items.All(i => i.Content.Media is null)));
        Notice? notice = null;
        mary.NoticeReceived += n => notice = n;
        await mary.SendAsync(new MediaCommand(new MediaPlay(hq with { File = "stream-made-up" }, true, DateTime.UtcNow, 0, false, 0, 0, 100, null, false, 8)));
        await WaitFor(() => notice is not null);
        Assert.All(mary.Snapshot.Frames, fr => Assert.All(fr.Items, i => Assert.Null(i.Content.Media)));
    }
}

public class LinkReaderTests
{
    [Fact]
    public void A_live_stream_carries_the_headers_the_site_wants()
    {
        const string json = """
            {"id":"x","is_live":true,"format_id":"96","protocol":"m3u8_native","height":1080,"vcodec":"avc1.640028","url":"https://manifest.googlevideo.com/a.m3u8","http_headers":{"User-Agent":"Mozilla/5.0 (SMART-TV)","Referer":"https://www.youtube.com/"}}
            """;
        var r = StreamLinks.ParseInfo("[debug] noise\n" + json);
        Assert.NotNull(r);
        Assert.Equal("https://manifest.googlevideo.com/a.m3u8", r!.Video);
        Assert.Null(r.Audio);
        Assert.Equal("Mozilla/5.0 (SMART-TV)", r.UserAgent);
        Assert.Equal("https://www.youtube.com/", r.Referer);
        Assert.Contains("live", r.Detail);
    }

    [Fact]
    public void Separate_picture_and_sound_are_both_read()
    {
        const string json = """
            {"id":"x","url":null,"requested_formats":[
              {"format_id":"137","protocol":"https","height":1080,"vcodec":"avc1","url":"https://v.example/video","http_headers":{"User-Agent":"UA-1"}},
              {"format_id":"140","protocol":"https","vcodec":"none","acodec":"mp4a","url":"https://v.example/audio","http_headers":{"User-Agent":"UA-1"}}]}
            """;
        var r = StreamLinks.ParseInfo(json.Replace("\r", "").Replace("\n", ""));
        Assert.NotNull(r);
        Assert.Equal("https://v.example/video", r!.Video);
        Assert.Equal("https://v.example/audio", r.Audio);
        Assert.Equal("UA-1", r.UserAgent);
    }

    [Fact]
    public void Nothing_readable_gives_null() => Assert.Null(StreamLinks.ParseInfo("ERROR: nope"));

    [Fact]
    public void Versions_compare_as_dates()
    {
        Assert.True(StreamLinks.Newer("2026.11.23", "2026.11.4"));
        Assert.False(StreamLinks.Newer("2026.10.30", "2026.11.4"));
        Assert.True(StreamLinks.Newer("2026.11.4", null));
        Assert.False(StreamLinks.Newer(null, "2026.11.4"));
    }

    [Fact]
    public void The_quality_limit_goes_into_the_format_choice()
    {
        Assert.Equal("bv*[height<=720]+ba/b[height<=720]/bv*[height<=720]/b", StreamLinks.Format(720));
        Assert.Equal("bv*+ba/b/bv*/b", StreamLinks.Format(0));
    }

    [Theory]
    [InlineData("ERROR: [youtube] abc: This live event will begin in 2 hours.", "not live yet")]
    [InlineData("ERROR: [youtube] abc: Private video. Sign in if you've been granted access", "sign-in")]
    [InlineData("ERROR: [youtube] abc: Unable to download API page: <urlopen error Tunnel connection failed>", "cannot reach the internet")]
    [InlineData("ERROR: Unsupported URL: https://example.org/", ".m3u8")]
    public void yt_dlp_errors_become_plain_words(string error, string expect) =>
        Assert.Contains(expect, StreamLinks.Explain("WARNING: x\n" + error));
}
