using System.IO;
using System.Text.Json;

namespace PCTempBar;

/// Espacio entre los valores de un dato, y entre un dato y el siguiente.
record Gap(int Values, int Items);

/// Lo que guarda un perfil. Los valores iniciales son el perfil predeterminado.
class Look
{
    public const int MaxGap = 30;

    public bool Strip { get; set; } = true;
    public bool Float { get; set; } = true;
    public bool Vertical { get; set; } = true;
    public bool Topmost { get; set; } = true;
    public double Scale { get; set; } = 1;
    public List<string> Show { get; set; } = ["cpu", "gpu", "ram"];
    public Gap VerticalGap { get; set; } = new(4, 2);
    public Gap HorizontalGap { get; set; } = new(9, 14);
    public Gap StripGap { get; set; } = new(9, 14);

    /// El espaciado de la forma que tiene ahora el widget flotante.
    [System.Text.Json.Serialization.JsonIgnore]
    public Gap FloatGap
    {
        get => Vertical ? VerticalGap : HorizontalGap;
        set { if (Vertical) VerticalGap = value; else HorizontalGap = value; }
    }

    static string Json(Look l) => JsonSerializer.Serialize(l); // solo la apariencia, aunque sea un Settings

    public Look Copy() => JsonSerializer.Deserialize<Look>(Json(this))!;

    public bool Same(Look other) => Json(this) == Json(other);

    public void Set(Look other)
    {
        var copy = other.Copy();
        foreach (var p in typeof(Look).GetProperties()) p.SetValue(this, p.GetValue(copy));
    }

    /// El archivo se puede editar a mano: nada de lo que traiga debe romper la ventana.
    protected void Fix()
    {
        var def = new Look();
        Show = Metrics.All.Select(m => m.Id).Where((Show ?? []).Contains).ToList();
        if (Show.Count == 0) Show = def.Show;
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, 0.5, 3) : 1;
        static Gap Limit(Gap? g, Gap or) => g == null ? or : new(Math.Clamp(g.Values, 0, MaxGap), Math.Clamp(g.Items, 0, MaxGap));
        VerticalGap = Limit(VerticalGap, def.VerticalGap);
        HorizontalGap = Limit(HorizontalGap, def.HorizontalGap);
        StripGap = Limit(StripGap, def.StripGap);
    }

    protected static void Fix(Look l) => l.Fix();
}

record Profile(string Name, Look Look);

class Settings : Look
{
    public const int MaxProfiles = 3;
    public const string DefaultName = "Predeterminado";

    public List<Profile> Profiles { get; set; } = [];
    // Píxeles físicos, para que valga entre monitores con distinta escala.
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool Locked { get; set; }
    public bool AutoCheck { get; set; } = true;
    public string? NotifiedVersion { get; set; }

    static readonly string File_ = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCTempBar", "settings.json");

    public static Settings Load()
    {
        try { return Parse(File.ReadAllText(File_)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    internal static Settings Parse(string json)
    {
        var s = JsonSerializer.Deserialize<Settings>(json) ?? new();
        s.Fix();
        s.Profiles = (s.Profiles ?? []).Where(p => p?.Look != null && !string.IsNullOrWhiteSpace(p.Name)).Take(MaxProfiles).ToList();
        foreach (var p in s.Profiles) Fix(p.Look);
        return s;
    }

    public bool CanAdd(string name) =>
        Profiles.Count < MaxProfiles && name.Trim() != "" &&
        !Profiles.Select(p => p.Name).Append(DefaultName).Contains(name.Trim(), StringComparer.CurrentCultureIgnoreCase);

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
