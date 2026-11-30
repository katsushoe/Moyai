using System.Diagnostics;
using Moyai.Configuration;

namespace Moyai.Cli;

/// <summary>
/// MSIがファイルを置き換える前に、インストール先のMCPホストを停止します。
/// ホストはウィンドウを持たないため、Windows Restart Managerでは確実に閉じられず、ファイルが使用中のまま残ることがあります。
/// まず制御パイプで正常停止を求め、時間内に終了しなければインストール先のホストだけを強制終了します。
/// </summary>
public static class InstallerHostStop
{
    public const string HostFileName = "Moyai.Mcp.exe";

    public static string ValidateHostPath(string? hostPath)
    {
        if (string.IsNullOrWhiteSpace(hostPath)) throw new ArgumentException("--host-path requires a path.");
        if (!Path.IsPathFullyQualified(hostPath)) throw new ArgumentException("--host-path must be an absolute path.");
        string fullPath = Path.GetFullPath(hostPath);
        if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(fullPath), HostFileName))
            throw new ArgumentException("--host-path must name " + HostFileName + ".");
        return fullPath;
    }

    /// <summary>実行ファイルのパスがインストール先のホストと一致するかを判定します。</summary>
    public static bool IsInstalledHost(string? processPath, string hostPath)
        => processPath is not null && StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(processPath), hostPath);

    public static async Task<object> StopAsync(string hostPath, TimeSpan? gracefulBudget = null)
    {
        TimeSpan budget = gracefulBudget ?? TimeSpan.FromSeconds(15);
        string graceful = "not_running";
        try
        {
            HostControlResponse? response = await UserHostControl.SendAsync("stop", TimeSpan.FromSeconds(2));
            if (response is not null) graceful = response.Ok ? "stop_requested" : "stop_rejected";
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException)
        {
            graceful = "control_failed";
        }

        var stopped = new List<int>();
        var killed = new List<int>();
        var failed = new List<int>();
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(HostFileName)))
        {
            using (process)
            {
                string? path;
                try { path = process.MainModule?.FileName; }
                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException) { continue; }
                if (!IsInstalledHost(path, hostPath)) continue;
                try
                {
                    using var timeout = new CancellationTokenSource(budget);
                    try
                    {
                        await process.WaitForExitAsync(timeout.Token);
                        stopped.Add(process.Id);
                        continue;
                    }
                    catch (OperationCanceledException) { }
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
                    killed.Add(process.Id);
                }
                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or TimeoutException)
                {
                    failed.Add(process.Id);
                }
            }
        }
        return new { ok = failed.Count == 0, graceful, stopped, killed, failed };
    }
}
