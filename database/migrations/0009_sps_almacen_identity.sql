-- Incremento 1: actualización usada por el almacén Dapper de ASP.NET Core Identity (RNF-06): rehash de la contraseña
-- tras una verificación con parámetros antiguos y contraseña del usuario demo en desarrollo. No revoca sesiones.
CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_ACTUALIZAR
    @UsuarioId      int,
    @Nombre         nvarchar(100),
    @HashContrasena nvarchar(255)
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE [identity].Usuario SET Nombre = @Nombre, HashContrasena = @HashContrasena WHERE UsuarioId = @UsuarioId;
END
GO
