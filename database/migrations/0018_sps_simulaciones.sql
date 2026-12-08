-- Incremento 2: sesiones de demostración acelerada (RF-35, RNF-16; XVI-G-5; H-020).
-- La sesión copia la configuración de 1 a 6 dispositivos sin modificar el dispositivo base; sus mediciones y acumulados
-- llevan el SesionSimulacionId y nunca se mezclan con el modo normal. Python genera las muestras en tiempo virtual y
-- avanza por pasos de 5 s virtuales; el backend confirma un paso cuando integró las muestras que Python declaró para él
-- (crédito), de modo que la energía no depende de la velocidad. Sin actividad del simulador durante el plazo, la sesión
-- queda interrumpida. Las órdenes start/stop para Python usan un outbox con reenvío, como las de los sensores.

ALTER TABLE simulation.SesionSimulacion ADD UltimaActividadUtc datetime2(3) NULL;
GO

-- Outbox de órdenes para Python (energy/v1/simulations/config). Sin FK a la sesión: la eliminación de la cuenta borra
-- la sesión y la orden pendiente se descarta al no encontrarla.
CREATE TABLE simulation.OperacionSimulacion (
    OperacionId        uniqueidentifier NOT NULL CONSTRAINT PK_OperacionSimulacion PRIMARY KEY,
    SesionSimulacionId uniqueidentifier NOT NULL,
    HogarId            int              NOT NULL,
    Accion             nvarchar(10)     NOT NULL,
    Estado             nvarchar(15)     NOT NULL,
    CreadoUtc          datetime2(3)     NOT NULL,
    UltimoEnvioUtc     datetime2(3)     NULL,
    Intentos           int              NOT NULL CONSTRAINT DF_OperacionSimulacion_Intentos DEFAULT 0,
    ConfirmadoUtc      datetime2(3)     NULL,
    CONSTRAINT CK_OperacionSimulacion_Accion CHECK (Accion IN (N'start', N'stop')),
    CONSTRAINT CK_OperacionSimulacion_Estado CHECK (Estado IN (N'pendiente', N'confirmada', N'rechazada', N'reemplazada', N'vencida'))
);
CREATE INDEX IX_OperacionSimulacion_Pendientes ON simulation.OperacionSimulacion (Estado, UltimoEnvioUtc) WHERE Estado = N'pendiente';
CREATE INDEX IX_OperacionSimulacion_Sesion ON simulation.OperacionSimulacion (SesionSimulacionId);

-- Pasos de 5 s virtuales que Python declaró (tick-ack) con la cantidad de muestras que publicó para cada uno.
CREATE TABLE simulation.PasoSimulacion (
    SesionSimulacionId uniqueidentifier NOT NULL CONSTRAINT FK_PasoSimulacion_Sesion REFERENCES simulation.SesionSimulacion (SesionSimulacionId) ON DELETE CASCADE,
    Tick               bigint           NOT NULL,
    InstanteVirtualUtc datetime2(3)     NOT NULL,
    Muestras           int              NOT NULL,
    RecibidoUtc        datetime2(3)     NOT NULL,
    ConfirmadoUtc      datetime2(3)     NULL,
    CONSTRAINT PK_PasoSimulacion PRIMARY KEY (SesionSimulacionId, Tick),
    CONSTRAINT CK_PasoSimulacion_Tick CHECK (Tick >= 0),
    CONSTRAINT CK_PasoSimulacion_Muestras CHECK (Muestras BETWEEN 0 AND 6)
);

-- Conteo de muestras de un paso: todas las de la sesión en el mismo instante virtual.
CREATE INDEX IX_Medicion_Sesion_Instante ON telemetry.Medicion (SesionSimulacionId, InstanteUtc) INCLUDE (DispositivoId, Integrada)
    WHERE SesionSimulacionId IS NOT NULL;
GO

-- Columnas públicas de una sesión (GET /simulations/{id}, /simulations/active y el resumen por SignalR).
CREATE OR ALTER VIEW simulation.VW_SESION AS
SELECT SesionSimulacionId AS Id, HogarId, Estado, Velocidad, VelocidadEfectiva, InicioVirtualUtc, InstanteVirtualUtc,
       InicioRealUtc, FinUtc, UltimoTickConfirmado, Revision
FROM simulation.SesionSimulacion;
GO

-- Crea la sesión con la copia de la configuración y encola la orden start. Resultado: OK | CANTIDAD_INVALIDA |
-- DISPOSITIVO_INVALIDO (repetido, inexistente, de otro hogar o eliminado) | VELOCIDAD_INVALIDA | ACTIVA_EXISTENTE.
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
               l.KWhDiarios, N'[]', t.Protegido, d.ControlRemotoHabilitado, d.ApagadoAutomatico, d.EstadoConfirmado, 0, p.Escenario, 1,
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

CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_GET
    @HogarId            int,
    @SesionSimulacionId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SELECT * FROM simulation.VW_SESION WHERE Id = @SesionSimulacionId AND HogarId = @HogarId;
END
GO

-- La sesión vigente (iniciando o activa) del hogar, si la hay.
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_ACTIVA
    @HogarId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT * FROM simulation.VW_SESION WHERE HogarId = @HogarId AND Estado IN (N'iniciando', N'activa');
END
GO

-- Todas las sesiones vigentes: heartbeat de avance y inventario para Python (sync/response).
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_ACTIVAS
AS
BEGIN
    SET NOCOUNT ON;
    SELECT * FROM simulation.VW_SESION WHERE Estado IN (N'iniciando', N'activa') ORDER BY InicioRealUtc;
END
GO

-- Copia de la configuración de cada dispositivo de la sesión, con la forma de la configuración de un sensor.
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_DISPOSITIVOS
    @SesionSimulacionId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SELECT s.HogarId, d.DispositivoId, d.Revision,
           CAST(JSON_VALUE(d.PerfilJson, '$.potenciaBaseW') AS decimal(8,2)) AS PotenciaBaseW,
           CAST(JSON_VALUE(d.PerfilJson, '$.variacionPct') AS decimal(5,2)) AS VariacionPct,
           CAST(JSON_VALUE(d.PerfilJson, '$.periodosUso') AS nvarchar(100)) AS PeriodoUso,
           d.Escenario, d.EstadoConfirmado, d.BloqueadoPorLimite, d.Protegido, d.EstadoSensor, d.UltimaLecturaUtc
    FROM simulation.DispositivoSimulacion d
    JOIN simulation.SesionSimulacion s ON s.SesionSimulacionId = d.SesionSimulacionId
    WHERE d.SesionSimulacionId = @SesionSimulacionId
    ORDER BY d.DispositivoId;
END
GO

-- Confirma los pasos contiguos siguientes al último confirmado cuyas muestras declaradas ya están integradas. Se llama
-- dentro de una transacción que ya tiene la sesión bloqueada con UPDLOCK. @Avanzo = 1 si confirmó al menos un paso.
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_CONFIRMAR_PASOS
    @SesionSimulacionId uniqueidentifier,
    @AhoraUtc           datetime2(3),
    @Avanzo             bit OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Siguiente bigint, @Instante datetime2(3), @Muestras int, @Ultimo bigint;
    SET @Avanzo = 0;
    SELECT @Ultimo = UltimoTickConfirmado FROM simulation.SesionSimulacion WHERE SesionSimulacionId = @SesionSimulacionId;
    SET @Siguiente = COALESCE(@Ultimo + 1, 0);

    WHILE 1 = 1
    BEGIN
        SET @Instante = NULL;
        SELECT @Instante = InstanteVirtualUtc, @Muestras = Muestras FROM simulation.PasoSimulacion
        WHERE SesionSimulacionId = @SesionSimulacionId AND Tick = @Siguiente;
        IF @Instante IS NULL BREAK;
        -- Solo cuentan las muestras integradas: una que llegó fuera de orden se guarda sin energía y no completa el
        -- paso (la sesión se interrumpe en vez de confirmar energía que falta).
        IF (SELECT COUNT(DISTINCT DispositivoId) FROM telemetry.Medicion
            WHERE SesionSimulacionId = @SesionSimulacionId AND InstanteUtc = @Instante AND Integrada = 1) < @Muestras BREAK;

        UPDATE simulation.PasoSimulacion SET ConfirmadoUtc = @AhoraUtc WHERE SesionSimulacionId = @SesionSimulacionId AND Tick = @Siguiente;
        UPDATE simulation.SesionSimulacion
        SET UltimoTickConfirmado = @Siguiente, InstanteVirtualUtc = @Instante, UltimaActividadUtc = @AhoraUtc,
            Estado = CASE WHEN Estado = N'iniciando' THEN N'activa' ELSE Estado END
        WHERE SesionSimulacionId = @SesionSimulacionId;
        SET @Avanzo = 1;
        SET @Siguiente += 1;
    END;

    -- Velocidad efectiva: Δ virtual ÷ Δ real de los pasos confirmados en los últimos 10 s reales.
    IF @Avanzo = 1
    BEGIN
        DECLARE @v0 datetime2(3), @v1 datetime2(3), @r0 datetime2(3), @r1 datetime2(3);
        SELECT @v0 = MIN(InstanteVirtualUtc), @v1 = MAX(InstanteVirtualUtc), @r0 = MIN(ConfirmadoUtc), @r1 = MAX(ConfirmadoUtc)
        FROM simulation.PasoSimulacion
        WHERE SesionSimulacionId = @SesionSimulacionId AND ConfirmadoUtc >= DATEADD(second, -10, @AhoraUtc);
        IF DATEDIFF_BIG(millisecond, @r0, @r1) >= 1000
            UPDATE simulation.SesionSimulacion
            SET VelocidadEfectiva = CAST(CAST(DATEDIFF_BIG(millisecond, @v0, @v1) AS decimal(19,3)) / DATEDIFF_BIG(millisecond, @r0, @r1) AS decimal(9,2))
            WHERE SesionSimulacionId = @SesionSimulacionId;
    END;
END
GO

-- Python declara un paso (energy/v1/simulations/tick-ack): instante virtual y cantidad de muestras publicadas. Un paso
-- con instante que no corresponde a InicioVirtual + 5 s × tick, o de una sesión no vigente, se ignora.
-- Resultado: OK | IGNORADO, con el progreso de la sesión.
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_TICK_ACK
    @SesionSimulacionId uniqueidentifier,
    @Tick               bigint,
    @InstanteVirtualUtc datetime2(3),
    @Muestras           int,
    @AhoraUtc           datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Estado nvarchar(15), @Inicio datetime2(3), @Avanzo bit;

    BEGIN TRANSACTION;
    SELECT @Estado = Estado, @Inicio = InicioVirtualUtc FROM simulation.SesionSimulacion WITH (UPDLOCK, HOLDLOCK)
    WHERE SesionSimulacionId = @SesionSimulacionId;

    IF @Estado IS NULL OR @Estado NOT IN (N'iniciando', N'activa') OR @Tick < 0 OR @Muestras NOT BETWEEN 0 AND 6
       OR @InstanteVirtualUtc <> DATEADD(second, CAST(5 * @Tick AS int), @Inicio)
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('IGNORADO' AS varchar(10)) AS Resultado, CAST(NULL AS uniqueidentifier) AS SesionSimulacionId, CAST(NULL AS int) AS HogarId,
               CAST(NULL AS nvarchar(15)) AS Estado, CAST(NULL AS bigint) AS UltimoTickConfirmado, CAST(NULL AS datetime2(3)) AS InstanteVirtualUtc,
               CAST(NULL AS decimal(9,2)) AS VelocidadEfectiva;
        RETURN;
    END;

    IF NOT EXISTS (SELECT 1 FROM simulation.PasoSimulacion WHERE SesionSimulacionId = @SesionSimulacionId AND Tick = @Tick)
    BEGIN
        INSERT INTO simulation.PasoSimulacion (SesionSimulacionId, Tick, InstanteVirtualUtc, Muestras, RecibidoUtc)
        VALUES (@SesionSimulacionId, @Tick, @InstanteVirtualUtc, @Muestras, @AhoraUtc);
        -- Un paso nuevo prueba que Python sigue corriendo la sesión: la orden start ya no hace falta.
        UPDATE simulation.SesionSimulacion SET UltimaActividadUtc = @AhoraUtc,
               Estado = CASE WHEN Estado = N'iniciando' THEN N'activa' ELSE Estado END
        WHERE SesionSimulacionId = @SesionSimulacionId;
        UPDATE simulation.OperacionSimulacion SET Estado = N'confirmada', ConfirmadoUtc = @AhoraUtc
        WHERE SesionSimulacionId = @SesionSimulacionId AND Accion = N'start' AND Estado = N'pendiente';
    END;

    EXEC simulation.PRC_SIMULACION_CONFIRMAR_PASOS @SesionSimulacionId, @AhoraUtc, @Avanzo OUTPUT;
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(10)) AS Resultado, Id AS SesionSimulacionId, HogarId, Estado, UltimoTickConfirmado, InstanteVirtualUtc, VelocidadEfectiva
    FROM simulation.VW_SESION WHERE Id = @SesionSimulacionId;
END
GO

-- Trabajo periódico (cada 1 s): confirma pasos cuyas muestras llegaron después del tick-ack, interrumpe las sesiones sin
-- actividad del simulador durante @PlazoSegundos (encola stop) y vence las órdenes stop que nadie confirmó en 5 minutos.
-- Devuelve las sesiones que cambiaron.
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_AVANZAR
    @AhoraUtc      datetime2(3),
    @PlazoSegundos int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @cambios TABLE (SesionSimulacionId uniqueidentifier PRIMARY KEY);
    DECLARE @vigentes TABLE (SesionSimulacionId uniqueidentifier PRIMARY KEY);
    DECLARE @Id uniqueidentifier, @Avanzo bit;

    INSERT INTO @vigentes SELECT SesionSimulacionId FROM simulation.SesionSimulacion WHERE Estado IN (N'iniciando', N'activa');
    WHILE EXISTS (SELECT 1 FROM @vigentes)
    BEGIN
        SELECT TOP (1) @Id = SesionSimulacionId FROM @vigentes;
        DELETE FROM @vigentes WHERE SesionSimulacionId = @Id;

        BEGIN TRANSACTION;
        DECLARE @Estado nvarchar(15) = NULL, @Actividad datetime2(3);
        SELECT @Estado = Estado, @Actividad = COALESCE(UltimaActividadUtc, InicioRealUtc)
        FROM simulation.SesionSimulacion WITH (UPDLOCK, HOLDLOCK) WHERE SesionSimulacionId = @Id;
        IF @Estado IN (N'iniciando', N'activa')
        BEGIN
            EXEC simulation.PRC_SIMULACION_CONFIRMAR_PASOS @Id, @AhoraUtc, @Avanzo OUTPUT;
            IF @Avanzo = 1 INSERT INTO @cambios VALUES (@Id);
            ELSE IF @Actividad <= DATEADD(second, -@PlazoSegundos, @AhoraUtc)
            BEGIN
                UPDATE simulation.SesionSimulacion SET Estado = N'interrumpida', FinUtc = @AhoraUtc WHERE SesionSimulacionId = @Id;
                UPDATE simulation.OperacionSimulacion SET Estado = N'reemplazada'
                WHERE SesionSimulacionId = @Id AND Estado = N'pendiente';
                INSERT INTO simulation.OperacionSimulacion (OperacionId, SesionSimulacionId, HogarId, Accion, Estado, CreadoUtc)
                SELECT NEWID(), @Id, HogarId, N'stop', N'pendiente', @AhoraUtc FROM simulation.SesionSimulacion WHERE SesionSimulacionId = @Id;
                INSERT INTO @cambios VALUES (@Id);
            END;
        END;
        COMMIT TRANSACTION;
    END;

    UPDATE simulation.OperacionSimulacion SET Estado = N'vencida'
    WHERE Estado = N'pendiente' AND Accion = N'stop' AND CreadoUtc <= DATEADD(minute, -5, @AhoraUtc);

    SELECT CAST('OK' AS varchar(10)) AS Resultado, s.Id AS SesionSimulacionId, s.HogarId, s.Estado, s.UltimoTickConfirmado,
           s.InstanteVirtualUtc, s.VelocidadEfectiva
    FROM simulation.VW_SESION s JOIN @cambios c ON c.SesionSimulacionId = s.Id;
END
GO

-- Órdenes por enviar: pendientes cuyo último envío tiene al menos @ReintentoSegundos. Marca el envío. Un start de una
-- sesión que ya no existe se descarta; un stop se envía igual (la sesión pudo eliminarse justo después de detenerla).
CREATE OR ALTER PROCEDURE simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR
    @AhoraUtc          datetime2(3),
    @ReintentoSegundos int
AS
BEGIN
    SET NOCOUNT ON;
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

-- Acuse de Python a una orden (energy/v1/simulations/ack): applied o ignored la confirman; error la rechaza y, si era
-- start, interrumpe la sesión. Resultado: CONFIRMADA | RECHAZADA | IGNORADO, con el estado de la sesión.
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_ACUSE
    @OperacionId        uniqueidentifier,
    @SesionSimulacionId uniqueidentifier,
    @Resultado          nvarchar(10),
    @AhoraUtc           datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Accion nvarchar(10), @EstadoOp nvarchar(15), @x uniqueidentifier;

    BEGIN TRANSACTION;
    -- Orden de bloqueo común: la sesión, después su orden.
    SELECT @x = SesionSimulacionId FROM simulation.SesionSimulacion WITH (UPDLOCK, HOLDLOCK) WHERE SesionSimulacionId = @SesionSimulacionId;
    SELECT @Accion = Accion, @EstadoOp = Estado FROM simulation.OperacionSimulacion WITH (UPDLOCK, HOLDLOCK)
    WHERE OperacionId = @OperacionId AND SesionSimulacionId = @SesionSimulacionId;

    IF @x IS NULL OR @Accion IS NULL OR @EstadoOp <> N'pendiente' OR @Resultado NOT IN (N'applied', N'ignored', N'error')
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('IGNORADO' AS varchar(10)) AS Resultado, CAST(NULL AS int) AS HogarId, CAST(NULL AS nvarchar(15)) AS Estado;
        RETURN;
    END;

    UPDATE simulation.OperacionSimulacion
    SET Estado = CASE WHEN @Resultado = N'error' THEN N'rechazada' ELSE N'confirmada' END, ConfirmadoUtc = @AhoraUtc
    WHERE OperacionId = @OperacionId;

    IF @Accion = N'start'
        UPDATE simulation.SesionSimulacion
        SET Estado = CASE WHEN @Resultado = N'error' THEN N'interrumpida' ELSE N'activa' END,
            FinUtc = CASE WHEN @Resultado = N'error' THEN @AhoraUtc ELSE FinUtc END,
            UltimaActividadUtc = @AhoraUtc
        WHERE SesionSimulacionId = @SesionSimulacionId AND Estado IN (N'iniciando', N'activa');
    COMMIT TRANSACTION;

    SELECT CAST(CASE WHEN @Resultado = N'error' THEN 'RECHAZADA' ELSE 'CONFIRMADA' END AS varchar(10)) AS Resultado, HogarId, Estado
    FROM simulation.SesionSimulacion WHERE SesionSimulacionId = @SesionSimulacionId;
END
GO

-- Detiene la sesión vigente: queda cerrada, rechaza nuevas lecturas y se encola la orden stop.
-- Resultado: OK | SIN_CAMBIO (ya había terminado) | NO_ENCONTRADA.
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_DETENER
    @HogarId            int,
    @SesionSimulacionId uniqueidentifier,
    @AhoraUtc           datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Estado nvarchar(15);

    BEGIN TRANSACTION;
    SELECT @Estado = Estado FROM simulation.SesionSimulacion WITH (UPDLOCK, HOLDLOCK)
    WHERE SesionSimulacionId = @SesionSimulacionId AND HogarId = @HogarId;

    IF @Estado IS NULL OR @Estado NOT IN (N'iniciando', N'activa')
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST(CASE WHEN @Estado IS NULL THEN 'NO_ENCONTRADA' ELSE 'SIN_CAMBIO' END AS varchar(15)) AS Resultado;
        RETURN;
    END;

    UPDATE simulation.SesionSimulacion SET Estado = N'cerrada', FinUtc = @AhoraUtc WHERE SesionSimulacionId = @SesionSimulacionId;
    UPDATE simulation.OperacionSimulacion SET Estado = N'reemplazada' WHERE SesionSimulacionId = @SesionSimulacionId AND Estado = N'pendiente';
    INSERT INTO simulation.OperacionSimulacion (OperacionId, SesionSimulacionId, HogarId, Accion, Estado, CreadoUtc)
    VALUES (NEWID(), @SesionSimulacionId, @HogarId, N'stop', N'pendiente', @AhoraUtc);
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(15)) AS Resultado;
END
GO

-- Elimina una sesión terminada con todos sus datos (mediciones, acumulados, referencias, copias y pasos); el modo normal
-- y las demás sesiones no se tocan. Resultado: OK | VIGENTE | NO_ENCONTRADA.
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
    DELETE FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @SesionSimulacionId;
    DELETE FROM simulation.OperacionSimulacion WHERE SesionSimulacionId = @SesionSimulacionId AND Estado <> N'pendiente';
    DELETE FROM simulation.SesionSimulacion WHERE SesionSimulacionId = @SesionSimulacionId;   -- los pasos se borran en cascada
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(15)) AS Resultado;
END
GO
