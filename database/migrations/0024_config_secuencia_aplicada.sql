-- Incremento 3, tarea 4: la configuración que recibe Python (devices/config, inventario y copia de una demostración)
-- lleva la última secuencia de comando aplicada que registró el backend (XVI-G-4). Python adopta estadoConfirmado y
-- bloqueadoPorLimite solo si esa secuencia no es menor que la suya, aunque la revisión no cambie.

CREATE OR ALTER VIEW devices.VW_CONFIG_SENSOR AS
SELECT d.DispositivoId, d.HogarId, d.Revision, p.PotenciaBaseW, p.VariacionPct, p.PeriodoUso, p.Escenario,
       d.EstadoConfirmado, d.BloqueadoPorLimite, t.Protegido, d.SecuenciaAplicada
FROM devices.Dispositivo d
JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
JOIN devices.PerfilSimulacion p ON p.DispositivoId = d.DispositivoId
WHERE d.EliminadoUtc IS NULL;
GO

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
           c.PotenciaBaseW, c.VariacionPct, c.PeriodoUso, c.Escenario, c.EstadoConfirmado, c.BloqueadoPorLimite, c.Protegido, o.Intentos,
           c.SecuenciaAplicada
    FROM @ops o
    LEFT JOIN devices.VW_CONFIG_SENSOR c ON c.DispositivoId = o.DispositivoId AND o.Accion = N'upsert'
    WHERE o.Accion = N'delete' OR c.Revision = o.Revision
    ORDER BY o.DispositivoId, o.Revision;
END
GO

CREATE OR ALTER PROCEDURE devices.PRC_INVENTARIO_SENSORES
AS
BEGIN
    SET NOCOUNT ON;
    SELECT CAST(NULL AS uniqueidentifier) AS OperacionId, HogarId, DispositivoId, Revision, CAST(N'upsert' AS nvarchar(12)) AS Accion,
           PotenciaBaseW, VariacionPct, PeriodoUso, Escenario, EstadoConfirmado, BloqueadoPorLimite, Protegido, 0 AS Intentos, SecuenciaAplicada
    FROM devices.VW_CONFIG_SENSOR
    ORDER BY DispositivoId;
END
GO

CREATE OR ALTER PROCEDURE simulation.PRC_SIMULACION_DISPOSITIVOS
    @SesionSimulacionId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SELECT s.HogarId, d.DispositivoId, d.Revision,
           CAST(JSON_VALUE(d.PerfilJson, '$.potenciaBaseW') AS decimal(8,2)) AS PotenciaBaseW,
           CAST(JSON_VALUE(d.PerfilJson, '$.variacionPct') AS decimal(5,2)) AS VariacionPct,
           CAST(JSON_VALUE(d.PerfilJson, '$.periodosUso') AS nvarchar(100)) AS PeriodoUso,
           d.Escenario, d.EstadoConfirmado, d.BloqueadoPorLimite, d.Protegido, d.EstadoSensor, d.UltimaLecturaUtc,
           d.SecuenciaAplicada
    FROM simulation.DispositivoSimulacion d
    JOIN simulation.SesionSimulacion s ON s.SesionSimulacionId = d.SesionSimulacionId
    WHERE d.SesionSimulacionId = @SesionSimulacionId
    ORDER BY d.DispositivoId;
END
GO
