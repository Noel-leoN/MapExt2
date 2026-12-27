using System.Globalization;
using System.IO;
using System.Windows;
using MapExTools.Core.Backup;
using MapExTools.Core.Game;
using MapExTools.Core.Packages;
using MapExTools.Services;
using Microsoft.Win32;

namespace MapExTools.Views;

/// <summary>
/// 启动与设定页的设置备份：打开程序时与启动游戏前自动备份、发现损坏的设置文件时提示并从备份恢复，以及手动选一份备份恢复。
/// </summary>
public partial class LaunchSettingsPage
{
    // 损坏而备份里有完好内容的设置文件；打开页面、游戏退出、恢复之后与点启动时重新检查
    private SettingsDamage _damage = SettingsDamage.None;

    // 最近一次操作里恢复与备份的结果（按界面语言生成）
    private readonly List<Func<string, ToneLine>> _backupNotes = [];
    private bool _gameWasRunning;

    // 打开程序后的那一次备份是否已经做过
    private bool _openBackupDone;

    private static SettingsBackupService Backups => App.Services.SettingsBackups;

    /// <summary>重新检查有没有损坏的设置文件，并更新恢复链接的悬停说明。</summary>
    private void RefreshBackupState()
    {
        _damage = Backups.CheckDamage();
        RestoreBackupLink.ToolTip = SettingsBackupText.RestoreTip(Backups.List().FirstOrDefault(), CurrentLanguage);
    }

    /// <summary>游戏退出时会写一遍设置，退出后重新检查。</summary>
    private void RefreshBackupPoll(bool gameRunning)
    {
        if (_gameWasRunning && !gameRunning)
            RefreshBackupState();
        _gameWasRunning = gameRunning;
    }

    /// <summary>
    /// 打开程序后备份一次，平时从 Steam 启动游戏的玩家也能留下备份。游戏正在运行时可能正在写设置，等它退出再备份，
    /// 所以主窗口的定时检查也会调用这里（本页的定时器只在本页显示时走）。
    /// </summary>
    internal void BackUpSettingsOnOpen()
    {
        if (_openBackupDone || GameProcess.IsRunning())
            return;

        _openBackupDone = true;
        BackUpSettings();
        UpdateLaunchState();
    }

    private void UpdateDamageText(bool gameRunning)
    {
        bool show = !gameRunning && _damage.Restorable.Count > 0;
        DamagedSettingsRun.Text = show ? Loc.Instance.Format("Backup.Damaged", _damage.Restorable.Count) + "  " : string.Empty;
        DamagedSettingsText.ToolTip = show ? SettingsBackupText.DamagedList(_damage, CurrentLanguage) : null;
        DamagedSettingsText.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRestoreDamagedClick(object sender, RoutedEventArgs e)
    {
        _backupNotes.Clear();
        RestoreDamagedSettings();
        UpdateLaunchState();
    }

    /// <summary>
    /// 启动前再查一次损坏的设置文件：一旦启动，游戏就会用默认值覆盖它们。返回 false 表示不启动。
    /// </summary>
    private bool ConfirmDamagedSettingsBeforeLaunch()
    {
        _backupNotes.Clear();
        RefreshBackupState();
        if (_damage.Restorable.Count == 0)
            return true;

        return Ask(SettingsBackupText.ConfirmDamaged(_damage, CurrentLanguage), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning) switch
        {
            MessageBoxResult.Yes => RestoreDamagedSettings(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    /// <summary>恢复仍然损坏的文件。询问期间游戏可能运行过并已写好它们，所以先重新检查。</summary>
    private bool RestoreDamagedSettings()
    {
        RefreshBackupState();
        return _damage.Restorable.Count == 0 || RestoreSettings(_damage.Restorable);
    }

    /// <summary>备份设置文件；失败只提示，不影响启动。</summary>
    private void BackUpSettings()
    {
        try
        {
            SettingsBackupResult result = Backups.Create();
            if (result.Path != null)
                _backupNotes.Add(lang => new ToneLine(SettingsBackupText.Created(result, lang)!, PackageTone.Muted));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            string error = ex.Message;
            _backupNotes.Add(lang => new ToneLine(
                string.Format(CultureInfo.InvariantCulture, Localized(lang, "Backup.Failed"), error), PackageTone.Warning));
        }

        RefreshBackupState();
    }

    /// <summary>手动恢复：选一份备份，列出会改动的文件；确认后先备份当前设置，再写回。</summary>
    private void OnRestoreBackupClick(object sender, RoutedEventArgs e)
    {
        if (GameProcess.IsRunning())
        {
            ShowMessage(Loc.Instance["Backup.GameRunning"], MessageBoxImage.Warning);
            return;
        }

        if (Backups.List().Count == 0)
        {
            ShowMessage(Loc.Instance["Backup.None"], MessageBoxImage.Information);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = Loc.Instance["Backup.PickTitle"],
            Filter = "ZIP|*.zip",
            InitialDirectory = Backups.BackupDir,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;

        SettingsRestorePlan plan;
        try
        {
            plan = Backups.PlanRestore(dialog.FileName);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ShowMessage(Loc.Instance.Format("Backup.ReadFailed", ex.Message), MessageBoxImage.Warning);
            return;
        }

        if (plan.Items.Count == 0)
        {
            ShowMessage(Loc.Instance[plan.FileCount == 0 ? "Backup.NoSettings" : "Backup.Same"], MessageBoxImage.Information);
            return;
        }

        if (Ask(SettingsBackupText.ConfirmRestore(plan, CurrentLanguage), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        // 先存一份当前设置，选错了还能换回来；存不下就不恢复
        try
        {
            Backups.Create();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage(Loc.Instance.Format("Backup.RestoreCanceled", ex.Message), MessageBoxImage.Warning);
            return;
        }

        _backupNotes.Clear();
        RestoreSettings(plan.Items);
        UpdateLaunchState();
    }

    /// <summary>写回设置文件并刷新界面；全部成功时返回 true。</summary>
    private bool RestoreSettings(IReadOnlyList<SettingsRestoreItem> items)
    {
        SettingsRestoreResult result = Backups.Restore(items);

        // 恢复的可能有 MapExtPDX.coc：立即重新读取，界面上未保存的改动保留
        Coc.Poll();
        RefreshBackupState();
        if (result.GameRunning)
        {
            ShowMessage(Loc.Instance["Backup.GameRunning"], MessageBoxImage.Warning);
            return false;
        }

        if (result.Restored > 0)
        {
            _backupNotes.Add(lang => new ToneLine(
                string.Format(CultureInfo.InvariantCulture, Localized(lang, "Backup.Restored"), result.Restored), PackageTone.Good));
        }

        if (result.Failures.Count > 0)
            ShowMessage(SettingsBackupText.RestoreFailures(result, CurrentLanguage), MessageBoxImage.Warning);
        return result.Failures.Count == 0;
    }
}
