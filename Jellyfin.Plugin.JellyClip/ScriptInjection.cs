using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.JellyClip;

/// <summary>Puts <see cref="ScriptInjectionMiddleware"/> in front of Jellyfin's pipeline.</summary>
public sealed class ScriptInjectionStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.UseMiddleware<ScriptInjectionMiddleware>();
            next(app);
        };
    }
}

/// <summary>
/// Adds a &lt;script&gt; tag for the JellyClip client script to the web client's index.html
/// while it is served, so no file in the (often read-only) web folder has to be changed.
/// </summary>
public sealed class ScriptInjectionMiddleware
{
    private const string Marker = "JellyClip/ClientScript";
    private readonly RequestDelegate _next;

    public ScriptInjectionMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var webIdx = FindWebIndex(path);
        if (webIdx < 0 || !HttpMethods.IsGet(context.Request.Method) || !(ClipManager.Config.InjectClientScript))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        // Make sure we get a full, uncompressed body we can rewrite.
        context.Request.Headers.Remove("Accept-Encoding");
        context.Request.Headers.Remove("If-None-Match");
        context.Request.Headers.Remove("If-Modified-Since");

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        buffer.Position = 0;
        var contentType = context.Response.ContentType ?? string.Empty;
        if (context.Response.StatusCode == StatusCodes.Status200OK
            && contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase)
            && !context.Response.Headers.ContainsKey("Content-Encoding"))
        {
            var html = await new StreamReader(buffer, Encoding.UTF8).ReadToEndAsync().ConfigureAwait(false);
            if (!html.Contains(Marker, StringComparison.Ordinal))
            {
                var prefix = path[..webIdx];
                var tag = $"<script defer src=\"{prefix}/{Marker}?v={Api.JellyClipController.PluginVersion}\"></script>";
                var bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
                html = bodyEnd >= 0 ? html.Insert(bodyEnd, tag) : html + tag;
            }

            var bytes = Encoding.UTF8.GetBytes(html);
            context.Response.Headers.Remove("ETag");
            context.Response.Headers.Remove("Last-Modified");
            context.Response.ContentLength = bytes.Length;
            await originalBody.WriteAsync(bytes).ConfigureAwait(false);
        }
        else
        {
            await buffer.CopyToAsync(originalBody).ConfigureAwait(false);
        }
    }

    /// <summary>Returns the index of "/web" when the path is the web client's index page, otherwise -1.</summary>
    private static int FindWebIndex(string path)
    {
        foreach (var suffix in new[] { "/web/index.html", "/web/" })
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return path.Length - suffix.Length;
            }
        }

        return -1;
    }
}
