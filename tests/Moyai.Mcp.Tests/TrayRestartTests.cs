using Moyai.Tray;

namespace Moyai.Mcp.Tests;

public sealed class TrayRestartTests
{
    [Fact]
    public void RunningHostRestartsTrayWithHost()
    {
        var calls = new List<(string Arguments, int Flags)>();
        var restart = new TrayRestart((arguments, flags) => { calls.Add((arguments, flags)); return 0; });
        restart.Update(ServerState.Running);
        Assert.Equal(("--skip-update --autostart", TrayRestart.UpdateOnlyFlags), Assert.Single(calls));
    }

    [Fact]
    public void StoppedHostRestartsTrayOnly()
    {
        var restart = new TrayRestart((_, _) => 0);
        restart.Update(ServerState.Stopped);
        Assert.Equal("--skip-update", restart.Registered);
    }

    [Fact]
    public void FlagsRestartOnlyForUpdates()
    {
        // RESTART_NO_PATCH (0x4) must stay clear; crash, hang and reboot restarts stay disabled.
        Assert.Equal(0, TrayRestart.UpdateOnlyFlags & 0x4);
        Assert.Equal(0x1 | 0x2 | 0x8, TrayRestart.UpdateOnlyFlags);
    }

    [Fact]
    public void UnchangedStateIsNotRegisteredAgain()
    {
        int calls = 0;
        var restart = new TrayRestart((_, _) => { calls++; return 0; });
        restart.Update(ServerState.Running);
        restart.Update(ServerState.Running);
        Assert.Equal(1, calls);
        restart.Update(ServerState.Stopped);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("Error")]
    [InlineData("NotResponding")]
    public void UncertainStateKeepsPreviousRegistration(string state)
    {
        var restart = new TrayRestart((_, _) => 0);
        restart.Update(ServerState.Running);
        restart.Update(Enum.Parse<ServerState>(state));
        Assert.Equal("--skip-update --autostart", restart.Registered);
    }

    [Fact]
    public void UnknownInitialStateRegistersTrayOnly()
    {
        var restart = new TrayRestart((_, _) => 0);
        restart.Update(null);
        Assert.Equal("--skip-update", restart.Registered);
    }

    [Fact]
    public void FailedRegistrationIsRetried()
    {
        int calls = 0;
        var restart = new TrayRestart((_, _) => ++calls == 1 ? unchecked((int)0x80070057) : 0);
        restart.Update(ServerState.Running);
        Assert.Null(restart.Registered);
        restart.Update(ServerState.Running);
        Assert.Equal("--skip-update --autostart", restart.Registered);
    }
}
