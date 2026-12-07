using System.Text.Json;
using System.Text.Json.Serialization;

namespace MapExTools.Core.Config;

/// <summary>
/// 主窗口几何配置，存于 <c>MapExTools.json</c> 的 <c>window</c> 字段。
/// 坐标与宽高均对应 Win32 <c>WINDOWPLACEMENT.rcNormalPosition</c>（workspace 物理像素坐标），
/// 在 <c>PerMonitorV2</c> 多屏异 DPI 及左/顶停靠任务栏环境下可直接无漂移往返。
/// </summary>
public sealed record WindowPlacementConfig(int Left, int Top, int Width, int Height, bool Maximized)
{
    /// <summary>本版本不认识的字段，原样保留。</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public bool Equals(WindowPlacementConfig? other) =>
        other is not null
        && Left == other.Left
        && Top == other.Top
        && Width == other.Width
        && Height == other.Height
        && Maximized == other.Maximized;

    public override int GetHashCode() => HashCode.Combine(Left, Top, Width, Height, Maximized);
}
