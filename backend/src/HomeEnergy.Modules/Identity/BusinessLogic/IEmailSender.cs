namespace HomeEnergy.Modules.Identity.BusinessLogic;

/// <summary>Canal de correo. En el entorno local es un buzón de archivos controlado (RF-03, H-002).</summary>
public interface IEmailSender
{
    Task EnviarAsync(string destinatario, string asunto, string cuerpo, CancellationToken ct);
}
