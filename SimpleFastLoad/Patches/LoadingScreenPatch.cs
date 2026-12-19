using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Game.SceneFlow;
using HarmonyLib;
using SimpleFastLoad.Core;
using GameMode = Game.GameMode;

namespace SimpleFastLoad.Patches
{
    /// <summary>
    /// M4：缩短启动与主菜单加载画面末尾的固定等待（计划 §4 1.3、D11）。
    /// <para>
    /// 原版 <c>LoadingScreen.Execute</c> 在进度全部到 1 之后再 <c>Task.Yield</c> 30 次才收起加载画面。这 30 帧同时遮住了调用方
    /// 还没做完的收尾工作：启动时是 <c>GameManager</c> L671 的 4 帧与 L672 <c>onWorldReady</c>；加载主菜单时是 L1139–L1181
    /// （<c>HandleLocaleCaching</c>、回主菜单时的 <c>LoadSimulationData</c>、<c>SetMainMenuActive</c>）。固定缩成 1 帧会让加载画面
    /// 先于这些工作收起，因此改为：调用方开始等待本加载画面之后（L673 <c>Task.WhenAll</c>、L1182 <c>await loading</c> 已在任务上登记续体），
    /// 再留 <c>LoadingScreenTailFrames</c> 帧，最多仍为 30 帧。
    /// </para>
    /// <para>
    /// 只处理 <c>gameMode</c> 为 <c>Other</c>（启动）与 <c>MainMenu</c> 的加载画面，轮询间隔也只在这两种模式下由 100 ms 改为配置值；
    /// 进入游戏与编辑器保持原版（D11：这 30 帧在加载遮罩下让纹理流式加载多推进）。实现为转译状态机 <c>MoveNext</c>：
    /// 启动那次加载画面在 L640 开始、早于本 Mod 加载（L661），补丁之后的下一次恢复即走新代码。
    /// </para>
    /// </summary>
    public static class LoadingScreenPatch
    {
        #region Constants

        /// <summary>
        /// 模块注册名。
        /// </summary>
        public const string ModuleName = "M4:LoadingScreen";

        // 1.7.0f 基线：0.3 起每局启动诊断一致（SimpleFastLoad.log 的 [IlFingerprint] M4 行）
        private const string ExpectedMoveNextSha256 = "03a1fc85a74d20fb64202d96674ce5008ada77a62672dbf21aa7762474f8af28";

        // 原版常量（LoadingScreen.cs L25 的轮询间隔、L31 的末尾帧数）
        private const int VanillaTailFrames = 30;
        private const int VanillaPollIntervalMs = 100;

        // Task.Delay(100, token) 的调用紧跟在常量之后：中间只有 ldarg.0 与 ldfld token
        private const int PollCallSearchWindow = 3;

        // 报告里最多列出的过渡次数
        private const int MaxTransitionRecords = 16;

        private const string BuilderFieldName = "<>t__builder";
        private const string ContinuationFieldName = "m_continuationObject";

        private const BindingFlags InstanceAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        #endregion

        #region Fields

        // --- 运行期状态（统计以外的字段只在主线程读写） ---
        private static volatile bool s_Active;
        private static volatile bool s_Installed;
        private static volatile bool s_InstallingTranspiler;
        private static int s_Disabled;
        private static int s_ExtraFrames;
        private static int s_PollIntervalMs;
        private static FieldInfo s_BuilderField;
        private static MethodInfo s_BuilderGetTask;
        private static FieldInfo s_ContinuationField;

        // 当前这次加载画面：以状态机的任务区分前后两次过渡
        private static Task s_TailTask;
        private static GameMode s_TailMode;
        private static bool s_TailShortened;
        private static bool s_TailSawNoAwaiter;
        private static int s_AwaitedAtFrame;

        // --- 统计 ---
        private static long s_ShortenedTransitions;
        private static long s_KeptTransitions;
        private static long s_UndetectedTransitions;
        private static long s_FramesSaved;
        private static long s_ShortenedPolls;
        private static long s_VanillaPolls;
        private static long s_Errors;
        private static readonly object s_RecordLock = new object();
        private static readonly List<string> s_TransitionRecords = new List<string>();

        /// <summary>
        /// 本会话是否已安装 M4（卸载后仍为 <c>true</c>，供退出报告读取统计）。
        /// </summary>
        public static bool IsInstalled => s_Installed;

        #endregion

        #region Lifecycle

        /// <summary>
        /// 安装 M4 补丁并返回卸载清理委托。
        /// 补丁目标缺失、<c>MoveNext</c> IL 指纹不符、两个常量的位置与 1.7.0f 不同，或无法判定调用方是否已在等待时抛出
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
            MethodInfo execute = typeof(LoadingScreen).GetMethod(
                "Execute",
                InstanceAll,
                null,
                new[] { typeof(GameManager), typeof(CancellationToken) },
                null);
            RequireTarget(execute, "LoadingScreen.Execute(GameManager, CancellationToken)");
            Type stateMachine = IlFingerprint.ResolveAsyncStateMachineType(execute);
            if (stateMachine == null)
            {
                throw new ModuleGuardException("LoadingScreen.Execute 找不到 async 状态机，M4 不启用");
            }

            MethodInfo moveNext = stateMachine.GetMethod("MoveNext", InstanceAll, null, Type.EmptyTypes, null);
            RequireTarget(moveNext, "LoadingScreen.Execute 状态机的 MoveNext");

            // === IL 指纹：转译按 1.7.0f 的指令布局改写，原方法有改动即停用 ===
            string actualSha;
            try
            {
                actualSha = IlFingerprint.ComputeSha256(moveNext);
            }
            catch (Exception ex)
            {
                actualSha = "计算失败(" + ex.GetType().Name + ")";
            }

            if (!string.Equals(actualSha, ExpectedMoveNextSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new ModuleGuardException(
                    $"LoadingScreen.Execute 状态机 MoveNext IL 指纹不符（期望 {ExpectedMoveNextSha256}，实际 {actualSha}），M4 不启用");
            }

            // === 两个常量各恰好一处，且紧跟循环条件的 blt 与 Task.Delay 调用 ===
            List<CodeInstruction> original;
            try
            {
                original = PatchProcessor.GetOriginalInstructions(moveNext);
            }
            catch (Exception ex)
            {
                throw new ModuleGuardException($"读取 LoadingScreen.Execute 状态机 MoveNext 的 IL 失败（{ex.GetType().Name}: {ex.Message}），M4 不启用");
            }

            string layoutError = DescribeLayoutError(original, out _, out _);
            if (layoutError != null)
            {
                throw new ModuleGuardException(layoutError + "，M4 不启用");
            }

            // === 判定调用方是否已在等待：取状态机里的任务，看它是否已登记续体 ===
            FieldInfo builderField = stateMachine.GetField(BuilderFieldName, InstanceAll);
            if (builderField == null || builderField.FieldType != typeof(AsyncTaskMethodBuilder))
            {
                throw new ModuleGuardException($"LoadingScreen.Execute 状态机缺少 AsyncTaskMethodBuilder 字段 {BuilderFieldName}，M4 不启用");
            }

            MethodInfo builderGetTask = typeof(AsyncTaskMethodBuilder).GetProperty("Task", BindingFlags.Instance | BindingFlags.Public)?.GetGetMethod();
            RequireTarget(builderGetTask, "AsyncTaskMethodBuilder.Task");

            FieldInfo continuationField = typeof(Task).GetField(ContinuationFieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (continuationField == null || continuationField.FieldType != typeof(object))
            {
                throw new ModuleGuardException($"运行库的 Task 缺少私有字段 {ContinuationFieldName}，无法判定调用方是否已在等待，M4 不启用");
            }

            string selfTestError = SelfTestContinuationField(continuationField);
            if (selfTestError != null)
            {
                throw new ModuleGuardException($"续体字段自检未通过（{selfTestError}），M4 不启用");
            }

            ResetSessionState();
            s_ExtraFrames = effectiveConfig.LoadingScreenTailFrames;
            s_PollIntervalMs = effectiveConfig.LoadingScreenPollIntervalMs;
            s_BuilderField = builderField;
            s_BuilderGetTask = builderGetTask;
            s_ContinuationField = continuationField;

            // === 挂载（转译在 Patch 调用内同步执行，用到的反射对象已在上面就位） ===
            s_InstallingTranspiler = true;
            try
            {
                harmony.Patch(
                    moveNext,
                    transpiler: new HarmonyMethod(typeof(LoadingScreenPatch), nameof(MoveNext_Transpiler)));
            }
            finally
            {
                s_InstallingTranspiler = false;
            }

            s_Active = true;
            s_Installed = true;

            Mod.Logger.Info(
                $"[M4] 已安装：启动与主菜单的加载画面在调用方开始等待后再留 {s_ExtraFrames} 帧收起（原版固定 {VanillaTailFrames} 帧），"
                + $"轮询间隔 {s_PollIntervalMs} ms（原版 {VanillaPollIntervalMs} ms）；进入游戏与编辑器不变；"
                + $"目标 {IlFingerprint.FormatType(stateMachine)}.MoveNext");

            return () =>
            {
                s_Active = false;
                Mod.Logger.Info($"[M4] 会话汇总：{FormatSummary()}");
            };
        }

        #endregion

        #region Helpers

        // === 报告输出（供 M0 报告第 5 节与卸载汇总） ===

        /// <summary>
        /// 一行统计摘要：参数、各类过渡次数、省下的帧数、两种轮询次数、异常次数与逐次过渡记录。
        /// </summary>
        public static string FormatSummary()
        {
            if (!s_Installed)
            {
                return "未安装";
            }

            string records;
            lock (s_RecordLock)
            {
                records = s_TransitionRecords.Count == 0 ? "-" : string.Join("; ", s_TransitionRecords);
            }

            return $"tail=+{s_ExtraFrames}f, poll={s_PollIntervalMs} ms, "
                + $"shortened={Interlocked.Read(ref s_ShortenedTransitions)}, kept={Interlocked.Read(ref s_KeptTransitions)}, "
                + $"undetected={Interlocked.Read(ref s_UndetectedTransitions)}, framesSaved={Interlocked.Read(ref s_FramesSaved)}, "
                + $"polls={Interlocked.Read(ref s_ShortenedPolls)}/{Interlocked.Read(ref s_VanillaPolls)}, "
                + $"errors={Interlocked.Read(ref s_Errors)}, disabled={Volatile.Read(ref s_Disabled) != 0}, "
                + $"transitions=[{records}]";
        }

        // === 安装守卫 ===

        private static void RequireTarget(MethodBase method, string label)
        {
            if (method == null)
            {
                throw new ModuleGuardException($"补丁目标缺失：{label}，M4 不启用");
            }
        }

        /// <summary>
        /// 核对两个常量的位置：30 与 100 各恰好一处，30 之后是循环条件的 <c>blt</c>，100 之后几条内调用 <c>Task.Delay(int, CancellationToken)</c>。
        /// 不符时返回说明，符合时返回 <c>null</c> 并给出两处的下标。
        /// </summary>
        private static string DescribeLayoutError(List<CodeInstruction> codes, out int tailIndex, out int pollIndex)
        {
            int tailCount = FindConstant(codes, VanillaTailFrames, out tailIndex);
            int pollCount = FindConstant(codes, VanillaPollIntervalMs, out pollIndex);
            if (tailCount != 1 || pollCount != 1)
            {
                return $"MoveNext 中常量 {VanillaTailFrames} 有 {tailCount} 处、{VanillaPollIntervalMs} 有 {pollCount} 处（1.7.0f 各 1 处）";
            }

            OpCode next = tailIndex + 1 < codes.Count ? codes[tailIndex + 1].opcode : OpCodes.Nop;
            if (next != OpCodes.Blt && next != OpCodes.Blt_S)
            {
                return $"常量 {VanillaTailFrames} 之后不是循环条件的 blt（实际 {next.Name}）";
            }

            for (int i = pollIndex + 1; i <= pollIndex + PollCallSearchWindow && i < codes.Count; i++)
            {
                if (IsTaskDelayCall(codes[i]))
                {
                    return null;
                }
            }

            return $"常量 {VanillaPollIntervalMs} 之后 {PollCallSearchWindow} 条指令内没有调用 Task.Delay(int, CancellationToken)";
        }

        /// <summary>
        /// 统计以 <c>ldc.i4</c>／<c>ldc.i4.s</c> 压入指定整数的位置数，并给出最后一处的下标。
        /// </summary>
        private static int FindConstant(List<CodeInstruction> codes, int value, out int lastIndex)
        {
            lastIndex = -1;
            int count = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                CodeInstruction instruction = codes[i];
                if ((instruction.opcode == OpCodes.Ldc_I4_S || instruction.opcode == OpCodes.Ldc_I4)
                    && instruction.operand != null
                    && Convert.ToInt32(instruction.operand) == value)
                {
                    count++;
                    lastIndex = i;
                }
            }

            return count;
        }

        private static bool IsTaskDelayCall(CodeInstruction instruction)
        {
            if (instruction.opcode != OpCodes.Call || !(instruction.operand is MethodInfo method))
            {
                return false;
            }

            if (method.DeclaringType != typeof(Task) || method.Name != nameof(Task.Delay))
            {
                return false;
            }

            ParameterInfo[] parameters = method.GetParameters();
            return parameters.Length == 2
                && parameters[0].ParameterType == typeof(int)
                && parameters[1].ParameterType == typeof(CancellationToken);
        }

        /// <summary>
        /// 自检续体字段的含义：新建的任务该字段为空，经与 <c>await</c> 相同的 <c>TaskAwaiter</c> 登记续体后不为空。
        /// 通过时返回 <c>null</c>。
        /// </summary>
        private static string SelfTestContinuationField(FieldInfo continuationField)
        {
            TaskCompletionSource<bool> source = new TaskCompletionSource<bool>();
            try
            {
                if (continuationField.GetValue(source.Task) != null)
                {
                    return "新建任务的续体字段不为空";
                }

                source.Task.GetAwaiter().OnCompleted(() => { });
                return continuationField.GetValue(source.Task) == null ? "登记续体后字段仍为空" : null;
            }
            finally
            {
                // 让自检登记的空续体执行完毕，不留悬挂的任务
                source.TrySetResult(true);
            }
        }

        // === 运行期判定 ===

        private static GameMode ReadGameMode()
        {
            GameManager gameManager = GameManager.instance;
            return object.ReferenceEquals(gameManager, null) ? GameMode.None : gameManager.gameMode;
        }

        /// <summary>
        /// D11：只缩短启动（<c>Other</c>）与主菜单的加载画面。
        /// </summary>
        private static bool IsShortenedMode(GameMode mode)
        {
            return mode == GameMode.Other || mode == GameMode.MainMenu;
        }

        /// <summary>
        /// 调用方是否已在等待本加载画面：<c>await</c> 与 <c>Task.WhenAll</c> 都会在任务的续体字段登记。
        /// </summary>
        private static bool HasAwaiter(Task task)
        {
            return task != null && s_ContinuationField.GetValue(task) != null;
        }

        private static string FormatMode(GameMode mode)
        {
            switch (mode)
            {
                case GameMode.Other:
                    return "启动";
                case GameMode.MainMenu:
                    return "主菜单";
                case GameMode.Game:
                    return "游戏";
                case GameMode.Editor:
                    return "编辑器";
                default:
                    return mode.ToString();
            }
        }

        /// <summary>
        /// 末尾循环结束时记一次过渡（每次加载画面一行 INFO）。
        /// </summary>
        private static void RecordTransition(int frames)
        {
            string label = FormatMode(s_TailMode);
            string record;
            if (!s_TailShortened)
            {
                Interlocked.Increment(ref s_KeptTransitions);
                record = $"{label} {frames}/{VanillaTailFrames}";
                Mod.Logger.Info($"[M4] 加载画面收尾：{label}，保持原版 {frames} 帧");
            }
            else if (s_AwaitedAtFrame < 0)
            {
                Interlocked.Increment(ref s_UndetectedTransitions);
                record = $"{label} undetected {frames}/{VanillaTailFrames}";
                string reason = s_TailSawNoAwaiter
                    ? $"{VanillaTailFrames} 帧内调用方未开始等待"
                    : "加载画面末尾开始时任务上已有续体，无法判定调用方何时开始等待";
                Mod.Logger.Info($"[M4] 加载画面收尾：{label}，{reason}，保持原版 {frames} 帧");
            }
            else
            {
                Interlocked.Increment(ref s_ShortenedTransitions);
                Interlocked.Add(ref s_FramesSaved, VanillaTailFrames - frames);
                record = $"{label} awaited@{s_AwaitedAtFrame}+{s_ExtraFrames}={frames}/{VanillaTailFrames}";
                Mod.Logger.Info(
                    $"[M4] 加载画面收尾：{label}，调用方在第 {s_AwaitedAtFrame} 帧开始等待，共 {frames} 帧（原版 {VanillaTailFrames} 帧）");
            }

            lock (s_RecordLock)
            {
                if (s_TransitionRecords.Count < MaxTransitionRecords)
                {
                    s_TransitionRecords.Add(record);
                }
            }
        }

        private static void DisableForSession(Exception ex)
        {
            Interlocked.Increment(ref s_Errors);
            if (Interlocked.CompareExchange(ref s_Disabled, 1, 0) == 0)
            {
                Mod.Logger.Warn($"[M4] 运行期异常，本会话停用 M4、交回原版：{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void ResetSessionState()
        {
            Interlocked.Exchange(ref s_ShortenedTransitions, 0);
            Interlocked.Exchange(ref s_KeptTransitions, 0);
            Interlocked.Exchange(ref s_UndetectedTransitions, 0);
            Interlocked.Exchange(ref s_FramesSaved, 0);
            Interlocked.Exchange(ref s_ShortenedPolls, 0);
            Interlocked.Exchange(ref s_VanillaPolls, 0);
            Interlocked.Exchange(ref s_Errors, 0);
            Interlocked.Exchange(ref s_Disabled, 0);
            lock (s_RecordLock)
            {
                s_TransitionRecords.Clear();
            }

            s_TailTask = null;
            s_TailMode = GameMode.None;
            s_TailShortened = false;
            s_TailSawNoAwaiter = false;
            s_AwaitedAtFrame = -1;
        }

        #endregion

        #region HarmonyPatches

        // --- LoadingScreen.Execute 状态机 MoveNext ---

        /// <summary>
        /// 轮询间隔 <c>ldc.i4.s 100</c> 改为取本状态机任务后调用 <see cref="PollIntervalMs(Task)"/>（轮询期即可记录"尚未被等待"，
        /// 消除调用方早于最后一次 <c>Task.Delay</c> 结束就到达 <c>await loading</c> 时的保守误判）；
        /// 循环上限 <c>ldc.i4.s 30</c> 改为 <c>dup</c>（复制栈上的 <c>i</c>）后取本状态机任务，交给 <see cref="TailFrames"/> 算出上限。
        /// 两处均保留原指令上的标签与异常块，并按先高下标后低下标改写避免索引偏移。
        /// </summary>
        private static IEnumerable<CodeInstruction> MoveNext_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);

            string layoutError = DescribeLayoutError(codes, out int tailIndex, out int pollIndex);
            if (layoutError != null)
            {
                if (s_InstallingTranspiler)
                {
                    // 安装时已按原始 IL 核对；到这里仍不符只可能是别的转译先改过，交给引导器回滚本模块
                    throw new InvalidOperationException("M4 转译时 IL 布局不符：" + layoutError);
                }

                // 别的 Mod 之后给 MoveNext 打补丁、Harmony 重新转译时不抛异常（免得连累对方的补丁），本会话停用 M4、保持原版
                DisableForSession(new InvalidOperationException("重新转译时 IL 布局不符：" + layoutError));
                return codes;
            }

            if (tailIndex > pollIndex)
            {
                RewriteTail(codes, tailIndex);
                RewritePoll(codes, pollIndex);
            }
            else
            {
                RewritePoll(codes, pollIndex);
                RewriteTail(codes, tailIndex);
            }

            return codes;
        }

        private static void RewriteTail(List<CodeInstruction> codes, int tailIndex)
        {
            // 栈：[i] → dup → [i, i] → 本状态机 → 任务 → TailFrames(i, 任务) → [i, 上限] → 原有的 blt
            codes[tailIndex].opcode = OpCodes.Dup;
            codes[tailIndex].operand = null;
            codes.InsertRange(tailIndex + 1, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldflda, s_BuilderField),
                new CodeInstruction(OpCodes.Call, s_BuilderGetTask),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(LoadingScreenPatch), nameof(TailFrames)))
            });
        }

        private static void RewritePoll(List<CodeInstruction> codes, int pollIndex)
        {
            // 栈：[...] → 本状态机 → 任务 → PollIntervalMs(任务) → [..., 毫秒] → 原有的 Task.Delay(毫秒, token)
            codes[pollIndex].opcode = OpCodes.Ldarg_0;
            codes[pollIndex].operand = null;
            codes.InsertRange(pollIndex + 1, new[]
            {
                new CodeInstruction(OpCodes.Ldflda, s_BuilderField),
                new CodeInstruction(OpCodes.Call, s_BuilderGetTask),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(LoadingScreenPatch), nameof(PollIntervalMs)))
            });
        }

        private static void EnsureTrackingTask(Task loadingTask, bool refreshMode)
        {
            if (!object.ReferenceEquals(loadingTask, s_TailTask))
            {
                // 新的一次加载画面：记下模式，重置等待判定
                s_TailTask = loadingTask;
                s_TailMode = ReadGameMode();
                s_TailShortened = IsShortenedMode(s_TailMode);
                s_TailSawNoAwaiter = false;
                s_AwaitedAtFrame = -1;
            }
            else if (refreshMode)
            {
                s_TailMode = ReadGameMode();
                s_TailShortened = IsShortenedMode(s_TailMode);
            }
        }

        /// <summary>
        /// 转译后的 <c>MoveNext</c> 每次判断末尾循环条件时调用，返回本次的循环上限（原版恒为 30）。
        /// 由补丁后的 IL 直接调用，须为 public。
        /// </summary>
        /// <param name="frameIndex">循环变量 <c>i</c>，即已让出的帧数。</param>
        /// <param name="loadingTask">本次加载画面的任务（调用方等待的就是它）。</param>
        public static int TailFrames(int frameIndex, Task loadingTask)
        {
            if (!s_Active || Volatile.Read(ref s_Disabled) != 0)
            {
                return VanillaTailFrames;
            }

            // 返回值决定加载画面何时收起，异常一律兜住并交回原版
            try
            {
                EnsureTrackingTask(loadingTask, refreshMode: frameIndex == 0);

                int bound = VanillaTailFrames;
                if (s_TailShortened)
                {
                    if (s_AwaitedAtFrame < 0)
                    {
                        // 先见过"未等待"（含轮询阶段）才认后来出现的续体：全程已有续体说明另有登记者，无法据此判定，保持原版
                        if (!HasAwaiter(loadingTask))
                        {
                            s_TailSawNoAwaiter = true;
                        }
                        else if (s_TailSawNoAwaiter)
                        {
                            s_AwaitedAtFrame = frameIndex;
                        }
                    }

                    if (s_AwaitedAtFrame >= 0)
                    {
                        bound = Math.Min(VanillaTailFrames, s_AwaitedAtFrame + s_ExtraFrames);
                    }
                }

                if (frameIndex >= bound)
                {
                    // 循环即将结束、加载画面随之收起
                    RecordTransition(frameIndex);
                    s_TailTask = null;
                }

                return bound;
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
                return VanillaTailFrames;
            }
        }

        /// <summary>
        /// 转译后的 <c>MoveNext</c> 每次轮询进度前调用，返回本次的等待毫秒数（原版恒为 100），
        /// 并顺带观测任务当前是否尚无续体，供末尾循环准确判定调用方是否已开始等待。
        /// 由补丁后的 IL 直接调用，须为 public。
        /// </summary>
        /// <param name="loadingTask">本次加载画面的任务。</param>
        public static int PollIntervalMs(Task loadingTask)
        {
            if (!s_Active || Volatile.Read(ref s_Disabled) != 0)
            {
                return VanillaPollIntervalMs;
            }

            try
            {
                EnsureTrackingTask(loadingTask, refreshMode: true);
                if (!s_TailSawNoAwaiter && !HasAwaiter(loadingTask))
                {
                    s_TailSawNoAwaiter = true;
                }

                if (s_TailShortened)
                {
                    Interlocked.Increment(ref s_ShortenedPolls);
                    return s_PollIntervalMs;
                }

                Interlocked.Increment(ref s_VanillaPolls);
                return VanillaPollIntervalMs;
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
                return VanillaPollIntervalMs;
            }
        }

        #endregion
    }
}
