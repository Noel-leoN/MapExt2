using System.Globalization;
using MapExTools.Core.Localization;

namespace MapExTools.Core.Packages;

/// <summary>存档改名、模式前缀与地图文案编辑的三语文案格式化（CLI 与 WPF 弹窗共用）。</summary>
public static class PackageEditText
{
    public static string NameError(SaveNameValidationError error, string language) => error switch
    {
        SaveNameValidationError.Empty => Strings.Get(language, "Saves.Edit.NameErr.Empty"),
        SaveNameValidationError.TooLong => Format(language, "Saves.Edit.NameErr.TooLong", PackageRenamer.MaxDisplayNameLength),
        SaveNameValidationError.LeadingTilde => Strings.Get(language, "Saves.Edit.NameErr.LeadingTilde"),
        SaveNameValidationError.ControlCharacter => Strings.Get(language, "Saves.Edit.NameErr.ControlCharacter"),
        SaveNameValidationError.ReservedDeviceName => Strings.Get(language, "Saves.Edit.NameErr.ReservedDeviceName"),
        SaveNameValidationError.EscapedFileNameTooLong => Format(language, "Saves.Edit.NameErr.EscapedFileNameTooLong", PackageRenamer.MaxEscapedCidFileNameLength),
        _ => string.Empty,
    };

    public static string SourceError(PackageSourceError error, string path, string? detail, string userDataRoot, string language) => error switch
    {
        PackageSourceError.NotInScan => Format(language, "Saves.Edit.Err.NotInScan", PackageText.RelativeTo(userDataRoot, path)),
        PackageSourceError.WrongFolder => Strings.Get(language, "Saves.Edit.Disabled.WrongFolder"),
        PackageSourceError.WrongKind => Strings.Get(language, "Saves.Edit.Err.WrongKind"),
        PackageSourceError.HasProblem => string.IsNullOrWhiteSpace(detail)
            ? Strings.Get(language, "Saves.Edit.Disabled.Problem")
            : Strings.Get(language, "Saves.Edit.Disabled.Problem") + " (" + detail + ")",
        PackageSourceError.ReadOnly or PackageSourceError.CidReadOnly => Strings.Get(language, "Saves.Edit.Disabled.ReadOnly"),
        PackageSourceError.MissingFile => Strings.Get(language, "Saves.Edit.Err.MissingFile"),
        PackageSourceError.NoTargetMode => Strings.Get(language, "Saves.Edit.Disabled.NoTargetMode"),
        PackageSourceError.EmptyDisplayName => Strings.Get(language, "Saves.Edit.Disabled.EmptyDisplayName"),
        PackageSourceError.BackupReadOnly => Format(language, "Saves.Edit.Err.BackupReadOnly",
            PackageText.RelativeTo(userDataRoot, detail ?? MapLocaleEditor.GetBackupPath(path))),
        _ => Format(language, "Saves.Edit.Err.Io", detail ?? string.Empty),
    };

    public static string FormatRenameResult(PackageRenameResult result, string userDataRoot, string language)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Status switch
        {
            PackageRenameStatus.Succeeded => Format(language, "Saves.Edit.RenameDone",
                result.OldDisplayName ?? string.Empty,
                result.NewDisplayName ?? string.Empty,
                PackageText.RelativeTo(userDataRoot, result.NewPath ?? result.SourcePath)),
            PackageRenameStatus.NoChanges => Strings.Get(language, "Saves.Edit.NoChanges"),
            PackageRenameStatus.GameRunning => Strings.Get(language, "Cli.GameRunning"),
            PackageRenameStatus.InvalidName => NameError(result.NameError, language),
            PackageRenameStatus.TargetExists => Format(language, "Saves.Edit.Err.TargetExists",
                PackageText.RelativeTo(userDataRoot, result.NewPath ?? result.SourcePath)),
            PackageRenameStatus.InvalidSource => SourceError(result.SourceError, result.SourcePath, result.Detail, userDataRoot, language),
            _ when result.RollbackFailed => Format(language, "Saves.Edit.Err.RollbackFailed",
                result.Detail ?? string.Empty,
                PackageText.RelativeTo(userDataRoot, result.NewPath ?? result.SourcePath)),
            _ => Format(language, "Saves.Edit.Err.Io", result.Detail ?? string.Empty),
        };
    }

    public static string FormatMapSaveResult(MapLocaleSaveResult result, string userDataRoot, string language)
    {
        ArgumentNullException.ThrowIfNull(result);

        switch (result.Status)
        {
            case MapLocaleSaveStatus.Succeeded:
                string locales = result.ModifiedLocales is { Count: > 0 } list ? string.Join(", ", list) : "-";
                string backupDisplay = result.BackupPath != null ? PackageText.RelativeTo(userDataRoot, result.BackupPath) : "-";
                return Format(language, "Saves.Edit.MapDone", locales, backupDisplay);
            case MapLocaleSaveStatus.NoChanges:
                return Strings.Get(language, "Saves.Edit.NoChanges");
            case MapLocaleSaveStatus.GameRunning:
                return Strings.Get(language, "Cli.GameRunning");
            case MapLocaleSaveStatus.InvalidSource:
                return SourceError(result.SourceError, result.MapPath, result.Detail, userDataRoot, language);
            case MapLocaleSaveStatus.UnsupportedLocale:
                return Format(language, "Saves.Edit.Err.UnsupportedLocale", result.FailedLocaleId ?? string.Empty);
            case MapLocaleSaveStatus.UneditableLocale:
                string reason = string.IsNullOrWhiteSpace(result.Detail)
                    ? result.LocaleError.ToString()
                    : $"{result.LocaleError}: {result.Detail}";
                return Format(language, "Saves.Edit.Err.UneditableLocale", result.FailedLocaleId ?? string.Empty, reason);
            case MapLocaleSaveStatus.VerificationFailed:
                return Format(language, "Saves.Edit.Err.VerifyFailed", result.Detail ?? string.Empty);
            default:
                if (result.BackupRestoredAfterFailure)
                {
                    return Format(language, "Saves.Edit.Err.ReplaceRestored",
                        result.Detail ?? string.Empty,
                        result.MapPath,
                        result.BackupPath ?? MapLocaleEditor.GetBackupPath(result.MapPath));
                }

                if (result.TempPath != null)
                {
                    return Format(language, "Saves.Edit.Err.ReplaceCritical",
                        result.Detail ?? string.Empty,
                        result.MapPath,
                        result.BackupPath ?? MapLocaleEditor.GetBackupPath(result.MapPath),
                        result.TempPath);
                }

                return Format(language, "Saves.Edit.Err.Io", result.Detail ?? string.Empty);
        }
    }

    public static string FormatLocaleReadError(LocaleAssetReadError error, string? detail = null) =>
        string.IsNullOrWhiteSpace(detail) ? error.ToString() : $"{error}: {detail}";

    private static string Format(string language, string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Strings.Get(language, key), args);
}
