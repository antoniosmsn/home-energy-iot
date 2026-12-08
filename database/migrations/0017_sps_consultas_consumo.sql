-- Incremento 2: consultas de consumo (RF-12, RF-13, RF-14, RF-28; XVI-F-4). Todas filtran por el hogar autenticado y
-- por contexto: sin sesión explícita solo el contexto normal; con sesión, solo esa demostración.

-- Filtros de una consulta: el dispositivo (aunque esté archivado) y la sesión deben ser del hogar.
-- Resultado: OK | DISPOSITIVO_NO_ENCONTRADO | SESION_NO_ENCONTRADA.
CREATE OR ALTER PROCEDURE telemetry.PRC_CONSUMO_VALIDAR_FILTROS
    @HogarId            int,
    @DispositivoId      int              = NULL,
    @SesionSimulacionId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SELECT CAST(CASE
        WHEN @DispositivoId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM devices.Dispositivo WHERE DispositivoId = @DispositivoId AND HogarId = @HogarId)
            THEN 'DISPOSITIVO_NO_ENCONTRADO'
        WHEN @SesionSimulacionId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM simulation.SesionSimulacion WHERE SesionSimulacionId = @SesionSimulacionId AND HogarId = @HogarId)
            THEN 'SESION_NO_ENCONTRADA'
        ELSE 'OK' END AS varchar(30)) AS Resultado;
END
GO

-- Consumo actual (RF-12): potencia de la última muestra integrada si se recibió hace menos de @VigenciaSegundos
-- (reloj real), energía de hoy (día local) y estado del sensor de cada dispositivo vigente. Un sensor pendiente o con
-- error de aprovisionamiento que sigue enviando muestras tiene lecturas reales: su potencia también es vigente.
CREATE OR ALTER PROCEDURE telemetry.PRC_CONSUMO_ACTUAL
    @HogarId           int,
    @AhoraUtc          datetime2(3),
    @VigenciaSegundos  int
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Hoy date = CAST(DATEADD(hour, -6, @AhoraUtc) AS date);
    SELECT d.DispositivoId AS Id, d.Nombre,
           CASE WHEN d.UltimaRecepcionUtc >= DATEADD(second, -@VigenciaSegundos, @AhoraUtc) THEN r.UltimaPotenciaW END AS PotenciaW,
           COALESCE(a.EnergiaKWh, 0) AS ConsumoHoyKWh,
           d.EstadoSensor, d.EstadoConfirmado, d.UltimaLecturaUtc
    FROM devices.Dispositivo d
    LEFT JOIN telemetry.ReferenciaIntegracion r ON r.DispositivoId = d.DispositivoId AND r.SesionSimulacionId IS NULL
    LEFT JOIN telemetry.AcumuladoDiario a ON a.DispositivoId = d.DispositivoId AND a.SesionSimulacionId IS NULL AND a.DiaLocal = @Hoy
    WHERE d.HogarId = @HogarId AND d.EliminadoUtc IS NULL
    ORDER BY d.Nombre, d.DispositivoId;
END
GO

-- Serie del historial (RF-13): horas locales [@Desde, @Hasta) de AcumuladoHorario o días locales de AcumuladoDiario,
-- sumando los dispositivos del hogar (o uno). Devuelve solo los tramos con datos; el servicio completa los vacíos.
-- Dispositivos = cuántos dispositivos aportaron datos al período (para la cobertura).
CREATE OR ALTER PROCEDURE telemetry.PRC_CONSUMO_SERIE
    @HogarId            int,
    @Granularidad       varchar(4),
    @Desde              datetime2(0),
    @Hasta              datetime2(0),
    @DispositivoId      int              = NULL,
    @SesionSimulacionId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @filas TABLE (Tramo datetime2(0), DispositivoId int, EnergiaKWh decimal(18,9), SegundosIntegrados decimal(12,3));

    IF @Granularidad = 'hora'
        INSERT INTO @filas
        SELECT a.HoraLocal, a.DispositivoId, a.EnergiaKWh, a.SegundosIntegrados
        FROM telemetry.AcumuladoHorario a
        JOIN devices.Dispositivo d ON d.DispositivoId = a.DispositivoId AND d.HogarId = @HogarId
        WHERE a.HoraLocal >= @Desde AND a.HoraLocal < @Hasta
          AND (@DispositivoId IS NULL OR a.DispositivoId = @DispositivoId)
          AND ((@SesionSimulacionId IS NULL AND a.SesionSimulacionId IS NULL) OR a.SesionSimulacionId = @SesionSimulacionId);
    ELSE
        INSERT INTO @filas
        SELECT CAST(a.DiaLocal AS datetime2(0)), a.DispositivoId, a.EnergiaKWh, a.SegundosIntegrados
        FROM telemetry.AcumuladoDiario a
        JOIN devices.Dispositivo d ON d.DispositivoId = a.DispositivoId AND d.HogarId = @HogarId
        WHERE a.DiaLocal >= CAST(@Desde AS date) AND a.DiaLocal < CAST(@Hasta AS date)
          AND (@DispositivoId IS NULL OR a.DispositivoId = @DispositivoId)
          AND ((@SesionSimulacionId IS NULL AND a.SesionSimulacionId IS NULL) OR a.SesionSimulacionId = @SesionSimulacionId);

    SELECT Tramo, SUM(EnergiaKWh) AS EnergiaKWh, SUM(SegundosIntegrados) AS SegundosIntegrados,
           (SELECT COUNT(DISTINCT DispositivoId) FROM @filas) AS Dispositivos
    FROM @filas
    GROUP BY Tramo
    ORDER BY Tramo;
END
GO

-- Comparación (RF-14, RF-28) entre días locales [@DesdeDia, @HastaDia): cada dispositivo vigente y cada archivado con
-- datos en el período; SinLecturas = sin acumulados en el período (no participa en los porcentajes).
CREATE OR ALTER PROCEDURE telemetry.PRC_CONSUMO_COMPARACION
    @HogarId            int,
    @DesdeDia           date,
    @HastaDia           date,
    @SesionSimulacionId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    WITH energia AS (
        SELECT a.DispositivoId, SUM(a.EnergiaKWh) AS EnergiaKWh
        FROM telemetry.AcumuladoDiario a
        JOIN devices.Dispositivo d ON d.DispositivoId = a.DispositivoId AND d.HogarId = @HogarId
        WHERE a.DiaLocal >= @DesdeDia AND a.DiaLocal < @HastaDia
          AND ((@SesionSimulacionId IS NULL AND a.SesionSimulacionId IS NULL) OR a.SesionSimulacionId = @SesionSimulacionId)
        GROUP BY a.DispositivoId)
    SELECT d.DispositivoId AS Id, d.Nombre, COALESCE(e.EnergiaKWh, 0) AS EnergiaKWh,
           CAST(CASE WHEN d.EliminadoUtc IS NULL THEN 0 ELSE 1 END AS bit) AS Archivado,
           CAST(CASE WHEN e.DispositivoId IS NULL THEN 1 ELSE 0 END AS bit) AS SinLecturas
    FROM devices.Dispositivo d
    LEFT JOIN energia e ON e.DispositivoId = d.DispositivoId
    WHERE d.HogarId = @HogarId AND (d.EliminadoUtc IS NULL OR e.DispositivoId IS NOT NULL)
    ORDER BY COALESCE(e.EnergiaKWh, 0) DESC, d.Nombre, d.DispositivoId;
END
GO
