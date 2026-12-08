-- Incremento 3, tarea 5: horarios de encendido y apagado en modo normal (RF-23; CP-07 y CP-21 con horarios).
-- Día de la semana sin depender de DATEFIRST: DATEDIFF(day, '19000101', fecha) % 7, con 0 = lunes (el 1 de enero de 1900
-- fue lunes). DiasSemana: bit 0 = lunes … bit 6 = domingo. Hora local de Costa Rica (UTC−6 fijo, RNF-10).

-- Desde cuándo rige la versión actual del horario: una ocurrencia anterior (creación o edición posterior a su hora)
-- no se ejecuta en forma retroactiva.
ALTER TABLE automation.Horario ADD VigenteDesdeUtc datetime2(3) NULL;
GO

-- Horarios de un dispositivo del hogar. Dos conjuntos: si el dispositivo existe y los horarios.
CREATE OR ALTER PROCEDURE automation.PRC_HORARIO_LISTAR
    @HogarId       int,
    @DispositivoId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM devices.Dispositivo
                                  WHERE DispositivoId = @DispositivoId AND HogarId = @HogarId AND EliminadoUtc IS NULL)
                THEN 1 ELSE 0 END AS bit) AS Existe;
    SELECT h.HorarioId, h.DispositivoId, h.Accion, h.DiasSemana, h.Hora, h.Activo, h.CreadoUtc
    FROM automation.Horario h
    JOIN devices.Dispositivo d ON d.DispositivoId = h.DispositivoId
    WHERE h.DispositivoId = @DispositivoId AND d.HogarId = @HogarId AND d.EliminadoUtc IS NULL
    ORDER BY h.Hora, h.HorarioId;
END
GO

-- Alta (@HorarioId NULL) o cambio de un horario. Resultado: OK | NO_ENCONTRADO | PROTEGIDO | NO_CONTROLABLE | CONFLICTO.
-- Ninguna automatización apaga un equipo protegido (RF-23); un horario requiere un equipo controlable con el control
-- remoto habilitado. Dos horarios activos del mismo equipo a la misma hora con días en común son contradictorios o
-- duplicados (CONFLICTO). La fila del dispositivo se bloquea para que dos altas simultáneas no se crucen.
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
    ELSE IF @Controlable = 0 OR @Control = 0 SET @Resultado = 'NO_CONTROLABLE';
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

-- Baja de un horario y de su registro de ejecuciones. Resultado: OK | NO_ENCONTRADO.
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
    DELETE FROM automation.EjecucionHorario WHERE HorarioId = @HorarioId;
    DELETE FROM automation.Horario WHERE HorarioId = @HorarioId;
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
    VALUES (@UsuarioId, N'HORARIO_ELIMINADO', N'api', CONCAT(N'HorarioId=', @HorarioId, N' DispositivoId=', @DispositivoId));
    COMMIT TRANSACTION;
    SELECT CAST('OK' AS varchar(20)) AS Resultado;
END
GO

-- Trabajo periódico: ejecuta las ocurrencias del contexto normal vencidas en los últimos 60 s (ventana (ahora − 60 s,
-- ahora]). Cada ocurrencia va en su propia transacción con el mismo orden de bloqueo que las muestras y los comandos
-- (applock med:{dispositivo}:normal → Dispositivo → Comando) y se registra una sola vez en EjecucionHorario: enviada con
-- su comando u omitida con el motivo de PRC_COMANDO_CREAR_INTERNO (PROTEGIDO, BLOQUEADO, PENDIENTE, NO_CONTROLABLE).
-- Devuelve los comandos creados para avisarlos y publicarlos; si no se publican, el trabajador de comandos los reenvía.
CREATE OR ALTER PROCEDURE automation.PRC_HORARIO_EJECUTAR_PENDIENTES
    @AhoraUtc datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Local datetime2(3) = DATEADD(hour, -6, @AhoraUtc);
    DECLARE @Desde datetime2(3) = DATEADD(second, -60, @Local);
    DECLARE @Hoy date = CAST(@Local AS date);
    DECLARE @c TABLE (N int IDENTITY(1,1) PRIMARY KEY, HorarioId int, DispositivoId int, HogarId int, Accion nvarchar(10), Ocurrencia datetime2(0));
    DECLARE @creados TABLE (ComandoId uniqueidentifier, HogarId int, DispositivoId int, Accion nvarchar(10));

    INSERT INTO @c (HorarioId, DispositivoId, HogarId, Accion, Ocurrencia)
    SELECT h.HorarioId, h.DispositivoId, d.HogarId, h.Accion, o.Ocurrencia
    FROM automation.Horario h
    JOIN devices.Dispositivo d ON d.DispositivoId = h.DispositivoId AND d.EliminadoUtc IS NULL
    -- La ventana puede cruzar la medianoche: se evalúan el día de hoy y el de ayer.
    CROSS APPLY (VALUES (@Hoy), (DATEADD(day, -1, @Hoy))) dd(Dia)
    CROSS APPLY (SELECT DATEADD(second, DATEDIFF(second, CAST('00:00:00' AS time(0)), h.Hora), CAST(dd.Dia AS datetime2(0))) AS Ocurrencia) o
    WHERE h.Activo = 1
      AND (h.DiasSemana & POWER(2, DATEDIFF(day, CAST('19000101' AS date), dd.Dia) % 7)) <> 0
      AND o.Ocurrencia > @Desde AND o.Ocurrencia <= @Local
      AND o.Ocurrencia >= DATEADD(hour, -6, COALESCE(h.VigenteDesdeUtc, h.CreadoUtc))
      AND NOT EXISTS (SELECT 1 FROM automation.EjecucionHorario e
                      WHERE e.HorarioId = h.HorarioId AND e.SesionSimulacionId IS NULL AND e.OcurrenciaLocal = o.Ocurrencia)
    ORDER BY o.Ocurrencia, h.HorarioId;

    DECLARE @i int = 1, @n int = (SELECT COUNT(*) FROM @c), @Inicio datetime2(7) = SYSUTCDATETIME(), @AhoraItem datetime2(3);
    DECLARE @HorarioId int, @DispositivoId int, @HogarId int, @Accion nvarchar(10), @Ocurrencia datetime2(0),
            @Bloqueo int, @x int, @Cmd uniqueidentifier, @Res varchar(30), @Recurso nvarchar(255);
    WHILE @i <= @n
    BEGIN
        SELECT @HorarioId = HorarioId, @DispositivoId = DispositivoId, @HogarId = HogarId, @Accion = Accion, @Ocurrencia = Ocurrencia
        FROM @c WHERE N = @i;
        SET @Recurso = CONCAT(N'med:', @DispositivoId, N':normal');
        -- El plazo de 10 s de cada comando corre desde su creación, no desde el inicio del lote (un bloqueo largo no
        -- debe crear comandos ya vencidos).
        SET @AhoraItem = DATEADD(millisecond, DATEDIFF(millisecond, @Inicio, SYSUTCDATETIME()), @AhoraUtc);
        BEGIN TRY
            BEGIN TRANSACTION;
            EXEC @Bloqueo = sp_getapplock @Resource = @Recurso, @LockMode = 'Exclusive', @LockOwner = 'Transaction';
            IF @Bloqueo < 0 THROW 50012, N'No se obtuvo el bloqueo del dispositivo.', 1;
            SELECT @x = DispositivoId FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE DispositivoId = @DispositivoId;

            -- Se vuelve a comprobar con el bloqueo: otra ejecución concurrente pudo registrarla o el horario cambió (otra
            -- acción, hora, días o vigencia) entre la selección y el bloqueo.
            IF NOT EXISTS (SELECT 1 FROM automation.EjecucionHorario
                           WHERE HorarioId = @HorarioId AND SesionSimulacionId IS NULL AND OcurrenciaLocal = @Ocurrencia)
               AND EXISTS (SELECT 1 FROM automation.Horario WITH (UPDLOCK, HOLDLOCK)
                           WHERE HorarioId = @HorarioId AND Activo = 1 AND Accion = @Accion AND Hora = CAST(@Ocurrencia AS time(0))
                             AND (DiasSemana & POWER(2, DATEDIFF(day, CAST('19000101' AS date), CAST(@Ocurrencia AS date)) % 7)) <> 0
                             AND @Ocurrencia >= DATEADD(hour, -6, COALESCE(VigenteDesdeUtc, CreadoUtc)))
            BEGIN
                SET @Cmd = NEWID();
                EXEC automation.PRC_COMANDO_CREAR_INTERNO @Cmd, @HogarId, @DispositivoId, NULL, @Accion, N'horario', 0, NULL, NULL, @AhoraItem,
                     @Res OUTPUT;
                INSERT INTO automation.EjecucionHorario (HorarioId, SesionSimulacionId, OcurrenciaLocal, Resultado, ComandoId, Motivo, CreadoUtc)
                VALUES (@HorarioId, NULL, @Ocurrencia, CASE WHEN @Res = 'CREADO' THEN N'enviado' ELSE N'omitido' END,
                        CASE WHEN @Res = 'CREADO' THEN @Cmd END, CASE WHEN @Res = 'CREADO' THEN NULL ELSE @Res END, @AhoraItem);
                INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
                VALUES (NULL, CASE WHEN @Res = 'CREADO' THEN N'HORARIO_EJECUTADO' ELSE N'HORARIO_OMITIDO' END, N'automatizacion',
                        CONCAT(N'HorarioId=', @HorarioId, N' DispositivoId=', @DispositivoId, N' Accion=', @Accion,
                               N' Ocurrencia=', CONVERT(nvarchar(19), @Ocurrencia, 126),
                               CASE WHEN @Res = 'CREADO' THEN CONCAT(N' ComandoId=', @Cmd) ELSE CONCAT(N' Motivo=', @Res) END));
                IF @Res = 'CREADO'
                    INSERT INTO @creados VALUES (@Cmd, @HogarId, @DispositivoId, @Accion);
            END;
            COMMIT TRANSACTION;
        END TRY
        BEGIN CATCH
            IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
            -- Una ejecución concurrente ganó la misma ocurrencia: se sigue con la siguiente.
            IF ERROR_NUMBER() NOT IN (2627, 2601) THROW;
        END CATCH;
        SET @i += 1;
    END;

    SELECT c.ComandoId, c.HogarId, c.DispositivoId, c.Accion
    FROM @creados c
    -- Si una transacción posterior falló, la tabla variable conserva filas: solo se devuelven comandos confirmados.
    WHERE EXISTS (SELECT 1 FROM automation.Comando k WHERE k.ComandoId = c.ComandoId);
END
GO
