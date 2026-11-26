using System.Globalization;
using System.Text;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Localization;
using MapExTools.Core.Packages;

namespace MapExTools.Core.Integrity;

/// <summary>
/// 独立模组完整性检查的三语中性文案拼装与 Markdown 报告导出。
/// <para>所有人类可读句子均实时查 <see cref="Strings"/> 生成，支持不重扫实时切换语言；
/// 严格遵循中性可复核事实口径，禁用 <c>protected</c> / <c>受保护</c> / <c>受保護</c> 与 <c>Larger Map</c>。</para>
/// </summary>
public static class IntegrityText
{
    public static PackageTone ToneOf(IntegritySeverity severity) => severity switch
    {
        IntegritySeverity.Caution => PackageTone.Warning,
        _ => PackageTone.Muted,
    };

    /// <summary>统一徽章文案：WPF 卡片徽章、Markdown 导出与 CLI 输出共用。</summary>
    public static string SeverityBadge(IntegritySeverity severity, string language) => severity switch
    {
        IntegritySeverity.Caution => Strings.Get(language, "Integrity.Badge.Caution"),
        _ => Strings.Get(language, "Integrity.Badge.Info"),
    };

    public static string SourceLabel(ModIntegrityItem item, string language)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ConflictText.SourceLabel(item.Source, item.PdxModId, language);
    }

    public static string VersionLabel(ModIntegrityItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return string.IsNullOrWhiteSpace(item.DisplayVersion)
            ? string.Empty
            : "v" + item.DisplayVersion.TrimStart('v', 'V');
    }

    /// <summary>顶部状态摘要行（Caution 为警告色，其余为正常/中性色）。</summary>
    public static DetailLine StatusBanner(ModIntegrityReport report, string language)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (report.CautionCount > 0)
        {
            string text = report.InfoCount > 0
                ? Format(language, "Integrity.Summary.HasCautionWithInfo", report.CautionCount, report.InfoCount)
                : Format(language, "Integrity.Summary.HasCaution", report.CautionCount);
            return new DetailLine(string.Empty, text, PackageTone.Warning);
        }

        if (report.InfoCount > 0)
        {
            return new DetailLine(
                string.Empty,
                Format(language, "Integrity.Summary.InfoOnly", report.ScannedDllCount, report.InfoCount),
                PackageTone.Good);
        }

        return new DetailLine(
            string.Empty,
            Format(language, "Integrity.Summary.Clean", report.ScannedPackageCount, report.ScannedDllCount),
            PackageTone.Good);
    }

    /// <summary>扫描概况：目标/激活播放集、包数、DLL 数、方法数与耗时。</summary>
    public static string HeaderSummary(ModIntegrityReport report, string language)
    {
        ArgumentNullException.ThrowIfNull(report);

        string name = report.EffectivePlaysetName ?? Strings.Get(language, "Conflicts.NoActivePlayset");
        string key = report.IsTargetActivePlayset ? "Integrity.HeaderSummary" : "Integrity.HeaderSummary.Preview";
        long elapsedMs = Math.Max(0L, (long)Math.Round(report.Elapsed.TotalMilliseconds));

        return Format(
            language,
            key,
            name,
            report.ScannedPackageCount,
            report.ScannedDllCount,
            report.ScannedMethodCount,
            elapsedMs);
    }

    /// <summary>游戏目录 Doorstop / BepInEx 外部注入器环境备注；未检测到时返回 null。</summary>
    public static string? EnvironmentNote(IntegrityEnvironmentInfo environment, string language)
    {
        ArgumentNullException.ThrowIfNull(environment);

        if (!environment.HasExternalInjectorInGameDir)
            return null;

        return Strings.Get(
            language,
            environment.HasBepInExHarmonyInGameDir
                ? "Integrity.Env.ExternalInjectorWithHarmony"
                : "Integrity.Env.ExternalInjector");
    }

    /// <summary>当游戏目录未定位（无法对照 <c>Cities2_Data/Managed</c> 与外部注入器）时的知情说明。</summary>
    public static string? ManagedUnavailableNote(IntegrityEnvironmentInfo environment, string language)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment.ManagedDirectoryAvailable
            ? null
            : Strings.Get(language, "Integrity.Env.ManagedUnavailable");
    }

    /// <summary>按无损 1 对 1 映射表实时将语言无关的 <see cref="IntegrityFinding"/> 渲染为目标语言的中性事实说明。</summary>
    public static string DescribeFinding(IntegrityFinding finding, string language)
    {
        ArgumentNullException.ThrowIfNull(finding);

        string file = finding.Arg0 ?? "?";
        string arg1 = finding.Arg1 ?? string.Empty;
        string arg2 = finding.Arg2 ?? string.Empty;

        return finding.Kind switch
        {
            IntegrityFindingKind.UnreadableAssembly => DescribeUnreadable(finding.SubKind, file, arg1, language),

            IntegrityFindingKind.IncompleteBytecodeInspection => DescribeMalformedIl(finding.SubKind, file, arg1, arg2, language),

            IntegrityFindingKind.ObfuscatedOrPackerSignature => finding.SubKind switch
            {
                "RwxSection" => Format(language, "Integrity.Find.RwxSection", file, arg1),
                _ => Format(language, "Integrity.Find.ObfuscatorSignature", file, arg1),
            },

            IntegrityFindingKind.ModuleGlobalTamper => finding.SubKind switch
            {
                "ModuleCctor" => Format(language, "Integrity.Find.ModuleCctor", file, arg1),
                _ => Format(language, "Integrity.Find.ModuleGlobal", file, arg1),
            },

            IntegrityFindingKind.OverloadOrHomoglyphRenaming => finding.SubKind switch
            {
                "OverloadInduction" => Format(language, "Integrity.Find.OverloadInduction", file, arg1, string.IsNullOrEmpty(arg2) ? "1" : arg2),
                _ => Format(language, "Integrity.Find.Homoglyph", file, arg1, string.IsNullOrEmpty(arg2) ? "1" : arg2),
            },

            IntegrityFindingKind.HiddenOrControlIdentifiers =>
                Format(language, "Integrity.Find.HiddenChars", file, string.IsNullOrEmpty(arg1) ? "1" : arg1),

            IntegrityFindingKind.MixedModeNativeCode =>
                Format(language, "Integrity.Find.MixedMode", file),

            IntegrityFindingKind.IdentityMasquerade => finding.SubKind switch
            {
                "BurstSuffix" => Format(language, "Integrity.Find.MasqueradeBurst", file, arg1),
                "BuiltInFileName" => Format(language, "Integrity.Find.MasqueradeBuiltInFile", file, arg1),
                _ => Format(language, "Integrity.Find.MasqueradeAssemblyName", file, arg1),
            },

            IntegrityFindingKind.SuspiciousNativePInvoke => finding.SubKind switch
            {
                "MergedHarmony" => Format(language, "Integrity.Find.PInvokeHarmony", file, arg1),
                _ => Format(language, "Integrity.Find.PInvokeBusiness", file, arg1),
            },

            IntegrityFindingKind.DynamicEncryptedOrCompiledPayload => DescribeDynamicPayload(finding.SubKind, file, arg1, arg2, language),

            IntegrityFindingKind.PackedNativeLibrary =>
                Format(language, "Integrity.Find.PackedNative", file, arg1),

            IntegrityFindingKind.EmbeddedAssemblyLoader => finding.SubKind switch
            {
                "MergedHarmony" => Format(language, "Integrity.Find.LoaderHarmony", file, arg1),
                "CosturaOrPlain" => Format(language, "Integrity.Find.LoaderCostura", file, arg1),
                _ => Format(language, "Integrity.Find.LoaderUnknown", file, arg1),
            },

            IntegrityFindingKind.DynamicAssemblyEmit => finding.SubKind switch
            {
                "MergedHarmony" => Format(language, "Integrity.Find.DynamicEmitHarmony", file),
                _ => Format(language, "Integrity.Find.DynamicEmitStandalone", file),
            },

            IntegrityFindingKind.SuppressIldasmNotice =>
                Format(language, "Integrity.Find.SuppressIldasm", file),

            IntegrityFindingKind.BundledBuiltInAssembly =>
                Format(language, "Integrity.Find.BundledBuiltIn", file, arg1, arg2),

            _ => file,
        };
    }

    /// <summary>导出完整性检查报告为中性 Markdown（供复制剪贴板分享与复核）。</summary>
    public static string FormatIntegrityMarkdown(ModIntegrityReport report, bool includeInfoItems, string language)
    {
        ArgumentNullException.ThrowIfNull(report);

        string titleName = report.EffectivePlaysetName ?? Strings.Get(language, "Conflicts.NoActivePlayset");
        var sb = new StringBuilder();

        sb.AppendLine(Format(language, "Integrity.Md.Title", EscapeMarkdownInline(titleName)));
        sb.AppendLine();
        sb.Append("- ").AppendLine(StatusBanner(report, language).Value);
        sb.Append("- ").AppendLine(HeaderSummary(report, language));

        if (!string.IsNullOrEmpty(report.PlaysetConfigError))
            sb.Append("- ").AppendLine(Format(language, "Conflicts.PlaysetReadError", report.PlaysetConfigError));

        if (EnvironmentNote(report.Environment, language) is { } envNote)
            sb.Append("- ").AppendLine(envNote);

        if (ManagedUnavailableNote(report.Environment, language) is { } noManaged)
            sb.Append("- ").AppendLine(noManaged);

        List<ModIntegrityItem> visibleItems = includeInfoItems
            ? report.Items.ToList()
            : report.Items.Where(i => i.Severity == IntegritySeverity.Caution).ToList();

        sb.AppendLine();
        if (visibleItems.Count == 0)
        {
            sb.AppendLine(Strings.Get(
                language,
                report.Items.Count > 0 ? "Integrity.NoVisibleItems" : "Integrity.Md.NoItems"));
            return sb.ToString().TrimEnd();
        }

        foreach (ModIntegrityItem item in visibleItems)
        {
            string badge = SeverityBadge(item.Severity, language);
            string ver = VersionLabel(item);
            string verPart = string.IsNullOrEmpty(ver) ? string.Empty : " " + ver;
            string source = SourceLabel(item, language);

            sb.Append("### [").Append(EscapeMarkdownInline(badge)).Append("] ")
              .Append(EscapeMarkdownInline(item.DisplayName))
              .Append(EscapeMarkdownInline(verPart))
              .Append(" · ")
              .AppendLine(EscapeMarkdownInline(source));

            foreach (IntegrityFinding finding in item.Findings)
            {
                if (!includeInfoItems && finding.Severity == IntegritySeverity.Info)
                    continue;

                sb.Append("- ").AppendLine(DescribeFinding(finding, language));
            }

            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    // === 内部渲染辅助 ===

    private static string DescribeUnreadable(string? subKind, string file, string detail, string language) => subKind switch
    {
        "NotPortableExecutable" => Format(language, "Integrity.Find.NotPe", file),
        "OverriddenByLocal" => Format(language, "Integrity.Find.OverriddenByLocal", file, detail),
        _ => string.IsNullOrWhiteSpace(detail)
            ? Format(language, "Integrity.Find.MalformedManagedNoReason", file)
            : Format(language, "Integrity.Find.MalformedManaged", file, detail),
    };

    private static string DescribeMalformedIl(string? subKind, string file, string totalCount, string breakdownCode, string language)
    {
        string categories = TranslateMalformedCategories(breakdownCode, subKind, language);
        string countText = string.IsNullOrWhiteSpace(totalCount) ? "1" : totalCount;
        return string.IsNullOrEmpty(categories)
            ? Format(language, "Integrity.Find.MalformedIlSimple", file, countText)
            : Format(language, "Integrity.Find.MalformedIl", file, countText, categories);
    }

    private static string TranslateMalformedCategories(string breakdownCode, string? subKind, string language)
    {
        string sep = Strings.Get(language, "Startup.ListSeparator");

        if (!string.IsNullOrWhiteSpace(breakdownCode))
        {
            var parts = new List<string>(7);
            foreach (string rawEntry in breakdownCode.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int eq = rawEntry.IndexOf('=');
                if (eq > 0 && eq < rawEntry.Length - 1)
                {
                    string code = rawEntry[..eq];
                    string count = rawEntry[(eq + 1)..];
                    string label = TranslateMalformedCode(code, language);
                    parts.Add($"{label} ({count})");
                }
                else
                {
                    parts.Add(TranslateMalformedCode(rawEntry, language));
                }
            }

            if (parts.Count > 0)
                return string.Join(sep, parts);
        }

        if (!string.IsNullOrWhiteSpace(subKind))
        {
            string[] codes = subKind.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (codes.Length > 0)
                return string.Join(sep, codes.Select(c => TranslateMalformedCode(c, language)));
        }

        return string.Empty;
    }

    private static string TranslateMalformedCode(string code, string language) => code switch
    {
        "MethodBody" or "Opcode" or "Token" or "UserString" or "Signature" or "Recursion" or "Resource" =>
            Strings.Get(language, "Integrity.MalformedPart." + code),
        _ => code,
    };

    private static string DescribeDynamicPayload(string? subKind, string file, string detail, string shellLiterals, string language)
    {
        if (string.Equals(subKind, "ShellExec", StringComparison.Ordinal))
        {
            return Format(
                language,
                "Integrity.Find.PayloadShellExec",
                file,
                string.IsNullOrWhiteSpace(shellLiterals) ? "Process.Start" : shellLiterals);
        }

        const string shellSuffix = "+ShellExec";
        bool hasShellAddendum = subKind != null && subKind.EndsWith(shellSuffix, StringComparison.Ordinal);
        string baseSubKind = hasShellAddendum ? subKind![..^shellSuffix.Length] : (subKind ?? string.Empty);

        string mainText = baseSubKind switch
        {
            "Network" => Format(language, "Integrity.Find.PayloadNetwork", file, detail),
            "RuntimeCompile" => Format(language, "Integrity.Find.PayloadRuntimeCompile", file, detail),
            _ => Format(language, "Integrity.Find.PayloadEncrypted", file, detail),
        };

        if (hasShellAddendum && !string.IsNullOrWhiteSpace(shellLiterals))
            return mainText + Gap(language) + Format(language, "Integrity.Find.PayloadShellAddendum", shellLiterals);

        return mainText;
    }

    private static string EscapeMarkdownInline(string text) =>
        text.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);

    private static string Gap(string language) =>
        language is UiLanguage.SimplifiedChinese or UiLanguage.TraditionalChinese ? string.Empty : " ";

    private static string Format(string language, string key, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, Strings.Get(language, key), args);
}
