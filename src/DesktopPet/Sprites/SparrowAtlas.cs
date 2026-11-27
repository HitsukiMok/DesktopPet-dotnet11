using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace DesktopPet.Sprites;

public enum Facing { Left, Right }

/// <summary>
/// Sparrow (FNF-style) texture atlas. Each trimmed SubTexture is copied pixel-for-pixel onto
/// an untrimmed frameWidth x frameHeight canvas at (-frameX, -frameY), so feet stay anchored.
/// </summary>
public sealed class SparrowAtlas
{
    readonly Dictionary<string, BitmapSource> _frames = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, IReadOnlyList<BitmapSource>> _sequences = new(StringComparer.OrdinalIgnoreCase);

    public int FrameWidth { get; private set; } = 64;
    public int FrameHeight { get; private set; } = 64;

    /// <summary>Topmost drawn row across all frames (roughly the top of her head), in art pixels.</summary>
    public int ContentTop { get; private set; } = int.MaxValue;

    public static SparrowAtlas Load(string xmlPath)
    {
        var root = XDocument.Load(xmlPath).Root ?? throw new InvalidDataException("Empty atlas");
        var imagePath = Path.Combine(Path.GetDirectoryName(xmlPath)!, (string?)root.Attribute("imagePath") ?? "sheet.png");
        var (sheet, sheetW, sheetH) = LoadPixels(imagePath);

        var atlas = new SparrowAtlas();
        bool first = true;
        foreach (var st in root.Elements("SubTexture"))
        {
            int x = Int(st, "x", 0), y = Int(st, "y", 0), w = Int(st, "width", 0), h = Int(st, "height", 0);
            int fx = Int(st, "frameX", 0), fy = Int(st, "frameY", 0);
            int fw = Int(st, "frameWidth", w), fh = Int(st, "frameHeight", h);
            if (fw <= 0 || fh <= 0) continue;

            var canvas = new byte[fw * fh * 4];
            for (int row = 0; row < h; row++)
            {
                int sy = y + row, dy = row - fy;
                if (sy < 0 || sy >= sheetH || dy < 0 || dy >= fh) continue;
                for (int col = 0; col < w; col++)
                {
                    int sx = x + col, dx = col - fx;
                    if (sx < 0 || sx >= sheetW || dx < 0 || dx >= fw) continue;
                    Buffer.BlockCopy(sheet, (sy * sheetW + sx) * 4, canvas, (dy * fw + dx) * 4, 4);
                }
            }

            var bmp = BitmapSource.Create(fw, fh, 96, 96, PixelFormats.Bgra32, null, canvas, fw * 4);
            bmp.Freeze();
            atlas._frames[(string?)st.Attribute("name") ?? ""] = bmp;
            if (first) { atlas.FrameWidth = fw; atlas.FrameHeight = fh; first = false; }
            atlas.ContentTop = Math.Min(atlas.ContentTop, Math.Max(0, -fy));
        }
        return atlas;
    }

    /// <summary>Frames {prefix}_{left|right}0000, 0001, ... in index order.</summary>
    public IReadOnlyList<BitmapSource> GetFrames(string prefix, Facing facing)
    {
        var key = $"{prefix}_{(facing == Facing.Left ? "left" : "right")}";
        if (_sequences.TryGetValue(key, out var cached)) return cached;

        var list = new List<BitmapSource>();
        for (int i = 0; _frames.TryGetValue($"{key}{i:D4}", out var frame); i++) list.Add(frame);
        return _sequences[key] = list;
    }

    static int Int(XElement e, string name, int fallback) =>
        int.TryParse((string?)e.Attribute(name), out var v) ? v : fallback;

    /// <summary>Loads a PNG as raw BGRA bytes (ignores the file's DPI so nothing gets resampled).</summary>
    public static (byte[] pixels, int width, int height) LoadPixels(string path)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.UriSource = new Uri(Path.GetFullPath(path));
        img.EndInit();
        var bgra = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        return (pixels, bgra.PixelWidth, bgra.PixelHeight);
    }
}
