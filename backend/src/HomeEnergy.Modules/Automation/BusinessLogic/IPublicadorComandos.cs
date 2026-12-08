namespace HomeEnergy.Modules.Automation.BusinessLogic;

/// <summary>
/// Publica de inmediato un comando ya registrado en el outbox. Si falla, el trabajador lo reintenta en su ciclo; quien
/// lo llama no debe fallar por ello.
/// </summary>
public interface IPublicadorComandos
{
    Task PublicarAsync(Guid comandoId, CancellationToken ct);
}
