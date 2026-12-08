-- SPs de la fase 0. Todo acceso a datos de producción pasa por SPs (hallazgo H-001).

-- Registra una muestra. Devuelve INSERTADA con su id, o DUPLICADA si el MensajeId ya existe (RF-09, RNF-08).
-- La unicidad la garantiza UQ_Medicion_MensajeId, también ante inserciones concurrentes.
CREATE OR ALTER PROCEDURE telemetry.PRC_MEDICION_INSERT
    @MensajeId          uniqueidentifier,
    @DispositivoId      int,
    @PotenciaW          decimal(8,2),
    @InstanteUtc        datetime2(3),
    @RecibidoUtc        datetime2(3),
    @SesionSimulacionId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    BEGIN TRY
        INSERT INTO telemetry.Medicion (DispositivoId, MensajeId, PotenciaW, InstanteUtc, RecibidoUtc, SesionSimulacionId)
        VALUES (@DispositivoId, @MensajeId, @PotenciaW, @InstanteUtc, @RecibidoUtc, @SesionSimulacionId);

        SELECT CAST('INSERTADA' AS varchar(10)) AS Resultado, CAST(SCOPE_IDENTITY() AS bigint) AS MedicionId;
    END TRY
    BEGIN CATCH
        IF ERROR_NUMBER() IN (2627, 2601) AND ERROR_MESSAGE() LIKE '%UQ_Medicion_MensajeId%'
        BEGIN
            SELECT CAST('DUPLICADA' AS varchar(10)) AS Resultado, CAST(NULL AS bigint) AS MedicionId;
            RETURN;
        END;
        THROW;
    END CATCH
END
GO

-- Contexto mínimo para validar una muestra: hogar dueño y si el dispositivo sigue activo (no eliminado, RF-06).
CREATE OR ALTER PROCEDURE devices.PRC_DISPOSITIVO_GET_CONTEXTO
    @DispositivoId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT DispositivoId,
           HogarId,
           CAST(CASE WHEN EliminadoUtc IS NULL THEN 1 ELSE 0 END AS bit) AS Activo
    FROM devices.Dispositivo
    WHERE DispositivoId = @DispositivoId;
END
GO

-- Comprobación de disponibilidad de SQL Server para el endpoint de salud.
CREATE OR ALTER PROCEDURE audit.PRC_SALUD_PING
AS
BEGIN
    SET NOCOUNT ON;
    SELECT SYSUTCDATETIME() AS InstanteUtc;
END
GO
