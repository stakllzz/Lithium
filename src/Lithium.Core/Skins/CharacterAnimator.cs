using System.Diagnostics;

namespace Lithium.Core.Skins;

/// <summary>Что произошло с запросом на анимацию.</summary>
public enum RequestOutcome
{
    /// <summary>Не принят: уже играет, уже ждёт очереди или анимации выключены.</summary>
    Ignored,
    /// <summary>Началась сразу.</summary>
    Started,
    /// <summary>Не перебивает текущую — ждёт её окончания.</summary>
    Queued
}

/// <summary>
/// Управляет анимациями персонажа: решает, какая играет сейчас, плавно переходит между ними
/// и сообщает, когда автоматическое вращение модели надо остановить.
///
/// Правила:
///  • у каждой анимации есть важность (<see cref="AnimationPriority"/>): более важная прерывает менее важную,
///    равная и менее важная ждут своей очереди и не перебивают друг друга;
///  • событие, перебившее менее важное, отменяет и отложенные менее важные реакции — они устарели;
///  • отложенная реакция живёт <see cref="QueueLifetime"/> секунд, потом отбрасывается;
///  • то же самое, что уже играет или ждёт, не добавляется повторно;
///  • «состояния» (ожидание загрузки, второстепенный Idle после бездействия) не очередь, а фон: они играют по кругу,
///    пока длится условие, а любая реакция их временно перекрывает; когда реакция заканчивается, фон возвращается;
///  • когда нет ни реакции, ни состояния, играет основной зацикленный <see cref="CharacterAnimation.Idle"/> (дыхание):
///    это исходная стойка персонажа, поэтому она не считается «анимацией» и не занимает вращение модели.
///
/// Класс не зависит от интерфейса и вызывается из одного потока; время берётся из часов, которые можно подменить в тестах.
/// </summary>
public sealed class CharacterAnimator
{
    static readonly Stopwatch Sw = Stopwatch.StartNew();

    sealed record Track(CharacterAnimation Anim, AnimationPriority Priority, double Start, bool Loop);
    sealed record Pending(CharacterAnimation Anim, AnimationPriority Priority, double Expires);

    readonly Func<double> _clock;
    readonly List<Pending> _queue = new();

    Track? _cur;
    bool _enabled = true, _loading;
    double _lastActivity;
    CharacterPose _pose, _from;
    double _blendStart, _blendDur, _settleUntil, _lastNow;
    int _version;

    public CharacterAnimator(Func<double>? clock = null)
    {
        _clock = clock ?? (() => Sw.Elapsed.TotalSeconds);
        _lastActivity = _clock();
    }

    // ------------------------------------------------------------------------------------ настройки

    /// <summary>Выключено (например, отключены анимации интерфейса): персонаж стоит, запросы игнорируются.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (value) { _lastActivity = _clock(); return; }
            _cur = null;
            _queue.Clear();
            _pose = _from = default;
            _settleUntil = 0;
            _version++;
        }
    }

    /// <summary>Через сколько секунд без действий пользователя начинается Idle.</summary>
    public double IdleAfter { get; set; } = 25;

    /// <summary>Длительность плавного перехода между анимациями, секунды.</summary>
    public double BlendTime { get; set; } = 0.35;

    /// <summary>Переход к срочной реакции короче: ошибка должна быть заметна сразу.</summary>
    public double AlertBlendTime { get; set; } = 0.12;

    /// <summary>Сколько секунд отложенная реакция остаётся актуальной.</summary>
    public double QueueLifetime { get; set; } = 3.0;

    /// <summary>Сколько реакций может ждать очереди.</summary>
    public int MaxQueue { get; set; } = 3;

    // ------------------------------------------------------------------------------------ состояние

    /// <summary>Играющая сейчас анимация (в покое — основной Idle); null — аниматор выключен.</summary>
    public CharacterAnimation? Current => _cur?.Anim;

    public AnimationPriority? CurrentPriority => _cur?.Priority;

    public bool IsLoading => _loading;

    /// <summary>Анимации, ожидающие очереди, в порядке запуска.</summary>
    public IReadOnlyList<CharacterAnimation> Waiting => Ordered().Select(p => p.Anim).ToList();

    /// <summary>
    /// Идёт «настоящая» анимация (реакция, ожидание, второстепенный Idle) или поза ещё возвращается от неё к исходной стойке.
    /// Пока это так, автоматическое вращение модели выключено; оно возвращается, когда персонаж снова просто дышит.
    /// Основной Idle сюда не входит: это обычное состояние персонажа.
    /// </summary>
    public bool IsActive => _enabled && (_cur is { } c && c.Priority > AnimationPriority.Baseline || _lastNow < _settleUntil);

    /// <summary>Текущая поза для рендера.</summary>
    public CharacterPose Pose => _pose;

    /// <summary>Увеличивается каждый раз, когда поза заметно изменилась: по нему видно, что кадр надо перерисовать.</summary>
    public int Version => _version;

    // ------------------------------------------------------------------------------------ события лаунчера

    /// <summary>Успешный вход в аккаунт — приветствие.</summary>
    public RequestOutcome OnAuthenticated() => Request(CharacterAnimation.Wave);

    /// <summary>Нажали «Играть» — радость.</summary>
    public RequestOutcome OnLaunchRequested() => Request(CharacterAnimation.Happy);

    /// <summary>Игра готовится к запуску (скачивание, проверка файлов): персонаж ждёт и осматривается, пока это длится.</summary>
    public void BeginLoading() => _loading = true;

    /// <summary>Подготовка закончилась (успешно, с ошибкой или отменена) — ожидание прекращается.</summary>
    public void EndLoading() => _loading = false;

    /// <summary>Загрузка успешно завершена, игра запущена — радость.</summary>
    public RequestOutcome OnLoadingCompleted() => Request(CharacterAnimation.Happy);

    /// <summary>Игра не запустилась или упала — удивление, важнее всего остального.</summary>
    public RequestOutcome OnLaunchFailed() => Request(CharacterAnimation.Surprised);

    /// <summary>Пользователь кликнул по персонажу — прыжок.</summary>
    public RequestOutcome Poke()
    {
        NotifyActivity();
        return Request(CharacterAnimation.Jump);
    }

    /// <summary>Пользователь что-то делает (двигает мышь, нажимает клавиши): отсчёт бездействия начинается заново, Idle прекращается.</summary>
    public void NotifyActivity() => _lastActivity = _clock();

    // ------------------------------------------------------------------------------------ запросы

    public RequestOutcome Request(CharacterAnimation anim) => Request(anim, CharacterAnimations.DefaultPriority(anim));

    public RequestOutcome Request(CharacterAnimation anim, AnimationPriority priority)
    {
        if (!_enabled) return RequestOutcome.Ignored;
        double now = _clock();
        Purge(now);

        if (_cur?.Anim == anim) return RequestOutcome.Ignored;   // уже играет

        int queued = _queue.FindIndex(p => p.Anim == anim);
        if (queued >= 0)                                          // уже ждёт: только продлеваем срок
        {
            _queue[queued] = _queue[queued] with { Expires = now + QueueLifetime, Priority = (AnimationPriority)Math.Max((int)_queue[queued].Priority, (int)priority) };
            return RequestOutcome.Queued;
        }

        // Свободный аниматор берёт запрос сразу, если в очереди нет равных или более важных (иначе они идут по порядку)
        bool free = _cur == null && (_queue.Count == 0 || priority > _queue.Max(p => p.Priority));
        if (free || (_cur != null && priority > _cur.Priority))
        {
            Start(anim, priority, now);
            _queue.RemoveAll(p => p.Priority < priority);         // более важное событие делает менее важные отложенные ненужными
            return RequestOutcome.Started;
        }

        if (_queue.Count >= Math.Max(1, MaxQueue))
        {
            // Очередь полна: вытесняем самую неважную, если новая важнее её, иначе новая не нужна
            var weakest = _queue.OrderBy(p => p.Priority).ThenBy(p => p.Expires).First();
            if (weakest.Priority >= priority) return RequestOutcome.Ignored;
            _queue.Remove(weakest);
        }
        _queue.Add(new Pending(anim, priority, now + QueueLifetime));
        return RequestOutcome.Queued;
    }

    // ------------------------------------------------------------------------------------ кадр

    /// <summary>Вызывается каждый кадр: продвигает анимации, запускает следующие и считает текущую позу.</summary>
    public void Update()
    {
        double now = _clock();
        if (!_enabled) return;
        _lastNow = now;
        Purge(now);

        // Одноразовая анимация закончилась
        if (_cur is { Loop: false } c && now - c.Start >= CharacterAnimations.Duration(c.Anim)) Stop(now);

        // Фон: ожидание загрузки важнее второстепенного Idle, он включается только после бездействия,
        // а когда нет ни того ни другого — основной Idle
        var wanted = _loading ? CharacterAnimation.LookAround
            : now - _lastActivity >= IdleAfter ? CharacterAnimation.IdleSecondary
            : CharacterAnimation.Idle;
        if (_cur is { Loop: true } l && l.Anim != wanted) Stop(now);

        if (_cur == null)
        {
            if (TakeNext(now) is { } next) Start(next.Anim, next.Priority, now);
            else Start(wanted, CharacterAnimations.DefaultPriority(wanted), now, loop: true);
        }

        var target = _cur == null ? default : CharacterAnimations.Sample(_cur.Anim, now - _cur.Start);
        double k = _blendDur <= 0 ? 1 : Math.Clamp((now - _blendStart) / _blendDur, 0, 1);
        k = k * k * (3 - 2 * k);
        var pose = k >= 1 ? target : CharacterPose.Lerp(_from, target, (float)k);

        if (CharacterPose.MaxDelta(pose, _pose) > 0.001f) _version++;
        _pose = pose;
    }

    // ------------------------------------------------------------------------------------ внутреннее

    void Start(CharacterAnimation anim, AnimationPriority priority, double now, bool loop = false)
    {
        bool wasActive = _cur is { } c && c.Priority > AnimationPriority.Baseline;
        _cur = new Track(anim, priority, now, loop);
        _from = _pose;
        _blendStart = now;
        _blendDur = priority == AnimationPriority.Alert ? AlertBlendTime : BlendTime;
        // Возвращаемся к спокойной стойке: пока поза не пришла в норму, вращение ещё занято
        if (wasActive && priority == AnimationPriority.Baseline) _settleUntil = now + _blendDur;
        _lastNow = now;
    }

    void Stop(double now)
    {
        if (_cur is { } c && c.Priority > AnimationPriority.Baseline) _settleUntil = now + BlendTime;
        _cur = null;
        _from = _pose;
        _blendStart = now;
        _blendDur = BlendTime;
    }

    void Purge(double now) => _queue.RemoveAll(p => p.Expires <= now);

    IEnumerable<Pending> Ordered() => _queue.OrderByDescending(p => p.Priority).ThenBy(p => p.Expires);

    Pending? TakeNext(double now)
    {
        Purge(now);
        var next = Ordered().FirstOrDefault();
        if (next == null) return null;
        _queue.Remove(next);
        return next;
    }
}
