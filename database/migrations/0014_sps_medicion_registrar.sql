-- Incremento 2: registro de una muestra con integración energética (RF-09, RF-10; XVI-A, XVI-B).
-- En una sola transacción, serializada por dispositivo y contexto con sp_getapplock: valida pertenencia, baja lógica,
-- contexto y revisión; deduplica por MensajeId; integra el intervalo contra la muestra de referencia (Δt < 15 s, con la
-- potencia de la muestra inicial), lo reparte en cada frontera de hora local (y por lo tanto en la medianoche) y
-- actualiza los acumulados horario y diario y el estado del sensor. La hora local es la de Costa Rica, UTC−6 sin horario
-- de verano (RNF-10). Una muestra con instante igual o anterior a la referencia se guarda sin integrarse y va a la bitácora.
-- Resultado: INSERTADA | DUPLICADA | RECHAZADA (con Motivo), con la revisión vigente del contexto.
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
    DECLARE @tramos TABLE (HoraLocal datetime2(0) NOT NULL PRIMARY KEY, DiaLocal date NOT NULL, Ms bigint NOT NULL,
                           EnergiaKWh decimal(18,9) NOT NULL, Segundos decimal(12,3) NOT NULL);

    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC sp_getapplock @Resource = @Recurso, @LockMode = 'Exclusive', @LockOwner = 'Transaction';

        -- Validación (RF-09). La fila del dispositivo queda bloqueada para que una baja concurrente espere.
        IF @SesionSimulacionId IS NULL
            SELECT @HogarReal = HogarId, @Eliminado = EliminadoUtc, @RevVigente = Revision, @EstadoSensor = EstadoSensor
            FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE DispositivoId = @DispositivoId;
        ELSE
            SELECT @HogarReal = HogarId, @Eliminado = EliminadoUtc
            FROM devices.Dispositivo WITH (HOLDLOCK) WHERE DispositivoId = @DispositivoId;

        IF @HogarReal IS NULL SET @Motivo = N'dispositivo inexistente';
        ELSE IF @Eliminado IS NOT NULL SET @Motivo = N'dispositivo eliminado';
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
                   CAST(0 AS bit) AS Integrada, CAST(0 AS decimal(18,9)) AS ConsumoHoyKWh, CAST(0 AS bit) AS CambioAActivo, CAST(COALESCE(@RevVigente, 0) AS bigint) AS Revision;
            RETURN;
        END;

        IF EXISTS (SELECT 1 FROM telemetry.Medicion WHERE MensajeId = @MensajeId)
        BEGIN
            COMMIT TRANSACTION;
            SELECT CAST('DUPLICADA' AS varchar(10)) AS Resultado, CAST(NULL AS nvarchar(100)) AS Motivo, CAST(NULL AS bigint) AS MedicionId,
                   CAST(0 AS bit) AS Integrada, CAST(0 AS decimal(18,9)) AS ConsumoHoyKWh, CAST(0 AS bit) AS CambioAActivo, CAST(COALESCE(@RevVigente, 0) AS bigint) AS Revision;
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

        -- Se lee antes de confirmar: con el bloqueo aún tomado, el total corresponde exactamente a esta muestra.
        DECLARE @ConsumoHoy decimal(18,9) = COALESCE((SELECT EnergiaKWh FROM telemetry.AcumuladoDiario
                         WHERE DispositivoId = @DispositivoId AND DiaLocal = CAST(DATEADD(hour, @Offset, @InstanteUtc) AS date)
                           AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId)),
                        CAST(0 AS decimal(18,9)));
        COMMIT TRANSACTION;

        SELECT CAST('INSERTADA' AS varchar(10)) AS Resultado, CAST(NULL AS nvarchar(100)) AS Motivo, @MedicionId AS MedicionId,
               @Integrada AS Integrada, @ConsumoHoy AS ConsumoHoyKWh, @CambioAActivo AS CambioAActivo, @RevVigente AS Revision;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        -- El mismo MensajeId con otro dispositivo o contexto no comparte el bloqueo: lo resuelve la restricción única.
        IF ERROR_NUMBER() IN (2627, 2601) AND ERROR_MESSAGE() LIKE '%UQ_Medicion_MensajeId%'
        BEGIN
            SELECT CAST('DUPLICADA' AS varchar(10)) AS Resultado, CAST(NULL AS nvarchar(100)) AS Motivo, CAST(NULL AS bigint) AS MedicionId,
                   CAST(0 AS bit) AS Integrada, CAST(0 AS decimal(18,9)) AS ConsumoHoyKWh, CAST(0 AS bit) AS CambioAActivo, CAST(COALESCE(@RevVigente, 0) AS bigint) AS Revision;
            RETURN;
        END;
        THROW;
    END CATCH
END
GO

-- La eliminación de la cuenta (RF-29) borra también los datos del incremento 2: acumulados, referencias y demostraciones.
CREATE OR ALTER PROCEDURE [identity].PRC_CUENTA_ELIMINAR
    @UsuarioId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @d TABLE (DispositivoId int PRIMARY KEY);
    DECLARE @HogarId int;

    BEGIN TRANSACTION;
    -- Orden de bloqueo común: Usuario, luego Hogar (las altas de dispositivos bloquean el hogar), luego el resto.
    SELECT @UsuarioId = UsuarioId FROM [identity].Usuario WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    SELECT @HogarId = HogarId FROM households.Hogar WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    -- Los dispositivos se bloquean antes que sus mediciones y acumulados: es el mismo orden que usa
    -- telemetry.PRC_MEDICION_REGISTRAR (dispositivo y después acumulados), así no se forma un ciclo.
    INSERT INTO @d (DispositivoId)
    SELECT DispositivoId FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE HogarId = @HogarId;

    DELETE m FROM telemetry.Medicion m JOIN @d x ON x.DispositivoId = m.DispositivoId;
    DELETE a FROM telemetry.AcumuladoHorario a JOIN @d x ON x.DispositivoId = a.DispositivoId;
    DELETE a FROM telemetry.AcumuladoDiario a JOIN @d x ON x.DispositivoId = a.DispositivoId;
    DELETE r FROM telemetry.ReferenciaIntegracion r JOIN @d x ON x.DispositivoId = r.DispositivoId;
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

-- PRC_MEDICION_REGISTRAR reemplaza a la inserción y a la consulta de contexto de la fase 0, que quedan sin uso.
DROP PROCEDURE IF EXISTS telemetry.PRC_MEDICION_INSERT;
DROP PROCEDURE IF EXISTS devices.PRC_DISPOSITIVO_GET_CONTEXTO;
GO
