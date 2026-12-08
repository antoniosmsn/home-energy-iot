-- Incremento 1: extensiones de identidad (sección XVI-A, diccionario de extensiones; Fig. 7).
-- Rol y estado de la cuenta, correo único sin distinguir mayúsculas, sesiones revocables, tokens de recuperación
-- guardados solo como hash y bitácora de auditoría (RNF-06, RNF-13).

ALTER TABLE [identity].Usuario ADD
    Rol    nvarchar(20) NOT NULL CONSTRAINT DF_Usuario_Rol DEFAULT N'UsuarioHogar',
    Activo bit          NOT NULL CONSTRAINT DF_Usuario_Activo DEFAULT 1;
GO

ALTER TABLE [identity].Usuario ADD
    CONSTRAINT CK_Usuario_Rol CHECK (Rol IN (N'UsuarioHogar', N'Administrador')),
    CONSTRAINT CK_Usuario_IntentosFallidos CHECK (IntentosFallidos BETWEEN 0 AND 5);
GO

-- El correo es único sin distinguir mayúsculas (XVI-A): columna normalizada con índice único.
ALTER TABLE [identity].Usuario DROP CONSTRAINT UQ_Usuario_Correo;
ALTER TABLE [identity].Usuario ADD CorreoNormalizado AS UPPER(LTRIM(RTRIM(Correo))) PERSISTED;
GO
CREATE UNIQUE INDEX UX_Usuario_CorreoNormalizado ON [identity].Usuario (CorreoNormalizado);
GO

CREATE TABLE [identity].Sesion (
    SesionId           uniqueidentifier NOT NULL CONSTRAINT PK_Sesion PRIMARY KEY,
    UsuarioId          int              NOT NULL CONSTRAINT FK_Sesion_Usuario REFERENCES [identity].Usuario (UsuarioId),
    CreadaUtc          datetime2(3)     NOT NULL,
    UltimaActividadUtc datetime2(3)     NOT NULL,
    ExpiraUtc          datetime2(3)     NOT NULL,
    RevocadaUtc        datetime2(3)     NULL,
    HashRefresh        varbinary(32)    NOT NULL
);
CREATE INDEX IX_Sesion_UsuarioId ON [identity].Sesion (UsuarioId) INCLUDE (RevocadaUtc);
CREATE UNIQUE INDEX UX_Sesion_HashRefresh ON [identity].Sesion (HashRefresh);
GO

CREATE TABLE [identity].TokenRecuperacion (
    TokenId   uniqueidentifier NOT NULL CONSTRAINT PK_TokenRecuperacion PRIMARY KEY,
    UsuarioId int              NOT NULL CONSTRAINT FK_TokenRecuperacion_Usuario REFERENCES [identity].Usuario (UsuarioId),
    HashToken varbinary(32)    NOT NULL CONSTRAINT UQ_TokenRecuperacion_HashToken UNIQUE,
    CreadoUtc datetime2(3)     NOT NULL,
    ExpiraUtc datetime2(3)     NOT NULL,
    UsadoUtc  datetime2(3)     NULL
);
GO

-- La referencia al usuario admite NULL: al eliminar la cuenta (CU-17) el evento se conserva sin vincularse a la persona.
CREATE TABLE audit.Bitacora (
    BitacoraId  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Bitacora PRIMARY KEY,
    UsuarioId   int                  NULL CONSTRAINT FK_Bitacora_Usuario REFERENCES [identity].Usuario (UsuarioId) ON DELETE SET NULL,
    Evento      nvarchar(60)         NOT NULL,
    Origen      nvarchar(20)         NOT NULL,
    Detalle     nvarchar(400)        NULL,
    InstanteUtc datetime2(3)         NOT NULL CONSTRAINT DF_Bitacora_InstanteUtc DEFAULT SYSUTCDATETIME()
);
CREATE INDEX IX_Bitacora_InstanteUtc ON audit.Bitacora (InstanteUtc DESC);
GO
