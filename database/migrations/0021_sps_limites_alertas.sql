-- Incremento 3, tarea 1: límites, control y alertas (RF-17 a RF-19, RF-25 validación). Redefine:
--  * PRC_MEDICION_REGISTRAR: decide la alerta del día dentro de su transacción y devuelve AlertaId y ComandoId.
--  * VW_DISPOSITIVO_DETALLE, PRC_DISPOSITIVO_LIST/GET: apagado automático y bloqueo por límite.
--  * PRC_CUENTA_ELIMINAR y PRC_SIMULACION_ELIMINAR: borran también alertas, comandos, horarios, disparos y tarifa.

CREATE OR ALTER PROCEDURE telemetry.PRC_MEDICION_REGISTRAR
    @MensajeId          uniqueidentifier,
    @HogarId            int,
    @DispositivoId      int,
    @SesionSimulacionId uniqueidentifier = NULL,
    @Revision           bigint,
    @PotenciaW          decimal(8,2),
    @InstanteUtc        datetime2(3),
    @RecibidoUtc        datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Offset int = -6;
    DECLARE @Motivo nvarchar(100), @HogarReal int, @Eliminado datetime2(3), @RevVigente bigint, @EstadoSensor nvarchar(20),
            @EstadoSesion nvarchar(15), @EnSesion bit = 0;
    DECLARE @MedicionId bigint, @Integrada bit = 0, @EnergiaIntervalo decimal(18,9), @CambioAActivo bit = 0;
    DECLARE @RefInstante datetime2(3), @RefPotencia decimal(8,2), @Ms bigint;
    DECLARE @Recurso nvarchar(255) = CONCAT(N'med:', @DispositivoId, N':', COALESCE(CONVERT(nvarchar(36), @SesionSimulacionId), N'normal'));
    DECLARE @Limite decimal(8,2), @AlertaId int, @ComandoId uniqueidentifier;
    DECLARE @alertas TABLE (AlertaId int NOT NULL);
    DECLARE @tramos TABLE (HoraLocal datetime2(0) NOT NULL PRIMARY KEY, DiaLocal date NOT NULL, Ms bigint NOT NULL,
                           EnergiaKWh decimal(18,9) NOT NULL, Segundos decimal(12,3) NOT NULL);

    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @Bloqueo int;
        EXEC @Bloqueo = sp_getapplock @Resource = @Recurso, @LockMode = 'Exclusive', @LockOwner = 'Transaction';
        -- Sin el bloqueo no hay serialización por dispositivo y contexto: se aborta y el bus reintenta la muestra.
        IF @Bloqueo < 0 THROW 50010, N'No se obtuvo el bloqueo de la medición.', 1;

        -- Validación (RF-09). La fila del dispositivo queda bloqueada para que una baja concurrente espere.
        IF @SesionSimulacionId IS NULL
            SELECT @HogarReal = HogarId, @Eliminado = EliminadoUtc, @RevVigente = Revision, @EstadoSensor = EstadoSensor
            FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE DispositivoId = @DispositivoId;
        ELSE
            SELECT @HogarReal = HogarId, @Eliminado = EliminadoUtc
            FROM devices.Dispositivo WITH (HOLDLOCK) WHERE DispositivoId = @DispositivoId;

        IF @HogarReal IS NULL SET @Motivo = N'dispositivo inexistente';
        -- En una demostración rige la copia de la sesión: la baja del equipo base no rechaza los pasos ya generados.
        ELSE IF @Eliminado IS NOT NULL AND @SesionSimulacionId IS NULL SET @Motivo = N'dispositivo eliminado';
        ELSE IF @HogarReal <> @HogarId SET @Motivo = N'el dispositivo no pertenece al hogar indicado';
        ELSE IF @SesionSimulacionId IS NOT NULL
        BEGIN
            SELECT @EstadoSesion = Estado FROM simulation.SesionSimulacion WITH (HOLDLOCK)
            WHERE SesionSimulacionId = @SesionSimulacionId AND HogarId = @HogarId;
            SELECT @RevVigente = Revision, @EstadoSensor = EstadoSensor, @EnSesion = 1
            FROM simulation.DispositivoSimulacion WITH (UPDLOCK, HOLDLOCK)
            WHERE SesionSimulacionId = @SesionSimulacionId AND DispositivoId = @DispositivoId;
            IF @EstadoSesion IS NULL SET @Motivo = N'sesión de simulación inexistente o de otro hogar';
            ELSE IF @EstadoSesion NOT IN (N'iniciando', N'activa') SET @Motivo = N'sesión de simulación cerrada';
            ELSE IF @EnSesion = 0 SET @Motivo = N'el dispositivo no participa en la sesión';
        END;
        IF @Motivo IS NULL AND (@Revision < 1 OR @Revision > @RevVigente)
            SET @Motivo = N'revisión de configuración desconocida';

        IF @Motivo IS NOT NULL
        BEGIN
            COMMIT TRANSACTION;
            SELECT CAST('RECHAZADA' AS varchar(10)) AS Resultado, @Motivo AS Motivo, CAST(NULL AS bigint) AS MedicionId,
                   CAST(0 AS bit) AS Integrada, CAST(0 AS decimal(18,9)) AS ConsumoHoyKWh, CAST(0 AS bit) AS CambioAActivo, CAST(COALESCE(@RevVigente, 0) AS bigint) AS Revision, CAST(NULL AS int) AS AlertaId, CAST(NULL AS uniqueidentifier) AS ComandoId;
            RETURN;
        END;

        IF EXISTS (SELECT 1 FROM telemetry.Medicion WHERE MensajeId = @MensajeId)
        BEGIN
            COMMIT TRANSACTION;
            SELECT CAST('DUPLICADA' AS varchar(10)) AS Resultado, CAST(NULL AS nvarchar(100)) AS Motivo, CAST(NULL AS bigint) AS MedicionId,
                   CAST(0 AS bit) AS Integrada, CAST(0 AS decimal(18,9)) AS ConsumoHoyKWh, CAST(0 AS bit) AS CambioAActivo, CAST(COALESCE(@RevVigente, 0) AS bigint) AS Revision, CAST(NULL AS int) AS AlertaId, CAST(NULL AS uniqueidentifier) AS ComandoId;
            RETURN;
        END;

        -- Integración contra la muestra de referencia (RF-10).
        SELECT @RefInstante = UltimoInstanteUtc, @RefPotencia = UltimaPotenciaW
        FROM telemetry.ReferenciaIntegracion
        WHERE DispositivoId = @DispositivoId
          AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId);

        IF @RefInstante IS NULL
        BEGIN
            INSERT INTO telemetry.ReferenciaIntegracion (DispositivoId, SesionSimulacionId, UltimoInstanteUtc, UltimaPotenciaW)
            VALUES (@DispositivoId, @SesionSimulacionId, @InstanteUtc, @PotenciaW);
            SET @Integrada = 1;
        END
        ELSE IF @InstanteUtc <= @RefInstante
        BEGIN
            -- Fuera de orden: se guarda, no se integra ni reemplaza la referencia, y se registra.
            INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
            VALUES (NULL, N'MEDICION_FUERA_DE_ORDEN', N'mqtt', CONCAT(N'DispositivoId=', @DispositivoId, N' MensajeId=', @MensajeId));
        END
        ELSE
        BEGIN
            SET @Integrada = 1;
            SET @Ms = DATEDIFF_BIG(millisecond, @RefInstante, @InstanteUtc);
            IF @Ms < 15000
            BEGIN
                DECLARE @Local0 datetime2(3) = DATEADD(hour, @Offset, @RefInstante);
                DECLARE @Local1 datetime2(3) = DATEADD(hour, @Offset, @InstanteUtc);
                DECLARE @Hora0 datetime2(0) = DATETIME2FROMPARTS(YEAR(@Local0), MONTH(@Local0), DAY(@Local0), DATEPART(hour, @Local0), 0, 0, 0, 0);
                DECLARE @Frontera datetime2(3) = DATEADD(hour, 1, @Hora0);
                DECLARE @Ms0 bigint = CASE WHEN @Local1 > @Frontera THEN DATEDIFF_BIG(millisecond, @Local0, @Frontera) ELSE @Ms END;

                INSERT INTO @tramos (HoraLocal, DiaLocal, Ms, EnergiaKWh, Segundos)
                VALUES (@Hora0, CAST(@Hora0 AS date), @Ms0, 0, 0);
                IF @Ms0 < @Ms
                    INSERT INTO @tramos (HoraLocal, DiaLocal, Ms, EnergiaKWh, Segundos)
                    VALUES (CAST(@Frontera AS datetime2(0)), CAST(@Frontera AS date), @Ms - @Ms0, 0, 0);

                -- E(kWh) = P(W) × Δt(s) / 3 600 000 = P × Δt(ms) / 3 600 000 000, con tipos que no pierden escala.
                UPDATE @tramos SET
                    EnergiaKWh = CAST(CAST(@RefPotencia AS decimal(10,2)) * CAST(Ms AS decimal(10,0)) / CAST(3600000000 AS decimal(12,0)) AS decimal(18,9)),
                    Segundos = CAST(CAST(Ms AS decimal(12,3)) / 1000 AS decimal(12,3));
                -- La energía de la medición es la suma de sus tramos, para que coincida exactamente con los acumulados.
                SELECT @EnergiaIntervalo = SUM(EnergiaKWh) FROM @tramos;

                UPDATE h SET EnergiaKWh = h.EnergiaKWh + t.EnergiaKWh, SegundosIntegrados = h.SegundosIntegrados + t.Segundos
                FROM telemetry.AcumuladoHorario h JOIN @tramos t ON t.HoraLocal = h.HoraLocal
                WHERE h.DispositivoId = @DispositivoId
                  AND ((@SesionSimulacionId IS NULL AND h.SesionSimulacionId IS NULL) OR h.SesionSimulacionId = @SesionSimulacionId);
                INSERT INTO telemetry.AcumuladoHorario (DispositivoId, SesionSimulacionId, HoraLocal, EnergiaKWh, SegundosIntegrados)
                SELECT @DispositivoId, @SesionSimulacionId, t.HoraLocal, t.EnergiaKWh, t.Segundos
                FROM @tramos t
                WHERE NOT EXISTS (SELECT 1 FROM telemetry.AcumuladoHorario h
                                  WHERE h.DispositivoId = @DispositivoId AND h.HoraLocal = t.HoraLocal
                                    AND ((@SesionSimulacionId IS NULL AND h.SesionSimulacionId IS NULL) OR h.SesionSimulacionId = @SesionSimulacionId));

                UPDATE d SET EnergiaKWh = d.EnergiaKWh + t.EnergiaKWh, SegundosIntegrados = d.SegundosIntegrados + t.Segundos, ActualizadoUtc = @RecibidoUtc
                FROM telemetry.AcumuladoDiario d
                JOIN (SELECT DiaLocal, SUM(EnergiaKWh) AS EnergiaKWh, SUM(Segundos) AS Segundos FROM @tramos GROUP BY DiaLocal) t ON t.DiaLocal = d.DiaLocal
                WHERE d.DispositivoId = @DispositivoId
                  AND ((@SesionSimulacionId IS NULL AND d.SesionSimulacionId IS NULL) OR d.SesionSimulacionId = @SesionSimulacionId);
                INSERT INTO telemetry.AcumuladoDiario (DispositivoId, SesionSimulacionId, DiaLocal, EnergiaKWh, SegundosIntegrados, ActualizadoUtc)
                SELECT @DispositivoId, @SesionSimulacionId, t.DiaLocal, t.EnergiaKWh, t.Segundos, @RecibidoUtc
                FROM (SELECT DiaLocal, SUM(EnergiaKWh) AS EnergiaKWh, SUM(Segundos) AS Segundos FROM @tramos GROUP BY DiaLocal) t
                WHERE NOT EXISTS (SELECT 1 FROM telemetry.AcumuladoDiario d
                                  WHERE d.DispositivoId = @DispositivoId AND d.DiaLocal = t.DiaLocal
                                    AND ((@SesionSimulacionId IS NULL AND d.SesionSimulacionId IS NULL) OR d.SesionSimulacionId = @SesionSimulacionId));
            END;

            UPDATE telemetry.ReferenciaIntegracion SET UltimoInstanteUtc = @InstanteUtc, UltimaPotenciaW = @PotenciaW
            WHERE DispositivoId = @DispositivoId
              AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId);
        END;

        INSERT INTO telemetry.Medicion (DispositivoId, MensajeId, PotenciaW, InstanteUtc, RecibidoUtc, SesionSimulacionId, Revision, EnergiaKWh, Integrada)
        VALUES (@DispositivoId, @MensajeId, @PotenciaW, @InstanteUtc, @RecibidoUtc, @SesionSimulacionId, @Revision, @EnergiaIntervalo, @Integrada);
        SET @MedicionId = SCOPE_IDENTITY();

        -- Estado del sensor (RF-11): una muestra válida devuelve a activo un sensor desconectado; uno pendiente o con
        -- error de aprovisionamiento solo pasa a activo con una muestra de la revisión vigente (RF-32: Python ya la aplicó).
        -- La recepción real se registra siempre y la última lectura no retrocede.
        SET @CambioAActivo = CASE WHEN @EstadoSensor = N'activo' THEN 0
                                  WHEN @EstadoSensor = N'desconectado' OR @Revision = @RevVigente THEN 1 ELSE 0 END;
        IF @SesionSimulacionId IS NULL
            UPDATE devices.Dispositivo SET
                UltimaLecturaUtc = CASE WHEN UltimaLecturaUtc IS NULL OR UltimaLecturaUtc < @InstanteUtc THEN @InstanteUtc ELSE UltimaLecturaUtc END,
                UltimaRecepcionUtc = CASE WHEN UltimaRecepcionUtc IS NULL OR UltimaRecepcionUtc < @RecibidoUtc THEN @RecibidoUtc ELSE UltimaRecepcionUtc END,
                EstadoDesdeUtc = CASE WHEN @CambioAActivo = 1 THEN @RecibidoUtc ELSE EstadoDesdeUtc END,
                EstadoSensor = CASE WHEN @CambioAActivo = 1 THEN N'activo' ELSE EstadoSensor END
            WHERE DispositivoId = @DispositivoId;
        ELSE
            UPDATE simulation.DispositivoSimulacion SET
                UltimaLecturaUtc = CASE WHEN UltimaLecturaUtc IS NULL OR UltimaLecturaUtc < @InstanteUtc THEN @InstanteUtc ELSE UltimaLecturaUtc END,
                UltimaRecepcionUtc = CASE WHEN UltimaRecepcionUtc IS NULL OR UltimaRecepcionUtc < @RecibidoUtc THEN @RecibidoUtc ELSE UltimaRecepcionUtc END,
                EstadoDesdeUtc = CASE WHEN @CambioAActivo = 1 THEN @RecibidoUtc ELSE EstadoDesdeUtc END,
                EstadoSensor = CASE WHEN @CambioAActivo = 1 THEN N'activo' ELSE EstadoSensor END
            WHERE SesionSimulacionId = @SesionSimulacionId AND DispositivoId = @DispositivoId;

        -- Alerta por exceso del límite diario (RF-18): como máximo una por dispositivo, contexto y día local. Se decide con
        -- el bloqueo de la muestra tomado, así una reentrega o una muestra concurrente no crea otra (RNF-08). Se evalúa
        -- cada día que tocó el intervalo integrado; rige el límite del contexto (la copia, en una demostración).
        IF @SesionSimulacionId IS NULL
            SELECT @Limite = KWhDiarios FROM alerts.LimiteDiario WHERE DispositivoId = @DispositivoId;
        ELSE
            SELECT @Limite = LimiteKWh FROM simulation.DispositivoSimulacion
            WHERE SesionSimulacionId = @SesionSimulacionId AND DispositivoId = @DispositivoId;
        IF @Limite IS NOT NULL AND EXISTS (SELECT 1 FROM @tramos)
        BEGIN
            INSERT INTO alerts.Alerta (HogarId, DispositivoId, SesionSimulacionId, DiaLocal, LimiteKWh, ConsumoKWh, CreadaUtc)
            OUTPUT inserted.AlertaId INTO @alertas
            SELECT @HogarId, @DispositivoId, @SesionSimulacionId, d.DiaLocal, @Limite, d.EnergiaKWh, @RecibidoUtc
            FROM telemetry.AcumuladoDiario d
            WHERE d.DispositivoId = @DispositivoId
              AND ((@SesionSimulacionId IS NULL AND d.SesionSimulacionId IS NULL) OR d.SesionSimulacionId = @SesionSimulacionId)
              AND d.DiaLocal IN (SELECT DiaLocal FROM @tramos)
              AND d.EnergiaKWh > @Limite
              AND NOT EXISTS (SELECT 1 FROM alerts.Alerta a
                              WHERE a.DispositivoId = @DispositivoId AND a.DiaLocal = d.DiaLocal
                                AND ((@SesionSimulacionId IS NULL AND a.SesionSimulacionId IS NULL) OR a.SesionSimulacionId = @SesionSimulacionId));
            -- Si el intervalo cruzó la medianoche y ambos días superan el límite, se informa la última (la otra queda en la lista).
            SET @AlertaId = (SELECT MAX(AlertaId) FROM @alertas);
        END;

        -- Se lee antes de confirmar: con el bloqueo aún tomado, el total corresponde exactamente a esta muestra.
        DECLARE @ConsumoHoy decimal(18,9) = COALESCE((SELECT EnergiaKWh FROM telemetry.AcumuladoDiario
                         WHERE DispositivoId = @DispositivoId AND DiaLocal = CAST(DATEADD(hour, @Offset, @InstanteUtc) AS date)
                           AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId)),
                        CAST(0 AS decimal(18,9)));
        COMMIT TRANSACTION;

        SELECT CAST('INSERTADA' AS varchar(10)) AS Resultado, CAST(NULL AS nvarchar(100)) AS Motivo, @MedicionId AS MedicionId,
               @Integrada AS Integrada, @ConsumoHoy AS ConsumoHoyKWh, @CambioAActivo AS CambioAActivo, @RevVigente AS Revision,
               @AlertaId AS AlertaId, @ComandoId AS ComandoId;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        -- El mismo MensajeId con otro dispositivo o contexto no comparte el bloqueo: lo resuelve la restricción única.
        IF ERROR_NUMBER() IN (2627, 2601) AND ERROR_MESSAGE() LIKE '%UQ_Medicion_MensajeId%'
        BEGIN
            SELECT CAST('DUPLICADA' AS varchar(10)) AS Resultado, CAST(NULL AS nvarchar(100)) AS Motivo, CAST(NULL AS bigint) AS MedicionId,
                   CAST(0 AS bit) AS Integrada, CAST(0 AS decimal(18,9)) AS ConsumoHoyKWh, CAST(0 AS bit) AS CambioAActivo, CAST(COALESCE(@RevVigente, 0) AS bigint) AS Revision, CAST(NULL AS int) AS AlertaId, CAST(NULL AS uniqueidentifier) AS ComandoId;
            RETURN;
        END;
        THROW;
    END CATCH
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

CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_ELIMINAR
    @HogarId            int,
    @SesionSimulacionId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Estado nvarchar(15);

    BEGIN TRANSACTION;
    SELECT @Estado = Estado FROM simulation.SesionSimulacion WITH (UPDLOCK, HOLDLOCK)
    WHERE SesionSimulacionId = @SesionSimulacionId AND HogarId = @HogarId;

    IF @Estado IS NULL OR @Estado IN (N'iniciando', N'activa')
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST(CASE WHEN @Estado IS NULL THEN 'NO_ENCONTRADA' ELSE 'VIGENTE' END AS varchar(15)) AS Resultado;
        RETURN;
    END;

    DELETE FROM telemetry.Medicion WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM telemetry.AcumuladoHorario WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM telemetry.AcumuladoDiario WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM telemetry.ReferenciaIntegracion WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM alerts.Alerta WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM automation.Comando WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM automation.DisparoLimite WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM automation.EjecucionHorario WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM simulation.OperacionSimulacion WHERE SesionSimulacionId = @SesionSimulacionId AND Estado <> N'pendiente';
    DELETE FROM simulation.SesionSimulacion WHERE SesionSimulacionId = @SesionSimulacionId;   -- los pasos se borran en cascada
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(15)) AS Resultado;
END
GO

-- Columnas comunes de la vista de un dispositivo (DTO de XVI-F-3), con el apagado automático y el bloqueo (RF-25).
CREATE OR ALTER VIEW devices.VW_DISPOSITIVO_DETALLE
AS
SELECT d.DispositivoId, d.HogarId, d.Nombre, d.TipoId, t.Nombre AS Tipo, d.Habitacion,
       d.ControlRemotoHabilitado, t.Protegido, t.Controlable, d.EstadoConfirmado, d.EstadoSensor, d.Revision,
       d.UltimaLecturaUtc, d.EliminadoUtc,
       p.PotenciaBaseW, p.VariacionPct, p.PeriodoUso, p.Escenario,
       l.KWhDiarios AS LimiteKWh, l.Fuente AS LimiteFuente,
       d.ApagadoAutomatico, d.BloqueadoPorLimite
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
           PotenciaBaseW, VariacionPct, PeriodoUso, Escenario, LimiteKWh, LimiteFuente, ApagadoAutomatico, BloqueadoPorLimite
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
           PotenciaBaseW, VariacionPct, PeriodoUso, Escenario, LimiteKWh, LimiteFuente, ApagadoAutomatico, BloqueadoPorLimite
    FROM devices.VW_DISPOSITIVO_DETALLE
    WHERE HogarId = @HogarId AND DispositivoId = @DispositivoId AND EliminadoUtc IS NULL;
END
GO

-- Límite diario (RF-17): se crea o reemplaza; aplica desde la siguiente muestra. Resultado: OK | NO_ENCONTRADO.
CREATE OR ALTER PROCEDURE alerts.PRC_LIMITE_GUARDAR
    @HogarId       int,
    @DispositivoId int,
    @KWhDiarios    decimal(8,2),
    @Fuente        nvarchar(200) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF NOT EXISTS (SELECT 1 FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK)
                   WHERE DispositivoId = @DispositivoId AND HogarId = @HogarId AND EliminadoUtc IS NULL)
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('NO_ENCONTRADO' AS varchar(20)) AS Resultado;
        RETURN;
    END;
    UPDATE alerts.LimiteDiario SET KWhDiarios = @KWhDiarios, Fuente = NULLIF(LTRIM(RTRIM(@Fuente)), N'') WHERE DispositivoId = @DispositivoId;
    IF @@ROWCOUNT = 0
        INSERT INTO alerts.LimiteDiario (DispositivoId, KWhDiarios, Fuente) VALUES (@DispositivoId, @KWhDiarios, NULLIF(LTRIM(RTRIM(@Fuente)), N''));
    COMMIT TRANSACTION;
    SELECT CAST('OK' AS varchar(20)) AS Resultado;
END
GO

-- Control remoto y apagado automático (RF-24, RF-25). El backend es la barrera, no la interfaz.
-- Resultado: OK | NO_ENCONTRADO | PROTEGIDO (apagado automático en un tipo protegido) | NO_CONTROLABLE (el tipo no admite
-- control) | REQUIERE_CONTROL (apagado automático sin control remoto).
CREATE OR ALTER PROCEDURE devices.PRC_CONTROL_GUARDAR
    @HogarId                 int,
    @DispositivoId           int,
    @ControlRemotoHabilitado bit,
    @ApagadoAutomatico       bit
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Protegido bit, @Controlable bit, @Resultado varchar(20);
    BEGIN TRANSACTION;
    SELECT @Protegido = t.Protegido, @Controlable = t.Controlable
    FROM devices.Dispositivo d WITH (UPDLOCK, HOLDLOCK) JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
    WHERE d.DispositivoId = @DispositivoId AND d.HogarId = @HogarId AND d.EliminadoUtc IS NULL;

    SET @Resultado = CASE WHEN @Protegido IS NULL THEN 'NO_ENCONTRADO'
                          WHEN @ApagadoAutomatico = 1 AND @Protegido = 1 THEN 'PROTEGIDO'
                          WHEN @ControlRemotoHabilitado = 1 AND @Controlable = 0 THEN 'NO_CONTROLABLE'
                          WHEN @ApagadoAutomatico = 1 AND @ControlRemotoHabilitado = 0 THEN 'REQUIERE_CONTROL'
                          ELSE 'OK' END;
    IF @Resultado = 'OK'
        UPDATE devices.Dispositivo SET ControlRemotoHabilitado = @ControlRemotoHabilitado, ApagadoAutomatico = @ApagadoAutomatico
        WHERE DispositivoId = @DispositivoId;
    COMMIT TRANSACTION;
    SELECT @Resultado AS Resultado;
END
GO

-- Alertas del hogar en un contexto (RF-19): normal si la sesión es nula. Más recientes primero.
CREATE OR ALTER PROCEDURE alerts.PRC_ALERTA_LISTAR
    @HogarId            int,
    @SesionSimulacionId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (500) a.AlertaId, a.DispositivoId, d.Nombre AS Dispositivo, a.SesionSimulacionId, a.DiaLocal, a.LimiteKWh, a.ConsumoKWh,
           a.CreadaUtc, a.LeidaUtc
    FROM alerts.Alerta a JOIN devices.Dispositivo d ON d.DispositivoId = a.DispositivoId
    WHERE a.HogarId = @HogarId
      AND ((@SesionSimulacionId IS NULL AND a.SesionSimulacionId IS NULL) OR a.SesionSimulacionId = @SesionSimulacionId)
    ORDER BY a.CreadaUtc DESC, a.AlertaId DESC;
END
GO

CREATE OR ALTER PROCEDURE alerts.PRC_ALERTA_OBTENER
    @HogarId  int,
    @AlertaId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT a.AlertaId, a.DispositivoId, d.Nombre AS Dispositivo, a.SesionSimulacionId, a.DiaLocal, a.LimiteKWh, a.ConsumoKWh,
           a.CreadaUtc, a.LeidaUtc
    FROM alerts.Alerta a JOIN devices.Dispositivo d ON d.DispositivoId = a.DispositivoId
    WHERE a.HogarId = @HogarId AND a.AlertaId = @AlertaId;
END
GO

-- Marca leída sin borrar (RF-19); conserva la primera fecha de lectura. Resultado: OK | NO_ENCONTRADA.
CREATE OR ALTER PROCEDURE alerts.PRC_ALERTA_MARCAR_LEIDA
    @HogarId  int,
    @AlertaId int,
    @AhoraUtc datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE alerts.Alerta SET LeidaUtc = COALESCE(LeidaUtc, @AhoraUtc) WHERE AlertaId = @AlertaId AND HogarId = @HogarId;
    SELECT CAST(CASE WHEN @@ROWCOUNT = 0 THEN 'NO_ENCONTRADA' ELSE 'OK' END AS varchar(20)) AS Resultado;
END
GO
