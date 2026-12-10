using System.Globalization;

namespace DepthClockWin.Core.Clock;

/// <summary>Textos do relógio (F1-12): hora <c>HH:mm</c> em 24 h e data por extenso no idioma do sistema.</summary>
public static class ClockText
{
    public static string FormatTime(DateTime time) =>
        time.ToString("HH:mm", CultureInfo.InvariantCulture);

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
}
