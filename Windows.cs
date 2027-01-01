using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;
using WinCursor = System.Windows.Forms.Cursor;
using Color = System.Windows.Media.Color;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;

namespace PCTempBar;

/// Base común: ventana transparente, sin foco, con las celdas y el detalle al pasar el mouse.
class PanelWindow : Window
{
    // Las celdas se recrean cada segundo: si recibieran el mouse, reiniciarían la espera del detalle.
    protected readonly Border Cells = new() { IsHitTestVisible = false };
    protected nint Handle;
    readonly TextBlock _details = new() { FontSize = 12 };

    protected PanelWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ToolTip = _details;
        ToolTipService.SetShowDuration(this, int.MaxValue);
        ToolTipService.SetInitialShowDelay(this, 300);
        SourceInitialized += (_, _) =>
        {
            Handle = new WindowInteropHelper(this).Handle;
            Native.MakePassive(Handle);
        };
        MouseRightButtonUp += (_, _) => App.ShowMenu();
    }

    /// WPF agranda toda ventana a los 136 píxeles mínimos de Windows, y el widget vertical mide menos.
    protected override System.Windows.Size MeasureOverride(System.Windows.Size available)
    {
        var child = (UIElement)GetVisualChild(0);
        child.Measure(available);
        return child.DesiredSize;
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size size)
    {
        ((UIElement)GetVisualChild(0)).Arrange(new(size));
        return size;
    }

    protected void Render(Snapshot s, UIElement cells)
    {
        _details.Text = Metrics.Details(s);
        Cells.Child = cells;
    }
}

/// Dibuja los datos. Lo usan el widget, la tira y la vista previa, para que siempre se vean iguales.
static class Cells
{
    public static Grid Build(Snapshot s, List<string> show, bool vertical, Gap gap, bool dark)
    {
        var grid = new Grid { Margin = vertical ? new(0, 1, 0, 1) : new(7, 0, 7, 0) };
        TextElement.SetFontFamily(grid, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        TextElement.SetFontSize(grid, 13);
        for (var i = 0; i < (vertical ? 3 : 3 * show.Count); i++) grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        for (var i = 0; i < (vertical ? show.Count : 1); i++) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var fg = Paint(dark ? 0xFFFFFF : 0x1A1A1A);
        for (var i = 0; i < show.Count; i++)
        {
            var c = Metrics.Make(show[i], s);
            var between = i == 0 ? 0 : gap.Items;
            void Put(int part, TextBlock t)
            {
                t.Margin = new(part == 0 ? vertical ? 0 : between : part == 1 || (!vertical && !c.HasTemp) ? gap.Label ?? gap.Values : gap.Values, vertical ? between : 0, 0, 0);
                Grid.SetColumn(t, vertical ? part : 3 * i + part);
                Grid.SetRow(t, vertical ? i : 0);
                grid.Children.Add(t);
            }
            Put(0, Text(c.Label, 0, Paint(dark ? 0xB0B0B0 : 0x5A5A5A), left: true));
            // Ancho fijo para dos dígitos: el widget no baila entre 1 y 99, y solo crece un poco al llegar a 100.
            if (c.HasTemp) Put(1, Text(c.Temp == null ? "--" : $"{c.Temp:0}°", 21, LevelBrush(c.TempLevel, dark, fg), bold: true));
            if (c.Value != null) Put(2, Text(c.Value, 26, LevelBrush(c.ValueLevel, dark, fg)));
        }
        return grid;
    }

    static TextBlock Text(string t, double width, Brush color, bool left = false, bool bold = false) => new()
    {
        Text = t, MinWidth = width, Foreground = color, VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = left ? TextAlignment.Left : TextAlignment.Right,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
    };

    static SolidColorBrush Paint(int rgb) => new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    // Mismos colores que la tira de ai-quota-bar.
    static Brush LevelBrush(Level l, bool dark, Brush fg) => l switch
    {
        Level.Ok => Paint(dark ? 0x6CCB5F : 0x0F7B0F),
        Level.Warn => Paint(dark ? 0xFCE100 : 0x9D5D00),
        Level.Bad => Paint(dark ? 0xFF99A4 : 0xC42B1C),
        _ => fg,
    };
}

class StripWindow : PanelWindow
{
    public readonly nint Bar;

    /// La barra de tareas es la dueña: así la tira siempre queda encima de ella.
    public StripWindow(nint bar)
    {
        Bar = bar;
        new WindowInteropHelper(this).Owner = bar;
        // Alfa 1: invisible, pero recibe el mouse en toda la tira.
        Content = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Padding = new(0, 6, 0, 6), Child = Cells };
    }

    public void Render(Snapshot s, Look look, bool dark) =>
        Render(s, PCTempBar.Cells.Build(s, look.Show, vertical: false, look.StripGap, dark));

    public void Follow()
    {
        if (Native.StripSpot(Bar) is not var (bar, right)) { Hide(); return; }
        Show();
        UpdateLayout();
        var me = Native.Bounds(Handle);
        int x = right - me.W - 4, y = bar.Top + (bar.H - me.H) / 2;
        if (x != me.Left || y != me.Top) Native.Move(Handle, x, y);
    }
}

class FloatWindow : PanelWindow
{
    readonly Settings _cfg;
    System.Drawing.Point _grab;
    Rect _start;

    public FloatWindow(Settings cfg)
    {
        _cfg = cfg;
        Content = Cells;
        MouseLeftButtonDown += (_, _) =>
        {
            if (_cfg.Locked) return;
            _grab = WinCursor.Position; _start = Native.Bounds(Handle);
            CaptureMouse();
        };
        MouseMove += (_, _) =>
        {
            if (!IsMouseCaptured) return;
            var p = WinCursor.Position;
            Native.Move(Handle, _start.Left + p.X - _grab.X, _start.Top + p.Y - _grab.Y);
        };
        MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
        LostMouseCapture += (_, _) =>
        {
            var r = Native.Bounds(Handle);
            if (r.Left == _start.Left && r.Top == _start.Top) return;
            (_cfg.X, _cfg.Y) = (r.Left, r.Top);
            _cfg.Save();
            Place();
        };
    }

    /// El recuadro oscuro del widget.
    public static Border Frame(UIElement cells, double scale) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x1C, 0x1E)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
        BorderThickness = new(1), CornerRadius = new(8), Padding = new(10, 6, 10, 6),
        Child = cells, LayoutTransform = new ScaleTransform(scale, scale),
    };

    public void Render(Snapshot s)
    {
        Topmost = _cfg.Topmost;
        Render(s, Frame(PCTempBar.Cells.Build(s, _cfg.Show, _cfg.Vertical, _cfg.FloatGap, dark: true), _cfg.Scale));
    }

    /// Vuelve a donde lo dejaste; si ese monitor no está conectado, va al principal sin olvidar el lugar.
    public void Place()
    {
        UpdateLayout();
        var r = Native.Bounds(Handle);
        var (x, y) = Position(_cfg.X, _cfg.Y, r.W, r.H, Screen.AllScreens.Select(s => s.WorkingArea).ToList(), Screen.PrimaryScreen!.WorkingArea);
        Native.Move(Handle, x, y);
    }

    internal static (int X, int Y) Position(int? x, int? y, int w, int h, List<System.Drawing.Rectangle> screens, System.Drawing.Rectangle primary)
    {
        if (x is int sx && y is int sy)
        {
            var center = new System.Drawing.Point(sx + w / 2, sy + h / 2);
            foreach (var s in screens)
                if (s.Contains(center))
                    return (Math.Max(s.Left, Math.Min(sx, s.Right - w)), Math.Max(s.Top, Math.Min(sy, s.Bottom - h)));
        }
        return (primary.Right - w - 24, primary.Bottom - h - 24);
    }
}
