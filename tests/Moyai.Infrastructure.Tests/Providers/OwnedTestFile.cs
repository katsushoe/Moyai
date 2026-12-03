using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Moyai.Infrastructure.Tests.Providers;

/// <summary>
/// 探索ファイルを、Provider ホストと同じく現在のユーザーを所有者として作成します。
/// 管理者権限で動く環境（GitHub Actions の Windows ランナー等）では、新しいファイルの所有者が
/// Administrators グループになり、所有者検査が意図せず失敗するため、所有者を明示します。
/// </summary>
internal static class OwnedTestFile
{
    [SupportedOSPlatform("windows")]
    internal static void WriteAllText(string path, string contents)
    {
        File.WriteAllText(path, contents);
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var file = new FileInfo(path);
        FileSecurity security = file.GetAccessControl();
        security.SetOwner(identity.User!);
        file.SetAccessControl(security);
    }
}
