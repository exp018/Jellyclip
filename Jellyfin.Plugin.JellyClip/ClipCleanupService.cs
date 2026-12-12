using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyClip;

/// <summary>Deletes expired clips every 20 seconds.</summary>
public sealed class ClipCleanupService : BackgroundService
{
    private readonly ClipManager _clipManager;
    private readonly RemoteRecorder _remoteRecorder;
    private readonly ILogger<ClipCleanupService> _logger;

    public ClipCleanupService(ClipManager clipManager, RemoteRecorder remoteRecorder, ILogger<ClipCleanupService> logger)
    {
        _clipManager = clipManager;
        _remoteRecorder = remoteRecorder;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        do
        {
            try
            {
                _clipManager.Cleanup();
                _remoteRecorder.Cleanup();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "JellyClip: errore durante la pulizia delle clip");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
