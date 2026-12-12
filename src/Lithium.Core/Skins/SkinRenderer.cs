namespace Lithium.Core.Skins;

/// <summary>
/// Программный 3D-рендерер модели игрока Minecraft: текстура накладывается на кубоиды модели,
/// без видеокарты и сторонних библиотек. Результат — BGRA с предумноженной альфой.
/// </summary>
public sealed class SkinRenderer
{
    readonly byte[] _tex;
    readonly int _tw, _th;
    readonly byte[]? _cape;                 // плащ 64×32 (или кратный размер), подготовленный CapeImage.PrepareForRender
    readonly int _cw0, _ch0;
    readonly List<Quad> _base = new(), _overlay = new(), _capeQuads = new();

    struct V3 { public float X, Y, Z; public V3(float x, float y, float z) { X = x; Y = y; Z = z; } }

    // Грань: o — левый верхний угол в текстурных координатах, u — вдоль «вправо», v — вдоль «вниз»
    struct Quad { public V3 O, U, V; public float U0, V0, U1, V1; public bool Cape; public Part Part; }

    /// <summary>Части модели, которые двигаются отдельно (второй слой одежды едет вместе со своей частью).</summary>
    enum Part { Head, Body, RArm, LArm, RLeg, LLeg, Cape }

    struct Vtx { public float X, Y, Iz, Uz, Vz; }

    public SkinRenderer(RawImage preparedSquareSkin, bool slim, RawImage? preparedCape = null)
    {
        _tex = preparedSquareSkin.Rgba;
        _tw = preparedSquareSkin.Width;
        _th = preparedSquareSkin.Height;
        if (preparedCape != null)
        {
            _cape = preparedCape.Rgba;
            _cw0 = preparedCape.Width;
            _ch0 = preparedCape.Height;
            AddCape(_capeQuads);
        }

        int aw = slim ? 3 : 4;
        // тело модели: (минимум, максимум, смещение в текстуре, размеры w/h/d в пикселях)
        AddBox(_base, Part.Head, -4, 24, -4, 4, 32, 4, 0, 0, 8, 8, 8, 0);               // голова
        AddBox(_base, Part.Body, -4, 12, -2, 4, 24, 2, 16, 16, 8, 12, 4, 0);            // тело
        AddBox(_base, Part.RArm, -4 - aw, 12, -2, -4, 24, 2, 40, 16, aw, 12, 4, 0);     // правая рука (слева на экране)
        AddBox(_base, Part.LArm, 4, 12, -2, 4 + aw, 24, 2, 32, 48, aw, 12, 4, 0);       // левая рука
        AddBox(_base, Part.RLeg, -4, 0, -2, 0, 12, 2, 0, 16, 4, 12, 4, 0);              // правая нога
        AddBox(_base, Part.LLeg, 0, 0, -2, 4, 12, 2, 16, 48, 4, 12, 4, 0);              // левая нога
        // второй слой одежды
        AddBox(_overlay, Part.Head, -4, 24, -4, 4, 32, 4, 32, 0, 8, 8, 8, 0.5f);        // шляпа
        AddBox(_overlay, Part.Body, -4, 12, -2, 4, 24, 2, 16, 32, 8, 12, 4, 0.25f);     // куртка
        AddBox(_overlay, Part.RArm, -4 - aw, 12, -2, -4, 24, 2, 40, 32, aw, 12, 4, 0.25f);
        AddBox(_overlay, Part.LArm, 4, 12, -2, 4 + aw, 24, 2, 48, 48, aw, 12, 4, 0.25f);
        AddBox(_overlay, Part.RLeg, -4, 0, -2, 0, 12, 2, 0, 32, 4, 12, 4, 0.25f);
        AddBox(_overlay, Part.LLeg, 0, 0, -2, 4, 12, 2, 0, 48, 4, 12, 4, 0.25f);
    }

    /// <summary>Плащ: коробка 10×16×1 за спиной от плеч вниз, чуть отведённая назад, как в игре. Текстура — левый верхний угол 64×32.</summary>
    static void AddCape(List<Quad> list)
    {
        const float x0 = -5, x1 = 5, y0 = 8, y1 = 24;
        const float z0 = -3.3f, z1 = -2.3f;          // чуть дальше второго слоя куртки (он выступает до −2,25), чтобы грани не слипались
        const float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        float ang = 6f * MathF.PI / 180f, ca = MathF.Cos(ang), sa = MathF.Sin(ang);
        // поворот вокруг верхнего края (ось X на высоте плеч): нижний край уходит назад
        V3 P(V3 p) { float a = p.Y - y1, b = p.Z - z1; return new V3(p.X, y1 + a * ca - b * sa, z1 + b * ca + a * sa); }
        V3 D(V3 v) => new V3(v.X, v.Y * ca - v.Z * sa, v.Z * ca + v.Y * sa);
        void Add(V3 o, V3 u, V3 v, int ru, int rv, int rw, int rh) => list.Add(new Quad
        {
            O = P(o), U = D(u), V = D(v), Cape = true, Part = Part.Cape,
            U0 = ru / 64f, V0 = rv / 32f, U1 = (ru + rw) / 64f, V1 = (rv + rh) / 32f
        });
        Add(new V3(x1, y1, z0), new V3(-dx, 0, 0), new V3(0, -dy, 0), 1, 1, 10, 16);    // снаружи (видна со спины)
        Add(new V3(x0, y1, z1), new V3(dx, 0, 0), new V3(0, -dy, 0), 12, 1, 10, 16);    // изнутри
        Add(new V3(x0, y1, z0), new V3(0, 0, dz), new V3(0, -dy, 0), 0, 1, 1, 16);      // правый край
        Add(new V3(x1, y1, z1), new V3(0, 0, -dz), new V3(0, -dy, 0), 11, 1, 1, 16);    // левый край
        Add(new V3(x0, y1, z0), new V3(dx, 0, 0), new V3(0, 0, dz), 1, 0, 10, 1);       // верх
        Add(new V3(x0, y0, z1), new V3(dx, 0, 0), new V3(0, 0, -dz), 11, 0, 10, 1);     // низ
    }

    void AddBox(List<Quad> list, Part part, float x0, float y0, float z0, float x1, float y1, float z1,
        int tu, int tv, int w, int h, int d, float inflate)
    {
        x0 -= inflate; y0 -= inflate; z0 -= inflate; x1 += inflate; y1 += inflate; z1 += inflate;
        float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        void Add(V3 o, V3 u, V3 v, int ru, int rv, int rw, int rh) => list.Add(new Quad
        {
            O = o, U = u, V = v, Part = part, U0 = ru / 64f, V0 = rv / 64f, U1 = (ru + rw) / 64f, V1 = (rv + rh) / 64f
        });
        Add(new V3(x0, y1, z1), new V3(dx, 0, 0), new V3(0, -dy, 0), tu + d, tv + d, w, h);          // спереди
        Add(new V3(x1, y1, z0), new V3(-dx, 0, 0), new V3(0, -dy, 0), tu + 2 * d + w, tv + d, w, h); // сзади
        Add(new V3(x0, y1, z0), new V3(0, 0, dz), new V3(0, -dy, 0), tu, tv + d, d, h);              // правая сторона
        Add(new V3(x1, y1, z1), new V3(0, 0, -dz), new V3(0, -dy, 0), tu + d + w, tv + d, d, h);     // левая сторона
        Add(new V3(x0, y1, z0), new V3(dx, 0, 0), new V3(0, 0, dz), tu + d, tv, w, d);               // верх
        Add(new V3(x0, y0, z1), new V3(dx, 0, 0), new V3(0, 0, -dz), tu + d + w, tv, w, d);          // низ
    }

    // ------------------------------------------------------------------------------------------ позы

    /// <summary>Поворот и сдвиг: p' = R·p + t.</summary>
    struct Xf
    {
        public float M00, M01, M02, M10, M11, M12, M20, M21, M22, Tx, Ty, Tz;

        public static Xf Identity => new() { M00 = 1, M11 = 1, M22 = 1 };

        public readonly V3 Point(V3 p) => new(
            M00 * p.X + M01 * p.Y + M02 * p.Z + Tx,
            M10 * p.X + M11 * p.Y + M12 * p.Z + Ty,
            M20 * p.X + M21 * p.Y + M22 * p.Z + Tz);

        public readonly V3 Vec(V3 v) => new(
            M00 * v.X + M01 * v.Y + M02 * v.Z,
            M10 * v.X + M11 * v.Y + M12 * v.Z,
            M20 * v.X + M21 * v.Y + M22 * v.Z);

        /// <summary>outer ∘ inner: сначала inner, потом outer.</summary>
        public static Xf Compose(in Xf outer, in Xf inner)
        {
            var t = outer.Point(new V3(inner.Tx, inner.Ty, inner.Tz));
            return new Xf
            {
                M00 = outer.M00 * inner.M00 + outer.M01 * inner.M10 + outer.M02 * inner.M20,
                M01 = outer.M00 * inner.M01 + outer.M01 * inner.M11 + outer.M02 * inner.M21,
                M02 = outer.M00 * inner.M02 + outer.M01 * inner.M12 + outer.M02 * inner.M22,
                M10 = outer.M10 * inner.M00 + outer.M11 * inner.M10 + outer.M12 * inner.M20,
                M11 = outer.M10 * inner.M01 + outer.M11 * inner.M11 + outer.M12 * inner.M21,
                M12 = outer.M10 * inner.M02 + outer.M11 * inner.M12 + outer.M12 * inner.M22,
                M20 = outer.M20 * inner.M00 + outer.M21 * inner.M10 + outer.M22 * inner.M20,
                M21 = outer.M20 * inner.M01 + outer.M21 * inner.M11 + outer.M22 * inner.M21,
                M22 = outer.M20 * inner.M02 + outer.M21 * inner.M12 + outer.M22 * inner.M22,
                Tx = t.X, Ty = t.Y, Tz = t.Z
            };
        }

        /// <summary>
        /// Поворот вокруг точки pivot на углы в градусах (сначала крен вокруг Z, затем наклон вокруг X, затем поворот вокруг Y;
        /// все оси — правая система координат модели) и сдвиг move. Углы — «сырые» математические, без знаковых соглашений позы.
        /// </summary>
        public static Xf Rot(float yawDeg, float pitchDeg, float rollDeg, V3 pivot, V3 move)
        {
            const float d2r = MathF.PI / 180f;
            float cy = MathF.Cos(yawDeg * d2r), sy = MathF.Sin(yawDeg * d2r);
            float cx = MathF.Cos(pitchDeg * d2r), sx = MathF.Sin(pitchDeg * d2r);
            float cz = MathF.Cos(rollDeg * d2r), sz = MathF.Sin(rollDeg * d2r);
            // R = Ry · Rx · Rz
            float a00 = cz, a01 = -sz, a02 = 0;                                  // Rz
            float a10 = sz, a11 = cz, a12 = 0;
            float a20 = 0, a21 = 0, a22 = 1;
            float b00 = a00, b01 = a01, b02 = a02;                               // Rx · Rz
            float b10 = cx * a10 - sx * a20, b11 = cx * a11 - sx * a21, b12 = cx * a12 - sx * a22;
            float b20 = sx * a10 + cx * a20, b21 = sx * a11 + cx * a21, b22 = sx * a12 + cx * a22;
            var r = new Xf                                                       // Ry · (Rx · Rz)
            {
                M00 = cy * b00 + sy * b20, M01 = cy * b01 + sy * b21, M02 = cy * b02 + sy * b22,
                M10 = b10, M11 = b11, M12 = b12,
                M20 = -sy * b00 + cy * b20, M21 = -sy * b01 + cy * b21, M22 = -sy * b02 + cy * b22
            };
            // p' = R·(p − pivot) + pivot + move
            r.Tx = pivot.X + move.X - (r.M00 * pivot.X + r.M01 * pivot.Y + r.M02 * pivot.Z);
            r.Ty = pivot.Y + move.Y - (r.M10 * pivot.X + r.M11 * pivot.Y + r.M12 * pivot.Z);
            r.Tz = pivot.Z + move.Z - (r.M20 * pivot.X + r.M21 * pivot.Y + r.M22 * pivot.Z);
            return r;
        }
    }

    readonly Xf[] _xf = new Xf[7];

    /// <summary>
    /// Превращает позу в преобразование каждой части. Знаки позы (см. <see cref="CharacterPose"/>) переводятся в «сырые» углы здесь:
    /// наклон вперёд — +X-поворот, взмах руки или ноги вперёд — отрицательный (конец конечности уходит в +Z), отведение руки наружу —
    /// +Z-поворот для левой и −Z для правой, наклон корпуса и головы к +X — отрицательный Z-поворот.
    /// </summary>
    void BuildTransforms(in CharacterPose p)
    {
        var root = Xf.Rot(0, 0, 0, default, new V3(0, p.RootY, 0));
        var body = Xf.Rot(p.BodyYaw, p.BodyPitch, -p.BodyRoll, new V3(0, 12, 0), new V3(0, p.BodyY, 0));
        var upper = Xf.Compose(root, body);
        _xf[(int)Part.Body] = upper;
        _xf[(int)Part.Head] = Xf.Compose(upper, Xf.Rot(p.HeadYaw, p.HeadPitch, -p.HeadRoll, new V3(0, 24, 0), default));
        _xf[(int)Part.RArm] = Xf.Compose(upper, Xf.Rot(0, -p.RArmPitch, -p.RArmRoll, new V3(-5, 22, 0), default));
        _xf[(int)Part.LArm] = Xf.Compose(upper, Xf.Rot(0, -p.LArmPitch, p.LArmRoll, new V3(5, 22, 0), default));
        _xf[(int)Part.RLeg] = Xf.Compose(root, Xf.Rot(0, -p.RLegPitch, 0, new V3(-2, 12, 0), default));
        _xf[(int)Part.LLeg] = Xf.Compose(root, Xf.Rot(0, -p.LLegPitch, 0, new V3(2, 12, 0), default));
        float swing = Math.Clamp(p.CapeSwing, -4f, 40f);
        _xf[(int)Part.Cape] = Xf.Compose(upper, Xf.Rot(0, swing, 0, new V3(0, 24, -2.3f), default));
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

    /// <summary>Рисует модель в буфер BGRA (premultiplied) размером width×height. ss — сглаживание (1–3). pose — поза персонажа; null или обычная стойка — как раньше.</summary>
    public void Render(byte[] dst, int width, int height, float yawDeg, float pitchDeg, float zoom = 1f, int ss = 2,
        CharacterPose? pose = null)
    {
        bool posed = pose is { } pp && !pp.IsNeutral(1e-4f);
        if (posed) BuildTransforms(pose!.Value);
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
                var tex = q.Cape ? _cape! : _tex;
                int tw = q.Cape ? _cw0 : _tw, th = q.Cape ? _ch0 : _th;
                V3 o = q.O, qu = q.U, qv = q.V;
                if (posed)
                {
                    ref readonly var xf = ref _xf[(int)q.Part];
                    o = xf.Point(o); qu = xf.Vec(qu); qv = xf.Vec(qv);
                }
                var p00 = o;
                var p10 = new V3(o.X + qu.X, o.Y + qu.Y, o.Z + qu.Z);
                var p01 = new V3(o.X + qv.X, o.Y + qv.Y, o.Z + qv.Z);
                var p11 = new V3(p10.X + qv.X, p10.Y + qv.Y, p10.Z + qv.Z);
                var a = Project(p00, q.U0, q.V0);
                var b = Project(p10, q.U1, q.V0);
                var c = Project(p11, q.U1, q.V1);
                var d = Project(p01, q.U0, q.V1);
                Tri(a, b, c, tex, tw, th);
                Tri(a, c, d, tex, tw, th);
            }
        }
        Draw(_base);      // сначала непрозрачное (и плащ), потом второй слой — полупрозрачность ложится поверх
        Draw(_capeQuads);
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

    void Tri(in Vtx a, in Vtx b, in Vtx c, byte[] tex, int tw, int th)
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
                int tx = Math.Clamp((int)(u * tw), 0, tw - 1);
                int ty = Math.Clamp((int)(v * th), 0, th - 1);
                int ti = (ty * tw + tx) * 4;
                int ta = tex[ti + 3];
                if (ta == 0) continue;

                int o = idx * 4;
                if (ta == 255)
                {
                    _col[o] = tex[ti + 2]; _col[o + 1] = tex[ti + 1]; _col[o + 2] = tex[ti]; _col[o + 3] = 255;
                    _depth[idx] = iz;
                }
                else
                {
                    int ia = 255 - ta;   // src-over для предумноженного цвета, глубина не обновляется
                    _col[o] = (byte)((tex[ti + 2] * ta + _col[o] * 255 * ia / 255 + 127) / 255);
                    _col[o + 1] = (byte)((tex[ti + 1] * ta + _col[o + 1] * 255 * ia / 255 + 127) / 255);
                    _col[o + 2] = (byte)((tex[ti] * ta + _col[o + 2] * 255 * ia / 255 + 127) / 255);
                    _col[o + 3] = (byte)(ta + _col[o + 3] * ia / 255);
                }
            }
        }
    }
}
