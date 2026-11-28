using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopPet.Sprites;

public sealed class AnimationDef
{
    public string Prefix { get; set; } = "stand";
    public double Fps { get; set; }
    public bool Loop { get; set; } = true;
    public int[]? Frames { get; set; }
    public double SpeedPxPerSec { get; set; } = 60;
}

public sealed class BubbleDef
{
    public string Image { get; set; } = "bubble.png";
    public int[] Slice { get; set; } = [6, 6, 6, 6];
    public string Tail { get; set; } = "bubble_tail.png";
    public int Scale { get; set; } = 2;
    public string TextColor { get; set; } = "#000000";
    public int[] Padding { get; set; } = [8, 6, 8, 6];
    public double MaxWidth { get; set; } = 220;
    public double TypewriterCharsPerSec { get; set; } = 40;
    /// <summary>Text size in screen pixels. 0 = the font's default. Pixel fonts look crisp only at multiples of their pixel grid.</summary>
    public double FontSize { get; set; }
}

/// <summary>pet.json model. Unknown fields are ignored.</summary>
public sealed class Skin
{
    public string Name { get; set; } = "";
    public string Atlas { get; set; } = "sheet.xml";
    public int Scale { get; set; } = 3;
    public bool PixelArt { get; set; } = true;
    public string Anchor { get; set; } = "bottom-center";
    public double DefaultFps { get; set; } = 8;
    public string Persona { get; set; } = "";
    public Dictionary<string, AnimationDef> Animations { get; set; } = new();
    public BubbleDef Bubble { get; set; } = new();

    [JsonIgnore] public string Folder { get; private set; } = "";

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Skin Load(string folder)
    {
        var skin = JsonSerializer.Deserialize<Skin>(File.ReadAllText(Path.Combine(folder, "pet.json")), Options)
                   ?? throw new InvalidDataException("pet.json is empty");
        skin.Folder = folder;
        skin.Animations = new(skin.Animations, StringComparer.OrdinalIgnoreCase);
        return skin;
    }

    /// <summary>Animation for a key, falling back to idle.</summary>
    public AnimationDef Animation(string key) =>
        Animations.GetValueOrDefault(key) ?? Animations.GetValueOrDefault("idle") ?? new AnimationDef();

    public string PathOf(string file) => Path.Combine(Folder, file);

    /// <summary>
    /// Finds skins/{name} (or Assets/skins/{name}) next to the exe or in any parent folder,
    /// so `dotnet run` works straight from the repo. PET_SKIN overrides the name.
    /// </summary>
    public static string ResolveFolder()
    {
        var name = Environment.GetEnvironmentVariable("PET_SKIN");
        if (string.IsNullOrWhiteSpace(name)) name = "teio";

        foreach (var dir in AppDirAndParents())
            foreach (var candidate in new[] { Path.Combine(dir, "skins", name), Path.Combine(dir, "Assets", "skins", name) })
                if (File.Exists(Path.Combine(candidate, "pet.json")))
                    return candidate;

        throw new DirectoryNotFoundException($"Skin folder 'skins/{name}' with a pet.json was not found.");
    }

    public static IEnumerable<string> AppDirAndParents()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            yield return dir.FullName;
    }
}
