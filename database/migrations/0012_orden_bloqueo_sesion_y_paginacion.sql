-- Incremento 1 (revisión): validar y refrescar una sesión toman los bloqueos en el orden común Usuario → Sesion, igual
-- que deshabilitar una cuenta (PRC_USUARIO_SET_ESTADO), para evitar interbloqueos. La paginación calcula el
-- desplazamiento en bigint para no desbordar con páginas altas.

CREATE OR ALTER PROCEDURE [identity].PRC_SESION_VALIDAR
    @SesionId       uniqueidentifier,
    @TocarActividad bit
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    DECLARE @Motivo varchar(20), @UsuarioId int, @Rol nvarchar(20), @HogarId int, @Activo bit;
    DECLARE @UsuarioSesion int = (SELECT UsuarioId FROM [identity].Sesion WHERE SesionId = @SesionId);

    BEGIN TRANSACTION;
    SELECT @UsuarioId = u.UsuarioId, @Rol = u.Rol, @Activo = u.Activo, @HogarId = h.HogarId
    FROM [identity].Usuario u WITH (HOLDLOCK)
    LEFT JOIN households.Hogar h ON h.UsuarioId = u.UsuarioId
    WHERE u.UsuarioId = @UsuarioSesion;

    SELECT @Motivo = CASE
               WHEN s.RevocadaUtc IS NOT NULL THEN 'REVOCADA'
               WHEN @Activo = 0 THEN 'CUENTA_INACTIVA'
               WHEN s.ExpiraUtc <= @ahora THEN 'VENCIDA'
               WHEN s.UltimaActividadUtc < DATEADD(minute, -30, @ahora) THEN 'INACTIVA'
           END
    FROM [identity].Sesion s WITH (UPDLOCK, HOLDLOCK)
    WHERE s.SesionId = @SesionId AND s.UsuarioId = @UsuarioId;
    IF @@ROWCOUNT = 0
        SET @Motivo = 'INEXISTENTE';

    IF @Motivo IS NULL AND @TocarActividad = 1
        UPDATE [identity].Sesion SET UltimaActividadUtc = @ahora WHERE SesionId = @SesionId;
    COMMIT TRANSACTION;

    SELECT CAST(CASE WHEN @Motivo IS NULL THEN 1 ELSE 0 END AS bit) AS Valida,
           @Motivo AS Motivo,
           CASE WHEN @Motivo IS NULL THEN @UsuarioId END AS UsuarioId,
           CASE WHEN @Motivo IS NULL THEN @Rol END AS Rol,
           CASE WHEN @Motivo IS NULL THEN @HogarId END AS HogarId;
END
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
    DECLARE @UsuarioSesion int = (SELECT UsuarioId FROM [identity].Sesion WHERE HashRefresh = @HashRefreshActual);
    IF @UsuarioSesion IS NULL
    BEGIN
        SELECT CAST(NULL AS uniqueidentifier) AS SesionId, CAST(NULL AS int) AS UsuarioId, CAST(NULL AS nvarchar(20)) AS Rol, CAST(NULL AS int) AS HogarId
        WHERE 1 = 0;
        RETURN;
    END;

    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM [identity].Usuario WITH (HOLDLOCK) WHERE UsuarioId = @UsuarioSesion AND Activo = 1)
        UPDATE [identity].Sesion SET HashRefresh = @HashRefreshNuevo
        OUTPUT inserted.SesionId, inserted.UsuarioId INTO @r
        WHERE HashRefresh = @HashRefreshActual
          AND UsuarioId = @UsuarioSesion
          AND RevocadaUtc IS NULL
          AND ExpiraUtc > @ahora
          AND UltimaActividadUtc >= DATEADD(minute, -30, @ahora);
    COMMIT TRANSACTION;

    SELECT r.SesionId, r.UsuarioId, u.Rol, h.HogarId
    FROM @r r
    JOIN [identity].Usuario u ON u.UsuarioId = r.UsuarioId
    LEFT JOIN households.Hogar h ON h.UsuarioId = u.UsuarioId;
END
GO

CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_LIST
    @Page     int,
    @PageSize int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT COUNT(*) AS Total FROM [identity].Usuario;
    SELECT UsuarioId, Nombre, Correo, Rol, Activo
    FROM [identity].Usuario
    ORDER BY UsuarioId
    OFFSET (CAST(@Page AS bigint) - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
END
GO

CREATE OR ALTER PROCEDURE audit.PRC_BITACORA_LIST
    @Page     int,
    @PageSize int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT COUNT(*) AS Total FROM audit.Bitacora;
    SELECT BitacoraId, InstanteUtc, Evento, Origen, UsuarioId, Detalle
    FROM audit.Bitacora
    ORDER BY InstanteUtc DESC, BitacoraId DESC
    OFFSET (CAST(@Page AS bigint) - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
END
GO
