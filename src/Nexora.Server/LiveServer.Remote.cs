using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Nexora.Core.Model;
using Nexora.Core.Protocol;
using Nexora.Core.Security;

namespace Nexora.Server;

/// <summary>
/// The web remote (a page for a phone or tablet on the church network: <c>http://live-output-pc:port/remote</c>)
/// and network triggers for Bitfocus Companion, a Stream Deck or any program that can call a web address.
/// </summary>
public sealed partial class LiveServer
{
    /// <summary>Runs macros started by a network trigger: allowed to do what the Live Output operator can.</summary>
    private static readonly UserInfo TriggerUser = new("trigger", "Network trigger", "NT", Role.LiveOutput, "");

    private static readonly JsonSerializerOptions Json = Wire.Options;

    private async Task<bool> HandleRemoteHttpAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (path != "/remote" && !path.StartsWith("/api/remote/") && !path.StartsWith("/api/trigger/")) return false;
        var remote = RemoteNow();
        if (!remote.Enabled)
        {
            ctx.Response.StatusCode = 404;
            await ctx.Response.WriteAsync("The remote is switched off in Settings on the Live Output PC.");
            return true;
        }
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (path == "/remote")
        {
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; img-src 'self' data:";
            await using var page = typeof(LiveServer).Assembly.GetManifestResourceStream("Nexora.Server.Remote.remote.html");
            if (page is not null) await page.CopyToAsync(ctx.Response.Body);
            return true;
        }
        if (path.StartsWith("/api/trigger/")) { await HandleTriggerAsync(ctx, path["/api/trigger/".Length..], remote); return true; }
        switch (path)
        {
            case "/api/remote/users" when HttpMethods.IsGet(ctx.Request.Method):
                await WriteJson(ctx, _store.Users().Where(u => !u.IsTrainee && u.MayRunLiveOutput).OrderBy(u => u.Name)
                    .Select(u => new { u.Id, u.Name, u.Initials }));
                return true;
            case "/api/remote/login" when HttpMethods.IsPost(ctx.Request.Method):
                await RemoteLoginAsync(ctx);
                return true;
        }
        if (RemoteUser(ctx) is not { } user)
        {
            ctx.Response.StatusCode = 401;
            await WriteJson(ctx, new { error = "Please sign in again." });
            return true;
        }
        switch (path)
        {
            case "/api/remote/state" when HttpMethods.IsGet(ctx.Request.Method):
                await WriteJson(ctx, RemoteState(user));
                return true;
            case "/api/remote/do" when HttpMethods.IsPost(ctx.Request.Method):
                RemoteAction? action;
                try { action = await JsonSerializer.DeserializeAsync<RemoteAction>(ctx.Request.Body, Json); }
                catch (JsonException) { action = null; }
                if (action is null) { ctx.Response.StatusCode = 400; return true; }
                var problems = await DoRemoteAsync(user, action, "Remote");
                await WriteJson(ctx, new { ok = problems.Count == 0, problems });
                return true;
        }
        ctx.Response.StatusCode = 404;
        return true;
    }

    private static async Task WriteJson(HttpContext ctx, object value)
    {
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(ctx.Response.Body, value, Json);
    }

    private UserInfo? RemoteUser(HttpContext ctx)
    {
        var auth = ctx.Request.Headers.Authorization.ToString();
        var token = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth[7..].Trim() : "";
        if (token.Length == 0 || !_tokens.TryGetValue(token, out var id)) return null;
        return _store.User(id) is { IsTrainee: false } u && u.MayRunLiveOutput ? u : null;
    }

    private sealed record RemoteLogin(string UserId, string Pin);

    /// <summary>The same PIN check (and lock-out after five wrong tries) as signing in on a PC.</summary>
    private async Task RemoteLoginAsync(HttpContext ctx)
    {
        RemoteLogin? l;
        try { l = await JsonSerializer.DeserializeAsync<RemoteLogin>(ctx.Request.Body, Json); }
        catch (JsonException) { l = null; }
        var user = l is null ? null : _store.User(l.UserId);
        if (l is null || user is null || user.IsTrainee || !user.MayRunLiveOutput)
        {
            await WriteJson(ctx, new { ok = false, error = "That person cannot use the remote." });
            return;
        }
        if (_lockouts.TryGetValue(user.Id, out var lo) && lo.Until > DateTime.UtcNow)
        {
            await WriteJson(ctx, new { ok = false, error = $"Too many wrong PINs. Try again in {(int)Math.Ceiling((lo.Until - DateTime.UtcNow).TotalSeconds)} seconds." });
            return;
        }
        if (!_store.CheckPin(user.Id, l.Pin))
        {
            var fails = lo.Fails + 1;
            _lockouts[user.Id] = fails >= 5 ? (0, DateTime.UtcNow.AddSeconds(30)) : (fails, DateTime.MinValue);
            _log.Write($"Wrong PIN for {user.Name} on the remote ({ctx.Connection.RemoteIpAddress})");
            await WriteJson(ctx, new { ok = false, error = "That PIN is not right. Try again." });
            return;
        }
        _lockouts.TryRemove(user.Id, out _);
        var token = PinHasher.NewToken();
        _tokens[token] = user.Id;
        _tokenCreated[token] = DateTime.UtcNow;
        SaveSessions();
        _log.Write($"{user.Name} signed in on the remote ({ctx.Connection.RemoteIpAddress})");
        await WriteJson(ctx, new { ok = true, token, name = user.Name });
    }

    /// <summary>What the remote shows: the service order, screens, Looks, macros and audience messages.</summary>
    private object RemoteState(UserInfo user)
    {
        lock (_gate)
        {
            var order = _store.ServiceOrder;
            return new
            {
                user = user.Name,
                church = _store.Branding.ChurchName,
                service = new
                {
                    order.Name,
                    order.CurrentId,
                    Items = order.Items.Select(i => new { i.Id, Kind = i.Kind.ToString(), i.Title, Sub = i.Kind == ServiceItemKind.Scripture ? i.Ref : i.Note }),
                },
                screens = _live.Screens.OrderBy(x => x.Order).Select(x => new { x.Id, x.Name, Kind = x.Kind.ToString(), Master = _live.Frame(x.Id).Master.ToString() }),
                look = _live.Look.Id,
                looks = new[] { new { Id = Look.NormalId, Name = "Normal" } }.Concat(_store.Looks.Select(l => new { l.Id, l.Name })),
                macros = _store.Macros.Select(m => new { m.Id, m.Name, m.Colour }),
                messages = _store.Messages.Select(m => new { m.Id, m.Name, m.Text, m.Fields }),
            };
        }
    }

    /// <summary>One press on the remote.</summary>
    public sealed record RemoteAction(string Action, string? Id = null, string? ScreenId = null, Dictionary<string, string>? Values = null);

    internal async Task<IReadOnlyList<string>> DoRemoteAsync(UserInfo user, RemoteAction a, string via)
    {
        if (a.Action == "macro") return await RunMacroAsync(user, a.Id ?? "", via);
        var s = ActingSession(user, via);
        foreach (var m in RemoteMessages(a)) Handle(s, m);
        return s.Notices();
    }

    private IEnumerable<Message> RemoteMessages(RemoteAction a)
    {
        switch (a.Action)
        {
            case "next": return MessagesFor(new MacroStep(MacroStepKind.ServiceNext));
            case "previous": return MessagesFor(new MacroStep(MacroStepKind.ServicePrevious));
            case "goto" when a.Id is not null: return [new GoToServiceItem(a.Id)];
            case "look": return [new SetLook(a.Id is null or Look.NormalId ? null : a.Id)];
            case "screen" when Enum.TryParse<ScreenAction>(a.Id, true, out var act):
                return MessagesFor(new MacroStep(MacroStepKind.Screen, ScreenId: a.ScreenId, Action: act));
            case "message":
                MessageTemplate? t;
                lock (_gate) t = _store.Messages.FirstOrDefault(x => x.Id == a.Id);
                if (t is null) return [];
                var show = t.Show(a.Values ?? new Dictionary<string, string>(), DateTime.UtcNow, 0);
                return ScreensFor(a.ScreenId).Select(id => (Message)new AudienceMessage(id, show)).ToList();
            case "clearMessage":
                return ScreensFor(a.ScreenId).Select(id => (Message)new AudienceMessage(id, null)).ToList();
            default: return [];
        }
    }

    /// <summary>
    /// <c>/api/trigger/{key}/macro/{name or id}</c>, <c>/api/trigger/{key}/next</c>, <c>/api/trigger/{key}/previous</c>,
    /// <c>/api/trigger/{key}/clear</c>. GET or POST, so the simplest tools can call them.
    /// </summary>
    private async Task HandleTriggerAsync(HttpContext ctx, string rest, RemoteSettings remote)
    {
        var parts = rest.Split('/', 3);
        if (parts.Length < 2 || !FixedTimeEquals(parts[0], remote.TriggerKey))
        {
            ctx.Response.StatusCode = 403;
            await WriteJson(ctx, new { ok = false, error = "Wrong trigger key." });
            return;
        }
        RemoteAction? action = parts[1] switch
        {
            "macro" when parts.Length == 3 => new RemoteAction("macro", Uri.UnescapeDataString(parts[2])),
            "next" => new RemoteAction("next"),
            "previous" => new RemoteAction("previous"),
            "clear" => new RemoteAction("screen", nameof(ScreenAction.ClearAll)),
            "logo" => new RemoteAction("screen", nameof(ScreenAction.Logo)),
            "black" => new RemoteAction("screen", nameof(ScreenAction.Black)),
            _ => null,
        };
        if (action is null)
        {
            ctx.Response.StatusCode = 404;
            await WriteJson(ctx, new { ok = false, error = "Unknown trigger." });
            return;
        }
        var problems = await DoRemoteAsync(TriggerUser, action, "Network trigger");
        await WriteJson(ctx, new { ok = problems.Count == 0, problems });
    }

    private static bool FixedTimeEquals(string a, string b) =>
        a.Length == b.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
}
