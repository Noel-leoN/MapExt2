using System.Runtime.Versioning;
using MapExTools.Core.Launch;

namespace MapExTools.Tests.Launch;

[SupportedOSPlatform("windows")]
public sealed class SteamRegistryTests
{
    [Fact]
    public void EvaluateActiveProcess_NoRunningSteamPids_ReturnsNotRunning()
    {
        // 即使注册表残留上次崩溃的 pid 与 ActiveUser，只要没有存活进程也判为未运行
        Assert.Equal(SteamClientState.NotRunning, SteamRegistry.EvaluateActiveProcess([], 12528, 127701251));
    }

    [Fact]
    public void EvaluateActiveProcess_MatchingPidAndNonZeroUser_ReturnsReady()
    {
        Assert.Equal(SteamClientState.Ready, SteamRegistry.EvaluateActiveProcess([12528], 12528, 127701251));
    }

    [Fact]
    public void EvaluateActiveProcess_MultiplePids_MatchesActiveOne_ReturnsReady()
    {
        Assert.Equal(SteamClientState.Ready, SteamRegistry.EvaluateActiveProcess([4000, 12528], 12528, 42));
    }

    [Fact]
    public void EvaluateActiveProcess_HighBitAccountIdStoredAsNegativeInt_ReturnsReady()
    {
        // REG_DWORD 在 .NET 中按有符号 int 返回，高位 Steam3 AccountID 表现为负数，不能用 > 0 误判
        int signedHighBitUser = unchecked((int)0x80000001u);
        Assert.Equal(SteamClientState.Ready, SteamRegistry.EvaluateActiveProcess([12528], 12528, signedHighBitUser));
    }

    [Fact]
    public void EvaluateActiveProcess_ZeroActiveUser_ReturnsStartingOrLoggedOut()
    {
        Assert.Equal(SteamClientState.StartingOrLoggedOut, SteamRegistry.EvaluateActiveProcess([12528], 12528, 0));
    }

    [Fact]
    public void EvaluateActiveProcess_StalePidNotInRunningPids_ReturnsStartingOrLoggedOut()
    {
        Assert.Equal(SteamClientState.StartingOrLoggedOut, SteamRegistry.EvaluateActiveProcess([9999], 12528, 127701251));
    }

    [Theory]
    [InlineData(null, 127701251)]
    [InlineData(0, 127701251)]
    [InlineData(12528, null)]
    [InlineData("12528", 127701251)]
    [InlineData(12528, "127701251")]
    public void EvaluateActiveProcess_MissingOrInvalidRegistryValues_ReturnsStartingOrLoggedOut(object? pid, object? user)
    {
        Assert.Equal(SteamClientState.StartingOrLoggedOut, SteamRegistry.EvaluateActiveProcess([12528], pid, user));
    }
}
