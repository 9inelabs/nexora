using Nexora.Core.Model;
using Nexora.Core.Online;
using Nexora.Core.Protocol;

namespace Nexora.Server;

/// <summary>
/// Planning Center Services: the Live Output PC signs in with a personal access token, lists the coming plans and
/// turns one into the service order. Calls run off the message loop; answers go back only to the PC that asked.
/// </summary>
public sealed partial class LiveServer
{
    private void HandlePlanningCenter(Session s, Message msg)
    {
        switch (msg)
        {
            case SavePlanningCenter m:
                if (!s.User!.IsAdmin) { Deny(s); return; }
                var creds = new PcoCredentials(m.AppId.Trim(), m.Secret.Trim());
                if (creds.AppId.Length > 200 || creds.Secret.Length > 200) return;
                lock (_gate) _store.PlanningCenter = creds;
                _log.Write(creds.IsSet ? $"{s.User.Name} connected Planning Center" : $"{s.User.Name} disconnected Planning Center");
                if (!creds.IsSet) { s.Send(new PlanningCenterInfo(false)); return; }
                // Check the token at once, so a typing mistake shows straight away.
                _ = AnswerAsync(s, "types", null);
                break;
            case AskPlanningCenter m:
                if (!MayPlanService(s.User!)) { Deny(s); return; }
                _ = AnswerAsync(s, m.What, m.TypeId);
                break;
            case ImportPlan m:
                if (!MayPlanService(s.User!)) { Deny(s); return; }
                if (Blocked(s)) return;
                _ = ImportPlanAsync(s, m);
                break;
        }
    }

    private PcoCredentials Pco() { lock (_gate) return _store.PlanningCenter; }

    private async Task AnswerAsync(Session s, string what, string? typeId)
    {
        var creds = Pco();
        if (!creds.IsSet) { s.Send(new PlanningCenterInfo(false)); return; }
        try
        {
            using var pco = new PlanningCenterClient(creds, _options.OnlineHandler);
            switch (what)
            {
                case "types":
                    s.Send(new PlanningCenterInfo(true, creds.Hint, Types: await pco.ServiceTypesAsync()));
                    break;
                case "plans" when typeId is { Length: > 0 }:
                    s.Send(new PlanningCenterInfo(true, creds.Hint, TypeId: typeId, Plans: await pco.PlansAsync(typeId)));
                    break;
                default:
                    s.Send(new PlanningCenterInfo(true, creds.Hint));
                    break;
            }
        }
        catch (PlanningCenterException ex) { s.Send(new PlanningCenterInfo(true, creds.Hint, Error: ex.Message)); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            s.Send(new PlanningCenterInfo(true, creds.Hint, Error: "Planning Center could not be reached. Is the Live Output PC on the internet?"));
        }
        catch (Exception ex)
        {
            _log.Write("Planning Center: " + ex.Message);
            s.Send(new PlanningCenterInfo(true, creds.Hint, Error: "Planning Center sent something NEXORA could not read."));
        }
    }

    private async Task ImportPlanAsync(Session s, ImportPlan m)
    {
        var creds = Pco();
        if (!creds.IsSet) { s.Send(new PlanningCenterInfo(false)); return; }
        try
        {
            using var pco = new PlanningCenterClient(creds, _options.OnlineHandler);
            var items = await pco.ItemsAsync(m.TypeId, m.PlanId);
            PlanImport.Result result;
            lock (_gate) result = PlanImport.Build(m.Name.Trim(), items, _store.Songs(), _store.MediaBin);
            if (result.NewSongs.Count > 0)
            {
                _store.SaveSongs(result.NewSongs);
                Broadcast(new SongsChanged(result.NewSongs, [], _store.SongsVersion));
            }
            lock (_gate) _store.ServiceOrder = result.Order;
            _log.Write($"{s.User!.Name} imported the Planning Center plan {m.Name} ({result.Order.Items.Count} items, {result.NewSongs.Count} new songs)");
            LibraryChanged();
            var done = $"{result.Order.Items.Count} items imported" + (result.NewSongs.Count > 0 ? $", {result.NewSongs.Count} new song(s) added to the library" : "") + ".";
            if (result.Notes.Count > 0) done += " " + string.Join(" ", result.Notes);
            s.Send(new PlanningCenterInfo(true, creds.Hint, Done: done));
        }
        catch (PlanningCenterException ex) { s.Send(new PlanningCenterInfo(true, creds.Hint, Error: ex.Message)); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            s.Send(new PlanningCenterInfo(true, creds.Hint, Error: "Planning Center could not be reached. Is the Live Output PC on the internet?"));
        }
        catch (Exception ex)
        {
            _log.Write("Planning Center import: " + ex.Message);
            s.Send(new PlanningCenterInfo(true, creds.Hint, Error: "That plan could not be imported: " + ex.Message));
        }
    }
}
