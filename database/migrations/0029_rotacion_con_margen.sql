-- Fase 5: rotación del refresco con un margen de 30 s (RNF-05). Si el navegador recarga a mitad de una renovación, el
-- servidor ya rotó el secreto pero la cookie nueva no llegó; el navegador repite con el anterior. El servicio deriva el
-- secreto nuevo del anterior con una clave del servidor (HMAC), así que el reintento pide el mismo hash nuevo y recibe la
-- misma cookie: dos respuestas cruzadas no dejan una cookie inválida. El anterior sirve solo para ese mismo nuevo, dentro
-- de 30 s desde la rotación y mientras no haya otra; el margen no se extiende con los reintentos.
ALTER TABLE [identity].Sesion ADD HashRefreshAnterior varbinary(32) NULL, RotadaUtc datetime2(3) NULL;
GO
CREATE INDEX IX_Sesion_HashRefreshAnterior ON [identity].Sesion (HashRefreshAnterior) WHERE HashRefreshAnterior IS NOT NULL;
GO

CREATE OR ALTER PROCEDURE [identity].PRC_SESION_REFRESCAR
    @HashRefreshActual varbinary(32),
    @HashRefreshNuevo  varbinary(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    DECLARE @r TABLE (SesionId uniqueidentifier, UsuarioId int);
    DECLARE @UsuarioSesion int = (SELECT TOP (1) UsuarioId FROM [identity].Sesion
                                  WHERE HashRefresh = @HashRefreshActual OR HashRefreshAnterior = @HashRefreshActual);
    IF @UsuarioSesion IS NULL
    BEGIN
        SELECT CAST(NULL AS uniqueidentifier) AS SesionId, CAST(NULL AS int) AS UsuarioId, CAST(NULL AS nvarchar(20)) AS Rol, CAST(NULL AS int) AS HogarId
        WHERE 1 = 0;
        RETURN;
    END;

    -- Mismo orden de bloqueo que en 0012: Usuario y después Sesion.
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM [identity].Usuario WITH (HOLDLOCK) WHERE UsuarioId = @UsuarioSesion AND Activo = 1)
    BEGIN
        UPDATE [identity].Sesion SET HashRefreshAnterior = HashRefresh, HashRefresh = @HashRefreshNuevo, RotadaUtc = @ahora
        OUTPUT inserted.SesionId, inserted.UsuarioId INTO @r
        WHERE HashRefresh = @HashRefreshActual
          AND UsuarioId = @UsuarioSesion
          AND RevocadaUtc IS NULL
          AND ExpiraUtc > @ahora
          AND UltimaActividadUtc >= DATEADD(minute, -30, @ahora);
        -- Reintento de la misma rotación (la cookie nueva no llegó): no cambia nada y devuelve la sesión.
        IF NOT EXISTS (SELECT 1 FROM @r)
            INSERT INTO @r (SesionId, UsuarioId)
            SELECT SesionId, UsuarioId FROM [identity].Sesion WITH (UPDLOCK, HOLDLOCK)
            WHERE HashRefreshAnterior = @HashRefreshActual
              AND HashRefresh = @HashRefreshNuevo
              AND RotadaUtc >= DATEADD(second, -30, @ahora)
              AND UsuarioId = @UsuarioSesion
              AND RevocadaUtc IS NULL
              AND ExpiraUtc > @ahora
              AND UltimaActividadUtc >= DATEADD(minute, -30, @ahora);
    END;
    COMMIT TRANSACTION;

    SELECT r.SesionId, r.UsuarioId, u.Rol, h.HogarId
    FROM @r r
    JOIN [identity].Usuario u ON u.UsuarioId = r.UsuarioId
    LEFT JOIN households.Hogar h ON h.UsuarioId = u.UsuarioId;
END
GO
