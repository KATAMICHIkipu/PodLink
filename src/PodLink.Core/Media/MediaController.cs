using PodLink.Core.Diagnostics;
using Windows.Media.Control;

namespace PodLink.Core.Media;

/// <summary>通过系统媒体传输控件（SMTC）暂停/恢复正在播放的媒体，只恢复由我们暂停的会话。</summary>
public sealed class MediaController
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly HashSet<string> _pausedByUs = new();
    public DateTime? PausedAt { get; private set; }

    private async Task<GlobalSystemMediaTransportControlsSessionManager?> GetManagerAsync()
    {
        if (_manager is not null) return _manager;
        try { _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch (Exception ex) { Log.Error("获取 SMTC 失败", ex); }
        return _manager;
    }

    public async Task<bool> IsAnythingPlayingAsync()
    {
        var mgr = await GetManagerAsync();
        if (mgr is null) return false;
        return mgr.GetSessions().Any(s => SafeStatus(s) == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
    }

    /// <param name="remember">false 时只暂停、不记录（之后不会被 ResumeAsync 恢复）。</param>
    public async Task<bool> PauseAllAsync(bool remember = true)
    {
        var mgr = await GetManagerAsync();
        if (mgr is null) return false;
        bool any = false;
        foreach (var s in mgr.GetSessions())
        {
            if (SafeStatus(s) != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
            try
            {
                if (await s.TryPauseAsync())
                {
                    if (remember) _pausedByUs.Add(s.SourceAppUserModelId);
                    any = true;
                    Log.Info($"已暂停 {s.SourceAppUserModelId}");
                }
            }
            catch (Exception ex) { Log.Warn($"暂停失败 {s.SourceAppUserModelId}: {ex.Message}"); }
        }
        if (any && remember) PausedAt = DateTime.UtcNow;
        return any;
    }

    public bool HasPaused => _pausedByUs.Count > 0;

    public async Task ResumeAsync()
    {
        if (_pausedByUs.Count == 0) return;
        var mgr = await GetManagerAsync();
        if (mgr is null) return;
        foreach (var s in mgr.GetSessions())
        {
            if (!_pausedByUs.Contains(s.SourceAppUserModelId)) continue;
            if (SafeStatus(s) == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
            try
            {
                await s.TryPlayAsync();
                Log.Info($"已恢复 {s.SourceAppUserModelId}");
            }
            catch (Exception ex) { Log.Warn($"恢复失败 {s.SourceAppUserModelId}: {ex.Message}"); }
        }
        Forget();
    }

    public void Forget()
    {
        _pausedByUs.Clear();
        PausedAt = null;
    }

    private static GlobalSystemMediaTransportControlsSessionPlaybackStatus SafeStatus(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.GetPlaybackInfo().PlaybackStatus; }
        catch { return GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed; }
    }
}
