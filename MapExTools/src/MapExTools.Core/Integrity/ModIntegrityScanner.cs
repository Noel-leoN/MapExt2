using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Paths;

namespace MapExTools.Core.Integrity;

/// <summary>
/// 独立按需模组完整性扫描协调器：
/// 只读复用 <see cref="PlaysetModScanner.DiscoverEnabledPackages"/> 的包发现结果，
/// 对齐 CS2 原版 <c>ExecutableAsset</c> 加载规则执行读头分流、伪装先于内置库跳过、
/// <c>Managed/</c> MVID 比对、逐程序集裁决、逐文件本地覆盖判定、限流并发字节码深扫与 Doorstop/BepInEx 环境检测。
/// </summary>
public static class ModIntegrityScanner
{
    /// <summary>执行完整播放集的独立按需模组完整性扫描。</summary>
    public static ModIntegrityReport Scan(
        UserDataPaths paths,
        string? gameDir = null,
        string? targetPlaysetId = null,
        ConcurrentDictionary<AssemblyFileFingerprint, AssemblyIntegrityResult>? cache = null,
        IProgress<IntegrityScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        cancellationToken.ThrowIfCancellationRequested();

        var sw = Stopwatch.StartNew();

        PlaysetModScanner.DiscoveredEnabledPackages discovered = PlaysetModScanner.DiscoverEnabledPackages(paths, targetPlaysetId);
        HashSet<string>? builtInManagedNames = PlaysetModScanner.TryReadManagedAssemblyNames(gameDir);
        bool managedAvailable = builtInManagedNames != null;
        string? managedDir = managedAvailable && !string.IsNullOrWhiteSpace(gameDir)
            ? Path.Combine(gameDir, "Cities2_Data", "Managed")
            : null;

        var managedMvidCache = new Dictionary<string, ManagedBaselineInfo?>(StringComparer.OrdinalIgnoreCase);
        var findingsByPkg = new ConcurrentDictionary<string, ConcurrentBag<IntegrityFinding>>(StringComparer.Ordinal);
        var fileHasEarlyCaution = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<CandidateAssembly>();
        var unreadableEntries = new List<UnreadableRecord>();

        int scannedDllCount = 0;

        // === 1. 逐包枚举全部 .dll（不做任何按文件名预跳过）并执行读头分流与规则 ⑥/⑩/内置库比对 ===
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

                // 规则 ⑥：文件名伪装与 Burst 后缀检查必须排在 Managed/ 内置库跳过之前
                bool hasMasquerade = false;
                if (PlaysetModScanner.IsBurstNativeLibrary(fileName))
                {
                    GetPkgBag(findingsByPkg, pkg.PackageKey).Add(new IntegrityFinding(
                        IntegrityFindingKind.IdentityMasquerade,
                        IntegritySeverity.Caution,
                        SubKind: "BurstSuffix",
                        Arg0: fileName,
                        Arg1: header.AssemblyName));
                    hasMasquerade = true;
                    fileHasEarlyCaution.Add(dllPath);
                }
                else if (builtInManagedNames != null)
                {
                    string bareFileName = Path.GetFileNameWithoutExtension(fileName);
                    if (builtInManagedNames.Contains(bareFileName) &&
                        !string.Equals(bareFileName, header.AssemblyName, StringComparison.OrdinalIgnoreCase))
                    {
                        GetPkgBag(findingsByPkg, pkg.PackageKey).Add(new IntegrityFinding(
                            IntegrityFindingKind.IdentityMasquerade,
                            IntegritySeverity.Caution,
                            SubKind: "BuiltInFileName",
                            Arg0: fileName,
                            Arg1: header.AssemblyName));
                        hasMasquerade = true;
                        fileHasEarlyCaution.Add(dllPath);
                    }
                }

                // 内置库跳过须满足 builtInManagedNames.Contains(header.AssemblyName) && !header.ImplementsIMod
                if (builtInManagedNames != null &&
                    builtInManagedNames.Contains(header.AssemblyName) &&
                    !header.ImplementsIMod)
                {
                    if (!hasMasquerade && managedDir != null)
                    {
                        ManagedBaselineInfo? baseline = TryReadManagedBaseline(managedDir, header.AssemblyName, managedMvidCache);
                        if (baseline != null && baseline.Value.Mvid != header.Mvid)
                        {
                            GetPkgBag(findingsByPkg, pkg.PackageKey).Add(new IntegrityFinding(
                                IntegrityFindingKind.BundledBuiltInAssembly,
                                IntegritySeverity.Info,
                                SubKind: null,
                                Arg0: fileName,
                                Arg1: PlaysetModScanner.FormatAssemblyVersion(header.AssemblyVersion),
                                Arg2: PlaysetModScanner.FormatAssemblyVersion(baseline.Value.AssemblyVersion)));
                        }
                    }

                    continue;
                }

                candidates.Add(new CandidateAssembly(
                    dllPath,
                    header.AssemblyName,
                    header.AssemblyVersion,
                    pkg,
                    header.ReferencedNames,
                    header.ImplementsIMod));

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

        // === 2. 计算 canBeLoaded 并执行与原版一致的逐程序集裁决（isLocal → Version → Path） ===
        EvaluateLoadability(candidates, builtInManagedNames);

        var winners = new List<CandidateAssembly>();
        var winningCountByPkg = new Dictionary<string, int>(StringComparer.Ordinal);
        var localWinningAsmNamesByPkg = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var localIModWinnersOverPkg = new Dictionary<string, List<EnabledModPackage>>(StringComparer.Ordinal);

        foreach (IGrouping<string, CandidateAssembly> group in candidates.GroupBy(c => c.AssemblyName, StringComparer.OrdinalIgnoreCase))
        {
            List<CandidateAssembly> loadable = group.Where(c => c.CanBeLoaded).ToList();
            if (loadable.Count == 0)
                continue;

            CandidateAssembly winner = loadable
                .OrderByDescending(c => c.Package.Source == ModInstallSource.UserMods)
                .ThenByDescending(c => c.AssemblyVersion)
                .ThenBy(c => c.FilePath, StringComparer.OrdinalIgnoreCase)
                .First();

            winners.Add(winner);
            winningCountByPkg[winner.Package.PackageKey] = winningCountByPkg.GetValueOrDefault(winner.Package.PackageKey) + 1;

            if (winner.Package.Source == ModInstallSource.UserMods)
            {
                if (!localWinningAsmNamesByPkg.TryGetValue(winner.Package.PackageKey, out HashSet<string>? winNames))
                {
                    winNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    localWinningAsmNamesByPkg[winner.Package.PackageKey] = winNames;
                }

                winNames.Add(winner.AssemblyName);

                // 记录订阅/SDK 包内因 IMod 程序集输给某本地包而被覆盖的关系（供逐文件本地覆盖降级判定）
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

        // === 4. 对全部胜出托管程序集并发限流执行深度扫描（支持指纹缓存复用与取消） ===
        int totalToInspect = winners.Count;
        int completedCount = 0;
        int totalScannedMethods = 0;

        if (totalToInspect > 0)
        {
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4),
                CancellationToken = cancellationToken,
            };

            Parallel.ForEach(winners, parallelOptions, winner =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                bool hasEarly = fileHasEarlyCaution.Contains(winner.FilePath);
                AssemblyFileFingerprint fp = default;
                bool hasFingerprint = !hasEarly && TryCreateFingerprint(winner.FilePath, out fp);
                AssemblyIntegrityResult? result = null;

                if (cache != null && hasFingerprint && cache.TryGetValue(fp, out AssemblyIntegrityResult? cached))
                {
                    result = cached;
                }
                else
                {
                    try
                    {
                        // 正常 DLL 传 builtInManagedNames: null 令指纹缓存与 gameDir 解耦；
                        // 已触发早期伪装谨慎的 DLL 绕过缓存并透传 builtInManagedNames，确保末尾 ShellExec 附注能感知该 Caution
                        result = AssemblyIntegrityScanner.InspectFile(
                            winner.FilePath,
                            builtInManagedNames: hasEarly ? builtInManagedNames : null,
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
                        GetPkgBag(findingsByPkg, winner.Package.PackageKey).Add(new IntegrityFinding(
                            IntegrityFindingKind.UnreadableAssembly,
                            IntegritySeverity.Caution,
                            SubKind: "MalformedManaged",
                            Arg0: Path.GetFileName(winner.FilePath),
                            Arg1: ex.Message));
                    }
                }

                if (result != null)
                {
                    Interlocked.Add(ref totalScannedMethods, result.ScannedMethodCount);

                    if (result.Signals.Count > 0)
                    {
                        ConcurrentBag<IntegrityFinding> bag = GetPkgBag(findingsByPkg, winner.Package.PackageKey);
                        foreach (AssemblyIntegritySignal sig in result.Signals)
                        {
                            if (sig.Kind == AssemblyIntegritySignalKind.SuppressIldasmOnly && hasEarly)
                                continue;

                            bag.Add(sig.ToFinding());
                        }
                    }
                }

                int done = Interlocked.Increment(ref completedCount);
                progress?.Report(new IntegrityScanProgress(done, totalToInspect, winner.AssemblyName));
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

        // === 6. 检测游戏目录 Doorstop / BepInEx 外部注入环境 ===
        IntegrityEnvironmentInfo envInfo = InspectExternalInjectorEnvironment(gameDir, managedAvailable);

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
            envInfo,
            items,
            cautionCount,
            infoCount,
            discovered.ConfigError);
    }

    /// <summary>按 INI 分节与键值解析 <c>doorstop_config.ini</c> 与 <c>BepInEx</c> 注入环境。</summary>
    internal static IntegrityEnvironmentInfo InspectExternalInjectorEnvironment(string? gameDir, bool managedAvailable)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            return new IntegrityEnvironmentInfo(managedAvailable, false, false);

        string doorstopPath = Path.Combine(gameDir, "doorstop_config.ini");
        bool doorstopEnabled = false;

        if (File.Exists(doorstopPath))
        {
            try
            {
                using Stream fs = PlaysetModScanner.OpenSharedRead(doorstopPath);
                using var reader = new StreamReader(fs);
                doorstopEnabled = IsDoorstopConfigEnabled(reader);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                doorstopEnabled = false;
            }
        }

        bool hasBepInExContent =
            DirectoryHasAnyFiles(Path.Combine(gameDir, "BepInEx", "patchers")) ||
            DirectoryHasAnyFiles(Path.Combine(gameDir, "BepInEx", "plugins"));

        bool hasExternalInjector = doorstopEnabled || hasBepInExContent;
        bool hasBepInExHarmony = doorstopEnabled && File.Exists(Path.Combine(gameDir, "BepInEx", "core", "0Harmony.dll"));

        return new IntegrityEnvironmentInfo(managedAvailable, hasExternalInjector, hasBepInExHarmony);
    }

    /// <summary>
    /// 按 INI 分节解析 <c>doorstop_config.ini</c>：剥离 <c>#</c>/<c>;</c> 行注释，
    /// 仅在 <c>[General]</c>、<c>[UnityDoorstop]</c> 或无节头区域精确匹配 <c>enabled</c> 键（忽略 <c>debug_enabled</c> 等）。
    /// </summary>
    internal static bool IsDoorstopConfigEnabled(TextReader reader)
    {
        string? currentSection = null;
        bool? enabledValue = null;

        while (reader.ReadLine() is { } rawLine)
        {
            ReadOnlySpan<char> span = rawLine.AsSpan();
            int commentIdx = span.IndexOfAny('#', ';');
            if (commentIdx >= 0)
                span = span[..commentIdx];

            span = span.Trim();
            if (span.IsEmpty)
                continue;

            if (span[0] == '[' && span[^1] == ']')
            {
                currentSection = span[1..^1].Trim().ToString();
                continue;
            }

            if (currentSection != null &&
                !currentSection.Equals("General", StringComparison.OrdinalIgnoreCase) &&
                !currentSection.Equals("UnityDoorstop", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int eqIdx = span.IndexOf('=');
            if (eqIdx <= 0)
                continue;

            ReadOnlySpan<char> key = span[..eqIdx].Trim();
            if (!key.Equals("enabled".AsSpan(), StringComparison.OrdinalIgnoreCase))
                continue;

            ReadOnlySpan<char> val = span[(eqIdx + 1)..].Trim();
            if (val.Equals("false".AsSpan(), StringComparison.OrdinalIgnoreCase) || val.SequenceEqual("0".AsSpan()))
                enabledValue = false;
            else if (val.Equals("true".AsSpan(), StringComparison.OrdinalIgnoreCase) || val.SequenceEqual("1".AsSpan()))
                enabledValue = true;
        }

        // 文件存在且未明确停用（enabled=false / 0）即视为启用
        return enabledValue != false;
    }

    // === 内部读头分流、覆盖判定与辅助类型 ===

    private enum TriageKind
    {
        Unreadable,
        Native,
        Managed,
    }

    private sealed record ManagedHeaderInfo(
        string AssemblyName,
        Version AssemblyVersion,
        Guid Mvid,
        IReadOnlyList<string> ReferencedNames,
        bool ImplementsIMod);

    private readonly record struct ManagedBaselineInfo(Guid Mvid, Version AssemblyVersion);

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
        IReadOnlyList<string> referencedNames,
        bool implementsIMod)
    {
        public string FilePath { get; } = filePath;
        public string AssemblyName { get; } = assemblyName;
        public Version AssemblyVersion { get; } = assemblyVersion;
        public EnabledModPackage Package { get; } = package;
        public IReadOnlyList<string> ReferencedNames { get; } = referencedNames;
        public bool ImplementsIMod { get; } = implementsIMod;
        public bool CanBeLoaded { get; set; } = true;
    }

    private sealed record UnreadableRecord(
        string FilePath,
        string FileName,
        EnabledModPackage Package,
        IntegrityUnreadableKind Kind,
        string? ErrorMessage);

    /// <summary>
    /// 读头分流（先 I/O、再 MZ/PE、再 CorHeader、最后元数据）：
    /// 1) I/O 与权限异常始终归 MalformedManaged；
    /// 2) 非 MZ/PE 签名归 NotPortableExecutable (Info)；
    /// 3) 无 CorHeader 归原生库（仅跑规则 ⑩）；
    /// 4) 有 CorHeader 但无元数据 / !md.IsAssembly / 空白程序集名 / 元数据异常归 MalformedManaged (Caution)。
    /// </summary>
    private static HeaderTriageResult TriageDllHeader(string dllPath, string fileName)
    {
        byte[] bytes;
        try
        {
            using Stream fs = PlaysetModScanner.OpenSharedRead(dllPath);
            if (fs.Length > int.MaxValue)
                return new HeaderTriageResult(TriageKind.Unreadable, IntegrityUnreadableKind.MalformedManaged, "Assembly file exceeds 2 GiB limit.", null, null);
            bytes = new byte[(int)fs.Length];
            fs.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or OverflowException)
        {
            return new HeaderTriageResult(TriageKind.Unreadable, IntegrityUnreadableKind.MalformedManaged, ex.Message, null, null);
        }

        if (!HasValidPeSignature(bytes))
        {
            return new HeaderTriageResult(TriageKind.Unreadable, IntegrityUnreadableKind.NotPortableExecutable, null, null, null);
        }

        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            using var peReader = new PEReader(ms, PEStreamOptions.LeaveOpen);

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
            string asmName = md.GetString(asmDef.Name);
            if (string.IsNullOrWhiteSpace(asmName))
            {
                return new HeaderTriageResult(
                    TriageKind.Unreadable,
                    IntegrityUnreadableKind.MalformedManaged,
                    "Assembly name is empty",
                    null,
                    null);
            }

            Guid mvid = md.GetGuid(md.GetModuleDefinition().Mvid);

            var refs = new List<string>(md.AssemblyReferences.Count);
            foreach (AssemblyReferenceHandle refHandle in md.AssemblyReferences)
            {
                string refName = md.GetString(md.GetAssemblyReference(refHandle).Name);
                if (!string.IsNullOrEmpty(refName))
                    refs.Add(refName);
            }

            bool implementsIMod = PlaysetModScanner.CheckImplementsIMod(md);
            var header = new ManagedHeaderInfo(
                asmName,
                PlaysetModScanner.NormalizeEcmaVersion(asmDef.Version),
                mvid,
                refs,
                implementsIMod);

            return new HeaderTriageResult(TriageKind.Managed, default, null, header, null);
        }
        catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or ArgumentException or NotSupportedException or OverflowException)
        {
            return new HeaderTriageResult(TriageKind.Unreadable, IntegrityUnreadableKind.MalformedManaged, ex.Message, null, null);
        }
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

    private static ManagedBaselineInfo? TryReadManagedBaseline(
        string managedDir,
        string assemblyName,
        Dictionary<string, ManagedBaselineInfo?> cache)
    {
        if (cache.TryGetValue(assemblyName, out ManagedBaselineInfo? cached))
            return cached;

        ManagedBaselineInfo? result = null;
        string path = Path.Combine(managedDir, assemblyName + ".dll");
        if (File.Exists(path))
        {
            try
            {
                using Stream fs = PlaysetModScanner.OpenSharedRead(path);
                using var peReader = new PEReader(fs);
                if (peReader.HasMetadata)
                {
                    MetadataReader md = peReader.GetMetadataReader();
                    if (md.IsAssembly)
                    {
                        Guid mvid = md.GetGuid(md.GetModuleDefinition().Mvid);
                        Version ver = PlaysetModScanner.NormalizeEcmaVersion(md.GetAssemblyDefinition().Version);
                        result = new ManagedBaselineInfo(mvid, ver);
                    }
                }
            }
            catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException or OverflowException)
            {
                // 容错：Managed/ 占位文件或损坏时返回 null，调用方静默跳过产出 BundledBuiltInAssembly
                result = null;
            }
        }

        cache[assemblyName] = result;
        return result;
    }

    private static void EvaluateLoadability(List<CandidateAssembly> candidates, HashSet<string>? builtInManagedNames)
    {
        if (builtInManagedNames == null)
        {
            foreach (CandidateAssembly c in candidates)
                c.CanBeLoaded = true;
            return;
        }

        bool changed = true;
        while (changed)
        {
            changed = false;
            var availableModNames = new HashSet<string>(
                candidates.Where(c => c.CanBeLoaded).Select(c => c.AssemblyName),
                StringComparer.OrdinalIgnoreCase);

            foreach (CandidateAssembly c in candidates)
            {
                if (!c.CanBeLoaded)
                    continue;

                foreach (string refName in c.ReferencedNames)
                {
                    if (!builtInManagedNames.Contains(refName) && !availableModNames.Contains(refName))
                    {
                        c.CanBeLoaded = false;
                        changed = true;
                        break;
                    }
                }
            }
        }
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

    private static bool DirectoryHasAnyFiles(string dirPath)
    {
        if (!Directory.Exists(dirPath))
            return false;

        try
        {
            using IEnumerator<string> enumerator = Directory.EnumerateFiles(dirPath, "*", SearchOption.AllDirectories).GetEnumerator();
            return enumerator.MoveNext();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    private static ConcurrentBag<IntegrityFinding> GetPkgBag(
        ConcurrentDictionary<string, ConcurrentBag<IntegrityFinding>> map,
        string packageKey) =>
        map.GetOrAdd(packageKey, static _ => []);
}
