using MapExTools.Core.Conflicts;

namespace MapExTools.Tests.Conflicts;

public sealed class ModToggleImpactTests
{
    [Fact]
    public void Analyze_DisablingMapExtInActivePlayset_FlagsOnlyWhenActive()
    {
        PlaysetScanResult activeScan = BuildScan(
            isActive: true,
            items: [MakeItem("pdx_mods:107939", "MapExt", isEnabled: true, pdxId: "107939")]);
        PlaysetScanResult inactiveScan = activeScan with { IsTargetActivePlayset = false };

        ModToggleImpactReport activeReport = ModToggleImpact.Analyze(
            activeScan, [new ModToggleRequest("pdx_mods", "107939", Enable: false)]);
        ModToggleImpactReport inactiveReport = ModToggleImpact.Analyze(
            inactiveScan, [new ModToggleRequest("pdx_mods", "107939", Enable: false)]);

        Assert.True(activeReport.DisablesMapExtInActivePlayset);
        Assert.True(activeReport.HasAnyWarning);
        Assert.False(inactiveReport.DisablesMapExtInActivePlayset);
        Assert.False(inactiveReport.HasAnyWarning);
    }

    [Fact]
    public void Analyze_DisablingDependency_DetectsAssemblyRefAndDeclaredDependency_SkipsAlsoDisabledMod()
    {
        var basePkg = new EnabledModPackage
        {
            PackageKey = "pdx_mods:100",
            Source = ModInstallSource.PdxMods,
            PdxModId = "100",
            DisplayName = "CoreLib",
        };
        var consumerAsm = new EnabledModPackage
        {
            PackageKey = "pdx_mods:200",
            Source = ModInstallSource.PdxMods,
            PdxModId = "200",
            DisplayName = "AsmConsumer",
        };
        var consumerDecl = new EnabledModPackage
        {
            PackageKey = "pdx_mods:300",
            Source = ModInstallSource.PdxMods,
            PdxModId = "300",
            DisplayName = "DeclConsumer",
            DeclaredModDependencies = ["100"],
        };
        var consumerAlsoDisabled = new EnabledModPackage
        {
            PackageKey = "pdx_mods:400",
            Source = ModInstallSource.PdxMods,
            PdxModId = "400",
            DisplayName = "AlsoDisabled",
            DeclaredModDependencies = ["100"],
        };

        var winBase = new WinningAssemblyEntry("CoreLib.dll", "CoreLib", new Version(1, 0), basePkg, []);
        var winAsm = new WinningAssemblyEntry("AsmConsumer.dll", "AsmConsumer", new Version(1, 0), consumerAsm, ["CoreLib"]);
        var winBoth = new WinningAssemblyEntry("DeclConsumer.dll", "DeclConsumer", new Version(1, 0), consumerDecl, ["CoreLib"]);

        var scan = BuildScan(
            isActive: true,
            packages: [basePkg, consumerAsm, consumerDecl, consumerAlsoDisabled],
            winning: [winBase, winAsm, winBoth],
            items:
            [
                MakeItem("pdx_mods:100", "CoreLib", true, "100"),
                MakeItem("pdx_mods:200", "AsmConsumer", true, "200"),
                MakeItem("pdx_mods:300", "DeclConsumer", true, "300", ["100"]),
                MakeItem("pdx_mods:400", "AlsoDisabled", true, "400", ["100"]),
            ]);

        ModToggleImpactReport report = ModToggleImpact.Analyze(
            scan,
            [
                new ModToggleRequest("pdx_mods", "100", Enable: false),
                new ModToggleRequest("pdx_mods", "400", Enable: false),
            ]);

        Assert.Equal(2, report.BrokenDependents.Count);
        DependentModWarning asmWarn = Assert.Single(report.BrokenDependents, w => w.DependentPackageKey == "pdx_mods:200");
        Assert.Equal(["CoreLib"], asmWarn.ReferencedAssemblies);
        Assert.False(asmWarn.ViaDeclaredDependency);

        DependentModWarning bothWarn = Assert.Single(report.BrokenDependents, w => w.DependentPackageKey == "pdx_mods:300");
        Assert.Equal(["CoreLib"], bothWarn.ReferencedAssemblies);
        Assert.True(bothWarn.ViaDeclaredDependency);
    }

    [Fact]
    public void Analyze_EnablingMod_DetectsDisabledAndAbsentDeclaredDependencies_AllowsCoEnabled()
    {
        var scan = BuildScan(
            isActive: true,
            items:
            [
                MakeItem("pdx_mods:500", "FeatureMod", isEnabled: false, pdxId: "500", deps: ["501", "502", "503", "500"]),
                MakeItem("pdx_mods:501", "DepDisabled", isEnabled: false, pdxId: "501"),
                MakeItem("pdx_mods:502", "DepCoEnabled", isEnabled: false, pdxId: "502"),
            ]);

        ModToggleImpactReport report = ModToggleImpact.Analyze(
            scan,
            [
                new ModToggleRequest("pdx_mods", "500", Enable: true),
                new ModToggleRequest("pdx_mods", "502", Enable: true),
            ]);

        Assert.Equal(2, report.MissingDependencies.Count);
        MissingDependencyWarning disabledWarn = Assert.Single(report.MissingDependencies, m => m.DependencyPdxModId == "501");
        Assert.Equal(MissingDependencyKind.DisabledInPlayset, disabledWarn.Kind);
        Assert.Equal("DepDisabled", disabledWarn.DependencyDisplayName);

        MissingDependencyWarning absentWarn = Assert.Single(report.MissingDependencies, m => m.DependencyPdxModId == "503");
        Assert.Equal(MissingDependencyKind.NotInPlayset, absentWarn.Kind);
        Assert.Null(absentWarn.DependencyDisplayName);
    }

    private static PlaysetModListItem MakeItem(
        string key,
        string name,
        bool isEnabled,
        string? pdxId = null,
        IReadOnlyList<string>? deps = null) =>
        new(
            key,
            LoadOrder: 1,
            IsEnabled: isEnabled,
            Source: pdxId != null ? ModInstallSource.PdxMods : ModInstallSource.PdxLocal,
            PdxModId: pdxId,
            DisplayName: name,
            Author: null,
            DisplayVersion: null,
            PlatformVersion: null,
            LockedPlatformVersion: null,
            RequiredGameVersion: null,
            SizeBytes: null,
            Tags: [],
            WinningAssemblyNames: [],
            MissingDependencies: [],
            LoadState: isEnabled ? ModLoadState.LoadedCodeMod : ModLoadState.Disabled,
            DirectoryPath: null,
            DeclaredModDependencies: deps);

    private static PlaysetScanResult BuildScan(
        bool isActive,
        IReadOnlyList<EnabledModPackage>? packages = null,
        IReadOnlyList<WinningAssemblyEntry>? winning = null,
        IReadOnlyList<PlaysetModListItem>? items = null) =>
        new(
            ActivePlaysetId: "ps-1",
            ActivePlaysetName: "Main",
            PlaysetConfigExists: true,
            PlaysetConfigError: null,
            ManagedDirectoryAvailable: true,
            Packages: packages ?? [],
            WinningAssemblies: winning ?? [],
            UnreadableAssemblies: [],
            DualLocalAndPdxAssemblyNames: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            TargetPlaysetId: "ps-1",
            TargetPlaysetName: "Main",
            IsTargetActivePlayset: isActive,
            AvailablePlaysets: [new PlaysetSummary("ps-1", "1", "Main", isActive, false, false, 1, 1, PlaysetSyncKind.InSync)],
            AllModItems: items ?? []);
}
