using HomeEnergy.Modules.Identity.Security;

namespace HomeEnergy.UnitTests.Identity;

/// <summary>Secreto de refresco derivado del anterior: los reintentos de una misma rotación reciben el mismo (RNF-05).</summary>
public sealed class SecretosTests
{
    private static readonly byte[] Clave = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    [Fact]
    public void Derivar_es_determinista_con_la_misma_clave_y_el_mismo_secreto()
    {
        var (nuevo, hash) = Secretos.Derivar("secreto-anterior", Clave);
        var (otraVez, hashOtraVez) = Secretos.Derivar("secreto-anterior", Clave);

        Assert.Equal(nuevo, otraVez);
        Assert.Equal(hash, hashOtraVez);
        Assert.Equal(Secretos.Hash(nuevo), hash);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", nuevo);
    }

    [Fact]
    public void Derivar_cambia_con_otro_secreto_o_sin_la_clave_del_servidor()
    {
        var (nuevo, _) = Secretos.Derivar("secreto-anterior", Clave);

        Assert.NotEqual(nuevo, Secretos.Derivar("otro-secreto", Clave).Token);
        Assert.NotEqual(nuevo, Secretos.Derivar("secreto-anterior", new byte[32]).Token);
        Assert.NotEqual("secreto-anterior", nuevo);
    }
}
