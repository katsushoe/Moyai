using System.Diagnostics;
using Moyai.Cli;

namespace Moyai.Mcp.Tests;

public sealed class TrayStartTests
{
    [Fact]
    public void HostWasRunningStartsTrayWithHost()
        => Assert.Equal(["--skip-update", "--autostart"], TrayStart.ArgumentsFor(startHost: true));

    [Fact]
    public void OnlyTrayWasRunningStartsTrayOnly()
        => Assert.Equal(["--skip-update"], TrayStart.ArgumentsFor(startHost: false));

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void StartHostAcceptsOnlyExplicitBooleans(string value, bool expected)
        => Assert.Equal(expected, TrayStart.ParseStartHost(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("True")]
    public void StartHostRejectsOtherValues(string? value)
        => Assert.Throws<ArgumentException>(() => TrayStart.ParseStartHost(value));

    [Fact]
    public void TrayPathMustBeAbsolute()
        => Assert.Throws<ArgumentException>(() => TrayStart.ValidateTrayPath(@"tray\Moyai.Tray.exe"));

    [Fact]
    public void TrayPathMustNameTheTrayExecutable()
    {
        string directory = CreateDirectory();
        string other = Path.Combine(directory, "Other.exe");
        File.WriteAllText(other, "");
        Assert.Throws<ArgumentException>(() => TrayStart.ValidateTrayPath(other));
    }

    [Fact]
    public void MissingTrayExecutableIsRejected()
        => Assert.Throws<FileNotFoundException>(() => TrayStart.ValidateTrayPath(Path.Combine(CreateDirectory(), TrayStart.TrayFileName)));

    [Fact]
    public void ExistingTrayExecutableIsAccepted()
    {
        string tray = Path.Combine(CreateDirectory(), TrayStart.TrayFileName);
        File.WriteAllText(tray, "");
        Assert.Equal(tray, TrayStart.ValidateTrayPath(tray));
    }

    [Fact]
    public void StartLaunchesTrayWithoutShellAndDoesNotWait()
    {
        string tray = Path.Combine(CreateDirectory(), TrayStart.TrayFileName);
        ProcessStartInfo? captured = null;
        int id = TrayStart.Start(tray, startHost: true, info => { captured = info; return Process.GetCurrentProcess(); }, isElevated: () => false);
        Assert.Equal(Environment.ProcessId, id);
        Assert.NotNull(captured);
        Assert.Equal(tray, captured!.FileName);
        Assert.False(captured.UseShellExecute);
        Assert.Equal(Path.GetDirectoryName(tray), captured.WorkingDirectory);
        Assert.Equal(["--skip-update", "--autostart"], captured.ArgumentList);
    }

    [Fact]
    public void StartFailsWhenNoProcessIsCreated()
        => Assert.Throws<InvalidOperationException>(() => TrayStart.Start(@"C:\Moyai\bin\tray\Moyai.Tray.exe", false, _ => null, isElevated: () => false));

    [Fact]
    public void ElevatedStartUsesTheDesktopUserInsteadOfInheritingElevation()
    {
        string tray = Path.Combine(CreateDirectory(), TrayStart.TrayFileName);
        bool inherited = false;
        (string Path, IReadOnlyList<string> Arguments, string Directory)? desktop = null;
        int id = TrayStart.Start(tray, startHost: true, _ => { inherited = true; return null; }, isElevated: () => true,
            startAsDesktopUser: (path, arguments, directory) => { desktop = (path, arguments, directory); return 4242; });
        Assert.Equal(4242, id);
        Assert.False(inherited);
        Assert.NotNull(desktop);
        Assert.Equal(tray, desktop!.Value.Path);
        Assert.Equal(["--skip-update", "--autostart"], desktop.Value.Arguments);
        Assert.Equal(Path.GetDirectoryName(tray), desktop.Value.Directory);
    }

    [Fact]
    public void DesktopCommandLineQuotesTheExecutableAndKeepsArguments()
        => Assert.Equal("\"C:\\Program Files\\Moyai\\bin\\tray\\Moyai.Tray.exe\" --skip-update --autostart",
            DesktopUserProcess.BuildCommandLine(@"C:\Program Files\Moyai\bin\tray\Moyai.Tray.exe", ["--skip-update", "--autostart"]));

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("quo\"te")]
    public void DesktopCommandLineRejectsArgumentsThatNeedQuoting(string argument)
        => Assert.Throws<ArgumentException>(() => DesktopUserProcess.BuildCommandLine(@"C:\Moyai\Moyai.Tray.exe", [argument]));

    private static string CreateDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "moyai-tray-start-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
