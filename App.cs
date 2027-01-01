using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using MessageBox = System.Windows.Forms.MessageBox;

namespace PCTempBar;

static class App
{
    static readonly Settings Cfg = Settings.Load();
    static readonly CancellationTokenSource Stop = new();
    static System.Windows.Application _app = null!;
    static FloatWindow? _float;
    static StripWindow? _strip;
    static SettingsWindow? _settings;
    static Snapshot? _last;
    static NotifyIcon? _icon;

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--selftest"]) return SelfTest();
        if (args is ["--dump", var path]) return Dump(path);
        // Sin administrador funciona todo menos la temperatura de la CPU.
        if (!Environment.IsPrivilegedProcess && !args.Contains("--no-admin") && Elevate()) return 0;

        Mutex mutex;
        try
        {
            mutex = new Mutex(true, "PCTempBar", out var first);
            if (!first && !mutex.WaitOne(5000)) return 0; // espera por si la otra se está reiniciando como administrador
        }
        catch (AbandonedMutexException e) { mutex = e.Mutex ?? new Mutex(); } // la otra ya cerró: ahora es nuestro
        catch (UnauthorizedAccessException) { return 0; } // ya corre como administrador
        using var _ = mutex;

        _app = new() { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        using var icon = new NotifyIcon { Icon = MakeIcon(), Text = "PC Temp Bar", Visible = true };
        icon.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) ShowMenu(); };
        _icon = icon;
        icon.BalloonTipClicked += (_, _) => OpenSettings(SettingsWindow.UpdatesPage);
        Updates.Changed += OnUpdates;
        SystemEvents.DisplaySettingsChanged += (_, _) => _app.Dispatcher.BeginInvoke(() => _float?.Place());

        var poll = new Thread(Poll) { IsBackground = true };
        poll.Start();
        var follow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        follow.Tick += (_, _) => FollowStrip();
        follow.Start();
        // Poco después de partir, para no competir con el inicio de Windows, y luego una vez al día.
        var updates = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        updates.Tick += async (_, _) =>
        {
            updates.Interval = TimeSpan.FromDays(1);
            if (Cfg.AutoCheck) await Updates.Check();
        };
        updates.Start();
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
            _float.Render(_last);
            if (isNew) { _float.Show(); _float.Place(); } // antes de Show, WPF pisa la posición
        }
        else { _float?.Close(); _float = null; }
        _strip?.Render(_last, Cfg, TaskbarDark());
        _settings?.Render(_last);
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
            _strip.Render(_last, Cfg, TaskbarDark());
        }
        _strip.Follow();
    }

    public static bool TaskbarDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is not 1;

    public static void ShowMenu()
    {
        // Ventana invisible bajo el cursor: le da al menú la escala de ese monitor.
        var host = new Window
        {
            Width = 1, Height = 1, WindowStyle = WindowStyle.None, AllowsTransparency = true, Opacity = 0,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
        };
        host.Show();
        var handle = new WindowInteropHelper(host).Handle;
        Native.Move(handle, Cursor.Position.X, Cursor.Position.Y);
        Native.SetForegroundWindow(handle); // sin esto el menú no se cierra al hacer clic afuera
        var menu = BuildMenu();
        menu.PlacementTarget = host;
        menu.Closed += (_, _) => host.Close();
        menu.IsOpen = true;
    }

    /// De WPF y no de Windows Forms: ese corta los checks al pasar entre monitores con distinta escala.
    static ContextMenu BuildMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        menu.Resources.MergedDictionaries.Add(new()
            { Source = new($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{(TaskbarDark() ? "Dark" : "Light")}.xaml") });

        static MenuItem Item(string text, bool? on, Action act) // null: no es una opción marcable
        {
            var item = new MenuItem { Header = text.Replace("_", "__"), IsCheckable = on != null, IsChecked = on == true }; // un solo _ subraya la letra siguiente
            item.Click += (_, _) => act();
            return item;
        }
        static void Change(Action<Look> change) { var l = Cfg.Copy(); change(l); Apply(l); }

        if (Updates.Available is { } update)
            menu.Items.Add(Item($"Actualizar a la versión {update.Version}…", null, () => OpenSettings(SettingsWindow.UpdatesPage)));
        menu.Items.Add(Item("Configuración…", null, () => OpenSettings()));
        var profiles = new MenuItem { Header = new TextBlock { Text = "Perfiles", Margin = new(26, 0, 0, 0) } }; // el tema no le deja lugar al check
        AutomationProperties.SetName(profiles, "Perfiles");
        foreach (var p in Cfg.Profiles.Prepend(new(Settings.DefaultName, new())))
            profiles.Items.Add(Item(p.Name, p.Look.Same(Cfg), () => Apply(p.Look)));
        menu.Items.Add(profiles);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Widget flotante", Cfg.Float, () => Change(l => l.Float = !l.Float)));
        menu.Items.Add(Item("Mostrar en la barra de tareas", Cfg.Strip, () => Change(l => l.Strip = !l.Strip)));
        menu.Items.Add(Item("Bloquear posición del widget", Cfg.Locked, () => SetLocked(!Cfg.Locked)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Salir", null, () => _app.Shutdown()));
        return menu;
    }

    public static void Apply(Look look)
    {
        Cfg.Set(look);
        Cfg.Save();
        Refresh();
        _float?.Place();
        _settings?.Reload();
    }

    static void SetLocked(bool on)
    {
        Cfg.Locked = on;
        Cfg.Save();
        _settings?.ShowPage();
    }

    static void OnUpdates()
    {
        _settings?.UpdatesChanged();
        if (Updates.Busy || Updates.Available is not { } r || Cfg.NotifiedVersion == r.Version.ToString()) return;
        Cfg.NotifiedVersion = r.Version.ToString(); // un solo aviso por versión
        Cfg.Save();
        if (_settings == null) _icon?.ShowBalloonTip(10000, "PC Temp Bar", $"Hay una versión nueva: {r.Version}. Haz clic para verla.", ToolTipIcon.Info);
    }

    static void OpenSettings(int? page = null)
    {
        if (_last == null) return; // aún no hay primera lectura
        if (_settings == null)
        {
            _settings = new SettingsWindow(Cfg, _last);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        if (_settings.WindowState == System.Windows.WindowState.Minimized) _settings.WindowState = System.Windows.WindowState.Normal;
        if (page is int p) _settings.GoTo(p);
        _settings.Activate();
    }

    public static void RestartElevated() { if (Elevate()) _app.Shutdown(); }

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
            Metrics.Toggle(["cpu"], "cpu") is ["cpu"] && Metrics.Toggle(["ram"], "cpu") is ["cpu", "ram"],
            // Archivo de la 1.0: conserva lo elegido y completa lo nuevo.
            Settings.Parse("""{"Strip":false,"Scale":0.85,"Show":["ram"],"X":5}""") is { Strip: false, Scale: 0.85, Show: ["ram"], X: 5, Profiles: [], VerticalGap: (4, 2, 4) },
            Settings.Parse("""{"StripGap":{"Values":-99,"Items":999},"HorizontalGap":{"Values":-5,"Items":-99},"VerticalGap":null,"Profiles":[null,{"Name":"a","Look":{"Show":null}},{"Name":"b"}]}""")
                is { StripGap: (Look.MinValues, Look.MaxGap, Look.MinValues), HorizontalGap: (-5, Look.MinItems, -5), VerticalGap: (4, 2, 4), Profiles: [{ Name: "a", Look.Show.Count: 3 }] },
            ProfilesKeepPositionAndLimit(),
            UpdatesNeedInstallerAndHash(),
        ];
        return Array.IndexOf(checks, false) + 1;
    }

    static bool UpdatesNeedInstallerAndHash()
    {
        static Release? Parse(string tag, string name, string url, string digest) => Updates.Parse(
            $$"""{"tag_name":"{{tag}}","assets":[{"name":"otro.zip"},{"name":"{{name}}","browser_download_url":"{{url}}","digest":{{digest}}}]}""");
        const string exe = "PCTempBar-Setup.exe", url = "https://github.com/AmIEviil/pc-temp-bar/releases/download/v9.10.0/" + exe, hash = "\"sha256:ab\"";
        return Parse("v9.10.0", exe, url, hash) is { Sha256: "ab" } r && r.Version > new Version(9, 9, 0)
            && Parse("9.10", exe, url, hash)?.Version == new Version(9, 10, 0)
            && Parse("v9.10.0", exe, url, "null") == null // sin SHA-256 no se instala
            && Parse("v9.10.0", exe, "https://example.com/" + exe, hash) == null
            && Parse("v9.10.0", "x.exe", url, hash) == null && Parse("beta", exe, url, hash) == null;
    }

    static bool ProfilesKeepPositionAndLimit()
    {
        var s = new Settings { X = 7, Scale = 2, Profiles = [new("a", new()), new("b", new())] };
        var saved = s.Copy();
        s.Set(new Look());
        saved.Show.Add("ssd"); // una copia no comparte datos con el original
        return s is { X: 7, Scale: 1, Profiles.Count: 2 } && s.Same(new Look()) && !s.Same(saved) && s.Show.Count == 3
            && s.CanAdd("c") && !s.CanAdd(" A ") && !s.CanAdd("") && !s.CanAdd(Settings.DefaultName)
            && !new Settings { Profiles = [new("a", new()), new("b", new()), new("c", new())] }.CanAdd("d");
    }
}
