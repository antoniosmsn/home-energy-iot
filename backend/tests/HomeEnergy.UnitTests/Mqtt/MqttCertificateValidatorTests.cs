using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HomeEnergy.Integrations.Mqtt;

namespace HomeEnergy.UnitTests.Mqtt;

/// <summary>El backend confía solo en la CA local configurada y nunca desactiva la validación TLS (XVI-E-4).</summary>
public sealed class MqttCertificateValidatorTests
{
    private static X509Certificate2 CrearCa(string nombre)
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest($"CN={nombre}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    private static X509Certificate2 CrearServidor(X509Certificate2 ca, string? eku = "1.3.6.1.5.5.7.3.1")
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest("CN=mqtt", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        req.CertificateExtensions.Add(san.Build());
        if (eku is not null)
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(eku)], false));
        return req.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), [1, 2, 3, 4]);
    }

    [Fact]
    public void Certificado_firmado_por_la_CA_configurada_es_valido()
    {
        using var ca = CrearCa("CA local");
        using var servidor = CrearServidor(ca);

        Assert.True(MqttCertificateValidator.Validate(servidor, SslPolicyErrors.RemoteCertificateChainErrors, ca));
    }

    [Fact]
    public void Certificado_firmado_por_otra_CA_es_rechazado()
    {
        using var ca = CrearCa("CA local");
        using var otra = CrearCa("CA ajena");
        using var servidor = CrearServidor(otra);

        Assert.False(MqttCertificateValidator.Validate(servidor, SslPolicyErrors.RemoteCertificateChainErrors, ca));
    }

    [Fact]
    public void Nombre_que_no_coincide_es_rechazado_aunque_la_cadena_sea_valida()
    {
        using var ca = CrearCa("CA local");
        using var servidor = CrearServidor(ca);

        Assert.False(MqttCertificateValidator.Validate(servidor,
            SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch, ca));
    }

    [Fact]
    public void Sin_certificado_es_rechazado()
    {
        using var ca = CrearCa("CA local");

        Assert.False(MqttCertificateValidator.Validate(null, SslPolicyErrors.RemoteCertificateNotAvailable, ca));
    }

    [Fact]
    public void Certificado_de_la_CA_solo_para_autenticar_clientes_es_rechazado()
    {
        using var ca = CrearCa("CA local");
        using var cliente = CrearServidor(ca, eku: "1.3.6.1.5.5.7.3.2");

        Assert.False(MqttCertificateValidator.Validate(cliente, SslPolicyErrors.RemoteCertificateChainErrors, ca));
    }
}
