using System.Globalization;

namespace DepthClockWin.Core.Clock;

/// <summary>Textos do relógio (F1-12, F3-30): hora em 24 h e data no idioma do sistema.</summary>
public static class ClockText
{
    public static string FormatTime(DateTime time) =>
        time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Linhas da hora: <c>["HH:mm"]</c>, ou <c>["HH", "mm"]</c> no preset empilhado.</summary>
    public static IReadOnlyList<string> FormatTimeLines(DateTime time, bool stacked) =>
        stacked
            ? [time.ToString("HH", CultureInfo.InvariantCulture), time.ToString("mm", CultureInfo.InvariantCulture)]
            : [FormatTime(time)];

    /// <summary>
    /// Data longa sem o ano: dia da semana + o padrão "mês e dia" da cultura
    /// (pt-BR: "terça-feira, 9 de dezembro"; en-US: "Tuesday, December 9").
    /// </summary>
    public static string FormatLongDate(DateTime date, CultureInfo culture)
    {
        var format = culture.DateTimeFormat;
        var dayName = format.GetDayName(date.DayOfWeek);
        var monthDay = date.ToString(format.MonthDayPattern, culture);
        return $"{dayName}, {monthDay}";
    }

    /// <summary>Data no formato do preset (F3-30). Formatos curtos usam os nomes abreviados da cultura.</summary>
    public static string FormatDate(DateTime date, CultureInfo culture, DateStyle style)
    {
        var format = culture.DateTimeFormat;
        var day = date.Day.ToString(CultureInfo.InvariantCulture);
        var weekday = format.GetAbbreviatedDayName(date.DayOfWeek);
        var month = format.GetAbbreviatedMonthName(date.Month);
        return style switch
        {
            DateStyle.WeekdayDayMonth => $"{weekday}, {day} {month}",
            DateStyle.DayMonthWeekday => $"{day} {month} · {weekday}",
            DateStyle.WeekdayDay => $"{weekday} {day}",
            _ => FormatLongDate(date, culture),
        };
    }
}
