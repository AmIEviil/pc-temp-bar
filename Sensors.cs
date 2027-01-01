using System.Runtime.InteropServices;
using System.Text;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace PCTempBar;

enum Level { None, Ok, Warn, Bad }

record Snapshot(
    float? CpuTemp, float? CpuDieTemp, float? CpuLoad, float? CpuPower, float? CpuClock,
    string? GpuName, float? GpuTemp, float? GpuHotSpot, float? GpuLoad, float? GpuPower, float? GpuClock, float? GpuFan,
    float? VramUsedMb, float? VramTotalMb,
    float RamLoad, float RamUsedGb, float RamTotalGb,
    float? SsdTemp, IReadOnlyList<(string Name, float Rpm)> Fans, string? CpuWarning);

/// Todo se usa desde un solo hilo: LibreHardwareMonitor no es seguro entre hilos.
sealed class Sensors : IDisposable
{
    readonly Computer _pc = new() { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsStorageEnabled = true };
    readonly IHardware? _cpu, _gpu;
    readonly List<IHardware> _boards, _disks;
    int _reads;

    public Sensors()
    {
        _pc.Open();
        _cpu = _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        // La dedicada manda sobre la gráfica integrada del procesador.
        _gpu = _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuNvidia)
            ?? _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuAmd)
            ?? _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuIntel);
        _boards = _pc.Hardware.Where(h => h.HardwareType == HardwareType.Motherboard).SelectMany(h => h.SubHardware).ToList();
        _disks = _pc.Hardware.Where(h => h.HardwareType == HardwareType.Storage).ToList();
    }

    /// Ningún PC refrigerado por aire o agua baja de 0 ni sobrevive a 125: fuera de eso es un error de lectura.
    internal static float? ValidTemp(float? t) => t is > 0 and < 125 ? t : null;

    static float? Get(IHardware? h, SensorType type, params string[] names) =>
        names.Select(n => h?.Sensors.FirstOrDefault(s => s.SensorType == type && s.Name == n)?.Value)
             .FirstOrDefault(v => v != null);

    public Snapshot Read()
    {
        _cpu?.Update();
        _gpu?.Update();
        foreach (var b in _boards) b.Update();
        if (_reads++ % 10 == 0) foreach (var d in _disks) d.Update();

        // Sin respaldo a propósito: el sensor ACPI de Windows inventa valores (17 °C).
        var cpuTemp = ValidTemp(Get(_cpu, SensorType.Temperature, "Core (Tctl/Tdie)", "Core (Tctl)", "Core (Tdie)", "CPU Package", "Core Max"));
        var clocks = _cpu?.Sensors.Where(s => s.SensorType == SensorType.Clock && s.Name.Contains("Core") && !s.Name.Contains("Effective") && s.Value > 0)
            .Select(s => s.Value!.Value).ToList();
        var mem = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        GlobalMemoryStatusEx(ref mem);
        const float gb = 1024f * 1024 * 1024;
        var ssd = _disks.SelectMany(d => d.Sensors)
            .Where(s => s.SensorType == SensorType.Temperature && s.Name is "Temperature" or "Composite Temperature")
            .Select(s => ValidTemp(s.Value)).Max();

        return new Snapshot(
            cpuTemp,
            ValidTemp(Get(_cpu, SensorType.Temperature, "CCD1 (Tdie)", "CCDs Average (Tdie)", "Core Average")),
            Get(_cpu, SensorType.Load, "CPU Total"),
            Get(_cpu, SensorType.Power, "Package", "CPU Package") is > 0 and var w ? w : null,
            clocks is { Count: > 0 } ? clocks.Max() : null,
            _gpu?.Name,
            ValidTemp(Get(_gpu, SensorType.Temperature, "GPU Core")),
            ValidTemp(Get(_gpu, SensorType.Temperature, "GPU Hot Spot")),
            Get(_gpu, SensorType.Load, "GPU Core"),
            Get(_gpu, SensorType.Power, "GPU Package", "GPU Power"),
            Get(_gpu, SensorType.Clock, "GPU Core"),
            _gpu?.Sensors.Where(s => s.SensorType == SensorType.Fan).Max(s => s.Value),
            Get(_gpu, SensorType.SmallData, "GPU Memory Used"),
            Get(_gpu, SensorType.SmallData, "GPU Memory Total"),
            100f * (mem.Total - mem.Available) / mem.Total, (mem.Total - mem.Available) / gb, mem.Total / gb,
            ssd,
            _boards.SelectMany(b => b.Sensors).Where(s => s.SensorType == SensorType.Fan && s.Value > 0)
                .Select(s => (s.Name, s.Value!.Value)).ToList(),
            cpuTemp != null ? null
                : !PawnIo.IsInstalled ? "Temp. CPU: falta el driver PawnIO"
                : !Environment.IsPrivilegedProcess ? "Temp. CPU: falta permiso de administrador"
                : "Temp. CPU: el procesador no entregó una lectura válida");
    }

    /// Todos los sensores crudos, para diagnosticar.
    public string Dump()
    {
        var sb = new StringBuilder($"Admin: {Environment.IsPrivilegedProcess}  PawnIO: {PawnIo.IsInstalled}\n");
        foreach (var h in _pc.Hardware.SelectMany(h => h.SubHardware.Prepend(h)))
        {
            sb.AppendLine($"[{h.HardwareType}] {h.Name}");
            foreach (var s in h.Sensors) sb.AppendLine($"  {s.SensorType} | {s.Name} | {s.Value}");
        }
        return sb.ToString();
    }

    public void Dispose() => _pc.Close();

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, AvailableExtended;
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
