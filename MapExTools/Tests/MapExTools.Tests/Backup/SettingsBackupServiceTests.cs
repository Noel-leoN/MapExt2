using System.IO.Compression;
using MapExTools.Core.Backup;
using MapExTools.Core.Localization;
using MapExTools.Core.Paths;

namespace MapExTools.Tests.Backup;

/// <summary>设置备份与恢复：临时用户目录，时间由测试给定。</summary>
public sealed class SettingsBackupServiceTests : IDisposable
{
    private const string Mod = "ModsSettings/A/A.coc";
    private const string UserState = "UserState.coc";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "MapExTools.Tests", "SettingsBackup_" + Guid.NewGuid().ToString("N"));
    private readonly SettingsBackupService _service;
    private DateTime _now = new(2026, 12, 27, 10, 0, 0);
    private bool _gameRunning;

    public SettingsBackupServiceTests()
    {
        _service = new SettingsBackupService(new UserDataPaths(_root), () => _gameRunning, () => _now);

        // 保险：备份目录不在临时目录里就不往下跑，免得写进玩家真正的备份
        Assert.StartsWith(_root, _service.BackupDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static string Block(string name, string body) => $"{name}\r\n{{\n    {body}\n}}\r\n";

    private string FullPath(string relativePath) => Path.Combine(_root, relativePath);

    private void Write(string relativePath, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FullPath(relativePath))!);
        File.WriteAllText(FullPath(relativePath), text);
    }

    private string Read(string relativePath) => File.ReadAllText(FullPath(relativePath));

    private SettingsBackupResult Create(int minutesLater = 1)
    {
        _now = _now.AddMinutes(minutesLater);
        return _service.Create();
    }

    private static Dictionary<string, string> ReadZip(string path)
    {
        using ZipArchive zip = ZipFile.OpenRead(path);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        });
    }

    private string WriteZip(string name, params (string Entry, string Text)[] entries)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(_root);
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach ((string entry, string text) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(text);
        }

        return path;
    }

    // === 备份 ===

    [Fact]
    public void Create_StoresEveryGoodFile_UnderItsRelativePath()
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        Write(Mod, Block("A", "\"名字\": \"城市\""));
        Write("ModsSettings/A/readme.txt", "x");
        File.SetLastWriteTime(FullPath(Mod), new DateTime(2026, 12, 1, 8, 30, 0));

        SettingsBackupResult result = Create();

        Assert.Equal(Path.Combine(_service.BackupDir, "settings-20261227-100100.zip"), result.Path);
        Assert.Equal(2, result.FileCount);
        Assert.Empty(result.Skipped);
        Dictionary<string, string> zip = ReadZip(result.Path!);
        Assert.Equal([Mod, "Settings.coc"], zip.Keys.Order());
        Assert.Equal(Read("Settings.coc"), zip["Settings.coc"]);
        Assert.Equal(Read(Mod), zip[Mod]);
        using ZipArchive archive = ZipFile.OpenRead(result.Path!);
        Assert.Equal(new DateTime(2026, 12, 1, 8, 30, 0), archive.GetEntry(Mod)!.LastWriteTime.DateTime);

        SettingsBackupInfo info = Assert.Single(_service.List());
        Assert.Equal(new DateTime(2026, 12, 27, 10, 1, 0), info.Time);
        Assert.Equal([result.Path!], Directory.GetFiles(_service.BackupDir));
    }

    [Fact]
    public void Create_NoSettingsFiles_StoresNothing()
    {
        Directory.CreateDirectory(_root);

        Assert.Null(Create().Path);
        Assert.False(Directory.Exists(_service.BackupDir));
    }

    [Fact]
    public void Create_Unchanged_IsNotStoredAgain()
    {
        string general = Block("General", "\"a\": 1");
        string audio = Block("Audio", "\"b\": 2");
        Write("Settings.coc", general + audio);
        Write(UserState, Block("User Settings", "\"lastSaveGameMetadata\": \"1\""));
        Assert.NotNull(Create().Path);

        // 游戏每次写出的块次序可能不同；UserState 每局都变，但不是设置
        Write("Settings.coc", audio + general);
        Write(UserState, Block("User Settings", "\"lastSaveGameMetadata\": \"2\""));

        Assert.Null(Create().Path);
        Assert.Single(_service.List());
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("added")]
    [InlineData("removed")]
    public void Create_Changed_IsStored(string change)
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        Write(Mod, Block("A", "\"a\": 1"));
        Create();

        if (change == "changed")
            Write(Mod, Block("A", "\"a\": 2"));
        else if (change == "added")
            Write("ModsSettings/B/B.coc", Block("B", "\"b\": 1"));
        else
            File.Delete(FullPath(Mod));

        Assert.NotNull(Create().Path);
        Assert.Equal(2, _service.List().Count);
    }

    [Fact]
    public void Create_DamagedFile_IsLeftOut_AndIsNotAChange()
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        Write(Mod, Block("A", "\"a\": 1"));
        Create();

        // 只是坏了一个文件：不能另存一份更不完整的
        Write(Mod, "A\r\n{\n    \"a\"");
        SettingsBackupResult unchanged = Create();
        Assert.Null(unchanged.Path);
        Assert.Equal([Mod], unchanged.Skipped);

        Write("Settings.coc", Block("General", "\"a\": 2"));
        SettingsBackupResult changed = Create();
        Assert.Equal(["Settings.coc"], ReadZip(changed.Path!).Keys);
        Assert.Equal([Mod], changed.Skipped);

        // 变空的文件同样不收、不算变化，但没有内容可存，不必每次都列出来
        Write(Mod, "");
        SettingsBackupResult empty = Create();
        Assert.Null(empty.Path);
        Assert.Empty(empty.Skipped);
    }

    [Fact]
    public void Create_LatestBackupUnreadable_StoresAgain()
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        string first = Create().Path!;
        File.WriteAllText(first, "not a zip");

        Assert.NotNull(Create().Path);
    }

    [Fact]
    public void Create_KeepsTheLatestOnes_AndNeverTouchesRenamedOnes()
    {
        var created = new List<string>();
        for (int i = 0; i < SettingsBackupService.KeepCount + 3; i++)
        {
            Write("Settings.coc", Block("General", $"\"a\": {i}"));
            created.Add(Create().Path!);
            if (i == 0)
                File.Move(created[0], Path.Combine(_service.BackupDir, "before update.zip"));
        }

        Assert.Equal(created.AsEnumerable().Reverse().Take(SettingsBackupService.KeepCount), _service.List().Select(b => b.Path));
        Assert.True(File.Exists(Path.Combine(_service.BackupDir, "before update.zip")));
        Assert.Equal(SettingsBackupService.KeepCount + 1, Directory.GetFiles(_service.BackupDir).Length);
    }

    [Fact]
    public void Create_ClockSetBack_DoesNotDeleteTheNewBackup()
    {
        for (int i = 0; i < SettingsBackupService.KeepCount; i++)
        {
            Write("Settings.coc", Block("General", $"\"a\": {i}"));
            Create();
        }

        _now = new DateTime(2020, 1, 1);
        Write("Settings.coc", Block("General", "\"a\": \"new\""));
        string path = Create().Path!;

        Assert.True(File.Exists(path));
        Assert.Equal(SettingsBackupService.KeepCount, _service.List().Count);
    }

    [Fact]
    public void Create_TwiceInOneSecond_KeepsBothInOrder()
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        string first = Create().Path!;
        Write("Settings.coc", Block("General", "\"a\": 2"));
        string second = Create(minutesLater: 0).Path!;

        Assert.Equal([second, first], _service.List().Select(b => b.Path));
    }

    // === 损坏的文件 ===

    [Fact]
    public void CheckDamage_UsesTheLatestGoodContent()
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        Write(Mod, Block("A", "\"a\": 1"));
        Create();
        Write(Mod, Block("A", "\"a\": 2"));
        Create();
        File.Delete(FullPath(Mod));
        Write("Settings.coc", Block("General", "\"a\": 3"));
        Create();
        Assert.Equal(SettingsDamage.None, _service.CheckDamage());

        Write("Settings.coc", "");
        Write(Mod, "A\r\n{\n    \"a\": 9");
        Write("ModsSettings/B/B.coc", "");
        SettingsDamage damage = _service.CheckDamage();

        Assert.Equal(
            [(Mod, new DateTime(2026, 12, 27, 10, 2, 0)), ("Settings.coc", new DateTime(2026, 12, 27, 10, 3, 0))],
            damage.Restorable.Select(i => (i.RelativePath, i.BackupTime)));
        Assert.Equal(["ModsSettings/B/B.coc"], damage.WithoutBackup);

        SettingsRestoreResult result = _service.Restore(damage.Restorable);

        Assert.Equal(2, result.Restored);
        Assert.Empty(result.Failures);
        Assert.Equal(Block("A", "\"a\": 2"), Read(Mod));
        Assert.Equal(Block("General", "\"a\": 3"), Read("Settings.coc"));

        // 写了一半的内容另留一份；空文件没有可留的，也不留临时文件
        Assert.Equal("A\r\n{\n    \"a\": 9", Read(Mod + ".bad"));
        Assert.False(File.Exists(FullPath("Settings.coc.bad")));
        Assert.Equal(["A.coc", "A.coc.bad"], Directory.GetFiles(FullPath("ModsSettings/A")).Select(Path.GetFileName).Order());
        Assert.Empty(_service.CheckDamage().Restorable);
    }

    [Fact]
    public void GameRunning_NothingIsCheckedOrRestored()
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        Create();
        Write("Settings.coc", "");
        SettingsDamage damage = _service.CheckDamage();

        _gameRunning = true;

        Assert.Same(SettingsDamage.None, _service.CheckDamage());
        Assert.True(_service.Restore(damage.Restorable).GameRunning);
        Assert.Equal("", Read("Settings.coc"));
    }

    [Fact]
    public void Restore_FileInUse_IsReported_AndOthersContinue()
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        Write(Mod, Block("A", "\"a\": 1"));
        Create();
        Write("Settings.coc", "");
        Write(Mod, "");
        SettingsDamage damage = _service.CheckDamage();

        SettingsRestoreResult result;
        using (new FileStream(FullPath(Mod), FileMode.Open, FileAccess.Read, FileShare.Read))
            result = _service.Restore(damage.Restorable);

        Assert.Equal(1, result.Restored);
        Assert.Equal(Mod, Assert.Single(result.Failures).RelativePath);
        Assert.Equal(Block("General", "\"a\": 1"), Read("Settings.coc"));
        Assert.Equal([FullPath(Mod).Replace('/', '\\')], Directory.GetFiles(FullPath("ModsSettings/A")).Select(p => p.Replace('/', '\\')));
    }

    [Fact]
    public void DamagedUserState_ComesBackWithoutTheLastSave()
    {
        Write(UserState, Block("User Settings", "\"lastSaveGameMetadata\": \"old\",\n    \"unlockAll\": true"));
        Create();
        Write(UserState, "User");

        _service.Restore(_service.CheckDamage().Restorable);

        Assert.Equal(Block("User Settings", "\"unlockAll\": true"), Read(UserState));
    }

    // === 手动恢复 ===

    [Fact]
    public void PlanRestore_ListsOnlyWhatDiffers()
    {
        Write("Settings.coc", Block("General", "\"a\": 1"));
        Write("Editor.coc", Block("Editor", "\"e\": 1"));
        Write(UserState, Block("User Settings", "\"unlockAll\": true"));
        Write(Mod, Block("A", "\"a\": 1"));
        string backup = Create().Path!;

        Write("Settings.coc", Block("General", "\"a\": 2"));
        Write(UserState, Block("User Settings", "\"unlockAll\": false"));
        Write("ModsSettings/B/B.coc", Block("B", "\"b\": 1"));
        File.Delete(FullPath(Mod));

        SettingsRestorePlan plan = _service.PlanRestore(backup);

        Assert.Equal(4, plan.FileCount);
        Assert.Equal(new DateTime(2026, 12, 27, 10, 1, 0), plan.Backup.Time);
        Assert.Equal([Mod, "Settings.coc"], plan.Items.Select(i => i.RelativePath));

        // 恢复前再存一份，当前的内容就能换回来
        Create();
        Assert.Equal(2, _service.Restore(plan.Items).Restored);
        Assert.Equal(Block("General", "\"a\": 1"), Read("Settings.coc"));
        Assert.Equal(Block("A", "\"a\": 1"), Read(Mod));
        Assert.Equal(Block("User Settings", "\"unlockAll\": false"), Read(UserState));
        Assert.Equal(Block("B", "\"b\": 1"), Read("ModsSettings/B/B.coc"));
        Assert.Empty(_service.PlanRestore(backup).Items);
        Assert.Equal(Block("General", "\"a\": 2"), ReadZip(_service.List()[0].Path)["Settings.coc"]);
    }

    [Fact]
    public void PlanRestore_IgnoresEntriesOutsideTheSettingsFolders()
    {
        string zip = WriteZip("other.zip",
            ("../evil.coc", Block("E", "\"e\": 1")),
            ("ModsSettings/../../evil.coc", Block("E", "\"e\": 1")),
            ("Mods/evil.coc", Block("E", "\"e\": 1")),
            ("ModsSettings/A/half.coc", "A\r\n{"),
            ("ModsSettings\\A\\A.coc", Block("A", "\"a\": 1")));

        SettingsRestorePlan plan = _service.PlanRestore(zip);

        Assert.Equal(1, plan.FileCount);
        Assert.Equal(Mod, Assert.Single(plan.Items).RelativePath);
    }

    [Fact]
    public void PlanRestore_NotABackup()
    {
        Assert.Equal(0, _service.PlanRestore(WriteZip("photos.zip", ("a.png", "x"))).FileCount);

        string text = Path.Combine(_root, "text.zip");
        File.WriteAllText(text, "not a zip");
        Assert.Throws<InvalidDataException>(() => _service.PlanRestore(text));
    }

    // === 目录 ===

    [Fact]
    public void BackupDir_DefaultIsOutsideTheGameFolder_CustomRootStaysInside()
    {
        var standard = UserDataPaths.CreateDefault();
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MapExTools", "SettingsBackups"),
            standard.SettingsBackupDir);
        Assert.Equal(standard.SettingsBackupDir, new UserDataPaths(UserDataPaths.DefaultRoot.ToUpperInvariant() + "\\").SettingsBackupDir);

        // --user-data 指向别处时与平时的备份分开；点开头的目录游戏不扫描
        Assert.Equal(Path.Combine(_root, ".MapExTools", "SettingsBackups"), _service.BackupDir);
    }

    // === 文字 ===

    [Fact]
    public void Text_ListsFilesAndTimes()
    {
        const string lang = UiLanguage.SimplifiedChinese;
        var time = new DateTime(2026, 12, 27, 2, 10, 33);
        var damage = new SettingsDamage([new SettingsRestoreItem(Mod, [], time)], []);

        Assert.Contains("• ModsSettings\\A\\A.coc（2026-12-27 02:10 的备份）", SettingsBackupText.ConfirmDamaged(damage, lang));
        Assert.Contains("• ModsSettings\\A\\A.coc（2026-12-27 02:10 的备份）", SettingsBackupText.LaunchRefused(damage, lang));
        Assert.Contains("最近一份：2026-12-27 02:10", SettingsBackupText.RestoreTip(new SettingsBackupInfo("x", time), lang));
        Assert.Contains("还没有备份", SettingsBackupText.RestoreTip(null, lang));

        Assert.Null(SettingsBackupText.Created(new SettingsBackupResult(null, 0, [Mod]), lang));
        Assert.Equal("已备份设置（3 个文件）。", SettingsBackupText.Created(new SettingsBackupResult("x", 3, []), lang));
        Assert.EndsWith("ModsSettings\\A\\A.coc、Editor.coc", SettingsBackupText.Created(new SettingsBackupResult("x", 3, [Mod, "Editor.coc"]), lang));
    }

    [Fact]
    public void Text_LongListsAreCut()
    {
        SettingsRestoreItem[] items = Enumerable.Range(0, 13)
            .Select(i => new SettingsRestoreItem($"ModsSettings/M{i}/M{i}.coc", [], _now))
            .ToArray();
        string text = SettingsBackupText.ConfirmRestore(new SettingsRestorePlan(new SettingsBackupInfo("x", _now), 20, items), UiLanguage.SimplifiedChinese);

        Assert.Contains("这 13 个设置文件", text);
        Assert.Contains("M9.coc", text);
        Assert.DoesNotContain("M10.coc", text);
        Assert.Contains("……还有 3 个", text);
    }
}
