-- Incremento 1: catálogo de tipos (RF-33), extensiones de Dispositivo, perfil de simulación y límite diario
-- (sección XVI-A y Fig. 7). Valores iniciales de la Tabla I del paper (sección VI-E).

CREATE TABLE devices.TipoDispositivo (
    TipoId            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TipoDispositivo PRIMARY KEY,
    Nombre            nvarchar(40)      NOT NULL CONSTRAINT UQ_TipoDispositivo_Nombre UNIQUE,
    PotenciaBaseW     decimal(8,2)      NOT NULL,
    VariacionPct      decimal(5,2)      NOT NULL,
    PeriodosUso       nvarchar(100)     NOT NULL,
    LimiteSugeridoKWh decimal(8,2)      NULL,
    Fuente            nvarchar(200)     NULL,
    Protegido         bit               NOT NULL,
    -- Los cuatro tipos de RF-25 tienen la protección fija: no se puede desactivar (RF-33).
    ProteccionFija    bit               NOT NULL CONSTRAINT DF_TipoDispositivo_ProteccionFija DEFAULT 0,
    Controlable       bit               NOT NULL,
    Activo            bit               NOT NULL CONSTRAINT DF_TipoDispositivo_Activo DEFAULT 1,
    CONSTRAINT CK_TipoDispositivo_PotenciaBaseW CHECK (PotenciaBaseW BETWEEN 0 AND 999999.99),
    CONSTRAINT CK_TipoDispositivo_VariacionPct CHECK (VariacionPct BETWEEN 0 AND 100),
    CONSTRAINT CK_TipoDispositivo_Limite CHECK (LimiteSugeridoKWh IS NULL OR LimiteSugeridoKWh > 0),
    CONSTRAINT CK_TipoDispositivo_ProteccionFija CHECK (ProteccionFija = 0 OR Protegido = 1)
);
GO

-- Tabla I: potencia base = consumo diario ÷ horas de uso, redondeada hacia abajo (RF-07); límite = consumo diario
-- redondeado hacia arriba a la centésima. Los tipos adicionales son perfiles de demostración sin fuente (RF-33).
INSERT INTO devices.TipoDispositivo (Nombre, PotenciaBaseW, VariacionPct, PeriodosUso, LimiteSugeridoKWh, Fuente, Protegido, ProteccionFija, Controlable)
VALUES
 (N'Refrigeradora',      34,   10, N'00:00-24:00', 0.82, N'Ficha Element ENR10TFGB**: 297 kWh/año ÷ 365 (Tabla I)', 1, 1, 0),
 (N'Televisor',          47,   10, N'19:00-23:00', 0.19, N'Ficha Sansui LE-32VA1: 67,19 kWh/año ÷ 365 (Tabla I)', 0, 0, 1),
 (N'Lavadora',           290,  10, N'08:00-09:00', 0.29, N'Ficha LG WM5500H*A: 105 kWh/año ÷ 365 (Tabla I)', 0, 0, 1),
 (N'Microondas',         1480, 10, N'12:00-12:15', 0.37, N'Ficha GE JVM1650SB: 1480 W × 0,25 h (Tabla I)', 0, 0, 1),
 (N'Aire acondicionado', 277,  10, N'13:00-17:00', 1.11, N'Ficha Midea MWCUPWHP09HEFN8-BCL1: 404,8 kWh/año ÷ 365 (Tabla I)', 0, 0, 1),
 (N'Lámpara',            9,    10, N'18:00-22:00', 0.04, N'Ficha Philips 929003797623: 9 W × 4 h (Tabla I)', 0, 0, 1),
 (N'Computadora',        60,   10, N'08:00-17:00', NULL, NULL, 0, 0, 1),
 (N'Equipo médico',      50,   10, N'00:00-24:00', NULL, NULL, 1, 1, 0),
 (N'Módem/router',       10,   10, N'00:00-24:00', NULL, NULL, 1, 1, 0),
 (N'Alarma/cámaras',     15,   10, N'00:00-24:00', NULL, NULL, 1, 1, 0),
 (N'Personalizado',      0,    10, N'',            NULL, NULL, 0, 0, 1);
GO

ALTER TABLE devices.Dispositivo ADD
    TipoId                  int           NULL CONSTRAINT FK_Dispositivo_Tipo REFERENCES devices.TipoDispositivo (TipoId),
    ControlRemotoHabilitado bit           NOT NULL CONSTRAINT DF_Dispositivo_ControlRemoto DEFAULT 0,
    EstadoConfirmado        bit           NULL,
    Revision                bigint        NOT NULL CONSTRAINT DF_Dispositivo_Revision DEFAULT 1,
    EstadoSensor            nvarchar(20)  NOT NULL CONSTRAINT DF_Dispositivo_EstadoSensor DEFAULT N'pendiente',
    UltimaLecturaUtc        datetime2(3)  NULL;
GO

-- El texto Tipo de la Fig. 6 es el nombre del catálogo: se reemplaza por la referencia al tipo.
UPDATE d SET TipoId = COALESCE(t.TipoId, p.TipoId)
FROM devices.Dispositivo d
LEFT JOIN devices.TipoDispositivo t ON t.Nombre = d.Tipo
CROSS JOIN (SELECT TipoId FROM devices.TipoDispositivo WHERE Nombre = N'Personalizado') p;
ALTER TABLE devices.Dispositivo ALTER COLUMN TipoId int NOT NULL;
ALTER TABLE devices.Dispositivo DROP COLUMN Tipo;
ALTER TABLE devices.Dispositivo ADD
    CONSTRAINT CK_Dispositivo_EstadoSensor CHECK (EstadoSensor IN (N'pendiente', N'activo', N'desconectado', N'error')),
    CONSTRAINT CK_Dispositivo_Revision CHECK (Revision >= 1);
GO

CREATE TABLE devices.PerfilSimulacion (
    PerfilId      int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PerfilSimulacion PRIMARY KEY,
    DispositivoId int               NOT NULL CONSTRAINT FK_PerfilSimulacion_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    PotenciaBaseW decimal(8,2)      NOT NULL,
    VariacionPct  decimal(5,2)      NOT NULL,
    PeriodoUso    nvarchar(100)     NOT NULL,
    Escenario     nvarchar(15)      NOT NULL CONSTRAINT DF_PerfilSimulacion_Escenario DEFAULT N'normal',
    CONSTRAINT UQ_PerfilSimulacion_DispositivoId UNIQUE (DispositivoId),
    CONSTRAINT CK_PerfilSimulacion_PotenciaBaseW CHECK (PotenciaBaseW BETWEEN 0 AND 999999.99),
    CONSTRAINT CK_PerfilSimulacion_VariacionPct CHECK (VariacionPct BETWEEN 0 AND 100),
    CONSTRAINT CK_PerfilSimulacion_Escenario CHECK (Escenario IN (N'normal', N'elevado', N'desconectado'))
);

CREATE TABLE alerts.LimiteDiario (
    LimiteId      int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LimiteDiario PRIMARY KEY,
    DispositivoId int               NOT NULL CONSTRAINT FK_LimiteDiario_Dispositivo REFERENCES devices.Dispositivo (DispositivoId),
    KWhDiarios    decimal(8,2)      NOT NULL,
    Fuente        nvarchar(200)     NULL,
    CONSTRAINT UQ_LimiteDiario_DispositivoId UNIQUE (DispositivoId),
    CONSTRAINT CK_LimiteDiario_KWhDiarios CHECK (KWhDiarios > 0)
);
GO

-- Perfiles de los dispositivos existentes (semilla de la fase 0), copiados de su tipo.
INSERT INTO devices.PerfilSimulacion (DispositivoId, PotenciaBaseW, VariacionPct, PeriodoUso)
SELECT d.DispositivoId, t.PotenciaBaseW, t.VariacionPct, t.PeriodosUso
FROM devices.Dispositivo d JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId;
GO
