using System.Globalization;
using MapExTools.Core.Localization;
using MapExtPDX;

namespace MapExTools.Core.CommandLine;

/// <summary>命令行参数错误的种类。</summary>
public enum CommandLineErrorKind
{
    /// <summary>不认识的选项或多出来的参数。</summary>
    Unknown,

    /// <summary>选项缺少取值。</summary>
    MissingValue,

    /// <summary>取值无效。</summary>
    InvalidValue,

    /// <summary>开关类选项带了取值（如 <c>--show=1</c>）。</summary>
    UnexpectedValue,

    /// <summary>同一选项出现多次。</summary>
    Duplicate,

    /// <summary>选项必须配合另一查询选项使用（如 <c>--playset</c> 需配合 <c>--check-conflicts</c>、<c>--check-integrity</c> 或 <c>--list-mods</c>）。</summary>
    RequiresOption,

    /// <summary>互斥选项不能同时使用（如存档／地图文件操作与其余命令互斥，契约 W11）。</summary>
    MutuallyExclusive,
}

/// <summary>命令行参数有误。界面与命令行用 <see cref="GetMessage"/> 取当前语言的文字。</summary>
public sealed class CommandLineException : Exception
{
    private readonly string? _messageKey;

    public CommandLineException(CommandLineErrorKind kind, string option, string? value = null, string? messageKey = null)
        : base(BuildMessage(UiLanguage.English, kind, option, value, messageKey))
    {
        Kind = kind;
        Option = option;
        Value = value;
        _messageKey = messageKey;
    }

    public CommandLineErrorKind Kind { get; }

    public string Option { get; }

    public string? Value { get; }

    public string GetMessage(string language) => BuildMessage(language, Kind, Option, Value, _messageKey);

    private static string BuildMessage(string language, CommandLineErrorKind kind, string option, string? value, string? messageKey) =>
        string.Format(CultureInfo.InvariantCulture, Strings.Get(language, messageKey ?? ("Cli.Err." + kind)), option, value ?? string.Empty);
}

/// <summary>一个 MapExt 启动设定对应的命令行选项，如 <c>--demand</c> 对应 <c>EnableDemandEcoSystem</c>。</summary>
public sealed record SettingOption(string Name, StartupKeyInfo Key);

/// <summary>解析后的命令行。</summary>
public sealed class CommandLineOptions
{
    public bool Help { get; init; }

    public bool Show { get; init; }

    public bool Reset { get; init; }

    public bool Launch { get; init; }

    public bool CheckConflicts { get; init; }

    public bool CheckIntegrity { get; init; }

    public bool ListPlaysets { get; init; }

    public bool ListMods { get; init; }

    /// <summary><c>--playset</c>：指定要读取或修改启用状态的本地播放集 ID 或名称（不切换当前播放集）。</summary>
    public string? Playset { get; init; }

    /// <summary><c>--activate-playset</c>：切换游戏当前激活的本地播放集 ID 或名称（游戏运行时拒绝）。</summary>
    public string? ActivatePlayset { get; init; }

    /// <summary><c>--enable-mod</c>：要在目标或当前播放集中启用的 PDX 模组正整数编号（去重保序）。</summary>
    public IReadOnlyList<string> EnableMods { get; init; } = [];

    /// <summary><c>--disable-mod</c>：要在目标或当前播放集中禁用的 PDX 模组正整数编号（去重保序）。</summary>
    public IReadOnlyList<string> DisableMods { get; init; } = [];

    /// <summary>是否包含播放集模组启用/禁用操作（D9）。</summary>
    public bool HasModToggle => EnableMods.Count > 0 || DisableMods.Count > 0;

    /// <summary><c>--lang</c>，已换成规范的语言代码。</summary>
    public string? Language { get; init; }

    /// <summary>测试用 <c>--user-data</c>：游戏用户数据目录。</summary>
    public string? UserData { get; init; }

    /// <summary>测试用 <c>--game-process</c>：检测游戏是否在运行所用的进程名。</summary>
    public string? GameProcess { get; init; }

    /// <summary><c>--rename-save</c>：重命名本地存档（需配 <c>--new-name</c>，游戏运行时拒绝，契约 W11 互斥）。</summary>
    public string? RenameSave { get; init; }

    /// <summary><c>--new-name</c>：<c>--rename-save</c> 的新显示名。</summary>
    public string? NewName { get; init; }

    /// <summary><c>--prefix-save-mode</c>：为本地存档添加或更新模式前缀（游戏运行时拒绝，契约 W11 互斥）。</summary>
    public string? PrefixSaveMode { get; init; }

    /// <summary><c>--edit-map</c>：改写本地地图 <c>.loc</c> 标题或描述（游戏运行时拒绝，契约 W11 互斥）。</summary>
    public string? EditMap { get; init; }

    /// <summary><c>--map-locale</c>：<c>--edit-map</c> 的目标语言代码；未传时默认当前 CLI 语言。</summary>
    public string? MapLocale { get; init; }

    /// <summary><c>--map-title</c>：<c>--edit-map</c> 的新标题；<c>null</c> 表示不改，空串表示删键。</summary>
    public string? MapTitle { get; init; }

    /// <summary><c>--map-desc</c>：<c>--edit-map</c> 的新描述；<c>null</c> 表示不改，空串表示删键。</summary>
    public string? MapDesc { get; init; }

    /// <summary>是否包含独立的存档／地图文件操作（W11 互斥组）。</summary>
    public bool HasPackageOperation => RenameSave != null || PrefixSaveMode != null || EditMap != null;

    /// <summary>要写入的设定：键名 → 取值（模式为模式名，开关为 bool）。</summary>
    public IReadOnlyDictionary<string, object> Settings { get; init; } = new Dictionary<string, object>();

    /// <summary>
    /// 是否在命令行里完成、不开窗口。只带 <c>--lang</c>、<c>--user-data</c>、<c>--game-process</c> 时照常打开界面。
    /// </summary>
    public bool IsCommandMode =>
        Help || Show || Reset || Launch || CheckConflicts || CheckIntegrity || ListPlaysets || ListMods
        || Playset != null || ActivatePlayset != null || HasModToggle || Settings.Count > 0
        || HasPackageOperation || NewName != null || MapLocale != null || MapTitle != null || MapDesc != null;
}

/// <summary>
/// 解析命令行（计划 2.2）。选项名不分大小写，取值可以写在下一个参数里，也可以写成 <c>--mode=ModeB</c>。
/// 设定类选项对应 <c>MapExtPDX.coc</c> 的 9 个受管键，取值规则沿用开发版 <c>Set-MapExtStartup.ps1</c>：
/// 模式为 <c>ModeA</c>／<c>ModeB</c>／<c>ModeC</c>／<c>ModeD</c>／<c>None</c>，开关为 <c>on</c>／<c>off</c>。
/// </summary>
public static class CommandLineParser
{
    // 设定选项名与 .coc 键名的对照。StartupKeys 增删键时这里要同步，单元测试会检查覆盖全部键
    private static readonly (string Option, string Key)[] s_settingNames =
    [
        ("--mode", StartupKeys.ModeKey),
        ("--economy-fix", "isEnableEconomyFix"),
        ("--demand", "EnableDemandEcoSystem"),
        ("--job-search", "EnableJobSearchEcoSystem"),
        ("--household-property", "EnableHouseholdPropertyEcoSystem"),
        ("--resource-buyer", "EnableResourceBuyerEcoSystem"),
        ("--resident-ai", "EnableResidentAIEcoSystem"),
        ("--downstream-ai", "EnableDownstreamAIEcoSystem"),
        ("--disable-load-game-validation", "DisableLoadGameValidation"),
    ];

    /// <summary>设定类选项，顺序同 <see cref="StartupKeys.Keys"/>。</summary>
    public static IReadOnlyList<SettingOption> SettingOptions { get; } = s_settingNames
        .Select(n => new SettingOption(n.Option, StartupKeys.FindKey(n.Key)
                                                 ?? throw new InvalidOperationException($"StartupKeys 里没有 {n.Key}")))
        .OrderBy(o => Array.IndexOf(StartupKeys.Keys, o.Key))
        .ToList();

    /// <exception cref="CommandLineException">参数有误。</exception>
    public static CommandLineOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        bool help = false, show = false, reset = false, launch = false, checkConflicts = false, checkIntegrity = false;
        bool listPlaysets = false, listMods = false;
        string? language = null, userData = null, gameProcess = null, playset = null, playsetWritten = null;
        string? activatePlayset = null, activatePlaysetWritten = null, firstToggleWritten = null;
        var enableMods = new List<string>();
        var enableSet = new HashSet<string>(StringComparer.Ordinal);
        var disableMods = new List<string>();
        var disableSet = new HashSet<string>(StringComparer.Ordinal);
        string? renameSave = null, renameSaveWritten = null, newName = null, newNameWritten = null;
        string? prefixSaveMode = null, prefixSaveWritten = null;
        string? editMap = null, editMapWritten = null, mapLocale = null, mapLocaleWritten = null;
        string? mapTitle = null, mapTitleWritten = null, mapDesc = null, mapDescWritten = null;
        string? firstOtherOpWritten = null;
        var settings = new Dictionary<string, object>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (arg is "-h" or "-?" or "/?")
            {
                help = true;
                continue;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 2)
                throw new CommandLineException(CommandLineErrorKind.Unknown, arg);

            int eq = arg.IndexOf('=');
            string written = eq < 0 ? arg : arg[..eq];
            string? inline = eq < 0 ? null : arg[(eq + 1)..];
            string name = written.ToLowerInvariant();

            SettingOption? setting = SettingOptions.FirstOrDefault(o => o.Name == name);
            bool isFlag = name is "--help" or "--show" or "--reset" or "--launch"
                          or "--check-conflicts" or "--check-integrity" or "--list-playsets" or "--list-mods";
            if (setting == null && !isFlag && name is not (
                    "--lang" or "--user-data" or "--game-process" or "--playset" or "--activate-playset"
                    or "--enable-mod" or "--disable-mod"
                    or "--rename-save" or "--new-name" or "--prefix-save-mode"
                    or "--edit-map" or "--map-locale" or "--map-title" or "--map-desc"))
                throw new CommandLineException(CommandLineErrorKind.Unknown, written);
            bool repeatable = name is "--enable-mod" or "--disable-mod";
            if (!repeatable && !seen.Add(name))
                throw new CommandLineException(CommandLineErrorKind.Duplicate, written);

            if (isFlag)
            {
                if (inline != null)
                    throw new CommandLineException(CommandLineErrorKind.UnexpectedValue, written);
                switch (name)
                {
                    case "--help":
                        help = true;
                        break;
                    case "--show":
                        show = true;
                        firstOtherOpWritten ??= written;
                        break;
                    case "--reset":
                        reset = true;
                        firstOtherOpWritten ??= written;
                        break;
                    case "--check-conflicts":
                        checkConflicts = true;
                        firstOtherOpWritten ??= written;
                        break;
                    case "--check-integrity":
                        checkIntegrity = true;
                        firstOtherOpWritten ??= written;
                        break;
                    case "--list-playsets":
                        listPlaysets = true;
                        firstOtherOpWritten ??= written;
                        break;
                    case "--list-mods":
                        listMods = true;
                        firstOtherOpWritten ??= written;
                        break;
                    default:
                        launch = true;
                        firstOtherOpWritten ??= written;
                        break;
                }

                continue;
            }

            string value = inline ?? TakeNext(args, ref i, written);
            switch (name)
            {
                case "--lang":
                    language = NormalizeLanguage(value) ?? throw Invalid(written, value);
                    break;
                case "--user-data":
                    userData = string.IsNullOrWhiteSpace(value) ? throw Invalid(written, value) : value;
                    break;
                case "--game-process":
                    gameProcess = NormalizeProcessName(value) ?? throw Invalid(written, value);
                    break;
                case "--playset":
                    playset = string.IsNullOrWhiteSpace(value) ? throw Invalid(written, value) : value.Trim();
                    playsetWritten = written;
                    firstOtherOpWritten ??= written;
                    break;
                case "--activate-playset":
                    activatePlayset = string.IsNullOrWhiteSpace(value) ? throw Invalid(written, value) : value.Trim();
                    activatePlaysetWritten = written;
                    firstOtherOpWritten ??= written;
                    break;
                case "--enable-mod":
                    ParseModIds(written, value, enableMods, enableSet);
                    firstToggleWritten ??= written;
                    firstOtherOpWritten ??= written;
                    break;
                case "--disable-mod":
                    ParseModIds(written, value, disableMods, disableSet);
                    firstToggleWritten ??= written;
                    firstOtherOpWritten ??= written;
                    break;
                case "--rename-save":
                    renameSave = string.IsNullOrWhiteSpace(value) ? throw Invalid(written, value) : value.Trim();
                    renameSaveWritten = written;
                    break;
                case "--new-name":
                    newName = value;
                    newNameWritten = written;
                    break;
                case "--prefix-save-mode":
                    prefixSaveMode = string.IsNullOrWhiteSpace(value) ? throw Invalid(written, value) : value.Trim();
                    prefixSaveWritten = written;
                    break;
                case "--edit-map":
                    editMap = string.IsNullOrWhiteSpace(value) ? throw Invalid(written, value) : value.Trim();
                    editMapWritten = written;
                    break;
                case "--map-locale":
                    mapLocale = string.IsNullOrWhiteSpace(value) ? throw Invalid(written, value) : value.Trim();
                    mapLocaleWritten = written;
                    break;
                case "--map-title":
                    mapTitle = value;
                    mapTitleWritten = written;
                    break;
                case "--map-desc":
                    mapDesc = value;
                    mapDescWritten = written;
                    break;
                default:
                    settings[setting!.Key.Name] = ParseSettingValue(setting, written, value);
                    firstOtherOpWritten ??= written;
                    break;
            }
        }

        if (!help)
        {
            if (newName != null && renameSave == null)
                throw new CommandLineException(CommandLineErrorKind.RequiresOption, newNameWritten ?? "--new-name", "--rename-save");
            if (mapLocale != null && editMap == null)
                throw new CommandLineException(CommandLineErrorKind.RequiresOption, mapLocaleWritten ?? "--map-locale", "--edit-map");
            if (mapTitle != null && editMap == null)
                throw new CommandLineException(CommandLineErrorKind.RequiresOption, mapTitleWritten ?? "--map-title", "--edit-map");
            if (mapDesc != null && editMap == null)
                throw new CommandLineException(CommandLineErrorKind.RequiresOption, mapDescWritten ?? "--map-desc", "--edit-map");

            // W11：包操作三者互斥，且不能与任何其他操作组合（仅可搭配 --lang / --user-data / --game-process）
            var pkgOps = new List<string>(3);
            if (renameSave != null) pkgOps.Add(renameSaveWritten ?? "--rename-save");
            if (prefixSaveMode != null) pkgOps.Add(prefixSaveWritten ?? "--prefix-save-mode");
            if (editMap != null) pkgOps.Add(editMapWritten ?? "--edit-map");

            if (pkgOps.Count > 1)
                throw new CommandLineException(CommandLineErrorKind.MutuallyExclusive, pkgOps[0], pkgOps[1]);
            if (pkgOps.Count == 1 && firstOtherOpWritten != null)
                throw new CommandLineException(CommandLineErrorKind.MutuallyExclusive, pkgOps[0], firstOtherOpWritten);

            if (renameSave != null && newName == null)
                throw new CommandLineException(CommandLineErrorKind.RequiresOption, renameSaveWritten ?? "--rename-save", "--new-name");
            if (editMap != null && mapTitle == null && mapDesc == null)
                throw new CommandLineException(CommandLineErrorKind.RequiresOption, editMapWritten ?? "--edit-map", "--map-title / --map-desc");

            bool hasModToggle = enableMods.Count > 0 || disableMods.Count > 0;
            if (hasModToggle)
            {
                foreach (string id in enableMods)
                {
                    if (disableSet.Contains(id))
                        throw new CommandLineException(CommandLineErrorKind.InvalidValue, id, messageKey: "Cli.Toggle.ConflictingModId");
                }

                if (activatePlayset != null)
                {
                    throw new CommandLineException(
                        CommandLineErrorKind.MutuallyExclusive,
                        firstToggleWritten ?? "--enable-mod",
                        activatePlaysetWritten ?? "--activate-playset",
                        messageKey: "Cli.Toggle.ConflictWithActivate");
                }
            }

            if (playset != null && !checkConflicts && !checkIntegrity && !listMods && !hasModToggle)
            {
                throw new CommandLineException(
                    CommandLineErrorKind.RequiresOption,
                    playsetWritten ?? "--playset",
                    "--check-conflicts / --check-integrity / --list-mods / --enable-mod / --disable-mod");
            }
        }

        return new CommandLineOptions
        {
            Help = help,
            Show = show,
            Reset = reset,
            Launch = launch,
            CheckConflicts = checkConflicts,
            CheckIntegrity = checkIntegrity,
            ListPlaysets = listPlaysets,
            ListMods = listMods,
            Playset = playset,
            ActivatePlayset = activatePlayset,
            EnableMods = enableMods,
            DisableMods = disableMods,
            RenameSave = renameSave,
            NewName = newName,
            PrefixSaveMode = prefixSaveMode,
            EditMap = editMap,
            MapLocale = mapLocale,
            MapTitle = mapTitle,
            MapDesc = mapDesc,
            Language = language,
            UserData = userData,
            GameProcess = gameProcess,
            Settings = settings,
        };
    }

    /// <summary>
    /// 参数解析失败时，从原始参数里找出能认的 <c>--lang</c> 与 <c>--user-data</c>，好用玩家要的语言报错。
    /// 都没有时为 null。
    /// </summary>
    public static (string? Language, string? UserData) PeekOptions(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        string? language = null, userData = null;
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            int eq = arg.IndexOf('=');
            string name = (eq < 0 ? arg : arg[..eq]).ToLowerInvariant();
            if (name is not ("--lang" or "--user-data"))
                continue;

            string? value;
            if (eq >= 0)
            {
                value = arg[(eq + 1)..];
            }
            else if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = args[++i];
            }
            else
            {
                value = null;
            }

            if (name == "--lang")
                language ??= NormalizeLanguage(value);
            else if (!string.IsNullOrWhiteSpace(value))
                userData ??= value;
        }

        return (language, userData);
    }

    /// <summary>
    /// <c>--lang</c> 的取值：<c>en-US</c>、<c>zh-HANS</c>、<c>zh-HANT</c>（不分大小写），也认 <c>en</c>、<c>zh</c>、
    /// <c>zh-CN</c>、<c>zh-TW</c> 等常见写法；其余返回 null。
    /// </summary>
    public static string? NormalizeLanguage(string? value)
    {
        if (UiLanguage.Normalize(value) is { } known)
            return known;

        return value?.Trim().ToLowerInvariant() switch
        {
            "en" => UiLanguage.English,
            "zh" or "zh-cn" or "zh-sg" or "zh-hans" => UiLanguage.SimplifiedChinese,
            "zh-tw" or "zh-hk" or "zh-mo" or "zh-hant" => UiLanguage.TraditionalChinese,
            _ => null,
        };
    }

    private static object ParseSettingValue(SettingOption option, string written, string value)
    {
        string text = value.Trim();
        if (option.Key.Kind == StartupKeyKind.Mode)
        {
            // 模式名不分大小写，换成游戏认的写法（游戏解析枚举名区分大小写）
            return StartupKeys.ModeNames.FirstOrDefault(m => string.Equals(m, text, StringComparison.OrdinalIgnoreCase))
                   ?? throw Invalid(written, value);
        }

        return text.ToLowerInvariant() switch
        {
            "on" => true,
            "off" => false,
            _ => throw Invalid(written, value),
        };
    }

    /// <summary>进程名去掉 <c>.exe</c>；空的或带路径时返回 null。</summary>
    private static string? NormalizeProcessName(string value)
    {
        string name = value.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name.Length == 0 || name.IndexOfAny(['\\', '/', ':']) >= 0 ? null : name;
    }

    /// <summary>取下一个参数作为取值；没有，或下一个是另一个选项时报缺少取值。</summary>
    private static string TakeNext(IReadOnlyList<string> args, ref int i, string option)
    {
        if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            throw new CommandLineException(CommandLineErrorKind.MissingValue, option);
        return args[++i];
    }

    private static void ParseModIds(string written, string rawValue, List<string> ordered, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            throw new CommandLineException(CommandLineErrorKind.InvalidValue, written, rawValue, messageKey: "Cli.Toggle.InvalidModId");

        string[] parts = rawValue.Split(',');
        foreach (string part in parts)
        {
            string trimmed = part.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '0' || !IsAllAsciiDigits(trimmed))
                throw new CommandLineException(CommandLineErrorKind.InvalidValue, written, part, messageKey: "Cli.Toggle.InvalidModId");

            if (seen.Add(trimmed))
                ordered.Add(trimmed);
        }
    }

    private static bool IsAllAsciiDigits(string text)
    {
        foreach (char c in text)
        {
            if (!char.IsAsciiDigit(c))
                return false;
        }

        return true;
    }

    private static CommandLineException Invalid(string option, string value) =>
        new(CommandLineErrorKind.InvalidValue, option, value);
}
