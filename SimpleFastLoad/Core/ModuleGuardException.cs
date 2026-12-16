using System;

namespace SimpleFastLoad.Core
{
    /// <summary>
    /// 模块安装时的预期内停用：IL 指纹不符、补丁目标或私有字段缺失。
    /// <see cref="FastLoadBootstrap"/> 捕获后只记一行 WARN、不打印调用栈（红线 7），并照常撤下该模块已挂上的补丁。
    /// </summary>
    public sealed class ModuleGuardException : Exception
    {
        public ModuleGuardException(string message)
            : base(message)
        {
        }
    }
}
