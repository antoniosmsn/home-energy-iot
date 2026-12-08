-- Correcciones de la revisión final del incremento 2 (antes de v0.2). Los scripts 0014–0018 no se editan: aquí se
-- redefinen los procedimientos afectados.
--  * PRC_MEDICION_REGISTRAR: la baja del equipo base no rechaza las muestras de una demostración en curso (su copia
--    rige); antes el paso no se confirmaba y la sesión se interrumpía a los 30 s.
--  * PRC_CUENTA_ELIMINAR: encola el stop de las demostraciones vigentes antes de borrarlas.
--  * PRC_OPERACION_SIMULACION_POR_ENVIAR: prioridad baja ante interbloqueos con DETENER.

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

CREATE OR ALTER PROCEDURE simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR
    @AhoraUtc          datetime2(3),
    @ReintentoSegundos int
AS
BEGIN
    SET NOCOUNT ON;
    -- Este SP bloquea órdenes y después lee sesiones; DETENER y ACUSE bloquean la sesión y después sus órdenes. Ante un
    -- interbloqueo pierde el trabajador, que reintenta al segundo siguiente, y no la acción de la persona usuaria.
    SET DEADLOCK_PRIORITY LOW;
    DECLARE @ops TABLE (OperacionId uniqueidentifier PRIMARY KEY, SesionSimulacionId uniqueidentifier, HogarId int, Accion nvarchar(10));

    UPDATE o SET Estado = N'reemplazada'
    FROM simulation.OperacionSimulacion o WITH (READPAST)
    WHERE o.Estado = N'pendiente' AND o.Accion = N'start'
      AND NOT EXISTS (SELECT 1 FROM simulation.SesionSimulacion s WHERE s.SesionSimulacionId = o.SesionSimulacionId);

    UPDATE simulation.OperacionSimulacion WITH (READPAST)
    SET UltimoEnvioUtc = @AhoraUtc, Intentos = Intentos + 1
    OUTPUT inserted.OperacionId, inserted.SesionSimulacionId, inserted.HogarId, inserted.Accion INTO @ops
    WHERE Estado = N'pendiente'
      AND (UltimoEnvioUtc IS NULL OR UltimoEnvioUtc <= DATEADD(second, -@ReintentoSegundos, @AhoraUtc));

    SELECT o.OperacionId, o.SesionSimulacionId, o.HogarId, o.Accion, s.Velocidad, s.InicioVirtualUtc, s.Revision, s.UltimoTickConfirmado
    FROM @ops o LEFT JOIN simulation.SesionSimulacion s ON s.SesionSimulacionId = o.SesionSimulacionId
    ORDER BY s.InicioRealUtc, o.Accion DESC;
END
GO
