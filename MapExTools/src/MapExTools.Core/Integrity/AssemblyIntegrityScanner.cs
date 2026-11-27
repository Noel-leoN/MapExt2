using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using MapExTools.Core.Conflicts;

namespace MapExTools.Core.Integrity;

/// <summary>
/// 单个程序集的独立静态完整性深度扫描器：
/// 执行单遍全量 IL / 元数据健康检查（零早退盲区）、混淆器与 RWX 段识别、<c>&lt;Module&gt;</c> 篡改检查、
/// 保真签名重载诱导与同形名检测、<see cref="Rune.DecodeFromUtf16"/> 隐藏字符校验、身份伪装、混合模式、
/// 声明类型归因高危 P/Invoke、调用点归因动态加密/远程/编译载荷与原生加壳节检测。
/// </summary>
public static class AssemblyIntegrityScanner
{
    internal const int MaxMetadataRecursionDepth = 32;
    private const int MinHighEntropyResourceBytes = 16 * 1024;
    private const double HighEntropyThreshold = 7.6;

    private readonly record struct OpInfo(bool IsValid, OperandType OperandType, int OperandBytes);

    private static readonly OpInfo[] s_oneByteOps = new OpInfo[256];
    private static readonly OpInfo[] s_twoByteOps = new OpInfo[256];

    private static readonly string[] s_managedPackerSectionPrefixes =
    [
        ".vmp",
        ".themida",
        ".enigma",
        "UPX",
        ".UPX",
        ".MPRESS",
        "MPRESS",
        ".netshrink",
        ".reactor",
        ".aspack",
    ];

    private static readonly string[] s_nativePackerSectionPrefixes =
    [
        "UPX",
        ".UPX",
        ".vmp",
        ".themida",
        ".enigma",
        ".aspack",
        ".MPRESS",
        "MPRESS",
    ];

    private static readonly string[] s_obfuscatorMarkers =
    [
        "ConfusedByAttribute",
        "BabelObfuscatorAttribute",
        "BabelAttribute",
        "DotfuscatorAttribute",
        "SmartAssembly.Attributes.PoweredByAttribute",
        "CryptoObfuscator",
        "NineRays.Obfuscator",
        "Xenocode",
        "ObfuscatedByGoliath",
        "ZYXDNGuarder",
        "ArmDot",
        "Eazfuscator",
        "YanoAttribute",
        "DotNetPatcherObfuscatorAttribute",
        "DotNetPatcherPackerAttribute",
        "EMyPID_8234_",
    ];

    private static readonly SearchValues<string> s_obfuscatorMarkerSearch =
        SearchValues.Create(s_obfuscatorMarkers, StringComparison.Ordinal);

    private static readonly Version s_expectedHarmonyVersion = new(2, 2, 2, 0);

    // 官方 Lib.Harmony 2.2.2（NuGet 与 GitHub Release v2.2.2.0 字节级一致）的 4 个 .NET Framework ILRepack 独立构建
    private static readonly HashSet<string> s_officialHarmony222FrameworkHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        "0DE0118C8F1D4408DE389CA33B46D2FF7778F3A8541B430CAE729EC913D899C7", // net48
        "D04EC5B2590DD1BBB57F0F11DC417B1A5BEBBB36B1F97006D35F2D87C3A2A69F", // net472
        "6928F117D52C0683C44683C0656CD5A345D21AA45720B11C64DC72A35771CAC5", // net45
        "9611251F080E4855CD9D5FA54B5E56034DF25B70B374C49BA09550B08A1BF875", // net35
    };

    // 官方 Lib.Harmony 2.2.2 的 4 个 .NET Core / .NET 5+ 薄包构建（未合并 MonoMod.Common，不兼容 CS2 Unity Mono）
    private static readonly Dictionary<string, string> s_officialHarmony222CoreThinHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["76014DA14770AF38AB3D32553A781A9F642F6FE44EB3451AB49389B4F56D3614"] = "net5.0",
        ["7172993F57541FE4A4BFAF5DF5774FB6A42C4100DF1457A33C0BC20A914A8C00"] = "net6.0",
        ["DF478AD53669D5BCA769135E6BE823937F9CBEE2B8A7D34D34D266F7681DC6B0"] = "netcoreapp3.0",
        ["9D7FC1C44BD940727D1E65C58EC01423D90611131807DC90CE42A19C609F60A5"] = "netcoreapp3.1",
    };

    private static readonly string[] s_harmonyAllowedPrefixes =
    [
        "MonoMod.RuntimeDetour.Platforms.",
        "MonoMod.Core.Platforms.",
        "MonoMod.Core.Interop.",
        "MonoMod.Utils.",
        "HarmonyLib.",
    ];

    private static readonly HashSet<string> s_symmetricCryptoTypes = new(StringComparer.Ordinal)
    {
        "System.Security.Cryptography.SymmetricAlgorithm",
        "System.Security.Cryptography.Aes",
        "System.Security.Cryptography.AesManaged",
        "System.Security.Cryptography.AesCryptoServiceProvider",
        "System.Security.Cryptography.Rijndael",
        "System.Security.Cryptography.RijndaelManaged",
        "System.Security.Cryptography.DES",
        "System.Security.Cryptography.DESCryptoServiceProvider",
        "System.Security.Cryptography.TripleDES",
        "System.Security.Cryptography.TripleDESCryptoServiceProvider",
        "System.Security.Cryptography.RC2",
        "System.Security.Cryptography.RC2CryptoServiceProvider",
        "System.Security.Cryptography.AesGcm",
        "System.Security.Cryptography.ChaCha20Poly1305",
    };

    private static readonly HashSet<string> s_networkDownloadTypes = new(StringComparer.Ordinal)
    {
        "System.Net.WebClient",
        "System.Net.Http.HttpClient",
        "System.Net.WebRequest",
        "System.Net.HttpWebRequest",
        "UnityEngine.Networking.UnityWebRequest",
    };

    static AssemblyIntegrityScanner()
    {
        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType != typeof(OpCode))
                continue;

            var op = (OpCode)field.GetValue(null)!;
            if (op.OpCodeType == OpCodeType.Nternal)
                continue;

            ushort val = (ushort)op.Value;
            int operandBytes = GetOperandByteLength(op.OperandType);
            if (val < 0x100)
            {
                if (val != 0xFE)
                    s_oneByteOps[val] = new OpInfo(true, op.OperandType, operandBytes);
            }
            else if ((val & 0xFF00) == 0xFE00)
            {
                s_twoByteOps[val & 0xFF] = new OpInfo(true, op.OperandType, operandBytes);
            }
        }

        // ECMA-335 III.2.2：no. (0xFE 0x19) 带 1 字节校验标志操作数，System.Reflection.Emit.OpCodes 未公开该常量
        if (!s_twoByteOps[0x19].IsValid)
            s_twoByteOps[0x19] = new OpInfo(true, OperandType.ShortInlineI, 1);
    }

    /// <summary>从磁盘只读读取程序集并执行完整静态完整性检查。</summary>
    public static AssemblyIntegrityResult InspectFile(
        string dllPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(dllPath);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] bytes;
        using (Stream fs = PlaysetModScanner.OpenSharedRead(dllPath))
        {
            if (fs.Length > int.MaxValue)
                throw new BadImageFormatException("Assembly file exceeds 2 GiB limit.");
            bytes = new byte[(int)fs.Length];
            fs.ReadExactly(bytes);
        }

        return InspectBytes(bytes, Path.GetFileName(dllPath), cancellationToken);
    }

    /// <summary>从内存 PE 字节流执行完整静态完整性检查（<paramref name="assemblyFileName"/> 为 null 时自动回退，绝不抛空参异常）。</summary>
    public static AssemblyIntegrityResult InspectBytes(
        byte[] bytes,
        string? assemblyFileName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        cancellationToken.ThrowIfCancellationRequested();

        using var ms = new MemoryStream(bytes, writable: false);
        using var peReader = new PEReader(ms, PEStreamOptions.LeaveOpen);

        // 无 CLR 头的原生 PE：仅执行规则 ⑩ 原生加壳节黑名单检查（不对原生 DLL 套用节名白名单）
        if (peReader.PEHeaders.CorHeader is not { } corHeader)
        {
            string nativeFileName = !string.IsNullOrWhiteSpace(assemblyFileName) ? assemblyFileName : "<memory>";
            List<AssemblyIntegritySignal> nativeSignals = InspectNativePeSections(peReader, nativeFileName);
            return new AssemblyIntegrityResult(null, nativeSignals, 0);
        }

        if (!peReader.HasMetadata)
            throw new BadImageFormatException("CLR header is present, but managed metadata is missing.");

        MetadataReader md = peReader.GetMetadataReader();
        if (!md.IsAssembly)
            throw new BadImageFormatException("Managed PE does not contain an Assembly metadata definition.");

        AssemblyDefinition asmDef = md.GetAssemblyDefinition();
        string asmName = md.GetString(asmDef.Name);
        if (string.IsNullOrWhiteSpace(asmName))
            throw new BadImageFormatException("Managed assembly name is empty.");

        string effectiveFileName = !string.IsNullOrWhiteSpace(assemblyFileName)
            ? assemblyFileName
            : asmName + ".dll";

        // === 基础属性与共用谓词计算 ===
        var counters = new MalformedIlCounters();
        var tableCounts = new TableRowCounts(md);
        var voidValidator = new VoidSignatureValidatorProvider(counters, tableCounts);
        var signals = new List<AssemblyIntegritySignal>();

        // 预缓存全部 TypeReference 全名（一次遍历供 IMod 判定、CustomAttribute 与 MemberReference O(1) 复用）
        string?[] typeRefNames = BuildTypeRefNameCache(md, tableCounts, counters, out bool hasIModTypeRef);
        var typeProvider = new IntegrityTypeNameProvider(counters, typeRefNames, tableCounts);

        bool implementsIMod = hasIModTypeRef && CheckImplementsIModSafe(md, typeRefNames, tableCounts, counters);

        // === 规则 ⑥：身份与文件名伪装（始终排在独立 0Harmony 快速路径之前） ===
        CheckIdentityMasquerade(effectiveFileName, assemblyFileName, asmName, implementsIMod, signals);

        // === 独立 0Harmony 快速通道：限定 CS2 通用 2.2.2 + 官方 SHA-256 防伪（免扫内部 6000+ 方法体） ===
        if (!implementsIMod && string.Equals(asmName, "0Harmony", StringComparison.OrdinalIgnoreCase))
        {
            Version normalizedVersion = PlaysetModScanner.NormalizeEcmaVersion(asmDef.Version);
            string? product = TryReadAssemblyProduct(md);
            string sha256Hex = Convert.ToHexString(SHA256.HashData(bytes));
            if (EvaluateStandaloneHarmony(effectiveFileName, normalizedVersion, product, sha256Hex) is { } harmonySignal)
                signals.Add(harmonySignal);
            return new AssemblyIntegrityResult(asmName, signals, 0);
        }

        // === 规则 ⑦：混合模式非 ILOnly ===
        if ((corHeader.Flags & CorFlags.ILOnly) == 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.MixedModeNativeCode,
                IntegritySeverity.Caution,
                SubKind: "MixedMode"));
        }

        // === 规则 ②：托管 PE 节名 / RWX 自修改段 ===
        CheckManagedPeSections(peReader, effectiveFileName, signals);

        // === 规则 ①.7：全量 O(R) ManifestResource 头边界校验（不依赖内存加载签名） ===
        List<ValidEmbeddedResource>? validResources = ValidateManifestResources(peReader, corHeader, md, counters, out bool hasCosturaResource);

        // === 规则 ②（厂商特性）+ 规则 ①.2（自定义特性签名/Blob 校验）+ 规则 ⑪（SuppressIldasm） ===
        bool hasSuppressIldasm = false;
        var obfuscatorAttrHits = new List<string>();
        InspectCustomAttributes(md, typeRefNames, tableCounts, counters, obfuscatorAttrHits, ref hasSuppressIldasm);

        // === 预索引 MemberReferences / TypeReferences（供规则 ①.2、⑨、③ 与单遍 IL 扫描共享） ===
        var memberIndex = BuildMemberRefIndex(md, typeRefNames, tableCounts, voidValidator, typeProvider, counters);

        // === 遍历全部 TypeDefinition：规则 ②(类型名) / ③(<Module>) / ④(重载+同形) / ⑤(隐藏字符) / ⑧(P/Invoke) / ①(递归+单遍 IL) ===
        int scannedMethodCount = 0;
        var obfuscatorTypeHits = new List<string>();
        var moduleGlobalMembers = new List<string>();
        string? moduleCctorTamper = null;
        string? firstOverloadSample = null;
        int overloadGroupCount = 0;
        string? firstHomoglyphSample = null;
        int homoglyphCount = 0;
        string? firstHiddenSample = null;
        int hiddenIdentifierCount = 0;
        var businessPInvokes = new List<string>();
        var mergedHarmonyPInvokes = new List<string>();

        var memoryLoadCallSites = new List<CallSiteRecord>();
        var dynamicEmitCallSites = new List<CallSiteRecord>();
        var processStartCallers = new List<MethodDefinitionHandle>();

        var firstMethodByName = new Dictionary<string, MethodDefinitionHandle>(StringComparer.Ordinal);
        Dictionary<string, List<MethodDefinitionHandle>>? overloadedByName = null;
        Dictionary<MethodOverloadKey, string>? methodOverloadMap = null;
        HashSet<MethodOverloadKey>? methodOverloadTriggered = null;

        foreach (TypeDefinitionHandle th in md.TypeDefinitions)
        {
            cancellationToken.ThrowIfCancellationRequested();

            TypeDefinition td = md.GetTypeDefinition(th);
            string typeName = md.GetString(td.Name);
            string typeNs = md.GetString(td.Namespace);
            bool isModuleType = MetadataTokens.GetRowNumber(th) == 1 && typeName == "<Module>" && string.IsNullOrEmpty(typeNs);

            // 规则 ①.6：外层类嵌套链回溯（结束判 !parentHandle.IsNil，并校验行边界防越界崩溃）
            bool outerCapHit = false;
            bool outerInvalidToken = false;
            TypeDefinitionHandle parentHandle = td.GetDeclaringType();
            int outerDepth = 0;
            while (!parentHandle.IsNil && outerDepth < MaxMetadataRecursionDepth)
            {
                int pRow = MetadataTokens.GetRowNumber(parentHandle);
                if (pRow <= 0 || pRow > tableCounts.TypeDef)
                {
                    counters.InvalidMetadataTokens++;
                    outerInvalidToken = true;
                    break;
                }

                outerDepth++;
                parentHandle = md.GetTypeDefinition(parentHandle).GetDeclaringType();
            }

            if (!outerInvalidToken && !parentHandle.IsNil)
            {
                int pRow = MetadataTokens.GetRowNumber(parentHandle);
                if (pRow <= 0 || pRow > tableCounts.TypeDef)
                {
                    counters.InvalidMetadataTokens++;
                    outerInvalidToken = true;
                }
                else
                {
                    counters.MetadataRecursionCapHits++;
                    outerCapHit = true;
                }
            }

            // 规则 ①.6：基类继承链回溯上限统一 32 且判 !cur.IsNil（同时校验句柄行边界）
            EntityHandle curBase = td.BaseType;
            int baseDepth = 0;
            bool baseInvalidToken = false;
            while (!curBase.IsNil && curBase.Kind == HandleKind.TypeDefinition && baseDepth < MaxMetadataRecursionDepth)
            {
                int bRow = MetadataTokens.GetRowNumber(curBase);
                if (bRow <= 0 || bRow > tableCounts.TypeDef)
                {
                    counters.InvalidMetadataTokens++;
                    baseInvalidToken = true;
                    break;
                }

                baseDepth++;
                curBase = md.GetTypeDefinition((TypeDefinitionHandle)curBase).BaseType;
            }

            if (!baseInvalidToken && !curBase.IsNil)
            {
                if (curBase.Kind == HandleKind.TypeDefinition)
                {
                    int bRow = MetadataTokens.GetRowNumber(curBase);
                    if (bRow <= 0 || bRow > tableCounts.TypeDef)
                        counters.InvalidMetadataTokens++;
                    else
                        counters.MetadataRecursionCapHits++;
                }
                else if (curBase.Kind == HandleKind.TypeReference)
                {
                    int bRow = MetadataTokens.GetRowNumber(curBase);
                    if (bRow <= 0 || bRow > tableCounts.TypeRef)
                        counters.InvalidMetadataTokens++;
                }
                else if (curBase.Kind == HandleKind.TypeSpecification)
                {
                    int bRow = MetadataTokens.GetRowNumber(curBase);
                    if (bRow <= 0 || bRow > tableCounts.TypeSpec)
                        counters.InvalidMetadataTokens++;
                }
            }

            string typeFullName = GetEntityFullTypeName(md, th, tableCounts, (outerCapHit || outerInvalidToken) ? null : counters) ?? (isModuleType ? "<Module>" : typeName);

            // 规则 ②：已知混淆器类型名检查
            if (!isModuleType && TryMatchObfuscatorMarker(typeFullName, typeName, out string? obfTypeHit))
                obfuscatorTypeHits.Add(obfTypeHit!);

            // 规则 ⑤：命名空间独立检查（Roslyn 从不生成含控制/隐藏字符的命名空间）
            if (!string.IsNullOrEmpty(typeNs) && HasHiddenOrInvalidCharacters(typeNs))
            {
                hiddenIdentifierCount++;
                firstHiddenSample ??= typeNs;
            }

            // 规则 ⑤（全量非 <Module> 类型名，不受编译器生成名门控）与规则 ④（仅非生成类型名）
            if (!isModuleType)
            {
                if (HasHiddenOrInvalidCharacters(typeName))
                {
                    hiddenIdentifierCount++;
                    firstHiddenSample ??= typeName;
                }

                if (!IsCompilerGeneratedIdentifier(typeName) && IsHomoglyphIdentifier(typeName))
                {
                    homoglyphCount++;
                    firstHomoglyphSample ??= typeName;
                }
            }

            // 字段检查：规则 ①.2(字段签名)、③(<Module> 全局字段)、④(同形)、⑤(隐藏字符)
            foreach (FieldDefinitionHandle fh in td.GetFields())
            {
                FieldDefinition fd = md.GetFieldDefinition(fh);
                string fieldName = md.GetString(fd.Name);

                try
                {
                    _ = fd.DecodeSignature(voidValidator, GenericContext.Empty);
                }
                catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                {
                    counters.SignatureDecodeErrors++;
                }

                if (isModuleType)
                {
                    if (!(hasCosturaResource && fieldName.StartsWith("Costura", StringComparison.OrdinalIgnoreCase)))
                        moduleGlobalMembers.Add(fieldName);
                }
                else
                {
                    if (HasHiddenOrInvalidCharacters(fieldName))
                    {
                        hiddenIdentifierCount++;
                        firstHiddenSample ??= fieldName;
                    }

                    if (!IsCompilerGeneratedIdentifier(fieldName) && IsHomoglyphIdentifier(fieldName))
                    {
                        homoglyphCount++;
                        firstHomoglyphSample ??= fieldName;
                    }
                }
            }

            // 方法检查
            firstMethodByName.Clear();
            overloadedByName?.Clear();

            foreach (MethodDefinitionHandle mh in td.GetMethods())
            {
                MethodDefinition mdef = md.GetMethodDefinition(mh);
                string methodName = md.GetString(mdef.Name);

                // 规则 ③：<Module> 全局方法（Costura* 仅在存在 costura.* 嵌入资源时放行）
                bool isModuleCctor = isModuleType && methodName == ".cctor";
                if (isModuleType && !isModuleCctor && !(hasCosturaResource && methodName.StartsWith("Costura", StringComparison.OrdinalIgnoreCase)))
                {
                    moduleGlobalMembers.Add(methodName);
                }

                // 规则 ⑤（全量非 <Module> 方法名）与规则 ④（仅非生成方法名）
                if (!isModuleType)
                {
                    if (HasHiddenOrInvalidCharacters(methodName))
                    {
                        hiddenIdentifierCount++;
                        firstHiddenSample ??= methodName;
                    }

                    if (!IsCompilerGeneratedIdentifier(methodName) && IsHomoglyphIdentifier(methodName))
                    {
                        homoglyphCount++;
                        firstHomoglyphSample ??= methodName;
                    }
                }

                // 规则 ⑧：高危原生内存 / 反调试 P/Invoke
                if ((mdef.Attributes & MethodAttributes.PinvokeImpl) != 0)
                {
                    InspectPInvokeMethod(md, mdef, methodName, typeFullName, counters, businessPInvokes, mergedHarmonyPInvokes);
                }

                // 规则 ①.2：零分配全量方法签名完整性校验
                try
                {
                    _ = mdef.DecodeSignature(voidValidator, GenericContext.Empty);
                }
                catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                {
                    counters.SignatureDecodeErrors++;
                }

                // 规则 ④：仅在同类型内出现重名方法时才按需执行保真签名字符串解码，消除 95%+ 无重载方法的字符串分配
                bool checkOverload = !isModuleType &&
                                     (mdef.Attributes & (MethodAttributes.SpecialName | MethodAttributes.RTSpecialName)) == 0 &&
                                     methodName.IndexOf('<') < 0 &&
                                     methodName.IndexOf('$') < 0;

                if (checkOverload)
                {
                    if (!firstMethodByName.TryGetValue(methodName, out MethodDefinitionHandle firstMh))
                    {
                        firstMethodByName[methodName] = mh;
                    }
                    else
                    {
                        overloadedByName ??= new Dictionary<string, List<MethodDefinitionHandle>>(StringComparer.Ordinal);
                        if (!overloadedByName.TryGetValue(methodName, out List<MethodDefinitionHandle>? group))
                        {
                            group = [firstMh];
                            overloadedByName[methodName] = group;
                        }

                        group.Add(mh);
                    }
                }

                // 规则 ①（单遍全量 IL 遍历）+ ③(<Module>::.cctor) + ⑨(调用点归因)
                int rva = mdef.RelativeVirtualAddress;
                if (rva == 0)
                    continue;

                if (rva < 0)
                {
                    counters.UnreadableMethodBodies++;
                    continue;
                }

                MethodBodyBlock body;
                try
                {
                    body = peReader.GetMethodBody(rva);
                }
                catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or ArgumentException or OverflowException or IndexOutOfRangeException)
                {
                    counters.UnreadableMethodBodies++;
                    continue;
                }

                scannedMethodCount++;

                // 局部变量签名零分配解码检查
                if (!body.LocalSignature.IsNil)
                {
                    int localRow = MetadataTokens.GetRowNumber(body.LocalSignature);
                    if (localRow <= 0 || localRow > tableCounts.StandAloneSig)
                    {
                        counters.SignatureDecodeErrors++;
                    }
                    else
                    {
                        try
                        {
                            _ = md.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(voidValidator, GenericContext.Empty);
                        }
                        catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                        {
                            counters.SignatureDecodeErrors++;
                        }
                    }
                }

                // 异常处理子句 CatchType 句柄行边界检查
                if (!body.ExceptionRegions.IsEmpty)
                {
                    foreach (ExceptionRegion region in body.ExceptionRegions)
                    {
                        if (region.Kind == ExceptionRegionKind.Catch &&
                            !IsValidTypeHandle(region.CatchType, tableCounts))
                        {
                            counters.InvalidMetadataTokens++;
                        }
                    }
                }

                // 单遍 IL 扫描
                ScanMethodIlSinglePass(
                    md,
                    body,
                    mh,
                    typeFullName,
                    isModuleCctor,
                    tableCounts,
                    voidValidator,
                    memberIndex,
                    counters,
                    ref moduleCctorTamper,
                    memoryLoadCallSites,
                    dynamicEmitCallSites,
                    processStartCallers);
            }

            // 规则 ④：对当前类型中实际重名的方法组执行独立保真签名编码与同参异返碰撞检测
            if (overloadedByName is { Count: > 0 })
            {
                methodOverloadMap ??= [];
                methodOverloadTriggered ??= [];
                methodOverloadMap.Clear();
                methodOverloadTriggered.Clear();

                foreach ((string ovName, List<MethodDefinitionHandle> group) in overloadedByName)
                {
                    foreach (MethodDefinitionHandle ovMh in group)
                    {
                        MethodDefinition ovDef = md.GetMethodDefinition(ovMh);
                        try
                        {
                            MethodSignature<string?> sig = ovDef.DecodeSignature(typeProvider, GenericContext.Empty);
                            if (sig.ReturnType == null || ContainsNull(sig.ParameterTypes))
                                continue;

                            var key = new MethodOverloadKey(
                                ovName,
                                sig.Header.CallingConvention,
                                sig.Header.IsInstance,
                                sig.GenericParameterCount,
                                sig.RequiredParameterCount,
                                string.Join('|', sig.ParameterTypes));

                            if (!methodOverloadMap.TryGetValue(key, out string? existingRet))
                            {
                                methodOverloadMap[key] = sig.ReturnType;
                            }
                            else if (!string.Equals(existingRet, sig.ReturnType, StringComparison.Ordinal) &&
                                     methodOverloadTriggered.Add(key))
                            {
                                overloadGroupCount++;
                                firstOverloadSample ??= $"{typeFullName}.{ovName}";
                            }
                        }
                        catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                        {
                            // 签名错误已在上方零分配遍历中计入 counters，避免重复计数
                        }
                    }
                }
            }
        }

        // 规则 ①.6 / ①.2：全量 TypeSpecification 与 MethodSpecification 递归及签名健康零分配兜底
        if (tableCounts.TypeSpec > 0)
        {
            for (int row = 1; row <= tableCounts.TypeSpec; row++)
            {
                try
                {
                    _ = md.GetTypeSpecification(MetadataTokens.TypeSpecificationHandle(row))
                          .DecodeSignature(voidValidator, GenericContext.Empty);
                }
                catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                {
                    counters.SignatureDecodeErrors++;
                }
            }
        }

        if (tableCounts.MethodSpec > 0)
        {
            for (int row = 1; row <= tableCounts.MethodSpec; row++)
            {
                try
                {
                    MethodSpecification mspec = md.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(row));
                    EntityHandle mHandle = mspec.Method;
                    if (mHandle.IsNil ||
                        (mHandle.Kind == HandleKind.MethodDefinition && (MetadataTokens.GetRowNumber(mHandle) <= 0 || MetadataTokens.GetRowNumber(mHandle) > tableCounts.MethodDef)) ||
                        (mHandle.Kind == HandleKind.MemberReference && (MetadataTokens.GetRowNumber(mHandle) <= 0 || MetadataTokens.GetRowNumber(mHandle) > tableCounts.MemberRef)) ||
                        (mHandle.Kind != HandleKind.MethodDefinition && mHandle.Kind != HandleKind.MemberReference))
                    {
                        counters.InvalidMetadataTokens++;
                    }

                    _ = mspec.DecodeSignature(voidValidator, GenericContext.Empty);
                }
                catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                {
                    counters.SignatureDecodeErrors++;
                }
            }
        }

        // === 汇总规则 ①、②、③、④、⑤、⑧、⑨.1、⑨.2 信号 ===
        if (counters.HasAny)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.MalformedIlOrMetadata,
                IntegritySeverity.Caution,
                SubKind: counters.BuildSubKindCode(),
                DetailToken: counters.Total.ToString(CultureInfo.InvariantCulture),
                SecondaryToken: counters.BuildBreakdownCode(),
                Count: counters.Total));
        }

        if (obfuscatorAttrHits.Count > 0 || obfuscatorTypeHits.Count > 0)
        {
            string joined = string.Join(", ", obfuscatorAttrHits.Concat(obfuscatorTypeHits).Distinct(StringComparer.Ordinal).Take(4));
            AddIfNotDuplicateSignature(signals, effectiveFileName, "Signature", joined);
        }

        if (moduleGlobalMembers.Count > 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.ModuleGlobalTamper,
                IntegritySeverity.Caution,
                SubKind: "ModuleGlobal",
                DetailToken: string.Join(", ", moduleGlobalMembers.Distinct(StringComparer.Ordinal).Take(4)),
                Count: moduleGlobalMembers.Count));
        }

        if (moduleCctorTamper != null)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.ModuleGlobalTamper,
                IntegritySeverity.Caution,
                SubKind: "ModuleCctor",
                DetailToken: moduleCctorTamper));
        }

        if (overloadGroupCount > 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.OverloadOrHomoglyphRenaming,
                IntegritySeverity.Caution,
                SubKind: "OverloadInduction",
                DetailToken: firstOverloadSample,
                SecondaryToken: overloadGroupCount.ToString(CultureInfo.InvariantCulture),
                Count: overloadGroupCount));
        }

        if (homoglyphCount > 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.OverloadOrHomoglyphRenaming,
                IntegritySeverity.Caution,
                SubKind: "Homoglyph",
                DetailToken: firstHomoglyphSample,
                SecondaryToken: homoglyphCount.ToString(CultureInfo.InvariantCulture),
                Count: homoglyphCount));
        }

        if (hiddenIdentifierCount > 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.HiddenOrControlIdentifiers,
                IntegritySeverity.Caution,
                SubKind: "HiddenChars",
                DetailToken: hiddenIdentifierCount.ToString(CultureInfo.InvariantCulture),
                SecondaryToken: firstHiddenSample,
                Count: hiddenIdentifierCount));
        }

        if (businessPInvokes.Count > 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.SuspiciousNativePInvoke,
                IntegritySeverity.Caution,
                SubKind: "Business",
                DetailToken: string.Join(", ", businessPInvokes.Distinct(StringComparer.OrdinalIgnoreCase).Take(6))));
        }

        if (mergedHarmonyPInvokes.Count > 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.SuspiciousNativePInvoke,
                IntegritySeverity.Info,
                SubKind: "MergedHarmony",
                DetailToken: string.Join(", ", mergedHarmonyPInvokes.Distinct(StringComparer.OrdinalIgnoreCase).Take(6))));
        }

        // === 规则 ⑨.1 与 ⑨.2 ===
        EvaluateDynamicPayloadRules(
            peReader,
            corHeader,
            effectiveFileName,
            hasCosturaResource,
            validResources,
            memberIndex,
            memoryLoadCallSites,
            dynamicEmitCallSites,
            signals);

        // === 规则 ⑨.3（必须在规则 ① 与 ②–⑨.2 全部汇总之后于最末尾执行） ===
        EvaluateShellExecAddendum(peReader, md, effectiveFileName, processStartCallers, signals);

        // === 规则 ⑪：仅含 SuppressIldasmAttribute 且无其他任何异常/信号 ===
        if (hasSuppressIldasm && signals.Count == 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.SuppressIldasmOnly,
                IntegritySeverity.Info));
        }

        return new AssemblyIntegrityResult(asmName, signals, scannedMethodCount);
    }

    /// <summary>规则 ⑩：对无 CLR 头的原生 DLL 仅按明确加壳节前缀黑名单检测（严禁套用节名白名单）。</summary>
    internal static List<AssemblyIntegritySignal> InspectNativePeSections(PEReader peReader, string fileName)
    {
        List<string>? matched = null;
        foreach (SectionHeader section in peReader.PEHeaders.SectionHeaders)
        {
            string name = section.Name;
            if (string.IsNullOrEmpty(name))
                continue;

            foreach (string prefix in s_nativePackerSectionPrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    matched ??= [];
                    matched.Add(name);
                    break;
                }
            }
        }

        if (matched == null || matched.Count == 0)
            return [];

        return
        [
            new AssemblyIntegritySignal(
                fileName,
                AssemblyIntegritySignalKind.PackedNativeLibrary,
                IntegritySeverity.Caution,
                SubKind: "Section",
                DetailToken: string.Join(", ", matched.Distinct(StringComparer.OrdinalIgnoreCase))),
        ];
    }

    // === 共用谓词与独立 0Harmony 2.2.2 防伪校验 ===

    internal static bool IsOfficialHarmony222FrameworkHash(string sha256Hex) =>
        !string.IsNullOrEmpty(sha256Hex) && s_officialHarmony222FrameworkHashes.Contains(sha256Hex);

    /// <summary>
    /// 独立 <c>0Harmony</c>（非 <c>IMod</c>）校验：仅允许官方 <c>Lib.Harmony 2.2.2</c> 的 4 个 .NET Framework 构建；
    /// 其余版本、误用 .NET Core 薄包、随包 HarmonyX 或 SHA-256 不符的副本均返回 <see cref="IntegritySeverity.Caution"/> 信号。
    /// </summary>
    internal static AssemblyIntegritySignal? EvaluateStandaloneHarmony(
        string effectiveFileName,
        Version normalizedVersion,
        string? assemblyProduct,
        string sha256Hex)
    {
        if (normalizedVersion == s_expectedHarmonyVersion)
        {
            if (s_officialHarmony222FrameworkHashes.Contains(sha256Hex))
                return null;

            if (s_officialHarmony222CoreThinHashes.TryGetValue(sha256Hex, out string? thinTfm))
            {
                return new AssemblyIntegritySignal(
                    effectiveFileName,
                    AssemblyIntegritySignalKind.HarmonyAssemblyIssue,
                    IntegritySeverity.Caution,
                    SubKind: "WrongTargetFramework",
                    DetailToken: thinTfm);
            }

            string shortHash = sha256Hex.Length > 12 ? sha256Hex[..12] : sha256Hex;
            return new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.HarmonyAssemblyIssue,
                IntegritySeverity.Caution,
                SubKind: "UnofficialOrModified",
                DetailToken: shortHash);
        }

        bool isHarmonyX = !string.IsNullOrEmpty(assemblyProduct) &&
                          assemblyProduct.Contains("HarmonyX", StringComparison.OrdinalIgnoreCase);
        string versionText = PlaysetModScanner.FormatAssemblyVersion(normalizedVersion);
        return new AssemblyIntegritySignal(
            effectiveFileName,
            AssemblyIntegritySignalKind.HarmonyAssemblyIssue,
            IntegritySeverity.Caution,
            SubKind: isHarmonyX ? "BundledHarmonyX" : "WrongVersion",
            DetailToken: versionText,
            SecondaryToken: assemblyProduct);
    }

    /// <summary>只读提取程序集上的 <c>AssemblyProductAttribute</c> 文本（异常元数据安全回退 null）。</summary>
    internal static string? TryReadAssemblyProduct(MetadataReader md)
    {
        try
        {
            AssemblyDefinition asmDef = md.GetAssemblyDefinition();
            foreach (CustomAttributeHandle cah in asmDef.GetCustomAttributes())
            {
                CustomAttribute ca = md.GetCustomAttribute(cah);
                string? attrTypeName = TryGetCustomAttributeTypeName(md, ca.Constructor);
                if (!string.Equals(attrTypeName, "System.Reflection.AssemblyProductAttribute", StringComparison.Ordinal))
                    continue;

                BlobReader br = md.GetBlobReader(ca.Value);
                if (br.RemainingBytes < 3 || br.ReadUInt16() != 0x0001)
                    continue;

                string? product = br.ReadSerializedString();
                if (!string.IsNullOrWhiteSpace(product))
                    return product.Trim();
            }
        }
        catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
        {
            // 损坏的自定义特性安全回退 null
        }

        return null;
    }

    private static string? TryGetCustomAttributeTypeName(MetadataReader md, EntityHandle ctorHandle)
    {
        switch (ctorHandle.Kind)
        {
            case HandleKind.MemberReference:
            {
                MemberReference mr = md.GetMemberReference((MemberReferenceHandle)ctorHandle);
                return mr.Parent.Kind switch
                {
                    HandleKind.TypeReference => FormatTypeRefName(md, (TypeReferenceHandle)mr.Parent),
                    HandleKind.TypeDefinition => FormatTypeDefName(md, (TypeDefinitionHandle)mr.Parent),
                    _ => null,
                };
            }
            case HandleKind.MethodDefinition:
            {
                MethodDefinition mdef = md.GetMethodDefinition((MethodDefinitionHandle)ctorHandle);
                TypeDefinitionHandle declaring = mdef.GetDeclaringType();
                return declaring.IsNil ? null : FormatTypeDefName(md, declaring);
            }
            default:
                return null;
        }
    }

    private static string FormatTypeRefName(MetadataReader md, TypeReferenceHandle handle)
    {
        TypeReference tr = md.GetTypeReference(handle);
        string ns = md.GetString(tr.Namespace);
        string name = md.GetString(tr.Name);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }

    private static string FormatTypeDefName(MetadataReader md, TypeDefinitionHandle handle)
    {
        TypeDefinition td = md.GetTypeDefinition(handle);
        string ns = md.GetString(td.Namespace);
        string name = md.GetString(td.Name);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }

    internal static bool IsHarmonyAllowedDeclaringType(string? fullTypeName)
    {
        if (string.IsNullOrEmpty(fullTypeName))
            return false;

        foreach (string prefix in s_harmonyAllowedPrefixes)
        {
            if (fullTypeName.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>规则 ⑤ 核心校验：使用 <see cref="Rune.DecodeFromUtf16"/> 精确捕获孤立 UTF-16 代理项及控制/格式/私用/未分配码位。</summary>
    internal static bool HasHiddenOrInvalidCharacters(string value)
    {
        // ASCII 可打印区间 [0x20..0x7E] 恒为合法单码元字符，零解码快速跳过
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < 0x20 || c > 0x7E)
                return HasHiddenOrInvalidCharactersFrom(value.AsSpan(i));
        }

        return false;
    }

    private static bool HasHiddenOrInvalidCharactersFrom(ReadOnlySpan<char> span)
    {
        while (!span.IsEmpty)
        {
            OperationStatus status = Rune.DecodeFromUtf16(span, out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
                return true;

            UnicodeCategory cat = Rune.GetUnicodeCategory(rune);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
                return true;

            // #Strings 堆中非法 UTF-8 字节（如孤立代理项的 CESU-8 编码）经 MetadataReader 解码会产出 U+FFFD 替换符
            if (rune.Value == 0xFFFD)
                return true;

            span = span[consumed..];
        }

        return false;
    }

    internal static bool IsHomoglyphIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;

        int tickIdx = name.IndexOf('`');
        ReadOnlySpan<char> span = tickIdx >= 0 ? name.AsSpan(0, tickIdx) : name.AsSpan();
        if (span.Length < 8)
            return false;

        // 检测 {I, l, 1}（至少含 2 种字符）
        bool allIl1 = true;
        bool hasI = false;
        bool hasL = false;
        bool has1 = false;
        for (int i = 0; i < span.Length; i++)
        {
            switch (span[i])
            {
                case 'I': hasI = true; break;
                case 'l': hasL = true; break;
                case '1': has1 = true; break;
                default:
                    allIl1 = false;
                    break;
            }

            if (!allIl1)
                break;
        }

        if (allIl1 && ((hasI ? 1 : 0) + (hasL ? 1 : 0) + (has1 ? 1 : 0) >= 2))
            return true;

        // 检测 {O, 0}（同时含 O 与 0）
        bool hasO = false;
        bool has0 = false;
        for (int i = 0; i < span.Length; i++)
        {
            switch (span[i])
            {
                case 'O': hasO = true; break;
                case '0': has0 = true; break;
                default:
                    return false;
            }
        }

        return hasO && has0;
    }

    internal static bool IsCompilerGeneratedIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;

        if (name == "<Module>" ||
            name == "<PrivateImplementationDetails>" ||
            name.StartsWith("<PrivateImplementationDetails>", StringComparison.Ordinal) ||
            name.StartsWith("<>c", StringComparison.Ordinal) ||
            name.StartsWith("<>f__", StringComparison.Ordinal) ||
            name.StartsWith("<>z__", StringComparison.Ordinal) ||
            name.StartsWith("$Burst", StringComparison.Ordinal) ||
            name.StartsWith("__codegen_", StringComparison.Ordinal))
        {
            return true;
        }

        int lt = name.IndexOf('<');
        if (lt >= 0 && name.IndexOf('>', lt + 1) > lt)
            return true;

        return false;
    }

    internal static bool IsReservedMasqueradeAssemblyName(string asmName) =>
        string.Equals(asmName, "0Harmony", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(asmName, "Game", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(asmName, "mscorlib", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(asmName, "netstandard", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(asmName, "System", StringComparison.OrdinalIgnoreCase) ||
        asmName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(asmName, "Microsoft", StringComparison.OrdinalIgnoreCase) ||
        asmName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(asmName, "UnityEngine", StringComparison.OrdinalIgnoreCase) ||
        asmName.StartsWith("UnityEngine.", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(asmName, "Unity", StringComparison.OrdinalIgnoreCase) ||
        asmName.StartsWith("Unity.", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(asmName, "Colossal", StringComparison.OrdinalIgnoreCase) ||
        asmName.StartsWith("Colossal.", StringComparison.OrdinalIgnoreCase);

    internal static string? GetEntityFullTypeName(
        MetadataReader md,
        EntityHandle handle,
        MalformedIlCounters? counters,
        int depth = 0) =>
        GetEntityFullTypeName(md, handle, new TableRowCounts(md), counters, depth);

    private static string? GetEntityFullTypeName(
        MetadataReader md,
        EntityHandle handle,
        in TableRowCounts tables,
        MalformedIlCounters? counters,
        int depth = 0)
    {
        // 拆分 handle.IsNil 与 depth > MaxMetadataRecursionDepth（32 跳合法，第 33 跳触发上限，与 outerDepth/baseDepth 严格一致）
        if (handle.IsNil)
            return null;

        if (depth > MaxMetadataRecursionDepth)
        {
            if (counters != null)
                counters.MetadataRecursionCapHits++;
            return null;
        }

        switch (handle.Kind)
        {
            case HandleKind.TypeReference:
            {
                int row = MetadataTokens.GetRowNumber(handle);
                if (row <= 0 || row > tables.TypeRef)
                {
                    if (counters != null)
                        counters.InvalidMetadataTokens++;
                    return null;
                }

                TypeReference tr = md.GetTypeReference((TypeReferenceHandle)handle);
                string name = md.GetString(tr.Name);
                if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
                {
                    string? parent = GetEntityFullTypeName(md, tr.ResolutionScope, tables, counters, depth + 1);
                    return parent != null ? $"{parent}+{name}" : name;
                }

                string ns = md.GetString(tr.Namespace);
                return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
            }
            case HandleKind.TypeDefinition:
            {
                int row = MetadataTokens.GetRowNumber(handle);
                if (row <= 0 || row > tables.TypeDef)
                {
                    if (counters != null)
                        counters.InvalidMetadataTokens++;
                    return null;
                }

                TypeDefinition td = md.GetTypeDefinition((TypeDefinitionHandle)handle);
                string name = md.GetString(td.Name);
                TypeDefinitionHandle declaring = td.GetDeclaringType();
                if (!declaring.IsNil)
                {
                    string? parent = GetEntityFullTypeName(md, declaring, tables, counters, depth + 1);
                    return parent != null ? $"{parent}+{name}" : name;
                }

                string ns = md.GetString(td.Namespace);
                return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
            }
            default:
                return null;
        }
    }

    // === 内部规则实现 ===

    private static bool IsValidTypeHandle(EntityHandle handle, in TableRowCounts tables)
    {
        if (handle.IsNil)
            return false;

        int row = MetadataTokens.GetRowNumber(handle);
        if (row <= 0)
            return false;

        return handle.Kind switch
        {
            HandleKind.TypeDefinition => row <= tables.TypeDef,
            HandleKind.TypeReference => row <= tables.TypeRef,
            HandleKind.TypeSpecification => row <= tables.TypeSpec,
            _ => false,
        };
    }

    private static string?[] BuildTypeRefNameCache(
        MetadataReader md,
        in TableRowCounts tables,
        MalformedIlCounters counters,
        out bool hasIModTypeRef)
    {
        hasIModTypeRef = false;
        if (tables.TypeRef <= 0)
            return [];

        var cache = new string?[tables.TypeRef];
        foreach (TypeReferenceHandle trh in md.TypeReferences)
        {
            int row = MetadataTokens.GetRowNumber(trh);
            string? fullName = GetEntityFullTypeName(md, trh, tables, counters);
            if (row >= 1 && row <= tables.TypeRef)
                cache[row - 1] = fullName;

            if (fullName == "Game.Modding.IMod")
                hasIModTypeRef = true;
        }

        return cache;
    }

    private static string? GetCachedEntityFullTypeName(
        MetadataReader md,
        EntityHandle handle,
        string?[] typeRefNames,
        in TableRowCounts tables,
        MalformedIlCounters? counters)
    {
        if (handle.IsNil)
            return null;

        if (handle.Kind == HandleKind.TypeReference)
        {
            int row = MetadataTokens.GetRowNumber(handle);
            if (row >= 1 && row <= typeRefNames.Length)
                return typeRefNames[row - 1];

            if (counters != null)
                counters.InvalidMetadataTokens++;
            return null;
        }

        return GetEntityFullTypeName(md, handle, tables, counters);
    }

    private static bool CheckImplementsIModSafe(
        MetadataReader md,
        string?[] typeRefNames,
        in TableRowCounts tables,
        MalformedIlCounters counters)
    {
        foreach (TypeDefinitionHandle th in md.TypeDefinitions)
        {
            TypeDefinition td = md.GetTypeDefinition(th);
            foreach (InterfaceImplementationHandle ih in td.GetInterfaceImplementations())
            {
                InterfaceImplementation iface = md.GetInterfaceImplementation(ih);
                if (GetCachedEntityFullTypeName(md, iface.Interface, typeRefNames, tables, counters) == "Game.Modding.IMod")
                    return true;
            }
        }

        return false;
    }

    private static void CheckIdentityMasquerade(
        string effectiveFileName,
        string? explicitFileName,
        string asmName,
        bool implementsIMod,
        List<AssemblyIntegritySignal> signals)
    {
        if (!string.IsNullOrWhiteSpace(explicitFileName))
        {
            if (PlaysetModScanner.IsBurstNativeLibrary(explicitFileName))
            {
                signals.Add(new AssemblyIntegritySignal(
                    effectiveFileName,
                    AssemblyIntegritySignalKind.IdentityMasquerade,
                    IntegritySeverity.Caution,
                    SubKind: "BurstSuffix",
                    DetailToken: asmName));
            }
            else
            {
                string bareFileName = Path.GetFileNameWithoutExtension(explicitFileName);
                if (string.Equals(bareFileName, "0Harmony", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(asmName, "0Harmony", StringComparison.OrdinalIgnoreCase))
                {
                    signals.Add(new AssemblyIntegritySignal(
                        effectiveFileName,
                        AssemblyIntegritySignalKind.IdentityMasquerade,
                        IntegritySeverity.Caution,
                        SubKind: "HarmonyFileName",
                        DetailToken: asmName));
                }
                else if (IsReservedMasqueradeAssemblyName(bareFileName) &&
                         !string.Equals(bareFileName, asmName, StringComparison.OrdinalIgnoreCase))
                {
                    signals.Add(new AssemblyIntegritySignal(
                        effectiveFileName,
                        AssemblyIntegritySignalKind.IdentityMasquerade,
                        IntegritySeverity.Caution,
                        SubKind: "BuiltInFileName",
                        DetailToken: asmName));
                }
            }
        }

        if (implementsIMod && IsReservedMasqueradeAssemblyName(asmName))
        {
            signals.Add(new AssemblyIntegritySignal(
                effectiveFileName,
                AssemblyIntegritySignalKind.IdentityMasquerade,
                IntegritySeverity.Caution,
                SubKind: "AssemblyName",
                DetailToken: asmName));
        }
    }

    private static void CheckManagedPeSections(
        PEReader peReader,
        string fileName,
        List<AssemblyIntegritySignal> signals)
    {
        List<string>? rwxSections = null;
        List<string>? suspectSections = null;

        foreach (SectionHeader section in peReader.PEHeaders.SectionHeaders)
        {
            string name = section.Name;
            const SectionCharacteristics rwxMask = SectionCharacteristics.MemExecute | SectionCharacteristics.MemWrite;
            if ((section.SectionCharacteristics & rwxMask) == rwxMask)
            {
                rwxSections ??= [];
                rwxSections.Add(string.IsNullOrEmpty(name) ? "<empty>" : name);
            }

            if (string.IsNullOrWhiteSpace(name) || HasNonPrintableAscii(name))
            {
                suspectSections ??= [];
                suspectSections.Add(string.IsNullOrWhiteSpace(name) ? "<empty>" : "<non-printable>");
                continue;
            }

            foreach (string prefix in s_managedPackerSectionPrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    suspectSections ??= [];
                    suspectSections.Add(name);
                    break;
                }
            }
        }

        if (rwxSections != null)
        {
            signals.Add(new AssemblyIntegritySignal(
                fileName,
                AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature,
                IntegritySeverity.Caution,
                SubKind: "RwxSection",
                DetailToken: string.Join(", ", rwxSections.Distinct(StringComparer.Ordinal))));
        }

        if (suspectSections != null)
        {
            signals.Add(new AssemblyIntegritySignal(
                fileName,
                AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature,
                IntegritySeverity.Caution,
                SubKind: "Signature",
                DetailToken: string.Join(", ", suspectSections.Distinct(StringComparer.Ordinal))));
        }
    }

    private static bool HasNonPrintableAscii(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < 0x20 || c > 0x7E)
                return true;
        }

        return false;
    }

    private readonly record struct ValidEmbeddedResource(string Name, int DataOffset, int DataLength);

    /// <summary>规则 ①.7：全量 O(R) 校验所有嵌入资源的资源目录、负偏移、4 字节长度头与载荷越界，并记录 costura.* 存在性。</summary>
    private static List<ValidEmbeddedResource>? ValidateManifestResources(
        PEReader peReader,
        CorHeader corHeader,
        MetadataReader md,
        MalformedIlCounters counters,
        out bool hasCosturaResource)
    {
        hasCosturaResource = false;
        if (md.ManifestResources.Count == 0)
            return null;

        DirectoryEntry resDir = corHeader.ResourcesDirectory;
        bool hasResSection = false;
        PEMemoryBlock resSection = default;
        long maxLen = 0;

        if (resDir.RelativeVirtualAddress > 0 && resDir.Size > 0)
        {
            try
            {
                resSection = peReader.GetSectionData(resDir.RelativeVirtualAddress);
                if (resSection.Length > 0)
                {
                    hasResSection = true;
                    maxLen = Math.Min((long)resDir.Size, (long)resSection.Length);
                }
            }
            catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or ArgumentException)
            {
                hasResSection = false;
            }
        }

        List<ValidEmbeddedResource>? validList = null;

        foreach (ManifestResourceHandle rHandle in md.ManifestResources)
        {
            ManifestResource res = md.GetManifestResource(rHandle);
            if (!res.Implementation.IsNil)
                continue;

            if (!hasResSection || resDir.RelativeVirtualAddress <= 0 || resDir.Size <= 0)
            {
                counters.InvalidResourceOffsets++;
                continue;
            }

            long offset = res.Offset;
            if (offset < 0 || offset + 4L > maxLen)
            {
                counters.InvalidResourceOffsets++;
                continue;
            }

            uint payloadLen;
            try
            {
                BlobReader lenReader = resSection.GetReader((int)offset, 4);
                payloadLen = lenReader.ReadUInt32();
            }
            catch (Exception ex) when (ex is BadImageFormatException or ArgumentOutOfRangeException or OverflowException)
            {
                counters.InvalidResourceOffsets++;
                continue;
            }

            if (offset + 4L + (long)payloadLen > maxLen)
            {
                counters.InvalidResourceOffsets++;
                continue;
            }

            string resName = md.GetString(res.Name);
            if (resName.StartsWith("costura.", StringComparison.OrdinalIgnoreCase))
                hasCosturaResource = true;

            if (payloadLen >= MinHighEntropyResourceBytes && payloadLen <= int.MaxValue && offset + 4L <= int.MaxValue)
            {
                validList ??= [];
                validList.Add(new ValidEmbeddedResource(resName, (int)(offset + 4L), (int)payloadLen));
            }
        }

        return validList;
    }

    private static void InspectCustomAttributes(
        MetadataReader md,
        string?[] typeRefNames,
        in TableRowCounts tables,
        MalformedIlCounters counters,
        List<string> obfuscatorAttrHits,
        ref bool hasSuppressIldasm)
    {
        foreach (CustomAttributeHandle cah in md.CustomAttributes)
        {
            CustomAttribute ca = md.GetCustomAttribute(cah);

            // 校验特性值 Blob 头（非空时 ECMA-335 II.23.3 要求 2 字节序言 0x0001）
            if (!ca.Value.IsNil)
            {
                try
                {
                    BlobReader br = md.GetBlobReader(ca.Value);
                    if (br.Length > 0 && (br.Length < 2 || br.ReadUInt16() != 0x0001))
                        counters.SignatureDecodeErrors++;
                }
                catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or OverflowException)
                {
                    counters.SignatureDecodeErrors++;
                }
            }

            string? attrTypeName = null;
            try
            {
                if (ca.Constructor.Kind == HandleKind.MemberReference)
                {
                    int row = MetadataTokens.GetRowNumber(ca.Constructor);
                    if (row <= 0 || row > tables.MemberRef)
                    {
                        counters.SignatureDecodeErrors++;
                        continue;
                    }

                    MemberReference mr = md.GetMemberReference((MemberReferenceHandle)ca.Constructor);
                    try
                    {
                        // 特性构造器指向 MemberReference 时必须为方法签名（损坏签名由 BuildMemberRefIndex 全量校验统一计入，避免重复计数）
                        if (mr.GetKind() != MemberReferenceKind.Method)
                        {
                            counters.SignatureDecodeErrors++;
                            continue;
                        }
                    }
                    catch (Exception ex) when (ex is BadImageFormatException or ArgumentException)
                    {
                        continue;
                    }

                    attrTypeName = GetCachedEntityFullTypeName(md, mr.Parent, typeRefNames, tables, counters);
                }
                else if (ca.Constructor.Kind == HandleKind.MethodDefinition)
                {
                    int row = MetadataTokens.GetRowNumber(ca.Constructor);
                    if (row <= 0 || row > tables.MethodDef)
                    {
                        counters.SignatureDecodeErrors++;
                        continue;
                    }

                    MethodDefinition mdef = md.GetMethodDefinition((MethodDefinitionHandle)ca.Constructor);
                    attrTypeName = GetEntityFullTypeName(md, mdef.GetDeclaringType(), tables, counters);
                }
                else
                {
                    counters.SignatureDecodeErrors++;
                    continue;
                }
            }
            catch (Exception ex) when (ex is BadImageFormatException or ArgumentException)
            {
                counters.SignatureDecodeErrors++;
                continue;
            }

            if (string.IsNullOrEmpty(attrTypeName))
                continue;

            // 明确排除 BCL 标准特性
            if (attrTypeName is "System.Reflection.ObfuscationAttribute" or "System.Reflection.ObfuscateAssemblyAttribute")
                continue;

            if (attrTypeName == "System.Runtime.CompilerServices.SuppressIldasmAttribute")
            {
                hasSuppressIldasm = true;
                continue;
            }

            int lastDot = attrTypeName.LastIndexOf('.');
            string shortName = lastDot >= 0 ? attrTypeName[(lastDot + 1)..] : attrTypeName;
            if (TryMatchObfuscatorMarker(attrTypeName, shortName, out string? hit))
                obfuscatorAttrHits.Add(hit!);
        }
    }

    private static bool TryMatchObfuscatorMarker(string fullName, string shortName, out string? matched)
    {
        if (!fullName.AsSpan().ContainsAny(s_obfuscatorMarkerSearch) ||
            fullName is "System.Reflection.ObfuscationAttribute" or "System.Reflection.ObfuscateAssemblyAttribute")
        {
            matched = null;
            return false;
        }

        foreach (string marker in s_obfuscatorMarkers)
        {
            if (marker.Contains('.'))
            {
                if (fullName.Equals(marker, StringComparison.Ordinal) ||
                    fullName.StartsWith(marker + ".", StringComparison.Ordinal))
                {
                    matched = marker;
                    return true;
                }
            }
            else if (shortName.Equals(marker, StringComparison.Ordinal) ||
                     fullName.Contains(marker, StringComparison.Ordinal))
            {
                matched = marker;
                return true;
            }
        }

        matched = null;
        return false;
    }

    private sealed class MemberRefIndex
    {
        public Dictionary<EntityHandle, string>? MemoryLoadTargets;
        public Dictionary<EntityHandle, string>? DynamicEmitTargets;
        public HashSet<EntityHandle>? SymCryptoHandles;
        public Dictionary<EntityHandle, string>? NetworkHandles;
        public HashSet<EntityHandle>? ProcessStartHandles;
        public HashSet<EntityHandle>? ModuleCctorDangerousHandles;
        public Dictionary<EntityHandle, string>? ModuleCctorHandleNames;
        public List<string>? RuntimeCompileApis;
        public string? SymCryptoApiSample;
        public string? NetworkApiSample;

        public bool HasAnyTrackedTargets =>
            MemoryLoadTargets != null ||
            DynamicEmitTargets != null ||
            SymCryptoHandles != null ||
            NetworkHandles != null ||
            ProcessStartHandles != null;
    }

    private static MemberRefIndex BuildMemberRefIndex(
        MetadataReader md,
        string?[] typeRefNames,
        in TableRowCounts tables,
        VoidSignatureValidatorProvider voidValidator,
        IntegrityTypeNameProvider typeProvider,
        MalformedIlCounters counters)
    {
        var index = new MemberRefIndex();

        // 1. 扫描已缓存的 TypeReferences（仅用于显式对称加密类型、运行时编译类型与 <Module>::.cctor GCHandle；绝不对 AssemblyBuilder 或 Network 孤立 TypeRef 告警）
        for (int i = 0; i < typeRefNames.Length; i++)
        {
            string? fullName = typeRefNames[i];
            if (string.IsNullOrEmpty(fullName))
                continue;

            TypeReferenceHandle trh = MetadataTokens.TypeReferenceHandle(i + 1);
            if (fullName == "System.Runtime.InteropServices.GCHandle")
            {
                index.ModuleCctorDangerousHandles ??= [];
                index.ModuleCctorHandleNames ??= [];
                index.ModuleCctorDangerousHandles.Add(trh);
                index.ModuleCctorHandleNames[trh] = "GCHandle";
            }

            if (s_symmetricCryptoTypes.Contains(fullName))
            {
                index.SymCryptoHandles ??= [];
                index.SymCryptoHandles.Add(trh);
                index.SymCryptoApiSample ??= ShortTypeName(fullName);
            }
            else if (fullName == "Microsoft.CSharp.CSharpCodeProvider" ||
                     fullName == "System.CodeDom.Compiler.CompilerParameters" ||
                     fullName.StartsWith("Microsoft.CodeAnalysis.CSharp.Scripting.", StringComparison.Ordinal))
            {
                index.RuntimeCompileApis ??= [];
                index.RuntimeCompileApis.Add(ShortTypeName(fullName));
            }
        }

        // 2. 扫描 MemberReferences（执行全量零分配签名完整性校验，覆盖特性构造器与泛型父类型成员）
        foreach (MemberReferenceHandle mrh in md.MemberReferences)
        {
            MemberReference mr = md.GetMemberReference(mrh);
            string memberName = md.GetString(mr.Name);
            string? parentType = GetCachedEntityFullTypeName(md, mr.Parent, typeRefNames, tables, counters);

            MemberReferenceKind mrKind = default;
            bool hasValidKind = false;
            try
            {
                mrKind = mr.GetKind();
                hasValidKind = true;
            }
            catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
            {
                counters.SignatureDecodeErrors++;
            }

            bool isMemoryLoadCandidate =
                hasValidKind &&
                mrKind == MemberReferenceKind.Method &&
                !string.IsNullOrEmpty(parentType) &&
                ((parentType == "System.Reflection.Assembly" && memberName == "Load") ||
                 (parentType == "System.AppDomain" && memberName == "Load") ||
                 (parentType == "System.Runtime.Loader.AssemblyLoadContext" && memberName == "LoadFromStream"));

            // 规则 ①.2：对全部 MemberReference 执行零分配签名解码（含 CustomAttribute.Constructor 指向的 MemberRef）
            if (hasValidKind && !isMemoryLoadCandidate)
            {
                try
                {
                    if (mrKind == MemberReferenceKind.Method)
                        _ = mr.DecodeMethodSignature(voidValidator, GenericContext.Empty);
                    else
                        _ = mr.DecodeFieldSignature(voidValidator, GenericContext.Empty);
                }
                catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                {
                    counters.SignatureDecodeErrors++;
                }
            }

            if (string.IsNullOrEmpty(parentType))
                continue;

            // <Module>::.cctor 高危 API 追踪
            if (parentType == "System.Runtime.InteropServices.Marshal" &&
                memberName is "Copy" or "WriteByte" or "WriteInt32" or "WriteInt64" or "WriteIntPtr")
            {
                index.ModuleCctorDangerousHandles ??= [];
                index.ModuleCctorHandleNames ??= [];
                index.ModuleCctorDangerousHandles.Add(mrh);
                index.ModuleCctorHandleNames[mrh] = $"Marshal.{memberName}";
            }
            else if (parentType == "System.Runtime.InteropServices.GCHandle")
            {
                index.ModuleCctorDangerousHandles ??= [];
                index.ModuleCctorHandleNames ??= [];
                index.ModuleCctorDangerousHandles.Add(mrh);
                index.ModuleCctorHandleNames[mrh] = "GCHandle";
            }
            else if (memberName.StartsWith("VirtualProtect", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(memberName, "NtProtectVirtualMemory", StringComparison.OrdinalIgnoreCase))
            {
                index.ModuleCctorDangerousHandles ??= [];
                index.ModuleCctorHandleNames ??= [];
                index.ModuleCctorDangerousHandles.Add(mrh);
                index.ModuleCctorHandleNames[mrh] = memberName;
            }

            bool isMethodRef = hasValidKind && mrKind == MemberReferenceKind.Method;

            // 规则 ⑨.1：内存字节 / 流加载（精确解码方法签名验证首参类型）
            if (isMemoryLoadCandidate)
            {
                try
                {
                    MethodSignature<string?> sig = mr.DecodeMethodSignature(typeProvider, GenericContext.Empty);
                    if (sig.ParameterTypes.Length >= 1)
                    {
                        string? p0 = sig.ParameterTypes[0];
                        if ((parentType == "System.Reflection.Assembly" && p0 == "System.Byte[]") ||
                            (parentType == "System.AppDomain" && p0 == "System.Byte[]") ||
                            (parentType == "System.Runtime.Loader.AssemblyLoadContext" && p0 == "System.IO.Stream"))
                        {
                            index.MemoryLoadTargets ??= [];
                            index.MemoryLoadTargets[mrh] = $"{ShortTypeName(parentType)}.{memberName}";
                        }
                    }
                }
                catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                {
                    counters.SignatureDecodeErrors++;
                }
            }

            // 规则 ⑨.1 触发器 ①：显式对称加解密类或 CreateDecryptor
            if (s_symmetricCryptoTypes.Contains(parentType) || memberName == "CreateDecryptor")
            {
                index.SymCryptoHandles ??= [];
                index.SymCryptoHandles.Add(mrh);
                index.SymCryptoApiSample ??= memberName == "CreateDecryptor"
                    ? $"{ShortTypeName(parentType)}.CreateDecryptor"
                    : ShortTypeName(parentType);
            }

            // 规则 ⑨.1 触发器 ③：实际网络下载 MemberReference（不匹配孤立 TypeReference）
            if (s_networkDownloadTypes.Contains(parentType))
            {
                index.NetworkHandles ??= [];
                index.NetworkHandles[mrh] = ShortTypeName(parentType);
                index.NetworkApiSample ??= ShortTypeName(parentType);
            }

            // 规则 ⑨.2：运行时编译整程序集（绝不按 System.CodeDom.Compiler 命名空间通配）
            if ((parentType is "System.CodeDom.Compiler.CodeDomProvider" or "System.CodeDom.Compiler.ICodeCompiler" &&
                 memberName is "CompileAssemblyFromSource" or "CompileAssemblyFromFile" or "CompileAssemblyFromDom") ||
                parentType == "Microsoft.CSharp.CSharpCodeProvider" ||
                parentType == "System.CodeDom.Compiler.CompilerParameters" ||
                parentType.StartsWith("Microsoft.CodeAnalysis.CSharp.Scripting.", StringComparison.Ordinal))
            {
                index.RuntimeCompileApis ??= [];
                index.RuntimeCompileApis.Add($"{ShortTypeName(parentType)}.{memberName}");
            }

            // 规则 ⑨.2：动态程序集发射（仅匹配 MemberReference，绝不按孤立 TypeReference: AssemblyBuilder 触发）
            if (isMethodRef &&
                ((parentType == "System.Reflection.Emit.AssemblyBuilder" && memberName == "DefineDynamicAssembly") ||
                 (parentType == "System.AppDomain" && memberName == "DefineDynamicAssembly") ||
                 parentType == "System.Reflection.Emit.PersistedAssemblyBuilder"))
            {
                index.DynamicEmitTargets ??= [];
                index.DynamicEmitTargets[mrh] = $"{ShortTypeName(parentType)}.{memberName}";
            }

            // 规则 ⑨.3：Process.Start
            if (isMethodRef && parentType == "System.Diagnostics.Process" && memberName == "Start")
            {
                index.ProcessStartHandles ??= [];
                index.ProcessStartHandles.Add(mrh);
            }
        }

        // 同样记录同程序集内定义的 VirtualProtect P/Invoke，供 <Module>::.cctor 调用检查
        foreach (MethodDefinitionHandle mh in md.MethodDefinitions)
        {
            MethodDefinition mdef = md.GetMethodDefinition(mh);
            if ((mdef.Attributes & MethodAttributes.PinvokeImpl) == 0)
                continue;

            string mName = md.GetString(mdef.Name);
            string entryName = mName;
            try
            {
                MethodImport imp = mdef.GetImport();
                if (!imp.Name.IsNil)
                {
                    string impName = md.GetString(imp.Name);
                    if (!string.IsNullOrEmpty(impName))
                        entryName = impName;
                }
            }
            catch (Exception ex) when (ex is BadImageFormatException or ArgumentException)
            {
                // 留给规则 ⑧ 统一计数
            }

            if (entryName.StartsWith("VirtualProtect", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(entryName, "NtProtectVirtualMemory", StringComparison.OrdinalIgnoreCase))
            {
                index.ModuleCctorDangerousHandles ??= [];
                index.ModuleCctorHandleNames ??= [];
                index.ModuleCctorDangerousHandles.Add(mh);
                index.ModuleCctorHandleNames[mh] = entryName;
            }
        }

        return index;
    }

    private static void InspectPInvokeMethod(
        MetadataReader md,
        MethodDefinition mdef,
        string methodName,
        string declaringTypeFullName,
        MalformedIlCounters counters,
        List<string> businessPInvokes,
        List<string> mergedHarmonyPInvokes)
    {
        string entryName = methodName;
        try
        {
            MethodImport import = mdef.GetImport();
            if (!import.Name.IsNil)
            {
                string impName = md.GetString(import.Name);
                if (!string.IsNullOrEmpty(impName))
                    entryName = impName;
            }
        }
        catch (Exception ex) when (ex is BadImageFormatException or ArgumentException)
        {
            counters.InvalidMetadataTokens++;
            return;
        }

        bool isVirtualMemoryApi =
            entryName.StartsWith("VirtualProtect", StringComparison.OrdinalIgnoreCase) ||
            entryName.StartsWith("VirtualAlloc", StringComparison.OrdinalIgnoreCase);

        bool isOtherHighRiskApi =
            !isVirtualMemoryApi &&
            (string.Equals(entryName, "WriteProcessMemory", StringComparison.OrdinalIgnoreCase) ||
             entryName.StartsWith("CreateRemoteThread", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(entryName, "NtProtectVirtualMemory", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(entryName, "IsDebuggerPresent", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(entryName, "CheckRemoteDebuggerPresent", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(entryName, "AmsiScanBuffer", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(entryName, "EtwEventWrite", StringComparison.OrdinalIgnoreCase));

        if (!isVirtualMemoryApi && !isOtherHighRiskApi)
            return;

        if (isVirtualMemoryApi && IsHarmonyAllowedDeclaringType(declaringTypeFullName))
        {
            mergedHarmonyPInvokes.Add(entryName);
            return;
        }

        businessPInvokes.Add(entryName);
    }

    private readonly record struct TableRowCounts(
        int TypeRef,
        int TypeDef,
        int Field,
        int MethodDef,
        int MemberRef,
        int StandAloneSig,
        int TypeSpec,
        int MethodSpec)
    {
        public TableRowCounts(MetadataReader md)
            : this(
                md.GetTableRowCount(TableIndex.TypeRef),
                md.GetTableRowCount(TableIndex.TypeDef),
                md.GetTableRowCount(TableIndex.Field),
                md.GetTableRowCount(TableIndex.MethodDef),
                md.GetTableRowCount(TableIndex.MemberRef),
                md.GetTableRowCount(TableIndex.StandAloneSig),
                md.GetTableRowCount(TableIndex.TypeSpec),
                md.GetTableRowCount(TableIndex.MethodSpec))
        {
        }
    }

    private readonly record struct CallSiteRecord(
        EntityHandle TargetHandle,
        string DeclaringType,
        string TargetApi,
        bool MethodCallsSymCrypto,
        bool MethodCallsNetwork);

    private static void ScanMethodIlSinglePass(
        MetadataReader md,
        MethodBodyBlock body,
        MethodDefinitionHandle mh,
        string declaringTypeFullName,
        bool isModuleCctor,
        in TableRowCounts tables,
        VoidSignatureValidatorProvider voidValidator,
        MemberRefIndex memberIndex,
        MalformedIlCounters counters,
        ref string? moduleCctorTamper,
        List<CallSiteRecord> memoryLoadCallSites,
        List<CallSiteRecord> dynamicEmitCallSites,
        List<MethodDefinitionHandle> processStartCallers)
    {
        BlobReader reader = body.GetILReader();
        int len = reader.Length;
        bool trackRefs = memberIndex.HasAnyTrackedTargets;

        List<(EntityHandle Handle, string Api)>? methodMemoryLoads = null;
        List<(EntityHandle Handle, string Api)>? methodDynamicEmits = null;
        bool methodCallsSymCrypto = false;
        bool methodCallsNetwork = false;
        bool methodCallsProcessStart = false;

        while (reader.Offset < len)
        {
            byte b1 = reader.ReadByte();
            OpInfo op;
            bool isTwoByte = false;
            byte b2 = 0;

            if (b1 == 0xFE)
            {
                if (reader.Offset >= len)
                {
                    counters.InvalidOpcodesOrTruncated++;
                    break;
                }

                b2 = reader.ReadByte();
                isTwoByte = true;
                op = s_twoByteOps[b2];
            }
            else
            {
                op = s_oneByteOps[b1];
            }

            if (!op.IsValid)
            {
                counters.InvalidOpcodesOrTruncated++;
                break;
            }

            // 规则 ③：<Module>::.cctor 指针写检测
            if (isModuleCctor && moduleCctorTamper == null)
            {
                if (!isTwoByte && b1 is >= 0x51 and <= 0x57 or 0xDF)
                    moduleCctorTamper = "stind";
                else if (isTwoByte && b2 == 0x17)
                    moduleCctorTamper = "cpblk";
                else if (isTwoByte && b2 == 0x18)
                    moduleCctorTamper = "initblk";
            }

            if (op.OperandType == OperandType.InlineSwitch)
            {
                if (reader.RemainingBytes < 4)
                {
                    counters.InvalidOpcodesOrTruncated++;
                    break;
                }

                uint count = reader.ReadUInt32();
                long tableBytes = (long)count * 4L;
                if (tableBytes > reader.RemainingBytes)
                {
                    counters.InvalidOpcodesOrTruncated++;
                    break;
                }

                reader.Offset += (int)tableBytes;
                continue;
            }

            int opBytes = op.OperandBytes;
            if (opBytes > reader.RemainingBytes)
            {
                counters.InvalidOpcodesOrTruncated++;
                break;
            }

            if (opBytes != 4)
            {
                reader.Offset += opBytes;
                continue;
            }

            switch (op.OperandType)
            {
                case OperandType.InlineString:
                {
                    int token = reader.ReadInt32();
                    if ((unchecked((uint)token) & 0xFF000000u) != 0x70000000u)
                    {
                        counters.InvalidUserStrings++;
                    }
                    else
                    {
                        UserStringHandle ush = MetadataTokens.UserStringHandle(token & 0x00FFFFFF);
                        if (ush.IsNil)
                        {
                            counters.InvalidUserStrings++;
                        }
                        else
                        {
                            try
                            {
                                _ = md.GetUserString(ush);
                            }
                            catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or ArgumentOutOfRangeException)
                            {
                                counters.InvalidUserStrings++;
                            }
                        }
                    }

                    break;
                }

                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineSig:
                {
                    int token = reader.ReadInt32();
                    if (!TryValidateMetadataToken(token, op.OperandType, tables, out EntityHandle handle))
                    {
                        counters.InvalidMetadataTokens++;
                        break;
                    }

                    // calli (OperandType.InlineSig) 引用的 StandAloneSig 方法签名完整性校验
                    if (op.OperandType == OperandType.InlineSig)
                    {
                        try
                        {
                            _ = md.GetStandaloneSignature((StandaloneSignatureHandle)handle)
                                  .DecodeMethodSignature(voidValidator, GenericContext.Empty);
                        }
                        catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
                        {
                            counters.SignatureDecodeErrors++;
                        }
                    }

                    // 规则 ③：<Module>::.cctor 高危 API 引用
                    if (isModuleCctor && moduleCctorTamper == null && memberIndex.ModuleCctorDangerousHandles != null)
                    {
                        EntityHandle resolved = UnwrapMethodSpec(md, handle);
                        if (memberIndex.ModuleCctorDangerousHandles.Contains(resolved))
                            moduleCctorTamper = memberIndex.ModuleCctorHandleNames![resolved];
                    }

                    if (!trackRefs)
                        break;

                    // 规则 ⑨ 调用点收集：覆盖 jmp (0x27) / call (0x28) / callvirt (0x6F) / newobj (0x73) / ldftn (0xFE 0x06) / ldvirtftn (0xFE 0x07)
                    bool isCallOrFuncPtr =
                        (!isTwoByte && b1 is 0x27 or 0x28 or 0x6F or 0x73) ||
                        (isTwoByte && b2 is 0x06 or 0x07);

                    if (isCallOrFuncPtr)
                    {
                        EntityHandle targetHandle = UnwrapMethodSpec(md, handle);

                        if (memberIndex.MemoryLoadTargets != null &&
                            memberIndex.MemoryLoadTargets.TryGetValue(targetHandle, out string? memApi))
                        {
                            methodMemoryLoads ??= [];
                            methodMemoryLoads.Add((targetHandle, memApi));
                        }

                        if (memberIndex.DynamicEmitTargets != null &&
                            memberIndex.DynamicEmitTargets.TryGetValue(targetHandle, out string? emitApi))
                        {
                            methodDynamicEmits ??= [];
                            methodDynamicEmits.Add((targetHandle, emitApi));
                        }

                        if (memberIndex.SymCryptoHandles != null &&
                            memberIndex.SymCryptoHandles.Contains(targetHandle))
                        {
                            methodCallsSymCrypto = true;
                        }

                        if (memberIndex.NetworkHandles != null &&
                            memberIndex.NetworkHandles.ContainsKey(targetHandle))
                        {
                            methodCallsNetwork = true;
                        }

                        if (memberIndex.ProcessStartHandles != null &&
                            memberIndex.ProcessStartHandles.Contains(targetHandle))
                        {
                            methodCallsProcessStart = true;
                        }
                    }
                    else if (memberIndex.SymCryptoHandles != null && memberIndex.SymCryptoHandles.Contains(handle))
                    {
                        methodCallsSymCrypto = true;
                    }

                    break;
                }

                default:
                    reader.Offset += 4;
                    break;
            }
        }

        if (methodCallsProcessStart)
            processStartCallers.Add(mh);

        if (methodMemoryLoads != null)
        {
            var seenHandles = new HashSet<EntityHandle>();
            foreach ((EntityHandle th, string api) in methodMemoryLoads)
            {
                if (seenHandles.Add(th))
                    memoryLoadCallSites.Add(new CallSiteRecord(th, declaringTypeFullName, api, methodCallsSymCrypto, methodCallsNetwork));
            }
        }

        if (methodDynamicEmits != null)
        {
            var seenHandles = new HashSet<EntityHandle>();
            foreach ((EntityHandle th, string api) in methodDynamicEmits)
            {
                if (seenHandles.Add(th))
                    dynamicEmitCallSites.Add(new CallSiteRecord(th, declaringTypeFullName, api, methodCallsSymCrypto, methodCallsNetwork));
            }
        }
    }

    private static EntityHandle UnwrapMethodSpec(MetadataReader md, EntityHandle handle)
    {
        if (handle.Kind != HandleKind.MethodSpecification)
            return handle;

        try
        {
            return md.GetMethodSpecification((MethodSpecificationHandle)handle).Method;
        }
        catch (Exception ex) when (ex is BadImageFormatException or ArgumentException)
        {
            return handle;
        }
    }

    private static bool TryValidateMetadataToken(
        int token,
        OperandType operandType,
        in TableRowCounts tables,
        out EntityHandle handle)
    {
        byte tableByte = (byte)(unchecked((uint)token) >> 24);
        int row = token & 0x00FFFFFF;
        if (row <= 0)
        {
            handle = default;
            return false;
        }

        bool valid = operandType switch
        {
            OperandType.InlineMethod => tableByte switch
            {
                0x06 => row <= tables.MethodDef,
                0x0A => row <= tables.MemberRef,
                0x2B => row <= tables.MethodSpec,
                _ => false,
            },
            OperandType.InlineField => tableByte switch
            {
                0x04 => row <= tables.Field,
                0x0A => row <= tables.MemberRef,
                _ => false,
            },
            OperandType.InlineType => tableByte switch
            {
                0x02 => row <= tables.TypeDef,
                0x01 => row <= tables.TypeRef,
                0x1B => row <= tables.TypeSpec,
                _ => false,
            },
            OperandType.InlineTok => tableByte switch
            {
                0x02 => row <= tables.TypeDef,
                0x01 => row <= tables.TypeRef,
                0x1B => row <= tables.TypeSpec,
                0x04 => row <= tables.Field,
                0x06 => row <= tables.MethodDef,
                0x0A => row <= tables.MemberRef,
                0x2B => row <= tables.MethodSpec,
                _ => false,
            },
            OperandType.InlineSig => tableByte == 0x11 && row <= tables.StandAloneSig,
            _ => false,
        };

        if (!valid)
        {
            handle = default;
            return false;
        }

        handle = MetadataTokens.EntityHandle(token);
        return true;
    }

    private static void EvaluateDynamicPayloadRules(
        PEReader peReader,
        CorHeader corHeader,
        string fileName,
        bool hasCosturaResource,
        List<ValidEmbeddedResource>? validResources,
        MemberRefIndex memberIndex,
        List<CallSiteRecord> memoryLoadCallSites,
        List<CallSiteRecord> dynamicEmitCallSites,
        List<AssemblyIntegritySignal> signals)
    {
        bool assemblyHasSymCrypto = memberIndex.SymCryptoHandles != null && memberIndex.SymCryptoHandles.Count > 0;
        bool assemblyHasNetwork = memberIndex.NetworkHandles != null && memberIndex.NetworkHandles.Count > 0;

        string? highEntropyResName = null;
        bool entropyComputed = false;
        string? GetHighEntropyResourceName()
        {
            if (!entropyComputed)
            {
                entropyComputed = true;
                highEntropyResName = FindFirstHighEntropyUnrecognizedResource(peReader, corHeader, validResources);
            }

            return highEntropyResName;
        }

        bool emittedEncryptedOrNetworkCaution = false;

        // --- 规则 ⑨.1：内存字节加载组合 ---
        if (memberIndex.MemoryLoadTargets != null && memberIndex.MemoryLoadTargets.Count > 0)
        {
            string triggerApis = string.Join(", ", memberIndex.MemoryLoadTargets.Values.Distinct(StringComparer.Ordinal));

            var calledMemHandles = new HashSet<EntityHandle>();
            for (int i = 0; i < memoryLoadCallSites.Count; i++)
                calledMemHandles.Add(memoryLoadCallSites[i].TargetHandle);

            bool allTargetsHaveCallSites = calledMemHandles.Count == memberIndex.MemoryLoadTargets.Count;
            bool allSafeKnownLoaders = allTargetsHaveCallSites &&
                                       memoryLoadCallSites.Count > 0 &&
                                       memoryLoadCallSites.All(site =>
                                           !site.MethodCallsSymCrypto &&
                                           !site.MethodCallsNetwork &&
                                           (IsHarmonyAllowedDeclaringType(site.DeclaringType) ||
                                            (hasCosturaResource && IsCosturaLoaderType(site.DeclaringType))));

            if (allSafeKnownLoaders)
            {
                bool allHarmony = memoryLoadCallSites.All(site => IsHarmonyAllowedDeclaringType(site.DeclaringType));
                if (allHarmony)
                {
                    signals.Add(new AssemblyIntegritySignal(
                        fileName,
                        AssemblyIntegritySignalKind.EmbeddedAssemblyLoader,
                        IntegritySeverity.Info,
                        SubKind: "MergedHarmony",
                        DetailToken: triggerApis));
                }
                else
                {
                    signals.Add(new AssemblyIntegritySignal(
                        fileName,
                        AssemblyIntegritySignalKind.EmbeddedAssemblyLoader,
                        IntegritySeverity.Info,
                        SubKind: "CosturaOrPlain",
                        DetailToken: triggerApis));
                }
            }
            else
            {
                string? highEntropyRes = GetHighEntropyResourceName();
                if (assemblyHasSymCrypto || highEntropyRes != null)
                {
                    string detail = assemblyHasSymCrypto
                        ? $"{triggerApis} + {memberIndex.SymCryptoApiSample}"
                        : $"{triggerApis} + {highEntropyRes}";

                    signals.Add(new AssemblyIntegritySignal(
                        fileName,
                        AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload,
                        IntegritySeverity.Caution,
                        SubKind: "EncryptedOrResource",
                        DetailToken: detail));
                    emittedEncryptedOrNetworkCaution = true;
                }
                else if (assemblyHasNetwork)
                {
                    signals.Add(new AssemblyIntegritySignal(
                        fileName,
                        AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload,
                        IntegritySeverity.Caution,
                        SubKind: "Network",
                        DetailToken: $"{triggerApis} + {memberIndex.NetworkApiSample}"));
                    emittedEncryptedOrNetworkCaution = true;
                }
                else
                {
                    signals.Add(new AssemblyIntegritySignal(
                        fileName,
                        AssemblyIntegritySignalKind.EmbeddedAssemblyLoader,
                        IntegritySeverity.Info,
                        SubKind: "UnknownSource",
                        DetailToken: triggerApis));
                }
            }
        }

        // --- 规则 ⑨.2a：运行时编译整程序集（绝不降级） ---
        if (memberIndex.RuntimeCompileApis != null && memberIndex.RuntimeCompileApis.Count > 0)
        {
            signals.Add(new AssemblyIntegritySignal(
                fileName,
                AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload,
                IntegritySeverity.Caution,
                SubKind: "RuntimeCompile",
                DetailToken: string.Join(", ", memberIndex.RuntimeCompileApis.Distinct(StringComparer.Ordinal).Take(4))));
        }

        // --- 规则 ⑨.2b：动态程序集发射（仅 MemberReference，要求全部目标句柄有调用点且位于允许前缀且自身无加解密/网络） ---
        if (memberIndex.DynamicEmitTargets != null && memberIndex.DynamicEmitTargets.Count > 0)
        {
            var calledEmitHandles = new HashSet<EntityHandle>();
            for (int i = 0; i < dynamicEmitCallSites.Count; i++)
                calledEmitHandles.Add(dynamicEmitCallSites[i].TargetHandle);

            bool allEmitTargetsHaveCallSites = calledEmitHandles.Count == memberIndex.DynamicEmitTargets.Count;
            bool allHarmonyEmit = allEmitTargetsHaveCallSites &&
                                  dynamicEmitCallSites.Count > 0 &&
                                  dynamicEmitCallSites.All(site =>
                                      !site.MethodCallsSymCrypto &&
                                      !site.MethodCallsNetwork &&
                                      IsHarmonyAllowedDeclaringType(site.DeclaringType));

            if (allHarmonyEmit)
            {
                signals.Add(new AssemblyIntegritySignal(
                    fileName,
                    AssemblyIntegritySignalKind.DynamicAssemblyEmit,
                    IntegritySeverity.Info,
                    SubKind: "MergedHarmony"));
            }
            else
            {
                string? highEntropyRes = GetHighEntropyResourceName();
                if (assemblyHasSymCrypto || highEntropyRes != null || assemblyHasNetwork)
                {
                    if (!emittedEncryptedOrNetworkCaution)
                    {
                        string emitApis = string.Join(", ", memberIndex.DynamicEmitTargets.Values.Distinct(StringComparer.Ordinal));
                        bool isEncOrRes = assemblyHasSymCrypto || highEntropyRes != null;
                        string detail = assemblyHasSymCrypto
                            ? $"{emitApis} + {memberIndex.SymCryptoApiSample}"
                            : highEntropyRes != null
                                ? $"{emitApis} + {highEntropyRes}"
                                : $"{emitApis} + {memberIndex.NetworkApiSample}";

                        signals.Add(new AssemblyIntegritySignal(
                            fileName,
                            AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload,
                            IntegritySeverity.Caution,
                            SubKind: isEncOrRes ? "EncryptedOrResource" : "Network",
                            DetailToken: detail));
                    }
                }
                else
                {
                    signals.Add(new AssemblyIntegritySignal(
                        fileName,
                        AssemblyIntegritySignalKind.DynamicAssemblyEmit,
                        IntegritySeverity.Info,
                        SubKind: "Standalone"));
                }
            }
        }
    }

    private static void EvaluateShellExecAddendum(
        PEReader peReader,
        MetadataReader md,
        string fileName,
        List<MethodDefinitionHandle> processStartCallers,
        List<AssemblyIntegritySignal> signals)
    {
        if (processStartCallers.Count == 0)
            return;

        bool hasAnyCaution = false;
        for (int i = 0; i < signals.Count; i++)
        {
            if (signals[i].Severity == IntegritySeverity.Caution)
            {
                hasAnyCaution = true;
                break;
            }
        }

        if (!hasAnyCaution)
            return;

        List<string>? matchedShellLiterals = null;

        foreach (MethodDefinitionHandle mh in processStartCallers)
        {
            MethodDefinition mdef = md.GetMethodDefinition(mh);
            if (mdef.RelativeVirtualAddress <= 0)
                continue;

            MethodBodyBlock body;
            try
            {
                body = peReader.GetMethodBody(mdef.RelativeVirtualAddress);
            }
            catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or ArgumentException or OverflowException)
            {
                continue;
            }

            BlobReader reader = body.GetILReader();
            int len = reader.Length;
            while (reader.Offset < len)
            {
                byte b1 = reader.ReadByte();
                OpInfo op;
                if (b1 == 0xFE)
                {
                    if (reader.Offset >= len)
                        break;
                    op = s_twoByteOps[reader.ReadByte()];
                }
                else
                {
                    op = s_oneByteOps[b1];
                }

                if (!op.IsValid)
                    break;

                if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (reader.RemainingBytes < 4)
                        break;
                    uint count = reader.ReadUInt32();
                    long tableBytes = (long)count * 4L;
                    if (tableBytes > reader.RemainingBytes)
                        break;
                    reader.Offset += (int)tableBytes;
                    continue;
                }

                if (op.OperandBytes > reader.RemainingBytes)
                    break;

                if (op.OperandType == OperandType.InlineString)
                {
                    int token = reader.ReadInt32();
                    if ((unchecked((uint)token) & 0xFF000000u) == 0x70000000u)
                    {
                        UserStringHandle ush = MetadataTokens.UserStringHandle(token & 0x00FFFFFF);
                        if (!ush.IsNil)
                        {
                            try
                            {
                                string literal = md.GetUserString(ush);
                                if (TryMatchShellLiteral(literal, out string? hit))
                                {
                                    matchedShellLiterals ??= [];
                                    matchedShellLiterals.Add(hit!);
                                }
                            }
                            catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or ArgumentOutOfRangeException)
                            {
                                // 已在主遍历中计数
                            }
                        }
                    }
                }
                else
                {
                    reader.Offset += op.OperandBytes;
                }
            }
        }

        if (matchedShellLiterals == null || matchedShellLiterals.Count == 0)
            return;

        string literalSummary = string.Join(", ", matchedShellLiterals.Distinct(StringComparer.OrdinalIgnoreCase).Take(4));

        int existingIdx = signals.FindIndex(s => s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload);
        if (existingIdx >= 0)
        {
            AssemblyIntegritySignal existing = signals[existingIdx];
            string newSubKind = string.IsNullOrEmpty(existing.SubKind) ? "ShellExec" : $"{existing.SubKind}+ShellExec";
            signals[existingIdx] = existing with { SubKind = newSubKind, SecondaryToken = literalSummary };
        }
        else
        {
            signals.Add(new AssemblyIntegritySignal(
                fileName,
                AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload,
                IntegritySeverity.Caution,
                SubKind: "ShellExec",
                DetailToken: "Process.Start",
                SecondaryToken: literalSummary));
        }
    }

    private static bool TryMatchShellLiteral(string literal, out string? matchedKeyword)
    {
        matchedKeyword = null;
        if (string.IsNullOrWhiteSpace(literal))
            return false;

        string trimmed = literal.Trim();
        if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("explorer", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (trimmed.Contains("powershell", StringComparison.OrdinalIgnoreCase)) { matchedKeyword = "powershell"; return true; }
        if (trimmed.Contains("pwsh", StringComparison.OrdinalIgnoreCase)) { matchedKeyword = "pwsh"; return true; }
        if (trimmed.Contains("wscript", StringComparison.OrdinalIgnoreCase)) { matchedKeyword = "wscript"; return true; }
        if (ContainsExtensionToken(trimmed, ".ps1")) { matchedKeyword = ".ps1"; return true; }
        if (ContainsExtensionToken(trimmed, ".bat")) { matchedKeyword = ".bat"; return true; }
        if (ContainsStandaloneToken(trimmed, "cmd"))
        {
            matchedKeyword = "cmd";
            return true;
        }

        return false;
    }

    private static bool ContainsExtensionToken(string text, string ext)
    {
        int idx = 0;
        while ((idx = text.IndexOf(ext, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int after = idx + ext.Length;
            if (after >= text.Length || !char.IsLetterOrDigit(text[after]))
                return true;
            idx = after;
        }

        return false;
    }

    private static bool ContainsStandaloneToken(string text, string token)
    {
        int idx = 0;
        while ((idx = text.IndexOf(token, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool leftOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            int after = idx + token.Length;
            bool rightOk = after >= text.Length || !char.IsLetterOrDigit(text[after]);
            if (leftOk && rightOk)
                return true;
            idx = after;
        }

        return false;
    }

    private static bool IsCosturaLoaderType(string fullTypeName) =>
        fullTypeName == "Costura.AssemblyLoader" ||
        fullTypeName.StartsWith("Costura.AssemblyLoader+", StringComparison.Ordinal);

    private static string? FindFirstHighEntropyUnrecognizedResource(
        PEReader peReader,
        CorHeader corHeader,
        List<ValidEmbeddedResource>? validResources)
    {
        if (validResources == null || validResources.Count == 0)
            return null;

        PEMemoryBlock resSection;
        try
        {
            resSection = peReader.GetSectionData(corHeader.ResourcesDirectory.RelativeVirtualAddress);
        }
        catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }

        Span<byte> headerBuf = stackalloc byte[16];
        foreach (ValidEmbeddedResource res in validResources)
        {
            if (res.Name.StartsWith("costura.", StringComparison.OrdinalIgnoreCase))
                continue;

            if (res.DataLength < MinHighEntropyResourceBytes)
                continue;

            try
            {
                // 先读前 16 字节检查常见资源魔数，避免为 PNG/ZIP/UnityFS 等大资源整块分配堆内存
                int headerLen = Math.Min(16, res.DataLength);
                BlobReader headerReader = resSection.GetReader(res.DataOffset, headerLen);
                for (int i = 0; i < headerLen; i++)
                    headerBuf[i] = headerReader.ReadByte();

                if (HasKnownResourceMagic(headerBuf[..headerLen]))
                    continue;

                BlobReader fullReader = resSection.GetReader(res.DataOffset, res.DataLength);
                if (ComputeShannonEntropy(fullReader) > HighEntropyThreshold)
                    return res.Name;
            }
            catch (Exception ex) when (ex is BadImageFormatException or ArgumentOutOfRangeException)
            {
                continue;
            }
        }

        return null;
    }

    internal static bool HasKnownResourceMagic(ReadOnlySpan<byte> data)
    {
        int len = data.Length;
        if (len < 2)
            return false;

        byte b0 = data[0];
        byte b1 = data[1];

        // 2 字节魔数：BMP / GZip / PE (MZ) / MP3 MPEG 有效帧同步（排除非法版本 01 与层 00）
        if ((b0 == 0x42 && b1 == 0x4D) ||                       // BM (BMP)
            (b0 == 0x1F && b1 == 0x8B) ||                       // GZip
            (b0 == 0x4D && b1 == 0x5A) ||                       // MZ (PE)
            (b0 == 0xFF && (b1 & 0xE0) == 0xE0 && (b1 & 0x18) != 0x08 && (b1 & 0x06) != 0x00)) // MP3 sync
        {
            return true;
        }

        if (len < 3)
            return false;

        byte b2 = data[2];
        if ((b0 == 0xFF && b1 == 0xD8 && b2 == 0xFF) ||         // JPEG
            (b0 == 0x49 && b1 == 0x44 && b2 == 0x33) ||         // ID3 (MP3)
            (b0 == 0x42 && b1 == 0x5A && b2 == 0x68))           // BZh (BZip2)
        {
            return true;
        }

        if (len < 4)
            return false;

        byte b3 = data[3];
        if ((b0 == 0x47 && b1 == 0x49 && b2 == 0x46 && b3 == 0x38) || // GIF8
            (b0 == 0x4F && b1 == 0x67 && b2 == 0x67 && b3 == 0x53) || // OggS
            (b0 == 0x66 && b1 == 0x4C && b2 == 0x61 && b3 == 0x43) || // fLaC (FLAC)
            (b0 == 0x44 && b1 == 0x44 && b2 == 0x53 && b3 == 0x20) || // DDS ("DDS ")
            (b0 == 0x50 && b1 == 0x4B && b2 == 0x03 && b3 == 0x04) || // ZIP
            (b0 == 0x50 && b1 == 0x4B && b2 == 0x05 && b3 == 0x06) || // ZIP empty
            (b0 == 0x28 && b1 == 0xB5 && b2 == 0x2F && b3 == 0xFD) || // ZSTD
            (b0 == 0x00 && b1 == 0x01 && b2 == 0x00 && b3 == 0x00) || // TTF
            (b0 == 0x4F && b1 == 0x54 && b2 == 0x54 && b3 == 0x4F) || // OTTO (OTF)
            (b0 == 0x77 && b1 == 0x4F && b2 == 0x46 && b3 == 0x46) || // wOFF
            (b0 == 0x77 && b1 == 0x4F && b2 == 0x46 && b3 == 0x32) || // wOF2
            (b0 == 0xCE && b1 == 0xCA && b2 == 0xEF && b3 == 0xBE))   // .resources (0xBEEFCACE)
        {
            return true;
        }

        if (len >= 6 &&
            ((b0 == 0xFD && b1 == 0x37 && b2 == 0x7A && b3 == 0x58 && data[4] == 0x5A && data[5] == 0x00) || // XZ
             (b0 == 0x37 && b1 == 0x7A && b2 == 0xBC && b3 == 0xAF && data[4] == 0x27 && data[5] == 0x1C)))  // 7z
        {
            return true;
        }

        if (len >= 7 &&
            b0 == 0x55 && b1 == 0x6E && b2 == 0x69 && b3 == 0x74 && data[4] == 0x79 &&
            ((data[5] == 0x46 && data[6] == 0x53) || // UnityFS
             (data[5] == 0x57 && data[6] == 0x65) || // UnityWeb
             (data[5] == 0x52 && data[6] == 0x61)))  // UnityRaw
        {
            return true;
        }

        if (len >= 8 &&
            b0 == 0x89 && b1 == 0x50 && b2 == 0x4E && b3 == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A) // PNG
        {
            return true;
        }

        if (len >= 12 &&
            b0 == 0x52 && b1 == 0x49 && b2 == 0x46 && b3 == 0x46 && // RIFF
            ((data[8] == 0x57 && data[9] == 0x45 && data[10] == 0x42 && data[11] == 0x50) || // WEBP
             (data[8] == 0x57 && data[9] == 0x41 && data[10] == 0x56 && data[11] == 0x45)))  // WAVE
        {
            return true;
        }

        return false;
    }

    internal static double ComputeShannonEntropy(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return 0.0;

        Span<int> counts = stackalloc int[256];
        counts.Clear();
        for (int i = 0; i < data.Length; i++)
            counts[data[i]]++;

        return FinalizeShannonEntropy(counts, data.Length);
    }

    private static double ComputeShannonEntropy(BlobReader reader)
    {
        int total = reader.Length;
        if (total <= 0)
            return 0.0;

        Span<int> counts = stackalloc int[256];
        counts.Clear();
        while (reader.RemainingBytes > 0)
            counts[reader.ReadByte()]++;

        return FinalizeShannonEntropy(counts, total);
    }

    private static double FinalizeShannonEntropy(ReadOnlySpan<int> counts, int total)
    {
        double invLen = 1.0 / total;
        double entropy = 0.0;
        for (int i = 0; i < 256; i++)
        {
            int c = counts[i];
            if (c == 0)
                continue;

            double p = c * invLen;
            entropy -= p * Math.Log2(p);
        }

        return entropy;
    }

    private static void AddIfNotDuplicateSignature(
        List<AssemblyIntegritySignal> signals,
        string fileName,
        string subKind,
        string detail)
    {
        int idx = signals.FindIndex(s => s.Kind == AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature && s.SubKind == subKind);
        if (idx >= 0)
        {
            AssemblyIntegritySignal existing = signals[idx];
            string merged = string.IsNullOrEmpty(existing.DetailToken) ? detail : $"{existing.DetailToken}, {detail}";
            signals[idx] = existing with { DetailToken = merged };
        }
        else
        {
            signals.Add(new AssemblyIntegritySignal(
                fileName,
                AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature,
                IntegritySeverity.Caution,
                SubKind: subKind,
                DetailToken: detail));
        }
    }

    private static bool ContainsNull(ImmutableArray<string?> arr)
    {
        for (int i = 0; i < arr.Length; i++)
        {
            if (arr[i] == null)
                return true;
        }

        return false;
    }

    private static string ShortTypeName(string fullTypeName)
    {
        int dot = fullTypeName.LastIndexOf('.');
        return dot >= 0 && dot < fullTypeName.Length - 1 ? fullTypeName[(dot + 1)..] : fullTypeName;
    }

    private static int GetOperandByteLength(OperandType operandType) => operandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineI or
        OperandType.InlineMethod or OperandType.InlineSig or OperandType.InlineString or
        OperandType.InlineTok or OperandType.InlineType or OperandType.ShortInlineR => 4,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 0,
        _ => 0,
    };

    private readonly record struct MethodOverloadKey(
        string Name,
        SignatureCallingConvention CallingConvention,
        bool IsInstance,
        int GenericParameterCount,
        int RequiredParameterCount,
        string ParameterKey);

    /// <summary>
    /// 零字符串分配签名完整性校验提供器（按程序集实例化）：
    /// 专职执行全量方法/字段/成员引用/局部变量/TypeSpecification/MethodSpecification 签名解码与递归深度边界校验，消除 95%+ 非重载方法的堆分配。
    /// </summary>
    private sealed class VoidSignatureValidatorProvider(MalformedIlCounters counters, TableRowCounts tables)
        : ISignatureTypeProvider<byte, GenericContext>
    {
        private readonly MalformedIlCounters _counters = counters;
        private readonly TableRowCounts _tables = tables;

        public byte GetPrimitiveType(PrimitiveTypeCode typeCode) => 0;

        public byte GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            ValidateTypeNestingDepth(reader, handle, _tables, _counters);
            return 0;
        }

        public byte GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            ValidateTypeNestingDepth(reader, handle, _tables, _counters);
            return 0;
        }

        public byte GetTypeFromSpecification(
            MetadataReader reader,
            GenericContext genericContext,
            TypeSpecificationHandle handle,
            byte rawTypeKind)
        {
            int row = MetadataTokens.GetRowNumber(handle);
            if (row <= 0 || row > _tables.TypeSpec)
            {
                _counters.InvalidMetadataTokens++;
                return 0;
            }

            if (genericContext.Depth >= MaxMetadataRecursionDepth)
            {
                _counters.TryRecordTypeSpecCap(handle);
                return 0;
            }

            return reader.GetTypeSpecification(handle)
                         .DecodeSignature(this, new GenericContext(genericContext.Depth + 1));
        }

        public byte GetSZArrayType(byte elementType) => 0;
        public byte GetArrayType(byte elementType, ArrayShape shape) => 0;
        public byte GetByReferenceType(byte elementType) => 0;
        public byte GetPointerType(byte elementType) => 0;
        public byte GetPinnedType(byte elementType) => 0;
        public byte GetModifiedType(byte modifier, byte unmodifiedType, bool isRequired) => 0;
        public byte GetFunctionPointerType(MethodSignature<byte> signature) => 0;
        public byte GetGenericMethodParameter(GenericContext genericContext, int index) => 0;
        public byte GetGenericTypeParameter(GenericContext genericContext, int index) => 0;
        public byte GetGenericInstantiation(byte genericType, ImmutableArray<byte> typeArguments) => 0;

        private static void ValidateTypeNestingDepth(
            MetadataReader md,
            EntityHandle handle,
            in TableRowCounts tables,
            MalformedIlCounters counters)
        {
            EntityHandle cur = handle;
            int depth = 0;
            while (!cur.IsNil)
            {
                EntityHandle next;
                if (cur.Kind == HandleKind.TypeReference)
                {
                    int row = MetadataTokens.GetRowNumber(cur);
                    if (row <= 0 || row > tables.TypeRef)
                    {
                        counters.InvalidMetadataTokens++;
                        return;
                    }

                    TypeReference tr = md.GetTypeReference((TypeReferenceHandle)cur);
                    if (tr.ResolutionScope.Kind != HandleKind.TypeReference)
                        return;
                    next = tr.ResolutionScope;
                }
                else if (cur.Kind == HandleKind.TypeDefinition)
                {
                    int row = MetadataTokens.GetRowNumber(cur);
                    if (row <= 0 || row > tables.TypeDef)
                    {
                        counters.InvalidMetadataTokens++;
                        return;
                    }

                    TypeDefinitionHandle declaring = md.GetTypeDefinition((TypeDefinitionHandle)cur).GetDeclaringType();
                    if (declaring.IsNil)
                        return;
                    next = declaring;
                }
                else
                {
                    return;
                }

                // 32 跳合法，存在第 33 个外层父类型时才计入递归上限（与 outerDepth/GetEntityFullTypeName 一致）
                if (depth >= MaxMetadataRecursionDepth)
                {
                    counters.MetadataRecursionCapHits++;
                    return;
                }

                depth++;
                cur = next;
            }
        }
    }

    /// <summary>
    /// 独立保真签名编码器（按程序集实例化）：
    /// 完整保留 <c>&amp;</c> ByRef、<c>*</c> 指针、精确 <see cref="ArrayShape"/>、<c>fnptr</c>、<c>modreq</c>/<c>modopt</c>，
    /// 同时将所有 TypeDef/TypeRef/TypeSpec 递归超限精确上报至当前程序集的 <see cref="MalformedIlCounters"/>。
    /// 严禁复用会抹除 <c>&amp;</c> 的 <c>EcmaTypeNameProvider</c>。
    /// </summary>
    private sealed class IntegrityTypeNameProvider(
        MalformedIlCounters counters,
        string?[] typeRefNames,
        TableRowCounts tables)
        : ISignatureTypeProvider<string?, GenericContext>
    {
        private readonly MalformedIlCounters _counters = counters;
        private readonly string?[] _typeRefNames = typeRefNames;
        private readonly TableRowCounts _tables = tables;

        public string? GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
        {
            PrimitiveTypeCode.Void => "System.Void",
            PrimitiveTypeCode.Boolean => "System.Boolean",
            PrimitiveTypeCode.Char => "System.Char",
            PrimitiveTypeCode.SByte => "System.SByte",
            PrimitiveTypeCode.Byte => "System.Byte",
            PrimitiveTypeCode.Int16 => "System.Int16",
            PrimitiveTypeCode.UInt16 => "System.UInt16",
            PrimitiveTypeCode.Int32 => "System.Int32",
            PrimitiveTypeCode.UInt32 => "System.UInt32",
            PrimitiveTypeCode.Int64 => "System.Int64",
            PrimitiveTypeCode.UInt64 => "System.UInt64",
            PrimitiveTypeCode.Single => "System.Single",
            PrimitiveTypeCode.Double => "System.Double",
            PrimitiveTypeCode.String => "System.String",
            PrimitiveTypeCode.IntPtr => "System.IntPtr",
            PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
            PrimitiveTypeCode.Object => "System.Object",
            PrimitiveTypeCode.TypedReference => "System.TypedReference",
            _ => null,
        };

        public string? GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) =>
            GetEntityFullTypeName(reader, handle, _tables, _counters);

        public string? GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
            GetCachedEntityFullTypeName(reader, handle, _typeRefNames, _tables, _counters);

        public string? GetTypeFromSpecification(
            MetadataReader reader,
            GenericContext genericContext,
            TypeSpecificationHandle handle,
            byte rawTypeKind)
        {
            int row = MetadataTokens.GetRowNumber(handle);
            if (row <= 0 || row > _tables.TypeSpec)
            {
                _counters.InvalidMetadataTokens++;
                return null;
            }

            if (genericContext.Depth >= MaxMetadataRecursionDepth)
            {
                _counters.TryRecordTypeSpecCap(handle);
                return null;
            }

            return reader.GetTypeSpecification(handle)
                         .DecodeSignature(this, new GenericContext(genericContext.Depth + 1));
        }

        public string? GetSZArrayType(string? elementType) => elementType != null ? elementType + "[]" : null;

        public string? GetArrayType(string? elementType, ArrayShape shape)
        {
            if (elementType == null)
                return null;

            string sizes = shape.Sizes.IsEmpty ? string.Empty : string.Join(',', shape.Sizes);
            string lowers = shape.LowerBounds.IsEmpty ? string.Empty : string.Join(',', shape.LowerBounds);
            return $"{elementType}[r={shape.Rank};s={sizes};l={lowers}]";
        }

        public string? GetByReferenceType(string? elementType) => elementType != null ? elementType + "&" : null;

        public string? GetPointerType(string? elementType) => elementType != null ? elementType + "*" : null;

        public string? GetPinnedType(string? elementType) => elementType != null ? $"pinned({elementType})" : null;

        public string? GetModifiedType(string? modifier, string? unmodifiedType, bool isRequired)
        {
            if (modifier == null || unmodifiedType == null)
                return null;

            return $"{(isRequired ? "modreq" : "modopt")}({modifier}) {unmodifiedType}";
        }

        public string? GetFunctionPointerType(MethodSignature<string?> signature)
        {
            if (signature.ReturnType == null || ContainsNull(signature.ParameterTypes))
                return null;

            string pList = string.Join(',', signature.ParameterTypes);
            return $"fnptr({signature.Header.CallingConvention};i={signature.Header.IsInstance};g={signature.GenericParameterCount};req={signature.RequiredParameterCount};{signature.ReturnType}({pList}))";
        }

        public string? GetGenericMethodParameter(GenericContext genericContext, int index) => $"!!{index}";

        public string? GetGenericTypeParameter(GenericContext genericContext, int index) => $"!{index}";

        public string? GetGenericInstantiation(string? genericType, ImmutableArray<string?> typeArguments)
        {
            if (genericType == null || ContainsNull(typeArguments))
                return null;

            return typeArguments.IsEmpty ? genericType : $"{genericType}<{string.Join(',', typeArguments)}>";
        }
    }
}
