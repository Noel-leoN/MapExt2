using System.Globalization;
using System.Text.RegularExpressions;
using MapExTools.Core.Paths;
using MapExtPDX;

namespace MapExTools.Core.Packages;

/// <summary>存档新显示名的校验错误种类（契约 W4）。</summary>
public enum SaveNameValidationError
{
    None,
    Empty,
    TooLong,
    LeadingTilde,
    ControlCharacter,
    ReservedDeviceName,
    EscapedFileNameTooLong,
}

/// <summary>待编辑源文件的准入失败原因（契约 W2 / W6 / W10 / D7）。</summary>
public enum PackageSourceError
{
    None,
    NotInScan,
    WrongKind,
    WrongFolder,
    HasProblem,
    ReadOnly,
    CidReadOnly,
    MissingFile,
    NoTargetMode,
    EmptyDisplayName,
    BackupReadOnly,
}

/// <summary>存档改名结果状态。</summary>
public enum PackageRenameStatus
{
    Succeeded,
    NoChanges,
    GameRunning,
    InvalidName,
    TargetExists,
    InvalidSource,
    IoError,
}

/// <summary>存档显示名校验结果与转义后的磁盘文件名主干。</summary>
public sealed record SaveNameValidationResult(
    bool IsValid,
    SaveNameValidationError Error,
    string NormalizedName,
    string EscapedStem,
    int EscapedCidFileNameLength);

/// <summary>一键模式前缀生成结果（契约 W10）。</summary>
public sealed record ModePrefixResult(
    bool IsSuccess,
    string? PrefixedName,
    string? Prefix,
    SaveNameValidationError NameError,
    bool HasTargetMode);

/// <summary>存档改名执行结果。</summary>
public sealed record PackageRenameResult(
    PackageRenameStatus Status,
    string SourcePath,
    string? NewPath,
    string? OldDisplayName,
    string? NewDisplayName,
    bool IsAutoSave,
    bool HasCid,
    bool CidMoved,
    SaveNameValidationError NameError = SaveNameValidationError.None,
    PackageSourceError SourceError = PackageSourceError.None,
    string? Detail = null,
    bool RollbackFailed = false)
{
    public bool IsSuccess => Status is PackageRenameStatus.Succeeded or PackageRenameStatus.NoChanges;
}

/// <summary>
/// 本地存档外层 <c>.cok</c> 安全改名与一键模式前缀（契约 W1–W5、W10）。
/// 改名不触碰包内任何字节，同步移动伴随 <c>.cok.cid</c> 以保持资产 GUID 与修改时间不变；
/// 仅大小写改名直接 <c>File.Move</c>，不走两步临时名。
/// </summary>
public static partial class PackageRenamer
{
    /// <summary>存档显示名上限（与游戏前端输入框 <c>maxSupportedFileLength</c> 保持一致）。</summary>
    public const int MaxDisplayNameLength = 85;

    /// <summary>转义后伴随文件 <c>&lt;escaped&gt;.cok.cid</c> 的文件名长度上限（UTF-16 字符）。</summary>
    public const int MaxEscapedCidFileNameLength = 255;

    private const string CidSuffix = ".cid";
    private const string CokCidSuffix = CokPackageReader.PackageExtension + CidSuffix;

    // 按微软《Naming Files, Paths, and Namespaces》：COM0／LPT0 与上标数字 ¹²³ 的变体同样是保留设备名，
    // 后接扩展名（如 COM0.cok）时仍指向设备
    private static readonly HashSet<string> s_reservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    [GeneratedRegex(@"^\[(14|28|43|57|114)km\]\s*")]
    private static partial Regex ExistingModePrefixRegex();

    /// <summary>校验新的存档显示名并给出转义后的磁盘文件名主干。</summary>
    public static SaveNameValidationResult ValidateNewSaveName(string? rawDisplayName)
    {
        if (string.IsNullOrEmpty(rawDisplayName))
            return Invalid(SaveNameValidationError.Empty, string.Empty);

        // 先拦控制字符（避免 Trim 吞掉首尾 \t/\r/\n 掩盖非法输入）
        foreach (char c in rawDisplayName)
        {
            if (c <= 0x1F || c == 0x7F)
                return Invalid(SaveNameValidationError.ControlCharacter, rawDisplayName.Trim());
        }

        string normalized = rawDisplayName.Trim();
        if (normalized.Length == 0)
            return Invalid(SaveNameValidationError.Empty, string.Empty);

        if (normalized.Length > MaxDisplayNameLength)
        {
            string tooLongEscaped = PathEscape.EscapeFileName(normalized);
            return new SaveNameValidationResult(
                false,
                SaveNameValidationError.TooLong,
                normalized,
                tooLongEscaped,
                tooLongEscaped.Length + CokCidSuffix.Length);
        }

        // '~' 不在游戏转义集内，游戏 PopulateFromDirectory 与 UserDataFiles.IsSkipped 会跳过 '~' 开头的文件
        if (normalized[0] == '~')
            return Invalid(SaveNameValidationError.LeadingTilde, normalized);

        if (s_reservedDeviceNames.Contains(normalized))
            return Invalid(SaveNameValidationError.ReservedDeviceName, normalized);

        string escaped = PathEscape.EscapeFileName(normalized);
        int cidFileNameLength = escaped.Length + CokCidSuffix.Length;
        if (cidFileNameLength > MaxEscapedCidFileNameLength)
        {
            return new SaveNameValidationResult(
                false,
                SaveNameValidationError.EscapedFileNameTooLong,
                normalized,
                escaped,
                cidFileNameLength);
        }

        return new SaveNameValidationResult(true, SaveNameValidationError.None, normalized, escaped, cidFileNameLength);

        static SaveNameValidationResult Invalid(SaveNameValidationError error, string norm)
        {
            string esc = PathEscape.EscapeFileName(norm);
            return new SaveNameValidationResult(false, error, norm, esc, esc.Length + CokCidSuffix.Length);
        }
    }

    /// <summary>
    /// 按 <see cref="SaveGateRules.GetTargetMode(CokPackageInfo)"/> 为存档生成模式前缀显示名
    /// （如 <c>[57km] 江城</c>）；已有 <c>[14|28|43|57|114km]</c> 前缀时原地替换，超限时报错不截断。
    /// </summary>
    public static ModePrefixResult BuildModePrefixedName(CokPackageInfo save, string currentDisplayName)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(currentDisplayName);

        StartupModeInfo? target = SaveGateRules.GetTargetMode(save);
        if (target == null)
            return new ModePrefixResult(false, null, null, SaveNameValidationError.None, HasTargetMode: false);

        string prefix = string.Create(CultureInfo.InvariantCulture, $"[{target.MapSize / 1000}km] ");
        string trimmed = currentDisplayName.Trim();
        string body = ExistingModePrefixRegex().Replace(trimmed, string.Empty).TrimStart();
        if (body.Length == 0)
            return new ModePrefixResult(false, null, prefix, SaveNameValidationError.Empty, HasTargetMode: true);

        string candidate = prefix + body;
        SaveNameValidationResult validation = ValidateNewSaveName(candidate);
        if (!validation.IsValid)
            return new ModePrefixResult(false, null, prefix, validation.Error, HasTargetMode: true);

        return new ModePrefixResult(true, validation.NormalizedName, prefix, SaveNameValidationError.None, HasTargetMode: true);
    }

    /// <summary>安全重命名本地存档及其伴随 <c>.cok.cid</c>。</summary>
    public static PackageRenameResult RenameSave(
        UserDataPaths paths,
        string sourceCokPath,
        string newDisplayName,
        Func<bool> isGameRunning)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceCokPath);
        ArgumentNullException.ThrowIfNull(isGameRunning);

        string fullInputPath = Path.GetFullPath(sourceCokPath);
        if (isGameRunning())
            return new PackageRenameResult(PackageRenameStatus.GameRunning, fullInputPath, null, null, null, false, false, false);

        SaveNameValidationResult validation = ValidateNewSaveName(newDisplayName);
        if (!validation.IsValid)
        {
            return new PackageRenameResult(
                PackageRenameStatus.InvalidName,
                fullInputPath,
                null,
                null,
                validation.NormalizedName,
                false,
                false,
                false,
                NameError: validation.Error);
        }

        if (!TryAdmitSave(paths, fullInputPath, out CokPackageInfo? matched, out PackageRenameResult? failure))
            return failure!;

        return ExecuteRename(matched!, validation, isGameRunning);
    }

    /// <summary>为本地存档一键添加或原地更新模式前缀（W10）。</summary>
    public static PackageRenameResult PrefixSaveMode(
        UserDataPaths paths,
        string sourceCokPath,
        Func<bool> isGameRunning)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceCokPath);
        ArgumentNullException.ThrowIfNull(isGameRunning);

        string fullInputPath = Path.GetFullPath(sourceCokPath);
        if (isGameRunning())
            return new PackageRenameResult(PackageRenameStatus.GameRunning, fullInputPath, null, null, null, false, false, false);

        if (!TryAdmitSave(paths, fullInputPath, out CokPackageInfo? matched, out PackageRenameResult? failure))
            return failure!;

        bool isAutoSave = matched!.Save?.AutoSave == true;
        bool hasCid = File.Exists(matched.Path + CidSuffix);
        ModePrefixResult prefixed = BuildModePrefixedName(matched, matched.Name);
        if (!prefixed.HasTargetMode)
        {
            return new PackageRenameResult(
                PackageRenameStatus.InvalidSource,
                matched.Path,
                null,
                matched.Name,
                null,
                isAutoSave,
                hasCid,
                false,
                SourceError: PackageSourceError.NoTargetMode);
        }

        if (!prefixed.IsSuccess || prefixed.PrefixedName == null)
        {
            return new PackageRenameResult(
                PackageRenameStatus.InvalidName,
                matched.Path,
                null,
                matched.Name,
                null,
                isAutoSave,
                hasCid,
                false,
                NameError: prefixed.NameError);
        }

        SaveNameValidationResult validation = ValidateNewSaveName(prefixed.PrefixedName);
        if (!validation.IsValid)
        {
            return new PackageRenameResult(
                PackageRenameStatus.InvalidName,
                matched.Path,
                null,
                matched.Name,
                validation.NormalizedName,
                isAutoSave,
                hasCid,
                false,
                NameError: validation.Error);
        }

        return ExecuteRename(matched, validation, isGameRunning);
    }

    /// <summary>检查文件是否带 <see cref="FileAttributes.ReadOnly"/>（文件不存在或无法读取时返回 false）。</summary>
    public static bool IsFileReadOnly(string path)
    {
        try
        {
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    private static bool TryAdmitSave(
        UserDataPaths paths,
        string fullInputPath,
        out CokPackageInfo? matched,
        out PackageRenameResult? failure)
    {
        PackageScanResult scan = PackageScanner.Scan(paths);
        matched = scan.Packages.FirstOrDefault(p => string.Equals(p.Path, fullInputPath, StringComparison.OrdinalIgnoreCase));
        if (matched == null)
        {
            failure = new PackageRenameResult(
                PackageRenameStatus.InvalidSource, fullInputPath, null, null, null, false, false, false,
                SourceError: PackageSourceError.NotInScan);
            return false;
        }

        CokPackageInfo pkg = matched;
        bool isAutoSave = pkg.Save?.AutoSave == true;
        string srcCid = pkg.Path + CidSuffix;
        bool hasCid = File.Exists(srcCid);

        if (pkg.Folder != PackageFolder.Saves)
        {
            failure = SourceFail(PackageSourceError.WrongFolder);
            return false;
        }

        if (pkg.Problem != PackageProblem.None)
        {
            failure = SourceFail(PackageSourceError.HasProblem, pkg.ProblemDetail);
            return false;
        }

        if (pkg.Kind != PackageKind.Save || pkg.Save == null)
        {
            failure = SourceFail(PackageSourceError.WrongKind);
            return false;
        }

        if (!File.Exists(pkg.Path))
        {
            failure = SourceFail(PackageSourceError.MissingFile);
            return false;
        }

        if (IsFileReadOnly(pkg.Path))
        {
            failure = SourceFail(PackageSourceError.ReadOnly);
            return false;
        }

        if (hasCid && IsFileReadOnly(srcCid))
        {
            failure = SourceFail(PackageSourceError.CidReadOnly);
            return false;
        }

        failure = null;
        return true;

        PackageRenameResult SourceFail(PackageSourceError err, string? detail = null) =>
            new(PackageRenameStatus.InvalidSource, pkg.Path, null, pkg.Name, null, isAutoSave, hasCid, false,
                SourceError: err, Detail: detail);
    }

    private static PackageRenameResult ExecuteRename(
        CokPackageInfo matched,
        SaveNameValidationResult validation,
        Func<bool> isGameRunning)
    {
        // 使用扫描器返回的磁盘真实大小写路径，避免调用方入参大小写掩盖仅大小写改名
        string src = matched.Path;
        string dir = Path.GetDirectoryName(src)!;
        string dst = Path.Combine(dir, validation.EscapedStem + CokPackageReader.PackageExtension);
        string srcCid = src + CidSuffix;
        string dstCid = dst + CidSuffix;
        bool isAutoSave = matched.Save?.AutoSave == true;
        bool hasCid = File.Exists(srcCid);

        if (string.Equals(src, dst, StringComparison.Ordinal))
        {
            return new PackageRenameResult(
                PackageRenameStatus.NoChanges,
                src,
                src,
                matched.Name,
                validation.NormalizedName,
                isAutoSave,
                hasCid,
                CidMoved: false);
        }

        bool caseOnly = string.Equals(src, dst, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly)
        {
            // 目标 .cok 与孤立 .cok.cid 均不得存在，防止新存档错误继承他人 GUID
            if (File.Exists(dst) || Directory.Exists(dst) || File.Exists(dstCid) || Directory.Exists(dstCid))
            {
                return new PackageRenameResult(
                    PackageRenameStatus.TargetExists,
                    src,
                    dst,
                    matched.Name,
                    validation.NormalizedName,
                    isAutoSave,
                    hasCid,
                    CidMoved: false);
            }
        }

        // 写盘前再次轻检，缩小扫描期间启动游戏的竞态窗口
        if (isGameRunning())
        {
            return new PackageRenameResult(
                PackageRenameStatus.GameRunning,
                src,
                null,
                matched.Name,
                validation.NormalizedName,
                isAutoSave,
                hasCid,
                CidMoved: false);
        }

        bool movedCok = false;
        bool movedCid = false;
        try
        {
            File.Move(src, dst, overwrite: false);
            movedCok = true;

            if (hasCid)
            {
                File.Move(srcCid, dstCid, overwrite: false);
                movedCid = true;
            }

            return new PackageRenameResult(
                PackageRenameStatus.Succeeded,
                src,
                dst,
                matched.Name,
                validation.NormalizedName,
                isAutoSave,
                hasCid,
                movedCid);
        }
        catch (PathTooLongException ex)
        {
            return HandleMoveFailure(ex, PackageRenameStatus.InvalidName, SaveNameValidationError.EscapedFileNameTooLong);
        }
        catch (IOException ex) when (IsFileAlreadyExists(ex))
        {
            return HandleMoveFailure(ex, PackageRenameStatus.TargetExists, SaveNameValidationError.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return HandleMoveFailure(ex, PackageRenameStatus.IoError, SaveNameValidationError.None);
        }

        PackageRenameResult HandleMoveFailure(Exception ex, PackageRenameStatus status, SaveNameValidationError nameError)
        {
            bool rollbackFailed = false;
            string detail = ex.Message;
            if (movedCok && !movedCid)
            {
                try
                {
                    File.Move(dst, src, overwrite: false);
                }
                catch (Exception rbEx) when (rbEx is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    rollbackFailed = true;
                    detail = $"{ex.Message} (rollback failed: {rbEx.Message})";
                }
            }

            return new PackageRenameResult(
                status,
                src,
                rollbackFailed ? dst : null,
                matched.Name,
                validation.NormalizedName,
                isAutoSave,
                hasCid,
                CidMoved: false,
                NameError: nameError,
                Detail: detail,
                RollbackFailed: rollbackFailed);
        }
    }

    private static bool IsFileAlreadyExists(IOException ex)
    {
        const int facilityWin32 = unchecked((int)0x80070000);
        const int mask = unchecked((int)0xFFFF0000);
        int win32 = ex.HResult & 0xFFFF;
        return (ex.HResult & mask) == facilityWin32 && win32 is 80 or 183;
    }
}
