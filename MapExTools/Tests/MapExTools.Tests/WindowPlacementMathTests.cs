using MapExTools.Core.Config;

namespace MapExTools.Tests;

public sealed class WindowPlacementMathTests
{
    private static MonitorWorkRect Primary1080BottomTaskbar() =>
        new(
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(0, 0, 1920, 1040),
            IsPrimary: true);

    [Fact]
    public void ClampInitialSizeDip_1080pAt100Percent_UsesDefault1200x820()
    {
        DipSize size = WindowPlacementMath.ClampInitialSizeDip(1200, 820, 920, 560, 1920, 1040);
        Assert.Equal(1200, size.Width);
        Assert.Equal(820, size.Height);
    }

    [Fact]
    public void ClampInitialSizeDip_1080pAt150Percent_ClampsHeightWithMargin()
    {
        // 1920×1040 在 150% DPI 下约 1280×693.33 DIP
        DipSize size = WindowPlacementMath.ClampInitialSizeDip(1200, 820, 920, 560, 1280, 693.33);
        Assert.Equal(1200, size.Width);
        Assert.Equal(669.33, size.Height, precision: 2);
    }

    [Fact]
    public void ClampInitialSizeDip_1366x768_ClampsHeightTo704()
    {
        DipSize size = WindowPlacementMath.ClampInitialSizeDip(1200, 820, 920, 560, 1366, 728);
        Assert.Equal(1200, size.Width);
        Assert.Equal(704, size.Height);
    }

    [Fact]
    public void ClampInitialSizeDip_WorkJustAboveMin_HonorsMinWithoutOverflowingWork()
    {
        DipSize size = WindowPlacementMath.ClampInitialSizeDip(1200, 820, 920, 560, 930, 570);
        Assert.Equal(920, size.Width);
        Assert.Equal(560, size.Height);
    }

    [Fact]
    public void ClampInitialSizeDip_TinyWorkBelowMin_DoesNotExceedWorkArea()
    {
        DipSize size = WindowPlacementMath.ClampInitialSizeDip(1200, 820, 920, 560, 800, 500);
        Assert.Equal(800, size.Width);
        Assert.Equal(500, size.Height);
    }

    [Theory]
    [InlineData(0, 820)]
    [InlineData(1200, 0)]
    [InlineData(-100, 820)]
    [InlineData(1200, -50)]
    [InlineData(199, 820)]
    [InlineData(1200, 199)]
    [InlineData(70000, 820)]
    [InlineData(1200, 70000)]
    public void Normalize_InvalidDimensions_ReturnsNull(int width, int height)
    {
        var saved = new WindowPlacementConfig(100, 100, width, height, false);
        Assert.Null(WindowPlacementMath.Normalize(saved));
    }

    [Fact]
    public void Normalize_IntOverflowRightOrBottom_ReturnsNull()
    {
        Assert.Null(WindowPlacementMath.Normalize(new WindowPlacementConfig(int.MaxValue - 100, 0, 1200, 820, false)));
        Assert.Null(WindowPlacementMath.Normalize(new WindowPlacementConfig(0, int.MaxValue - 100, 1200, 820, false)));
    }

    [Fact]
    public void Normalize_OffscreenCoordinatesWithValidSize_PreservedForResolve()
    {
        var saved = new WindowPlacementConfig(-99999, -99999, 1200, 820, false);
        Assert.Equal(saved, WindowPlacementMath.Normalize(saved));
    }

    [Fact]
    public void ResolvePlacement_NormalSingleMonitor_PreservesPositionAndMaximizedFlag()
    {
        var saved = new WindowPlacementConfig(180, 90, 1280, 860, true);
        WindowPlacementConfig resolved = WindowPlacementMath.ResolvePlacement(
            saved, [Primary1080BottomTaskbar()], 920, 560);

        Assert.Equal(saved, resolved);
    }

    [Fact]
    public void ResolvePlacement_DualMonitorSecondary_PreservesPosition()
    {
        MonitorWorkRect[] monitors =
        [
            Primary1080BottomTaskbar(),
            new(new PixelRect(1920, 0, 2560, 1440), new PixelRect(1920, 0, 2560, 1400), IsPrimary: false),
        ];
        var saved = new WindowPlacementConfig(2100, 120, 1400, 900, false);
        WindowPlacementConfig resolved = WindowPlacementMath.ResolvePlacement(saved, monitors, 920, 560);

        Assert.Equal(saved, resolved);
    }

    [Fact]
    public void ResolvePlacement_SecondaryDisconnected_CentersOnNearestOnlineMonitor()
    {
        MonitorWorkRect[] monitors = [Primary1080BottomTaskbar()];
        var saved = new WindowPlacementConfig(2200, 120, 1200, 820, false);
        WindowPlacementConfig resolved = WindowPlacementMath.ResolvePlacement(saved, monitors, 920, 560);

        Assert.Equal(new WindowPlacementConfig(360, 110, 1200, 820, false), resolved);
    }

    [Fact]
    public void ResolvePlacement_OffscreenBetweenTwoMonitors_PicksNearestCenter()
    {
        MonitorWorkRect[] monitors =
        [
            Primary1080BottomTaskbar(),
            new(new PixelRect(1920, 0, 1920, 1080), new PixelRect(1920, 0, 1920, 1040), IsPrimary: false),
        ];
        // 原在第三块更右侧的副屏（已拔掉），应拉回右侧在线副屏居中
        var saved = new WindowPlacementConfig(4200, 100, 1200, 820, false);
        WindowPlacementConfig resolved = WindowPlacementMath.ResolvePlacement(saved, monitors, 920, 560);

        Assert.Equal(new WindowPlacementConfig(1920 + 360, 110, 1200, 820, false), resolved);
    }

    [Fact]
    public void ResolvePlacement_TitleBarThreshold_120x32Boundary()
    {
        MonitorWorkRect[] monitors = [Primary1080BottomTaskbar()];

        // 恰好露出 120×32：保留
        var exact = new WindowPlacementConfig(1800, 0, 1200, 820, false);
        Assert.Equal(exact, WindowPlacementMath.ResolvePlacement(exact, monitors, 920, 560));

        // 仅露出 119×32：拉回居中
        var tooNarrow = new WindowPlacementConfig(1801, 0, 1200, 820, false);
        Assert.Equal(new WindowPlacementConfig(360, 110, 1200, 820, false),
            WindowPlacementMath.ResolvePlacement(tooNarrow, monitors, 920, 560));

        // 标题栏顶部超出 1px（仅露 31px 高）：拉回居中
        var tooHigh = new WindowPlacementConfig(200, -1, 1200, 820, false);
        Assert.Equal(new WindowPlacementConfig(360, 110, 1200, 820, false),
            WindowPlacementMath.ResolvePlacement(tooHigh, monitors, 920, 560));
    }

    [Fact]
    public void ResolvePlacement_LeftDockedTaskbar_DoesNotDriftWorkspaceOrigin()
    {
        // 左侧任务栏宽 60px：屏幕 (0,0,1920,1080)，工作区 (60,0,1860,1080)，workspace 矩形应为 (0,0,1860,1080)
        var monitor = new MonitorWorkRect(
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(60, 0, 1860, 1080),
            IsPrimary: true);

        Assert.Equal(60, monitor.WorkOriginOffsetX);
        Assert.Equal(0, monitor.WorkOriginOffsetY);
        Assert.Equal(new PixelRect(0, 0, 1860, 1080), monitor.WorkspaceRect);

        // 紧贴任务栏右侧的窗口在 GetWindowPlacement 中 rcNormalPosition.Left = 0
        var snappedLeft = new WindowPlacementConfig(0, 0, 1200, 820, false);
        Assert.Equal(snappedLeft, WindowPlacementMath.ResolvePlacement(snappedLeft, [monitor], 920, 560));

        // 离屏拉回时在 workspace (0,0,1860,1080) 中居中 -> (330, 130)
        var offscreen = new WindowPlacementConfig(-99999, -99999, 1200, 820, false);
        Assert.Equal(new WindowPlacementConfig(330, 130, 1200, 820, false),
            WindowPlacementMath.ResolvePlacement(offscreen, [monitor], 920, 560));
    }

    [Fact]
    public void ResolvePlacement_TopDockedTaskbar_DoesNotDriftWorkspaceOrigin()
    {
        // 顶部任务栏高 40px：rcNormalPosition.Top = 0 对应屏幕 Top = 40
        var monitor = new MonitorWorkRect(
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(0, 40, 1920, 1040),
            IsPrimary: true);

        Assert.Equal(0, monitor.WorkOriginOffsetX);
        Assert.Equal(40, monitor.WorkOriginOffsetY);
        var snappedTop = new WindowPlacementConfig(100, 0, 1200, 820, false);
        Assert.Equal(snappedTop, WindowPlacementMath.ResolvePlacement(snappedTop, [monitor], 920, 560));
    }

    [Fact]
    public void ResolvePlacement_OversizedWindow_ClampedToMonitorWorkspace()
    {
        var saved = new WindowPlacementConfig(50, 20, 2400, 1500, false);
        WindowPlacementConfig resolved = WindowPlacementMath.ResolvePlacement(
            saved, [Primary1080BottomTaskbar()], 920, 560);

        Assert.Equal(new WindowPlacementConfig(50, 20, 1920, 1040, false), resolved);
    }

    [Fact]
    public void ResolvePlacement_OversizedWindowShiftedLeft_ReclampsLeftAfterShrink()
    {
        // 缩小前交集 650×32 可见；缩小到 1920 后右边界为 -1850+1920=70 (<120)，应拉回 Left=0
        var saved = new WindowPlacementConfig(-1850, 20, 2500, 820, false);
        WindowPlacementConfig resolved = WindowPlacementMath.ResolvePlacement(
            saved, [Primary1080BottomTaskbar()], 920, 560);

        Assert.Equal(new WindowPlacementConfig(0, 20, 1920, 820, false), resolved);
    }

    [Fact]
    public void ResolvePlacement_UndersizedWindow_RaisedToMinWidthAndHeight()
    {
        var saved = new WindowPlacementConfig(100, 80, 400, 300, false);
        WindowPlacementConfig resolved = WindowPlacementMath.ResolvePlacement(
            saved, [Primary1080BottomTaskbar()], 920, 560);

        Assert.Equal(new WindowPlacementConfig(100, 80, 920, 560, false), resolved);
    }

    [Fact]
    public void ResolvePlacement_EmptyMonitorList_ReturnsSavedUnchanged()
    {
        var saved = new WindowPlacementConfig(100, 80, 1200, 820, false);
        Assert.Equal(saved, WindowPlacementMath.ResolvePlacement(saved, [], 920, 560));
    }
}
