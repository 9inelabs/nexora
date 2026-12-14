using System.Buffers.Binary;
using System.Text;
using Nexora.Audio.Engine;
using Nexora.Audio.Plugins;
using Nexora.Audio.Record;

namespace Nexora.Tests;

/// <summary>Change requests, phase 6: big files, recovery after a crash, sessions and export.</summary>
public class MultitrackTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-mt-" + Guid.NewGuid().ToString("N"));
    private string Usb => _dir + "-usb";

    public void Dispose()
    {
        foreach (var d in new[] { _dir, Usb })
            try { Directory.Delete(d, true); } catch { }
    }

    private Desk NewDesk() => new(_dir, launcher: new InProcessHostLauncher(), network: false);

    /// <summary>Records a short take of channels 1 to 3 and the main mix.</summary>
    private static Take Record(Desk desk, string name, string? session = null, int blocks = 100)
    {
        desk.Tape.Configure(s => s with { Armed = [1, 2, 3], RecordMain = true });
        var core = new EngineCore(32, 32, 64, 48000) { Mix = desk.Attach(32, 32, 64, 48000), Tape = desk.Tape };
        var take = desk.StartRecording(name, "Test", session: session);
        for (var b = 0; b < blocks; b++)
        {
            for (var ch = 0; ch < core.Inputs; ch++) Array.Fill(core.In[ch], 0.2f);
            core.Process(64);
        }
        desk.Tape.StopRecording();
        return take;
    }

    [Fact]
    public void A_small_file_is_plain_RIFF_with_room_kept_for_RF64()
    {
        var h = WavWriter.Header(1000, 500, 48000, 1, RecordFormat.Pcm24);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(h, 0, 4));
        Assert.Equal("JUNK", Encoding.ASCII.GetString(h, 12, 4));
        Assert.Equal(1000u, BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(76)));
    }

    [Fact]
    public void A_file_over_4_GB_becomes_RF64_and_reads_its_true_length()
    {
        const long data = 5_000_000_000L;
        var h = WavWriter.Header(data, data / 6, 48000, 2, RecordFormat.Pcm24);
        Assert.Equal("RF64", Encoding.ASCII.GetString(h, 0, 4));
        Assert.Equal("ds64", Encoding.ASCII.GetString(h, 12, 4));
        Assert.Equal(data, BinaryPrimitives.ReadInt64LittleEndian(h.AsSpan(28)));
        Assert.Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(76)));

        // The reader trusts ds64 (here the file is short, so it stops at what is really there).
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "big.wav");
        File.WriteAllBytes(f, [.. h, .. new byte[600]]);
        using var r = new WavReader(f);
        Assert.Equal(2, r.Channels);
        Assert.Equal(100, r.Frames);
    }

    [Fact]
    public void A_file_cut_short_is_mended_to_whole_frames()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "cut.wav");
        // As a power cut leaves it: the header still says 0, and half a frame at the end.
        File.WriteAllBytes(f, [.. WavWriter.Header(0, 0, 48000, 2, RecordFormat.Pcm24), .. new byte[6 * 1000 + 4]]);
        Assert.Equal(1000, WavWriter.Repair(f));
        Assert.Equal(WavWriter.HeaderBytes + 6000, new FileInfo(f).Length);
        var h = File.ReadAllBytes(f);
        Assert.Equal(6000u, BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(76)));
        using var r = new WavReader(f);
        Assert.Equal(1000, r.Frames);
    }

    [Fact]
    public void An_older_44_byte_file_can_still_be_mended()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "old.wav");
        var h = new byte[44];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(h, 0);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(h, 8);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(24), 48000);
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(32), 3);
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(34), 24);
        Encoding.ASCII.GetBytes("data").CopyTo(h, 36);
        File.WriteAllBytes(f, [.. h, .. new byte[3 * 500 + 2]]);
        Assert.Equal(500, WavWriter.Repair(f));
        Assert.Equal(1500u, BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(f).AsSpan(40)));
    }

    [Fact]
    public void A_recording_cut_short_is_recovered_when_NEX_Audio_starts_again()
    {
        string takeId;
        using (var desk = NewDesk())
        {
            takeId = Record(desk, "Sunday").Id;
            // Make it look as a crash leaves it: still marked as recording, with junk after the last whole frame.
            var dir = Directory.GetDirectories(desk.Tape.Folder).Single();
            var json = Path.Combine(dir, "take.json");
            File.WriteAllText(json, File.ReadAllText(json).Replace("\"open\": false", "\"open\": true"));
            using (var fs = new FileStream(Path.Combine(dir, "Main mix.wav"), FileMode.Append)) fs.Write(new byte[5]);
        }
        using var again = NewDesk();
        var info = Assert.Single(again.Tape.Takes());
        Assert.Equal(takeId, info.Id);
        Assert.False(info.Open);
        Assert.True(info.Recovered);
        Assert.Contains("Recovered", again.Tape.Status.Note);
        Assert.Equal(100 * 64 / 48000.0, info.Seconds, 3);
        using var r = new WavReader(Path.Combine(Directory.GetDirectories(again.Tape.Folder).Single(), "Main mix.wav"));
        Assert.Equal(100 * 64, r.Frames);
    }

    [Fact]
    public void Recordings_go_in_a_session_named_after_the_day_unless_one_is_given()
    {
        using var desk = NewDesk();
        Record(desk, "Rehearsal");
        Record(desk, "First service", session: "Easter Sunday");
        var takes = desk.Tape.Takes();
        Assert.Equal(Multitrack.DefaultSession(DateTime.Now), takes.Single(t => t.Name == "Rehearsal").Session);
        Assert.Equal("Easter Sunday", takes.Single(t => t.Name == "First service").Session);
        desk.Tape.SetSession(takes.Single(t => t.Name == "Rehearsal").Id, "Easter Sunday");
        Assert.All(desk.Tape.Takes(), t => Assert.Equal("Easter Sunday", t.Session));
    }

    [Fact]
    public async Task Export_copies_picked_tracks_named_by_channel()
    {
        using var desk = NewDesk();
        var take = Record(desk, "Sunday");
        var written = await desk.Tape.Export([take.Id], Usb, tracks: new HashSet<int> { 1, 0 });
        var folder = Assert.Single(written);
        Assert.Equal("Sunday", Path.GetFileName(folder));
        var files = Directory.GetFiles(folder, "*.wav").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(2, files.Count);
        Assert.Contains("Main mix.wav", files);
        // The card lets Studio on another PC keep channel numbers, markers and layout.
        Assert.True(File.Exists(Path.Combine(folder, Multitrack.ExportCardFile)));
        Assert.StartsWith("01 ", files.First(f => f != "Main mix.wav"));
        Assert.Null(desk.Tape.Status.Exporting);
        Assert.Contains("Exported", desk.Tape.Status.Note);
    }

    [Fact]
    public async Task A_whole_session_exports_each_recording_to_its_own_folder()
    {
        using var desk = NewDesk();
        var a = Record(desk, "Rehearsal", session: "Sunday");
        var b = Record(desk, "Service", session: "Sunday");
        var written = await desk.Tape.Export([a.Id, b.Id], Usb);
        Assert.Equal(2, written.Count);
        Assert.All(written, w => Assert.Equal(4, Directory.GetFiles(w, "*.wav").Length));
    }

    [Fact]
    public void Export_says_plainly_when_nothing_was_picked()
    {
        using var desk = NewDesk();
        var take = Record(desk, "Sunday");
        var ex = Assert.Throws<InvalidOperationException>(void () => _ = desk.Tape.Export([take.Id], Usb, tracks: new HashSet<int> { 20 }));
        Assert.Contains("no tracks", ex.Message);
    }
}
