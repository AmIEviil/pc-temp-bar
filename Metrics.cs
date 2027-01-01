using System.Text;

namespace PCTempBar;

/// Una celda del widget: temperatura y/o valor.
record Cell(string Label, bool HasTemp, float? Temp, Level TempLevel, string? Value, Level ValueLevel);

static class Metrics
{
    public static readonly (string Id, string Name)[] All =
        [("cpu", "CPU"), ("gpu", "Gráfica"), ("ram", "RAM"), ("vram", "VRAM"), ("ssd", "SSD")];

    internal static Level LevelOf(float? v, float warn, float bad) =>
        v == null ? Level.None : v >= bad ? Level.Bad : v >= warn ? Level.Warn : Level.Ok;

    static string Pct(float? v) => v == null ? "--" : $"{v:0}%";

    public static Cell Make(string id, Snapshot s)
    {
        var vram = s.VramTotalMb > 0 ? 100 * s.VramUsedMb / s.VramTotalMb : null;
        return id switch
        {
            "cpu" => new("CPU", true, s.CpuTemp, LevelOf(s.CpuTemp, 80, 92), Pct(s.CpuLoad), Level.None),
            "gpu" => new("GPU", true, s.GpuTemp, LevelOf(s.GpuTemp, 75, 85), Pct(s.GpuLoad), Level.None),
            "ram" => new("RAM", false, null, Level.None, Pct(s.RamLoad), LevelOf(s.RamLoad, 80, 92)),
            "vram" => new("VRAM", false, null, Level.None, Pct(vram), LevelOf(vram, 85, 95)),
            _ => new("SSD", true, s.SsdTemp, LevelOf(s.SsdTemp, 65, 75), null, Level.None),
        };
    }

    /// Mantiene el orden fijo y siempre deja al menos un dato.
    internal static List<string> Toggle(List<string> show, string id)
    {
        var next = All.Select(m => m.Id).Where(m => show.Contains(m) != (m == id)).ToList();
        return next.Count > 0 ? next : show;
    }

    public static string Details(Snapshot s)
    {
        var sb = new StringBuilder();
        void Line(string name, params string?[] parts)
        {
            var text = string.Join(" · ", parts.Where(p => p != null));
            if (text != "") sb.AppendLine($"{name}: {text}");
        }
        static string? F(float? v, string unit, string fmt = "0") => v == null ? null : v.Value.ToString(fmt) + unit;

        Line("CPU", F(s.CpuTemp, " °C"), F(s.CpuDieTemp, " °C núcleos"), F(s.CpuLoad, " %"), F(s.CpuPower, " W"), F(s.CpuClock, " MHz"));
        if (s.CpuWarning != null) sb.AppendLine("⚠ " + s.CpuWarning);
        Line(s.GpuName ?? "GPU", F(s.GpuTemp, " °C"), F(s.GpuHotSpot, " °C punto caliente"), F(s.GpuLoad, " %"), F(s.GpuPower, " W"),
            F(s.GpuClock, " MHz"), F(s.GpuFan, " RPM"));
        if (s.VramTotalMb > 0) Line("VRAM", $"{s.VramUsedMb / 1024:0.0} de {s.VramTotalMb / 1024:0} GB");
        Line("RAM", $"{s.RamUsedGb:0.0} de {s.RamTotalGb:0} GB");
        Line("SSD", F(s.SsdTemp, " °C"));
        foreach (var (name, rpm) in s.Fans) Line(name.Replace("Fan", "Ventilador"), $"{rpm:0} RPM");
        return sb.ToString().TrimEnd();
    }
}
