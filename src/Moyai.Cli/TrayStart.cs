using System.Diagnostics;

namespace Moyai.Cli;

/// <summary>
/// MSIの更新後に、更新前に動いていたトレイをログオン中ユーザーの権限で起動し直します。
/// Windows Restart Managerは管理者権限のインストーラーからユーザーのアプリを再起動できないため、MSIの補助プログラムが起動します。
/// </summary>
public static class TrayStart
{
    public const string TrayFileName = "Moyai.Tray.exe";

    /// <summary>トレイへ渡す引数を返します。更新直後の自動更新確認は行わず、ホストが動いていた場合だけホストも起動します。</summary>
    public static IReadOnlyList<string> ArgumentsFor(bool startHost) =>
        startHost ? ["--skip-update", "--autostart"] : ["--skip-update"];

    /// <summary>起動対象が製品のトレイ実行ファイルの絶対パスであることを確認します。</summary>
    public static string ValidateTrayPath(string? trayPath)
    {
        if (string.IsNullOrWhiteSpace(trayPath)) throw new ArgumentException("--tray-path requires a path.");
        if (!Path.IsPathFullyQualified(trayPath)) throw new ArgumentException("--tray-path must be an absolute path.");
        string fullPath = Path.GetFullPath(trayPath);
        if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(fullPath), TrayFileName))
            throw new ArgumentException("--tray-path must name " + TrayFileName + ".");
        if (!File.Exists(fullPath)) throw new FileNotFoundException("The tray executable does not exist.", fullPath);
        return fullPath;
    }

    public static bool ParseStartHost(string? value) => value switch
    {
        "true" => true,
        "false" => false,
        _ => throw new ArgumentException("--start-host must be true or false."),
    };

    /// <summary>
    /// トレイを待たずに起動します。トレイの多重起動はトレイ側の単一インスタンス制御が防ぎます。
    /// 管理者権限で動いている場合（管理者権限で起動されたインストーラーから呼ばれた場合など）は、
    /// トレイとホストが管理者権限にならないよう、デスクトップと同じ通常権限で起動します。
    /// </summary>
    public static int Start(string trayPath, bool startHost, Func<ProcessStartInfo, Process?>? start = null,
        Func<bool>? isElevated = null, Func<string, IReadOnlyList<string>, string, int>? startAsDesktopUser = null)
    {
        string workingDirectory = Path.GetDirectoryName(trayPath)!;
        if ((isElevated ?? DesktopUserProcess.IsElevated)())
            return (startAsDesktopUser ?? DesktopUserProcess.Start)(trayPath, ArgumentsFor(startHost), workingDirectory);
        var info = new ProcessStartInfo(trayPath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(trayPath)!,
        };
        foreach (string argument in ArgumentsFor(startHost)) info.ArgumentList.Add(argument);
        using Process process = (start ?? Process.Start)(info) ?? throw new InvalidOperationException("Could not start the tray.");
        return process.Id;
    }
}
