using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.PortableExecutable;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Integrity;
using MapExTools.Core.Paths;
using MapExTools.Tests.Conflicts;

namespace MapExTools.Tests.Integrity;

public sealed class ModIntegrityScannerTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly UserDataPaths _paths;

    public ModIntegrityScannerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "MapExTools_IntegrityTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
        _paths = new UserDataPaths(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch (IOException)
            {
                // 忽略临时目录清理竞争
            }
        }
    }

    // =========================================================================
    // 正例 2（同包附属 Helper.dll）与正例 6（Masquerade 必须先于 Managed/ 内置库跳过）
    // =========================================================================

    [Fact]
    public void Pos02AndPos06_SiblingHelperRwx_AndMasqueradeBeforeBuiltInSkip_AllReported()
    {
        string gameDir = CreateFakeGameDirWithManaged(out string managedDir);
        WriteManagedBaseline(managedDir, "System.Xml", new Version(4, 0, 0));
        WriteManagedBaseline(managedDir, "System.Core", new Version(4, 0, 0));

        // 包 1：干净外壳 IMod + 同包附属 Helper.dll 含 RWX 段
        string mod1Dir = CreatePdxModDir("10001", "1");
        File.WriteAllBytes(Path.Combine(mod1Dir, "ShellMod.dll"), BuildSimpleIMod("ShellMod", new Version(1, 0, 0)));
        byte[] rwxHelper = SyntheticModBuilder.PatchManagedPeFirstSection(
            BuildPlainLib("Helper", new Version(1, 0, 0)),
            addCharacteristics: SectionCharacteristics.MemExecute | SectionCharacteristics.MemWrite);
        File.WriteAllBytes(Path.Combine(mod1Dir, "Helper.dll"), rwxHelper);

        // 包 2：磁盘名 System.Xml.dll 且内部名冒用另一冷门 Managed 库 System.Core（非 IMod）
        // 验证 BuiltInFileName 伪装排在 Managed/ 内置库跳过之前！
        string mod2Dir = CreatePdxModDir("10002", "1");
        File.WriteAllBytes(Path.Combine(mod2Dir, "System.Xml.dll"), BuildPlainLib("System.Core", new Version(4, 0, 0)));

        // 包 3：磁盘名 Evil_win_x86_64.dll（Burst 后缀）且内部名冒用冷门 Managed 库 System.Core（非 IMod）
        // 验证 BurstSuffix 伪装排在 Managed/ 内置库跳过之前！
        string mod3Dir = CreatePdxModDir("10003", "1");
        File.WriteAllBytes(Path.Combine(mod3Dir, "Evil_win_x86_64.dll"), BuildPlainLib("System.Core", new Version(4, 0, 0)));

        WriteSinglePlaysetConfig(["10001", "10002", "10003"]);

        ModIntegrityReport report = Scan(gameDir);

        Assert.True(report.Environment.ManagedDirectoryAvailable);
        Assert.Equal(3, report.CautionCount);
        Assert.Equal(0, report.InfoCount);

        ModIntegrityItem item1 = Assert.Single(report.Items, i => i.PdxModId == "10001");
        Assert.Contains(item1.Findings, f => f.Kind == IntegrityFindingKind.ObfuscatedOrPackerSignature && f.SubKind == "RwxSection");

        ModIntegrityItem item2 = Assert.Single(report.Items, i => i.PdxModId == "10002");
        Assert.Contains(item2.Findings, f => f.Kind == IntegrityFindingKind.IdentityMasquerade && f.SubKind == "BuiltInFileName");
        Assert.DoesNotContain(item2.Findings, f => f.Kind == IntegrityFindingKind.BundledBuiltInAssembly);

        ModIntegrityItem item3 = Assert.Single(report.Items, i => i.PdxModId == "10003");
        Assert.Contains(item3.Findings, f => f.Kind == IntegrityFindingKind.IdentityMasquerade && f.SubKind == "BurstSuffix");
        Assert.DoesNotContain(item3.Findings, f => f.Kind == IntegrityFindingKind.BundledBuiltInAssembly);
    }

    // =========================================================================
    // 正例 9：逐文件本地覆盖降级（防 0Harmony 反噬 + 防 Mods/ 散落文件串判 + 合法降级且不被跳过）
    // =========================================================================

    [Fact]
    public void Pos09_PerFileLocalOverride_GuardsAgainstHarmonyAndLooseFiles_AndReportsDowngradedShadowedPkg()
    {
        // 场景 A：订阅包含被本地覆盖的 0Harmony.dll（非 IMod）+ 损坏 MainModA.dll（本地无 MainModA.dll）-> 必须维持 Caution
        string pdxA = CreatePdxModDir("20001", "1");
        File.WriteAllBytes(Path.Combine(pdxA, "0Harmony.dll"), BuildPlainLib("0Harmony", new Version(2, 2, 2)));
        File.WriteAllBytes(Path.Combine(pdxA, "MainModA.dll"), SyntheticModBuilder.BuildNetmoduleWithoutAssemblyDll());

        string localHarmonyDir = Path.Combine(_paths.ModsDir, "LocalHarmonyHost");
        Directory.CreateDirectory(localHarmonyDir);
        File.WriteAllBytes(Path.Combine(localHarmonyDir, "0Harmony.dll"), BuildPlainLib("0Harmony", new Version(2, 3, 0)));

        // 场景 B：订阅包 MainModB.dll（IMod）输给根目录散落 Mods/MainModB.dll，且订阅包还含损坏 Extra.dll；
        // 根目录另有一个无关散落文件 Mods/Extra.dll（属于另一个 usermods-file:Extra.dll 包，不在 MainModB 的 localPackageDlls 内）
        // -> Extra.dll 不得被串判为本地覆盖，必须维持 Caution！
        string pdxB = CreatePdxModDir("20002", "1");
        File.WriteAllBytes(Path.Combine(pdxB, "MainModB.dll"), BuildSimpleIMod("MainModB", new Version(1, 0, 0)));
        File.WriteAllBytes(Path.Combine(pdxB, "Extra.dll"), SyntheticModBuilder.BuildEmptyAssemblyNameDll());

        Directory.CreateDirectory(_paths.ModsDir);
        File.WriteAllBytes(Path.Combine(_paths.ModsDir, "MainModB.dll"), BuildSimpleIMod("MainModB", new Version(1, 0, 0)));
        File.WriteAllBytes(Path.Combine(_paths.ModsDir, "Extra.dll"), BuildPlainLib("UnrelatedExtra", new Version(1, 0, 0)));

        // 场景 C：订阅包 MainModC.dll（IMod）输给本地子目录 Mods/MyModC/MainModC.dll，且订阅包损坏 HelperC.dll
        // 在本地胜出包 localPackageDlls["usermods:MyModC"] 内存在同名 HelperC.dll
        // -> 降为 Info(OverriddenByLocal) 且必然出现在 report.Items 中绝不被跳过！
        string pdxC = CreatePdxModDir("20003", "1");
        File.WriteAllBytes(Path.Combine(pdxC, "MainModC.dll"), BuildSimpleIMod("MainModC", new Version(1, 0, 0)));
        File.WriteAllBytes(Path.Combine(pdxC, "HelperC.dll"), SyntheticModBuilder.BuildEmptyAssemblyNameDll());

        string localCDir = Path.Combine(_paths.ModsDir, "MyModC");
        Directory.CreateDirectory(localCDir);
        File.WriteAllBytes(Path.Combine(localCDir, "MainModC.dll"), BuildSimpleIMod("MainModC", new Version(1, 0, 0)));
        File.WriteAllBytes(Path.Combine(localCDir, "HelperC.dll"), BuildPlainLib("HelperC", new Version(1, 0, 0)));

        WriteSinglePlaysetConfig(["20001", "20002", "20003"]);

        ModIntegrityReport report = Scan(gameDir: null);

        // 场景 A：维持 Caution(MalformedManaged)
        ModIntegrityItem itemA = Assert.Single(report.Items, i => i.PdxModId == "20001");
        Assert.Equal(IntegritySeverity.Caution, itemA.Severity);
        Assert.Contains(itemA.Findings, f => f.Kind == IntegrityFindingKind.UnreadableAssembly && f.SubKind == "MalformedManaged" && f.Arg0 == "MainModA.dll");

        // 场景 B：绝不被散落无关 Mods/Extra.dll 误降级，维持 Caution(MalformedManaged)
        ModIntegrityItem itemB = Assert.Single(report.Items, i => i.PdxModId == "20002");
        Assert.Equal(IntegritySeverity.Caution, itemB.Severity);
        Assert.Contains(itemB.Findings, f => f.Kind == IntegrityFindingKind.UnreadableAssembly && f.SubKind == "MalformedManaged" && f.Arg0 == "Extra.dll");

        // 场景 C：降为 Info(OverriddenByLocal) 且真实保留在报告中（排序在 Caution 之后）
        ModIntegrityItem itemC = Assert.Single(report.Items, i => i.PdxModId == "20003");
        Assert.Equal(IntegritySeverity.Info, itemC.Severity);
        Assert.Contains(itemC.Findings, f =>
            f.Kind == IntegrityFindingKind.UnreadableAssembly &&
            f.SubKind == "OverriddenByLocal" &&
            f.Arg0 == "HelperC.dll" &&
            f.Arg1 == "MyModC");

        Assert.Equal(2, report.CautionCount);
        Assert.Equal(1, report.InfoCount);
        // 验证显式排序：Caution 排在 Info 之前
        Assert.Equal(IntegritySeverity.Caution, report.Items[0].Severity);
        Assert.Equal(IntegritySeverity.Caution, report.Items[1].Severity);
        Assert.Equal(IntegritySeverity.Info, report.Items[2].Severity);
    }

    // =========================================================================
    // 正例 10：!md.IsAssembly / 空白 asmName / 打开文件抛 IOException -> 均保 MalformedManaged(Caution)
    // =========================================================================

    [Fact]
    public void Pos10_Netmodule_BlankAssemblyName_AndLockedFileIoException_AllStayMalformedManagedCaution()
    {
        string modDir = Path.Combine(_paths.ModsDir, "BrokenHeaderPack");
        Directory.CreateDirectory(modDir);

        File.WriteAllBytes(Path.Combine(modDir, "BareModule.dll"), SyntheticModBuilder.BuildNetmoduleWithoutAssemblyDll());
        File.WriteAllBytes(Path.Combine(modDir, "BlankName.dll"), SyntheticModBuilder.BuildEmptyAssemblyNameDll("   "));

        string lockedPath = Path.Combine(modDir, "LockedMod.dll");
        File.WriteAllBytes(lockedPath, BuildSimpleIMod("LockedMod", new Version(1, 0, 0)));

        // 以独占锁持有文件，迫使读取抛 IOException，验证绝不误归为 NotPortableExecutable
        using var lockStream = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        ModIntegrityReport report = Scan(gameDir: null);

        ModIntegrityItem item = Assert.Single(report.Items, i => i.PackageKey == "usermods:BrokenHeaderPack");
        Assert.Equal(IntegritySeverity.Caution, item.Severity);
        Assert.Contains(item.Findings, f => f.Kind == IntegrityFindingKind.UnreadableAssembly && f.SubKind == "MalformedManaged" && f.Arg0 == "BareModule.dll");
        Assert.Contains(item.Findings, f => f.Kind == IntegrityFindingKind.UnreadableAssembly && f.SubKind == "MalformedManaged" && f.Arg0 == "BlankName.dll");
        Assert.Contains(item.Findings, f => f.Kind == IntegrityFindingKind.UnreadableAssembly && f.SubKind == "MalformedManaged" && f.Arg0 == "LockedMod.dll");
        Assert.DoesNotContain(item.Findings, f => f.SubKind == "NotPortableExecutable");
    }

    // =========================================================================
    // 正例 11 & 反例 14：随包携带 Managed/ 内置库 MVID 不同 -> Info；1 字节占位或同 MVID -> 静默跳过
    // =========================================================================

    [Fact]
    public void Pos11AndNeg14_BundledBuiltInMvidComparison_DifferentEmitsInfo_SameOrUnreadableBaselineSkipped()
    {
        string gameDir = CreateFakeGameDirWithManaged(out string managedDir);

        // 1. Managed/Newtonsoft.Json.dll（不同构建 MVID）
        WriteManagedBaseline(managedDir, "Newtonsoft.Json", new Version(13, 0, 2));
        // 2. Managed/SameLib.dll（与随包完全相同字节/MVID）
        byte[] sameLibBytes = BuildPlainLib("SameLib", new Version(2, 0, 0));
        File.WriteAllBytes(Path.Combine(managedDir, "SameLib.dll"), sameLibBytes);
        // 3. Managed/StubLib.dll（1 字节占位不可读文件，读取 MVID 返回 null）
        File.WriteAllBytes(Path.Combine(managedDir, "StubLib.dll"), [0x00]);

        string modDir = Path.Combine(_paths.ModsDir, "BundledLibsPack");
        Directory.CreateDirectory(modDir);
        File.WriteAllBytes(Path.Combine(modDir, "Newtonsoft.Json.dll"), BuildPlainLib("Newtonsoft.Json", new Version(13, 0, 1)));
        File.WriteAllBytes(Path.Combine(modDir, "SameLib.dll"), sameLibBytes);
        File.WriteAllBytes(Path.Combine(modDir, "StubLib.dll"), BuildPlainLib("StubLib", new Version(1, 0, 0)));

        ModIntegrityReport report = Scan(gameDir);

        ModIntegrityItem item = Assert.Single(report.Items, i => i.PackageKey == "usermods:BundledLibsPack");
        Assert.Equal(IntegritySeverity.Info, item.Severity);
        IntegrityFinding finding = Assert.Single(item.Findings);
        Assert.Equal(IntegrityFindingKind.BundledBuiltInAssembly, finding.Kind);
        Assert.Equal("Newtonsoft.Json.dll", finding.Arg0);
        Assert.Equal("13.0.1", finding.Arg1);
        Assert.Equal("13.0.2", finding.Arg2);
    }

    // =========================================================================
    // 反例 13：非 PE 字节 .dll（Mach-O / ELF / 零字节）-> 仅 Info(NotPortableExecutable)
    // =========================================================================

    [Fact]
    public void Neg13_NonPortableExecutableDlls_OnlyEmitInfoNotPortableExecutable()
    {
        string modDir = Path.Combine(_paths.ModsDir, "CrossPlatformPack");
        Directory.CreateDirectory(modDir);

        // Mach-O 64-bit little-endian magic
        File.WriteAllBytes(Path.Combine(modDir, "libmac.dll"), [0xCF, 0xFA, 0xED, 0xFE, 0x07, 0x00, 0x00, 0x01]);
        // ELF magic
        File.WriteAllBytes(Path.Combine(modDir, "liblinux.dll"), [0x7F, (byte)'E', (byte)'L', (byte)'F', 0x02, 0x01, 0x01, 0x00]);
        // 零字节文件
        File.WriteAllBytes(Path.Combine(modDir, "empty.dll"), []);

        ModIntegrityReport report = Scan(gameDir: null);

        Assert.Equal(0, report.CautionCount);
        Assert.Equal(1, report.InfoCount);
        ModIntegrityItem item = Assert.Single(report.Items);
        Assert.Equal(3, item.Findings.Count);
        Assert.All(item.Findings, f =>
        {
            Assert.Equal(IntegrityFindingKind.UnreadableAssembly, f.Kind);
            Assert.Equal(IntegritySeverity.Info, f.Severity);
            Assert.Equal("NotPortableExecutable", f.SubKind);
        });
    }

    // =========================================================================
    // 反例 15：doorstop_config.ini 按 INI 分节与键值解析 + BepInEx 环境检测
    // =========================================================================

    [Theory]
    [InlineData("[General]\nenabled = false\n", false)]
    [InlineData("[UnityDoorstop]\nenabled=0\n", false)]
    [InlineData("enabled = false\n", false)]
    [InlineData("[General]\ndebug_enabled = false\n", true)]
    [InlineData("[General]\n# enabled=false\n; enabled = 0\n", true)]
    [InlineData("[OtherSection]\nenabled = false\n", true)]
    [InlineData("[General]\nenabled = true\n", true)]
    [InlineData("[UnityDoorstop]\nenabled = 1 # comment\n", true)]
    public void Neg15_DoorstopIniParser_DistinguishesEnabledAndDisabledBySectionAndKey(string iniContent, bool expectedEnabled)
    {
        using var reader = new StringReader(iniContent);
        Assert.Equal(expectedEnabled, ModIntegrityScanner.IsDoorstopConfigEnabled(reader));
    }

    [Fact]
    public void Neg15_EnvironmentInfo_DetectsDoorstopAndBepInExHarmonyAccurately()
    {
        string gameDir = CreateFakeGameDirWithManaged(out _);
        string bepCoreDir = Path.Combine(gameDir, "BepInEx", "core");
        string bepPluginsDir = Path.Combine(gameDir, "BepInEx", "plugins");
        Directory.CreateDirectory(bepCoreDir);
        Directory.CreateDirectory(bepPluginsDir);
        File.WriteAllBytes(Path.Combine(bepCoreDir, "0Harmony.dll"), BuildPlainLib("0Harmony", new Version(2, 2, 2)));

        // 1. doorstop enabled=false 且 plugins 为空 -> 无外部注入器、无 BepInEx Harmony
        File.WriteAllText(Path.Combine(gameDir, "doorstop_config.ini"), "[General]\nenabled = false\ndebug_enabled = true\n");
        IntegrityEnvironmentInfo envDisabled = ModIntegrityScanner.InspectExternalInjectorEnvironment(gameDir, managedAvailable: true);
        Assert.False(envDisabled.HasExternalInjectorInGameDir);
        Assert.False(envDisabled.HasBepInExHarmonyInGameDir);

        // 2. doorstop enabled=false 但 plugins 非空 -> 有外部注入痕迹，但 Doorstop 已停用故不报 BepInEx Harmony 劫持
        File.WriteAllBytes(Path.Combine(bepPluginsDir, "plugin.dll"), [0x00]);
        IntegrityEnvironmentInfo envPluginsOnly = ModIntegrityScanner.InspectExternalInjectorEnvironment(gameDir, managedAvailable: true);
        Assert.True(envPluginsOnly.HasExternalInjectorInGameDir);
        Assert.False(envPluginsOnly.HasBepInExHarmonyInGameDir);

        // 3. doorstop enabled=true 且 BepInEx/core/0Harmony.dll 存在 -> 两者皆为 true
        File.WriteAllText(Path.Combine(gameDir, "doorstop_config.ini"), "[UnityDoorstop]\n# enabled = false\nenabled = true\n");
        IntegrityEnvironmentInfo envEnabled = ModIntegrityScanner.InspectExternalInjectorEnvironment(gameDir, managedAvailable: true);
        Assert.True(envEnabled.HasExternalInjectorInGameDir);
        Assert.True(envEnabled.HasBepInExHarmonyInGameDir);
    }

    // =========================================================================
    // 正例 15：CancellationToken 取消扫描正常中止且不污染缓存；二次扫描复用指纹缓存
    // =========================================================================

    [Fact]
    public void Pos15_CancellationAbortsCleanlyWithoutPollutingCache_AndCacheReusesCompletedResults()
    {
        string modDir = Path.Combine(_paths.ModsDir, "CacheTestPack");
        Directory.CreateDirectory(modDir);
        File.WriteAllBytes(Path.Combine(modDir, "ModOne.dll"), BuildSimpleIMod("ModOne", new Version(1, 0, 0)));
        File.WriteAllBytes(Path.Combine(modDir, "ModTwo.dll"), BuildSimpleIMod("ModTwo", new Version(1, 0, 0)));

        var cache = new ConcurrentDictionary<AssemblyFileFingerprint, AssemblyIntegrityResult>();

        // 1. 预先取消 -> 立即抛 OperationCanceledException，缓存保持空
        using (var preCanceled = new CancellationTokenSource())
        {
            preCanceled.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() =>
                ModIntegrityScanner.Scan(_paths, gameDir: null, cache: cache, cancellationToken: preCanceled.Token));
            Assert.Empty(cache);
        }

        // 2. 正常扫描填充缓存，二次扫描复用缓存且零额外写入
        ModIntegrityReport first = Scan(gameDir: null, cache: cache);
        Assert.Equal(2, cache.Count);
        Assert.Equal(0, first.CautionCount);
        Assert.True(first.ScannedMethodCount > 0);

        ModIntegrityReport second = Scan(gameDir: null, cache: cache);
        Assert.Equal(2, cache.Count);
        Assert.Equal(first.ScannedMethodCount, second.ScannedMethodCount);

        // 3. 扫描中途取消（在首个进度回调触发取消）-> 抛 OperationCanceledException，缓存只含已完成条目且无损坏
        var midCache = new ConcurrentDictionary<AssemblyFileFingerprint, AssemblyIntegrityResult>();
        for (int i = 0; i < 6; i++)
            File.WriteAllBytes(Path.Combine(modDir, $"ExtraMod{i}.dll"), BuildSimpleIMod($"ExtraMod{i}", new Version(1, 0, 0)));

        using var midCts = new CancellationTokenSource();
        var syncProgress = new SynchronousProgress<IntegrityScanProgress>(_ => midCts.Cancel());
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ModIntegrityScanner.Scan(_paths, gameDir: null, cache: midCache, progress: syncProgress, cancellationToken: midCts.Token));
        Assert.All(midCache.Values, r => Assert.NotNull(r.AssemblyName));
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    [Fact]
    public void ShadowedPackageWithPackedNativeDll_IsNeverSwallowed_AndDisabledModsAreNotScanned()
    {
        // 订阅包 30001 的 IMod 被本地覆盖，但订阅包还带了一个 UPX 加壳原生库 -> 绝不能因被遮蔽而被吞掉
        string pdxDir = CreatePdxModDir("30001", "1");
        File.WriteAllBytes(Path.Combine(pdxDir, "MyMod.dll"), BuildSimpleIMod("MyMod", new Version(1, 0, 0)));
        File.WriteAllBytes(Path.Combine(pdxDir, "native_helper.dll"), SyntheticModBuilder.BuildMinimalNativePe("UPX0", "UPX1"));

        string localDir = Path.Combine(_paths.ModsDir, "MyModLocal");
        Directory.CreateDirectory(localDir);
        File.WriteAllBytes(Path.Combine(localDir, "MyMod.dll"), BuildSimpleIMod("MyMod", new Version(1, 0, 0)));

        // 禁用包 30002 含损坏 DLL -> 禁用条目不应进入扫描
        string disabledDir = CreatePdxModDir("30002", "1");
        File.WriteAllBytes(Path.Combine(disabledDir, "BrokenDisabled.dll"), SyntheticModBuilder.BuildNetmoduleWithoutAssemblyDll());

        File.WriteAllText(_paths.PlaysetConfigFile, """
            {
              "activePlaysetId": "ps-1",
              "playsets": [
                {
                  "id": "ps-1",
                  "presentation": { "name": "Test Playset" },
                  "mods": [
                    { "source": "pdx_mods", "sourceId": "30001", "isEnabled": true },
                    { "source": "pdx_mods", "sourceId": "30002", "isEnabled": false }
                  ]
                }
              ]
            }
            """);

        ModIntegrityReport report = Scan(gameDir: null);

        ModIntegrityItem item = Assert.Single(report.Items);
        Assert.Equal("30001", item.PdxModId);
        Assert.Equal(IntegritySeverity.Caution, item.Severity);
        Assert.Contains(item.Findings, f => f.Kind == IntegrityFindingKind.PackedNativeLibrary && f.Arg0 == "native_helper.dll");
        Assert.DoesNotContain(report.Items, i => i.PdxModId == "30002");
    }

    [Fact]
    public void Pos10_MalformedPeOffsetOverflow_DoesNotCrashAndReportsNotPortableExecutable()
    {
        // e_lfanew = int.MaxValue (0x7FFFFFFF)：验证 HasValidPeSignature 无 32 位符号加法溢出崩溃
        byte[] overflowPe = new byte[0x80];
        overflowPe[0] = (byte)'M';
        overflowPe[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(overflowPe.AsSpan(0x3C, 4), int.MaxValue);

        string modDir = Path.Combine(_paths.ModsDir, "OverflowPePack");
        Directory.CreateDirectory(modDir);
        File.WriteAllBytes(Path.Combine(modDir, "overflow.dll"), overflowPe);

        ModIntegrityReport report = Scan(gameDir: null);

        Assert.Equal(0, report.CautionCount);
        Assert.Equal(1, report.InfoCount);
        ModIntegrityItem item = Assert.Single(report.Items);
        IntegrityFinding finding = Assert.Single(item.Findings);
        Assert.Equal(IntegrityFindingKind.UnreadableAssembly, finding.Kind);
        Assert.Equal(IntegritySeverity.Info, finding.Severity);
        Assert.Equal("NotPortableExecutable", finding.SubKind);
    }

    [Fact]
    public void EdgeCases_NonActiveTargetPlayset_CorruptConfig_BuiltInMasqueradePlusShellExec_AndNativeBurstDll()
    {
        string gameDir = CreateFakeGameDirWithManaged(out string managedDir);
        WriteManagedBaseline(managedDir, "System.Xml", new Version(4, 0, 0));
        WriteManagedBaseline(managedDir, typeof(Process).Assembly.GetName().Name!, new Version(8, 0, 0));

        // 活跃播放集 ps-active 启用干净 Mod 40001；非活跃播放集 ps-alt 启用伪装 + powershell 的 Mod 40002
        string mod1Dir = CreatePdxModDir("40001", "1");
        File.WriteAllBytes(Path.Combine(mod1Dir, "CleanActive.dll"), BuildSimpleIMod("CleanActive", new Version(1, 0, 0)));
        // 同包再放一份正常 Burst 原生库（无 CLR 头），验证经 ModIntegrityScanner.Scan 零误报
        File.WriteAllBytes(Path.Combine(mod1Dir, "CleanActive_win_x86_64.dll"), SyntheticModBuilder.BuildMinimalNativePe(".text", ".rdata", ".reloc"));

        MethodInfo procStart = typeof(Process).GetMethod(nameof(Process.Start), [typeof(string)])!;
        string mod2Dir = CreatePdxModDir("40002", "1");
        byte[] masqueradeShellDll = SyntheticModBuilder.BuildModAssembly("EvilPayload", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Evil.Launcher", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Ldstr, "powershell -NoProfile -c whoami");
            il.Emit(OpCodes.Call, procStart);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        File.WriteAllBytes(Path.Combine(mod2Dir, "System.Xml.dll"), masqueradeShellDll);

        File.WriteAllText(_paths.PlaysetConfigFile, """
            {
              "activePlaysetId": "ps-active",
              "playsets": [
                {
                  "id": "ps-active",
                  "presentation": { "name": "Active Clean" },
                  "mods": [
                    { "source": "pdx_mods", "sourceId": "40001", "isEnabled": true }
                  ]
                },
                {
                  "id": "ps-alt",
                  "presentation": { "name": "Alt Suspect" },
                  "mods": [
                    { "source": "pdx_mods", "sourceId": "40002", "isEnabled": true }
                  ]
                }
              ]
            }
            """);

        // 1. 扫描活跃播放集：0 Caution 0 Info（正常 Burst 原生库零误报，不扫描 ps-alt）
        ModIntegrityReport activeReport = ModIntegrityScanner.Scan(_paths, gameDir, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(activeReport.IsTargetActivePlayset);
        Assert.Equal("ps-active", activeReport.EffectivePlaysetId);
        Assert.Equal("Active Clean", activeReport.EffectivePlaysetName);
        Assert.Empty(activeReport.Items);

        // 2. 先在 gameDir=null 下扫 ps-alt 填充缓存，再定位 gameDir 后复扫同缓存：
        //    早期 BuiltInFileName 伪装必须绕过旧缓存并同时触发 BuiltInFileName 与末尾 ShellExec！
        var sharedCache = new ConcurrentDictionary<AssemblyFileFingerprint, AssemblyIntegrityResult>();
        ModIntegrityReport altNoGame = ModIntegrityScanner.Scan(_paths, gameDir: null, targetPlaysetId: "ps-alt", cache: sharedCache, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(altNoGame.IsTargetActivePlayset);
        Assert.Equal("ps-alt", altNoGame.EffectivePlaysetId);
        Assert.Equal("Alt Suspect", altNoGame.EffectivePlaysetName);
        Assert.Empty(altNoGame.Items);
        Assert.Single(sharedCache);

        ModIntegrityReport altWithGame = ModIntegrityScanner.Scan(_paths, gameDir, targetPlaysetId: "ps-alt", cache: sharedCache, cancellationToken: TestContext.Current.CancellationToken);
        ModIntegrityItem altItem = Assert.Single(altWithGame.Items, i => i.PdxModId == "40002");
        Assert.Equal(IntegritySeverity.Caution, altItem.Severity);
        Assert.Contains(altItem.Findings, f => f.Kind == IntegrityFindingKind.IdentityMasquerade && f.SubKind == "BuiltInFileName");
        Assert.Contains(altItem.Findings, f => f.Kind == IntegrityFindingKind.DynamicEncryptedOrCompiledPayload && f.SubKind == "ShellExec" && f.Arg2 == "powershell");

        // 3. playset_config.json 损坏时透传 PlaysetConfigError 且不崩溃
        File.WriteAllText(_paths.PlaysetConfigFile, "{ invalid json");
        ModIntegrityReport brokenConfigReport = Scan(gameDir: null);
        Assert.False(string.IsNullOrWhiteSpace(brokenConfigReport.PlaysetConfigError));
    }

    // === 内部测试辅助 ===

    private ModIntegrityReport Scan(
        string? gameDir = null,
        ConcurrentDictionary<AssemblyFileFingerprint, AssemblyIntegrityResult>? cache = null) =>
        ModIntegrityScanner.Scan(_paths, gameDir, cache: cache, cancellationToken: TestContext.Current.CancellationToken);

    private string CreateFakeGameDirWithManaged(out string managedDir)
    {
        string gameDir = Path.Combine(_tempRoot, "GameInstall_" + Guid.NewGuid().ToString("N")[..6]);
        managedDir = Path.Combine(gameDir, "Cities2_Data", "Managed");
        Directory.CreateDirectory(managedDir);
        // 放基础桩库确保 canBeLoaded 不误剔除依赖 System.Private.CoreLib / System.Runtime / Game 的测试 Mod
        WriteManagedBaseline(managedDir, typeof(object).Assembly.GetName().Name!, new Version(8, 0, 0));
        WriteManagedBaseline(managedDir, "System.Runtime", new Version(8, 0, 0));
        WriteManagedBaseline(managedDir, "Game", new Version(1, 0, 0));
        WriteManagedBaseline(managedDir, "Unity.Entities", new Version(1, 0, 0));
        return gameDir;
    }

    private static void WriteManagedBaseline(string managedDir, string asmName, Version version)
    {
        File.WriteAllBytes(Path.Combine(managedDir, asmName + ".dll"), BuildPlainLib(asmName, version));
    }

    private string CreatePdxModDir(string modId, string platformVersion)
    {
        string dir = Path.Combine(_paths.ModsCacheDir, "pdx_mods", $"{modId}_{platformVersion}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private void WriteSinglePlaysetConfig(IReadOnlyList<string> enabledPdxModIds)
    {
        string modsJson = string.Join(",\n", enabledPdxModIds.Select(id =>
            $$"""{ "source": "pdx_mods", "sourceId": "{{id}}", "isEnabled": true }"""));
        File.WriteAllText(_paths.PlaysetConfigFile, $$"""
            {
              "activePlaysetId": "ps-main",
              "playsets": [
                {
                  "id": "ps-main",
                  "presentation": { "name": "Integrity Test Playset" },
                  "mods": [
                    {{modsJson}}
                  ]
                }
              ]
            }
            """);
    }

    private static byte[] BuildSimpleIMod(string asmName, Version version) =>
        SyntheticModBuilder.BuildModAssembly(asmName, version, (mod, env) =>
        {
            TypeBuilder tb = mod.DefineType($"{asmName}.Mod", TypeAttributes.Public | TypeAttributes.Class, typeof(object), [env.IModType]);
            tb.DefineDefaultConstructor(MethodAttributes.Public);
            tb.DefineMethod("OnLoad", MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), [env.GameAsm.GetType("Game.UpdateSystem")!]).GetILGenerator().Emit(OpCodes.Ret);
            tb.DefineMethod("OnDispose", MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            tb.CreateType();
        });

    private static byte[] BuildPlainLib(string asmName, Version version) =>
        SyntheticModBuilder.BuildModAssembly(asmName, version, (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType($"{asmName}.LibEntry", TypeAttributes.Public | TypeAttributes.Class);
            tb.DefineMethod("Ping", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            tb.CreateType();
        });
}
