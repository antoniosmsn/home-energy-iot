using HomeEnergy.Integrations.Mqtt;

namespace HomeEnergy.UnitTests.Mqtt;

/// <summary>Tópicos de órdenes y acuses de XVI-G-4.</summary>
public sealed class CommandTopicTests
{
    [Fact]
    public void Orden_se_publica_en_el_topico_del_hogar_y_dispositivo() =>
        Assert.Equal("energy/v1/devices/command/12/34", Topics.DevicesCommand(12, 34));

    [Fact]
    public void Acuse_de_orden_se_reconoce_y_separa_hogar_y_dispositivo()
    {
        Assert.True(Topics.EsCommandAck("energy/v1/devices/command-ack/12/34", out var hogar, out var dispositivo));
        Assert.Equal(("12", "34"), (hogar, dispositivo));
        Assert.Contains("energy/v1/devices/command-ack/+/+", Topics.Suscripciones);
    }

    [Theory]
    [InlineData("energy/v1/devices/commandack/12/34")]
    [InlineData("energy/v1/devices/command-ack/12")]
    [InlineData("energy/v1/devices/command-ack/12/34/5")]
    [InlineData("energy/v1/devices/command/12/34")]
    public void Otros_topicos_no_son_acuses_de_orden(string topic) =>
        Assert.False(Topics.EsCommandAck(topic, out _, out _));
}
