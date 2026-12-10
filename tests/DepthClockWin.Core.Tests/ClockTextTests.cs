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
