using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security;
using System.Security.Cryptography;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Paths;

namespace MapExTools.Core.Integrity;

/// <summary>
/// 独立按需模组完整性扫描协调器：
/// 仅只读读取用户数据目录（<c>UserData</c>）下的已启用播放集与本地 <c>Mods/</c> 模组 DLL，绝不访问游戏安装目录；
/// 逐包执行流式读头分流、静态保留名与 <c>0Harmony.dll</c> 伪装拦截、独立 <c>0Harmony</c> 2.2.2 官方 SHA-256 防伪（免扫内部）、
/// 逐文件本地覆盖判定以及限流并发字节码深扫。
/// </summary>
public static class ModIntegrityScanner
{
    /// <summary>执行完整播放集的独立按需模组完整性扫描（仅只读用户配置目录下的模组 DLL）。</summary>
    public static ModIntegrityReport Scan(
        UserDataPaths paths,
        string? targetPlaysetId = null,
        ConcurrentDictionary<AssemblyFileFingerprint, AssemblyIntegrityResult>? cache = null,
        IProgress<IntegrityScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        cancellationToken.ThrowIfCancellationRequested();

        var sw = Stopwatch.StartNew();

        PlaysetModScanner.DiscoveredEnabledPackages discovered = PlaysetModScanner.DiscoverEnabledPackages(paths, targetPlaysetId);

        var findingsByPkg = new ConcurrentDictionary<string, ConcurrentBag<IntegrityFinding>>(StringComparer.Ordinal);
        var fileHasEarlyCaution = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<CandidateAssembly>();
        var unreadableEntries = new List<UnreadableRecord>();

        int scannedDllCount = 0;

        // === 1. 逐包枚举全部 .dll（不做任何按文件名预跳过），流式读头分流 + 全量规则 ⑥ 伪装 + 独立 0Harmony 2.2.2 防伪 ===
        foreach (EnabledModPackage pkg in discovered.Packages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (pkg.IsPendingCloudDownload || string.IsNullOrEmpty(pkg.DirectoryPath))
                continue;

            IReadOnlyList<string> dllFiles = discovered.LocalPackageDlls.TryGetValue(pkg.PackageKey, out List<string>? preCollected)
                ? preCollected
                : UserDataFiles.Enumerate(pkg.DirectoryPath, [".dll"]);

            foreach (string dllPath in dllFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                scannedDllCount++;

                string fileName = Path.GetFileName(dllPath);
                HeaderTriageResult triage = TriageDllHeader(dllPath, fileName);

                switch (triage.Kind)
                {
                    case TriageKind.Unreadable:
                        unreadableEntries.Add(new UnreadableRecord(
                            dllPath,
                            fileName,
                            pkg,
                            triage.UnreadableKind,
                            triage.ErrorMessage));
                        continue;

                    case TriageKind.Native:
                        if (triage.NativeSignals is { Count: > 0 })
                        {
                            ConcurrentBag<IntegrityFinding> bag = GetPkgBag(findingsByPkg, pkg.PackageKey);
                            foreach (AssemblyIntegritySignal sig in triage.NativeSignals)
                                bag.Add(sig.ToFinding());
                        }

                        continue;

                    case TriageKind.Managed:
                        break;
                }

                ManagedHeaderInfo header = triage.ManagedHeader!;

                // 规则 ⑥：文件名伪装、0Harmony.dll 文件名伪装、Burst 后缀与 IMod 冒用保留名全量拦截（不受落选剪枝影响）
                if (PlaysetModScanner.IsBurstNativeLibrary(fileName))
                {
                    GetPkgBag(findingsByPkg, pkg.PackageKey).Add(new IntegrityFinding(
                        IntegrityFindingKind.IdentityMasquerade,
                        IntegritySeverity.Caution,
                        SubKind: "BurstSuffix",
                        Arg0: fileName,
                        Arg1: header.AssemblyName));
                    fileHasEarlyCaution.Add(dllPath);
                }
                else
                {
                    string bareFileName = Path.GetFileNameWithoutExtension(fileName);
                    if (string.Equals(bareFileName, "0Harmony", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(header.AssemblyName, "0Harmony", StringComparison.OrdinalIgnoreCase))
                    {
                        GetPkgBag(findingsByPkg, pkg.PackageKey).Add(new IntegrityFinding(
                            IntegrityFindingKind.IdentityMasquerade,
                            IntegritySeverity.Caution,
                            SubKind: "HarmonyFileName",
                            Arg0: fileName,
                            Arg1: header.AssemblyName));
                        fileHasEarlyCaution.Add(dllPath);
                    }
                    else if (AssemblyIntegrityScanner.IsReservedMasqueradeAssemblyName(bareFileName) &&
                             !string.Equals(bareFileName, header.AssemblyName, StringComparison.OrdinalIgnoreCase))
                    {
                        GetPkgBag(findingsByPkg, pkg.PackageKey).Add(new IntegrityFinding(
                            IntegrityFindingKind.IdentityMasquerade,
                            IntegritySeverity.Caution,
                            SubKind: "BuiltInFileName",
                            Arg0: fileName,
                            Arg1: header.AssemblyName));
                        fileHasEarlyCaution.Add(dllPath);
                    }
                }

                if (header.ImplementsIMod && AssemblyIntegrityScanner.IsReservedMasqueradeAssemblyName(header.AssemblyName))
                {
                    GetPkgBag(findingsByPkg, pkg.PackageKey).Add(new IntegrityFinding(
                        IntegrityFindingKind.IdentityMasquerade,
                        IntegritySeverity.Caution,
                        SubKind: "AssemblyName",
                        Arg0: fileName,
                        Arg1: header.AssemblyName));
                    fileHasEarlyCaution.Add(dllPath);
                }

                // 独立 0Harmony（非 IMod）：按 CS2 通用 2.2.2 + 4 官方 .NET Framework SHA-256 防伪校验并免扫内部 IL
                bool skipDeepInspect = false;
                if (!header.ImplementsIMod && string.Equals(header.AssemblyName, "0Harmony", StringComparison.OrdinalIgnoreCase))
                {
                    if (AssemblyIntegrityScanner.EvaluateStandaloneHarmony(
                            fileName,
                            header.AssemblyVersion,
                            header.AssemblyProduct,
                            header.Sha256Hex ?? string.Empty) is { } harmonySig)
                    {
                        GetPkgBag(findingsByPkg, pkg.PackageKey).Add(harmonySig.ToFinding());
                        fileHasEarlyCaution.Add(dllPath);
                    }

                    skipDeepInspect = true;
                }

                candidates.Add(new CandidateAssembly(
                    dllPath,
                    header.AssemblyName,
                    header.AssemblyVersion,
                    pkg,
                    header.ImplementsIMod,
                    skipDeepInspect));

                if (pkg.DisplayVersion == null && header.ImplementsIMod)
                    pkg.DisplayVersion = PlaysetModScanner.FormatAssemblyVersion(header.AssemblyVersion);
            }

            if (pkg.DisplayVersion == null)
            {
                CandidateAssembly? first = candidates.FirstOrDefault(c => ReferenceEquals(c.Package, pkg));
                if (first != null)
                    pkg.DisplayVersion = PlaysetModScanner.FormatAssemblyVersion(first.AssemblyVersion);
            }
        }

        // === 2. 计算本地覆盖关系（仅供 Step 3 不可读条目降级判定；Step 4 不跳过被覆盖的订阅副本） ===
        var winningCountByPkg = new Dictionary<string, int>(StringComparer.Ordinal);
        var localWinningAsmNamesByPkg = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var localIModWinnersOverPkg = new Dictionary<string, List<EnabledModPackage>>(StringComparer.Ordinal);

        foreach (IGrouping<string, CandidateAssembly> group in candidates.GroupBy(c => c.AssemblyName, StringComparer.OrdinalIgnoreCase))
        {
            CandidateAssembly winner = group
                .OrderByDescending(c => c.Package.Source == ModInstallSource.UserMods)
                .ThenByDescending(c => c.AssemblyVersion)
                .ThenBy(c => c.FilePath, StringComparer.OrdinalIgnoreCase)
                .First();

            winningCountByPkg[winner.Package.PackageKey] = winningCountByPkg.GetValueOrDefault(winner.Package.PackageKey) + 1;

            if (winner.Package.Source == ModInstallSource.UserMods)
            {
                if (!localWinningAsmNamesByPkg.TryGetValue(winner.Package.PackageKey, out HashSet<string>? winNames))
                {
                    winNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    localWinningAsmNamesByPkg[winner.Package.PackageKey] = winNames;
                }

                winNames.Add(winner.AssemblyName);

                foreach (CandidateAssembly loser in group)
                {
                    if (ReferenceEquals(loser, winner) || loser.Package.Source == ModInstallSource.UserMods || !loser.ImplementsIMod)
                        continue;

                    if (!localIModWinnersOverPkg.TryGetValue(loser.Package.PackageKey, out List<EnabledModPackage>? list))
                    {
                        list = [];
                        localIModWinnersOverPkg[loser.Package.PackageKey] = list;
                    }

                    if (!list.Any(p => p.PackageKey == winner.Package.PackageKey))
                        list.Add(winner.Package);
                }
            }
        }

        // === 3. 逐文件处理不可读条目与本地同名副本覆盖降级 ===
        foreach (UnreadableRecord u in unreadableEntries)
        {
            ConcurrentBag<IntegrityFinding> bag = GetPkgBag(findingsByPkg, u.Package.PackageKey);

            if (u.Kind == IntegrityUnreadableKind.NotPortableExecutable)
            {
                bag.Add(new IntegrityFinding(
                    IntegrityFindingKind.UnreadableAssembly,
                    IntegritySeverity.Info,
                    SubKind: "NotPortableExecutable",
                    Arg0: u.FileName,
                    Arg1: null));
                continue;
            }

            string? overridingLocalName = TryFindOverridingLocalPackageName(
                u,
                winningCountByPkg,
                localIModWinnersOverPkg,
                discovered.LocalPackageDlls,
                localWinningAsmNamesByPkg);

            if (overridingLocalName != null)
            {
                bag.Add(new IntegrityFinding(
                    IntegrityFindingKind.UnreadableAssembly,
                    IntegritySeverity.Info,
                    SubKind: "OverriddenByLocal",
                    Arg0: u.FileName,
                    Arg1: overridingLocalName));
            }
            else
            {
                bag.Add(new IntegrityFinding(
                    IntegrityFindingKind.UnreadableAssembly,
                    IntegritySeverity.Caution,
                    SubKind: "MalformedManaged",
                    Arg0: u.FileName,
                    Arg1: u.ErrorMessage));
            }
        }

        // === 4. 对除独立 0Harmony 外的全部已启用包托管 DLL 并发限流深扫（含存在本地同名副本的订阅副本） ===
        List<CandidateAssembly> toInspect = candidates
            .Where(c => !c.SkipDeepInspect)
            .ToList();

        int totalToInspect = toInspect.Count;
        int completedCount = 0;
        int totalScannedMethods = 0;

        if (totalToInspect > 0)
        {
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4),
                CancellationToken = cancellationToken,
            };

            Parallel.ForEach(toInspect, parallelOptions, candidate =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                bool hasEarly = fileHasEarlyCaution.Contains(candidate.FilePath);
                AssemblyFileFingerprint fp = default;
                bool hasFingerprint = TryCreateFingerprint(candidate.FilePath, out fp);
                AssemblyIntegrityResult? result = null;

                if (cache != null && hasFingerprint && cache.TryGetValue(fp, out AssemblyIntegrityResult? cached))
                {
                    result = cached;
                }
                else
                {
                    try
                    {
                        result = AssemblyIntegrityScanner.InspectFile(
                            candidate.FilePath,
                            cancellationToken: cancellationToken);

                        if (cache != null && hasFingerprint && !cancellationToken.IsCancellationRequested)
                            cache[fp] = result;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException or OverflowException)
                    {
                        GetPkgBag(findingsByPkg, candidate.Package.PackageKey).Add(new IntegrityFinding(
                            IntegrityFindingKind.UnreadableAssembly,
                            IntegritySeverity.Caution,
                            SubKind: "MalformedManaged",
                            Arg0: Path.GetFileName(candidate.FilePath),
                            Arg1: ex.Message));
                    }
                }

                if (result != null)
                {
                    Interlocked.Add(ref totalScannedMethods, result.ScannedMethodCount);

                    if (result.Signals.Count > 0)
                    {
                        ConcurrentBag<IntegrityFinding> bag = GetPkgBag(findingsByPkg, candidate.Package.PackageKey);
                        foreach (AssemblyIntegritySignal sig in result.Signals)
                        {
                            if (sig.Kind == AssemblyIntegritySignalKind.SuppressIldasmOnly && hasEarly)
                                continue;

                            bag.Add(sig.ToFinding());
                        }
                    }
                }

                int done = Interlocked.Increment(ref completedCount);
                progress?.Report(new IntegrityScanProgress(done, totalToInspect, candidate.AssemblyName));
            });
        }

        // === 5. 汇总全部已启用包（含被遮蔽包，绝不静默跳过）的发现并显式排序 ===
        var items = new List<ModIntegrityItem>();
        foreach (EnabledModPackage pkg in discovered.Packages)
        {
            if (!findingsByPkg.TryGetValue(pkg.PackageKey, out ConcurrentBag<IntegrityFinding>? bag) || bag.IsEmpty)
                continue;

            List<IntegrityFinding> deduped = bag
                .Distinct()
                .OrderBy(f => f.Severity == IntegritySeverity.Caution ? 0 : 1)
                .ThenBy(f => (int)f.Kind)
                .ThenBy(f => f.Arg0, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (deduped.Count == 0)
                continue;

            IntegritySeverity maxSeverity = deduped.Any(f => f.Severity == IntegritySeverity.Caution)
                ? IntegritySeverity.Caution
                : IntegritySeverity.Info;

            items.Add(new ModIntegrityItem(
                pkg.PackageKey,
                pkg.DisplayName,
                pkg.Source,
                pkg.PdxModId,
                pkg.DisplayVersion,
                pkg.DirectoryPath,
                maxSeverity,
                deduped));
        }

        // 显式整数权重排序：Caution(0) → Info(1) → DisplayName 升序
        items.Sort((a, b) =>
        {
            int wa = a.Severity == IntegritySeverity.Caution ? 0 : 1;
            int wb = b.Severity == IntegritySeverity.Caution ? 0 : 1;
            int cmp = wa.CompareTo(wb);
            return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        int cautionCount = items.Count(i => i.Severity == IntegritySeverity.Caution);
        int infoCount = items.Count(i => i.Severity == IntegritySeverity.Info);

        sw.Stop();
        return new ModIntegrityReport(
            discovered.EffectivePlaysetId,
            discovered.EffectivePlaysetName,
            discovered.IsTargetActivePlayset,
            discovered.Packages.Count,
            scannedDllCount,
            totalScannedMethods,
            sw.Elapsed,
            DateTime.UtcNow,
            items,
            cautionCount,
            infoCount,
            discovered.ConfigError);
    }

    // === 内部流式读头分流、覆盖判定与辅助类型 ===

    private enum TriageKind
    {
        Unreadable,
        Native,
        Managed,
    }

    private sealed record ManagedHeaderInfo(
        string AssemblyName,
        Version AssemblyVersion,
        bool ImplementsIMod,
        string? AssemblyProduct,
        string? Sha256Hex);

    private readonly record struct HeaderTriageResult(
        TriageKind Kind,
        IntegrityUnreadableKind UnreadableKind,
        string? ErrorMessage,
        ManagedHeaderInfo? ManagedHeader,
        List<AssemblyIntegritySignal>? NativeSignals);

    private sealed class CandidateAssembly(
        string filePath,
        string assemblyName,
        Version assemblyVersion,
        EnabledModPackage package,
        bool implementsIMod,
        bool skipDeepInspect)
    {
        public string FilePath { get; } = filePath;
        public string AssemblyName { get; } = assemblyName;
        public Version AssemblyVersion { get; } = assemblyVersion;
        public EnabledModPackage Package { get; } = package;
        public bool ImplementsIMod { get; } = implementsIMod;
        public bool SkipDeepInspect { get; } = skipDeepInspect;
    }

    private sealed record UnreadableRecord(
        string FilePath,
        string FileName,
        EnabledModPackage Package,
        IntegrityUnreadableKind Kind,
        string? ErrorMessage);

    /// <summary>
    /// 流式读头分流（零整文件 LOH 拷贝；先 I/O、再 MZ/PE、再 CorHeader、最后元数据）：
    /// 1) I/O 与权限异常始终归 MalformedManaged；
    /// 2) 非 MZ/PE 签名归 NotPortableExecutable (Info)；
    /// 3) 无 CorHeader 归原生库（仅跑规则 ⑩）；
    /// 4) 有 CorHeader 但无元数据 / !md.IsAssembly / 空白程序集名 / 元数据异常归 MalformedManaged (Caution)；
    /// 5) 独立 <c>0Harmony</c> 在同一文件流上直接计算 SHA-256 供 2.2.2 防伪验真。
    /// </summary>
    private static HeaderTriageResult TriageDllHeader(string dllPath, string fileName)
    {
        try
        {
            using Stream fs = PlaysetModScanner.OpenSharedRead(dllPath);
            if (fs.Length > int.MaxValue)
                return new HeaderTriageResult(TriageKind.Unreadable, IntegrityUnreadableKind.MalformedManaged, "Assembly file exceeds 2 GiB limit.", null, null);

            if (!HasValidPeSignature(fs))
                return new HeaderTriageResult(TriageKind.Unreadable, IntegrityUnreadableKind.NotPortableExecutable, null, null, null);

            string asmName;
            Version asmVersion;
            bool implementsIMod;
            string? assemblyProduct = null;

            fs.Position = 0;
            using (var peReader = new PEReader(fs, PEStreamOptions.LeaveOpen))
            {
                if (peReader.PEHeaders.CorHeader == null)
                {
                    List<AssemblyIntegritySignal> nativeSignals = AssemblyIntegrityScanner.InspectNativePeSections(peReader, fileName);
                    return new HeaderTriageResult(TriageKind.Native, default, null, null, nativeSignals);
                }

                if (!peReader.HasMetadata)
                {
                    return new HeaderTriageResult(
                        TriageKind.Unreadable,
                        IntegrityUnreadableKind.MalformedManaged,
                        "Missing CLR metadata",
                        null,
                        null);
                }

                MetadataReader md = peReader.GetMetadataReader();
                if (!md.IsAssembly)
                {
                    return new HeaderTriageResult(
                        TriageKind.Unreadable,
                        IntegrityUnreadableKind.MalformedManaged,
                        "Managed PE has no Assembly metadata definition",
                        null,
                        null);
                }

                AssemblyDefinition asmDef = md.GetAssemblyDefinition();
                asmName = md.GetString(asmDef.Name);
                if (string.IsNullOrWhiteSpace(asmName))
                {
                    return new HeaderTriageResult(
                        TriageKind.Unreadable,
                        IntegrityUnreadableKind.MalformedManaged,
                        "Assembly name is empty",
                        null,
                        null);
                }

                asmVersion = PlaysetModScanner.NormalizeEcmaVersion(asmDef.Version);
                implementsIMod = PlaysetModScanner.CheckImplementsIMod(md);

                if (!implementsIMod && string.Equals(asmName, "0Harmony", StringComparison.OrdinalIgnoreCase))
                {
                    assemblyProduct = AssemblyIntegrityScanner.TryReadAssemblyProduct(md);
                }
            }

            string? sha256Hex = null;
            if (!implementsIMod && string.Equals(asmName, "0Harmony", StringComparison.OrdinalIgnoreCase))
            {
                fs.Position = 0;
                sha256Hex = Convert.ToHexString(SHA256.HashData(fs));
            }

            var header = new ManagedHeaderInfo(
                asmName,
                asmVersion,
                implementsIMod,
                assemblyProduct,
                sha256Hex);

            return new HeaderTriageResult(TriageKind.Managed, default, null, header, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or BadImageFormatException or InvalidOperationException or ArgumentException or NotSupportedException or OverflowException)
        {
            return new HeaderTriageResult(TriageKind.Unreadable, IntegrityUnreadableKind.MalformedManaged, ex.Message, null, null);
        }
    }

    internal static bool HasValidPeSignature(Stream fs)
    {
        long length = fs.Length;
        if (length < 0x40)
            return false;

        Span<byte> dosHeader = stackalloc byte[0x40];
        fs.Position = 0;
        fs.ReadExactly(dosHeader);
        if (dosHeader[0] != (byte)'M' || dosHeader[1] != (byte)'Z')
            return false;

        uint peOffset = BinaryPrimitives.ReadUInt32LittleEndian(dosHeader.Slice(0x3C, 4));
        if (peOffset > (ulong)(length - 4))
            return false;

        Span<byte> peSig = stackalloc byte[4];
        fs.Position = peOffset;
        fs.ReadExactly(peSig);
        return peSig[0] == (byte)'P' &&
               peSig[1] == (byte)'E' &&
               peSig[2] == 0 &&
               peSig[3] == 0;
    }

    internal static bool HasValidPeSignature(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 0x40 || bytes[0] != (byte)'M' || bytes[1] != (byte)'Z')
            return false;

        uint peOffset = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(0x3C, 4));
        if (peOffset > (uint)(bytes.Length - 4))
            return false;

        int off = (int)peOffset;
        return bytes[off] == (byte)'P' &&
               bytes[off + 1] == (byte)'E' &&
               bytes[off + 2] == 0 &&
               bytes[off + 3] == 0;
    }

    private static string? TryFindOverridingLocalPackageName(
        UnreadableRecord u,
        Dictionary<string, int> winningCountByPkg,
        Dictionary<string, List<EnabledModPackage>> localIModWinnersOverPkg,
        IReadOnlyDictionary<string, List<string>> localPackageDlls,
        Dictionary<string, HashSet<string>> localWinningAsmNamesByPkg)
    {
        // 仅当非本地包、无胜出程序集、且包内至少有 1 个 ImplementsIMod 程序集输给某本地胜出包时才允许降级
        if (u.Package.Source == ModInstallSource.UserMods)
            return null;

        if (winningCountByPkg.GetValueOrDefault(u.Package.PackageKey) > 0)
            return null;

        if (!localIModWinnersOverPkg.TryGetValue(u.Package.PackageKey, out List<EnabledModPackage>? localWinners))
            return null;

        string bareStem = Path.GetFileNameWithoutExtension(u.FileName);

        foreach (EnabledModPackage localPkg in localWinners)
        {
            // 严格查询 localPackageDlls[localPkg.PackageKey]（绝不扫 localPkg.DirectoryPath，防散落 DLL 串扫整个 Mods/）
            if (localPackageDlls.TryGetValue(localPkg.PackageKey, out List<string>? localFiles) &&
                localFiles.Any(p => string.Equals(Path.GetFileName(p), u.FileName, StringComparison.OrdinalIgnoreCase)))
            {
                return localPkg.DisplayName;
            }

            if (localWinningAsmNamesByPkg.TryGetValue(localPkg.PackageKey, out HashSet<string>? localWinNames) &&
                localWinNames.Contains(bareStem))
            {
                return localPkg.DisplayName;
            }
        }

        return null;
    }

    private static bool TryCreateFingerprint(string filePath, out AssemblyFileFingerprint fingerprint)
    {
        try
        {
            string full = Path.GetFullPath(filePath);
            var fi = new FileInfo(full);
            if (fi.Exists)
            {
                fingerprint = new AssemblyFileFingerprint(full, fi.LastWriteTimeUtc.Ticks, fi.Length);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
        {
            // 回退无缓存直接读取
        }

        fingerprint = default;
        return false;
    }

    private static ConcurrentBag<IntegrityFinding> GetPkgBag(
        ConcurrentDictionary<string, ConcurrentBag<IntegrityFinding>> map,
        string packageKey) =>
        map.GetOrAdd(packageKey, static _ => []);
}
