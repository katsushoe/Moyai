using Microsoft.Win32;

namespace Moyai.Tray;

/// <summary>Moyaiのアプリアイコンとタスクトレイアイコンを埋め込みリソースから読み込みます。</summary>
internal static class TrayIcons
{
    internal const string ApplicationResource = "Moyai.Tray.Assets.moyai.ico";
    internal const string LightTaskbarResource = "Moyai.Tray.Assets.moyai_tray.ico";
    internal const string DarkTaskbarResource = "Moyai.Tray.Assets.moyai_tray_white.ico";

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string SystemUsesLightTheme = "SystemUsesLightTheme";

    /// <summary>ウィンドウのタイトルバー等に使うアプリアイコンを返します。</summary>
    internal static Icon LoadApplication() => Load(ApplicationResource, SystemInformation.IconSize);

    /// <summary>フォームへアプリアイコンを設定し、フォームの破棄時にアイコンも破棄します。</summary>
    internal static void ApplyApplicationIcon(Form form)
    {
        Icon icon = LoadApplication();
        form.Icon = icon;
        form.Disposed += (_, _) => icon.Dispose();
    }

    /// <summary>タスクバーの配色に合う通知領域アイコンを返します。</summary>
    internal static Icon LoadTray(bool lightTaskbar) =>
        Load(TrayResourceFor(lightTaskbar), SystemInformation.SmallIconSize);

    /// <summary>
    /// タスクバーの配色に合う通知領域アイコンの右下に、MCPサーバー状態のランプ（丸印）を重ねたアイコンを返します。
    /// <paramref name="lamp"/> が null の場合はランプを付けません。
    /// </summary>
    internal static Icon LoadTray(bool lightTaskbar, Color? lamp)
    {
        if (lamp is null) return LoadTray(lightTaskbar);
        Size size = SystemInformation.SmallIconSize;
        using Icon baseIcon = LoadTray(lightTaskbar);
        using Bitmap bitmap = DrawWithLamp(baseIcon, size, lamp.Value);
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using Icon temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    /// <summary>アイコンを描き、右下に白い縁取り付きのランプを重ねた画像を返します。</summary>
    internal static Bitmap DrawWithLamp(Icon baseIcon, Size size, Color lamp)
    {
        var bitmap = new Bitmap(size.Width, size.Height);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.DrawIcon(baseIcon, new Rectangle(Point.Empty, size));
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float diameter = Math.Max(7f, size.Width * 0.5f);
        var area = new RectangleF(size.Width - diameter, size.Height - diameter, diameter, diameter);
        using (var ring = new SolidBrush(Color.White)) graphics.FillEllipse(ring, area);
        float inset = Math.Max(1f, diameter / 7f);
        area.Inflate(-inset, -inset);
        using (var fill = new SolidBrush(lamp)) graphics.FillEllipse(fill, area);
        return bitmap;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>ライトのタスクバーには黒線、ダークのタスクバーには白線のアイコンを選びます。</summary>
    internal static string TrayResourceFor(bool lightTaskbar) =>
        lightTaskbar ? LightTaskbarResource : DarkTaskbarResource;

    /// <summary>現在のユーザーのタスクバーがライト配色かを返します。</summary>
    internal static bool IsLightTaskbar()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return IsLightTaskbar(key?.GetValue(SystemUsesLightTheme));
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// SystemUsesLightTheme の値を解釈します。値が無い、または DWORD 以外の場合は
    /// Windows の既定であるダーク配色のタスクバーとして扱います。
    /// </summary>
    internal static bool IsLightTaskbar(object? systemUsesLightTheme) => systemUsesLightTheme is int value && value != 0;

    private static Icon Load(string resourceName, Size size)
    {
        using Stream stream = typeof(TrayIcons).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The embedded icon resource is missing: " + resourceName);
        return new Icon(stream, size);
    }
}
