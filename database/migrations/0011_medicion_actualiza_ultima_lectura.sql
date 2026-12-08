-- Incremento 1: la medición normal aceptada actualiza la última lectura del dispositivo (XVI-F-3, ultimaLecturaUtc).
-- No retrocede con muestras atrasadas y no considera las sesiones de simulación acelerada.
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
    SET XACT_ABORT ON;
    DECLARE @MedicionId bigint;
    BEGIN TRY
        BEGIN TRANSACTION;
        INSERT INTO telemetry.Medicion (DispositivoId, MensajeId, PotenciaW, InstanteUtc, RecibidoUtc, SesionSimulacionId)
        VALUES (@DispositivoId, @MensajeId, @PotenciaW, @InstanteUtc, @RecibidoUtc, @SesionSimulacionId);
        SET @MedicionId = SCOPE_IDENTITY();

        IF @SesionSimulacionId IS NULL
            UPDATE devices.Dispositivo SET UltimaLecturaUtc = @InstanteUtc
            WHERE DispositivoId = @DispositivoId AND (UltimaLecturaUtc IS NULL OR UltimaLecturaUtc < @InstanteUtc);
        COMMIT TRANSACTION;

        SELECT CAST('INSERTADA' AS varchar(10)) AS Resultado, @MedicionId AS MedicionId;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        IF ERROR_NUMBER() IN (2627, 2601) AND ERROR_MESSAGE() LIKE '%UQ_Medicion_MensajeId%'
        BEGIN
            SELECT CAST('DUPLICADA' AS varchar(10)) AS Resultado, CAST(NULL AS bigint) AS MedicionId;
            RETURN;
        END;
        THROW;
    END CATCH
END
GO
