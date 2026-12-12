using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Lithium.Launcher.Controls;

/// <summary>
/// 3D-просмотр скина: модель игрока с наложенной текстурой, вращение мышью, колесо — масштаб.
/// Если задан <see cref="Animator"/>, персонаж оживает: пока играет анимация, автоматическое вращение выключено
/// (модель плавно поворачивается лицом к зрителю), а когда она закончится — вращение плавно возвращается.
/// </summary>
public class SkinViewport : Control
{
    public static readonly StyledProperty<SkinTexture?> TextureProperty =
        AvaloniaProperty.Register<SkinViewport, SkinTexture?>(nameof(Texture));
    public static readonly StyledProperty<bool> AutoRotateProperty =
        AvaloniaProperty.Register<SkinViewport, bool>(nameof(AutoRotate), true);

    public static readonly StyledProperty<double> RotateSpeedProperty =
        AvaloniaProperty.Register<SkinViewport, double>(nameof(RotateSpeed), 1.2);
    public static readonly StyledProperty<bool> AllowZoomProperty =
        AvaloniaProperty.Register<SkinViewport, bool>(nameof(AllowZoom), true);
    public static readonly StyledProperty<CharacterAnimator?> AnimatorProperty =
        AvaloniaProperty.Register<SkinViewport, CharacterAnimator?>(nameof(Animator));

    /// <summary>Анимации персонажа. null — модель неподвижна и только вращается, как раньше.</summary>
    public CharacterAnimator? Animator { get => GetValue(AnimatorProperty); set => SetValue(AnimatorProperty, value); }

    /// <summary>Градусов за кадр (кадров — около 30 в секунду): 1,2 — оборот за 10 с, 0,6 — за 20 с.</summary>
    public double RotateSpeed { get => GetValue(RotateSpeedProperty); set => SetValue(RotateSpeedProperty, value); }
    public bool AllowZoom { get => GetValue(AllowZoomProperty); set => SetValue(AllowZoomProperty, value); }

    public SkinTexture? Texture { get => GetValue(TextureProperty); set => SetValue(TextureProperty, value); }
    public bool AutoRotate { get => GetValue(AutoRotateProperty); set => SetValue(AutoRotateProperty, value); }

    SkinRenderer? _renderer;
    WriteableBitmap? _bmp;
    byte[] _buf = Array.Empty<byte>();
    DispatcherTimer? _timer;
    float _yaw = 25, _pitch = 8, _zoom = 1;
    bool _dragging;
    Point _last;

    // анимации
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _lastTick, _faceHoldUntil, _pressTime;
    float _rotMul = 1f;          // доля скорости автоповорота: 0 — стоит, 1 — полная
    int _animVersion = -1;       // версия позы, уже нарисованная на экране
    int _frame;                  // счётчик кадров: в покое рисуем через один
    Point _pressAt;
    bool _moved;

    /// <summary>Угол, под которым персонаж стоит лицом к зрителю во время анимации (чуть в три четверти — видно и плащ).</summary>
    const float FrontYaw = 20f;
    const float RotateRamp = 0.8f;   // секунд, чтобы вращение вернулось до полной скорости
    const float RotateStop = 0.25f;  // секунд, чтобы оно остановилось
    const float FaceRate = 5f;       // скорость поворота к зрителю (чем больше, тем резче)
    const double FaceHold = 4.0;     // секунд не трогать угол, если пользователь сам только что крутил модель

    static SkinViewport() => AffectsRender<SkinViewport>(TextureProperty, AutoRotateProperty, AnimatorProperty);

    public SkinViewport() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextureProperty)
        {
            var t = Texture;
            _renderer = t == null ? null : new SkinRenderer(t.Image, t.Slim, t.Cape);
            InvalidateVisual();
        }
        else if (change.Property == AnimatorProperty)
        {
            _animVersion = -1;
            InvalidateVisual();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) =>
        {
            if (!IsEffectivelyVisible)
            {
                // Страница с моделью закрыта: буферы рендера (несколько МБ) не держим, при показе они создадутся заново
                if (_bmp != null)
                {
                    _bmp.Dispose();
                    _bmp = null;
                    _buf = Array.Empty<byte>();
                    _renderer?.ReleaseBuffers();
                }
                return;
            }

            double now = _clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Clamp(now - _lastTick, 0.001, 0.1);   // после паузы (страница была скрыта) шаг не должен быть огромным
            _lastTick = now;
            var an = Animator;
            bool redraw = false;

            if (an != null)
            {
                an.Update();
                // Пока персонаж просто дышит (основной Idle), поза меняется очень медленно: хватает половины кадров,
                // и процессор не работает вхолостую. Настоящие анимации рисуются с полной частотой.
                bool calm = !an.IsActive;
                if (an.Version != _animVersion && (!calm || (_frame++ & 1) == 0)) { _animVersion = an.Version; redraw = true; }
            }

            if (_renderer != null && !_dragging)
            {
                bool animating = an is { IsActive: true };
                float want = AutoRotate && !animating ? 1f : 0f;
                if (an == null) _rotMul = want;   // без аниматора — как раньше: вращение включается и выключается сразу
                else _rotMul = _rotMul < want ? Math.Min(want, _rotMul + dt / RotateRamp) : Math.Max(want, _rotMul - dt / RotateStop);

                if (_rotMul > 0f)
                {
                    _yaw = (_yaw + (float)RotateSpeed * _rotMul) % 360f;
                    redraw = true;
                }
                if (animating && now >= _faceHoldUntil)
                {
                    // Во время анимации модель плавно разворачивается лицом к зрителю по кратчайшей дуге
                    float d = (FrontYaw - _yaw + 540f) % 360f - 180f;
                    if (MathF.Abs(d) > 0.25f)
                    {
                        _yaw += d * (1f - MathF.Exp(-FaceRate * dt));
                        redraw = true;
                    }
                }
            }
            if (redraw) InvalidateVisual();
        };
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer?.Stop();
        _timer = null;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));   // чтобы область ловила мышь
        var r = _renderer;
        if (r == null || Bounds.Width < 8 || Bounds.Height < 8) return;

        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        double pw = Bounds.Width * scale, ph = Bounds.Height * scale;
        double k = Math.Min(1.0, Math.Min(720 / pw, 960 / ph));
        int w = Math.Max(16, (int)(pw * k)), h = Math.Max(16, (int)(ph * k));

        if (_bmp == null || _bmp.PixelSize.Width != w || _bmp.PixelSize.Height != h)
        {
            _bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96),
                Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
            _buf = new byte[w * h * 4];
        }
        r.Render(_buf, w, h, _yaw, _pitch, _zoom, 2, Animator?.Pose);
        BitmapUtil.Fill(_bmp, _buf, w, h);
        context.DrawImage(_bmp, new Rect(0, 0, w, h), new Rect(Bounds.Size));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        _last = _pressAt = e.GetPosition(this);
        _pressTime = _clock.Elapsed.TotalSeconds;
        _moved = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _pressAt.X) + Math.Abs(p.Y - _pressAt.Y) > 4) _moved = true;
        _faceHoldUntil = _clock.Elapsed.TotalSeconds + FaceHold;   // модель крутят вручную — к зрителю её не возвращаем
        _yaw = (_yaw + (float)(p.X - _last.X) * 0.7f) % 360f;
        _pitch = Math.Clamp(_pitch + (float)(p.Y - _last.Y) * 0.5f, -75f, 75f);
        _last = p;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        bool click = _dragging && !_moved && _clock.Elapsed.TotalSeconds - _pressTime < 0.4;
        _dragging = false;
        e.Pointer.Capture(null);
        if (click) Animator?.Poke();   // короткий клик без перетаскивания — персонаж подпрыгивает
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!AllowZoom) return;
        _zoom = Math.Clamp(_zoom * (1f + (float)e.Delta.Y * 0.1f), 0.6f, 2.5f);
        InvalidateVisual();
        e.Handled = true;
    }
}
