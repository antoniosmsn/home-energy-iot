using System.Globalization;
using System.Text;
using HomeEnergy.Modules.Identity.BusinessLogic;

namespace HomeEnergy.Api.Infrastructure;

/// <summary>
/// Canal de correo controlado del entorno local (RF-03, H-002): cada mensaje es un archivo de texto en el buzón.
/// No se envía nada fuera del equipo.
/// </summary>
public sealed class FileMailboxEmailSender(string carpeta, TimeProvider time) : IEmailSender
{
    public async Task EnviarAsync(string destinatario, string asunto, string cuerpo, CancellationToken ct)
    {
        Directory.CreateDirectory(carpeta);
        var nombre = $"{time.GetUtcNow():yyyyMMdd'T'HHmmssfff}-{Guid.NewGuid():N}.txt";
        var texto = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Para: {destinatario}")
            .AppendLine(CultureInfo.InvariantCulture, $"Asunto: {asunto}")
            .AppendLine(CultureInfo.InvariantCulture, $"Fecha: {time.GetUtcNow():O}")
            .AppendLine()
            .Append(cuerpo)
            .ToString();
        await File.WriteAllTextAsync(Path.Combine(carpeta, nombre), texto, ct);
    }
}
