using System.IO.Compression;
using System.Text;
using System.Text.Json;
using MapExTools.Core.Paths;

namespace MapExTools.Core.Packages;

/// <summary>
/// 单个语言的地图文案编辑指令：<c>Has*</c> 为 <c>false</c> 表示保持不变；
/// <c>Has*</c> 为 <c>true</c> 且值为空或纯空白时表示删除对应键（不写空串，以便游戏回退）。
/// </summary>
public readonly record struct MapLocaleEdit(
    bool HasTitle,
    string? Title,
    bool HasDescription,
    string? Description)
{
    /// <summary>由可空字符串构造：<c>null</c> 表示不修改，非 <c>null</c>（含 <c>""</c>）表示修改或清空删键。</summary>
    public static MapLocaleEdit FromNullable(string? title, string? description) =>
        new(title != null, title, description != null, description);
}

/// <summary>地图包内某个 <c>.loc</c> 语言的快照信息。</summary>
public sealed record MapLocaleSlot(
    string LocaleId,
    string? EntryName,
    string? Guid,
    bool HasCid,
    bool IsReferencedInMetadata,
    bool IsOrphan,
    bool IsEditable,
    LocaleAssetReadError ReadError,
    bool HasDuplicateLocaleEntries,
    string? Title,
    string? Description,
    string? LocalizedName);

/// <summary>读取一张本地地图全部 <c>.loc</c> 语言后的快照。</summary>
public sealed record MapLocalesSnapshot(
    string MapPath,
    string? DisplayName,
    string? MetadataEntryName,
    IReadOnlyList<MapLocaleSlot> Locales,
    IReadOnlyList<string> SameDisplayNamePaths);

/// <summary>地图文案改写结果状态。</summary>
public enum MapLocaleSaveStatus
{
    Succeeded,
    NoChanges,
    GameRunning,
    InvalidSource,
    UnsupportedLocale,
    UneditableLocale,
    VerificationFailed,
    IoError,
}

/// <summary>地图文案改写执行结果。</summary>
public sealed record MapLocaleSaveResult(
    MapLocaleSaveStatus Status,
    string MapPath,
    string? BackupPath = null,
    string? TempPath = null,
    bool ClearedEnglishTitle = false,
    bool BackupRestoredAfterFailure = false,
    IReadOnlyList<string>? ModifiedLocales = null,
    IReadOnlyList<string>? SameDisplayNamePaths = null,
    PackageSourceError SourceError = PackageSourceError.None,
    string? FailedLocaleId = null,
    LocaleAssetReadError LocaleError = LocaleAssetReadError.None,
    string? Detail = null)
{
    public bool IsSuccess => Status is MapLocaleSaveStatus.Succeeded or MapLocaleSaveStatus.NoChanges;
}

/// <summary>
/// 本地地图 <c>.cok</c> 内 <c>.loc</c> 标题与描述离线改写引擎（契约 W1–W2、W6–W9、D7）。
/// 仅修改目标语言的 <c>Maps.MAP_TITLE[displayName]</c> 与 <c>Maps.MAP_DESCRIPTION[displayName]</c>；
/// 对 <c>.MapMetadata</c> 的 <c>localeAssets</c> 做词法级局部修补以原样保留 <c>NaN</c>、BOM 与换行；
/// 写出全 <c>Stored</c> 临时包并完成四项只读自检后，用 <c>File.Replace</c> 留单份 <c>.</c> 前缀备份并恢复修改时间。
/// </summary>
public static class MapLocaleEditor
{
    /// <summary>新 ZIP 条目固定时间，与游戏 <c>ZipPackageWriter.kPackageDateTime</c> 一致。</summary>
    public static readonly DateTimeOffset FixedPackageTimestamp = new(2023, 10, 24, 0, 0, 0, TimeSpan.Zero);

    /// <summary>元数据与 <c>.loc</c> 条目的大小上限（16 MB）。</summary>
    private const long MaxSmallEntryBytes = 16L * 1024 * 1024;

    private const string CidSuffix = ".cid";
    private const string BackupSuffix = ".mapextools.bak";
    private const string EnglishLocaleId = "en-US";
    private const int CopyBufferSize = 80 * 1024;

    private static readonly UTF8Encoding s_utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonDocumentOptions s_jsonOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    internal delegate void ReplaceFileAction(string sourceFileName, string destinationFileName, string destinationBackupFileName);

    /// <summary>返回同目录 <c>.</c> 前缀备份路径：<c>.&lt;原文件名&gt;.mapextools.bak</c>（游戏与工具均跳过）。</summary>
    public static string GetBackupPath(string mapCokPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapCokPath);
        string full = Path.GetFullPath(mapCokPath);
        return Path.Combine(Path.GetDirectoryName(full)!, "." + Path.GetFileName(full) + BackupSuffix);
    }

    /// <summary>在本地 <c>Maps/</c> 扫描结果中找出 <c>DisplayName</c> 相同的其他地图路径（契约 W9）。</summary>
    public static IReadOnlyList<string> FindSameDisplayNamePaths(
        string mapCokPath,
        string? displayName,
        IReadOnlyList<CokPackageInfo>? scannedPackages)
    {
        if (string.IsNullOrEmpty(displayName) || scannedPackages == null || scannedPackages.Count == 0)
            return [];

        string full = Path.GetFullPath(mapCokPath);
        return scannedPackages
            .Where(p => p.Folder == PackageFolder.Maps
                        && p.Kind == PackageKind.Map
                        && p.Problem == PackageProblem.None
                        && !string.Equals(p.Path, full, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(p.Map?.DisplayName, displayName, StringComparison.Ordinal))
            .Select(p => p.Path)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>读取本地地图包内全部 Stored <c>.loc</c> 条目（含未被 <c>localeAssets</c> 引用的孤立条目）。</summary>
    public static MapLocalesSnapshot ReadAllLocales(string mapCokPath, IReadOnlyList<CokPackageInfo>? scannedPackages = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapCokPath);
        string fullPath = Path.GetFullPath(mapCokPath);

        using FileStream fs = CokPackageReader.OpenRead(fullPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        ParsedMapPackage parsed = InspectArchive(zip);
        IReadOnlyList<string> sameNames = FindSameDisplayNamePaths(fullPath, parsed.DisplayName, scannedPackages);

        var slots = parsed.LocaleGroups
            .OrderBy(g => g.LocaleId, StringComparer.OrdinalIgnoreCase)
            .Select(g => new MapLocaleSlot(
                g.LocaleId,
                g.Primary.Entry.FullName,
                g.Primary.Guid,
                g.Primary.HasCid,
                g.Primary.IsReferenced,
                IsOrphan: !g.Primary.IsReferenced,
                IsEditable: !g.HasDuplicates && g.Primary.StrictDoc != null,
                ReadError: g.Primary.StrictError,
                HasDuplicateLocaleEntries: g.HasDuplicates,
                Title: g.Primary.Title,
                Description: g.Primary.Description,
                LocalizedName: g.Primary.LocalizedName))
            .ToList();

        return new MapLocalesSnapshot(fullPath, parsed.DisplayName, parsed.MetadataEntry?.FullName, slots, sameNames);
    }

    /// <summary>按 W1–W2、W6–W9、D7 改写本地地图包内指定语言的标题与描述。</summary>
    public static MapLocaleSaveResult SaveMapLocales(
        UserDataPaths paths,
        string mapCokPath,
        IReadOnlyDictionary<string, MapLocaleEdit> edits,
        Func<bool> isGameRunning) =>
        SaveMapLocalesCore(paths, mapCokPath, edits, isGameRunning,
            static (tmp, target, backup) => File.Replace(tmp, target, backup));

    internal static MapLocaleSaveResult SaveMapLocalesCore(
        UserDataPaths paths,
        string mapCokPath,
        IReadOnlyDictionary<string, MapLocaleEdit> edits,
        Func<bool> isGameRunning,
        ReplaceFileAction replaceAction)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(mapCokPath);
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(isGameRunning);
        ArgumentNullException.ThrowIfNull(replaceAction);

        string fullInputPath = Path.GetFullPath(mapCokPath);
        if (isGameRunning())
            return new MapLocaleSaveResult(MapLocaleSaveStatus.GameRunning, fullInputPath);

        // W2：与本次扫描结果比对准入
        PackageScanResult scan = PackageScanner.Scan(paths);
        CokPackageInfo? matched = scan.Packages.FirstOrDefault(p => string.Equals(p.Path, fullInputPath, StringComparison.OrdinalIgnoreCase));
        if (matched == null)
            return SourceFail(fullInputPath, PackageSourceError.NotInScan);

        string targetPath = matched.Path;
        if (matched.Folder != PackageFolder.Maps)
            return SourceFail(targetPath, PackageSourceError.WrongFolder);
        if (matched.Problem != PackageProblem.None)
            return SourceFail(targetPath, PackageSourceError.HasProblem, matched.ProblemDetail);
        if (matched.Kind != PackageKind.Map || matched.Map == null)
            return SourceFail(targetPath, PackageSourceError.WrongKind);
        if (string.IsNullOrEmpty(matched.Map.DisplayName))
            return SourceFail(targetPath, PackageSourceError.EmptyDisplayName);
        if (!File.Exists(targetPath))
            return SourceFail(targetPath, PackageSourceError.MissingFile);
        if (PackageRenamer.IsFileReadOnly(targetPath))
            return SourceFail(targetPath, PackageSourceError.ReadOnly);

        string backupPath = GetBackupPath(targetPath);
        // D7 实测：既有 .bak 为只读时 File.Replace 恒抛 Win32 1175；提前拒绝避免无谓写入大体积临时包
        if (PackageRenamer.IsFileReadOnly(backupPath))
            return SourceFail(targetPath, PackageSourceError.BackupReadOnly, backupPath);

        if (edits.Count == 0)
            return new MapLocaleSaveResult(MapLocaleSaveStatus.NoChanges, targetPath,
                SameDisplayNamePaths: FindSameDisplayNamePaths(targetPath, matched.Map.DisplayName, scan.Packages));

        // 归一化待编辑语言键（按 OrdinalIgnoreCase 合并检查）
        var normalizedEdits = new Dictionary<string, MapLocaleEdit>(StringComparer.OrdinalIgnoreCase);
        foreach ((string rawLocale, MapLocaleEdit edit) in edits)
        {
            if (string.IsNullOrWhiteSpace(rawLocale))
                return new MapLocaleSaveResult(MapLocaleSaveStatus.UnsupportedLocale, targetPath, FailedLocaleId: rawLocale);

            string trimmed = rawLocale.Trim();
            if (!edit.HasTitle && !edit.HasDescription)
                continue;
            normalizedEdits[trimmed] = edit;
        }

        IReadOnlyList<string> sameNames = FindSameDisplayNamePaths(targetPath, matched.Map.DisplayName, scan.Packages);
        if (normalizedEdits.Count == 0)
            return new MapLocaleSaveResult(MapLocaleSaveStatus.NoChanges, targetPath, SameDisplayNamePaths: sameNames);

        string dir = Path.GetDirectoryName(targetPath)!;
        string tmpPath = Path.Combine(dir, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            var replacedEntries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var addedEntries = new List<(string FullName, byte[] Bytes)>();
            var guidsToAppend = new List<string>();
            var expectedLocales = new List<ExpectedLocaleState>();
            var modifiedLocaleIds = new List<string>();
            bool clearedEnglishTitle = false;
            var unchangedRecords = new List<UnchangedEntryRecord>();
            string displayName;
            string titleKey;
            string descKey;

            DateTime origLastWriteUtc = File.GetLastWriteTimeUtc(targetPath);

            using (FileStream inStream = CokPackageReader.OpenRead(targetPath))
            using (var inZip = new ZipArchive(inStream, ZipArchiveMode.Read))
            {
                // 确认原包没有大小写重名条目（避免写出无法通过自检的包）
                var allExistingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (ZipArchiveEntry entry in inZip.Entries)
                {
                    if (!allExistingNames.Add(entry.FullName))
                    {
                        return new MapLocaleSaveResult(
                            MapLocaleSaveStatus.InvalidSource, targetPath,
                            SourceError: PackageSourceError.HasProblem,
                            Detail: $"duplicate archive entry: {entry.FullName}",
                            SameDisplayNamePaths: sameNames);
                    }
                }

                ParsedMapPackage parsed = InspectArchive(inZip);
                if (parsed.MetadataEntry == null || string.IsNullOrEmpty(parsed.DisplayName) || parsed.MetadataRawJson == null)
                {
                    return SourceFail(targetPath,
                        parsed.MetadataEntry == null ? PackageSourceError.HasProblem : PackageSourceError.EmptyDisplayName,
                        parsed.MetadataError);
                }

                displayName = parsed.DisplayName;
                titleKey = BuildTitleKey(displayName);
                descKey = BuildDescriptionKey(displayName);
                string metaPrefix = parsed.MetadataEntry.FullName[..^CokPackageReader.MapMetadataExtension.Length];

                var groupsByLocale = parsed.LocaleGroups.ToDictionary(g => g.LocaleId, StringComparer.OrdinalIgnoreCase);
                var existingGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (LocaleGroup g in parsed.LocaleGroups)
                {
                    if (g.Primary.Guid != null)
                        existingGuids.Add(g.Primary.Guid);
                }

                foreach (string g in parsed.ReferencedGuids)
                    existingGuids.Add(g);

                var pendingAddedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach ((string requestedLocale, MapLocaleEdit edit) in normalizedEdits)
                {
                    string? normalizedTitle = edit.HasTitle ? NormalizeTitleForWrite(edit.Title) : null;
                    string? normalizedDesc = edit.HasDescription ? NormalizeDescriptionForWrite(edit.Description) : null;

                    if (groupsByLocale.TryGetValue(requestedLocale, out LocaleGroup? existingGroup))
                    {
                        if (existingGroup.HasDuplicates)
                        {
                            return new MapLocaleSaveResult(
                                MapLocaleSaveStatus.UneditableLocale, targetPath,
                                FailedLocaleId: existingGroup.LocaleId,
                                Detail: "multiple .loc entries share the same localeId",
                                SameDisplayNamePaths: sameNames);
                        }

                        if (existingGroup.Primary.StrictDoc == null)
                        {
                            return new MapLocaleSaveResult(
                                MapLocaleSaveStatus.UneditableLocale, targetPath,
                                FailedLocaleId: existingGroup.LocaleId,
                                LocaleError: existingGroup.Primary.StrictError,
                                Detail: existingGroup.Primary.StrictDetail,
                                SameDisplayNamePaths: sameNames);
                        }

                        LocaleAssetDocument originalDoc = existingGroup.Primary.StrictDoc;
                        bool hadTitleBefore = LocaleAssetReader.TryGetEntry(originalDoc, titleKey, out string? oldTitle) && !string.IsNullOrEmpty(oldTitle);
                        LocaleAssetDocument updatedDoc = originalDoc;
                        if (edit.HasTitle)
                            updatedDoc = LocaleAssetReader.WithKeyUpdated(updatedDoc, titleKey, normalizedTitle);
                        if (edit.HasDescription)
                            updatedDoc = LocaleAssetReader.WithKeyUpdated(updatedDoc, descKey, normalizedDesc);

                        bool docChanged = !ReferenceEquals(updatedDoc, originalDoc);
                        bool needsCid = !existingGroup.Primary.HasCid || existingGroup.Primary.Guid == null;
                        bool needsMetaRegister = !existingGroup.Primary.IsReferenced;

                        if (!docChanged && !needsCid && !needsMetaRegister)
                            continue;

                        string entryFullName = existingGroup.Primary.Entry.FullName;
                        if (docChanged)
                        {
                            byte[] newBytes = LocaleAssetReader.Write(updatedDoc);
                            if (!newBytes.AsSpan().SequenceEqual(existingGroup.Primary.RawBytes))
                                replacedEntries[entryFullName] = newBytes;
                        }

                        string effectiveGuid = existingGroup.Primary.Guid ?? GenerateUniqueGuid(existingGuids);
                        if (needsCid)
                        {
                            string cidName = entryFullName + CidSuffix;
                            byte[] cidBytes = s_utf8NoBom.GetBytes(effectiveGuid);
                            if (allExistingNames.Contains(cidName))
                                replacedEntries[cidName] = cidBytes;
                            else
                            {
                                addedEntries.Add((cidName, cidBytes));
                                pendingAddedNames.Add(cidName);
                            }
                        }

                        if (needsMetaRegister)
                            guidsToAppend.Add(effectiveGuid);

                        if (string.Equals(existingGroup.LocaleId, EnglishLocaleId, StringComparison.OrdinalIgnoreCase)
                            && edit.HasTitle && normalizedTitle == null && hadTitleBefore)
                        {
                            clearedEnglishTitle = true;
                        }

                        LocaleAssetReader.TryGetEntry(updatedDoc, titleKey, out string? expectedTitle);
                        LocaleAssetReader.TryGetEntry(updatedDoc, descKey, out string? expectedDesc);
                        expectedLocales.Add(new ExpectedLocaleState(existingGroup.LocaleId, entryFullName, expectedTitle, expectedDesc));
                        modifiedLocaleIds.Add(existingGroup.LocaleId);
                    }
                    else
                    {
                        // 新建 .loc 严格限制在 12 种官方语言白名单内（W7.1）
                        if (!LocaleAssetReader.TryCreateOfficialDocument(requestedLocale, out LocaleAssetDocument? newDoc) || newDoc == null)
                        {
                            return new MapLocaleSaveResult(
                                MapLocaleSaveStatus.UnsupportedLocale, targetPath,
                                FailedLocaleId: requestedLocale,
                                SameDisplayNamePaths: sameNames);
                        }

                        // W7.2：新语言标题和描述皆为空时不创建
                        if (normalizedTitle == null && normalizedDesc == null)
                            continue;

                        if (normalizedTitle != null)
                            newDoc = LocaleAssetReader.WithKeyUpdated(newDoc, titleKey, normalizedTitle);
                        if (normalizedDesc != null)
                            newDoc = LocaleAssetReader.WithKeyUpdated(newDoc, descKey, normalizedDesc);

                        string newEntryName = $"{metaPrefix}_{newDoc.LocaleId}{CokPackageReader.LocaleExtension}";
                        string newCidName = newEntryName + CidSuffix;
                        if (allExistingNames.Contains(newEntryName) || pendingAddedNames.Contains(newEntryName)
                            || allExistingNames.Contains(newCidName) || pendingAddedNames.Contains(newCidName))
                        {
                            return new MapLocaleSaveResult(
                                MapLocaleSaveStatus.VerificationFailed, targetPath,
                                FailedLocaleId: newDoc.LocaleId,
                                Detail: $"entry name collision: {newEntryName}",
                                SameDisplayNamePaths: sameNames);
                        }

                        string newGuid = GenerateUniqueGuid(existingGuids);
                        addedEntries.Add((newEntryName, LocaleAssetReader.Write(newDoc)));
                        addedEntries.Add((newCidName, s_utf8NoBom.GetBytes(newGuid)));
                        pendingAddedNames.Add(newEntryName);
                        pendingAddedNames.Add(newCidName);
                        guidsToAppend.Add(newGuid);

                        expectedLocales.Add(new ExpectedLocaleState(newDoc.LocaleId, newEntryName, normalizedTitle, normalizedDesc));
                        modifiedLocaleIds.Add(newDoc.LocaleId);
                    }
                }

                // 若需登记新/孤立 GUID，对 .MapMetadata 做词法级局部修补（W7.3）
                if (guidsToAppend.Count > 0)
                {
                    string patchedJson = PatchLocaleAssetsJson(parsed.MetadataRawJson, guidsToAppend);
                    if (!string.Equals(patchedJson, parsed.MetadataRawJson, StringComparison.Ordinal))
                    {
                        byte[] encoded = EncodeUtf8WithOptionalBom(patchedJson, parsed.MetadataHasBom);
                        replacedEntries[parsed.MetadataEntry.FullName] = encoded;
                    }
                }

                if (replacedEntries.Count == 0 && addedEntries.Count == 0)
                    return new MapLocaleSaveResult(MapLocaleSaveStatus.NoChanges, targetPath, SameDisplayNamePaths: sameNames);

                // 写出临时包前再次轻检游戏是否已启动
                if (isGameRunning())
                    return new MapLocaleSaveResult(MapLocaleSaveStatus.GameRunning, targetPath, SameDisplayNamePaths: sameNames);

                // W8：可寻址 FileStream + leaveOpen: true + 全 Stored，释放 ZipArchive 后 Flush(true)
                using (var outStream = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    using (var outZip = new ZipArchive(outStream, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8))
                    {
                        byte[] copyBuffer = new byte[CopyBufferSize];
                        foreach (ZipArchiveEntry srcEntry in inZip.Entries)
                        {
                            bool isDirectory = srcEntry.FullName.EndsWith('/');
                            ZipArchiveEntry dstEntry = outZip.CreateEntry(srcEntry.FullName, CompressionLevel.NoCompression);
                            dstEntry.LastWriteTime = ClampDosTimestamp(srcEntry.LastWriteTime);

                            if (isDirectory)
                                continue;

                            if (replacedEntries.TryGetValue(srcEntry.FullName, out byte[]? newBytes))
                            {
                                using Stream dst = dstEntry.Open();
                                dst.Write(newBytes, 0, newBytes.Length);
                            }
                            else
                            {
                                using Stream src = srcEntry.Open();
                                using Stream dst = dstEntry.Open();
                                int read;
                                while ((read = src.Read(copyBuffer, 0, copyBuffer.Length)) > 0)
                                    dst.Write(copyBuffer, 0, read);

                                unchangedRecords.Add(new UnchangedEntryRecord(srcEntry.FullName, srcEntry.Length, srcEntry.Crc32));
                            }
                        }

                        foreach ((string fullName, byte[] bytes) in addedEntries)
                        {
                            ZipArchiveEntry dstEntry = outZip.CreateEntry(fullName, CompressionLevel.NoCompression);
                            dstEntry.LastWriteTime = FixedPackageTimestamp;
                            using Stream dst = dstEntry.Open();
                            dst.Write(bytes, 0, bytes.Length);
                        }
                    }

                    outStream.Flush(flushToDisk: true);
                }
            }

            // W8：替换前四项只读自检
            string? verifyError = VerifyWrittenPackage(tmpPath, displayName, unchangedRecords, expectedLocales);
            if (verifyError != null)
            {
                return new MapLocaleSaveResult(
                    MapLocaleSaveStatus.VerificationFailed,
                    targetPath,
                    Detail: verifyError,
                    SameDisplayNamePaths: sameNames);
            }

            // 替换前最后轻检游戏运行态
            if (isGameRunning())
                return new MapLocaleSaveResult(MapLocaleSaveStatus.GameRunning, targetPath, SameDisplayNamePaths: sameNames);

            // D7：File.Replace 留单份 . 前缀备份（不额外置 FileAttributes.Hidden），并处理 1177 中途失败恢复
            bool keepTempForRecovery = false;
            try
            {
                replaceAction(tmpPath, targetPath, backupPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                bool restored = false;
                string detail = ex.Message;
                if (!File.Exists(targetPath) && File.Exists(backupPath))
                {
                    try
                    {
                        File.Move(backupPath, targetPath, overwrite: false);
                        restored = true;
                    }
                    catch (Exception rbEx) when (rbEx is IOException or UnauthorizedAccessException or NotSupportedException)
                    {
                        keepTempForRecovery = File.Exists(tmpPath);
                        detail = $"{ex.Message} (restore failed: {rbEx.Message})";
                    }
                }
                else if (!File.Exists(targetPath))
                {
                    keepTempForRecovery = File.Exists(tmpPath);
                }

                return new MapLocaleSaveResult(
                    MapLocaleSaveStatus.IoError,
                    targetPath,
                    BackupPath: File.Exists(backupPath) ? backupPath : null,
                    TempPath: keepTempForRecovery ? tmpPath : null,
                    BackupRestoredAfterFailure: restored,
                    SameDisplayNamePaths: sameNames,
                    Detail: detail);
            }

            // D7 实测：ReplaceFileW 后 target 的 LastWriteTimeUtc 会变成 tmp 的时间，需显式恢复原值
            try
            {
                File.SetLastWriteTimeUtc(targetPath, origLastWriteUtc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 替换已成功，时间戳恢复失败不影响地图完整性
                _ = ex;
            }

            return new MapLocaleSaveResult(
                MapLocaleSaveStatus.Succeeded,
                targetPath,
                BackupPath: backupPath,
                ClearedEnglishTitle: clearedEnglishTitle,
                ModifiedLocales: modifiedLocaleIds,
                SameDisplayNamePaths: sameNames);
        }
        catch (InvalidDataException ex)
        {
            return new MapLocaleSaveResult(
                MapLocaleSaveStatus.InvalidSource,
                targetPath,
                SourceError: PackageSourceError.HasProblem,
                Detail: ex.Message,
                SameDisplayNamePaths: sameNames);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new MapLocaleSaveResult(
                MapLocaleSaveStatus.IoError,
                targetPath,
                Detail: ex.Message,
                SameDisplayNamePaths: sameNames);
        }
        finally
        {
            // 仅当原路径仍存在时清理临时文件；若发生极端 1177 且回滚失败则保留 tmp 供人工抢救
            if (File.Exists(tmpPath) && File.Exists(targetPath))
            {
                try
                {
                    File.Delete(tmpPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _ = ex;
                }
            }
        }
    }

    internal readonly record struct UnchangedEntryRecord(string FullName, long Length, uint Crc32);

    internal readonly record struct ExpectedLocaleState(string LocaleId, string EntryName, string? Title, string? Description);

    /// <summary>
    /// W8 四项只读自检：
    /// 1) <see cref="CokPackageReader.Read"/> 返回 <see cref="PackageProblem.None"/>；
    /// 2) 无大小写不敏感重名条目；
    /// 3) 全部非目录条目均为 <see cref="ZipCompressionMethod.Stored"/>；
    /// 4) 未改条目的数量、长度与 <c>Crc32</c> 全部一致，目标语言标题与描述回读一致。
    /// 通过返回 <c>null</c>，失败返回错误说明。
    /// </summary>
    internal static string? VerifyWrittenPackage(
        string packagePath,
        string displayName,
        IReadOnlyList<UnchangedEntryRecord> expectedUnchanged,
        IReadOnlyList<ExpectedLocaleState> expectedLocales)
    {
        CokPackageInfo info = CokPackageReader.Read(packagePath, PackageFolder.Maps);
        if (info.Problem != PackageProblem.None || info.Kind != PackageKind.Map || info.Map == null)
            return $"CokPackageReader check failed: {info.Problem} ({info.ProblemDetail})";

        string titleKey = BuildTitleKey(displayName);
        string descKey = BuildDescriptionKey(displayName);

        using FileStream fs = CokPackageReader.OpenRead(packagePath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);

        var byName = new Dictionary<string, ZipArchiveEntry>(zip.Entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (!byName.TryAdd(entry.FullName, entry))
                return $"duplicate entry (case-insensitive): {entry.FullName}";

            if (!entry.FullName.EndsWith('/') && entry.CompressionMethod != ZipCompressionMethod.Stored)
                return $"entry is not Stored: {entry.FullName} ({entry.CompressionMethod})";
        }

        int matchedUnchanged = 0;
        foreach (UnchangedEntryRecord expected in expectedUnchanged)
        {
            if (!byName.TryGetValue(expected.FullName, out ZipArchiveEntry? actual))
                return $"missing unchanged entry: {expected.FullName}";
            if (actual.Length != expected.Length)
                return $"unchanged entry length mismatch: {expected.FullName} ({actual.Length} != {expected.Length})";
            if (actual.Crc32 != expected.Crc32)
                return $"unchanged entry CRC32 mismatch: {expected.FullName} (0x{actual.Crc32:X8} != 0x{expected.Crc32:X8})";
            matchedUnchanged++;
        }

        if (matchedUnchanged != expectedUnchanged.Count)
            return $"unchanged entry count mismatch: {matchedUnchanged} != {expectedUnchanged.Count}";

        foreach (ExpectedLocaleState expected in expectedLocales)
        {
            if (!byName.TryGetValue(expected.EntryName, out ZipArchiveEntry? locEntry))
                return $"missing written locale entry: {expected.EntryName}";

            byte[] bytes = ReadEntryAll(locEntry, MaxSmallEntryBytes);
            LocaleAssetReadResult strict = LocaleAssetReader.TryReadStrict(bytes);
            if (!strict.IsSuccess || strict.Document == null)
                return $"strict locale readback failed for {expected.EntryName}: {strict.Error}";

            LocaleAssetReader.TryGetEntry(strict.Document, titleKey, out string? actualTitle);
            LocaleAssetReader.TryGetEntry(strict.Document, descKey, out string? actualDesc);
            if (!string.Equals(actualTitle, expected.Title, StringComparison.Ordinal))
                return $"locale title mismatch for {expected.LocaleId}";
            if (!string.Equals(actualDesc, expected.Description, StringComparison.Ordinal))
                return $"locale description mismatch for {expected.LocaleId}";

            info.Map.Titles.TryGetValue(expected.LocaleId, out string? readerTitle);
            info.Map.Descriptions.TryGetValue(expected.LocaleId, out string? readerDesc);
            if (!string.Equals(readerTitle, expected.Title, StringComparison.Ordinal))
                return $"metadata title readback mismatch for {expected.LocaleId}";
            if (!string.Equals(readerDesc, expected.Description, StringComparison.Ordinal))
                return $"metadata description readback mismatch for {expected.LocaleId}";
        }

        return null;
    }

    /// <summary>
    /// 词法级局部修补 <c>.MapMetadata</c> JSON 根对象（<c>depth == 1</c>）的 <c>"localeAssets"</c> 字段（契约 W7.3）。
    /// 覆盖多行数组、单行数组、空数组 <c>[]</c>、<c>null</c>、键缺失 5 种形态，大小写不敏感去重，
    /// 原样保留 <c>NaN</c>/<c>Infinity</c>、注释、尾随逗号、缩进与换行风格，绝不整篇重新序列化。
    /// </summary>
    internal static string PatchLocaleAssetsJson(string rawJson, IReadOnlyList<string> guidsToAppend)
    {
        ArgumentNullException.ThrowIfNull(rawJson);
        ArgumentNullException.ThrowIfNull(guidsToAppend);

        // 先对输入列表做大小写不敏感去重
        var uniqueNew = new List<string>(guidsToAppend.Count);
        var seenInput = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in guidsToAppend)
        {
            string normalized = CokPackageReader.NormalizeGuid(raw)
                                ?? throw new ArgumentException($"invalid guid: {raw}", nameof(guidsToAppend));
            if (seenInput.Add(normalized))
                uniqueNew.Add(normalized);
        }

        if (uniqueNew.Count == 0)
            return rawJson;

        string eol = rawJson.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        bool rootMultiline = rawJson.Contains('\n');

        int pos = 0;
        SkipTrivia(rawJson, ref pos);
        if (pos >= rawJson.Length || rawJson[pos] != '{')
            throw new InvalidDataException("metadata JSON root is not an object");

        int rootOpen = pos;
        pos++;

        int? localeKeyStart = null;
        int? localeValStart = null;
        int? localeValEnd = null;
        bool hasColonSpace = false;
        int? firstPropStart = null;
        int? lastPropValEnd = null;
        int rootClose = -1;

        while (pos < rawJson.Length)
        {
            SkipTrivia(rawJson, ref pos);
            if (pos >= rawJson.Length)
                throw new InvalidDataException("unterminated root JSON object");

            if (rawJson[pos] == '}')
            {
                rootClose = pos;
                break;
            }

            if (rawJson[pos] != '"')
                throw new InvalidDataException($"expected property name at offset {pos}");

            int keyStart = pos;
            string key = ReadJsonString(rawJson, ref pos);
            firstPropStart ??= keyStart;

            SkipTrivia(rawJson, ref pos);
            if (pos >= rawJson.Length || rawJson[pos] != ':')
                throw new InvalidDataException($"expected ':' after property '{key}'");
            int colonPos = pos;
            pos++;
            SkipTrivia(rawJson, ref pos);
            if (pos > colonPos + 1 && rawJson[colonPos + 1] == ' ')
                hasColonSpace = true;

            int valStart = pos;
            SkipJsonValue(rawJson, ref pos);
            int valEnd = pos;
            lastPropValEnd = valEnd;

            if (string.Equals(key, "localeAssets", StringComparison.Ordinal))
            {
                if (localeValStart.HasValue)
                    throw new InvalidDataException("duplicate root 'localeAssets' property");
                localeKeyStart = keyStart;
                localeValStart = valStart;
                localeValEnd = valEnd;
            }

            SkipTrivia(rawJson, ref pos);
            if (pos < rawJson.Length && rawJson[pos] == ',')
                pos++;
        }

        if (rootClose < 0)
            throw new InvalidDataException("unterminated root JSON object");

        string patched;
        if (localeValStart.HasValue && localeValEnd.HasValue && localeKeyStart.HasValue)
        {
            int vs = localeValStart.Value;
            int ve = localeValEnd.Value;
            string valSlice = rawJson[vs..ve];
            string propIndent = GetLineIndent(rawJson, localeKeyStart.Value, "    ");

            if (valSlice.StartsWith('['))
            {
                patched = PatchExistingArray(rawJson, vs, ve, propIndent, eol, rootMultiline, hasColonSpace, uniqueNew);
            }
            else if (string.Equals(valSlice, "null", StringComparison.Ordinal))
            {
                string replacement = FormatNewArray(uniqueNew, propIndent, eol, rootMultiline, hasColonSpace);
                patched = string.Concat(rawJson.AsSpan(0, vs), replacement, rawJson.AsSpan(ve));
            }
            else
            {
                throw new InvalidDataException($"unsupported 'localeAssets' value kind starting with '{valSlice[0]}'");
            }
        }
        else
        {
            // 形态 5：键缺失，在根对象闭合 '}' 前插入
            string colonSep = hasColonSpace || rootMultiline ? ": " : ":";
            if (!lastPropValEnd.HasValue)
            {
                // 空对象 {}
                if (rootMultiline)
                {
                    string propIndent = "    ";
                    string arr = FormatNewArray(uniqueNew, propIndent, eol, multiline: true, hasColonSpace: true);
                    string insert = $"{eol}{propIndent}\"localeAssets\"{colonSep}{arr}{eol}{GetLineIndent(rawJson, rootClose, string.Empty)}";
                    patched = string.Concat(rawJson.AsSpan(0, rootOpen + 1), insert, rawJson.AsSpan(rootClose));
                }
                else
                {
                    string arr = FormatNewArray(uniqueNew, string.Empty, eol, multiline: false, hasColonSpace: false);
                    patched = string.Concat(rawJson.AsSpan(0, rootOpen + 1), $"\"localeAssets\":{arr}", rawJson.AsSpan(rootClose));
                }
            }
            else
            {
                string propIndent = GetLineIndent(rawJson, firstPropStart!.Value, "    ");
                int commaAfter = FindTrailingComma(rawJson, lastPropValEnd.Value, rootClose);
                int insertAt = commaAfter >= 0 ? commaAfter + 1 : lastPropValEnd.Value;
                string leadingComma = commaAfter >= 0 ? string.Empty : ",";

                if (rootMultiline)
                {
                    string arr = FormatNewArray(uniqueNew, propIndent, eol, multiline: true, hasColonSpace: true);
                    string insert = $"{leadingComma}{eol}{propIndent}\"localeAssets\"{colonSep}{arr}";
                    patched = string.Concat(rawJson.AsSpan(0, insertAt), insert, rawJson.AsSpan(insertAt));
                }
                else
                {
                    string itemSep = hasColonSpace ? " " : string.Empty;
                    string arr = FormatNewArray(uniqueNew, string.Empty, eol, multiline: false, hasColonSpace);
                    string insert = $"{leadingComma}{itemSep}\"localeAssets\"{colonSep}{arr}";
                    patched = string.Concat(rawJson.AsSpan(0, insertAt), insert, rawJson.AsSpan(insertAt));
                }
            }
        }

        // 修补后做一次只读语法与包含校验，防止任何词法边界 bug 写出坏 JSON
        using JsonDocument checkDoc = JsonDocument.Parse(CokPackageReader.SanitizeNonFiniteNumbers(patched), s_jsonOptions);
        if (!checkDoc.RootElement.TryGetProperty("localeAssets", out JsonElement arrElem) || arrElem.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("patched metadata missing localeAssets array");

        var verified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement item in arrElem.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s)
                verified.Add(s);
        }

        foreach (string expectedGuid in uniqueNew)
        {
            if (!verified.Contains(expectedGuid))
                throw new InvalidDataException($"patched metadata missing guid: {expectedGuid}");
        }

        return patched;
    }

    private static string PatchExistingArray(
        string rawJson,
        int arrayStart,
        int arrayEnd,
        string propIndent,
        string eol,
        bool rootMultiline,
        bool hasColonSpace,
        List<string> uniqueNew)
    {
        int closeBracket = arrayEnd - 1;
        int pos = arrayStart + 1;
        var existingGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int elementCount = 0;
        int lastElemStart = -1;
        int lastElemEnd = -1;
        bool hasSpaceAfterComma = false;

        while (pos < closeBracket)
        {
            SkipTrivia(rawJson, ref pos);
            if (pos >= closeBracket)
                break;

            int elemStart = pos;
            if (rawJson[pos] == '"')
            {
                string val = ReadJsonString(rawJson, ref pos);
                if (CokPackageReader.NormalizeGuid(val) is { } norm)
                    existingGuids.Add(norm);
                else
                    existingGuids.Add(val);
            }
            else
            {
                SkipJsonValue(rawJson, ref pos);
            }

            lastElemStart = elemStart;
            lastElemEnd = pos;
            elementCount++;

            SkipTrivia(rawJson, ref pos);
            if (pos < closeBracket && rawJson[pos] == ',')
            {
                if (pos + 1 < closeBracket && rawJson[pos + 1] == ' ')
                    hasSpaceAfterComma = true;
                pos++;
            }
        }

        var toAdd = uniqueNew.Where(g => !existingGuids.Contains(g)).ToList();
        if (toAdd.Count == 0)
            return rawJson;

        string slice = rawJson[arrayStart..arrayEnd];
        bool arrayMultiline = slice.Contains('\n');

        // 形态 3：空数组 [] 或 [\r\n    ]
        if (elementCount == 0)
        {
            bool useMultiline = arrayMultiline || rootMultiline;
            string replacement = FormatNewArray(toAdd, propIndent, eol, useMultiline, hasColonSpace);
            return string.Concat(rawJson.AsSpan(0, arrayStart), replacement, rawJson.AsSpan(arrayEnd));
        }

        int trailingComma = FindTrailingComma(rawJson, lastElemEnd, closeBracket);
        int insertAt = trailingComma >= 0 ? trailingComma + 1 : lastElemEnd;
        string firstComma = trailingComma >= 0 ? string.Empty : ",";

        // 形态 1：多行非空数组
        if (arrayMultiline)
        {
            string elemIndent = GetLineIndent(rawJson, lastElemStart, propIndent + "    ");
            var sb = new StringBuilder();
            sb.Append(firstComma);
            for (int i = 0; i < toAdd.Count; i++)
            {
                sb.Append(eol).Append(elemIndent).Append('"').Append(toAdd[i]).Append('"');
                if (i + 1 < toAdd.Count || trailingComma >= 0)
                    sb.Append(',');
            }

            return string.Concat(rawJson.AsSpan(0, insertAt), sb.ToString(), rawJson.AsSpan(insertAt));
        }

        // 形态 2：单行非空数组
        string sep = (hasSpaceAfterComma || (elementCount == 1 && hasColonSpace)) ? ", " : ",";
        var inline = new StringBuilder();
        if (trailingComma >= 0)
        {
            if (hasSpaceAfterComma || hasColonSpace)
                inline.Append(' ');
            inline.Append(string.Join(sep, toAdd.Select(g => $"\"{g}\"")));
            inline.Append(',');
        }
        else
        {
            foreach (string g in toAdd)
                inline.Append(sep).Append('"').Append(g).Append('"');
        }

        return string.Concat(rawJson.AsSpan(0, insertAt), inline.ToString(), rawJson.AsSpan(insertAt));
    }

    private static string FormatNewArray(
        IReadOnlyList<string> guids,
        string propIndent,
        string eol,
        bool multiline,
        bool hasColonSpace)
    {
        if (!multiline)
        {
            string sep = hasColonSpace ? ", " : ",";
            return "[" + string.Join(sep, guids.Select(g => $"\"{g}\"")) + "]";
        }

        string elemIndent = propIndent + "    ";
        var sb = new StringBuilder();
        sb.Append('[').Append(eol);
        for (int i = 0; i < guids.Count; i++)
        {
            sb.Append(elemIndent).Append('"').Append(guids[i]).Append('"');
            if (i + 1 < guids.Count)
                sb.Append(',');
            sb.Append(eol);
        }

        sb.Append(propIndent).Append(']');
        return sb.ToString();
    }

    private static int FindTrailingComma(string s, int fromExclusiveEnd, int limit)
    {
        int i = fromExclusiveEnd;
        SkipTrivia(s, ref i);
        return i < limit && s[i] == ',' ? i : -1;
    }

    private static string GetLineIndent(string s, int offset, string fallback)
    {
        int lineStart = offset;
        while (lineStart > 0 && s[lineStart - 1] != '\n' && s[lineStart - 1] != '\r')
            lineStart--;

        int indentEnd = lineStart;
        while (indentEnd < offset && (s[indentEnd] == ' ' || s[indentEnd] == '\t'))
            indentEnd++;

        return indentEnd == offset ? s[lineStart..indentEnd] : fallback;
    }

    private static void SkipTrivia(string s, ref int i)
    {
        while (i < s.Length)
        {
            char c = s[i];
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                i++;
                continue;
            }

            if (c == '/' && i + 1 < s.Length)
            {
                if (s[i + 1] == '/')
                {
                    i += 2;
                    while (i < s.Length && s[i] != '\n')
                        i++;
                    continue;
                }

                if (s[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < s.Length && !(s[i] == '*' && s[i + 1] == '/'))
                        i++;
                    if (i + 1 >= s.Length)
                        throw new InvalidDataException("unterminated block comment in metadata JSON");
                    i += 2;
                    continue;
                }
            }

            break;
        }
    }

    private static string ReadJsonString(string s, ref int i)
    {
        int start = i;
        if (i >= s.Length || s[i] != '"')
            throw new InvalidDataException($"expected '\"' at offset {i}");

        i++;
        while (i < s.Length)
        {
            char c = s[i++];
            if (c == '\\')
            {
                if (i >= s.Length)
                    throw new InvalidDataException("unterminated escape sequence in metadata JSON");
                i++;
            }
            else if (c == '"')
            {
                using JsonDocument tokenDoc = JsonDocument.Parse(s[start..i]);
                return tokenDoc.RootElement.GetString() ?? string.Empty;
            }
        }

        throw new InvalidDataException("unterminated JSON string");
    }

    private static void SkipJsonValue(string s, ref int i)
    {
        if (i >= s.Length)
            throw new InvalidDataException("unexpected end of JSON value");

        char c = s[i];
        if (c == '"')
        {
            _ = ReadJsonString(s, ref i);
            return;
        }

        if (c is '{' or '[')
        {
            char close = c == '{' ? '}' : ']';
            int depth = 1;
            i++;
            while (i < s.Length && depth > 0)
            {
                SkipTrivia(s, ref i);
                if (i >= s.Length)
                    break;

                char ch = s[i];
                if (ch == '"')
                {
                    _ = ReadJsonString(s, ref i);
                    continue;
                }

                if (ch == c)
                    depth++;
                else if (ch == close)
                    depth--;
                i++;
            }

            if (depth != 0)
                throw new InvalidDataException($"unterminated '{c}' in metadata JSON");
            return;
        }

        // 数字、true、false、null、NaN、Infinity、-Infinity、+Infinity
        int start = i;
        while (i < s.Length)
        {
            char ch = s[i];
            if (ch is ',' or '}' or ']' or ' ' or '\t' or '\r' or '\n' or '/')
                break;
            i++;
        }

        if (i == start)
            throw new InvalidDataException($"unexpected token '{c}' at offset {i}");
    }

    private sealed record LocaleCandidate(
        ZipArchiveEntry Entry,
        byte[] RawBytes,
        string LocaleId,
        string? Guid,
        bool HasCid,
        bool IsReferenced,
        LocaleAssetDocument? StrictDoc,
        LocaleAssetReadError StrictError,
        string? StrictDetail,
        string? Title,
        string? Description,
        string? LocalizedName);

    private sealed record LocaleGroup(
        string LocaleId,
        LocaleCandidate Primary,
        bool HasDuplicates);

    private sealed record ParsedMapPackage(
        ZipArchiveEntry? MetadataEntry,
        string? MetadataRawJson,
        bool MetadataHasBom,
        string? MetadataError,
        string? DisplayName,
        IReadOnlyList<string> ReferencedGuids,
        IReadOnlyList<LocaleGroup> LocaleGroups);

    private static ParsedMapPackage InspectArchive(ZipArchive zip)
    {
        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in zip.Entries)
            byName.TryAdd(entry.FullName, entry);

        ZipArchiveEntry? metaEntry = null;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (!IsStoredAsset(entry) || !ReferenceEquals(byName[entry.FullName], entry))
                continue;
            if (string.Equals(Path.GetExtension(entry.FullName), CokPackageReader.MapMetadataExtension, StringComparison.OrdinalIgnoreCase))
            {
                metaEntry = entry;
                break;
            }
        }

        if (metaEntry == null)
            return new ParsedMapPackage(null, null, false, "missing .MapMetadata", null, [], []);

        byte[] metaBytes = ReadEntryAll(metaEntry, MaxSmallEntryBytes);
        bool hasBom = metaBytes.Length >= 3 && metaBytes[0] == 0xEF && metaBytes[1] == 0xBB && metaBytes[2] == 0xBF;
        string rawJson;
        try
        {
            rawJson = hasBom
                ? s_utf8Strict.GetString(metaBytes, 3, metaBytes.Length - 3)
                : s_utf8Strict.GetString(metaBytes);
        }
        catch (DecoderFallbackException ex)
        {
            return new ParsedMapPackage(metaEntry, null, hasBom, $"invalid UTF-8 in .MapMetadata: {ex.Message}", null, [], []);
        }

        string? displayName;
        var referencedGuids = new List<string>();
        var referencedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(CokPackageReader.SanitizeNonFiniteNumbers(rawJson), s_jsonOptions);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new ParsedMapPackage(metaEntry, rawJson, hasBom, "metadata is not a JSON object", null, [], []);

            displayName = root.TryGetProperty("displayName", out JsonElement dn) && dn.ValueKind == JsonValueKind.String
                ? dn.GetString()
                : null;

            if (root.TryGetProperty("localeAssets", out JsonElement la) && la.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in la.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && CokPackageReader.NormalizeGuid(item.GetString()) is { } norm)
                    {
                        if (referencedSet.Add(norm))
                            referencedGuids.Add(norm);
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            return new ParsedMapPackage(metaEntry, rawJson, hasBom, ex.Message, null, [], []);
        }

        string? titleKey = string.IsNullOrEmpty(displayName) ? null : BuildTitleKey(displayName);
        string? descKey = string.IsNullOrEmpty(displayName) ? null : BuildDescriptionKey(displayName);

        var candidates = new List<LocaleCandidate>();
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (!IsStoredAsset(entry) || !ReferenceEquals(byName[entry.FullName], entry))
                continue;
            if (!string.Equals(Path.GetExtension(entry.FullName), CokPackageReader.LocaleExtension, StringComparison.OrdinalIgnoreCase))
                continue;
            if (entry.Length > MaxSmallEntryBytes)
                continue;

            byte[] bytes = ReadEntryAll(entry, MaxSmallEntryBytes);
            bool hasCid = byName.TryGetValue(entry.FullName + CidSuffix, out ZipArchiveEntry? cidEntry);
            string? guid = cidEntry != null ? ReadCidGuid(cidEntry) : null;
            bool isReferenced = guid != null && referencedSet.Contains(guid);

            LocaleAssetReadResult strict = LocaleAssetReader.TryReadStrict(bytes);
            if (strict.IsSuccess && strict.Document != null)
            {
                string? title = null;
                string? desc = null;
                if (titleKey != null)
                    LocaleAssetReader.TryGetEntry(strict.Document, titleKey, out title);
                if (descKey != null)
                    LocaleAssetReader.TryGetEntry(strict.Document, descKey, out desc);

                candidates.Add(new LocaleCandidate(
                    entry, bytes, strict.Document.LocaleId, guid, hasCid, isReferenced,
                    strict.Document, LocaleAssetReadError.None, null, title, desc, strict.Document.LocalizedName));
                continue;
            }

            // 异常 .loc：尝试宽容读取仅用于只读展示
            LocaleAssetData? lenient = LocaleAssetReader.TryRead(bytes);
            if (lenient != null && !string.IsNullOrWhiteSpace(lenient.LocaleId))
            {
                string? title = titleKey != null && lenient.Entries.TryGetValue(titleKey, out string? t) ? t : null;
                string? desc = descKey != null && lenient.Entries.TryGetValue(descKey, out string? d) ? d : null;
                candidates.Add(new LocaleCandidate(
                    entry, bytes, lenient.LocaleId, guid, hasCid, isReferenced,
                    null, strict.Error, strict.Detail, title, desc, null));
            }
        }

        var groups = candidates
            .GroupBy(c => c.LocaleId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                List<LocaleCandidate> list = g.ToList();
                LocaleCandidate primary = list.FirstOrDefault(c => c.IsReferenced) ?? list[0];
                return new LocaleGroup(primary.LocaleId, primary, HasDuplicates: list.Count > 1);
            })
            .ToList();

        return new ParsedMapPackage(metaEntry, rawJson, hasBom, null, displayName, referencedGuids, groups);
    }

    private static string BuildTitleKey(string displayName) => "Maps.MAP_TITLE[" + displayName + "]";

    private static string BuildDescriptionKey(string displayName) => "Maps.MAP_DESCRIPTION[" + displayName + "]";

    /// <summary>标题写入前的规范化：纯空白返回 <c>null</c>（删键）；换行统一为 <c>\n</c> 后去掉首尾空白。</summary>
    public static string? NormalizeTitleForWrite(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : NormalizeLineEndings(raw).Trim();

    /// <summary>
    /// 描述写入前的规范化：纯空白返回 <c>null</c>（删键）；CRLF 与单独的 CR 统一为 <c>\n</c>，
    /// 避免 WPF 多行输入框回车产生的 <c>\r\n</c> 原样写进游戏文案。
    /// </summary>
    public static string? NormalizeDescriptionForWrite(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : NormalizeLineEndings(raw);

    private static string NormalizeLineEndings(string text) =>
        text.Contains('\r') ? text.Replace("\r\n", "\n").Replace('\r', '\n') : text;

    private static string GenerateUniqueGuid(HashSet<string> usedGuids)
    {
        while (true)
        {
            string candidate = Guid.NewGuid().ToString("N");
            if (usedGuids.Add(candidate))
                return candidate;
        }
    }

    private static byte[] EncodeUtf8WithOptionalBom(string text, bool includeBom)
    {
        byte[] body = s_utf8Strict.GetBytes(text);
        if (!includeBom)
            return body;

        byte[] result = new byte[3 + body.Length];
        result[0] = 0xEF;
        result[1] = 0xBB;
        result[2] = 0xBF;
        Buffer.BlockCopy(body, 0, result, 3, body.Length);
        return result;
    }

    private static DateTimeOffset ClampDosTimestamp(DateTimeOffset timestamp) =>
        timestamp.Year is >= 1980 and <= 2107 ? timestamp : FixedPackageTimestamp;

    private static bool IsStoredAsset(ZipArchiveEntry entry) =>
        entry.CompressionMethod == ZipCompressionMethod.Stored
        && !entry.IsEncrypted
        && entry.FullName.Length > 0
        && !entry.FullName.EndsWith('/')
        && !entry.FullName.EndsWith(CidSuffix, StringComparison.OrdinalIgnoreCase);

    private static string? ReadCidGuid(ZipArchiveEntry cidEntry)
    {
        if (cidEntry.Length > 1024)
            return null;
        try
        {
            byte[] bytes = ReadEntryAll(cidEntry, 1024);
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return CokPackageReader.NormalizeGuid(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return null;
        }
    }

    private static byte[] ReadEntryAll(ZipArchiveEntry entry, long maxBytes)
    {
        if (entry.Length > maxBytes)
            throw new InvalidDataException($"entry too large: {entry.FullName} ({entry.Length} bytes)");

        int capacity = (int)Math.Min(Math.Max(entry.Length, 0), 64 * 1024);
        using var ms = new MemoryStream(capacity);
        using Stream stream = entry.Open();
        byte[] buffer = new byte[16 * 1024];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"entry too large: {entry.FullName} (exceeded {maxBytes} bytes)");
            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static MapLocaleSaveResult SourceFail(string path, PackageSourceError error, string? detail = null) =>
        new(MapLocaleSaveStatus.InvalidSource, path, SourceError: error, Detail: detail);
}
