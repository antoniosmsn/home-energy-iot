using System.ComponentModel.DataAnnotations;

namespace HomeEnergy.Api.Infrastructure;

/// <summary>Valida que un booleano sea <c>true</c> (aceptación del aviso de privacidad, RF-30).</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class DebeSerVerdaderoAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is true;
}
