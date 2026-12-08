-- Incremento 3, tarea 6: tarifa del hogar (RF-20), costo estimado (RF-21) y recomendaciones de ahorro (RF-22).

-- Tarifa vigente del hogar; sin filas si no se ha registrado.
CREATE OR ALTER PROCEDURE billing.PRC_TARIFA_OBTENER
    @HogarId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT Proveedor, PrecioKWh, Fuente, FechaTarifa, ActualizadoUtc FROM billing.Tarifa WHERE HogarId = @HogarId;
END
GO

-- Registra o reemplaza la tarifa del hogar y deja constancia en la bitácora (TARIFA_CAMBIADA).
CREATE OR ALTER PROCEDURE billing.PRC_TARIFA_GUARDAR
    @HogarId     int,
    @UsuarioId   int = NULL,
    @Proveedor   nvarchar(80),
    @PrecioKWh   decimal(10,4),
    @Fuente      nvarchar(200),
    @FechaTarifa date,
    @AhoraUtc    datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    UPDATE billing.Tarifa WITH (UPDLOCK, HOLDLOCK)
    SET Proveedor = @Proveedor, PrecioKWh = @PrecioKWh, Fuente = @Fuente, FechaTarifa = @FechaTarifa, ActualizadoUtc = @AhoraUtc
    WHERE HogarId = @HogarId;
    IF @@ROWCOUNT = 0
        INSERT INTO billing.Tarifa (HogarId, Proveedor, PrecioKWh, Fuente, FechaTarifa, ActualizadoUtc)
        VALUES (@HogarId, @Proveedor, @PrecioKWh, @Fuente, @FechaTarifa, @AhoraUtc);
    INSERT INTO audit.Bitacora (UsuarioId, Evento, Origen, Detalle)
    VALUES (@UsuarioId, N'TARIFA_CAMBIADA', N'api',
            CONCAT(N'HogarId=', @HogarId, N' PrecioKWh=', @PrecioKWh, N' FechaTarifa=', CONVERT(nvarchar(10), @FechaTarifa, 23)));
    COMMIT TRANSACTION;
    SELECT Proveedor, PrecioKWh, Fuente, FechaTarifa, ActualizadoUtc FROM billing.Tarifa WHERE HogarId = @HogarId;
END
GO

-- Recomendaciones del contexto (normal o una demostración) para el día local @HoyLocal (en una demostración, su fecha
-- virtual). Reglas de la Tabla XIII:
--  R1: consumo de hoy ≥ 80 % del límite diario del contexto y sin superarlo. Valor = consumo, Referencia = límite.
--  R2: más de 10 W durante 2 h continuas o más entre las 00:00 y las 05:00 locales de hoy; no aplica a la refrigeradora.
--      Se mide con las muestras integradas: un tramo entre dos muestras cuenta si la anterior superó 10 W y el hueco es
--      menor de 15 s (el mismo criterio de RF-10). Valor = horas del tramo continuo más largo, Referencia = 2.
--  R3: consumo de los últimos 7 días completos > 1,20 × el promedio semanal de las 4 semanas anteriores (promedio > 0).
--      Valor = consumo de la semana, Referencia = promedio.
-- Controlable indica si R2 puede sugerir programar el apagado o solo revisar el uso.
CREATE OR ALTER PROCEDURE telemetry.PRC_RECOMENDACIONES
    @HogarId            int,
    @SesionSimulacionId uniqueidentifier = NULL,
    @HoyLocal           date
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @UmbralR1 decimal(5,2) = 0.80, @PotenciaR2W decimal(8,2) = 10, @SegundosR2 int = 7200, @FactorR3 decimal(5,2) = 1.20;
    DECLARE @MadrugadaDesdeUtc datetime2(3) = DATEADD(hour, 6, CAST(@HoyLocal AS datetime2(3)));
    DECLARE @MadrugadaHastaUtc datetime2(3) = DATEADD(hour, 5, @MadrugadaDesdeUtc);

    DECLARE @d TABLE (DispositivoId int PRIMARY KEY, Nombre nvarchar(100), TipoNombre nvarchar(60), Controlable bit, LimiteKWh decimal(8,2));
    IF @SesionSimulacionId IS NULL
        INSERT INTO @d
        SELECT d.DispositivoId, d.Nombre, t.Nombre, t.Controlable, l.KWhDiarios
        FROM devices.Dispositivo d
        JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
        LEFT JOIN alerts.LimiteDiario l ON l.DispositivoId = d.DispositivoId
        WHERE d.HogarId = @HogarId AND d.EliminadoUtc IS NULL;
    ELSE
        INSERT INTO @d
        SELECT d.DispositivoId, d.Nombre, t.Nombre, t.Controlable, s.LimiteKWh
        FROM simulation.SesionSimulacion ss
        JOIN simulation.DispositivoSimulacion s ON s.SesionSimulacionId = ss.SesionSimulacionId
        JOIN devices.Dispositivo d ON d.DispositivoId = s.DispositivoId
        JOIN devices.TipoDispositivo t ON t.TipoId = d.TipoId
        WHERE ss.SesionSimulacionId = @SesionSimulacionId AND ss.HogarId = @HogarId;

    -- Con la escala de los acumulados: un promedio pequeño no se redondea a cero.
    DECLARE @r TABLE (Orden int, Regla varchar(2), DispositivoId int, Valor decimal(18,9), Referencia decimal(18,9));

    -- R1
    INSERT INTO @r
    SELECT 1, 'R1', d.DispositivoId, a.EnergiaKWh, d.LimiteKWh
    FROM @d d
    JOIN telemetry.AcumuladoDiario a ON a.DispositivoId = d.DispositivoId AND a.DiaLocal = @HoyLocal
     AND ((@SesionSimulacionId IS NULL AND a.SesionSimulacionId IS NULL) OR a.SesionSimulacionId = @SesionSimulacionId)
    WHERE d.LimiteKWh IS NOT NULL AND a.EnergiaKWh >= @UmbralR1 * d.LimiteKWh AND a.EnergiaKWh <= d.LimiteKWh;

    -- R2: tramos continuos sobre el umbral (huecos e islas).
    WITH m AS (
        SELECT x.DispositivoId, x.InstanteUtc, x.PotenciaW,
               LAG(x.InstanteUtc) OVER (PARTITION BY x.DispositivoId ORDER BY x.InstanteUtc) AS AntInstante,
               LAG(x.PotenciaW) OVER (PARTITION BY x.DispositivoId ORDER BY x.InstanteUtc) AS AntPotencia
        FROM telemetry.Medicion x
        JOIN @d d ON d.DispositivoId = x.DispositivoId AND d.TipoNombre <> N'Refrigeradora'
        -- Se incluyen las muestras de los 15 s vecinos: un tramo que cruza un borde aporta su parte dentro de la ventana.
        WHERE x.Integrada = 1 AND x.InstanteUtc >= DATEADD(second, -15, @MadrugadaDesdeUtc) AND x.InstanteUtc <= DATEADD(second, 15, @MadrugadaHastaUtc)
          AND ((@SesionSimulacionId IS NULL AND x.SesionSimulacionId IS NULL) OR x.SesionSimulacionId = @SesionSimulacionId)),
    tramos AS (
        SELECT DispositivoId, InstanteUtc,
               DATEDIFF(millisecond, CASE WHEN AntInstante < @MadrugadaDesdeUtc THEN @MadrugadaDesdeUtc ELSE AntInstante END,
                                     CASE WHEN InstanteUtc > @MadrugadaHastaUtc THEN @MadrugadaHastaUtc ELSE InstanteUtc END) AS Ms,
               CASE WHEN AntPotencia > @PotenciaR2W AND DATEDIFF(millisecond, AntInstante, InstanteUtc) < 15000 THEN 1 ELSE 0 END AS Arriba
        FROM m WHERE AntInstante IS NOT NULL AND InstanteUtc > @MadrugadaDesdeUtc AND AntInstante < @MadrugadaHastaUtc),
    islas AS (
        SELECT DispositivoId, Ms, Arriba,
               SUM(1 - Arriba) OVER (PARTITION BY DispositivoId ORDER BY InstanteUtc ROWS UNBOUNDED PRECEDING) AS Grupo
        FROM tramos),
    continuos AS (
        SELECT DispositivoId, SUM(CAST(Ms AS bigint)) AS Ms FROM islas WHERE Arriba = 1 GROUP BY DispositivoId, Grupo)
    INSERT INTO @r
    SELECT 2, 'R2', DispositivoId, CAST(MAX(Ms) / 3600000.0 AS decimal(18,4)), 2
    FROM continuos
    GROUP BY DispositivoId
    HAVING MAX(Ms) >= @SegundosR2 * 1000;

    -- R3: semana = [hoy − 7, hoy); las 4 anteriores = [hoy − 35, hoy − 7).
    WITH semanas AS (
        SELECT d.DispositivoId,
               SUM(CASE WHEN a.DiaLocal >= DATEADD(day, -7, @HoyLocal) THEN a.EnergiaKWh ELSE 0 END) AS Semana,
               SUM(CASE WHEN a.DiaLocal < DATEADD(day, -7, @HoyLocal) THEN a.EnergiaKWh ELSE 0 END) / 4 AS Promedio
        FROM @d d
        JOIN telemetry.AcumuladoDiario a ON a.DispositivoId = d.DispositivoId
         AND ((@SesionSimulacionId IS NULL AND a.SesionSimulacionId IS NULL) OR a.SesionSimulacionId = @SesionSimulacionId)
        WHERE a.DiaLocal >= DATEADD(day, -35, @HoyLocal) AND a.DiaLocal < @HoyLocal
        GROUP BY d.DispositivoId)
    INSERT INTO @r
    SELECT 3, 'R3', DispositivoId, Semana, Promedio FROM semanas WHERE Promedio > 0 AND Semana > @FactorR3 * Promedio;

    SELECT r.Regla, r.DispositivoId, d.Nombre AS Dispositivo, d.Controlable, r.Valor, r.Referencia
    FROM @r r JOIN @d d ON d.DispositivoId = r.DispositivoId
    ORDER BY r.Orden, d.Nombre, r.DispositivoId;
END
GO
