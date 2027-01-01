using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LibreHardwareMonitor.PawnIo;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using ListBox = System.Windows.Controls.ListBox;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;

namespace PCTempBar;

/// Los cambios van a un borrador que se ve en la vista previa; el widget cambia recién con Aplicar.
class SettingsWindow : Window
{
    public const int UpdatesPage = 4;

    readonly Settings _cfg;
    Look _draft;
    Snapshot _last;
    readonly ListBox _nav = new() { Width = 170, Margin = new(0, 0, 16, 0), BorderThickness = new(0) };
    readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly Border _float = new(), _strip = new();
    readonly UniformGrid _preview = new() { Height = 150, Margin = new(0, 0, 0, 12) };
    readonly Button _apply = new() { Content = "Aplicar", MinWidth = 96, IsDefault = true };

    public SettingsWindow(Settings cfg, Snapshot last)
    {
        (_cfg, _draft, _last) = (cfg, cfg.Copy(), last);
        ThemeMode = ThemeMode.System;
        Title = "Configuración de PC Temp Bar";
        (Width, Height, MinWidth, MinHeight) = (780, 680, 640, 480);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        foreach (var name in new[] { "Apariencia", "Datos visibles", "Perfiles", "Permisos", "Actualizaciones" }) _nav.Items.Add(name);
        _nav.SelectionChanged += (_, _) => ShowPage();

        var close = new Button { Content = "Cerrar", MinWidth = 96, IsCancel = true, Margin = new(8, 0, 0, 0) };
        close.Click += (_, _) => Close(); // IsCancel solo cierra por sí mismo las ventanas modales
        _apply.Click += (_, _) => App.Apply(_draft);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
        footer.Children.Add(_apply);
        footer.Children.Add(close);

        var right = new DockPanel();
        var preview = Preview();
        DockPanel.SetDock(preview, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        right.Children.Add(preview);
        right.Children.Add(footer);
        right.Children.Add(_page);

        var root = new DockPanel { Margin = new(16) };
        DockPanel.SetDock(_nav, Dock.Left);
        root.Children.Add(_nav);
        root.Children.Add(right);
        Content = root;
        _nav.SelectedIndex = 0;
    }

    /// La configuración cambió, desde aquí o desde el menú: el borrador parte de nuevo.
    public void Reload()
    {
        _draft = _cfg.Copy();
        ShowPage();
    }

    public void Render(Snapshot s)
    {
        _last = s;
        _float.Child = FloatWindow.Frame(Cells.Build(s, _draft.Show, _draft.Vertical, _draft.FloatGap, dark: true), _draft.Scale);
        // Lo horizontal necesita todo el ancho para no verse achicado.
        (_preview.Columns, _preview.Rows) = _draft.Vertical ? (2, 1) : (1, 2);
        var dark = App.TaskbarDark();
        _strip.Background = new SolidColorBrush(dark ? Color.FromRgb(0x1C, 0x1C, 0x1C) : Color.FromRgb(0xEE, 0xEE, 0xEE));
        _strip.Child = Cells.Build(s, _draft.Show, vertical: false, _draft.StripGap, dark);
        _float.Opacity = _draft.Float ? 1 : 0.35;
        _strip.Opacity = _draft.Strip ? 1 : 0.35;
        _apply.IsEnabled = !_draft.Same(_cfg);
    }

    void Changed() => Render(_last);

    public void GoTo(int page) => _nav.SelectedIndex = page;

    public void UpdatesChanged() { if (_nav.SelectedIndex == UpdatesPage) ShowPage(); }

    public void ShowPage()
    {
        _page.Content = _nav.SelectedIndex switch { 0 => LookPage(), 1 => DataPage(), 2 => ProfilesPage(), 3 => PermissionsPage(), _ => UpdatesView() };
        _page.ScrollToTop();
        Changed();
    }

    UIElement Preview()
    {
        _strip.Padding = new(0, 12, 0, 12);
        _strip.CornerRadius = new(4);
        UIElement Box(string title, UIElement child)
        {
            var p = new DockPanel { Margin = new(0, 0, 12, 0) };
            var t = new TextBlock { Text = title, Margin = new(0, 0, 0, 6), Opacity = 0.7 };
            DockPanel.SetDock(t, Dock.Top);
            p.Children.Add(t);
            p.Children.Add(new Viewbox { Child = child, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            return p;
        }
        _preview.Children.Add(Box("Vista previa: widget", _float));
        _preview.Children.Add(Box("Vista previa: barra de tareas", _strip));
        return _preview;
    }

    UIElement LookPage()
    {
        var p = new StackPanel { Margin = new(0, 0, 12, 0) };
        p.Children.Add(Head("Dónde se muestra"));
        p.Children.Add(Check("Widget flotante", _draft.Float, on => _draft.Float = on));
        p.Children.Add(Check("Barra de tareas", _draft.Strip, on => _draft.Strip = on));

        p.Children.Add(Head("Widget flotante"));
        foreach (var (name, vertical) in new[] { ("Vertical", true), ("Horizontal", false) })
        {
            var r = new RadioButton { Content = name, IsChecked = _draft.Vertical == vertical };
            r.Checked += (_, _) => { _draft.Vertical = vertical; ShowPage(); };
            p.Children.Add(r);
        }
        p.Children.Add(Check("Siempre encima", _draft.Topmost, on => _draft.Topmost = on));
        // Fuera del borrador: no es parte de los perfiles.
        var locked = new CheckBox { Content = "Bloquear posición (se guarda de inmediato)", IsChecked = _cfg.Locked };
        locked.Click += (_, _) => { _cfg.Locked = locked.IsChecked == true; _cfg.Save(); };
        p.Children.Add(locked);
        p.Children.Add(Slide("Tamaño", _draft.Scale * 100, 50, 300, 5, "%", v => _draft.Scale = v / 100));

        p.Children.Add(Head(_draft.Vertical ? "Espaciado del widget vertical" : "Espaciado del widget horizontal"));
        AddGap(p, _draft.FloatGap, g => _draft.FloatGap = g);
        p.Children.Add(Head("Espaciado en la barra de tareas"));
        AddGap(p, _draft.StripGap, g => _draft.StripGap = g);
        return p;
    }

    void AddGap(StackPanel p, Gap gap, Action<Gap> set)
    {
        p.Children.Add(Slide("Nombre y valor", gap.Label ?? gap.Values, Look.MinValues, Look.MaxGap, 1, " px", v => set(gap = gap with { Label = (int)v })));
        p.Children.Add(Slide("Temperatura y uso", gap.Values, Look.MinValues, Look.MaxGap, 1, " px", v => set(gap = gap with { Values = (int)v })));
        p.Children.Add(Slide("Entre datos", gap.Items, Look.MinItems, Look.MaxGap, 1, " px", v => set(gap = gap with { Items = (int)v })));
    }

    UIElement DataPage()
    {
        var p = new StackPanel();
        p.Children.Add(Head("Qué se muestra"));
        foreach (var (id, name) in Metrics.All)
        {
            var c = Check(name, _draft.Show.Contains(id), _ => { });
            c.Click += (_, _) =>
            {
                _draft.Show = Metrics.Toggle(_draft.Show, id);
                c.IsChecked = _draft.Show.Contains(id); // el último no se puede quitar
                Changed();
            };
            p.Children.Add(c);
        }
        p.Children.Add(Note("Siempre queda al menos un dato. El detalle completo aparece al dejar el mouse encima."));
        return p;
    }

    UIElement ProfilesPage()
    {
        var p = new StackPanel { Margin = new(0, 0, 12, 0) };
        p.Children.Add(Head("Perfiles guardados"));
        p.Children.Add(Note("Cargar muestra el perfil en la vista previa. Se usa recién con Aplicar."));
        p.Children.Add(Row(Settings.DefaultName, new Look()));
        foreach (var prof in _cfg.Profiles.ToList())
            p.Children.Add(Row(prof.Name, prof.Look,
                ("Reemplazar", () =>
                {
                    if (!Ask($"¿Reemplazar «{prof.Name}» con lo que muestra la vista previa?")) return;
                    _cfg.Profiles[_cfg.Profiles.IndexOf(prof)] = prof with { Look = _draft.Copy() };
                    SaveProfiles();
                }),
                ("Borrar", () =>
                {
                    if (!Ask($"¿Borrar el perfil «{prof.Name}»?")) return;
                    _cfg.Profiles.Remove(prof);
                    SaveProfiles();
                })));

        p.Children.Add(Head("Guardar lo que muestra la vista previa"));
        if (_cfg.Profiles.Count >= Settings.MaxProfiles)
        {
            p.Children.Add(Note($"Ya tienes {Settings.MaxProfiles} perfiles. Borra o reemplaza uno."));
            return p;
        }
        var name = new TextBox { MaxLength = 30, Width = 220 };
        AutomationProperties.SetName(name, "Nombre del perfil nuevo");
        var save = Btn("Guardar perfil", () => { _cfg.Profiles.Add(new(name.Text.Trim(), _draft.Copy())); SaveProfiles(); });
        save.IsEnabled = false;
        name.TextChanged += (_, _) => save.IsEnabled = _cfg.CanAdd(name.Text);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(name);
        line.Children.Add(save);
        p.Children.Add(line);
        p.Children.Add(Note($"Escribe un nombre que no esté en uso. Máximo {Settings.MaxProfiles}, además del predeterminado."));
        return p;
    }

    UIElement Row(string name, Look look, params (string Text, Action Do)[] more)
    {
        var row = new DockPanel { Margin = new(0, 4, 0, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Btn("Cargar", () => { _draft = look.Copy(); Changed(); }));
        foreach (var (text, act) in more) buttons.Children.Add(Btn(text, act));
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(new TextBlock
        {
            Text = name + (look.Same(_cfg) ? " (en uso)" : ""),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        return row;
    }

    void SaveProfiles() { _cfg.Save(); ShowPage(); }

    bool Ask(string text) =>
        MessageBox.Show(this, text, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    UIElement PermissionsPage()
    {
        var p = new StackPanel { Margin = new(0, 0, 12, 0) };
        var admin = Environment.IsPrivilegedProcess;

        p.Children.Add(Head("Administrador"));
        p.Children.Add(Note(admin ? "Concedido. Hace falta para leer la temperatura de la CPU." : "Falta. Sin él no se puede leer la temperatura de la CPU."));
        if (!admin) p.Children.Add(Btn("Reiniciar como administrador", App.RestartElevated, left: 0));

        p.Children.Add(Head("Driver PawnIO"));
        p.Children.Add(Note(PawnIo.IsInstalled ? "Instalado. Permite leer los sensores del procesador y la placa." : "No está instalado. Sin él no hay temperatura de la CPU."));
        // Vía explorer: el navegador no debe heredar los permisos de administrador.
        if (!PawnIo.IsInstalled) p.Children.Add(Btn("Abrir pawnio.eu", () => Process.Start("explorer.exe", "https://pawnio.eu"), left: 0));

        p.Children.Add(Head("Inicio con Windows"));
        var on = Startup.Enabled();
        var start = new CheckBox { Content = "Abrir PC Temp Bar al iniciar sesión", IsChecked = on == true, IsEnabled = on != null && admin };
        start.Click += (_, _) =>
        {
            if (!Startup.Set(start.IsChecked == true))
                MessageBox.Show(this, "Windows no permitió cambiar el inicio automático.", Title, MessageBoxButton.OK, MessageBoxImage.Error);
            start.IsChecked = Startup.Enabled() == true;
        };
        p.Children.Add(start);
        p.Children.Add(Note(on == null ? "No disponible: la app no se instaló con PCTempBar-Setup.exe."
            : !admin ? "Para cambiarlo, reinicia la app como administrador." : "Este cambio se guarda de inmediato."));
        return p;
    }

    UIElement UpdatesView()
    {
        var p = new StackPanel { Margin = new(0, 0, 12, 0) };
        p.Children.Add(Head($"Versión instalada: {Updates.Current}"));
        var status = Note(Updates.Status);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        p.Children.Add(status);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 4, 0, 8), IsEnabled = !Updates.Busy };
        if (Updates.Available is { } r) buttons.Children.Add(Btn($"Actualizar a {r.Version}", () => _ = Updates.Install(), left: 0));
        buttons.Children.Add(Btn("Buscar ahora", () => _ = Updates.Check(), left: buttons.Children.Count * 8));
        p.Children.Add(buttons);
        if (Updates.Available != null) p.Children.Add(Note("Se descarga de GitHub y se verifica. La app se cierra y se vuelve a abrir sola; tu configuración se conserva."));

        var auto = new CheckBox { Content = "Buscar automáticamente una vez al día", IsChecked = _cfg.AutoCheck };
        auto.Click += (_, _) => { _cfg.AutoCheck = auto.IsChecked == true; _cfg.Save(); };
        p.Children.Add(auto);
        p.Children.Add(Note("Solo consulta a GitHub y te avisa. Nada se instala sin tu clic."));
        return p;
    }

    static TextBlock Head(string text) => new() { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new(0, 12, 0, 6) };

    static TextBlock Note(string text) => new() { Text = text, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new(0, 2, 0, 6) };

    static Button Btn(string text, Action act, double left = 8)
    {
        var b = new Button { Content = text, Margin = new(left, 0, 0, 0) };
        b.Click += (_, _) => act();
        return b;
    }

    CheckBox Check(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = on };
        c.Click += (_, _) => { set(c.IsChecked == true); Changed(); };
        return c;
    }

    UIElement Slide(string text, double value, double min, double max, double step, string unit, Action<double> set)
    {
        var row = new DockPanel { Margin = new(0, 2, 0, 2) };
        var label = new TextBlock { Text = text, Width = 140, VerticalAlignment = VerticalAlignment.Center };
        var shown = new TextBlock { Text = $"{value:0}{unit}", Width = 52, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true,
            SmallChange = step, LargeChange = step * 2, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(slider, text);
        slider.ValueChanged += (_, e) => { shown.Text = $"{e.NewValue:0}{unit}"; set(e.NewValue); Changed(); };
        DockPanel.SetDock(shown, Dock.Right);
        row.Children.Add(label);
        row.Children.Add(shown);
        row.Children.Add(slider);
        return row;
    }
}
