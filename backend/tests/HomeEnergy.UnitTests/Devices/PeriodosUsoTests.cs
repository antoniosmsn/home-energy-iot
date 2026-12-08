using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.UnitTests.Devices;

/// <summary>Períodos de uso del perfil (XVI-F-3): intervalos válidos, sin superposición; pueden cruzar medianoche.</summary>
public sealed class PeriodosUsoTests
{
    [Theory]
    [InlineData("00:00-24:00", "00:00-24:00")]
    [InlineData("19:00-23:00", "19:00-23:00")]
    [InlineData("12:00-12:15, 18:00-19:00", "12:00-12:15,18:00-19:00")]
    [InlineData("22:00-02:00", "22:00-02:00")]
    public void Periodos_validos_se_normalizan(string texto, string normalizado)
    {
        Assert.True(PeriodosUso.TryParse(texto, out var periodos, out var error), error);
        Assert.Equal(normalizado, periodos!.Texto);
    }

    [Fact]
    public void Un_periodo_que_cruza_medianoche_se_divide_en_dos_segmentos()
    {
        PeriodosUso.TryParse("22:00-02:00", out var p, out _);

        Assert.Equal([(0, 120), (1320, 1440)], p!.Segmentos);
    }

    [Theory]
    [InlineData("")]
    [InlineData("8:00-9:00")]
    [InlineData("08:00-08:00")]
    [InlineData("25:00-26:00")]
    [InlineData("08:00-24:30")]
    [InlineData("08:00-10:00,09:00-11:00")]
    [InlineData("22:00-02:00,01:00-03:00")]
    [InlineData("08:00")]
    [InlineData(",")]
    [InlineData("08:00-10:00,,")]
    [InlineData("٠٨:٠٠-١٠:٠٠")]
    public void Periodos_invalidos_o_superpuestos_se_rechazan(string texto)
    {
        Assert.False(PeriodosUso.TryParse(texto, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}
