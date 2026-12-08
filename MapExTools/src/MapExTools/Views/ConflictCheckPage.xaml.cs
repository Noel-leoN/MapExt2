using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Integrity;
using MapExTools.Core.Packages;
using MapExTools.Core.Paths;
using MapExTools.Services;
using MapExtPDX.MapExt.Core;

namespace MapExTools.Views;

/// <summary>模组列表单行绑定视图模型（支持原地属性通知，供虚拟化 <see cref="ListBox"/> 零开销回收复用且不跳动滚动条）。</summary>
public sealed class ModListRowViewModel : INotifyPropertyChanged
{
    private bool _isChecked;
    private bool _isPending;
    private bool _canToggle;
    private string? _checkBoxToolTip;

    public event PropertyChangedEventHandler? PropertyChanged;

    public required string PackageKey { get; init; }

    public PlaysetModRef? ToggleRef { get; init; }

    /// <summary>磁盘上该模组的有效启用状态（重复条目按“任一条启用即视为启用”）。</summary>
    public bool DiskIsEnabled { get; init; }

    /// <summary>同一模组在播放集中存在既有启用又有禁用的混合重复条目。</summary>
    public bool HasMixedDiskDuplicates { get; init; }

    public Action<ModListRowViewModel, bool>? OnUserToggled { get; init; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
                return;
            _isChecked = value;
            OnPropertyChanged(nameof(IsChecked));
            OnPropertyChanged(nameof(RowOpacity));
            OnUserToggled?.Invoke(this, value);
        }
    }

    public bool IsPending
    {
        get => _isPending;
        set
        {
            if (_isPending == value)
                return;
            _isPending = value;
            OnPropertyChanged(nameof(IsPending));
            OnPropertyChanged(nameof(PendingVisibility));
        }
    }

    public Visibility PendingVisibility => _isPending ? Visibility.Visible : Visibility.Collapsed;

    public bool CanToggle
    {
        get => _canToggle;
        set
        {
            if (_canToggle == value)
                return;
            _canToggle = value;
            OnPropertyChanged(nameof(CanToggle));
        }
    }

    public string? CheckBoxToolTip
    {
        get => _checkBoxToolTip;
        set
        {
            if (string.Equals(_checkBoxToolTip, value, StringComparison.Ordinal))
                return;
            _checkBoxToolTip = value;
            OnPropertyChanged(nameof(CheckBoxToolTip));
        }
    }

    public required string PendingTagText { get; init; }

    public required string OrderText { get; init; }

    public required Brush DotBrush { get; init; }

    public double RowOpacity => _isChecked ? 1.0 : 0.65;

    public required string Title { get; init; }

    public required string VersionText { get; init; }

    public required Visibility VersionVisibility { get; init; }

    public required string MetadataText { get; init; }

    public required Visibility MetadataVisibility { get; init; }

    public required string ConflictBadgeText { get; init; }

    public required Brush ConflictBadgeBrush { get; init; }

    public required Visibility ConflictBadgeVisibility { get; init; }

    public required string StateBadgeText { get; init; }

    /// <summary>供 <c>App.xaml</c> 的 <c>ToneText</c> 样式按状态动态着色。</summary>
    public required PackageTone Tone { get; init; }

    public required string SourceText { get; init; }

    public string? ToolTipText { get; init; }

    public void SetToggleState(bool isChecked, bool isPending)
    {
        if (_isChecked != isChecked)
        {
            _isChecked = isChecked;
            OnPropertyChanged(nameof(IsChecked));
            OnPropertyChanged(nameof(RowOpacity));
        }

        IsPending = isPending;
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>
/// 模组列表与冲突预检页：支持只读预览本地任意 Playset（含未激活播放集）、在游戏关闭时安全切换当前激活播放集，
/// 提供「冲突预检」分级卡片（支持一键关闭可规避纯经济分组）与「模组列表」虚拟化清单双视图，以及官方 Paradox Mods 网页入口。
/// </summary>
public partial class ConflictCheckPage : UserControl
{
    private static readonly SolidColorBrush s_hardBadgeBrush = CreateFrozenBrush(0xDC, 0x26, 0x26);
    private static readonly SolidColorBrush s_warnBadgeBrush = CreateFrozenBrush(0xB4, 0x53, 0x09);
    private static readonly SolidColorBrush s_mitigatedBadgeBrush = CreateFrozenBrush(0x25, 0x63, 0xEB);
    private static readonly SolidColorBrush s_infoBadgeBrush = CreateFrozenBrush(0x6B, 0x72, 0x80);
    private static readonly SolidColorBrush s_goodDotBrush = CreateFrozenBrush(0x16, 0xA3, 0x4A);
    private static readonly SolidColorBrush s_mutedDotBrush = CreateFrozenBrush(0x9C, 0xA3, 0xAF);

    private bool _populatingPlaysetBox;
    private bool _populatingModFilterBox;
    private bool _confirmingPlaysetDiscard;
    private ModListFilterKind _modFilter = ModListFilterKind.All;
    private Func<string, ToneLine>? _activationNotice;
    private string? _activatedPlaysetId;
    private string? _pendingRescanActiveId;
    private IReadOnlyList<PlaysetSummary>? _lastKnownPlaysets;
    private readonly Dictionary<string, Dictionary<PlaysetModRef, bool>> _pendingByPlayset = new(StringComparer.Ordinal);
    private List<ModListRowViewModel> _currentModRows = [];

    public ConflictCheckPage()
    {
        InitializeComponent();
        ShowNotesCheckBox.IsChecked = true;
        IntegrityShowNotesCheckBox.IsChecked = true;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        RefreshView();
    }

    private enum ModListFilterKind
    {
        All,
        Enabled,
        Disabled,
        CodeMods,
        NonCode,
        LocalMods,
        Attention,
    }

    private sealed record PlaysetChoice(string? PlaysetId, string Display);

    private sealed record ModFilterChoice(ModListFilterKind Kind, string Display);

    private static ConflictScanService ScanService => App.Services.Conflicts;

    private static IntegrityScanService IntegrityService => App.Services.Integrity;

    private static CocSession Coc => App.Services.Coc;

    private static string CurrentLanguage => Loc.Instance.Language;

    private bool IsModListView => ModsViewToggle.IsChecked == true;

    private bool IsIntegrityView => IntegrityViewToggle.IsChecked == true;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loc.Instance.LanguageChanged += OnStateChanged;
        ScanService.Changed += OnStateChanged;
        IntegrityService.Changed += OnStateChanged;
        Coc.Changed += OnStateChanged;

        if (ScanService.Report == null && !ScanService.IsScanning && ScanService.LastScanError == null)
        {
            ScanService.TriggerScan();
        }

        RefreshView();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loc.Instance.LanguageChanged -= OnStateChanged;
        ScanService.Changed -= OnStateChanged;
        IntegrityService.Changed -= OnStateChanged;
        Coc.Changed -= OnStateChanged;
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        ClearCopyNote();
        RefreshView();
    }

    private void OnRescanClick(object sender, RoutedEventArgs e)
    {
        ClearCopyNote();
        ClearActivationNotice();
        App.Services.RefreshGameLocation();
        ScanService.TriggerScan(clearInspectionCache: true);
        IntegrityService.MarkEnvironmentChanged();
    }

    private void OnPlaysetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_populatingPlaysetBox || _confirmingPlaysetDiscard || PlaysetBox.SelectedItem is not PlaysetChoice choice)
            return;

        PlaysetScanResult? currentPlayset = ScanService.PreviewReport?.Workspace.Playset;
        string? currentId = currentPlayset?.EffectivePlaysetId;
        bool isSameTarget = choice.PlaysetId == null
            ? currentPlayset?.IsTargetActivePlayset == true
            : string.Equals(choice.PlaysetId, currentId, StringComparison.Ordinal);
        if (!isSameTarget && currentId != null && GetPendingCount(currentId) > 0)
        {
            // 延后到下拉弹层关闭后再弹模态确认框，避免弹层遮挡与 UIA SelectionItemPattern.Select() 同步阻塞
            string pendingPlaysetId = currentId;
            string pendingPlaysetName = currentPlayset?.EffectivePlaysetName ?? currentId;
            string? nextChoiceId = choice.PlaysetId;
            _confirmingPlaysetDiscard = true;
            _ = Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (!IsLoaded)
                        return;

                    if (!ConfirmDiscardPendingTogglesFor(pendingPlaysetId, pendingPlaysetName))
                    {
                        PopulatePlaysetBox(
                            ScanService.PreviewReport?.Workspace.Playset,
                            CurrentLanguage,
                            enabled: !ScanService.IsScanning && !ScanService.IsWritingPlayset);
                        return;
                    }

                    ClearCopyNote();
                    ClearActivationNotice();
                    ScanService.SelectPlayset(nextChoiceId);
                }
                finally
                {
                    _confirmingPlaysetDiscard = false;
                }
            });
            return;
        }

        ClearCopyNote();
        ClearActivationNotice();
        ScanService.SelectPlayset(choice.PlaysetId);
    }

    private async void OnActivatePlaysetClick(object sender, RoutedEventArgs e)
    {
        ConflictReport? report = ScanService.PreviewReport;
        if (report == null || ScanService.IsPreviewScanning || ScanService.IsWritingPlayset || Coc.GameRunning)
            return;

        PlaysetScanResult playset = report.Workspace.Playset;
        string? targetId = playset.EffectivePlaysetId;
        if (playset.IsTargetActivePlayset || string.IsNullOrWhiteSpace(targetId))
            return;

        string targetName = playset.EffectivePlaysetName ?? targetId;
        if (!ConfirmDiscardPendingTogglesFor(targetId, targetName))
            return;

        bool hasPendingMods = playset.Packages.Any(p => p.IsPendingCloudDownload);

        // 常规切换一键执行；仅目标未启用 MapEx 或 MapEx 待下载时弹二次确认框
        string? confirmKey = !playset.IsMapExtEnabledInTarget
            ? "Conflicts.Activate.ConfirmNoMapEx"
            : playset.IsMapExtPendingDownloadInTarget
                ? "Conflicts.Activate.ConfirmPendingMapEx"
                : null;
        if (confirmKey != null)
        {
            MessageBoxResult answer = ShowOwnerMessage(
                Loc.Instance.Format(confirmKey, targetName),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;
        }

        ClearCopyNote();
        ClearActivationNotice();
        _pendingRescanActiveId = targetId;

        PlaysetActivationResult result = await ScanService.ActivatePlaysetAsync(targetId);
        if (!result.IsSuccess)
            _pendingRescanActiveId = null;
        else
            _pendingRescanActiveId = ScanService.IsActiveStale ? (result.TargetPlaysetId ?? targetId) : null;

        if (!IsLoaded)
            return;

        if (result.IsSuccess)
        {
            IntegrityService.MarkEnvironmentChanged();
            PackageTone tone = result.Status == PlaysetActivationStatus.Activated && hasPendingMods
                ? PackageTone.Warning
                : PackageTone.Good;
            _activatedPlaysetId = result.TargetPlaysetId ?? targetId;
            _activationNotice = lang => new ToneLine(ConflictText.FormatActivationResult(result, hasPendingMods, lang), tone);
            RefreshView();
        }
        else
        {
            RefreshView();
            ShowOwnerMessage(
                ConflictText.FormatActivationResult(result, hasPendingMods: false, CurrentLanguage),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnOpenPdxWebClick(object sender, RoutedEventArgs e)
    {
        try
        {
            using Process? proc = Process.Start(new ProcessStartInfo(UserDataPaths.ParadoxModsSubscriptionsUrl)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            ShowOwnerMessage(
                Loc.Instance.Format("Conflicts.OpenPdxWebFailed", ex.Message),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private MessageBoxResult ShowOwnerMessage(string message, MessageBoxButton buttons, MessageBoxImage image) =>
        Window.GetWindow(this) is { } owner
            ? MessageBox.Show(owner, message, Loc.Instance["App.Title"], buttons, image)
            : MessageBox.Show(message, Loc.Instance["App.Title"], buttons, image);

    private void OnSubViewChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        ClearCopyNote();
        ApplySubViewVisibility();
        RefreshView();
    }

    private void OnShowNotesChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            RefreshView();
    }

    private void OnIntegrityShowNotesChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            RefreshIntegrityView(CurrentLanguage);
    }

    private void OnScanIntegrityClick(object sender, RoutedEventArgs e)
    {
        ClearCopyNote();
        if (IntegrityService.IsScanning)
        {
            IntegrityService.CancelScan();
            return;
        }

        ConflictReport? currentConflictReport = ScanService.PreviewReport;
        bool isSameFreshPlayset = IntegrityService.Report != null &&
            !IntegrityService.IsStaleFor(
                currentConflictReport?.Workspace.Playset,
                ScanService.SelectedPlaysetId,
                currentConflictReport?.Workspace.ScannedAtUtc);
        IntegrityService.StartScan(ScanService.SelectedPlaysetId, clearCache: isSameFreshPlayset);
    }

    private void OnCopyIntegrityReportClick(object sender, RoutedEventArgs e)
    {
        ModIntegrityReport? report = IntegrityService.Report;
        if (report == null)
            return;

        try
        {
            bool includeNotes = IntegrityShowNotesCheckBox.IsChecked == true;
            string markdown = IntegrityText.FormatIntegrityMarkdown(report, includeNotes, CurrentLanguage);
            Clipboard.SetText(markdown);
            CopyIntegrityNote.Text = Loc.Instance["Integrity.Action.Copied"];
            CopyIntegrityNote.Visibility = Visibility.Visible;
            IntegritySummaryCard.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                Loc.Instance.Format("Logs.CopyFailed", ex.Message),
                Loc.Instance["App.Title"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnModFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_populatingModFilterBox || ModFilterBox.SelectedItem is not ModFilterChoice choice)
            return;

        _modFilter = choice.Kind;
        ClearCopyNote();
        if (ScanService.PreviewReport is { } report)
            PopulateModListRows(report, CurrentLanguage);
    }

    private void OnModKeywordChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded)
            return;

        ClearCopyNote();
        if (ScanService.PreviewReport is { } report)
            PopulateModListRows(report, CurrentLanguage);
    }

    private void OnCopyModListClick(object sender, RoutedEventArgs e)
    {
        ConflictReport? report = ScanService.PreviewReport;
        if (report == null)
            return;

        try
        {
            string markdown = ConflictText.FormatModListMarkdown(
                report.Workspace.Playset,
                report,
                report.Workspace.EnabledCodeModCount,
                CurrentLanguage);
            Clipboard.SetText(markdown);
            CopyModListNote.Text = Loc.Instance["Conflicts.Mods.Copied"];
            CopyModListNote.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                Loc.Instance.Format("Logs.CopyFailed", ex.Message),
                Loc.Instance["App.Title"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ClearCopyNote()
    {
        CopyModListNote.Text = string.Empty;
        CopyModListNote.Visibility = Visibility.Collapsed;
        CopyIntegrityNote.Text = string.Empty;
        CopyIntegrityNote.Visibility = Visibility.Collapsed;
    }

    private void ApplySubViewVisibility()
    {
        bool modList = IsModListView;
        bool integrity = IsIntegrityView;
        bool conflicts = !modList && !integrity;

        // 切至「异常模组检查」子视图时折叠整个摘要卡片，避免上方绿字无冲突与下方橙字谨慎使用混看；
        // 切至「模组列表」子视图时仅折叠冲突评估专属行，保留播放集级提示与编辑说明
        ConflictSummaryCard.Visibility = integrity ? Visibility.Collapsed : Visibility.Visible;
        ConflictEvalSummaryPanel.Visibility = conflicts ? Visibility.Visible : Visibility.Collapsed;
        UpdateEditHintMargin();

        ConflictToolsPanel.Visibility = conflicts ? Visibility.Visible : Visibility.Collapsed;
        ConflictsContentHost.Visibility = conflicts ? Visibility.Visible : Visibility.Collapsed;
        ModListToolsPanel.Visibility = modList ? Visibility.Visible : Visibility.Collapsed;
        ModListContentHost.Visibility = modList ? Visibility.Visible : Visibility.Collapsed;
        IntegrityToolsPanel.Visibility = integrity ? Visibility.Visible : Visibility.Collapsed;
        IntegrityContentHost.Visibility = integrity ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateEditHintMargin()
    {
        bool hasVisibleAbove = ConflictEvalSummaryPanel.Visibility == Visibility.Visible
                               || ActivationNoticeText.Visibility == Visibility.Visible
                               || PreviewNoticeText.Visibility == Visibility.Visible
                               || OffdiskNoticeText.Visibility == Visibility.Visible
                               || PlaysetErrorText.Visibility == Visibility.Visible
                               || RescanErrorText.Visibility == Visibility.Visible;
        EditHintText.Margin = new Thickness(0, hasVisibleAbove ? 5 : 0, 0, 0);
    }

    private void RefreshView()
    {
        string lang = CurrentLanguage;
        ApplySubViewVisibility();

        bool scanning = ScanService.IsPreviewScanning;
        bool activating = ScanService.IsActivating;
        bool writing = ScanService.IsWritingPlayset;
        ConflictReport? activeReport = ScanService.Report;
        ConflictReport? report = ScanService.PreviewReport;
        string? previewError = ScanService.LastPreviewError ?? (ScanService.SelectedPlaysetId == null ? ScanService.LastScanError : null);

        if (!activating && (report != null || !ScanService.IsScanning))
            _pendingRescanActiveId = null;

        if (report != null &&
            _activatedPlaysetId != null &&
            !string.Equals(report.Workspace.Playset.EffectivePlaysetId, _activatedPlaysetId, StringComparison.Ordinal))
        {
            ClearActivationNotice();
        }

        RescanButton.IsEnabled = !ScanService.IsScanning && !scanning && !writing;
        PopulatePlaysetBox(report?.Workspace.Playset ?? activeReport?.Workspace.Playset, lang, enabled: !ScanService.IsScanning && !writing);
        UpdateActivateButtonState(report, scanning);
        UpdateActivationNotice(lang);

        if (scanning && report == null)
        {
            BannerStatusText.DataContext = new ToneLine(Loc.Instance["Conflicts.Scanning"], PackageTone.Accent);
            ClearModeAndNoticeLines();
            HeaderMetaText.Text = string.Empty;
            RescanErrorText.Visibility = Visibility.Collapsed;
            CardsHost.Children.Clear();
            EmptyStateText.Visibility = Visibility.Collapsed;
            _currentModRows = [];
            ModListBox.ItemsSource = null;
            ModListBox.Visibility = Visibility.Collapsed;
            ModListEmptyText.Text = Loc.Instance["Conflicts.Scanning"];
            ModListEmptyText.Visibility = Visibility.Visible;
            PendingToggleBar.Visibility = Visibility.Collapsed;
            CopyModListButton.IsEnabled = false;
            UpdateSubViewHeaders(0, 0, lang);
            UpdateEditHintMargin();
            RefreshIntegrityView(lang);
            return;
        }

        if (report == null)
        {
            string modListStatusText;
            if (!string.IsNullOrEmpty(previewError))
            {
                modListStatusText = Loc.Instance.Format("Conflicts.ScanFailed", previewError);
                BannerStatusText.DataContext = new ToneLine(modListStatusText, PackageTone.Error);
            }
            else
            {
                modListStatusText = Loc.Instance["Conflicts.Scanning"];
                BannerStatusText.DataContext = new ToneLine(modListStatusText, PackageTone.Muted);
            }

            ClearModeAndNoticeLines();
            HeaderMetaText.Text = string.Empty;
            RescanErrorText.Visibility = Visibility.Collapsed;
            _currentModRows = [];
            ModListBox.ItemsSource = null;
            ModListBox.Visibility = Visibility.Collapsed;
            ModListEmptyText.Text = modListStatusText;
            ModListEmptyText.Visibility = Visibility.Visible;
            PendingToggleBar.Visibility = Visibility.Collapsed;
            CopyModListButton.IsEnabled = false;
            UpdateSubViewHeaders(0, 0, lang);
            UpdateEditHintMargin();
            RefreshIntegrityView(lang);
            return;
        }

        PlaysetScanResult playset = report.Workspace.Playset;
        ReconcilePendingToggles(playset);
        IReadOnlyList<PlaysetModListItem> allMods = playset.EffectiveAllModItems;
        CopyModListButton.IsEnabled = allMods.Count > 0;

        bool showNotes = ShowNotesCheckBox.IsChecked == true;
        List<ModConflictItem> visibleConflictItems = report.Items
            .Where(i => showNotes || i.Severity >= ConflictSeverity.Warning)
            .ToList();
        UpdateSubViewHeaders(report.HardConflictCount + report.WarningCount, allMods.Count, lang);

        // 摘要句以评估模式开头；下面按需给出适用范围、另一类模式结果、非激活预览说明、Off-disk 与未启用 MapExt 说明
        DetailLine banner = ConflictText.StatusBanner(report, lang);
        string bannerText = scanning
            ? $"{banner.Value} ({Loc.Instance["Conflicts.Scanning"]})"
            : banner.Value;
        BannerStatusText.DataContext = new ToneLine(bannerText, banner.Tone);
        ModeScopeText.Text = ConflictText.ModeScopeNote(report.Settings, lang);
        ModeScopeText.Visibility = Visibility.Visible;

        string? crossMode = ConflictText.CrossModeSummary(report, lang);
        CrossModeText.Text = crossMode ?? string.Empty;
        CrossModeText.Visibility = crossMode != null ? Visibility.Visible : Visibility.Collapsed;
        HeaderMetaText.Text = ConflictText.HeaderSummary(report, lang);

        SetOptionalToneLine(PreviewNoticeText, ConflictText.PreviewInactiveNote(playset, lang), PackageTone.Accent);
        SetOptionalToneLine(OffdiskNoticeText, ConflictText.OffdiskNote(playset, lang), PackageTone.Warning);
        SetOptionalToneLine(MapExtMissingText, ConflictText.MapExtMissingNote(playset, lang), PackageTone.Muted);

        if (Coc.HasUnsavedChanges)
        {
            ConflictReport? savedReport = Coc.State != null
                ? ScanService.EvaluatePreviewWith(ConflictEvalSettings.FromDictionary(Coc.State.GetAllValues()))
                : null;
            DetailLine note = ConflictText.UnsavedBasisNote(report, savedReport, lang);
            UnsavedBasisText.DataContext = new ToneLine(note.Value, note.Tone);
            UnsavedBasisText.Visibility = Visibility.Visible;
        }
        else
        {
            UnsavedBasisText.Visibility = Visibility.Collapsed;
        }

        if (!string.IsNullOrEmpty(playset.PlaysetConfigError))
        {
            PlaysetErrorText.DataContext = new ToneLine(
                Loc.Instance.Format("Conflicts.PlaysetReadError", playset.PlaysetConfigError),
                PackageTone.Warning);
            PlaysetErrorText.Visibility = Visibility.Visible;
        }
        else
        {
            PlaysetErrorText.Visibility = Visibility.Collapsed;
        }

        if (!string.IsNullOrEmpty(previewError))
        {
            RescanErrorText.DataContext = new ToneLine(
                Loc.Instance.Format("Conflicts.RescanFailed", previewError),
                PackageTone.Warning);
            RescanErrorText.Visibility = Visibility.Visible;
        }
        else
        {
            RescanErrorText.Visibility = Visibility.Collapsed;
        }

        // 轻量单向引导：仅常规冲突预检本身发现无法完整读取的程序集时显示一行温和提示，零额外扫描开销
        SetOptionalToneLine(
            IntegrityUnreadableHintText,
            playset.UnreadableAssemblies.Count > 0 ? Loc.Instance["Conflicts.IntegrityHint.Unreadable"] : null,
            PackageTone.Warning);
        UpdateEditHintMargin();

        PopulateConflictCards(report, visibleConflictItems, lang);
        PopulateModFilterBox(allMods, lang);
        PopulateModListRows(report, lang);
        UpdatePendingToggleBar(playset, lang);
        RefreshIntegrityView(lang);
    }

    private void UpdateSubViewHeaders(int alertCount, int totalModCount, string lang)
    {
        ConflictsViewToggle.Content = string.Format(
            CultureInfo.InvariantCulture,
            Loc.Instance["Conflicts.View.Conflicts"],
            alertCount);
        ModsViewToggle.Content = string.Format(
            CultureInfo.InvariantCulture,
            Loc.Instance["Conflicts.View.ModList"],
            totalModCount);

        // 未手动扫描时不显示数字；手动扫完后仅在异常模组检查子视图按钮自身显示 Caution 计数
        IntegrityViewToggle.Content = IntegrityService.Report is { } integrityReport
            ? string.Format(
                CultureInfo.InvariantCulture,
                Loc.Instance["Conflicts.View.IntegrityCount"],
                integrityReport.CautionCount)
            : Loc.Instance["Conflicts.View.Integrity"];
    }

    private void UpdateActivateButtonState(ConflictReport? report, bool scanning)
    {
        bool activating = ScanService.IsActivating;
        PlaysetScanResult? playset = report?.Workspace.Playset;

        if (activating)
        {
            ActivatePlaysetButton.Content = Loc.Instance["Conflicts.Activate.Activating"];
            ActivatePlaysetButton.IsEnabled = false;
            ActivatePlaysetButton.ToolTip = Loc.Instance["Conflicts.Activate.Tip"];
            return;
        }

        if ((playset != null &&
             playset.IsTargetActivePlayset &&
             !string.IsNullOrWhiteSpace(playset.EffectivePlaysetId) &&
             playset.TargetPlaysetFound) ||
            (playset == null && ScanService.IsActiveStale && _pendingRescanActiveId != null))
        {
            ActivatePlaysetButton.Content = Loc.Instance["Conflicts.Activate.Active"];
            ActivatePlaysetButton.IsEnabled = false;
            ActivatePlaysetButton.ToolTip = Loc.Instance["Conflicts.Activate.Tip"];
            return;
        }

        bool canActivate = playset != null &&
                           !playset.IsTargetActivePlayset &&
                           !string.IsNullOrWhiteSpace(playset.EffectivePlaysetId) &&
                           playset.TargetPlaysetFound &&
                           !Coc.GameRunning &&
                           !scanning &&
                           !ScanService.IsScanning &&
                           !ScanService.IsWritingPlayset;

        ActivatePlaysetButton.Content = Loc.Instance["Conflicts.Activate.Button"];
        ActivatePlaysetButton.IsEnabled = canActivate;
        ActivatePlaysetButton.ToolTip = Coc.GameRunning
            ? Loc.Instance["Conflicts.Activate.Err.GameRunning"]
            : Loc.Instance["Conflicts.Activate.Tip"];
    }

    private void ClearActivationNotice()
    {
        _activationNotice = null;
        _activatedPlaysetId = null;
    }

    private void UpdateActivationNotice(string lang)
    {
        if (_activationNotice == null)
        {
            ActivationNoticeText.DataContext = null;
            ActivationNoticeText.Visibility = Visibility.Collapsed;
        }
        else
        {
            ActivationNoticeText.DataContext = _activationNotice(lang);
            ActivationNoticeText.Visibility = Visibility.Visible;
        }

        UpdateEditHintMargin();
    }

    private void PopulatePlaysetBox(PlaysetScanResult? playset, string lang, bool enabled)
    {
        _populatingPlaysetBox = true;
        try
        {
            IReadOnlyList<PlaysetSummary> available;
            if (playset != null)
            {
                available = playset.EffectiveAvailablePlaysets;
                _lastKnownPlaysets = available;
            }
            else if (ScanService.IsScanning && _lastKnownPlaysets is { Count: > 0 } cached)
            {
                // 激活后重扫完成前 Report / PreviewReport 均被置空：沿用上一次已知播放集列表并按新激活目标即时预览，避免闪现“未设置（仅本地 Mods）”
                available = _pendingRescanActiveId != null
                    ? cached
                        .Select(p =>
                        {
                            bool nowActive = string.Equals(p.Id, _pendingRescanActiveId, StringComparison.Ordinal);
                            return p with { IsActive = nowActive, IsOffdisk = p.IsOffdisk && !nowActive };
                        })
                        .OrderByDescending(p => p.IsActive)
                        .ToList()
                    : cached;
            }
            else
            {
                available = [];
            }

            if (available.Count == 0)
            {
                var fallback = new PlaysetChoice(null, Loc.Instance["Conflicts.NoActivePlayset"]);
                PlaysetBox.ItemsSource = new[] { fallback };
                PlaysetBox.SelectedIndex = 0;
                PlaysetBox.IsEnabled = false;
                return;
            }

            var dupNames = available
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var choices = new List<PlaysetChoice>(available.Count + 1);
            bool hasActiveEntry = available.Any(p => p.IsActive);
            if (!hasActiveEntry)
            {
                // playset_config.json 未设激活项，但存有其他非激活播放集：首项代表当前激活态（仅本地 Mods）
                choices.Add(new PlaysetChoice(null, Loc.Instance["Conflicts.NoActivePlayset"]));
            }

            foreach (PlaysetSummary p in available)
            {
                // 选中当前激活项时内部记为 null（跟随外部激活切换），非激活项记其精确 Id
                string? choiceId = p.IsActive ? null : p.Id;
                string label = ConflictText.FormatPlaysetChoice(p, dupNames.Contains(p.Name), lang);
                choices.Add(new PlaysetChoice(choiceId, label));
            }

            string? selectedId = ScanService.SelectedPlaysetId;
            int idx = selectedId == null
                ? 0
                : choices.FindIndex(c => string.Equals(c.PlaysetId, selectedId, StringComparison.Ordinal));
            if (idx < 0)
                idx = 0;

            PlaysetBox.ItemsSource = choices;
            PlaysetBox.SelectedIndex = idx;
            PlaysetBox.IsEnabled = enabled && choices.Count > 1;
        }
        finally
        {
            _populatingPlaysetBox = false;
        }
    }

    private void PopulateModFilterBox(IReadOnlyList<PlaysetModListItem> allMods, string lang)
    {
        _populatingModFilterBox = true;
        try
        {
            ModFilterChoice[] items =
            [
                new(ModListFilterKind.All, Loc.Instance.Format("Conflicts.Mods.Filter.All", allMods.Count)),
                new(ModListFilterKind.Enabled, Loc.Instance.Format("Conflicts.Mods.Filter.Enabled", allMods.Count(m => m.IsEnabled))),
                new(ModListFilterKind.Disabled, Loc.Instance.Format("Conflicts.Mods.Filter.Disabled", allMods.Count(m => !m.IsEnabled))),
                new(ModListFilterKind.CodeMods, Loc.Instance.Format("Conflicts.Mods.Filter.CodeMods", allMods.Count(m => m.LoadState == ModLoadState.LoadedCodeMod))),
                new(ModListFilterKind.NonCode, Loc.Instance.Format("Conflicts.Mods.Filter.NonCode", allMods.Count(m => m.LoadState == ModLoadState.AssetOrNonCode))),
                new(ModListFilterKind.LocalMods, Loc.Instance.Format("Conflicts.Mods.Filter.LocalMods", allMods.Count(m => m.Source == ModInstallSource.UserMods))),
                new(ModListFilterKind.Attention, Loc.Instance.Format("Conflicts.Mods.Filter.Attention", allMods.Count(IsAttentionModItem))),
            ];

            int idx = Array.FindIndex(items, x => x.Kind == _modFilter);
            ModFilterBox.ItemsSource = items;
            ModFilterBox.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally
        {
            _populatingModFilterBox = false;
        }
    }

    private void PopulateConflictCards(ConflictReport report, List<ModConflictItem> visibleItems, string lang)
    {
        CardsHost.Children.Clear();
        if (visibleItems.Count == 0)
        {
            EmptyStateText.Text = Loc.Instance["Conflicts.EmptyList"];
            EmptyStateText.Visibility = Visibility.Visible;
            CardsScroll.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyStateText.Visibility = Visibility.Collapsed;
        CardsScroll.Visibility = Visibility.Visible;

        PlaysetScanResult playset = report.Workspace.Playset;
        foreach (ModConflictItem item in visibleItems)
        {
            CardsHost.Children.Add(BuildConflictCard(item, playset, report.Settings, lang));
        }
    }

    private void PopulateModListRows(ConflictReport report, string lang)
    {
        PlaysetScanResult playset = report.Workspace.Playset;
        IReadOnlyList<PlaysetModListItem> allMods = playset.EffectiveAllModItems;
        if (allMods.Count == 0)
        {
            _currentModRows = [];
            ModListBox.ItemsSource = null;
            ModListBox.Visibility = Visibility.Collapsed;
            ModListEmptyText.Text = Loc.Instance["Conflicts.Mods.Empty"];
            ModListEmptyText.Visibility = Visibility.Visible;
            return;
        }

        // 统计同一 PackageKey 在磁盘上的启用情况（处理重复条目共用勾选状态）
        var diskFlags = new Dictionary<string, (bool HasTrue, bool HasFalse)>(StringComparer.Ordinal);
        foreach (PlaysetModListItem item in allMods)
        {
            (bool ht, bool hf) = diskFlags.GetValueOrDefault(item.PackageKey);
            diskFlags[item.PackageKey] = (ht || item.IsEnabled, hf || !item.IsEnabled);
        }

        string? playsetId = playset.EffectivePlaysetId;
        Dictionary<PlaysetModRef, bool>? pending = playsetId != null && _pendingByPlayset.TryGetValue(playsetId, out Dictionary<PlaysetModRef, bool>? p)
            ? p
            : null;
        bool busy = ScanService.IsScanning || ScanService.IsPreviewScanning || ScanService.IsWritingPlayset;
        bool targetReady = playset.TargetPlaysetFound && !string.IsNullOrWhiteSpace(playsetId);
        string? globalBlockTip = Coc.GameRunning
            ? Loc.Instance["Conflicts.Toggle.DisabledTip.GameRunning"]
            : busy
                ? Loc.Instance["Conflicts.Toggle.DisabledTip.Busy"]
                : !targetReady
                    ? Loc.Instance["Conflicts.Toggle.DisabledTip.NotFound"]
                    : null;
        string userModsTip = Loc.Instance["Conflicts.Toggle.DisabledTip.UserMods"];
        string pendingTagText = Loc.Instance["Conflicts.Toggle.PendingTag"];

        string keyword = ModKeywordBox.Text.Trim();
        var rows = new List<ModListRowViewModel>(allMods.Count);
        string localOrderLabel = Loc.Instance["Conflicts.Mods.OrderLocal"];

        foreach (PlaysetModListItem m in allMods)
        {
            if (!MatchesCategoryFilter(m, _modFilter))
                continue;
            if (!string.IsNullOrEmpty(keyword) && !MatchesKeyword(m, keyword))
                continue;

            ConflictSeverity sev = m.IsEnabled ? report.GetPackageSeverity(m.PackageKey) : ConflictSeverity.None;
            bool showConflictBadge = sev >= ConflictSeverity.Mitigated;

            Brush dotBrush = sev switch
            {
                ConflictSeverity.Hard => s_hardBadgeBrush,
                ConflictSeverity.Warning => s_warnBadgeBrush,
                _ => m.LoadState is ModLoadState.LoadedCodeMod or ModLoadState.AssetOrNonCode
                    ? s_goodDotBrush
                    : m.LoadState is ModLoadState.MissingDependencies or ModLoadState.UnreadableAssembly
                        ? s_warnBadgeBrush
                        : s_mutedDotBrush,
            };

            string verText = ConflictText.ModItemVersionLabel(m, lang);
            string metaLine = ConflictText.ModItemMetadataLine(m, lang);

            PlaysetModRef modRef = default;
            bool hasToggleRef = m.Source != ModInstallSource.UserMods &&
                                PlaysetModRef.TryParsePackageKey(m.PackageKey, out modRef);
            (bool hasTrue, bool hasFalse) = diskFlags.GetValueOrDefault(m.PackageKey);
            bool diskEffective = hasTrue;
            bool hasMixed = hasTrue && hasFalse;
            bool desired = false;
            bool isPending = hasToggleRef && pending != null && pending.TryGetValue(modRef, out desired);
            bool isChecked = isPending ? desired : (hasToggleRef ? diskEffective : m.IsEnabled);
            bool canToggle = hasToggleRef && globalBlockTip == null;
            string? checkTip = !hasToggleRef ? userModsTip : globalBlockTip;

            var rowVm = new ModListRowViewModel
            {
                PackageKey = m.PackageKey,
                ToggleRef = hasToggleRef ? modRef : null,
                DiskIsEnabled = hasToggleRef ? diskEffective : m.IsEnabled,
                HasMixedDiskDuplicates = hasToggleRef && hasMixed,
                OnUserToggled = hasToggleRef ? HandleModRowToggled : null,
                PendingTagText = pendingTagText,
                OrderText = m.LoadOrder.HasValue
                    ? "#" + m.LoadOrder.Value.ToString(CultureInfo.InvariantCulture)
                    : localOrderLabel,
                DotBrush = dotBrush,
                Title = m.DisplayName,
                VersionText = verText,
                VersionVisibility = string.IsNullOrEmpty(verText) ? Visibility.Collapsed : Visibility.Visible,
                MetadataText = metaLine,
                MetadataVisibility = string.IsNullOrEmpty(metaLine) ? Visibility.Collapsed : Visibility.Visible,
                ConflictBadgeText = showConflictBadge ? ConflictText.SeverityBadge(sev, lang) : string.Empty,
                ConflictBadgeBrush = BadgeBrushFor(sev),
                ConflictBadgeVisibility = showConflictBadge ? Visibility.Visible : Visibility.Collapsed,
                StateBadgeText = ConflictText.LoadStateLabel(m.LoadState, lang),
                Tone = ConflictText.LoadStateTone(m.LoadState),
                SourceText = ConflictText.SourceLabel(m.Source, m.PdxModId, lang),
                ToolTipText = m.DirectoryPath,
            };
            rowVm.SetToggleState(isChecked, isPending);
            rowVm.CanToggle = canToggle;
            rowVm.CheckBoxToolTip = checkTip;
            rows.Add(rowVm);
        }

        if (rows.Count == 0)
        {
            _currentModRows = [];
            ModListBox.ItemsSource = null;
            ModListBox.Visibility = Visibility.Collapsed;
            ModListEmptyText.Text = Loc.Instance["Conflicts.Mods.NoMatch"];
            ModListEmptyText.Visibility = Visibility.Visible;
            return;
        }

        _currentModRows = rows;
        ModListEmptyText.Visibility = Visibility.Collapsed;
        ModListBox.Visibility = Visibility.Visible;
        ModListBox.ItemsSource = rows;
    }

    private static bool IsAttentionModItem(PlaysetModListItem m) =>
        m.LoadState is ModLoadState.PendingCloudDownload
            or ModLoadState.MissingDependencies
            or ModLoadState.ShadowedDuplicate
            or ModLoadState.UnreadableAssembly;

    private static bool MatchesCategoryFilter(PlaysetModListItem item, ModListFilterKind kind) => kind switch
    {
        ModListFilterKind.Enabled => item.IsEnabled,
        ModListFilterKind.Disabled => !item.IsEnabled,
        ModListFilterKind.CodeMods => item.LoadState == ModLoadState.LoadedCodeMod,
        ModListFilterKind.NonCode => item.LoadState == ModLoadState.AssetOrNonCode,
        ModListFilterKind.LocalMods => item.Source == ModInstallSource.UserMods,
        ModListFilterKind.Attention => IsAttentionModItem(item),
        _ => true,
    };

    private static bool MatchesKeyword(PlaysetModListItem item, string keyword)
    {
        if (item.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            return true;
        if (item.PdxModId != null && item.PdxModId.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            return true;
        if (item.Author != null && item.Author.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            return true;
        if (item.WinningAssemblyNames.Any(a => a.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            return true;
        if (item.Tags.Any(t => t.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    private static void SetOptionalToneLine(TextBlock target, string? text, PackageTone tone)
    {
        if (string.IsNullOrEmpty(text))
        {
            target.DataContext = null;
            target.Visibility = Visibility.Collapsed;
            return;
        }

        target.DataContext = new ToneLine(text, tone);
        target.Visibility = Visibility.Visible;
    }

    private void ClearModeAndNoticeLines()
    {
        ModeScopeText.Text = string.Empty;
        ModeScopeText.Visibility = Visibility.Collapsed;
        CrossModeText.Text = string.Empty;
        CrossModeText.Visibility = Visibility.Collapsed;
        PreviewNoticeText.Visibility = Visibility.Collapsed;
        OffdiskNoticeText.Visibility = Visibility.Collapsed;
        MapExtMissingText.Visibility = Visibility.Collapsed;
        UnsavedBasisText.Visibility = Visibility.Collapsed;
        PlaysetErrorText.Visibility = Visibility.Collapsed;
        IntegrityUnreadableHintText.Visibility = Visibility.Collapsed;
    }

    // === 子视图 3：按需异常模组检查渲染 ===

    private void RefreshIntegrityView(string lang)
    {
        bool scanning = IntegrityService.IsScanning;
        ModIntegrityReport? report = IntegrityService.Report;
        string? lastError = IntegrityService.LastError;
        bool lastCanceled = IntegrityService.LastCanceled;

        if (scanning)
        {
            ScanIntegrityButton.Content = Loc.Instance["Integrity.Action.Cancel"];
            ScanIntegrityButton.ClearValue(StyleProperty);
        }
        else
        {
            ScanIntegrityButton.Content = report != null
                ? Loc.Instance["Integrity.Action.Rescan"]
                : Loc.Instance["Integrity.Action.Start"];
            ScanIntegrityButton.SetResourceReference(StyleProperty, "AccentButtonStyle");
        }

        CopyIntegrityReportButton.IsEnabled = !scanning && report != null;

        if (scanning)
        {
            IntegritySummaryCard.Visibility = Visibility.Visible;
            IntegrityEmptyStatePanel.Visibility = Visibility.Collapsed;
            IntegrityNoVisibleText.Visibility = Visibility.Collapsed;

            IntegrityScanProgress? prog = IntegrityService.Progress;
            string progText = prog is { TotalDlls: > 0 }
                ? Loc.Instance.Format("Integrity.Progress", prog.ScannedDlls, prog.TotalDlls, prog.CurrentAssemblyName ?? string.Empty)
                : Loc.Instance["Integrity.ProgressIndeterminate"];
            IntegrityStatusText.DataContext = new ToneLine(progText, PackageTone.Accent);
            IntegrityMetaText.Visibility = Visibility.Collapsed;
            IntegrityScopeText.Visibility = Visibility.Collapsed;
            IntegrityStaleText.Visibility = Visibility.Collapsed;
            IntegrityErrorText.Visibility = Visibility.Collapsed;
            IntegrityCardsScroll.Visibility = Visibility.Collapsed;
            return;
        }

        if (report == null)
        {
            IntegrityCardsHost.Children.Clear();
            IntegrityCardsScroll.Visibility = Visibility.Collapsed;
            IntegrityNoVisibleText.Visibility = Visibility.Collapsed;
            IntegrityEmptyStatePanel.Visibility = Visibility.Visible;

            if (!string.IsNullOrEmpty(lastError))
            {
                IntegritySummaryCard.Visibility = Visibility.Visible;
                IntegrityStatusText.DataContext = new ToneLine(
                    Loc.Instance.Format("Integrity.ScanFailed", lastError),
                    PackageTone.Error);
                IntegrityMetaText.Visibility = Visibility.Collapsed;
                IntegrityScopeText.Visibility = Visibility.Collapsed;
                IntegrityStaleText.Visibility = Visibility.Collapsed;
                IntegrityErrorText.Visibility = Visibility.Collapsed;
            }
            else if (lastCanceled)
            {
                IntegritySummaryCard.Visibility = Visibility.Visible;
                IntegrityStatusText.DataContext = new ToneLine(
                    Loc.Instance["Integrity.ScanCanceled"],
                    PackageTone.Muted);
                IntegrityMetaText.Visibility = Visibility.Collapsed;
                IntegrityScopeText.Visibility = Visibility.Collapsed;
                IntegrityStaleText.Visibility = Visibility.Collapsed;
                IntegrityErrorText.Visibility = Visibility.Collapsed;
            }
            else
            {
                IntegritySummaryCard.Visibility = Visibility.Collapsed;
            }

            return;
        }

        IntegritySummaryCard.Visibility = Visibility.Visible;
        IntegrityEmptyStatePanel.Visibility = Visibility.Collapsed;

        DetailLine banner = IntegrityText.StatusBanner(report, lang);
        IntegrityStatusText.DataContext = new ToneLine(banner.Value, banner.Tone);

        IntegrityMetaText.Text = IntegrityText.HeaderSummary(report, lang);
        IntegrityMetaText.Visibility = Visibility.Visible;

        IntegrityScopeText.Text = IntegrityText.ScopeNote(lang);
        IntegrityScopeText.Visibility = Visibility.Visible;

        ConflictReport? currentConflictReport = ScanService.PreviewReport;
        bool isStale = IntegrityService.IsStaleFor(
            currentConflictReport?.Workspace.Playset,
            ScanService.SelectedPlaysetId,
            currentConflictReport?.Workspace.ScannedAtUtc);
        SetOptionalToneLine(
            IntegrityStaleText,
            isStale ? Loc.Instance["Integrity.StaleNote"] : null,
            PackageTone.Warning);

        string? errorOrCancelNote = !string.IsNullOrEmpty(lastError)
            ? Loc.Instance.Format("Integrity.ScanFailed", lastError)
            : lastCanceled
                ? Loc.Instance["Integrity.ScanCanceled"]
                : !string.IsNullOrEmpty(report.PlaysetConfigError)
                    ? Loc.Instance.Format("Conflicts.PlaysetReadError", report.PlaysetConfigError)
                    : null;
        PackageTone errorTone = !string.IsNullOrEmpty(lastError)
            ? PackageTone.Error
            : lastCanceled
                ? PackageTone.Muted
                : !string.IsNullOrEmpty(report.PlaysetConfigError)
                    ? PackageTone.Warning
                    : PackageTone.Muted;
        SetOptionalToneLine(IntegrityErrorText, errorOrCancelNote, errorTone);

        bool showNotes = IntegrityShowNotesCheckBox.IsChecked == true;
        List<ModIntegrityItem> visibleItems = report.Items
            .Where(i => showNotes || i.Severity == IntegritySeverity.Caution)
            .ToList();

        IntegrityCardsHost.Children.Clear();
        if (visibleItems.Count == 0)
        {
            IntegrityCardsScroll.Visibility = Visibility.Collapsed;
            IntegrityNoVisibleText.Text = Loc.Instance[report.Items.Count > 0 ? "Integrity.NoVisibleItems" : "Integrity.Md.NoItems"];
            IntegrityNoVisibleText.Visibility = Visibility.Visible;
            return;
        }

        IntegrityNoVisibleText.Visibility = Visibility.Collapsed;
        IntegrityCardsScroll.Visibility = Visibility.Visible;
        foreach (ModIntegrityItem item in visibleItems)
        {
            IntegrityCardsHost.Children.Add(BuildIntegrityCard(item, showNotes, lang));
        }
    }

    private Border BuildIntegrityCard(ModIntegrityItem item, bool showNotes, string lang)
    {
        var card = new Border
        {
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(14, 10, 14, 10),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

        var rootStack = new StackPanel();

        var headerDock = new DockPanel { LastChildFill = true };

        var sourceTag = new TextBlock
        {
            Text = IntegrityText.SourceLabel(item, lang),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        sourceTag.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        DockPanel.SetDock(sourceTag, Dock.Right);
        headerDock.Children.Add(sourceTag);

        var leftHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        var badge = new Border
        {
            Background = item.Severity == IntegritySeverity.Caution ? s_warnBadgeBrush : s_infoBadgeBrush,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = IntegrityText.SeverityBadge(item.Severity, lang),
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
            },
        };
        leftHeader.Children.Add(badge);

        var titleText = new TextBlock
        {
            Text = item.DisplayName,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        leftHeader.Children.Add(titleText);

        string verLabel = IntegrityText.VersionLabel(item);
        if (!string.IsNullOrEmpty(verLabel))
        {
            var versionText = new TextBlock
            {
                Text = verLabel,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            };
            versionText.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            leftHeader.Children.Add(versionText);
        }

        headerDock.Children.Add(leftHeader);
        rootStack.Children.Add(headerDock);

        var cautionFindings = new List<IntegrityFinding>();
        var infoFindings = new List<IntegrityFinding>();
        foreach (IntegrityFinding finding in item.Findings)
        {
            if (finding.Severity == IntegritySeverity.Info)
            {
                if (showNotes)
                    infoFindings.Add(finding);
            }
            else
            {
                cautionFindings.Add(finding);
            }
        }

        var findingsPanel = new StackPanel { Margin = new Thickness(2, 6, 0, 0) };
        foreach (IntegrityFinding finding in cautionFindings)
        {
            var bulletRow = new TextBlock
            {
                Text = "• " + IntegrityText.DescribeFinding(finding, lang),
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
                DataContext = new ToneLine(string.Empty, IntegrityText.ToneOf(finding.Severity)),
            };
            if (finding.Severity == IntegritySeverity.Caution)
                bulletRow.SetResourceReference(StyleProperty, "ToneText");
            findingsPanel.Children.Add(bulletRow);
        }

        bool mixedCard = cautionFindings.Count > 0 && infoFindings.Count > 0;
        if (mixedCard)
        {
            var divider = new Border
            {
                Height = 1,
                Margin = new Thickness(0, 6, 0, 4),
            };
            divider.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
            findingsPanel.Children.Add(divider);

            var notesHeader = new TextBlock
            {
                Text = Loc.Instance["Integrity.Card.NotesGroup"],
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 2),
            };
            notesHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            findingsPanel.Children.Add(notesHeader);
        }

        foreach (IntegrityFinding finding in infoFindings)
        {
            var bulletRow = new TextBlock
            {
                Text = "• " + IntegrityText.DescribeFinding(finding, lang),
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = mixedCard ? new Thickness(8, 2, 0, 2) : new Thickness(0, 2, 0, 2),
                DataContext = new ToneLine(string.Empty, IntegrityText.ToneOf(finding.Severity)),
            };
            if (mixedCard)
                bulletRow.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            findingsPanel.Children.Add(bulletRow);
        }

        rootStack.Children.Add(findingsPanel);
        card.Child = rootStack;
        return card;
    }

    private Border BuildConflictCard(ModConflictItem item, PlaysetScanResult playset, ConflictEvalSettings settings, string lang)
    {
        bool isActiveTarget = playset.IsTargetActivePlayset;
        PlaysetModRef modRef = default;
        bool canShowDisableBtn = item.Source != ModInstallSource.UserMods &&
                                 PlaysetModRef.TryParsePackageKey(item.PackageKey, out modRef);
        string? playsetId = playset.EffectivePlaysetId;
        bool hasPendingForPlayset = playsetId != null && GetPendingCount(playsetId) > 0;
        bool busy = ScanService.IsScanning || ScanService.IsPreviewScanning || ScanService.IsWritingPlayset;

        var card = new Border
        {
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(14, 10, 14, 10),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

        var rootStack = new StackPanel();

        // --- 顶部标题行：徽章 + 商店显示名 + 版本信息 + 右侧来源与操作按钮 ---
        var headerDock = new DockPanel { LastChildFill = true };

        var rightPanel = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 0, 0, 0),
        };

        var sourceTag = new TextBlock
        {
            Text = ConflictText.SourceLabel(item, lang),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, (item.CanOneClickMitigate || canShowDisableBtn) ? 10 : 0, 2),
        };
        sourceTag.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        rightPanel.Children.Add(sourceTag);

        if (item.CanOneClickMitigate)
        {
            var actionBtn = new Button
            {
                Content = ConflictText.OneClickButtonLabel(item.OneClickDisableKeys, lang),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 2, canShowDisableBtn ? 8 : 0, 2),
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = Coc.IsUsable && !Coc.GameRunning,
                Tag = item.OneClickDisableKeys,
            };
            actionBtn.SetResourceReference(StyleProperty, "AccentButtonStyle");
            ToolTipService.SetShowOnDisabled(actionBtn, true);
            if (Coc.GameRunning)
                actionBtn.ToolTip = Loc.Instance["Startup.Running"];
            else if (!isActiveTarget)
                actionBtn.ToolTip = Loc.Instance["Conflicts.Action.DisableGroupsPreviewTip"];
            actionBtn.Click += OnOneClickDisableGroups;
            rightPanel.Children.Add(actionBtn);
        }

        if (canShowDisableBtn)
        {
            bool targetReady = playset.TargetPlaysetFound && !string.IsNullOrWhiteSpace(playsetId);
            var disableBtn = new Button
            {
                Content = Loc.Instance["Conflicts.Toggle.CardDisableBtn"],
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 2, 0, 2),
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = !Coc.GameRunning && !busy && targetReady && !hasPendingForPlayset,
                Tag = new CardDisableTarget(modRef, item.DisplayName),
            };
            ToolTipService.SetShowOnDisabled(disableBtn, true);
            if (Coc.GameRunning)
                disableBtn.ToolTip = Loc.Instance["Conflicts.Toggle.DisabledTip.GameRunning"];
            else if (hasPendingForPlayset)
                disableBtn.ToolTip = Loc.Instance["Conflicts.Toggle.CardDisableTipPending"];
            else if (busy)
                disableBtn.ToolTip = Loc.Instance["Conflicts.Toggle.DisabledTip.Busy"];
            else if (!targetReady)
                disableBtn.ToolTip = Loc.Instance["Conflicts.Toggle.DisabledTip.NotFound"];
            disableBtn.Click += OnCardDisableModClick;
            rightPanel.Children.Add(disableBtn);
        }

        DockPanel.SetDock(rightPanel, Dock.Right);
        headerDock.Children.Add(rightPanel);

        var leftHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        var badge = new Border
        {
            Background = BadgeBrushFor(item.Severity),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = ConflictText.SeverityBadge(item.Severity, lang),
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
            },
        };
        leftHeader.Children.Add(badge);

        var titleText = new TextBlock
        {
            Text = item.DisplayName,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        leftHeader.Children.Add(titleText);

        var versionText = new TextBlock
        {
            Text = ConflictText.VersionLabel(item, lang),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        versionText.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        leftHeader.Children.Add(versionText);

        headerDock.Children.Add(leftHeader);
        rootStack.Children.Add(headerDock);

        // --- 中性观测事实明细 ---
        var findingsPanel = new StackPanel { Margin = new Thickness(2, 6, 0, 0) };
        foreach (ConflictFinding finding in item.Findings)
        {
            var bulletRow = new TextBlock
            {
                Text = "• " + ConflictText.DescribeFinding(finding, settings, lang),
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
                DataContext = new ToneLine(string.Empty, ConflictText.ToneOf(finding.Severity)),
            };

            if (finding.Severity is ConflictSeverity.Hard or ConflictSeverity.Warning)
                bulletRow.SetResourceReference(StyleProperty, "ToneText");

            findingsPanel.Children.Add(bulletRow);
        }

        rootStack.Children.Add(findingsPanel);
        card.Child = rootStack;
        return card;
    }

    private void OnOneClickDisableGroups(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: IReadOnlyList<string> keys } || keys.Count == 0)
            return;

        var updates = new Dictionary<string, object>(keys.Count, StringComparer.Ordinal);
        foreach (string key in keys)
        {
            updates[key] = false;
        }

        Coc.SaveSpecificKeys(updates, Window.GetWindow(this));
    }

    private sealed record CardDisableTarget(PlaysetModRef ModRef, string DisplayName);

    /// <summary>供主窗口关窗／固定到本地重启前调用：有未应用的模组启停改动时询问是否放弃。</summary>
    internal bool ConfirmDiscardPendingToggles()
    {
        KeyValuePair<string, Dictionary<PlaysetModRef, bool>> pendingEntry = default;
        bool found = false;
        foreach (KeyValuePair<string, Dictionary<PlaysetModRef, bool>> kv in _pendingByPlayset)
        {
            if (kv.Value.Count > 0)
            {
                pendingEntry = kv;
                found = true;
                break;
            }
        }

        if (!found)
            return true;

        int totalCount = _pendingByPlayset.Values.Sum(d => d.Count);
        string playsetName = ResolvePlaysetDisplayName(pendingEntry.Key);
        MessageBoxResult answer = ShowOwnerMessage(
            Loc.Instance.Format("Conflicts.Toggle.ConfirmDiscard", totalCount, playsetName),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return false;

        _pendingByPlayset.Clear();
        ResetVisibleRowsToDiskState();
        if (ScanService.PreviewReport is { } report)
            UpdatePendingToggleBar(report.Workspace.Playset, CurrentLanguage);
        else
            PendingToggleBar.Visibility = Visibility.Collapsed;
        return true;
    }

    private bool ConfirmDiscardPendingTogglesFor(string playsetId, string playsetName)
    {
        int count = GetPendingCount(playsetId);
        if (count == 0)
            return true;

        MessageBoxResult answer = ShowOwnerMessage(
            Loc.Instance.Format("Conflicts.Toggle.ConfirmDiscard", count, playsetName),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return false;

        _pendingByPlayset.Remove(playsetId);
        ResetVisibleRowsToDiskState();
        if (ScanService.PreviewReport is { } report)
        {
            UpdatePendingToggleBar(report.Workspace.Playset, CurrentLanguage);
            RefreshConflictCardsOnly(report, CurrentLanguage);
        }

        return true;
    }

    private int GetPendingCount(string playsetId) =>
        _pendingByPlayset.TryGetValue(playsetId, out Dictionary<PlaysetModRef, bool>? map) ? map.Count : 0;

    private string ResolvePlaysetDisplayName(string playsetId)
    {
        PlaysetScanResult? ps = ScanService.PreviewReport?.Workspace.Playset;
        if (ps != null && string.Equals(ps.EffectivePlaysetId, playsetId, StringComparison.Ordinal))
            return ps.EffectivePlaysetName ?? playsetId;

        PlaysetSummary? summary = _lastKnownPlaysets?.FirstOrDefault(p => string.Equals(p.Id, playsetId, StringComparison.Ordinal));
        return summary?.Name ?? playsetId;
    }

    private static PlaysetSyncKind ResolveSyncKind(PlaysetScanResult playset)
    {
        string? id = playset.EffectivePlaysetId;
        if (string.IsNullOrEmpty(id))
            return PlaysetSyncKind.LocalOnly;

        PlaysetSummary? summary = playset.EffectiveAvailablePlaysets
            .FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));
        return summary?.SyncKind ?? PlaysetSyncKind.LocalOnly;
    }

    private void ReconcilePendingToggles(PlaysetScanResult playset)
    {
        string? playsetId = playset.EffectivePlaysetId;
        if (string.IsNullOrWhiteSpace(playsetId) ||
            !_pendingByPlayset.TryGetValue(playsetId, out Dictionary<PlaysetModRef, bool>? pending) ||
            pending.Count == 0)
        {
            return;
        }

        if (!playset.TargetPlaysetFound)
        {
            _pendingByPlayset.Remove(playsetId);
            return;
        }

        var diskStates = new Dictionary<PlaysetModRef, (bool HasTrue, bool HasFalse)>();
        foreach (PlaysetModListItem item in playset.EffectiveAllModItems)
        {
            if (item.Source == ModInstallSource.UserMods ||
                !PlaysetModRef.TryParsePackageKey(item.PackageKey, out PlaysetModRef modRef))
            {
                continue;
            }

            (bool ht, bool hf) = diskStates.GetValueOrDefault(modRef);
            diskStates[modRef] = (ht || item.IsEnabled, hf || !item.IsEnabled);
        }

        List<PlaysetModRef>? toRemove = null;
        foreach ((PlaysetModRef modRef, bool desired) in pending)
        {
            if (!diskStates.TryGetValue(modRef, out (bool HasTrue, bool HasFalse) flags) ||
                (desired && flags.HasTrue && !flags.HasFalse) ||
                (!desired && !flags.HasTrue && flags.HasFalse))
            {
                toRemove ??= [];
                toRemove.Add(modRef);
            }
        }

        if (toRemove != null)
        {
            foreach (PlaysetModRef key in toRemove)
                pending.Remove(key);
            if (pending.Count == 0)
                _pendingByPlayset.Remove(playsetId);
        }
    }

    private void UpdatePendingToggleBar(PlaysetScanResult playset, string lang)
    {
        string? playsetId = playset.EffectivePlaysetId;
        int count = playsetId != null ? GetPendingCount(playsetId) : 0;
        if (count == 0)
        {
            PendingToggleBar.Visibility = Visibility.Collapsed;
            return;
        }

        PendingToggleCountText.Text = Loc.Instance.Format("Conflicts.Toggle.PendingCount", count);
        PendingToggleSyncText.Text = ConflictText.FormatSyncNotice(ResolveSyncKind(playset), lang);

        bool busy = ScanService.IsScanning || ScanService.IsPreviewScanning || ScanService.IsWritingPlayset;
        ApplyTogglesButton.IsEnabled = !Coc.GameRunning && !busy && playset.TargetPlaysetFound;
        DiscardTogglesButton.IsEnabled = !ScanService.IsWritingPlayset;
        ToolTipService.SetShowOnDisabled(ApplyTogglesButton, true);
        ApplyTogglesButton.ToolTip = Coc.GameRunning
            ? Loc.Instance["Conflicts.Toggle.DisabledTip.GameRunning"]
            : busy
                ? Loc.Instance["Conflicts.Toggle.DisabledTip.Busy"]
                : null;
        PendingToggleBar.Visibility = Visibility.Visible;
    }

    private void ResetVisibleRowsToDiskState()
    {
        foreach (ModListRowViewModel row in _currentModRows)
        {
            if (row.ToggleRef.HasValue)
                row.SetToggleState(row.DiskIsEnabled, isPending: false);
        }
    }

    private void RefreshConflictCardsOnly(ConflictReport report, string lang)
    {
        bool showNotes = ShowNotesCheckBox.IsChecked == true;
        List<ModConflictItem> visible = report.Items
            .Where(i => showNotes || i.Severity >= ConflictSeverity.Warning)
            .ToList();
        PopulateConflictCards(report, visible, lang);
    }

    private void HandleModRowToggled(ModListRowViewModel row, bool desired)
    {
        if (row.ToggleRef is not { } modRef)
            return;

        ConflictReport? report = ScanService.PreviewReport;
        string? playsetId = report?.Workspace.Playset.EffectivePlaysetId;
        if (report == null || string.IsNullOrWhiteSpace(playsetId))
            return;

        bool wasEmpty = GetPendingCount(playsetId) == 0;
        bool matchesDisk = !row.HasMixedDiskDuplicates && desired == row.DiskIsEnabled;

        if (matchesDisk)
        {
            if (_pendingByPlayset.TryGetValue(playsetId, out Dictionary<PlaysetModRef, bool>? map))
            {
                map.Remove(modRef);
                if (map.Count == 0)
                    _pendingByPlayset.Remove(playsetId);
            }
        }
        else
        {
            if (!_pendingByPlayset.TryGetValue(playsetId, out Dictionary<PlaysetModRef, bool>? map))
            {
                map = new Dictionary<PlaysetModRef, bool>();
                _pendingByPlayset[playsetId] = map;
            }

            map[modRef] = desired;
        }

        bool isPending = !matchesDisk;
        foreach (ModListRowViewModel other in _currentModRows)
        {
            if (string.Equals(other.PackageKey, row.PackageKey, StringComparison.Ordinal))
                other.SetToggleState(desired, isPending);
        }

        string lang = CurrentLanguage;
        UpdatePendingToggleBar(report.Workspace.Playset, lang);

        bool nowEmpty = GetPendingCount(playsetId) == 0;
        if (wasEmpty != nowEmpty)
            RefreshConflictCardsOnly(report, lang);
    }

    private void OnDiscardTogglesClick(object sender, RoutedEventArgs e)
    {
        ConflictReport? report = ScanService.PreviewReport;
        string? playsetId = report?.Workspace.Playset.EffectivePlaysetId;
        if (report == null || string.IsNullOrWhiteSpace(playsetId) || ScanService.IsWritingPlayset)
            return;

        _pendingByPlayset.Remove(playsetId);
        ResetVisibleRowsToDiskState();
        string lang = CurrentLanguage;
        UpdatePendingToggleBar(report.Workspace.Playset, lang);
        RefreshConflictCardsOnly(report, lang);
    }

    private async void OnApplyTogglesClick(object sender, RoutedEventArgs e)
    {
        ConflictReport? report = ScanService.PreviewReport;
        if (report == null || ScanService.IsScanning || ScanService.IsPreviewScanning || ScanService.IsWritingPlayset || Coc.GameRunning)
            return;

        PlaysetScanResult playset = report.Workspace.Playset;
        string? playsetId = playset.EffectivePlaysetId;
        if (string.IsNullOrWhiteSpace(playsetId) ||
            !_pendingByPlayset.TryGetValue(playsetId, out Dictionary<PlaysetModRef, bool>? pending) ||
            pending.Count == 0)
        {
            return;
        }

        List<ModToggleRequest> requests = pending
            .Select(kv => new ModToggleRequest(kv.Key.Source, kv.Key.SourceId, kv.Value))
            .ToList();

        string lang = CurrentLanguage;
        // 只在三类高风险情况弹确认框（当前播放集禁用 MapEx、破坏仍启用模组依赖、启用项缺少声明依赖）
        ModToggleImpactReport impact = ModToggleImpact.Analyze(playset, requests);
        if (impact.HasAnyWarning)
        {
            IReadOnlyList<string> warnings = ConflictText.FormatImpactWarnings(impact, lang);
            string playsetName = playset.EffectivePlaysetName ?? playsetId;
            string body = Loc.Instance.Format("Conflicts.Toggle.ConfirmHeader", requests.Count, playsetName)
                          + "\n\n"
                          + string.Join("\n", warnings.Select(w => "• " + w));
            if (ShowOwnerMessage(body, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
        }

        await ApplyModTogglesAndNotifyAsync(playsetId, requests, clearPendingOnSuccess: true);
    }

    private async void OnCardDisableModClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CardDisableTarget target })
            return;

        ConflictReport? report = ScanService.PreviewReport;
        if (report == null || ScanService.IsScanning || ScanService.IsPreviewScanning || ScanService.IsWritingPlayset || Coc.GameRunning)
            return;

        PlaysetScanResult playset = report.Workspace.Playset;
        string? playsetId = playset.EffectivePlaysetId;
        if (string.IsNullOrWhiteSpace(playsetId) || !playset.TargetPlaysetFound || GetPendingCount(playsetId) > 0)
            return;

        string lang = CurrentLanguage;
        string playsetName = playset.EffectivePlaysetName ?? playsetId;
        string syncNotice = ConflictText.FormatSyncNotice(ResolveSyncKind(playset), lang);
        ModToggleRequest[] requests = [new ModToggleRequest(target.ModRef.Source, target.ModRef.SourceId, Enable: false)];

        string confirmText = Loc.Instance.Format("Conflicts.Toggle.CardDisableConfirm", target.DisplayName, playsetName, syncNotice);
        ModToggleImpactReport impact = ModToggleImpact.Analyze(playset, requests);
        if (impact.HasAnyWarning)
        {
            IReadOnlyList<string> warnings = ConflictText.FormatImpactWarnings(impact, lang);
            confirmText += "\n\n" + string.Join("\n", warnings.Select(w => "• " + w));
        }

        if (ShowOwnerMessage(confirmText, MessageBoxButton.YesNo, impact.HasAnyWarning ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await ApplyModTogglesAndNotifyAsync(playsetId, requests, clearPendingOnSuccess: false);
    }

    private async Task ApplyModTogglesAndNotifyAsync(
        string playsetId,
        IReadOnlyList<ModToggleRequest> requests,
        bool clearPendingOnSuccess)
    {
        ClearCopyNote();
        ClearActivationNotice();

        ModToggleResult result = await ScanService.ApplyModTogglesAsync(playsetId, requests);
        if (!IsLoaded)
            return;

        if (result.IsSuccess)
        {
            if (clearPendingOnSuccess)
                _pendingByPlayset.Remove(playsetId);

            if (result.Status == ModToggleStatus.Applied)
                IntegrityService.MarkEnvironmentChanged();

            string effectiveId = result.TargetPlaysetId ?? playsetId;
            PackageTone tone = result.Status == ModToggleStatus.Applied &&
                               result.WrittenModifiedAt != null &&
                               result.SyncKind == PlaysetSyncKind.OutOfSync
                ? PackageTone.Warning
                : PackageTone.Good;
            _activatedPlaysetId = effectiveId;
            _activationNotice = lang =>
            {
                string summary = ConflictText.FormatToggleResult(result, lang);
                if (result.Status == ModToggleStatus.Applied)
                {
                    string gap = lang is MapExTools.Core.Localization.UiLanguage.SimplifiedChinese
                                      or MapExTools.Core.Localization.UiLanguage.TraditionalChinese
                        ? string.Empty
                        : " ";
                    summary += gap + ConflictText.FormatSyncNoticeAfterWrite(result, lang);
                }

                return new ToneLine(summary, tone);
            };
            RefreshView();
        }
        else
        {
            // 失败时保留待应用改动，供用户排除锁或关闭游戏后重试
            RefreshView();
            ShowOwnerMessage(
                ConflictText.FormatToggleResult(result, CurrentLanguage),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private static SolidColorBrush BadgeBrushFor(ConflictSeverity severity) => severity switch
    {
        ConflictSeverity.Hard => s_hardBadgeBrush,
        ConflictSeverity.Warning => s_warnBadgeBrush,
        ConflictSeverity.Mitigated => s_mitigatedBadgeBrush,
        _ => s_infoBadgeBrush,
    };
}
