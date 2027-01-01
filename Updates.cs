using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace PCTempBar;

record Release(Version Version, string Url, string Sha256);

/// Busca versiones nuevas en GitHub. Todo se llama desde el hilo de la ventana. Nunca instala sin un clic.
static class Updates
{
    const string Repo = "AmIEviil/pc-temp-bar", FileName = "PCTempBar-Setup.exe";
    static readonly HttpClient Http = new() { DefaultRequestHeaders = { { "User-Agent", "PCTempBar" } } };

    public static readonly Version Current = Short(typeof(Updates).Assembly.GetName().Version!);
    public static Release? Available { get; private set; }
    public static string Status { get; private set; } = "Todavía no se ha buscado.";
    public static bool Busy { get; private set; }
    public static event Action? Changed;

    static Version Short(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// null si a la publicación le falta el instalador o su SHA-256.
    internal static Release? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!Version.TryParse(doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version)) return null;
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (a.GetProperty("name").GetString() != FileName) continue;
            var url = a.GetProperty("browser_download_url").GetString() ?? "";
            var digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            if (url.StartsWith($"https://github.com/{Repo}/releases/download/") && digest.StartsWith("sha256:"))
                return new(Short(version), url, digest["sha256:".Length..]);
        }
        return null;
    }

    static async Task Run(string status, Func<Task<string>> work)
    {
        if (Busy) return;
        (Busy, Status) = (true, status);
        Changed?.Invoke();
        try { Status = await work(); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException
            or JsonException or KeyNotFoundException or InvalidOperationException or Win32Exception)
        {
            Trace.WriteLine(e);
            Status = e is HttpRequestException { StatusCode: HttpStatusCode.NotFound } ? "Todavía no hay versiones publicadas."
                : e is Win32Exception ? "No se abrió el instalador."
                : "No se pudo completar. Revisa tu conexión e intenta de nuevo.";
        }
        Busy = false;
        Changed?.Invoke();
    }

    public static Task Check() => Run("Buscando…", async () =>
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var found = Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", limit.Token));
        Available = found?.Version > Current ? found : null;
        return Available != null ? $"Hay una versión nueva: {Available.Version}."
            : found == null ? "La última publicación no trae un instalador válido."
            : "Tienes la última versión.";
    });

    public static Task Install() => Run("Descargando…", async () =>
    {
        var r = Available!;
        // Como administrador se descarga junto a la app: en Temp, otro programa sin permisos podría cambiar el instalador.
        var dir = Environment.IsPrivilegedProcess ? Path.Combine(AppContext.BaseDirectory, "actualizacion")
            : Directory.CreateTempSubdirectory("PCTempBar").FullName;
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, FileName);

        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        using (var res = await Http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, limit.Token))
        {
            res.EnsureSuccessStatusCode();
            await using var to = File.Create(file);
            await res.Content.CopyToAsync(to, limit.Token);
        }
        string hash;
        await using (var from = File.OpenRead(file)) hash = Convert.ToHexString(await SHA256.HashDataAsync(from, limit.Token));
        if (!hash.Equals(r.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(file);
            return "La descarga llegó dañada y se descartó. Intenta de nuevo.";
        }
        // El instalador cierra esta app y la vuelve a abrir.
        Process.Start(new ProcessStartInfo(file, "/SILENT /NORESTART") { UseShellExecute = true });
        return "Instalando…";
    });
}
