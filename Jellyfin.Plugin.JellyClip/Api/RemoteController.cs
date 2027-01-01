using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.JellyClip.Api;

/// <summary>Remote page: record clips of what plays on a TV or native app, from a phone/browser.</summary>
[ApiController]
[Route("JellyClip/Remote")]
public sealed class RemoteController : ControllerBase
{
    private readonly RemoteRecorder _recorder;
    private readonly IAuthorizationContext _authContext;

    public RemoteController(RemoteRecorder recorder, IAuthorizationContext authContext)
    {
        _recorder = recorder;
        _authContext = authContext;
    }

    /// <summary>The remote page itself (it authenticates with the web client's stored login).</summary>
    [HttpGet("")]
    [AllowAnonymous]
    public ActionResult Page()
    {
        var html = JellyClipController.ReadWebResource("remote.html");
        if (html is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpGet("Sessions")]
    [Authorize]
    public async Task<ActionResult> Sessions()
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        if (user is null)
        {
            return Unauthorized();
        }

        var c = ClipManager.Config;
        return Ok(new { c.MaxClipSeconds, c.RetentionMinutes, c.GifMaxSeconds, c.AllowSubtitleBurnIn, Allowed = ClipManager.IsAllowed(user), Sessions = _recorder.GetSessions(user.Id) });
    }

    [HttpPost("Sessions/{sessionId}/Start")]
    [Authorize]
    public async Task<ActionResult> Start([FromRoute] string sessionId)
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        if (user is null)
        {
            return Unauthorized();
        }

        if (!ClipManager.IsAllowed(user))
        {
            return StatusCode(403, JellyClipController.ApiError(new ClipException("err.notAllowed")));
        }

        try
        {
            var rec = _recorder.Start(user, sessionId);
            return Ok(new { rec.StartSeconds, rec.StartedAt });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(JellyClipController.ApiError(ex));
        }
    }

    [HttpPost("Sessions/{sessionId}/Stop")]
    [Authorize]
    public async Task<ActionResult> Stop([FromRoute] string sessionId)
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        if (user is null)
        {
            return Unauthorized();
        }

        try
        {
            return Ok(_recorder.Stop(user, sessionId));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(JellyClipController.ApiError(ex));
        }
    }

    /// <summary>Draft of the last N seconds played on the device.</summary>
    [HttpPost("Sessions/{sessionId}/Last")]
    [Authorize]
    public async Task<ActionResult> Last([FromRoute] string sessionId, [FromQuery] double seconds = 30)
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        if (user is null)
        {
            return Unauthorized();
        }

        if (!ClipManager.IsAllowed(user))
        {
            return StatusCode(403, JellyClipController.ApiError(new ClipException("err.notAllowed")));
        }

        try
        {
            return Ok(_recorder.Last(user, sessionId, seconds));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(JellyClipController.ApiError(ex));
        }
    }

    [HttpPost("Sessions/{sessionId}/Cancel")]
    [Authorize]
    public async Task<ActionResult> Cancel([FromRoute] string sessionId)
    {
        var user = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).User;
        if (user is null)
        {
            return Unauthorized();
        }

        return _recorder.Cancel(user.Id, sessionId) ? NoContent() : NotFound();
    }
}
