using System.Runtime.Versioning;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Moyai.Configuration;

/// <summary>自動起動の登録内容です。インストールの取り消し時に元へ戻すために保存します。</summary>
/// <param name="TaskXml">タスク スケジューラの登録内容。未登録ならnullです。</param>
/// <param name="RunValue">2.1.6.0以前が使っていたRunキーの値。未登録ならnullです。</param>
public sealed record TrayAutostartState(string? TaskXml, string? RunValue);

/// <summary>自動起動の登録先です。</summary>
public interface ITrayAutostartStore
{
    string UserSid { get; }
    string? ReadTaskXml();
    void RegisterTask(string xml);
    void DeleteTask();
    string? ReadRunValue();
    /// <summary>ユーザーがWindowsの設定やタスク マネージャーでRunキーの項目を無効にしているかを返します。</summary>
    bool IsRunValueDisabledByUser();
    void WriteRunValue(string value);
    void DeleteRunValue();
}

/// <summary>
/// ログオン時のトレイ自動起動を、ユーザー別のタスクとして管理します。
/// Runキーはエクスプローラーが処理するため、サインイン時にエクスプローラーが異常終了すると起動されません（ADR 0030）。
/// </summary>
public sealed class TrayAutostart(ITrayAutostartStore store)
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    [SupportedOSPlatform("windows")]
    public static TrayAutostart ForCurrentUser() => new(new WindowsTrayAutostartStore());

    public TrayAutostartState Capture() => new(store.ReadTaskXml(), store.ReadRunValue());

    /// <summary>有効な登録の起動コマンドを返します。無効または未登録ならnullです。</summary>
    public string? EnabledCommand()
    {
        if (ParseTask(store.ReadTaskXml()) is { Enabled: true } task) return $"\"{task.Command}\" {task.Arguments}".TrimEnd();
        return store.IsRunValueDisabledByUser() ? null : store.ReadRunValue();
    }

    /// <summary>タスクを登録し、二重に起動しないよう以前のRunキーの値を削除します。</summary>
    public void Enable(string trayPath)
    {
        store.RegisterTask(CreateTaskXml(trayPath, store.UserSid));
        store.DeleteRunValue();
    }

    public void Disable()
    {
        store.DeleteTask();
        store.DeleteRunValue();
    }

    /// <summary>この製品が登録したRunキーの値をタスクへ移します。ユーザーが無効にしていた場合は無効のままにします。</summary>
    public void MigrateRunValue(string trayPath)
    {
        if (!OwnsRunValue(trayPath)) return;
        if (store.IsRunValueDisabledByUser() || store.ReadTaskXml() is not null) store.DeleteRunValue();
        else Enable(trayPath);
    }

    /// <summary>指定したトレイを起動する登録だけを削除します。</summary>
    public void RemoveOwned(string trayPath)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(ParseTask(store.ReadTaskXml())?.Command, trayPath)) store.DeleteTask();
        if (OwnsRunValue(trayPath)) store.DeleteRunValue();
    }

    public void Restore(TrayAutostartState state)
    {
        if (state.TaskXml is null) store.DeleteTask();
        else store.RegisterTask(state.TaskXml);
        if (state.RunValue is null) store.DeleteRunValue();
        else store.WriteRunValue(state.RunValue);
    }

    private bool OwnsRunValue(string trayPath) =>
        store.ReadRunValue()?.StartsWith($"\"{trayPath}\"", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// 既定値のままではバッテリー駆動時に起動せず、72時間で終了させられ、優先度も通常より低くなるため、明示的に指定します。
    /// </summary>
    internal static string CreateTaskXml(string trayPath, string userSid) =>
        new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "RegistrationInfo",
                new XElement(Ns + "Author", "Akatsukisoft"),
                new XElement(Ns + "Description", "Starts the Moyai tray controller when this user signs in to Windows.")),
            new XElement(Ns + "Triggers",
                new XElement(Ns + "LogonTrigger",
                    new XElement(Ns + "Enabled", true),
                    new XElement(Ns + "UserId", userSid))),
            new XElement(Ns + "Principals",
                new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(Ns + "UserId", userSid),
                    new XElement(Ns + "LogonType", "InteractiveToken"),
                    new XElement(Ns + "RunLevel", "LeastPrivilege"))),
            new XElement(Ns + "Settings",
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Ns + "DisallowStartIfOnBatteries", false),
                new XElement(Ns + "StopIfGoingOnBatteries", false),
                new XElement(Ns + "Enabled", true),
                new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                new XElement(Ns + "Priority", 5)),
            new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(Ns + "Exec",
                    new XElement(Ns + "Command", trayPath),
                    new XElement(Ns + "Arguments", "--autostart"),
                    new XElement(Ns + "WorkingDirectory", Path.GetDirectoryName(trayPath))))).ToString();

    private static (bool Enabled, string Command, string? Arguments)? ParseTask(string? xml)
    {
        if (xml is null) return null;
        XElement task = XDocument.Parse(xml).Root!;
        XElement? action = task.Element(Ns + "Actions")?.Element(Ns + "Exec");
        if (action?.Element(Ns + "Command")?.Value is not { } command) return null;
        string? enabled = task.Element(Ns + "Settings")?.Element(Ns + "Enabled")?.Value;
        return (enabled is null || XmlConvert.ToBoolean(enabled), command.Trim('"'), action.Element(Ns + "Arguments")?.Value);
    }
}

/// <summary>現在のユーザーのタスク スケジューラとRunキーを読み書きします。</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsTrayAutostartStore : ITrayAutostartStore
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const int CreateOrUpdate = 6;
    private const int LogonInteractiveToken = 3;
    private readonly string _name;

    internal WindowsTrayAutostartStore(string name = "Akatsukisoft.Moyai.Tray")
    {
        _name = name;
        using var identity = WindowsIdentity.GetCurrent();
        UserSid = identity.User!.Value;
    }

    public string UserSid { get; }

    /// <summary>タスク名はPC全体で共有されるため、ユーザーごとに分けます。</summary>
    internal string TaskName => $"{_name}.{UserSid}";

    public string? ReadTaskXml()
    {
        try { return OpenFolder().GetTask(TaskName).GetXml(); }
        catch (FileNotFoundException) { return null; }
    }

    public void RegisterTask(string xml)
    {
        // 管理者権限のインストーラーが登録しても、後から本人が通常権限で変更・削除できるようにします。
        string access = $"D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;{UserSid})";
        _ = OpenFolder().RegisterTask(TaskName, xml, CreateOrUpdate, null, null, LogonInteractiveToken, access);
    }

    public void DeleteTask()
    {
        try { OpenFolder().DeleteTask(TaskName, 0); }
        catch (FileNotFoundException) { }
    }

    public string? ReadRunValue()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(_name) as string;
    }

    public bool IsRunValueDisabledByUser()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return key?.GetValue(_name) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
    }

    public void WriteRunValue(string value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        key.SetValue(_name, value, RegistryValueKind.String);
    }

    public void DeleteRunValue()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        key?.DeleteValue(_name, false);
    }

    private static ITaskFolder OpenFolder()
    {
        Type type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        var service = (ITaskService)Activator.CreateInstance(type)!;
        service.Connect(null, null, null, null);
        return service.GetFolder("\\");
    }
}
