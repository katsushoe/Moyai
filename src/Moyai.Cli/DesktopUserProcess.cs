using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Moyai.Cli;

/// <summary>
/// 管理者権限のプロセスから、デスクトップ（エクスプローラー）と同じ通常権限でプログラムを起動します。
/// 管理者権限で起動されたインストーラーがトレイを再起動すると、トレイとホストまで管理者権限になり、
/// 通常権限のCLIやトレイからホストを操作できなくなるため、この経路で権限を外します。
/// </summary>
internal static class DesktopUserProcess
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenDuplicate = 0x0002;
    private const uint TokenAccessForPrimary = 0x0001 | 0x0002 | 0x0008 | 0x0080 | 0x0100; // assign primary, duplicate, query, adjust default, adjust session id
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;

    /// <summary>現在のプロセスが管理者権限（UACで昇格済み）で動いているかを返します。</summary>
    public static bool IsElevated()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>実行ファイルと引数から、CreateProcessに渡すコマンドラインを組み立てます。</summary>
    public static string BuildCommandLine(string executable, IEnumerable<string> arguments)
    {
        var builder = new StringBuilder().Append('"').Append(executable).Append('"');
        foreach (string argument in arguments)
        {
            if (argument.Length == 0 || argument.Any(character => char.IsWhiteSpace(character) || character == '"'))
                throw new ArgumentException("Arguments must be non-empty and contain no spaces or quotes.", nameof(arguments));
            builder.Append(' ').Append(argument);
        }
        return builder.ToString();
    }

    /// <summary>デスクトップのシェルと同じ利用者・権限でプログラムを起動し、プロセスIDを返します。シェルがない場合は起動しません。</summary>
    public static int Start(string executable, IReadOnlyList<string> arguments, string workingDirectory)
    {
        IntPtr shellWindow = GetShellWindow();
        if (shellWindow == IntPtr.Zero) throw new InvalidOperationException("No desktop shell is running, so the tray cannot be started without elevation.");
        _ = GetWindowThreadProcessId(shellWindow, out uint shellProcessId);
        if (shellProcessId == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        IntPtr shellProcess = IntPtr.Zero, shellToken = IntPtr.Zero, primaryToken = IntPtr.Zero;
        try
        {
            shellProcess = OpenProcess(ProcessQueryLimitedInformation, false, shellProcessId);
            if (shellProcess == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!OpenProcessToken(shellProcess, TokenDuplicate, out shellToken)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!DuplicateTokenEx(shellToken, TokenAccessForPrimary, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primaryToken))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var startup = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
            char[] commandLine = (BuildCommandLine(executable, arguments) + "\0").ToCharArray();
            if (!CreateProcessWithTokenW(primaryToken, 0, executable, commandLine, 0, IntPtr.Zero, workingDirectory, ref startup, out ProcessInformation process))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(process.hThread);
            CloseHandle(process.hProcess);
            return (int)process.dwProcessId;
        }
        finally
        {
            if (primaryToken != IntPtr.Zero) CloseHandle(primaryToken);
            if (shellToken != IntPtr.Zero) CloseHandle(shellToken);
            if (shellProcess != IntPtr.Zero) CloseHandle(shellProcess);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess, hThread;
        public uint dwProcessId, dwThreadId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint desiredAccess, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(IntPtr existingToken, uint desiredAccess, IntPtr tokenAttributes, int impersonationLevel, int tokenType, out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string applicationName, [In, Out] char[] commandLine,
        uint creationFlags, IntPtr environment, string currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
