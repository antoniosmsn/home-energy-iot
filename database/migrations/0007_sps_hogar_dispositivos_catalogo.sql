-- Incremento 1: SPs de hogar, dispositivos y catálogo de tipos (RF-04 a RF-06, RF-33; XVI-F-3; CU-02, CU-15, CU-20).
-- Todo SP de dispositivos recibe el hogar de la identidad autenticada y filtra por él: un dispositivo de otro hogar
-- es indistinguible de uno inexistente (CP-10).

CREATE OR ALTER PROCEDURE households.PRC_HOGAR_GET
    @HogarId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT h.HogarId,
           (SELECT COUNT(*) FROM devices.Dispositivo d WHERE d.HogarId = h.HogarId AND d.EliminadoUtc IS NULL) AS Dispositivos
    FROM households.Hogar h
    WHERE h.HogarId = @HogarId;
END
GO

-- Columnas comunes de la vista de un dispositivo (DTO de XVI-F-3).
CREATE OR ALTER VIEW devices.VW_DISPOSITIVO_DETALLE
AS
SELECT d.DispositivoId, d.HogarId, d.Nombre, d.TipoId, t.Nombre AS Tipo, d.Habitacion,
       d.ControlRemotoHabilitado, t.Protegido, t.Controlable, d.EstadoConfirmado, d.EstadoSensor, d.Revision,
       d.UltimaLecturaUtc, d.EliminadoUtc,
       p.PotenciaBaseW, p.VariacionPct, p.PeriodoUso, p.Escenario,
       l.KWhDiarios AS LimiteKWh, l.Fuente AS LimiteFuente
FROM devices.Dispositivo d
JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
LEFT JOIN devices.PerfilSimulacion p ON p.DispositivoId = d.DispositivoId
LEFT JOIN alerts.LimiteDiario l ON l.DispositivoId = d.DispositivoId;
GO

CREATE OR ALTER PROCEDURE devices.PRC_DISPOSITIVO_LIST
    @HogarId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT DispositivoId, Nombre, TipoId, Tipo, Habitacion, ControlRemotoHabilitado, Protegido, Controlable,
           EstadoConfirmado, EstadoSensor, Revision, UltimaLecturaUtc,
           PotenciaBaseW, VariacionPct, PeriodoUso, Escenario, LimiteKWh, LimiteFuente
    FROM devices.VW_DISPOSITIVO_DETALLE
    WHERE HogarId = @HogarId AND EliminadoUtc IS NULL
    ORDER BY Nombre, DispositivoId;
END
GO

CREATE OR ALTER PROCEDURE devices.PRC_DISPOSITIVO_GET
    @HogarId       int,
    @DispositivoId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT DispositivoId, Nombre, TipoId, Tipo, Habitacion, ControlRemotoHabilitado, Protegido, Controlable,
           EstadoConfirmado, EstadoSensor, Revision, UltimaLecturaUtc,
           PotenciaBaseW, VariacionPct, PeriodoUso, Escenario, LimiteKWh, LimiteFuente
    FROM devices.VW_DISPOSITIVO_DETALLE
    WHERE HogarId = @HogarId AND DispositivoId = @DispositivoId AND EliminadoUtc IS NULL;
END
GO

-- Alta: copia el perfil sugerido del tipo, salvo los valores que la persona indique (RF-05, RF-07, RF-33).
-- Resultado: OK | TIPO_INVALIDO (inexistente o inactivo) | HOGAR_INVALIDO.
CREATE OR ALTER PROCEDURE devices.PRC_DISPOSITIVO_INSERT
    @HogarId       int,
    @Nombre        nvarchar(80),
    @TipoId        int,
    @Habitacion    nvarchar(60),
    @PotenciaBaseW decimal(8,2)  = NULL,
    @VariacionPct  decimal(5,2)  = NULL,
    @PeriodoUso    nvarchar(100) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @DispositivoId int;

    -- El hogar queda bloqueado frente a la eliminación de la cuenta y el tipo frente a su desactivación.
    BEGIN TRANSACTION;
    IF NOT EXISTS (SELECT 1 FROM households.Hogar WITH (UPDLOCK, HOLDLOCK) WHERE HogarId = @HogarId)
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('HOGAR_INVALIDO' AS varchar(20)) AS Resultado, CAST(NULL AS int) AS DispositivoId, CAST(NULL AS bigint) AS Revision;
        RETURN;
    END;
    IF NOT EXISTS (SELECT 1 FROM devices.TipoDispositivo WITH (HOLDLOCK) WHERE TipoId = @TipoId AND Activo = 1)
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('TIPO_INVALIDO' AS varchar(20)) AS Resultado, CAST(NULL AS int) AS DispositivoId, CAST(NULL AS bigint) AS Revision;
        RETURN;
    END;

    INSERT INTO devices.Dispositivo (HogarId, Nombre, TipoId, Habitacion)
    VALUES (@HogarId, @Nombre, @TipoId, @Habitacion);
    SET @DispositivoId = SCOPE_IDENTITY();

    INSERT INTO devices.PerfilSimulacion (DispositivoId, PotenciaBaseW, VariacionPct, PeriodoUso)
    SELECT @DispositivoId, COALESCE(@PotenciaBaseW, t.PotenciaBaseW), COALESCE(@VariacionPct, t.VariacionPct),
           COALESCE(@PeriodoUso, t.PeriodosUso)
    FROM devices.TipoDispositivo t WHERE t.TipoId = @TipoId;
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(20)) AS Resultado, @DispositivoId AS DispositivoId, CAST(1 AS bigint) AS Revision;
END
GO

-- Edición con control de concurrencia optimista: la revisión enviada debe ser la actual (XVI-F-3).
-- Cambiar a un tipo no controlable deshabilita el control remoto. Un tipo inactivo solo se admite si no cambia.
-- Resultado: OK | NO_ENCONTRADO | CONFLICTO | TIPO_INVALIDO.
CREATE OR ALTER PROCEDURE devices.PRC_DISPOSITIVO_UPDATE
    @HogarId       int,
    @DispositivoId int,
    @Revision      bigint,
    @Nombre        nvarchar(80),
    @TipoId        int,
    @Habitacion    nvarchar(60),
    @PotenciaBaseW decimal(8,2)  = NULL,
    @VariacionPct  decimal(5,2)  = NULL,
    @PeriodoUso    nvarchar(100) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TipoActual int, @RevisionActual bigint, @Controlable bit;

    BEGIN TRANSACTION;
    SELECT @TipoActual = TipoId, @RevisionActual = Revision
    FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK)
    WHERE DispositivoId = @DispositivoId AND HogarId = @HogarId AND EliminadoUtc IS NULL;

    IF @RevisionActual IS NULL
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('NO_ENCONTRADO' AS varchar(20)) AS Resultado, CAST(NULL AS bigint) AS Revision;
        RETURN;
    END;
    IF @RevisionActual <> @Revision
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('CONFLICTO' AS varchar(20)) AS Resultado, @RevisionActual AS Revision;
        RETURN;
    END;
    SELECT @Controlable = Controlable FROM devices.TipoDispositivo WITH (HOLDLOCK)
    WHERE TipoId = @TipoId AND (Activo = 1 OR TipoId = @TipoActual);
    IF @Controlable IS NULL
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('TIPO_INVALIDO' AS varchar(20)) AS Resultado, CAST(NULL AS bigint) AS Revision;
        RETURN;
    END;

    UPDATE devices.Dispositivo
    SET Nombre = @Nombre, TipoId = @TipoId, Habitacion = @Habitacion, Revision = Revision + 1,
        ControlRemotoHabilitado = CASE WHEN @Controlable = 1 THEN ControlRemotoHabilitado ELSE 0 END
    WHERE DispositivoId = @DispositivoId;

    UPDATE devices.PerfilSimulacion
    SET PotenciaBaseW = COALESCE(@PotenciaBaseW, PotenciaBaseW),
        VariacionPct  = COALESCE(@VariacionPct, VariacionPct),
        PeriodoUso    = COALESCE(@PeriodoUso, PeriodoUso)
    WHERE DispositivoId = @DispositivoId;
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(20)) AS Resultado, @RevisionActual + 1 AS Revision;
END
GO

-- Baja lógica (RF-06): conserva mediciones, alertas y comandos; el dispositivo deja de aceptar muestras.
-- Resultado: OK | NO_ENCONTRADO.
CREATE OR ALTER PROCEDURE devices.PRC_DISPOSITIVO_DELETE
    @HogarId       int,
    @DispositivoId int
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @r TABLE (Revision bigint);
    UPDATE devices.Dispositivo
    SET EliminadoUtc = SYSUTCDATETIME(), Revision = Revision + 1, ControlRemotoHabilitado = 0
    OUTPUT inserted.Revision INTO @r
    WHERE DispositivoId = @DispositivoId AND HogarId = @HogarId AND EliminadoUtc IS NULL;

    IF NOT EXISTS (SELECT 1 FROM @r)
        SELECT CAST('NO_ENCONTRADO' AS varchar(20)) AS Resultado, CAST(NULL AS bigint) AS Revision;
    ELSE
        SELECT CAST('OK' AS varchar(20)) AS Resultado, Revision FROM @r;
END
GO

-- Catálogo de tipos (RF-33, CU-20).
CREATE OR ALTER PROCEDURE devices.PRC_TIPO_DISPOSITIVO_LIST
    @SoloActivos bit
AS
BEGIN
    SET NOCOUNT ON;
    SELECT TipoId, Nombre, PotenciaBaseW, VariacionPct, PeriodosUso, LimiteSugeridoKWh, Fuente,
           Protegido, ProteccionFija, Controlable, Activo
    FROM devices.TipoDispositivo
    WHERE @SoloActivos = 0 OR Activo = 1
    ORDER BY Nombre;
END
GO

CREATE OR ALTER PROCEDURE devices.PRC_TIPO_DISPOSITIVO_GET
    @TipoId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT TipoId, Nombre, PotenciaBaseW, VariacionPct, PeriodosUso, LimiteSugeridoKWh, Fuente,
           Protegido, ProteccionFija, Controlable, Activo
    FROM devices.TipoDispositivo
    WHERE TipoId = @TipoId;
END
GO

-- Resultado: OK | NOMBRE_DUPLICADO.
CREATE OR ALTER PROCEDURE devices.PRC_TIPO_DISPOSITIVO_INSERT
    @Nombre            nvarchar(40),
    @PotenciaBaseW     decimal(8,2),
    @VariacionPct      decimal(5,2),
    @PeriodosUso       nvarchar(100),
    @LimiteSugeridoKWh decimal(8,2) = NULL,
    @Fuente            nvarchar(200) = NULL,
    @Protegido         bit,
    @Controlable       bit,
    @AdminId           int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TipoId int;
    BEGIN TRY
        BEGIN TRANSACTION;
        INSERT INTO devices.TipoDispositivo (Nombre, PotenciaBaseW, VariacionPct, PeriodosUso, LimiteSugeridoKWh, Fuente, Protegido, Controlable)
        VALUES (LTRIM(RTRIM(@Nombre)), @PotenciaBaseW, @VariacionPct, @PeriodosUso, @LimiteSugeridoKWh, @Fuente, @Protegido, @Controlable);
        SET @TipoId = SCOPE_IDENTITY();
        INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
        VALUES (@AdminId, N'TIPO_CREADO', N'admin', CONCAT(N'TipoId=', @TipoId));
        COMMIT TRANSACTION;
        SELECT CAST('OK' AS varchar(20)) AS Resultado, @TipoId AS TipoId;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        IF ERROR_NUMBER() IN (2627, 2601) AND ERROR_MESSAGE() LIKE '%UQ_TipoDispositivo_Nombre%'
        BEGIN
            SELECT CAST('NOMBRE_DUPLICADO' AS varchar(20)) AS Resultado, CAST(NULL AS int) AS TipoId;
            RETURN;
        END;
        THROW;
    END CATCH
END
GO

-- Edita los valores sugeridos; no modifica los perfiles de los dispositivos ya registrados (RF-33).
-- La protección fija de los tipos de RF-25 no se puede desactivar.
-- Resultado: OK | NO_ENCONTRADO | NOMBRE_DUPLICADO | PROTECCION_FIJA.
CREATE OR ALTER PROCEDURE devices.PRC_TIPO_DISPOSITIVO_UPDATE
    @TipoId            int,
    @Nombre            nvarchar(40),
    @PotenciaBaseW     decimal(8,2),
    @VariacionPct      decimal(5,2),
    @PeriodosUso       nvarchar(100),
    @LimiteSugeridoKWh decimal(8,2) = NULL,
    @Fuente            nvarchar(200) = NULL,
    @Protegido         bit,
    @Controlable       bit,
    @AdminId           int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ProteccionFija bit;
    BEGIN TRY
        BEGIN TRANSACTION;
        SELECT @ProteccionFija = ProteccionFija FROM devices.TipoDispositivo WITH (UPDLOCK, HOLDLOCK) WHERE TipoId = @TipoId;
        IF @ProteccionFija IS NULL
        BEGIN
            COMMIT TRANSACTION;
            SELECT CAST('NO_ENCONTRADO' AS varchar(20)) AS Resultado;
            RETURN;
        END;
        IF @ProteccionFija = 1 AND @Protegido = 0
        BEGIN
            COMMIT TRANSACTION;
            SELECT CAST('PROTECCION_FIJA' AS varchar(20)) AS Resultado;
            RETURN;
        END;

        UPDATE devices.TipoDispositivo
        SET Nombre = LTRIM(RTRIM(@Nombre)), PotenciaBaseW = @PotenciaBaseW, VariacionPct = @VariacionPct,
            PeriodosUso = @PeriodosUso, LimiteSugeridoKWh = @LimiteSugeridoKWh, Fuente = @Fuente,
            Protegido = @Protegido, Controlable = @Controlable
        WHERE TipoId = @TipoId;
        INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
        VALUES (@AdminId, N'TIPO_MODIFICADO', N'admin', CONCAT(N'TipoId=', @TipoId));
        COMMIT TRANSACTION;
        SELECT CAST('OK' AS varchar(20)) AS Resultado;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        IF ERROR_NUMBER() IN (2627, 2601) AND ERROR_MESSAGE() LIKE '%UQ_TipoDispositivo_Nombre%'
        BEGIN
            SELECT CAST('NOMBRE_DUPLICADO' AS varchar(20)) AS Resultado;
            RETURN;
        END;
        THROW;
    END CATCH
END
GO

-- Activa o desactiva un tipo: un tipo inactivo no se ofrece en nuevas altas (RF-33). Resultado: OK | NO_ENCONTRADO.
CREATE OR ALTER PROCEDURE devices.PRC_TIPO_DISPOSITIVO_SET_ESTADO
    @TipoId  int,
    @Activo  bit,
    @AdminId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    UPDATE devices.TipoDispositivo SET Activo = @Activo WHERE TipoId = @TipoId;
    IF @@ROWCOUNT = 0
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('NO_ENCONTRADO' AS varchar(20)) AS Resultado;
        RETURN;
    END;
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
    VALUES (@AdminId, CASE WHEN @Activo = 1 THEN N'TIPO_ACTIVADO' ELSE N'TIPO_DESACTIVADO' END, N'admin', CONCAT(N'TipoId=', @TipoId));
    COMMIT TRANSACTION;
    SELECT CAST('OK' AS varchar(20)) AS Resultado;
END
GO
