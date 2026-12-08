-- Incremento 3, tarea 3: apagado automático por límite (RF-25; CP-07, CP-21, RNF-13). Redefine
-- PRC_MEDICION_REGISTRAR para que, con el bloqueo de la muestra tomado, cree la orden apagar de origen limite (una por
-- dispositivo, contexto y día local, registrada en automation.DisparoLimite) y devuelva su ComandoId.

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

        -- Apagado automático por límite (RF-25): si el día superó el límite, el contexto tiene el apagado automático
        -- habilitado y el equipo no es protegido, se crea una sola orden apagar por dispositivo, contexto y día. Va en la
        -- misma transacción que la muestra y con su bloqueo, así una reentrega o una muestra concurrente no la duplica
        -- (RNF-08, RNF-13). Sustituye cualquier comando pendiente del mismo dispositivo y contexto (XVI-F-5).
        IF @Limite IS NOT NULL AND EXISTS (SELECT 1 FROM @tramos)
        BEGIN
            DECLARE @ApagadoAuto bit, @ProtegidoCtx bit, @DiaDisparo date, @NuevoComando uniqueidentifier, @ResComando varchar(30);
            IF @SesionSimulacionId IS NULL
                SELECT @ApagadoAuto = d.ApagadoAutomatico, @ProtegidoCtx = t.Protegido
                FROM devices.Dispositivo d JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
                WHERE d.DispositivoId = @DispositivoId;
            ELSE
                SELECT @ApagadoAuto = ApagadoAutomatico, @ProtegidoCtx = Protegido FROM simulation.DispositivoSimulacion
                WHERE SesionSimulacionId = @SesionSimulacionId AND DispositivoId = @DispositivoId;

            SELECT @DiaDisparo = MAX(d.DiaLocal)
            FROM telemetry.AcumuladoDiario d
            WHERE d.DispositivoId = @DispositivoId
              AND ((@SesionSimulacionId IS NULL AND d.SesionSimulacionId IS NULL) OR d.SesionSimulacionId = @SesionSimulacionId)
              AND d.DiaLocal IN (SELECT DiaLocal FROM @tramos)
              AND d.EnergiaKWh > @Limite
              AND NOT EXISTS (SELECT 1 FROM automation.DisparoLimite x
                              WHERE x.DispositivoId = @DispositivoId AND x.DiaLocal = d.DiaLocal
                                AND ((@SesionSimulacionId IS NULL AND x.SesionSimulacionId IS NULL) OR x.SesionSimulacionId = @SesionSimulacionId));

            IF @ApagadoAuto = 1 AND @ProtegidoCtx = 0 AND @DiaDisparo IS NOT NULL
            BEGIN
                SET @NuevoComando = NEWID();
                -- En una demostración la orden lleva el instante virtual de la muestra que la causó (barrera del reloj).
                DECLARE @InstanteVirtual datetime2(3) = CASE WHEN @SesionSimulacionId IS NULL THEN NULL ELSE @InstanteUtc END;
                EXEC automation.PRC_COMANDO_CREAR_INTERNO @NuevoComando, @HogarId, @DispositivoId, @SesionSimulacionId, N'apagar', N'limite', 0,
                     NULL, @InstanteVirtual, @RecibidoUtc, @ResComando OUTPUT;
                IF @ResComando = 'CREADO'
                BEGIN
                    INSERT INTO automation.DisparoLimite (DispositivoId, SesionSimulacionId, DiaLocal, ComandoId, CreadoUtc)
                    VALUES (@DispositivoId, @SesionSimulacionId, @DiaDisparo, @NuevoComando, @RecibidoUtc);
                    SET @ComandoId = @NuevoComando;
                END;
            END;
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
