-- Núcleo del modelo de datos para la fase 0. Columnas base de la Fig. 6 del paper (anexo 9-bis del diseño);
-- los incrementos siguientes agregan las extensiones de la sección XVI-A y la Fig. 7 con scripts nuevos.

CREATE TABLE [identity].Usuario (
    UsuarioId        int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Usuario PRIMARY KEY,
    Correo           nvarchar(254)     NOT NULL,
    Nombre           nvarchar(100)     NOT NULL,
    HashContrasena   nvarchar(255)     NOT NULL,
    AvisoAceptadoUtc datetime2(3)      NOT NULL,
    IntentosFallidos tinyint           NOT NULL CONSTRAINT DF_Usuario_IntentosFallidos DEFAULT 0,
    BloqueoHastaUtc  datetime2(3)      NULL,
    CONSTRAINT UQ_Usuario_Correo UNIQUE (Correo)
);

CREATE TABLE households.Hogar (
    HogarId   int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hogar PRIMARY KEY,
    UsuarioId int               NOT NULL CONSTRAINT FK_Hogar_Usuario REFERENCES [identity].Usuario (UsuarioId),
    CONSTRAINT UQ_Hogar_UsuarioId UNIQUE (UsuarioId)
);

CREATE TABLE devices.Dispositivo (
    DispositivoId      int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Dispositivo PRIMARY KEY,
    HogarId            int               NOT NULL CONSTRAINT FK_Dispositivo_Hogar REFERENCES households.Hogar (HogarId),
    Nombre             nvarchar(80)      NOT NULL,
    Tipo               nvarchar(40)      NOT NULL,
    Habitacion         nvarchar(60)      NOT NULL,
    ApagadoAutomatico  bit               NOT NULL CONSTRAINT DF_Dispositivo_ApagadoAutomatico DEFAULT 0,
    BloqueadoPorLimite bit               NOT NULL CONSTRAINT DF_Dispositivo_BloqueadoPorLimite DEFAULT 0,
    EliminadoUtc       datetime2(3)      NULL
);
CREATE INDEX IX_Dispositivo_HogarId ON devices.Dispositivo (HogarId);

CREATE TABLE telemetry.Medicion (
    MedicionId         bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Medicion PRIMARY KEY,
    DispositivoId      int                  NOT NULL CONSTRAINT FK_Medicion_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    MensajeId          uniqueidentifier     NOT NULL,
    PotenciaW          decimal(8,2)         NOT NULL,
    InstanteUtc        datetime2(3)         NOT NULL,
    RecibidoUtc        datetime2(3)         NOT NULL,
    SesionSimulacionId uniqueidentifier     NULL,   -- NULL = contexto normal (XVI-A)
    CONSTRAINT UQ_Medicion_MensajeId UNIQUE (MensajeId),
    CONSTRAINT CK_Medicion_PotenciaW CHECK (PotenciaW >= 0)
);
CREATE INDEX IX_Medicion_Dispositivo_Sesion_Instante ON telemetry.Medicion (DispositivoId, SesionSimulacionId, InstanteUtc);
