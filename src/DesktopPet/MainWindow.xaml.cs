using System.Windows;
using System.Windows.Media;
using DesktopPet.Sprites;

namespace DesktopPet;

public partial class MainWindow : Window
{
    Skin _skin = null!;
    SparrowAtlas _atlas = null!;
    SpriteAnimator _animator = null!;

    /// <summary>Device pixels per DIP. Sizes are divided by this so 1 art pixel = exactly `scale` screen pixels.</summary>
    double _dpi = 1;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Loaded += (_, _) => OnLoaded();
    }

    void OnLoaded()
    {
        if (!LoadSkin()) { Close(); return; }
        _animator = new SpriteAnimator(Sprite, _skin, _atlas);
        _animator.Play(PetState.Idle);

        var wa = SystemParameters.WorkArea;
        Left = Snap(wa.Right - Width);
        SnapToTaskbar();
    }

    bool LoadSkin()
    {
        try
        {
            _skin = Skin.Load(Skin.ResolveFolder());
            _atlas = SparrowAtlas.Load(_skin.PathOf(_skin.Atlas));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not load the pet skin:\n{ex.Message}", "Desktop Pet", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var scale = Math.Max(1, _skin.Scale);
        Width = Sprite.Width = _atlas.FrameWidth * scale / _dpi;
        Height = Sprite.Height = _atlas.FrameHeight * scale / _dpi;
        var mode = _skin.PixelArt ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality;
        RenderOptions.SetBitmapScalingMode(this, mode);
        RenderOptions.SetBitmapScalingMode(Sprite, mode);
        return true;
    }

    /// <summary>Rounds a DIP coordinate to a whole device pixel.</summary>
    double Snap(double dip) => Math.Round(dip * _dpi) / _dpi;

    /// <summary>Stand on the taskbar (bottom of the work area), clamped to the screen edges.</summary>
    void SnapToTaskbar()
    {
        var wa = SystemParameters.WorkArea;
        Left = Snap(Math.Clamp(Left, wa.Left, wa.Right - Width));
        Top = Snap(wa.Bottom - Height);
    }
}
