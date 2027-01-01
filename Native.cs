using System.Runtime.InteropServices;
using System.Text;

namespace PCTempBar;

[StructLayout(LayoutKind.Sequential)]
struct Rect
{
    public int Left, Top, Right, Bottom;
    public readonly int W => Right - Left;
    public readonly int H => Bottom - Top;
}

static class Native
{
    public const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    public const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindowW(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowExW(nint parent, nint after, string cls, string? title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint h, StringBuilder s, int max);
    [DllImport("user32.dll")] public static extern int GetWindowLongW(nint h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLongW(nint h, int i, int v);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int cy, uint flags);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    public static Rect Bounds(nint h) => GetWindowRect(h, out var r) ? r : default;

    public static void Move(nint h, int x, int y) => SetWindowPos(h, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    /// Fuera de Alt+Tab y sin robar el foco: un clic en el widget no debe minimizar el juego.
    public static void MakePassive(nint h) =>
        SetWindowLongW(h, GWL_EXSTYLE, GetWindowLongW(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

    /// Borde derecho disponible y rectángulo de la barra, o null si la tira debe esconderse.
    public static (Rect Bar, int Right)? StripSpot(nint bar)
    {
        if (bar == 0 || !IsWindowVisible(bar)) return null;
        var br = Bounds(bar);
        var tray = FindWindowExW(bar, 0, "TrayNotifyWnd", null);
        // shortcut: solo barra horizontal, agregar la vertical si se usa Windows 10 con la barra al costado
        if (tray == 0 || br.H > br.W) return null;
        var right = Bounds(tray).Left;
        if (right <= br.Left) return null;

        var mon = System.Windows.Forms.Screen.FromHandle(bar).Bounds;
        if (br.Top < mon.Top - 2 || br.Bottom > mon.Bottom + 2) return null; // ocultación automática
        if (Fullscreen(mon)) return null;

        var quota = FindWindowW("AIQuotaBarStrip", null);
        if (quota != 0 && IsWindowVisible(quota) && Bounds(quota) is var q && q.Left > br.Left && q.Left < right) right = q.Left;
        return (br, right);
    }

    static bool Fullscreen(System.Drawing.Rectangle mon)
    {
        if (SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4) return true; // D3D exclusivo o presentación
        var fg = GetForegroundWindow();
        if (fg == 0) return false;
        var cls = new StringBuilder(64);
        GetClassNameW(fg, cls, 64);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        var r = Bounds(fg);
        return r.Left <= mon.Left && r.Top <= mon.Top && r.Right >= mon.Right && r.Bottom >= mon.Bottom;
    }
}
