-- Incremento 3, tarea 7: alertas, comandos y horarios aislados en las demostraciones (RF-35, RNF-16; CP-20).
-- La copia de la sesión lleva sus horarios activos; se ejecutan con el reloj virtual de la sesión, que no avanza más
-- allá de un comando pendiente ni de una ocurrencia de horario sin evaluar. Detener la sesión vence sus comandos.

-- Igual que en 0018, pero la copia lleva los horarios activos del dispositivo (con su horarioId) en HorariosJson.
-- La copia empieza con su propia secuencia de comandos (0) y sin bloqueo: la demostración es otro día, en su reloj.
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
               t.Protegido, d.ControlRemotoHabilitado, d.ApagadoAutomatico, d.EstadoConfirmado, 0, p.Escenario, 1,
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

-- Próxima ocurrencia (UTC) de los horarios de la copia de la sesión posterior a @DesdeUtc, o NULL si no tiene horarios.
-- Un horario semanal con algún día marcado ocurre dentro de los 8 días siguientes.
CREATE OR ALTER FUNCTION simulation.FN_PROXIMO_HORARIO_SESION (@SesionSimulacionId uniqueidentifier, @DesdeUtc datetime2(3))
RETURNS TABLE
AS
RETURN
    SELECT MIN(o.Utc) AS ProximoUtc
    FROM simulation.DispositivoSimulacion s
    CROSS APPLY OPENJSON(s.HorariosJson) WITH (DiasSemana int '$.diasSemana', Hora time(0) '$.hora') h
    CROSS APPLY (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8)) n(k)
    CROSS APPLY (SELECT DATEADD(day, n.k, CAST(DATEADD(hour, -6, @DesdeUtc) AS date)) AS Dia) dd
    CROSS APPLY (SELECT DATEADD(hour, 6, DATEADD(second, DATEDIFF(second, CAST('00:00:00' AS time(0)), h.Hora), CAST(dd.Dia AS datetime2(3)))) AS Utc) o
    WHERE s.SesionSimulacionId = @SesionSimulacionId
      AND (h.DiasSemana & POWER(2, DATEDIFF(day, CAST('19000101' AS date), dd.Dia) % 7)) <> 0
      AND o.Utc > @DesdeUtc;
GO

-- Igual que en 0018, con dos barreras del reloj virtual (RF-35): no se confirma un paso posterior al instante virtual
-- de un comando pendiente (sin vencer) de la sesión, ni se pasa de la próxima ocurrencia de horario que aún no se
-- evaluó (el reloj puede alcanzarla o pasarla por un paso, para que PRC_HORARIO_EJECUTAR_DEMOSTRACIONES la vea).
-- Los pasos retenidos se confirman cuando se resuelve el comando o se evalúa el horario (PRC_SIMULACION_AVANZAR).
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_CONFIRMAR_PASOS
    @SesionSimulacionId uniqueidentifier,
    @AhoraUtc           datetime2(3),
    @Avanzo             bit OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Siguiente bigint, @Instante datetime2(3), @Muestras int, @Ultimo bigint, @Actual datetime2(3), @Evaluado datetime2(3),
            @Proximo datetime2(3);
    SET @Avanzo = 0;
    SELECT @Ultimo = UltimoTickConfirmado, @Actual = InstanteVirtualUtc,
           @Evaluado = COALESCE(HorariosEvaluadosHastaUtc, DATEADD(millisecond, -1, InicioVirtualUtc))
    FROM simulation.SesionSimulacion WHERE SesionSimulacionId = @SesionSimulacionId;
    SET @Siguiente = COALESCE(@Ultimo + 1, 0);
    SELECT @Proximo = ProximoUtc FROM simulation.FN_PROXIMO_HORARIO_SESION(@SesionSimulacionId, @Evaluado);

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
        IF @Actual >= @Proximo BREAK;
        IF EXISTS (SELECT 1 FROM automation.Comando
                   WHERE SesionSimulacionId = @SesionSimulacionId AND Estado = N'pendiente' AND ExpiraUtc > @AhoraUtc
                     AND InstanteVirtualUtc < @Instante) BREAK;

        UPDATE simulation.PasoSimulacion SET ConfirmadoUtc = @AhoraUtc WHERE SesionSimulacionId = @SesionSimulacionId AND Tick = @Siguiente;
        UPDATE simulation.SesionSimulacion
        SET UltimoTickConfirmado = @Siguiente, InstanteVirtualUtc = @Instante, UltimaActividadUtc = @AhoraUtc,
            Estado = CASE WHEN Estado = N'iniciando' THEN N'activa' ELSE Estado END
        WHERE SesionSimulacionId = @SesionSimulacionId;
        SET @Avanzo = 1;
        SET @Actual = @Instante;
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

-- Igual que en 0018; además vence los comandos pendientes de la sesión (la copia ya no los aplicará).
CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_DETENER
    @HogarId            int,
    @SesionSimulacionId uniqueidentifier,
    @AhoraUtc           datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Estado nvarchar(15);
    DECLARE @vencidos TABLE (ComandoId uniqueidentifier, DispositivoId int);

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
    UPDATE automation.Comando SET Estado = N'sin_respuesta', Motivo = N'demostración detenida'
    OUTPUT inserted.ComandoId, inserted.DispositivoId INTO @vencidos
    WHERE SesionSimulacionId = @SesionSimulacionId AND Estado = N'pendiente';
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
    SELECT NULL, N'COMANDO_SIN_RESPUESTA', N'api', CONCAT(N'ComandoId=', ComandoId, N' DispositivoId=', DispositivoId, N' Sesion=', @SesionSimulacionId)
    FROM @vencidos;
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(15)) AS Resultado;
END
GO

-- Igual que en 0022; en una demostración el comando manual lleva el instante virtual actual de la sesión, que es el
-- que la barrera de PRC_SIMULACION_CONFIRMAR_PASOS compara.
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

        IF @RequestId IS NOT NULL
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

-- Trabajo periódico (cada 1 s): en cada demostración activa ejecuta las ocurrencias de los horarios de su copia entre
-- HorariosEvaluadosHastaUtc (excluido; si es nulo, desde el inicio virtual incluido) y su instante virtual actual
-- (incluido). Cada ocurrencia va en su propia transacción con el orden de bloqueo común (applock med:{dispositivo}:{sesión}
-- → Dispositivo → SesionSimulacion → DispositivoSimulacion → Comando), con el instante virtual de la ocurrencia en el
-- comando, y se registra una sola vez en EjecucionHorario con la sesión. Devuelve los comandos creados.
CREATE OR ALTER PROCEDURE automation.PRC_HORARIO_EJECUTAR_DEMOSTRACIONES
    @AhoraUtc datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @s TABLE (N int IDENTITY(1,1) PRIMARY KEY, SesionSimulacionId uniqueidentifier, HogarId int, Desde datetime2(3), Hasta datetime2(3));
    DECLARE @c TABLE (N int IDENTITY(1,1) PRIMARY KEY, HorarioId int, DispositivoId int, Accion nvarchar(10), Ocurrencia datetime2(0));
    DECLARE @creados TABLE (ComandoId uniqueidentifier, HogarId int, DispositivoId int, SesionSimulacionId uniqueidentifier, Accion nvarchar(10));

    INSERT INTO @s (SesionSimulacionId, HogarId, Desde, Hasta)
    SELECT SesionSimulacionId, HogarId, COALESCE(HorariosEvaluadosHastaUtc, DATEADD(millisecond, -1, InicioVirtualUtc)), InstanteVirtualUtc
    FROM simulation.SesionSimulacion
    WHERE Estado = N'activa' AND InstanteVirtualUtc IS NOT NULL
      AND (HorariosEvaluadosHastaUtc IS NULL OR InstanteVirtualUtc > HorariosEvaluadosHastaUtc);

    DECLARE @j int = 1, @m int = (SELECT COUNT(*) FROM @s), @Sesion uniqueidentifier, @HogarId int, @Desde datetime2(3), @Hasta datetime2(3);
    DECLARE @i int, @n int, @Inicio datetime2(7) = SYSUTCDATETIME(), @AhoraItem datetime2(3);
    DECLARE @HorarioId int, @DispositivoId int, @Accion nvarchar(10), @Ocurrencia datetime2(0), @Bloqueo int, @x int, @Estado nvarchar(15),
            @Cmd uniqueidentifier, @Res varchar(30), @Recurso nvarchar(255), @OcurrenciaUtc datetime2(3);
    WHILE @j <= @m
    BEGIN
        SELECT @Sesion = SesionSimulacionId, @HogarId = HogarId, @Desde = Desde, @Hasta = Hasta FROM @s WHERE N = @j;
        DELETE FROM @c;
        INSERT INTO @c (HorarioId, DispositivoId, Accion, Ocurrencia)
        SELECT h.HorarioId, s.DispositivoId, h.Accion, o.Local
        FROM simulation.DispositivoSimulacion s
        CROSS APPLY OPENJSON(s.HorariosJson) WITH (HorarioId int '$.horarioId', Accion nvarchar(10) '$.accion',
                                                   DiasSemana int '$.diasSemana', Hora time(0) '$.hora') h
        CROSS APPLY (SELECT TOP (DATEDIFF(day, CAST(DATEADD(hour, -6, @Desde) AS date), CAST(DATEADD(hour, -6, @Hasta) AS date)) + 1)
                            ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS k FROM sys.all_objects) n
        CROSS APPLY (SELECT DATEADD(day, n.k, CAST(DATEADD(hour, -6, @Desde) AS date)) AS Dia) dd
        CROSS APPLY (SELECT DATEADD(second, DATEDIFF(second, CAST('00:00:00' AS time(0)), h.Hora), CAST(dd.Dia AS datetime2(0))) AS Local) o
        WHERE s.SesionSimulacionId = @Sesion
          AND (h.DiasSemana & POWER(2, DATEDIFF(day, CAST('19000101' AS date), dd.Dia) % 7)) <> 0
          AND DATEADD(hour, 6, CAST(o.Local AS datetime2(3))) > @Desde AND DATEADD(hour, 6, CAST(o.Local AS datetime2(3))) <= @Hasta
          AND NOT EXISTS (SELECT 1 FROM automation.EjecucionHorario e
                          WHERE e.HorarioId = h.HorarioId AND e.SesionSimulacionId = @Sesion AND e.OcurrenciaLocal = o.Local)
        ORDER BY o.Local, h.HorarioId;

        -- DELETE no reinicia el IDENTITY: se recorre desde el menor N de esta sesión.
        SELECT @i = MIN(N), @n = MAX(N) FROM @c;
        WHILE @i <= @n
        BEGIN
            SELECT @HorarioId = HorarioId, @DispositivoId = DispositivoId, @Accion = Accion, @Ocurrencia = Ocurrencia FROM @c WHERE N = @i;
            SET @Recurso = CONCAT(N'med:', @DispositivoId, N':', CONVERT(nvarchar(36), @Sesion));
            -- El instante virtual del comando es la ocurrencia en UTC.
            SET @OcurrenciaUtc = DATEADD(hour, 6, CAST(@Ocurrencia AS datetime2(3)));
            SET @AhoraItem = DATEADD(millisecond, DATEDIFF(millisecond, @Inicio, SYSUTCDATETIME()), @AhoraUtc);
            BEGIN TRY
                BEGIN TRANSACTION;
                EXEC @Bloqueo = sp_getapplock @Resource = @Recurso, @LockMode = 'Exclusive', @LockOwner = 'Transaction';
                IF @Bloqueo < 0 THROW 50013, N'No se obtuvo el bloqueo del dispositivo.', 1;
                SELECT @x = DispositivoId FROM devices.Dispositivo WITH (HOLDLOCK) WHERE DispositivoId = @DispositivoId;
                SET @Estado = NULL;
                SELECT @Estado = Estado FROM simulation.SesionSimulacion WITH (HOLDLOCK) WHERE SesionSimulacionId = @Sesion;

                -- Con el bloqueo: la sesión sigue activa y nadie registró ya la ocurrencia.
                IF @Estado = N'activa'
                   AND NOT EXISTS (SELECT 1 FROM automation.EjecucionHorario
                                   WHERE HorarioId = @HorarioId AND SesionSimulacionId = @Sesion AND OcurrenciaLocal = @Ocurrencia)
                BEGIN
                    SET @Cmd = NEWID();
                    EXEC automation.PRC_COMANDO_CREAR_INTERNO @Cmd, @HogarId, @DispositivoId, @Sesion, @Accion, N'horario', 0, NULL,
                         @OcurrenciaUtc, @AhoraItem, @Res OUTPUT;
                    INSERT INTO automation.EjecucionHorario (HorarioId, SesionSimulacionId, OcurrenciaLocal, Resultado, ComandoId, Motivo, CreadoUtc)
                    VALUES (@HorarioId, @Sesion, @Ocurrencia, CASE WHEN @Res = 'CREADO' THEN N'enviado' ELSE N'omitido' END,
                            CASE WHEN @Res = 'CREADO' THEN @Cmd END, CASE WHEN @Res = 'CREADO' THEN NULL ELSE @Res END, @AhoraItem);
                    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
                    VALUES (NULL, CASE WHEN @Res = 'CREADO' THEN N'HORARIO_EJECUTADO' ELSE N'HORARIO_OMITIDO' END, N'automatizacion',
                            CONCAT(N'HorarioId=', @HorarioId, N' DispositivoId=', @DispositivoId, N' Accion=', @Accion,
                                   N' Ocurrencia=', CONVERT(nvarchar(19), @Ocurrencia, 126), N' Sesion=', @Sesion,
                                   CASE WHEN @Res = 'CREADO' THEN CONCAT(N' ComandoId=', @Cmd) ELSE CONCAT(N' Motivo=', @Res) END));
                    IF @Res = 'CREADO'
                        INSERT INTO @creados VALUES (@Cmd, @HogarId, @DispositivoId, @Sesion, @Accion);
                END;
                COMMIT TRANSACTION;
            END TRY
            BEGIN CATCH
                IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
                IF ERROR_NUMBER() NOT IN (2627, 2601) THROW;
            END CATCH;
            SET @i += 1;
        END;

        -- Todas las ocurrencias hasta @Hasta quedaron registradas: el reloj de la sesión puede seguir.
        UPDATE simulation.SesionSimulacion SET HorariosEvaluadosHastaUtc = @Hasta
        WHERE SesionSimulacionId = @Sesion AND (HorariosEvaluadosHastaUtc IS NULL OR HorariosEvaluadosHastaUtc < @Hasta);
        SET @j += 1;
    END;

    SELECT c.ComandoId, c.HogarId, c.DispositivoId, c.SesionSimulacionId, c.Accion
    FROM @creados c
    WHERE EXISTS (SELECT 1 FROM automation.Comando k WHERE k.ComandoId = c.ComandoId);
END
GO
