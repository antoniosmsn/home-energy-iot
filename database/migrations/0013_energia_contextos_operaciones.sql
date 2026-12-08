-- Incremento 2: extensiones de la sección XVI-A y la Fig. 7 para la integración energética (RF-10), el estado del sensor
-- (RF-11), las operaciones de aprovisionamiento (RF-32) y las sesiones de demostración (RF-35).

-- Medicion: revisión de configuración, energía del intervalo que cierra esta muestra e indicador de integración.
ALTER TABLE telemetry.Medicion ADD
    Revision   bigint         NOT NULL CONSTRAINT DF_Medicion_Revision DEFAULT 1,
    EnergiaKWh decimal(18,9)  NULL,
    Integrada  bit            NOT NULL CONSTRAINT DF_Medicion_Integrada DEFAULT 0;
GO
ALTER TABLE telemetry.Medicion ADD CONSTRAINT CK_Medicion_EnergiaKWh CHECK (EnergiaKWh IS NULL OR EnergiaKWh >= 0);
DROP INDEX IX_Medicion_Dispositivo_Sesion_Instante ON telemetry.Medicion;
CREATE INDEX IX_Medicion_Dispositivo_Sesion_Instante ON telemetry.Medicion (DispositivoId, SesionSimulacionId, InstanteUtc)
    INCLUDE (PotenciaW, EnergiaKWh, Integrada);
GO

-- Muestra de referencia por dispositivo y contexto: la última integrada (instante y potencia). La actualiza solo
-- telemetry.PRC_MEDICION_REGISTRAR, serializado por dispositivo y contexto.
CREATE TABLE telemetry.ReferenciaIntegracion (
    ReferenciaId       bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReferenciaIntegracion PRIMARY KEY,
    DispositivoId      int                  NOT NULL CONSTRAINT FK_ReferenciaIntegracion_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    SesionSimulacionId uniqueidentifier     NULL,
    UltimoInstanteUtc  datetime2(3)         NOT NULL,
    UltimaPotenciaW    decimal(8,2)         NOT NULL
);
CREATE UNIQUE INDEX UQ_ReferenciaIntegracion_Normal ON telemetry.ReferenciaIntegracion (DispositivoId) WHERE SesionSimulacionId IS NULL;
CREATE UNIQUE INDEX UQ_ReferenciaIntegracion_Sesion ON telemetry.ReferenciaIntegracion (DispositivoId, SesionSimulacionId) WHERE SesionSimulacionId IS NOT NULL;

-- Energía por hora local (serie diaria de XVI-F-4) y por día local; SegundosIntegrados alimenta la cobertura.
CREATE TABLE telemetry.AcumuladoHorario (
    AcumuladoHorarioId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AcumuladoHorario PRIMARY KEY,
    DispositivoId      int                  NOT NULL CONSTRAINT FK_AcumuladoHorario_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    SesionSimulacionId uniqueidentifier     NULL,
    HoraLocal          datetime2(0)         NOT NULL,
    EnergiaKWh         decimal(18,9)        NOT NULL,
    SegundosIntegrados decimal(12,3)        NOT NULL,
    CONSTRAINT CK_AcumuladoHorario_EnergiaKWh CHECK (EnergiaKWh >= 0)
);
CREATE UNIQUE INDEX UQ_AcumuladoHorario_Normal ON telemetry.AcumuladoHorario (DispositivoId, HoraLocal)
    INCLUDE (EnergiaKWh, SegundosIntegrados) WHERE SesionSimulacionId IS NULL;
CREATE UNIQUE INDEX UQ_AcumuladoHorario_Sesion ON telemetry.AcumuladoHorario (DispositivoId, SesionSimulacionId, HoraLocal)
    INCLUDE (EnergiaKWh, SegundosIntegrados) WHERE SesionSimulacionId IS NOT NULL;

CREATE TABLE telemetry.AcumuladoDiario (
    AcumuladoId        bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AcumuladoDiario PRIMARY KEY,
    DispositivoId      int                  NOT NULL CONSTRAINT FK_AcumuladoDiario_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    SesionSimulacionId uniqueidentifier     NULL,
    DiaLocal           date                 NOT NULL,
    EnergiaKWh         decimal(18,9)        NOT NULL,
    SegundosIntegrados decimal(12,3)        NOT NULL,
    ActualizadoUtc     datetime2(3)         NOT NULL,
    CONSTRAINT CK_AcumuladoDiario_EnergiaKWh CHECK (EnergiaKWh >= 0)
);
CREATE UNIQUE INDEX UQ_AcumuladoDiario_Normal ON telemetry.AcumuladoDiario (DispositivoId, DiaLocal)
    INCLUDE (EnergiaKWh, SegundosIntegrados) WHERE SesionSimulacionId IS NULL;
CREATE UNIQUE INDEX UQ_AcumuladoDiario_Sesion ON telemetry.AcumuladoDiario (DispositivoId, SesionSimulacionId, DiaLocal)
    INCLUDE (EnergiaKWh, SegundosIntegrados) WHERE SesionSimulacionId IS NOT NULL;
GO

-- Estado del sensor (RF-11): recepción real de la última muestra válida y desde cuándo rige el estado actual.
ALTER TABLE devices.Dispositivo ADD
    UltimaRecepcionUtc datetime2(3) NULL,
    EstadoDesdeUtc     datetime2(3) NOT NULL CONSTRAINT DF_Dispositivo_EstadoDesdeUtc DEFAULT SYSUTCDATETIME();
GO

-- Sesiones de demostración (RF-35; XVI-A). Una sesión vigente (iniciando o activa) por hogar.
CREATE TABLE simulation.SesionSimulacion (
    SesionSimulacionId   uniqueidentifier NOT NULL CONSTRAINT PK_SesionSimulacion PRIMARY KEY,
    HogarId              int              NOT NULL CONSTRAINT FK_SesionSimulacion_Hogar REFERENCES households.Hogar (HogarId),
    Velocidad            smallint         NOT NULL,
    InicioVirtualUtc     datetime2(3)     NOT NULL,
    InicioRealUtc        datetime2(3)     NOT NULL,
    FinUtc               datetime2(3)     NULL,
    Estado               nvarchar(15)     NOT NULL,
    Revision             bigint           NOT NULL,
    InstanteVirtualUtc   datetime2(3)     NULL,
    VelocidadEfectiva    decimal(9,2)     NULL,
    UltimoTickConfirmado bigint           NULL,
    CONSTRAINT CK_SesionSimulacion_Velocidad CHECK (Velocidad IN (1, 60, 360, 1440)),
    CONSTRAINT CK_SesionSimulacion_Estado CHECK (Estado IN (N'iniciando', N'activa', N'cerrada', N'interrumpida'))
);
CREATE UNIQUE INDEX UQ_SesionSimulacion_HogarVigente ON simulation.SesionSimulacion (HogarId) WHERE Estado IN (N'iniciando', N'activa');

-- Copia contextual de la configuración: no modifica el dispositivo base.
CREATE TABLE simulation.DispositivoSimulacion (
    SesionSimulacionId      uniqueidentifier NOT NULL CONSTRAINT FK_DispositivoSimulacion_Sesion REFERENCES simulation.SesionSimulacion (SesionSimulacionId),
    DispositivoId           int              NOT NULL CONSTRAINT FK_DispositivoSimulacion_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    PerfilJson              nvarchar(max)    NOT NULL,
    LimiteKWh               decimal(8,2)     NULL,
    HorariosJson            nvarchar(max)    NOT NULL,
    Protegido               bit              NOT NULL,
    ControlRemotoHabilitado bit              NOT NULL,
    ApagadoAutomatico       bit              NOT NULL,
    EstadoConfirmado        bit              NULL,
    BloqueadoPorLimite      bit              NOT NULL,
    Escenario               nvarchar(15)     NOT NULL,
    Revision                bigint           NOT NULL,
    EstadoSensor            nvarchar(20)     NOT NULL CONSTRAINT DF_DispositivoSimulacion_EstadoSensor DEFAULT N'pendiente',
    EstadoDesdeUtc          datetime2(3)     NOT NULL CONSTRAINT DF_DispositivoSimulacion_EstadoDesdeUtc DEFAULT SYSUTCDATETIME(),
    UltimaRecepcionUtc      datetime2(3)     NULL,
    UltimaLecturaUtc        datetime2(3)     NULL,
    CONSTRAINT PK_DispositivoSimulacion PRIMARY KEY (SesionSimulacionId, DispositivoId),
    CONSTRAINT CK_DispositivoSimulacion_Escenario CHECK (Escenario IN (N'normal', N'elevado', N'desconectado')),
    CONSTRAINT CK_DispositivoSimulacion_EstadoSensor CHECK (EstadoSensor IN (N'pendiente', N'activo', N'desconectado', N'error'))
);
GO

-- Operaciones de aprovisionamiento del sensor virtual (RF-32; XVI-A). Funciona como outbox: se registra en la misma
-- transacción que el cambio y un trabajo en segundo plano la publica hasta recibir un acuse válido. Sin FK al
-- dispositivo: la baja física al eliminar una cuenta (RF-29) también debe avisar al simulador.
CREATE TABLE devices.OperacionSensor (
    OperacionId    uniqueidentifier NOT NULL CONSTRAINT PK_OperacionSensor PRIMARY KEY,
    HogarId        int              NOT NULL,
    DispositivoId  int              NOT NULL,
    Revision       bigint           NOT NULL,
    Accion         nvarchar(12)     NOT NULL,
    Estado         nvarchar(20)     NOT NULL,
    Payload        nvarchar(max)    NULL,
    CreadoUtc      datetime2(3)     NOT NULL,
    UltimoEnvioUtc datetime2(3)     NULL,
    Intentos       int              NOT NULL CONSTRAINT DF_OperacionSensor_Intentos DEFAULT 0,
    ConfirmadoUtc  datetime2(3)     NULL,
    Error          nvarchar(200)    NULL,
    CONSTRAINT CK_OperacionSensor_Accion CHECK (Accion IN (N'upsert', N'delete')),
    CONSTRAINT CK_OperacionSensor_Estado CHECK (Estado IN (N'pendiente', N'error', N'confirmada', N'reemplazada'))
);
CREATE INDEX IX_OperacionSensor_Estado_Creado ON devices.OperacionSensor (Estado, CreadoUtc);
CREATE INDEX IX_OperacionSensor_Dispositivo ON devices.OperacionSensor (DispositivoId, Revision);
GO
