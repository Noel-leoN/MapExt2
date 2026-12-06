using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MapExTools.Core.Game;
using MapExTools.Core.Localization;
using MapExTools.Core.Packages;
using MapExTools.Services;

namespace MapExTools.Views;

/// <summary>
/// 存档重命名与本地地图 <c>.loc</c> 文案编辑模态对话框（Phase 6.2）。
/// 构造时通过 <see cref="FontService.Apply"/> 同步用户选定字体；深浅色主题由全局 Fluent <c>ThemeMode</c> 自动生效。
/// </summary>
public partial class PackageEditDialog : Window
{
    private readonly bool _isMapMode;
    private readonly CokPackageInfo _package;
    private readonly string _language;
    private readonly List<LocaleDraftItem> _localeItems = [];
    private LocaleDraftItem? _currentLocale;
    private bool _populating;
    private bool _busy;

    private PackageEditDialog(Window? owner, CokPackageInfo package, MapLocalesSnapshot? mapSnapshot)
    {
        InitializeComponent();

        _package = package;
        _isMapMode = mapSnapshot != null;
        _language = Loc.Instance.Language;
        if (owner != null)
            Owner = owner;

        FontService.Apply(this, App.Services.Config.FontFamily, _language);
        Closing += OnDialogClosing;

        if (_isMapMode)
            InitMapMode(mapSnapshot!);
        else
            InitSaveMode();
    }

    /// <summary>存档改名成功或执行后的结果；用户取消时为 <c>null</c>。</summary>
    public PackageRenameResult? RenameResult { get; private set; }

    /// <summary>地图文案保存后的结果；用户取消时为 <c>null</c>。</summary>
    public MapLocaleSaveResult? MapSaveResult { get; private set; }

    public static PackageEditDialog ForSaveRename(Window? owner, CokPackageInfo save) =>
        new(owner, save, mapSnapshot: null);

    public static PackageEditDialog ForMapEdit(Window? owner, CokPackageInfo map, MapLocalesSnapshot snapshot) =>
        new(owner, map, snapshot);

    // === 存档改名模式 ===

    private void InitSaveMode()
    {
        Title = Loc.Instance["Saves.Edit.RenameTitle"];
        SaveRenamePanel.Visibility = Visibility.Visible;
        DialogSaveButton.IsDefault = true;

        if (_package.Save?.AutoSave == true)
        {
            DialogWarningText.Text = Loc.Instance["Saves.Edit.AutoSaveWarning"];
            DialogWarningBanner.Visibility = Visibility.Visible;
        }

        bool hasCid = File.Exists(_package.Path + ".cid");
        SaveCidText.Text = Loc.Instance[hasCid ? "Saves.Edit.CidPresent" : "Saves.Edit.CidMissing"];

        _populating = true;
        SaveNameBox.Text = _package.Name;
        _populating = false;
        RefreshSaveValidation();

        Loaded += (_, _) =>
        {
            SaveNameBox.Focus();
            SaveNameBox.SelectAll();
        };
    }

    private void OnSaveNameChanged(object sender, TextChangedEventArgs e)
    {
        if (!_populating)
            RefreshSaveValidation();
    }

    private void RefreshSaveValidation()
    {
        string raw = SaveNameBox.Text;
        SaveNameValidationResult validation = PackageRenamer.ValidateNewSaveName(raw);
        int len = validation.NormalizedName.Length;
        SaveCountText.Text = Loc.Instance.Format("Saves.Edit.CharCount", len, PackageRenamer.MaxDisplayNameLength);
        SaveCountText.SetResourceReference(
            TextBlock.ForegroundProperty,
            len > PackageRenamer.MaxDisplayNameLength ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush");

        string previewName = string.IsNullOrEmpty(validation.EscapedStem)
            ? "-"
            : validation.EscapedStem + CokPackageReader.PackageExtension;
        SavePreviewText.Text = Loc.Instance.Format("Saves.Edit.FilePreview", previewName);

        if (!validation.IsValid)
        {
            ShowError(PackageEditText.NameError(validation.Error, _language));
            DialogSaveButton.IsEnabled = false;
            return;
        }

        string currentFileName = Path.GetFileName(_package.Path);
        string targetFileName = validation.EscapedStem + CokPackageReader.PackageExtension;
        bool unchanged = string.Equals(currentFileName, targetFileName, StringComparison.Ordinal);
        ClearError();
        DialogSaveButton.IsEnabled = !unchanged;
    }

    // === 地图文案编辑模式 ===

    private void InitMapMode(MapLocalesSnapshot snapshot)
    {
        Title = Loc.Instance["Saves.Edit.MapTitle"];
        MapEditPanel.Visibility = Visibility.Visible;
        // 多行描述框允许回车换行，不设 IsDefault
        DialogSaveButton.IsDefault = false;

        if (snapshot.SameDisplayNamePaths.Count > 0)
        {
            DialogWarningText.Text = Loc.Instance.Format("Saves.Edit.SameMapNameWarning", snapshot.SameDisplayNamePaths.Count);
            DialogWarningBanner.Visibility = Visibility.Visible;
        }

        MapNameValueText.Text = Loc.Instance.Format("Saves.Edit.MapInternalName", snapshot.DisplayName ?? "-");

        var slotById = snapshot.Locales.ToDictionary(s => s.LocaleId, StringComparer.OrdinalIgnoreCase);
        var addedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 先列 12 种官方语言，再追加包内已有的非官方自定义语言（若有）
        foreach (OfficialLocaleHeader header in LocaleAssetReader.OfficialLocales)
        {
            slotById.TryGetValue(header.LocaleId, out MapLocaleSlot? slot);
            string displayNative = slot?.LocalizedName is { Length: > 0 } sName ? sName : header.LocalizedName;
            _localeItems.Add(new LocaleDraftItem(slot?.LocaleId ?? header.LocaleId, displayNative, slot, _language));
            addedIds.Add(header.LocaleId);
        }

        foreach (MapLocaleSlot extra in snapshot.Locales)
        {
            if (addedIds.Add(extra.LocaleId))
            {
                string displayNative = extra.LocalizedName is { Length: > 0 } sName ? sName : extra.LocaleId;
                _localeItems.Add(new LocaleDraftItem(extra.LocaleId, displayNative, extra, _language));
            }
        }

        _populating = true;
        MapLocaleBox.ItemsSource = _localeItems;
        LocaleDraftItem defaultItem =
            _localeItems.FirstOrDefault(i => string.Equals(i.LocaleId, _language, StringComparison.OrdinalIgnoreCase))
            ?? _localeItems.FirstOrDefault(i => string.Equals(i.LocaleId, UiLanguage.English, StringComparison.OrdinalIgnoreCase))
            ?? _localeItems[0];
        MapLocaleBox.SelectedItem = defaultItem;
        _populating = false;

        BindCurrentLocale(defaultItem);
        Loaded += (_, _) => MapTitleBox.Focus();
    }

    private void OnMapLocaleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_populating || MapLocaleBox.SelectedItem is not LocaleDraftItem next)
            return;

        BindCurrentLocale(next);
    }

    private void BindCurrentLocale(LocaleDraftItem item)
    {
        _currentLocale = item;
        _populating = true;
        MapTitleBox.Text = item.DraftTitle;
        MapDescBox.Text = item.DraftDesc;
        MapTitleBox.IsReadOnly = !item.IsEditable;
        MapDescBox.IsReadOnly = !item.IsEditable;
        _populating = false;

        if (!item.IsEditable && item.Slot != null)
        {
            DialogReadOnlyNoteText.Text = item.Slot.HasDuplicateLocaleEntries
                ? Loc.Instance["Saves.Edit.LocaleDupNote"]
                : Loc.Instance.Format("Saves.Edit.LocaleReadOnlyNote", PackageEditText.FormatLocaleReadError(item.Slot.ReadError));
            DialogReadOnlyNoteText.Visibility = Visibility.Visible;
        }
        else
        {
            DialogReadOnlyNoteText.Visibility = Visibility.Collapsed;
        }

        RefreshMapState();
    }

    private void OnMapTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_populating || _currentLocale == null || !_currentLocale.IsEditable)
            return;

        _currentLocale.DraftTitle = MapTitleBox.Text;
        _currentLocale.DraftDesc = MapDescBox.Text;
        _currentLocale.NotifyDisplayChanged();
        ClearError();
        RefreshMapState();
    }

    private void RefreshMapState()
    {
        bool enCleared = _localeItems.Any(i => i.ClearsEnglishTitle);
        if (enCleared)
        {
            DialogEnTitleWarnText.Text = Loc.Instance["Saves.Edit.EnTitleClearedWarning"];
            DialogEnTitleWarnText.Visibility = Visibility.Visible;
        }
        else
        {
            DialogEnTitleWarnText.Visibility = Visibility.Collapsed;
        }

        DialogSaveButton.IsEnabled = !_busy && _localeItems.Any(i => i.HasEffectiveChange);
    }

    // === 保存与取消 ===

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        ClearError();
        if (!_isMapMode)
        {
            // 准入要全量扫描 Saves 与 Maps，放到后台执行，避免存档多时界面卡顿
            var savePaths = App.Services.Paths;
            string savePath = _package.Path;
            string newName = SaveNameBox.Text;
            SetBusy(true);
            try
            {
                PackageRenameResult res = await Task.Run(() =>
                    PackageRenamer.RenameSave(savePaths, savePath, newName, GameProcess.IsRunning));
                if (res.IsSuccess)
                {
                    RenameResult = res;
                    _busy = false;
                    DialogResult = true;
                    return;
                }

                ShowError(PackageEditText.FormatRenameResult(res, savePaths.Root, _language));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ShowError(Loc.Instance.Format("Saves.Edit.Err.Io", ex.Message));
            }
            finally
            {
                if (IsVisible)
                    SetBusy(false);
            }

            return;
        }

        var edits = new Dictionary<string, MapLocaleEdit>(StringComparer.OrdinalIgnoreCase);
        foreach (LocaleDraftItem item in _localeItems)
        {
            if (item.TryBuildEdit(out MapLocaleEdit edit))
                edits[item.LocaleId] = edit;
        }

        if (edits.Count == 0)
            return;

        SetBusy(true);
        try
        {
            var paths = App.Services.Paths;
            string mapPath = _package.Path;
            MapLocaleSaveResult res = await Task.Run(() =>
                MapLocaleEditor.SaveMapLocales(paths, mapPath, edits, GameProcess.IsRunning));

            if (res.IsSuccess)
            {
                MapSaveResult = res;
                _busy = false;
                DialogResult = true;
                return;
            }

            ShowError(PackageEditText.FormatMapSaveResult(res, paths.Root, _language));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ShowError(Loc.Instance.Format("Saves.Edit.Err.Io", ex.Message));
        }
        finally
        {
            if (IsVisible)
                SetBusy(false);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        DialogResult = false;
    }

    private void OnDialogClosing(object? sender, CancelEventArgs e)
    {
        // 地图包写入与自检进行中禁止强关，避免半途状态反馈丢失
        if (_busy)
            e.Cancel = true;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        // “正在写入文件并检查完整性”只适用于改写地图；改名不写内容，不显示
        DialogBusyText.Visibility = busy && _isMapMode ? Visibility.Visible : Visibility.Collapsed;
        DialogSaveButton.IsEnabled = !busy && (!_isMapMode || _localeItems.Any(i => i.HasEffectiveChange));
        DialogCancelButton.IsEnabled = !busy;
        MapLocaleBox.IsEnabled = !busy;
        MapTitleBox.IsEnabled = !busy;
        MapDescBox.IsEnabled = !busy;
        SaveNameBox.IsEnabled = !busy;
    }

    private void ShowError(string message)
    {
        DialogErrorText.Text = message;
        DialogErrorText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ClearError()
    {
        DialogErrorText.Text = string.Empty;
        DialogErrorText.Visibility = Visibility.Collapsed;
    }

    /// <summary>单语言的内存草稿项，支持切换语言暂存与单次保存重写。</summary>
    private sealed class LocaleDraftItem : INotifyPropertyChanged
    {
        private readonly string _nativeName;
        private readonly string _uiLanguage;
        private readonly string? _origTitleNorm;
        private readonly string? _origDescNorm;

        public LocaleDraftItem(string localeId, string nativeName, MapLocaleSlot? slot, string uiLanguage)
        {
            LocaleId = localeId;
            _nativeName = nativeName;
            Slot = slot;
            _uiLanguage = uiLanguage;
            DraftTitle = slot?.Title ?? string.Empty;
            DraftDesc = slot?.Description ?? string.Empty;
            _origTitleNorm = NormalizeTitle(slot?.Title);
            _origDescNorm = NormalizeDesc(slot?.Description);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string LocaleId { get; }

        public MapLocaleSlot? Slot { get; }

        public bool IsEditable => Slot == null || Slot.IsEditable;

        public string DraftTitle { get; set; }

        public string DraftDesc { get; set; }

        public bool HasEffectiveChange
        {
            get
            {
                if (!IsEditable)
                    return false;

                string? curT = NormalizeTitle(DraftTitle);
                string? curD = NormalizeDesc(DraftDesc);
                if (Slot == null)
                    return curT != null || curD != null;

                return !string.Equals(_origTitleNorm, curT, StringComparison.Ordinal)
                       || !string.Equals(_origDescNorm, curD, StringComparison.Ordinal);
            }
        }

        public bool ClearsEnglishTitle =>
            IsEditable
            && string.Equals(LocaleId, UiLanguage.English, StringComparison.OrdinalIgnoreCase)
            && _origTitleNorm != null
            && NormalizeTitle(DraftTitle) == null;

        public string Display
        {
            get
            {
                var tags = new List<string>(2);
                if (Slot == null)
                {
                    if (HasEffectiveChange)
                        tags.Add(Strings.Get(_uiLanguage, "Saves.Edit.LocaleTag.New"));
                }
                else if (!Slot.IsEditable)
                {
                    tags.Add(Strings.Get(_uiLanguage, "Saves.Edit.LocaleTag.ReadOnly"));
                }
                else if (Slot.IsOrphan)
                {
                    tags.Add(Strings.Get(_uiLanguage, "Saves.Edit.LocaleTag.Orphan"));
                }
                else
                {
                    tags.Add(Strings.Get(_uiLanguage, "Saves.Edit.LocaleTag.Existing"));
                }

                if (Slot != null && HasEffectiveChange)
                    tags.Add(Strings.Get(_uiLanguage, "Saves.Edit.LocaleTag.Modified"));

                string baseText = $"{LocaleId} — {_nativeName}";
                return tags.Count == 0 ? baseText : $"{baseText} ({string.Join(" · ", tags)})";
            }
        }

        public bool TryBuildEdit(out MapLocaleEdit edit)
        {
            if (!HasEffectiveChange)
            {
                edit = default;
                return false;
            }

            string? curT = NormalizeTitle(DraftTitle);
            string? curD = NormalizeDesc(DraftDesc);
            bool titleChanged = Slot == null ? curT != null : !string.Equals(_origTitleNorm, curT, StringComparison.Ordinal);
            bool descChanged = Slot == null ? curD != null : !string.Equals(_origDescNorm, curD, StringComparison.Ordinal);
            edit = new MapLocaleEdit(
                HasTitle: titleChanged,
                Title: titleChanged ? (curT ?? string.Empty) : null,
                HasDescription: descChanged,
                Description: descChanged ? (curD ?? string.Empty) : null);
            return true;
        }

        public void NotifyDisplayChanged() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Display)));

        // 与写入时的规范化保持一致，否则仅换行风格不同也会被判为已修改
        private static string? NormalizeTitle(string? text) => MapLocaleEditor.NormalizeTitleForWrite(text);

        private static string? NormalizeDesc(string? text) => MapLocaleEditor.NormalizeDescriptionForWrite(text);
    }
}
