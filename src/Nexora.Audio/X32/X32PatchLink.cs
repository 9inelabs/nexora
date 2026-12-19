using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Nexora.Audio.X32;

/// <summary>Dedicated connected UDP socket. Never rely on shadow-mix values or unsolicited subscriptions.</summary>
public sealed class X32PatchLink : IDisposable
{
    private readonly UdpClient _udp = new();
    private readonly string _address;
    public X32PatchLink(string address, int port = X32Client.DefaultPort)
    {
        _udp.Connect(IPAddress.Parse(address),port);
        _address = address;
    }
    public void Dispose() => _udp.Dispose();

    private async Task<OscMessage> Query(string path)
    {
        for (int i=0;i<3;i++)
        {
            using var timeout = new CancellationTokenSource(400);
            await _udp.SendAsync(new OscMessage(path).Encode());
            try
            {
                while (true)
                {
                    var packet = await _udp.ReceiveAsync(timeout.Token);
                    if (OscMessage.Decode(packet.Buffer) is {} m && m.Address == path) return m;
                }
            }
            catch (OperationCanceledException) { }
        }
        throw new TimeoutException($"No X32 reply for {path}. Check the link and firmware.");
    }

    private async Task<int> Read(string key) => (await Query(key)).Int(0)
        ?? throw new InvalidDataException($"Expected an integer at {key}.");

    public async Task<ConsoleRoutes> Scan()
    {
        var info = await Query("/xinfo");
        var snapshot = new ConsoleRoutes(new(_address,info.String(1) ?? "",info.String(2) ?? "",info.String(3) ?? ""),new());
        foreach (var key in X32Routing.Keys) snapshot.Values[key] = await Read(key);
        X32Routing.Validate(snapshot);
        return snapshot;
    }

    public static string Save(ConsolePatch patch,string directory)
    {
        Directory.CreateDirectory(directory);
        var name = Path.Combine(directory,$"routing-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.json");
        using var file = new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        JsonSerializer.Serialize(file,patch);
        file.Flush(true);
        return name;
    }

    public async Task Commit(ConsolePatch patch, string directory, Func<bool> permitted, bool restore = false)
    {
        X32Routing.Validate(patch.After);
        if (!permitted() || !patch.Before.Matches(await Scan()) || !permitted())
            throw new InvalidOperationException("Desk or console changed. Review the patch again.");
        if (!patch.Changes.Any()) return;
        Save(patch,directory);
        List<string> attempted = [];
        try
        {
            foreach (var key in restore ? patch.Changes.Reverse() : patch.Changes)
            {
                if (await Read(X32Routing.Switch) != 0 || await Read(key) != patch.Before[key] || !permitted())
                    throw new InvalidOperationException("Routing or lock changed during apply.");
                attempted.Add(key);
                await Set(key,patch.After[key]);
            }
            if (!patch.After.Matches(await Scan())) throw new InvalidOperationException("Final readback differs.");
        }
        catch (Exception error)
        {
            if (attempted.Count == 0) throw;
            try
            {
                // Never overwrite an unrelated edit. Restore only the values attempted here.
                var current = await Scan();
                patch.Recovery(current);
                foreach (var key in attempted.AsEnumerable().Reverse())
                {
                    int value = await Read(key);
                    if (value == patch.Before[key]) continue;
                    if (value != patch.After[key]) throw new InvalidOperationException();
                    await Set(key,patch.Before[key]);
                }
                if (!patch.Before.Matches(await Scan())) throw new InvalidOperationException();
            }
            catch
            {
                throw new InvalidOperationException($"Recovery unconfirmed. Keep outputs muted and check the backup. {error.Message}");
            }
            throw new InvalidOperationException($"Previous routing restored and verified. {error.Message}");
        }
    }

    private async Task Set(string path,int value)
    {
        await _udp.SendAsync(new OscMessage(path,value).Encode());
        await Task.Delay(12);
        if (await Read(path) != value) throw new InvalidOperationException($"Write not confirmed at {path}.");
    }
}
