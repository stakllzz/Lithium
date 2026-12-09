namespace Lithium.Core.Effects;

/// <summary>
/// Падающий снег для интерфейса: только расчёт положений снежинок, без отрисовки (её делает SnowCanvas в лаунчере).
/// Снег рассчитан на то, чтобы не мешать чтению: снежинки мелкие (до 2,6 px), полупрозрачные (до 50 %),
/// медленные (14–40 px/с), а их число невелико и зависит от площади окна и выбранной густоты.
/// </summary>
public sealed class SnowField
{
    public struct Flake
    {
        public float X, Y;
        public float Radius, Alpha;   // Alpha от 0,16 до 0,5
        public float Speed;           // px/с вниз
        public float Sway, Phase;     // амплитуда и фаза покачивания (px/с)
    }

    public const float MinAlpha = 0.16f, MaxAlpha = 0.5f;

    readonly Random _rng;
    Flake[] _f = Array.Empty<Flake>();
    double _w, _h, _time;

    public SnowField(int seed = 0) => _rng = seed == 0 ? new Random() : new Random(seed);

    public int Count => _f.Length;
    public Flake this[int i] => _f[i];

    /// <summary>Сколько снежинок нужно для окна такого размера и густоты 0…100. Густота 0 — снега нет.</summary>
    public static int CountFor(double width, double height, double density)
    {
        if (width <= 0 || height <= 0 || density <= 0) return 0;
        var d = Math.Min(100.0, density) / 100.0;
        var area = Math.Clamp(width * height / 900_000.0, 0.5, 1.6);
        return (int)Math.Round((12 + (110 - 12) * d) * area);
    }

    /// <summary>Подгоняет поле под размер окна и густоту; существующие снежинки остаются на местах.</summary>
    public void Configure(double width, double height, double density)
    {
        _w = Math.Max(0, width);
        _h = Math.Max(0, height);
        int target = CountFor(_w, _h, density);

        if (target != _f.Length)
        {
            var next = new Flake[target];
            Array.Copy(_f, next, Math.Min(_f.Length, target));
            for (int i = _f.Length; i < target; i++) next[i] = Spawn(randomY: true);
            _f = next;
        }
        // Окно могло уменьшиться: снежинки за краем возвращаем в видимую область
        for (int i = 0; i < _f.Length; i++)
        {
            if (_f[i].X > _w) _f[i].X = (float)(_rng.NextDouble() * _w);
            if (_f[i].Y > _h) _f[i].Y = (float)(_rng.NextDouble() * _h);
        }
    }

    /// <summary>Сдвигает снежинки на dt секунд.</summary>
    public void Step(double dt)
    {
        if (_f.Length == 0 || dt <= 0) return;
        dt = Math.Min(dt, 0.1);   // после паузы снег не должен «прыгать»
        _time += dt;
        for (int i = 0; i < _f.Length; i++)
        {
            ref var f = ref _f[i];
            f.Y += (float)(f.Speed * dt);
            f.X += (float)(Math.Sin(_time * 0.6 + f.Phase) * f.Sway * dt);

            if (f.Y - f.Radius > _h) f = Spawn(randomY: false);   // долетела до низа: новая снежинка сверху
            if (f.X < -f.Radius) f.X += (float)(_w + 2 * f.Radius);
            else if (f.X > _w + f.Radius) f.X -= (float)(_w + 2 * f.Radius);
        }
    }

    Flake Spawn(bool randomY)
    {
        // Дальних (мелких и тусклых) снежинок больше, чем ближних
        float t = (float)Math.Pow(_rng.NextDouble(), 1.6);
        float r = 0.9f + t * 1.7f;
        return new Flake
        {
            X = (float)(_rng.NextDouble() * _w),
            Y = randomY ? (float)(_rng.NextDouble() * _h) : -r - (float)(_rng.NextDouble() * 24),
            Radius = r,
            Alpha = MinAlpha + t * (MaxAlpha - MinAlpha),
            Speed = 14 + t * 26,
            Sway = (6 + (float)_rng.NextDouble() * 16) * (0.5f + t),
            Phase = (float)(_rng.NextDouble() * Math.PI * 2)
        };
    }
}
