using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Game.Modding;
using Game.SceneFlow;
using HarmonyLib;

namespace Doorstop
{
    /// <summary>
    /// UnityDoorstop 4 的固定入口：类名与方法签名由它规定，不能改。
    /// 只有启动参数带 <c>--doorstop-enabled true</c> 且目标指向本 DLL 时才会执行；平时本 DLL 由游戏按普通 Mod 加载，不走这里。
    /// </summary>
    public static class Entrypoint
    {
        public static void Start()
        {
            SimpleFastLoad.Core.EarlyMount.Begin();
        }
    }
}

namespace SimpleFastLoad.Core
{
    /// <summary>
    /// 提前挂载第一段：等游戏程序集载完，再装上闸门 <see cref="EarlyMountGate"/>。
    /// <para>
    /// Mono 刚启动时运行，Unity 还没有载入任何游戏程序集。因此本类只能用 mscorlib 里的类型
    /// （<c>HashSet</c>、<c>Stopwatch</c> 都在别的程序集里），也不能碰日志器：它要等游戏准备好用户目录才能建。
    /// </para>
    /// <para>
    /// 等 <c>ScriptingAssemblies.json</c> 列出的程序集全部载完才动手，不在 <c>Game.dll</c> 刚载入时就打补丁：
    /// 那时排在后面的依赖还没载入，JIT 会让 Mono 抢先按名字去找，打乱 Unity 的载入次序。
    /// </para>
    /// <para>
    /// 任何一步出错都只写兜底日志、不向外抛：游戏照常启动，本 DLL 稍后仍会按普通 Mod 加载。
    /// </para>
    /// </summary>
    internal static class EarlyMount
    {
        #region Constants

        private const string GameAssemblyName = "Game";
        private const string HarmonyAssemblyName = "0Harmony";
        private const string ScriptingAssembliesFile = "ScriptingAssemblies.json";
        private const string FallbackLogFile = "SimpleFastLoad_Bootstrap.log";

        #endregion

        #region Fields

        private static readonly StringBuilder s_Trail = new StringBuilder();
        private static int s_StartTick;
        private static int s_Armed;

        // Game.dll 载入时清单里还没载入的程序集；为 null 表示还没见到 Game.dll
        private static Dictionary<string, bool> s_Pending;

        /// <summary>
        /// 各步骤相对入口的时刻，供闸门写进正式日志。
        /// </summary>
        internal static string Trail => s_Trail.ToString();

        #endregion

        #region Lifecycle

        /// <summary>
        /// Doorstop 入口：只订阅程序集载入事件。
        /// </summary>
        internal static void Begin()
        {
            try
            {
                s_StartTick = Environment.TickCount;
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            }
            catch (Exception ex)
            {
                WriteFallbackLog("订阅程序集载入事件失败，不提前挂载", ex);
            }
        }

        #endregion

        #region Helpers

        /// <summary>
        /// 记下一个步骤相对入口的时刻。
        /// </summary>
        internal static void Mark(string step)
        {
            if (s_Trail.Length > 0)
            {
                s_Trail.Append('，');
            }

            s_Trail.Append(step).Append(" +")
                .Append(unchecked(Environment.TickCount - s_StartTick).ToString(CultureInfo.InvariantCulture)).Append(" ms");
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            try
            {
                string name = GetSimpleName(args.LoadedAssembly);
                if (s_Pending == null)
                {
                    if (!string.Equals(name, GameAssemblyName, StringComparison.Ordinal))
                    {
                        return;
                    }

                    s_Pending = CollectPending(args.LoadedAssembly);
                    Mark("Game.dll 载入");
                    if (s_Pending.Count > 0)
                    {
                        return;
                    }
                }
                else if (s_Pending.Remove(name) && s_Pending.Count > 0)
                {
                    return;
                }

                // 清单已载完；或出现了清单外的程序集，说明托管代码已经开始跑，不能再等
                Arm(s_Pending.Count);
            }
            catch (Exception ex)
            {
                AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
                WriteFallbackLog("提前挂载失败，本 DLL 稍后按普通 Mod 加载", ex);
            }
        }

        private static void Arm(int missing)
        {
            if (Interlocked.Exchange(ref s_Armed, 1) != 0)
            {
                return;
            }

            // 先退订：下面载入 Harmony 会再次触发本事件
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            Mark(missing == 0 ? "其余程序集载完" : $"其余程序集还差 {missing} 个");

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(GetSimpleName(assembly), HarmonyAssemblyName, StringComparison.OrdinalIgnoreCase))
                {
                    // 有别的加载器（如 BepInEx）先到：不抢，稍后按普通 Mod 加载
                    WriteFallbackLog($"进程内已有 {assembly.FullName}，不提前挂载", null);
                    return;
                }
            }

            // Mono 按简单名绑定已载入的程序集，先载入同目录这份，后面的 Harmony 引用就都指向它
            Assembly.LoadFrom(Path.Combine(
                Path.GetDirectoryName(typeof(EarlyMount).Assembly.Location) ?? string.Empty,
                HarmonyAssemblyName + ".dll"));
            EarlyMountGate.Apply();
            Mark("闸门装好");
        }

        /// <summary>
        /// 读出 <c>ScriptingAssemblies.json</c> 里还没载入的程序集名。该文件与 <c>Managed</c> 目录同级，由 Unity 构建时写出，
        /// 形如 <c>{"names":["UnityEngine.dll",…],"types":[…]}</c>。
        /// </summary>
        private static Dictionary<string, bool> CollectPending(Assembly game)
        {
            Dictionary<string, bool> pending = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            string dataDir = Path.GetDirectoryName(Path.GetDirectoryName(game.Location));
            string json = File.ReadAllText(Path.Combine(dataDir ?? string.Empty, ScriptingAssembliesFile));
            int start = json.IndexOf('[', json.IndexOf("\"names\"", StringComparison.Ordinal));
            int end = json.IndexOf(']', start);
            foreach (string item in json.Substring(start + 1, end - start - 1).Split(','))
            {
                pending[Path.GetFileNameWithoutExtension(item.Trim().Trim('"'))] = true;
            }

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                pending.Remove(GetSimpleName(assembly));
            }

            return pending;
        }

        private static string GetSimpleName(Assembly assembly)
        {
            string fullName = assembly.FullName ?? string.Empty;
            int comma = fullName.IndexOf(',');
            return comma < 0 ? fullName : fullName.Substring(0, comma);
        }

        /// <summary>
        /// 正式日志器不可用时的兜底日志：<c>%TEMP%/SimpleFastLoad_Bootstrap.log</c>。
        /// </summary>
        internal static void WriteFallbackLog(string message, Exception ex)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), FallbackLogFile),
                    $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}] {message}（{Trail}）\r\n"
                    + (ex != null ? ex + "\r\n" : string.Empty));
            }
            catch
            {
                // 兜底日志也写不了：没有别处可记，不能影响游戏启动
            }
        }

        #endregion
    }

    /// <summary>
    /// 提前挂载第二段：给 <c>GameManager.Initialize</c> 挂一个只执行一次的前缀，在其中调用 <see cref="FastLoadBootstrap.Install"/>。
    /// 到那时 <c>GameManager.Awake</c> 已备好用户目录、日志器与启动参数，而 PDX 登记、语言与预制体加载都还没开始。
    /// <para>
    /// 单独成类：里面的 Harmony 与游戏类型只在 <see cref="Apply"/> 执行时才解析，不会连累第一段。
    /// </para>
    /// </summary>
    internal static class EarlyMountGate
    {
        #region Constants

        private const string GateHarmonyId = "SimpleFastLoad.DoorstopGate";
        private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        #endregion

        #region Fields

        private static int s_Entered;

        #endregion

        #region Lifecycle

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Apply()
        {
            // 这里只能碰 GameManager：它的静态构造不建日志器，而 ModManager 的会，那时用户目录还没准备好
            PatchGate(typeof(GameManager), "Initialize", prefix: nameof(GameManagerInitialize_Prefix));
        }

        #endregion

        #region Helpers

        private static void PatchGate(Type type, string methodName, string prefix = null, string postfix = null)
        {
            MethodInfo target = type.GetMethod(methodName, InstanceAny, null, Type.EmptyTypes, null);
            if (target == null)
            {
                throw new MissingMethodException(type.FullName, methodName);
            }

            new Harmony(GateHarmonyId).Patch(
                target,
                prefix: prefix != null ? new HarmonyMethod(typeof(EarlyMountGate), prefix) : null,
                postfix: postfix != null ? new HarmonyMethod(typeof(EarlyMountGate), postfix) : null);
        }

        #endregion

        #region HarmonyPatches

        private static void GameManagerInitialize_Prefix(GameManager __instance)
        {
            if (Interlocked.Exchange(ref s_Entered, 1) != 0)
            {
                return;
            }

            try
            {
                EarlyMount.Mark("GameManager.Initialize");
                GameManager.Configuration configuration = __instance.configuration;
                if (configuration.disableModding || configuration.disableCodeModding)
                {
                    Mod.Logger.Info($"[提前挂载] 启动参数禁用了代码 Mod，不挂载（{EarlyMount.Trail}）");
                    return;
                }

                Mod.Logger.Info($"[提前挂载] Doorstop 入口已生效（{EarlyMount.Trail}）");
                if (FastLoadBootstrap.Install(FastLoadBootstrap.EarlyMountCaller))
                {
                    PatchGate(typeof(ModManager), nameof(ModManager.Dispose), postfix: nameof(ModManagerDispose_Postfix));
                }
            }
            catch (Exception ex)
            {
                EarlyMount.WriteFallbackLog("GameManager.Initialize 前缀出错", ex);
                Mod.Logger.Error(ex, "[提前挂载] 挂载中断");
            }
        }

        /// <summary>
        /// 退出时收尾。游戏通常直接复用 Doorstop 载入的这份程序集，<c>Mod.OnDispose</c> 已经卸载过；
        /// 播放集没启用本 Mod，或游戏另外载入了一份时，由这里卸载。
        /// </summary>
        private static void ModManagerDispose_Postfix()
        {
            if (FastLoadBootstrap.IsInstalledByThisAssembly)
            {
                FastLoadBootstrap.Uninstall();
            }
        }

        #endregion
    }
}
