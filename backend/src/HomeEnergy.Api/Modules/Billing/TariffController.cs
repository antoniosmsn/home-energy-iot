using System.ComponentModel.DataAnnotations;
using System.Globalization;
using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Billing.Models;
using HomeEnergy.Modules.Billing.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Billing;

/// <summary>PUT /tariff (RF-20). La fecha de la tarifa es local (AAAA-MM-DD) y no puede ser futura.</summary>
public sealed class TarifaRequest : IValidatableObject
{
    [Required(ErrorMessage = "Indique el proveedor.")]
    [StringLength(80, MinimumLength = 1, ErrorMessage = "El proveedor admite de 1 a 80 caracteres.")]
    public string Proveedor { get; init; } = "";

    [Range(typeof(decimal), "0.0001", "999999.9999", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true,
        ErrorMessage = "El precio por kWh debe ser mayor que cero.")]
    public decimal PrecioKWh { get; init; }

    [Required(ErrorMessage = "Indique la fuente de la tarifa.")]
    [StringLength(200, ErrorMessage = "La fuente admite como máximo 200 caracteres.")]
    public string Fuente { get; init; } = "";

    [Required(ErrorMessage = "Indique la fecha de la tarifa.")]
    public string FechaTarifa { get; init; } = "";

    public DateOnly? Fecha() =>
        DateOnly.TryParseExact(FechaTarifa, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (decimal.Round(PrecioKWh, 4) != PrecioKWh)
            yield return new ValidationResult("El precio admite como máximo cuatro decimales.", [nameof(PrecioKWh)]);
        if (string.IsNullOrWhiteSpace(Proveedor) && Proveedor.Length > 0)
            yield return new ValidationResult("Indique el proveedor.", [nameof(Proveedor)]);
        if (string.IsNullOrEmpty(FechaTarifa))
            yield break;
        if (Fecha() is not { } fecha)
            yield return new ValidationResult("La fecha debe tener el formato AAAA-MM-DD.", [nameof(FechaTarifa)]);
        else
        {
            var reloj = validationContext.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;
            if (fecha > DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime.AddHours(-6)))
                yield return new ValidationResult("La fecha de la tarifa no puede ser futura.", [nameof(FechaTarifa)]);
        }
    }
}

public sealed record TarifaResponse(string Proveedor, decimal PrecioKWh, string Fuente, string FechaTarifa, DateTime ActualizadoUtc)
{
    public static TarifaResponse De(Tarifa t) =>
        new(t.Proveedor, t.PrecioKWh, t.Fuente, t.FechaTarifa.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime.SpecifyKind(t.ActualizadoUtc, DateTimeKind.Utc));
}

/// <summary>Tarifa eléctrica del hogar (RF-20), base del costo estimado (RF-21).</summary>
[ApiController]
[Route("api/v1/tariff")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class TariffController(ITarifaRepository tarifas, TimeProvider time) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<TarifaResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        await tarifas.ObtenerAsync(User.HogarId(), ct) is { } t ? Ok(TarifaResponse.De(t)) : NoContent();

    [HttpPut]
    [ProducesResponseType<TarifaResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Put(TarifaRequest req, CancellationToken ct)
    {
        var t = await tarifas.GuardarAsync(User.HogarId(), User.UsuarioId(),
            new SolicitudTarifa(req.Proveedor.Trim(), req.PrecioKWh, req.Fuente.Trim(), req.Fecha()!.Value), time.GetUtcNow().UtcDateTime, ct);
        return Ok(TarifaResponse.De(t));
    }
}
