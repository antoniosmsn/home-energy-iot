-- Incremento 2: administración dinámica del sensor virtual (RF-32, RNF-15; XVI-G-3). Cada alta, cambio o baja incrementa
-- la revisión del dispositivo y encola una OperacionSensor en la misma transacción (outbox). Un trabajo del backend la
-- publica por MQTT y la reenvía cada 5 s hasta recibir un acuse con la misma operación y revisión; a los 30 s sin acuse
-- pasa a error visible y se sigue reenviando. Un acuse de error de Python la deja rechazada (no se reenvía).

ALTER TABLE devices.OperacionSensor DROP CONSTRAINT CK_OperacionSensor_Estado;
ALTER TABLE devices.OperacionSensor ADD CONSTRAINT CK_OperacionSensor_Estado
    CHECK (Estado IN (N'pendiente', N'error', N'confirmada', N'reemplazada', N'rechazada'));
GO

-- Encola la operación de un dispositivo y reemplaza las anteriores que seguían sin confirmar. Se llama dentro de la
-- transacción del cambio, con la fila del dispositivo ya bloqueada.
CREATE OR ALTER PROCEDURE devices.PRC_OPERACION_SENSOR_ENCOLAR
    @HogarId       int,
    @DispositivoId int,
    @Revision      bigint,
    @Accion        nvarchar(12)
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE devices.OperacionSensor SET Estado = N'reemplazada'
    WHERE DispositivoId = @DispositivoId AND Estado IN (N'pendiente', N'error') AND Revision < @Revision;
    INSERT INTO devices.OperacionSensor (OperacionId, HogarId, DispositivoId, Revision, Accion, Estado, CreadoUtc)
    VALUES (NEWID(), @HogarId, @DispositivoId, @Revision, @Accion, N'pendiente', SYSUTCDATETIME());
END
GO

-- Alta (RF-05, RF-07, RF-33) con su operación de aprovisionamiento.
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

    EXEC devices.PRC_OPERACION_SENSOR_ENCOLAR @HogarId, @DispositivoId, 1, N'upsert';
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(20)) AS Resultado, @DispositivoId AS DispositivoId, CAST(1 AS bigint) AS Revision;
END
GO

-- Edición con control de concurrencia optimista (XVI-F-3); el sensor vuelve a pendiente hasta el acuse de la nueva revisión.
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
        ControlRemotoHabilitado = CASE WHEN @Controlable = 1 THEN ControlRemotoHabilitado ELSE 0 END,
        EstadoSensor = N'pendiente', EstadoDesdeUtc = SYSUTCDATETIME()
    WHERE DispositivoId = @DispositivoId;

    UPDATE devices.PerfilSimulacion
    SET PotenciaBaseW = COALESCE(@PotenciaBaseW, PotenciaBaseW),
        VariacionPct  = COALESCE(@VariacionPct, VariacionPct),
        PeriodoUso    = COALESCE(@PeriodoUso, PeriodoUso)
    WHERE DispositivoId = @DispositivoId;

    DECLARE @Nueva bigint = @RevisionActual + 1;
    EXEC devices.PRC_OPERACION_SENSOR_ENCOLAR @HogarId, @DispositivoId, @Nueva, N'upsert';
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(20)) AS Resultado, @Nueva AS Revision;
END
GO

-- Perfil de simulación y escenario (RF-07; XVI-F-3 GET/PUT /devices/{id}/profile), con la revisión vigente.
-- Resultado: OK | NO_ENCONTRADO | CONFLICTO.
CREATE OR ALTER PROCEDURE devices.PRC_PERFIL_UPDATE
    @HogarId       int,
    @DispositivoId int,
    @Revision      bigint,
    @PotenciaBaseW decimal(8,2),
    @VariacionPct  decimal(5,2),
    @PeriodoUso    nvarchar(100),
    @Escenario     nvarchar(15)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @RevisionActual bigint;

    BEGIN TRANSACTION;
    SELECT @RevisionActual = Revision FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK)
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

    UPDATE devices.PerfilSimulacion
    SET PotenciaBaseW = @PotenciaBaseW, VariacionPct = @VariacionPct, PeriodoUso = @PeriodoUso, Escenario = @Escenario
    WHERE DispositivoId = @DispositivoId;
    UPDATE devices.Dispositivo SET Revision = Revision + 1, EstadoSensor = N'pendiente', EstadoDesdeUtc = SYSUTCDATETIME()
    WHERE DispositivoId = @DispositivoId;

    DECLARE @Nueva bigint = @RevisionActual + 1;
    EXEC devices.PRC_OPERACION_SENSOR_ENCOLAR @HogarId, @DispositivoId, @Nueva, N'upsert';
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(20)) AS Resultado, @Nueva AS Revision;
END
GO

-- Baja lógica (RF-06) con la operación que detiene la instancia en Python.
CREATE OR ALTER PROCEDURE devices.PRC_DISPOSITIVO_DELETE
    @HogarId       int,
    @DispositivoId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @r TABLE (Revision bigint);

    BEGIN TRANSACTION;
    UPDATE devices.Dispositivo
    SET EliminadoUtc = SYSUTCDATETIME(), Revision = Revision + 1, ControlRemotoHabilitado = 0
    OUTPUT inserted.Revision INTO @r
    WHERE DispositivoId = @DispositivoId AND HogarId = @HogarId AND EliminadoUtc IS NULL;

    IF NOT EXISTS (SELECT 1 FROM @r)
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('NO_ENCONTRADO' AS varchar(20)) AS Resultado, CAST(NULL AS bigint) AS Revision;
        RETURN;
    END;
    DECLARE @Nueva bigint = (SELECT Revision FROM @r);
    EXEC devices.PRC_OPERACION_SENSOR_ENCOLAR @HogarId, @DispositivoId, @Nueva, N'delete';
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(20)) AS Resultado, @Nueva AS Revision;
END
GO

-- Configuración que Python necesita de un dispositivo (XVI-G-3): perfil, escenario, estado confirmado, bloqueo y protección.
CREATE OR ALTER VIEW devices.VW_CONFIG_SENSOR AS
SELECT d.DispositivoId, d.HogarId, d.Revision, p.PotenciaBaseW, p.VariacionPct, p.PeriodoUso, p.Escenario,
       d.EstadoConfirmado, d.BloqueadoPorLimite, t.Protegido
FROM devices.Dispositivo d
JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
JOIN devices.PerfilSimulacion p ON p.DispositivoId = d.DispositivoId
WHERE d.EliminadoUtc IS NULL;
GO

-- Operaciones por enviar: pendientes o vencidas cuyo último envío tiene al menos @ReintentoSegundos. Marca el envío.
-- Un upsert lleva la configuración vigente del dispositivo; un delete no lleva configuración. Si la revisión cambió
-- entre la marca y la lectura, la operación ya fue reemplazada en esa misma transacción y no se publica.
CREATE OR ALTER PROCEDURE devices.PRC_OPERACION_SENSOR_POR_ENVIAR
    @AhoraUtc          datetime2(3),
    @ReintentoSegundos int
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @ops TABLE (OperacionId uniqueidentifier PRIMARY KEY, HogarId int, DispositivoId int, Revision bigint, Accion nvarchar(12), Intentos int);

    UPDATE devices.OperacionSensor WITH (READPAST)
    SET UltimoEnvioUtc = @AhoraUtc, Intentos = Intentos + 1
    OUTPUT inserted.OperacionId, inserted.HogarId, inserted.DispositivoId, inserted.Revision, inserted.Accion, inserted.Intentos INTO @ops
    WHERE Estado IN (N'pendiente', N'error')
      AND (UltimoEnvioUtc IS NULL OR UltimoEnvioUtc <= DATEADD(second, -@ReintentoSegundos, @AhoraUtc));

    SELECT o.OperacionId, o.HogarId, o.DispositivoId, o.Revision, o.Accion,
           c.PotenciaBaseW, c.VariacionPct, c.PeriodoUso, c.Escenario, c.EstadoConfirmado, c.BloqueadoPorLimite, c.Protegido, o.Intentos
    FROM @ops o
    LEFT JOIN devices.VW_CONFIG_SENSOR c ON c.DispositivoId = o.DispositivoId AND o.Accion = N'upsert'
    WHERE o.Accion = N'delete' OR c.Revision = o.Revision
    ORDER BY o.DispositivoId, o.Revision;
END
GO

-- Sin acuse en @PlazoSegundos: la operación pasa a error (se sigue reenviando) y el sensor muestra el error si esa era su
-- revisión vigente. Devuelve los sensores que cambiaron.
CREATE OR ALTER PROCEDURE devices.PRC_OPERACION_SENSOR_VENCER
    @AhoraUtc      datetime2(3),
    @PlazoSegundos int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @vencidas TABLE (DispositivoId int, Revision bigint);
    DECLARE @cambios TABLE (HogarId int, DispositivoId int, Revision bigint, EstadoSensor nvarchar(20), DesdeUtc datetime2(3));

    BEGIN TRANSACTION;
    -- Orden de bloqueo común con altas, cambios y acuses: primero el dispositivo, después sus operaciones.
    DECLARE @bloqueo TABLE (DispositivoId int);
    INSERT INTO @bloqueo SELECT d.DispositivoId FROM devices.Dispositivo d WITH (UPDLOCK, HOLDLOCK)
    WHERE d.DispositivoId IN (SELECT DispositivoId FROM devices.OperacionSensor
                              WHERE Estado = N'pendiente' AND CreadoUtc <= DATEADD(second, -@PlazoSegundos, @AhoraUtc));
    UPDATE devices.OperacionSensor
    SET Estado = N'error', Error = CONCAT(N'Sin acuse del simulador en ', @PlazoSegundos, N' s')
    OUTPUT inserted.DispositivoId, inserted.Revision INTO @vencidas
    WHERE Estado = N'pendiente' AND CreadoUtc <= DATEADD(second, -@PlazoSegundos, @AhoraUtc);

    UPDATE d SET EstadoSensor = N'error', EstadoDesdeUtc = @AhoraUtc
    OUTPUT inserted.HogarId, inserted.DispositivoId, inserted.Revision, inserted.EstadoSensor, inserted.EstadoDesdeUtc INTO @cambios
    FROM devices.Dispositivo d JOIN @vencidas v ON v.DispositivoId = d.DispositivoId AND v.Revision = d.Revision
    WHERE d.EliminadoUtc IS NULL AND d.EstadoSensor = N'pendiente';
    COMMIT TRANSACTION;

    SELECT HogarId, DispositivoId, Revision, EstadoSensor, DesdeUtc FROM @cambios;
END
GO

-- Acuse de Python (devices/ack). Solo cuenta si la operación existe, sigue abierta y coincide en dispositivo y revisión.
-- applied | ignored → confirmada; error → rechazada. El sensor cambia solo si la operación es de su revisión vigente.
-- Resultado: CONFIRMADA | RECHAZADA | IGNORADO, con el cambio de estado del sensor si lo hubo.
CREATE OR ALTER PROCEDURE devices.PRC_OPERACION_SENSOR_ACUSE
    @OperacionId   uniqueidentifier,
    @DispositivoId int,
    @Revision      bigint,
    @Resultado     nvarchar(10),
    @Error         nvarchar(200) = NULL,
    @AhoraUtc      datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Accion nvarchar(12), @Estado nvarchar(20);
    DECLARE @cambio TABLE (HogarId int, DispositivoId int, Revision bigint, EstadoSensor nvarchar(20), DesdeUtc datetime2(3));

    BEGIN TRANSACTION;
    -- Orden de bloqueo común con altas, cambios y bajas: primero el dispositivo, después la operación.
    DECLARE @x int;
    SELECT @x = DispositivoId FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE DispositivoId = @DispositivoId;
    SELECT @Accion = Accion, @Estado = Estado FROM devices.OperacionSensor WITH (UPDLOCK, HOLDLOCK)
    WHERE OperacionId = @OperacionId AND DispositivoId = @DispositivoId AND Revision = @Revision;

    IF @Accion IS NULL OR @Estado NOT IN (N'pendiente', N'error') OR @Resultado NOT IN (N'applied', N'ignored', N'error')
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST('IGNORADO' AS varchar(10)) AS Resultado, CAST(NULL AS int) AS HogarId, CAST(NULL AS int) AS DispositivoId,
               CAST(NULL AS bigint) AS Revision, CAST(NULL AS nvarchar(20)) AS EstadoSensor, CAST(NULL AS datetime2(3)) AS DesdeUtc;
        RETURN;
    END;

    DECLARE @Nuevo nvarchar(20) = CASE WHEN @Resultado = N'error' THEN N'error' ELSE N'activo' END;
    UPDATE devices.OperacionSensor
    SET Estado = CASE WHEN @Resultado = N'error' THEN N'rechazada' ELSE N'confirmada' END,
        ConfirmadoUtc = @AhoraUtc, Error = CASE WHEN @Resultado = N'error' THEN LEFT(@Error, 200) ELSE NULL END
    WHERE OperacionId = @OperacionId;

    IF @Accion = N'upsert'
        UPDATE devices.Dispositivo
        SET EstadoSensor = @Nuevo, EstadoDesdeUtc = @AhoraUtc
        OUTPUT inserted.HogarId, inserted.DispositivoId, inserted.Revision, inserted.EstadoSensor, inserted.EstadoDesdeUtc INTO @cambio
        WHERE DispositivoId = @DispositivoId AND Revision = @Revision AND EliminadoUtc IS NULL
          AND EstadoSensor IN (N'pendiente', N'error') AND EstadoSensor <> @Nuevo;
    COMMIT TRANSACTION;

    SELECT CAST(CASE WHEN @Resultado = N'error' THEN 'RECHAZADA' ELSE 'CONFIRMADA' END AS varchar(10)) AS Resultado,
           c.HogarId, c.DispositivoId, c.Revision, c.EstadoSensor, c.DesdeUtc
    FROM (SELECT 1 AS x) uno LEFT JOIN @cambio c ON 1 = 1;
END
GO

-- Inventario autorizado completo para Python (energy/v1/devices/sync/response): dispositivos vigentes con su revisión.
CREATE OR ALTER PROCEDURE devices.PRC_INVENTARIO_SENSORES
AS
BEGIN
    SET NOCOUNT ON;
    SELECT CAST(NULL AS uniqueidentifier) AS OperacionId, HogarId, DispositivoId, Revision, CAST(N'upsert' AS nvarchar(12)) AS Accion,
           PotenciaBaseW, VariacionPct, PeriodoUso, Escenario, EstadoConfirmado, BloqueadoPorLimite, Protegido, 0 AS Intentos
    FROM devices.VW_CONFIG_SENSOR
    ORDER BY DispositivoId;
END
GO

-- La eliminación de la cuenta (RF-29) detiene también la simulación de sus dispositivos: encola su baja antes de borrar.
CREATE OR ALTER PROCEDURE [identity].PRC_CUENTA_ELIMINAR
    @UsuarioId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @d TABLE (DispositivoId int PRIMARY KEY, Revision bigint, Eliminado bit);
    DECLARE @HogarId int;

    BEGIN TRANSACTION;
    -- Orden de bloqueo común: Usuario, Hogar, dispositivos y después sus mediciones y acumulados.
    SELECT @UsuarioId = UsuarioId FROM [identity].Usuario WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    SELECT @HogarId = HogarId FROM households.Hogar WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;
    INSERT INTO @d (DispositivoId, Revision, Eliminado)
    SELECT DispositivoId, Revision, CASE WHEN EliminadoUtc IS NULL THEN 0 ELSE 1 END
    FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE HogarId = @HogarId;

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
