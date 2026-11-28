using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopPet.Sprites;

namespace DesktopPet;

/// <summary>
/// Clippy-style pixel speech bubble: a nine-slice bubble.png sized to the text, a tail pointing at
/// the pet's head, and a typewriter effect. Lives in its own small topmost window.
/// </summary>
public partial class BubbleWindow : Window
{
    readonly DispatcherTimer _typeTimer = new();
    readonly DispatcherTimer _dotsTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    BubbleDef _def = new();
    (byte[] px, int w, int h) _bodyArt, _tailArt;
    BitmapSource? _tailBitmap;
    double _dpi = 1;
    Point _anchor;          // pet head top-center, in DIPs
    double _tailOffset;     // tail left edge, relative to the bubble, in DIPs

    string _text = "";
    int _shown;
    int _dots;
    bool _hideWhenTyped;
    int _pause;

    /// <summary>Raised for each character the typewriter reveals (drives the dialogue blips).</summary>
    public event Action<char>? CharTyped;
    /// <summary>Raised when a typed message is fully shown, or cut off by a click.</summary>
    public event Action? TypingFinished;

    public BubbleWindow()
    {
        InitializeComponent();
        Label.FontFamily = PixelFont.Family;
        Label.FontSize = PixelFont.Size;
        _typeTimer.Tick += (_, _) => TypeNext();
        _dotsTimer.Tick += (_, _) => { _dots = _dots % 3 + 1; SetVisibleText(new string('.', _dots), "..."[_dots..]); };
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); FadeOut(); };
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Dismiss(); };
    }

    public bool IsTyping => _typeTimer.IsEnabled;

    /// <summary>Load bubble art and settings from the skin.</summary>
    public void Configure(Skin skin, double dpi)
    {
        _def = skin.Bubble;
        _dpi = dpi;
        _bodyArt = SparrowAtlas.LoadPixels(skin.PathOf(_def.Image));
        _tailArt = SparrowAtlas.LoadPixels(skin.PathOf(_def.Tail));
        _tailBitmap = ToBitmap(_tailArt.px, _tailArt.w, _tailArt.h);
        try { Label.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_def.TextColor)); }
        catch (FormatException) { Label.Foreground = Brushes.Black; }
        Label.FontSize = (_def.FontSize > 0 ? _def.FontSize : PixelFont.Size) / dpi; // screen pixels, not DIPs
        var cps = _def.TypewriterCharsPerSec > 0 ? _def.TypewriterCharsPerSec : 40;
        _typeTimer.Interval = TimeSpan.FromSeconds(1.0 / cps);
    }

    /// <summary>Show animated "..." while the pet is thinking.</summary>
    public void ShowThinking()
    {
        StopTimers();
        _text = "...";
        Layout("...");
        _dots = 0;
        SetVisibleText("", "...");
        _dotsTimer.Start();
        Appear();
    }

    /// <summary>Show a message, typed out at typewriterCharsPerSec (or instantly).</summary>
    public void ShowMessage(string text, bool typewriter = true)
    {
        StopTimers();
        _text = string.IsNullOrWhiteSpace(text) ? "..." : text.Trim();
        Layout(_text);
        _shown = typewriter ? 0 : _text.Length;
        _pause = 0;
        SetVisibleText(_text[.._shown], _text[_shown..]);
        if (typewriter) _typeTimer.Start();
        Appear();
    }

    /// <summary>Fade out 3 s from now, but not before the typewriter has finished.</summary>
    public void HideLater()
    {
        if (!IsVisible) return;
        if (IsTyping) { _hideWhenTyped = true; return; }
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    /// <summary>Fade out right away (click to dismiss).</summary>
    public void Dismiss()
    {
        if (!IsVisible) return;
        var wasTyping = IsTyping;
        StopTimers();
        FadeOut();
        if (wasTyping) TypingFinished?.Invoke();
    }

    /// <summary>Move the bubble so its tail points at the pet's head (head top-center in DIPs).</summary>
    public void SetAnchor(Point headTop)
    {
        _anchor = headTop;
        if (IsVisible) Position();
    }

    // ---------- internals ----------

    void StopTimers()
    {
        _typeTimer.Stop();
        _dotsTimer.Stop();
        _hideTimer.Stop();
        _hideWhenTyped = false;
    }

    void TypeNext()
    {
        if (_pause > 0) { _pause--; return; }
        _shown = Math.Min(_shown + 1, _text.Length);
        SetVisibleText(_text[.._shown], _text[_shown..]);
        var c = _text[_shown - 1];
        CharTyped?.Invoke(c);
        // Undertale-style beat after punctuation.
        if (_shown < _text.Length && _text[_shown] == ' ') _pause = c is '.' or '!' or '?' ? 8 : c is ',' or ';' or ':' ? 4 : 0;
        if (_shown < _text.Length) return;
        _typeTimer.Stop();
        if (_hideWhenTyped) { _hideWhenTyped = false; HideLater(); }
        TypingFinished?.Invoke();
    }

    /// <summary>The hidden rest is kept as a transparent run, so words never jump between lines while typing.</summary>
    void SetVisibleText(string visible, string hidden)
    {
        Label.Inlines.Clear();
        Label.Inlines.Add(new Run(visible));
        if (hidden.Length > 0) Label.Inlines.Add(new Run(hidden) { Foreground = Brushes.Transparent });
    }

    /// <summary>Size the nine-slice body to the text and lay out body, text and tail.</summary>
    void Layout(string text)
    {
        int s = Math.Max(1, _def.Scale);
        int[] pad = _def.Padding is { Length: 4 } p ? p : [8, 6, 8, 6];
        int[] slice = _def.Slice is { Length: 4 } sl ? sl : [6, 6, 6, 6];
        double px = 1 / _dpi;                     // one device pixel in DIPs
        double art = s * px;                      // one bubble-art pixel in DIPs

        var maxTextWidth = Math.Max(40, _def.MaxWidth / _dpi - (pad[0] + pad[2]) * art);
        Label.Text = text;
        Label.Width = double.NaN;
        Label.MaxWidth = maxTextWidth;
        Label.Measure(new Size(maxTextWidth, double.PositiveInfinity));
        var size = Label.DesiredSize;

        // Body size in art pixels: padding + text, rounded up to whole art pixels.
        int bodyW = Math.Max(slice[0] + slice[2] + 1, pad[0] + pad[2] + (int)Math.Ceiling(size.Width / art));
        int bodyH = Math.Max(slice[1] + slice[3] + 1, pad[1] + pad[3] + (int)Math.Ceiling(size.Height / art));
        Body.Source = NineSlice(_bodyArt, bodyW, bodyH, slice);
        Body.Width = bodyW * art;
        Body.Height = bodyH * art;
        Canvas.SetLeft(Body, 0);
        Canvas.SetTop(Body, 0);

        Label.Width = Math.Ceiling(size.Width / art) * art;
        Canvas.SetLeft(Label, pad[0] * art);
        Canvas.SetTop(Label, pad[1] * art);

        // Tail sits under the bubble's bottom edge, overlapping it by one scaled pixel.
        Tail.Source = _tailBitmap;
        Tail.Width = _tailArt.w * art;
        Tail.Height = _tailArt.h * art;
        Canvas.SetTop(Tail, (bodyH - 1) * art);

        Width = Body.Width;
        Height = (bodyH - 1 + _tailArt.h) * art;
        Position();
    }

    void Position()
    {
        var wa = SystemParameters.WorkArea;
        int s = Math.Max(1, _def.Scale);
        int[] slice = _def.Slice is { Length: 4 } sl ? sl : [6, 6, 6, 6];
        double art = s / _dpi;

        // Center over her head, then clamp the whole bubble on screen.
        var left = Math.Clamp(_anchor.X - Width / 2, wa.Left, Math.Max(wa.Left, wa.Right - Width));
        var top = Math.Clamp(_anchor.Y - Height, wa.Top, Math.Max(wa.Top, wa.Bottom - Height));
        Left = Snap(left);
        Top = Snap(top);

        // Keep the tail over her even when the bubble was shifted, but inside the rounded corners.
        var minTail = slice[0] * art;
        var maxTail = Math.Max(minTail, Width - slice[2] * art - Tail.Width);
        _tailOffset = Math.Clamp(Snap(_anchor.X - Tail.Width / 2 - Left), minTail, maxTail);
        _tailOffset = Math.Round(_tailOffset / art) * art;
        Canvas.SetLeft(Tail, _tailOffset);
    }

    double Snap(double dip) => Math.Round(dip * _dpi) / _dpi;

    void Appear()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible) Show();
        Position();
    }

    void FadeOut()
    {
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) =>
        {
            if (Opacity > 0.01) return; // re-shown during the fade
            Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Nine-slice in art pixels: corners copied, edges and center stretched (nearest neighbor).</summary>
    static BitmapSource NineSlice((byte[] px, int w, int h) src, int w, int h, int[] slice)
    {
        int l = slice[0], t = slice[1], r = slice[2], b = slice[3];
        var dst = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int sy = Map(y, h, src.h, t, b);
            for (int x = 0; x < w; x++)
            {
                int sx = Map(x, w, src.w, l, r);
                Buffer.BlockCopy(src.px, (sy * src.w + sx) * 4, dst, (y * w + x) * 4, 4);
            }
        }
        return ToBitmap(dst, w, h);
    }

    static int Map(int d, int dstSize, int srcSize, int lo, int hi)
    {
        if (d < lo) return Math.Min(d, srcSize - 1);
        if (d >= dstSize - hi) return Math.Clamp(srcSize - (dstSize - d), 0, srcSize - 1);
        int srcMid = Math.Max(1, srcSize - lo - hi), dstMid = Math.Max(1, dstSize - lo - hi);
        return Math.Clamp(lo + (d - lo) * srcMid / dstMid, 0, srcSize - 1);
    }

    static BitmapSource ToBitmap(byte[] px, int w, int h)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }
}

/// <summary>Pixel font from Assets/Fonts/*.ttf (next to the exe or in a parent folder), else Consolas.</summary>
static class PixelFont
{
    public static readonly FontFamily Family;
    public static readonly double Size;

    static PixelFont()
    {
        foreach (var dir in Skin.AppDirAndParents())
        {
            var fonts = Path.Combine(dir, "Assets", "Fonts");
            if (!Directory.Exists(fonts)) continue;
            foreach (var ttf in Directory.GetFiles(fonts, "*.ttf").Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var names = new GlyphTypeface(new Uri(ttf)).FamilyNames;
                    var name = names.TryGetValue(System.Globalization.CultureInfo.GetCultureInfo("en-us"), out var en)
                        ? en : names.Values.FirstOrDefault();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    Family = new FontFamily(new Uri(Path.GetDirectoryName(ttf)! + Path.DirectorySeparatorChar), "./#" + name);
                    Size = 24; // a multiple of common 8/12/16 px pixel grids
                    Log.Write($"Bubble font: {name} ({Path.GetFileName(ttf)})");
                    return;
                }
                catch (Exception ex) { Log.Write($"Skipping font {Path.GetFileName(ttf)}: {ex.Message}"); }
            }
        }
        Family = new FontFamily("Consolas");
        Size = 14;
        Log.Write("Bubble font: Consolas (no usable .ttf in Assets/Fonts)");
    }
}
