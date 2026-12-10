namespace Lithium.Core.Effects;

/// <summary>
/// Чёрно-белый растровый фон: сетка точек, которая то сгущается, то редеет, а по ней медленно проходят светлые полосы
/// (переливание). Здесь только расчёт, отрисовка — в HalftoneBackground (лаунчер).
///
/// Как устроено: гладкий шум (три слоя, плавно перетекающих друг в друга) задаёт «пятна», а упорядоченный
/// дизеринг по матрице Байера превращает яркость в точки: в середине тона получается мелкая сетка из крестиков,
/// у краёв пятен точки редеют. Слева узор реже, чтобы он не спорил с боковой панелью.
/// Шум считается один раз при смене размера, а на кадр остаётся только смешать слои и пройтись по ячейкам,
/// поэтому процессор почти не нагружается. Через <see cref="Period"/> секунд картина повторяется один в один.
/// </summary>
public sealed class HalftoneField
{
    /// <summary>Сколько ступеней яркости у точки: 0 — точки нет, 1…Levels — от тусклой к яркой.</summary>
    public const int Levels = 6;

    /// <summary>Через сколько секунд переливание замыкается в цикл.</summary>
    public const double Period = 36;

    /// <summary>Момент времени для неподвижной картинки (переливание выключено): полоса света видна посередине.</summary>
    public const double StaticTime = 12;

    const int Layers = 3;
    const double SheenPeriod = Period / 2;   // две полосы света за цикл — иначе цикл не замкнётся
    const double SheenWidth = 0.20;

    static readonly int[,] Bayer = BuildBayer(8);

    int _cols, _rows;
    float[][] _noise = Array.Empty<float[]>();   // Layers слоёв шума 0…1 (среднее около 0,5)
    float[] _side = Array.Empty<float>();        // вес по горизонтали: слева реже
    float[] _diag = Array.Empty<float>();        // положение ячейки вдоль направления полосы света, 0…1
    byte[] _levels = Array.Empty<byte>();

    public int Cols => _cols;
    public int Rows => _rows;

    /// <summary>Пересчитывает шум под новое число ячеек. Тот же размер — ничего не делает.</summary>
    public void Configure(int cols, int rows)
    {
        cols = Math.Max(1, cols); rows = Math.Max(1, rows);
        if (cols == _cols && rows == _rows) return;
        _cols = cols; _rows = rows;
        int n = cols * rows;
        _levels = new byte[n];
        _side = new float[n];
        _diag = new float[n];
        _noise = new float[Layers][];
        for (int l = 0; l < Layers; l++) _noise[l] = new float[n];

        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                int i = y * cols + x;
                double nx = cols > 1 ? (double)x / (cols - 1) : 0;
                double ny = rows > 1 ? (double)y / (rows - 1) : 0;
                _side[i] = (float)(0.30 + 0.70 * Smooth01(nx / 0.5));
                _diag[i] = (float)(nx * 0.7 + ny * 0.3);
                for (int l = 0; l < Layers; l++)
                    _noise[l][i] = (float)Fbm(x * 0.04, y * 0.04, l * 7.3);
            }
    }

    /// <summary>
    /// Уровни точек (0…<see cref="Levels"/>) для всех ячеек, по строкам, в момент t секунд. Массив общий и
    /// переиспользуется между вызовами — читать нужно сразу.
    /// </summary>
    public byte[] Compute(double t)
    {
        if (_cols == 0) return _levels;

        // Положение между слоями шума: слои перетекают по кругу 0 → 1 → 2 → 0
        double pos = Mod(t, Period) / Period * Layers;
        int a = (int)Math.Floor(pos) % Layers;
        int b = (a + 1) % Layers;
        double f = Smooth01(pos - Math.Floor(pos));
        // Смесь двух независимых шумов бледнее каждого из них; без поправки пятна в середине перехода «тают»
        double norm = 1.0 / Math.Sqrt((1 - f) * (1 - f) + f * f);
        float[] na = _noise[a], nb = _noise[b];

        double p1 = Mod(t, SheenPeriod) / SheenPeriod * 1.6 - 0.3;
        double p2 = Mod(t + SheenPeriod / 2, SheenPeriod) / SheenPeriod * 1.6 - 0.3;

        for (int y = 0; y < _rows; y++)
        {
            for (int x = 0; x < _cols; x++)
            {
                int i = y * _cols + x;
                double n = 0.5 + ((1 - f) * na[i] + f * nb[i] - 0.5) * norm;
                double blob = Smooth01((n - 0.40) / 0.35);

                double sheen = Band(_diag[i] - p1) + Band(_diag[i] - p2);
                double v = 0.07 + blob * _side[i] * 0.85 + sheen * 0.40;
                if (v > 1) v = 1;

                double thr = (Bayer[y & 7, x & 7] + 0.5) / 64.0;
                _levels[i] = v > thr ? (byte)Math.Clamp((int)(v * Levels) + 1, 1, Levels) : (byte)0;
            }
        }
        return _levels;
    }

    // ------------------------------------------------------------------------------------------ математика

    /// <summary>Мягкая полоса света: 1 в центре, 0 дальше <see cref="SheenWidth"/>.</summary>
    static double Band(double d)
    {
        double q = 1 - d * d / (SheenWidth * SheenWidth);
        return q > 0 ? q * q : 0;
    }

    static double Smooth01(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        return t * t * (3 - 2 * t);
    }

    static double Mod(double a, double m) { var r = a % m; return r < 0 ? r + m : r; }

    /// <summary>Матрица Байера n×n (n — степень двойки): значения 0…n²−1.</summary>
    static int[,] BuildBayer(int n)
    {
        var m = new int[1, 1];
        for (int s = 1; s < n; s *= 2)
        {
            var next = new int[s * 2, s * 2];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    int v = m[y, x] * 4;
                    next[y, x] = v;
                    next[y, x + s] = v + 2;
                    next[y + s, x] = v + 3;
                    next[y + s, x + s] = v + 1;
                }
            m = next;
        }
        return m;
    }

    static double Fbm(double x, double y, double z)
    {
        double sum = 0, amp = 0.55, norm = 0;
        for (int o = 0; o < 3; o++)
        {
            sum += amp * Noise(x, y, z);
            norm += amp;
            x *= 2.03; y *= 2.03; z += 3.7; amp *= 0.5;
        }
        return sum / norm;
    }

    /// <summary>Гладкий шум 0…1 на целочисленной решётке с трилинейной интерполяцией.</summary>
    static double Noise(double x, double y, double z)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y), z0 = (int)Math.Floor(z);
        double fx = Smooth01(x - x0), fy = Smooth01(y - y0), fz = Smooth01(z - z0);
        double Lerp(double p, double q, double k) => p + (q - p) * k;
        return Lerp(
            Lerp(Lerp(Rand(x0, y0, z0), Rand(x0 + 1, y0, z0), fx), Lerp(Rand(x0, y0 + 1, z0), Rand(x0 + 1, y0 + 1, z0), fx), fy),
            Lerp(Lerp(Rand(x0, y0, z0 + 1), Rand(x0 + 1, y0, z0 + 1), fx), Lerp(Rand(x0, y0 + 1, z0 + 1), Rand(x0 + 1, y0 + 1, z0 + 1), fx), fy),
            fz);
    }

    static double Rand(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }
    }
}
