-- Incremento 1 (revisión): cierra dos carreras entre el inicio de sesión y el restablecimiento de la contraseña.
-- 1) La sesión solo se crea si el hash verificado sigue vigente y la cuenta sigue activa y sin bloqueo.
-- 2) El rehash de Identity solo escribe si el hash no cambió desde que se leyó.

CREATE OR ALTER PROCEDURE [identity].PRC_SESION_CREAR_VERIFICADA
    @SesionId       uniqueidentifier,
    @UsuarioId      int,
    @HashRefresh    varbinary(32),
    @HashContrasena nvarchar(255)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    INSERT INTO [identity].Sesion (SesionId, UsuarioId, CreadaUtc, UltimaActividadUtc, ExpiraUtc, HashRefresh)
    SELECT @SesionId, UsuarioId, @ahora, @ahora, DATEADD(hour, 12, @ahora), @HashRefresh
    FROM [identity].Usuario
    WHERE UsuarioId = @UsuarioId AND HashContrasena = @HashContrasena AND Activo = 1
      AND (BloqueoHastaUtc IS NULL OR BloqueoHastaUtc <= @ahora);
    SELECT CAST(@@ROWCOUNT AS bit) AS Creada;
END
GO

CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_ACTUALIZAR
    @UsuarioId      int,
    @Nombre         nvarchar(100),
    @HashContrasena nvarchar(255),
    @HashAnterior   nvarchar(255) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE [identity].Usuario SET Nombre = @Nombre, HashContrasena = @HashContrasena
    WHERE UsuarioId = @UsuarioId AND (@HashAnterior IS NULL OR HashContrasena = @HashAnterior);
END
GO
