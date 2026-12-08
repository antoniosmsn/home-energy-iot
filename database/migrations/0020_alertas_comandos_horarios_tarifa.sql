-- Incremento 3: esquema de alertas (RF-18, RF-19), comandos (RF-24, RF-25, RF-31), horarios (RF-23) y tarifa (RF-20)
-- según XVI-A. Los procedimientos van en las migraciones siguientes.

-- Alerta por exceso del límite diario: una por dispositivo, contexto y día local (RF-18, RNF-08).
CREATE TABLE alerts.Alerta (
    AlertaId           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Alerta PRIMARY KEY,
    HogarId            int               NOT NULL CONSTRAINT FK_Alerta_Hogar REFERENCES households.Hogar (HogarId),
    DispositivoId      int               NOT NULL CONSTRAINT FK_Alerta_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    SesionSimulacionId uniqueidentifier  NULL CONSTRAINT FK_Alerta_Sesion REFERENCES simulation.SesionSimulacion (SesionSimulacionId),
    DiaLocal           date              NOT NULL,
    LimiteKWh          decimal(8,2)      NOT NULL,
    ConsumoKWh         decimal(18,9)     NOT NULL,
    CreadaUtc          datetime2(3)      NOT NULL,
    LeidaUtc           datetime2(3)      NULL
);
CREATE UNIQUE INDEX UQ_Alerta_Normal ON alerts.Alerta (DispositivoId, DiaLocal) WHERE SesionSimulacionId IS NULL;
CREATE UNIQUE INDEX UQ_Alerta_Sesion ON alerts.Alerta (DispositivoId, SesionSimulacionId, DiaLocal) WHERE SesionSimulacionId IS NOT NULL;
CREATE INDEX IX_Alerta_Hogar ON alerts.Alerta (HogarId, SesionSimulacionId, CreadaUtc DESC);
GO

-- Comandos de encendido y apagado (XVI-A, XVI-F-5, XVI-G-4). Funciona como outbox: se registra antes de publicarse.
CREATE TABLE automation.Comando (
    ComandoId          uniqueidentifier NOT NULL CONSTRAINT PK_Comando PRIMARY KEY,
    HogarId            int              NOT NULL CONSTRAINT FK_Comando_Hogar REFERENCES households.Hogar (HogarId),
    DispositivoId      int              NOT NULL CONSTRAINT FK_Comando_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    SesionSimulacionId uniqueidentifier NULL CONSTRAINT FK_Comando_Sesion REFERENCES simulation.SesionSimulacion (SesionSimulacionId),
    Accion             nvarchar(10)     NOT NULL,
    Origen             nvarchar(10)     NOT NULL,
    Estado             nvarchar(15)     NOT NULL,
    Revision           bigint           NOT NULL,
    Secuencia          bigint           NOT NULL,
    Desbloqueo         bit              NOT NULL CONSTRAINT DF_Comando_Desbloqueo DEFAULT 0,
    RequestId          uniqueidentifier NULL,
    InstanteVirtualUtc datetime2(3)     NULL,
    CreadoUtc          datetime2(3)     NOT NULL,
    ExpiraUtc          datetime2(3)     NOT NULL,
    UltimoEnvioUtc     datetime2(3)     NULL,
    Intentos           int              NOT NULL CONSTRAINT DF_Comando_Intentos DEFAULT 0,
    AcuseUtc           datetime2(3)     NULL,
    AcuseTardio        bit              NOT NULL CONSTRAINT DF_Comando_AcuseTardio DEFAULT 0,
    EstadoConfirmado   bit              NULL,
    Motivo             nvarchar(200)    NULL,
    CONSTRAINT CK_Comando_Accion CHECK (Accion IN (N'encender', N'apagar')),
    CONSTRAINT CK_Comando_Origen CHECK (Origen IN (N'manual', N'horario', N'limite')),
    CONSTRAINT CK_Comando_Estado CHECK (Estado IN (N'pendiente', N'confirmado', N'rechazado', N'sin_respuesta', N'sustituido'))
);
-- Un único comando pendiente por dispositivo y contexto (XVI-F-5).
CREATE UNIQUE INDEX UQ_Comando_PendienteNormal ON automation.Comando (DispositivoId) WHERE Estado = N'pendiente' AND SesionSimulacionId IS NULL;
CREATE UNIQUE INDEX UQ_Comando_PendienteSesion ON automation.Comando (DispositivoId, SesionSimulacionId) WHERE Estado = N'pendiente' AND SesionSimulacionId IS NOT NULL;
CREATE UNIQUE INDEX UQ_Comando_RequestId ON automation.Comando (HogarId, RequestId) WHERE RequestId IS NOT NULL;
CREATE INDEX IX_Comando_Hogar ON automation.Comando (HogarId, CreadoUtc DESC);
CREATE INDEX IX_Comando_Estado ON automation.Comando (Estado, CreadoUtc);
GO

-- El apagado por límite se dispara una sola vez por dispositivo, contexto y día (RF-25).
CREATE TABLE automation.DisparoLimite (
    DisparoId          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DisparoLimite PRIMARY KEY,
    DispositivoId      int               NOT NULL CONSTRAINT FK_DisparoLimite_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    SesionSimulacionId uniqueidentifier  NULL CONSTRAINT FK_DisparoLimite_Sesion REFERENCES simulation.SesionSimulacion (SesionSimulacionId),
    DiaLocal           date              NOT NULL,
    ComandoId          uniqueidentifier  NOT NULL,
    CreadoUtc          datetime2(3)      NOT NULL
);
CREATE UNIQUE INDEX UQ_DisparoLimite_Normal ON automation.DisparoLimite (DispositivoId, DiaLocal) WHERE SesionSimulacionId IS NULL;
CREATE UNIQUE INDEX UQ_DisparoLimite_Sesion ON automation.DisparoLimite (DispositivoId, SesionSimulacionId, DiaLocal) WHERE SesionSimulacionId IS NOT NULL;
GO

-- Horarios de encendido y apagado (RF-23). DiasSemana: bit 0 = lunes … bit 6 = domingo.
CREATE TABLE automation.Horario (
    HorarioId     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Horario PRIMARY KEY,
    DispositivoId int               NOT NULL CONSTRAINT FK_Horario_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    Accion        nvarchar(10)      NOT NULL,
    DiasSemana    tinyint           NOT NULL,
    Hora          time(0)           NOT NULL,
    Activo        bit               NOT NULL CONSTRAINT DF_Horario_Activo DEFAULT 1,
    CreadoUtc     datetime2(3)      NOT NULL,
    CONSTRAINT CK_Horario_Accion CHECK (Accion IN (N'encender', N'apagar')),
    CONSTRAINT CK_Horario_DiasSemana CHECK (DiasSemana BETWEEN 1 AND 127)
);
CREATE INDEX IX_Horario_Dispositivo ON automation.Horario (DispositivoId);

-- Cada ocurrencia de un horario se ejecuta (u omite) una sola vez por contexto.
CREATE TABLE automation.EjecucionHorario (
    EjecucionId        int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EjecucionHorario PRIMARY KEY,
    HorarioId          int               NOT NULL,
    SesionSimulacionId uniqueidentifier  NULL,
    OcurrenciaLocal    datetime2(0)      NOT NULL,
    Resultado          nvarchar(10)      NOT NULL,
    ComandoId          uniqueidentifier  NULL,
    Motivo             nvarchar(40)      NULL,
    CreadoUtc          datetime2(3)      NOT NULL,
    CONSTRAINT CK_EjecucionHorario_Resultado CHECK (Resultado IN (N'enviado', N'omitido'))
);
CREATE UNIQUE INDEX UQ_EjecucionHorario_Normal ON automation.EjecucionHorario (HorarioId, OcurrenciaLocal) WHERE SesionSimulacionId IS NULL;
CREATE UNIQUE INDEX UQ_EjecucionHorario_Sesion ON automation.EjecucionHorario (HorarioId, SesionSimulacionId, OcurrenciaLocal) WHERE SesionSimulacionId IS NOT NULL;
GO

-- Tarifa del hogar (RF-20): un valor vigente por hogar.
CREATE TABLE billing.Tarifa (
    HogarId        int            NOT NULL CONSTRAINT PK_Tarifa PRIMARY KEY CONSTRAINT FK_Tarifa_Hogar REFERENCES households.Hogar (HogarId),
    Proveedor      nvarchar(80)   NOT NULL,
    PrecioKWh      decimal(10,4)  NOT NULL,
    Fuente         nvarchar(200)  NOT NULL,
    FechaTarifa    date           NOT NULL,
    ActualizadoUtc datetime2(3)   NOT NULL,
    CONSTRAINT CK_Tarifa_Precio CHECK (PrecioKWh > 0)
);
GO

-- Secuencia de comandos por dispositivo y contexto (XVI-G-4): la última emitida y la última que el simulador aplicó.
ALTER TABLE devices.Dispositivo ADD
    SecuenciaComando  bigint NOT NULL CONSTRAINT DF_Dispositivo_SecuenciaComando DEFAULT 0,
    SecuenciaAplicada bigint NOT NULL CONSTRAINT DF_Dispositivo_SecuenciaAplicada DEFAULT 0;
ALTER TABLE simulation.DispositivoSimulacion ADD
    SecuenciaComando  bigint NOT NULL CONSTRAINT DF_DispositivoSimulacion_SecuenciaComando DEFAULT 0,
    SecuenciaAplicada bigint NOT NULL CONSTRAINT DF_DispositivoSimulacion_SecuenciaAplicada DEFAULT 0;
-- Hasta qué instante virtual se evaluaron los horarios de la demostración (RF-23 en el reloj del contexto).
ALTER TABLE simulation.SesionSimulacion ADD HorariosEvaluadosHastaUtc datetime2(3) NULL;
GO
