-- Datos de desarrollo para el esqueleto (fase 0). Idempotente; solo se aplica con Database:ApplyDevSeed=true.
-- El hash no corresponde a ninguna contraseña; en Development el backend le asigna Seed:DemoPassword al arrancar.
IF NOT EXISTS (SELECT 1 FROM [identity].Usuario WHERE Correo = N'demo@local.test')
BEGIN
    SET IDENTITY_INSERT [identity].Usuario ON;
    INSERT INTO [identity].Usuario (UsuarioId, Correo, Nombre, HashContrasena, AvisoAceptadoUtc)
    VALUES (1, N'demo@local.test', N'Hogar demo', N'!sin-login', SYSUTCDATETIME());
    SET IDENTITY_INSERT [identity].Usuario OFF;
END;

IF NOT EXISTS (SELECT 1 FROM households.Hogar WHERE HogarId = 1)
BEGIN
    SET IDENTITY_INSERT households.Hogar ON;
    INSERT INTO households.Hogar (HogarId, UsuarioId) VALUES (1, 1);
    SET IDENTITY_INSERT households.Hogar OFF;
END;

IF NOT EXISTS (SELECT 1 FROM devices.Dispositivo WHERE DispositivoId = 1)
BEGIN
    SET IDENTITY_INSERT devices.Dispositivo ON;
    INSERT INTO devices.Dispositivo (DispositivoId, HogarId, Nombre, TipoId, Habitacion)
    SELECT 1, 1, N'Refrigeradora', TipoId, N'Cocina' FROM devices.TipoDispositivo WHERE Nombre = N'Refrigeradora';
    SET IDENTITY_INSERT devices.Dispositivo OFF;
END;

IF NOT EXISTS (SELECT 1 FROM devices.PerfilSimulacion WHERE DispositivoId = 1)
    INSERT INTO devices.PerfilSimulacion (DispositivoId, PotenciaBaseW, VariacionPct, PeriodoUso)
    SELECT 1, t.PotenciaBaseW, t.VariacionPct, t.PeriodosUso
    FROM devices.Dispositivo d JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId WHERE d.DispositivoId = 1;
