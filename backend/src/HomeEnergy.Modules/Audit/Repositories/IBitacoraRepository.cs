namespace HomeEnergy.Modules.Audit.Repositories;

public sealed record EventoBitacora(long BitacoraId, DateTime InstanteUtc, string Evento, string Origen, int? UsuarioId, string? Detalle);

/// <summary>Bitácora de auditoría (RNF-13): evento, origen e instante UTC, sin correos ni contraseñas.</summary>
public interface IBitacoraRepository
{
    Task RegistrarAsync(int? usuarioId, string evento, string origen, string? detalle, CancellationToken ct);
    Task<Pagina<EventoBitacora>> ListarAsync(int page, int pageSize, CancellationToken ct);
}
