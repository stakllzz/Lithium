using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Lithium.Core.Effects;

namespace Lithium.Launcher.Controls;

/// <summary>
/// Снег поверх интерфейса. Не принимает мышь и клавиатуру (IsHitTestVisible="False" в разметке), а снежинки мелкие,
/// полупрозрачные и медленные (см. SnowField), поэтому текст под ними читается. Пока снег выключен или окно не видно,
/// таймер не работает и процессор не загружается.
/// </summary>
public sealed class SnowCanvas : Control
{
    public static readonly StyledProperty<bool> IsSnowingProperty =
        AvaloniaProperty.Register<SnowCanvas, bool>(nameof(IsSnowing), true);
    public static readonly StyledProperty<double> DensityProperty =
        AvaloniaProperty.Register<SnowCanvas, double>(nameof(Density), 40);

    public bool IsSnowing { get => GetValue(IsSnowingProperty); set => SetValue(IsSnowingProperty, value); }
    /// <summary>Густота 0…100.</summary>
    public double Density { get => GetValue(DensityProperty); set => SetValue(DensityProperty, value); }

    // Шесть ступеней прозрачности: кисти создаются один раз, а не на каждый кадр
    const int Steps = 6;
    static readonly IBrush[] FlakeBrushes = Enumerable.Range(0, Steps).Select(i =>
    {
        double a = SnowField.MinAlpha + (SnowField.MaxAlpha - SnowField.MinAlpha) * i / (Steps - 1);
        return (IBrush)new SolidColorBrush(Color.FromArgb((byte)Math.Round(a * 255), 255, 255, 255));
    }).ToArray();

    readonly SnowField _field = new();
    DispatcherTimer? _timer;
    DateTime _last;

    static SnowCanvas() => AffectsRender<SnowCanvas>(IsSnowingProperty, DensityProperty);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSnowingProperty) UpdateTimer();
        else if (change.Property == DensityProperty) _field.Configure(Bounds.Width, Bounds.Height, Density);
        else if (change.Property == BoundsProperty) _field.Configure(Bounds.Width, Bounds.Height, Density);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _field.Configure(Bounds.Width, Bounds.Height, Density);
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer?.Stop();
        _timer = null;
    }

    void UpdateTimer()
    {
        if (!IsSnowing) { _timer?.Stop(); InvalidateVisual(); return; }
        if (_timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };   // около 30 кадров в секунду
            _timer.Tick += (_, _) =>
            {
                if (!IsEffectivelyVisible) { _last = DateTime.UtcNow; return; }   // окно свёрнуто — не считаем и не рисуем
                var now = DateTime.UtcNow;
                _field.Step((now - _last).TotalSeconds);
                _last = now;
                InvalidateVisual();
            };
        }
        _last = DateTime.UtcNow;
        if (!_timer.IsEnabled) _timer.Start();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!IsSnowing) return;
        for (int i = 0; i < _field.Count; i++)
        {
            var f = _field[i];
            int step = Math.Clamp((int)Math.Round((f.Alpha - SnowField.MinAlpha) / (SnowField.MaxAlpha - SnowField.MinAlpha) * (Steps - 1)), 0, Steps - 1);
            context.DrawEllipse(FlakeBrushes[step], null, new Point(f.X, f.Y), f.Radius, f.Radius);
        }
    }
}
