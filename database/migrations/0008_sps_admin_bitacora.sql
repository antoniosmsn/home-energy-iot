-- Incremento 1: SPs de administración y bitácora (RF-34, RNF-13; CU-21). El administrador consulta identificador,
-- nombre, correo, rol y estado de las cuentas, sin datos de consumo; la bitácora no guarda correos ni contraseñas.

-- Paginación: primer conjunto = total; segundo = página pedida (page ≥ 1).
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
    OFFSET (@Page - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
END
GO

-- Habilita o deshabilita una cuenta de hogar. Al deshabilitarla revoca sus sesiones y devuelve sus identificadores
-- (segundo conjunto) para cerrar las conexiones del hub. Resultado: OK | NO_ENCONTRADO | NO_PERMITIDO (administrador).
CREATE OR ALTER PROCEDURE [identity].PRC_USUARIO_SET_ESTADO
    @UsuarioId int,
    @Activo    bit,
    @AdminId   int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Rol nvarchar(20);
    DECLARE @revocadas TABLE (SesionId uniqueidentifier);

    BEGIN TRANSACTION;
    SELECT @Rol = Rol FROM [identity].Usuario WITH (UPDLOCK, HOLDLOCK) WHERE UsuarioId = @UsuarioId;   -- Usuario, luego Sesion
    IF @Rol IS NULL OR @Rol = N'Administrador'
    BEGIN
        COMMIT TRANSACTION;
        SELECT CAST(CASE WHEN @Rol IS NULL THEN 'NO_ENCONTRADO' ELSE 'NO_PERMITIDO' END AS varchar(20)) AS Resultado;
        SELECT SesionId FROM @revocadas;
        RETURN;
    END;

    UPDATE [identity].Usuario SET Activo = @Activo WHERE UsuarioId = @UsuarioId;
    IF @Activo = 0
        UPDATE [identity].Sesion SET RevocadaUtc = SYSUTCDATETIME()
        OUTPUT inserted.SesionId INTO @revocadas
        WHERE UsuarioId = @UsuarioId AND RevocadaUtc IS NULL;
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
    VALUES (@AdminId, CASE WHEN @Activo = 1 THEN N'USUARIO_HABILITADO' ELSE N'USUARIO_DESHABILITADO' END, N'admin',
            CONCAT(N'UsuarioId=', @UsuarioId));
    COMMIT TRANSACTION;

    SELECT CAST('OK' AS varchar(20)) AS Resultado;
    SELECT SesionId FROM @revocadas;
END
GO

CREATE OR ALTER PROCEDURE audit.PRC_BITACORA_INSERT
    @UsuarioId int           = NULL,
    @Evento    nvarchar(60),
    @Origen    nvarchar(20),
    @Detalle   nvarchar(400) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle) VALUES (@UsuarioId, @Evento, @Origen, @Detalle);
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
    OFFSET (@Page - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
END
GO
