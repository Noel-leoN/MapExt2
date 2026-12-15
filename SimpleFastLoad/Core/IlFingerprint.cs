using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;

namespace SimpleFastLoad.Core
{
    /// <summary>
    /// IL 指纹计算、async 状态机 <c>MoveNext</c> 定位、嵌套类型递归解析与 Harmony 替身帧还原辅助工具。
    /// 遵循实施计划红线 6（替身帧还原）与红线 7（不受元数据令牌重排影响的 IL 序列化指纹）。
    /// </summary>
    public static class IlFingerprint
    {
        #region Constants

        private const BindingFlags AllNestedFlags = BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllInstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllDeclaredMethodFlags =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        #endregion

        #region Helpers

        // === Async 状态机与嵌套类型解析 ===

        /// <summary>
        /// 通过 <see cref="AsyncStateMachineAttribute"/> 定位 async 方法的状态机类型。
        /// </summary>
        public static Type ResolveAsyncStateMachineType(MethodInfo asyncMethod)
        {
            if (asyncMethod == null)
            {
                return null;
            }

            AsyncStateMachineAttribute attr = asyncMethod.GetCustomAttribute<AsyncStateMachineAttribute>();
            return attr?.StateMachineType;
        }

        /// <summary>
        /// 通过 <see cref="AsyncStateMachineAttribute"/> 定位 async 方法的状态机 <c>MoveNext</c> 方法。
        /// </summary>
        public static MethodInfo ResolveAsyncMoveNext(MethodInfo asyncMethod)
        {
            Type stateMachineType = ResolveAsyncStateMachineType(asyncMethod);
            return stateMachineType?.GetMethod("MoveNext", AllInstanceFlags, null, Type.EmptyTypes, null);
        }

        /// <summary>
        /// 递归扫描指定类型及其任意层级嵌套类型，收集满足条件的嵌套类型。
        /// 用于定位位于多层嵌套 <c>&lt;&gt;c__DisplayClass*</c> 内的本地函数状态机。
        /// </summary>
        public static List<Type> FindNestedTypesRecursive(Type rootType, Func<Type, bool> predicate)
        {
            List<Type> results = new List<Type>();
            if (rootType == null || predicate == null)
            {
                return results;
            }

            List<Type> stack = new List<Type> { rootType };
            while (stack.Count > 0)
            {
                int last = stack.Count - 1;
                Type current = stack[last];
                stack.RemoveAt(last);
                Type[] nested;
                try
                {
                    nested = current.GetNestedTypes(AllNestedFlags);
                }
                catch
                {
                    continue;
                }

                for (int i = 0; i < nested.Length; i++)
                {
                    Type candidate = nested[i];
                    if (predicate(candidate))
                    {
                        results.Add(candidate);
                    }
                    stack.Add(candidate);
                }
            }

            return results;
        }

        /// <summary>
        /// 递归查找唯一匹配的嵌套 async 状态机类型；若匹配数不为 1 则返回 <c>null</c> 并输出诊断数。
        /// </summary>
        public static Type FindUniqueNestedAsyncStateMachine(Type rootType, string nameContains, out int matchCount)
        {
            List<Type> matches = FindNestedTypesRecursive(
                rootType,
                t => typeof(IAsyncStateMachine).IsAssignableFrom(t)
                    && t.Name.IndexOf(nameContains, StringComparison.Ordinal) >= 0);

            matchCount = matches.Count;
            return matchCount == 1 ? matches[0] : null;
        }

        /// <summary>
        /// 在根类型及其任意层级嵌套类型中，按方法名前缀收集编译器生成的方法
        /// （如 lambda <c>&lt;SortEntries&gt;b__1</c>、本地函数 <c>&lt;SortEntries&gt;g__GetOrderForType|0_0</c>），
        /// 按完整签名序数排序，保证同一游戏版本下输出顺序确定。
        /// </summary>
        public static List<MethodInfo> FindCompilerGeneratedMethods(Type rootType, string namePrefix)
        {
            List<MethodInfo> results = new List<MethodInfo>();
            if (rootType == null || string.IsNullOrEmpty(namePrefix))
            {
                return results;
            }

            List<Type> types = FindNestedTypesRecursive(rootType, _ => true);
            types.Insert(0, rootType);
            for (int i = 0; i < types.Count; i++)
            {
                MethodInfo[] methods;
                try
                {
                    methods = types[i].GetMethods(AllDeclaredMethodFlags);
                }
                catch
                {
                    continue;
                }

                for (int j = 0; j < methods.Length; j++)
                {
                    if (methods[j].Name.StartsWith(namePrefix, StringComparison.Ordinal))
                    {
                        results.Add(methods[j]);
                    }
                }
            }

            results.Sort((a, b) => string.CompareOrdinal(FormatMethodSignature(a), FormatMethodSignature(b)));
            return results;
        }

        // === IL 指纹序列化与校验 ===

        /// <summary>
        /// 基于 <see cref="PatchProcessor.GetOriginalInstructions(MethodBase, ILGenerator)"/>
        /// 计算方法的规范化 IL SHA-256 指纹（小写 64 位十六进制）。
        /// </summary>
        public static string ComputeSha256(MethodBase method)
        {
            string canonical = ComputeCanonicalRepresentation(method);
            byte[] bytes = Encoding.UTF8.GetBytes(canonical);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                return ToLowerHex(hash);
            }
        }

        /// <summary>
        /// 校验目标方法的 IL 指纹是否与期望值一致。
        /// </summary>
        public static bool Verify(MethodBase method, string expectedSha256, out string actualSha256)
        {
            actualSha256 = null;
            if (method == null || string.IsNullOrEmpty(expectedSha256))
            {
                return false;
            }

            actualSha256 = ComputeSha256(method);
            return string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 生成不含元数据令牌、不受本地文化影响的规范化 IL 文本表示：
        /// Label 映射为目标指令序号，LocalBuilder 序列化为 <c>(LocalIndex, LocalType.FullName)</c>，
        /// MethodBase/FieldInfo 含 <c>DeclaringType.FullName</c> 与完整签名。
        /// </summary>
        public static string ComputeCanonicalRepresentation(MethodBase method)
        {
            if (method == null)
            {
                throw new ArgumentNullException(nameof(method));
            }

            List<CodeInstruction> instructions = PatchProcessor.GetOriginalInstructions(method);
            if (instructions == null)
            {
                throw new InvalidOperationException($"无法读取方法 IL 指令序列: {FormatMethod(method)}");
            }

            // 第一遍：收集所有 Label 到指令序号的确定性映射
            Dictionary<Label, int> labelToIndex = new Dictionary<Label, int>();
            for (int i = 0; i < instructions.Count; i++)
            {
                List<Label> labels = instructions[i].labels;
                if (labels == null)
                {
                    continue;
                }

                for (int j = 0; j < labels.Count; j++)
                {
                    Label label = labels[j];
                    if (!labelToIndex.ContainsKey(label))
                    {
                        labelToIndex.Add(label, i);
                    }
                }
            }

            // 第二遍：逐条指令序列化操作码、操作数与异常块
            StringBuilder sb = new StringBuilder(instructions.Count * 48);
            sb.Append("METHOD|");
            AppendMethodSignature(sb, method);
            sb.Append('|').Append(instructions.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');

            for (int i = 0; i < instructions.Count; i++)
            {
                CodeInstruction ins = instructions[i];
                sb.Append(i.ToString(CultureInfo.InvariantCulture))
                  .Append('|')
                  .Append(((ushort)ins.opcode.Value).ToString("x4", CultureInfo.InvariantCulture))
                  .Append(':')
                  .Append(ins.opcode.Name)
                  .Append('|');

                AppendOperand(sb, ins.operand, labelToIndex);

                List<ExceptionBlock> blocks = ins.blocks;
                if (blocks != null && blocks.Count > 0)
                {
                    sb.Append("|BLK[");
                    for (int b = 0; b < blocks.Count; b++)
                    {
                        if (b > 0)
                        {
                            sb.Append(',');
                        }
                        ExceptionBlock blk = blocks[b];
                        sb.Append(blk.blockType.ToString())
                          .Append(':')
                          .Append(FormatType(blk.catchType));
                    }
                    sb.Append(']');
                }

                sb.Append('\n');
            }

            return sb.ToString();
        }

        private static void AppendOperand(StringBuilder sb, object operand, Dictionary<Label, int> labelToIndex)
        {
            if (operand == null)
            {
                sb.Append("null");
                return;
            }

            if (operand is Label label)
            {
                sb.Append("L:");
                sb.Append(labelToIndex.TryGetValue(label, out int targetIndex)
                    ? targetIndex.ToString(CultureInfo.InvariantCulture)
                    : "?");
                return;
            }

            if (operand is Label[] labels)
            {
                sb.Append("L[");
                for (int i = 0; i < labels.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(',');
                    }
                    sb.Append(labelToIndex.TryGetValue(labels[i], out int targetIndex)
                        ? targetIndex.ToString(CultureInfo.InvariantCulture)
                        : "?");
                }
                sb.Append(']');
                return;
            }

            if (operand is LocalVariableInfo local)
            {
                sb.Append("Loc(")
                  .Append(local.LocalIndex.ToString(CultureInfo.InvariantCulture))
                  .Append(':')
                  .Append(FormatType(local.LocalType))
                  .Append(')');
                return;
            }

            if (operand is MethodBase method)
            {
                sb.Append("Mtd(");
                AppendMethodSignature(sb, method);
                sb.Append(')');
                return;
            }

            if (operand is FieldInfo field)
            {
                sb.Append("Fld(")
                  .Append(FormatType(field.DeclaringType))
                  .Append("::")
                  .Append(field.Name)
                  .Append(':')
                  .Append(FormatType(field.FieldType))
                  .Append(')');
                return;
            }

            if (operand is Type type)
            {
                sb.Append("Typ(").Append(FormatType(type)).Append(')');
                return;
            }

            if (operand is string str)
            {
                sb.Append("Str(")
                  .Append(str.Length.ToString(CultureInfo.InvariantCulture))
                  .Append(':');
                AppendEscapedString(sb, str);
                sb.Append(')');
                return;
            }

            if (operand is float f32)
            {
                int bits = BitConverter.ToInt32(BitConverter.GetBytes(f32), 0);
                sb.Append("F32(").Append(bits.ToString("x8", CultureInfo.InvariantCulture)).Append(')');
                return;
            }

            if (operand is double f64)
            {
                long bits = BitConverter.DoubleToInt64Bits(f64);
                sb.Append("F64(").Append(bits.ToString("x16", CultureInfo.InvariantCulture)).Append(')');
                return;
            }

            if (operand is IFormattable formattable)
            {
                sb.Append(operand.GetType().Name)
                  .Append('(')
                  .Append(formattable.ToString(null, CultureInfo.InvariantCulture))
                  .Append(')');
                return;
            }

            sb.Append("Obj(").Append(FormatType(operand.GetType())).Append(')');
        }

        private static void AppendMethodSignature(StringBuilder sb, MethodBase method)
        {
            sb.Append(FormatType(method.DeclaringType))
              .Append("::")
              .Append(method.Name);

            if (method is MethodInfo mi && mi.IsGenericMethod)
            {
                Type[] genArgs = mi.GetGenericArguments();
                sb.Append('<');
                for (int i = 0; i < genArgs.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(',');
                    }
                    sb.Append(FormatType(genArgs[i]));
                }
                sb.Append('>');
            }

            sb.Append('(');
            ParameterInfo[] parameters = method.GetParameters();
            for (int i = 0; i < parameters.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }
                sb.Append(FormatType(parameters[i].ParameterType));
            }
            sb.Append(')');

            if (method is MethodInfo methodInfo)
            {
                sb.Append("->").Append(FormatType(methodInfo.ReturnType));
            }
        }

        /// <summary>
        /// 确定性格式化类型全名（处理泛型参数、数组、指针、ByRef，避免直接调用 <see cref="object.ToString"/>）。
        /// </summary>
        public static string FormatType(Type type)
        {
            if (type == null)
            {
                return "<null>";
            }

            if (type.IsGenericParameter)
            {
                string prefix = type.DeclaringMethod != null ? "!!" : "!";
                return prefix + type.GenericParameterPosition.ToString(CultureInfo.InvariantCulture);
            }

            if (type.IsByRef)
            {
                return FormatType(type.GetElementType()) + "&";
            }

            if (type.IsPointer)
            {
                return FormatType(type.GetElementType()) + "*";
            }

            if (type.IsArray)
            {
                int rank = type.GetArrayRank();
                string commas = rank > 1 ? new string(',', rank - 1) : string.Empty;
                return FormatType(type.GetElementType()) + "[" + commas + "]";
            }

            if (type.IsGenericType)
            {
                Type genericDef = type.GetGenericTypeDefinition();
                string defName = genericDef.FullName ?? (genericDef.Namespace + "." + genericDef.Name);
                Type[] args = type.GetGenericArguments();
                StringBuilder sb = new StringBuilder(defName.Length + args.Length * 16);
                sb.Append(defName).Append('<');
                for (int i = 0; i < args.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(',');
                    }
                    sb.Append(FormatType(args[i]));
                }
                sb.Append('>');
                return sb.ToString();
            }

            return type.FullName ?? (string.IsNullOrEmpty(type.Namespace) ? type.Name : type.Namespace + "." + type.Name);
        }

        private static void AppendEscapedString(StringBuilder sb, string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }
        }

        private static string ToLowerHex(byte[] bytes)
        {
            const string hexChars = "0123456789abcdef";
            char[] chars = new char[bytes.Length * 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                chars[i * 2] = hexChars[b >> 4];
                chars[i * 2 + 1] = hexChars[b & 0x0F];
            }
            return new string(chars);
        }

        // === Harmony 替身帧还原与调用方扫描（红线 6 共用） ===

        /// <summary>
        /// 调用 <see cref="Harmony.GetOriginalMethodFromStackframe"/> 还原替身帧，外层包 <c>try/catch</c> 兜底。
        /// </summary>
        public static MethodBase TryGetOriginalMethodFromStackframe(StackFrame frame)
        {
            if (frame == null)
            {
                return null;
            }

            try
            {
                return Harmony.GetOriginalMethodFromStackframe(frame);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 解析单个栈帧的真实方法：对非本 Mod 自身帧先通过 <see cref="TryGetOriginalMethodFromStackframe"/>
        /// 经 Harmony 还原替身帧（覆盖 Mono 下空帧、无声明类型帧及 <c>*_PatchN</c> 动态包装帧），
        /// 还原失败或返回空时再回退至原始 <see cref="StackFrame.GetMethod"/>。
        /// </summary>
        public static MethodBase ResolveFrameMethod(StackFrame frame, out MethodBase rawMethod)
        {
            rawMethod = null;
            if (frame == null)
            {
                return null;
            }

            try
            {
                rawMethod = frame.GetMethod();
            }
            catch
            {
                rawMethod = null;
            }

            // 本程序集自身未打补丁的辅助/Prefix 帧直接快路径返回
            if (rawMethod != null
                && rawMethod.DeclaringType != null
                && rawMethod.DeclaringType.Assembly == typeof(IlFingerprint).Assembly
                && rawMethod.Name.IndexOf("_Patch", StringComparison.Ordinal) < 0)
            {
                return rawMethod;
            }

            MethodBase restored = TryGetOriginalMethodFromStackframe(frame);
            if (restored != null)
            {
                return restored;
            }

            return rawMethod;
        }

        /// <summary>
        /// 按红线 6 从栈顶扫描首个业务调用方帧：
        /// 遇空帧／无声明类型帧先经 Harmony 还原，仍无法还原才跳过；
        /// 同时跳过被补丁方法本身、指定跳过类型、本 Mod 程序集以及 Harmony/MonoMod 内部帧。
        /// </summary>
        public static MethodBase FindFirstBusinessCaller(
            StackTrace stackTrace,
            MethodBase patchedMethod,
            Type skipDeclaringType,
            Assembly selfAssembly)
        {
            if (stackTrace == null)
            {
                return null;
            }

            int count = stackTrace.FrameCount;
            for (int i = 0; i < count; i++)
            {
                StackFrame frame = stackTrace.GetFrame(i);
                MethodBase resolved = ResolveFrameMethod(frame, out _);
                if (resolved == null)
                {
                    continue;
                }

                Type declType = resolved.DeclaringType;
                if (declType == null)
                {
                    continue;
                }

                if (patchedMethod != null && resolved == patchedMethod)
                {
                    continue;
                }

                if (skipDeclaringType != null && declType == skipDeclaringType)
                {
                    continue;
                }

                if (selfAssembly != null && declType.Assembly == selfAssembly)
                {
                    continue;
                }

                string ns = declType.Namespace;
                if (!string.IsNullOrEmpty(ns)
                    && (ns.StartsWith("HarmonyLib", StringComparison.Ordinal)
                        || ns.StartsWith("MonoMod", StringComparison.Ordinal)))
                {
                    continue;
                }

                return resolved;
            }

            return null;
        }

        /// <summary>
        /// 格式化方法名为可读标签，供日志汇总使用。
        /// </summary>
        public static string FormatMethod(MethodBase method)
        {
            if (method == null)
            {
                return "<null>";
            }

            string decl = method.DeclaringType != null ? FormatType(method.DeclaringType) : "<nullDeclType>";
            return decl + "." + method.Name;
        }

        /// <summary>
        /// 格式化方法完整签名（声明类型、名称、泛型实参、参数与返回类型），用于确定性排序与区分重载。
        /// </summary>
        public static string FormatMethodSignature(MethodBase method)
        {
            if (method == null)
            {
                return "<null>";
            }

            StringBuilder sb = new StringBuilder(128);
            AppendMethodSignature(sb, method);
            return sb.ToString();
        }

        #endregion
    }
}
