using HomeEnergy.Modules.Identity.Models;
using HomeEnergy.Modules.Identity.Security;
using Microsoft.AspNetCore.Identity;
using Sodium;

namespace HomeEnergy.UnitTests.Identity;

/// <summary>Hash Argon2id con al menos 19 MiB, 2 iteraciones y 1 hilo (RNF-06).</summary>
public sealed class Argon2idPasswordHasherTests
{
    private readonly Argon2idPasswordHasher _hasher = new();
    private readonly UsuarioIdentity _usuario = new();

    [Fact]
    public void Hash_usa_argon2id_con_los_parametros_minimos_de_RNF06_en_la_cadena_PHC()
    {
        var hash = _hasher.HashPassword(_usuario, "una contraseña larga");

        Assert.StartsWith("$argon2id$v=19$m=19456,t=3,p=1$", hash, StringComparison.Ordinal);
        Assert.DoesNotContain("una contraseña larga", hash, StringComparison.Ordinal);
    }

    [Fact]
    public void Dos_hashes_de_la_misma_contrasena_difieren_por_la_sal()
    {
        Assert.NotEqual(_hasher.HashPassword(_usuario, "una contraseña larga"), _hasher.HashPassword(_usuario, "una contraseña larga"));
    }

    [Fact]
    public void Verifica_la_contrasena_correcta_y_rechaza_la_incorrecta()
    {
        var hash = _hasher.HashPassword(_usuario, "una contraseña larga");

        Assert.Equal(PasswordVerificationResult.Success, _hasher.VerifyHashedPassword(_usuario, hash, "una contraseña larga"));
        Assert.Equal(PasswordVerificationResult.Failed, _hasher.VerifyHashedPassword(_usuario, hash, "otra contraseña larga"));
    }

    [Theory]
    [InlineData("!sin-login")]
    [InlineData("")]
    [InlineData("$argon2i$v=19$m=4096,t=3,p=1$c2FsdA$aGFzaA")]
    public void Un_hash_que_no_es_argon2id_no_verifica(string hash)
    {
        Assert.Equal(PasswordVerificationResult.Failed, _hasher.VerifyHashedPassword(_usuario, hash, "una contraseña larga"));
    }

    [Fact]
    public void Un_hash_argon2id_con_parametros_menores_pide_rehash()
    {
        var debil = PasswordHash.ArgonHashString("una contraseña larga", 3, 8 * 1024 * 1024);

        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, _hasher.VerifyHashedPassword(_usuario, debil, "una contraseña larga"));
    }
}
