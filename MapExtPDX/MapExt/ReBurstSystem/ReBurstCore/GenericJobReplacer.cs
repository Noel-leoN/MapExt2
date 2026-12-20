using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using MapExtPDX.MapExt.Core;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace MapExtPDX.MapExt.ReBurstSystem.Core
{
    public static class GenericJobReplacePatch
    {
        private const string Tag = nameof(GenericJobReplacePatch);


        // --- 上下文管理 ---
        private class MethodPatchContext
        {
            public Dictionary<Type, Type> JobReplacements { get; } = new Dictionary<Type, Type>();
            public Dictionary<FieldInfo, FieldInfo> FieldReplacements { get; } = new Dictionary<FieldInfo, FieldInfo>();

            /// <summary>
            /// 顯式註冊的頂層 Job 型別（不含驗證器推導出的隱式克隆結構體映射）。
            /// Transpiler 收尾時據此核對每個 Job 是否真的在該方法 IL 中被命中，
            /// 用來偵測「Patch 掛載成功但一處都沒替換到」的靜默失效。
            /// </summary>
            public HashSet<Type> PrimaryJobTypes { get; } = new HashSet<Type>();

            /// <summary>
            /// 最近一次 Transpiler 处理后未能在目标方法 IL 中命中的顶层 Job 类型。
            /// 供 <see cref="ConsumeMissedJobTypes"/> 回传给 <see cref="JobPatchHelper.Apply"/> 汇总抛出。
            /// </summary>
            public HashSet<Type> MissedJobTypes { get; } = new HashSet<Type>();
        }

        private static Dictionary<MethodBase, MethodPatchContext> activePatchContexts =
            new Dictionary<MethodBase, MethodPatchContext>();

        private static readonly object _contextLock = new object();

        /// <summary>
        /// 注册替换规则
        /// </summary>
        /// <returns>true 表示映射已成功登记；false 表示参数为空或结构验证未通过，该 Job 不会被替换。</returns>
        public static bool AddReplacementToContext(MethodBase method, Type originalJobType, Type replacementJobType)
        {
            if (method == null || originalJobType == null || replacementJobType == null) return false;

            // --- 步骤 0: 预验证 (v7 Feature) ---
            var validation = JobFieldValidator.ValidateJobReplacement(originalJobType, replacementJobType);
            if (!validation.IsValid)
            {
                ModLog.Error(Tag,
                    $"注册失败 | Job 结构不兼容 {originalJobType.Name} -> {replacementJobType.Name}\n{validation.GetReport()}");
                if (validation.Errors.Count > 0) return false;
            }
            else if (validation.Warnings.Count > 0)
            {
                ModLog.Warn(Tag, $"注册警告 | {originalJobType.Name} -> {replacementJobType.Name}\n{validation.GetReport()}");
            }
            else if (validation.Infos.Count > 0)
            {
#if DEBUG
                ModLog.Info(Tag, $"注册信息 | {originalJobType.Name} -> {replacementJobType.Name}\n{validation.GetReport()}");
#else
                ModLog.Info(Tag, $"注册映射 | {originalJobType.Name} -> {replacementJobType.Name}（隐式类型映射 {validation.ImplicitTypeMapping.Count}，容器 Bitcast 放行 {validation.ContainerPassCount}）");
#endif
            }

            lock (_contextLock)
            {
                if (!activePatchContexts.TryGetValue(method, out MethodPatchContext context))
                {
                    context = new MethodPatchContext();
                    activePatchContexts[method] = context;
                }

                context.JobReplacements[originalJobType] = replacementJobType;
                context.PrimaryJobTypes.Add(originalJobType);

                // 合并验证器发现的隐式类型映射 (例如 private struct 克隆体)
                foreach (var kvp in validation.ImplicitTypeMapping)
                {
                    if (!context.JobReplacements.ContainsKey(kvp.Key))
                    {
                        context.JobReplacements[kvp.Key] = kvp.Value;
                    }
                }

                ModLog.Debug(Tag, $"注册映射 | 方法: {method.Name} └─ Job: {originalJobType.Name} -> {replacementJobType.Name}");

                // 注册字段映射
                void RegisterFields(Type oldType, Type newType)
                {
                    foreach (var oldField in AccessTools.GetDeclaredFields(oldType))
                    {
                        var newField = AccessTools.Field(newType, oldField.Name);
                        if (newField != null)
                        {
                            context.FieldReplacements[oldField] = newField;
                        }
                        else
                        {
                            ModLog.Warn(Tag, $"字段缺失 | 在新Job/结构 {newType.Name} 中未找到字段: {oldField.Name}，可能导致 Patch 失败");
                        }
                    }
                }

                RegisterFields(originalJobType, replacementJobType);

                // 同步注册内部结构体的字段映射，处理自定义结构体嵌套的特殊情况
                foreach (var kvp in validation.ImplicitTypeMapping)
                {
                    RegisterFields(kvp.Key, kvp.Value);
                }
            }

            return true;
        }

        /// <summary>
        /// 清理所有 Patch 上下文缓存
        /// </summary>
        public static void ClearCache()
        {
            lock (_contextLock)
            {
                activePatchContexts.Clear();
                ModLog.Info(Tag, "已清理所有 Patch 上下文缓存");
            }
        }

        /// <summary>
        /// 取出并清空目标方法最近一次 Transpiler 运行中未命中的顶层 Job 类型列表。
        /// 供 <see cref="JobPatchHelper.Apply"/> 在 <c>harmonyInstance.Patch</c> 后立即消费并汇总抛出。
        /// </summary>
        public static List<Type> ConsumeMissedJobTypes(MethodBase method)
        {
            if (method == null) return new List<Type>();

            lock (_contextLock)
            {
                MethodPatchContext context = FindContextLocked(method);
                if (context == null || context.MissedJobTypes.Count == 0)
                    return new List<Type>();

                var missed = new List<Type>(context.MissedJobTypes);
                context.MissedJobTypes.Clear();
                return missed;
            }
        }

        /// <summary>在已持有 <c>_contextLock</c> 时查找方法对应的上下文（含完整参数类型回退匹配，避免同参量重载冲突，确保读写同一实例）。</summary>
        private static MethodPatchContext FindContextLocked(MethodBase method)
        {
            if (method == null) return null;
            if (activePatchContexts.TryGetValue(method, out MethodPatchContext context))
                return context;

            // 模糊匹配回退策略：逐一比对参数类型以区分同参数数量的不同重载
            ParameterInfo[] targetParams = method.GetParameters();
            var fallbackEntry = activePatchContexts.FirstOrDefault(kvp =>
                kvp.Key.Name == method.Name &&
                kvp.Key.DeclaringType == method.DeclaringType &&
                ParametersMatch(kvp.Key.GetParameters(), targetParams));
            return fallbackEntry.Key != null ? fallbackEntry.Value : null;
        }

        private static bool ParametersMatch(ParameterInfo[] a, ParameterInfo[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].ParameterType != b[i].ParameterType)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Harmony Transpiler 核心逻辑
        /// </summary>
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il,
            MethodBase originalMethod)
        {
            var result = TranspilerInternal(instructions, il, originalMethod).ToList();
            return result;
        }

        private static IEnumerable<CodeInstruction> TranspilerInternal(IEnumerable<CodeInstruction> instructions,
            ILGenerator il, MethodBase originalMethod)
        {
            // 安全熔断
            if (Mod.IsUnloading)
            {
                foreach (var i in instructions) yield return i;
                yield break;
            }

            MethodPatchContext context;
            List<Type> primaryJobs = null;
            lock (_contextLock)
            {
                context = FindContextLocked(originalMethod);

                // 在锁内清空本次未命中集合并取快照，供收尾核对与 ConsumeMissedJobTypes 回传；避免与后续注册并发读写
                if (context != null)
                {
                    context.MissedJobTypes.Clear();
                    primaryJobs = context.PrimaryJobTypes.ToList();
                }
            }

            // 无需 Patch，原样返回
            if (context == null || context.JobReplacements.Count == 0)
            {
                foreach (var i in instructions) yield return i;
                yield break;
            }

#if DEBUG
            ModLog.Patch(Tag, $"开始处理方法: {originalMethod.DeclaringType?.Name}.{originalMethod.Name}");
#endif

            var list = instructions.ToList();
            Dictionary<int, LocalBuilder> localRedirects = new Dictionary<int, LocalBuilder>();
            int replacementCount = 0;

            // 記錄本次真正在 IL 中被命中的型別，收尾時與 primaryJobs 比對。
            // 只要某 Job 在任一管道（局部變數／Initobj／欄位／型別引用／泛型參數）被改寫即視為已介入。
            var hitTypes = new HashSet<Type>();

            // ==========================================================================================
            // PHASE 1: 预扫描 (Pre-Scan)
            // ==========================================================================================
#if DEBUG
            ModLog.Debug(Tag, $"  [阶段 1] 预扫描局部变量...");
#endif
            var methodBody = originalMethod.GetMethodBody();
            if (methodBody != null)
            {
                foreach (var localVar in methodBody.LocalVariables)
                {
                    if (localVar.LocalType != null)
                    {
                        if (context.JobReplacements.TryGetValue(localVar.LocalType, out var newType))
                        {
                            localRedirects[localVar.LocalIndex] = il.DeclareLocal(newType);
                            hitTypes.Add(localVar.LocalType);
                            ModLog.Debug(Tag,
                                $"  发现待替换变量 [{localVar.LocalIndex}] | {localVar.LocalType.Name} -> {newType.Name}");
                        }
                    }
                }
            }
            else
            {
                ModLog.Warn(Tag, $"无法获取方法体局部变量信息: {originalMethod.Name}");
            }

            // ==========================================================================================
            // PHASE 2: 指令重写 (Execution)
            // ==========================================================================================
#if DEBUG
            ModLog.Debug(Tag, $"  [阶段 2] 执行指令替换...");
#endif
            for (int i = 0; i < list.Count; i++)
            {
                var instruction = list[i];

                // 1. 拦截 Initobj
                if (instruction.opcode == OpCodes.Initobj &&
                    instruction.operand is Type initType &&
                    context.JobReplacements.TryGetValue(initType, out Type newInitType))
                {
                    var newInst = new CodeInstruction(OpCodes.Initobj, newInitType);
                    newInst.labels = instruction.labels;
                    newInst.blocks = instruction.blocks;
                    yield return newInst;
                    replacementCount++; // Initobj
                    hitTypes.Add(initType);
#if DEBUG
                    ModLog.Debug(Tag, $"    [Initobj] {initType.Name} -> {newInitType.Name}");
#endif
                    continue;
                }

                // 2. 拦截变量操作 (Load/Store/Addr)
                int currentLocIndex = GetLocalIndex(instruction);
                if (currentLocIndex >= 0 &&
                    localRedirects.TryGetValue(currentLocIndex, out LocalBuilder newLocalBuilder))
                {
                    var newInst = new CodeInstruction(instruction.opcode, newLocalBuilder);
                    newInst.opcode = ConvertToLongOpCode(instruction.opcode);
                    newInst.labels = instruction.labels;
                    newInst.blocks = instruction.blocks;
                    yield return newInst;
                    replacementCount++; // LocalVar redirect
                    continue;
                }

                // 3. 字段写入 (Stfld) - 类型不一致时插入 Bitcast 安全位投影
                if (instruction.opcode == OpCodes.Stfld && instruction.operand is FieldInfo oldFieldInfo)
                {
                    if (context.FieldReplacements.TryGetValue(oldFieldInfo, out FieldInfo newFieldInfo))
                    {
                        if (oldFieldInfo.FieldType != newFieldInfo.FieldType)
                        {
                            // 无论是否全局映射，由于托管类型签名不一致，原栈顶对象类型无法安全满足 stfld 校验
                            // 我们必须插入一次显式的安全强转 (Bitcast)
#if DEBUG
                            ModLog.Debug(Tag,
                                $"    [Stfld] 安全位投影 (Bitcast) {oldFieldInfo.FieldType.Name} -> {newFieldInfo.FieldType.Name}");
#endif
                            MethodInfo bitcastDef = typeof(GenericJobReplacePatch).GetMethod("Bitcast",
                                BindingFlags.Public | BindingFlags.Static);
                            MethodInfo bitcastMethod =
                                bitcastDef.MakeGenericMethod(oldFieldInfo.FieldType, newFieldInfo.FieldType);

                            var callInst = new CodeInstruction(OpCodes.Call, bitcastMethod);
                            callInst.labels = instruction.labels; // 转移跳转标签到 call 上
                            callInst.blocks = instruction.blocks; // 例外區塊邊界一併轉移到序列首條
                            yield return callInst; // 栈: [ObjectRef, NewValue]

                            yield return new CodeInstruction(OpCodes.Stfld, newFieldInfo); // []
                            replacementCount++;
                        }
                        else
                        {
                            // 类型一致，直接替换字段引用
                            var newInst = new CodeInstruction(instruction.opcode, newFieldInfo);
                            newInst.labels = instruction.labels;
                            newInst.blocks = instruction.blocks;
                            yield return newInst;
                            replacementCount++; // Stfld (same type)
                        }

                        hitTypes.Add(oldFieldInfo.DeclaringType);
                        continue;
                    }
                }

                // 4. 字段读取 (Ldfld, Ldflda)
                if ((instruction.opcode == OpCodes.Ldfld || instruction.opcode == OpCodes.Ldflda) &&
                    instruction.operand is FieldInfo fieldOp)
                {
                    if (context.FieldReplacements.TryGetValue(fieldOp, out FieldInfo newField))
                    {
                        hitTypes.Add(fieldOp.DeclaringType);

                        if (fieldOp.FieldType != newField.FieldType)
                        {
                            if (instruction.opcode == OpCodes.Ldflda)
                            {
                                ModLog.Warn(Tag,
                                    $"[Ldflda] 字段类型不匹配: {fieldOp.Name} ({fieldOp.FieldType.Name}) -> {newField.Name} ({newField.FieldType.Name})。依赖运行时结构体内存大小一致保证安全");
                                var newInst = instruction;
                                newInst.operand = newField;
                                yield return newInst;
                                continue;
                            }
                            else
                            {
                                // 反向位投影 (Ldfld)
#if DEBUG
                                ModLog.Debug(Tag,
                                    $"    [Ldfld] 安全位投影 (Bitcast) {newField.FieldType.Name} -> {fieldOp.FieldType.Name}");
#endif
                                var newInstLdfld2 = new CodeInstruction(instruction.opcode, newField)
                                {
                                    labels = instruction.labels,
                                    blocks = instruction.blocks
                                };
                                yield return newInstLdfld2; // [NewValue]

                                MethodInfo bitcastDef = typeof(GenericJobReplacePatch).GetMethod("Bitcast",
                                    BindingFlags.Public | BindingFlags.Static);
                                MethodInfo bitcastMethod =
                                    bitcastDef.MakeGenericMethod(newField.FieldType, fieldOp.FieldType);

                                yield return new CodeInstruction(OpCodes.Call, bitcastMethod); // [OldValue]
                                replacementCount++;
                                continue;
                            }
                        }

                        var newInst2 = instruction;
                        newInst2.operand = newField;
                        yield return newInst2;
                        continue;
                    }
                }

                // 5. 泛型与类型引用替换
                {
                    CodeInstruction finalInst = instruction;
                    if (instruction.operand is Type opType &&
                        context.JobReplacements.TryGetValue(opType, out var repType))
                    {
                        finalInst = new CodeInstruction(instruction.opcode, repType);
                        replacementCount++;
                        hitTypes.Add(opType);
#if DEBUG
                        ModLog.Debug(Tag, $"    [TypeRef] {opType.Name} -> {repType.Name}");
#endif
                    }
                    else if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) &&
                             instruction.operand is MethodInfo { IsGenericMethod: not false } method)
                    {
                        var args = method.GetGenericArguments();
                        var newArgs = args.Select(t =>
                            !context.JobReplacements.ContainsKey(t) ? t : context.JobReplacements[t]).ToArray();

                        if (!args.SequenceEqual(newArgs))
                        {
                            try
                            {
                                var newM = method.GetGenericMethodDefinition().MakeGenericMethod(newArgs);
                                finalInst = new CodeInstruction(instruction.opcode, newM);
                                replacementCount++;

                                // 僅在 MakeGenericMethod 成功後才計為命中：
                                // 構造失敗時泛型呼叫仍指向原版 Job，屬未完成替換，須讓收尾核對報出
                                for (int gi = 0; gi < args.Length; gi++)
                                {
                                    if (args[gi] != newArgs[gi]) hitTypes.Add(args[gi]);
                                }

                                ModLog.Debug(Tag, $"    [GenericCall] 更新泛型参数: {method.Name}");
                            }
                            catch (Exception e)
                            {
                                ModLog.Error(Tag, $"构造泛型方法失败: {method.Name}. 错误: {e.Message}");
                            }
                        }
                    }

                    if (finalInst != instruction)
                    {
                        finalInst.labels = instruction.labels;
                        finalInst.blocks = instruction.blocks;
                        yield return finalInst;
                        continue;
                    }
                }

                yield return instruction;
            }

            // ==========================================================================================
            // PHASE 3: 命中核對 (Post-Verify)
            // ==========================================================================================
            // Transpiler 對「一處都沒替換到」是無感的：Harmony 照樣回報掛載成功，遊戲則繼續跑原版 Job。
            // 原版一旦改變 Job 的建構方式（例如把建構抽進 helper 方法、或改用 newobj），
            // 失效會完全靜默。故此處逐一核對顯式註冊的 Job 是否真的被改寫，Release 亦輸出。
            if (primaryJobs != null && primaryJobs.Count > 0)
            {
                var missed = primaryJobs.Where(t => !hitTypes.Contains(t)).ToList();
                if (missed.Count > 0)
                {
                    lock (_contextLock)
                    {
                        foreach (Type missedType in missed)
                            context.MissedJobTypes.Add(missedType);
                    }

                    ModLog.Error(Tag,
                        $"替换未命中 | {originalMethod.DeclaringType?.Name}.{originalMethod.Name} " +
                        $"预期 {primaryJobs.Count} 个 Job，实际命中 {primaryJobs.Count - missed.Count} 个 " +
                        $"└─ 未命中: {string.Join(", ", missed.Select(t => t.Name))} " +
                        "（该方法的原版 Job 仍在运行；请核对原版是否已改变 Job 构建方式）");
                }
#if DEBUG
                else
                {
                    ModLog.Ok(Tag,
                        $"命中核对通过 | {originalMethod.DeclaringType?.Name}.{originalMethod.Name} " +
                        $"({primaryJobs.Count} 个 Job 全部命中, {replacementCount} 处指令替换)");
                }
#endif
            }

#if DEBUG
            ModLog.Ok(Tag, $"方法处理完成 | 发生 {replacementCount} 处关键替换");
#endif
        }

        // --- 辅助函数 ---


        private static bool IsLocalVariableOpCode(OpCode op) =>
            op == OpCodes.Ldloc || op == OpCodes.Ldloc_S ||
            op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 ||
            op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3 ||
            op == OpCodes.Ldloca || op == OpCodes.Ldloca_S ||
            op == OpCodes.Stloc || op == OpCodes.Stloc_S ||
            op == OpCodes.Stloc_0 || op == OpCodes.Stloc_1 ||
            op == OpCodes.Stloc_2 || op == OpCodes.Stloc_3;

        private static int GetLocalIndex(CodeInstruction i)
        {
            if (!IsLocalVariableOpCode(i.opcode)) return -1;

            if (i.operand is LocalBuilder lb) return lb.LocalIndex;
            if (i.operand is LocalVariableInfo lvi) return lvi.LocalIndex;
            if (i.opcode == OpCodes.Ldloc_0 || i.opcode == OpCodes.Stloc_0) return 0;
            if (i.opcode == OpCodes.Ldloc_1 || i.opcode == OpCodes.Stloc_1) return 1;
            if (i.opcode == OpCodes.Ldloc_2 || i.opcode == OpCodes.Stloc_2) return 2;
            if (i.opcode == OpCodes.Ldloc_3 || i.opcode == OpCodes.Stloc_3) return 3;

            if (i.operand != null)
            {
                try
                {
                    return Convert.ToInt32(i.operand);
                }
                catch
                {
                    // Ignore conversion failures, fallback to -1
                }
            }

            return -1;
        }

        private static OpCode ConvertToLongOpCode(OpCode op)
        {
            if (op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3 ||
                op == OpCodes.Ldloc_S) return OpCodes.Ldloc;
            if (op == OpCodes.Stloc_0 || op == OpCodes.Stloc_1 || op == OpCodes.Stloc_2 || op == OpCodes.Stloc_3 ||
                op == OpCodes.Stloc_S) return OpCodes.Stloc;
            if (op == OpCodes.Ldloca_S) return OpCodes.Ldloca;
            return op;
        }

        /// <summary>
        /// 泛型位投影安全强转 (解决 Burst/IL2CPP C++ 严格别名 Strict-Aliasing 导致的随机崩溃内存失效问题)
        /// 此扩展在 IL 阶段替代原始的 <c>Ldloca</c> + <c>Ldobj</c> 非安全强转。
        /// </summary>
        public static unsafe TTo Bitcast<TFrom, TTo>(TFrom source)
            where TFrom : struct
            where TTo : struct
        {
            // 通过 MemCpy 强制原指针位拷贝，不给 C++ 编译器任何进行类型擦除优化的借口
            // 使用 Min(SizeOf<TFrom>, SizeOf<TTo>) 防止 TTo > TFrom 时的 buffer over-read
            TTo dest = default;
            int copyLen = math.min(UnsafeUtility.SizeOf<TFrom>(), UnsafeUtility.SizeOf<TTo>());
            UnsafeUtility.MemCpy(UnsafeUtility.AddressOf(ref dest), UnsafeUtility.AddressOf(ref source),
                copyLen);
            return dest;
        }
    }

// 字段对齐预处理系统
    public class JobFieldValidator
    {
        private static readonly Assembly ModAssembly = typeof(JobFieldValidator).Assembly;

        private static readonly MethodInfo GenericSizeOfMethod = typeof(UnsafeUtility)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == nameof(UnsafeUtility.SizeOf) &&
                                 m.IsGenericMethodDefinition &&
                                 m.GetParameters().Length == 0);

        public class ValidationResult
        {
            public bool IsValid { get; set; } = true;
            public Dictionary<Type, Type> ImplicitTypeMapping { get; } = new Dictionary<Type, Type>();
            public List<string> Errors { get; } = new List<string>();
            public List<string> Warnings { get; } = new List<string>();
            public List<string> Infos { get; } = new List<string>();

            /// <summary>同定义泛型容器 Bitcast 放行次数（不写入 <see cref="ImplicitTypeMapping"/>，供 Release 日志与隐式映射分开计数）。</summary>
            public int ContainerPassCount { get; set; }

            public void Error(string msg)
            {
                IsValid = false;
                Errors.Add($"❌ {msg}");
            }

            public void Warning(string msg) => Warnings.Add($"⚠️ {msg}");

            public void Info(string msg) => Infos.Add($"ℹ️ {msg}");

            public string GetReport()
            {
                var sb = new StringBuilder();
                if (Errors.Count > 0)
                {
                    sb.AppendLine("--- 错误 ---");
                    foreach (var e in Errors) sb.AppendLine(e);
                }

                if (Warnings.Count > 0)
                {
                    sb.AppendLine("--- 警告 ---");
                    foreach (var w in Warnings) sb.AppendLine(w);
                }

                if (Infos.Count > 0)
                {
                    sb.AppendLine("--- 信息 ---");
                    foreach (var i in Infos) sb.AppendLine(i);
                }

                return sb.ToString();
            }
        }

        public static ValidationResult ValidateJobReplacement(Type original, Type replacement)
        {
            var result = new ValidationResult();
            ValidateRecursive(original, replacement, result, new HashSet<Type>(), new Dictionary<(Type, Type), bool>(),
                checkBinaryLayout: false);
            return result;
        }

        private static void ValidateRecursive(
            Type original,
            Type replacement,
            ValidationResult result,
            HashSet<Type> visited,
            Dictionary<(Type, Type), bool> visitedPayload,
            bool checkBinaryLayout)
        {
            if (original == null || replacement == null)
            {
                result.Error("类型为空");
                return;
            }

            if (!visited.Add(original)) return;

            if (!original.IsValueType || !replacement.IsValueType)
            {
                result.Error($"Job 或其包含结构体必须是值类型 (struct): {original.Name}");
                return;
            }

            if (checkBinaryLayout && !ValidateStructBinaryLayout(original, replacement, $"克隆结构体 '{original.Name}'", result))
                return;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                       BindingFlags.DeclaredOnly;
            var fields1 = original.GetFields(flags).OrderBy(f => f.MetadataToken).ToArray();
            var fields2 = replacement.GetFields(flags).OrderBy(f => f.MetadataToken).ToArray();

            if (fields1.Length != fields2.Length)
            {
                result.Error(
                    $"字段数量不匹配 {original.Name} vs {replacement.Name} (原版 {fields1.Length} vs 替换版 {fields2.Length})");
                return;
            }

            for (int i = 0; i < fields1.Length; i++)
            {
                var f1 = fields1[i];
                var f2 = fields2[i];

                // RegisterFields 按字段名绑定：名称不匹配必导致 stfld 漏换与 IL 错乱，升级为 Error
                if (f1.Name != f2.Name)
                    result.Error($"索引 {i} 处的字段名称不匹配 原版 '{f1.Name}' vs 替换版 '{f2.Name}'");

                if (checkBinaryLayout && original.IsExplicitLayout)
                    ValidateExplicitFieldOffset(f1, f2, $"{original.Name}.{f1.Name}", result);

                if (f1.FieldType != f2.FieldType)
                {
                    Type t1 = f1.FieldType;
                    Type t2 = f2.FieldType;

                    // 顶层字段过滤：任何不同的基元、指针或顶层枚举均直接拒绝
                    if (t1.IsPrimitive || t2.IsPrimitive || t1.IsPointer || t2.IsPointer || t1.IsEnum || t2.IsEnum)
                    {
                        result.Error($"字段 '{f1.Name}' 类型不兼容（禁止隐式替换基元/指针/顶层枚举）: {t1} vs {t2}");
                    }
                    // 分支 A：同定义泛型容器（如 NativeQueue<T>.ParallelWriter、NativeReference<T>、NativeParallelQueue<T>.Writer）
                    // 仅验证容器尺寸与载荷 T 布局并放行 stfld Bitcast；容器本身与载荷 T 均绝不写入 ImplicitTypeMapping / JobReplacements
                    else if (IsSameGenericDefinition(t1, t2))
                    {
                        ValidateGenericContainerField(f1.Name, t1, t2, result, visitedPayload);
                    }
                    // 分支 B：非同定义泛型克隆结构体
                    else
                    {
                        ValidateClonedStructField(f1.Name, t1, t2, result, visited, visitedPayload);
                    }
                }
                else if (checkBinaryLayout && !f1.FieldType.IsValueType && !f1.FieldType.IsPointer)
                {
                    // Bitcast 通过 MemCpy 拷贝字节，包含托管引用的结构体不可安全位投影
                    result.Error($"克隆结构体字段 '{original.Name}.{f1.Name}' 包含托管引用类型（不可安全 Bitcast）: {f1.FieldType}");
                }

                CheckAttribute<NativeDisableUnsafePtrRestrictionAttribute>(f1, f2, result);
                CheckAttribute<Unity.Collections.ReadOnlyAttribute>(f1, f2, result);
                CheckAttribute<Unity.Collections.WriteOnlyAttribute>(f1, f2, result);
            }
        }

        /// <summary>
        /// 分支 A：同定义泛型容器校验。
        /// 核验容器本身尺寸一致，并对每对不同的泛型实参执行只读布局校验（不写入 <c>ImplicitTypeMapping</c>）。
        /// </summary>
        private static void ValidateGenericContainerField(
            string fieldName,
            Type t1,
            Type t2,
            ValidationResult result,
            Dictionary<(Type, Type), bool> visitedPayload)
        {
            if (!t1.IsValueType || !t2.IsValueType)
            {
                result.Error($"字段 '{fieldName}' 同定义泛型容器必须是值类型: {t1} vs {t2}");
                return;
            }

            if (!AreTypesSizeEqual(t1, t2))
            {
                result.Error($"字段 '{fieldName}' 泛型容器尺寸不匹配: {t1} vs {t2}");
                return;
            }

            Type[] args1 = t1.GetGenericArguments();
            Type[] args2 = t2.GetGenericArguments();
            if (args1.Length != args2.Length)
            {
                result.Error($"字段 '{fieldName}' 泛型容器实参数量不匹配: {t1} vs {t2}");
                return;
            }

            bool allPayloadsValid = true;
            for (int i = 0; i < args1.Length; i++)
            {
                if (args1[i] == args2[i]) continue;
                if (!ValidateClonedPayloadLayout(args1[i], args2[i], $"{fieldName}<T{i}>", result, visitedPayload))
                    allPayloadsValid = false;
            }

            if (allPayloadsValid)
            {
                result.ContainerPassCount++;
                result.Info(
                    $"检测到同定义泛型容器 Bitcast 放行（载荷布局已校验，不写入 JobReplacements）: {fieldName} ({t1.Name} -> {t2.Name})");
            }
        }

        /// <summary>
        /// 分支 B：非同定义泛型克隆结构体校验。
        /// 拒绝 System / System.* / Unity / Unity.* 命名空间，要求替换侧归属 <see cref="ModAssembly"/> 且双方不在同一程序集，
        /// 核验尺寸一致后写入 <c>ImplicitTypeMapping</c> 并递归核验其字段。
        /// </summary>
        private static void ValidateClonedStructField(
            string fieldName,
            Type t1,
            Type t2,
            ValidationResult result,
            HashSet<Type> visited,
            Dictionary<(Type, Type), bool> visitedPayload)
        {
            if (!t1.IsValueType || !t2.IsValueType)
            {
                result.Error($"字段 '{fieldName}' 类型严重不匹配（非值类型）: {t1} vs {t2}");
                return;
            }

            if (IsForbiddenImplicitNamespace(t1) || IsForbiddenImplicitNamespace(t2))
            {
                result.Error($"字段 '{fieldName}' 禁止隐式映射 System/Unity 命名空间类型: {t1} vs {t2}");
                return;
            }

            if (t2.Assembly != ModAssembly || t1.Assembly == t2.Assembly)
            {
                result.Error(
                    $"字段 '{fieldName}' 隐式结构体替换归属不合法（替换侧须属 Mod 程序集且与原版异源）: {t1} ({t1.Assembly.GetName().Name}) vs {t2} ({t2.Assembly.GetName().Name})");
                return;
            }

            if (!AreTypesSizeEqual(t1, t2))
            {
                result.Error($"字段 '{fieldName}' 克隆结构体尺寸不匹配: {t1} vs {t2}");
                return;
            }

            if (!ValidateStructBinaryLayout(t1, t2, $"字段 '{fieldName}' 克隆结构体", result))
                return;

            bool isNewMapping = false;
            if (result.ImplicitTypeMapping.TryGetValue(t1, out Type existing))
            {
                if (existing != t2)
                {
                    result.Error($"字段 '{fieldName}' 隐式结构体映射冲突：{t1.Name} 已映射到 {existing.Name}，不可同时映射到 {t2.Name}");
                    return;
                }
            }
            else
            {
                // 先占位以便递归时检测映射冲突；若子字段校验失败则回滚，不残留无效映射与放行 Info
                result.ImplicitTypeMapping[t1] = t2;
                isNewMapping = true;
            }

            int errorsBefore = result.Errors.Count;
            ValidateRecursive(t1, t2, result, visited, visitedPayload, checkBinaryLayout: true);

            if (isNewMapping)
            {
                if (result.Errors.Count > errorsBefore)
                {
                    result.ImplicitTypeMapping.Remove(t1);
                }
                else
                {
                    result.Info($"检测到类型替换 (克隆结构体): {t1.Name} -> {t2.Name}。已自动建立映射。");
                }
            }
        }

        /// <summary>
        /// 只读校验泛型容器的克隆载荷类型 <paramref name="origPayload"/> 与 <paramref name="replPayload"/> 的内存布局：
        /// 归属、尺寸、显式布局、字段数量/顺序/名称/类型，以及嵌套克隆枚举的底层类型与全部成员名/数值。
        /// 绝不向 <c>ImplicitTypeMapping</c> 写入任何条目。
        /// </summary>
        private static bool ValidateClonedPayloadLayout(
            Type origPayload,
            Type replPayload,
            string fieldPath,
            ValidationResult result,
            Dictionary<(Type, Type), bool> visitedPayload)
        {
            if (origPayload == null || replPayload == null)
            {
                result.Error($"载荷 '{fieldPath}' 类型为空");
                return false;
            }

            if (origPayload == replPayload) return true;
            var pair = (origPayload, replPayload);
            if (visitedPayload.TryGetValue(pair, out bool cachedResult))
                return cachedResult;

            // 先占位 true 打破潜在递归环，校验完成后回写实际结论（防止同类第二个字段误记放行 Info）
            visitedPayload[pair] = true;
            bool valid = ValidateClonedPayloadLayoutCore(origPayload, replPayload, fieldPath, result, visitedPayload);
            visitedPayload[pair] = valid;
            return valid;
        }

        private static bool ValidateClonedPayloadLayoutCore(
            Type origPayload,
            Type replPayload,
            string fieldPath,
            ValidationResult result,
            Dictionary<(Type, Type), bool> visitedPayload)
        {
            if (origPayload.IsPointer || replPayload.IsPointer || origPayload.IsPrimitive || replPayload.IsPrimitive)
            {
                result.Error($"载荷 '{fieldPath}' 禁止替换基元或指针类型: {origPayload} vs {replPayload}");
                return false;
            }

            if (!origPayload.IsValueType || !replPayload.IsValueType)
            {
                result.Error($"载荷 '{fieldPath}' 必须是值类型: {origPayload} vs {replPayload}");
                return false;
            }

            // 克隆枚举（如 FactorItem.m_Factor 的 HappinessFactor）
            if (origPayload.IsEnum || replPayload.IsEnum)
            {
                if (!origPayload.IsEnum || !replPayload.IsEnum)
                {
                    result.Error($"载荷 '{fieldPath}' 枚举类型不匹配: {origPayload} vs {replPayload}");
                    return false;
                }

                if (IsForbiddenImplicitNamespace(origPayload) || IsForbiddenImplicitNamespace(replPayload))
                {
                    result.Error($"载荷 '{fieldPath}' 禁止克隆 System/Unity 命名空间枚举: {origPayload} vs {replPayload}");
                    return false;
                }

                if (replPayload.Assembly != ModAssembly || origPayload.Assembly == replPayload.Assembly)
                {
                    result.Error(
                        $"载荷 '{fieldPath}' 克隆枚举归属不合法（替换侧须属 Mod 程序集且与原版异源）: {origPayload} vs {replPayload}");
                    return false;
                }

                return ValidateClonedEnum(origPayload, replPayload, fieldPath, result);
            }

            // 载荷本身为嵌套的同定义泛型容器（如 NativeArray<NativeReference<ClonedStruct>>）
            if (IsSameGenericDefinition(origPayload, replPayload))
            {
                if (!AreTypesSizeEqual(origPayload, replPayload))
                {
                    result.Error($"载荷 '{fieldPath}' 嵌套泛型容器尺寸不匹配: {origPayload} vs {replPayload}");
                    return false;
                }

                Type[] subArgs1 = origPayload.GetGenericArguments();
                Type[] subArgs2 = replPayload.GetGenericArguments();
                if (subArgs1.Length != subArgs2.Length)
                {
                    result.Error($"载荷 '{fieldPath}' 嵌套泛型实参数量不匹配: {origPayload} vs {replPayload}");
                    return false;
                }

                bool ok = true;
                for (int i = 0; i < subArgs1.Length; i++)
                {
                    if (subArgs1[i] == subArgs2[i]) continue;
                    if (!ValidateClonedPayloadLayout(subArgs1[i], subArgs2[i], $"{fieldPath}<T{i}>", result, visitedPayload))
                        ok = false;
                }

                return ok;
            }

            // 普通克隆结构体载荷
            if (IsForbiddenImplicitNamespace(origPayload) || IsForbiddenImplicitNamespace(replPayload))
            {
                result.Error($"载荷 '{fieldPath}' 禁止克隆 System/Unity 命名空间结构体: {origPayload} vs {replPayload}");
                return false;
            }

            if (replPayload.Assembly != ModAssembly || origPayload.Assembly == replPayload.Assembly)
            {
                result.Error(
                    $"载荷 '{fieldPath}' 克隆结构体归属不合法（替换侧须属 Mod 程序集且与原版异源）: {origPayload} ({origPayload.Assembly.GetName().Name}) vs {replPayload} ({replPayload.Assembly.GetName().Name})");
                return false;
            }

            if (!AreTypesSizeEqual(origPayload, replPayload))
            {
                result.Error($"载荷 '{fieldPath}' 克隆结构体尺寸不匹配: {origPayload} vs {replPayload}");
                return false;
            }

            if (!ValidateStructBinaryLayout(origPayload, replPayload, $"载荷 '{fieldPath}'", result))
                return false;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                       BindingFlags.DeclaredOnly;
            var fields1 = origPayload.GetFields(flags).OrderBy(f => f.MetadataToken).ToArray();
            var fields2 = replPayload.GetFields(flags).OrderBy(f => f.MetadataToken).ToArray();

            if (fields1.Length != fields2.Length)
            {
                result.Error(
                    $"载荷 '{fieldPath}' 字段数量不匹配 {origPayload.Name} vs {replPayload.Name} (原版 {fields1.Length} vs 替换版 {fields2.Length})");
                return false;
            }

            bool layoutValid = true;
            for (int i = 0; i < fields1.Length; i++)
            {
                FieldInfo pf1 = fields1[i];
                FieldInfo pf2 = fields2[i];

                if (pf1.Name != pf2.Name)
                {
                    result.Error($"载荷 '{fieldPath}' 索引 {i} 处字段名称不匹配 原版 '{pf1.Name}' vs 替换版 '{pf2.Name}'");
                    layoutValid = false;
                }

                if (origPayload.IsExplicitLayout)
                {
                    if (!ValidateExplicitFieldOffset(pf1, pf2, $"{fieldPath}.{pf1.Name}", result))
                        layoutValid = false;
                }

                if (pf1.FieldType != pf2.FieldType)
                {
                    if (!ValidateClonedPayloadLayout(pf1.FieldType, pf2.FieldType, $"{fieldPath}.{pf1.Name}", result, visitedPayload))
                        layoutValid = false;
                }
                else if (!pf1.FieldType.IsValueType && !pf1.FieldType.IsPointer)
                {
                    result.Error($"载荷 '{fieldPath}.{pf1.Name}' 包含托管引用类型（不可安全 Bitcast）: {pf1.FieldType}");
                    layoutValid = false;
                }
            }

            return layoutValid;
        }

        /// <summary>
        /// 校验参与 Bitcast 或共享原生内存的两个值类型在 StructLayout（Auto/Sequential/Explicit）与 Pack 上是否一致，
        /// 防止总 SizeOf 巧合相同但字段偏移错位（如 Pack=1 Size=12 vs 默认 Sequential Size=12）。
        /// </summary>
        private static bool ValidateStructBinaryLayout(Type orig, Type repl, string label, ValidationResult result)
        {
            TypeAttributes layout1 = orig.Attributes & TypeAttributes.LayoutMask;
            TypeAttributes layout2 = repl.Attributes & TypeAttributes.LayoutMask;
            if (layout1 != layout2)
            {
                result.Error($"{label} StructLayout 布局模式不匹配: {orig} ({layout1}) vs {repl} ({layout2})");
                return false;
            }

            int pack1 = orig.StructLayoutAttribute?.Pack ?? 0;
            int pack2 = repl.StructLayoutAttribute?.Pack ?? 0;
            if (pack1 != pack2)
            {
                result.Error($"{label} StructLayout 对齐粒度 (Pack) 不匹配: {orig} (Pack={pack1}) vs {repl} (Pack={pack2})");
                return false;
            }

            return true;
        }

        private static bool ValidateExplicitFieldOffset(FieldInfo f1, FieldInfo f2, string fieldPath, ValidationResult result)
        {
            int? off1 = f1.GetCustomAttribute<FieldOffsetAttribute>()?.Value;
            int? off2 = f2.GetCustomAttribute<FieldOffsetAttribute>()?.Value;
            if (!off1.HasValue || !off2.HasValue || off1.Value != off2.Value)
            {
                result.Error($"显式布局字段 '{fieldPath}' 偏移不匹配: {off1?.ToString() ?? "null"} vs {off2?.ToString() ?? "null"}");
                return false;
            }

            return true;
        }

        /// <summary>校验克隆枚举的底层类型、成员数量、成员名称与底层数值是否逐项一致。</summary>
        private static bool ValidateClonedEnum(Type origEnum, Type replEnum, string fieldPath, ValidationResult result)
        {
            Type underlying1 = Enum.GetUnderlyingType(origEnum);
            Type underlying2 = Enum.GetUnderlyingType(replEnum);
            if (underlying1 != underlying2)
            {
                result.Error($"载荷 '{fieldPath}' 克隆枚举底层类型不匹配: {origEnum} ({underlying1.Name}) vs {replEnum} ({underlying2.Name})");
                return false;
            }

            var map1 = ReadEnumMembers(origEnum);
            var map2 = ReadEnumMembers(replEnum);

            bool valid = true;
            if (map1.Count != map2.Count)
            {
                result.Error(
                    $"载荷 '{fieldPath}' 克隆枚举成员数量不匹配 {origEnum.Name} vs {replEnum.Name} (原版 {map1.Count} vs 替换版 {map2.Count})");
                valid = false;
            }

            foreach (var kvp in map1)
            {
                if (!map2.TryGetValue(kvp.Key, out object replVal))
                {
                    result.Error($"载荷 '{fieldPath}' 克隆枚举 {replEnum.Name} 缺少原版成员 '{kvp.Key}' = {kvp.Value}");
                    valid = false;
                }
                else if (!Equals(kvp.Value, replVal))
                {
                    result.Error(
                        $"载荷 '{fieldPath}' 克隆枚举成员 '{kvp.Key}' 数值不匹配: 原版 {kvp.Value} vs 替换版 {replVal}");
                    valid = false;
                }
            }

            foreach (var kvp in map2)
            {
                if (!map1.ContainsKey(kvp.Key))
                {
                    result.Error($"载荷 '{fieldPath}' 克隆枚举 {replEnum.Name} 存在原版未定义的成员 '{kvp.Key}' = {kvp.Value}");
                    valid = false;
                }
            }

            return valid;
        }

        private static Dictionary<string, object> ReadEnumMembers(Type enumType)
        {
            var members = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (FieldInfo f in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.IsLiteral)
                    members[f.Name] = f.GetRawConstantValue();
            }

            return members;
        }

        private static bool IsSameGenericDefinition(Type t1, Type t2) =>
            t1.IsGenericType && t2.IsGenericType && t1.GetGenericTypeDefinition() == t2.GetGenericTypeDefinition();

        private static bool IsForbiddenImplicitNamespace(Type type)
        {
            string ns = type.Namespace;
            if (string.IsNullOrEmpty(ns)) return false;
            return ns == "System" ||
                   ns.StartsWith("System.", StringComparison.Ordinal) ||
                   ns == "Unity" ||
                   ns.StartsWith("Unity.", StringComparison.Ordinal);
        }

        private static bool AreTypesSizeEqual(Type t1, Type t2)
        {
            if (!t1.IsValueType || !t2.IsValueType) return false;
            return TryGetTypeSize(t1, out int size1) && TryGetTypeSize(t2, out int size2) && size1 == size2;
        }

        private static bool TryGetTypeSize(Type type, out int size)
        {
            size = 0;
            if (type == null || !type.IsValueType) return false;

            try
            {
                size = UnsafeUtility.SizeOf(type);
                return true;
            }
            catch
            {
                // 回退至泛型 UnsafeUtility.SizeOf<T>()（纯 IL sizeof，兼容泛型容器及非 Unity 宿主）
            }

            if (GenericSizeOfMethod != null && !type.ContainsGenericParameters)
            {
                try
                {
                    size = (int)GenericSizeOfMethod.MakeGenericMethod(type).Invoke(null, null);
                    return true;
                }
                catch
                {
                    // 继续尝试 Marshal.SizeOf
                }
            }

            try
            {
                size = Marshal.SizeOf(type);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void CheckAttribute<T>(FieldInfo f1, FieldInfo f2, ValidationResult result)
            where T : Attribute
        {
            bool has1 = f1.GetCustomAttribute<T>() != null;
            bool has2 = f2.GetCustomAttribute<T>() != null;
            if (has1 != has2)
            {
                result.Warning(
                    $"特性不匹配 '{f1.Name}': [{typeof(T).Name}] 原版{(has1 ? "有" : "无")} vs 替换版{(has2 ? "有" : "无")}");
            }
        }
    }
}
