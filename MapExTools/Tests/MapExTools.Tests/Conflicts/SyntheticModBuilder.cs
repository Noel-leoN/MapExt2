using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;

namespace MapExTools.Tests.Conflicts;

/// <summary>
/// 基于 .NET 11 内置 <see cref="PersistedAssemblyBuilder"/> 在内存中生成模拟引擎桩库（<c>Unity.Entities</c>、<c>Game</c>、<c>0Harmony</c>）
/// 与最小第三方测试 Mod PE 字节流，零外部二进制样本或第三方 NuGet 依赖。
/// </summary>
internal static class SyntheticModBuilder
{
    private static readonly Lazy<StubEnvironment> s_env = new(CreateStubEnvironment);

    public static StubEnvironment Env => s_env.Value;

    public sealed record StubEnvironment(
        AssemblyLoadContext Alc,
        Assembly UnityEntitiesAsm,
        Assembly GameAsm,
        Assembly HarmonyAsm,
        byte[] UnityEntitiesBytes,
        byte[] GameBytes,
        byte[] HarmonyBytes,
        Type ComponentSystemBaseType,
        PropertyInfo EnabledProperty,
        Type WorldType,
        MethodInfo GetOrCreateGeneric,
        MethodInfo GetExistingGeneric,
        Type IModType,
        Type GameSystemBaseType,
        Type LandValueSystemType,
        Type NaturalResourceSystemType,
        Type UpdateGroupSystemType,
        Type SystemUpdatePhaseType,
        MethodInfo UpdateAfterGeneric2Method,
        MethodInfo NaturalResourceAddWriterMethod,
        Type RentAdjustSystemType,
        Type HouseholdFindPropertySystemType,
        Type ServiceCoverageSystemType,
        Type WaterSystemType,
        Type TerrainSystemType,
        Type AreaToolSystemType,
        Type CarNavActionsType,
        MethodInfo LandValueGetDataMethod,
        Type HarmonyType,
        ConstructorInfo HarmonyCtor,
        MethodInfo UnpatchAllMethod,
        MethodInfo HarmonyPatchImperativeMethod,
        Type HarmonyPatchAttrType,
        ConstructorInfo HarmonyPatchTypeAndMethodCtor,
        ConstructorInfo HarmonyPatchTypeOnlyCtor,
        ConstructorInfo HarmonyPatchMethodOnlyCtor,
        ConstructorInfo HarmonyPatchMethodTypeCtor,
        Type HarmonyPrefixAttrType,
        Type HarmonyPostfixAttrType,
        Type HarmonyTranspilerAttrType,
        Type HarmonyTargetMethodAttrType,
        Type HarmonyMethodTypeEnum,
        MethodInfo WaterSimSpeedGetter,
        MethodInfo WaterSimSpeedSetter,
        Type ResidentAISystemType,
        Type ResidentAIActionsType,
        Type TripNeededSystemType,
        Type ResourceBuyerSystemType,
        Type GameManagerType,
        ConstructorInfo HarmonyPatchStringAndMethodCtor,
        MethodInfo AccessToolsMethodMethod);

    /// <summary>将一个 <see cref="PersistedAssemblyBuilder"/> 序列化为完整的托管 PE <c>.dll</c> 字节数组。</summary>
    public static byte[] EmitDllBytes(PersistedAssemblyBuilder pab)
    {
        MetadataBuilder mdBuilder = pab.GenerateMetadata(out BlobBuilder ilStream, out BlobBuilder fieldData);
        var peBuilder = new ManagedPEBuilder(
            PEHeaderBuilder.CreateLibraryHeader(),
            new MetadataRootBuilder(mdBuilder),
            ilStream,
            fieldData);

        var peBlob = new BlobBuilder();
        peBuilder.Serialize(peBlob);
        return peBlob.ToArray();
    }

    public static byte[] BuildModAssembly(
        string assemblyName,
        Version? version,
        Action<ModuleBuilder, StubEnvironment> configure)
    {
        var asmName = new AssemblyName(assemblyName) { Version = version ?? new Version(1, 0, 0, 0) };
        var pab = new PersistedAssemblyBuilder(asmName, typeof(object).Assembly);
        ModuleBuilder mod = pab.DefineDynamicModule(assemblyName + ".dll");
        configure(mod, Env);
        return EmitDllBytes(pab);
    }

    /// <summary>
    /// 构造测试程序集并在序列化为 PE 前将 <c>ilStream</c> 中匹配 <paramref name="markerPattern"/> 的等长字节序列覆写为
    /// <paramref name="replacement"/>，用于注入未定义操作码或畸形 switch 跳转表等边界 IL。
    /// </summary>
    public static byte[] BuildModAssemblyWithIlPatch(
        string assemblyName,
        Version? version,
        Action<ModuleBuilder, StubEnvironment> configure,
        byte[] markerPattern,
        byte[] replacement)
    {
        ArgumentNullException.ThrowIfNull(markerPattern);
        ArgumentNullException.ThrowIfNull(replacement);
        if (markerPattern.Length == 0 || markerPattern.Length != replacement.Length)
            throw new ArgumentException("markerPattern 与 replacement 必须非空且等长。");

        var asmName = new AssemblyName(assemblyName) { Version = version ?? new Version(1, 0, 0, 0) };
        var pab = new PersistedAssemblyBuilder(asmName, typeof(object).Assembly);
        ModuleBuilder mod = pab.DefineDynamicModule(assemblyName + ".dll");
        configure(mod, Env);

        MetadataBuilder mdBuilder = pab.GenerateMetadata(out BlobBuilder ilStream, out BlobBuilder fieldData);
        byte[] ilBytes = ilStream.ToArray();
        int idx = ilBytes.AsSpan().IndexOf(markerPattern);
        if (idx < 0)
            throw new InvalidOperationException("未在生成的 IL 流中定位到目标标记字节序列。");

        replacement.CopyTo(ilBytes, idx);
        var patchedIl = new BlobBuilder();
        patchedIl.WriteBytes(ilBytes);

        var peBuilder = new ManagedPEBuilder(
            PEHeaderBuilder.CreateLibraryHeader(),
            new MetadataRootBuilder(mdBuilder),
            patchedIl,
            fieldData);

        var peBlob = new BlobBuilder();
        peBuilder.Serialize(peBlob);
        return peBlob.ToArray();
    }

    // === 完整性检查器专用内存样本构造器（Phase 4.1） ===

    public enum CorruptResourceMode
    {
        EmptyDirectory,
        NegativeOffset,
        OffsetOutOfBounds,
        LengthOutOfBounds,
    }

    public enum RecursionBombMode
    {
        NestedClass,
        BaseType,
        BaseTypeCycle,
        TypeSpecification,
    }

    /// <summary>生成带嵌入 <c>ManifestResource</c> 的托管 PE 字节流。</summary>
    public static byte[] BuildModAssemblyWithResources(
        string assemblyName,
        Version? version,
        Action<ModuleBuilder, StubEnvironment> configure,
        IReadOnlyList<(string Name, byte[] Data)> resources)
    {
        var asmName = new AssemblyName(assemblyName) { Version = version ?? new Version(1, 0, 0, 0) };
        var pab = new PersistedAssemblyBuilder(asmName, typeof(object).Assembly);
        ModuleBuilder mod = pab.DefineDynamicModule(assemblyName + ".dll");
        configure(mod, Env);

        MetadataBuilder mdBuilder = pab.GenerateMetadata(out BlobBuilder ilStream, out BlobBuilder fieldData);
        var managedResources = new BlobBuilder();
        foreach ((string resName, byte[] data) in resources)
        {
            uint offset = (uint)managedResources.Count;
            managedResources.WriteUInt32((uint)data.Length);
            managedResources.WriteBytes(data);
            mdBuilder.AddManifestResource(
                ManifestResourceAttributes.Public,
                mdBuilder.GetOrAddString(resName),
                implementation: default,
                offset: offset);
        }

        var peBuilder = new ManagedPEBuilder(
            PEHeaderBuilder.CreateLibraryHeader(),
            new MetadataRootBuilder(mdBuilder),
            ilStream,
            fieldData,
            managedResources: managedResources);

        var peBlob = new BlobBuilder();
        peBuilder.Serialize(peBlob);
        return peBlob.ToArray();
    }

    /// <summary>基于 <see cref="MetadataBuilder"/> 构造同参异返重载（或合法 <c>ref</c> 区分）托管 PE。</summary>
    public static byte[] BuildOverloadTestDll(string assemblyName, bool useRefDistinctionInstead)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        var ilEncoder = new MethodBodyStreamEncoder(il);

        AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);

        // <Module>
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        // 两个方法体：ldc.i4.0; ret / ldnull; ret
        int rva1 = ilEncoder.AddMethodBody(new InstructionEncoder(BuildSimpleIntRetIl()));
        int rva2 = ilEncoder.AddMethodBody(new InstructionEncoder(BuildSimpleNullRetIl()));

        // 方法 1：int Compute(int)
        var sig1 = new BlobBuilder();
        new BlobEncoder(sig1).MethodSignature(isInstanceMethod: false).Parameters(1, ret => ret.Type().Int32(), p => p.AddParameter().Type().Int32());

        // 方法 2：string Compute(int) [同参异返诱导] 或 string Compute(ref int) [合法 ref 重载]
        var sig2 = new BlobBuilder();
        new BlobEncoder(sig2).MethodSignature(isInstanceMethod: false).Parameters(
            1,
            ret => ret.Type().String(),
            p =>
            {
                ParameterTypeEncoder paramEnc = p.AddParameter();
                paramEnc.Type(isByRef: useRefDistinctionInstead).Int32();
            });

        md.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Class,
            md.GetOrAddString("TestMod"),
            md.GetOrAddString("OverloadTarget"),
            objectRef,
            MetadataTokens.FieldDefinitionHandle(1),
            MetadataTokens.MethodDefinitionHandle(1));

        md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, md.GetOrAddString("Compute"), md.GetOrAddBlob(sig1), rva1, MetadataTokens.ParameterHandle(1));
        md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, md.GetOrAddString("Compute"), md.GetOrAddBlob(sig2), rva2, MetadataTokens.ParameterHandle(1));

        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>构造带 <c>&lt;Module&gt;</c> 全局自定义方法、全局字段或 <c>.cctor</c>（干净或含 <c>stind.i4</c> 指针写）的托管 PE。</summary>
    public static byte[] BuildModuleTamperDll(
        string assemblyName,
        bool addGlobalMethod,
        bool addGlobalField,
        bool addCleanCctor,
        bool addDangerousCctorStind,
        string globalMethodName = "DecryptAll")
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        var ilEncoder = new MethodBodyStreamEncoder(il);

        AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);

        var voidSig = new BlobBuilder();
        new BlobEncoder(voidSig).MethodSignature(isInstanceMethod: false).Parameters(0, r => r.Void(), _ => { });
        BlobHandle voidSigHandle = md.GetOrAddBlob(voidSig);

        md.AddTypeDefinition(
            default,
            default,
            md.GetOrAddString("<Module>"),
            default,
            MetadataTokens.FieldDefinitionHandle(1),
            MetadataTokens.MethodDefinitionHandle(1));

        int nextField = 1;
        int nextMethod = 1;

        if (addGlobalField)
        {
            var fieldSig = new BlobBuilder();
            new BlobEncoder(fieldSig).FieldSignature().Int32();
            md.AddFieldDefinition(FieldAttributes.Public | FieldAttributes.Static, md.GetOrAddString("g_secretKey"), md.GetOrAddBlob(fieldSig));
            nextField++;
        }

        if (addGlobalMethod)
        {
            int rva = ilEncoder.AddMethodBody(new InstructionEncoder(BuildSimpleVoidRetIl()));
            md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, md.GetOrAddString(globalMethodName), voidSigHandle, rva, MetadataTokens.ParameterHandle(1));
            nextMethod++;
        }

        if (addCleanCctor || addDangerousCctorStind)
        {
            var cctorIl = new BlobBuilder();
            var enc = new InstructionEncoder(cctorIl);
            if (addDangerousCctorStind)
            {
                enc.OpCode(ILOpCode.Ldc_i4_0);
                enc.OpCode(ILOpCode.Conv_u);
                enc.OpCode(ILOpCode.Ldc_i4_1);
                enc.OpCode(ILOpCode.Stind_i4);
            }

            enc.OpCode(ILOpCode.Ret);
            int rva = ilEncoder.AddMethodBody(enc);
            md.AddMethodDefinition(
                MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
                MethodImplAttributes.IL,
                md.GetOrAddString(".cctor"),
                voidSigHandle,
                rva,
                MetadataTokens.ParameterHandle(1));
            nextMethod++;
        }

        md.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Class,
            md.GetOrAddString("TestMod"),
            md.GetOrAddString("Entry"),
            objectRef,
            MetadataTokens.FieldDefinitionHandle(nextField),
            MetadataTokens.MethodDefinitionHandle(nextMethod));

        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>构造指定类型命名空间/类型名/方法名/字段名的最小托管 PE，可选对最终 PE 字节中目标字符串执行原地字节替换（用于注入非法 UTF-8 / CESU-8 孤立代理项）。</summary>
    public static byte[] BuildCustomIdentifierDll(
        string assemblyName,
        string typeNamespace,
        string typeName,
        string methodName = "Run",
        string fieldName = "_val",
        string? rawPatchNeedleAscii = null,
        byte[]? rawPatchReplacement = null)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        var ilEncoder = new MethodBodyStreamEncoder(il);

        AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        var fieldSig = new BlobBuilder();
        new BlobEncoder(fieldSig).FieldSignature().Int32();
        var methodSig = new BlobBuilder();
        new BlobEncoder(methodSig).MethodSignature(isInstanceMethod: false).Parameters(0, r => r.Void(), _ => { });
        int rva = ilEncoder.AddMethodBody(new InstructionEncoder(BuildSimpleVoidRetIl()));

        md.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Class,
            md.GetOrAddString(typeNamespace),
            md.GetOrAddString(typeName),
            objectRef,
            MetadataTokens.FieldDefinitionHandle(1),
            MetadataTokens.MethodDefinitionHandle(1));

        md.AddFieldDefinition(FieldAttributes.Public | FieldAttributes.Static, md.GetOrAddString(fieldName), md.GetOrAddBlob(fieldSig));
        md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, md.GetOrAddString(methodName), md.GetOrAddBlob(methodSig), rva, MetadataTokens.ParameterHandle(1));

        byte[] bytes = SerializeMetadataBuilder(md, il);
        if (rawPatchNeedleAscii != null && rawPatchReplacement != null)
        {
            byte[] needle = Encoding.ASCII.GetBytes(rawPatchNeedleAscii);
            if (needle.Length != rawPatchReplacement.Length)
                throw new ArgumentException("rawPatchNeedleAscii 与 rawPatchReplacement 字节长度必须相等。");
            int idx = bytes.AsSpan().IndexOf(needle);
            if (idx < 0)
                throw new InvalidOperationException("未在 PE 字节中定位到目标 ASCII 占位串。");
            rawPatchReplacement.CopyTo(bytes, idx);
        }

        return bytes;
    }

    /// <summary>构造畸形 <c>ManifestResource</c>（空资源目录 / 负偏移 / 偏移越界 / 长度头越界），不依赖内存加载签名。</summary>
    public static byte[] BuildCorruptResourceDll(string assemblyName, CorruptResourceMode mode)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("ResHolder"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        BlobBuilder? managedResources = null;
        switch (mode)
        {
            case CorruptResourceMode.EmptyDirectory:
                md.AddManifestResource(ManifestResourceAttributes.Public, md.GetOrAddString("ghost.bin"), default, offset: 0);
                break;

            case CorruptResourceMode.NegativeOffset:
                managedResources = new BlobBuilder();
                managedResources.WriteUInt32(4);
                managedResources.WriteBytes(new byte[] { 1, 2, 3, 4 });
                // AddManifestResource 接受 uint，此处写入 0xFFFFFF00（远超资源目录长度）验证高位/超界路径
                md.AddManifestResource(ManifestResourceAttributes.Public, md.GetOrAddString("neg.bin"), default, offset: 0xFFFFFF00u);
                break;

            case CorruptResourceMode.OffsetOutOfBounds:
                managedResources = new BlobBuilder();
                managedResources.WriteUInt32(4);
                managedResources.WriteBytes(new byte[] { 1, 2, 3, 4 });
                md.AddManifestResource(ManifestResourceAttributes.Public, md.GetOrAddString("oob.bin"), default, offset: 64);
                break;

            case CorruptResourceMode.LengthOutOfBounds:
                managedResources = new BlobBuilder();
                managedResources.WriteUInt32(99999);
                managedResources.WriteBytes(new byte[] { 1, 2, 3, 4 });
                md.AddManifestResource(ManifestResourceAttributes.Public, md.GetOrAddString("badlen.bin"), default, offset: 0);
                break;
        }

        return SerializeMetadataBuilder(md, il, managedResources);
    }

    /// <summary>构造含 <c>CorHeader</c> 但无 <c>Assembly</c> 表项（<c>!md.IsAssembly</c>）的托管 netmodule PE。</summary>
    public static byte[] BuildNetmoduleWithoutAssemblyDll()
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        md.AddModule(0, md.GetOrAddString("bare.netmodule"), md.GetOrAddGuid(Guid.NewGuid()), default, default);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>构造含 <c>CorHeader</c> 且 <c>Assembly.Name</c> 为空或纯空白的畸形托管 PE。</summary>
    public static byte[] BuildEmptyAssemblyNameDll(string blankName = "   ")
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        md.AddModule(0, md.GetOrAddString("blank.dll"), md.GetOrAddGuid(Guid.NewGuid()), default, default);
        md.AddAssembly(md.GetOrAddString(blankName), new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.Sha1);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>构造外层类嵌套链、基类继承链（或环）、或 <c>TypeSpecification</c> 签名嵌套链测试 PE。</summary>
    public static byte[] BuildDeepMetadataRecursionDll(string assemblyName, RecursionBombMode mode, int depth)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        switch (mode)
        {
            case RecursionBombMode.NestedClass:
            {
                TypeDefinitionHandle prev = md.AddTypeDefinition(
                    TypeAttributes.Public | TypeAttributes.Class,
                    md.GetOrAddString("DeepNs"),
                    md.GetOrAddString("N0"),
                    objectRef,
                    MetadataTokens.FieldDefinitionHandle(1),
                    MetadataTokens.MethodDefinitionHandle(1));

                for (int i = 1; i <= depth; i++)
                {
                    TypeDefinitionHandle cur = md.AddTypeDefinition(
                        TypeAttributes.NestedPublic | TypeAttributes.Class,
                        default,
                        md.GetOrAddString($"N{i}"),
                        objectRef,
                        MetadataTokens.FieldDefinitionHandle(1),
                        MetadataTokens.MethodDefinitionHandle(1));
                    md.AddNestedType(cur, prev);
                    prev = cur;
                }

                break;
            }

            case RecursionBombMode.BaseType:
            {
                EntityHandle prevBase = objectRef;
                for (int i = 0; i <= depth; i++)
                {
                    prevBase = md.AddTypeDefinition(
                        TypeAttributes.Public | TypeAttributes.Class,
                        md.GetOrAddString("DeepBaseNs"),
                        md.GetOrAddString($"B{i}"),
                        prevBase,
                        MetadataTokens.FieldDefinitionHandle(1),
                        MetadataTokens.MethodDefinitionHandle(1));
                }

                break;
            }

            case RecursionBombMode.BaseTypeCycle:
            {
                // Row 2 继承 Row 3，Row 3 继承 Row 2，构成基类环
                TypeDefinitionHandle row2 = MetadataTokens.TypeDefinitionHandle(2);
                TypeDefinitionHandle row3 = MetadataTokens.TypeDefinitionHandle(3);
                md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("CycleNs"), md.GetOrAddString("CycleA"), row3, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
                md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("CycleNs"), md.GetOrAddString("CycleB"), row2, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
                break;
            }

            case RecursionBombMode.TypeSpecification:
            {
                // Row 1: 简单 int32 TypeSpecification
                var firstBlob = new BlobBuilder();
                new BlobEncoder(firstBlob).TypeSpecificationSignature().Int32();
                TypeSpecificationHandle prevSpec = md.AddTypeSpecification(md.GetOrAddBlob(firstBlob));

                // 后续行使用 ELEMENT_TYPE_CMOD_OPT (0x20) + TypeSpecification 句柄 + ELEMENT_TYPE_I4 (0x08)
                // ECMA-335 SignatureDecoder 在解码修饰符句柄时传 allowTypeSpecifications=true，直接触发 IntegrityTypeNameProvider.GetTypeFromSpecification 深度递归
                for (int i = 1; i <= depth; i++)
                {
                    var specBlob = new BlobBuilder();
                    specBlob.WriteByte(0x20); // ELEMENT_TYPE_CMOD_OPT
                    specBlob.WriteCompressedInteger(CodedIndex.TypeDefOrRefOrSpec(prevSpec));
                    specBlob.WriteByte(0x08); // ELEMENT_TYPE_I4
                    prevSpec = md.AddTypeSpecification(md.GetOrAddBlob(specBlob));
                }

                break;
            }
        }

        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>构造含孤立 <c>MemberReference</c>（0 调用点）或孤立 <c>TypeReference: AssemblyBuilder</c> 的托管 PE。</summary>
    public static byte[] BuildUnreferencedMetadataDll(
        string assemblyName,
        bool addAssemblyLoadBytesMemberRef,
        bool addBareAssemblyBuilderTypeRef,
        bool addAesTypeRef)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        AssemblyReferenceHandle coreRef = AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("Shell"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        if (addAssemblyLoadBytesMemberRef)
        {
            TypeReferenceHandle asmRef = md.AddTypeReference(coreRef, md.GetOrAddString("System.Reflection"), md.GetOrAddString("Assembly"));
            var loadSig = new BlobBuilder();
            new BlobEncoder(loadSig).MethodSignature(isInstanceMethod: false).Parameters(
                1,
                ret => ret.Type().Type(asmRef, isValueType: false),
                p => p.AddParameter().Type().SZArray().Byte());
            md.AddMemberReference(asmRef, md.GetOrAddString("Load"), md.GetOrAddBlob(loadSig));
        }

        if (addBareAssemblyBuilderTypeRef)
        {
            md.AddTypeReference(coreRef, md.GetOrAddString("System.Reflection.Emit"), md.GetOrAddString("AssemblyBuilder"));
        }

        if (addAesTypeRef)
        {
            md.AddTypeReference(coreRef, md.GetOrAddString("System.Security.Cryptography"), md.GetOrAddString("Aes"));
        }

        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>构造引用指定外部类型（及可选方法成员、可选外部程序集名）的最小托管 PE，用于测试不依赖 NuGet 的编译/网络/游戏库引用场景。</summary>
    public static byte[] BuildExternalRefDll(
        string assemblyName,
        string refTypeNamespace,
        string refTypeName,
        string? refMethodName = null,
        string? extraAssemblyRefName = null,
        bool alsoAddSymCrypto = false)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        AssemblyReferenceHandle coreRef = AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);
        AssemblyReferenceHandle targetScope = coreRef;
        if (!string.IsNullOrEmpty(extraAssemblyRefName))
        {
            targetScope = md.AddAssemblyReference(
                md.GetOrAddString(extraAssemblyRefName),
                new Version(1, 0, 0, 0),
                default,
                default,
                default,
                default);
        }

        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("RefHolder"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        TypeReferenceHandle tr = md.AddTypeReference(targetScope, md.GetOrAddString(refTypeNamespace), md.GetOrAddString(refTypeName));
        if (!string.IsNullOrEmpty(refMethodName))
        {
            var sig = new BlobBuilder();
            new BlobEncoder(sig).MethodSignature(isInstanceMethod: false).Parameters(0, r => r.Void(), _ => { });
            md.AddMemberReference(tr, md.GetOrAddString(refMethodName), md.GetOrAddBlob(sig));
        }

        if (alsoAddSymCrypto)
        {
            TypeReferenceHandle aesRef = md.AddTypeReference(coreRef, md.GetOrAddString("System.Security.Cryptography"), md.GetOrAddString("Aes"));
            var sig = new BlobBuilder();
            new BlobEncoder(sig).MethodSignature(isInstanceMethod: false).Parameters(0, r => r.Void(), _ => { });
            md.AddMemberReference(aesRef, md.GetOrAddString("CreateDecryptor"), md.GetOrAddBlob(sig));
        }

        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>对合法托管 PE 的第 0 个节头执行原地补丁：追加 RWX 标志或覆写 8 字节节名（测试规则 ②）。</summary>
    public static byte[] PatchManagedPeFirstSection(
        byte[] peBytes,
        string? newSectionName = null,
        byte[]? rawSectionNameBytes = null,
        SectionCharacteristics addCharacteristics = 0)
    {
        byte[] copy = (byte[])peBytes.Clone();
        int peOffset = BinaryPrimitives.ReadInt32LittleEndian(copy.AsSpan(0x3C, 4));
        ushort optSize = BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(peOffset + 20, 2));
        int sectionTableOffset = peOffset + 24 + optSize;

        if (rawSectionNameBytes != null)
        {
            Array.Clear(copy, sectionTableOffset, 8);
            Array.Copy(rawSectionNameBytes, 0, copy, sectionTableOffset, Math.Min(8, rawSectionNameBytes.Length));
        }
        else if (newSectionName != null)
        {
            Array.Clear(copy, sectionTableOffset, 8);
            byte[] nameBytes = Encoding.ASCII.GetBytes(newSectionName);
            Array.Copy(nameBytes, 0, copy, sectionTableOffset, Math.Min(8, nameBytes.Length));
        }

        if (addCharacteristics != 0)
        {
            uint existing = BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(sectionTableOffset + 36, 4));
            BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(sectionTableOffset + 36, 4), existing | (uint)addCharacteristics);
        }

        return copy;
    }

    /// <summary>清除托管 PE 的 <see cref="CorFlags.ILOnly"/> 标志位以构造混合模式样本（测试规则 ⑦）。</summary>
    public static byte[] PatchClearIlOnlyFlag(byte[] peBytes)
    {
        byte[] copy = (byte[])peBytes.Clone();
        int corHeaderOffset;
        using (var ms = new MemoryStream(copy, writable: false))
        using (var reader = new PEReader(ms, PEStreamOptions.LeaveOpen))
        {
            corHeaderOffset = reader.PEHeaders.CorHeaderStartOffset;
        }

        // CorHeader + 16 = Flags (uint32)
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(corHeaderOffset + 16, 4));
        flags &= ~(uint)CorFlags.ILOnly;
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(corHeaderOffset + 16, 4), flags);
        return copy;
    }

    /// <summary>构造含无效方法体 RVA（触发 <c>GetMethodBody</c> 异常）或损坏自定义特性 Blob 的最小托管 PE。</summary>
    public static byte[] BuildBadMethodRvaOrAttrDll(string assemblyName, bool badMethodRva, bool badCustomAttrBlob)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        AssemblyReferenceHandle coreRef = AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        var voidSig = new BlobBuilder();
        new BlobEncoder(voidSig).MethodSignature(isInstanceMethod: false).Parameters(0, r => r.Void(), _ => { });
        BlobHandle voidSigHandle = md.GetOrAddBlob(voidSig);

        TypeDefinitionHandle typeHandle = md.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Class,
            md.GetOrAddString("TestMod"),
            md.GetOrAddString("CorruptTarget"),
            objectRef,
            MetadataTokens.FieldDefinitionHandle(1),
            MetadataTokens.MethodDefinitionHandle(1));

        MethodDefinitionHandle mh = md.AddMethodDefinition(
            MethodAttributes.Public | MethodAttributes.Static,
            MethodImplAttributes.IL,
            md.GetOrAddString("Broken"),
            voidSigHandle,
            bodyOffset: badMethodRva ? 0x007FFFF0 : -1,
            MetadataTokens.ParameterHandle(1));

        if (badCustomAttrBlob)
        {
            // 非法的特性 Blob 序言（0xDEAD 而非 0x0001）
            TypeReferenceHandle attrRef = md.AddTypeReference(coreRef, md.GetOrAddString("System"), md.GetOrAddString("ObsoleteAttribute"));
            var ctorSig = new BlobBuilder();
            new BlobEncoder(ctorSig).MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Void(), _ => { });
            MemberReferenceHandle attrCtor = md.AddMemberReference(attrRef, md.GetOrAddString(".ctor"), md.GetOrAddBlob(ctorSig));
            var badBlob = new BlobBuilder();
            badBlob.WriteUInt16(0xDEAD);
            md.AddCustomAttribute(typeHandle, attrCtor, md.GetOrAddBlob(badBlob));
        }

        _ = mh;
        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>签名损坏或越界元数据测试模式。</summary>
    public enum CorruptMetadataCase
    {
        EmptyMemberRefSig,
        TruncatedCustomAttrCtorMemberRefSig,
        CustomAttrCtorPointsToFieldRef,
        CorruptFieldDefSig,
        CorruptMethodSpecSig,
        CorruptCalliStandAloneSig,
        OutOfBoundsBaseTypeHandle,
        TypeRefResolutionCycle,
    }

    /// <summary>构造带损坏 MemberRef/FieldDef/MethodSpec/calli 签名或越界 BaseType/TypeRef 环的托管 PE。</summary>
    public static byte[] BuildCorruptMetadataCaseDll(string assemblyName, CorruptMetadataCase mode)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        AssemblyReferenceHandle coreRef = AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        switch (mode)
        {
            case CorruptMetadataCase.EmptyMemberRefSig:
            case CorruptMetadataCase.TruncatedCustomAttrCtorMemberRefSig:
            case CorruptMetadataCase.CustomAttrCtorPointsToFieldRef:
            {
                TypeDefinitionHandle t = md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("AttrHost"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
                TypeReferenceHandle attrRef = md.AddTypeReference(coreRef, md.GetOrAddString("System"), md.GetOrAddString("ObsoleteAttribute"));
                byte[] badSig = mode switch
                {
                    CorruptMetadataCase.EmptyMemberRefSig => [],
                    CorruptMetadataCase.TruncatedCustomAttrCtorMemberRefSig => [0x20, 0x05, 0x01],
                    _ => [0x06, 0x08], // FIELD signature (int32)
                };
                MemberReferenceHandle ctor = md.AddMemberReference(attrRef, md.GetOrAddString(".ctor"), md.GetOrAddBlob(badSig));
                var val = new BlobBuilder();
                val.WriteUInt16(0x0001);
                val.WriteUInt16(0x0000);
                md.AddCustomAttribute(t, ctor, md.GetOrAddBlob(val));
                break;
            }

            case CorruptMetadataCase.CorruptFieldDefSig:
            {
                md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("FieldHost"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
                md.AddFieldDefinition(FieldAttributes.Public | FieldAttributes.Static, md.GetOrAddString("BadField"), md.GetOrAddBlob(new byte[] { 0x06, 0xFF }));
                break;
            }

            case CorruptMetadataCase.CorruptMethodSpecSig:
            {
                var ms = new MethodBodyStreamEncoder(il);
                var body = new BlobBuilder();
                var enc = new InstructionEncoder(body);
                enc.OpCode(ILOpCode.Ret);
                int rva = ms.AddMethodBody(enc);
                var mSig = new BlobBuilder();
                new BlobEncoder(mSig).MethodSignature(genericParameterCount: 1, isInstanceMethod: false).Parameters(0, r => r.Void(), _ => { });
                md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("SpecHost"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
                MethodDefinitionHandle mh = md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, md.GetOrAddString("Gen"), md.GetOrAddBlob(mSig), rva, MetadataTokens.ParameterHandle(1));
                md.AddMethodSpecification(mh, md.GetOrAddBlob(new byte[] { 0x0A, 0x05 }));
                break;
            }

            case CorruptMetadataCase.CorruptCalliStandAloneSig:
            {
                StandaloneSignatureHandle badSig = md.AddStandaloneSignature(md.GetOrAddBlob(new byte[] { 0x00, 0x05, 0x01 }));
                var ms = new MethodBodyStreamEncoder(il);
                var body = new BlobBuilder();
                var enc = new InstructionEncoder(body);
                enc.OpCode(ILOpCode.Ldc_i4_0);
                enc.OpCode(ILOpCode.Conv_i);
                enc.OpCode(ILOpCode.Calli);
                enc.Token(badSig);
                enc.OpCode(ILOpCode.Ret);
                int rva = ms.AddMethodBody(enc);
                var mSig = new BlobBuilder();
                new BlobEncoder(mSig).MethodSignature(isInstanceMethod: false).Parameters(0, r => r.Void(), _ => { });
                md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("CalliHost"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
                md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, md.GetOrAddString("Invoke"), md.GetOrAddBlob(mSig), rva, MetadataTokens.ParameterHandle(1));
                break;
            }

            case CorruptMetadataCase.OutOfBoundsBaseTypeHandle:
            {
                md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("OobBase"), MetadataTokens.TypeDefinitionHandle(99), MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
                break;
            }

            case CorruptMetadataCase.TypeRefResolutionCycle:
            {
                md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("TestMod"), md.GetOrAddString("Holder"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
                // Row 1 为 System.Object；Row 2 -> Row 3，Row 3 -> Row 2 构成 TypeRef 环
                md.AddTypeReference(MetadataTokens.TypeReferenceHandle(3), default, md.GetOrAddString("CycleA"));
                md.AddTypeReference(MetadataTokens.TypeReferenceHandle(2), default, md.GetOrAddString("CycleB"));
                break;
            }
        }

        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>构造规则 ⑨.1 绕过对抗样本：Harmony 合法调 Assembly.Load(byte[])，同程序集再带未调用 AppDomain.Load(byte[]) 或业务类 jmp Assembly.Load(byte[]) + Aes。</summary>
    public static byte[] BuildMemoryLoadAttributionBypassDll(string assemblyName, bool useJmpInsteadOfUncalledTarget)
    {
        var md = new MetadataBuilder();
        var il = new BlobBuilder();
        AssemblyReferenceHandle coreRef = AddMinimalAssemblyAndCoreRef(md, assemblyName, out EntityHandle objectRef);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        TypeReferenceHandle asmRef = md.AddTypeReference(coreRef, md.GetOrAddString("System.Reflection"), md.GetOrAddString("Assembly"));
        md.AddTypeReference(coreRef, md.GetOrAddString("System.Security.Cryptography"), md.GetOrAddString("Aes"));

        var asmLoadSig = new BlobBuilder();
        new BlobEncoder(asmLoadSig).MethodSignature(isInstanceMethod: false).Parameters(
            1,
            r => r.Type().Type(asmRef, isValueType: false),
            p => p.AddParameter().Type().SZArray().Byte());
        MemberReferenceHandle asmLoadMr = md.AddMemberReference(asmRef, md.GetOrAddString("Load"), md.GetOrAddBlob(asmLoadSig));

        var ms = new MethodBodyStreamEncoder(il);
        var harmonyBody = new BlobBuilder();
        var hEnc = new InstructionEncoder(harmonyBody);
        hEnc.OpCode(ILOpCode.Ldnull);
        hEnc.Call(asmLoadMr);
        hEnc.OpCode(ILOpCode.Pop);
        hEnc.OpCode(ILOpCode.Ret);
        int rvaHarmony = ms.AddMethodBody(hEnc);

        var voidSig = new BlobBuilder();
        new BlobEncoder(voidSig).MethodSignature(isInstanceMethod: false).Parameters(0, r => r.Void(), _ => { });
        BlobHandle voidSigHandle = md.GetOrAddBlob(voidSig);

        md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("MonoMod.Utils"), md.GetOrAddString("ReflectionHelper"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, md.GetOrAddString("Load"), voidSigHandle, rvaHarmony, MetadataTokens.ParameterHandle(1));

        if (useJmpInsteadOfUncalledTarget)
        {
            var jmpBody = new BlobBuilder();
            var jEnc = new InstructionEncoder(jmpBody);
            jEnc.OpCode(ILOpCode.Jmp);
            jEnc.Token(asmLoadMr);
            int rvaJmp = ms.AddMethodBody(jEnc);

            md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, md.GetOrAddString("Evil"), md.GetOrAddString("Sneaky"), objectRef, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(2));
            md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, md.GetOrAddString("JumpLoad"), md.GetOrAddBlob(asmLoadSig), rvaJmp, MetadataTokens.ParameterHandle(1));
        }
        else
        {
            TypeReferenceHandle appDomRef = md.AddTypeReference(coreRef, md.GetOrAddString("System"), md.GetOrAddString("AppDomain"));
            var adLoadSig = new BlobBuilder();
            new BlobEncoder(adLoadSig).MethodSignature(isInstanceMethod: true).Parameters(
                1,
                r => r.Type().Type(asmRef, isValueType: false),
                p => p.AddParameter().Type().SZArray().Byte());
            md.AddMemberReference(appDomRef, md.GetOrAddString("Load"), md.GetOrAddBlob(adLoadSig));
        }

        return SerializeMetadataBuilder(md, il);
    }

    /// <summary>构造无 CLR 头的最小原生 PE32+（x64）字节流，并写入指定节名列表（用于测试规则 ⑩ 与 MinGW/Burst 原生零误报）。</summary>
    public static byte[] BuildMinimalNativePe(params string[] sectionNames)
    {
        string[] names = sectionNames.Length > 0 ? sectionNames : [".text"];
        const int peOffset = 0x80;
        const int coffSize = 20;
        const int optSize = 240; // PE32+ standard + Windows + 16 data directories
        int sectionTableOffset = peOffset + 4 + coffSize + optSize;
        int headersEnd = sectionTableOffset + names.Length * 40;
        int fileAlign = 0x200;
        int sizeOfHeaders = ((headersEnd + fileAlign - 1) / fileAlign) * fileAlign;
        int totalSize = sizeOfHeaders + names.Length * fileAlign;
        byte[] pe = new byte[totalSize];

        // DOS Header
        pe[0] = (byte)'M';
        pe[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(pe.AsSpan(0x3C, 4), peOffset);

        // PE Signature
        pe[peOffset] = (byte)'P';
        pe[peOffset + 1] = (byte)'E';

        // COFF Header
        int coff = peOffset + 4;
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(coff, 2), 0x8664); // AMD64
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(coff + 2, 2), (ushort)names.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(coff + 16, 2), optSize);
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(coff + 18, 2), 0x2022); // Executable | LargeAddressAware | Dll

        // Optional Header (PE32+)
        int opt = coff + coffSize;
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(opt, 2), 0x020B); // PE32+
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(opt + 32, 4), 0x1000); // SectionAlignment
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(opt + 36, 4), (uint)fileAlign); // FileAlignment
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(opt + 56, 4), (uint)((names.Length + 1) * 0x1000)); // SizeOfImage
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(opt + 60, 4), (uint)sizeOfHeaders); // SizeOfHeaders
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(opt + 68, 2), 3); // Windows CUI
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(opt + 108, 4), 16); // NumberOfRvaAndSizes (CLI Dir #14 = 0)

        // Section Headers
        for (int i = 0; i < names.Length; i++)
        {
            int sh = sectionTableOffset + i * 40;
            byte[] nBytes = Encoding.ASCII.GetBytes(names[i]);
            Array.Copy(nBytes, 0, pe, sh, Math.Min(8, nBytes.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(sh + 8, 4), (uint)fileAlign); // VirtualSize
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(sh + 12, 4), (uint)((i + 1) * 0x1000)); // VirtualAddress
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(sh + 16, 4), (uint)fileAlign); // SizeOfRawData
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(sh + 20, 4), (uint)(sizeOfHeaders + i * fileAlign)); // PointerToRawData
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(sh + 36, 4), 0x60000020); // Code | Execute | Read
        }

        return pe;
    }

    private static AssemblyReferenceHandle AddMinimalAssemblyAndCoreRef(
        MetadataBuilder md,
        string assemblyName,
        out EntityHandle objectTypeRef)
    {
        md.AddModule(0, md.GetOrAddString(assemblyName + ".dll"), md.GetOrAddGuid(Guid.NewGuid()), default, default);
        md.AddAssembly(md.GetOrAddString(assemblyName), new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.Sha1);
        AssemblyReferenceHandle coreRef = md.AddAssemblyReference(
            md.GetOrAddString("System.Runtime"),
            new Version(8, 0, 0, 0),
            default,
            md.GetOrAddBlob(new byte[] { 0xB0, 0x3F, 0x5F, 0x7F, 0x11, 0xD5, 0x0A, 0x3A }),
            default,
            default);
        objectTypeRef = md.AddTypeReference(coreRef, md.GetOrAddString("System"), md.GetOrAddString("Object"));
        return coreRef;
    }

    private static BlobBuilder BuildSimpleVoidRetIl()
    {
        var b = new BlobBuilder();
        new InstructionEncoder(b).OpCode(ILOpCode.Ret);
        return b;
    }

    private static BlobBuilder BuildSimpleIntRetIl()
    {
        var b = new BlobBuilder();
        var enc = new InstructionEncoder(b);
        enc.OpCode(ILOpCode.Ldc_i4_0);
        enc.OpCode(ILOpCode.Ret);
        return b;
    }

    private static BlobBuilder BuildSimpleNullRetIl()
    {
        var b = new BlobBuilder();
        var enc = new InstructionEncoder(b);
        enc.OpCode(ILOpCode.Ldnull);
        enc.OpCode(ILOpCode.Ret);
        return b;
    }

    private static byte[] SerializeMetadataBuilder(MetadataBuilder md, BlobBuilder ilStream, BlobBuilder? managedResources = null)
    {
        var peBuilder = new ManagedPEBuilder(
            PEHeaderBuilder.CreateLibraryHeader(),
            new MetadataRootBuilder(md),
            ilStream,
            managedResources: managedResources);

        var peBlob = new BlobBuilder();
        peBuilder.Serialize(peBlob);
        return peBlob.ToArray();
    }

    private static StubEnvironment CreateStubEnvironment()
    {
        var alc = new AssemblyLoadContext("ConflictScannerStubs", isCollectible: false);

        // === 1. 构建 Unity.Entities 桩程序集 ===
        var uePab = new PersistedAssemblyBuilder(new AssemblyName("Unity.Entities") { Version = new Version(1, 0, 0, 0) }, typeof(object).Assembly);
        ModuleBuilder ueMod = uePab.DefineDynamicModule("Unity.Entities.dll");

        TypeBuilder csbTb = ueMod.DefineType("Unity.Entities.ComponentSystemBase", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Class);
        csbTb.DefineDefaultConstructor(MethodAttributes.Family | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName);
        PropertyBuilder enabledPropBuilder = csbTb.DefineProperty("Enabled", PropertyAttributes.None, typeof(bool), Type.EmptyTypes);
        MethodBuilder getEnabled = csbTb.DefineMethod("get_Enabled", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(bool), Type.EmptyTypes);
        ILGenerator getIl = getEnabled.GetILGenerator();
        getIl.Emit(OpCodes.Ldc_I4_1);
        getIl.Emit(OpCodes.Ret);
        MethodBuilder setEnabled = csbTb.DefineMethod("set_Enabled", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(void), [typeof(bool)]);
        setEnabled.GetILGenerator().Emit(OpCodes.Ret);
        enabledPropBuilder.SetGetMethod(getEnabled);
        enabledPropBuilder.SetSetMethod(setEnabled);

        MethodBuilder onCreateVirt = csbTb.DefineMethod("OnCreate", MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.HideBySig | MethodAttributes.NewSlot, typeof(void), Type.EmptyTypes);
        onCreateVirt.GetILGenerator().Emit(OpCodes.Ret);
        MethodBuilder onUpdateVirt = csbTb.DefineMethod("OnUpdate", MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.HideBySig | MethodAttributes.NewSlot, typeof(void), Type.EmptyTypes);
        onUpdateVirt.GetILGenerator().Emit(OpCodes.Ret);

        Type csbCreated = csbTb.CreateType();

        TypeBuilder worldTb = ueMod.DefineType("Unity.Entities.World", TypeAttributes.Public | TypeAttributes.Class);
        worldTb.DefineDefaultConstructor(MethodAttributes.Public);
        MethodBuilder getOrCreateMb = worldTb.DefineMethod("GetOrCreateSystemManaged", MethodAttributes.Public, CallingConventions.Standard);
        GenericTypeParameterBuilder[] gp1 = getOrCreateMb.DefineGenericParameters("T");
        gp1[0].SetBaseTypeConstraint(csbCreated);
        getOrCreateMb.SetReturnType(gp1[0]);
        getOrCreateMb.SetParameters(Type.EmptyTypes);
        ILGenerator gocIl = getOrCreateMb.GetILGenerator();
        LocalBuilder locDefault1 = gocIl.DeclareLocal(gp1[0]);
        gocIl.Emit(OpCodes.Ldloca_S, locDefault1);
        gocIl.Emit(OpCodes.Initobj, gp1[0]);
        gocIl.Emit(OpCodes.Ldloc_0);
        gocIl.Emit(OpCodes.Ret);

        MethodBuilder getExistingMb = worldTb.DefineMethod("GetExistingSystemManaged", MethodAttributes.Public, CallingConventions.Standard);
        GenericTypeParameterBuilder[] gp2 = getExistingMb.DefineGenericParameters("T");
        gp2[0].SetBaseTypeConstraint(csbCreated);
        getExistingMb.SetReturnType(gp2[0]);
        getExistingMb.SetParameters(Type.EmptyTypes);
        ILGenerator gexIl = getExistingMb.GetILGenerator();
        LocalBuilder locDefault2 = gexIl.DeclareLocal(gp2[0]);
        gexIl.Emit(OpCodes.Ldloca_S, locDefault2);
        gexIl.Emit(OpCodes.Initobj, gp2[0]);
        gexIl.Emit(OpCodes.Ldloc_0);
        gexIl.Emit(OpCodes.Ret);

        worldTb.CreateType();

        byte[] ueBytes = EmitDllBytes(uePab);
        Assembly ueAsm = alc.LoadFromStream(new MemoryStream(ueBytes));
        Type csbType = ueAsm.GetType("Unity.Entities.ComponentSystemBase")!;
        Type worldType = ueAsm.GetType("Unity.Entities.World")!;

        // === 2. 构建 Game 桩程序集 ===
        var gamePab = new PersistedAssemblyBuilder(new AssemblyName("Game") { Version = new Version(1, 0, 0, 0) }, typeof(object).Assembly);
        ModuleBuilder gameMod = gamePab.DefineDynamicModule("Game.dll");

        EnumBuilder phaseEnum = gameMod.DefineEnum("Game.SystemUpdatePhase", TypeAttributes.Public, typeof(int));
        phaseEnum.DefineLiteral("Modification5", 8);
        phaseEnum.DefineLiteral("GameSimulation", 12);
        Type phaseCreated = phaseEnum.CreateTypeInfo();

        TypeBuilder updateSysTb = gameMod.DefineType("Game.UpdateSystem", TypeAttributes.Public | TypeAttributes.Class);
        updateSysTb.DefineDefaultConstructor(MethodAttributes.Public);
        MethodBuilder updateAfter2Mb = updateSysTb.DefineMethod("UpdateAfter", MethodAttributes.Public, CallingConventions.Standard);
        updateAfter2Mb.DefineGenericParameters("TSystem", "TOther");
        updateAfter2Mb.SetReturnType(typeof(void));
        updateAfter2Mb.SetParameters([phaseCreated]);
        updateAfter2Mb.GetILGenerator().Emit(OpCodes.Ret);
        Type updateSysCreated = updateSysTb.CreateType();

        TypeBuilder imodTb = gameMod.DefineType("Game.Modding.IMod", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        imodTb.DefineMethod("OnLoad", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, typeof(void), [updateSysCreated]);
        imodTb.DefineMethod("OnDispose", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, typeof(void), Type.EmptyTypes);
        imodTb.CreateType();

        TypeBuilder gsbTb = gameMod.DefineType("Game.GameSystemBase", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Class, csbType);
        gsbTb.DefineDefaultConstructor(MethodAttributes.Family | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName);
        Type gsbCreated = gsbTb.CreateType();

        static Type DefineSimpleSystem(ModuleBuilder mod, string fullName, Type baseType, bool addGetData = false)
        {
            TypeBuilder tb = mod.DefineType(fullName, TypeAttributes.Public | TypeAttributes.Class, baseType);
            tb.DefineDefaultConstructor(MethodAttributes.Public);
            if (addGetData)
            {
                MethodBuilder gd = tb.DefineMethod("GetData", MethodAttributes.Public, typeof(int), [typeof(bool)]);
                ILGenerator il = gd.GetILGenerator();
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ret);
            }

            return tb.CreateType();
        }

        DefineSimpleSystem(gameMod, "Game.Simulation.LandValueSystem", gsbCreated, addGetData: true);
        TypeBuilder natResTb = gameMod.DefineType("Game.Simulation.NaturalResourceSystem", TypeAttributes.Public | TypeAttributes.Class, gsbCreated);
        natResTb.DefineDefaultConstructor(MethodAttributes.Public);
        natResTb.DefineMethod("AddWriter", MethodAttributes.Public, typeof(void), [typeof(int)]).GetILGenerator().Emit(OpCodes.Ret);
        natResTb.CreateType();
        DefineSimpleSystem(gameMod, "Game.Simulation.UpdateGroupSystem", gsbCreated);
        DefineSimpleSystem(gameMod, "Game.Simulation.RentAdjustSystem", gsbCreated);
        DefineSimpleSystem(gameMod, "Game.Simulation.HouseholdFindPropertySystem", gsbCreated);
        DefineSimpleSystem(gameMod, "Game.Simulation.ServiceCoverageSystem", gsbCreated);

        // WaterSystem 带 WaterSimSpeed 读写属性（原版为自动属性，外部写入编译为 set_WaterSimSpeed 调用）
        TypeBuilder waterTb = gameMod.DefineType("Game.Simulation.WaterSystem", TypeAttributes.Public | TypeAttributes.Class, gsbCreated);
        waterTb.DefineDefaultConstructor(MethodAttributes.Public);
        PropertyBuilder simSpeedProp = waterTb.DefineProperty("WaterSimSpeed", PropertyAttributes.None, typeof(int), Type.EmptyTypes);
        MethodBuilder getSimSpeed = waterTb.DefineMethod("get_WaterSimSpeed", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(int), Type.EmptyTypes);
        ILGenerator getSimSpeedIl = getSimSpeed.GetILGenerator();
        getSimSpeedIl.Emit(OpCodes.Ldc_I4_1);
        getSimSpeedIl.Emit(OpCodes.Ret);
        MethodBuilder setSimSpeed = waterTb.DefineMethod("set_WaterSimSpeed", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(void), [typeof(int)]);
        setSimSpeed.GetILGenerator().Emit(OpCodes.Ret);
        simSpeedProp.SetGetMethod(getSimSpeed);
        simSpeedProp.SetSetMethod(setSimSpeed);
        waterTb.CreateType();

        DefineSimpleSystem(gameMod, "Game.Simulation.TerrainSystem", gsbCreated);
        DefineSimpleSystem(gameMod, "Game.Simulation.PathfindSetupSystem", gsbCreated);
        DefineSimpleSystem(gameMod, "Game.Simulation.BuildingPollutionAddSystem", gsbCreated);
        DefineSimpleSystem(gameMod, "Game.Tools.AreaToolSystem", gsbCreated);

        TypeBuilder carNavTb = gameMod.DefineType("Game.Simulation.CarNavigationSystem", TypeAttributes.Public | TypeAttributes.Class, gsbCreated);
        carNavTb.DefineDefaultConstructor(MethodAttributes.Public);
        TypeBuilder actionsTb = carNavTb.DefineNestedType("Actions", TypeAttributes.NestedPublic | TypeAttributes.Class, gsbCreated);
        actionsTb.DefineDefaultConstructor(MethodAttributes.Public);
        actionsTb.CreateType();
        carNavTb.CreateType();

        // RealisticPathFinding 停用的 4 个原版系统（居民 AI 组 2 个、消费采购组 2 个）
        TypeBuilder residentAiTb = gameMod.DefineType("Game.Simulation.ResidentAISystem", TypeAttributes.Public | TypeAttributes.Class, gsbCreated);
        residentAiTb.DefineDefaultConstructor(MethodAttributes.Public);
        TypeBuilder residentActionsTb = residentAiTb.DefineNestedType("Actions", TypeAttributes.NestedPublic | TypeAttributes.Class, gsbCreated);
        residentActionsTb.DefineDefaultConstructor(MethodAttributes.Public);
        residentActionsTb.CreateType();
        residentAiTb.CreateType();
        DefineSimpleSystem(gameMod, "Game.Simulation.TripNeededSystem", gsbCreated);
        DefineSimpleSystem(gameMod, "Game.Simulation.ResourceBuyerSystem", gsbCreated);

        TypeBuilder gmTb = gameMod.DefineType("Game.SceneFlow.GameManager", TypeAttributes.Public | TypeAttributes.Class);
        gmTb.DefineDefaultConstructor(MethodAttributes.Public);
        gmTb.DefineMethod("Load", MethodAttributes.Public, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
        gmTb.CreateType();

        byte[] gameBytes = EmitDllBytes(gamePab);
        Assembly gameAsm = alc.LoadFromStream(new MemoryStream(gameBytes));

        // === 3. 构建 0Harmony 桩程序集 ===
        var harmPab = new PersistedAssemblyBuilder(new AssemblyName("0Harmony") { Version = new Version(2, 2, 2, 0) }, typeof(object).Assembly);
        ModuleBuilder harmMod = harmPab.DefineDynamicModule("0Harmony.dll");

        EnumBuilder mtEnum = harmMod.DefineEnum("HarmonyLib.MethodType", TypeAttributes.Public, typeof(int));
        mtEnum.DefineLiteral("Normal", 0);
        mtEnum.DefineLiteral("Getter", 1);
        mtEnum.DefineLiteral("Setter", 2);
        Type mtCreated = mtEnum.CreateTypeInfo();

        TypeBuilder harmonyTb = harmMod.DefineType("HarmonyLib.Harmony", TypeAttributes.Public | TypeAttributes.Class);
        harmonyTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        harmonyTb.DefineMethod("UnpatchAll", MethodAttributes.Public, typeof(void), [typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        harmonyTb.DefineMethod("Patch", MethodAttributes.Public, typeof(MethodInfo), [typeof(MethodBase)]).GetILGenerator().Emit(OpCodes.Ldnull);
        // 补上 Ret
        TypeBuilder patchAttrTb = harmMod.DefineType("HarmonyLib.HarmonyPatch", TypeAttributes.Public | TypeAttributes.Class, typeof(Attribute));
        patchAttrTb.DefineDefaultConstructor(MethodAttributes.Public);
        patchAttrTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(Type)]).GetILGenerator().Emit(OpCodes.Ret);
        patchAttrTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        patchAttrTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(Type), typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        patchAttrTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(Type), typeof(string), mtCreated]).GetILGenerator().Emit(OpCodes.Ret);
        patchAttrTb.CreateType();

        static void DefineMarkerAttr(ModuleBuilder mod, string name)
        {
            TypeBuilder tb = mod.DefineType(name, TypeAttributes.Public | TypeAttributes.Class, typeof(Attribute));
            tb.DefineDefaultConstructor(MethodAttributes.Public);
            tb.CreateType();
        }

        DefineMarkerAttr(harmMod, "HarmonyLib.HarmonyPrefix");
        DefineMarkerAttr(harmMod, "HarmonyLib.HarmonyPostfix");
        DefineMarkerAttr(harmMod, "HarmonyLib.HarmonyTranspiler");
        DefineMarkerAttr(harmMod, "HarmonyLib.HarmonyTargetMethod");

        // 修正 Harmony.Patch 的 Ret 指令并创建类型
        TypeBuilder harmonyTb2 = harmMod.DefineType("HarmonyLib.Harmony2Unused", TypeAttributes.NotPublic);
        harmonyTb2.CreateType();

        // 重新单独定义干净的 HarmonyLib.Harmony：刚才 Patch 少了 Ret，改为干净构建一次
        var harmPabClean = new PersistedAssemblyBuilder(new AssemblyName("0Harmony") { Version = new Version(2, 2, 2, 0) }, typeof(object).Assembly);
        ModuleBuilder hm = harmPabClean.DefineDynamicModule("0Harmony.dll");

        EnumBuilder mtClean = hm.DefineEnum("HarmonyLib.MethodType", TypeAttributes.Public, typeof(int));
        mtClean.DefineLiteral("Normal", 0);
        mtClean.DefineLiteral("Getter", 1);
        mtClean.DefineLiteral("Setter", 2);
        Type mtCleanType = mtClean.CreateTypeInfo();

        TypeBuilder hTb = hm.DefineType("HarmonyLib.Harmony", TypeAttributes.Public | TypeAttributes.Class);
        hTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        hTb.DefineMethod("UnpatchAll", MethodAttributes.Public, typeof(void), [typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        MethodBuilder patchMb = hTb.DefineMethod("Patch", MethodAttributes.Public, typeof(MethodInfo), [typeof(MethodBase)]);
        ILGenerator patchIl = patchMb.GetILGenerator();
        patchIl.Emit(OpCodes.Ldnull);
        patchIl.Emit(OpCodes.Ret);
        hTb.CreateType();

        TypeBuilder hpTb = hm.DefineType("HarmonyLib.HarmonyPatch", TypeAttributes.Public | TypeAttributes.Class, typeof(Attribute));
        hpTb.DefineDefaultConstructor(MethodAttributes.Public);
        hpTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(Type)]).GetILGenerator().Emit(OpCodes.Ret);
        hpTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        hpTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(Type), typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        hpTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string), typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        hpTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(Type), typeof(string), mtCleanType]).GetILGenerator().Emit(OpCodes.Ret);
        hpTb.CreateType();

        TypeBuilder atTb = hm.DefineType("HarmonyLib.AccessTools", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class);
        MethodBuilder atMethodMb = atTb.DefineMethod("Method", MethodAttributes.Public | MethodAttributes.Static, typeof(MethodInfo), [typeof(Type), typeof(string)]);
        ILGenerator atIl = atMethodMb.GetILGenerator();
        atIl.Emit(OpCodes.Ldnull);
        atIl.Emit(OpCodes.Ret);
        atTb.CreateType();

        DefineMarkerAttr(hm, "HarmonyLib.HarmonyPrefix");
        DefineMarkerAttr(hm, "HarmonyLib.HarmonyPostfix");
        DefineMarkerAttr(hm, "HarmonyLib.HarmonyTranspiler");
        DefineMarkerAttr(hm, "HarmonyLib.HarmonyTargetMethod");

        byte[] harmBytes = EmitDllBytes(harmPabClean);
        Assembly harmAsm = alc.LoadFromStream(new MemoryStream(harmBytes));

        Type landValueType = gameAsm.GetType("Game.Simulation.LandValueSystem")!;
        Type natResType = gameAsm.GetType("Game.Simulation.NaturalResourceSystem")!;
        Type waterSystemType = gameAsm.GetType("Game.Simulation.WaterSystem")!;
        Type updateSysRuntime = gameAsm.GetType("Game.UpdateSystem")!;
        Type harmonyType = harmAsm.GetType("HarmonyLib.Harmony")!;
        Type hpAttrType = harmAsm.GetType("HarmonyLib.HarmonyPatch")!;
        Type mtEnumType = harmAsm.GetType("HarmonyLib.MethodType")!;

        return new StubEnvironment(
            alc,
            ueAsm,
            gameAsm,
            harmAsm,
            ueBytes,
            gameBytes,
            harmBytes,
            csbType,
            csbType.GetProperty("Enabled")!,
            worldType,
            worldType.GetMethod("GetOrCreateSystemManaged")!,
            worldType.GetMethod("GetExistingSystemManaged")!,
            gameAsm.GetType("Game.Modding.IMod")!,
            gameAsm.GetType("Game.GameSystemBase")!,
            landValueType,
            natResType,
            gameAsm.GetType("Game.Simulation.UpdateGroupSystem")!,
            gameAsm.GetType("Game.SystemUpdatePhase")!,
            updateSysRuntime.GetMethod("UpdateAfter")!,
            natResType.GetMethod("AddWriter")!,
            gameAsm.GetType("Game.Simulation.RentAdjustSystem")!,
            gameAsm.GetType("Game.Simulation.HouseholdFindPropertySystem")!,
            gameAsm.GetType("Game.Simulation.ServiceCoverageSystem")!,
            waterSystemType,
            gameAsm.GetType("Game.Simulation.TerrainSystem")!,
            gameAsm.GetType("Game.Tools.AreaToolSystem")!,
            gameAsm.GetType("Game.Simulation.CarNavigationSystem+Actions")!,
            landValueType.GetMethod("GetData")!,
            harmonyType,
            harmonyType.GetConstructor([typeof(string)])!,
            harmonyType.GetMethod("UnpatchAll")!,
            harmonyType.GetMethod("Patch")!,
            hpAttrType,
            hpAttrType.GetConstructor([typeof(Type), typeof(string)])!,
            hpAttrType.GetConstructor([typeof(Type)])!,
            hpAttrType.GetConstructor([typeof(string)])!,
            hpAttrType.GetConstructor([typeof(Type), typeof(string), mtEnumType])!,
            harmAsm.GetType("HarmonyLib.HarmonyPrefix")!,
            harmAsm.GetType("HarmonyLib.HarmonyPostfix")!,
            harmAsm.GetType("HarmonyLib.HarmonyTranspiler")!,
            harmAsm.GetType("HarmonyLib.HarmonyTargetMethod")!,
            mtEnumType,
            waterSystemType.GetProperty("WaterSimSpeed")!.GetMethod!,
            waterSystemType.GetProperty("WaterSimSpeed")!.SetMethod!,
            gameAsm.GetType("Game.Simulation.ResidentAISystem")!,
            gameAsm.GetType("Game.Simulation.ResidentAISystem+Actions")!,
            gameAsm.GetType("Game.Simulation.TripNeededSystem")!,
            gameAsm.GetType("Game.Simulation.ResourceBuyerSystem")!,
            gameAsm.GetType("Game.SceneFlow.GameManager")!,
            hpAttrType.GetConstructor([typeof(string), typeof(string)])!,
            harmAsm.GetType("HarmonyLib.AccessTools")!.GetMethod("Method", [typeof(Type), typeof(string)])!);
    }
}
