using System.IO;
using System.Text.Json;

namespace PCTempBar;

class Settings
{
    public bool Strip { get; set; } = true;
    public bool Float { get; set; } = true;
    public bool Vertical { get; set; } = true;
    public bool Topmost { get; set; } = true;
    public double Scale { get; set; } = 1;
    public List<string> Show { get; set; } = ["cpu", "gpu", "ram"];
    // Píxeles físicos, para que valga entre monitores con distinta escala.
    public int? X { get; set; }
    public int? Y { get; set; }

    static readonly string File_ = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCTempBar", "settings.json");

    public static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_)) ?? new();
            s.Show = Metrics.All.Select(m => m.Id).Where((s.Show ?? []).Contains).ToList();
            if (s.Show.Count == 0) s.Show = new Settings().Show;
            s.Scale = double.IsFinite(s.Scale) ? Math.Clamp(s.Scale, 0.5, 3) : 1;
            return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllText(File_, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // la preferencia vale hasta cerrar
    }
}
