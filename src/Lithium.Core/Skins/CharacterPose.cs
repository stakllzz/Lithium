namespace Lithium.Core.Skins;

/// <summary>
/// Поза персонажа: на сколько повёрнуты и сдвинуты части модели относительно положения стоя.
/// Нулевая поза (<c>default</c>) — обычная стойка, рендерер рисует её как раньше.
///
/// Углы — в градусах, смещения — в «пикселях» модели (рост персонажа — 32).
///   Yaw   &gt; 0 — поворот к +X (вправо от зрителя, смотрящего на персонажа спереди);
///   Pitch &gt; 0 — наклон вперёд / взгляд вниз (у рук и ног — взмах вперёд);
///   Roll  &gt; 0 — наклон к +X (у рук — отведение в сторону от тела).
/// Руки названы по персонажу: правая рука — слева на экране.
/// </summary>
public struct CharacterPose
{
    /// <summary>Подъём всей модели (прыжок).</summary>
    public float RootY;
    /// <summary>Смещение корпуса с головой и руками относительно ног (присед, дыхание).</summary>
    public float BodyY;
    public float BodyYaw, BodyPitch, BodyRoll;
    public float HeadYaw, HeadPitch, HeadRoll;
    public float RArmPitch, RArmRoll, LArmPitch, LArmRoll;
    public float RLegPitch, LLegPitch;
    /// <summary>Дополнительный отлёт плаща назад (градусы к его обычному наклону).</summary>
    public float CapeSwing;

    const int Count = 15;

    void Write(Span<float> d)
    {
        d[0] = RootY; d[1] = BodyY; d[2] = BodyYaw; d[3] = BodyPitch; d[4] = BodyRoll;
        d[5] = HeadYaw; d[6] = HeadPitch; d[7] = HeadRoll;
        d[8] = RArmPitch; d[9] = RArmRoll; d[10] = LArmPitch; d[11] = LArmRoll;
        d[12] = RLegPitch; d[13] = LLegPitch; d[14] = CapeSwing;
    }

    static CharacterPose Read(ReadOnlySpan<float> s) => new()
    {
        RootY = s[0], BodyY = s[1], BodyYaw = s[2], BodyPitch = s[3], BodyRoll = s[4],
        HeadYaw = s[5], HeadPitch = s[6], HeadRoll = s[7],
        RArmPitch = s[8], RArmRoll = s[9], LArmPitch = s[10], LArmRoll = s[11],
        RLegPitch = s[12], LLegPitch = s[13], CapeSwing = s[14]
    };

    /// <summary>Плавное смешивание поз: t = 0 — a, t = 1 — b.</summary>
    public static CharacterPose Lerp(in CharacterPose a, in CharacterPose b, float t)
    {
        Span<float> x = stackalloc float[Count], y = stackalloc float[Count];
        a.Write(x); b.Write(y);
        for (int i = 0; i < Count; i++) x[i] += (y[i] - x[i]) * t;
        return Read(x);
    }

    /// <summary>Наибольшее отличие любой из величин двух поз.</summary>
    public static float MaxDelta(in CharacterPose a, in CharacterPose b)
    {
        Span<float> x = stackalloc float[Count], y = stackalloc float[Count];
        a.Write(x); b.Write(y);
        float m = 0;
        for (int i = 0; i < Count; i++) m = MathF.Max(m, MathF.Abs(x[i] - y[i]));
        return m;
    }

    /// <summary>Персонаж стоит в обычной стойке (с точностью до eps).</summary>
    public readonly bool IsNeutral(float eps = 0.05f) => MaxDelta(this, default) < eps;
}
