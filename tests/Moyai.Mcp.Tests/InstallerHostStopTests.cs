using Moyai.Cli;

namespace Moyai.Mcp.Tests;

public sealed class InstallerHostStopTests
{
    [Fact]
    public void HostPathMustBeAbsolute()
        => Assert.Throws<ArgumentException>(() => InstallerHostStop.ValidateHostPath(@"host\Moyai.Mcp.exe"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void HostPathIsRequired(string? value)
        => Assert.Throws<ArgumentException>(() => InstallerHostStop.ValidateHostPath(value));

    [Fact]
    public void HostPathMustNameTheHostExecutable()
        => Assert.Throws<ArgumentException>(() => InstallerHostStop.ValidateHostPath(@"C:\Moyai\bin\host\Other.exe"));

    [Fact]
    public void MissingHostIsAcceptedBecauseNothingNeedsStopping()
        => Assert.Equal(@"C:\Moyai\bin\host\Moyai.Mcp.exe", InstallerHostStop.ValidateHostPath(@"C:\Moyai\bin\host\Moyai.Mcp.exe"));

    [Theory]
    [InlineData(@"C:\Moyai\bin\host\Moyai.Mcp.exe", true)]
    [InlineData(@"c:\moyai\BIN\host\moyai.mcp.exe", true)]
    [InlineData(@"D:\Other\bin\host\Moyai.Mcp.exe", false)]
    [InlineData(null, false)]
    public void OnlyTheInstalledHostIsTargeted(string? processPath, bool expected)
        => Assert.Equal(expected, InstallerHostStop.IsInstalledHost(processPath, @"C:\Moyai\bin\host\Moyai.Mcp.exe"));
}
