using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Nexora.Audio.Mix;
using Nexora.Audio.X32;
using static Nexora.Audio.X32.X32Routing;

namespace Nexora.Tests;

public class X32RoutingTests
{
    private static ConsoleRoutes State()
    {
        var v = Keys.ToDictionary(k => k,_ => 0);
        for (int i=1;i<=32;i++) v[Source(i)] = i;
        for (int i=0;i<4;i++) v[Bank("CARD",i)] = v[Bank("IN",i)] = i;
        return new(new("127.0.0.1","FOH","X32","4.09"),v);
    }

    private static MixState Show()
    {
        var mix = MixRig.Plain();
        LiveRack.Apply(mix,new("Lead",[23],24));
        LiveRack.Apply(mix,new("Vox",[1,2,3],4,Group:true));
        return mix;
    }

    [Fact]
    public void Preserves_unselected_slots_and_tracks_group_sources()
    {
        var s = State();
        s.Values[Bank("IN",2)] = 10;
        var p = Plan(s,Show(),[new(24,23),new(4,4)]);
        Assert.Equal("Local 01, Local 02, Local 03",p.Rows[1].Source);
        Assert.Equal(152,Slot(p.After,23));
        Assert.Equal(132,Slot(p.After,4));
        foreach (int i in Enumerable.Range(1,32).Except([4,23])) Assert.Equal(Slot(s,i),Slot(p.After,i));
        Assert.Empty(Plan(p.After,Show(),[new(24,23),new(4,4)]).Changes);
        Assert.True(p.Recovery(p.After).After.Matches(s));
    }

    [Fact]
    public void Conflicts_and_external_edits_block_writes()
    {
        var mix = Show();
        foreach (var (key,value) in new[] { (Switch,1),(Bank("IN",2),18),(Bank("PLAY",0),22),(Bank("AES50A",3),34),
            (Bank("CARD",2),16),(Source(22),23),(Aux(3),23),(Bank("IN",2),24) })
        {
            var s = State();
            s.Values[key] = value;
            Assert.Throws<InvalidOperationException>(() => Plan(s,mix,[new(24,23)]));
        }
        Assert.Throws<InvalidOperationException>(() => Plan(State(),mix,[new(24,23),new(4,23)]));
        Assert.Throws<InvalidOperationException>(() => Plan(State(),mix,[new(1,1)]));
        var plan = Plan(State(),mix,[new(24,23)]);
        var other = State();
        other.Values[User(23)] = 101;
        Assert.Throws<InvalidOperationException>(() => plan.Recovery(other));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Osc_readback_and_rollback(bool rejectBank)
    {
        var state = State();
        using var peer = new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
        using var client = new X32PatchLink("127.0.0.1",((IPEndPoint)peer.Client.LocalEndPoint!).Port);
        var dir = Directory.CreateTempSubdirectory();
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        async Task Serve()
        {
            while (true)
            {
                var r = await peer.ReceiveAsync(lifetime.Token);
                var m = OscMessage.Decode(r.Buffer)!;
                if (m.Int(0) is int value)
                {
                    Assert.Contains(m.Address,Writable);
                    if (!rejectBank || m.Address != Bank("IN",2)) state.Values[m.Address] = value;
                    continue;
                }
                var reply = m.Address == "/xinfo" ? new OscMessage("/xinfo","127.0.0.1","FOH","X32","4.09")
                    : new OscMessage(m.Address,state[m.Address]);
                await peer.SendAsync(reply.Encode(),r.RemoteEndPoint);
            }
        }
        var server = Serve();
        try
        {
            var patch = Plan(await client.Scan(),Show(),[new(24,23)]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.Commit(patch,dir.FullName,() => false));
            Assert.Empty(dir.GetFiles());
            if (rejectBank)
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.Commit(patch,dir.FullName,() => true));
                Assert.Contains("restored and verified",error.Message);
            }
            else
            {
                await client.Commit(patch,dir.FullName,() => true);
                Assert.True(patch.After.Matches(await client.Scan()));
                var backup = JsonSerializer.Deserialize<ConsolePatch>(File.ReadAllText(dir.GetFiles().Single().FullName))!;
                await client.Commit(backup.Recovery(await client.Scan()),dir.FullName,() => true,true);
            }
            Assert.True(State().Matches(await client.Scan()));
        }
        finally
        {
            lifetime.Cancel();
            try { await server; } catch (OperationCanceledException) { }
            dir.Delete(true);
        }
    }
}
