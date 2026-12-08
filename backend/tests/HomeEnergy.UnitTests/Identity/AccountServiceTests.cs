using HomeEnergy.Modules;
using HomeEnergy.Modules.Audit.Repositories;
using HomeEnergy.Modules.Identity.BusinessLogic;
using HomeEnergy.Modules.Identity.Models;
using HomeEnergy.Modules.Identity.Repositories;
using HomeEnergy.Modules.Identity.Security;
using HomeEnergy.Modules.Identity.Stores;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Identity;

/// <summary>Reglas del inicio de sesión que la API no deja observar (RNF-06, RNF-13).</summary>
public sealed class AccountServiceTests
{
    private readonly FakeRepo _repo = new();
    private readonly FakeBitacora _bitacora = new();
    private readonly ContadorHasher _hasher = new();
    private readonly AccountService _service;

    public AccountServiceTests()
    {
        var users = new UserManager<UsuarioIdentity>(new DapperUserStore(_repo), Options.Create(new IdentityOptions()), _hasher,
            [], [], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(), null!, NullLogger<UserManager<UsuarioIdentity>>.Instance);
        _service = new AccountService(users, _repo, _bitacora, new FakeEmail(), new SinConexiones(), Options.Create(new CuentaOptions()),
            new FakeTimeProvider(), NullLogger<AccountService>.Instance);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Correo_inexistente_verifica_un_hash_ficticio_para_igualar_el_costo()
    {
        var r = await _service.IniciarSesionAsync("nadie@example.com", "una contraseña larga", Ct);

        Assert.IsType<ResultadoLogin.CredencialesInvalidas>(r);
        Assert.Equal(1, _hasher.Verificaciones);
        Assert.Equal(("LOGIN_FALLIDO", (int?)null), Assert.Single(_bitacora.Eventos));
    }

    [Fact]
    public async Task Cuenta_bloqueada_no_verifica_la_contrasena_ni_cuenta_otro_fallo()
    {
        _repo.Usuario = new UsuarioIdentity { UsuarioId = 7, Correo = "ana@example.com", HashContrasena = "$argon2id$x", Bloqueado = true };

        var r = await _service.IniciarSesionAsync("ana@example.com", "una contraseña larga", Ct);

        Assert.IsType<ResultadoLogin.Bloqueada>(r);
        Assert.Equal(0, _hasher.Verificaciones);
        Assert.Equal(0, _repo.Fallos);
    }

    [Fact]
    public async Task Cuenta_deshabilitada_con_contrasena_correcta_no_crea_sesion()
    {
        var hasher = new Argon2idPasswordHasher();
        _repo.Usuario = new UsuarioIdentity { UsuarioId = 7, Correo = "ana@example.com", Activo = false, HashContrasena = hasher.HashPassword(new(), "una contraseña larga") };

        var r = await _service.IniciarSesionAsync("ana@example.com", "una contraseña larga", Ct);

        Assert.IsType<ResultadoLogin.CuentaInactiva>(r);
        Assert.Equal(0, _repo.Sesiones);
    }

    [Fact]
    public async Task Bloqueo_aplicado_mientras_se_verificaba_rechaza_el_inicio_de_sesion()
    {
        var hasher = new Argon2idPasswordHasher();
        _repo.Usuario = new UsuarioIdentity { UsuarioId = 7, Correo = "ana@example.com", HashContrasena = hasher.HashPassword(new(), "una contraseña larga") };
        _repo.ExitoInformaBloqueo = true;

        var r = await _service.IniciarSesionAsync("ana@example.com", "una contraseña larga", Ct);

        Assert.IsType<ResultadoLogin.Bloqueada>(r);
        Assert.Equal(0, _repo.Sesiones);
    }

    private sealed class ContadorHasher : IPasswordHasher<UsuarioIdentity>
    {
        private readonly Argon2idPasswordHasher _real = new();

        public int Verificaciones { get; private set; }

        public string HashPassword(UsuarioIdentity user, string password) => _real.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(UsuarioIdentity user, string hashedPassword, string providedPassword)
        {
            Verificaciones++;
            return _real.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    private sealed class FakeBitacora : IBitacoraRepository
    {
        public List<(string Evento, int? UsuarioId)> Eventos { get; } = [];

        public Task RegistrarAsync(int? usuarioId, string evento, string origen, string? detalle, CancellationToken ct)
        {
            Eventos.Add((evento, usuarioId));
            return Task.CompletedTask;
        }

        public Task<Pagina<EventoBitacora>> ListarAsync(int page, int pageSize, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class SinConexiones : IConexionesTiempoReal
    {
        public void CerrarSesiones(IEnumerable<Guid> sesiones)
        {
        }

        public void CerrarUsuario(int usuarioId)
        {
        }
    }

    private sealed class FakeEmail : IEmailSender
    {
        public Task EnviarAsync(string destinatario, string asunto, string cuerpo, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class FakeRepo : IIdentityRepository
    {
        public UsuarioIdentity? Usuario { get; set; }
        public bool ExitoInformaBloqueo { get; set; }
        public int Fallos { get; private set; }
        public int Sesiones { get; private set; }

        public Task<UsuarioIdentity?> ObtenerPorCorreoAsync(string correo, CancellationToken ct) =>
            Task.FromResult(Usuario is not null && string.Equals(Usuario.Correo, correo.Trim(), StringComparison.OrdinalIgnoreCase) ? Usuario : null);

        public Task<UsuarioIdentity?> ObtenerPorIdAsync(int usuarioId, CancellationToken ct) => Task.FromResult(Usuario?.UsuarioId == usuarioId ? Usuario : null);

        public Task<FalloLogin> RegistrarFalloAsync(int usuarioId, CancellationToken ct)
        {
            Fallos++;
            return Task.FromResult(new FalloLogin((byte)Fallos, null));
        }

        public Task<bool> RegistrarExitoAsync(int usuarioId, CancellationToken ct) => Task.FromResult(ExitoInformaBloqueo);

        public Task<bool> CrearSesionVerificadaAsync(Guid sesionId, int usuarioId, byte[] hashRefresh, string hashContrasena, CancellationToken ct)
        {
            Sesiones++;
            return Task.FromResult(true);
        }

        public Task CrearSesionAsync(Guid sesionId, int usuarioId, byte[] hashRefresh, CancellationToken ct) => throw new NotSupportedException();
        public Task ActualizarAsync(int usuarioId, string nombre, string hashContrasena, string? hashAnterior, CancellationToken ct) => Task.CompletedTask;
        public Task<ResultadoRegistroSp> RegistrarAsync(string nombre, string correo, string hashContrasena, DateTime avisoAceptadoUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<SesionValidada> ValidarSesionAsync(Guid sesionId, bool tocarActividad, CancellationToken ct) => throw new NotSupportedException();
        public Task<SesionRefrescada?> RefrescarSesionAsync(byte[] hashActual, byte[] hashNuevo, CancellationToken ct) => throw new NotSupportedException();
        public Task RevocarSesionAsync(Guid sesionId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> RevocarSesionesUsuarioAsync(int usuarioId, CancellationToken ct) => throw new NotSupportedException();
        public Task CrearTokenRecuperacionAsync(int usuarioId, byte[] hashToken, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> ConsumirTokenRecuperacionAsync(byte[] hashToken, string nuevoHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<int>> EliminarCuentaAsync(int usuarioId, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> AsegurarAdminAsync(string nombre, string correo, string hashContrasena, CancellationToken ct) => throw new NotSupportedException();
    }
}
