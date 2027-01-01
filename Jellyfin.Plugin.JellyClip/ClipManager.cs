using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.JellyClip.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyClip;

public enum ClipStatus
{
    Processing,
    Ready,
    Failed
}

public sealed class ClipInfo
{
    public string Id { get; init; } = string.Empty;

    public Guid UserId { get; init; }

    public Guid ItemId { get; init; }

    public string ItemName { get; init; } = string.Empty;

    public double StartSeconds { get; init; }

    public double DurationSeconds { get; set; }

    public DateTime CreatedAt { get; init; }

    public DateTime? ReadyAt { get; set; }

    public DateTime? ExpiresAt { get; set; }

    public ClipStatus Status { get; set; }

    public string? Error { get; set; }

    /// <summary>Key of the translated error text (null for unexpected errors).</summary>
    public string? ErrorCode { get; set; }

    public string[]? ErrorArgs { get; set; }

    public long SizeBytes { get; set; }

    public string FileName { get; init; } = string.Empty;

    /// <summary>mp4, small or gif.</summary>
    public string Format { get; init; } = ClipFormats.Mp4;

    /// <summary>Size limit in MB for the "small" format.</summary>
    public int TargetSizeMb { get; init; }

    /// <summary>File extension of the result (mp4 or gif).</summary>
    public string Extension { get; init; } = "mp4";

    public bool SubtitlesBurned { get; init; }

    public string? SubtitleLabel { get; init; }

    public bool Tonemapped { get; set; }

    /// <summary>Encoder actually used (for the user and the log).</summary>
    public string? Encoder { get; set; }

    public bool HasThumbnail { get; set; }

    /// <summary>Encoding progress, 0-99 (null while waiting or when ffmpeg cannot tell, e.g. for GIFs).</summary>
    [JsonIgnore]
    public int? Progress { get; set; }
}

public static class ClipFormats
{
    public const string Mp4 = "mp4";
    public const string Small = "small";
    public const string Gif = "gif";

    public static string Normalize(string? format) => format?.Trim().ToLowerInvariant() switch
    {
        Small => Small,
        Gif => Gif,
        _ => Mp4
    };
}

/// <summary>What the user asked for.</summary>
public sealed class ClipRequest
{
    public string? MediaSourceId { get; init; }

    public int? AudioStreamIndex { get; init; }

    /// <summary>Subtitle stream to burn in (null = none).</summary>
    public int? SubtitleStreamIndex { get; init; }

    public double StartSeconds { get; init; }

    public double DurationSeconds { get; init; }

    public string Format { get; init; } = ClipFormats.Mp4;

    public int TargetSizeMb { get; init; }
}

/// <summary>Source file and the streams of interest.</summary>
public sealed class SourceInfo
{
    public string Path { get; init; } = string.Empty;

    /// <summary>ffmpeg index of the chosen audio track (null = first one).</summary>
    public int? AudioIndex { get; init; }

    public MediaStream? Video { get; init; }

    public IReadOnlyList<MediaStream> Streams { get; init; } = Array.Empty<MediaStream>();

    public MediaSourceInfo? MediaSource { get; init; }

    /// <summary>
    /// ffmpeg index of an internal stream. Jellyfin lists external subtitles first and shifts the internal
    /// indexes, so the position among the streams of the file is used (same logic as Jellyfin's EncodingHelper).
    /// </summary>
    public int FileIndex(MediaStream stream)
    {
        var index = 0;
        foreach (var s in Streams)
        {
            if (ReferenceEquals(s, stream))
            {
                return index;
            }

            if (!s.IsExternal)
            {
                index++;
            }
        }

        return stream.Index;
    }

    public bool IsHdr => Video is not null
        && (string.Equals(Video.VideoRange.ToString(), "HDR", StringComparison.OrdinalIgnoreCase)
            || Video.VideoRangeType.ToString().Contains("HDR", StringComparison.OrdinalIgnoreCase)
            || Video.VideoRangeType.ToString().Contains("HLG", StringComparison.OrdinalIgnoreCase)
            || Video.VideoRangeType.ToString().Contains("DOVI", StringComparison.OrdinalIgnoreCase));
}

/// <summary>A subtitle track and whether it can be burned in.</summary>
public sealed class SubtitleOption
{
    public int Index { get; init; }

    public string Label { get; init; } = string.Empty;

    public bool IsText { get; init; }

    public bool Supported { get; init; }
}

/// <summary>
/// Creates clips with ffmpeg, keeps track of them (also across restarts) and deletes them once expired.
/// </summary>
public sealed class ClipManager
{
    private static readonly Regex IdRegex = new("^[a-f0-9]{32}$", RegexOptions.Compiled);
    private static readonly string[] ImageSubtitleCodecs = { "pgssub", "hdmv_pgs_subtitle", "pgs", "dvdsub", "dvd_subtitle", "vobsub", "dvbsub", "dvb_subtitle" };
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly ConcurrentDictionary<string, ClipInfo> _clips = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string ClipId, DateTime Expires)> _tickets = new(StringComparer.Ordinal);
    private readonly IApplicationPaths _paths;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly IServerConfigurationManager _serverConfig;
    private readonly ISubtitleEncoder _subtitleEncoder;
    private readonly ILogger<ClipManager> _logger;
    private readonly object _slotLock = new();
    private readonly object _saveLock = new();
    private readonly SemaphoreSlim _frameSlots = new(2, 2);
    private readonly SemaphoreSlim _previewSlots = new(2, 2);
    private int _runningEncodes;
    private readonly string _instanceId = Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();

    public ClipManager(
        IApplicationPaths paths,
        IMediaEncoder mediaEncoder,
        IMediaSourceManager mediaSourceManager,
        IServerConfigurationManager serverConfig,
        ISubtitleEncoder subtitleEncoder,
        ILogger<ClipManager> logger)
    {
        _subtitleEncoder = subtitleEncoder;
        _paths = paths;
        _mediaEncoder = mediaEncoder;
        _mediaSourceManager = mediaSourceManager;
        _serverConfig = serverConfig;
        _logger = logger;
        _logger.LogInformation("JellyClip: clip manager started (instance {Instance}), folder {Dir}", _instanceId, ClipDirectory);
        LoadIndex();
    }

    public static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>Longest part of a selection shown by the preview in the trim window.</summary>
    public const int PreviewMaxSeconds = 60;

    /// <summary>Whether the administrator lets this user create clips.</summary>
    public static bool IsAllowed(User user)
    {
        var config = Config;
        if ((config.BlockedUserIds ?? Array.Empty<string>()).Any(id => Guid.TryParse(id, out var blocked) && blocked == user.Id))
        {
            return false;
        }

        return !config.RequireDownloadPermission
            || user.Permissions.Any(p => p.Kind == PermissionKind.EnableContentDownloading && p.Value);
    }

    public string ClipDirectory => System.IO.Path.Combine(_paths.CachePath, "jellyclip");

    private string IndexPath => System.IO.Path.Combine(ClipDirectory, "clips.json");

    public static bool IsValidId(string id) => IdRegex.IsMatch(id);

    public IReadOnlyList<ClipInfo> GetClipsForUser(Guid userId) =>
        _clips.Values.Where(c => c.UserId == userId).OrderByDescending(c => c.CreatedAt).ToList();

    public ClipInfo? GetClip(string id) => _clips.TryGetValue(id, out var c) ? c : null;

    private string FilePath(string id, string ext) => System.IO.Path.Combine(ClipDirectory, id + "." + ext);

    /* ---------------- persistence ---------------- */

    private void LoadIndex()
    {
        try
        {
            if (!File.Exists(IndexPath))
            {
                return;
            }

            var list = JsonSerializer.Deserialize<List<ClipInfo>>(File.ReadAllText(IndexPath), JsonOptions) ?? new List<ClipInfo>();
            var now = DateTime.UtcNow;
            var restored = 0;
            foreach (var clip in list.Where(c => IsValidId(c.Id)))
            {
                if (clip.Status == ClipStatus.Processing)
                {
                    clip.Status = ClipStatus.Failed;
                    SetError(clip, new ClipException("err.interrupted"));
                    clip.ExpiresAt = now.AddMinutes(2);
                }
                else if (clip.Status == ClipStatus.Ready && !File.Exists(FilePath(clip.Id, clip.Extension)))
                {
                    continue;
                }

                if (clip.ExpiresAt is DateTime exp && exp <= now)
                {
                    continue;
                }

                _clips[clip.Id] = clip;
                restored++;
            }

            _logger.LogInformation("JellyClip: {Count} clips restored after the restart", restored);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "JellyClip: could not read the saved clip list");
        }
    }

    private static void SetError(ClipInfo clip, Exception ex)
    {
        clip.Error = ex.Message;
        clip.ErrorCode = (ex as ClipException)?.Code;
        clip.ErrorArgs = (ex as ClipException)?.Args;
    }

    private void SaveIndex()
    {
        lock (_saveLock)
        {
            try
            {
                Directory.CreateDirectory(ClipDirectory);
                var tmp = IndexPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_clips.Values.ToList(), JsonOptions));
                File.Move(tmp, IndexPath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "JellyClip: could not save the clip list");
            }
        }
    }

    /* ---------------- download tickets ---------------- */

    /// <summary>Creates a short-lived download token for a clip, so a plain link (no auth header) can download it.</summary>
    public string CreateDownloadTicket(string clipId)
    {
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _tickets[ticket] = (clipId, DateTime.UtcNow.AddMinutes(5));
        return ticket;
    }

    /// <summary>Resolves a download token to its clip id, or null when unknown/expired.</summary>
    public string? ResolveDownloadTicket(string ticket)
    {
        if (IsValidId(ticket) && _tickets.TryGetValue(ticket, out var t) && t.Expires > DateTime.UtcNow)
        {
            return t.ClipId;
        }

        return null;
    }

    /// <summary>Returns the path of a ready, non expired clip file, or null.</summary>
    public string? GetClipPath(string id)
    {
        if (!IsValidId(id) || !_clips.TryGetValue(id, out var clip) || clip.Status != ClipStatus.Ready || clip.ExpiresAt <= DateTime.UtcNow)
        {
            return null;
        }

        var path = FilePath(id, clip.Extension);
        return File.Exists(path) ? path : null;
    }

    public string? GetThumbnailPath(string id)
    {
        if (GetClipPath(id) is null)
        {
            return null;
        }

        var path = FilePath(id, "jpg");
        return File.Exists(path) ? path : null;
    }

    public static string ContentType(ClipInfo? clip) => clip?.Extension == "gif" ? "image/gif" : "video/mp4";

    public bool Delete(string id, Guid userId, bool isAdmin)
    {
        if (!_clips.TryGetValue(id, out var clip) || (clip.UserId != userId && !isAdmin))
        {
            return false;
        }

        _clips.TryRemove(id, out _);
        _logger.LogInformation("JellyClip: clip {Id} deleted by the user (status {Status}, instance {Instance})", id, clip.Status, _instanceId);
        DeleteClipFiles(id, "deleted by the user");
        SaveIndex();
        return true;
    }

    private void DeleteClipFiles(string id, string reason)
    {
        if (!Directory.Exists(ClipDirectory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(ClipDirectory, id + ".*"))
        {
            TryDeleteFile(file, reason);
        }
    }

    /* ---------------- source information ---------------- */

    public SourceInfo ResolveSource(User user, BaseItem item, string? mediaSourceId, int? audioStreamIndex)
    {
        var sources = _mediaSourceManager.GetStaticMediaSources(item, false, user);
        var source = (string.IsNullOrEmpty(mediaSourceId) ? null : sources.FirstOrDefault(s => string.Equals(s.Id, mediaSourceId, StringComparison.OrdinalIgnoreCase)))
            ?? sources.FirstOrDefault(s => s.Protocol == MediaProtocol.File)
            ?? sources.FirstOrDefault();

        string? path = source?.Path ?? item.Path;
        if (source is not null && source.Protocol != MediaProtocol.File)
        {
            throw new ClipException("err.notLocal");
        }

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            throw new ClipException("err.sourceMissing");
        }

        var streams = (IReadOnlyList<MediaStream>?)source?.MediaStreams ?? Array.Empty<MediaStream>();
        var info = new SourceInfo
        {
            Path = path,
            Video = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video && !s.IsExternal),
            Streams = streams,
            MediaSource = source
        };

        if (audioStreamIndex is int idx)
        {
            var stream = streams.FirstOrDefault(s => s.Index == idx && s.Type == MediaStreamType.Audio);
            if (stream is not null && !stream.IsExternal)
            {
                return new SourceInfo { Path = info.Path, Video = info.Video, Streams = streams, MediaSource = source, AudioIndex = info.FileIndex(stream) };
            }
        }

        return info;
    }

    private static bool IsImageSubtitle(MediaStream s) =>
        ImageSubtitleCodecs.Contains((s.Codec ?? string.Empty).ToLowerInvariant());

    /// <summary>Subtitle tracks of a source and whether they can be burned in.</summary>
    public static IReadOnlyList<SubtitleOption> SubtitleOptions(SourceInfo source) =>
        source.Streams.Where(s => s.Type == MediaStreamType.Subtitle).Select(s =>
        {
            var image = IsImageSubtitle(s);
            return new SubtitleOption
            {
                Index = s.Index,
                Label = string.IsNullOrWhiteSpace(s.DisplayTitle) ? string.Empty : s.DisplayTitle!,
                IsText = !image,
                // Image subtitles can only be overlaid from inside the same file.
                Supported = !image || !s.IsExternal
            };
        }).ToList();

    /* ---------------- clip creation ---------------- */

    /// <summary>Validates the request and starts encoding in the background.</summary>
    public ClipInfo Create(User user, BaseItem item, ClipRequest request)
    {
        if (!IsAllowed(user))
        {
            throw new ClipException("err.notAllowed");
        }

        var config = Config;

        var active = _clips.Values.Count(c => c.UserId == user.Id && c.Status != ClipStatus.Failed);
        var maxActive = Math.Max(1, config.MaxClipsPerUser);
        if (active >= maxActive)
        {
            throw new ClipException("err.tooManyClips", maxActive);
        }

        var source = ResolveSource(user, item, request.MediaSourceId, request.AudioStreamIndex);
        var format = ClipFormats.Normalize(request.Format);

        MediaStream? subtitle = null;
        if (request.SubtitleStreamIndex is int subIdx && subIdx >= 0)
        {
            if (!config.AllowSubtitleBurnIn)
            {
                throw new ClipException("err.subtitlesDisabled");
            }

            subtitle = source.Streams.FirstOrDefault(s => s.Index == subIdx && s.Type == MediaStreamType.Subtitle)
                ?? throw new ClipException("err.subtitlesNotFound");
            if (IsImageSubtitle(subtitle) && subtitle.IsExternal)
            {
                throw new ClipException("err.subtitlesUnsupported");
            }
        }

        var startSeconds = Math.Max(0, request.StartSeconds);
        var durationSeconds = request.DurationSeconds;
        if (item.RunTimeTicks is long ticks && ticks > 0)
        {
            var runtime = TimeSpan.FromTicks(ticks).TotalSeconds;
            startSeconds = Math.Min(startSeconds, Math.Max(0, runtime - 1));
            durationSeconds = Math.Min(durationSeconds, runtime - startSeconds);
        }

        var maxSeconds = format == ClipFormats.Gif ? Math.Min(config.MaxClipSeconds, Math.Max(1, config.GifMaxSeconds)) : config.MaxClipSeconds;
        durationSeconds = Math.Clamp(durationSeconds, 1, Math.Max(1, maxSeconds));

        var ext = format == ClipFormats.Gif ? "gif" : "mp4";
        var clip = new ClipInfo
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            UserId = user.Id,
            ItemId = item.Id,
            ItemName = BuildDisplayName(item),
            StartSeconds = Math.Round(startSeconds, 3),
            DurationSeconds = Math.Round(durationSeconds, 3),
            CreatedAt = DateTime.UtcNow,
            Status = ClipStatus.Processing,
            FileName = BuildFileName(item, startSeconds, ext),
            Format = format,
            TargetSizeMb = format == ClipFormats.Small ? Math.Clamp(request.TargetSizeMb <= 0 ? 8 : request.TargetSizeMb, 1, 500) : 0,
            Extension = ext,
            SubtitlesBurned = subtitle is not null,
            SubtitleLabel = subtitle?.DisplayTitle
        };

        _clips[clip.Id] = clip;
        SaveIndex();
        _logger.LogInformation(
            "JellyClip: creating clip {Id} for user {User} ({Name}, {Start:0.0}s +{Dur:0.0}s, format {Format}, subtitles {Subs}, HDR {Hdr}, instance {Instance})",
            clip.Id, user.Username, clip.ItemName, clip.StartSeconds, clip.DurationSeconds, clip.TargetSizeMb > 0 ? $"{clip.Format} {clip.TargetSizeMb} MB" : clip.Format, subtitle?.Index.ToString(CultureInfo.InvariantCulture) ?? "no", source.IsHdr, _instanceId);
        _ = Task.Run(() => EncodeAsync(clip, source, subtitle));
        return clip;
    }

    private async Task EncodeAsync(ClipInfo clip, SourceInfo source, MediaStream? subtitle)
    {
        var config = Config;
        Directory.CreateDirectory(ClipDirectory);
        var partPath = FilePath(clip.Id, "part");
        var finalPath = FilePath(clip.Id, clip.Extension);

        // Wait for a free encode slot (limit read from config each time, so changes apply live).
        while (true)
        {
            lock (_slotLock)
            {
                if (_runningEncodes < Math.Max(1, Config.MaxConcurrentEncodes))
                {
                    _runningEncodes++;
                    break;
                }
            }

            await Task.Delay(500).ConfigureAwait(false);
        }

        try
        {
            if (!_clips.ContainsKey(clip.Id))
            {
                return; // cancelled while waiting
            }

            // Text subtitles are first extracted around the clip (fast: input seek), then burned in.
            string? subFile = null;
            double subOffset = 0;
            if (subtitle is not null && !IsImageSubtitle(subtitle))
            {
                (subFile, subOffset) = await ExtractSubtitlesAsync(clip, source, subtitle).ConfigureAwait(false);
            }

            var plan = new EncodePlan
            {
                Clip = clip,
                Source = source,
                Subtitle = subtitle,
                SubtitleFile = subFile,
                SubtitleOffset = subOffset,
                Output = partPath,
                Tonemap = config.TonemapHdr && source.IsHdr
            };

            var hw = config.UseHardwareEncoding && clip.Format != ClipFormats.Gif ? HardwareEncoder.FromJellyfin(_serverConfig) : null;
            var videoBitrate = clip.Format == ClipFormats.Small ? SmallBitrate(clip, 0.93) : 0;

            var (ok, encoderUsed, stderr) = await RunPlanAsync(plan, hw, videoBitrate).ConfigureAwait(false);
            if (ok && clip.Format == ClipFormats.Small && new FileInfo(partPath).Length > clip.TargetSizeMb * 1024L * 1024L)
            {
                // Still too big (variable bitrate): one more try with a lower bitrate.
                _logger.LogInformation("JellyClip: clip {Id} too large ({Size} bytes), encoding again at a lower bitrate", clip.Id, new FileInfo(partPath).Length);
                (ok, encoderUsed, stderr) = await RunPlanAsync(plan, hw, SmallBitrate(clip, 0.75)).ConfigureAwait(false);
            }

            if (!ok)
            {
                throw new ClipException("err.ffmpeg", LastLines(stderr, 4));
            }

            if (!_clips.ContainsKey(clip.Id))
            {
                TryDeleteFile(partPath, "clip deleted while encoding");
                return;
            }

            File.Move(partPath, finalPath, true);
            if (subFile is not null)
            {
                TryDeleteFile(subFile, "temporary subtitles");
            }

            clip.HasThumbnail = await CreateThumbnailAsync(clip, finalPath).ConfigureAwait(false);
            clip.SizeBytes = new FileInfo(finalPath).Length;
            clip.Encoder = encoderUsed;
            clip.Tonemapped = plan.Tonemap;
            clip.ReadyAt = DateTime.UtcNow;
            clip.ExpiresAt = clip.ReadyAt.Value.AddMinutes(Math.Max(1, config.RetentionMinutes));
            clip.Error = null;
            clip.Progress = null;
            clip.Status = ClipStatus.Ready;
            _logger.LogInformation("JellyClip: clip {Id} created ({Name}, {Start}s +{Dur}s, {Size} bytes, encoder {Encoder})", clip.Id, clip.ItemName, clip.StartSeconds, clip.DurationSeconds, clip.SizeBytes, encoderUsed);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "JellyClip: creating clip {Id} failed", clip.Id);
            SetError(clip, ex);
            clip.Status = ClipStatus.Failed;
            // Failed entries are kept briefly so the client can show the error.
            clip.ExpiresAt = DateTime.UtcNow.AddMinutes(2);
            TryDeleteFile(partPath, "encoding failed");
            TryDeleteFile(FilePath(clip.Id, "sub.ass"), "encoding failed");
        }
        finally
        {
            lock (_slotLock)
            {
                _runningEncodes--;
            }

            SaveIndex();
        }
    }

    /// <summary>Runs the plan with the hardware encoder; if that fails, retries with x264.</summary>
    private async Task<(bool Ok, string Encoder, string StdErr)> RunPlanAsync(EncodePlan plan, HardwareEncoder? hw, long videoBitrate)
    {
        var timeout = TimeSpan.FromMinutes(15);
        // A GIF is written only once its palette is known: ffmpeg has no useful progress for it.
        Action<double>? progress = plan.Clip.Format == ClipFormats.Gif
            ? null
            : seconds => plan.Clip.Progress = (int)Math.Clamp(seconds / Math.Max(0.1, plan.Clip.DurationSeconds) * 100, 0, 99);
        if (hw is not null)
        {
            var (code, err) = await RunFfmpegAsync(BuildArguments(plan, hw, videoBitrate), timeout, progress).ConfigureAwait(false);
            if (code == 0 && File.Exists(plan.Output) && new FileInfo(plan.Output).Length > 0)
            {
                return (true, hw.Name, err);
            }

            _logger.LogWarning("JellyClip: hardware encoding {Hw} failed for clip {Id} (code {Code}), retrying with x264: {Err}", hw.Name, plan.Clip.Id, code, LastLines(err, 3));
            TryDeleteFile(plan.Output, "failed hardware attempt");
        }

        var copy = Config.StreamCopy && plan.Clip.Format == ClipFormats.Mp4 && plan.Subtitle is null && !plan.Tonemap;
        var (code2, err2) = await RunFfmpegAsync(BuildArguments(plan, null, videoBitrate, copy), timeout, progress).ConfigureAwait(false);
        var ok = code2 == 0 && File.Exists(plan.Output) && new FileInfo(plan.Output).Length > 0;
        var name = plan.Clip.Format == ClipFormats.Gif ? "gif" : copy ? "copy" : hw is null ? "x264" : "x264 (fallback)";
        return (ok, name, ok ? err2 : $"code {code2}: {err2}");
    }

    private static long SmallBitrate(ClipInfo clip, double factor)
    {
        var totalBits = clip.TargetSizeMb * 1024.0 * 1024.0 * 8.0 * factor;
        var audio = AudioBitrate(clip);
        var video = (totalBits / Math.Max(1, clip.DurationSeconds)) - audio;
        return (long)Math.Max(100_000, video);
    }

    private static int AudioBitrate(ClipInfo clip) => clip.Format == ClipFormats.Small ? (clip.TargetSizeMb <= 10 ? 96_000 : 128_000) : 192_000;

    private sealed class EncodePlan
    {
        public required ClipInfo Clip { get; init; }

        public required SourceInfo Source { get; init; }

        public MediaStream? Subtitle { get; init; }

        public string? SubtitleFile { get; init; }

        public double SubtitleOffset { get; init; }

        public required string Output { get; init; }

        public bool Tonemap { get; init; }
    }

    private const string TonemapFilter = "zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv,format=yuv420p";

    private static List<string> BuildArguments(EncodePlan plan, HardwareEncoder? hw, long videoBitrate, bool streamCopy = false)
    {
        var inv = CultureInfo.InvariantCulture;
        var config = Config;
        var clip = plan.Clip;
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error" };
        if (hw is not null)
        {
            args.AddRange(hw.InitArgs);
        }

        args.AddRange(new[]
        {
            "-ss", clip.StartSeconds.ToString("0.###", inv),
            "-i", plan.Source.Path,
            "-t", clip.DurationSeconds.ToString("0.###", inv)
        });

        if (streamCopy)
        {
            args.AddRange(new[]
            {
                "-map", "0:v:0", "-map", plan.Source.AudioIndex is int a0 ? "0:" + a0.ToString(inv) : "0:a:0?",
                "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1",
                "-c", "copy", "-avoid_negative_ts", "make_zero", "-movflags", "+faststart", "-f", "mp4", plan.Output
            });
            return args;
        }

        // ---- video filter chain ----
        var isGif = clip.Format == ClipFormats.Gif;
        var maxHeight = config.MaxHeight;
        if (clip.Format == ClipFormats.Small)
        {
            var cap = videoBitrate < 900_000 ? 480 : videoBitrate < 2_200_000 ? 720 : 1080;
            maxHeight = maxHeight > 0 ? Math.Min(maxHeight, cap) : cap;
        }

        var chain = new List<string>();
        if (isGif)
        {
            chain.Add($"fps={Math.Clamp(config.GifFps, 1, 30).ToString(inv)}");
            chain.Add($"scale={Math.Clamp(config.GifWidth, 120, 1920).ToString(inv)}:-2:flags=lanczos");
        }
        else if (maxHeight > 0)
        {
            chain.Add($"scale=-2:'min({maxHeight.ToString(inv)},ih)'");
        }

        if (plan.Tonemap)
        {
            chain.Add(TonemapFilter);
        }

        if (plan.SubtitleFile is not null)
        {
            // Video timestamps start at 0 (input seek); the extracted subtitles start SubtitleOffset seconds earlier.
            var off = plan.SubtitleOffset.ToString("0.###", inv);
            chain.Add($"setpts=PTS+{off}/TB");
            // ffmpeg runs inside the clip folder: the bare file name (hex id) needs no escaping.
            chain.Add($"subtitles=filename={System.IO.Path.GetFileName(plan.SubtitleFile)}");
            chain.Add("setpts=PTS-STARTPTS");
        }

        string graph;
        var body = chain.Count > 0 ? string.Join(",", chain) : "null";
        if (plan.Subtitle is not null && plan.SubtitleFile is null)
        {
            // Image subtitles (PGS/DVD/DVB): overlay at source resolution, then the rest of the chain.
            graph = $"[0:v:0][0:{plan.Source.FileIndex(plan.Subtitle).ToString(inv)}]overlay=eof_action=pass[ov];[ov]{body}";
        }
        else
        {
            graph = $"[0:v:0]{body}";
        }

        if (isGif)
        {
            graph += ",split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4[v]";
            args.AddRange(new[] { "-filter_complex", graph, "-map", "[v]", "-an", "-loop", "0", "-f", "gif", plan.Output });
            return args;
        }

        graph += hw?.UploadFilter is string up ? ",format=nv12," + up + "[v]" : ",format=yuv420p[v]";
        args.AddRange(new[]
        {
            "-filter_complex", graph,
            "-map", "[v]",
            "-map", plan.Source.AudioIndex is int a ? "0:" + a.ToString(inv) : "0:a:0?",
            "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1"
        });

        var crf = Math.Clamp(config.Crf, 0, 51);
        if (hw is not null)
        {
            // Size-limited clips: never above ~6 Mbit/s, so short clips stay small too.
            args.AddRange(videoBitrate > 0 ? hw.BitrateArgs(Math.Min(videoBitrate, 6_000_000)) : hw.QualityArgs(crf));
        }
        else
        {
            args.AddRange(new[] { "-c:v", "libx264", "-preset", string.IsNullOrWhiteSpace(config.Preset) ? "veryfast" : config.Preset });
            args.AddRange(new[] { "-crf", crf.ToString(inv) });
            if (videoBitrate > 0)
            {
                // Normal quality, capped so the file stays under the size limit (short clips stay small).
                args.AddRange(new[] { "-maxrate", videoBitrate.ToString(inv), "-bufsize", (videoBitrate * 2).ToString(inv) });
            }
        }

        args.AddRange(new[] { "-c:a", "aac", "-b:a", AudioBitrate(clip).ToString(inv), "-ac", "2" });
        args.AddRange(new[] { "-movflags", "+faststart", "-f", "mp4", plan.Output });
        return args;
    }

    /// <summary>Extracts the clip's part of a text subtitle track to an .ass file. Returns the file and its time offset.</summary>
    private async Task<(string File, double Offset)> ExtractSubtitlesAsync(ClipInfo clip, SourceInfo source, MediaStream subtitle)
    {
        var inv = CultureInfo.InvariantCulture;
        // Start a bit earlier so lines already on screen at the clip start are included.
        var from = Math.Max(0, clip.StartSeconds - 10);
        var offset = clip.StartSeconds - from;
        var output = FilePath(clip.Id, "sub.ass");
        string input;
        if (subtitle.IsExternal && !string.IsNullOrEmpty(subtitle.Path))
        {
            input = subtitle.Path;
        }
        else
        {
            // Internal track: use the copy Jellyfin extracts (and caches) from the video. Seeking inside the
            // video would lose the lines that started before the cut but are still on screen.
            input = await _subtitleEncoder.GetSubtitleFilePath(subtitle, source.MediaSource!, CancellationToken.None).ConfigureAwait(false);
        }

        var map = "0:s:0";
        var args = new List<string>
        {
            "-hide_banner", "-nostdin", "-y", "-loglevel", "error",
            "-ss", from.ToString("0.###", inv), "-i", input,
            "-t", (clip.DurationSeconds + offset).ToString("0.###", inv),
            "-map", map, "-c:s", "ass", "-f", "ass", output
        };
        var (code, err) = await RunFfmpegAsync(args, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
        if (code != 0 || !File.Exists(output))
        {
            throw new ClipException("err.subtitlesUnreadable", LastLines(err, 3));
        }

        return (output, offset);
    }

    private async Task<bool> CreateThumbnailAsync(ClipInfo clip, string clipPath)
    {
        var inv = CultureInfo.InvariantCulture;
        var args = new List<string>
        {
            "-hide_banner", "-nostdin", "-y", "-loglevel", "error",
            "-ss", (clip.DurationSeconds / 2).ToString("0.###", inv), "-i", clipPath,
            "-frames:v", "1", "-vf", "scale=320:-2", "-q:v", "5", "-f", "image2", FilePath(clip.Id, "jpg")
        };
        var (code, _) = await RunFfmpegAsync(args, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return code == 0 && File.Exists(FilePath(clip.Id, "jpg"));
    }

    /// <summary>A JPEG frame of the source at the given second (for the trim editor).</summary>
    public async Task<byte[]?> GetFrameAsync(User user, BaseItem item, string? mediaSourceId, double seconds)
    {
        var source = ResolveSource(user, item, mediaSourceId, null);
        var inv = CultureInfo.InvariantCulture;
        var chain = "scale=-2:240";
        if (Config.TonemapHdr && source.IsHdr)
        {
            chain += "," + TonemapFilter;
        }

        var args = new List<string>
        {
            "-hide_banner", "-nostdin", "-loglevel", "error",
            "-ss", Math.Max(0, seconds).ToString("0.###", inv), "-i", source.Path,
            "-map", "0:v:0", "-frames:v", "1", "-vf", chain, "-q:v", "6", "-f", "image2", "-c:v", "mjpeg", "pipe:1"
        };

        if (!await _frameSlots.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var (code, _, stdout) = await RunFfmpegAsync(args, TimeSpan.FromSeconds(20), true).ConfigureAwait(false);
            return code == 0 && stdout.Length > 0 ? stdout : null;
        }
        finally
        {
            _frameSlots.Release();
        }
    }

    /// <summary>
    /// A small video (360p, no subtitles) of a part of the source, to check a selection before creating the clip.
    /// Null when the server is busy or ffmpeg fails.
    /// </summary>
    public async Task<byte[]?> GetPreviewAsync(User user, BaseItem item, string? mediaSourceId, int? audioStreamIndex, double start, double duration, CancellationToken cancellationToken)
    {
        var source = ResolveSource(user, item, mediaSourceId, audioStreamIndex);
        var inv = CultureInfo.InvariantCulture;
        var chain = "scale=-2:'min(360,ih)'";
        if (Config.TonemapHdr && source.IsHdr)
        {
            chain += "," + TonemapFilter;
        }

        if (!await _previewSlots.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        // A real file (not a pipe): browsers need the index at the start of the MP4 to play and seek it.
        var output = FilePath(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), "preview");
        try
        {
            Directory.CreateDirectory(ClipDirectory);
            var args = new List<string>
            {
                "-hide_banner", "-nostdin", "-y", "-loglevel", "error",
                "-ss", Math.Max(0, start).ToString("0.###", inv), "-i", source.Path,
                "-t", Math.Clamp(duration, 1, PreviewMaxSeconds).ToString("0.###", inv),
                "-map", "0:v:0", "-map", source.AudioIndex is int a ? "0:" + a.ToString(inv) : "0:a:0?",
                "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1",
                "-vf", chain + ",format=yuv420p", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "28",
                "-c:a", "aac", "-b:a", "96k", "-ac", "2", "-movflags", "+faststart", "-f", "mp4", output
            };
            var (code, err, _) = await RunFfmpegAsync(args, TimeSpan.FromSeconds(90), false, null, cancellationToken).ConfigureAwait(false);
            if (code != 0 || !File.Exists(output))
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning("JellyClip: preview failed (code {Code}): {Err}", code, LastLines(err, 3));
                }

                return null;
            }

            return await File.ReadAllBytesAsync(output, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _previewSlots.Release();
            try
            {
                File.Delete(output);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "JellyClip: could not delete {Path}", output);
            }
        }
    }

    private async Task<(int ExitCode, string StdErr)> RunFfmpegAsync(List<string> args, TimeSpan timeout, Action<double>? progress = null)
    {
        var (code, err, _) = await RunFfmpegAsync(args, timeout, false, progress).ConfigureAwait(false);
        return (code, err);
    }

    /// <param name="progress">Receives the seconds written so far.</param>
    private async Task<(int ExitCode, string StdErr, byte[] StdOut)> RunFfmpegAsync(List<string> args, TimeSpan timeout, bool captureStdout, Action<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = string.IsNullOrEmpty(_mediaEncoder.EncoderPath) ? "ffmpeg" : _mediaEncoder.EncoderPath,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            WorkingDirectory = Directory.Exists(ClipDirectory) ? ClipDirectory : string.Empty
        };
        if (progress is not null)
        {
            psi.ArgumentList.Add("-progress");
            psi.ArgumentList.Add("pipe:1");
        }

        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        var stderr = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null && stderr.Length < 20000)
            {
                stderr.AppendLine(e.Data);
            }
        };
        if (progress is not null)
        {
            // Lines like "out_time_us=1234567" ("N/A" until the first frame).
            process.OutputDataReceived += (_, e) =>
            {
                const string Key = "out_time_us=";
                if (e.Data is string line && line.StartsWith(Key, StringComparison.Ordinal)
                    && long.TryParse(line.AsSpan(Key.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var us))
                {
                    progress(us / 1_000_000.0);
                }
            };
        }

        process.Start();
        process.BeginErrorReadLine();

        using var stdout = new MemoryStream();
        Task readOut;
        if (captureStdout)
        {
            readOut = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        }
        else
        {
            process.BeginOutputReadLine();
            readOut = Task.CompletedTask;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            await readOut.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
            }

            return (-1, "timeout", Array.Empty<byte>());
        }

        return (process.ExitCode, stderr.ToString(), stdout.ToArray());
    }

    /* ---------------- cleanup ---------------- */

    /// <summary>Removes expired clips and orphaned files. Called periodically.</summary>
    public void Cleanup()
    {
        var now = DateTime.UtcNow;
        foreach (var t in _tickets)
        {
            if (t.Value.Expires <= now)
            {
                _tickets.TryRemove(t.Key, out _);
            }
        }

        var changed = false;
        foreach (var clip in _clips.Values)
        {
            if (clip.ExpiresAt is DateTime exp && exp <= now)
            {
                _clips.TryRemove(clip.Id, out _);
                DeleteClipFiles(clip.Id, "expired");
                _logger.LogInformation("JellyClip: clip {Id} expired and deleted", clip.Id);
                changed = true;
            }
        }

        if (changed)
        {
            SaveIndex();
        }

        if (!Directory.Exists(ClipDirectory))
        {
            return;
        }

        var maxAge = TimeSpan.FromMinutes(Math.Max(1, Config.RetentionMinutes) + 15);
        foreach (var file in Directory.EnumerateFiles(ClipDirectory))
        {
            var name = System.IO.Path.GetFileName(file);
            var dot = name.IndexOf('.', StringComparison.Ordinal);
            var id = dot > 0 ? name[..dot] : name;
            if (!IsValidId(id) || _clips.ContainsKey(id))
            {
                continue; // clips.json and files of known clips
            }

            // Files being written can report odd timestamps on some filesystems: use the most recent
            // of creation/modification time and never touch files with a timestamp in the future or before 2020.
            var stamp = File.GetLastWriteTimeUtc(file);
            var created = File.GetCreationTimeUtc(file);
            if (created > stamp)
            {
                stamp = created;
            }

            if (stamp.Year < 2020 || stamp > now.AddMinutes(5))
            {
                continue;
            }

            var age = now - stamp;
            if (age > maxAge)
            {
                TryDeleteFile(file, $"orphan file, {age.TotalMinutes:0} minutes old");
            }
        }
    }

    private void TryDeleteFile(string path, string reason)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                _logger.LogInformation("JellyClip: file {File} deleted ({Reason}, instance {Instance})", System.IO.Path.GetFileName(path), reason, _instanceId);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "JellyClip: could not delete {Path}", path);
        }
    }

    public static string BuildDisplayName(BaseItem item)
    {
        if (item is Episode ep)
        {
            var se = ep.ParentIndexNumber is int s && ep.IndexNumber is int e ? $" S{s:00}E{e:00}" : string.Empty;
            return $"{ep.SeriesName}{se} - {ep.Name}";
        }

        return item.Name ?? "Clip";
    }

    private static string BuildFileName(BaseItem item, double start, string ext)
    {
        var name = BuildDisplayName(item);
        var invalid = System.IO.Path.GetInvalidFileNameChars().Concat(new[] { '"', '\'', ':', '/', '\\' }).ToHashSet();
        var clean = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        if (clean.Length > 80)
        {
            clean = clean[..80];
        }

        var t = TimeSpan.FromSeconds(start);
        return $"{clean} [{(int)t.TotalHours:00}h{t.Minutes:00}m{t.Seconds:00}s].{ext}";
    }

    private static string LastLines(string text, int count)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" | ", lines.TakeLast(count));
    }
}

/// <summary>The hardware encoder configured in Jellyfin (software decoding and filters, hardware encoding).</summary>
public sealed class HardwareEncoder
{
    public string Name { get; init; } = string.Empty;

    public string[] InitArgs { get; init; } = Array.Empty<string>();

    /// <summary>Filter that uploads frames to the device (null when the encoder takes system memory frames).</summary>
    public string? UploadFilter { get; init; }

    public Func<int, string[]> QualityArgs { get; init; } = _ => Array.Empty<string>();

    public Func<long, string[]> BitrateArgs { get; init; } = _ => Array.Empty<string>();

    public static HardwareEncoder? FromJellyfin(IServerConfigurationManager config)
    {
        var options = config.GetEncodingOptions();
        if (!options.EnableHardwareEncoding)
        {
            return null;
        }

        var inv = CultureInfo.InvariantCulture;
        string Rate(long b) => b.ToString(inv);
        var type = options.HardwareAccelerationType.ToString().ToLowerInvariant();
        var vaapiDevice = string.IsNullOrWhiteSpace(options.VaapiDevice) ? "/dev/dri/renderD128" : options.VaapiDevice.Trim();
        switch (type)
        {
            case "qsv":
                var qsvDevice = string.IsNullOrWhiteSpace(options.QsvDevice) ? vaapiDevice : options.QsvDevice.Trim();
                return new HardwareEncoder
                {
                    Name = "Intel QSV",
                    InitArgs = OperatingSystem.IsWindows()
                        ? new[] { "-init_hw_device", "d3d11va=dx", "-init_hw_device", "qsv=qs@dx", "-filter_hw_device", "qs" }
                        : new[] { "-init_hw_device", "vaapi=va:" + qsvDevice, "-init_hw_device", "qsv=qs@va", "-filter_hw_device", "qs" },
                    UploadFilter = "hwupload=extra_hw_frames=64",
                    QualityArgs = q => new[] { "-c:v", "h264_qsv", "-preset", "veryfast", "-global_quality", q.ToString(inv), "-look_ahead", "0" },
                    BitrateArgs = b => new[] { "-c:v", "h264_qsv", "-preset", "veryfast", "-b:v", Rate(b), "-maxrate", Rate(b), "-bufsize", Rate(b * 2) }
                };
            case "vaapi":
                return new HardwareEncoder
                {
                    Name = "VA-API",
                    InitArgs = new[] { "-init_hw_device", "vaapi=va:" + vaapiDevice, "-filter_hw_device", "va" },
                    UploadFilter = "hwupload",
                    QualityArgs = q => new[] { "-c:v", "h264_vaapi", "-rc_mode", "CQP", "-qp", q.ToString(inv) },
                    BitrateArgs = b => new[] { "-c:v", "h264_vaapi", "-rc_mode", "VBR", "-b:v", Rate(b), "-maxrate", Rate(b), "-bufsize", Rate(b * 2) }
                };
            case "nvenc":
                return new HardwareEncoder
                {
                    Name = "NVIDIA NVENC",
                    QualityArgs = q => new[] { "-c:v", "h264_nvenc", "-preset", "p4", "-rc", "vbr", "-cq", q.ToString(inv), "-b:v", "0" },
                    BitrateArgs = b => new[] { "-c:v", "h264_nvenc", "-preset", "p4", "-rc", "vbr", "-b:v", Rate(b), "-maxrate", Rate(b), "-bufsize", Rate(b * 2) }
                };
            case "amf":
                return new HardwareEncoder
                {
                    Name = "AMD AMF",
                    QualityArgs = q => new[] { "-c:v", "h264_amf", "-rc", "cqp", "-qp_i", q.ToString(inv), "-qp_p", q.ToString(inv) },
                    BitrateArgs = b => new[] { "-c:v", "h264_amf", "-rc", "vbr_peak", "-b:v", Rate(b), "-maxrate", Rate(b) }
                };
            case "videotoolbox":
                return new HardwareEncoder
                {
                    Name = "VideoToolbox",
                    QualityArgs = q => new[] { "-c:v", "h264_videotoolbox", "-q:v", Math.Clamp(100 - (q * 2), 20, 90).ToString(inv) },
                    BitrateArgs = b => new[] { "-c:v", "h264_videotoolbox", "-b:v", Rate(b), "-maxrate", Rate(b) }
                };
            default:
                return null;
        }
    }
}
