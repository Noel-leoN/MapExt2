using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.PortableExecutable;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Integrity;
using MapExTools.Core.Localization;
using MapExTools.Core.Packages;
using MapExTools.Tests.Conflicts;

namespace MapExTools.Tests.Integrity;

public sealed class IntegrityTextTests
{
    private static readonly IntegrityFinding[] s_allFindings =
    [
        new(IntegrityFindingKind.UnreadableAssembly, IntegritySeverity.Caution, "MalformedManaged", "Broken.dll", "Bad metadata header"),
        new(IntegrityFindingKind.UnreadableAssembly, IntegritySeverity.Caution, "MalformedManaged", "EmptyReason.dll", null),
        new(IntegrityFindingKind.UnreadableAssembly, IntegritySeverity.Info, "NotPortableExecutable", "libmac.dll"),
        new(IntegrityFindingKind.UnreadableAssembly, IntegritySeverity.Info, "OverriddenByLocal", "Helper.dll", "MyLocalMod"),
        new(IntegrityFindingKind.IncompleteBytecodeInspection, IntegritySeverity.Caution, "MethodBody+Opcode+Token+UserString+Signature+Recursion+Resource", "Corrupt.dll", "7", "MethodBody=1,Opcode=1,Token=1,UserString=1,Signature=1,Recursion=1,Resource=1"),
        new(IntegrityFindingKind.IncompleteBytecodeInspection, IntegritySeverity.Caution, "Opcode+Token", "CorruptFallback.dll", "2", null),
        new(IntegrityFindingKind.ObfuscatedOrPackerSignature, IntegritySeverity.Caution, "Signature", "Obf.dll", "ConfusedByAttribute"),
        new(IntegrityFindingKind.ObfuscatedOrPackerSignature, IntegritySeverity.Caution, "RwxSection", "Pack.dll", ".text"),
        new(IntegrityFindingKind.ModuleGlobalTamper, IntegritySeverity.Caution, "ModuleGlobal", "ModA.dll", "InitPayload"),
        new(IntegrityFindingKind.ModuleGlobalTamper, IntegritySeverity.Caution, "ModuleCctor", "ModB.dll", "stind"),
        new(IntegrityFindingKind.OverloadOrHomoglyphRenaming, IntegritySeverity.Caution, "OverloadInduction", "ModC.dll", "Evil.Run", "3"),
        new(IntegrityFindingKind.OverloadOrHomoglyphRenaming, IntegritySeverity.Caution, "Homoglyph", "ModD.dll", "Il1lI1lI", "5"),
        new(IntegrityFindingKind.HiddenOrControlIdentifiers, IntegritySeverity.Caution, "HiddenChars", "ModE.dll", "4", "\u200B"),
        new(IntegrityFindingKind.MixedModeNativeCode, IntegritySeverity.Caution, "MixedMode", "Mixed.dll"),
        new(IntegrityFindingKind.IdentityMasquerade, IntegritySeverity.Caution, "AssemblyName", "Fake.dll", "System.Core"),
        new(IntegrityFindingKind.IdentityMasquerade, IntegritySeverity.Caution, "HarmonyFileName", "0Harmony.dll", "EvilMod"),
        new(IntegrityFindingKind.IdentityMasquerade, IntegritySeverity.Caution, "BuiltInFileName", "System.Xml.dll", "EvilMod"),
        new(IntegrityFindingKind.IdentityMasquerade, IntegritySeverity.Caution, "BurstSuffix", "Evil_win_x86_64.dll", "EvilMod"),
        new(IntegrityFindingKind.SuspiciousNativePInvoke, IntegritySeverity.Caution, "Business", "Native.dll", "VirtualProtect, IsDebuggerPresent"),
        new(IntegrityFindingKind.SuspiciousNativePInvoke, IntegritySeverity.Info, "MergedHarmony", "HarmonyMerged.dll", "VirtualProtect"),
        new(IntegrityFindingKind.DynamicEncryptedOrCompiledPayload, IntegritySeverity.Caution, "EncryptedOrResource", "Dyn1.dll", "Assembly.Load + Aes"),
        new(IntegrityFindingKind.DynamicEncryptedOrCompiledPayload, IntegritySeverity.Caution, "EncryptedOrResource+ShellExec", "Dyn2.dll", "Assembly.Load + Aes", "cmd"),
        new(IntegrityFindingKind.DynamicEncryptedOrCompiledPayload, IntegritySeverity.Caution, "Network", "Dyn3.dll", "Assembly.Load + HttpClient"),
        new(IntegrityFindingKind.DynamicEncryptedOrCompiledPayload, IntegritySeverity.Caution, "Network+ShellExec", "Dyn4.dll", "Assembly.Load + HttpClient", "powershell"),
        new(IntegrityFindingKind.DynamicEncryptedOrCompiledPayload, IntegritySeverity.Caution, "RuntimeCompile", "Dyn5.dll", "CSharpCodeProvider..ctor"),
        new(IntegrityFindingKind.DynamicEncryptedOrCompiledPayload, IntegritySeverity.Caution, "ShellExec", "Dyn6.dll", "Process.Start", "powershell"),
        new(IntegrityFindingKind.PackedNativeLibrary, IntegritySeverity.Caution, "Section", "native_packed.dll", "UPX0, UPX1"),
        new(IntegrityFindingKind.HarmonyAssemblyIssue, IntegritySeverity.Caution, "WrongVersion", "0Harmony.dll", "2.3.6"),
        new(IntegrityFindingKind.HarmonyAssemblyIssue, IntegritySeverity.Caution, "BundledHarmonyX", "0Harmony.dll", "2.9.0", "HarmonyX"),
        new(IntegrityFindingKind.HarmonyAssemblyIssue, IntegritySeverity.Caution, "WrongTargetFramework", "0Harmony.dll", "net5.0"),
        new(IntegrityFindingKind.HarmonyAssemblyIssue, IntegritySeverity.Caution, "UnofficialOrModified", "0Harmony.dll", "AABBCCDDEEFF"),
        new(IntegrityFindingKind.EmbeddedAssemblyLoader, IntegritySeverity.Info, "MergedHarmony", "Merged.dll", "Assembly.Load"),
        new(IntegrityFindingKind.EmbeddedAssemblyLoader, IntegritySeverity.Info, "CosturaOrPlain", "CosturaMod.dll", "Assembly.Load"),
        new(IntegrityFindingKind.EmbeddedAssemblyLoader, IntegritySeverity.Info, "UnknownSource", "PlainLoad.dll", "Assembly.Load"),
        new(IntegrityFindingKind.DynamicAssemblyEmit, IntegritySeverity.Info, "MergedHarmony", "Merged.dll"),
        new(IntegrityFindingKind.DynamicAssemblyEmit, IntegritySeverity.Info, "Standalone", "CodeGen.dll"),
        new(IntegrityFindingKind.SuppressIldasmNotice, IntegritySeverity.Info, null, "Suppressed.dll"),
    ];

    [Theory]
    [InlineData(UiLanguage.English)]
    [InlineData(UiLanguage.SimplifiedChinese)]
    [InlineData(UiLanguage.TraditionalChinese)]
    public void RenderAll15FindingKinds_ProducesNonEmptyNeutralTextAndPassesForbiddenWordGuard(string lang)
    {
        // 确保测试夹具覆盖全部 15 种 IntegrityFindingKind
        HashSet<IntegrityFindingKind> coveredKinds = s_allFindings.Select(f => f.Kind).ToHashSet();
        Assert.Equal(Enum.GetValues<IntegrityFindingKind>().Length, coveredKinds.Count);

        foreach (IntegrityFinding f in s_allFindings)
        {
            string desc = IntegrityText.DescribeFinding(f, lang);
            Assert.False(string.IsNullOrWhiteSpace(desc));
            Assert.DoesNotContain("Integrity.", desc, StringComparison.Ordinal);
            Assert.DoesNotContain("Conflicts.", desc, StringComparison.Ordinal);
            Assert.DoesNotContain("{", desc, StringComparison.Ordinal);

            // 严格禁词守卫（与 ConflictTextTests 同步，禁用 protected / 受保护 / 受保護 及 Larger Map）
            AssertForbiddenWords(desc);
        }

        foreach (IntegritySeverity sev in Enum.GetValues<IntegritySeverity>())
        {
            string badge = IntegrityText.SeverityBadge(sev, lang);
            Assert.False(string.IsNullOrWhiteSpace(badge));
            Assert.DoesNotContain("Integrity.", badge, StringComparison.Ordinal);
            AssertForbiddenWords(badge);
        }
    }

    [Fact]
    public void Pos13_CachedAssemblyResult_RendersIndependentlyAcrossAllThreeLanguagesWithoutCrossTalk()
    {
        // 构造一份带 RWX 段与畸形 IL 的真实内存程序集并只扫描一次（模拟跨语言缓存）
        byte[] marker = [0x00, 0x00, 0x00, 0x00, 0x2A];
        byte[] badOp = [0xF9, 0x00, 0x00, 0x00, 0x2A];
        byte[] dll = SyntheticModBuilder.PatchManagedPeFirstSection(
            SyntheticModBuilder.BuildModAssemblyWithIlPatch(
                "CachedLangSwitchMod",
                new Version(1, 0, 0),
                (mod, _) =>
                {
                    TypeBuilder tb = mod.DefineType("Sample.Worker", TypeAttributes.Public | TypeAttributes.Class);
                    MethodBuilder mb = tb.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                    ILGenerator il = mb.GetILGenerator();
                    il.Emit(OpCodes.Nop);
                    il.Emit(OpCodes.Nop);
                    il.Emit(OpCodes.Nop);
                    il.Emit(OpCodes.Nop);
                    il.Emit(OpCodes.Ret);
                    tb.CreateType();
                },
                marker,
                badOp),
            addCharacteristics: SectionCharacteristics.MemExecute | SectionCharacteristics.MemWrite);

        AssemblyIntegrityResult cached = AssemblyIntegrityScanner.InspectBytes(
            dll,
            "CachedLangSwitchMod.dll",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(cached.Signals.Count >= 2);
        List<IntegrityFinding> findings = cached.Signals.Select(s => s.ToFinding()).ToList();

        foreach (IntegrityFinding finding in findings)
        {
            string en = IntegrityText.DescribeFinding(finding, UiLanguage.English);
            string hans = IntegrityText.DescribeFinding(finding, UiLanguage.SimplifiedChinese);
            string hant = IntegrityText.DescribeFinding(finding, UiLanguage.TraditionalChinese);

            Assert.NotEqual(en, hans);
            Assert.NotEqual(en, hant);
            Assert.NotEqual(hans, hant);

            // 英文结果不含中文字符，中文结果不残留英文枚举分类词（如 MalformedPart 原始码）
            Assert.DoesNotContain("程序集", en, StringComparison.Ordinal);
            Assert.DoesNotContain("組件", en, StringComparison.Ordinal);
            Assert.Contains("CachedLangSwitchMod.dll", en, StringComparison.Ordinal);
            Assert.Contains("CachedLangSwitchMod.dll", hans, StringComparison.Ordinal);
            Assert.Contains("CachedLangSwitchMod.dll", hant, StringComparison.Ordinal);

            if (finding.Kind == IntegrityFindingKind.IncompleteBytecodeInspection)
            {
                Assert.Contains("Opcode", finding.SubKind);
                Assert.DoesNotContain("Opcode=", hans, StringComparison.Ordinal);
                Assert.DoesNotContain("Opcode=", hant, StringComparison.Ordinal);
                Assert.Contains("IL", hans, StringComparison.Ordinal);
            }

            AssertForbiddenWords(en);
            AssertForbiddenWords(hans);
            AssertForbiddenWords(hant);
        }
    }

    [Fact]
    public void Pos13_AllIntegrityStringTableEntries_PassForbiddenWordGuard()
    {
        foreach (string key in Strings.Keys)
        {
            if (!key.StartsWith("Integrity.", StringComparison.Ordinal) &&
                !key.StartsWith("Conflicts.View.Integrity", StringComparison.Ordinal) &&
                !key.StartsWith("Conflicts.IntegrityHint.", StringComparison.Ordinal) &&
                key != "Cli.Usage.CheckIntegrity")
            {
                continue;
            }

            foreach (string value in Strings.GetAll(key))
                AssertForbiddenWords(value);
        }
    }

    [Theory]
    [InlineData(UiLanguage.English)]
    [InlineData(UiLanguage.SimplifiedChinese)]
    [InlineData(UiLanguage.TraditionalChinese)]
    public void StatusBanner_HeaderSummary_AndMarkdownExport_RenderCleanly(string lang)
    {
        var cautionItem = new ModIntegrityItem(
            "pdx_mods:90001",
            "Suspect Mod",
            ModInstallSource.PdxMods,
            "90001",
            "1.2.3",
            @"D:\Mods\90001_1",
            IntegritySeverity.Caution,
            [s_allFindings[7], s_allFindings[21]]);

        var infoItem = new ModIntegrityItem(
            "usermods:LocalPack",
            "Local Helper",
            ModInstallSource.UserMods,
            null,
            null,
            @"D:\Mods\LocalPack",
            IntegritySeverity.Info,
            [s_allFindings[^1]]);

        var reportWithBoth = new ModIntegrityReport(
            EffectivePlaysetId: "ps-2",
            EffectivePlaysetName: "Preview Set",
            IsTargetActivePlayset: false,
            ScannedPackageCount: 10,
            ScannedDllCount: 25,
            ScannedMethodCount: 4200,
            Elapsed: TimeSpan.FromMilliseconds(42.4),
            ScannedAtUtc: DateTime.UtcNow,
            Items: [cautionItem, infoItem],
            CautionCount: 1,
            InfoCount: 1);

        DetailLine cautionBanner = IntegrityText.StatusBanner(reportWithBoth, lang);
        Assert.Equal(PackageTone.Warning, cautionBanner.Tone);
        Assert.Contains("1", cautionBanner.Value, StringComparison.Ordinal);
        Assert.Contains("Harmony", cautionBanner.Value, StringComparison.Ordinal);
        AssertForbiddenWords(cautionBanner.Value);

        string header = IntegrityText.HeaderSummary(reportWithBoth, lang);
        Assert.Contains("Preview Set", header, StringComparison.Ordinal);
        Assert.Contains("25", header, StringComparison.Ordinal);
        Assert.Contains("4200", header, StringComparison.Ordinal);
        Assert.Contains("42", header, StringComparison.Ordinal);

        string scopeNote = IntegrityText.ScopeNote(lang);
        Assert.False(string.IsNullOrWhiteSpace(scopeNote));
        Assert.DoesNotContain("Integrity.", scopeNote, StringComparison.Ordinal);
        AssertForbiddenWords(scopeNote);

        // 范围说明末尾接实验性免责声明（界面结果区、命令行输出与复制的报告共用）
        string disclaimer = Strings.Get(lang, "Integrity.Disclaimer");
        Assert.StartsWith(Strings.Get(lang, "Integrity.ScopeNote"), scopeNote, StringComparison.Ordinal);
        Assert.EndsWith(disclaimer, scopeNote, StringComparison.Ordinal);

        // Markdown：仅 Caution vs 含 Info（均包含检查范围说明与免责声明）
        string mdCautionOnly = IntegrityText.FormatIntegrityMarkdown(reportWithBoth, includeInfoItems: false, lang);
        Assert.Contains("Preview Set", mdCautionOnly, StringComparison.Ordinal);
        Assert.Contains(scopeNote, mdCautionOnly, StringComparison.Ordinal);
        Assert.Contains(disclaimer, mdCautionOnly, StringComparison.Ordinal);
        Assert.Contains("Suspect Mod", mdCautionOnly, StringComparison.Ordinal);
        Assert.Contains("v1.2.3", mdCautionOnly, StringComparison.Ordinal);
        Assert.Contains(IntegrityText.SeverityBadge(IntegritySeverity.Caution, lang), mdCautionOnly, StringComparison.Ordinal);
        Assert.DoesNotContain("Local Helper", mdCautionOnly, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", mdCautionOnly, StringComparison.Ordinal);
        AssertForbiddenWords(mdCautionOnly);

        string mdAll = IntegrityText.FormatIntegrityMarkdown(reportWithBoth, includeInfoItems: true, lang);
        Assert.Contains("Local Helper", mdAll, StringComparison.Ordinal);
        Assert.Contains(IntegrityText.SeverityBadge(IntegritySeverity.Info, lang), mdAll, StringComparison.Ordinal);
        AssertForbiddenWords(mdAll);

        // InfoOnly & Clean 摘要分支
        var infoOnlyReport = reportWithBoth with
        {
            IsTargetActivePlayset = true,
            Items = [infoItem],
            CautionCount = 0,
            InfoCount = 1,
        };
        Assert.Equal(PackageTone.Good, IntegrityText.StatusBanner(infoOnlyReport, lang).Tone);
        string mdNoVisible = IntegrityText.FormatIntegrityMarkdown(infoOnlyReport, includeInfoItems: false, lang);
        Assert.Contains(Strings.Get(lang, "Integrity.Md.CautionOnlyNone"), mdNoVisible, StringComparison.Ordinal);
        Assert.DoesNotContain(Strings.Get(lang, "Integrity.NoVisibleItems"), mdNoVisible, StringComparison.Ordinal);

        var cleanReport = infoOnlyReport with { Items = [], InfoCount = 0 };
        Assert.Equal(PackageTone.Good, IntegrityText.StatusBanner(cleanReport, lang).Tone);
        string mdClean = IntegrityText.FormatIntegrityMarkdown(cleanReport, includeInfoItems: true, lang);
        Assert.Contains(Strings.Get(lang, "Integrity.Md.NoItems"), mdClean, StringComparison.Ordinal);
    }

    private static void AssertForbiddenWords(string text)
    {
        Assert.DoesNotContain("受保护", text, StringComparison.Ordinal);
        Assert.DoesNotContain("受保護", text, StringComparison.Ordinal);
        Assert.DoesNotContain("protected", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Larger Map", text, StringComparison.OrdinalIgnoreCase);
    }
}
