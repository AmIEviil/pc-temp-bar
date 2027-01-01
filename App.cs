using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PCTempBar;

static class App
{
    static readonly Settings Cfg = Settings.Load();
    static readonly CancellationTokenSource Stop = new();
    static readonly ContextMenuStrip Menu = new();
    static System.Windows.Application _app = null!;
    static FloatWindow? _float;
    static StripWindow? _strip;
    static Snapshot? _last;

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--selftest"]) return SelfTest();
        if (args is ["--dump", var path]) return Dump(path);
        // Sin administrador funciona todo menos la temperatura de la CPU.
        if (!Environment.IsPrivilegedProcess && !args.Contains("--no-admin") && Elevate()) return 0;

        Mutex mutex;
        try { mutex = new Mutex(true, "PCTempBar", out var first); if (!first) return 0; }
        catch (UnauthorizedAccessException) { return 0; } // ya corre como administrador
        using var _ = mutex;

        _app = new() { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        using var icon = new NotifyIcon { Icon = MakeIcon(), Text = "PC Temp Bar", ContextMenuStrip = Menu, Visible = true };
        Menu.Opening += (_, e) => { BuildMenu(); e.Cancel = false; };
        SystemEvents.DisplaySettingsChanged += (_, _) => _app.Dispatcher.BeginInvoke(() => _float?.Place());

        var poll = new Thread(Poll) { IsBackground = true };
        poll.Start();
        var follow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        follow.Tick += (_, _) => FollowStrip();
        follow.Start();
        _app.Run();

        Stop.Cancel();
        poll.Join(3000); // deja cerrar el driver
        return 0;
    }

    static bool Elevate()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (Win32Exception) { return false; } // dijo que no en el aviso de Windows
    }

    static void Poll()
    {
        try
        {
            using var sensors = new Sensors();
            do
            {
                Snapshot? s = null;
                try { s = sensors.Read(); }
                catch (Exception e) { Trace.WriteLine(e); } // un sensor falló: se reintenta en la próxima vuelta
                if (s != null) _app.Dispatcher.BeginInvoke(() => { _last = s; Refresh(); });
            } while (!Stop.Token.WaitHandle.WaitOne(1000));
        }
        catch (Exception e)
        {
            MessageBox.Show("No se pudieron abrir los sensores:\n" + e.Message, "PC Temp Bar", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _app.Dispatcher.BeginInvoke(_app.Shutdown);
        }
    }

    static void Refresh()
    {
        if (_last == null) return;
        if (Cfg.Float)
        {
            var isNew = _float == null;
            _float ??= new FloatWindow(Cfg);
            _float.Apply();
            _float.Render(_last, Cfg, Cfg.Vertical, dark: true);
            if (isNew) { _float.Show(); _float.Place(); } // antes de Show, WPF pisa la posición
        }
        else { _float?.Close(); _float = null; }
        _strip?.Render(_last, Cfg, vertical: false, TaskbarDark());
    }

    static void FollowStrip()
    {
        var bar = Native.FindWindowW("Shell_TrayWnd", null);
        // Si Explorer se reinicia, la barra nueva necesita una tira nueva.
        if (_strip != null && (!Cfg.Strip || _strip.Bar != bar)) { _strip.Close(); _strip = null; }
        if (!Cfg.Strip || bar == 0 || _last == null) return;
        if (_strip == null)
        {
            _strip = new StripWindow(bar);
            _strip.Render(_last, Cfg, vertical: false, TaskbarDark());
        }
        _strip.Follow();
    }

    static bool TaskbarDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is not 1;

    public static void ShowMenu()
    {
        Native.SetForegroundWindow(Menu.Handle); // sin esto el menú no se cierra al hacer clic afuera
        Menu.Show(Cursor.Position);
    }

    static void BuildMenu()
    {
        Menu.Items.Clear();
        ToolStripMenuItem Item(string text, bool on, Action act) =>
            new(text, null, (_, _) => { act(); Cfg.Save(); Refresh(); _float?.Place(); }) { Checked = on };

        Menu.Items.Add(Item("Widget flotante", Cfg.Float, () => Cfg.Float = !Cfg.Float));
        Menu.Items.Add(Item("Mostrar en la barra de tareas", Cfg.Strip, () => Cfg.Strip = !Cfg.Strip));
        Menu.Items.Add(new ToolStripSeparator());
        Menu.Items.Add(Item("Vertical", Cfg.Vertical, () => Cfg.Vertical = true));
        Menu.Items.Add(Item("Horizontal", !Cfg.Vertical, () => Cfg.Vertical = false));
        Menu.Items.Add(Item("Siempre encima", Cfg.Topmost, () => Cfg.Topmost = !Cfg.Topmost));
        var size = new ToolStripMenuItem("Tamaño");
        foreach (var (name, v) in new[] { ("Chico", 0.85), ("Normal", 1.0), ("Grande", 1.35), ("Muy grande", 1.8) })
            size.DropDownItems.Add(Item(name, Cfg.Scale == v, () => Cfg.Scale = v));
        Menu.Items.Add(size);
        var show = new ToolStripMenuItem("Datos visibles");
        foreach (var (id, name) in Metrics.All)
            show.DropDownItems.Add(Item(name, Cfg.Show.Contains(id), () => Cfg.Show = Toggle(Cfg.Show, id)));
        Menu.Items.Add(show);
        Menu.Items.Add(new ToolStripSeparator());
        Menu.Items.Add("Salir", null, (_, _) => _app.Shutdown());
    }

    /// Mantiene el orden fijo y siempre deja al menos un dato.
    static List<string> Toggle(List<string> show, string id)
    {
        var next = Metrics.All.Select(m => m.Id).Where(m => show.Contains(m) != (m == id)).ToList();
        return next.Count > 0 ? next : show;
    }

    static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillRectangle(Brushes.White, 12, 2, 8, 20);
            g.FillEllipse(Brushes.White, 8, 16, 16, 15);
            g.FillRectangle(Brushes.OrangeRed, 14, 9, 4, 13);
            g.FillEllipse(Brushes.OrangeRed, 11, 19, 10, 9);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    static int Dump(string path)
    {
        using var sensors = new Sensors();
        sensors.Read();
        Thread.Sleep(1000);
        var s = sensors.Read();
        File.WriteAllText(path, Metrics.Details(s) + "\n\n" + sensors.Dump());
        return 0;
    }

    /// PCTempBar.exe --selftest: código de salida 0 si todo está bien; si no, el número del caso que falló.
    static int SelfTest()
    {
        var main = new Rectangle(0, 0, 2560, 1400);
        var side = new Rectangle(2560, 0, 2560, 1440);
        List<Rectangle> both = [main, side];
        bool[] checks =
        [
            Sensors.ValidTemp(0) == null && Sensors.ValidTemp(null) == null && Sensors.ValidTemp(255) == null && Sensors.ValidTemp(52) == 52,
            Metrics.LevelOf(null, 80, 92) == Level.None && Metrics.LevelOf(80, 80, 92) == Level.Warn && Metrics.LevelOf(92, 80, 92) == Level.Bad,
            FloatWindow.Position(3000, 100, 120, 80, both, main) == (3000, 100),
            FloatWindow.Position(5050, 100, 120, 80, both, main) == (5000, 100), // no se sale del borde
            FloatWindow.Position(3000, 100, 120, 80, [main], main) == (2416, 1296), // monitor desconectado
            Toggle(["cpu"], "cpu") is ["cpu"] && Toggle(["ram"], "cpu") is ["cpu", "ram"],
        ];
        return Array.IndexOf(checks, false) + 1;
    }
}
