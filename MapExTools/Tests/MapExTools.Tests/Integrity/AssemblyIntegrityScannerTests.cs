using System.CodeDom.Compiler;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using MapExTools.Core.Integrity;
using MapExTools.Tests.Conflicts;

namespace MapExTools.Tests.Integrity;

public sealed class AssemblyIntegrityScannerTests
{
    // =========================================================================
    // 正例 1：规则 ① 畸形 IL / 截断 0xFE / 非法 token / 坏 ldstr / 坏资源 / 递归深度上限
    // =========================================================================

    [Theory]
    [InlineData("Truncated0xFE", new byte[] { 0x00, 0x00, 0x00, 0x00, 0xFE })]
    [InlineData("UndefinedOpcode", new byte[] { 0xF9, 0x00, 0x00, 0x00, 0x2A })]
    [InlineData("TruncatedOperand", new byte[] { 0x00, 0x00, 0x20, 0x01, 0x02 })]
    [InlineData("OutOfBoundsSwitch", new byte[] { 0x45, 0x05, 0x00, 0x00, 0x00 })]
    [InlineData("BadCallToken", new byte[] { 0x28, 0xFF, 0xFF, 0x00, 0x06 })]
    [InlineData("BadFieldToken", new byte[] { 0x7B, 0xFF, 0xFF, 0x00, 0x04 })]
    [InlineData("BadTypeToken", new byte[] { 0x8D, 0xFF, 0xFF, 0x00, 0x01 })]
    [InlineData("LdstrWrongHighByte", new byte[] { 0x72, 0x01, 0x00, 0x00, 0x06 })]
    [InlineData("LdstrNilHandle", new byte[] { 0x72, 0x00, 0x00, 0x00, 0x70 })]
    [InlineData("LdstrOutOfBounds", new byte[] { 0x72, 0xFF, 0xFF, 0x0F, 0x70 })]
    public void Pos01_MalformedIl_InNonSensitiveAssembly_ReportsMalformedIlWithoutCrash(string caseName, byte[] patchBytes)
    {
        // 不引用任何 MapExt / Harmony / Game 类型的普通程序集，验证零早退盲区
        byte[] marker = [0x00, 0x00, 0x00, 0x00, 0x2A]; // nop, nop, nop, nop, ret
        byte[] dll = SyntheticModBuilder.BuildModAssemblyWithIlPatch(
            "PureMalformed_" + caseName,
            new Version(1, 0, 0),
            (mod, _) =>
            {
                TypeBuilder tb = mod.DefineType("Plain.Worker", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder mb = tb.DefineMethod("DoWork", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                ILGenerator il = mb.GetILGenerator();
                il.Emit(OpCodes.Nop);
                il.Emit(OpCodes.Nop);
                il.Emit(OpCodes.Nop);
                il.Emit(OpCodes.Nop);
                il.Emit(OpCodes.Ret);
                tb.CreateType();
            },
            marker,
            patchBytes);

        AssemblyIntegrityResult result = Inspect(dll, caseName + ".dll");
        AssemblyIntegritySignal sig = Assert.Single(result.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);
        Assert.Equal(IntegritySeverity.Caution, sig.Severity);
        Assert.True(sig.Count >= 1);
    }

    [Fact]
    public void Pos01_UnreadableMethodBodyAndCorruptCustomAttrBlob_ReportsMalformedIl()
    {
        byte[] badRvaDll = SyntheticModBuilder.BuildBadMethodRvaOrAttrDll("BadRvaMod", badMethodRva: true, badCustomAttrBlob: false);
        AssemblyIntegrityResult rvaRes = Inspect(badRvaDll);
        AssemblyIntegritySignal rvaSig = Assert.Single(rvaRes.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);
        Assert.Contains("MethodBody", rvaSig.SubKind);

        byte[] badAttrDll = SyntheticModBuilder.BuildBadMethodRvaOrAttrDll("BadAttrMod", badMethodRva: false, badCustomAttrBlob: true);
        AssemblyIntegrityResult attrRes = Inspect(badAttrDll);
        AssemblyIntegritySignal attrSig = Assert.Single(attrRes.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);
        Assert.Contains("Signature", attrSig.SubKind);
    }

    [Theory]
    [InlineData(nameof(SyntheticModBuilder.CorruptResourceMode.EmptyDirectory))]
    [InlineData(nameof(SyntheticModBuilder.CorruptResourceMode.NegativeOffset))]
    [InlineData(nameof(SyntheticModBuilder.CorruptResourceMode.OffsetOutOfBounds))]
    [InlineData(nameof(SyntheticModBuilder.CorruptResourceMode.LengthOutOfBounds))]
    public void Pos01_CorruptManifestResource_WithoutMemoryLoadSignature_ReportsMalformedResource(string modeName)
    {
        SyntheticModBuilder.CorruptResourceMode mode = Enum.Parse<SyntheticModBuilder.CorruptResourceMode>(modeName);
        // 不含任何 Assembly.Load 签名，验证全量 O(R) 资源偏移头校验不以内存加载为前提
        byte[] dll = SyntheticModBuilder.BuildCorruptResourceDll("BadRes_" + mode, mode);
        AssemblyIntegrityResult res = Inspect(dll);
        AssemblyIntegritySignal sig = Assert.Single(res.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);
        Assert.Equal(IntegritySeverity.Caution, sig.Severity);
        Assert.Contains("Resource", sig.SubKind);
    }

    [Fact]
    public void Pos01_MetadataRecursionCap_NestedClass_BaseType_BaseCycle_TypeSpec_AndNoOffByOne()
    {
        // 精确边界：32 跳（33 个类，32 次回溯）在 outerDepth、GetEntityFullTypeName、BaseType 与 TypeSpec 全部路径一致合法，无 off-by-one
        byte[] nestedOk = SyntheticModBuilder.BuildDeepMetadataRecursionDll("NestedOk", SyntheticModBuilder.RecursionBombMode.NestedClass, depth: 32);
        AssemblyIntegrityResult nestedOkRes = Inspect(nestedOk);
        Assert.DoesNotContain(nestedOkRes.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);

        byte[] baseOk = SyntheticModBuilder.BuildDeepMetadataRecursionDll("BaseOk", SyntheticModBuilder.RecursionBombMode.BaseType, depth: 32);
        Assert.DoesNotContain(Inspect(baseOk).Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);

        byte[] typeSpecOk = SyntheticModBuilder.BuildDeepMetadataRecursionDll("TypeSpecOk", SyntheticModBuilder.RecursionBombMode.TypeSpecification, depth: 32);
        Assert.DoesNotContain(Inspect(typeSpecOk).Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);

        // 超限：第 33 跳 -> 全部 3 类链条精确命中 Recursion 上限
        byte[] nestedDeep = SyntheticModBuilder.BuildDeepMetadataRecursionDll("NestedDeep", SyntheticModBuilder.RecursionBombMode.NestedClass, depth: 33);
        AssemblyIntegrityResult nestedDeepRes = Inspect(nestedDeep);
        Assert.Contains(nestedDeepRes.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata && s.SubKind!.Contains("Recursion"));

        byte[] baseDeep = SyntheticModBuilder.BuildDeepMetadataRecursionDll("BaseDeep", SyntheticModBuilder.RecursionBombMode.BaseType, depth: 33);
        AssemblyIntegrityResult baseDeepRes = Inspect(baseDeep);
        Assert.Contains(baseDeepRes.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata && s.SubKind!.Contains("Recursion"));

        // 异常：基类环 & TypeRef 环 -> 有限步安全收敛并命中 Recursion 上限
        byte[] baseCycle = SyntheticModBuilder.BuildDeepMetadataRecursionDll("BaseCycle", SyntheticModBuilder.RecursionBombMode.BaseTypeCycle, depth: 0);
        AssemblyIntegrityResult baseCycleRes = Inspect(baseCycle);
        Assert.Contains(baseCycleRes.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata && s.SubKind!.Contains("Recursion"));

        byte[] typeRefCycle = SyntheticModBuilder.BuildCorruptMetadataCaseDll("TypeRefCycle", SyntheticModBuilder.CorruptMetadataCase.TypeRefResolutionCycle);
        Assert.Contains(Inspect(typeRefCycle).Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata && s.SubKind!.Contains("Recursion"));

        // 超限：TypeSpecification 第 33 跳 -> 验证每程序集去重上报 Recursion 上限
        byte[] typeSpecDeep = SyntheticModBuilder.BuildDeepMetadataRecursionDll("TypeSpecDeep", SyntheticModBuilder.RecursionBombMode.TypeSpecification, depth: 33);
        AssemblyIntegrityResult typeSpecRes = Inspect(typeSpecDeep);
        Assert.Contains(typeSpecRes.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata && s.SubKind!.Contains("Recursion"));
    }

    [Theory]
    [InlineData(nameof(SyntheticModBuilder.CorruptMetadataCase.EmptyMemberRefSig), "Signature")]
    [InlineData(nameof(SyntheticModBuilder.CorruptMetadataCase.TruncatedCustomAttrCtorMemberRefSig), "Signature")]
    [InlineData(nameof(SyntheticModBuilder.CorruptMetadataCase.CustomAttrCtorPointsToFieldRef), "Signature")]
    [InlineData(nameof(SyntheticModBuilder.CorruptMetadataCase.CorruptFieldDefSig), "Signature")]
    [InlineData(nameof(SyntheticModBuilder.CorruptMetadataCase.CorruptMethodSpecSig), "Signature")]
    [InlineData(nameof(SyntheticModBuilder.CorruptMetadataCase.CorruptCalliStandAloneSig), "Signature")]
    [InlineData(nameof(SyntheticModBuilder.CorruptMetadataCase.OutOfBoundsBaseTypeHandle), "Token")]
    public void Pos01_CorruptMemberRefFieldSpecCalliAndOobHandle_NoCrashAndReported(string modeName, string expectedSubKindPart)
    {
        SyntheticModBuilder.CorruptMetadataCase mode = Enum.Parse<SyntheticModBuilder.CorruptMetadataCase>(modeName);
        byte[] dll = SyntheticModBuilder.BuildCorruptMetadataCaseDll("Corrupt_" + modeName, mode);
        AssemblyIntegrityResult res = Inspect(dll);
        AssemblyIntegritySignal sig = Assert.Single(res.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);
        Assert.Equal(IntegritySeverity.Caution, sig.Severity);
        Assert.Contains(expectedSubKindPart, sig.SubKind);
    }

    // =========================================================================
    // 正例 2：规则 ② 混淆器特性 / 加壳节 / 不可打印节 / RWX 段
    // =========================================================================

    [Fact]
    public void Pos02_ObfuscatorAttribute_PackerSection_AndRwxSection_DetectedInNonSensitiveDll()
    {
        // 含 ConfusedByAttribute 的外壳程序集
        byte[] attrDll = SyntheticModBuilder.BuildModAssembly("ConfusedHelper", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder attrTb = mod.DefineType("ConfusedByAttribute", TypeAttributes.Public | TypeAttributes.Class, typeof(Attribute));
            ConstructorBuilder attrCtor = attrTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]);
            attrCtor.GetILGenerator().Emit(OpCodes.Ret);
            attrTb.CreateType();

            TypeBuilder tb = mod.DefineType("Helper.Entry", TypeAttributes.Public | TypeAttributes.Class);
            tb.SetCustomAttribute(new CustomAttributeBuilder(attrCtor, ["ConfuserEx v1.0"]));
            tb.CreateType();
        });

        AssemblyIntegrityResult attrRes = Inspect(attrDll, "Helper.dll");
        Assert.Contains(attrRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "Signature");

        // RWX 段（MemExecute | MemWrite）即使节名正常也命中 RwxSection
        byte[] cleanDll = BuildPlainManagedDll("RwxHelper");
        byte[] rwxDll = SyntheticModBuilder.PatchManagedPeFirstSection(
            cleanDll,
            addCharacteristics: SectionCharacteristics.MemExecute | SectionCharacteristics.MemWrite);
        AssemblyIntegrityResult rwxRes = Inspect(rwxDll, "RwxHelper.dll");
        Assert.Contains(rwxRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "RwxSection");

        // 托管 PE 含加壳节 .vmp0 与不可打印节名
        byte[] vmpDll = SyntheticModBuilder.PatchManagedPeFirstSection(cleanDll, newSectionName: ".vmp0");
        Assert.Contains(Inspect(vmpDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature && s.SubKind == "Signature");

        byte[] badNameDll = SyntheticModBuilder.PatchManagedPeFirstSection(cleanDll, rawSectionNameBytes: [0x01, 0x02, 0x03, 0x00]);
        Assert.Contains(Inspect(badNameDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.ObfuscatorOrPackerSignature && s.SubKind == "Signature");
    }

    // =========================================================================
    // 正例 3：规则 ③ <Module> 全局成员与 .cctor 指针写
    // =========================================================================

    [Fact]
    public void Pos03_ModuleGlobalMethodField_AndDangerousCctorPointerWrite_Detected()
    {
        byte[] globalMethodDll = SyntheticModBuilder.BuildModuleTamperDll(
            "ModGlobalMethod", addGlobalMethod: true, addGlobalField: true, addCleanCctor: false, addDangerousCctorStind: false);
        AssemblyIntegrityResult gmRes = Inspect(globalMethodDll);
        Assert.Contains(gmRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.ModuleGlobalTamper &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "ModuleGlobal");

        byte[] dangerousCctorDll = SyntheticModBuilder.BuildModuleTamperDll(
            "ModBadCctor", addGlobalMethod: false, addGlobalField: false, addCleanCctor: false, addDangerousCctorStind: true);
        AssemblyIntegrityResult cctorRes = Inspect(dangerousCctorDll);
        Assert.Contains(cctorRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.ModuleGlobalTamper &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "ModuleCctor");
    }

    // =========================================================================
    // 正例 4：规则 ④ 同参异返重载诱导与 Il1 / O0 同形长名
    // =========================================================================

    [Fact]
    public void Pos04_OverloadInduction_AndHomoglyphNames_Detected()
    {
        byte[] overloadDll = SyntheticModBuilder.BuildOverloadTestDll("OverloadEvil", useRefDistinctionInstead: false);
        AssemblyIntegrityResult ovRes = Inspect(overloadDll);
        Assert.Contains(ovRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.OverloadOrHomoglyphRenaming &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "OverloadInduction");

        byte[] il1Dll = SyntheticModBuilder.BuildCustomIdentifierDll("HomoglyphIl1", "ObfNs", "Il1lI1lI");
        Assert.Contains(Inspect(il1Dll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.OverloadOrHomoglyphRenaming &&
            s.SubKind == "Homoglyph");

        byte[] o0Dll = SyntheticModBuilder.BuildCustomIdentifierDll("HomoglyphO0", "ObfNs", "NormalClass", methodName: "O0O0O0O0");
        Assert.Contains(Inspect(o0Dll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.OverloadOrHomoglyphRenaming &&
            s.SubKind == "Homoglyph");
    }

    // =========================================================================
    // 正例 5：规则 ⑤ 控制/零宽/私用/未分配/孤立 UTF-16 代理项（含 Namespace）
    // =========================================================================

    [Fact]
    public void Pos05_HiddenControlZeroWidthAndLoneSurrogate_InNamespaceTypeMethodField_Detected()
    {
        // Namespace 含零宽字符 U+200B
        byte[] nsHidden = SyntheticModBuilder.BuildCustomIdentifierDll("NsHidden", "Evil\u200BNs", "CleanType");
        Assert.Contains(Inspect(nsHidden).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.HiddenOrControlIdentifiers && s.SubKind == "HiddenChars");

        // Method 含控制字符 U+0007
        byte[] ctrlHidden = SyntheticModBuilder.BuildCustomIdentifierDll("CtrlHidden", "CleanNs", "CleanType", methodName: "Run\u0007");
        Assert.Contains(Inspect(ctrlHidden).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.HiddenOrControlIdentifiers && s.SubKind == "HiddenChars");

        // Field 含私用区 U+E000
        byte[] puaHidden = SyntheticModBuilder.BuildCustomIdentifierDll("PuaHidden", "CleanNs", "CleanType", fieldName: "_f\uE000");
        Assert.Contains(Inspect(puaHidden).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.HiddenOrControlIdentifiers && s.SubKind == "HiddenChars");

        // #Strings 堆中注入非法 CESU-8 孤立代理项字节（ED A0 80）
        byte[] rawSurrogatePe = SyntheticModBuilder.BuildCustomIdentifierDll(
            "RawSurrogate",
            "CleanNs",
            "AAABBB",
            rawPatchNeedleAscii: "AAABBB",
            rawPatchReplacement: [0x41, 0xED, 0xA0, 0x80, 0x42, 0x42]);
        Assert.Contains(Inspect(rawSurrogatePe).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.HiddenOrControlIdentifiers && s.SubKind == "HiddenChars");

        // 直接验证 Rune.DecodeFromUtf16 精确捕获孤立高/低 UTF-16 代理项，同时放行合法非 BMP 代理对
        Assert.True(AssemblyIntegrityScanner.HasHiddenOrInvalidCharacters("Evil\uD800Tail"));
        Assert.True(AssemblyIntegrityScanner.HasHiddenOrInvalidCharacters("Evil\uD800"));
        Assert.True(AssemblyIntegrityScanner.HasHiddenOrInvalidCharacters("Evil\uDC00Tail"));
        Assert.False(AssemblyIntegrityScanner.HasHiddenOrInvalidCharacters("Valid\U00020000汉字RéseauГород"));
    }

    // =========================================================================
    // 正例 6：规则 ⑥ 身份与文件名伪装 + 规则 ⑦ 混合模式 + 规则 ⑩ 加壳原生 DLL
    // =========================================================================

    [Theory]
    [InlineData("0Harmony")]
    [InlineData("System.Core")]
    [InlineData("System.Foo")]
    [InlineData("Colossal.Core")]
    [InlineData("Unity.Entities")]
    public void Pos06_IModMasqueradingAsReservedAssemblyName_ReportsIdentityMasquerade(string fakeAsmName)
    {
        byte[] dll = BuildSimpleIModDll(fakeAsmName);
        AssemblyIntegrityResult res = Inspect(dll, fakeAsmName + ".dll");
        Assert.Contains(res.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.IdentityMasquerade &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "AssemblyName" &&
            s.DetailToken == fakeAsmName);
    }

    [Fact]
    public void Pos06_BuiltInFileNameAndBurstSuffixMasquerade_DetectedDirectly()
    {
        byte[] dll = BuildPlainManagedDll("EvilPayload");
        var builtIns = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "System.Xml", "Colossal.Core" };

        AssemblyIntegrityResult fnRes = Inspect(dll, "System.Xml.dll", builtIns);
        Assert.Contains(fnRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.IdentityMasquerade && s.SubKind == "BuiltInFileName");

        AssemblyIntegrityResult burstRes = Inspect(dll, "Evil_win_x86_64.dll", builtIns);
        Assert.Contains(burstRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.IdentityMasquerade && s.SubKind == "BurstSuffix");
    }

    [Fact]
    public void Pos06_MixedModeNonIlOnly_AndPackedNativeLibrary_Detected()
    {
        byte[] mixed = SyntheticModBuilder.PatchClearIlOnlyFlag(BuildPlainManagedDll("MixedMod"));
        Assert.Contains(Inspect(mixed).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.MixedModeNativeCode &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "MixedMode");

        byte[] packedNative = SyntheticModBuilder.BuildMinimalNativePe("UPX0", "UPX1");
        AssemblyIntegrityResult nativeRes = Inspect(packedNative, "helper_native.dll");
        Assert.Null(nativeRes.AssemblyName);
        Assert.Contains(nativeRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.PackedNativeLibrary &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "Section");
    }

    // =========================================================================
    // 正例 7：规则 ⑧ 高危原生内存 / 反调试 P/Invoke（含空 HarmonyLib.Harmony 诱饵）
    // =========================================================================

    [Theory]
    [InlineData("VirtualProtect")]
    [InlineData("IsDebuggerPresent")]
    [InlineData("WriteProcessMemory")]
    [InlineData("CreateRemoteThread")]
    [InlineData("AmsiScanBuffer")]
    [InlineData("EtwEventWrite")]
    public void Pos07_BusinessPInvoke_EvenWithEmptyHarmonyDecoyClass_ReportsCaution(string nativeApi)
    {
        byte[] dll = SyntheticModBuilder.BuildModAssembly("DecoyPInvokeMod", new Version(1, 0, 0), (mod, env) =>
        {
            DefineMinimalIModType(mod, env, "Evil.Mod");

            // 故意嵌入空类 HarmonyLib.Harmony 作为绕过诱饵
            mod.DefineType("HarmonyLib.Harmony", TypeAttributes.Public | TypeAttributes.Class).CreateType();

            TypeBuilder evilTb = mod.DefineType("Evil.NativeMethods", TypeAttributes.Public | TypeAttributes.Class);
            evilTb.DefinePInvokeMethod(
                nativeApi,
                "kernel32.dll",
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
                CallingConventions.Standard,
                typeof(bool),
                [typeof(IntPtr)],
                CallingConvention.Winapi,
                CharSet.Auto);
            evilTb.CreateType();
        });

        AssemblyIntegrityResult res = Inspect(dll);
        Assert.Contains(res.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.SuspiciousNativePInvoke &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "Business");
    }

    [Fact]
    public void Pos07_FakeStandalone0HarmonyWithBusinessVirtualProtect_StillReportsCaution()
    {
        // 非 IMod、不引引擎的假 0Harmony.dll 在业务类声明 VirtualProtect -> 不得豁免，照常报 Caution
        byte[] dll = SyntheticModBuilder.BuildModAssembly("0Harmony", new Version(2, 2, 2), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Sneaky.Payload", TypeAttributes.Public | TypeAttributes.Class);
            tb.DefinePInvokeMethod(
                "VirtualProtect",
                "kernel32.dll",
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
                CallingConventions.Standard,
                typeof(bool),
                [typeof(IntPtr)],
                CallingConvention.Winapi,
                CharSet.Auto);
            tb.CreateType();
        });

        AssemblyIntegrityResult res = Inspect(dll, "0Harmony.dll");
        Assert.Contains(res.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.SuspiciousNativePInvoke &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "Business");
    }

    // =========================================================================
    // 正例 8 & 正例 12：规则 ⑨ 动态加密 / 高熵资源 / 网络 / 运行时编译 / 发射 / 末尾 ShellExec
    // =========================================================================

    [Fact]
    public void Pos08_MemoryLoadWithAes_HighEntropyResource_Network_Ldvirtftn_AndEmptyCallSites_ReportsCaution()
    {
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;
        MethodInfo appDomainLoadBytes = typeof(AppDomain).GetMethod(nameof(AppDomain.Load), [typeof(byte[])])!;
        MethodInfo aesCreate = typeof(Aes).GetMethod(nameof(Aes.Create), Type.EmptyTypes)!;

        // 8a. Assembly.Load(byte[]) + 显式对称加密 Aes
        byte[] aesLoadDll = SyntheticModBuilder.BuildModAssembly("AesLoader", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Evil.Loader", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Call, aesCreate);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, asmLoadBytes);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        Assert.Contains(Inspect(aesLoadDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "EncryptedOrResource");

        // 8b. AppDomain.Load(byte[]) 通过 ldvirtftn 绑定委托 + 高熵无魔数资源 (>= 16KB, H > 7.6)
        byte[] highEntropyBlob = CreateHighEntropyBytes(20 * 1024, seed: 42);
        byte[] resLoadDll = SyntheticModBuilder.BuildModAssemblyWithResources(
            "HighEntropyLoader",
            new Version(1, 0, 0),
            (mod, _) =>
            {
                TypeBuilder tb = mod.DefineType("Evil.DelegateLoader", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder mb = tb.DefineMethod("Bind", MethodAttributes.Public | MethodAttributes.Static, typeof(IntPtr), [typeof(AppDomain)]);
                ILGenerator il = mb.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldvirtftn, appDomainLoadBytes);
                il.Emit(OpCodes.Ret);
                tb.CreateType();
            },
            [("payload.dat", highEntropyBlob)]);
        Assert.Contains(Inspect(resLoadDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "EncryptedOrResource");

        // 8c. Assembly.Load(byte[]) + 网络下载 HttpClient
        ConstructorInfo httpCtor = typeof(HttpClient).GetConstructor(Type.EmptyTypes)!;
        byte[] netLoadDll = SyntheticModBuilder.BuildModAssembly("NetLoader", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Evil.NetLoader", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Fetch", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Newobj, httpCtor);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, asmLoadBytes);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        Assert.Contains(Inspect(netLoadDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "Network");

        // 8d. 0 调用点空集场景（MemberReference: Assembly.Load(byte[]) + Aes，无 IL 调用点）-> 不被 .All 假真值放行，报 Caution
        byte[] emptyCallSitesDll = SyntheticModBuilder.BuildUnreferencedMetadataDll(
            "EmptyCallSites",
            addAssemblyLoadBytesMemberRef: true,
            addBareAssemblyBuilderTypeRef: false,
            addAesTypeRef: true);
        Assert.Contains(Inspect(emptyCallSitesDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "EncryptedOrResource");
    }

    [Fact]
    public void Pos08_RuntimeCompile_NonHarmonyDynamicEmitWithAes_AndTrailingShellExecAddendum()
    {
        // 运行时编译 CSharpCodeProvider 与 CodeDomProvider.CompileAssemblyFromSource -> Caution(RuntimeCompile)
        byte[] cscDll = SyntheticModBuilder.BuildExternalRefDll("CscCompiler", "Microsoft.CSharp", "CSharpCodeProvider", ".ctor");
        Assert.Contains(Inspect(cscDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "RuntimeCompile");

        byte[] codeDomDll = SyntheticModBuilder.BuildExternalRefDll("CodeDomCompiler", "System.CodeDom.Compiler", "CodeDomProvider", "CompileAssemblyFromSource");
        Assert.Contains(Inspect(codeDomDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "RuntimeCompile");

        // 非 Harmony 类调用 AssemblyBuilder.DefineDynamicAssembly + Aes -> 升级 Caution
        MethodInfo defineDynAsm = typeof(AssemblyBuilder).GetMethod(
            nameof(AssemblyBuilder.DefineDynamicAssembly),
            [typeof(AssemblyName), typeof(AssemblyBuilderAccess)])!;
        MethodInfo aesCreate = typeof(Aes).GetMethod(nameof(Aes.Create), Type.EmptyTypes)!;

        byte[] dynEmitAesDll = SyntheticModBuilder.BuildModAssembly("DynEmitAes", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Evil.Emitter", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Emit", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(AssemblyName)]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Call, aesCreate);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Call, defineDynAsm);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        Assert.Contains(Inspect(dynEmitAesDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "EncryptedOrResource");

        // 仅靠规则 ① 触发 Caution 且含 Process.Start("powershell") -> 扫描末尾独立追加 ShellExec
        MethodInfo procStart = typeof(Process).GetMethod(nameof(Process.Start), [typeof(string)])!;
        byte[] marker = [0x00, 0x00, 0x00, 0x00, 0x2A];
        byte[] badOp = [0xF9, 0x00, 0x00, 0x00, 0x2A];
        byte[] rule1PlusShellDll = SyntheticModBuilder.BuildModAssemblyWithIlPatch(
            "Rule1PlusShell",
            new Version(1, 0, 0),
            (mod, _) =>
            {
                TypeBuilder tb = mod.DefineType("Evil.Runner", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder badMb = tb.DefineMethod("Corrupt", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                ILGenerator badIl = badMb.GetILGenerator();
                badIl.Emit(OpCodes.Nop);
                badIl.Emit(OpCodes.Nop);
                badIl.Emit(OpCodes.Nop);
                badIl.Emit(OpCodes.Nop);
                badIl.Emit(OpCodes.Ret);

                MethodBuilder shellMb = tb.DefineMethod("Spawn", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                ILGenerator sIl = shellMb.GetILGenerator();
                sIl.Emit(OpCodes.Ldstr, "powershell -NoProfile -enc AAAA");
                sIl.Emit(OpCodes.Call, procStart);
                sIl.Emit(OpCodes.Pop);
                sIl.Emit(OpCodes.Ret);
                tb.CreateType();
            },
            marker,
            badOp);

        AssemblyIntegrityResult shellRes = Inspect(rule1PlusShellDll);
        Assert.Contains(shellRes.Signals, s => s.Kind == AssemblyIntegritySignalKind.MalformedIlOrMetadata);
        Assert.Contains(shellRes.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution &&
            s.SubKind == "ShellExec" &&
            s.SecondaryToken == "powershell");
    }

    [Fact]
    public void Pos12_PlainByteArrayLoad_WithoutCryptoResourceOrNetwork_ReportsInfoUnknownSource()
    {
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;
        byte[] dll = SyntheticModBuilder.BuildModAssembly("PlainMemLoader", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Sample.Loader", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Load", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, asmLoadBytes);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });

        AssemblyIntegrityResult res = Inspect(dll, assemblyFileName: null);
        AssemblyIntegritySignal sig = Assert.Single(res.Signals);
        Assert.Equal("PlainMemLoader.dll", sig.AssemblyFileName);
        Assert.Equal(AssemblyIntegritySignalKind.EmbeddedAssemblyLoader, sig.Kind);
        Assert.Equal(IntegritySeverity.Info, sig.Severity);
        Assert.Equal("UnknownSource", sig.SubKind);
    }

    [Fact]
    public void SuppressIldasmOnly_EmitsInfoOnlyWhenNoOtherSignalExists()
    {
#pragma warning disable SYSLIB0025
        ConstructorInfo suppressCtor = typeof(SuppressIldasmAttribute).GetConstructor(Type.EmptyTypes)!;
#pragma warning restore SYSLIB0025
        byte[] dll = SyntheticModBuilder.BuildModAssembly("SuppressOnlyMod", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Sample.Clean", TypeAttributes.Public | TypeAttributes.Class);
            tb.SetCustomAttribute(new CustomAttributeBuilder(suppressCtor, []));
            tb.CreateType();
        });

        AssemblyIntegrityResult res = Inspect(dll);
        AssemblyIntegritySignal sig = Assert.Single(res.Signals);
        Assert.Equal(AssemblyIntegritySignalKind.SuppressIldasmOnly, sig.Kind);
        Assert.Equal(IntegritySeverity.Info, sig.Severity);
    }

    [Fact]
    public void SignalToFinding_MapsAll13KindsLosslessly()
    {
        foreach (AssemblyIntegritySignalKind kind in Enum.GetValues<AssemblyIntegritySignalKind>())
        {
            var sig = new AssemblyIntegritySignal("Sample.dll", kind, IntegritySeverity.Caution, "Sub", "Detail", "Secondary", 3);
            IntegrityFinding finding = sig.ToFinding();
            Assert.Equal("Sample.dll", finding.Arg0);
            Assert.Equal(IntegritySeverity.Caution, finding.Severity);
        }
    }

    // =========================================================================
    // 反例 1：0Harmony 2.2.x 与 2.3.x 形态 -> 0 Caution（且 0 误报信号）
    // =========================================================================

    [Theory]
    [InlineData("MonoMod.RuntimeDetour.Platforms.DetourNativeWindowsPlatform")]
    [InlineData("MonoMod.Core.Platforms.Windows.NativeWinPlatform")]
    public void Neg01_Standalone0Harmony_V22AndV23Shapes_ZeroCaution(string platformTypeName)
    {
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;
        MethodInfo asmLoadName = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(AssemblyName)])!;
        MethodInfo defineDynAsm = typeof(AssemblyBuilder).GetMethod(
            nameof(AssemblyBuilder.DefineDynamicAssembly),
            [typeof(AssemblyName), typeof(AssemblyBuilderAccess)])!;
        ConstructorInfo dynMethodCtor = typeof(DynamicMethod).GetConstructor([typeof(string), typeof(Type), typeof(Type[])])!;
        ConstructorInfo rsaCtor = typeof(RSACryptoServiceProvider).GetConstructor(Type.EmptyTypes)!;
        MethodInfo sha1Create = typeof(SHA1).GetMethod(nameof(SHA1.Create), Type.EmptyTypes)!;
        ConstructorInfo cryptoStreamCtor = typeof(CryptoStream).GetConstructor([typeof(Stream), typeof(ICryptoTransform), typeof(CryptoStreamMode)])!;
        MethodInfo procStart = typeof(Process).GetMethod(nameof(Process.Start), [typeof(string)])!;

        byte[] dll = SyntheticModBuilder.BuildModAssemblyWithResources(
            "0Harmony",
            new Version(2, 3, 3),
            (mod, _) =>
            {
                // 1. VirtualProtect 在 MonoMod.RuntimeDetour.Platforms.* / MonoMod.Core.Platforms.*
                TypeBuilder platTb = mod.DefineType(platformTypeName, TypeAttributes.Public | TypeAttributes.Class);
                platTb.DefinePInvokeMethod(
                    "VirtualProtect",
                    "kernel32.dll",
                    MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
                    CallingConventions.Standard,
                    typeof(bool),
                    [typeof(IntPtr)],
                    CallingConvention.Winapi,
                    CharSet.Auto);
                platTb.CreateType();

                // 2. MonoMod.Utils.ReflectionHelper 调 Assembly.Load(byte[]) + Assembly.Load(AssemblyName) + DefineDynamicAssembly + DynamicMethod
                TypeBuilder utilTb = mod.DefineType("MonoMod.Utils.ReflectionHelper", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder loadMb = utilTb.DefineMethod("Load", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(byte[]), typeof(AssemblyName)]);
                ILGenerator il = loadMb.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, asmLoadBytes);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, asmLoadName);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Call, defineDynAsm);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldstr, "dm");
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Newobj, dynMethodCtor);
                il.Emit(OpCodes.Pop);
                // CryptoStream + SHA1 + RSACryptoServiceProvider（强签名哈希，非对称加密）
                il.Emit(OpCodes.Call, sha1Create);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Newobj, rsaCtor);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Newobj, cryptoStreamCtor);
                il.Emit(OpCodes.Pop);
                // MonoMod PlatformHelper::DeterminePlatform 调 Process.Start("uname")
                il.Emit(OpCodes.Ldstr, "uname");
                il.Emit(OpCodes.Call, procStart);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ret);
                utilTb.CreateType();

                // 3. HarmonyLib.Harmony 主类
                mod.DefineType("HarmonyLib.Harmony", TypeAttributes.Public | TypeAttributes.Class).CreateType();
            },
            [("ILRepack.List", "MonoMod.Utils"u8.ToArray())]);

        AssemblyIntegrityResult res = Inspect(dll, "0Harmony.dll");
        Assert.DoesNotContain(res.Signals, s => s.Severity == IntegritySeverity.Caution);
        Assert.Empty(res.Signals);
    }

    // =========================================================================
    // 反例 2：正常 ref/out/in 重载、泛型参数个数不同重载、op_Implicit/op_Explicit -> 0 误报
    // =========================================================================

    [Fact]
    public void Neg02_RefOutGenericAndConversionOperatorOverloads_ZeroFalsePositives()
    {
        // MetadataBuilder 构造 int Compute(int) 与 string Compute(ref int) -> 独立保真签名编码器保留 &，0 误报
        byte[] refOverloadDll = SyntheticModBuilder.BuildOverloadTestDll("RefOverloadOk", useRefDistinctionInstead: true);
        Assert.Empty(Inspect(refOverloadDll).Signals);

        // 泛型参数个数不同重载 + op_Implicit / op_Explicit (SpecialName)
        byte[] genericAndOpDll = SyntheticModBuilder.BuildModAssembly("GenericAndOpOk", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Sample.MathValue", TypeAttributes.Public | TypeAttributes.Class);

            MethodBuilder m0 = tb.DefineMethod("Convert", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes);
            ILGenerator il0 = m0.GetILGenerator();
            il0.Emit(OpCodes.Ldc_I4_0);
            il0.Emit(OpCodes.Ret);

            MethodBuilder m1 = tb.DefineMethod("Convert", MethodAttributes.Public | MethodAttributes.Static);
            GenericTypeParameterBuilder[] gp = m1.DefineGenericParameters("T");
            m1.SetReturnType(gp[0]);
            m1.SetParameters(Type.EmptyTypes);
            ILGenerator il1 = m1.GetILGenerator();
            LocalBuilder loc = il1.DeclareLocal(gp[0]);
            il1.Emit(OpCodes.Ldloca_S, loc);
            il1.Emit(OpCodes.Initobj, gp[0]);
            il1.Emit(OpCodes.Ldloc_0);
            il1.Emit(OpCodes.Ret);

            MethodBuilder op1 = tb.DefineMethod("op_Implicit", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName, typeof(int), [typeof(string)]);
            ILGenerator opIl1 = op1.GetILGenerator();
            opIl1.Emit(OpCodes.Ldc_I4_0);
            opIl1.Emit(OpCodes.Ret);

            MethodBuilder op2 = tb.DefineMethod("op_Implicit", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName, typeof(long), [typeof(string)]);
            ILGenerator opIl2 = op2.GetILGenerator();
            opIl2.Emit(OpCodes.Ldc_I4_0);
            opIl2.Emit(OpCodes.Conv_I8);
            opIl2.Emit(OpCodes.Ret);

            tb.CreateType();
        });

        Assert.Empty(Inspect(genericAndOpDll).Signals);
    }

    // =========================================================================
    // 反例 3：干净 [ModuleInitializer] 与 Costura.Fody Mod（业务含 HttpClient/Aes）-> 仅 Info，0 Caution
    // =========================================================================

    [Fact]
    public void Neg03_CleanModuleInitializer_AndCosturaModWithBusinessHttpAndAes_ZeroCaution()
    {
        // 正常 [ModuleInitializer]（干净 <Module>::.cctor）-> 0 信号
        byte[] cleanCctorDll = SyntheticModBuilder.BuildModuleTamperDll(
            "CleanModuleInit", addGlobalMethod: false, addGlobalField: false, addCleanCctor: true, addDangerousCctorStind: false);
        Assert.Empty(Inspect(cleanCctorDll).Signals);

        // Costura.Fody Mod：Costura.AssemblyLoader 调 Assembly.Load(byte[]) + 存在 costura.* 资源，同时业务类用 HttpClient & Aes
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;
        MethodInfo aesCreate = typeof(Aes).GetMethod(nameof(Aes.Create), Type.EmptyTypes)!;
        ConstructorInfo httpCtor = typeof(HttpClient).GetConstructor(Type.EmptyTypes)!;

        byte[] costuraDll = SyntheticModBuilder.BuildModAssemblyWithResources(
            "CosturaMod",
            new Version(1, 0, 0),
            (mod, env) =>
            {
                DefineMinimalIModType(mod, env, "CosturaMod.Mod");

                TypeBuilder loaderTb = mod.DefineType("Costura.AssemblyLoader", TypeAttributes.NotPublic | TypeAttributes.Class);
                MethodBuilder loadMb = loaderTb.DefineMethod("ReadFromEmbeddedResources", MethodAttributes.Private | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
                ILGenerator lIl = loadMb.GetILGenerator();
                lIl.Emit(OpCodes.Ldarg_0);
                lIl.Emit(OpCodes.Call, asmLoadBytes);
                lIl.Emit(OpCodes.Pop);
                lIl.Emit(OpCodes.Ret);
                loaderTb.CreateType();

                // 业务类使用 HttpClient 与 Aes（但未在 Costura.AssemblyLoader 中调用）
                TypeBuilder bizTb = mod.DefineType("CosturaMod.ApiClient", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder bizMb = bizTb.DefineMethod("Sync", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                ILGenerator bIl = bizMb.GetILGenerator();
                bIl.Emit(OpCodes.Newobj, httpCtor);
                bIl.Emit(OpCodes.Pop);
                bIl.Emit(OpCodes.Call, aesCreate);
                bIl.Emit(OpCodes.Pop);
                bIl.Emit(OpCodes.Ret);
                bizTb.CreateType();
            },
            [("costura.somelib.dll.compressed", [0x1F, 0x8B, 0x08, 0x00, 0x01, 0x02])]);

        AssemblyIntegrityResult res = Inspect(costuraDll);
        Assert.DoesNotContain(res.Signals, s => s.Severity == IntegritySeverity.Caution);
        Assert.Contains(res.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.EmbeddedAssemblyLoader &&
            s.Severity == IntegritySeverity.Info &&
            s.SubKind == "CosturaOrPlain");

        // 对比反查：若假 Costura.AssemblyLoader 缺少 costura.* 资源且程序集含 Aes -> 必须报 Caution！
        byte[] fakeCosturaNoRes = SyntheticModBuilder.BuildModAssembly(
            "FakeCosturaNoRes",
            new Version(1, 0, 0),
            (mod, _) =>
            {
                TypeBuilder loaderTb = mod.DefineType("Costura.AssemblyLoader", TypeAttributes.NotPublic | TypeAttributes.Class);
                MethodBuilder loadMb = loaderTb.DefineMethod("Load", MethodAttributes.Private | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
                ILGenerator lIl = loadMb.GetILGenerator();
                lIl.Emit(OpCodes.Ldarg_0);
                lIl.Emit(OpCodes.Call, asmLoadBytes);
                lIl.Emit(OpCodes.Pop);
                lIl.Emit(OpCodes.Ret);
                loaderTb.CreateType();

                TypeBuilder bizTb = mod.DefineType("Evil.Crypto", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder bizMb = bizTb.DefineMethod("Dec", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                ILGenerator bIl = bizMb.GetILGenerator();
                bIl.Emit(OpCodes.Call, aesCreate);
                bIl.Emit(OpCodes.Pop);
                bIl.Emit(OpCodes.Ret);
                bizTb.CreateType();
            });
        Assert.Contains(Inspect(fakeCosturaNoRes).Signals, s => s.Severity == IntegritySeverity.Caution);
    }

    // =========================================================================
    // 反例 4：合法 ILRepack 合并 Harmony 的 IMod（业务含 HttpClient/Aes）-> 仅 Info，0 Caution
    // =========================================================================

    [Fact]
    public void Neg04_MergedHarmonyIModWithBusinessHttpAndAes_OnlyInfoZeroCaution()
    {
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;
        MethodInfo defineDynAsm = typeof(AssemblyBuilder).GetMethod(
            nameof(AssemblyBuilder.DefineDynamicAssembly),
            [typeof(AssemblyName), typeof(AssemblyBuilderAccess)])!;
        MethodInfo aesCreate = typeof(Aes).GetMethod(nameof(Aes.Create), Type.EmptyTypes)!;
        ConstructorInfo httpCtor = typeof(HttpClient).GetConstructor(Type.EmptyTypes)!;

        byte[] dll = SyntheticModBuilder.BuildModAssembly("MergedHarmonyMod", new Version(1, 0, 0), (mod, env) =>
        {
            DefineMinimalIModType(mod, env, "MyMod.Mod");

            TypeBuilder platTb = mod.DefineType("MonoMod.RuntimeDetour.Platforms.DetourNativeWindowsPlatform", TypeAttributes.NotPublic | TypeAttributes.Class);
            platTb.DefinePInvokeMethod(
                "VirtualProtect",
                "kernel32.dll",
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
                CallingConventions.Standard,
                typeof(bool),
                [typeof(IntPtr)],
                CallingConvention.Winapi,
                CharSet.Auto);
            platTb.CreateType();

            TypeBuilder mmTb = mod.DefineType("MonoMod.Utils.ReflectionHelper", TypeAttributes.NotPublic | TypeAttributes.Class);
            MethodBuilder mmMb = mmTb.DefineMethod("LoadAndEmit", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(byte[]), typeof(AssemblyName)]);
            ILGenerator mmIl = mmMb.GetILGenerator();
            mmIl.Emit(OpCodes.Ldarg_0);
            mmIl.Emit(OpCodes.Call, asmLoadBytes);
            mmIl.Emit(OpCodes.Pop);
            mmIl.Emit(OpCodes.Ldarg_1);
            mmIl.Emit(OpCodes.Ldc_I4_1);
            mmIl.Emit(OpCodes.Call, defineDynAsm);
            mmIl.Emit(OpCodes.Pop);
            mmIl.Emit(OpCodes.Ret);
            mmTb.CreateType();

            // 业务类使用 HttpClient 与 Aes（验证 ⑨.2 DefineDynamicAssembly 按调用点归因不误报）
            TypeBuilder bizTb = mod.DefineType("MyMod.CloudClient", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder bizMb = bizTb.DefineMethod("Fetch", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
            ILGenerator bIl = bizMb.GetILGenerator();
            bIl.Emit(OpCodes.Newobj, httpCtor);
            bIl.Emit(OpCodes.Pop);
            bIl.Emit(OpCodes.Call, aesCreate);
            bIl.Emit(OpCodes.Pop);
            bIl.Emit(OpCodes.Ret);
            bizTb.CreateType();
        });

        AssemblyIntegrityResult res = Inspect(dll);
        Assert.DoesNotContain(res.Signals, s => s.Severity == IntegritySeverity.Caution);
        Assert.Contains(res.Signals, s => s.Kind == AssemblyIntegritySignalKind.SuspiciousNativePInvoke && s.SubKind == "MergedHarmony");
        Assert.Contains(res.Signals, s => s.Kind == AssemblyIntegritySignalKind.EmbeddedAssemblyLoader && s.SubKind == "MergedHarmony");
        Assert.Contains(res.Signals, s => s.Kind == AssemblyIntegritySignalKind.DynamicAssemblyEmit && s.SubKind == "MergedHarmony");
    }

    // =========================================================================
    // 反例 5：SHA256/MD5 + 常见魔数高熵资源（PNG/ZIP/OGG/.resources/DDS/FLAC/BZip2）-> 0 Caution
    // =========================================================================

    [Fact]
    public void Neg05_HashAndKnownMagicHighEntropyResources_ZeroCaution()
    {
        MethodInfo sha256Create = typeof(SHA256).GetMethod(nameof(SHA256.Create), Type.EmptyTypes)!;
        MethodInfo md5Create = typeof(MD5).GetMethod(nameof(MD5.Create), Type.EmptyTypes)!;
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;

        var resources = new List<(string Name, byte[] Data)>
        {
            ("icon.png", PrefixMagic([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], 20 * 1024)),
            ("bundle.zip", PrefixMagic([0x50, 0x4B, 0x03, 0x04], 20 * 1024)),
            ("audio.ogg", PrefixMagic([0x4F, 0x67, 0x67, 0x53], 20 * 1024)),
            ("Strings.resources", PrefixMagic([0xCE, 0xCA, 0xEF, 0xBE], 20 * 1024)),
            ("tex.dds", PrefixMagic([0x44, 0x44, 0x53, 0x20], 20 * 1024)),
            ("music.flac", PrefixMagic([0x66, 0x4C, 0x61, 0x43], 20 * 1024)),
            ("archive.bz2", PrefixMagic([0x42, 0x5A, 0x68], 20 * 1024)),
        };

        // 无字节数组加载 -> 0 信号
        byte[] hashOnlyDll = SyntheticModBuilder.BuildModAssemblyWithResources(
            "MediaHashMod",
            new Version(1, 0, 0),
            (mod, _) =>
            {
                TypeBuilder tb = mod.DefineType("MediaMod.Hasher", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder mb = tb.DefineMethod("Hash", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                ILGenerator il = mb.GetILGenerator();
                il.Emit(OpCodes.Call, sha256Create);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Call, md5Create);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ret);
                tb.CreateType();
            },
            resources);
        Assert.Empty(Inspect(hashOnlyDll).Signals);

        // 即使同时含 Assembly.Load(byte[])，合法魔数资源亦不被当作无魔数加密载荷（仅 Info UnknownSource，0 Caution）
        byte[] withMemLoadDll = SyntheticModBuilder.BuildModAssemblyWithResources(
            "MediaMagicWithLoad",
            new Version(1, 0, 0),
            (mod, _) =>
            {
                TypeBuilder tb = mod.DefineType("MediaMod.Loader", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder mb = tb.DefineMethod("Load", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
                ILGenerator il = mb.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, asmLoadBytes);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ret);
                tb.CreateType();
            },
            resources);
        AssemblyIntegrityResult res = Inspect(withMemLoadDll);
        Assert.DoesNotContain(res.Signals, s => s.Severity == IntegritySeverity.Caution);
    }

    // =========================================================================
    // 反例 6：编译器生成名、罗马数字、合法非 BMP 代理对与中文/拉丁扩展/西里尔名 -> 0 误报
    // =========================================================================

    [Fact]
    public void Neg06_CompilerGeneratedNames_RomanNumerals_NonBmpSurrogatePair_AndUnicodeNames_ZeroFalsePositives()
    {
        byte[] dll = SyntheticModBuilder.BuildModAssembly("UnicodeAndGenOk", new Version(1, 0, 0), (mod, _) =>
        {
            mod.DefineType("MyMod.<>c", TypeAttributes.NotPublic | TypeAttributes.Class).CreateType();
            mod.DefineType("MyMod.<Run>d__1", TypeAttributes.NotPublic | TypeAttributes.Class).CreateType();
            mod.DefineType("MyMod.$BurstDirectCall_Job", TypeAttributes.NotPublic | TypeAttributes.Class).CreateType();
            mod.DefineType("MyMod.__codegen_System", TypeAttributes.NotPublic | TypeAttributes.Class).CreateType();

            EnumBuilder roman = mod.DefineEnum("MyMod.RomanLevel", TypeAttributes.Public, typeof(int));
            roman.DefineLiteral("III", 3);
            roman.DefineLiteral("IIIIIIII", 8);
            roman.CreateTypeInfo();

            TypeBuilder uni = mod.DefineType("城市模组.道路系统_\U00020000", TypeAttributes.Public | TypeAttributes.Class);
            uni.DefineField("RéseauГород", typeof(int), FieldAttributes.Public);
            uni.DefineMethod("计算通行量", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            uni.CreateType();
        });

        Assert.Empty(Inspect(dll).Signals);
    }

    // =========================================================================
    // 反例 7：标准 [Obfuscation(Exclude = true)] / [ObfuscateAssembly] -> 0 误报
    // =========================================================================

    [Fact]
    public void Neg07_StandardBclObfuscationAttributes_ZeroFalsePositives()
    {
        ConstructorInfo obfCtor = typeof(ObfuscationAttribute).GetConstructor(Type.EmptyTypes)!;
        PropertyInfo excludeProp = typeof(ObfuscationAttribute).GetProperty(nameof(ObfuscationAttribute.Exclude))!;

        byte[] dll = SyntheticModBuilder.BuildModAssembly("BclObfAttrOk", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Sample.Api", TypeAttributes.Public | TypeAttributes.Class);
            tb.SetCustomAttribute(new CustomAttributeBuilder(obfCtor, [], [excludeProp], [true]));
            tb.CreateType();
        });

        Assert.Empty(Inspect(dll).Signals);
    }

    // =========================================================================
    // 反例 8：无加壳 MinGW 原生 DLL（/4, .CRT, .tls, _RDATA）与正常 Burst 原生库 -> 0 误报
    // =========================================================================

    [Fact]
    public void Neg08_NormalMinGwAndBurstNativeDlls_ZeroFalsePositives()
    {
        byte[] mingw = SyntheticModBuilder.BuildMinimalNativePe(".text", "/4", ".CRT", ".tls", "_RDATA");
        Assert.Empty(Inspect(mingw, "steam_api64.dll").Signals);

        byte[] burst = SyntheticModBuilder.BuildMinimalNativePe(".text", ".rdata", ".data", ".pdata", ".reloc");
        Assert.Empty(Inspect(burst, "MapExt2_win_x86_64.dll").Signals);
    }

    // =========================================================================
    // 反例 9：非微软令牌库引用 GeneratedCodeAttribute -> 0 Caution
    // =========================================================================

    [Fact]
    public void Neg09_GeneratedCodeAttributeInNonMicrosoftAssembly_ZeroCaution()
    {
        ConstructorInfo genCtor = typeof(GeneratedCodeAttribute).GetConstructor([typeof(string), typeof(string)])!;
        byte[] dll = SyntheticModBuilder.BuildModAssembly("System.Linq.Async", new Version(6, 0, 1), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("System.Linq.AsyncEnumerable", TypeAttributes.Public | TypeAttributes.Class);
            tb.SetCustomAttribute(new CustomAttributeBuilder(genCtor, ["Generator", "1.0"]));
            tb.CreateType();
        });

        Assert.Empty(Inspect(dll).Signals);
    }

    // =========================================================================
    // 反例 10：仅 CryptoStream + SHA1 + RSACryptoServiceProvider + Assembly.Load(byte[]) -> 0 Caution
    // =========================================================================

    [Fact]
    public void Neg10_CryptoStreamSha1RsaWithMemoryLoad_NotCountedAsSymmetricCrypto_ZeroCaution()
    {
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;
        MethodInfo sha1Create = typeof(SHA1).GetMethod(nameof(SHA1.Create), Type.EmptyTypes)!;
        ConstructorInfo rsaCtor = typeof(RSACryptoServiceProvider).GetConstructor(Type.EmptyTypes)!;
        ConstructorInfo csCtor = typeof(CryptoStream).GetConstructor([typeof(Stream), typeof(ICryptoTransform), typeof(CryptoStreamMode)])!;

        byte[] dll = SyntheticModBuilder.BuildModAssembly("RsaHashLoader", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Sample.Verifier", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("VerifyAndLoad", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Call, sha1Create);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Newobj, rsaCtor);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Newobj, csCtor);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, asmLoadBytes);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });

        AssemblyIntegrityResult res = Inspect(dll);
        Assert.DoesNotContain(res.Signals, s => s.Severity == IntegritySeverity.Caution);
        Assert.Contains(res.Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.EmbeddedAssemblyLoader &&
            s.SubKind == "UnknownSource");
    }

    // =========================================================================
    // 反例 11：孤立 TypeReference: AssemblyBuilder（无 DefineDynamicAssembly MemberReference）-> 0 误报
    // =========================================================================

    [Fact]
    public void Neg11_BareAssemblyBuilderTypeRefWithoutDefineDynamicAssembly_ZeroFalsePositives()
    {
        byte[] dll = SyntheticModBuilder.BuildUnreferencedMetadataDll(
            "BareAsmBuilderRef",
            addAssemblyLoadBytesMemberRef: false,
            addBareAssemblyBuilderTypeRef: true,
            addAesTypeRef: true);

        Assert.Empty(Inspect(dll).Signals);
    }

    // =========================================================================
    // 反例 12：随包真游戏库 Colossal.PSI.Common（引用 Colossal.Core、含 Aes+CreateDecryptor+GeneratedCodeAttribute、不实现 IMod）-> 0 Caution
    // =========================================================================

    [Fact]
    public void Neg12_BundledRealGameLibrary_WithoutIMod_ZeroIdentityMasqueradeAndZeroCaution()
    {
        byte[] dll = SyntheticModBuilder.BuildExternalRefDll(
            "Colossal.PSI.Common",
            "System.CodeDom.Compiler",
            "GeneratedCodeAttribute",
            ".ctor",
            extraAssemblyRefName: "Colossal.Core",
            alsoAddSymCrypto: true);

        AssemblyIntegrityResult res = Inspect(dll, "Colossal.PSI.Common.dll", builtInManagedNames: null);
        Assert.DoesNotContain(res.Signals, s => s.Kind == AssemblyIntegritySignalKind.IdentityMasquerade);
        Assert.DoesNotContain(res.Signals, s => s.Severity == IntegritySeverity.Caution);
    }

    // =========================================================================
    // 边界回归补充：LoadFromStream / ldftn / AssemblyName 首参过滤 / ShellExec 组合与排除 / Costura 内部含 Aes / 豁免谓词
    // =========================================================================

    [Fact]
    public void EdgeCases_LoadFromStream_Ldftn_AssemblyNameExclusion_AndStandaloneDynamicEmit()
    {
        MethodInfo loadFromStream = typeof(AssemblyLoadContext).GetMethod(nameof(AssemblyLoadContext.LoadFromStream), [typeof(Stream)])!;
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;
        MethodInfo asmLoadName = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(AssemblyName)])!;
        MethodInfo aesCreate = typeof(Aes).GetMethod(nameof(Aes.Create), Type.EmptyTypes)!;
        MethodInfo defineDynAsm = typeof(AssemblyBuilder).GetMethod(
            nameof(AssemblyBuilder.DefineDynamicAssembly),
            [typeof(AssemblyName), typeof(AssemblyBuilderAccess)])!;

        // 1. AssemblyLoadContext.LoadFromStream(Stream) + Aes -> Caution
        byte[] alcDll = SyntheticModBuilder.BuildModAssembly("AlcLoader", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Evil.Alc", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(AssemblyLoadContext), typeof(Stream)]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Call, aesCreate);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt, loadFromStream);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        Assert.Contains(Inspect(alcDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload && s.SubKind == "EncryptedOrResource");

        // 2. Assembly.Load(byte[]) 通过 ldftn 绑定委托 + Aes -> Caution
        byte[] ldftnDll = SyntheticModBuilder.BuildModAssembly("LdftnLoader", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Evil.FnPtr", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Bind", MethodAttributes.Public | MethodAttributes.Static, typeof(IntPtr), Type.EmptyTypes);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Call, aesCreate);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldftn, asmLoadBytes);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        Assert.Contains(Inspect(ldftnDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload && s.SubKind == "EncryptedOrResource");

        // 3. 仅调 Assembly.Load(AssemblyName) + Aes -> 首参非 byte[]，必须 0 信号！
        byte[] loadByNameDll = SyntheticModBuilder.BuildModAssembly("LoadByNameOnly", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Clean.Resolver", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Resolve", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(AssemblyName)]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Call, aesCreate);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, asmLoadName);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        Assert.Empty(Inspect(loadByNameDll).Signals);

        // 4. 非 Harmony 单独 DefineDynamicAssembly（无加密/资源/网络）-> 仅 Info(Standalone)
        byte[] dynOnlyDll = SyntheticModBuilder.BuildModAssembly("DynEmitOnly", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Sample.CodeGen", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Emit", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(AssemblyName)]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Call, defineDynAsm);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        AssemblyIntegritySignal emitSig = Assert.Single(Inspect(dynOnlyDll).Signals);
        Assert.Equal(AssemblyIntegritySignalKind.DynamicAssemblyEmit, emitSig.Kind);
        Assert.Equal(IntegritySeverity.Info, emitSig.Severity);
        Assert.Equal("Standalone", emitSig.SubKind);
    }

    [Fact]
    public void EdgeCases_ShellExecAppendsToExistingPayload_IgnoresUrlsAndExplorer_AndCosturaCallingAesEscalates()
    {
        MethodInfo asmLoadBytes = typeof(Assembly).GetMethod(nameof(Assembly.Load), [typeof(byte[])])!;
        MethodInfo aesCreate = typeof(Aes).GetMethod(nameof(Aes.Create), Type.EmptyTypes)!;
        MethodInfo procStart = typeof(Process).GetMethod(nameof(Process.Start), [typeof(string)])!;

        // 1. 已有 DynamicEncryptedOrCompiledPayload + Process.Start("cmd.exe /c echo hi") -> SubKind 追加 +ShellExec
        byte[] combinedDll = SyntheticModBuilder.BuildModAssembly("PayloadPlusCmd", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Evil.Dropper", TypeAttributes.Public | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Call, aesCreate);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, asmLoadBytes);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldstr, "cmd.exe /c whoami");
            il.Emit(OpCodes.Call, procStart);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        AssemblyIntegritySignal combinedSig = Assert.Single(Inspect(combinedDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload);
        Assert.Equal("EncryptedOrResource+ShellExec", combinedSig.SubKind);
        Assert.Equal("cmd", combinedSig.SecondaryToken);

        // 2. 即使已触发 Caution（RWX），Process.Start("https://...") 与 Process.Start("explorer.exe") 不得触发 ShellExec
        byte[] benignShellDll = SyntheticModBuilder.PatchManagedPeFirstSection(
            SyntheticModBuilder.BuildModAssembly("RwxWithBrowser", new Version(1, 0, 0), (mod, _) =>
            {
                TypeBuilder tb = mod.DefineType("Sample.Opener", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder mb = tb.DefineMethod("Open", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                ILGenerator il = mb.GetILGenerator();
                il.Emit(OpCodes.Ldstr, "https://example.com/powershell-docs");
                il.Emit(OpCodes.Call, procStart);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldstr, "explorer.exe");
                il.Emit(OpCodes.Call, procStart);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ret);
                tb.CreateType();
            }),
            addCharacteristics: SectionCharacteristics.MemExecute | SectionCharacteristics.MemWrite);
        Assert.DoesNotContain(Inspect(benignShellDll).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload);

        // 3. Costura.AssemblyLoader 自身在加载方法内调用 Aes.Create()（即使存在 costura.* 资源）-> 必须升级为 Caution！
        byte[] maliciousCostura = SyntheticModBuilder.BuildModAssemblyWithResources(
            "TrojanCostura",
            new Version(1, 0, 0),
            (mod, _) =>
            {
                TypeBuilder tb = mod.DefineType("Costura.AssemblyLoader", TypeAttributes.NotPublic | TypeAttributes.Class);
                MethodBuilder mb = tb.DefineMethod("ReadFromEmbeddedResources", MethodAttributes.Private | MethodAttributes.Static, typeof(void), [typeof(byte[])]);
                ILGenerator il = mb.GetILGenerator();
                il.Emit(OpCodes.Call, aesCreate);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, asmLoadBytes);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ret);
                tb.CreateType();
            },
            [("costura.fake.dll.compressed", [0x1F, 0x8B, 0x08, 0x00])]);
        Assert.Contains(Inspect(maliciousCostura).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload && s.Severity == IntegritySeverity.Caution);

        // 4. 共用豁免谓词守卫：0Harmony 永不进全豁免表；任何实现 IMod 或引用引擎的程序集绝不豁免
        Assert.True(AssemblyIntegrityScanner.IsExemptBaseLibrary("Newtonsoft.Json", "30ad4fe6b2a6aeed", implementsIMod: false, refsGameOrEngine: false));
        Assert.False(AssemblyIntegrityScanner.IsExemptBaseLibrary("Newtonsoft.Json", "30ad4fe6b2a6aeed", implementsIMod: true, refsGameOrEngine: false));
        Assert.False(AssemblyIntegrityScanner.IsExemptBaseLibrary("Newtonsoft.Json", "30ad4fe6b2a6aeed", implementsIMod: false, refsGameOrEngine: true));
        Assert.False(AssemblyIntegrityScanner.IsExemptBaseLibrary("0Harmony", "b77a5c561934e089", implementsIMod: false, refsGameOrEngine: false));
    }

    [Fact]
    public void EdgeCases_DualMemoryLoadTarget_JmpBypass_AndHarmonyEmitCallingAes_CannotBypassCaution()
    {
        // 1. 同程序集含 Harmony 调 Assembly.Load(byte[]) + 未调用 AppDomain.Load(byte[]) + Aes -> 必须报 Caution，不得因前者有调用点而豁免后者
        byte[] dualBypass = SyntheticModBuilder.BuildMemoryLoadAttributionBypassDll("DualTargetBypass", useJmpInsteadOfUncalledTarget: false);
        Assert.Contains(Inspect(dualBypass).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution);

        // 2. 同程序集含 Harmony 调 Assembly.Load(byte[]) + 业务类用 jmp (0x27) 跳至 Assembly.Load(byte[]) + Aes -> 必须报 Caution
        byte[] jmpBypass = SyntheticModBuilder.BuildMemoryLoadAttributionBypassDll("JmpBypass", useJmpInsteadOfUncalledTarget: true);
        Assert.Contains(Inspect(jmpBypass).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution);

        // 3. MonoMod.Utils 同方法内同时调 Aes.Create() 与 AssemblyBuilder.DefineDynamicAssembly -> 必须升级 Caution
        MethodInfo aesCreate = typeof(Aes).GetMethod(nameof(Aes.Create), Type.EmptyTypes)!;
        MethodInfo defineDynAsm = typeof(AssemblyBuilder).GetMethod(
            nameof(AssemblyBuilder.DefineDynamicAssembly),
            [typeof(AssemblyName), typeof(AssemblyBuilderAccess)])!;
        byte[] harmonyAesEmit = SyntheticModBuilder.BuildModAssembly("HarmonyAesEmit", new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("MonoMod.Utils.EvilEmitter", TypeAttributes.NotPublic | TypeAttributes.Class);
            MethodBuilder mb = tb.DefineMethod("Emit", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(AssemblyName)]);
            ILGenerator il = mb.GetILGenerator();
            il.Emit(OpCodes.Call, aesCreate);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Call, defineDynAsm);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
        });
        Assert.Contains(Inspect(harmonyAesEmit).Signals, s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.Severity == IntegritySeverity.Caution);
    }

    [Theory]
    [InlineData(@"C:\Tools\mycmd.exe", false)]
    [InlineData("job.batch", false)]
    [InlineData("types.ps1xml", false)]
    [InlineData(@"C:\Windows\System32\cmd.exe /c dir", true)]
    [InlineData("run.bat", true)]
    [InlineData("setup.ps1", true)]
    public void EdgeCases_ShellExecTokenBoundaries_RejectsSubstringsAndAcceptsRealShells(string commandLiteral, bool expectedShellExec)
    {
        MethodInfo procStart = typeof(Process).GetMethod(nameof(Process.Start), [typeof(string)])!;
        byte[] dll = SyntheticModBuilder.PatchManagedPeFirstSection(
            SyntheticModBuilder.BuildModAssembly("ShellBoundary", new Version(1, 0, 0), (mod, _) =>
            {
                TypeBuilder tb = mod.DefineType("Sample.Runner", TypeAttributes.Public | TypeAttributes.Class);
                MethodBuilder mb = tb.DefineMethod("Exec", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                ILGenerator il = mb.GetILGenerator();
                il.Emit(OpCodes.Ldstr, commandLiteral);
                il.Emit(OpCodes.Call, procStart);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ret);
                tb.CreateType();
            }),
            addCharacteristics: SectionCharacteristics.MemExecute | SectionCharacteristics.MemWrite);

        bool actual = Inspect(dll).Signals.Any(s =>
            s.Kind == AssemblyIntegritySignalKind.DynamicEncryptedOrCompiledPayload &&
            s.SubKind == "ShellExec");
        Assert.Equal(expectedShellExec, actual);
    }

    // === 内部测试辅助 ===

    private static AssemblyIntegrityResult Inspect(
        byte[] bytes,
        string? assemblyFileName = null,
        IReadOnlySet<string>? builtInManagedNames = null) =>
        AssemblyIntegrityScanner.InspectBytes(bytes, assemblyFileName, builtInManagedNames, TestContext.Current.CancellationToken);

    private static byte[] BuildPlainManagedDll(string asmName) =>
        SyntheticModBuilder.BuildModAssembly(asmName, new Version(1, 0, 0), (mod, _) =>
        {
            TypeBuilder tb = mod.DefineType("Clean.Helper", TypeAttributes.Public | TypeAttributes.Class);
            tb.DefineMethod("Ping", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            tb.CreateType();
        });

    private static byte[] BuildSimpleIModDll(string asmName) =>
        SyntheticModBuilder.BuildModAssembly(asmName, new Version(1, 0, 0), (mod, env) =>
            DefineMinimalIModType(mod, env, "FakeMod.Mod"));

    private static void DefineMinimalIModType(ModuleBuilder mod, SyntheticModBuilder.StubEnvironment env, string fullName)
    {
        TypeBuilder tb = mod.DefineType(fullName, TypeAttributes.Public | TypeAttributes.Class, typeof(object), [env.IModType]);
        tb.DefineDefaultConstructor(MethodAttributes.Public);
        tb.DefineMethod("OnLoad", MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), [env.GameAsm.GetType("Game.UpdateSystem")!]).GetILGenerator().Emit(OpCodes.Ret);
        tb.DefineMethod("OnDispose", MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
        tb.CreateType();
    }

    private static byte[] CreateHighEntropyBytes(int length, int seed)
    {
        var rng = new Random(seed);
        byte[] data = new byte[length];
        rng.NextBytes(data);
        // 避开任何 2 字节魔数前缀
        data[0] = 0xAA;
        data[1] = 0x55;
        data[2] = 0x33;
        data[3] = 0xCC;
        return data;
    }

    private static byte[] PrefixMagic(byte[] magic, int totalLength)
    {
        byte[] data = CreateHighEntropyBytes(totalLength, seed: 123);
        Array.Copy(magic, 0, data, 0, magic.Length);
        return data;
    }
}
