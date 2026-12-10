namespace Lithium.Core.Skins;

/// <summary>
/// Программный 3D-рендерер модели игрока Minecraft: текстура накладывается на кубоиды модели,
/// без видеокарты и сторонних библиотек. Результат — BGRA с предумноженной альфой.
/// </summary>
public sealed class SkinRenderer
{
    readonly byte[] _tex;
    readonly int _tw, _th;
    readonly List<Quad> _base = new(), _overlay = new();

    struct V3 { public float X, Y, Z; public V3(float x, float y, float z) { X = x; Y = y; Z = z; } }

    // Грань: o — левый верхний угол в текстурных координатах, u — вдоль «вправо», v — вдоль «вниз»
    struct Quad { public V3 O, U, V; public float U0, V0, U1, V1; }

    struct Vtx { public float X, Y, Iz, Uz, Vz; }

    public SkinRenderer(RawImage preparedSquareSkin, bool slim)
    {
        _tex = preparedSquareSkin.Rgba;
        _tw = preparedSquareSkin.Width;
        _th = preparedSquareSkin.Height;

        int aw = slim ? 3 : 4;
        // тело модели: (минимум, максимум, смещение в текстуре, размеры w/h/d в пикселях)
        AddBox(_base, -4, 24, -4, 4, 32, 4, 0, 0, 8, 8, 8, 0);               // голова
        AddBox(_base, -4, 12, -2, 4, 24, 2, 16, 16, 8, 12, 4, 0);            // тело
        AddBox(_base, -4 - aw, 12, -2, -4, 24, 2, 40, 16, aw, 12, 4, 0);     // правая рука (слева на экране)
        AddBox(_base, 4, 12, -2, 4 + aw, 24, 2, 32, 48, aw, 12, 4, 0);       // левая рука
        AddBox(_base, -4, 0, -2, 0, 12, 2, 0, 16, 4, 12, 4, 0);              // правая нога
        AddBox(_base, 0, 0, -2, 4, 12, 2, 16, 48, 4, 12, 4, 0);              // левая нога
        // второй слой одежды
        AddBox(_overlay, -4, 24, -4, 4, 32, 4, 32, 0, 8, 8, 8, 0.5f);        // шляпа
        AddBox(_overlay, -4, 12, -2, 4, 24, 2, 16, 32, 8, 12, 4, 0.25f);     // куртка
        AddBox(_overlay, -4 - aw, 12, -2, -4, 24, 2, 40, 32, aw, 12, 4, 0.25f);
        AddBox(_overlay, 4, 12, -2, 4 + aw, 24, 2, 48, 48, aw, 12, 4, 0.25f);
        AddBox(_overlay, -4, 0, -2, 0, 12, 2, 0, 32, 4, 12, 4, 0.25f);
        AddBox(_overlay, 0, 0, -2, 4, 12, 2, 0, 48, 4, 12, 4, 0.25f);
    }

    void AddBox(List<Quad> list, float x0, float y0, float z0, float x1, float y1, float z1,
        int tu, int tv, int w, int h, int d, float inflate)
    {
        x0 -= inflate; y0 -= inflate; z0 -= inflate; x1 += inflate; y1 += inflate; z1 += inflate;
        float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        void Add(V3 o, V3 u, V3 v, int ru, int rv, int rw, int rh) => list.Add(new Quad
        {
            O = o, U = u, V = v, U0 = ru / 64f, V0 = rv / 64f, U1 = (ru + rw) / 64f, V1 = (rv + rh) / 64f
        });
        Add(new V3(x0, y1, z1), new V3(dx, 0, 0), new V3(0, -dy, 0), tu + d, tv + d, w, h);          // спереди
        Add(new V3(x1, y1, z0), new V3(-dx, 0, 0), new V3(0, -dy, 0), tu + 2 * d + w, tv + d, w, h); // сзади
        Add(new V3(x0, y1, z0), new V3(0, 0, dz), new V3(0, -dy, 0), tu, tv + d, d, h);              // правая сторона
        Add(new V3(x1, y1, z1), new V3(0, 0, -dz), new V3(0, -dy, 0), tu + d + w, tv + d, d, h);     // левая сторона
        Add(new V3(x0, y1, z0), new V3(dx, 0, 0), new V3(0, 0, dz), tu + d, tv, w, d);               // верх
        Add(new V3(x0, y0, z1), new V3(dx, 0, 0), new V3(0, 0, -dz), tu + d + w, tv, w, d);          // низ
    }

    // ------------------------------------------------------------------------------------------ рендер

    byte[] _col = Array.Empty<byte>();
    float[] _depth = Array.Empty<float>();
    int _cw, _ch;

    /// <summary>Отдаёт буферы кадра сборщику мусора (при следующем Render они создаются заново).</summary>
    public void ReleaseBuffers()
    {
        _col = Array.Empty<byte>();
        _depth = Array.Empty<float>();
    }

    /// <summary>Рисует модель в буфер BGRA (premultiplied) размером width×height. ss — сглаживание (1–3).</summary>
    public void Render(byte[] dst, int width, int height, float yawDeg, float pitchDeg, float zoom = 1f, int ss = 2)
    {
        ss = Math.Clamp(ss, 1, 3);
        _cw = width * ss; _ch = height * ss;
        if (_col.Length != _cw * _ch * 4) { _col = new byte[_cw * _ch * 4]; _depth = new float[_cw * _ch]; }
        else { Array.Clear(_col); Array.Clear(_depth); }

        float yaw = yawDeg * MathF.PI / 180f, pitch = pitchDeg * MathF.PI / 180f;
        float cyw = MathF.Cos(yaw), syw = MathF.Sin(yaw), cp = MathF.Cos(pitch), sp = MathF.Sin(pitch);
        const float dist = 70f, centerY = 16f;
        float f = 0.90f * _ch * dist / 36f * zoom;   // 36 единиц высоты модели занимают ~90% кадра
        float cx = _cw / 2f, cy = _ch / 2f;

        Vtx Project(V3 p, float u, float v)
        {
            float x = p.X, y = p.Y - centerY, z = p.Z;
            float x1 = x * cyw + z * syw, z1 = -x * syw + z * cyw;
            float y2 = y * cp - z1 * sp, z2 = y * sp + z1 * cp;
            float vz = dist - z2;
            float iz = 1f / vz;
            return new Vtx { X = cx + x1 * iz * f, Y = cy - y2 * iz * f, Iz = iz, Uz = u * iz, Vz = v * iz };
        }

        void Draw(List<Quad> list)
        {
            foreach (var q in list)
            {
                var p00 = q.O;
                var p10 = new V3(q.O.X + q.U.X, q.O.Y + q.U.Y, q.O.Z + q.U.Z);
                var p01 = new V3(q.O.X + q.V.X, q.O.Y + q.V.Y, q.O.Z + q.V.Z);
                var p11 = new V3(p10.X + q.V.X, p10.Y + q.V.Y, p10.Z + q.V.Z);
                var a = Project(p00, q.U0, q.V0);
                var b = Project(p10, q.U1, q.V0);
                var c = Project(p11, q.U1, q.V1);
                var d = Project(p01, q.U0, q.V1);
                Tri(a, b, c);
                Tri(a, c, d);
            }
        }
        Draw(_base);      // сначала непрозрачное, потом второй слой — полупрозрачность ложится поверх
        Draw(_overlay);

        // уменьшение с усреднением
        int n = ss * ss;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int b = 0, g = 0, r = 0, a = 0;
                for (int sy = 0; sy < ss; sy++)
                    for (int sx = 0; sx < ss; sx++)
                    {
                        int i = ((y * ss + sy) * _cw + x * ss + sx) * 4;
                        b += _col[i]; g += _col[i + 1]; r += _col[i + 2]; a += _col[i + 3];
                    }
                int o = (y * width + x) * 4;
                dst[o] = (byte)(b / n); dst[o + 1] = (byte)(g / n); dst[o + 2] = (byte)(r / n); dst[o + 3] = (byte)(a / n);
            }
    }

    static float Edge(float ax, float ay, float bx, float by, float px, float py) =>
        (bx - ax) * (py - ay) - (by - ay) * (px - ax);

    void Tri(in Vtx a, in Vtx b, in Vtx c)
    {
        float area = Edge(a.X, a.Y, b.X, b.Y, c.X, c.Y);
        if (area <= 0.0001f) return;                        // задняя грань или вырожденный треугольник
        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
        int maxX = Math.Min(_cw - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
        int maxY = Math.Min(_ch - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        float inv = 1f / area;
        const float eps = -1e-4f;

        for (int y = minY; y <= maxY; y++)
        {
            float py = y + 0.5f;
            for (int x = minX; x <= maxX; x++)
            {
                float px = x + 0.5f;
                float w0 = Edge(b.X, b.Y, c.X, c.Y, px, py) * inv;
                float w1 = Edge(c.X, c.Y, a.X, a.Y, px, py) * inv;
                float w2 = Edge(a.X, a.Y, b.X, b.Y, px, py) * inv;
                if (w0 < eps || w1 < eps || w2 < eps) continue;

                float iz = w0 * a.Iz + w1 * b.Iz + w2 * c.Iz;
                int idx = y * _cw + x;
                if (iz <= _depth[idx]) continue;

                float u = (w0 * a.Uz + w1 * b.Uz + w2 * c.Uz) / iz;
                float v = (w0 * a.Vz + w1 * b.Vz + w2 * c.Vz) / iz;
                int tx = Math.Clamp((int)(u * _tw), 0, _tw - 1);
                int ty = Math.Clamp((int)(v * _th), 0, _th - 1);
                int ti = (ty * _tw + tx) * 4;
                int ta = _tex[ti + 3];
                if (ta == 0) continue;

                int o = idx * 4;
                if (ta == 255)
                {
                    _col[o] = _tex[ti + 2]; _col[o + 1] = _tex[ti + 1]; _col[o + 2] = _tex[ti]; _col[o + 3] = 255;
                    _depth[idx] = iz;
                }
                else
                {
                    int ia = 255 - ta;   // src-over для предумноженного цвета, глубина не обновляется
                    _col[o] = (byte)((_tex[ti + 2] * ta + _col[o] * 255 * ia / 255 + 127) / 255);
                    _col[o + 1] = (byte)((_tex[ti + 1] * ta + _col[o + 1] * 255 * ia / 255 + 127) / 255);
                    _col[o + 2] = (byte)((_tex[ti] * ta + _col[o + 2] * 255 * ia / 255 + 127) / 255);
                    _col[o + 3] = (byte)(ta + _col[o + 3] * ia / 255);
                }
            }
        }
    }
}
