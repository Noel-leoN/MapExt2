using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using Colossal.Core;
using Colossal.IO.AssetDatabase;
using Game.SceneFlow;
using HarmonyLib;
using SimpleFastLoad.Core;

namespace SimpleFastLoad.Patches
{
    /// <summary>
    /// M1：按调用方白名单压缩 <see cref="MainThreadDispatcher.WaitXFrames(int)"/> 的让帧（计划 §4 1.2、红线 6、D8）。
    /// <para>
    /// 只处理两个调用方，其余调用原样放行：启动时的 <c>GameManager.LoadPrefabs</c>（每 42 个预制体让 8 帧），
    /// 以及 PDX Mod 激活本地函数 <c>OnEntryIsInActivePlaysetChanged</c>（每批 128 个预制体后、每个 Mod 末尾各让 4 帧；
    /// Defer 启动、游戏内切换播放集与单个 Mod 启停都经过它）。调用方按红线 6 扫描栈顶取首个业务帧，与安装时解析的两个状态机类型比对。
    /// </para>
    /// <para>
    /// <c>LoadPrefabs</c>：以主线程帧级共享时间戳计时（<c>UpdateWaitFrameCount</c> 前缀每帧刷新），本帧已用时间未超预算时
    /// 直接返回已完成的 <see cref="Task"/>、接着加载下一批，超预算时改为让 1 帧。Preload 下代码 Mod 在 <c>LoadPrefabs</c> 之前
    /// 已经初始化，合批只改变每次世界更新要处理的新预制体数量。
    /// </para>
    /// <para>
    /// 激活本地函数：一律改为让 1 帧、不跳过（2026-12-17 修订 D8）。它末尾的等待之后紧接 <c>ModManager.Initialize</c> 与
    /// <c>AddUIModule</c>；保留至少 1 次世界更新，新加入的预制体先经 <c>PrefabInitializeSystem</c> 处理、再初始化代码 Mod（原版为 4 次）。
    /// </para>
    /// </summary>
    public static class FrameBudgetPatch
    {
        #region Constants

        /// <summary>
        /// 模块注册名。
        /// </summary>
        public const string ModuleName = "M1:FrameBudget";

        // 1.7.0f 基线：0.3 起每局启动诊断一致（SimpleFastLoad.log 的 [IlFingerprint] M1 行）
        private const string ExpectedWaitXFramesSha256 = "9ff66953d430de2739c5e78389ffd59e1f8b91c4c835c1edc288378b9ef089f7";

        // 白名单状态机 MoveNext 中调用 WaitXFrames 的位置数（GameManager.cs L2035；L1696 与 L1721）。
        // 原版在这两个函数里增删等待时停用本模块，避免把有实际用途的新等待一并压缩
        private const int ExpectedLoadPrefabsWaitCalls = 1;
        private const int ExpectedActivationWaitCalls = 2;

        private const string ActivationLocalFunctionName = "OnEntryIsInActivePlaysetChanged";

        private const BindingFlags InstanceAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags StaticPublic = BindingFlags.Static | BindingFlags.Public;
        private const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
        private static readonly Assembly SelfAssembly = typeof(FrameBudgetPatch).Assembly;

        #endregion

        #region Fields

        // --- 运行期状态（统计以外的字段只在主线程读写） ---
        private static volatile bool s_Active;
        private static volatile bool s_Installed;
        private static int s_Disabled;
        private static MethodInfo s_WaitXFramesMethod;
        private static Type s_LoadPrefabsStateMachine;
        private static Type s_ActivationStateMachine;
        private static int s_BudgetMsLoading;
        private static int s_BudgetMsMenu;
        private static long s_BudgetTicksLoading;
        private static long s_BudgetTicksMenu;

        // 帧级共享时间戳：UpdateWaitFrameCount 前缀每帧刷新；本帧首个白名单调用早于刷新时按 Time.frameCount 补刷
        private static int s_LastFrameCount = -1;
        private static long s_FrameStartTimestamp;

        // --- 统计 ---
        private static readonly CallerStats s_LoadPrefabsStats = new CallerStats();
        private static readonly CallerStats s_ActivationStats = new CallerStats();
        private static long s_PassThrough;
        private static long s_NonMainThread;
        private static long s_Errors;

        // LoadPrefabs 每次实际让帧时本帧已用的时间，用于按实测定预算
        private static long s_YieldCount;
        private static long s_YieldElapsedTicks;
        private static long s_YieldElapsedMaxTicks;

        /// <summary>
        /// 本会话是否已安装 M1（卸载后仍为 <c>true</c>，供退出报告读取统计）。
        /// </summary>
        public static bool IsInstalled => s_Installed;

        #endregion

        #region Lifecycle

        /// <summary>
        /// 安装 M1 补丁并返回卸载清理委托。
        /// 补丁目标缺失、<c>WaitXFrames</c> IL 指纹不符、白名单状态机未唯一命中或其中的等待位置数变化时抛出
        /// <see cref="ModuleGuardException"/>（引导器只记一行 WARN 并停用本模块）；其余挂载失败照常抛出，由引导器撤下已挂上的补丁。
        /// </summary>
        public static Action Install(Harmony harmony, FastLoadConfig config)
        {
            if (harmony == null)
            {
                throw new ArgumentNullException(nameof(harmony));
            }

            FastLoadConfig effectiveConfig = config ?? FastLoadConfig.CreateDefault();

            // === 目标解析 ===
            MethodInfo waitXFrames = typeof(MainThreadDispatcher).GetMethod(
                "WaitXFrames",
                StaticPublic,
                null,
                new[] { typeof(int) },
                null);
            MethodInfo updateWaitFrameCount = typeof(MainThreadDispatcher).GetMethod(
                "UpdateWaitFrameCount",
                StaticNonPublic,
                null,
                Type.EmptyTypes,
                null);
            RequireTarget(waitXFrames, "MainThreadDispatcher.WaitXFrames(int)");
            RequireTarget(updateWaitFrameCount, "MainThreadDispatcher.UpdateWaitFrameCount");
            if (waitXFrames.ReturnType != typeof(Task))
            {
                throw new ModuleGuardException(
                    $"MainThreadDispatcher.WaitXFrames 的返回类型为 {waitXFrames.ReturnType}（应为 Task），M1 不启用");
            }

            // === IL 指纹：本模块会代原方法返回已完成的 Task，原方法有改动即停用 ===
            string actualSha;
            try
            {
                actualSha = IlFingerprint.ComputeSha256(waitXFrames);
            }
            catch (Exception ex)
            {
                actualSha = "计算失败(" + ex.GetType().Name + ")";
            }

            if (!string.Equals(actualSha, ExpectedWaitXFramesSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new ModuleGuardException(
                    $"MainThreadDispatcher.WaitXFrames IL 指纹不符（期望 {ExpectedWaitXFramesSha256}，实际 {actualSha}），M1 不启用");
            }

            // === 白名单状态机：递归扫描 GameManager 嵌套类型，激活本地函数须唯一命中 ===
            ResolveWhitelistTypes(out Type loadPrefabsStateMachine, out Type activationStateMachine, out int activationMatches);
            if (loadPrefabsStateMachine == null)
            {
                throw new ModuleGuardException("未找到 GameManager.LoadPrefabs 的 async 状态机，M1 不启用");
            }

            if (activationStateMachine == null)
            {
                throw new ModuleGuardException(
                    $"激活本地函数 {ActivationLocalFunctionName} 的状态机未唯一命中（matches={activationMatches}），M1 不启用");
            }

            RequireWaitCallCount(loadPrefabsStateMachine, waitXFrames, ExpectedLoadPrefabsWaitCalls, "GameManager.LoadPrefabs");
            RequireWaitCallCount(activationStateMachine, waitXFrames, ExpectedActivationWaitCalls, ActivationLocalFunctionName);

            ResetSessionState();
            s_WaitXFramesMethod = waitXFrames;
            s_LoadPrefabsStateMachine = loadPrefabsStateMachine;
            s_ActivationStateMachine = activationStateMachine;
            s_BudgetMsLoading = effectiveConfig.FrameBudgetMsLoading;
            s_BudgetMsMenu = effectiveConfig.FrameBudgetMsMenu;
            s_BudgetTicksLoading = MsToTicks(s_BudgetMsLoading);
            s_BudgetTicksMenu = MsToTicks(s_BudgetMsMenu);

            // === 挂载：先挂每帧刷新时间戳的前缀，再挂 WaitXFrames ===
            harmony.Patch(
                updateWaitFrameCount,
                prefix: new HarmonyMethod(typeof(FrameBudgetPatch), nameof(UpdateWaitFrameCount_Prefix)));

            // 优先级最低：M0 探针等观察型前缀先执行、记下原始请求帧数；
            // 其他前缀若已决定跳过原方法，本前缀随之不执行（Harmony 2.2.2 PrefixAffectsOriginal）
            HarmonyMethod waitPrefix = new HarmonyMethod(typeof(FrameBudgetPatch), nameof(WaitXFrames_Prefix))
            {
                priority = Priority.Last
            };
            harmony.Patch(waitXFrames, prefix: waitPrefix);

            s_Active = true;
            s_Installed = true;

            Mod.Logger.Info(
                $"[M1] 已安装：LoadPrefabs 按帧预算合批（加载档 {s_BudgetMsLoading} ms／主菜单档 {s_BudgetMsMenu} ms），"
                + "激活本地函数的让帧一律缩为 1 帧；"
                + $"白名单 LoadPrefabs={IlFingerprint.FormatType(loadPrefabsStateMachine)}, "
                + $"Activation={IlFingerprint.FormatType(activationStateMachine)}");

            return () =>
            {
                s_Active = false;
                Mod.Logger.Info($"[M1] 会话汇总：{FormatSummary()}");
            };
        }

        #endregion

        #region Helpers

        // === 白名单解析（M1、M0 探针与启动诊断共用） ===

        /// <summary>
        /// 解析两个白名单状态机类型：<c>GameManager.LoadPrefabs</c> 经 <c>AsyncStateMachineAttribute</c> 定位；
        /// 激活本地函数位于 2 层嵌套的 <c>&lt;&gt;c__DisplayClass*</c> 内，递归扫描并要求唯一命中（不唯一时返回 <c>null</c>）。
        /// M0 探针与启动诊断也调用本方法，保证门槛统计与 M1 的识别口径一致。
        /// </summary>
        public static void ResolveWhitelistTypes(
            out Type loadPrefabsStateMachine,
            out Type activationStateMachine,
            out int activationMatches)
        {
            MethodInfo loadPrefabs = typeof(GameManager).GetMethod(
                "LoadPrefabs",
                InstanceAll,
                null,
                new[] { typeof(IAssetDatabase) },
                null);
            loadPrefabsStateMachine = IlFingerprint.ResolveAsyncStateMachineType(loadPrefabs);
            activationStateMachine = IlFingerprint.FindUniqueNestedAsyncStateMachine(
                typeof(GameManager),
                ActivationLocalFunctionName,
                out activationMatches);
        }

        // === 报告输出（供 M0 报告第 5 节与卸载汇总） ===

        /// <summary>
        /// 一行统计摘要：预算、两个调用方的处理次数与帧数、LoadPrefabs 让帧时本帧已用时间、放行与异常次数。
        /// </summary>
        public static string FormatSummary()
        {
            if (!s_Installed)
            {
                return "未安装";
            }

            long yields = Interlocked.Read(ref s_YieldCount);
            double avgMs = yields > 0 ? Interlocked.Read(ref s_YieldElapsedTicks) * TicksToMs / yields : 0.0;
            double maxMs = Interlocked.Read(ref s_YieldElapsedMaxTicks) * TicksToMs;
            return $"budget={s_BudgetMsLoading}/{s_BudgetMsMenu} ms, "
                + $"LoadPrefabs[{s_LoadPrefabsStats.Format()}, yields={yields}, "
                + $"elapsedAtYield avg={avgMs.ToString("F1", CultureInfo.InvariantCulture)} ms / "
                + $"max={maxMs.ToString("F1", CultureInfo.InvariantCulture)} ms], "
                + $"Activation[{s_ActivationStats.Format()}], "
                + $"passThrough={Interlocked.Read(ref s_PassThrough)}, nonMainThread={Interlocked.Read(ref s_NonMainThread)}, "
                + $"errors={Interlocked.Read(ref s_Errors)}, disabled={Volatile.Read(ref s_Disabled) != 0}";
        }

        // === 安装守卫 ===

        private static void RequireTarget(MethodBase method, string label)
        {
            if (method == null)
            {
                throw new ModuleGuardException($"补丁目标缺失：{label}，M1 不启用");
            }
        }

        private static void RequireWaitCallCount(Type stateMachine, MethodInfo waitXFrames, int expected, string label)
        {
            MethodInfo moveNext = stateMachine.GetMethod("MoveNext", InstanceAll, null, Type.EmptyTypes, null);
            if (moveNext == null)
            {
                throw new ModuleGuardException($"{label} 的状态机缺少 MoveNext，M1 不启用");
            }

            int count;
            try
            {
                count = CountCallsTo(moveNext, waitXFrames);
            }
            catch (Exception ex)
            {
                throw new ModuleGuardException($"读取 {label} 的 IL 失败（{ex.GetType().Name}: {ex.Message}），M1 不启用");
            }

            if (count != expected)
            {
                throw new ModuleGuardException(
                    $"{label} 中调用 WaitXFrames 的位置有 {count} 处（1.7.0f 为 {expected} 处），原版可能已改动，M1 不启用");
            }
        }

        /// <summary>
        /// 统计方法原始 IL 中调用目标方法的位置数（按元数据令牌与模块比对，不依赖反射对象是否为同一实例）。
        /// </summary>
        private static int CountCallsTo(MethodBase method, MethodInfo target)
        {
            List<CodeInstruction> instructions = PatchProcessor.GetOriginalInstructions(method);
            int count = 0;
            for (int i = 0; i < instructions.Count; i++)
            {
                CodeInstruction instruction = instructions[i];
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt)
                    && instruction.operand is MethodBase called
                    && called.MetadataToken == target.MetadataToken
                    && called.Module == target.Module)
                {
                    count++;
                }
            }

            return count;
        }

        // === 运行期判定 ===

        /// <summary>
        /// 按红线 6 取首个业务帧（替身帧先经 Harmony 还原），与两个白名单状态机类型比对。
        /// </summary>
        private static CallerKind ClassifyCaller()
        {
            StackTrace stackTrace = new StackTrace(0, false);
            MethodBase caller = IlFingerprint.FindFirstBusinessCaller(
                stackTrace,
                s_WaitXFramesMethod,
                typeof(MainThreadDispatcher),
                SelfAssembly);

            Type declaringType = caller?.DeclaringType;
            if (declaringType == null)
            {
                return CallerKind.Other;
            }

            if (declaringType == s_LoadPrefabsStateMachine)
            {
                return CallerKind.LoadPrefabs;
            }

            return declaringType == s_ActivationStateMachine ? CallerKind.Activation : CallerKind.Other;
        }

        /// <summary>
        /// LoadPrefabs：本帧已用时间未超预算则跳过让帧（返回 <c>false</c> 并给出已完成的 Task），超预算则改为让 1 帧。
        /// </summary>
        private static bool ApplyLoadPrefabsBudget(ref int frames, ref Task __result)
        {
            int requested = frames;
            long now = Stopwatch.GetTimestamp();
            int frameCount = UnityEngine.Time.frameCount;
            if (frameCount != s_LastFrameCount)
            {
                // 本帧尚未经 UpdateWaitFrameCount 刷新（续体不是从等帧完成处恢复的）：从本次调用起算
                s_LastFrameCount = frameCount;
                s_FrameStartTimestamp = now;
            }

            long elapsed = now - s_FrameStartTimestamp;
            CallerStats stats = s_LoadPrefabsStats;
            Interlocked.Increment(ref stats.Calls);
            Interlocked.Add(ref stats.RequestedFrames, requested);

            if (elapsed < SelectBudgetTicks())
            {
                // 未超预算：await 同步继续，接着加载下一批
                Interlocked.Increment(ref stats.Skipped);
                __result = Task.CompletedTask;
                return false;
            }

            RecordYield(elapsed);
            if (requested > 1)
            {
                frames = 1;
                Interlocked.Increment(ref stats.Shortened);
                Interlocked.Increment(ref stats.IssuedFrames);
            }
            else
            {
                Interlocked.Increment(ref stats.Unchanged);
                Interlocked.Add(ref stats.IssuedFrames, requested);
            }

            return true;
        }

        /// <summary>
        /// 激活本地函数：让帧一律缩为 1 帧，不跳过。
        /// </summary>
        private static void ShortenActivationWait(ref int frames)
        {
            int requested = frames;
            CallerStats stats = s_ActivationStats;
            Interlocked.Increment(ref stats.Calls);
            Interlocked.Add(ref stats.RequestedFrames, requested);
            if (requested > 1)
            {
                frames = 1;
                Interlocked.Increment(ref stats.Shortened);
                Interlocked.Increment(ref stats.IssuedFrames);
                return;
            }

            Interlocked.Increment(ref stats.Unchanged);
            Interlocked.Add(ref stats.IssuedFrames, requested);
        }

        /// <summary>
        /// 加载画面（<c>state &lt; WorldReady</c> 或 <c>Loading</c>）取加载档，否则取主菜单档。
        /// 1.7.0f 中 <c>LoadPrefabs</c> 只在启动的 <c>BootingPrefabs</c> 阶段调用，实际总是加载档。
        /// </summary>
        private static long SelectBudgetTicks()
        {
            GameManager gameManager = GameManager.instance;
            if (object.ReferenceEquals(gameManager, null))
            {
                return s_BudgetTicksLoading;
            }

            GameManager.State state = gameManager.state;
            return state < GameManager.State.WorldReady || state == GameManager.State.Loading
                ? s_BudgetTicksLoading
                : s_BudgetTicksMenu;
        }

        private static void RecordYield(long elapsedTicks)
        {
            Interlocked.Increment(ref s_YieldCount);
            Interlocked.Add(ref s_YieldElapsedTicks, elapsedTicks);

            // 只在主线程写入，没有并发写者
            if (elapsedTicks > Interlocked.Read(ref s_YieldElapsedMaxTicks))
            {
                Interlocked.Exchange(ref s_YieldElapsedMaxTicks, elapsedTicks);
            }
        }

        private static long MsToTicks(int milliseconds)
        {
            return (long)(milliseconds * (double)Stopwatch.Frequency / 1000.0);
        }

        private static void DisableForSession(Exception ex)
        {
            Interlocked.Increment(ref s_Errors);
            if (Interlocked.CompareExchange(ref s_Disabled, 1, 0) == 0)
            {
                Mod.Logger.Warn($"[M1] 运行期异常，本会话停用 M1、交回原版：{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void ResetSessionState()
        {
            s_LoadPrefabsStats.Reset();
            s_ActivationStats.Reset();
            Interlocked.Exchange(ref s_PassThrough, 0);
            Interlocked.Exchange(ref s_NonMainThread, 0);
            Interlocked.Exchange(ref s_Errors, 0);
            Interlocked.Exchange(ref s_YieldCount, 0);
            Interlocked.Exchange(ref s_YieldElapsedTicks, 0);
            Interlocked.Exchange(ref s_YieldElapsedMaxTicks, 0);
            Interlocked.Exchange(ref s_Disabled, 0);
            s_LastFrameCount = -1;
            s_FrameStartTimestamp = 0;
        }

        #endregion

        #region HarmonyPatches

        // --- MainThreadDispatcher.WaitXFrames(int) ---

        private static bool WaitXFrames_Prefix(ref int frames, ref Task __result)
        {
            // 红线 6：首行判主线程（LatePreload 线程池也会调用 WaitXFrames，非主线程不得读取 Time.frameCount）
            if (!MainThreadDispatcher.isMainThread)
            {
                if (s_Active)
                {
                    Interlocked.Increment(ref s_NonMainThread);
                }

                return true;
            }

            if (!s_Active || Volatile.Read(ref s_Disabled) != 0)
            {
                return true;
            }

            // 前缀抛出的异常会传给原版调用方，这里一律兜住
            try
            {
                switch (ClassifyCaller())
                {
                    case CallerKind.LoadPrefabs:
                        return ApplyLoadPrefabsBudget(ref frames, ref __result);
                    case CallerKind.Activation:
                        ShortenActivationWait(ref frames);
                        return true;
                    default:
                        Interlocked.Increment(ref s_PassThrough);
                        return true;
                }
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
                return true;
            }
        }

        // --- MainThreadDispatcher.UpdateWaitFrameCount()：每帧刷新帧级共享时间戳 ---

        // 无返回值、无引用参数：Harmony 不把它算作影响原方法的前缀，别的前缀跳过原方法时也照常刷新
        private static void UpdateWaitFrameCount_Prefix()
        {
            if (!MainThreadDispatcher.isMainThread || !s_Active)
            {
                return;
            }

            // 原版在 GameManager.Update 末尾逐帧调用这里，抛出会打断主循环，一律兜住
            try
            {
                s_LastFrameCount = UnityEngine.Time.frameCount;
                s_FrameStartTimestamp = Stopwatch.GetTimestamp();
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
            }
        }

        #endregion

        #region Nested Types

        private enum CallerKind
        {
            Other,
            LoadPrefabs,
            Activation
        }

        /// <summary>
        /// 单个白名单调用方的处理统计（主线程写入，报告线程经 <see cref="Interlocked"/> 读取）。
        /// </summary>
        private sealed class CallerStats
        {
            public long Calls;
            public long Skipped;
            public long Shortened;
            public long Unchanged;
            public long RequestedFrames;
            public long IssuedFrames;

            public void Reset()
            {
                Interlocked.Exchange(ref Calls, 0);
                Interlocked.Exchange(ref Skipped, 0);
                Interlocked.Exchange(ref Shortened, 0);
                Interlocked.Exchange(ref Unchanged, 0);
                Interlocked.Exchange(ref RequestedFrames, 0);
                Interlocked.Exchange(ref IssuedFrames, 0);
            }

            public string Format()
            {
                return $"calls={Interlocked.Read(ref Calls)}, skipped={Interlocked.Read(ref Skipped)}, "
                    + $"shortened={Interlocked.Read(ref Shortened)}, unchanged={Interlocked.Read(ref Unchanged)}, "
                    + $"reqFrames={Interlocked.Read(ref RequestedFrames)}, issuedFrames={Interlocked.Read(ref IssuedFrames)}";
            }
        }

        #endregion
    }
}
