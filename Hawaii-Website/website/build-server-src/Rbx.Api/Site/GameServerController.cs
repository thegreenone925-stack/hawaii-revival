using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Rikorl game servers: one in-memory room per place, reachable over WebSocket at /gameserver?placeId=...
// The room relays player state, chat and shared world events between all browser clients in that place.
[ApiController]
public class GameServerController : ControllerBase
{
    static readonly ConcurrentDictionary<long, GameRoom> Rooms = new();

    [HttpGet("/gameserver")]
    public async Task Host(long placeId)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest) { Response.StatusCode = 400; return; }
        if (HttpContext.CurrentUserOrNull() is null) { Response.StatusCode = 401; return; }
        if (placeId <= 0) { Response.StatusCode = 400; return; }
        var room = Rooms.GetOrAdd(placeId, id => new GameRoom(id));
        using var ws = await HttpContext.WebSockets.AcceptWebSocketAsync();
        await room.RunAsync(ws, HttpContext.RequestAborted);
    }
}

public sealed class GameRoom(long placeId)
{
    sealed class Peer
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "";
        public bool Joined { get; set; }
        public WebSocket Socket { get; init; } = null!;
        public double X, Y, Z, Yaw;
        public string Anim { get; set; } = "idle";
        public SemaphoreSlim SendLock { get; } = new(1, 1);
    }

    readonly ConcurrentDictionary<string, Peer> _peers = new();

    int JoinedCount => _peers.Values.Count(p => p.Joined);

    static object PlayerDto(Peer p) => new
    {
        id = p.Id, name = p.Name, x = Math.Round(p.X, 2), y = Math.Round(p.Y, 2), z = Math.Round(p.Z, 2),
        yaw = Math.Round(p.Yaw, 3), anim = p.Anim,
    };

    async Task SendAsync(Peer peer, string json)
    {
        if (peer.Socket.State != WebSocketState.Open) return;
        await peer.SendLock.WaitAsync();
        try
        {
            if (peer.Socket.State == WebSocketState.Open)
                await peer.Socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException) { }
        finally { peer.SendLock.Release(); }
    }

    async Task BroadcastAsync(string json, string? except = null)
    {
        foreach (var p in _peers.Values)
            if (p.Id != except && p.Joined) await SendAsync(p, json);
    }

    public async Task RunAsync(WebSocket ws, CancellationToken ct)
    {
        var peer = new Peer { Socket = ws };
        _peers[peer.Id] = peer;
        var existing = _peers.Values.Where(p => p.Id != peer.Id && p.Joined).Select(PlayerDto).ToArray();
        await SendAsync(peer, JsonSerializer.Serialize(new { t = "welcome", id = peer.Id, placeId, players = existing }));

        var buf = new byte[8192];
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buf, ct);
                    if (r.MessageType == WebSocketMessageType.Close) goto done;
                    ms.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);
                if (r.MessageType != WebSocketMessageType.Text || ms.Length > 8192) continue;

                JsonDocument doc;
                try { doc = JsonDocument.Parse(ms.ToArray()); }
                catch (JsonException) { continue; }
                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) continue;
                    var t = root.TryGetProperty("t", out var te) ? te.GetString() : null;
                    switch (t)
                    {
                        case "hello":
                            peer.Name = CleanName(root.TryGetProperty("name", out var ne) ? ne.GetString() : null);
                            peer.X = Num(root, "x"); peer.Y = Num(root, "y"); peer.Z = Num(root, "z"); peer.Yaw = Num(root, "yaw");
                            peer.Anim = AnimOf(root);
                            peer.Joined = true;
                            await SendAsync(peer, JsonSerializer.Serialize(new { t = "you", id = peer.Id, name = peer.Name, count = JoinedCount }));
                            await BroadcastAsync(JsonSerializer.Serialize(new { t = "join", p = PlayerDto(peer) }), peer.Id);
                            await BroadcastAsync(JsonSerializer.Serialize(new { t = "count", n = JoinedCount }));
                            break;

                        case "pos":
                            if (!peer.Joined) break;
                            peer.X = Num(root, "x"); peer.Y = Num(root, "y"); peer.Z = Num(root, "z"); peer.Yaw = Num(root, "yaw");
                            peer.Anim = AnimOf(root);
                            await BroadcastAsync(JsonSerializer.Serialize(new
                            {
                                t = "pos", id = peer.Id, x = Math.Round(peer.X, 2), y = Math.Round(peer.Y, 2), z = Math.Round(peer.Z, 2),
                                yaw = Math.Round(peer.Yaw, 3), anim = peer.Anim,
                            }), peer.Id);
                            break;

                        case "chat":
                        {
                            if (!peer.Joined) break;
                            var msg = CleanChat(root.TryGetProperty("m", out var me) ? me.GetString() : null);
                            if (msg.Length == 0) break;
                            await BroadcastAsync(JsonSerializer.Serialize(new { t = "chat", id = peer.Id, name = peer.Name, m = msg }));
                            break;
                        }

                        case "coin":
                        {
                            var idx = (int)Num(root, "i");
                            if (idx < 0 || idx > 10000) break;
                            await BroadcastAsync(JsonSerializer.Serialize(new { t = "coin", id = peer.Id, i = idx }), peer.Id);
                            break;
                        }

                        case "reset":
                            await BroadcastAsync(JsonSerializer.Serialize(new { t = "reset", id = peer.Id }), peer.Id);
                            break;

                        case "ping":
                            await SendAsync(peer, "{\"t\":\"pong\"}");
                            break;
                    }
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        done:
        if (_peers.TryRemove(peer.Id, out _) && peer.Joined)
        {
            await BroadcastAsync(JsonSerializer.Serialize(new { t = "leave", id = peer.Id }));
            await BroadcastAsync(JsonSerializer.Serialize(new { t = "count", n = JoinedCount }));
        }
    }

    static double Num(JsonElement root, string key) =>
        root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : 0;

    static string AnimOf(JsonElement root)
    {
        var a = root.TryGetProperty("anim", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        return a is "walk" or "jump" ? a : "idle";
    }

    static string CleanName(string? s)
    {
        var sb = new StringBuilder();
        foreach (var ch in (s ?? "").Trim())
            if (!char.IsControl(ch) && sb.Length < 24) sb.Append(ch);
        return sb.Length == 0 ? "Player" : sb.ToString();
    }

    static string CleanChat(string? s)
    {
        var sb = new StringBuilder();
        foreach (var ch in (s ?? "").Trim())
            if (!char.IsControl(ch) && sb.Length < 140) sb.Append(ch);
        return sb.ToString();
    }
}
