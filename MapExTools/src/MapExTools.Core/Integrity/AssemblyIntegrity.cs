using System.Globalization;
using System.Reflection.Metadata;
using MapExTools.Core.Conflicts;

namespace MapExTools.Core.Integrity;

/// <summary>模组完整性检查的提示分级（完全独立于冲突预检 <c>ConflictSeverity</c>）。</summary>
public enum IntegritySeverity
{
    /// <summary>加载事实或常规技术特征知情备注。</summary>
    Info = 0,

    /// <summary>检测到混淆、加壳、畸形元数据/IL、伪装、高危 P/Invoke 或动态载荷等建议谨慎使用的特征。</summary>
    Caution = 1,
}

/// <summary>单个程序集在静态完整性检查中产出的 14 种语言无关结构化信号类型。</summary>
public enum AssemblyIntegritySignalKind
{
    /// <summary>规则 ①：畸形 IL / 方法体 / 元数据表 / 签名 / 嵌套上限 / 嵌入资源偏移异常。</summary>
    MalformedIlOrMetadata,

    /// <summary>规则 ②：已知混淆器特性/类型指纹，或托管 PE 含加壳节名 / 空或不可打印节名 / RWX 可写可执行段。</summary>
    ObfuscatorOrPackerSignature,

    /// <summary>规则 ③：<c>&lt;Module&gt;</c> 定义非编译器全局成员，或 <c>&lt;Module&gt;::.cctor</c> 含内存指针写 / 高危 API。</summary>
    ModuleGlobalTamper,

    /// <summary>规则 ④：同参异返重载诱导，或 <c>Il1</c> / <c>O0</c> 视觉同形长标识符。</summary>
    OverloadOrHomoglyphRenaming,

    /// <summary>规则 ⑤：标识符（含命名空间与非 <c>&lt;Module&gt;</c> 成员）包含控制字符、零宽格式符、私用区、未分配码位或孤立 UTF-16 代理项。</summary>
    HiddenOrControlIdentifiers,

    /// <summary>规则 ⑦：混合模式非纯 IL（未置 <c>CorFlags.ILOnly</c>）。</summary>
    MixedModeNativeCode,

    /// <summary>规则 ⑥：实现 <c>IMod</c> 却冒用引擎/基础库程序集名，或磁盘文件名伪装保留库名 / <c>0Harmony.dll</c> / Burst 原生后缀。</summary>
    IdentityMasquerade,

    /// <summary>规则 ⑧：非豁免程序集声明高危原生内存 / 反调试 <c>P/Invoke</c>。</summary>
    SuspiciousNativePInvoke,

    /// <summary>规则 ⑨：内存字节加载配对称加密 / 高熵无魔数资源 / 网络下载、运行时编译整程序集，或触发谨慎信号伴随外部脚本执行。</summary>
    DynamicEncryptedOrCompiledPayload,

    /// <summary>规则 ⑩：无 CLR 头的原生 DLL 包含明确加壳节名前缀。</summary>
    PackedNativeLibrary,

    /// <summary>独立 <c>0Harmony</c> 版本不是 CS2 通用的 <c>2.2.2</c>、误用 .NET Core 薄包或 SHA-256 与官方 2.2.2 不符。</summary>
    HarmonyAssemblyIssue,

    /// <summary>规则 ⑪：常规内嵌加载器（Costura）、合并 Harmony 或无已知加密/网络触发器的内存字节加载。</summary>
    EmbeddedAssemblyLoader,

    /// <summary>规则 ⑪：合法或独立出现的动态程序集发射（<c>DefineDynamicAssembly</c>）。</summary>
    DynamicAssemblyEmit,

    /// <summary>规则 ⑪：仅包含 <c>SuppressIldasmAttribute</c> 且无其他异常信号。</summary>
    SuppressIldasmOnly,
}

/// <summary>面向报告渲染层的 15 种语言无关完整性发现种类（与 <see cref="AssemblyIntegritySignalKind"/> 及读头分流建立无损 1 对 1 映射）。</summary>
public enum IntegrityFindingKind
{
    /// <summary>无法读取或损坏的托管程序集、非 PE <c>.dll</c> 或被本地同名副本覆盖的不可读 DLL。</summary>
    UnreadableAssembly,

    /// <summary>畸形 IL / 元数据导致字节码完整性检查存在异常。</summary>
    IncompleteBytecodeInspection,

    /// <summary>混淆器指纹、异常 PE 节或 RWX 自修改段。</summary>
    ObfuscatedOrPackerSignature,

    /// <summary><c>&lt;Module&gt;</c> 全局成员或模块构造器篡改。</summary>
    ModuleGlobalTamper,

    /// <summary>同参异返重载诱导或视觉同形混淆命名。</summary>
    OverloadOrHomoglyphRenaming,

    /// <summary>控制字符、零宽字符、孤立代理项等异常隐藏字符标识。</summary>
    HiddenOrControlIdentifiers,

    /// <summary>混合模式非纯 IL 托管程序集。</summary>
    MixedModeNativeCode,

    /// <summary>程序集内部名、保留库文件名、<c>0Harmony.dll</c> 文件名或 Burst 后缀伪装。</summary>
    IdentityMasquerade,

    /// <summary>高危原生内存 / 反调试 <c>P/Invoke</c> 导入。</summary>
    SuspiciousNativePInvoke,

    /// <summary>动态加密 / 远程 / 运行时编译载荷或外部脚本执行。</summary>
    DynamicEncryptedOrCompiledPayload,

    /// <summary>含明确加壳节的原生 DLL。</summary>
    PackedNativeLibrary,

    /// <summary>随包 <c>0Harmony</c> 版本非 CS2 通用 <c>2.2.2</c>、目标框架不匹配或与官方发行版校验值不符。</summary>
    HarmonyAssemblyIssue,

    /// <summary>内嵌或内存程序集加载（备注）。</summary>
    EmbeddedAssemblyLoader,

    /// <summary>动态程序集发射（备注）。</summary>
    DynamicAssemblyEmit,

    /// <summary>仅声明 <c>SuppressIldasmAttribute</c> 的轻度备注。</summary>
    SuppressIldasmNotice,
}

/// <summary>读头分流中不可读取文件的细分类别。</summary>
public enum IntegrityUnreadableKind
{
    /// <summary>I/O 异常、含 CLR 头但元数据损坏 / 非程序集（netmodule）/ 程序集名为空等托管损坏。</summary>
    MalformedManaged,

    /// <summary>无有效 MZ / PE 头（如 Mach-O、ELF、零字节或普通文本），游戏会静默忽略。</summary>
    NotPortableExecutable,
}

/// <summary>
/// 单个程序集检测到的语言无关结构化信号。
/// <para><b>三语缓存铁律</b>：严禁在任何字段中预拼自然语言句子，仅存放文件名、符号名、API 名、枚举码与计数。</para>
/// </summary>
public sealed record AssemblyIntegritySignal(
    string AssemblyFileName,
    AssemblyIntegritySignalKind Kind,
    IntegritySeverity Severity,
    string? SubKind = null,
    string? DetailToken = null,
    string? SecondaryToken = null,
    int Count = 0)
{
    /// <summary>按无损 1 对 1 映射表转换为报告层的 <see cref="IntegrityFinding"/>。</summary>
    public IntegrityFinding ToFinding() => Kind switch
    {
        AssemblyIntegritySignalKind.MalformedIlOrMetadata => new IntegrityFinding(
            IntegrityFindingKind.IncompleteBytecodeInspection,
            Severity,
            SubKind,
            AssemblyFileName,
            Count.ToString(CultureInfo.InvariantCulture),
            SecondaryToken),

        AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature => new IntegrityFinding(
            IntegrityFindingKind.ObfuscatedOrPackerSignature,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            SecondaryToken),

        AssemblyIntegritySignalKind.ModuleGlobalTamper => new IntegrityFinding(
            IntegrityFindingKind.ModuleGlobalTamper,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            SecondaryToken),

        AssemblyIntegritySignalKind.OverloadOrHomoglyphRenaming => new IntegrityFinding(
            IntegrityFindingKind.OverloadOrHomoglyphRenaming,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            SecondaryToken),

        AssemblyIntegritySignalKind.HiddenOrControlIdentifiers => new IntegrityFinding(
            IntegrityFindingKind.HiddenOrControlIdentifiers,
            Severity,
            SubKind,
            AssemblyFileName,
            Count.ToString(CultureInfo.InvariantCulture),
            SecondaryToken),

        AssemblyIntegritySignalKind.MixedModeNativeCode => new IntegrityFinding(
            IntegrityFindingKind.MixedModeNativeCode,
            Severity,
            SubKind,
            AssemblyFileName,
            null,
            null),

        AssemblyIntegritySignalKind.IdentityMasquerade => new IntegrityFinding(
            IntegrityFindingKind.IdentityMasquerade,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            null),

        AssemblyIntegritySignalKind.SuspiciousNativePInvoke => new IntegrityFinding(
            IntegrityFindingKind.SuspiciousNativePInvoke,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            null),

        AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload => new IntegrityFinding(
            IntegrityFindingKind.DynamicEncryptedOrCompiledPayload,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            SecondaryToken),

        AssemblyIntegritySignalKind.PackedNativeLibrary => new IntegrityFinding(
            IntegrityFindingKind.PackedNativeLibrary,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            null),

        AssemblyIntegritySignalKind.HarmonyAssemblyIssue => new IntegrityFinding(
            IntegrityFindingKind.HarmonyAssemblyIssue,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            SecondaryToken),

        AssemblyIntegritySignalKind.EmbeddedAssemblyLoader => new IntegrityFinding(
            IntegrityFindingKind.EmbeddedAssemblyLoader,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            null),

        AssemblyIntegritySignalKind.DynamicAssemblyEmit => new IntegrityFinding(
            IntegrityFindingKind.DynamicAssemblyEmit,
            Severity,
            SubKind,
            AssemblyFileName,
            DetailToken,
            null),

        AssemblyIntegritySignalKind.SuppressIldasmOnly => new IntegrityFinding(
            IntegrityFindingKind.SuppressIldasmNotice,
            Severity,
            null,
            AssemblyFileName,
            null,
            null),

        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, null),
    };
}

/// <summary>单个程序集完整性检查结果（可按文件指纹跨界面语言缓存复用）。</summary>
public sealed record AssemblyIntegrityResult(
    string? AssemblyName,
    IReadOnlyList<AssemblyIntegritySignal> Signals,
    int ScannedMethodCount);

/// <summary>单程序集扫描过程中的畸形 IL 与元数据健康计数器（引用类型，供每程序集独立实例化并传入签名提供器）。</summary>
internal sealed class MalformedIlCounters
{
    public int UnreadableMethodBodies;
    public int InvalidOpcodesOrTruncated;
    public int InvalidMetadataTokens;
    public int InvalidUserStrings;
    public int SignatureDecodeErrors;
    public int MetadataRecursionCapHits;
    public int InvalidResourceOffsets;

    private HashSet<TypeSpecificationHandle>? _recordedCapTypeSpecs;

    /// <summary>按 <see cref="TypeSpecificationHandle"/> 去重记录递归超限，避免零分配校验器与保真签名解码器重复计数。</summary>
    public bool TryRecordTypeSpecCap(TypeSpecificationHandle handle)
    {
        _recordedCapTypeSpecs ??= [];
        if (_recordedCapTypeSpecs.Add(handle))
        {
            MetadataRecursionCapHits++;
            return true;
        }

        return false;
    }

    public int Total =>
        UnreadableMethodBodies +
        InvalidOpcodesOrTruncated +
        InvalidMetadataTokens +
        InvalidUserStrings +
        SignatureDecodeErrors +
        MetadataRecursionCapHits +
        InvalidResourceOffsets;

    public bool HasAny => Total > 0;

    /// <summary>构造语言无关分类组合码（如 <c>"MethodBody+Opcode+Token+Resource"</c>）。</summary>
    public string BuildSubKindCode()
    {
        var parts = new List<string>(7);
        if (UnreadableMethodBodies > 0) parts.Add("MethodBody");
        if (InvalidOpcodesOrTruncated > 0) parts.Add("Opcode");
        if (InvalidMetadataTokens > 0) parts.Add("Token");
        if (InvalidUserStrings > 0) parts.Add("UserString");
        if (SignatureDecodeErrors > 0) parts.Add("Signature");
        if (MetadataRecursionCapHits > 0) parts.Add("Recursion");
        if (InvalidResourceOffsets > 0) parts.Add("Resource");
        return string.Join('+', parts);
    }

    /// <summary>构造语言无关分项计数码（如 <c>"MethodBody=1,Opcode=2"</c>）。</summary>
    public string BuildBreakdownCode()
    {
        var parts = new List<string>(7);
        if (UnreadableMethodBodies > 0) parts.Add($"MethodBody={UnreadableMethodBodies.ToString(CultureInfo.InvariantCulture)}");
        if (InvalidOpcodesOrTruncated > 0) parts.Add($"Opcode={InvalidOpcodesOrTruncated.ToString(CultureInfo.InvariantCulture)}");
        if (InvalidMetadataTokens > 0) parts.Add($"Token={InvalidMetadataTokens.ToString(CultureInfo.InvariantCulture)}");
        if (InvalidUserStrings > 0) parts.Add($"UserString={InvalidUserStrings.ToString(CultureInfo.InvariantCulture)}");
        if (SignatureDecodeErrors > 0) parts.Add($"Signature={SignatureDecodeErrors.ToString(CultureInfo.InvariantCulture)}");
        if (MetadataRecursionCapHits > 0) parts.Add($"Recursion={MetadataRecursionCapHits.ToString(CultureInfo.InvariantCulture)}");
        if (InvalidResourceOffsets > 0) parts.Add($"Resource={InvalidResourceOffsets.ToString(CultureInfo.InvariantCulture)}");
        return string.Join(',', parts);
    }
}

/// <summary>面向报告层与三语渲染器的语言无关单条完整性发现。</summary>
public sealed record IntegrityFinding(
    IntegrityFindingKind Kind,
    IntegritySeverity Severity,
    string? SubKind = null,
    string? Arg0 = null,
    string? Arg1 = null,
    string? Arg2 = null);

/// <summary>按模组包聚合后的单张完整性评估条目（<see cref="Severity"/> 取全部发现中的最高等级）。</summary>
public sealed record ModIntegrityItem(
    string PackageKey,
    string DisplayName,
    ModInstallSource Source,
    string? PdxModId,
    string? DisplayVersion,
    string? DirectoryPath,
    IntegritySeverity Severity,
    IReadOnlyList<IntegrityFinding> Findings);

/// <summary>完整播放集按需模组完整性检查报告（仅只读检查用户配置目录下的已启用模组 DLL）。</summary>
public sealed record ModIntegrityReport(
    string? EffectivePlaysetId,
    string? EffectivePlaysetName,
    bool IsTargetActivePlayset,
    int ScannedPackageCount,
    int ScannedDllCount,
    int ScannedMethodCount,
    TimeSpan Elapsed,
    DateTime ScannedAtUtc,
    IReadOnlyList<ModIntegrityItem> Items,
    int CautionCount,
    int InfoCount,
    string? PlaysetConfigError = null);

/// <summary>按需完整性扫描的进度快照。</summary>
public sealed record IntegrityScanProgress(
    int ScannedDlls,
    int TotalDlls,
    string? CurrentAssemblyName = null);
