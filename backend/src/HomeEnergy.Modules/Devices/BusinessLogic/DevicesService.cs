using System.Globalization;
using HomeEnergy.Modules.Audit.Repositories;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Devices.Repositories;

namespace HomeEnergy.Modules.Devices.BusinessLogic;

public abstract record ResultadoDispositivo
{
    public sealed record Ok(DispositivoDetalle Dispositivo) : ResultadoDispositivo;
    public sealed record Invalido(IReadOnlyDictionary<string, string[]> Errores) : ResultadoDispositivo;
    public sealed record NoEncontrado : ResultadoDispositivo;
    public sealed record Conflicto(long RevisionActual) : ResultadoDispositivo;
    /// <summary>Regla de negocio que impide el cambio (422): <see cref="Codigo"/> es el sufijo del tipo de problema.</summary>
    public sealed record Rechazado(string Codigo, string Mensaje) : ResultadoDispositivo;
}

/// <summary>
/// Gestión de los dispositivos del hogar (CU-02; RF-05 a RF-07). El hogar llega siempre de la identidad autenticada.
/// Cada alta, cambio o baja encola en la misma transacción la operación que la propaga al simulador (RF-32).
/// </summary>
public sealed class DevicesService(IDispositivoRepository dispositivos, ITipoDispositivoRepository tipos, IBitacoraRepository bitacora)
{
    /// <summary>Límite diario (RF-17): aplica desde la siguiente muestra. La validación de rango la hace el contrato de la API.</summary>
    public async Task<ResultadoDispositivo> GuardarLimiteAsync(int hogarId, int usuarioId, int dispositivoId, decimal kWhDiarios, string? fuente, CancellationToken ct)
    {
        if (await dispositivos.GuardarLimiteAsync(hogarId, dispositivoId, kWhDiarios, fuente, ct) != "OK")
            return new ResultadoDispositivo.NoEncontrado();
        await bitacora.RegistrarAsync(usuarioId, "LIMITE_CAMBIADO", "api",
            string.Create(CultureInfo.InvariantCulture, $"DispositivoId={dispositivoId} KWhDiarios={kWhDiarios}"), ct);
        return await Releer(hogarId, dispositivoId, ct);
    }

    /// <summary>Control remoto y apagado automático (RF-24, RF-25; CP-09). El backend es la barrera de autorización.</summary>
    public async Task<ResultadoDispositivo> GuardarControlAsync(int hogarId, int usuarioId, int dispositivoId, bool controlRemoto, bool apagadoAutomatico, CancellationToken ct)
    {
        switch (await dispositivos.GuardarControlAsync(hogarId, dispositivoId, controlRemoto, apagadoAutomatico, ct))
        {
            case "OK":
                await bitacora.RegistrarAsync(usuarioId, "CONTROL_CAMBIADO", "api",
                    $"DispositivoId={dispositivoId} ControlRemoto={(controlRemoto ? 1 : 0)} ApagadoAutomatico={(apagadoAutomatico ? 1 : 0)}", ct);
                return await Releer(hogarId, dispositivoId, ct);
            case "PROTEGIDO":
                return new ResultadoDispositivo.Rechazado("protegido",
                    "Este equipo es de un tipo protegido (refrigeradora, equipo médico, módem/router o alarma/cámaras): el apagado automático no se puede habilitar.");
            case "NO_CONTROLABLE":
                return new ResultadoDispositivo.Rechazado("no-controlable", "Este tipo de equipo no admite control remoto.");
            case "REQUIERE_CONTROL":
                return new ResultadoDispositivo.Rechazado("requiere-control", "Para el apagado automático primero habilite el control remoto.");
            default:
                return new ResultadoDispositivo.NoEncontrado();
        }
    }

    private async Task<ResultadoDispositivo> Releer(int hogarId, int dispositivoId, CancellationToken ct) =>
        await dispositivos.ObtenerAsync(hogarId, dispositivoId, ct) is { } d ? new ResultadoDispositivo.Ok(d) : new ResultadoDispositivo.NoEncontrado();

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

    /// <summary>Escenarios de simulación de un dispositivo (RF-07; XVI-F-3).</summary>
    public static readonly IReadOnlySet<string> Escenarios = new HashSet<string>(["normal", "elevado", "desconectado"]);

    /// <summary>Cambio de perfil y escenario con la revisión vigente (XVI-F-3 PUT /devices/{id}/profile).</summary>
    public async Task<ResultadoDispositivo> ActualizarPerfilAsync(int hogarId, int dispositivoId, long revision, PerfilSolicitado perfil, string escenario, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        perfil = ValidarPerfil(perfil, prefijo: "", errores);
        if (!Escenarios.Contains(escenario))
            errores["escenario"] = ["El escenario debe ser normal, elevado o desconectado."];
        if (errores.Count > 0)
            return new ResultadoDispositivo.Invalido(errores);
        var r = await dispositivos.ActualizarPerfilAsync(hogarId, dispositivoId, revision, perfil, escenario, ct);
        return r.Resultado switch
        {
            "OK" => await dispositivos.ObtenerAsync(hogarId, dispositivoId, ct) is { } d
                ? new ResultadoDispositivo.Ok(d)
                : new ResultadoDispositivo.NoEncontrado(),
            "CONFLICTO" => new ResultadoDispositivo.Conflicto(r.Revision!.Value),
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
            perfil = ValidarPerfil(perfil, prefijo: "perfil.", errores);
        else if (tipo is not null && tipoActual is null && string.IsNullOrWhiteSpace(tipo.PeriodosUso))
            errores["perfil.periodosUso"] = ["Este tipo no tiene un perfil sugerido: indique la potencia y el período de uso."];

        return (s with { Nombre = s.Nombre.Trim(), Habitacion = s.Habitacion.Trim(), Perfil = perfil }, errores);
    }

    /// <summary>Los valores se guardan con dos decimales y no se redondean en silencio; los períodos se normalizan.</summary>
    private static PerfilSolicitado ValidarPerfil(PerfilSolicitado perfil, string prefijo, Dictionary<string, string[]> errores)
    {
        if (decimal.Round(perfil.PotenciaBaseW, 2) != perfil.PotenciaBaseW)
            errores[prefijo + "potenciaBaseW"] = ["La potencia admite como máximo dos decimales."];
        if (decimal.Round(perfil.VariacionPct, 2) != perfil.VariacionPct)
            errores[prefijo + "variacionPct"] = ["La variación admite como máximo dos decimales."];
        if (PeriodosUso.TryParse(perfil.PeriodosUso, out var periodos, out var error))
            return perfil with { PeriodosUso = periodos!.Texto };
        errores[prefijo + "periodosUso"] = [error!];
        return perfil;
    }

    private static ResultadoDispositivo.Invalido TipoInvalido() =>
        new(new Dictionary<string, string[]> { ["tipoId"] = ["El tipo de dispositivo no existe o no está disponible."] });
}
