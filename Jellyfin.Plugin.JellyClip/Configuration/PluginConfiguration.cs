using System;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.JellyClip.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Minutes a finished clip stays on the server.</summary>
    public int RetentionMinutes { get; set; } = 10;

    /// <summary>Maximum clip length in seconds.</summary>
    public int MaxClipSeconds { get; set; } = 300;

    /// <summary>Maximum output height (0 = keep source).</summary>
    public int MaxHeight { get; set; } = 1080;

    /// <summary>x264 CRF (quality: lower is better). Also used as quality level for hardware encoders.</summary>
    public int Crf { get; set; } = 23;

    /// <summary>x264 preset.</summary>
    public string Preset { get; set; } = "veryfast";

    /// <summary>Copy streams without re-encoding (fast, cut is snapped to keyframes, may not play in browsers).</summary>
    public bool StreamCopy { get; set; }

    /// <summary>Maximum active (not expired) clips per user.</summary>
    public int MaxClipsPerUser { get; set; } = 5;

    /// <summary>Maximum encodes running at the same time on the server.</summary>
    public int MaxConcurrentEncodes { get; set; } = 2;

    /// <summary>Inject the player button script into the web client automatically.</summary>
    public bool InjectClientScript { get; set; } = true;

    /// <summary>Use the hardware encoder configured in Jellyfin (Dashboard → Playback → Transcoding), falling back to x264.</summary>
    public bool UseHardwareEncoding { get; set; } = true;

    /// <summary>Convert HDR sources to SDR, so colors look right everywhere.</summary>
    public bool TonemapHdr { get; set; } = true;

    /// <summary>Allow burning the active subtitle track into the clip.</summary>
    public bool AllowSubtitleBurnIn { get; set; } = true;

    /// <summary>Maximum GIF length in seconds.</summary>
    public int GifMaxSeconds { get; set; } = 20;

    /// <summary>GIF width in pixels.</summary>
    public int GifWidth { get; set; } = 480;

    /// <summary>GIF frames per second.</summary>
    public int GifFps { get; set; } = 12;

    /// <summary>Only users with Jellyfin's download permission can create clips.</summary>
    public bool RequireDownloadPermission { get; set; }

    /// <summary>Ids of the users who cannot create clips (everyone else can, new users included).</summary>
    public string[] BlockedUserIds { get; set; } = Array.Empty<string>();

    /// <summary>Write the client script's diagnostic lines to the Jellyfin log.</summary>
    public bool ClientDiagnostics { get; set; } = true;
}
