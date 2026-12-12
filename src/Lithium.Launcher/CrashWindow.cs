using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Lithium.Launcher;

/// <summary>
/// Окно с понятным объяснением, почему игра (или сам лаунчер) упала: заголовок вроде
/// «Ой, Fabric API куда-то делся», что делать, технические подробности под спойлером и кнопки действий.
/// </summary>
public sealed class CrashWindow : Window
{
    readonly CrashReport _report;
    readonly string? _context;

    /// <param name="report">Результат разбора краша.</param>
    /// <param name="context">Подпись внизу, например «Инстанс · код выхода 1» (может быть null).</param>
    /// <param name="onFix">Вызывается по главной кнопке («Открыть моды» и т. п.).</param>
    /// <param name="onLogs">Открыть папку журналов.</param>
    public CrashWindow(CrashReport report, string? context, Action<CrashFix>? onFix, Action? onLogs)
    {
        _report = report;
        _context = context;

        Title = "Lithium · ошибка";
        Width = 580;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 760;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#000000"));
        Content = BuildUi(onFix, onLogs);

        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    static IBrush Res(string key, string fallback) =>
        Application.Current is { } app && app.TryGetResource(key, app.ActualThemeVariant, out var v) && v is IBrush b
            ? b
            : new SolidColorBrush(Color.Parse(fallback));

    Control BuildUi(Action<CrashFix>? onFix, Action? onLogs)
    {
        var danger = Color.Parse("#FF6B74");
        var secondary = Res("TextSecondaryBrush", "#A4ADBB");
        var muted = Res("TextMutedBrush", "#707A89");
        var primary = Res("TextPrimaryBrush", "#ECEFF4");

        // Шапка: значок + заголовок
        var badge = new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(danger, 0.12), BorderBrush = new SolidColorBrush(danger, 0.45),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = "!", FontSize = 22, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(danger),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        var title = new TextBlock
        {
            Text = _report.Title, FontSize = 21, FontWeight = FontWeight.SemiBold, Foreground = primary,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        title.Margin = new Thickness(14, 0, 0, 0);
        Grid.SetColumn(title, 1);
        head.Children.Add(badge);
        head.Children.Add(title);

        var message = new TextBlock
        {
            Text = _report.Message, FontSize = 13.5, LineHeight = 20, Foreground = secondary, TextWrapping = TextWrapping.Wrap
        };

        var stack = new StackPanel { Spacing = 16, Margin = new Thickness(26, 24, 26, 22) };
        stack.Children.Add(head);
        stack.Children.Add(message);

        // Подробности — под спойлером, чтобы не пугать, но были под рукой
        if (!string.IsNullOrWhiteSpace(_report.Details))
        {
            var box = new TextBox
            {
                Text = _report.Details, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("avares://LithiumLauncher/Assets/Fonts/JetBrainsMono#JetBrains Mono,Cascadia Mono,Consolas,monospace"),
                FontSize = 11.5, MaxHeight = 200, Margin = new Thickness(0, 8, 0, 0)
            };
            stack.Children.Add(new Expander
            {
                Header = "Технические подробности",
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = box
            });
        }

        if (!string.IsNullOrWhiteSpace(_context))
            stack.Children.Add(new TextBlock { Text = _context, FontSize = 11.5, Foreground = muted });

        // Кнопки
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };

        if (_report.Fix != CrashFix.None && onFix != null)
        {
            var fix = MakeButton(_report.FixLabel);
            fix.Classes.Add("primary");
            fix.Click += (_, _) => { onFix(_report.Fix); Close(); };
            buttons.Children.Add(fix);
        }

        if (onLogs != null)
        {
            var logs = MakeButton("Журнал");
            logs.Click += (_, _) => onLogs();
            buttons.Children.Add(logs);
        }

        var copy = MakeButton("Скопировать");
        copy.Click += async (_, _) =>
        {
            try
            {
                if (Clipboard is { } cb) await cb.SetTextAsync(BuildCopyText());
                copy.Content = "Скопировано";
            }
            catch (Exception e) { Log.Warn("Буфер обмена: " + e.Message); }
        };
        buttons.Children.Add(copy);

        var close = MakeButton("Закрыть");
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);

        stack.Children.Add(buttons);
        return stack;
    }

    static Button MakeButton(string text) => new() { Content = text, Padding = new Thickness(16, 8), FontSize = 12.5 };

    string BuildCopyText()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(_report.Title).AppendLine(_report.Message);
        if (!string.IsNullOrWhiteSpace(_context)) sb.AppendLine().AppendLine(_context);
        sb.AppendLine($"Причина: {_report.Kind}");
        if (!string.IsNullOrWhiteSpace(_report.Details)) sb.AppendLine().AppendLine(_report.Details);
        return sb.ToString();
    }
}
