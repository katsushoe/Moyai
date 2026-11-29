using System.Runtime.InteropServices;

namespace Moyai.Tray;

/// <summary>
/// Windows Restart Managerへトレイの再起動引数を登録します。
/// インストーラーが更新のためにトレイを閉じた後、Windows Installerが同じ状態でトレイを再起動します。
/// </summary>
internal sealed class TrayRestart
{
    // RESTART_NO_CRASH | RESTART_NO_HANG | RESTART_NO_REBOOT: 更新（Restart Manager）による終了時だけ再起動します。
    internal const int UpdateOnlyFlags = 0x1 | 0x2 | 0x8;

    private readonly Func<string, int, int> _register;
    private string? _registered;

    internal TrayRestart(Func<string, int, int>? register = null) => _register = register ?? RegisterApplicationRestart;

    internal string? Registered => _registered;

    /// <summary>ホストが稼働中ならホストも起動する引数、それ以外はトレイだけを起動する引数を返します。</summary>
    internal static string ArgumentsFor(ServerState? state) =>
        state == ServerState.Running ? "--skip-update --autostart" : "--skip-update";

    /// <summary>確定したホスト状態だけを登録へ反映します。状態不明・エラー時は直前の登録を維持します。</summary>
    internal void Update(ServerState? state)
    {
        if (state is not (ServerState.Running or ServerState.Stopped) && _registered is not null) return;
        string arguments = ArgumentsFor(state);
        if (arguments == _registered) return;
        // 登録に失敗しても更新時の自動再起動が行われないだけで、トレイの動作は継続します。
        if (_register(arguments, UpdateOnlyFlags) == 0) _registered = arguments;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterApplicationRestart(string pwzCommandline, int dwFlags);
}
