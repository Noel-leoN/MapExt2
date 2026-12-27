using System.Globalization;
using System.IO.Compression;
using MapExTools.Core.Paths;

namespace MapExTools.Core.Backup;

/// <summary>一份备份：ZIP 的路径与备份时间。</summary>
public sealed record SettingsBackupInfo(string Path, DateTime Time);

/// <summary>备份一次的结果。</summary>
/// <param name="Path">新备份的路径；设置与最近一份相同、没有重复存时为 null。</param>
/// <param name="FileCount">收进新备份的文件数。</param>
/// <param name="Skipped">只写了一半或读不到、没有收进的文件。空文件没有内容可存，不列出。</param>
public sealed record SettingsBackupResult(string? Path, int FileCount, IReadOnlyList<string> Skipped);

/// <summary>要从备份写回的一个文件。</summary>
public sealed record SettingsRestoreItem(string RelativePath, byte[] Content, DateTime BackupTime);

/// <summary>损坏的设置文件。</summary>
/// <param name="Restorable">备份里有完好内容的，取最近的一份。</param>
/// <param name="WithoutBackup">备份里也没有的。</param>
public sealed record SettingsDamage(IReadOnlyList<SettingsRestoreItem> Restorable, IReadOnlyList<string> WithoutBackup)
{
    public static SettingsDamage None { get; } = new([], []);
}

/// <summary>用一份备份恢复时要做的事。</summary>
/// <param name="FileCount">这份备份里的设置文件数；0 表示不是设置备份。</param>
/// <param name="Items">当前没有或与备份不同、需要写回的文件。</param>
public sealed record SettingsRestorePlan(SettingsBackupInfo Backup, int FileCount, IReadOnlyList<SettingsRestoreItem> Items);

/// <summary>一个没能恢复的文件与原因。</summary>
public sealed record SettingsRestoreFailure(string RelativePath, string Error);

/// <summary>恢复的结果。</summary>
/// <param name="GameRunning">游戏正在运行，什么都没做。</param>
public sealed record SettingsRestoreResult(int Restored, IReadOnlyList<SettingsRestoreFailure> Failures, bool GameRunning = false);

/// <summary>
/// 设置文件的备份与恢复。每份备份是一个 ZIP，条目名就是相对游戏用户目录的路径，退出游戏后直接解压到该目录也能还原。
/// 损坏的文件不收进备份，免得顶掉完好的内容。
/// </summary>
public sealed class SettingsBackupService
{
    /// <summary>保留的份数。一份通常只有几十 KB。</summary>
    public const int KeepCount = 20;

    private const string NamePrefix = "settings-";
    private const string NameTimeFormat = "yyyyMMdd-HHmmss";
    private const string NameExtension = ".zip";

    /// <summary>单个设置文件的上限，防止误选别的 ZIP 时读进很大的内容。</summary>
    private const long MaxFileSize = 32 * 1024 * 1024;

    private readonly string _root;
    private readonly Func<bool> _isGameRunning;
    private readonly Func<DateTime> _now;

    public SettingsBackupService(UserDataPaths paths, Func<bool> isGameRunning, Func<DateTime>? now = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(isGameRunning);

        _root = paths.Root;
        BackupDir = paths.SettingsBackupDir;
        _isGameRunning = isGameRunning;
        _now = now ?? (() => DateTime.Now);
    }

    /// <summary>存放备份的目录，第一次备份时才建立。</summary>
    public string BackupDir { get; }

    /// <summary>已有的备份，新的在前。改过名字的不算在内，也就不会被自动清理。</summary>
    public IReadOnlyList<SettingsBackupInfo> List()
    {
        var list = new List<SettingsBackupInfo>();
        try
        {
            if (Directory.Exists(BackupDir))
            {
                foreach (string path in Directory.EnumerateFiles(BackupDir, NamePrefix + "*" + NameExtension))
                {
                    if (TryParseTime(path, out DateTime time))
                        list.Add(new SettingsBackupInfo(path, time));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录读不了时当作没有备份；真要写新备份时会报出原因
        }

        return list.OrderByDescending(b => b.Time).ToList();
    }

    /// <summary>
    /// 备份当前的设置文件；与最近一份相同时不重复存。超出 <see cref="KeepCount"/> 的旧备份随后删除。
    /// </summary>
    /// <exception cref="IOException">写入失败。</exception>
    /// <exception cref="UnauthorizedAccessException">没有写入权限。</exception>
    public SettingsBackupResult Create()
    {
        IReadOnlyList<SettingsFile> files = SettingsFiles.Read(_root);
        List<SettingsFile> good = files.Where(f => f.State == SettingsFileState.Good).ToList();
        List<string> skipped = files
            .Where(f => f.State == SettingsFileState.Unreadable || f is { State: SettingsFileState.Damaged, Content.Length: > 0 })
            .Select(f => f.RelativePath)
            .ToList();
        if (good.Count == 0 || (List() is [{ } latest, ..] && IsUnchanged(files, latest.Path)))
            return new SettingsBackupResult(null, 0, skipped);

        string path = Write(good);

        // 刚存的一份不参与清理：系统时间被调回去时，它按时间会排到最后
        foreach (SettingsBackupInfo old in List().Where(b => b.Path != path).Skip(KeepCount - 1))
        {
            try
            {
                File.Delete(old.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 正被占用时留着，下次再删
            }
        }

        return new SettingsBackupResult(path, good.Count, skipped);
    }

    /// <summary>找出损坏的设置文件，并从最近的备份往前找它们的完好内容。游戏运行时文件可能正在写，不检查。</summary>
    public SettingsDamage CheckDamage()
    {
        if (_isGameRunning())
            return SettingsDamage.None;

        List<string> damaged = SettingsFiles.Read(_root)
            .Where(f => f.State == SettingsFileState.Damaged)
            .Select(f => f.RelativePath)
            .ToList();
        if (damaged.Count == 0)
            return SettingsDamage.None;

        var found = new Dictionary<string, SettingsRestoreItem>(StringComparer.OrdinalIgnoreCase);
        foreach (SettingsBackupInfo backup in List())
        {
            if (found.Count == damaged.Count)
                break;
            if (TryReadBackup(backup.Path, name => !found.ContainsKey(name) && damaged.Contains(name, StringComparer.OrdinalIgnoreCase)) is not { } contents)
                continue;

            foreach ((string path, byte[] content) in contents)
            {
                if (CreateItem(path, content, backup.Time) is { } item)
                    found[path] = item;
            }
        }

        return new SettingsDamage(
            damaged.Where(found.ContainsKey).Select(p => found[p]).ToList(),
            damaged.Where(p => !found.ContainsKey(p)).ToList());
    }

    /// <summary>读出一份备份并与当前设置比较，得出需要写回的文件。</summary>
    /// <exception cref="InvalidDataException">不是有效的 ZIP。</exception>
    /// <exception cref="IOException">读取失败。</exception>
    /// <exception cref="UnauthorizedAccessException">没有读取权限。</exception>
    public SettingsRestorePlan PlanRestore(string backupPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(backupPath);

        var backup = new SettingsBackupInfo(backupPath,
            TryParseTime(backupPath, out DateTime time) ? time : File.GetLastWriteTime(backupPath));
        Dictionary<string, byte[]> contents = ReadBackup(backupPath);
        Dictionary<string, SettingsFile> current = SettingsFiles.Read(_root)
            .ToDictionary(f => f.RelativePath, StringComparer.OrdinalIgnoreCase);

        var items = new List<SettingsRestoreItem>();
        foreach ((string path, byte[] content) in contents.OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase))
        {
            // UserState 记的是进度不是设置，现有的完好就不动它
            if (current.TryGetValue(path, out SettingsFile? file) && file.State == SettingsFileState.Good
                && (SettingsFiles.IsUserState(path) || SettingsFiles.SameSettings(file.Content, content)))
            {
                continue;
            }

            if (CreateItem(path, content, backup.Time) is { } item)
                items.Add(item);
        }

        return new SettingsRestorePlan(backup, contents.Count, items);
    }

    /// <summary>
    /// 把 <paramref name="items"/> 写回游戏用户目录，每个文件先写临时文件再整体替换；个别失败不影响其余。
    /// 被替换的损坏文件里可能有备份之后的新内容，非空时留一份 <c>.bad</c>。
    /// </summary>
    public SettingsRestoreResult Restore(IReadOnlyList<SettingsRestoreItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (_isGameRunning())
            return new SettingsRestoreResult(0, [], GameRunning: true);

        int restored = 0;
        var failures = new List<SettingsRestoreFailure>();
        foreach (SettingsRestoreItem item in items)
        {
            try
            {
                if (!SettingsFiles.IsSettingsPath(item.RelativePath))
                    throw new IOException(item.RelativePath);

                string path = Path.GetFullPath(Path.Combine(_root, item.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                string dir = Path.GetDirectoryName(path)!;
                Directory.CreateDirectory(dir);
                KeepDamagedCopy(path);
                WriteFile(Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp"), path, overwrite: true,
                    stream => stream.Write(item.Content));
                restored++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add(new SettingsRestoreFailure(item.RelativePath, ex.Message));
            }
        }

        return new SettingsRestoreResult(restored, failures);
    }

    // === 备份包 ===

    private string Write(IReadOnlyList<SettingsFile> files)
    {
        Directory.CreateDirectory(BackupDir);

        // 同一秒里再存一份时往后挪一秒，文件名始终能按时间排序
        DateTime time = _now();
        string path;
        while (File.Exists(path = Path.Combine(BackupDir, NamePrefix + time.ToString(NameTimeFormat, CultureInfo.InvariantCulture) + NameExtension)))
            time = time.AddSeconds(1);

        // 临时文件名固定：中途断电留下的残件下次会被覆盖，不会越积越多
        WriteFile(Path.Combine(BackupDir, "pending.tmp"), path, overwrite: false, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            foreach (SettingsFile file in files)
            {
                ZipArchiveEntry entry = zip.CreateEntry(file.RelativePath);

                // ZIP 只能记 1980 到 2107 年
                if (file.LastWriteTime.Year is >= 1980 and <= 2107)
                    entry.LastWriteTime = file.LastWriteTime;
                using Stream content = entry.Open();
                content.Write(file.Content);
            }
        });
        return path;
    }

    /// <summary>
    /// 与最近一份备份相比，设置有没有变化。<see cref="SettingsFiles.UserStateFile"/> 每局都变，不计入；
    /// 损坏或读不到的文件也不算变化，否则会多存一份更不完整的。
    /// </summary>
    private static bool IsUnchanged(IReadOnlyList<SettingsFile> current, string latestPath)
    {
        if (TryReadBackup(latestPath) is not { } latest)
            return false;

        var names = new HashSet<string>(current.Select(f => f.RelativePath), StringComparer.OrdinalIgnoreCase);
        return latest.Keys.All(path => SettingsFiles.IsUserState(path) || names.Contains(path))
            && current
                .Where(f => f.State == SettingsFileState.Good && !SettingsFiles.IsUserState(f.RelativePath))
                .All(f => latest.TryGetValue(f.RelativePath, out byte[]? old) && SettingsFiles.SameSettings(f.Content, old));
    }

    private static Dictionary<string, byte[]>? TryReadBackup(string path, Predicate<string>? wanted = null)
    {
        try
        {
            return ReadBackup(path, wanted);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>读出备份包里完好的设置文件；路径不对、过大或内容损坏的条目跳过。</summary>
    /// <param name="wanted">只读这些条目；null 表示全部。</param>
    private static Dictionary<string, byte[]> ReadBackup(string path, Predicate<string>? wanted = null)
    {
        var contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using ZipArchive zip = ZipFile.OpenRead(path);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (!SettingsFiles.IsSettingsPath(name) || entry.Length > MaxFileSize || wanted?.Invoke(name) == false)
                continue;

            var content = new byte[entry.Length];
            using Stream stream = entry.Open();
            if (stream.ReadAtLeast(content, content.Length, throwOnEndOfStream: false) == content.Length
                && SettingsFiles.IsReadable(content))
            {
                contents[name] = content;
            }
        }

        return contents;
    }

    private static bool TryParseTime(string path, out DateTime time)
    {
        string name = Path.GetFileName(path);
        time = default;
        return name.StartsWith(NamePrefix, StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(NameExtension, StringComparison.OrdinalIgnoreCase)
            && DateTime.TryParseExact(name[NamePrefix.Length..^NameExtension.Length], NameTimeFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    // === 写回 ===

    private static SettingsRestoreItem? CreateItem(string relativePath, byte[] content, DateTime backupTime)
    {
        byte[]? restored = SettingsFiles.IsUserState(relativePath) ? SettingsFiles.WithoutLastSave(content) : content;
        return restored == null ? null : new SettingsRestoreItem(relativePath, restored, backupTime);
    }

    private static void KeepDamagedCopy(string path)
    {
        if (File.Exists(path) && File.ReadAllBytes(path) is { Length: > 0 } content && !SettingsFiles.IsReadable(content))
            File.WriteAllBytes(path + ".bad", content);
    }

    /// <summary>写到临时文件并落到磁盘，再改名到位；失败时删掉临时文件，原有的文件不变。</summary>
    private static void WriteFile(string temp, string path, bool overwrite, Action<Stream> write)
    {
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
