using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Devices.Repositories;

namespace HomeEnergy.Modules.Devices.BusinessLogic;

public abstract record ResultadoDispositivo
{
    public sealed record Ok(DispositivoDetalle Dispositivo) : ResultadoDispositivo;
    public sealed record Invalido(IReadOnlyDictionary<string, string[]> Errores) : ResultadoDispositivo;
    public sealed record NoEncontrado : ResultadoDispositivo;
    public sealed record Conflicto(long RevisionActual) : ResultadoDispositivo;
}

/// <summary>
/// Gestión de los dispositivos del hogar (CU-02; RF-05 a RF-07). El hogar llega siempre de la identidad autenticada.
/// La propagación al simulador (alta, cambio y baja por MQTT) se agrega en el incremento 2.
/// </summary>
public sealed class DevicesService(IDispositivoRepository dispositivos, ITipoDispositivoRepository tipos)
{
    public Task<IReadOnlyList<DispositivoDetalle>> ListarAsync(int hogarId, CancellationToken ct) => dispositivos.ListarAsync(hogarId, ct);

    public Task<DispositivoDetalle?> ObtenerAsync(int hogarId, int dispositivoId, CancellationToken ct) =>
        dispositivos.ObtenerAsync(hogarId, dispositivoId, ct);

    public async Task<ResultadoDispositivo> CrearAsync(int hogarId, SolicitudDispositivo s, CancellationToken ct)
    {
        var (solicitud, errores) = await ValidarAsync(s, tipoActual: null, ct);
        if (errores.Count > 0)
            return new ResultadoDispositivo.Invalido(errores);
        var (resultado, id) = await dispositivos.InsertarAsync(hogarId, solicitud, ct);
        return resultado switch
        {
            "OK" => new ResultadoDispositivo.Ok((await dispositivos.ObtenerAsync(hogarId, id!.Value, ct))!),
            "TIPO_INVALIDO" => TipoInvalido(),
            _ => new ResultadoDispositivo.NoEncontrado(),
        };
    }

    public async Task<ResultadoDispositivo> ActualizarAsync(int hogarId, int dispositivoId, long revision, SolicitudDispositivo s, CancellationToken ct)
    {
        var actual = await dispositivos.ObtenerAsync(hogarId, dispositivoId, ct);
        if (actual is null)
            return new ResultadoDispositivo.NoEncontrado();
        var (solicitud, errores) = await ValidarAsync(s, actual.TipoId, ct);
        if (errores.Count > 0)
            return new ResultadoDispositivo.Invalido(errores);
        var r = await dispositivos.ActualizarAsync(hogarId, dispositivoId, revision, solicitud, ct);
        return r.Resultado switch
        {
            // Una baja concurrente puede ocurrir entre la edición y la lectura.
            "OK" => await dispositivos.ObtenerAsync(hogarId, dispositivoId, ct) is { } d
                ? new ResultadoDispositivo.Ok(d)
                : new ResultadoDispositivo.NoEncontrado(),
            "CONFLICTO" => new ResultadoDispositivo.Conflicto(r.Revision!.Value),
            "TIPO_INVALIDO" => TipoInvalido(),
            _ => new ResultadoDispositivo.NoEncontrado(),
        };
    }

    /// <summary>Baja lógica (RF-06); <c>false</c> si no existe en el hogar.</summary>
    public async Task<bool> EliminarAsync(int hogarId, int dispositivoId, CancellationToken ct) =>
        (await dispositivos.EliminarAsync(hogarId, dispositivoId, ct)).Resultado == "OK";

    private async Task<(SolicitudDispositivo, Dictionary<string, string[]>)> ValidarAsync(SolicitudDispositivo s, int? tipoActual, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var tipo = await tipos.ObtenerAsync(s.TipoId, ct);
        if (tipo is null || (!tipo.Activo && tipo.TipoId != tipoActual))
            errores["tipoId"] = ["El tipo de dispositivo no existe o no está disponible."];

        var perfil = s.Perfil;
        if (perfil is not null)
        {
            // Los valores se guardan con dos decimales; no se redondean en silencio.
            if (decimal.Round(perfil.PotenciaBaseW, 2) != perfil.PotenciaBaseW)
                errores["perfil.potenciaBaseW"] = ["La potencia admite como máximo dos decimales."];
            if (decimal.Round(perfil.VariacionPct, 2) != perfil.VariacionPct)
                errores["perfil.variacionPct"] = ["La variación admite como máximo dos decimales."];
            if (PeriodosUso.TryParse(perfil.PeriodosUso, out var periodos, out var error))
                perfil = perfil with { PeriodosUso = periodos!.Texto };
            else
                errores["perfil.periodosUso"] = [error!];
        }
        else if (tipo is not null && tipoActual is null && string.IsNullOrWhiteSpace(tipo.PeriodosUso))
            errores["perfil.periodosUso"] = ["Este tipo no tiene un perfil sugerido: indique la potencia y el período de uso."];

        return (s with { Nombre = s.Nombre.Trim(), Habitacion = s.Habitacion.Trim(), Perfil = perfil }, errores);
    }

    private static ResultadoDispositivo.Invalido TipoInvalido() =>
        new(new Dictionary<string, string[]> { ["tipoId"] = ["El tipo de dispositivo no existe o no está disponible."] });
}
