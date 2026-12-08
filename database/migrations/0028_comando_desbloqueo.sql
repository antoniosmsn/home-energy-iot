-- Corrección de la revisión final del incremento 3 (H-031): la orden publicada lleva Desbloqueo, para que el simulador
-- rechace un encendido que no sea el desbloqueo confirmado mientras el equipo siga bloqueado por límite (el backend
-- puede no saberlo aún si el acuse del apagado por límite llegó tarde).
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
           inserted.Accion, inserted.Origen, inserted.ExpiraUtc, inserted.Desbloqueo
    WHERE Estado = N'pendiente' AND ExpiraUtc > @AhoraUtc
      AND (@ComandoId IS NULL OR ComandoId = @ComandoId)
      AND (@ComandoId IS NOT NULL OR UltimoEnvioUtc IS NULL OR UltimoEnvioUtc <= DATEADD(second, -@ReintentoSegundos, @AhoraUtc));
END
GO
