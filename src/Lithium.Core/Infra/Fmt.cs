namespace Lithium.Core.Infra;

/// <summary>Форматирование времени и чисел для интерфейса (по-русски).</summary>
public static class Fmt
{
    public static string Duration(long seconds)
    {
        if (seconds <= 0) return "0 мин";
        if (seconds < 60) return "меньше минуты";
        var t = TimeSpan.FromSeconds(seconds);
        int h = (int)t.TotalHours;
        if (h == 0) return $"{t.Minutes} мин";
        return t.Minutes == 0 ? $"{h} ч" : $"{h} ч {t.Minutes} мин";
    }

    public static string Clock(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    public static string Ago(DateTime when)
    {
        var days = (DateTime.Now.Date - when.Date).TotalDays;
        if (days <= 0) return "сегодня";
        if (days < 2) return "вчера";
        if (days < 30) return $"{(int)days} дн. назад";
        return when.ToString("dd.MM.yyyy");
    }

    public static string Plural(long n, string one, string few, string many)
    {
        var a = Math.Abs(n) % 100;
        var b = a % 10;
        if (a is > 10 and < 20) return many;
        if (b == 1) return one;
        if (b is >= 2 and <= 4) return few;
        return many;
    }
}
