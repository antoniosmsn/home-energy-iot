-- Fase 5: correcciones menores del incremento 3 (revisión final, deferidas en v1.0).
-- 1. PRC_SIMULACION_CREAR: la copia de un equipo bloqueado por límite empieza encendida. El bloqueo es del día real, la
--    demostración es otro día y la PWA no tiene control dentro de ella; antes quedaba apagado toda la demostración.
-- 2. PRC_HORARIO_GUARDAR: pausar un horario existente no exige el control remoto habilitado (reactivarlo sí).
-- 3. PRC_HORARIO_ELIMINAR conserva las ejecuciones de las demostraciones (ya copiaron el horario) y PRC_CUENTA_ELIMINAR
--    las borra junto con las sesiones del hogar.
-- 4. PRC_COMANDO_SOLICITAR comprueba que el dispositivo es del hogar antes del requestId (404 en vez de 409).

CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_CREAR
    @SesionSimulacionId uniqueidentifier,
    @HogarId            int,
    @DispositivoIds     nvarchar(200),
    @Velocidad          smallint,
    @InicioVirtualUtc   datetime2(3),
    @AhoraUtc           datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ids TABLE (Valor nvarchar(20), DispositivoId int);
    INSERT INTO @ids (Valor, DispositivoId)
    SELECT LTRIM(RTRIM(value)), TRY_CAST(LTRIM(RTRIM(value)) AS int) FROM STRING_SPLIT(COALESCE(@DispositivoIds, N''), N',')
    WHERE LTRIM(RTRIM(value)) <> N'';

    DECLARE @n int = (SELECT COUNT(*) FROM @ids);
    IF @n < 1 OR @n > 6
    BEGIN
        SELECT CAST('CANTIDAD_INVALIDA' AS varchar(20)) AS Resultado;
        RETURN;
    END;
    IF @Velocidad NOT IN (1, 60, 360, 1440)
    BEGIN
        SELECT CAST('VELOCIDAD_INVALIDA' AS varchar(20)) AS Resultado;
        RETURN;
    END;

    BEGIN TRY
        BEGIN TRANSACTION;
        -- Orden de bloqueo común: primero los dispositivos, después la sesión.
        DECLARE @validos int = (
            SELECT COUNT(DISTINCT d.DispositivoId) FROM devices.Dispositivo d WITH (HOLDLOCK)
            JOIN @ids i ON i.DispositivoId = d.DispositivoId
            WHERE d.HogarId = @HogarId AND d.EliminadoUtc IS NULL);
        IF @validos <> @n
        BEGIN
            COMMIT TRANSACTION;
            SELECT CAST('DISPOSITIVO_INVALIDO' AS varchar(20)) AS Resultado;
            RETURN;
        END;

        INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
        VALUES (@SesionSimulacionId, @HogarId, @Velocidad, @InicioVirtualUtc, @AhoraUtc, N'iniciando', 1);

        INSERT INTO simulation.DispositivoSimulacion (SesionSimulacionId, DispositivoId, PerfilJson, LimiteKWh, HorariosJson, Protegido,
            ControlRemotoHabilitado, ApagadoAutomatico, EstadoConfirmado, BloqueadoPorLimite, Escenario, Revision, EstadoSensor, EstadoDesdeUtc)
        SELECT @SesionSimulacionId, d.DispositivoId,
               (SELECT p.PotenciaBaseW AS potenciaBaseW, p.VariacionPct AS variacionPct, p.PeriodoUso AS periodosUso
                FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
               l.KWhDiarios,
               COALESCE((SELECT h.HorarioId AS horarioId, h.Accion AS accion, h.DiasSemana AS diasSemana, h.Hora AS hora
                         FROM automation.Horario h WHERE h.DispositivoId = d.DispositivoId AND h.Activo = 1
                         ORDER BY h.HorarioId FOR JSON PATH), N'[]'),
               t.Protegido, d.ControlRemotoHabilitado, d.ApagadoAutomatico,
               CASE WHEN d.BloqueadoPorLimite = 1 THEN CAST(1 AS bit) ELSE d.EstadoConfirmado END, 0, p.Escenario, 1,
               N'pendiente', @AhoraUtc
        FROM devices.Dispositivo d
        JOIN @ids i ON i.DispositivoId = d.DispositivoId
        JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
        JOIN devices.PerfilSimulacion p ON p.DispositivoId = d.DispositivoId
        LEFT JOIN alerts.LimiteDiario l ON l.DispositivoId = d.DispositivoId;

        INSERT INTO simulation.OperacionSimulacion (OperacionId, SesionSimulacionId, HogarId, Accion, Estado, CreadoUtc)
        VALUES (NEWID(), @SesionSimulacionId, @HogarId, N'start', N'pendiente', @AhoraUtc);
        COMMIT TRANSACTION;

        SELECT CAST('OK' AS varchar(20)) AS Resultado;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        IF ERROR_NUMBER() IN (2601, 2627) AND ERROR_MESSAGE() LIKE '%UQ_SesionSimulacion_HogarVigente%'
        BEGIN
            SELECT CAST('ACTIVA_EXISTENTE' AS varchar(20)) AS Resultado;
            RETURN;
        END;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE automation.PRC_HORARIO_GUARDAR
    @HogarId       int,
    @UsuarioId     int = NULL,
    @DispositivoId int,
    @HorarioId     int = NULL,
    @Accion        nvarchar(10),
    @DiasSemana    tinyint,
    @Hora          time(0),
    @Activo        bit,
    @AhoraUtc      datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Existe bit = 0, @Control bit, @Controlable bit, @Protegido bit, @Resultado varchar(20), @Id int = @HorarioId;

    BEGIN TRANSACTION;
    SELECT @Existe = 1, @Control = d.ControlRemotoHabilitado, @Controlable = t.Controlable, @Protegido = t.Protegido
    FROM devices.Dispositivo d WITH (UPDLOCK, HOLDLOCK) JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
    WHERE d.DispositivoId = @DispositivoId AND d.HogarId = @HogarId AND d.EliminadoUtc IS NULL;

    IF @Existe = 0 OR (@HorarioId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM automation.Horario
                                                              WHERE HorarioId = @HorarioId AND DispositivoId = @DispositivoId))
        SET @Resultado = 'NO_ENCONTRADO';
    ELSE IF @Accion = N'apagar' AND @Protegido = 1 SET @Resultado = 'PROTEGIDO';
    -- Un horario existente que queda pausado no actúa: se guarda aunque el control remoto esté deshabilitado.
    ELSE IF @Controlable = 0 OR (@Control = 0 AND NOT (@HorarioId IS NOT NULL AND @Activo = 0)) SET @Resultado = 'NO_CONTROLABLE';
    ELSE IF @Activo = 1 AND EXISTS (SELECT 1 FROM automation.Horario
                                    WHERE DispositivoId = @DispositivoId AND Activo = 1 AND Hora = @Hora
                                      AND (DiasSemana & @DiasSemana) <> 0 AND (@HorarioId IS NULL OR HorarioId <> @HorarioId))
        SET @Resultado = 'CONFLICTO';
    ELSE
    BEGIN
        IF @HorarioId IS NULL
        BEGIN
            INSERT INTO automation.Horario (DispositivoId, Accion, DiasSemana, Hora, Activo, CreadoUtc, VigenteDesdeUtc)
            VALUES (@DispositivoId, @Accion, @DiasSemana, @Hora, @Activo, @AhoraUtc, @AhoraUtc);
            SET @Id = SCOPE_IDENTITY();
        END
        ELSE
            UPDATE automation.Horario SET Accion = @Accion, DiasSemana = @DiasSemana, Hora = @Hora, Activo = @Activo, VigenteDesdeUtc = @AhoraUtc
            WHERE HorarioId = @HorarioId;
        INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
        VALUES (@UsuarioId, N'HORARIO_GUARDADO', N'api',
                CONCAT(N'HorarioId=', @Id, N' DispositivoId=', @DispositivoId, N' Accion=', @Accion, N' Dias=', @DiasSemana,
                       N' Hora=', CONVERT(nvarchar(8), @Hora), N' Activo=', @Activo));
        SET @Resultado = 'OK';
    END;
    COMMIT TRANSACTION;

    SELECT CAST(@Resultado AS varchar(20)) AS Resultado, CASE WHEN @Resultado = 'OK' THEN @Id END AS HorarioId;
END
GO

CREATE OR ALTER PROCEDURE automation.PRC_HORARIO_ELIMINAR
    @HogarId       int,
    @UsuarioId     int = NULL,
    @DispositivoId int,
    @HorarioId     int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF NOT EXISTS (SELECT 1 FROM automation.Horario h WITH (UPDLOCK, HOLDLOCK)
                   JOIN devices.Dispositivo d ON d.DispositivoId = h.DispositivoId
                   WHERE h.HorarioId = @HorarioId AND h.DispositivoId = @DispositivoId AND d.HogarId = @HogarId AND d.EliminadoUtc IS NULL)
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('NO_ENCONTRADO' AS varchar(20)) AS Resultado;
        RETURN;
    END;
    DELETE FROM automation.EjecucionHorario WHERE HorarioId = @HorarioId AND SesionSimulacionId IS NULL;
    DELETE FROM automation.Horario WHERE HorarioId = @HorarioId;
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
    VALUES (@UsuarioId, N'HORARIO_ELIMINADO', N'api', CONCAT(N'HorarioId=', @HorarioId, N' DispositivoId=', @DispositivoId));
    COMMIT TRANSACTION;
    SELECT CAST('OK' AS varchar(20)) AS Resultado;
END
GO

CREATE OR ALTER PROCEDURE [identity].PRC_CUENTA_ELIMINAR
    @UsuarioId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @d TABLE (DispositivoId int PRIMARY KEY, Revision bigint, Eliminado bit);
    DECLARE @HogarId int;
    DECLARE @s TABLE (SesionSimulacionId uniqueidentifier PRIMARY KEY, Vigente bit);

    BEGIN TRANSACTION;
    -- Orden de bloqueo común: Usuario, Hogar, dispositivos y después sus mediciones y acumulados.
    SELECT @UsuarioId = UsuarioId FROM [identity].Usuario WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    SELECT @HogarId = HogarId FROM households.Hogar WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    INSERT INTO @d (DispositivoId, Revision, Eliminado)
    SELECT DispositivoId, Revision, CASE WHEN EliminadoUtc IS NULL THEN 0 ELSE 1 END
    FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE HogarId = @HogarId;

    -- Demostraciones del hogar (después de los dispositivos, como el registro de muestras): las vigentes reciben su stop,
    -- que se envía aunque la sesión ya no exista, para que Python deje de generar pasos. Solo se reemplazan los start
    -- pendientes: el stop pendiente de una sesión ya detenida se conserva y se sigue enviando.
    INSERT INTO @s (SesionSimulacionId, Vigente)
    SELECT SesionSimulacionId, CASE WHEN Estado IN (N'iniciando', N'activa') THEN 1 ELSE 0 END
    FROM simulation.SesionSimulacion WITH (UPDLOCK, HOLDLOCK) WHERE HogarId = @HogarId;
    UPDATE simulation.OperacionSimulacion SET Estado = N'reemplazada'
    WHERE SesionSimulacionId IN (SELECT SesionSimulacionId FROM @s) AND Estado = N'pendiente' AND Accion = N'start';
    INSERT INTO simulation.OperacionSimulacion (OperacionId, SesionSimulacionId, HogarId, Accion, Estado, CreadoUtc)
    SELECT NEWID(), SesionSimulacionId, @HogarId, N'stop', N'pendiente', SYSUTCDATETIME() FROM @s WHERE Vigente = 1;

    UPDATE devices.OperacionSensor SET Estado = N'reemplazada'
    WHERE DispositivoId IN (SELECT DispositivoId FROM @d) AND Estado IN (N'pendiente', N'error');
    INSERT INTO devices.OperacionSensor (OperacionId, HogarId, DispositivoId, Revision, Accion, Estado, CreadoUtc)
    SELECT NEWID(), @HogarId, DispositivoId, Revision + 1, N'delete', N'pendiente', SYSUTCDATETIME() FROM @d WHERE Eliminado = 0;

    DELETE m FROM telemetry.Medicion m JOIN @d x ON x.DispositivoId = m.DispositivoId;
    DELETE a FROM telemetry.AcumuladoHorario a JOIN @d x ON x.DispositivoId = a.DispositivoId;
    DELETE a FROM telemetry.AcumuladoDiario a JOIN @d x ON x.DispositivoId = a.DispositivoId;
    DELETE r FROM telemetry.ReferenciaIntegracion r JOIN @d x ON x.DispositivoId = r.DispositivoId;
    DELETE e FROM automation.EjecucionHorario e JOIN automation.Horario h ON h.HorarioId = e.HorarioId JOIN @d x ON x.DispositivoId = h.DispositivoId;
    DELETE e FROM automation.EjecucionHorario e JOIN @s x ON x.SesionSimulacionId = e.SesionSimulacionId;
    DELETE h FROM automation.Horario h JOIN @d x ON x.DispositivoId = h.DispositivoId;
    DELETE g FROM automation.DisparoLimite g JOIN @d x ON x.DispositivoId = g.DispositivoId;
    DELETE FROM automation.Comando WHERE HogarId = @HogarId;
    DELETE FROM alerts.Alerta WHERE HogarId = @HogarId;
    DELETE FROM billing.Tarifa WHERE HogarId = @HogarId;
    DELETE s FROM simulation.DispositivoSimulacion s JOIN @d x ON x.DispositivoId = s.DispositivoId;
    DELETE FROM simulation.SesionSimulacion WHERE HogarId = @HogarId;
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

CREATE OR ALTER PROCEDURE automation.PRC_COMANDO_SOLICITAR
    @ComandoId          uniqueidentifier,
    @HogarId            int,
    @DispositivoId      int,
    @SesionSimulacionId uniqueidentifier = NULL,
    @Accion             nvarchar(10),
    @Origen             nvarchar(10) = N'manual',
    @Desbloqueo         bit = 0,
    @RequestId          uniqueidentifier = NULL,
    @AhoraUtc           datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Resultado varchar(30), @Id uniqueidentifier = @ComandoId, @Bloqueo int, @x int, @Virtual datetime2(3);
    DECLARE @Recurso nvarchar(255) = CONCAT(N'med:', @DispositivoId, N':', COALESCE(CONVERT(nvarchar(36), @SesionSimulacionId), N'normal'));

    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC @Bloqueo = sp_getapplock @Resource = @Recurso, @LockMode = 'Exclusive', @LockOwner = 'Transaction';
        IF @Bloqueo < 0 THROW 50011, N'No se obtuvo el bloqueo del dispositivo.', 1;

        -- Primero el dispositivo: un requestId propio reutilizado sobre un equipo ajeno, inexistente o eliminado es 404.
        IF NOT EXISTS (SELECT 1 FROM devices.Dispositivo WHERE DispositivoId = @DispositivoId AND HogarId = @HogarId AND EliminadoUtc IS NULL)
            SET @Resultado = 'NO_ENCONTRADO';

        IF @RequestId IS NOT NULL AND @Resultado IS NULL
            SELECT @Id = ComandoId,
                   @Resultado = CASE WHEN DispositivoId = @DispositivoId AND Accion = @Accion
                                      AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId)
                                     THEN 'EXISTENTE' ELSE 'CONFLICTO_SOLICITUD' END
            FROM automation.Comando WHERE HogarId = @HogarId AND RequestId = @RequestId;

        IF @Resultado IS NULL
        BEGIN
            -- Mismo orden que el registro de muestras: dispositivo base y, en una demostración, la sesión.
            IF @SesionSimulacionId IS NULL
                SELECT @x = DispositivoId FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE DispositivoId = @DispositivoId;
            ELSE
            BEGIN
                SELECT @x = DispositivoId FROM devices.Dispositivo WITH (HOLDLOCK) WHERE DispositivoId = @DispositivoId;
                SELECT @x = HogarId, @Virtual = COALESCE(InstanteVirtualUtc, InicioVirtualUtc)
                FROM simulation.SesionSimulacion WITH (HOLDLOCK) WHERE SesionSimulacionId = @SesionSimulacionId;
            END;
            EXEC automation.PRC_COMANDO_CREAR_INTERNO @ComandoId, @HogarId, @DispositivoId, @SesionSimulacionId, @Accion, @Origen, @Desbloqueo,
                 @RequestId, @Virtual, @AhoraUtc, @Resultado OUTPUT;
        END;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        -- El mismo requestId para otro dispositivo no comparte el applock: lo resuelve el índice único.
        IF ERROR_NUMBER() IN (2627, 2601) AND ERROR_MESSAGE() LIKE '%UQ_Comando_RequestId%'
            SELECT @Id = ComandoId,
                   @Resultado = CASE WHEN DispositivoId = @DispositivoId AND Accion = @Accion
                                      AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId)
                                     THEN 'EXISTENTE' ELSE 'CONFLICTO_SOLICITUD' END
            FROM automation.Comando WHERE HogarId = @HogarId AND RequestId = @RequestId;
        ELSE
            THROW;
    END CATCH;

    SELECT @Resultado AS Resultado, c.ComandoId, c.DispositivoId, c.Accion, c.Origen, c.Estado, c.Secuencia, c.CreadoUtc
    FROM (SELECT 1 AS Uno) u
    LEFT JOIN automation.Comando c ON c.ComandoId = @Id AND @Resultado IN ('CREADO', 'EXISTENTE');
END
GO
