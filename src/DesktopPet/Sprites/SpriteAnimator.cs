using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopPet.Sprites;

/// <summary>Plays skin animations on an Image using a DispatcherTimer at each animation's fps.</summary>
public sealed class SpriteAnimator
{
    readonly Image _image;
    readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    Skin _skin;
    SparrowAtlas _atlas;
    PetState _state = PetState.Idle;
    AnimationDef _anim = new();
    IReadOnlyList<BitmapSource> _frames = [];
    int[] _order = [];
    int _step;
    Facing _facing = Facing.Left;

    public event EventHandler<PetState>? AnimationCompleted;

    public SpriteAnimator(Image image, Skin skin, SparrowAtlas atlas)
    {
        _image = image;
        _skin = skin;
        _atlas = atlas;
        _timer.Tick += (_, _) => Advance();
    }

    public PetState State => _state;

    public Facing Facing
    {
        get => _facing;
        set
        {
            if (_facing == value) return;
            _facing = value;
            LoadFrames();
            Render();
        }
    }

    public void SetSkin(Skin skin, SparrowAtlas atlas)
    {
        _skin = skin;
        _atlas = atlas;
        Play(_state, restart: true);
    }

    public void Play(PetState state, bool restart = false)
    {
        if (state == _state && !restart && _timer.IsEnabled) return;
        _state = state;
        _anim = _skin.Animation(AnimationKey(state));
        _step = 0;
        LoadFrames();
        var fps = _anim.Fps > 0 ? _anim.Fps : _skin.DefaultFps > 0 ? _skin.DefaultFps : 8;
        _timer.Interval = TimeSpan.FromSeconds(1.0 / fps);
        Render();
        _timer.Start();
    }

    static string AnimationKey(PetState state) => state switch
    {
        PetState.Walking => "walk",
        PetState.Listening => "listening",
        PetState.Thinking => "thinking",
        PetState.Talking => "talking",
        _ => "idle",
    };

    void LoadFrames()
    {
        _frames = _atlas.GetFrames(_anim.Prefix, _facing);
        if (_frames.Count == 0)
        {
            _anim = _skin.Animation("idle");
            _frames = _atlas.GetFrames(_anim.Prefix, _facing);
        }
        _order = _anim.Frames is { Length: > 0 } f ? f : Enumerable.Range(0, _frames.Count).ToArray();
    }

    void Advance()
    {
        if (_order.Length == 0) return;
        if (_step + 1 >= _order.Length)
        {
            if (!_anim.Loop)
            {
                _timer.Stop();
                AnimationCompleted?.Invoke(this, _state);
                return;
            }
            _step = 0;
            AnimationCompleted?.Invoke(this, _state);
        }
        else _step++;
        Render();
    }

    void Render()
    {
        if (_frames.Count == 0 || _order.Length == 0) return;
        var index = Math.Clamp(_order[Math.Min(_step, _order.Length - 1)], 0, _frames.Count - 1);
        _image.Source = _frames[index];
    }
}
