using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;

namespace Rbx.Api.Infrastructure;

public class GameJob
{
    public Guid Id { get; init; }
    public long PlaceId { get; init; }
    public int Port { get; init; }
    
    public long? PrivateId { get; init; }
    public Process? Process { get; init; }
    public DateTime Started { get; init; } = DateTime.UtcNow;
    public DateTime LastBeat { get; set; }
    
    public DateTime LastBusy { get; set; } = DateTime.UtcNow;
    public long[] Players { get; set; } = [];
}







public class GameJobs(IConfiguration config, ILogger<GameJobs> log) : BackgroundService
{
    TimeSpan IdleLimit => TimeSpan.FromMinutes(Math.Max(1, config.GetValue("Rcc:IdleMinutes", 3)));
    int MaxJobs => Math.Clamp(config.GetValue("Rcc:MaxJobs", 6), 1, 40);
    readonly object _gate = new();
    readonly List<GameJob> _jobs = [];
    
    readonly HashSet<string> _broken = [];
    readonly Dictionary<Guid, string> _files = [];

    public static bool Listening(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(l => l.Port == port);

    
    public IReadOnlyList<GameJob> For(long placeId)
    {
        lock (_gate)
        {
            foreach (var dead in _jobs.Where(j => j.Process is { HasExited: true }).ToList())
            {
                if (dead.LastBeat == default && dead.Process!.ExitTime - dead.Process.StartTime < TimeSpan.FromSeconds(30) && _files.TryGetValue(dead.Id, out var file))
                    _broken.Add(file);
                _jobs.Remove(dead);
            }
            return _jobs.Where(j => j.PlaceId == placeId && j.PrivateId is null).ToList();
        }
    }

    public int Playing(long placeId) => For(placeId).Sum(j => j.Players.Length);

    public GameJob? Private(long privateId)
    {
        lock (_gate) { For(0); return _jobs.FirstOrDefault(j => j.PrivateId == privateId); }
    }

    
    public IReadOnlyList<GameJob> All(long placeId)
    {
        lock (_gate) return For(placeId).Concat(_jobs.Where(j => j.PlaceId == placeId && j.PrivateId is not null)).ToList();
    }

    
    
    public GameJob? Join(long placeId, int maxPlayers, string? placeFile, Guid? wanted, string dataStores, long? privateId = null)
    {
        lock (_gate)
        {
            if (privateId is { } room)
            {
                var own = Private(room) ?? (placeFile is not null && !_broken.Contains(placeFile) ? Start(placeId, placeFile, room, dataStores) : null);
                if (own is not null) own.LastBusy = DateTime.UtcNow;
                return own is not null && own.Players.Length >= maxPlayers ? null : own;
            }
            var live = For(placeId);
            var job = wanted is { } id ? live.FirstOrDefault(j => j.Id == id)
                : live.FirstOrDefault(j => j.Players.Length < maxPlayers);
            if (job is null && wanted is null && placeFile is not null && !_broken.Contains(placeFile))
                job = Start(placeId, placeFile, null, dataStores);
            if (job is not null) job.LastBusy = DateTime.UtcNow;
            return job;
        }
    }

    GameJob? Start(long placeId, string placeFile, long? privateId = null, string? dataStores = null)
    {
        var exe = config["Rcc:Executable"];
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe) || !File.Exists(placeFile)) return null;
        if (_jobs.Count >= MaxJobs) return null;
        var first = config.GetValue("Rcc:FirstJobPort", 53640);
        var port = Enumerable.Range(first, MaxJobs + 10).FirstOrDefault(p => _jobs.All(j => j.Port != p) && !Listening(p));
        if (port == 0) return null;
        var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { $"-gameport:{port}", $"-controlport:{port + 11500}", $"-placeid:{placeId}", $"-place:{placeFile}", $"-logdir:logs\\jobs\\{placeId}" })
            start.ArgumentList.Add(a);
        
        if (dataStores is not null) start.Environment["VERITY_DATASTORE_DIR"] = dataStores;
        try
        {
            var job = new GameJob { Id = Guid.NewGuid(), PlaceId = placeId, Port = port, Process = Process.Start(start), PrivateId = privateId };
            _jobs.Add(job); _files[job.Id] = placeFile;
            log.LogInformation("job {Job} started for place {Place} on port {Port}", job.Id, placeId, port);
            return job;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.LogError(e, "could not start a job for place {Place}", placeId);
            return null;
        }
    }

    
    public (long PlaceId, long[] Joined, long[] Stayed, TimeSpan Since)? Beat(int port, long[] players)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Port == port);
            if (job is null) return null;
            var now = DateTime.UtcNow;
            var since = job.LastBeat == default || now - job.LastBeat > TimeSpan.FromMinutes(1) ? TimeSpan.Zero : now - job.LastBeat;
            var joined = players.Except(job.Players).ToArray();
            var stayed = players.Intersect(job.Players).ToArray();
            job.Players = players; job.LastBeat = now;
            if (players.Length > 0) job.LastBusy = now;
            return (job.PlaceId, joined, stayed, since);
        }
    }

    
    public bool Leave(long userId)
    {
        lock (_gate)
        {
            var left = false;
            foreach (var job in _jobs.Where(j => j.Players.Contains(userId)))
            {
                job.Players = job.Players.Where(p => p != userId).ToArray();
                left = true;
            }
            return left;
        }
    }

    public bool Shutdown(long placeId, Guid id)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Id == id && j.PlaceId == placeId);
            if (job is null) return false;
            Kill(job); _jobs.Remove(job);
            return true;
        }
    }

    void Kill(GameJob job)
    {
        try { if (job.Process is { HasExited: false }) job.Process.Kill(true); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.LogWarning(e, "stopping job {Job}", job.Id); }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stop);
                lock (_gate)
                    
                    foreach (var job in _jobs.Where(j => j.Process is { HasExited: false } && DateTime.UtcNow - j.LastBusy > IdleLimit).ToList())
                    {
                        Kill(job); _jobs.Remove(job);
                    }
            }
        }
        catch (OperationCanceledException) { }
        finally { lock (_gate) foreach (var job in _jobs) Kill(job); }
    }
}
