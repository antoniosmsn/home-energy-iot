-- Incremento 3, tarea 2: comandos de encendido y apagado (RF-24, RF-31, RNF-08; XVI-F-5, XVI-G-4).
-- El comando se registra antes de publicarse (outbox) con una secuencia por dispositivo y contexto; el estado del
-- equipo solo cambia con un acuse applied cuya secuencia sea más nueva que la última aplicada. Orden de bloqueo común
-- con PRC_MEDICION_REGISTRAR: applock med:{dispositivo}:{contexto} → Dispositivo → SesionSimulacion →
-- DispositivoSimulacion → Comando.

-- Núcleo compartido por los comandos manuales, por horario y por límite. Se ejecuta dentro de la transacción del
-- llamador, que ya tiene el applock y la fila del dispositivo. @Resultado: CREADO | NO_ENCONTRADO | NO_CONTROLABLE |
-- PROTEGIDO | BLOQUEADO | REQUIERE_CONFIRMACION | PENDIENTE.
CREATE OR ALTER PROCEDURE automation.PRC_COMANDO_CREAR_INTERNO
    @ComandoId          uniqueidentifier,
    @HogarId            int,
    @DispositivoId      int,
    @SesionSimulacionId uniqueidentifier,
    @Accion             nvarchar(10),
    @Origen             nvarchar(10),
    @Desbloqueo         bit,
    @RequestId          uniqueidentifier,
    @InstanteVirtualUtc datetime2(3),
    @AhoraUtc           datetime2(3),
    @Resultado          varchar(30) OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Existe bit = 0, @Control bit, @Controlable bit, @Protegido bit, @Bloqueado bit, @Revision bigint, @Secuencia bigint;
    SET @Resultado = NULL;

    IF @SesionSimulacionId IS NULL
        SELECT @Existe = 1, @Control = d.ControlRemotoHabilitado, @Controlable = t.Controlable, @Protegido = t.Protegido,
               @Bloqueado = d.BloqueadoPorLimite, @Revision = d.Revision
        FROM devices.Dispositivo d WITH (UPDLOCK, HOLDLOCK) JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
        WHERE d.DispositivoId = @DispositivoId AND d.HogarId = @HogarId AND d.EliminadoUtc IS NULL;
    ELSE
        -- En una demostración rige la copia de la sesión (control, protección, bloqueo); el tipo dice si admite control.
        SELECT @Existe = 1, @Control = s.ControlRemotoHabilitado, @Controlable = t.Controlable, @Protegido = s.Protegido,
               @Bloqueado = s.BloqueadoPorLimite, @Revision = s.Revision
        FROM simulation.SesionSimulacion ss
        JOIN simulation.DispositivoSimulacion s WITH (UPDLOCK, HOLDLOCK) ON s.SesionSimulacionId = ss.SesionSimulacionId
        JOIN devices.Dispositivo d ON d.DispositivoId = s.DispositivoId
        JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
        WHERE ss.SesionSimulacionId = @SesionSimulacionId AND ss.HogarId = @HogarId AND ss.Estado IN (N'iniciando', N'activa')
          AND s.DispositivoId = @DispositivoId;

    -- Un pendiente que ya venció no bloquea el siguiente aunque el trabajador aún no lo haya marcado (RNF-08).
    DECLARE @vencidos TABLE (ComandoId uniqueidentifier NOT NULL);
    UPDATE automation.Comando SET Estado = N'sin_respuesta', Motivo = N'sin acuse en 10 s'
    OUTPUT inserted.ComandoId INTO @vencidos
    WHERE DispositivoId = @DispositivoId AND Estado = N'pendiente' AND ExpiraUtc <= @AhoraUtc
      AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId);
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
    SELECT NULL, N'COMANDO_SIN_RESPUESTA', N'mqtt', CONCAT(N'ComandoId=', ComandoId, N' DispositivoId=', @DispositivoId) FROM @vencidos;

    IF @Existe = 0 SET @Resultado = 'NO_ENCONTRADO';
    ELSE IF @Origen <> N'limite' AND (@Control = 0 OR @Controlable = 0) SET @Resultado = 'NO_CONTROLABLE';
    -- Ninguna automatización apaga un equipo protegido (RF-23, RF-25).
    ELSE IF @Origen <> N'manual' AND @Accion = N'apagar' AND @Protegido = 1 SET @Resultado = 'PROTEGIDO';
    -- El bloqueo por límite prevalece: solo un encendido manual con confirmación explícita lo levanta (RF-25).
    ELSE IF @Accion = N'encender' AND @Bloqueado = 1 AND @Origen <> N'manual' SET @Resultado = 'BLOQUEADO';
    ELSE IF @Accion = N'encender' AND @Bloqueado = 1 AND @Desbloqueo = 0 SET @Resultado = 'REQUIERE_CONFIRMACION';
    ELSE IF @Origen <> N'limite' AND EXISTS (SELECT 1 FROM automation.Comando WITH (UPDLOCK, HOLDLOCK)
                                            WHERE DispositivoId = @DispositivoId AND Estado = N'pendiente'
                                              AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId))
        SET @Resultado = 'PENDIENTE';
    IF @Resultado IS NOT NULL RETURN;

    -- El apagado por límite tiene prioridad: sustituye el comando pendiente del mismo dispositivo y contexto (XVI-F-5).
    IF @Origen = N'limite'
        UPDATE automation.Comando SET Estado = N'sustituido', Motivo = N'sustituido por el apagado por límite'
        WHERE DispositivoId = @DispositivoId AND Estado = N'pendiente'
          AND ((@SesionSimulacionId IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @SesionSimulacionId);

    IF @SesionSimulacionId IS NULL
        UPDATE devices.Dispositivo SET @Secuencia = SecuenciaComando = SecuenciaComando + 1 WHERE DispositivoId = @DispositivoId;
    ELSE
        UPDATE simulation.DispositivoSimulacion SET @Secuencia = SecuenciaComando = SecuenciaComando + 1
        WHERE SesionSimulacionId = @SesionSimulacionId AND DispositivoId = @DispositivoId;

    INSERT INTO automation.Comando (ComandoId, HogarId, DispositivoId, SesionSimulacionId, Accion, Origen, Estado, Revision, Secuencia, Desbloqueo,
                                    RequestId, InstanteVirtualUtc, CreadoUtc, ExpiraUtc)
    VALUES (@ComandoId, @HogarId, @DispositivoId, @SesionSimulacionId, @Accion, @Origen, N'pendiente', @Revision, @Secuencia,
            CASE WHEN @Accion = N'encender' AND @Bloqueado = 1 THEN 1 ELSE 0 END,
            @RequestId, @InstanteVirtualUtc, @AhoraUtc, DATEADD(second, 10, @AhoraUtc));

    IF @Origen IN (N'manual', N'limite')
        INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
        VALUES (NULL, CASE WHEN @Origen = N'manual' THEN N'COMANDO_SOLICITADO' ELSE N'APAGADO_POR_LIMITE' END,
                CASE WHEN @Origen = N'manual' THEN N'api' ELSE N'automatizacion' END,
                CONCAT(N'ComandoId=', @ComandoId, N' DispositivoId=', @DispositivoId, N' Accion=', @Accion,
                       CASE WHEN @SesionSimulacionId IS NULL THEN N'' ELSE CONCAT(N' Sesion=', @SesionSimulacionId) END));
    SET @Resultado = 'CREADO';
END
GO

-- Comando manual de la API (POST /devices/{id}/commands). Resultado: los de CREAR_INTERNO más EXISTENTE (mismo
-- requestId con la misma acción, dispositivo y contexto: devuelve el original) y CONFLICTO_SOLICITUD (mismo requestId
-- con otra solicitud).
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
    DECLARE @Resultado varchar(30), @Id uniqueidentifier = @ComandoId, @Bloqueo int, @x int;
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
                SELECT @x = HogarId FROM simulation.SesionSimulacion WITH (HOLDLOCK) WHERE SesionSimulacionId = @SesionSimulacionId;
            END;
            EXEC automation.PRC_COMANDO_CREAR_INTERNO @ComandoId, @HogarId, @DispositivoId, @SesionSimulacionId, @Accion, @Origen, @Desbloqueo,
                 @RequestId, NULL, @AhoraUtc, @Resultado OUTPUT;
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

-- Vence los pendientes sin acuse a los 10 s reales (RNF-08): pasan a sin_respuesta y el equipo conserva su estado.
CREATE OR ALTER PROCEDURE automation.PRC_COMANDO_VENCER
    @AhoraUtc datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @v TABLE (ComandoId uniqueidentifier PRIMARY KEY, HogarId int, DispositivoId int, SesionSimulacionId uniqueidentifier,
                      Accion nvarchar(10), Origen nvarchar(10));

    -- READPAST: un comando que un acuse tiene bloqueado se resuelve con ese acuse, no aquí.
    UPDATE automation.Comando WITH (READPAST)
    SET Estado = N'sin_respuesta', Motivo = N'sin acuse en 10 s'
    OUTPUT inserted.ComandoId, inserted.HogarId, inserted.DispositivoId, inserted.SesionSimulacionId, inserted.Accion, inserted.Origen INTO @v
    WHERE Estado = N'pendiente' AND ExpiraUtc <= @AhoraUtc;

    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
    SELECT NULL, N'COMANDO_SIN_RESPUESTA', N'mqtt', CONCAT(N'ComandoId=', ComandoId, N' DispositivoId=', DispositivoId) FROM @v;

    -- Se relee el estado: un acuse tardío pudo confirmarlo entre tanto y su aviso ya salió; no se emite uno obsoleto.
    SELECT v.ComandoId, v.HogarId, v.DispositivoId, v.SesionSimulacionId, v.Accion, v.Origen, c.Estado,
           COALESCE(s.EstadoConfirmado, d.EstadoConfirmado) AS EstadoConfirmado,
           CAST(COALESCE(s.BloqueadoPorLimite, d.BloqueadoPorLimite, 0) AS bit) AS BloqueadoPorLimite
    FROM @v v
    JOIN automation.Comando c ON c.ComandoId = v.ComandoId AND c.Estado = N'sin_respuesta'
    LEFT JOIN devices.Dispositivo d ON d.DispositivoId = v.DispositivoId AND v.SesionSimulacionId IS NULL
    LEFT JOIN simulation.DispositivoSimulacion s ON s.DispositivoId = v.DispositivoId AND s.SesionSimulacionId = v.SesionSimulacionId;
END
GO

-- Pendientes por publicar: los nunca enviados y los que llevan @ReintentoSegundos sin acuse, mientras no venzan.
CREATE OR ALTER PROCEDURE automation.PRC_COMANDO_POR_ENVIAR
    @AhoraUtc          datetime2(3),
    @ReintentoSegundos int,
    @ComandoId         uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE automation.Comando WITH (READPAST)
    SET UltimoEnvioUtc = @AhoraUtc, Intentos = Intentos + 1
    OUTPUT inserted.ComandoId, inserted.HogarId, inserted.DispositivoId, inserted.SesionSimulacionId, inserted.Revision, inserted.Secuencia,
           inserted.Accion, inserted.Origen, inserted.ExpiraUtc
    WHERE Estado = N'pendiente' AND ExpiraUtc > @AhoraUtc
      AND (@ComandoId IS NULL OR ComandoId = @ComandoId)
      AND (@ComandoId IS NOT NULL OR UltimoEnvioUtc IS NULL OR UltimoEnvioUtc <= DATEADD(second, -@ReintentoSegundos, @AhoraUtc));
END
GO

-- Acuse del simulador (energy/v1/devices/command-ack). Resultado: CONFIRMADO | RECHAZADO | TARDIO | IGNORADO.
-- Tardío = el comando ya había vencido o sido sustituido: el historial adopta lo que informa el simulador y se registra
-- en la bitácora (RF-24). El estado del equipo solo avanza con una secuencia más nueva que la última aplicada.
CREATE OR ALTER PROCEDURE automation.PRC_COMANDO_ACUSE
    @ComandoId          uniqueidentifier,
    @HogarId            int,
    @DispositivoId      int,
    @SesionSimulacionId uniqueidentifier = NULL,
    @Secuencia          bigint,
    @Resultado          varchar(10),
    @EstadoConfirmado   bit = NULL,
    @Error              nvarchar(200) = NULL,
    @AhoraUtc           datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Salida varchar(15) = 'IGNORADO', @Estado nvarchar(15), @Nuevo nvarchar(15), @Accion nvarchar(10), @Origen nvarchar(10),
            @Desbloqueo bit, @CmdSesion uniqueidentifier, @CmdSecuencia bigint, @Aplicada bigint, @Bloqueo int, @x int,
            @Expira datetime2(3), @AcuseUtc datetime2(3);

    SELECT @CmdSesion = SesionSimulacionId, @CmdSecuencia = Secuencia
    FROM automation.Comando WHERE ComandoId = @ComandoId AND HogarId = @HogarId AND DispositivoId = @DispositivoId;
    IF @CmdSecuencia IS NULL OR @CmdSecuencia <> @Secuencia OR @Resultado NOT IN ('applied', 'error')
       OR NOT ((@SesionSimulacionId IS NULL AND @CmdSesion IS NULL) OR @CmdSesion = @SesionSimulacionId)
    BEGIN
        SELECT CAST('IGNORADO' AS varchar(15)) AS Resultado, CAST(NULL AS uniqueidentifier) AS ComandoId, CAST(NULL AS int) AS HogarId,
               CAST(NULL AS int) AS DispositivoId, CAST(NULL AS uniqueidentifier) AS SesionSimulacionId, CAST(NULL AS nvarchar(10)) AS Accion,
               CAST(NULL AS nvarchar(10)) AS Origen, CAST(NULL AS nvarchar(15)) AS Estado, CAST(NULL AS bit) AS EstadoConfirmado,
               CAST(NULL AS bit) AS BloqueadoPorLimite;
        RETURN;
    END;

    DECLARE @Recurso nvarchar(255) = CONCAT(N'med:', @DispositivoId, N':', COALESCE(CONVERT(nvarchar(36), @CmdSesion), N'normal'));
    BEGIN TRANSACTION;
    EXEC @Bloqueo = sp_getapplock @Resource = @Recurso, @LockMode = 'Exclusive', @LockOwner = 'Transaction';
    IF @Bloqueo < 0 THROW 50012, N'No se obtuvo el bloqueo del dispositivo.', 1;
    IF @CmdSesion IS NULL
        SELECT @Aplicada = SecuenciaAplicada FROM devices.Dispositivo WITH (UPDLOCK, HOLDLOCK) WHERE DispositivoId = @DispositivoId;
    ELSE
    BEGIN
        SELECT @x = DispositivoId FROM devices.Dispositivo WITH (HOLDLOCK) WHERE DispositivoId = @DispositivoId;
        SELECT @x = HogarId FROM simulation.SesionSimulacion WITH (HOLDLOCK) WHERE SesionSimulacionId = @CmdSesion;
        SELECT @Aplicada = SecuenciaAplicada FROM simulation.DispositivoSimulacion WITH (UPDLOCK, HOLDLOCK)
        WHERE SesionSimulacionId = @CmdSesion AND DispositivoId = @DispositivoId;
    END;
    SELECT @Estado = Estado, @Accion = Accion, @Origen = Origen, @Desbloqueo = Desbloqueo, @Expira = ExpiraUtc, @AcuseUtc = AcuseUtc
    FROM automation.Comando WITH (UPDLOCK, HOLDLOCK) WHERE ComandoId = @ComandoId;

    IF @Resultado = 'applied'
        SET @EstadoConfirmado = COALESCE(@EstadoConfirmado, CASE WHEN @Accion = N'encender' THEN 1 ELSE 0 END);
    ELSE
        SET @EstadoConfirmado = NULL;

    -- El plazo se mide con ExpiraUtc, no con el estado: el trabajador puede no haber vencido aún el comando.
    IF @Estado = N'pendiente' AND @Expira > @AhoraUtc
        SELECT @Salida = CASE WHEN @Resultado = 'applied' THEN 'CONFIRMADO' ELSE 'RECHAZADO' END,
               @Nuevo = CASE WHEN @Resultado = 'applied' THEN N'confirmado' ELSE N'rechazado' END;
    ELSE IF @Estado IN (N'pendiente', N'sin_respuesta', N'sustituido') AND @AcuseUtc IS NULL
        -- Tardío: un applied confirma; un error solo deja constancia y el comando queda sin respuesta (o sustituido). La
        -- marca AcuseUtc hace idempotente la reentrega del mismo acuse.
        SELECT @Salida = 'TARDIO',
               @Nuevo = CASE WHEN @Resultado = 'applied' THEN N'confirmado' WHEN @Estado = N'pendiente' THEN N'sin_respuesta' ELSE @Estado END;

    IF @Nuevo IS NOT NULL
        UPDATE automation.Comando
        SET Estado = @Nuevo, AcuseUtc = @AhoraUtc, AcuseTardio = CASE WHEN @Salida = 'TARDIO' THEN 1 ELSE 0 END,
            EstadoConfirmado = @EstadoConfirmado, Motivo = CASE WHEN @Resultado = 'error' THEN @Error ELSE Motivo END
        WHERE ComandoId = @ComandoId;

    IF @Resultado = 'applied' AND @Salida IN ('CONFIRMADO', 'TARDIO') AND @Secuencia > @Aplicada
    BEGIN
        IF @CmdSesion IS NULL
            UPDATE devices.Dispositivo
            SET EstadoConfirmado = @EstadoConfirmado, SecuenciaAplicada = @Secuencia,
                BloqueadoPorLimite = CASE WHEN @Origen = N'limite' AND @Accion = N'apagar' THEN 1
                                          WHEN @Accion = N'encender' AND @Desbloqueo = 1 THEN 0 ELSE BloqueadoPorLimite END
            WHERE DispositivoId = @DispositivoId;
        ELSE
            UPDATE simulation.DispositivoSimulacion
            SET EstadoConfirmado = @EstadoConfirmado, SecuenciaAplicada = @Secuencia,
                BloqueadoPorLimite = CASE WHEN @Origen = N'limite' AND @Accion = N'apagar' THEN 1
                                          WHEN @Accion = N'encender' AND @Desbloqueo = 1 THEN 0 ELSE BloqueadoPorLimite END
            WHERE SesionSimulacionId = @CmdSesion AND DispositivoId = @DispositivoId;
    END;

    IF @Salida IN ('RECHAZADO', 'TARDIO')
        INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
        VALUES (NULL, CASE WHEN @Salida = 'RECHAZADO' THEN N'COMANDO_RECHAZADO' ELSE N'COMANDO_ACUSE_TARDIO' END, N'mqtt',
                LEFT(CONCAT(N'ComandoId=', @ComandoId, N' DispositivoId=', @DispositivoId, N' Resultado=', @Resultado,
                            CASE WHEN @Error IS NULL THEN N'' ELSE CONCAT(N' Error=', @Error) END), 400));
    COMMIT TRANSACTION;

    SELECT @Salida AS Resultado, c.ComandoId, c.HogarId, c.DispositivoId, c.SesionSimulacionId, c.Accion, c.Origen, c.Estado,
           COALESCE(s.EstadoConfirmado, d.EstadoConfirmado) AS EstadoConfirmado,
           CAST(COALESCE(s.BloqueadoPorLimite, d.BloqueadoPorLimite, 0) AS bit) AS BloqueadoPorLimite
    FROM automation.Comando c
    LEFT JOIN devices.Dispositivo d ON d.DispositivoId = c.DispositivoId AND c.SesionSimulacionId IS NULL
    LEFT JOIN simulation.DispositivoSimulacion s ON s.DispositivoId = c.DispositivoId AND s.SesionSimulacionId = c.SesionSimulacionId
    WHERE c.ComandoId = @ComandoId;
END
GO

-- Historial de comandos (RF-31): filtros opcionales por dispositivo y rango de creación; contexto normal si la sesión es
-- nula. Primer conjunto: total; segundo: la página, más recientes primero.
CREATE OR ALTER PROCEDURE automation.PRC_COMANDO_LISTAR
    @HogarId            int,
    @DispositivoId      int = NULL,
    @DesdeUtc           datetime2(3) = NULL,
    @HastaUtc           datetime2(3) = NULL,
    @SesionSimulacionId uniqueidentifier = NULL,
    @Page               int = 1,
    @PageSize           int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SELECT COUNT(*) FROM automation.Comando c
    WHERE c.HogarId = @HogarId
      AND (@DispositivoId IS NULL OR c.DispositivoId = @DispositivoId)
      AND (@DesdeUtc IS NULL OR c.CreadoUtc >= @DesdeUtc) AND (@HastaUtc IS NULL OR c.CreadoUtc < @HastaUtc)
      AND ((@SesionSimulacionId IS NULL AND c.SesionSimulacionId IS NULL) OR c.SesionSimulacionId = @SesionSimulacionId);

    SELECT c.ComandoId, c.DispositivoId, d.Nombre AS Dispositivo, c.SesionSimulacionId, c.Accion, c.Origen, c.Estado, c.Secuencia,
           c.CreadoUtc, c.ExpiraUtc, c.AcuseUtc, c.AcuseTardio, c.EstadoConfirmado, c.Motivo
    FROM automation.Comando c JOIN devices.Dispositivo d ON d.DispositivoId = c.DispositivoId
    WHERE c.HogarId = @HogarId
      AND (@DispositivoId IS NULL OR c.DispositivoId = @DispositivoId)
      AND (@DesdeUtc IS NULL OR c.CreadoUtc >= @DesdeUtc) AND (@HastaUtc IS NULL OR c.CreadoUtc < @HastaUtc)
      AND ((@SesionSimulacionId IS NULL AND c.SesionSimulacionId IS NULL) OR c.SesionSimulacionId = @SesionSimulacionId)
    ORDER BY c.CreadoUtc DESC, c.ComandoId
    OFFSET (@Page - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
END
GO

CREATE OR ALTER PROCEDURE automation.PRC_COMANDO_OBTENER
    @HogarId   int,
    @ComandoId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SELECT c.ComandoId, c.DispositivoId, d.Nombre AS Dispositivo, c.SesionSimulacionId, c.Accion, c.Origen, c.Estado, c.Secuencia,
           c.CreadoUtc, c.ExpiraUtc, c.AcuseUtc, c.AcuseTardio, c.EstadoConfirmado, c.Motivo
    FROM automation.Comando c JOIN devices.Dispositivo d ON d.DispositivoId = c.DispositivoId
    WHERE c.HogarId = @HogarId AND c.ComandoId = @ComandoId;
END
GO
