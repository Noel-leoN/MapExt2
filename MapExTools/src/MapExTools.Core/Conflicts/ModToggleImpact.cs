using MapExtPDX.MapExt.Core;

namespace MapExTools.Core.Conflicts;

/// <summary>启用某模组时发现其声明依赖缺失的具体原因。</summary>
public enum MissingDependencyKind
{
    /// <summary>依赖模组存在于目标播放集中，但当前为禁用状态且不在本批启用列表内。</summary>
    DisabledInPlayset,

    /// <summary>依赖模组不在目标播放集中。</summary>
    NotInPlayset,
}

/// <summary>停用某模组后，仍处于启用状态的下游依赖模组提示。</summary>
public sealed record DependentModWarning(
    string DisabledPackageKey,
    string DisabledDisplayName,
    string DependentPackageKey,
    string DependentDisplayName,
    IReadOnlyList<string> ReferencedAssemblies,
    bool ViaDeclaredDependency);

/// <summary>启用某模组时，其声明的 <c>MOD</c> 依赖未启用或不在播放集中的提示。</summary>
public sealed record MissingDependencyWarning(
    string EnabledPackageKey,
    string EnabledDisplayName,
    string DependencyPdxModId,
    string? DependencyDisplayName,
    MissingDependencyKind Kind);

/// <summary><see cref="ModToggleImpact.Analyze"/> 的三类高风险影响分析结果（D5 确认框与 CLI 警告共用）。</summary>
public sealed record ModToggleImpactReport(
    bool DisablesMapExtInActivePlayset,
    IReadOnlyList<DependentModWarning> BrokenDependents,
    IReadOnlyList<MissingDependencyWarning> MissingDependencies)
{
    public static readonly ModToggleImpactReport Empty = new(false, [], []);

    public bool HasAnyWarning =>
        DisablesMapExtInActivePlayset ||
        BrokenDependents.Count > 0 ||
        MissingDependencies.Count > 0;
}

/// <summary>
/// 纯函数：基于目标播放集的只读扫描快照与待应用启停列表，计算 D5 三类高风险提示。
/// 不对禁用项执行 PE 扫描（沿用性能守卫）；启用后的程序集级依赖缺口由写后重扫给出。
/// </summary>
public static class ModToggleImpact
{
    public static ModToggleImpactReport Analyze(PlaysetScanResult scan, IReadOnlyList<ModToggleRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(requests);

        if (requests.Count == 0)
            return ModToggleImpactReport.Empty;

        // 汇总目标播放集全部模组（重复条目按"任一条启用即视为当前启用"与 PlaysetModScanner 对齐）
        var currentEnabledByKey = new Dictionary<string, bool>(StringComparer.Ordinal);
        var displayNameByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        var declaredDepsByKey = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var pdxIdByKey = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (PlaysetModListItem item in scan.EffectiveAllModItems)
        {
            if (currentEnabledByKey.TryGetValue(item.PackageKey, out bool prev))
                currentEnabledByKey[item.PackageKey] = prev || item.IsEnabled;
            else
                currentEnabledByKey[item.PackageKey] = item.IsEnabled;

            if (!displayNameByKey.ContainsKey(item.PackageKey))
                displayNameByKey[item.PackageKey] = item.DisplayName;

            if (!string.IsNullOrEmpty(item.PdxModId))
                pdxIdByKey[item.PackageKey] = item.PdxModId;

            if (item.EffectiveDeclaredModDependencies.Count > 0)
            {
                if (!declaredDepsByKey.TryGetValue(item.PackageKey, out HashSet<string>? depSet))
                {
                    depSet = new HashSet<string>(StringComparer.Ordinal);
                    declaredDepsByKey[item.PackageKey] = depSet;
                }

                foreach (string depId in item.EffectiveDeclaredModDependencies)
                    depSet.Add(depId);
            }
        }

        // 补入 Packages 中可能未出现在 EffectiveAllModItems 的手工夹具项（例如单测）
        foreach (EnabledModPackage pkg in scan.Packages)
        {
            currentEnabledByKey[pkg.PackageKey] = true;
            displayNameByKey.TryAdd(pkg.PackageKey, pkg.DisplayName);
            if (!string.IsNullOrEmpty(pkg.PdxModId))
                pdxIdByKey.TryAdd(pkg.PackageKey, pkg.PdxModId);

            if (pkg.DeclaredModDependencies.Count > 0)
            {
                if (!declaredDepsByKey.TryGetValue(pkg.PackageKey, out HashSet<string>? depSet))
                {
                    depSet = new HashSet<string>(StringComparer.Ordinal);
                    declaredDepsByKey[pkg.PackageKey] = depSet;
                }

                foreach (string depId in pkg.DeclaredModDependencies)
                    depSet.Add(depId);
            }
        }

        // 筛选真正发生状态变化的请求
        var disablingKeys = new HashSet<string>(StringComparer.Ordinal);
        var enablingKeys = new HashSet<string>(StringComparer.Ordinal);
        var orderedDisabling = new List<PlaysetModRef>();
        var orderedEnabling = new List<PlaysetModRef>();

        foreach (ModToggleRequest req in requests)
        {
            if (!PlaysetModRef.TryNormalizeSource(req.Source, out string normSrc) || string.IsNullOrWhiteSpace(req.SourceId))
                continue;

            var modRef = new PlaysetModRef(normSrc, req.SourceId);
            string key = modRef.PackageKey;
            bool wasEnabled = currentEnabledByKey.GetValueOrDefault(key);

            if (!req.Enable && wasEnabled && disablingKeys.Add(key))
            {
                orderedDisabling.Add(modRef);
            }
            else if (req.Enable && !wasEnabled && enablingKeys.Add(key))
            {
                orderedEnabling.Add(modRef);
            }
        }

        if (orderedDisabling.Count == 0 && orderedEnabling.Count == 0)
            return ModToggleImpactReport.Empty;

        // 应用本批后的启用集合（本地 UserMods 始终保持启用）
        var finalEnabledKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string key, bool wasEnabled) in currentEnabledByKey)
        {
            if (wasEnabled && !disablingKeys.Contains(key))
                finalEnabledKeys.Add(key);
        }

        foreach (string key in enablingKeys)
            finalEnabledKeys.Add(key);

        // 提示 ③：在当前激活播放集中停用 MapEx（PDX 编号 107939）
        string mapExtKey = $"{PlaysetModRef.PdxModsSource}:{ConflictTargets.MapExtPdxModId}";
        bool disablesMapExtInActive = scan.IsTargetActivePlayset && disablingKeys.Contains(mapExtKey);

        // 按包索引胜出程序集与引用关系
        var winningAssembliesByPkg = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var remainingProvidedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var referencedAssembliesByPkg = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (WinningAssemblyEntry entry in scan.WinningAssemblies)
        {
            string pkgKey = entry.Package.PackageKey;
            if (!winningAssembliesByPkg.TryGetValue(pkgKey, out HashSet<string>? provided))
            {
                provided = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                winningAssembliesByPkg[pkgKey] = provided;
            }

            provided.Add(entry.AssemblyName);

            if (finalEnabledKeys.Contains(pkgKey))
            {
                remainingProvidedAssemblies.Add(entry.AssemblyName);

                if (entry.ReferencedAssemblyNames.Count > 0)
                {
                    if (!referencedAssembliesByPkg.TryGetValue(pkgKey, out HashSet<string>? refs))
                    {
                        refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        referencedAssembliesByPkg[pkgKey] = refs;
                    }

                    foreach (string refName in entry.ReferencedAssemblyNames)
                        refs.Add(refName);
                }
            }
        }

        // 提示 ①：停用 X 后，仍启用的 Y 引用了 X 的胜出程序集，或 Y 声明依赖 X
        var brokenDependents = new List<DependentModWarning>();
        List<string> orderedRemaining = finalEnabledKeys
            .OrderBy(k => displayNameByKey.GetValueOrDefault(k, k), StringComparer.OrdinalIgnoreCase)
            .ThenBy(k => k, StringComparer.Ordinal)
            .ToList();

        foreach (PlaysetModRef disabled in orderedDisabling)
        {
            string disabledKey = disabled.PackageKey;
            string disabledName = displayNameByKey.GetValueOrDefault(disabledKey, disabled.SourceId);
            winningAssembliesByPkg.TryGetValue(disabledKey, out HashSet<string>? disabledProvided);
            string? disabledPdxId = disabled.Source == PlaysetModRef.PdxModsSource
                ? disabled.SourceId
                : pdxIdByKey.GetValueOrDefault(disabledKey);

            foreach (string depPkgKey in orderedRemaining)
            {
                if (string.Equals(depPkgKey, disabledKey, StringComparison.Ordinal))
                    continue;

                List<string>? hitAssemblies = null;
                if (disabledProvided != null &&
                    referencedAssembliesByPkg.TryGetValue(depPkgKey, out HashSet<string>? yRefs))
                {
                    foreach (string asm in disabledProvided)
                    {
                        if (!remainingProvidedAssemblies.Contains(asm) && yRefs.Contains(asm))
                        {
                            hitAssemblies ??= [];
                            hitAssemblies.Add(asm);
                        }
                    }

                    hitAssemblies?.Sort(StringComparer.OrdinalIgnoreCase);
                }

                bool viaDeclared = !string.IsNullOrEmpty(disabledPdxId) &&
                                   declaredDepsByKey.TryGetValue(depPkgKey, out HashSet<string>? yDeclared) &&
                                   yDeclared.Contains(disabledPdxId);

                if (hitAssemblies is { Count: > 0 } || viaDeclared)
                {
                    brokenDependents.Add(new DependentModWarning(
                        disabledKey,
                        disabledName,
                        depPkgKey,
                        displayNameByKey.GetValueOrDefault(depPkgKey, depPkgKey),
                        hitAssemblies ?? (IReadOnlyList<string>)[],
                        viaDeclared));
                }
            }
        }

        // 提示 ②：启用 X，而 X 声明的 MOD 依赖未启用或不在该播放集
        var missingDependencies = new List<MissingDependencyWarning>();
        foreach (PlaysetModRef enabled in orderedEnabling)
        {
            string enabledKey = enabled.PackageKey;
            if (!declaredDepsByKey.TryGetValue(enabledKey, out HashSet<string>? xDeclared) || xDeclared.Count == 0)
                continue;

            string enabledName = displayNameByKey.GetValueOrDefault(enabledKey, enabled.SourceId);
            foreach (string depId in xDeclared.OrderBy(id => id, StringComparer.Ordinal))
            {
                if (enabled.Source == PlaysetModRef.PdxModsSource &&
                    string.Equals(depId, enabled.SourceId, StringComparison.Ordinal))
                {
                    continue;
                }

                string depKey = $"{PlaysetModRef.PdxModsSource}:{depId}";
                if (finalEnabledKeys.Contains(depKey))
                    continue;

                bool existsInPlayset = currentEnabledByKey.ContainsKey(depKey);
                missingDependencies.Add(new MissingDependencyWarning(
                    enabledKey,
                    enabledName,
                    depId,
                    existsInPlayset ? displayNameByKey.GetValueOrDefault(depKey) : null,
                    existsInPlayset ? MissingDependencyKind.DisabledInPlayset : MissingDependencyKind.NotInPlayset));
            }
        }

        return new ModToggleImpactReport(disablesMapExtInActive, brokenDependents, missingDependencies);
    }
}
