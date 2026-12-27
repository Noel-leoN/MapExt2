using System.Globalization;
using MapExTools.Core.Localization;

namespace MapExTools.Core.Backup;

/// <summary>设置备份与恢复的文字，启动页与命令行共用，按界面语言生成。</summary>
public static class SettingsBackupText
{
    /// <summary>对话框里最多列出的文件数，其余只写个数。</summary>
    private const int MaxListed = 10;

    /// <summary>备份之后的一句说明；设置没有变化、没有存新备份时返回 null。</summary>
    public static string? Created(SettingsBackupResult result, string language)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.Path == null)
            return null;
        return result.Skipped.Count == 0
            ? Format(language, "Backup.Created", result.FileCount)
            : Format(language, "Backup.CreatedPartial", result.FileCount,
                string.Join(Strings.Get(language, "Backup.Separator"), result.Skipped.Select(DisplayPath)));
    }

    /// <summary>启动前发现损坏的设置文件时的询问。</summary>
    public static string ConfirmDamaged(SettingsDamage damage, string language)
    {
        ArgumentNullException.ThrowIfNull(damage);
        return Format(language, "Backup.ConfirmDamaged", damage.Restorable.Count, DamagedList(damage, language));
    }

    /// <summary>损坏的文件与各自要用的备份时间，一行一个。</summary>
    public static string DamagedList(SettingsDamage damage, string language)
    {
        ArgumentNullException.ThrowIfNull(damage);
        return List(damage.Restorable, language,
            item => Format(language, "Backup.DamagedItem", DisplayPath(item.RelativePath), Time(item.BackupTime)));
    }

    /// <summary>手动选了一份备份之后的询问。</summary>
    public static string ConfirmRestore(SettingsRestorePlan plan, string language)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Format(language, "Backup.ConfirmRestore", Time(plan.Backup.Time), plan.Items.Count,
            List(plan.Items, language, item => Format(language, "Backup.Item", DisplayPath(item.RelativePath))));
    }

    /// <summary>没能恢复的文件与原因。</summary>
    public static string RestoreFailures(SettingsRestoreResult result, string language)
    {
        ArgumentNullException.ThrowIfNull(result);
        return Format(language, "Backup.RestoreFailed", result.Failures.Count,
            List(result.Failures, language, f => Format(language, "Backup.FailedItem", DisplayPath(f.RelativePath), f.Error)));
    }

    /// <summary>"从备份恢复"链接的悬停说明，末行是最近一份备份的时间。</summary>
    public static string RestoreTip(SettingsBackupInfo? latest, string language) =>
        Format(language, "Backup.RestoreTip", SettingsBackupService.KeepCount,
            latest == null ? Strings.Get(language, "Backup.None") : Format(language, "Backup.Latest", Time(latest.Time)));

    /// <summary>命令行因设置文件损坏而没有启动游戏的说明。</summary>
    public static string LaunchRefused(SettingsDamage damage, string language)
    {
        ArgumentNullException.ThrowIfNull(damage);
        return Format(language, "Cli.LaunchRefusedDamaged", damage.Restorable.Count, DamagedList(damage, language));
    }

    private static string List<T>(IReadOnlyList<T> items, string language, Func<T, string> line)
    {
        IEnumerable<string> lines = items.Take(MaxListed).Select(line);
        if (items.Count > MaxListed)
            lines = lines.Append(Format(language, "Backup.MoreItems", items.Count - MaxListed));
        return string.Join("\n", lines);
    }

    private static string DisplayPath(string relativePath) => relativePath.Replace('/', '\\');

    private static string Time(DateTime time) => time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Format(string language, string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Strings.Get(language, key), args);
}
