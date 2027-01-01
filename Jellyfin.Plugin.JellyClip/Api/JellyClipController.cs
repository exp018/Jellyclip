using System;
using System.IO;
using System.Linq;
using System.Net.Mime;
using System.Reflection;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyClip.Api;

public sealed class CreateClipRequest
{
    public Guid ItemId { get; set; }

    public string? MediaSourceId { get; set; }

    public int? AudioStreamIndex { get; set; }

    /// <summary>Playback position (seconds) when recording started.</summary>
    public double StartSeconds { get; set; }

    /// <summary>Playback position (seconds) when recording stopped.</summary>
    public double EndSeconds { get; set; }

    /// <summary>Subtitle track to burn in (null or negative = none).</summary>
    public int? SubtitleStreamIndex { get; set; }

    /// <summary>mp4 (default), small or gif.</summary>
    public string? Format { get; set; }

    /// <summary>Size limit in MB for the small format.</summary>
    public int? TargetSizeMb { get; set; }
}

public sealed class ClientLogRequest
{
    public string? Event { get; set; }

    public string? Detail { get; set; }
}

[ApiController]
[Route("JellyClip")]
public sealed class JellyClipController : ControllerBase
{
    private readonly ClipManager _clipManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IAuthorizationContext _authContext;
    private readonly ILogger<JellyClipController> _logger;

    private static readonly object LogLock = new();
    private static DateTime _logWindowStart = DateTime.MinValue;
    private static int _logCount;

    public JellyClipController(ClipManager clipManager, ILibraryManager libraryManager, IAuthorizationContext authContext, ILogger<JellyClipController> logger)
    {
        _clipManager = clipManager;
        _libraryManager = libraryManager;
        _authContext = authContext;
        _logger = logger;
    }

    /// <summary>Max 60 diagnostic log lines per minute, so anonymous calls cannot flood the log.</summary>
    private static bool AllowLog()
    {
        lock (LogLock)
        {
            var now = DateTime.UtcNow;
            if (now - _logWindowStart > TimeSpan.FromMinutes(1))
            {
                _logWindowStart = now;
                _logCount = 0;
            }

            return ++_logCount <= 60;
        }
    }

    private static string Short(string? s, int max = 160)
    {
        if (string.IsNullOrEmpty(s))
        {
            return "-";
        }

        s = s.Replace('\r', ' ').Replace('\n', ' ');
        return s.Length > max ? s[..max] : s;
    }

    private string ClientDescription()
    {
        var h = Request.Headers;
        var app = h["X-Requested-With"].ToString();
        return $"app={Short(app, 60)} ua={Short(h.UserAgent.ToString())}";
    }

    /// <summary>Diagnostics from the client script (is it running, did it find the header).</summary>
    [HttpPost("ClientLog")]
    [AllowAnonymous]
    public ActionResult ClientLog([FromBody] ClientLogRequest request)
    {
        if (ClipManager.Config.ClientDiagnostics && AllowLog())
        {
            _logger.LogInformation("JellyClip client: {Event} {Detail} ({Client})", Short(request.Event, 40), Short(request.Detail, 200), ClientDescription());
        }

        return NoContent();
    }

    /// <summary>Client settings (defaults, limits and whether this user may create clips).</summary>
    [HttpGet("Settings")]
    [Authorize]
    public async Task<ActionResult> GetSettings()
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        var c = ClipManager.Config;
        return Ok(new
        {
            c.RetentionMinutes,
            c.MaxClipSeconds,
            c.MaxClipsPerUser,
            c.GifMaxSeconds,
            c.AllowSubtitleBurnIn,
            Allowed = user is null || ClipManager.IsAllowed(user),
            Version = PluginVersion
        });
    }

    /// <summary>Starts creating a clip.</summary>
    [HttpPost("Clips")]
    [Authorize]
    public async Task<ActionResult> Create([FromBody] CreateClipRequest request)
    {
        var auth = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        var user = auth.User;
        if (user is null)
        {
            return Unauthorized();
        }

        if (!ClipManager.IsAllowed(user))
        {
            return NotAllowed();
        }

        var item = _libraryManager.GetItemById(request.ItemId);
        if (item is null || !item.IsVisible(user, false))
        {
            return NotFound(ApiError(new ClipException("err.notFound")));
        }

        var start = Math.Max(0, request.StartSeconds);
        var duration = request.EndSeconds - start;
        if (duration < 1)
        {
            return BadRequest(ApiError(new ClipException("err.tooShort")));
        }

        if (duration > ClipManager.Config.MaxClipSeconds + 1)
        {
            return BadRequest(ApiError(new ClipException("err.tooLong", ClipManager.Config.MaxClipSeconds)));
        }

        var format = ClipFormats.Normalize(request.Format);
        if (format == ClipFormats.Gif && duration > ClipManager.Config.GifMaxSeconds + 1)
        {
            return BadRequest(ApiError(new ClipException("err.gifTooLong", ClipManager.Config.GifMaxSeconds)));
        }

        try
        {
            var clip = _clipManager.Create(user, item, new ClipRequest
            {
                MediaSourceId = request.MediaSourceId,
                AudioStreamIndex = request.AudioStreamIndex,
                SubtitleStreamIndex = request.SubtitleStreamIndex is int sub && sub >= 0 ? sub : null,
                StartSeconds = start,
                DurationSeconds = duration,
                Format = format,
                TargetSizeMb = request.TargetSizeMb ?? 0
            });
            return Ok(ToDto(clip));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiError(ex));
        }
    }

    /// <summary>Lists the current user's clips.</summary>
    [HttpGet("Clips")]
    [Authorize]
    public async Task<ActionResult> List()
    {
        var auth = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        if (auth.User is null)
        {
            return Unauthorized();
        }

        return Ok(_clipManager.GetClipsForUser(auth.User.Id).Select(ToDto));
    }

    /// <summary>Downloads a clip (only its owner or an administrator).</summary>
    [HttpGet("Clips/{id}")]
    [Authorize]
    public async Task<ActionResult> Get([FromRoute] string id)
    {
        var auth = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        if (auth.User is null)
        {
            return Unauthorized();
        }

        var clip = _clipManager.GetClip(id);
        var isAdmin = auth.User.Permissions.Any(p => p.Kind == PermissionKind.IsAdministrator && p.Value);
        if ((clip is null && !isAdmin) || (clip is not null && clip.UserId != auth.User.Id && !isAdmin))
        {
            return NotFoundPage("err.clipGone");
        }

        var path = _clipManager.GetClipPath(id);
        if (path is null)
        {
            return NotFoundPage("err.clipGone");
        }

        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(path, ClipManager.ContentType(clip), clip?.FileName ?? $"clip-{id}.mp4", true);
    }

    /// <summary>Small preview image of a ready clip.</summary>
    [HttpGet("Clips/{id}/Thumbnail")]
    [Authorize]
    public async Task<ActionResult> Thumbnail([FromRoute] string id)
    {
        var auth = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        if (auth.User is null)
        {
            return Unauthorized();
        }

        var clip = _clipManager.GetClip(id);
        var isAdmin = auth.User.Permissions.Any(p => p.Kind == PermissionKind.IsAdministrator && p.Value);
        var path = clip is not null && (clip.UserId == auth.User.Id || isAdmin) ? _clipManager.GetThumbnailPath(id) : null;
        if (path is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=600";
        return PhysicalFile(path, "image/jpeg");
    }

    /// <summary>Information for the trim editor: runtime, HDR and subtitle tracks of an item.</summary>
    [HttpGet("Items/{itemId}/Info")]
    [Authorize]
    public async Task<ActionResult> ItemInfo([FromRoute] Guid itemId, [FromQuery] string? mediaSourceId)
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        if (user is null)
        {
            return Unauthorized();
        }

        var item = _libraryManager.GetItemById(itemId);
        if (item is null || !item.IsVisible(user, false))
        {
            return NotFound(ApiError(new ClipException("err.notFound")));
        }

        if (!ClipManager.IsAllowed(user))
        {
            return NotAllowed();
        }

        try
        {
            var source = _clipManager.ResolveSource(user, item, mediaSourceId, null);
            return Ok(new
            {
                Name = ClipManager.BuildDisplayName(item),
                RuntimeSeconds = (item.RunTimeTicks ?? 0) / (double)TimeSpan.TicksPerSecond,
                source.IsHdr,
                Tonemap = source.IsHdr && ClipManager.Config.TonemapHdr,
                Subtitles = ClipManager.Config.AllowSubtitleBurnIn ? ClipManager.SubtitleOptions(source) : Array.Empty<SubtitleOption>()
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiError(ex));
        }
    }

    /// <summary>A frame of the item at the given second (JPEG), to preview the clip's start and end.</summary>
    [HttpGet("Items/{itemId}/Frame")]
    [Authorize]
    public async Task<ActionResult> Frame([FromRoute] Guid itemId, [FromQuery] double t, [FromQuery] string? mediaSourceId)
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        if (user is null)
        {
            return Unauthorized();
        }

        var item = _libraryManager.GetItemById(itemId);
        if (item is null || !item.IsVisible(user, false))
        {
            return NotFound();
        }

        if (!ClipManager.IsAllowed(user))
        {
            return NotAllowed();
        }

        try
        {
            var jpeg = await _clipManager.GetFrameAsync(user, item, mediaSourceId, t).ConfigureAwait(false);
            if (jpeg is null)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            Response.Headers.CacheControl = "private, max-age=3600";
            return File(jpeg, "image/jpeg");
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiError(ex));
        }
    }

    /// <summary>A small MP4 of the selected part of an item (first 60 seconds), to check it before creating the clip.</summary>
    [HttpGet("Items/{itemId}/Preview")]
    [Authorize]
    public async Task<ActionResult> Preview([FromRoute] Guid itemId, [FromQuery] double start, [FromQuery] double end, [FromQuery] string? mediaSourceId, [FromQuery] int? audioStreamIndex)
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        if (user is null)
        {
            return Unauthorized();
        }

        var item = _libraryManager.GetItemById(itemId);
        if (item is null || !item.IsVisible(user, false))
        {
            return NotFound(ApiError(new ClipException("err.notFound")));
        }

        if (!ClipManager.IsAllowed(user))
        {
            return NotAllowed();
        }

        // Also false for NaN, which would otherwise reach ffmpeg.
        if (!(end - start >= 1))
        {
            return BadRequest(ApiError(new ClipException("err.tooShort")));
        }

        try
        {
            var mp4 = await _clipManager.GetPreviewAsync(user, item, mediaSourceId, audioStreamIndex, start, end - start, HttpContext.RequestAborted).ConfigureAwait(false);
            if (mp4 is null)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            Response.Headers.CacheControl = "private, max-age=600";
            return File(mp4, "video/mp4");
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiError(ex));
        }
        catch (OperationCanceledException)
        {
            return StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
    }

    /// <summary>Creates a temporary download link for one of the user's clips.</summary>
    [HttpPost("Clips/{id}/DownloadTicket")]
    [Authorize]
    public async Task<ActionResult> CreateDownloadTicket([FromRoute] string id)
    {
        var auth = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        if (auth.User is null)
        {
            return Unauthorized();
        }

        var clip = _clipManager.GetClip(id);
        var isAdmin = auth.User.Permissions.Any(p => p.Kind == PermissionKind.IsAdministrator && p.Value);
        if (clip is null || (clip.UserId != auth.User.Id && !isAdmin) || _clipManager.GetClipPath(id) is null)
        {
            return NotFound(ApiError(new ClipException("err.clipGone")));
        }

        var ticket = _clipManager.CreateDownloadTicket(id);
        return Ok(new { Url = "JellyClip/Download/" + ticket + "/" + Uri.EscapeDataString(clip.FileName) });
    }

    /// <summary>
    /// Downloads a clip through a temporary token (valid 5 minutes). Anonymous because plain links,
    /// download managers and app web views cannot send the Authorization header.
    /// </summary>
    [HttpGet("Download/{ticket}/{fileName?}")]
    [AllowAnonymous]
    public ActionResult Download([FromRoute] string ticket)
    {
        var clipId = _clipManager.ResolveDownloadTicket(ticket);
        var path = clipId is null ? null : _clipManager.GetClipPath(clipId);
        if (clipId is null || path is null)
        {
            return NotFoundPage("err.linkExpired");
        }

        var clip = _clipManager.GetClip(clipId);
        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(path, ClipManager.ContentType(clip), clip?.FileName ?? $"clip-{clipId}.mp4", true);
    }

    [HttpDelete("Clips/{id}")]
    [Authorize]
    public async Task<ActionResult> Delete([FromRoute] string id)
    {
        var auth = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        if (auth.User is null)
        {
            return Unauthorized();
        }

        var isAdmin = auth.User.Permissions.Any(p => p.Kind == PermissionKind.IsAdministrator && p.Value);
        return _clipManager.Delete(id, auth.User.Id, isAdmin) ? NoContent() : NotFound();
    }

    /// <summary>Plugin version, used to make browsers fetch new scripts after an update.</summary>
    public static string PluginVersion => typeof(JellyClipController).Assembly.GetName().Version?.ToString() ?? "0";

    /// <summary>Reads an embedded web file and fills in the version placeholder.</summary>
    public static string? ReadWebResource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Jellyfin.Plugin.JellyClip.Web." + name);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd()
            .Replace("__JC_VERSION__", PluginVersion, StringComparison.Ordinal)
            .Replace("/*__JC_LANGS__*/{}", Localization.Json, StringComparison.Ordinal);
    }

    private ActionResult Script(string name, string? v, bool withTexts = false)
    {
        var js = ReadWebResource(name);
        if (js is not null && withTexts)
        {
            js = ReadWebResource("i18n.js") + "\n" + js;
        }

        if (js is null)
        {
            return NotFound();
        }

        // A versioned URL never changes content: let browsers keep it. Otherwise always revalidate.
        Response.Headers.CacheControl = v == PluginVersion ? "public, max-age=31536000, immutable" : "no-cache";
        return Content(js, "application/javascript; charset=utf-8");
    }

    /// <summary>The web client script that adds the clip button to the player.</summary>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult ClientScript([FromQuery] string? v)
    {
        if (ClipManager.Config.ClientDiagnostics && AllowLog())
        {
            _logger.LogInformation("JellyClip: client script requested ({Client})", ClientDescription());
        }

        return Script("jellyclip.js", v, withTexts: true);
    }

    /// <summary>Translations only (for the remote and the settings page).</summary>
    [HttpGet("I18nScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult I18nScript([FromQuery] string? v) => Script("i18n.js", v);

    /// <summary>Code shared by the player script and the remote page (trim editor, share, thumbnails).</summary>
    [HttpGet("CommonScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult CommonScript([FromQuery] string? v) => Script("common.js", v);

    /// <summary>Plugin icon (browser tab and phone home screen).</summary>
    [HttpGet("Icon")]
    [AllowAnonymous]
    public ActionResult Icon()
    {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Jellyfin.Plugin.JellyClip.Web.icon.png");
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=86400";
        return File(stream, "image/png");
    }

    /// <summary>Error for the client: English text plus the code it uses to show it in the user's language.</summary>
    internal static object ApiError(InvalidOperationException ex) => ex is ClipException c
        ? new { Error = c.Message, ErrorCode = c.Code, ErrorArgs = c.Args }
        : new { Error = ex.Message };

    private ObjectResult NotAllowed() => StatusCode(StatusCodes.Status403Forbidden, ApiError(new ClipException("err.notAllowed")));

    /// <summary>Plain 404 text, in the browser's language, for links opened directly in the browser.</summary>
    private ContentResult NotFoundPage(string key) => new()
    {
        StatusCode = StatusCodes.Status404NotFound,
        ContentType = "text/plain; charset=utf-8",
        Content = Localization.Text(Localization.FromAcceptLanguage(Request.Headers.AcceptLanguage.ToString()), key)
    };

    private static object ToDto(ClipInfo c) => new
    {
        c.Id,
        c.ItemId,
        c.ItemName,
        c.StartSeconds,
        c.DurationSeconds,
        c.CreatedAt,
        c.ReadyAt,
        c.ExpiresAt,
        Status = c.Status.ToString(),
        Error = c.Status == ClipStatus.Failed ? c.Error : null,
        ErrorCode = c.Status == ClipStatus.Failed ? c.ErrorCode : null,
        ErrorArgs = c.Status == ClipStatus.Failed ? c.ErrorArgs : null,
        c.SizeBytes,
        c.FileName,
        c.Format,
        c.TargetSizeMb,
        c.Extension,
        c.SubtitlesBurned,
        c.SubtitleLabel,
        c.Tonemapped,
        c.Encoder,
        c.HasThumbnail,
        c.Progress
    };
}
