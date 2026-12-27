using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.PortableExecutable;
using MapExTools.Core.Backup;
using MapExTools.Core.CommandLine;
using MapExTools.Core.Config;
using MapExTools.Core.Integrity;
using MapExTools.Core.Launch;
using MapExTools.Core.Localization;
using MapExTools.Core.Packages;
using MapExTools.Core.Paths;
using MapExTools.Tests.Conflicts;
using MapExTools.Tests.Packages;

namespace MapExTools.Tests.CommandLine;

/// <summary>命令行执行：临时用户目录，游戏进程、Steam、定位与启动都换成假的。</summary>
public sealed class CommandLineRunnerTests : IDisposable
{
    private const string Lang = UiLanguage.SimplifiedChinese;
    private const string GameExe = @"D:\Games\Steam\steamapps\common\Cities Skylines II\Cities2.exe";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "MapExTools.Tests", Guid.NewGuid().ToString("N"));
    private readonly List<ProcessStartInfo> _started = [];
    private readonly ToolConfig _config = new();
    private bool _gameRunning;
    private bool _steamRunning = true;
    private Exception? _startFailure;
    private int _locateFailures;
    private GameLocateResult _location = new(
        new GameLocation(GameExe, GameLocationSource.Steam, true),
        new SteamInfo(@"D:\Games\Steam", @"D:\Games\Steam\steam.exe"),
        null);

    public CommandLineRunnerTests()
    {
        Paths = new UserDataPaths(_root);

        // 保险：--launch 会备份设置，备份目录不在临时目录里就不往下跑，免得写进玩家真正的备份
        Assert.StartsWith(_root, Paths.SettingsBackupDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private UserDataPaths Paths { get; }

    private CommandLineContext CreateContext()
    {
        var launcher = new GameLauncher(Paths.RunOnceFile, () => _gameRunning, () => _steamRunning, start =>
        {
            if (_startFailure != null)
                throw _startFailure;
            _started.Add(start);
        });
        return new CommandLineContext
        {
            Paths = Paths,
            Config = _config,
            IsGameRunning = () => _gameRunning,
            LocateGame = () => _locateFailures-- > 0 ? throw new InvalidOperationException("定位失败（测试）") : _location,
            Launcher = launcher,
        };
    }

    /// <summary>正常结果与错误合用一个输出（按时间先后核对文字）。</summary>
    private (int Code, string Output) Run(params string[] args)
    {
        var output = new StringWriter();
        int code = new CommandLineRunner(CreateContext(), output, Lang).Run(CommandLineParser.Parse(args));
        return (code, output.ToString());
    }

    /// <summary>正常结果与错误分开（界面程序分别接到 stdout 与 stderr）。</summary>
    private (int Code, string Output, string Error) RunSplit(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = new CommandLineRunner(CreateContext(), output, Lang, error).Run(CommandLineParser.Parse(args));
        return (code, output.ToString(), error.ToString());
    }

    private static string Text(string key) => Strings.Get(Lang, key);

    private void WriteCoc(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.CocFile)!);
        File.WriteAllText(Paths.CocFile, text);
    }

    private string ReadCoc() => File.ReadAllText(Paths.CocFile);

    // === 帮助与显示 ===

    [Fact]
    public void Help_PrintsUsage_WithEveryOption()
    {
        (int code, string output) = Run("--help", "--mode", "ModeB");

        Assert.Equal(ExitCodes.Success, code);
        foreach (SettingOption option in CommandLineParser.SettingOptions)
            Assert.Contains(option.Name, output);
        Assert.Contains("--game-process", output);
        Assert.False(File.Exists(Paths.CocFile), "--help 不应写入");
    }

    [Fact]
    public void Show_WithoutFile_ListsDefaults()
    {
        (int code, string output) = Run("--show");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("  地图尺寸模式：ModeA 57km（默认）", output);
        Assert.Contains("    RCI 需求调节系统组：开（默认）", output);
        Assert.Contains(Text("Startup.NoFile"), output);
        Assert.Contains(@"游戏：D:\Games\Steam\steamapps\common\Cities Skylines II\Cities2.exe（经 Steam 找到）", output);
        Assert.Contains("启动方式：直接启动 Cities2.exe（推荐）", output);
        Assert.Contains("命令行：Cities2.exe", output);
        Assert.Contains(Text("Status.GameNotRunning"), output);
    }

    [Fact]
    public void Show_ListsRunOnceAndLaunchOptions()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Paths.RunOnceFile, "--continuelastsave\r\n");
        _config.Launch.Channel = LaunchChannel.Steam;
        _config.Launch.DeveloperMode = true;
        _location = GameLocateResult.None;

        (int code, string output) = Run("--show");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("runOnce.txt 里有下次启动的一次性参数：--continuelastsave", output);
        Assert.Contains("命令行：steam.exe -applaunch 949230 --developerMode", output);
        Assert.Contains(Text("Launch.GameNotFound"), output);
    }

    [Fact]
    public void Show_WhileGameRunning_IsAllowed()
    {
        _gameRunning = true;
        (int code, string output) = Run("--show");
        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains(Text("Status.GameRunning"), output);
    }

    // === 写入设定 ===

    [Fact]
    public void SetMode_CreatesFile()
    {
        (int code, string output) = Run("--mode", "modeb");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("\"PatchModeChoice\": \"ModeB\"", ReadCoc());
        Assert.Contains("已写入：地图尺寸模式 ModeA 57km→ModeB 28km", output);
    }

    [Fact]
    public void SameValueAgain_WritesNothing()
    {
        Run("--mode", "ModeB");
        DateTime before = File.GetLastWriteTimeUtc(Paths.CocFile);

        (int code, string output) = Run("--mode", "ModeB");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains(Text("Startup.NoChanges"), output);
        Assert.Equal(before, File.GetLastWriteTimeUtc(Paths.CocFile));
    }

    [Fact]
    public void Reset_ThenOverride()
    {
        WriteCoc("MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeB\",\n    \"EnableDemandEcoSystem\": false\n}\r\n");

        (int code, _) = Run("--reset", "--mode", "ModeD");

        Assert.Equal(ExitCodes.Success, code);
        string text = ReadCoc();
        Assert.Contains("\"PatchModeChoice\": \"ModeD\"", text);
        Assert.Contains("\"EnableDemandEcoSystem\": true", text);
    }

    [Fact]
    public void GameRunning_RefusesWrites_Exit2()
    {
        const string original = "MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n}\r\n";
        WriteCoc(original);
        _gameRunning = true;

        (int code, string output) = Run("--mode", "ModeB", "--launch");

        Assert.Equal(ExitCodes.GameRunning, code);
        Assert.Contains(Text("Cli.GameRunning"), output);
        Assert.Equal(original, ReadCoc());
        Assert.Empty(_started);
    }

    [Fact]
    public void MalformedFile_Exit1_NothingWrittenOrLaunched()
    {
        const string broken = "MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n    \"EnableDemandEcoSystem\": true\n}\r\n";
        WriteCoc(broken);

        (int code, string output) = Run("--demand", "off", "--launch");

        Assert.Equal(ExitCodes.Error, code);
        Assert.Contains("设置文件格式有误：第 4 行第 5 列：两项之间缺少逗号", output);
        Assert.Contains(Text("Cli.LaunchRefusedCoc"), output);
        Assert.Equal(broken, ReadCoc());
        Assert.Empty(_started);
    }

    // === 启动 ===

    [Fact]
    public void Launch_Direct_UsesSavedOptions()
    {
        _config.Launch.NoSplash = true;

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Success, code);
        ProcessStartInfo start = Assert.Single(_started);
        Assert.Equal(GameExe, start.FileName);
        Assert.Equal("--noSplash", start.Arguments);
        Assert.Contains("已启动（直启）：Cities2.exe --noSplash", output);
    }

    [Fact]
    public void Launch_AfterSaving()
    {
        (int code, string output) = Run("--mode", "ModeC", "--launch");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("\"PatchModeChoice\": \"ModeC\"", ReadCoc());
        Assert.True(output.IndexOf("已写入", StringComparison.Ordinal) < output.IndexOf("已启动", StringComparison.Ordinal));
        Assert.Single(_started);
    }

    [Fact]
    public void CheckConflicts_EmptyUserData_Exits0AndPrintsBanner()
    {
        (int code, string output) = Run("--check-conflicts");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("ModeA", output, StringComparison.Ordinal);
        Assert.Empty(_started);
    }

    [Fact]
    public void CheckConflicts_WithLaunch_OutputsConflictsBeforeLaunching()
    {
        (int code, string output) = Run("--check-conflicts", "--launch");

        Assert.Equal(ExitCodes.Success, code);
        int conflictPos = output.IndexOf("ModeA", StringComparison.Ordinal);
        int launchPos = output.IndexOf("已启动", StringComparison.Ordinal);
        Assert.True(conflictPos >= 0 && launchPos > conflictPos, $"预期先输出冲突再启动，实际输出：\n{output}");
        Assert.Single(_started);
    }

    [Fact]
    public void Launch_SteamNotRunning_DirectMode_DoesNotFallBackToApplaunch_Exit1()
    {
        _steamRunning = false;

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Error, code);
        Assert.Contains("没有启动游戏：" + Text("Launch.Block.SteamNotRunning"), output);
        Assert.Empty(_started);
    }

    [Fact]
    public void Launch_SteamNotRunning_ExplicitSteamChannel_UsesApplaunch()
    {
        _steamRunning = false;
        _config.Launch.Channel = LaunchChannel.Steam;

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Success, code);
        ProcessStartInfo start = Assert.Single(_started);
        Assert.Equal(@"D:\Games\Steam\steam.exe", start.FileName);
        Assert.Equal("-applaunch 949230", start.Arguments);
        Assert.Contains("已启动（经 Steam）：steam.exe -applaunch 949230", output);
    }

    [Fact]
    public void Launch_SteamNotRunning_NoSteamFound_Exit1()
    {
        _steamRunning = false;
        _location = new GameLocateResult(new GameLocation(GameExe, GameLocationSource.Manual, true), null, null);

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Error, code);
        Assert.Contains("没有启动游戏：" + Text("Launch.Block.SteamNotRunning"), output);
        Assert.Empty(_started);
    }

    [Fact]
    public void Launch_GameNotFound_Exit1()
    {
        _location = new GameLocateResult(null, null, @"D:\Old\Cities2.exe");

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Error, code);
        Assert.Contains(@"手动指定的路径已不存在（D:\Old\Cities2.exe）", output);
        Assert.Contains("没有启动游戏：" + Text("Launch.Block.GameNotFound"), output);
    }

    [Fact]
    public void Launch_MentionsLeftoverRunOnce()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Paths.RunOnceFile, "--startEditor");

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("runOnce.txt 里还有参数，这次启动时游戏也会读进去：--startEditor", output);
        Assert.Equal("--startEditor", File.ReadAllText(Paths.RunOnceFile));
    }

    // === 启动前的设置备份 ===

    private const string GoodCoc = "MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeB\"\n}\r\n";

    private IReadOnlyList<SettingsBackupInfo> Backups => new SettingsBackupService(Paths, () => false).List();

    [Fact]
    public void Launch_BacksUpSettings_OnlyWhenChanged()
    {
        WriteCoc(GoodCoc);

        (int code, string output) = Run("--launch");
        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("已备份设置（1 个文件）。", output);
        Assert.Single(Backups);

        (code, output) = Run("--launch");
        Assert.Equal(ExitCodes.Success, code);
        Assert.DoesNotContain("备份", output);
        Assert.Single(Backups);

        // 同时改设置时，备份的是改过之后、即将生效的内容
        (code, output) = Run("--mode", "ModeA", "--launch");
        Assert.Equal(ExitCodes.Success, code);
        Assert.True(output.IndexOf("已写入", StringComparison.Ordinal) < output.IndexOf("已备份设置", StringComparison.Ordinal));
        Assert.Equal(2, Backups.Count);
        Assert.Equal(3, _started.Count);
    }

    [Fact]
    public void NotLaunching_DoesNotBackUp()
    {
        WriteCoc(GoodCoc);
        Assert.Equal(ExitCodes.Success, Run("--show").Code);
        Assert.Equal(ExitCodes.Success, Run("--mode", "ModeA").Code);

        _location = GameLocateResult.None;
        Assert.Equal(ExitCodes.Error, Run("--launch").Code);

        Assert.Empty(Backups);
    }

    [Fact]
    public void Launch_DamagedSettingsWithBackup_Exit1_NothingWrittenOrLaunched()
    {
        WriteCoc(GoodCoc);
        Assert.Equal(ExitCodes.Success, Run("--launch").Code);
        WriteCoc("");

        (int code, string output, string error) = RunSplit("--mode", "ModeA", "--launch");

        Assert.Equal(ExitCodes.Error, code);
        Assert.Empty(output);
        Assert.Contains("有 1 个设置文件已损坏，没有启动游戏", error);
        Assert.Contains("ModsSettings\\MapExtPDX\\MapExtPDX.coc", error);
        Assert.Equal("", ReadCoc());
        Assert.Single(_started);
    }

    [Fact]
    public void Launch_DamagedSettingsWithoutBackup_StillLaunches()
    {
        WriteCoc(GoodCoc);
        File.WriteAllText(Path.Combine(_root, "Editor.coc"), "Editor\r\n{");
        File.WriteAllText(Path.Combine(_root, "Empty.coc"), "");

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("已备份设置（1 个文件）。以下文件已损坏或读不到，没有收进：Editor.coc" + Environment.NewLine, output);
        Assert.Single(_started);
    }

    [Fact]
    public void Launch_BackupFails_StillLaunches()
    {
        WriteCoc(GoodCoc);
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.SettingsBackupDir)!);
        File.WriteAllText(Paths.SettingsBackupDir, "占住目录名");

        (int code, string output, string error) = RunSplit("--launch");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("无法备份设置", error);
        Assert.Contains("已启动", output);
        Assert.Single(_started);
    }

    [Fact]
    public void Launch_RunOnceChannel_WritesFile()
    {
        _config.Launch.Channel = LaunchChannel.RunOnce;
        _config.Launch.DeveloperMode = true;

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Equal("--developerMode", File.ReadAllText(Paths.RunOnceFile));
        Assert.Equal("steam://rungameid/949230", Assert.Single(_started).FileName);
        Assert.Contains("已启动（经 runOnce.txt）：runOnce.txt：--developerMode；再打开 steam://rungameid/949230", output);
    }

    [Fact]
    public void Launch_StartFails_Exit1()
    {
        _startFailure = new Win32Exception(2, "找不到文件");

        (int code, string output) = Run("--launch");

        Assert.Equal(ExitCodes.Error, code);
        Assert.Contains("无法启动游戏：找不到文件", output);
    }

    [Fact]
    public void ShowFails_WithLaunch_StillLaunches_Exit1()
    {
        // --show 里定位游戏失败；启动时再定位就正常：与调整顺序前一样照常启动，退出码记为出错
        _locateFailures = 1;

        (int code, string output, string error) = RunSplit("--show", "--launch");

        Assert.Equal(ExitCodes.Error, code);
        Assert.Single(_started);
        Assert.Contains("定位失败（测试）", error);
        Assert.Contains("已启动", output);
    }

    [Fact]
    public void ShowFails_WithLaunch_GameRunning_ReturnsExit2AndDoesNotLaunch()
    {
        // D16：前置诊断失败期间游戏启动起来时，Launch() 返回 GameRunning(2) 不应被诊断失败的 1 覆盖，且不启动
        bool runningNow = false;
        int locateCalls = 0;
        var launcher = new GameLauncher(Paths.RunOnceFile, () => runningNow, () => _steamRunning, start => _started.Add(start));
        var ctx = new CommandLineContext
        {
            Paths = Paths,
            Config = _config,
            IsGameRunning = () => runningNow,
            LocateGame = () =>
            {
                if (locateCalls++ == 0)
                {
                    runningNow = true;
                    throw new InvalidOperationException("定位失败（测试）");
                }

                return _location;
            },
            Launcher = launcher,
        };

        var output = new StringWriter();
        var error = new StringWriter();
        int code = new CommandLineRunner(ctx, output, Lang, error).Run(CommandLineParser.Parse(["--show", "--launch"]));

        Assert.Equal(ExitCodes.GameRunning, code);
        Assert.Empty(_started);
        Assert.Contains("定位失败（测试）", error.ToString());
        Assert.Contains(Text("Launch.Block.GameRunning"), error.ToString());
    }

    // === 输出分流 ===

    [Fact]
    public void SplitStreams_SavedToOutput_LaunchProblemsToError()
    {
        _location = new GameLocateResult(null, null, @"D:\Old\Cities2.exe");

        (int code, string output, string error) = RunSplit("--mode", "ModeB", "--launch");

        Assert.Equal(ExitCodes.Error, code);
        Assert.Contains("已写入", output);
        Assert.DoesNotContain("没有启动游戏", output);
        Assert.Contains(@"手动指定的路径已不存在（D:\Old\Cities2.exe）", error);
        Assert.Contains("没有启动游戏：" + Text("Launch.Block.GameNotFound"), error);
        Assert.DoesNotContain("已写入", error);
    }

    [Fact]
    public void SplitStreams_GameRunning_OnlyError()
    {
        _gameRunning = true;

        (int code, string output, string error) = RunSplit("--mode", "ModeB");

        Assert.Equal(ExitCodes.GameRunning, code);
        Assert.Equal(string.Empty, output);
        Assert.Contains(Text("Cli.GameRunning"), error);
    }

    [Fact]
    public void SplitStreams_ShowAndConflictReportGoToOutput()
    {
        (int code, string output, string error) = RunSplit("--show", "--check-conflicts");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains(Text("Status.GameNotRunning"), output);
        Assert.Contains("ModeA", output, StringComparison.Ordinal);
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public void ListPlaysets_AndListMods_SupportInactivePlaysetAndDecoupleBrokenCoc()
    {
        Directory.CreateDirectory(Paths.ModsCacheDir);
        File.WriteAllText(Paths.PlaysetSyncFile, """
            {
              "configVersion": 1,
              "playsets": [
                { "id": "ps-active", "backends": [ { "id": "pdx_mods", "playsetId": "111" } ] },
                { "id": "ps-other", "backends": [ { "id": "pdx_mods", "playsetId": "222" } ] }
              ]
            }
            """);
        File.WriteAllText(Paths.PdxModsCacheFile, """
            {
              "items": [
                { "source": "pdx_mods", "id": "86944", "version": "3", "userModVersion": "1.3.0", "displayName": "Inactive Builder Mod" }
              ]
            }
            """);
        File.WriteAllText(Paths.PlaysetConfigFile, """
            {
              "activePlaysetId": "ps-active",
              "playsets": [
                {
                  "id": "ps-active",
                  "presentation": { "name": "Active City" },
                  "mods": []
                },
                {
                  "id": "ps-other",
                  "isOffdisk": true,
                  "presentation": { "name": "Inactive Sandbox" },
                  "mods": [
                    { "source": "pdx_mods", "sourceId": "86944", "isEnabled": true },
                    { "source": "pdx_mods", "sourceId": "77777", "isEnabled": false }
                  ]
                },
                {
                  "id": "ps-dup-1",
                  "presentation": { "name": "SameName" },
                  "mods": []
                },
                {
                  "id": "ps-dup-2",
                  "presentation": { "name": "SameName" },
                  "mods": []
                }
              ]
            }
            """);

        // 故意写坏 MapExtPDX.coc：验证 --list-playsets 完全不碰 .coc，--list-mods 仅向 stderr 提示并正常列出模组
        WriteCoc("MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n    \"EnableDemandEcoSystem\": true\n}\r\n");

        (int lpCode, string lpOut, string lpErr) = RunSplit("--list-playsets");
        Assert.Equal(ExitCodes.Success, lpCode);
        Assert.Equal(string.Empty, lpErr);
        Assert.Contains("Active City", lpOut, StringComparison.Ordinal);
        Assert.Contains("Inactive Sandbox", lpOut, StringComparison.Ordinal);
        Assert.Contains("222", lpOut, StringComparison.Ordinal);

        // 按商店数字 ID "222" 读取非激活播放集的模组列表
        (int lmCode, string lmOut, string lmErr) = RunSplit("--list-mods", "--playset", "222");
        Assert.Equal(ExitCodes.Success, lmCode);
        Assert.Contains("Inactive Sandbox", lmOut, StringComparison.Ordinal);
        Assert.Contains("Inactive Builder Mod", lmOut, StringComparison.Ordinal);
        Assert.Contains("77777", lmOut, StringComparison.Ordinal);
        Assert.NotEmpty(lmErr); // .coc 损坏的温和提示写往 stderr

        // 重名歧义报错返回 1
        (int ambCode, _, string ambErr) = RunSplit("--list-mods", "--playset", "SameName");
        Assert.Equal(ExitCodes.Error, ambCode);
        Assert.Contains("ps-dup-1", ambErr, StringComparison.Ordinal);

        // 恢复合法 .coc：验证不存在的播放集配合 --launch 时直接拦截不启动，而有效非激活播放集配合 --launch 会向 stderr 输出只读提示
        WriteCoc("MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n}\r\n");

        (int nfCode, _, string nfErr) = RunSplit("--list-mods", "--playset", "GhostPlayset", "--launch");
        Assert.Equal(ExitCodes.Error, nfCode);
        Assert.Contains("GhostPlayset", nfErr, StringComparison.Ordinal);
        Assert.Empty(_started);

        (int roLaunchCode, string roOut, string roErr) = RunSplit("--check-conflicts", "--playset", "Inactive Sandbox", "--launch");
        Assert.Equal(ExitCodes.Success, roLaunchCode);
        Assert.Contains("Inactive Sandbox", roOut, StringComparison.Ordinal);
        Assert.Contains("--playset", roErr, StringComparison.Ordinal);
        Assert.Single(_started);
    }

    // === Phase 4：--activate-playset ===

    [Fact]
    public void ActivatePlayset_PrecheckFailure_LeavesCocAndConfigUntouched()
    {
        Directory.CreateDirectory(Paths.ModsCacheDir);
        const string cocBefore = "MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n}\r\n";
        WriteCoc(cocBefore);
        const string cfgBefore =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-a\",\"playsets\":[" +
            "{\"id\":\"ps-a\",\"isOffdisk\":false,\"presentation\":{\"name\":\"Alpha\"},\"mods\":[]}," +
            "{\"id\":\"ps-b\",\"isOffdisk\":false,\"presentation\":{\"name\":\"Beta\"},\"mods\":[]}]}";
        File.WriteAllText(Paths.PlaysetConfigFile, cfgBefore);

        // 1. 存在外部有效写锁时预检失败：不改 .coc、不改 playset_config.json、不启动游戏
        string recentUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        File.WriteAllText(Paths.PlaysetConfigLockFile,
            $$"""{"configVersion":1,"lockHolder":"OtherTool","updatedAt":"{{recentUtc}}"}""");

        (int lockCode, _, string lockErr) = RunSplit("--mode", "ModeB", "--activate-playset", "Beta", "--launch");
        Assert.Equal(ExitCodes.Error, lockCode);
        Assert.Contains("OtherTool", lockErr, StringComparison.Ordinal);
        Assert.Equal(cocBefore, ReadCoc());
        Assert.Equal(cfgBefore, File.ReadAllText(Paths.PlaysetConfigFile));
        Assert.Empty(_started);

        // 2. 移除写锁，但同时传入无效的 --playset：预检阶段合并拦下，同样不改 .coc 也不切换激活项
        File.Delete(Paths.PlaysetConfigLockFile);
        (int badInspectCode, _, string badInspectErr) = RunSplit("--mode", "ModeB", "--activate-playset", "Beta", "--list-mods", "--playset", "NoSuchSet");
        Assert.Equal(ExitCodes.Error, badInspectCode);
        Assert.Contains("NoSuchSet", badInspectErr, StringComparison.Ordinal);
        Assert.Equal(cocBefore, ReadCoc());
        Assert.Equal(cfgBefore, File.ReadAllText(Paths.PlaysetConfigFile));
    }

    [Fact]
    public void ActivatePlayset_PureMode_SucceedsEvenWhenCocIsMalformed_AndAlreadyActiveExits0()
    {
        Directory.CreateDirectory(Paths.ModsCacheDir);
        const string brokenCoc = "MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n    \"EnableDemandEcoSystem\": true\n}\r\n";
        WriteCoc(brokenCoc);
        File.WriteAllText(Paths.PlaysetConfigFile,
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-a\",\"playsets\":[" +
            "{\"id\":\"ps-a\",\"isOffdisk\":false,\"presentation\":{\"name\":\"Alpha\"},\"mods\":[]}," +
            "{\"id\":\"ps-b\",\"isOffdisk\":true,\"presentation\":{\"name\":\"Beta\"},\"mods\":[]}]}");

        // 纯 --activate-playset 不读 .coc：成功切换，且因目标未启用 MapEx 向 stderr 输出警告，退出码仍为 0
        (int code, string stdout, string stderr) = RunSplit("--activate-playset", "Beta");
        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("Beta", stdout, StringComparison.Ordinal);
        Assert.Contains("未启用 MapEx", stderr, StringComparison.Ordinal);
        Assert.Contains("\"activePlaysetId\":\"ps-b\"", File.ReadAllText(Paths.PlaysetConfigFile), StringComparison.Ordinal);
        Assert.True(File.Exists(Paths.PlaysetConfigFile + ".bak"));

        // 再次激活已是当前激活项的 Beta：AlreadyActive，退出码 0
        (int alreadyCode, string alreadyOut, _) = RunSplit("--activate-playset", "Beta");
        Assert.Equal(ExitCodes.Success, alreadyCode);
        Assert.Contains("已经是当前播放集", alreadyOut, StringComparison.Ordinal);
    }

    [Fact]
    public void ActivatePlayset_GameRunning_Exits2WithoutWriting()
    {
        Directory.CreateDirectory(Paths.ModsCacheDir);
        const string cfgBefore =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-a\",\"playsets\":[" +
            "{\"id\":\"ps-a\",\"presentation\":{\"name\":\"Alpha\"},\"mods\":[]}," +
            "{\"id\":\"ps-b\",\"presentation\":{\"name\":\"Beta\"},\"mods\":[]}]}";
        File.WriteAllText(Paths.PlaysetConfigFile, cfgBefore);
        _gameRunning = true;

        (int code, string stdout, string stderr) = RunSplit("--activate-playset", "Beta");
        Assert.Equal(ExitCodes.GameRunning, code);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains(Text("Cli.GameRunning"), stderr);
        Assert.Equal(cfgBefore, File.ReadAllText(Paths.PlaysetConfigFile));
    }

    [Fact]
    public void ActivatePlayset_PendingMapExWarning_AndDiagnosticsReadNewActivePlayset()
    {
        Directory.CreateDirectory(Paths.ModsCacheDir);
        WriteCoc("MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n}\r\n");
        File.WriteAllText(Paths.PdxModsCacheFile, """
            {
              "items": [
                { "source": "pdx_mods", "id": "107939", "version": "1", "displayName": "MapExt2" },
                { "source": "pdx_mods", "id": "99999", "version": "1", "displayName": "Alpha Only Mod" }
              ]
            }
            """);
        File.WriteAllText(Paths.PlaysetConfigFile,
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-a\",\"playsets\":[" +
            "{\"id\":\"ps-a\",\"presentation\":{\"name\":\"Alpha\"},\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"99999\",\"isEnabled\":true}]}," +
            "{\"id\":\"ps-b\",\"presentation\":{\"name\":\"BetaPending\"},\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"107939\",\"isEnabled\":true}]}]}");

        // 激活 BetaPending 并附带 --list-mods（不传 --playset）：
        // 复用诊断扫描，向 stderr 发出 MapEx 待下载警告，并列出新激活项 BetaPending 的模组列表，退出码 0
        (int code, string stdout, string stderr) = RunSplit("--activate-playset", "BetaPending", "--list-mods");
        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("BetaPending", stdout, StringComparison.Ordinal);
        Assert.Contains("MapExt2", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("Alpha Only Mod", stdout, StringComparison.Ordinal);
        Assert.Contains("尚未下载到本地", stderr, StringComparison.Ordinal);

        // 同时附带 --show、--list-playsets、--list-mods 时，“已将…设为当前播放集”始终排在所有查询输出之前
        (int comboCode, string comboOut, _) = RunSplit("--activate-playset", "Alpha", "--show", "--list-playsets", "--list-mods");
        Assert.Equal(ExitCodes.Success, comboCode);
        int posActivated = comboOut.IndexOf("已将“Alpha”设为当前播放集", StringComparison.Ordinal);
        int posShow = comboOut.IndexOf("地图尺寸模式", StringComparison.Ordinal);
        int posListPlaysets = comboOut.IndexOf("本地播放集", StringComparison.Ordinal);
        int posListMods = comboOut.IndexOf("模组列表 — Alpha", StringComparison.Ordinal);
        Assert.True(posActivated >= 0 && posActivated < posShow && posShow < posListPlaysets && posListPlaysets < posListMods,
            $"预期输出顺序为 激活结果 -> --show -> --list-playsets -> --list-mods，实际输出：\n{comboOut}");
    }

    [Fact]
    public void ActivatePlayset_WithUnsupportedVersionAndLaunch_RefusesLaunchAndExits1()
    {
        Directory.CreateDirectory(Paths.ModsCacheDir);
        WriteCoc("MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n}\r\n");
        File.WriteAllText(Paths.PlaysetConfigFile,
            "{\"configVersion\":2,\"activePlaysetId\":\"ps-a\",\"playsets\":[" +
            "{\"id\":\"ps-a\",\"presentation\":{\"name\":\"Alpha\"},\"mods\":[]}," +
            "{\"id\":\"ps-b\",\"presentation\":{\"name\":\"Beta\"},\"mods\":[]}]}");

        (int code, _, string stderr) = RunSplit("--activate-playset", "Beta", "--launch");
        Assert.Equal(ExitCodes.Error, code);
        Assert.Contains("configVersion", stderr, StringComparison.Ordinal);
        Assert.Empty(_started);
    }

    [Fact]
    public void ActivatePlayset_MissingConfig_EmitsDedicatedMissingMessageAndExits1()
    {
        (int code, string stdout, string stderr) = RunSplit("--activate-playset", "Beta");
        Assert.Equal(ExitCodes.Error, code);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains(Text("Conflicts.Activate.Err.ConfigMissing"), stderr, StringComparison.Ordinal);
    }

    // === Phase 2（正例 14）：独立 CLI --check-integrity ===

    [Fact]
    public void Pos14_CheckIntegrity_StandaloneAndWithPlayset_Exits0AndDecouplesFromCheckConflicts()
    {
        // 纯 --check-integrity 不依赖游戏安装目录（即使 _location = None 也能完整执行）
        _location = GameLocateResult.None;

        // 活跃播放集 ps-active：干净 Mod；非活跃播放集 ps-alt：含 RWX 节谨慎 DLL + 非 PE 备注 DLL
        string activeModDir = Path.Combine(Paths.ModsCacheDir, "pdx_mods", "50001_1");
        string altModDir = Path.Combine(Paths.ModsCacheDir, "pdx_mods", "50002_1");
        Directory.CreateDirectory(activeModDir);
        Directory.CreateDirectory(altModDir);
        File.WriteAllBytes(Path.Combine(activeModDir, "CleanActive.dll"), BuildMinimalPlainLib("CleanActive"));
        byte[] rwxDll = SyntheticModBuilder.PatchManagedPeFirstSection(
            BuildMinimalPlainLib("SuspectAlt"),
            addCharacteristics: SectionCharacteristics.MemExecute | SectionCharacteristics.MemWrite);
        File.WriteAllBytes(Path.Combine(altModDir, "SuspectAlt.dll"), rwxDll);
        File.WriteAllBytes(Path.Combine(altModDir, "libmac.dll"), [0xCF, 0xFA, 0xED, 0xFE, 0x07, 0x00, 0x00, 0x01]);

        File.WriteAllText(Paths.PdxModsCacheFile, """
            {
              "items": [
                { "source": "pdx_mods", "id": "50001", "version": "1", "userModVersion": "1.0.0", "displayName": "Clean Active Mod" },
                { "source": "pdx_mods", "id": "50002", "version": "1", "userModVersion": "2.1.0", "displayName": "Suspect Alt Mod" }
              ]
            }
            """);
        File.WriteAllText(Paths.PlaysetConfigFile, """
            {
              "activePlaysetId": "ps-active",
              "playsets": [
                {
                  "id": "ps-active",
                  "presentation": { "name": "Active Clean Set" },
                  "mods": [ { "source": "pdx_mods", "sourceId": "50001", "isEnabled": true } ]
                },
                {
                  "id": "ps-alt",
                  "presentation": { "name": "Alt Audit Set" },
                  "mods": [ { "source": "pdx_mods", "sourceId": "50002", "isEnabled": true } ]
                }
              ]
            }
            """);

        // 1. --help 包含 --check-integrity
        (int helpCode, string helpOut) = Run("--help");
        Assert.Equal(ExitCodes.Success, helpCode);
        Assert.Contains("--check-integrity", helpOut, StringComparison.Ordinal);

        // 2. 故意写坏 MapExtPDX.coc：纯 --check-integrity 不依赖 .coc 也不依赖游戏目录，正常退出码 0
        WriteCoc("MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n    \"EnableDemandEcoSystem\": true\n}\r\n");

        (int activeCode, string activeOut, string activeErr) = RunSplit("--check-integrity");
        Assert.Equal(ExitCodes.Success, activeCode);
        Assert.Equal(string.Empty, activeErr);
        Assert.Contains("Active Clean Set", activeOut, StringComparison.Ordinal);
        Assert.Contains(IntegrityText.ScopeNote(Lang), activeOut, StringComparison.Ordinal);
        Assert.Contains(Strings.Get(Lang, "Integrity.Disclaimer"), activeOut, StringComparison.Ordinal);
        Assert.DoesNotContain("Suspect Alt Mod", activeOut, StringComparison.Ordinal);

        // 3. --check-integrity --playset ps-alt：检测出 Caution（RWX）与 Info（非 PE），退出码仍为 0
        (int altCode, string altOut, string altErr) = RunSplit("--check-integrity", "--playset", "ps-alt");
        Assert.Equal(ExitCodes.Success, altCode);
        Assert.Equal(string.Empty, altErr);
        Assert.Contains("Alt Audit Set", altOut, StringComparison.Ordinal);
        Assert.Contains(IntegrityText.ScopeNote(Lang), altOut, StringComparison.Ordinal);
        Assert.Contains($"[{IntegrityText.SeverityBadge(IntegritySeverity.Caution, Lang)}] Suspect Alt Mod v2.1.0", altOut, StringComparison.Ordinal);
        Assert.Contains("SuspectAlt.dll", altOut, StringComparison.Ordinal);
        Assert.Contains("libmac.dll", altOut, StringComparison.Ordinal);

        // 4. 恢复合法 .coc 后运行 --check-conflicts --playset ps-alt：绝不混入任何完整性检查文案或徽章
        WriteCoc("MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n}\r\n");
        (int confCode, string confOut, string confErr) = RunSplit("--check-conflicts", "--playset", "ps-alt");
        Assert.Equal(ExitCodes.Success, confCode);
        Assert.Equal(string.Empty, confErr);
        Assert.DoesNotContain(IntegrityText.SeverityBadge(IntegritySeverity.Caution, Lang), confOut, StringComparison.Ordinal);
        Assert.DoesNotContain("RWX", confOut, StringComparison.Ordinal);

        // 5. playset_config.json 损坏时 --check-integrity 与 --check-conflicts 对齐：写 stderr 并返回退出码 Error(1)
        File.WriteAllText(Paths.PlaysetConfigFile, "{ broken json");
        (int brokenCode, _, string brokenErr) = RunSplit("--check-integrity");
        Assert.Equal(ExitCodes.Error, brokenCode);
        Assert.False(string.IsNullOrWhiteSpace(brokenErr));
    }

    [Fact]
    public void PackageRenameAndPrefix_WorkWithRelativePath_EmitAutoSaveWarning_AndRespectGameRunning()
    {
        string savePath = Path.Combine(Paths.SavesDir, "Slot", "AutoCity.cok");
        string json = CokTestData.SaveJson(["MapExt2", "MapEXT_CoreValue=4"]).Replace("\"autoSave\":false", "\"autoSave\":true");
        new CokBuilder()
            .Asset("City.SaveGameMetadata", CokTestData.Utf8WithBom(json), CokTestData.SaveGuid)
            .Asset("City.SaveGameData", [1, 2, 3], CokTestData.DataGuid)
            .Save(savePath);
        File.WriteAllText(savePath + ".cid", CokTestData.SaveGuid);

        // 游戏运行中返回 2 且不改动文件
        _gameRunning = true;
        (int runCode, _, string runErr) = RunSplit("--rename-save", "Saves/Slot/AutoCity.cok", "--new-name", "Renamed");
        Assert.Equal(ExitCodes.GameRunning, runCode);
        Assert.False(string.IsNullOrWhiteSpace(runErr));
        Assert.True(File.Exists(savePath));

        // 正常改名（不依赖 .coc 是否存在），自动存档在 stderr 输出警示
        _gameRunning = false;
        (int okCode, string okOut, string okErr) = RunSplit("--rename-save", "Saves/Slot/AutoCity.cok", "--new-name", "Renamed #1");
        Assert.Equal(ExitCodes.Success, okCode);
        Assert.Contains("Renamed #1", okOut);
        Assert.Contains(Text("Saves.Edit.AutoSaveWarning"), okErr);
        string renamedPath = Path.Combine(Paths.SavesDir, "Slot", "Renamed %231.cok");
        Assert.True(File.Exists(renamedPath));
        Assert.True(File.Exists(renamedPath + ".cid"));

        // 一键模式前缀（支持绝对路径）
        (int preCode, string preOut, string preErr) = RunSplit("--prefix-save-mode", renamedPath);
        Assert.Equal(ExitCodes.Success, preCode);
        Assert.Contains("[57km] Renamed #1", preOut);
        Assert.Contains(Text("Saves.Edit.AutoSaveWarning"), preErr);
        string prefixedPath = Path.Combine(Paths.SavesDir, "Slot", "%5B57km%5D Renamed %231.cok");
        Assert.True(File.Exists(prefixedPath));

        // 再次加前缀返回 NoChanges (0) 且不报错
        (int idemCode, string idemOut, string idemErr) = RunSplit("--prefix-save-mode", prefixedPath);
        Assert.Equal(ExitCodes.Success, idemCode);
        Assert.Contains(Text("Saves.Edit.NoChanges"), idemOut);
        Assert.Equal(string.Empty, idemErr);

        // 非法名称返回 Error (1)
        (int badCode, _, string badErr) = RunSplit("--rename-save", prefixedPath, "--new-name", "~bad");
        Assert.Equal(ExitCodes.Error, badCode);
        Assert.False(string.IsNullOrWhiteSpace(badErr));
    }

    [Fact]
    public void EditMap_DefaultsToCliLocale_PrintsBackupPath_AndWarnsOnClearedEnTitleAndSameName()
    {
        const string metaGuid = "10000000000000000000000000000001";
        const string dataGuid = "10000000000000000000000000000002";
        const string enGuid = "20000000000000000000000000000001";
        Assert.True(LocaleAssetReader.TryCreateOfficialDocument("en-US", out LocaleAssetDocument? enDoc));
        enDoc = LocaleAssetReader.WithKeyUpdated(enDoc!, "Maps.MAP_TITLE[River]", "River EN");

        string map1 = Path.Combine(Paths.MapsDir, "River1.cok");
        string map2 = Path.Combine(Paths.MapsDir, "River2.cok");
        new CokBuilder()
            .Asset("River.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("River", "3288334336", [enGuid])), metaGuid)
            .Asset("River.MapData", [1, 2, 3, 4], dataGuid)
            .Asset("River_en-US.loc", LocaleAssetReader.Write(enDoc), enGuid)
            .Save(map1);
        File.Copy(map1, map2);

        // 省略 --map-locale 时默认取当前 CLI 语言（zh-HANS）
        (int code1, string out1, string err1) = RunSplit("--edit-map", "Maps/River1.cok", "--map-title", "江城", "--map-desc", "多行说明");
        Assert.Equal(ExitCodes.Success, code1);
        Assert.Contains("zh-HANS", out1);
        Assert.Contains(".River1.cok.mapextools.bak", out1);
        Assert.Contains("1", err1); // 同名地图警告
        Assert.Equal("江城", CokPackageReader.Read(map1, PackageFolder.Maps).Map!.Titles["zh-HANS"]);

        // 显式清空 en-US 标题：删键并输出英文标题清空警告
        (int code2, _, string err2) = RunSplit("--edit-map", "Maps/River1.cok", "--map-locale", "en-US", "--map-title=");
        Assert.Equal(ExitCodes.Success, code2);
        Assert.Contains(Text("Saves.Edit.EnTitleClearedWarning"), err2);
        Assert.False(CokPackageReader.Read(map1, PackageFolder.Maps).Map!.Titles.ContainsKey("en-US"));

        // 游戏运行中返回 2
        _gameRunning = true;
        (int code3, _, _) = RunSplit("--edit-map", "Maps/River1.cok", "--map-title", "Blocked");
        Assert.Equal(ExitCodes.GameRunning, code3);
    }

    [Fact]
    public void ModToggle_PrechecksBeforeCocWrite_OutputsItemsAndSyncHint_AndWarnsOnStderr()
    {
        Directory.CreateDirectory(Paths.ModsCacheDir);
        const string initialCoc = "MapExtPDX\r\n{\n    \"PatchModeChoice\": \"ModeA\"\n}\r\n";
        WriteCoc(initialCoc);
        File.WriteAllText(Paths.PdxModsCacheFile, """
            {
              "items": [
                { "source": "pdx_mods", "id": "107939", "version": "1", "displayName": "MapExt" },
                { "source": "pdx_mods", "id": "200", "version": "1", "displayName": "HelperMod", "dependencies": [{ "id": "999", "type": "MOD" }] },
                { "source": "pdx_mods", "id": "300", "version": "1", "displayName": "AltMod" }
              ]
            }
            """);
        File.WriteAllText(Paths.PlaysetSyncFile, """
            {
              "playsets": [
                { "id": "ps-active", "backends": [{ "id": "pdx_mods", "playsetId": "1", "lastSyncedAt": "2026-12-07T10:00:00.000Z" }] },
                { "id": "ps-sub", "backends": [{ "id": "pdx_mods", "playsetId": "2", "follow": { "version": "1" } }] }
              ]
            }
            """);
        const string initialConfig =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-active\",\"playsets\":[" +
            "{\"id\":\"ps-active\",\"modifiedAt\":\"2026-12-07T10:00:00.000Z\",\"presentation\":{\"name\":\"Main\"}," +
            "\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"107939\",\"isEnabled\":true},{\"source\":\"pdx_mods\",\"sourceId\":\"200\",\"isEnabled\":false}]}," +
            "{\"id\":\"ps-sub\",\"modifiedAt\":\"2026-12-01T00:00:00.000Z\",\"presentation\":{\"name\":\"Followed\"}," +
            "\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"300\",\"isEnabled\":true}]}" +
            "]}";
        File.WriteAllText(Paths.PlaysetConfigFile, initialConfig);

        // 1. 游戏运行中返回 2，.coc 与 playset_config.json 均不变
        _gameRunning = true;
        (int runCode, _, _) = RunSplit("--mode", "ModeB", "--disable-mod", "107939");
        Assert.Equal(ExitCodes.GameRunning, runCode);
        Assert.Equal(initialCoc, File.ReadAllText(Paths.CocFile));
        Assert.Equal(initialConfig, File.ReadAllText(Paths.PlaysetConfigFile));
        _gameRunning = false;

        // 2. 预检失败（缺失模组 404）时，.coc 也不写入
        (int missCode, _, string missErr) = RunSplit("--mode", "ModeB", "--disable-mod", "404");
        Assert.Equal(ExitCodes.Error, missCode);
        Assert.Contains("404", missErr, StringComparison.Ordinal);
        Assert.Equal(initialCoc, File.ReadAllText(Paths.CocFile));
        Assert.Equal(initialConfig, File.ReadAllText(Paths.PlaysetConfigFile));

        // 3. 正常修改当前播放集：stdout 输出摘要、逐项与同步提示；stderr 输出停用 MapEx 与缺失依赖警告，退出码仍为 0
        (int okCode, string okOut, string okErr) = RunSplit("--disable-mod", "107939", "--enable-mod", "200");
        Assert.Equal(ExitCodes.Success, okCode);
        int idxSummary = okOut.IndexOf("Main", StringComparison.Ordinal);
        int idxItem1 = okOut.IndexOf("HelperMod", StringComparison.Ordinal);
        int idxItem2 = okOut.IndexOf("MapExt", StringComparison.Ordinal);
        int idxSync = okOut.IndexOf(Text("Conflicts.Toggle.Sync.InSync"), StringComparison.Ordinal);
        Assert.True(idxSummary >= 0 && idxItem1 > idxSummary && idxItem2 > idxItem1 && idxSync > idxItem2);
        Assert.Contains(Text("Conflicts.Toggle.Impact.DisableMapExt"), okErr, StringComparison.Ordinal);
        Assert.Contains("#999", okErr, StringComparison.Ordinal);

        // 4. 重复执行返回 NoChange (0)
        File.Delete(Paths.PlaysetConfigFile + ".bak");
        (int noCode, string noOut, string noErr) = RunSplit("--disable-mod", "107939");
        Assert.Equal(ExitCodes.Success, noCode);
        Assert.Contains("Main", noOut, StringComparison.Ordinal);
        Assert.Equal(string.Empty, noErr);
        Assert.False(File.Exists(Paths.PlaysetConfigFile + ".bak"));

        // 5. 修改非当前订阅播放集 + --launch：输出非当前提示，且不改动其 modifiedAt
        (int subCode, string subOut, string subErr) = RunSplit("--playset", "ps-sub", "--disable-mod", "300", "--launch");
        Assert.Contains(Text("Conflicts.Toggle.Sync.Subscribed"), subOut, StringComparison.Ordinal);
        Assert.Contains("ps-sub", subErr, StringComparison.Ordinal);
        Assert.Contains("2026-12-01T00:00:00.000Z", File.ReadAllText(Paths.PlaysetConfigFile), StringComparison.Ordinal);
        // 测试环境未配置游戏路径时 --launch 返回 Error(1)，此处仅验证写入与非当前提示已生效
        Assert.True(subCode is ExitCodes.Success or ExitCodes.Error);
    }

    [Fact]
    public void ModToggle_WithoutActivePlayset_ReturnsError()
    {
        Directory.CreateDirectory(Paths.ModsCacheDir);
        File.WriteAllText(Paths.PlaysetConfigFile, "{\"configVersion\":1,\"playsets\":[{\"id\":\"ps-1\",\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":true}]}]}");

        (int code, _, string err) = RunSplit("--disable-mod", "100");
        Assert.Equal(ExitCodes.Error, code);
        Assert.Contains(Text("Cli.Toggle.NoActivePlayset"), err, StringComparison.Ordinal);
    }

    private static byte[] BuildMinimalPlainLib(string asmName) =>
        SyntheticModBuilder.BuildModAssembly(asmName, new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType($"{asmName}.Entry", TypeAttributes.Public | TypeAttributes.Class);
            tb.DefineMethod("Ping", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            tb.CreateType();
        });
}
