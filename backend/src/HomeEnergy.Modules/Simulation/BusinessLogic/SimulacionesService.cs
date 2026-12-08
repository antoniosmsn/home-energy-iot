using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.Modules.Simulation.Repositories;

namespace HomeEnergy.Modules.Simulation.BusinessLogic;

public abstract record ResultadoSimulacion
{
    public sealed record Ok(SesionSimulacion Sesion, IReadOnlyList<DispositivoSesion> Dispositivos) : ResultadoSimulacion;
    public sealed record Invalido(IReadOnlyDictionary<string, string[]> Errores) : ResultadoSimulacion;
    public sealed record NoEncontrada : ResultadoSimulacion;
    public sealed record Conflicto(string Motivo) : ResultadoSimulacion;
}

/// <summary>
/// Demostraciones aceleradas del hogar autenticado (CU-09; RF-35, RNF-16; XVI-F-5). Una sola sesión vigente por hogar,
/// de 1 a 6 dispositivos propios no eliminados, a 1×, 60×, 360× o 1440×. La copia de la configuración no altera el
/// dispositivo base y sus datos nunca se mezclan con el modo normal.
/// </summary>
public sealed class SimulacionesService(ISimulacionRepository simulaciones, INotificadorSimulacion notificador, TimeProvider timeProvider)
{
    public const int MaximoDispositivos = 6;

    private DateTime Ahora => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<ResultadoSimulacion> CrearAsync(int hogarId, IReadOnlyList<int>? dispositivos, int velocidad, DateTime? inicioVirtualUtc, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        if (dispositivos is null || dispositivos.Count is < 1 or > MaximoDispositivos)
            errores["deviceIds"] = [$"Elija de 1 a {MaximoDispositivos} dispositivos."];
        else if (dispositivos.Distinct().Count() != dispositivos.Count)
            errores["deviceIds"] = ["Un dispositivo no puede repetirse."];
        if (!SesionSimulacion.Velocidades.Contains((short)Math.Clamp(velocidad, short.MinValue, short.MaxValue)))
            errores["velocidad"] = ["La velocidad debe ser 1, 60, 360 o 1440."];
        if (inicioVirtualUtc is { } i && (i.Year < 2000 || i.Year > 9998))
            errores["inicioVirtualUtc"] = ["El inicio virtual está fuera de rango."];
        if (errores.Count > 0)
            return new ResultadoSimulacion.Invalido(errores);

        var ahora = Ahora;
        // Sin inicio indicado, la demostración arranca a la medianoche local (UTC−6) del día actual.
        var inicio = inicioVirtualUtc is { } v
            ? DateTime.SpecifyKind(v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v, DateTimeKind.Utc)
            : ahora.AddHours(-6).Date.AddHours(6);
        var id = Guid.NewGuid();
        return await simulaciones.CrearAsync(id, hogarId, dispositivos!, (short)velocidad, inicio, ahora, ct) switch
        {
            "OK" => await DetalleAsync(hogarId, id, ct),
            "ACTIVA_EXISTENTE" => new ResultadoSimulacion.Conflicto("Ya hay una demostración en curso: deténgala antes de iniciar otra."),
            "DISPOSITIVO_INVALIDO" => new ResultadoSimulacion.Invalido(new Dictionary<string, string[]>
            {
                ["deviceIds"] = ["Algún dispositivo no existe, fue eliminado o no pertenece a su hogar."],
            }),
            var r => new ResultadoSimulacion.Invalido(new Dictionary<string, string[]> { ["deviceIds"] = [$"Solicitud rechazada: {r}."] }),
        };
    }

    public Task<ResultadoSimulacion> ObtenerAsync(int hogarId, Guid id, CancellationToken ct) => DetalleAsync(hogarId, id, ct);

    public async Task<ResultadoSimulacion> ActivaAsync(int hogarId, CancellationToken ct) =>
        await simulaciones.ActivaAsync(hogarId, ct) is { } s
            ? new ResultadoSimulacion.Ok(s, await simulaciones.DispositivosAsync(s.Id, ct))
            : new ResultadoSimulacion.NoEncontrada();

    /// <summary>Detiene la sesión (idempotente) y avisa su cierre; Python recibe stop por el outbox.</summary>
    public async Task<ResultadoSimulacion> DetenerAsync(int hogarId, Guid id, CancellationToken ct)
    {
        var ahora = Ahora;
        var r = await simulaciones.DetenerAsync(hogarId, id, ahora, ct);
        if (r == "NO_ENCONTRADA")
            return new ResultadoSimulacion.NoEncontrada();
        var detalle = await DetalleAsync(hogarId, id, ct);
        if (r == "OK" && detalle is ResultadoSimulacion.Ok { Sesion: var s })
            await notificador.EstadoSimulacionAsync(hogarId,
                new EstadoSimulacionEvento(s.Id, s.Estado, s.VelocidadEfectiva, s.InstanteVirtualUtc, s.UltimoTickConfirmado, ahora), ct);
        return detalle;
    }

    /// <summary>Elimina una sesión terminada y todos sus datos. Una vigente → conflicto.</summary>
    public async Task<ResultadoSimulacion?> EliminarAsync(int hogarId, Guid id, CancellationToken ct) =>
        await simulaciones.EliminarAsync(hogarId, id, ct) switch
        {
            "OK" => null,
            "VIGENTE" => new ResultadoSimulacion.Conflicto("La demostración sigue en curso: deténgala antes de eliminarla."),
            _ => new ResultadoSimulacion.NoEncontrada(),
        };

    private async Task<ResultadoSimulacion> DetalleAsync(int hogarId, Guid id, CancellationToken ct) =>
        await simulaciones.ObtenerAsync(hogarId, id, ct) is { } s
            ? new ResultadoSimulacion.Ok(s, await simulaciones.DispositivosAsync(id, ct))
            : new ResultadoSimulacion.NoEncontrada();
}
