using System.Runtime.InteropServices;

namespace Moyai.Configuration;

// taskschd.h の定義です。COMの呼び出し先は宣言順で決まるため、使わないメソッドも SkipN として並べ、順序を変えないでください。
// dynamic による呼び出しは型情報をスレッド間で共有し、別スレッドの解放と競合して失敗するため使いません。

[ComImport, Guid("2faba4c7-4da9-4013-9697-20cc3fd40f85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface ITaskService
{
    ITaskFolder GetFolder([MarshalAs(UnmanagedType.BStr)] string path);
    void Skip1();
    void Skip2();
    void Connect([MarshalAs(UnmanagedType.Struct)] object? serverName, [MarshalAs(UnmanagedType.Struct)] object? user,
        [MarshalAs(UnmanagedType.Struct)] object? domain, [MarshalAs(UnmanagedType.Struct)] object? password);
}

[ComImport, Guid("8cfac062-a080-4c15-9a88-aa7c2af80dfc"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface ITaskFolder
{
    void Skip1();
    void Skip2();
    void Skip3();
    void Skip4();
    void Skip5();
    void Skip6();
    IRegisteredTask GetTask([MarshalAs(UnmanagedType.BStr)] string path);
    void Skip7();
    void DeleteTask([MarshalAs(UnmanagedType.BStr)] string name, int flags);
    IRegisteredTask RegisterTask([MarshalAs(UnmanagedType.BStr)] string path, [MarshalAs(UnmanagedType.BStr)] string xml, int flags,
        [MarshalAs(UnmanagedType.Struct)] object? userId, [MarshalAs(UnmanagedType.Struct)] object? password, int logonType,
        [MarshalAs(UnmanagedType.Struct)] object? sddl);
}

[ComImport, Guid("9c86f320-dee3-4dd1-b972-a303f26b061e"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IRegisteredTask
{
    void Skip1();
    void Skip2();
    void Skip3();
    void Skip4();
    void Skip5();
    void Skip6();
    void Skip7();
    void Skip8();
    void Skip9();
    void Skip10();
    void Skip11();
    void Skip12();
    void Skip13();
    [return: MarshalAs(UnmanagedType.BStr)]
    string GetXml();
}
