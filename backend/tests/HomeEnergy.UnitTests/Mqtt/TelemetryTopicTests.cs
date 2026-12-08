using HomeEnergy.Integrations.Mqtt;

namespace HomeEnergy.UnitTests.Mqtt;

public sealed class TelemetryTopicTests
{
    [Fact]
    public void TryParse_topic_valido_devuelve_hogar_y_dispositivo()
    {
        Assert.True(TelemetryTopic.TryParse("energy/v1/telemetry/12/345", out var hogar, out var dispositivo));
        Assert.Equal(("12", "345"), (hogar, dispositivo));
    }

    [Theory]
    [InlineData("energy/v1/telemetry/1/2/3")]
    [InlineData("energy/v1/telemetry/1")]
    [InlineData("energy/v2/telemetry/1/2")]
    [InlineData("otro/v1/telemetry/1/2")]
    [InlineData("energy/v1/telemetry//2")]
    [InlineData("")]
    public void TryParse_rechaza_niveles_extra_y_prefijo_distinto(string topic)
    {
        Assert.False(TelemetryTopic.TryParse(topic, out _, out _));
    }

    [Fact]
    public void Filtro_de_suscripcion_es_el_del_contrato()
    {
        Assert.Equal("energy/v1/telemetry/+/+", TelemetryTopic.SubscriptionFilter);
    }
}
