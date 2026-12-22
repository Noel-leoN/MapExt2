// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game;
using HarmonyLib;
using MapExtPDX.MapExt.Core;

namespace MapExtPDX.MapExt.ReBurstSystem.Core
{
    public static class JobPatchHelper
    {
        private const string Tag = nameof(JobPatchHelper);
        private static readonly Assembly GameAssembly = typeof(GameSystemBase).Assembly;
        private static readonly Assembly SelfAssembly = typeof(JobPatchHelper).Assembly;
        private static readonly ConcurrentDictionary<(Assembly, string), Type> TypeCache = new();

        private class ResolvedTargetContext
        {
            public JobPatchTarget Target;
            public MethodInfo Method;
            public Type OriginalType;
            public Type ReplacementType;
            public bool IsValid;

            /// <summary>解析失敗的原因（IsValid 為 true 時為 null）。</summary>
            public string SkipReason;
        }


        /// <summary>
        /// 核心入口：应用一组补丁目标
        /// <para>逐个方法尽力挂载，已挂上的保留；结束时若有挂载失败、解析跳过、注册被拒或替换未命中，
        /// 汇总抛出 <see cref="InvalidOperationException"/>——部分成功也算失败。
        /// 是否降级由调用方决定：地图尺寸 Job（PatchManager 的关键补丁集）会让本会话降级，
        /// 需求 Job 与污染写入 Job（替换声明 DemandJobs、PollutionJobs）只记入注册表的失败清单。</para>
        /// </summary>
        public static void Apply(Harmony harmonyInstance, IEnumerable<JobPatchTarget> targets)
        {
            if (harmonyInstance == null)
                throw new ArgumentNullException(nameof(harmonyInstance), "Harmony 实例为空，无法应用补丁");

            if (targets == null || !targets.Any())
            {
                // 不可靜默返回：目標列表為空意味著整批 Job 替換完全不掛載，
                // 而下游沒有任何其他信號會反映這件事——ModeE 的 Eco 替換就曾因此長期無聲失效。
                throw new InvalidOperationException("未提供任何 Job 替换目标，本批次不挂载 Transpiler — 请检查目标生成条件");
            }

            var targetList = targets.ToList();
            ModLog.Debug(Tag, $"正在预处理 {targetList.Count} 个 Job 替换目标...");

            // 1. 解析与分组
            // 解析失敗的目標必須計數並上報：這些目標全靠字串／反射定位，
            // 遊戲改名時編譯不報錯，若在此靜默丟棄，該系統會無聲退回原版行為。
            var resolved = targetList.Select(ResolveTarget).ToList();
            var skipped = resolved.Where(x => !x.IsValid).ToList();
            var methodGroups = resolved
                .Where(x => x.IsValid)
                .GroupBy(x => x.Method);

            int successMethods = 0;
            int failMethods = 0;
            var succeededNames = new List<string>();

            // 結構驗證未通過而被拒絕註冊的 Job。與 skipped 不同：這些目標反射解析成功，
            // 是欄位結構對不上原版。此時 Transpiler 仍會掛載，同方法內其餘 Job 照常替換。
            var rejected = new List<string>();

            // Transpiler 挂载成功但未在目标方法 IL 中命中的顶层 Job（对应原版 Job 仍在运行）。
            var missedJobs = new List<string>();

            // 2. 按方法应用 Patch
            foreach (var group in methodGroups)
            {
                var method = group.Key;
                try
                {
                    foreach (var item in group)
                    {
                        if (!GenericJobReplacePatch.AddReplacementToContext(method, item.OriginalType,
                                item.ReplacementType))
                        {
                            rejected.Add($"{method.DeclaringType?.Name}.{method.Name} → {item.OriginalType.Name}");
                        }
                    }

                    harmonyInstance.Patch(method,
                        transpiler: new HarmonyMethod(typeof(GenericJobReplacePatch),
                            nameof(GenericJobReplacePatch.Transpiler)));

                    List<Type> missed = GenericJobReplacePatch.ConsumeMissedJobTypes(method);
                    foreach (Type missedType in missed)
                    {
                        missedJobs.Add($"{method.DeclaringType?.Name}.{method.Name} → {missedType.Name}");
                    }

                    successMethods++;
                    succeededNames.Add($"{method.DeclaringType?.Name}.{method.Name}");
                    ModLog.Debug(Tag, $"已挂载 Patch: {method.DeclaringType?.Name}.{method.Name}");
                }
                catch (Exception ex)
                {
                    failMethods++;
                    ModLog.Error(Tag, $"挂载失败: {method.Name}. {ex.Message}");
                }
            }

            // Release 下输出汇总报告
            ModLog.Report(Tag, "Job Transpiler 挂载汇总", rb =>
            {
                rb.Stat("成功", successMethods);
                rb.Stat("失败", failMethods);
                rb.Stat("跳过", skipped.Count);
                rb.Stat("注册被拒", rejected.Count);
                rb.Stat("替换未命中", missedJobs.Count);
#if DEBUG
                foreach (var name in succeededNames)
                    rb.Item(name);
                foreach (var s in skipped)
                    rb.Item($"[跳过] {s.Target.TargetTypeName}.{s.Target.TargetMethodName} → {s.SkipReason}");
                foreach (var m in missedJobs)
                    rb.Item($"[未命中] {m}");
#endif
            });

            // 註冊被拒必須在 Release 獨立報出：AddReplacementToContext 內那條 Error 混在
            // 逐條註冊日誌中間，且該方法的 Transpiler 依然掛載，會形成原版 Job 與替換版並存的部分替換。
            if (rejected.Count > 0)
            {
                ModLog.Error(Tag, $"有 {rejected.Count} 个 Job 因结构验证未通过而未注册，" +
                                  $"其所在方法已挂载 Transpiler，可能形成部分替换：{string.Join("、", rejected)}");
            }

            if (missedJobs.Count > 0)
            {
                ModLog.Error(Tag, $"有 {missedJobs.Count} 个 Job 在 Transpiler 阶段未命中目标方法 IL，" +
                                  $"对应原版 Job 仍在运行：{string.Join("、", missedJobs)}");
            }

            // 跳过项在 Release 也必须可见：ModLog.Debug 带 [Conditional("DEBUG")]，
            // 正式版看不到逐条明细，故在此补一条聚合 Warn 以便游戏版本升级后第一时间发现目标失效。
            if (skipped.Count > 0)
            {
                var preview = string.Join("、", skipped
                    .Take(3)
                    .Select(s => $"{s.Target.TargetTypeName}.{s.Target.TargetMethodName}"));
                if (skipped.Count > 3) preview += $" 等 {skipped.Count} 项";
                ModLog.Warn(Tag, $"有 {skipped.Count} 个 Job 目标解析失败，已退回原版行为：{preview}" +
                                 "（多为游戏版本升级导致的类型／方法改名）");
            }

            if (failMethods > 0 || skipped.Count > 0 || rejected.Count > 0 || missedJobs.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Job 替换不完整：挂载失败 {failMethods}、解析跳过 {skipped.Count}、注册被拒 {rejected.Count}、替换未命中 {missedJobs.Count}");
            }
        }

        // 解析逻辑
        private static ResolvedTargetContext ResolveTarget(JobPatchTarget t)
        {
            Assembly hintAssembly = FindLoadedAssembly(t.TargetAssemblyName);
            Assembly targetPrimary = hintAssembly ?? GameAssembly;
            Type targetType = ResolveTypeRobust(t.TargetTypeName, targetPrimary);
            MethodInfo method = null;

            // 尝试解析方法
            if (targetType != null)
            {
                if (t.MethodParamTypes != null && t.MethodParamTypes.Length > 0)
                {
                    var paramTypes = t.MethodParamTypes.Select(pt => ResolveTypeRobust(pt)).ToArray();
                    if (paramTypes.All(pt => pt != null))
                        method = AccessTools.Method(targetType, t.TargetMethodName, paramTypes);
                }
                else
                {
                    method = AccessTools.Method(targetType, t.TargetMethodName);
                }

                if (method == null) method = AccessTools.DeclaredMethod(targetType, t.TargetMethodName);
            }

            Type oldJob = (method != null) ? ResolveTypeRobust(t.OriginalJobFullName, targetPrimary) : null;
            Type newJob = (oldJob != null) ? ResolveTypeRobust(t.ReplacementJobFullName, SelfAssembly) : null;

            bool valid = method != null && oldJob != null && newJob != null;
            string skipReason = null;

            if (!valid)
            {
                // 构建详细错误信息，方便排查
                if (targetType == null) skipReason = $"[类型未找到 {t.TargetTypeName}]";
                else if (method == null) skipReason = $"[方法未找到 {t.TargetMethodName}]";
                else if (oldJob == null) skipReason = $"[原Job未找到 {t.OriginalJobFullName}]";
                else skipReason = $"[新Job未找到 {t.ReplacementJobFullName}]";
                ModLog.Debug(Tag, $"跳过无效目标: {t.TargetTypeName}.{t.TargetMethodName} -> 原因: {skipReason}");
            }

            return new ResolvedTargetContext
            {
                Target = t,
                Method = method,
                OriginalType = oldJob,
                ReplacementType = newJob,
                IsValid = valid,
                SkipReason = skipReason
            };
        }

        private static Assembly FindLoadedAssembly(string assemblyName)
        {
            if (string.IsNullOrEmpty(assemblyName)) return null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(asm.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase))
                    return asm;
            }
            return null;
        }

        private static Type ResolveTypeRobust(string typeName, Assembly primaryAssembly = null)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            var cacheKey = (primaryAssembly, typeName);
            if (TypeCache.TryGetValue(cacheKey, out var cached)) return cached;

            string nestedStyle = null;
            if (typeName.Contains('.') && !typeName.Contains('+'))
            {
                // 尝试自动修复嵌套类符号 (Namespace.Class.Inner -> Namespace.Class+Inner)
                int lastDot = typeName.LastIndexOf('.');
                nestedStyle = typeName.Substring(0, lastDot) + "+" + typeName.Substring(lastDot + 1);
            }

            // 先在已知程序集内 O(1) 查找（含嵌套类写法），避免 AccessTools.TypeByName 反复遍历全 AppDomain
            Type t = TryGetFromKnownAssemblies(typeName, primaryAssembly)
                     ?? (nestedStyle != null ? TryGetFromKnownAssemblies(nestedStyle, primaryAssembly) : null)
                     // 兜底保留 Harmony 全域扫描，兼容未来类型迁移到其他程序集
                     ?? AccessTools.TypeByName(typeName)
                     ?? (nestedStyle != null ? AccessTools.TypeByName(nestedStyle) : null);

            // 仅缓存解析成功的类型，避免固化潜在的瞬时未命中
            if (t != null) TypeCache.TryAdd(cacheKey, t);
            return t;
        }

        private static Type TryGetFromKnownAssemblies(string typeName, Assembly primaryAssembly)
        {
            Type t = primaryAssembly?.GetType(typeName, throwOnError: false);
            if (t != null) return t;

            if (primaryAssembly != GameAssembly)
            {
                t = GameAssembly.GetType(typeName, throwOnError: false);
                if (t != null) return t;
            }

            if (primaryAssembly != SelfAssembly)
            {
                t = SelfAssembly.GetType(typeName, throwOnError: false);
                if (t != null) return t;
            }

            return null;
        }
    }
}
