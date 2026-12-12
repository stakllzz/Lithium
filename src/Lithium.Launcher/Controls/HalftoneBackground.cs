using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Lithium.Core.Effects;

namespace Lithium.Launcher.Controls;

/// <summary>
/// Чёрно-белый растровый фон за содержимым страницы (расчёт — HalftoneField в ядре). Узор рисуется в растр размером
/// с окно в физических пикселях: точки получаются чёткими на любом масштабе экрана, а на кадр уходит доля миллисекунды.
/// Пока переливание выключено, узор считается один раз (и заново при смене размера), таймер не работает.
/// Пока окно не видно, кадры не считаются.
/// </summary>
public sealed class HalftoneBackground : Control
{
    public static readonly StyledProperty<bool> IsPatternOnProperty =
        AvaloniaProperty.Register<HalftoneBackground, bool>(nameof(IsPatternOn), true);
    public static readonly StyledProperty<bool> IsShimmeringProperty =
        AvaloniaProperty.Register<HalftoneBackground, bool>(nameof(IsShimmering), true);

    /// <summary>Показывать узор вообще.</summary>
    public bool IsPatternOn { get => GetValue(IsPatternOnProperty); set => SetValue(IsPatternOnProperty, value); }
    /// <summary>Переливание: узор медленно меняется, по нему идут полосы света. Выключено — один неподвижный кадр.</summary>
    public bool IsShimmering { get => GetValue(IsShimmeringProperty); set => SetValue(IsShimmeringProperty, value); }

    const double CellDip = 6;      // шаг сетки точек в независимых от экрана пикселях
    const double MaxAlpha = 0.06;  // самая яркая точка: белый на 6 % — узор почти не виден, лишь слегка оживляет фон
    const int FrameMs = 50;        // 20 кадров в секунду — для медленного переливания достаточно

    // Готовые цвета ступеней: белый с прозрачностью, формат Bgra8888 с предумноженной альфой
    static readonly int[] LevelColors = Enumerable.Range(0, HalftoneField.Levels + 1).Select(l =>
    {
        uint a = (uint)Math.Round(255 * MaxAlpha * l / HalftoneField.Levels);
        return unchecked((int)((a << 24) | (a << 16) | (a << 8) | a));
    }).ToArray();

    readonly HalftoneField _field = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    DispatcherTimer? _timer;
    WriteableBitmap? _bmp;
    int _pw, _ph, _cell;
    double _scale;
    int[] _dot = new int[HalftoneField.Levels + 1];   // размер точки в пикселях для каждой ступени

    static HalftoneBackground() => AffectsRender<HalftoneBackground>(IsPatternOnProperty);

    public HalftoneBackground() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPatternOnProperty || change.Property == IsShimmeringProperty) UpdateTimer();
        else if (change.Property == BoundsProperty && _timer is not { IsEnabled: true }) Redraw();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer?.Stop();
        Release();
    }

    void UpdateTimer()
    {
        if (IsPatternOn && IsShimmering && VisualRoot != null)
        {
            if (_timer == null)
            {
                _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(FrameMs) };
                _timer.Tick += (_, _) => { if (IsEffectivelyVisible) Redraw(); };
            }
            if (!_timer.IsEnabled) _timer.Start();
        }
        else _timer?.Stop();
        Redraw();   // кадр сразу: при включении узора и при остановке переливания (неподвижная картинка)
    }

    void Release()
    {
        _bmp?.Dispose();
        _bmp = null;
        _pw = _ph = _cell = 0;
    }

    void Redraw()
    {
        if (!IsPatternOn) { Release(); InvalidateVisual(); return; }

        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        int pw = (int)Math.Ceiling(Bounds.Width * scale), ph = (int)Math.Ceiling(Bounds.Height * scale);
        if (pw < 16 || ph < 16) return;
        int cell = Math.Max(3, (int)Math.Round(CellDip * scale));

        if (_bmp == null || pw != _pw || ph != _ph || cell != _cell || scale != _scale)
        {
            _bmp?.Dispose();
            // 96 dpi: размер в «точках» равен размеру в пикселях, исходный прямоугольник в Render не зависит от масштаба
            _bmp = new WriteableBitmap(new PixelSize(pw, ph), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _pw = pw; _ph = ph; _cell = cell; _scale = scale;
            for (int l = 1; l <= HalftoneField.Levels; l++)
                _dot[l] = Math.Clamp((int)Math.Round(cell * (0.24 + 0.06 * l)), 1, cell);
            _field.Configure((pw + cell - 1) / cell, (ph + cell - 1) / cell);
        }

        var levels = _field.Compute(IsShimmering ? _clock.Elapsed.TotalSeconds : HalftoneField.StaticTime);

        // Точки рисуются прямо в память битмапа: отдельный буфер размером с окно не нужен
        using (var fb = _bmp.Lock())
            Fill(fb, levels);
        InvalidateVisual();
    }

    unsafe void Fill(ILockedFramebuffer fb, byte[] levels)
    {
        int rows = Math.Min(_ph, fb.Size.Height), width = Math.Min(_pw, fb.Size.Width);
        int stride = fb.RowBytes / 4;
        int* basePtr = (int*)fb.Address;
        new Span<int>(basePtr, stride * fb.Size.Height).Clear();

        int cols = _field.Cols, fieldRows = _field.Rows, c = _cell;
        for (int cy = 0; cy < fieldRows; cy++)
            for (int cx = 0; cx < cols; cx++)
            {
                int l = levels[cy * cols + cx];
                if (l == 0) continue;
                int d = _dot[l], off = (c - d) / 2;
                int x0 = cx * c + off, y0 = cy * c + off;
                int xe = Math.Min(x0 + d, width), ye = Math.Min(y0 + d, rows), color = LevelColors[l];
                for (int y = y0; y < ye; y++)
                {
                    int* row = basePtr + y * stride;
                    for (int x = x0; x < xe; x++) row[x] = color;
                }
            }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!IsPatternOn || _bmp == null) return;
        context.DrawImage(_bmp, new Rect(0, 0, _pw, _ph), new Rect(0, 0, Bounds.Width, Bounds.Height));
    }
}
