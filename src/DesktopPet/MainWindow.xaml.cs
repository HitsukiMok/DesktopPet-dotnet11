using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopPet.AI;
using DesktopPet.Input;
using DesktopPet.Sprites;

namespace DesktopPet;

public partial class MainWindow : Window
{
    readonly HotkeyManager _hotkey = new();
    PetController _pet = null!;
    readonly Random _rng = new();
    readonly DispatcherTimer _walkScheduler = new();
    readonly DispatcherTimer _walkTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };

    Skin _skin = null!;
    SparrowAtlas _atlas = null!;
    SpriteAnimator _animator = null!;

    readonly BubbleWindow _bubble = new();
    MenuItem _walkItem = null!;
    MenuItem? _talkItem;
    MenuItem _demoItem = null!;
    readonly DemoBrain _demoBrain = new();
    IPetBrain? _primaryBrain;   // what Demo mode switches back to

    /// <summary>Device pixels per DIP. Sizes are divided by this so 1 art pixel = exactly `scale` screen pixels.</summary>
    double _dpi = 1;

    // Walking: position is tracked in device pixels as a double and snapped on every move.
    double _walkX, _walkTargetX;
    DateTime _walkLastTick;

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
        _pet = new PetController(CreateStartupBrain(), _bubble);
        _pet.StateChanged += OnStateChanged;
        _animator.Play(PetState.Idle);

        var wa = SystemParameters.WorkArea;
        Left = Snap(wa.Right - Width);
        SnapToTaskbar();

        _bubble.Configure(_skin, _dpi);
        LocationChanged += (_, _) => UpdateBubbleAnchor();
        UpdateBubbleAnchor();
        Closed += (_, _) =>
        {
            _hotkey.Dispose();
            _pet.Dispose();
            (_primaryBrain as IDisposable)?.Dispose();
            _bubble.Close();
            Audio.SpeechToText.Shutdown();
        };

        _hotkey.Pressed += () => _pet.ToggleTalk();

        BuildMenu();
        RegisterHotkey();
        MouseLeftButtonDown += OnMouseLeftButtonDown;

        _walkTimer.Tick += (_, _) => WalkStep();
        _walkScheduler.Tick += (_, _) => TryStartWalk();
        ScheduleNextWalk();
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

    void ReloadSkin()
    {
        StopWalking();
        var bottom = Top + Height;
        var center = Left + Width / 2;
        if (!LoadSkin()) return;
        _animator.SetSkin(_skin, _atlas);
        Left = center - Width / 2;
        Top = bottom - Height;
        SnapToTaskbar();
        try { _bubble.Configure(_skin, _dpi); } catch (Exception) { /* keep the old bubble art */ }
        UpdateBubbleAnchor();
    }

    /// <summary>Point the bubble tail at the top of her head.</summary>
    void UpdateBubbleAnchor()
    {
        var headTop = Math.Max(0, _atlas.ContentTop) * Math.Max(1, _skin.Scale) / _dpi;
        _bubble.SetAnchor(new Point(Left + Width / 2, Top + headTop));
    }

    void OnStateChanged(PetState state)
    {
        if (state != PetState.Walking) StopWalking();
        _animator.Play(state);
    }

    /// <summary>Ctrl+Alt+Space, or Ctrl+Alt+Shift+Space if another app already owns it.</summary>
    void RegisterHotkey()
    {
        const uint ctrlAlt = HotkeyManager.MOD_CONTROL | HotkeyManager.MOD_ALT;
        if (_hotkey.Register(this, ctrlAlt)) return;

        var fallback = _hotkey.Register(this, ctrlAlt | HotkeyManager.MOD_SHIFT);
        if (fallback && _talkItem != null) _talkItem.InputGestureText = "Ctrl+Alt+Shift+Space";
        _bubble.ShowMessage(fallback
            ? "Ctrl+Alt+Space is taken by another app, so use Ctrl+Alt+Shift+Space to talk to me!"
            : "My hotkey is taken by another app. Click me or use the Talk menu instead!");
        _bubble.HideLater();
    }

    // ---------- Brains ----------

    /// <summary>
    /// PET_BRAIN = gemini (default), claude, opencode or demo.
    /// Gemini falls back to demo when GEMINI_API_KEY is missing.
    /// </summary>
    IPetBrain CreateStartupBrain()
    {
        var choice = Environment.GetEnvironmentVariable("PET_BRAIN")?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(choice))
            choice = Environment.GetEnvironmentVariable("PET_BRAIN", EnvironmentVariableTarget.User)?.Trim().ToLowerInvariant();
        _primaryBrain = choice is "claude" or "opencode"
            ? new CliAgentBrain(choice, _skin.Persona)
            : new GeminiBrain(_skin.Persona);
        Log.Write($"Brain: {_primaryBrain.Name}");

        if (choice == "demo") return _demoBrain;
        if (_primaryBrain is GeminiBrain && !GeminiBrain.HasApiKey)
        {
            Log.Write("GEMINI_API_KEY is missing: starting in Demo mode.");
            return _demoBrain;
        }
        return _primaryBrain;
    }

    void SetDemoMode(bool on)
    {
        _pet.Brain = on ? _demoBrain : _primaryBrain!;
        _demoItem.IsChecked = on;
        if (!on && _primaryBrain is GeminiBrain && !GeminiBrain.HasApiKey)
        {
            _bubble.ShowMessage("Heads up: there's no GEMINI_API_KEY yet, so I can only answer in Demo mode!");
            _bubble.HideLater();
        }
    }

    // ---------- Volume ----------

    static readonly string VolumeFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPet", "volume.txt");

    MenuItem BuildVolumeMenu()
    {
        var saved = 100;
        try { if (File.Exists(VolumeFile)) int.TryParse(File.ReadAllText(VolumeFile), out saved); } catch (IOException) { }
        saved = Math.Clamp(saved, 0, 100);
        _pet.Voice.Volume = saved / 100f;

        var root = new MenuItem { Header = "Volume" };
        foreach (var level in new[] { 0, 25, 50, 75, 100 })
        {
            var item = new MenuItem { Header = level == 0 ? "Mute" : $"{level}%", IsCheckable = true, IsChecked = level == saved };
            item.Click += (_, _) =>
            {
                foreach (MenuItem other in root.Items) other.IsChecked = other == item;
                _pet.Voice.Volume = level / 100f;
                try { File.WriteAllText(VolumeFile, level.ToString()); } catch (IOException) { }
                if (!_pet.IsBusy && level > 0) _pet.Say("Like this?");
            };
            root.Items.Add(item);
        }
        return root;
    }

    // ---------- Menu ----------

    void BuildMenu()
    {
        var menu = new ContextMenu();

        var talk = _talkItem = new MenuItem { Header = "Talk", InputGestureText = "Ctrl+Alt+Space" };
        talk.Click += (_, _) => _pet.ToggleTalk();
        menu.Items.Add(talk);

        _demoItem = new MenuItem { Header = "Demo mode", IsCheckable = true, IsChecked = _pet.Brain is DemoBrain };
        _demoItem.Click += (_, _) => SetDemoMode(_demoItem.IsChecked);

        _walkItem = new MenuItem { Header = "Allow walking", IsCheckable = true, IsChecked = true };
        _walkItem.Click += (_, _) => { if (!_walkItem.IsChecked && _pet.State == PetState.Walking) _pet.SetState(PetState.Idle); };
        menu.Items.Add(_walkItem);
        menu.Items.Add(_demoItem);
        menu.Items.Add(BuildVolumeMenu());

        var hello = new MenuItem { Header = "Say hi" };
        hello.Click += (_, _) => { if (!_pet.IsBusy) _pet.Say("Hi hi! I'm Tokai Teio, the invincible Teio! Press Ctrl+Alt+Space and talk to me!"); };
        menu.Items.Add(hello);

        var reload = new MenuItem { Header = "Reload skin" };
        reload.Click += (_, _) => ReloadSkin();
        menu.Items.Add(reload);

        menu.Items.Add(new Separator());
        var exit = new MenuItem { Header = "Exit" };
        exit.Click += (_, _) => Application.Current.Shutdown();
        menu.Items.Add(exit);

        ContextMenu = menu;
    }

    // ---------- Drag ----------

    void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_pet.State == PetState.Walking) _pet.SetState(PetState.Idle);
        var before = new Point(Left, Top);
        try { DragMove(); } catch (InvalidOperationException) { }

        // A press without movement is a click: toggle talking.
        var moved = Math.Abs(Left - before.X) + Math.Abs(Top - before.Y) > 3;
        SnapToTaskbar();
        if (!moved) _pet.ToggleTalk();
    }

    // ---------- Walking ----------

    void ScheduleNextWalk()
    {
        _walkScheduler.Stop();
        _walkScheduler.Interval = TimeSpan.FromSeconds(_rng.Next(8, 21));
        _walkScheduler.Start();
    }

    void TryStartWalk()
    {
        ScheduleNextWalk();
        if (!_walkItem.IsChecked || _pet.State != PetState.Idle) return;

        var wa = SystemParameters.WorkArea;
        double minX = wa.Left * _dpi, maxX = (wa.Right - Width) * _dpi;
        _walkX = Math.Round(Left * _dpi);

        var direction = _rng.Next(2) == 0 ? -1 : 1;
        if (_walkX <= minX) direction = 1;
        if (_walkX >= maxX) direction = -1;
        _walkTargetX = Math.Clamp(_walkX + direction * _rng.Next(100, 401), minX, maxX);
        if (Math.Abs(_walkTargetX - _walkX) < 1) return;

        _animator.Facing = _walkTargetX < _walkX ? Facing.Left : Facing.Right;
        _pet.SetState(PetState.Walking);
        _walkLastTick = DateTime.UtcNow;
        _walkTimer.Start();
    }

    void WalkStep()
    {
        var now = DateTime.UtcNow;
        var dt = Math.Min((now - _walkLastTick).TotalSeconds, 0.1);
        _walkLastTick = now;

        var speed = _skin.Animation("walk").SpeedPxPerSec;
        var step = (speed > 0 ? speed : 60) * dt;
        _walkX = _walkTargetX > _walkX ? Math.Min(_walkX + step, _walkTargetX) : Math.Max(_walkX - step, _walkTargetX);
        Left = Math.Round(_walkX) / _dpi;

        if (Math.Abs(_walkX - _walkTargetX) < 0.5) _pet.SetState(PetState.Idle);
    }

    void StopWalking() => _walkTimer.Stop();

    // ---------- Positioning ----------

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
