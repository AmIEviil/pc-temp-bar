using System.Diagnostics;
using System.IO;

namespace PCTempBar;

/// Inicio con Windows: la tarea programada que crea el instalador.
static class Startup
{
    /// null si la tarea no existe (la app no se instaló con el instalador).
    public static bool? Enabled()
    {
        var (code, xml) = Run("/query /tn PCTempBar /xml");
        if (code != 0) return null;
        return !xml[Math.Max(0, xml.IndexOf("<Settings>"))..].Contains("<Enabled>false</Enabled>");
    }

    public static bool Set(bool on) => Run($"/change /tn PCTempBar {(on ? "/enable" : "/disable")}").Code == 0;

    static (int Code, string Output) Run(string args)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output);
    }
}
