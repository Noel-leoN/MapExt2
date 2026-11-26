using System.Collections.Concurrent;
using System.Windows;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Integrity;
using MapExTools.Core.Paths;

namespace MapExTools.Services;

/// <summary>
/// 窗口级独立的按需模组完整性检查服务（v1.2）：
/// <list type="bullet">
/// <item>构造时不自动启动、不挂接主窗口 1.5 秒 <c>Poll()</c> 定时器，仅响应用户手动点击「开始完整性检查」；</item>
/// <item>跨界面语言切换直接复用语言无关的 <see cref="Report"/> 与 <see cref="_integrityCache"/> 指纹缓存，零重扫；</item>
/// <item>游戏目录、播放集选择或磁盘状态变化时仅标记过期，绝不自动启动后台扫描。</item>
/// </list>
/// </summary>
public sealed class IntegrityScanService
{
    private readonly UserDataPaths _paths;
    private readonly Func<string?> _gameDirProvider;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<AssemblyFileFingerprint, AssemblyIntegrityResult> _integrityCache = new();

    private CancellationTokenSource? _activeCts;
    private long _requestSeq;
    private bool _isScanning;
    private bool _environmentChanged;
    private string? _lastScannedGameDir;

    public IntegrityScanService(UserDataPaths paths, Func<string?> gameDirProvider)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(gameDirProvider);

        _paths = paths;
        _gameDirProvider = gameDirProvider;
    }

    /// <summary>扫描状态、进度、报告或过期标记变化时在 UI 线程触发。</summary>
    public event EventHandler? Changed;

    public bool IsScanning
    {
        get { lock (_gate) return _isScanning; }
    }

    public IntegrityScanProgress? Progress { get; private set; }

    public ModIntegrityReport? Report { get; private set; }

    public string? LastError { get; private set; }

    public bool LastCanceled { get; private set; }

    /// <summary>最近一次完成扫描对应的播放集标识（激活项或指定预览播放集 ID）。</summary>
    public string? LastScannedPlaysetId => Report?.EffectivePlaysetId;

    /// <summary>按需启动一次后台完整性扫描；若已有进行中的扫描则先取消旧任务。</summary>
    public void StartScan(string? targetPlaysetId = null, bool clearCache = false)
    {
        string? normalizedTarget = string.IsNullOrWhiteSpace(targetPlaysetId) ? null : targetPlaysetId.Trim();
        string? gameDir = _gameDirProvider();

        if (clearCache)
            _integrityCache.Clear();

        CancellationTokenSource? previousCts;
        CancellationTokenSource nextCts = new();
        long reqSeq;

        lock (_gate)
        {
            previousCts = _activeCts;
            _activeCts = nextCts;
            reqSeq = ++_requestSeq;
            _isScanning = true;
        }

        CancelAndDisposeQuietly(previousCts);

        DispatchToUi(() =>
        {
            if (!IsCurrentRequest(reqSeq))
                return;

            Progress = null;
            LastError = null;
            LastCanceled = false;
            Changed?.Invoke(this, EventArgs.Empty);
        });

        _ = RunScanAsync(normalizedTarget, gameDir, reqSeq, nextCts);
    }

    /// <summary>请求取消当前进行中的完整性扫描。</summary>
    public void CancelScan()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _activeCts;
        }

        if (cts == null)
            return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已结束释放，安全忽略
        }
    }

    /// <summary>标记环境或磁盘状态已变动（仅标过期，绝不自动启动扫描）。</summary>
    public void MarkEnvironmentChanged()
    {
        bool shouldNotify;
        lock (_gate)
        {
            shouldNotify = Report != null && !_environmentChanged;
            if (Report != null)
                _environmentChanged = true;
        }

        if (shouldNotify)
            NotifyChangedOnUiThread();
    }

    /// <summary>判断现有报告是否相对于目标播放集（按请求 ID）或环境状态已过期。</summary>
    public bool IsStaleFor(string? currentPlaysetId)
    {
        ModIntegrityReport? report = Report;
        if (report == null)
            return false;

        lock (_gate)
        {
            if (_environmentChanged)
                return true;

            string? normalized = string.IsNullOrWhiteSpace(currentPlaysetId) ? null : currentPlaysetId.Trim();
            if (normalized == null)
                return !report.IsTargetActivePlayset;

            return !string.Equals(report.EffectivePlaysetId, normalized, StringComparison.Ordinal);
        }
    }

    /// <summary>判断现有报告是否相对于当前冲突页所选播放集及磁盘扫描时间戳已过期。</summary>
    public bool IsStaleFor(
        PlaysetScanResult? currentPlayset,
        string? selectedPlaysetId = null,
        DateTime? currentWorkspaceScannedAtUtc = null)
    {
        ModIntegrityReport? report = Report;
        if (report == null)
            return false;

        lock (_gate)
        {
            if (_environmentChanged)
                return true;

            string? currentGameDir = _gameDirProvider();
            if (!string.Equals(_lastScannedGameDir, currentGameDir, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (currentPlayset != null)
        {
            if (report.IsTargetActivePlayset != currentPlayset.IsTargetActivePlayset)
                return true;

            if (!string.Equals(report.EffectivePlaysetId, currentPlayset.EffectivePlaysetId, StringComparison.Ordinal))
                return true;
        }
        else
        {
            string? normalized = string.IsNullOrWhiteSpace(selectedPlaysetId) ? null : selectedPlaysetId.Trim();
            if (normalized == null)
            {
                if (!report.IsTargetActivePlayset)
                    return true;
            }
            else if (!string.Equals(report.EffectivePlaysetId, normalized, StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (currentWorkspaceScannedAtUtc is { } wsTime &&
            wsTime > report.ScannedAtUtc.AddSeconds(1))
        {
            return true;
        }

        return false;
    }

    private async Task RunScanAsync(string? targetPlaysetId, string? gameDir, long reqSeq, CancellationTokenSource cts)
    {
        long lastProgressTick = 0;
        var progress = new SynchronousProgress<IntegrityScanProgress>(p =>
        {
            long now = Environment.TickCount64;
            if (p.ScannedDlls < p.TotalDlls && now - lastProgressTick < 60)
                return;

            lastProgressTick = now;
            DispatchToUi(() =>
            {
                if (!IsCurrentRequest(reqSeq))
                    return;

                Progress = p;
                Changed?.Invoke(this, EventArgs.Empty);
            });
        });

        try
        {
            ModIntegrityReport report = await Task.Run(
                () => ModIntegrityScanner.Scan(_paths, gameDir, targetPlaysetId, _integrityCache, progress, cts.Token),
                cts.Token);

            bool apply;
            lock (_gate)
            {
                apply = reqSeq == _requestSeq;
                if (apply)
                {
                    _isScanning = false;
                    _environmentChanged = false;
                    _lastScannedGameDir = gameDir;
                }
            }

            if (apply)
            {
                DispatchToUi(() =>
                {
                    if (!IsCurrentRequest(reqSeq))
                        return;

                    Report = report;
                    Progress = null;
                    LastError = null;
                    LastCanceled = false;
                    Changed?.Invoke(this, EventArgs.Empty);
                });
            }
        }
        catch (OperationCanceledException)
        {
            bool apply;
            lock (_gate)
            {
                apply = reqSeq == _requestSeq;
                if (apply)
                    _isScanning = false;
            }

            if (apply)
            {
                DispatchToUi(() =>
                {
                    if (!IsCurrentRequest(reqSeq))
                        return;

                    Progress = null;
                    LastError = null;
                    LastCanceled = true;
                    Changed?.Invoke(this, EventArgs.Empty);
                });
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            bool apply;
            lock (_gate)
            {
                apply = reqSeq == _requestSeq;
                if (apply)
                    _isScanning = false;
            }

            if (apply)
            {
                string errMsg = ex.Message;
                DispatchToUi(() =>
                {
                    if (!IsCurrentRequest(reqSeq))
                        return;

                    Progress = null;
                    LastError = errMsg;
                    LastCanceled = false;
                    Changed?.Invoke(this, EventArgs.Empty);
                });
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_activeCts, cts))
                    _activeCts = null;
            }

            cts.Dispose();
        }
    }

    private bool IsCurrentRequest(long reqSeq)
    {
        lock (_gate)
            return reqSeq == _requestSeq;
    }

    private static void CancelAndDisposeQuietly(CancellationTokenSource? cts)
    {
        if (cts == null)
            return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放，忽略
        }
    }

    private void NotifyChangedOnUiThread() => DispatchToUi(() => Changed?.Invoke(this, EventArgs.Empty));

    private static void DispatchToUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _ = dispatcher.BeginInvoke(action);
        }
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
