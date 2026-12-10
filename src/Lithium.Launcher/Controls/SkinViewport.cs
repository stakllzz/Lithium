using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Lithium.Launcher.Controls;

/// <summary>3D-просмотр скина: модель игрока с наложенной текстурой, вращение мышью, колесо — масштаб.</summary>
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

    static SkinViewport() => AffectsRender<SkinViewport>(TextureProperty, AutoRotateProperty);

    public SkinViewport() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextureProperty)
        {
            var t = Texture;
            _renderer = t == null ? null : new SkinRenderer(t.Image, t.Slim);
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
            if (!AutoRotate || _dragging || _renderer == null) return;
            _yaw = (_yaw + (float)RotateSpeed) % 360f;
            InvalidateVisual();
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
        r.Render(_buf, w, h, _yaw, _pitch, _zoom, 2);
        BitmapUtil.Fill(_bmp, _buf, w, h);
        context.DrawImage(_bmp, new Rect(0, 0, w, h), new Rect(Bounds.Size));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        _last = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        var p = e.GetPosition(this);
        _yaw = (_yaw + (float)(p.X - _last.X) * 0.7f) % 360f;
        _pitch = Math.Clamp(_pitch + (float)(p.Y - _last.Y) * 0.5f, -75f, 75f);
        _last = p;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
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
