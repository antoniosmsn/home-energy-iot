-- Incremento 2: detección de sensores desconectados (RF-11). Un sensor activo pasa a desconectado cuando no recibe
-- muestras válidas durante el umbral, medido con el reloj real (UltimaRecepcionUtc) en su contexto; si nunca recibió
-- una, desde que entró en el estado activo. Los estados de aprovisionamiento (pendiente, error) no cambian por tiempo.
-- La última lectura se conserva. Devuelve los sensores que cambiaron, con el instante del cambio (DesdeUtc), para avisar
-- a la PWA; el cliente usa DesdeUtc para no aplicar un estado más viejo que el que ya tiene.

CREATE INDEX IX_Dispositivo_SensorActivo ON devices.Dispositivo (EstadoSensor)
    INCLUDE (UltimaRecepcionUtc, EstadoDesdeUtc, HogarId, Revision, EliminadoUtc) WHERE EstadoSensor = N'activo';
GO

CREATE OR ALTER PROCEDURE devices.PRC_SENSOR_MARCAR_DESCONECTADOS
    @AhoraUtc       datetime2(3),
    @UmbralSegundos int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @limite datetime2(3) = DATEADD(second, -@UmbralSegundos, @AhoraUtc);
    DECLARE @cambios TABLE (HogarId int, DispositivoId int, SesionSimulacionId uniqueidentifier NULL, Revision bigint, DesdeUtc datetime2(3));

    -- Una sola transacción: o se confirman ambos contextos y se devuelven, o ninguno (no se pierden avisos).
    BEGIN TRANSACTION;
    UPDATE devices.Dispositivo
    SET EstadoSensor = N'desconectado', EstadoDesdeUtc = @AhoraUtc
    OUTPUT inserted.HogarId, inserted.DispositivoId, NULL, inserted.Revision, inserted.EstadoDesdeUtc INTO @cambios
    WHERE EstadoSensor = N'activo' AND EliminadoUtc IS NULL
      AND COALESCE(UltimaRecepcionUtc, EstadoDesdeUtc) <= @limite;

    UPDATE ds
    SET EstadoSensor = N'desconectado', EstadoDesdeUtc = @AhoraUtc
    OUTPUT s.HogarId, inserted.DispositivoId, inserted.SesionSimulacionId, inserted.Revision, inserted.EstadoDesdeUtc INTO @cambios
    FROM simulation.DispositivoSimulacion ds
    JOIN simulation.SesionSimulacion s ON s.SesionSimulacionId = ds.SesionSimulacionId
    WHERE ds.EstadoSensor = N'activo' AND s.Estado = N'activa'
      AND COALESCE(ds.UltimaRecepcionUtc, ds.EstadoDesdeUtc) <= @limite;
    COMMIT TRANSACTION;

    SELECT HogarId, DispositivoId, SesionSimulacionId, Revision, DesdeUtc FROM @cambios ORDER BY HogarId, DispositivoId;
END
GO
