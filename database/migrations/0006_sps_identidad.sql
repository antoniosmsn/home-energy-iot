-- Incremento 1: SPs de identidad (RF-01 a RF-04, RF-29, RF-30; RNF-06, RNF-10, RNF-13; CU-01, CU-02, CU-14, CU-17).
-- Las reglas de concurrencia (correo único, bloqueo al quinto fallo, rotación del refresh, token de un solo uso)
-- se resuelven aquí con una sola sentencia o una transacción, para que no dependan del número de instancias del backend.
-- Todos los instantes usan el reloj de SQL Server (SYSUTCDATETIME).

-- Registro atómico de cuenta + hogar + aceptación del aviso de privacidad (RNF-10, CP-01).
CREATE OR ALTER PROCEDURE [identity].PRC_CUENTA_REGISTRAR
    @Nombre           nvarchar(100),
    @Correo           nvarchar(254),
    @HashContrasena   nvarchar(255),
    @AvisoAceptadoUtc datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @UsuarioId int, @HogarId int;
    BEGIN TRY
        BEGIN TRANSACTION;
        INSERT INTO [identity].Usuario (Correo, Nombre, HashContrasena, AvisoAceptadoUtc)
        VALUES (LTRIM(RTRIM(@Correo)), @Nombre, @HashContrasena, @AvisoAceptadoUtc);
        SET @UsuarioId = SCOPE_IDENTITY();

        INSERT INTO households.Hogar (UsuarioId) VALUES (@UsuarioId);
        SET @HogarId = SCOPE_IDENTITY();

        INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen) VALUES (@UsuarioId, N'CUENTA_REGISTRADA', N'api');
        COMMIT TRANSACTION;

        SELECT CAST('OK' AS varchar(20)) AS Resultado, @UsuarioId AS UsuarioId, @HogarId AS HogarId;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        IF ERROR_NUMBER() IN (2627, 2601) AND ERROR_MESSAGE() LIKE '%UX_Usuario_CorreoNormalizado%'
        BEGIN
            SELECT CAST('CORREO_DUPLICADO' AS varchar(20)) AS Resultado, CAST(NULL AS int) AS UsuarioId, CAST(NULL AS int) AS HogarId;
            RETURN;
        END;
        THROW;
    END CATCH
END
GO

-- Datos de la cuenta para el inicio de sesión. Las cinco primeras columnas tienen un orden fijo.
-- Bloqueado se evalúa con el reloj de SQL Server.
CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_GET_BY_CORREO
    @Correo nvarchar(254)
AS
BEGIN
    SET NOCOUNT ON;
    SELECT u.UsuarioId, u.Correo, u.Rol, u.Activo, h.HogarId,
           u.Nombre, u.HashContrasena, u.IntentosFallidos, u.BloqueoHastaUtc,
           CAST(CASE WHEN u.BloqueoHastaUtc > SYSUTCDATETIME() THEN 1 ELSE 0 END AS bit) AS Bloqueado
    FROM [identity].Usuario u
    LEFT JOIN households.Hogar h ON h.UsuarioId = u.UsuarioId
    WHERE u.CorreoNormalizado = UPPER(LTRIM(RTRIM(@Correo)));
END
GO

CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_GET_BY_ID
    @UsuarioId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT u.UsuarioId, u.Correo, u.Rol, u.Activo, h.HogarId,
           u.Nombre, u.HashContrasena, u.IntentosFallidos, u.BloqueoHastaUtc,
           CAST(CASE WHEN u.BloqueoHastaUtc > SYSUTCDATETIME() THEN 1 ELSE 0 END AS bit) AS Bloqueado
    FROM [identity].Usuario u
    LEFT JOIN households.Hogar h ON h.UsuarioId = u.UsuarioId
    WHERE u.UsuarioId = @UsuarioId;
END
GO

-- Un fallo de contraseña. Al quinto consecutivo bloquea 15 minutos y reinicia el contador (RF-02, RNF-06).
-- Una sola sentencia UPDATE: los fallos concurrentes se serializan por el bloqueo de la fila.
CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_REGISTRAR_FALLO
    @UsuarioId int
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    DECLARE @r TABLE (IntentosFallidos tinyint, BloqueoHastaUtc datetime2(3) NULL, Bloquea bit);

    -- Durante un bloqueo vigente los fallos no cuentan ni lo prolongan.
    UPDATE [identity].Usuario
    SET IntentosFallidos = CASE WHEN BloqueoHastaUtc > @ahora THEN IntentosFallidos
                                WHEN IntentosFallidos + 1 >= 5 THEN 0 ELSE IntentosFallidos + 1 END,
        BloqueoHastaUtc  = CASE WHEN BloqueoHastaUtc > @ahora THEN BloqueoHastaUtc
                                WHEN IntentosFallidos + 1 >= 5 THEN DATEADD(minute, 15, @ahora)
                                ELSE NULL END
    OUTPUT inserted.IntentosFallidos, inserted.BloqueoHastaUtc,
           CASE WHEN deleted.BloqueoHastaUtc > @ahora THEN 0 WHEN deleted.IntentosFallidos + 1 >= 5 THEN 1 ELSE 0 END
    INTO @r
    WHERE UsuarioId = @UsuarioId;

    IF EXISTS (SELECT 1 FROM @r WHERE Bloquea = 1)
        INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen) VALUES (@UsuarioId, N'CUENTA_BLOQUEADA', N'api');

    SELECT IntentosFallidos, BloqueoHastaUtc FROM @r;
END
GO

-- Contraseña correcta: reinicia el contador solo si no hay un bloqueo vigente. Devuelve Bloqueado = 1 cuando otro
-- intento bloqueó la cuenta mientras se verificaba la contraseña; en ese caso el inicio de sesión se rechaza.
CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_REGISTRAR_EXITO
    @UsuarioId int
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE [identity].Usuario SET IntentosFallidos = 0, BloqueoHastaUtc = NULL
    WHERE UsuarioId = @UsuarioId AND (BloqueoHastaUtc IS NULL OR BloqueoHastaUtc <= SYSUTCDATETIME());
    SELECT CAST(CASE WHEN @@ROWCOUNT = 0 THEN 1 ELSE 0 END AS bit) AS Bloqueado;
END
GO

-- Sesión nueva: inactividad de 30 min (RNF-06) y duración absoluta de 12 h (hallazgo H-014).
CREATE OR ALTER PROCEDURE [identity].PRC_SESION_CREAR
    @SesionId    uniqueidentifier,
    @UsuarioId   int,
    @HashRefresh varbinary(32)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    INSERT INTO [identity].Sesion (SesionId, UsuarioId, CreadaUtc, UltimaActividadUtc, ExpiraUtc, HashRefresh)
    VALUES (@SesionId, @UsuarioId, @ahora, @ahora, DATEADD(hour, 12, @ahora), @HashRefresh);
END
GO

-- Valida la sesión de un token en cada solicitud. Con @TocarActividad = 1 la solicitud cuenta como actividad.
CREATE OR ALTER PROCEDURE [identity].PRC_SESION_VALIDAR
    @SesionId       uniqueidentifier,
    @TocarActividad bit
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    DECLARE @Motivo varchar(20), @UsuarioId int, @Rol nvarchar(20), @HogarId int;

    -- La fila de la sesión queda bloqueada hasta tocar la actividad: una revocación concurrente espera o gana antes.
    BEGIN TRANSACTION;
    SELECT @Motivo = CASE
               WHEN s.RevocadaUtc IS NOT NULL THEN 'REVOCADA'
               WHEN u.Activo = 0 THEN 'CUENTA_INACTIVA'
               WHEN s.ExpiraUtc <= @ahora THEN 'VENCIDA'
               WHEN s.UltimaActividadUtc < DATEADD(minute, -30, @ahora) THEN 'INACTIVA'
           END,
           @UsuarioId = u.UsuarioId, @Rol = u.Rol, @HogarId = h.HogarId
    FROM [identity].Sesion s WITH (UPDLOCK, HOLDLOCK)
    JOIN [identity].Usuario u ON u.UsuarioId = s.UsuarioId
    LEFT JOIN households.Hogar h ON h.UsuarioId = u.UsuarioId
    WHERE s.SesionId = @SesionId;

    IF @UsuarioId IS NULL
        SET @Motivo = 'INEXISTENTE';

    IF @Motivo IS NULL AND @TocarActividad = 1
        UPDATE [identity].Sesion SET UltimaActividadUtc = @ahora
        WHERE SesionId = @SesionId AND RevocadaUtc IS NULL;
    COMMIT TRANSACTION;

    SELECT CAST(CASE WHEN @Motivo IS NULL THEN 1 ELSE 0 END AS bit) AS Valida,
           @Motivo AS Motivo,
           CASE WHEN @Motivo IS NULL THEN @UsuarioId END AS UsuarioId,
           CASE WHEN @Motivo IS NULL THEN @Rol END AS Rol,
           CASE WHEN @Motivo IS NULL THEN @HogarId END AS HogarId;
END
GO

-- Rotación del secreto de refresco comparada atómicamente: de varias solicitudes con el mismo secreto solo una gana.
-- No cuenta como actividad. Devuelve cero filas si el secreto no corresponde a una sesión vigente.
CREATE OR ALTER PROCEDURE [identity].PRC_SESION_REFRESCAR
    @HashRefreshActual varbinary(32),
    @HashRefreshNuevo  varbinary(32)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    DECLARE @r TABLE (SesionId uniqueidentifier, UsuarioId int);

    UPDATE s SET HashRefresh = @HashRefreshNuevo
    OUTPUT inserted.SesionId, inserted.UsuarioId INTO @r
    FROM [identity].Sesion s
    JOIN [identity].Usuario u ON u.UsuarioId = s.UsuarioId
    WHERE s.HashRefresh = @HashRefreshActual
      AND s.RevocadaUtc IS NULL
      AND s.ExpiraUtc > @ahora
      AND s.UltimaActividadUtc >= DATEADD(minute, -30, @ahora)
      AND u.Activo = 1;

    SELECT r.SesionId, r.UsuarioId, u.Rol, h.HogarId
    FROM @r r
    JOIN [identity].Usuario u ON u.UsuarioId = r.UsuarioId
    LEFT JOIN households.Hogar h ON h.UsuarioId = u.UsuarioId;
END
GO

CREATE OR ALTER PROCEDURE [identity].PRC_SESION_REVOCAR
    @SesionId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE [identity].Sesion SET RevocadaUtc = SYSUTCDATETIME() WHERE SesionId = @SesionId AND RevocadaUtc IS NULL;
END
GO

-- Revoca todas las sesiones vigentes de una cuenta y devuelve sus identificadores para cerrar las conexiones del hub.
CREATE OR ALTER PROCEDURE [identity].PRC_SESION_REVOCAR_USUARIO
    @UsuarioId int
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    UPDATE [identity].Sesion SET RevocadaUtc = @ahora
    OUTPUT inserted.SesionId
    WHERE UsuarioId = @UsuarioId AND RevocadaUtc IS NULL AND ExpiraUtc > @ahora;
END
GO

-- Token de recuperación: solo se guarda su SHA-256; vence en 15 minutos (CU-14). Un token nuevo anula los anteriores.
CREATE OR ALTER PROCEDURE [identity].PRC_TOKEN_RECUPERACION_CREAR
    @UsuarioId int,
    @HashToken varbinary(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    BEGIN TRANSACTION;
    -- Orden de bloqueo común: Usuario, luego Hogar o Token, luego Sesion. Serializa las solicitudes de una cuenta.
    SELECT @ahora = @ahora FROM [identity].Usuario WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    UPDATE [identity].TokenRecuperacion SET UsadoUtc = @ahora WHERE UsuarioId = @UsuarioId AND UsadoUtc IS NULL;
    INSERT INTO [identity].TokenRecuperacion (TokenId, UsuarioId, HashToken, CreadoUtc, ExpiraUtc)
    VALUES (NEWID(), @UsuarioId, @HashToken, @ahora, DATEADD(minute, 15, @ahora));
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen) VALUES (@UsuarioId, N'RECUPERACION_SOLICITADA', N'api');
    COMMIT TRANSACTION;
END
GO

-- Consume un token de un solo uso: cambia la contraseña, reinicia los fallos y revoca las sesiones (CU-14).
CREATE OR ALTER PROCEDURE [identity].PRC_TOKEN_RECUPERACION_CONSUMIR
    @HashToken varbinary(32),
    @NuevoHash nvarchar(255)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    DECLARE @UsuarioId int, @UsadoUtc datetime2(3), @ExpiraUtc datetime2(3);

    SELECT @UsuarioId = UsuarioId FROM [identity].TokenRecuperacion WHERE HashToken = @HashToken;
    IF @UsuarioId IS NULL
    BEGIN
        SELECT CAST('INVALIDO' AS varchar(10));
        RETURN;
    END;

    -- Orden de bloqueo común: Usuario, luego Token, luego Sesion.
    BEGIN TRANSACTION;
    SELECT @UsuarioId = UsuarioId FROM [identity].Usuario WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    SELECT @UsadoUtc = UsadoUtc, @ExpiraUtc = ExpiraUtc
    FROM [identity].TokenRecuperacion WITH (UPDLOCK, HOLDLOCK)
    WHERE HashToken = @HashToken AND UsuarioId = @UsuarioId;

    IF @ExpiraUtc IS NULL   -- la cuenta se eliminó entre la lectura y el bloqueo
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('INVALIDO' AS varchar(10));
        RETURN;
    END;
    IF @UsadoUtc IS NOT NULL
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('USADO' AS varchar(10));
        RETURN;
    END;
    IF @ExpiraUtc <= @ahora
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('VENCIDO' AS varchar(10));
        RETURN;
    END;

    UPDATE [identity].TokenRecuperacion SET UsadoUtc = @ahora WHERE HashToken = @HashToken;
    UPDATE [identity].Usuario SET HashContrasena = @NuevoHash, IntentosFallidos = 0, BloqueoHastaUtc = NULL WHERE UsuarioId = @UsuarioId;
    UPDATE [identity].Sesion SET RevocadaUtc = @ahora WHERE UsuarioId = @UsuarioId AND RevocadaUtc IS NULL;
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen) VALUES (@UsuarioId, N'CONTRASENA_RESTABLECIDA', N'api');
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(10));
END
GO

-- Cambio de contraseña con la cuenta autenticada; revoca las demás sesiones.
CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_CAMBIAR_CONTRASENA
    @UsuarioId      int,
    @NuevoHash      nvarchar(255),
    @SesionActualId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    UPDATE [identity].Usuario SET HashContrasena = @NuevoHash WHERE UsuarioId = @UsuarioId;
    UPDATE [identity].Sesion SET RevocadaUtc = SYSUTCDATETIME()
    WHERE UsuarioId = @UsuarioId AND RevocadaUtc IS NULL AND (@SesionActualId IS NULL OR SesionId <> @SesionActualId);
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen) VALUES (@UsuarioId, N'CONTRASENA_CAMBIADA', N'api');
    COMMIT TRANSACTION;
END
GO

-- Eliminación definitiva de la cuenta y de todos sus datos (RF-29, CU-17). Devuelve los dispositivos eliminados para
-- que el simulador deje de publicarlos. El evento queda en la bitácora sin vínculo con la persona.
-- Cada incremento que agregue tablas ligadas al hogar debe ampliar este SP.
CREATE OR ALTER PROCEDURE [identity].PRC_CUENTA_ELIMINAR
    @UsuarioId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @d TABLE (DispositivoId int PRIMARY KEY);

    BEGIN TRANSACTION;
    -- Orden de bloqueo común: Usuario, luego Hogar (las altas de dispositivos bloquean el hogar), luego el resto.
    SELECT @UsuarioId = UsuarioId FROM [identity].Usuario WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    SELECT @UsuarioId = @UsuarioId FROM households.Hogar WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    INSERT INTO @d (DispositivoId)
    SELECT d.DispositivoId
    FROM devices.Dispositivo d
    JOIN households.Hogar h ON h.HogarId = d.HogarId
    WHERE h.UsuarioId = @UsuarioId;

    DELETE m FROM telemetry.Medicion m JOIN @d x ON x.DispositivoId = m.DispositivoId;
    DELETE l FROM alerts.LimiteDiario l JOIN @d x ON x.DispositivoId = l.DispositivoId;
    DELETE p FROM devices.PerfilSimulacion p JOIN @d x ON x.DispositivoId = p.DispositivoId;
    DELETE d FROM devices.Dispositivo d JOIN @d x ON x.DispositivoId = d.DispositivoId;
    DELETE FROM households.Hogar WHERE UsuarioId = @UsuarioId;
    DELETE FROM [identity].TokenRecuperacion WHERE UsuarioId = @UsuarioId;
    DELETE FROM [identity].Sesion WHERE UsuarioId = @UsuarioId;
    DELETE FROM [identity].Usuario WHERE UsuarioId = @UsuarioId;   -- la bitácora queda con UsuarioId NULL (ON DELETE SET NULL)
    -- Los eventos administrativos sobre la cuenta tampoco conservan su identificador.
    UPDATE audit.Bitacora SET Detalle = NULL WHERE Detalle = CONCAT(N'UsuarioId=', @UsuarioId);
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen) VALUES (NULL, N'CUENTA_ELIMINADA', N'api');
    COMMIT TRANSACTION;

    SELECT DispositivoId FROM @d ORDER BY DispositivoId;
END
GO

-- Crea la cuenta administradora si no existe (sin hogar). Si el correo ya pertenece a una cuenta de hogar, falla.
CREATE OR ALTER PROCEDURE [identity].PRC_ADMIN_ASEGURAR
    @Nombre         nvarchar(100),
    @Correo         nvarchar(254),
    @HashContrasena nvarchar(255)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @UsuarioId int, @Rol nvarchar(20);

    BEGIN TRANSACTION;
    SELECT @UsuarioId = UsuarioId, @Rol = Rol
    FROM [identity].Usuario WITH (UPDLOCK, HOLDLOCK)
    WHERE CorreoNormalizado = UPPER(LTRIM(RTRIM(@Correo)));

    IF @UsuarioId IS NOT NULL AND @Rol <> N'Administrador'
        THROW 50010, 'El correo configurado para el administrador pertenece a una cuenta de hogar.', 1;

    IF @UsuarioId IS NULL
    BEGIN
        INSERT INTO [identity].Usuario (Correo, Nombre, HashContrasena, AvisoAceptadoUtc, Rol)
        VALUES (LTRIM(RTRIM(@Correo)), @Nombre, @HashContrasena, SYSUTCDATETIME(), N'Administrador');
        SET @UsuarioId = SCOPE_IDENTITY();
        INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen) VALUES (@UsuarioId, N'ADMIN_CREADO', N'sistema');
    END;
    COMMIT TRANSACTION;

    SELECT @UsuarioId AS UsuarioId;
END
GO
