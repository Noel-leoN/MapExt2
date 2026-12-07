namespace MapExTools.Core.Config;

/// <summary>物理像素矩形（左上角 + 宽高）。</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public long Right => (long)Left + Width;

    public long Bottom => (long)Top + Height;

    public double CenterX => Left + (Width / 2.0);

    public double CenterY => Top + (Height / 2.0);
}

/// <summary>单个在线显示器的屏幕矩形与工作区矩形（均为 Win32 虚拟屏幕物理像素坐标）。</summary>
public readonly record struct MonitorWorkRect(PixelRect Monitor, PixelRect Work, bool IsPrimary)
{
    /// <summary>任务栏停靠在左侧时的工作区原点水平偏移（<c>rcWork.Left - rcMonitor.Left</c>）。</summary>
    public int WorkOriginOffsetX => Work.Left - Monitor.Left;

    /// <summary>任务栏停靠在顶部时的工作区原点垂直偏移（<c>rcWork.Top - rcMonitor.Top</c>）。</summary>
    public int WorkOriginOffsetY => Work.Top - Monitor.Top;

    /// <summary>
    /// 换算到 Win32 <c>WINDOWPLACEMENT.rcNormalPosition</c> 使用的 workspace 坐标系后的工作区矩形：
    /// 减去该屏任务栏原点偏移，避免左/顶任务栏每次重开漂移一个任务栏宽度/高度。
    /// </summary>
    public PixelRect WorkspaceRect =>
        new(Work.Left - WorkOriginOffsetX, Work.Top - WorkOriginOffsetY, Work.Width, Work.Height);
}

/// <summary>WPF 逻辑像素（DIP）尺寸。</summary>
public readonly record struct DipSize(double Width, double Height);

/// <summary>
/// 主窗口首次启动尺寸钳位与多屏 <c>WINDOWPLACEMENT</c> 可见性校验（纯算法，无 WPF / Win32 依赖）。
/// </summary>
public static class WindowPlacementMath
{
    public const double DefaultWidthDip = 1200;
    public const double DefaultHeightDip = 820;
    public const double DefaultWorkAreaMarginDip = 24;

    /// <summary>容错下限：小于该像素宽高的手改配置视为无效并回退默认尺寸。</summary>
    public const int MinSavedDimensionPx = 200;

    /// <summary>容错上限：防止异常超大数值导致布局或整数计算异常。</summary>
    public const int MaxSavedDimensionPx = 65536;

    /// <summary>首次启动无已保存几何时，将默认 DIP 尺寸按主屏工作区留边钳位。</summary>
    public static DipSize ClampInitialSizeDip(
        double defaultWidth,
        double defaultHeight,
        double minWidth,
        double minHeight,
        double workWidth,
        double workHeight,
        double margin = DefaultWorkAreaMarginDip)
    {
        return new DipSize(
            ClampAxis(defaultWidth, minWidth, workWidth, margin),
            ClampAxis(defaultHeight, minHeight, workHeight, margin));
    }

    /// <summary>
    /// 归一化从 <c>MapExTools.json</c> 读入的窗口几何；宽高无效或右下角坐标溢出 <see cref="int"/> 时返回 <see langword="null"/>。
    /// 允许合法的离屏坐标（如 <c>-99999</c>），交由 <see cref="ResolvePlacement"/> 拉回最近在线显示器。
    /// </summary>
    public static WindowPlacementConfig? Normalize(WindowPlacementConfig? saved)
    {
        if (saved == null)
            return null;

        if (saved.Width < MinSavedDimensionPx || saved.Height < MinSavedDimensionPx)
            return null;

        if (saved.Width > MaxSavedDimensionPx || saved.Height > MaxSavedDimensionPx)
            return null;

        long right = (long)saved.Left + saved.Width;
        long bottom = (long)saved.Top + saved.Height;
        if (right is < int.MinValue or > int.MaxValue || bottom is < int.MinValue or > int.MaxValue)
            return null;

        return saved;
    }

    /// <summary>
    /// 校验已保存的 workspace 矩形是否仍有足够标题栏条带落在任一在线显示器工作区内：
    /// 满足时保留原位置并按该屏钳位宽高；否则选中心点最近的在线显示器（距离相同时优先主屏）居中并钳位。
    /// </summary>
    public static WindowPlacementConfig ResolvePlacement(
        WindowPlacementConfig saved,
        IReadOnlyList<MonitorWorkRect> monitors,
        int minWidthPx,
        int minHeightPx,
        int minTitleVisibleW = 120,
        int minTitleVisibleH = 32)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(monitors);

        int safeMinW = Math.Max(MinSavedDimensionPx, minWidthPx);
        int safeMinH = Math.Max(MinSavedDimensionPx, minHeightPx);
        int titleStripH = Math.Max(1, minTitleVisibleH);
        int reqTitleWBase = Math.Max(1, minTitleVisibleW);

        var savedRect = new PixelRect(saved.Left, saved.Top, saved.Width, saved.Height);
        var titleStrip = new PixelRect(saved.Left, saved.Top, saved.Width, Math.Min(saved.Height, titleStripH));

        MonitorWorkRect? bestVisible = null;
        long bestArea = 0;
        bool hasAnyValidMonitor = false;

        foreach (MonitorWorkRect monitor in monitors)
        {
            PixelRect ws = monitor.WorkspaceRect;
            if (ws.Width <= 0 || ws.Height <= 0)
                continue;

            hasAnyValidMonitor = true;
            int reqW = Math.Min(reqTitleWBase, ws.Width);
            int reqH = Math.Min(titleStripH, ws.Height);

            (long iw, long ih) = IntersectSize(titleStrip, ws);
            if (iw < reqW || ih < reqH)
                continue;

            long area = iw * ih;
            if (bestVisible == null
                || area > bestArea
                || (area == bestArea && monitor.IsPrimary && !bestVisible.Value.IsPrimary))
            {
                bestVisible = monitor;
                bestArea = area;
            }
        }

        if (!hasAnyValidMonitor)
            return saved;

        if (bestVisible is { } hit)
        {
            PixelRect ws = hit.WorkspaceRect;
            int width = ClampDimension(saved.Width, safeMinW, ws.Width);
            int height = ClampDimension(saved.Height, safeMinH, ws.Height);
            int left = saved.Left;
            int top = saved.Top;

            // 若宽高被钳位缩小后导致标题栏可见交集不足，则把左上角拉回该屏工作区边界内
            int reqW = Math.Min(reqTitleWBase, ws.Width);
            int reqH = Math.Min(titleStripH, ws.Height);
            var clampedStrip = new PixelRect(left, top, width, Math.Min(height, titleStripH));
            (long iw, long ih) = IntersectSize(clampedStrip, ws);
            if (iw < reqW || ih < reqH)
            {
                left = ClampPosition(left, ws.Left, ws.Width, width);
                top = ClampPosition(top, ws.Top, ws.Height, height);
            }

            return new WindowPlacementConfig(left, top, width, height, saved.Maximized);
        }

        MonitorWorkRect target = FindNearestMonitor(savedRect, monitors);
        PixelRect targetWs = target.WorkspaceRect;
        int resolvedW = ClampDimension(saved.Width, safeMinW, targetWs.Width);
        int resolvedH = ClampDimension(saved.Height, safeMinH, targetWs.Height);
        int resolvedLeft = targetWs.Left + ((targetWs.Width - resolvedW) / 2);
        int resolvedTop = targetWs.Top + ((targetWs.Height - resolvedH) / 2);
        return new WindowPlacementConfig(resolvedLeft, resolvedTop, resolvedW, resolvedH, saved.Maximized);
    }

    private static double ClampAxis(double defaultVal, double minVal, double workVal, double margin)
    {
        if (workVal <= 0 || double.IsNaN(workVal) || double.IsInfinity(workVal))
            return Math.Max(defaultVal, minVal);

        double safeMargin = double.IsNaN(margin) || margin < 0 ? 0 : margin;
        double target = Math.Min(defaultVal, Math.Max(0, workVal - safeMargin));
        double floor = Math.Min(minVal, workVal);
        return Math.Max(target, floor);
    }

    private static int ClampDimension(int value, int minVal, int workVal)
    {
        int floor = Math.Min(minVal, workVal);
        return Math.Clamp(value, floor, workVal);
    }

    private static int ClampPosition(int pos, int wsStart, int wsSize, int windowSize)
    {
        int maxStart = wsStart + Math.Max(0, wsSize - windowSize);
        return Math.Clamp(pos, wsStart, maxStart);
    }

    private static (long Width, long Height) IntersectSize(PixelRect a, PixelRect b)
    {
        long left = Math.Max((long)a.Left, b.Left);
        long top = Math.Max((long)a.Top, b.Top);
        long right = Math.Min(a.Right, b.Right);
        long bottom = Math.Min(a.Bottom, b.Bottom);
        return (Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static MonitorWorkRect FindNearestMonitor(PixelRect saved, IReadOnlyList<MonitorWorkRect> monitors)
    {
        MonitorWorkRect best = default;
        bool hasBest = false;
        double bestDistSq = double.PositiveInfinity;
        double cx = saved.CenterX;
        double cy = saved.CenterY;

        foreach (MonitorWorkRect monitor in monitors)
        {
            PixelRect ws = monitor.WorkspaceRect;
            if (ws.Width <= 0 || ws.Height <= 0)
                continue;

            double dx = cx - ws.CenterX;
            double dy = cy - ws.CenterY;
            double distSq = (dx * dx) + (dy * dy);

            if (!hasBest
                || distSq < bestDistSq
                || (distSq == bestDistSq && monitor.IsPrimary && !best.IsPrimary))
            {
                best = monitor;
                bestDistSq = distSq;
                hasBest = true;
            }
        }

        return best;
    }
}
