using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyClip;

/// <summary>A REC started from the remote page for a playback session on another device.</summary>
public sealed class RemoteRecording
{
    public string SessionId { get; init; } = string.Empty;

    public Guid UserId { get; init; }

    public Guid ItemId { get; init; }

    public string? MediaSourceId { get; init; }

    public int? AudioStreamIndex { get; init; }

    public double StartSeconds { get; init; }

    public DateTime StartedAt { get; init; }
}

/// <summary>A clip ready to be confirmed (and trimmed) by the client, which then creates it.</summary>
public sealed class ClipDraft
{
    public Guid ItemId { get; init; }

    public string ItemName { get; init; } = string.Empty;

    public string? MediaSourceId { get; init; }

    public int? AudioStreamIndex { get; init; }

    /// <summary>Subtitle track active on the device (null = none).</summary>
    public int? SubtitleStreamIndex { get; init; }

    public double StartSeconds { get; init; }

    public double EndSeconds { get; init; }

    public double RuntimeSeconds { get; init; }
}

/// <summary>Snapshot of a playback session as shown on the remote page.</summary>
public sealed class RemoteSessionDto
{
    public string SessionId { get; init; } = string.Empty;

    public string DeviceName { get; init; } = string.Empty;

    public string Client { get; init; } = string.Empty;

    public Guid ItemId { get; init; }

    public string ItemName { get; init; } = string.Empty;

    public double PositionSeconds { get; init; }

    public double RuntimeSeconds { get; init; }

    public bool IsPaused { get; init; }

    public double? RecordingStartSeconds { get; init; }

    public DateTime? RecordingStartedAt { get; init; }
}

/// <summary>
/// Records clips of what is playing on other devices (TV, native apps): the server knows
/// each session's item and position, so start/stop can be pressed from a phone.
/// </summary>
public sealed class RemoteRecorder
{
    private readonly ConcurrentDictionary<string, RemoteRecording> _recordings = new(StringComparer.Ordinal);
    private readonly ISessionManager _sessionManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ClipManager _clipManager;
    private readonly ILogger<RemoteRecorder> _logger;

    /// <summary>Last position reported by each session and the server time it was received.</summary>
    private readonly ConcurrentDictionary<string, (long Ticks, DateTime SeenAt)> _reports = new(StringComparer.Ordinal);

    public RemoteRecorder(ISessionManager sessionManager, ILibraryManager libraryManager, ClipManager clipManager, ILogger<RemoteRecorder> logger)
    {
        _sessionManager = sessionManager;
        _libraryManager = libraryManager;
        _clipManager = clipManager;
        _logger = logger;
        _sessionManager.PlaybackStart += OnPlaybackReport;
        _sessionManager.PlaybackProgress += OnPlaybackReport;
    }

    private void OnPlaybackReport(object? sender, PlaybackProgressEventArgs e)
    {
        var session = e.Session;
        if (session?.PlayState?.PositionTicks is long ticks)
        {
            _reports[session.Id] = (ticks, DateTime.UtcNow);
        }
    }

    /// <summary>
    /// Estimated current position: the last reported position plus the time elapsed since the
    /// server received that report (apps report every few seconds, at irregular intervals).
    /// </summary>
    public double EstimatePosition(SessionInfo session)
    {
        var ps = session.PlayState;
        var ticks = ps?.PositionTicks ?? 0;
        var now = DateTime.UtcNow;
        if (!_reports.TryGetValue(session.Id, out var report) || report.Ticks != ticks)
        {
            // Report not seen through the event (or plugin just started): count from now.
            report = (ticks, now);
            _reports[session.Id] = report;
        }

        var pos = ticks / (double)TimeSpan.TicksPerSecond;
        if (ps is not null && !ps.IsPaused)
        {
            pos += Math.Clamp((now - report.SeenAt).TotalSeconds, 0, 30);
        }

        var runtime = session.NowPlayingItem?.RunTimeTicks;
        if (runtime is long r && r > 0)
        {
            pos = Math.Min(pos, r / (double)TimeSpan.TicksPerSecond);
        }

        return Math.Max(0, pos);
    }

    private IEnumerable<SessionInfo> PlayingSessions(Guid userId) =>
        _sessionManager.Sessions.Where(s => s.UserId == userId && s.NowPlayingItem is not null && s.FullNowPlayingItem is not null);

    public IReadOnlyList<RemoteSessionDto> GetSessions(Guid userId)
    {
        return PlayingSessions(userId)
            .OrderByDescending(s => s.LastActivityDate)
            .Select(s =>
            {
                var item = s.NowPlayingItem!;
                _recordings.TryGetValue(s.Id, out var rec);
                if (rec is not null && rec.ItemId != item.Id)
                {
                    rec = null;
                }

                return new RemoteSessionDto
                {
                    SessionId = s.Id,
                    DeviceName = s.DeviceName ?? string.Empty,
                    Client = s.Client ?? string.Empty,
                    ItemId = item.Id,
                    ItemName = string.IsNullOrEmpty(item.SeriesName) ? (item.Name ?? string.Empty) : $"{item.SeriesName} - {item.Name}",
                    PositionSeconds = Math.Round(EstimatePosition(s), 2),
                    RuntimeSeconds = (item.RunTimeTicks ?? 0) / (double)TimeSpan.TicksPerSecond,
                    IsPaused = s.PlayState?.IsPaused ?? false,
                    RecordingStartSeconds = rec?.StartSeconds,
                    RecordingStartedAt = rec?.StartedAt
                };
            })
            .ToList();
    }

    private SessionInfo GetOwnPlayingSession(Guid userId, string sessionId) =>
        PlayingSessions(userId).FirstOrDefault(s => s.Id == sessionId)
        ?? throw new InvalidOperationException("Il dispositivo non sta più riproducendo nulla.");

    public RemoteRecording Start(User user, string sessionId)
    {
        var session = GetOwnPlayingSession(user.Id, sessionId);
        var rec = new RemoteRecording
        {
            SessionId = session.Id,
            UserId = user.Id,
            ItemId = session.FullNowPlayingItem!.Id,
            MediaSourceId = session.PlayState?.MediaSourceId,
            AudioStreamIndex = session.PlayState?.AudioStreamIndex,
            StartSeconds = EstimatePosition(session),
            StartedAt = DateTime.UtcNow
        };
        _recordings[session.Id] = rec;
        _logger.LogInformation("JellyClip telecomando: REC su {Device} ({Client}) da {Start:0.0}s", session.DeviceName, session.Client, rec.StartSeconds);
        return rec;
    }

    private static double Runtime(SessionInfo session) => (session.NowPlayingItem?.RunTimeTicks ?? 0) / (double)TimeSpan.TicksPerSecond;

    private static int? ActiveSubtitle(SessionInfo session) =>
        session.PlayState?.SubtitleStreamIndex is int s && s >= 0 ? s : null;

    /// <summary>Stops a REC and returns the clip to confirm (the client creates it, after trimming if wanted).</summary>
    public ClipDraft Stop(User user, string sessionId)
    {
        if (!_recordings.TryGetValue(sessionId, out var rec) || rec.UserId != user.Id)
        {
            throw new InvalidOperationException("Nessuna registrazione in corso su questo dispositivo.");
        }

        var session = GetOwnPlayingSession(user.Id, sessionId);
        if (session.FullNowPlayingItem!.Id != rec.ItemId)
        {
            _recordings.TryRemove(sessionId, out _);
            throw new InvalidOperationException("Il contenuto in riproduzione è cambiato durante la registrazione: registrazione annullata.");
        }

        var end = EstimatePosition(session);
        var duration = Math.Min(end - rec.StartSeconds, ClipManager.Config.MaxClipSeconds);
        if (duration < 1)
        {
            throw new InvalidOperationException("La registrazione deve durare almeno 1 secondo (hai riavvolto durante la registrazione?).");
        }

        _recordings.TryRemove(sessionId, out _);
        _logger.LogInformation("JellyClip telecomando: STOP su {Device} a {End:0.0}s (durata {Dur:0.0}s)", session.DeviceName, end, duration);
        return new ClipDraft
        {
            ItemId = rec.ItemId,
            ItemName = ClipManager.BuildDisplayName(session.FullNowPlayingItem!),
            MediaSourceId = rec.MediaSourceId,
            AudioStreamIndex = rec.AudioStreamIndex,
            SubtitleStreamIndex = ActiveSubtitle(session),
            StartSeconds = Math.Round(rec.StartSeconds, 3),
            EndSeconds = Math.Round(rec.StartSeconds + duration, 3),
            RuntimeSeconds = Runtime(session)
        };
    }

    /// <summary>The last N seconds of what the device is playing, without having pressed REC.</summary>
    public ClipDraft Last(User user, string sessionId, double seconds)
    {
        var session = GetOwnPlayingSession(user.Id, sessionId);
        seconds = Math.Clamp(seconds, 1, ClipManager.Config.MaxClipSeconds);
        var end = EstimatePosition(session);
        var start = Math.Max(0, end - seconds);
        if (end - start < 1)
        {
            throw new InvalidOperationException("La riproduzione è appena iniziata: non c'è ancora niente da salvare.");
        }

        _logger.LogInformation("JellyClip telecomando: ultimi {Sec:0}s su {Device} ({Start:0.0}s → {End:0.0}s)", seconds, session.DeviceName, start, end);
        return new ClipDraft
        {
            ItemId = session.FullNowPlayingItem!.Id,
            ItemName = ClipManager.BuildDisplayName(session.FullNowPlayingItem!),
            MediaSourceId = session.PlayState?.MediaSourceId,
            AudioStreamIndex = session.PlayState?.AudioStreamIndex,
            SubtitleStreamIndex = ActiveSubtitle(session),
            StartSeconds = Math.Round(start, 3),
            EndSeconds = Math.Round(end, 3),
            RuntimeSeconds = Runtime(session)
        };
    }

    public bool Cancel(Guid userId, string sessionId)
    {
        var ok = _recordings.TryGetValue(sessionId, out var rec) && rec.UserId == userId && _recordings.TryRemove(sessionId, out _);
        if (ok)
        {
            _logger.LogInformation("JellyClip telecomando: registrazione annullata sulla sessione {Session}", sessionId);
        }

        return ok;
    }

    /// <summary>Drops recordings that were forgotten (far longer than the maximum clip length).</summary>
    public void Cleanup()
    {
        var active = new HashSet<string>(_sessionManager.Sessions.Select(x => x.Id), StringComparer.Ordinal);
        foreach (var id in _reports.Keys)
        {
            if (!active.Contains(id))
            {
                _reports.TryRemove(id, out _);
            }
        }

        var limit = TimeSpan.FromSeconds(ClipManager.Config.MaxClipSeconds) + TimeSpan.FromMinutes(30);
        foreach (var r in _recordings.Values)
        {
            if (DateTime.UtcNow - r.StartedAt > limit)
            {
                _recordings.TryRemove(r.SessionId, out _);
            }
        }
    }
}
