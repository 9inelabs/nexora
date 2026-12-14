using Nexora.Audio.Dsp;
using Nexora.Audio.Engine;
using Nexora.Audio.Plugins;
using Nexora.Audio.Record;
using Nexora.Audio.Studio;

namespace Nexora.Tests;

/// <summary>Studio, phase 6: bouncing the mix, stems, each marker, aligned files, and loudness targets.</summary>
public class StudioBounceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-studio-bounce-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private const int Rate = 48000;
    private const long Frames = Rate * 6;

    /// <summary>Three channels of 6 s: a 1 kHz tone at 0.1, 0.2 and 0.3, and a session for them with markers at 2 s and 4 s.</summary>
    private (Take Take, StudioSession Session) Make()
    {
        Directory.CreateDirectory(_dir);
        var take = new Take { Id = "t", Name = "Sunday", SampleRate = Rate, Frames = Frames };
        for (var ch = 1; ch <= 3; ch++)
        {
            var file = $"{ch:00} Ch.wav";
            using (var w = new WavWriter(Path.Combine(_dir, file), Rate, 1, RecordFormat.Float32))
            {
                var buf = new float[Frames];
                for (var i = 0; i < Frames; i++) buf[i] = (float)(ch / 10.0 * Math.Sin(2 * Math.PI * 1000 * i / Rate));
                w.Write(buf);
            }
            take.Tracks.Add(new TakeTrack { Input = ch, Name = "Ch " + ch, File = file });
        }
        take.Markers.Add(new TakeMarker { Name = "Worship", Frame = 2 * Rate });
        take.Markers.Add(new TakeMarker { Name = "Sermon", Frame = 4 * Rate });
        return (take, StudioSession.FromTake(take, _dir));
    }

    private static StudioBounce.MixMaker NoMix => _ => (null, () => { });

    private static float[] Read(string path, out int channels)
    {
        using var r = new WavReader(path);
        channels = r.Channels;
        var buf = new float[r.Frames * r.Channels];
        r.Read(buf);
        return buf;
    }

    private static double Lufs(string path)
    {
        var data = Read(path, out var ch);
        var n = data.Length / ch;
        var l = new float[n];
        var r = new float[n];
        for (var i = 0; i < n; i++)
        {
            l[i] = data[i * ch];
            r[i] = data[i * ch + ch - 1];
        }
        var m = new LoudnessMeter(Rate);
        for (var at = 0; at < n; at += 1024)
        {
            var len = Math.Min(1024, n - at);
            m.Push(l[at..(at + len)], r[at..(at + len)], len);
        }
        m.Update();
        return m.Integrated;
    }

    [Fact]
    public void The_mix_bounces_as_Studio_plays_it_and_reaches_a_loudness_target()
    {
        var (take, s) = Make();
        var folder = Path.Combine(_dir, "out");
        var r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.Mix, 0, s.Length, RecordFormat.Float32, null, folder), NoMix, n => n);
        var file = Assert.Single(r.Files);
        var data = Read(file, out var ch);
        Assert.Equal(2, ch);
        Assert.Equal(Frames * 2, data.Length);
        // 0.1 + 0.2 + 0.3 at the tone's peak (a quarter of a 1 kHz cycle in), centre panned.
        Assert.Equal(0.6f, data[12 * 2], 2);

        // To -20 LUFS: measured again from the file, it is there.
        var progress = new List<double>();
        r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.Mix, Rate, 5 * Rate, RecordFormat.Float32, -20, Path.Combine(_dir, "loud")), NoMix, n => n,
            progress.Add);
        Assert.Equal(-20, r.Lufs, 0.3);
        Assert.Equal(-20, Lufs(r.Files[0]), 0.3);
        Assert.Equal(1.0, progress[^1]);
        Assert.Equal(4 * Rate * 2, Read(r.Files[0], out _).Length);

        // To 0 LUFS would push the peak over the ceiling: it stops at -1 dBTP instead.
        r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.Mix, 0, s.Length, RecordFormat.Float32, 0, Path.Combine(_dir, "hot")), NoMix, n => n);
        Assert.True(r.TruePeak <= StudioBounce.PeakCeiling + 0.2, $"true peak {r.TruePeak}");
        Assert.True(r.Lufs < -0.7, $"loudness {r.Lufs}");
    }

    [Fact]
    public void Stems_markers_and_aligned_files()
    {
        var (take, s) = Make();
        StudioGroups.NewFolder(s, "Band", ["t1", "t2"]);
        s.Track("t3")!.GainDb = -6;

        var r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.TrackStems, 0, s.Length, RecordFormat.Float32, null, Path.Combine(_dir, "stems")), NoMix, n => n);
        Assert.Equal(["01 Ch 1.wav", "02 Ch 2.wav", "03 Ch 3.wav"], r.Files.Select(Path.GetFileName));
        Assert.Equal(0.2f, Read(r.Files[1], out _)[12 * 2], 2);
        Assert.Equal(0.3f * StudioRenderer.Db(-6), Read(r.Files[2], out _)[12 * 2], 2);
        // The main mix track (muted) makes no stem.

        r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.FolderStems, 0, s.Length, RecordFormat.Float32, null, Path.Combine(_dir, "folders")), NoMix, n => n);
        Assert.Equal(["01 Band.wav", "02 Ch 3.wav"], r.Files.Select(Path.GetFileName));
        Assert.Equal(0.3f, Read(r.Files[0], out _)[12 * 2], 2);

        // From 1 s: "Start" up to Worship, Worship to Sermon, Sermon to the end.
        r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.Markers, Rate, s.Length, RecordFormat.Pcm24, null, Path.Combine(_dir, "marks")), NoMix, n => n);
        Assert.Equal(["01 Start.wav", "02 Worship.wav", "03 Sermon.wav"], r.Files.Select(Path.GetFileName));
        Assert.Equal([Rate * 2, Rate * 4, Rate * 4], r.Files.Select(f => Read(f, out _).Length));

        // Aligned: mono, every file from the start, no track level.
        r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.Aligned, 0, s.Length, RecordFormat.Float32, null, Path.Combine(_dir, "aligned")), NoMix, n => n);
        Assert.Equal(3, r.Files.Count);
        var a3 = Read(r.Files[2], out var ch3);
        Assert.Equal(1, ch3);
        Assert.Equal(Frames, a3.Length);
        Assert.Equal(0.3f, a3[12], 3);
    }

    [Fact]
    public async Task The_desk_bounces_in_the_background()
    {
        var data = Path.Combine(_dir, "data");
        using var desk = new Desk(data, launcher: new InProcessHostLauncher(), network: false);
        desk.Tape.Configure(x => x with { Armed = [1, 2], RecordMain = false });
        var core = new EngineCore(32, 32, 64, 48000) { Mix = desk.Attach(32, 32, 64, 48000), Tape = desk.Tape, Studio = desk.Studio };
        desk.StartRecording("Sunday", "Test");
        for (var b = 0; b < 300; b++)
        {
            for (var c = 0; c < 2; c++) Array.Fill(core.In[c], (c + 1) / 10f);
            core.Process(64);
        }
        await Task.Delay(50);
        desk.StopRecording();
        // Through Studio's own mix, copied from the desk.
        desk.StudioOp("mix.start", k => k == "from" ? "snapshot" : null);
        desk.StudioBounce(k => k == "format" ? "float32" : null);
        for (var i = 0; i < 200 && desk.Studio.IsBouncing; i++) await Task.Delay(25);
        var st = desk.Studio.Status;
        Assert.Equal(-1, st.Bounce);
        Assert.StartsWith("Bounced to", st.Note);
        var file = Path.Combine(st.BounceFolder!, Assert.Single(st.BounceFiles!));
        Assert.True(File.Exists(file));
        Assert.Contains(Path.Combine(data, "Bounces"), file);
        Assert.Equal(300 * 64 * 2, Read(file, out _).Length);
    }
    [Fact]
    public void Mp3_bounces_come_out_as_mp3_files_at_the_bit_rate_asked_with_the_length_tag_and_aligned_files_stay_wav()
    {
        Assert.True(Mp3Writer.Available);
        var (take, s) = Make();
        var r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.Markers, 0, s.Length, RecordFormat.Pcm24, -16, Path.Combine(_dir, "mp3"), 192), NoMix, n => n);
        Assert.Equal(["01 Start.mp3", "02 Worship.mp3", "03 Sermon.mp3"], r.Files.Select(Path.GetFileName));
        var bytes = File.ReadAllBytes(r.Files[1]);
        // An MPEG frame sync at the very start, the LAME length tag ("Info" for constant bit rate) inside it.
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xE0, bytes[1] & 0xE0);
        var head = System.Text.Encoding.ASCII.GetString(bytes, 0, 400);
        Assert.Contains("Info", head);
        Assert.Contains("LAME", head);
        // 2 s at 192 kbit/s is about 48 kB.
        Assert.InRange(bytes.Length, 40_000, 56_000);
        Assert.False(File.Exists(r.Files[0] + ".part"));
        Assert.InRange(r.Lufs, -16.6, -15.4);

        r = StudioBounce.Run(_dir, take, s, new BounceOptions(BounceWhat.Aligned, 0, s.Length, RecordFormat.Float32, null, Path.Combine(_dir, "al"), 320), NoMix, n => n);
        Assert.All(r.Files, f => Assert.EndsWith(".wav", f));
    }
}
