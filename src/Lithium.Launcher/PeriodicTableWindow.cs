using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Lithium.Launcher;

/// <summary>
/// Пасхалка: клик по логотипу в боковой панели открывает таблицу Менделеева.
/// Если найти в ней литий (элемент №3, давший имя лаунчеру), он вспыхивает цветом своей пламенной пробы —
/// карминово-красным — и предлагает перекрасить акцент лаунчера в этот цвет.
/// </summary>
public sealed class PeriodicTableWindow : Window
{
    /// <summary>Цвет пламени лития: достаточно светлый, чтобы пройти проверку видимости в AccentTheme.</summary>
    public const string FlameHex = "#FF4D5E";
    const int LithiumZ = 3;

    // ------------------------------------------------------------------ данные

    enum Cat { Alkali, AlkalineEarth, Transition, PostTransition, Metalloid, Nonmetal, Halogen, Noble, Lanthanide, Actinide }

    sealed record El(int Z, string Symbol, string Name, string Mass)
    {
        public Cat Cat => CatOf(Z);

        /// <summary>Клетка в сетке 18 × 10: строки 1–7 — периоды, 9–10 — лантаноиды и актиноиды (вынесены вниз).</summary>
        public (int Row, int Col) Pos => Z switch
        {
            1 => (1, 1),
            2 => (1, 18),
            <= 4 => (2, Z - 2),
            <= 10 => (2, Z + 8),
            <= 12 => (3, Z - 10),
            <= 18 => (3, Z),
            <= 36 => (4, Z - 18),
            <= 54 => (5, Z - 36),
            <= 56 => (6, Z - 54),
            <= 70 => (9, Z - 54),
            <= 86 => (6, Z - 68),
            <= 88 => (7, Z - 86),
            <= 102 => (10, Z - 86),
            _ => (7, Z - 100)
        };

        public int Period => Z switch { <= 2 => 1, <= 10 => 2, <= 18 => 3, <= 36 => 4, <= 54 => 5, <= 86 => 6, _ => 7 };
        public string MassText => Mass.Replace('.', ',');
    }

    static Cat CatOf(int z) => z switch
    {
        1 or 6 or 7 or 8 or 15 or 16 or 34 => Cat.Nonmetal,
        2 or 10 or 18 or 36 or 54 or 86 or 118 => Cat.Noble,
        3 or 11 or 19 or 37 or 55 or 87 => Cat.Alkali,
        4 or 12 or 20 or 38 or 56 or 88 => Cat.AlkalineEarth,
        5 or 14 or 32 or 33 or 51 or 52 => Cat.Metalloid,
        9 or 17 or 35 or 53 or 85 or 117 => Cat.Halogen,
        13 or 31 or 49 or 50 or 81 or 82 or 83 or 84 or 113 or 114 or 115 or 116 => Cat.PostTransition,
        >= 57 and <= 71 => Cat.Lanthanide,
        >= 89 and <= 103 => Cat.Actinide,
        _ => Cat.Transition
    };

    static readonly Dictionary<Cat, (string Title, string Hex)> CatInfo = new()
    {
        [Cat.Alkali] = ("Щелочной металл", "#FF8A6B"),
        [Cat.AlkalineEarth] = ("Щёлочноземельный металл", "#FFB454"),
        [Cat.Transition] = ("Переходный металл", "#6CB6FF"),
        [Cat.PostTransition] = ("Постпереходный металл", "#8FA3BF"),
        [Cat.Metalloid] = ("Полуметалл", "#3DD6C6"),
        [Cat.Nonmetal] = ("Неметалл", "#B4E65C"),
        [Cat.Halogen] = ("Галоген", "#5CE0A8"),
        [Cat.Noble] = ("Благородный газ", "#A78BFA"),
        [Cat.Lanthanide] = ("Лантаноид", "#FF7AB6"),
        [Cat.Actinide] = ("Актиноид", "#D68CFF")
    };

    // Символ | название | атомная масса (в квадратных скобках — массовое число самого устойчивого изотопа)
    static readonly string[] Raw =
    {
        "H|Водород|1.008", "He|Гелий|4.0026", "Li|Литий|6.94", "Be|Бериллий|9.0122", "B|Бор|10.81", "C|Углерод|12.011",
        "N|Азот|14.007", "O|Кислород|15.999", "F|Фтор|18.998", "Ne|Неон|20.180", "Na|Натрий|22.990", "Mg|Магний|24.305",
        "Al|Алюминий|26.982", "Si|Кремний|28.085", "P|Фосфор|30.974", "S|Сера|32.06", "Cl|Хлор|35.45", "Ar|Аргон|39.948",
        "K|Калий|39.098", "Ca|Кальций|40.078", "Sc|Скандий|44.956", "Ti|Титан|47.867", "V|Ванадий|50.942", "Cr|Хром|51.996",
        "Mn|Марганец|54.938", "Fe|Железо|55.845", "Co|Кобальт|58.933", "Ni|Никель|58.693", "Cu|Медь|63.546", "Zn|Цинк|65.38",
        "Ga|Галлий|69.723", "Ge|Германий|72.630", "As|Мышьяк|74.922", "Se|Селен|78.971", "Br|Бром|79.904", "Kr|Криптон|83.798",
        "Rb|Рубидий|85.468", "Sr|Стронций|87.62", "Y|Иттрий|88.906", "Zr|Цирконий|91.224", "Nb|Ниобий|92.906", "Mo|Молибден|95.95",
        "Tc|Технеций|[98]", "Ru|Рутений|101.07", "Rh|Родий|102.91", "Pd|Палладий|106.42", "Ag|Серебро|107.87", "Cd|Кадмий|112.41",
        "In|Индий|114.82", "Sn|Олово|118.71", "Sb|Сурьма|121.76", "Te|Теллур|127.60", "I|Иод|126.90", "Xe|Ксенон|131.29",
        "Cs|Цезий|132.91", "Ba|Барий|137.33", "La|Лантан|138.91", "Ce|Церий|140.12", "Pr|Празеодим|140.91", "Nd|Неодим|144.24",
        "Pm|Прометий|[145]", "Sm|Самарий|150.36", "Eu|Европий|151.96", "Gd|Гадолиний|157.25", "Tb|Тербий|158.93", "Dy|Диспрозий|162.50",
        "Ho|Гольмий|164.93", "Er|Эрбий|167.26", "Tm|Тулий|168.93", "Yb|Иттербий|173.05", "Lu|Лютеций|174.97", "Hf|Гафний|178.49",
        "Ta|Тантал|180.95", "W|Вольфрам|183.84", "Re|Рений|186.21", "Os|Осмий|190.23", "Ir|Иридий|192.22", "Pt|Платина|195.08",
        "Au|Золото|196.97", "Hg|Ртуть|200.59", "Tl|Таллий|204.38", "Pb|Свинец|207.2", "Bi|Висмут|208.98", "Po|Полоний|[209]",
        "At|Астат|[210]", "Rn|Радон|[222]", "Fr|Франций|[223]", "Ra|Радий|[226]", "Ac|Актиний|[227]", "Th|Торий|232.04",
        "Pa|Протактиний|231.04", "U|Уран|238.03", "Np|Нептуний|[237]", "Pu|Плутоний|[244]", "Am|Америций|[243]", "Cm|Кюрий|[247]",
        "Bk|Берклий|[247]", "Cf|Калифорний|[251]", "Es|Эйнштейний|[252]", "Fm|Фермий|[257]", "Md|Менделевий|[258]", "No|Нобелий|[259]",
        "Lr|Лоуренсий|[266]", "Rf|Резерфордий|[267]", "Db|Дубний|[268]", "Sg|Сиборгий|[269]", "Bh|Борий|[270]", "Hs|Хассий|[277]",
        "Mt|Мейтнерий|[278]", "Ds|Дармштадтий|[281]", "Rg|Рентгений|[282]", "Cn|Коперниций|[285]", "Nh|Нихоний|[286]", "Fl|Флеровий|[289]",
        "Mc|Московий|[290]", "Lv|Ливерморий|[293]", "Ts|Теннессин|[294]", "Og|Оганесон|[294]"
    };

    static readonly List<El> Elements = Raw.Select((s, i) =>
    {
        var p = s.Split('|');
        return new El(i + 1, p[0], p[1], p[2]);
    }).ToList();

    // ------------------------------------------------------------------ состояние

    readonly bool _animations;
    readonly Action _onFound;
    readonly Action<string> _applyAccent;
    bool _found;
    int _misses;

    // Палитра приложения (акцент берётся на момент открытия окна)
    readonly IBrush _muted = Res("TextMutedBrush", "#707A89");
    readonly IBrush _secondary = Res("TextSecondaryBrush", "#A4ADBB");
    readonly IBrush _primary = Res("TextPrimaryBrush", "#ECEFF4");
    readonly IBrush _surface = Res("SurfaceBrush", "#12161B");
    readonly IBrush _line = Res("LineBrush", "#1F252D");

    TextBlock _hint = null!, _tileNum = null!, _tileSym = null!, _tileMass = null!, _name = null!, _sub = null!;
    Border _tile = null!, _info = null!, _reward = null!;
    Ellipse _dot = null!;
    Button _paint = null!;
    Canvas _fx = null!;
    Border? _lithiumCell;

    // Искры
    sealed class Ember { public Ellipse Shape = null!; public double X, Y, Vx, Vy, Life, Max, Size; }
    readonly List<Ember> _embers = new();
    readonly Random _rnd = new();
    DispatcherTimer? _timer;
    double _emitLeft;
    Point _origin;
    static readonly Color[] EmberColors =
        { Color.Parse(FlameHex), Color.Parse("#FF8A6B"), Color.Parse("#FFC46B"), Color.Parse("#FFE0A3") };

    // ------------------------------------------------------------------ окно

    public PeriodicTableWindow(bool alreadyFound, bool animations, Action onFound, Action<string> applyAccent)
    {
        _found = alreadyFound;
        _animations = animations;
        _onFound = onFound;
        _applyAccent = applyAccent;

        Title = "Периодическая система";
        Width = 1100; Height = 720; MinWidth = 820; MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#000000"));
        Content = BuildUi();

        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => _timer?.Stop();
    }

    static IBrush Res(string key, string fallback) =>
        Application.Current is { } app && app.TryGetResource(key, app.ActualThemeVariant, out var v) && v is IBrush b
            ? b
            : new SolidColorBrush(Color.Parse(fallback));

    static TextBlock Text(string text, double size, IBrush? fg = null, FontWeight weight = FontWeight.Normal) =>
        new() { Text = text, FontSize = size, FontWeight = weight, Foreground = fg };

    // ------------------------------------------------------------------ интерфейс

    Control BuildUi()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };

        // Заголовок
        var head = new StackPanel { Margin = new Thickness(28, 20, 28, 0), Spacing = 2 };
        head.Children.Add(Text("Периодическая система", 20, _primary, FontWeight.SemiBold));
        _hint = Text(_found
            ? "Литий уже найден — нажмите на него ещё раз, чтобы повторить."
            : "Где-то здесь прячется имя этого лаунчера.", 12, _muted);
        head.Children.Add(_hint);
        root.Children.Add(head);

        // Таблица: 18 столбцов × 10 строк (8-я — зазор между основной частью и f-блоком)
        var grid = new Grid();
        for (int c = 0; c < 18; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(54, GridUnitType.Pixel));
        for (int r = 1; r <= 10; r++) grid.RowDefinitions.Add(new RowDefinition(r == 8 ? 16 : 58, GridUnitType.Pixel));

        foreach (var e in Elements)
        {
            var cell = MakeCell(e);
            var (row, col) = e.Pos;
            Grid.SetRow(cell, row - 1);
            Grid.SetColumn(cell, col - 1);
            grid.Children.Add(cell);
            if (e.Z == LithiumZ) _lithiumCell = cell;
        }

        AddRowLabel(grid, 9, "Лантаноиды");
        AddRowLabel(grid, 10, "Актиноиды");

        // Свободное место в верхней части таблицы занимает карточка элемента (и награда за литий)
        _info = BuildInfoCard();
        _reward = BuildRewardCard();
        foreach (var card in new[] { _info, _reward })
        {
            Grid.SetRow(card, 0); Grid.SetColumn(card, 2);
            Grid.SetColumnSpan(card, 10); Grid.SetRowSpan(card, 3);
            card.Margin = new Thickness(8, 4, 8, 8);
            grid.Children.Add(card);
        }

        if (_found && _lithiumCell != null) Glow(_lithiumCell, soft: true);

        var view = new Viewbox { Stretch = Stretch.Uniform, Margin = new Thickness(20, 12, 20, 8), Child = grid };
        Grid.SetRow(view, 1);
        root.Children.Add(view);

        // Легенда
        var legend = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 0, 24, 18) };
        foreach (var (title, hex) in CatInfo.Values)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 3) };
            item.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.Parse(hex)), VerticalAlignment = VerticalAlignment.Center });
            item.Children.Add(Text(title, 11, _muted));
            legend.Children.Add(item);
        }
        Grid.SetRow(legend, 2);
        root.Children.Add(legend);

        // Слой искр поверх всего окна
        _fx = new Canvas { IsHitTestVisible = false };
        Grid.SetRowSpan(_fx, 3);
        root.Children.Add(_fx);

        return root;
    }

    void AddRowLabel(Grid grid, int row, string text)
    {
        var t = Text(text, 10, _muted);
        t.HorizontalAlignment = HorizontalAlignment.Right;
        t.VerticalAlignment = VerticalAlignment.Center;
        t.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetRow(t, row - 1);
        Grid.SetColumn(t, 0);
        Grid.SetColumnSpan(t, 3);
        grid.Children.Add(t);
    }

    Border MakeCell(El e)
    {
        var color = Color.Parse(CatInfo[e.Cat].Hex);
        var normalBorder = new SolidColorBrush(color, 0.38);
        var hoverBorder = new SolidColorBrush(Colors.White, 0.75);

        var content = new Grid();
        content.Children.Add(new TextBlock
        {
            Text = e.Z.ToString(), FontSize = 9, Foreground = _muted,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5, 3, 0, 0)
        });
        content.Children.Add(new TextBlock
        {
            Text = e.Symbol, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = _primary,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0)
        });

        var cell = new Border
        {
            Margin = new Thickness(1.5),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(color, 0.14),
            BorderBrush = normalBorder,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = content
        };

        cell.PointerEntered += (_, _) => { cell.BorderBrush = hoverBorder; ShowInfo(e); };
        cell.PointerExited += (_, _) => cell.BorderBrush = IsFlaming(cell) ? new SolidColorBrush(Color.Parse(FlameHex)) : normalBorder;
        cell.PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(cell).Properties.IsLeftButtonPressed) Pick(e, cell);
        };
        return cell;
    }

    bool IsFlaming(Border cell) => ReferenceEquals(cell, _lithiumCell) && _found;

    Border BuildInfoCard()
    {
        _tileNum = Text("", 11, _muted);
        _tileNum.HorizontalAlignment = HorizontalAlignment.Left;
        _tileNum.VerticalAlignment = VerticalAlignment.Top;
        _tileNum.Margin = new Thickness(9, 6, 0, 0);

        _tileSym = Text("—", 40, _primary, FontWeight.SemiBold);
        _tileSym.HorizontalAlignment = HorizontalAlignment.Center;
        _tileSym.VerticalAlignment = VerticalAlignment.Center;

        _tileMass = Text("", 11, _muted);
        _tileMass.HorizontalAlignment = HorizontalAlignment.Center;
        _tileMass.VerticalAlignment = VerticalAlignment.Bottom;
        _tileMass.Margin = new Thickness(0, 0, 0, 7);

        var tileGrid = new Grid { Width = 100, Height = 108 };
        tileGrid.Children.Add(_tileNum);
        tileGrid.Children.Add(_tileSym);
        tileGrid.Children.Add(_tileMass);

        _tile = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Background = Brushes.Transparent, BorderBrush = _line, Child = tileGrid, VerticalAlignment = VerticalAlignment.Center
        };

        _name = Text("Таблица элементов", 22, _primary, FontWeight.SemiBold);
        _dot = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        _sub = Text("Наведите курсор на любую клетку", 13, _secondary);

        var subRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        subRow.Children.Add(_dot);
        subRow.Children.Add(_sub);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 6, Margin = new Thickness(18, 0, 0, 0) };
        text.Children.Add(_name);
        text.Children.Add(subRow);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_tile);
        row.Children.Add(text);

        return new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
            Background = _surface, BorderBrush = _line, Padding = new Thickness(18, 12), Child = row
        };
    }

    Border BuildRewardCard()
    {
        var flame = Color.Parse(FlameHex);

        var title = Text("Это он — литий!", 20, new SolidColorBrush(Color.Parse("#FFB3BA")), FontWeight.SemiBold);
        var body = new TextBlock
        {
            FontSize = 12.5, Foreground = _secondary, TextWrapping = TextWrapping.Wrap, LineHeight = 18,
            Text = "Самый лёгкий из металлов: плотность 0,53 г/см³ — легче воды. Назван от греческого «литос», то есть «камень». " +
                   "В пламени горит карминово-красным, а литий-ионные аккумуляторы в 2019 году получили Нобелевскую премию по химии."
        };

        _paint = new Button { Content = "Перекрасить лаунчер в цвет пламени", Padding = new Thickness(14, 7), FontSize = 12 };
        _paint.Classes.Add("primary");
        ToolTip.SetTip(_paint, "Вернуть прежний цвет можно в настройках лаунчера");
        _paint.Click += (_, _) =>
        {
            _applyAccent(FlameHex);
            _paint.Content = "Лаунчер горит";
            _paint.IsEnabled = false;
        };

        var close = new Button { Content = "Закрыть", Padding = new Thickness(14, 7), FontSize = 12 };
        close.Click += (_, _) => { _reward.IsVisible = false; _info.IsVisible = true; };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(_paint);
        buttons.Children.Add(close);

        var stack = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(title);
        stack.Children.Add(body);
        stack.Children.Add(buttons);

        return new Border
        {
            IsVisible = false,
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(flame, 0.08), BorderBrush = new SolidColorBrush(flame, 0.6),
            Padding = new Thickness(20, 10), Child = stack
        };
    }

    // ------------------------------------------------------------------ поведение

    void ShowInfo(El e)
    {
        if (_reward.IsVisible) return;   // пока открыта награда, карточку не трогаем
        var (title, hex) = CatInfo[e.Cat];
        var c = Color.Parse(hex);
        _tile.Background = new SolidColorBrush(c, 0.14);
        _tile.BorderBrush = new SolidColorBrush(c, 0.45);
        _tileNum.Text = e.Z.ToString();
        _tileSym.Text = e.Symbol;
        _tileMass.Text = e.MassText;
        _name.Text = e.Name;
        _dot.Fill = new SolidColorBrush(c);
        _dot.IsVisible = true;
        _sub.Text = $"{title} · период {e.Period}";
    }

    void Pick(El e, Border cell)
    {
        ShowInfo(e);
        if (e.Z == LithiumZ) { Ignite(cell); return; }

        _misses++;
        if (!_found && _misses == 8)
            _hint.Text = "Подсказка: номер и атомная масса нужного элемента написаны на логотипе лаунчера.";
    }

    void Ignite(Border cell)
    {
        Glow(cell, soft: false);
        if (_animations) StartEmbers(cell);

        _info.IsVisible = false;
        _reward.IsVisible = true;
        _hint.Text = "Литий найден.";

        if (!_found)
        {
            _found = true;
            try { _onFound(); } catch { /* пасхалка не должна ронять окно */ }
        }
    }

    static void Glow(Border cell, bool soft)
    {
        var flame = Color.Parse(FlameHex);
        cell.BorderBrush = new SolidColorBrush(flame, soft ? 0.55 : 1);
        cell.Background = new SolidColorBrush(flame, soft ? 0.12 : 0.26);
        cell.BoxShadow = BoxShadows.Parse(soft ? "0 0 12 1 #55FF4D5E" : "0 0 24 4 #A0FF4D5E");
    }

    // ------------------------------------------------------------------ искры

    void StartEmbers(Border cell)
    {
        _origin = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), _fx)
                  ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
        _emitLeft = 2.4;
        if (_timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += (_, _) => Step(0.016);
        }
        _timer.Start();
    }

    void Step(double dt)
    {
        if (_emitLeft > 0)
        {
            _emitLeft -= dt;
            for (int i = 0; i < 2; i++) Spawn();
        }

        for (int i = _embers.Count - 1; i >= 0; i--)
        {
            var e = _embers[i];
            e.Life -= dt;
            if (e.Life <= 0)
            {
                _fx.Children.Remove(e.Shape);
                _embers.RemoveAt(i);
                continue;
            }
            e.X += e.Vx * dt;
            e.Y += e.Vy * dt;
            e.Vx += (_rnd.NextDouble() - 0.5) * 80 * dt;   // дрожание пламени

            double t = e.Life / e.Max;
            double s = e.Size * (0.4 + 0.6 * t);
            e.Shape.Opacity = t;
            e.Shape.Width = s;
            e.Shape.Height = s;
            Canvas.SetLeft(e.Shape, e.X - s / 2);
            Canvas.SetTop(e.Shape, e.Y - s / 2);
        }

        if (_emitLeft <= 0 && _embers.Count == 0) _timer?.Stop();
    }

    void Spawn()
    {
        var life = 0.8 + _rnd.NextDouble() * 0.9;
        var e = new Ember
        {
            Shape = new Ellipse { Fill = new SolidColorBrush(EmberColors[_rnd.Next(EmberColors.Length)]), Width = 0, Height = 0 },
            X = _origin.X + (_rnd.NextDouble() - 0.5) * 30,
            Y = _origin.Y + (_rnd.NextDouble() - 0.5) * 20,
            Vx = (_rnd.NextDouble() - 0.5) * 40,
            Vy = -(50 + _rnd.NextDouble() * 110),
            Life = life, Max = life,
            Size = 3 + _rnd.NextDouble() * 5
        };
        _embers.Add(e);
        _fx.Children.Add(e.Shape);
    }
}
