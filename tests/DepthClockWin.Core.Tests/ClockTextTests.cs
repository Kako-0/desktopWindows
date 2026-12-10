using System.Globalization;
using DepthClockWin.Core.Clock;

namespace DepthClockWin.Core.Tests;

public sealed class ClockTextTests
{
    // Cultura montada à mão: os testes não dependem dos dados de ICU da máquina.
    private static CultureInfo PtBr()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.DateTimeFormat.DayNames =
            ["domingo", "segunda-feira", "terça-feira", "quarta-feira", "quinta-feira", "sexta-feira", "sábado"];
        culture.DateTimeFormat.MonthNames =
        [
            "janeiro", "fevereiro", "março", "abril", "maio", "junho",
            "julho", "agosto", "setembro", "outubro", "novembro", "dezembro", "",
        ];
        culture.DateTimeFormat.MonthGenitiveNames = culture.DateTimeFormat.MonthNames;
        culture.DateTimeFormat.MonthDayPattern = "d 'de' MMMM";
        return culture;
    }

    [Theory]
    [InlineData(0, 0, "00:00")]
    [InlineData(9, 5, "09:05")]
    [InlineData(23, 59, "23:59")]
    public void FormatTime_Usa24hComDoisDigitos(int hour, int minute, string expected) =>
        Assert.Equal(expected, ClockText.FormatTime(new DateTime(2026, 12, 9, hour, minute, 30)));

    [Fact]
    public void FormatLongDate_PtBr_DiaDaSemanaEDiaDeMes()
    {
        Assert.Equal("quarta-feira, 9 de dezembro", ClockText.FormatLongDate(new DateTime(2026, 12, 9), PtBr()));
        Assert.Equal("sexta-feira, 1 de janeiro", ClockText.FormatLongDate(new DateTime(2027, 1, 1), PtBr()));
    }

    [Fact]
    public void FormatLongDate_SegueOPadraoDaCultura()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.DateTimeFormat.MonthDayPattern = "MMMM d";

        Assert.Equal("Wednesday, December 9", ClockText.FormatLongDate(new DateTime(2026, 12, 9), culture));
    }
}

public sealed class ClockTextFormatTests
{
    private static System.Globalization.CultureInfo PtBr()
    {
        var culture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
        var f = culture.DateTimeFormat;
        f.DayNames = ["domingo", "segunda-feira", "terça-feira", "quarta-feira", "quinta-feira", "sexta-feira", "sábado"];
        f.AbbreviatedDayNames = ["dom.", "seg.", "ter.", "qua.", "qui.", "sex.", "sáb."];
        f.MonthNames = ["janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro", ""];
        f.MonthGenitiveNames = f.MonthNames;
        f.AbbreviatedMonthNames = ["jan.", "fev.", "mar.", "abr.", "mai.", "jun.", "jul.", "ago.", "set.", "out.", "nov.", "dez.", ""];
        f.AbbreviatedMonthGenitiveNames = f.AbbreviatedMonthNames;
        f.MonthDayPattern = "d 'de' MMMM";
        return culture;
    }

    [Theory] // F3-30: formatos da tabela de presets (terça, 8/12/2026)
    [InlineData(DateStyle.Long, "terça-feira, 8 de dezembro")]
    [InlineData(DateStyle.WeekdayDayMonth, "ter., 8 dez.")]
    [InlineData(DateStyle.DayMonthWeekday, "8 dez. · ter.")]
    [InlineData(DateStyle.WeekdayDay, "ter. 8")]
    public void FormatDate_FormatosDosPresets(DateStyle style, string expected) =>
        Assert.Equal(expected, ClockText.FormatDate(new DateTime(2026, 12, 8), PtBr(), style));

    [Fact]
    public void FormatTimeLines_EmpilhadoSeparaHoraEMinuto()
    {
        var time = new DateTime(2026, 12, 9, 7, 5, 0);
        Assert.Equal(["07:05"], ClockText.FormatTimeLines(time, stacked: false));
        Assert.Equal(["07", "05"], ClockText.FormatTimeLines(time, stacked: true));
    }
}
