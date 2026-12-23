using System.Xml.Linq;
using Moyai.Configuration;

namespace Moyai.Mcp.Tests;

public sealed class TrayAutostartTests
{
    private const string Tray = @"C:\Program Files\A & B\bin\tray\Moyai.Tray.exe";
    private const string LegacyValue = $"\"{Tray}\" --autostart";

    [Fact]
    public void EnableRegistersTheTaskAndRemovesTheRunValue()
    {
        var store = new FakeStore { RunValue = LegacyValue };
        var autostart = new TrayAutostart(store);

        autostart.Enable(Tray);

        Assert.Null(store.RunValue);
        Assert.Equal(LegacyValue, autostart.EnabledCommand());
        XElement task = XElement.Parse(store.TaskXml!);
        XNamespace ns = task.Name.Namespace;
        Assert.Equal(store.UserSid, task.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value);
        Assert.Equal("LeastPrivilege", task.Descendants(ns + "RunLevel").Single().Value);
        Assert.Equal("PT0S", task.Descendants(ns + "ExecutionTimeLimit").Single().Value);
        Assert.Equal("false", task.Descendants(ns + "DisallowStartIfOnBatteries").Single().Value);
    }

    [Fact]
    public void DisableRemovesBothRegistrations()
    {
        var store = new FakeStore { RunValue = LegacyValue, TaskXml = TrayAutostart.CreateTaskXml(Tray, "S-1-5-21-1") };
        var autostart = new TrayAutostart(store);

        autostart.Disable();

        Assert.Equal(new TrayAutostartState(null, null), autostart.Capture());
        Assert.Null(autostart.EnabledCommand());
    }

    [Theory]
    [InlineData(LegacyValue, false, true, true)]
    [InlineData(LegacyValue, true, false, true)]
    [InlineData(null, false, false, true)]
    [InlineData("\"C:\\Other\\Moyai.Tray.exe\" --autostart", false, false, false)]
    public void MigrationKeepsTheUsersChoice(string? runValue, bool disabledByUser, bool expectTask, bool expectRunValueRemoved)
    {
        var store = new FakeStore { RunValue = runValue, RunValueDisabled = disabledByUser };

        new TrayAutostart(store).MigrateRunValue(Tray);

        Assert.Equal(expectTask, store.TaskXml is not null);
        Assert.Equal(expectRunValueRemoved, store.RunValue is null);
    }

    [Fact]
    public void ATaskDisabledInTaskSchedulerIsReportedAsDisabled()
    {
        var store = new FakeStore();
        XElement task = XElement.Parse(TrayAutostart.CreateTaskXml(Tray, store.UserSid));
        XNamespace ns = task.Name.Namespace;
        task.Element(ns + "Settings")!.Element(ns + "Enabled")!.Value = "false";
        store.TaskXml = task.ToString();

        Assert.Null(new TrayAutostart(store).EnabledCommand());
    }

    [Fact]
    public void RemoveOwnedKeepsAnotherInstallation()
    {
        var store = new FakeStore();
        var autostart = new TrayAutostart(store);
        autostart.Enable(Tray);

        autostart.RemoveOwned(@"C:\Other\Moyai.Tray.exe");
        Assert.NotNull(store.TaskXml);
        autostart.RemoveOwned(Tray.ToUpperInvariant());
        Assert.Null(store.TaskXml);
    }

    [Fact]
    public void RestoreReturnsToTheRunValueAfterAMigration()
    {
        var store = new FakeStore { RunValue = LegacyValue };
        var autostart = new TrayAutostart(store);
        TrayAutostartState original = autostart.Capture();
        autostart.MigrateRunValue(Tray);

        autostart.Restore(original);

        Assert.Equal(original, autostart.Capture());
    }

    /// <summary>実際のタスク スケジューラに、製品とは別名のタスクを登録して読み戻します。タスクは実行されません。</summary>
    [Fact]
    public void WindowsStoreRegistersReadsAndDeletesATask()
    {
        var store = new WindowsTrayAutostartStore("Akatsukisoft.Moyai.Test." + Guid.NewGuid().ToString("N"));
        var autostart = new TrayAutostart(store);
        try
        {
            Assert.Null(store.ReadTaskXml());
            autostart.Enable(Tray);
            Assert.Equal(LegacyValue, autostart.EnabledCommand());
            TrayAutostartState registered = autostart.Capture();
            autostart.Restore(registered);
            Assert.Equal(registered, autostart.Capture());
        }
        finally { autostart.Disable(); }
        Assert.Equal(new TrayAutostartState(null, null), autostart.Capture());
    }

    /// <summary>トレイは画面用のSTAスレッドから読み取ります。ほかのスレッドが先に終了しても失敗しないことを確認します。</summary>
    [Fact]
    public void WindowsStoreReadsFromManyShortLivedStaThreads()
    {
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        Thread[] threads = [.. Enumerable.Range(0, 40).Select(_ => new Thread(() =>
        {
            try { Assert.Null(new WindowsTrayAutostartStore("Akatsukisoft.Moyai.Test.Missing").ReadTaskXml()); }
            catch (Exception exception) { errors.Add(exception); }
        }))];
        foreach (Thread thread in threads)
        {
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        foreach (Thread thread in threads) thread.Join();

        Assert.Empty(errors);
    }

    private sealed class FakeStore : ITrayAutostartStore
    {
        public string? TaskXml { get; set; }
        public string? RunValue { get; set; }
        public bool RunValueDisabled { get; init; }
        public string UserSid => "S-1-5-21-1-2-3-1001";
        public string? ReadTaskXml() => TaskXml;
        public void RegisterTask(string xml) => TaskXml = xml;
        public void DeleteTask() => TaskXml = null;
        public string? ReadRunValue() => RunValue;
        public bool IsRunValueDisabledByUser() => RunValueDisabled;
        public void WriteRunValue(string value) => RunValue = value;
        public void DeleteRunValue() => RunValue = null;
    }
}
