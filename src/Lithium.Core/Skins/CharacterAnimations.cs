namespace Lithium.Core.Skins;

/// <summary>Анимации персонажа на главном экране.</summary>
public enum CharacterAnimation
{
    /// <summary>Основной Idle: спокойное дыхание, едва заметные движения головы и рук. Зациклен и играет всегда, когда ничего другого нет.</summary>
    Idle,
    /// <summary>Второстепенный Idle после долгого бездействия: заметное покачивание и движение головы. Зациклен.</summary>
    IdleSecondary,
    /// <summary>Приветствие рукой.</summary>
    Wave,
    /// <summary>Небольшой прыжок.</summary>
    Jump,
    /// <summary>Осмотр по сторонам. Зациклена, пока длится ожидание.</summary>
    LookAround,
    /// <summary>Радостная реакция: подпрыгивания, руки вверх.</summary>
    Happy,
    /// <summary>Удивление: отскок назад, поднятые руки.</summary>
    Surprised
}

/// <summary>
/// Важность анимации: более важная прерывает менее важную, равные и менее важные не прерывают, а ждут очереди.
/// </summary>
public enum AnimationPriority
{
    /// <summary>Исходное состояние персонажа (основной Idle): играет, пока нет ничего другого.</summary>
    Baseline = 0,
    /// <summary>Фоновое поведение (второстепенный Idle после долгого бездействия).</summary>
    Ambient = 1,
    /// <summary>Состояние, которое длится, пока выполняется действие (ожидание загрузки).</summary>
    State = 2,
    /// <summary>Короткая реакция на событие (приветствие, радость, прыжок).</summary>
    Reaction = 3,
    /// <summary>Срочная реакция, перебивающая всё остальное (ошибка).</summary>
    Alert = 4
}

/// <summary>Описание анимаций: длительность, важность и сама поза в любой момент времени.</summary>
public static class CharacterAnimations
{
    public static double Duration(CharacterAnimation a) => a switch
    {
        CharacterAnimation.Idle => 4.0,
        CharacterAnimation.IdleSecondary => 8.0,
        CharacterAnimation.LookAround => 5.0,
        CharacterAnimation.Wave => 2.6,
        CharacterAnimation.Jump => 0.95,
        CharacterAnimation.Happy => 2.0,
        _ => 1.8   // Surprised
    };

    public static AnimationPriority DefaultPriority(CharacterAnimation a) => a switch
    {
        CharacterAnimation.Idle => AnimationPriority.Baseline,
        CharacterAnimation.IdleSecondary => AnimationPriority.Ambient,
        CharacterAnimation.LookAround => AnimationPriority.State,
        CharacterAnimation.Surprised => AnimationPriority.Alert,
        _ => AnimationPriority.Reaction
    };

    /// <summary>Анимации, которые можно крутить по кругу: начало и конец у них совпадают.</summary>
    public static bool CanLoop(CharacterAnimation a) => a is CharacterAnimation.Idle or CharacterAnimation.IdleSecondary or CharacterAnimation.LookAround;

    /// <summary>
    /// Поза через t секунд после старта. У зацикленных анимаций время берётся по кругу,
    /// у остальных после конца остаётся обычная стойка.
    /// </summary>
    public static CharacterPose Sample(CharacterAnimation a, double t)
    {
        double d = Duration(a);
        if (CanLoop(a)) t = ((t % d) + d) % d;
        else if (t < 0 || t > d) return default;
        return a switch
        {
            CharacterAnimation.Idle => Idle(t),
            CharacterAnimation.IdleSecondary => IdleSecondary(t),
            CharacterAnimation.LookAround => LookAround(t),
            CharacterAnimation.Wave => Wave(t),
            CharacterAnimation.Jump => Jump(t),
            CharacterAnimation.Happy => Happy(t),
            _ => Surprised(t)
        };
    }

    // ------------------------------------------------------------------------------------ помощники

    const double Tau = 2 * Math.PI;

    /// <summary>Плавная ступенька 0→1 (кубическая): без рывков в начале и в конце.</summary>
    static double S(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    static double Rise(double t, double a, double b) => S((t - a) / (b - a));

    /// <summary>Огибающая: нарастает на [a,b], держится, спадает на [c,d].</summary>
    static double Env(double t, double a, double b, double c, double d) => Rise(t, a, b) * (1 - Rise(t, c, d));

    /// <summary>Значение между ключевыми точками (время, величина) со сглаживанием на каждом отрезке.</summary>
    static double Keys(double t, (double T, double V)[] k)
    {
        if (t <= k[0].T) return k[0].V;
        for (int i = 1; i < k.Length; i++)
            if (t <= k[i].T) return k[i - 1].V + (k[i].V - k[i - 1].V) * S((t - k[i - 1].T) / (k[i].T - k[i - 1].T));
        return k[^1].V;
    }

    static float F(double v) => (float)v;

    // ------------------------------------------------------------------------------------ анимации

    /// <summary>
    /// Основной Idle, период 4 с: ровное дыхание, лёгкий перенос веса, голова чуть качается и поворачивается.
    /// Амплитуды маленькие — это просто «живая» стойка, а не действие.
    /// </summary>
    static CharacterPose Idle(double t)
    {
        double w = Tau / 4, breath = Math.Sin(w * t);
        return new CharacterPose
        {
            BodyY = F(0.12 * breath),
            BodyPitch = F(0.6 * breath),
            BodyRoll = F(0.9 * Math.Sin(w * t + 0.6)),
            HeadPitch = F(-1.4 * breath + 0.8 * Math.Sin(2 * w * t + 1.0)),
            HeadYaw = F(3.0 * Math.Sin(w * t + 0.9)),
            HeadRoll = F(1.0 * Math.Sin(w * t + 2.0)),
            RArmRoll = F(1.8 + 1.2 * breath),
            LArmRoll = F(1.8 + 1.2 * breath),
            RArmPitch = F(1.2 * Math.Sin(w * t + 0.4)),
            LArmPitch = F(-1.2 * Math.Sin(w * t + 0.4)),
            CapeSwing = F(1.0 + 0.8 * breath)
        };
    }

    /// <summary>Второстепенный Idle, период 8 с; все частоты кратны ему, поэтому цикл замыкается без скачка.</summary>
    static CharacterPose IdleSecondary(double t)
    {
        double w = Tau / 8, breath = Math.Sin(2 * w * t);
        return new CharacterPose
        {
            BodyY = F(0.12 * breath),
            BodyPitch = F(0.8 * breath),
            BodyRoll = F(1.6 * Math.Sin(w * t)),
            BodyYaw = F(3 * Math.Sin(w * t + 1.0)),
            HeadYaw = F(14 * Math.Sin(w * t + 0.3) + 6 * Math.Sin(3 * w * t + 0.7)),
            HeadPitch = F(3.5 * Math.Sin(2 * w * t + 1.2)),
            HeadRoll = F(2 * Math.Sin(w * t + 2.0)),
            RArmPitch = F(2.5 * Math.Sin(2 * w * t + 0.5)),
            LArmPitch = F(-2.5 * Math.Sin(2 * w * t + 0.5)),
            RArmRoll = F(1.5 + 1.0 * breath),
            LArmRoll = F(1.5 + 1.0 * breath),
            CapeSwing = F(1.5 + 1.5 * Math.Sin(2 * w * t + 1.0))
        };
    }

    static readonly (double, double)[] LookYaw =
        { (0, 0), (0.7, -36), (1.4, -36), (2.6, 34), (3.3, 34), (4.2, 0), (5, 0) };
    static readonly (double, double)[] LookPitch =
        { (0, 0), (0.7, -4), (1.4, 3), (2.6, -3), (3.3, 4), (4.2, 0), (5, 0) };

    static CharacterPose LookAround(double t)
    {
        double yaw = Keys(t, LookYaw), pitch = Keys(t, LookPitch);
        return new CharacterPose
        {
            HeadYaw = F(yaw),
            HeadPitch = F(pitch),
            HeadRoll = F(0.10 * yaw),
            BodyYaw = F(0.25 * yaw),
            BodyRoll = F(-0.05 * yaw),
            BodyY = F(0.1 * Math.Sin(Tau * t / 2.5)),
            RArmPitch = F(0.12 * yaw),
            LArmPitch = F(-0.12 * yaw),
            CapeSwing = F(1.5 + 0.05 * Math.Abs(yaw))
        };
    }

    static CharacterPose Wave(double t)
    {
        double up = Env(t, 0, 0.8, 2.0, 2.6);
        double osc = Env(t, 0.8, 1.05, 1.95, 2.2) * Math.Sin(Tau * 3 * (t - 0.8));
        return new CharacterPose
        {
            RArmRoll = F(138 * up + 17 * osc),
            RArmPitch = F(12 * up),
            LArmPitch = F(3 * up * Math.Sin(Tau * 1.2 * t)),
            LArmRoll = F(3 * up),
            HeadRoll = F(7 * up),
            HeadPitch = F(-4 * up),
            BodyRoll = F(2.5 * up),
            CapeSwing = F(2 * up + 2 * osc)
        };
    }

    static CharacterPose Jump(double t)
    {
        const double crouch = 0.20, air = 0.45, land = 0.30;   // сумма — 0,95 с
        var p = new CharacterPose();
        if (t < crouch)
        {
            double k = S(t / crouch);
            p.BodyY = F(-1.0 * k);
            p.BodyPitch = F(7 * k);
            p.HeadPitch = F(6 * k);
            p.RArmPitch = p.LArmPitch = F(-28 * k);
        }
        else if (t < crouch + air)
        {
            double u = (t - crouch) / air;
            double fly = S(u / 0.3) * (1 - S((u - 0.7) / 0.3));       // ноги и поза «в воздухе»
            p.RootY = F(3.0 * 4 * u * (1 - u));                        // парабола: высота 3 из 32 — в кадре остаётся запас над головой
            p.BodyY = F(-1.0 * (1 - S(u / 0.25)));                     // присед отпускает
            p.BodyPitch = F(7 * (1 - S(u / 0.3)));
            p.HeadPitch = F(6 * (1 - S(u / 0.3)) - 8 * fly);
            double arms = -28 + 103 * S(u / 0.55) - 35 * S((u - 0.6) / 0.4);
            p.RArmPitch = p.LArmPitch = F(arms);
            p.RArmRoll = p.LArmRoll = F(25 * Math.Sin(Math.PI * u));
            p.RLegPitch = F(16 * fly);
            p.LLegPitch = F(-16 * fly);
            p.CapeSwing = F(28 * Math.Sin(Math.PI * u));
        }
        else
        {
            double v = (t - crouch - air) / land, k = Math.Sin(Math.PI * v);
            p.BodyY = F(-0.9 * k);
            p.BodyPitch = F(5 * k);
            p.HeadPitch = F(4 * k);
            p.RArmPitch = p.LArmPitch = F(40 * (1 - S(v)));
            p.CapeSwing = F(8 * k);
        }
        return p;
    }

    static CharacterPose Happy(double t)
    {
        double e = Env(t, 0, 0.4, 1.6, 2.0);
        double hop = Math.Max(0, Math.Sin(Tau * 1.5 * t)) * e;       // три подпрыгивания
        double step = Math.Sin(Tau * 1.5 * t) * e;
        double flap = Math.Sin(Tau * 3 * t) * e;
        double arm = 118 * e + 14 * flap;
        return new CharacterPose
        {
            RootY = F(1.4 * hop),
            RArmRoll = F(arm), LArmRoll = F(arm),
            RArmPitch = F(8 * e), LArmPitch = F(8 * e),
            RLegPitch = F(12 * step), LLegPitch = F(-12 * step),
            HeadPitch = F(-7 * e),
            HeadRoll = F(5 * step),
            HeadYaw = F(8 * Math.Sin(Tau * 0.75 * t) * e),
            BodyRoll = F(3 * Math.Cos(Tau * 1.5 * t) * e),
            BodyYaw = F(6 * Math.Sin(Tau * 0.75 * t) * e),
            CapeSwing = F(3 * e + 12 * hop)
        };
    }

    static CharacterPose Surprised(double t)
    {
        double e = Env(t, 0, 0.12, 1.2, 1.8);
        double pop = Math.Sin(Math.PI * Math.Clamp(t / 0.4, 0, 1));
        double shake = Math.Sin(Tau * 4 * t) * Env(t, 0.4, 0.55, 1.0, 1.3);
        double tremble = 2.2 * Math.Sin(Tau * 13 * t) * e;
        return new CharacterPose
        {
            RootY = F(1.0 * pop),
            BodyPitch = F(-11 * e),
            HeadPitch = F(-16 * e),
            HeadYaw = F(7 * shake),
            RArmPitch = F(38 * e + tremble), LArmPitch = F(38 * e - tremble),
            RArmRoll = F(38 * e), LArmRoll = F(38 * e),
            RLegPitch = F(7 * e), LLegPitch = F(-4 * e),
            CapeSwing = F(14 * pop + 4 * e)
        };
    }
}
