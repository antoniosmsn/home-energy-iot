using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Models;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Devices;

/// <summary>Estado del simulador para la salud del sistema (XVI-G-5: simulator/status cada 5 s, retenido, LWT offline).</summary>
public sealed class EstadoSimuladorTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Ahora);

    private static SimulatorStatusMensaje Estado(string estado, DateTime enviado, int instancias = 4) =>
        new(1, Guid.NewGuid(), instancias, 1, estado, enviado);

    [Fact]
    public void Sin_ningun_estado_es_desconocido()
    {
        Assert.Equal(("desconocido", (int?)null), new EstadoSimulador(_time).Describir());
    }

    [Fact]
    public void Estado_online_reciente_esta_disponible_con_sus_instancias()
    {
        var s = new EstadoSimulador(_time);
        s.Actualizar(Estado("online", Ahora.UtcDateTime.AddSeconds(-4)));

        Assert.Equal(("disponible", (int?)4), s.Describir());
    }

    [Fact]
    public void Sin_estado_en_15_s_o_con_LWT_offline_no_esta_disponible()
    {
        var viejo = new EstadoSimulador(_time);
        viejo.Actualizar(Estado("online", Ahora.UtcDateTime.AddSeconds(-16)));
        var offline = new EstadoSimulador(_time);
        offline.Actualizar(Estado("offline", Ahora.UtcDateTime));

        Assert.Equal(("no disponible", (int?)null), viejo.Describir());
        Assert.Equal(("no disponible", (int?)null), offline.Describir());
    }

    [Fact]
    public void Un_online_mas_viejo_que_el_guardado_no_lo_reemplaza()
    {
        var s = new EstadoSimulador(_time);
        s.Actualizar(Estado("online", Ahora.UtcDateTime, instancias: 5));
        s.Actualizar(Estado("online", Ahora.UtcDateTime.AddSeconds(-10), instancias: 1));

        Assert.Equal(("disponible", (int?)5), s.Describir());
    }

    [Fact]
    public void El_LWT_offline_aplica_aunque_su_hora_sea_la_de_la_conexion()
    {
        // El payload del LWT se fija al conectar: llega con una hora anterior al último online.
        var s = new EstadoSimulador(_time);
        s.Actualizar(Estado("online", Ahora.UtcDateTime));
        s.Actualizar(Estado("offline", Ahora.UtcDateTime.AddMinutes(-30)));

        Assert.Equal(("no disponible", (int?)null), s.Describir());
    }
}
