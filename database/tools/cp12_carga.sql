-- CP-12 (RNF-07): datos de volumen para medir las consultas de consumo. NO es una migración: solo para entornos de
-- prueba. Inserta 30 días de muestras cada 5 s para los dispositivos indicados (6 × 30 × 17 280 = 3 110 400 filas)
-- en el contexto normal, ya integradas, y sus acumulados horarios y diarios.
-- Uso: sqlcmd ... -v DispositivoIds="1,2,3,4,5,6" DiaFinLocal="2026-12-07"
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;  -- los índices filtrados de los acumulados lo exigen
SET XACT_ABORT ON;

DECLARE @Ids nvarchar(200) = N'$(DispositivoIds)';
DECLARE @DiaFin date = '$(DiaFinLocal)';                -- último día local cargado (incluido)
DECLARE @DesdeLocal datetime2(0) = DATEADD(day, -29, CAST(@DiaFin AS datetime2(0)));
DECLARE @DesdeUtc datetime2(3) = DATEADD(hour, 6, @DesdeLocal);   -- Costa Rica: UTC−6 fijo
DECLARE @Muestras int = 30 * 17280;

IF EXISTS (SELECT 1 FROM telemetry.Medicion m JOIN STRING_SPLIT(@Ids, ',') s ON m.DispositivoId = CAST(s.value AS int))
    THROW 50001, 'Los dispositivos ya tienen mediciones: use dispositivos nuevos.', 1;

-- Números 0..518 399.
;WITH d AS (SELECT n FROM (VALUES (0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) v(n)),
     n AS (SELECT a.n + 10*b.n + 100*c.n + 1000*e.n + 10000*f.n + 100000*g.n AS i
           FROM d a CROSS JOIN d b CROSS JOIN d c CROSS JOIN d e CROSS JOIN d f CROSS JOIN d g)
SELECT i INTO #n FROM n WHERE i < @Muestras;

DECLARE @Dispositivo int;
DECLARE c CURSOR LOCAL FAST_FORWARD FOR SELECT CAST(value AS int) FROM STRING_SPLIT(@Ids, ',');
OPEN c;
FETCH NEXT FROM c INTO @Dispositivo;
WHILE @@FETCH_STATUS = 0
BEGIN
    -- Potencia determinista por dispositivo: base de 40 a 290 W con un ciclo diario.
    INSERT INTO telemetry.Medicion WITH (TABLOCK)
        (DispositivoId, MensajeId, PotenciaW, InstanteUtc, RecibidoUtc, SesionSimulacionId, Revision, EnergiaKWh, Integrada)
    SELECT @Dispositivo, NEWID(), p.W, t.Instante, t.Instante, NULL, 1, p.W * 5 / 3600000.0, 1
    FROM #n
    CROSS APPLY (SELECT DATEADD(second, 5 * i, @DesdeUtc) AS Instante) t
    CROSS APPLY (SELECT CAST(40 + (@Dispositivo % 6) * 50 + 30 * SIN(2 * PI() * (i % 17280) / 17280.0) + 30 AS decimal(8,2)) AS W) p;

    INSERT INTO telemetry.AcumuladoHorario (DispositivoId, SesionSimulacionId, HoraLocal, EnergiaKWh, SegundosIntegrados)
    SELECT @Dispositivo, NULL, DATEADD(hour, DATEDIFF(hour, '20000101', DATEADD(hour, -6, InstanteUtc)), CAST('20000101' AS datetime2(0))), SUM(EnergiaKWh), COUNT(*) * 5
    FROM telemetry.Medicion WHERE DispositivoId = @Dispositivo AND SesionSimulacionId IS NULL
    GROUP BY DATEADD(hour, DATEDIFF(hour, '20000101', DATEADD(hour, -6, InstanteUtc)), CAST('20000101' AS datetime2(0)));

    INSERT INTO telemetry.AcumuladoDiario (DispositivoId, SesionSimulacionId, DiaLocal, EnergiaKWh, SegundosIntegrados, ActualizadoUtc)
    SELECT @Dispositivo, NULL, CAST(DATEADD(hour, -6, InstanteUtc) AS date), SUM(EnergiaKWh), COUNT(*) * 5, SYSUTCDATETIME()
    FROM telemetry.Medicion WHERE DispositivoId = @Dispositivo AND SesionSimulacionId IS NULL
    GROUP BY CAST(DATEADD(hour, -6, InstanteUtc) AS date);

    FETCH NEXT FROM c INTO @Dispositivo;
END
CLOSE c;
DEALLOCATE c;

SELECT COUNT_BIG(*) AS Muestras FROM telemetry.Medicion m JOIN STRING_SPLIT(@Ids, ',') s ON m.DispositivoId = CAST(s.value AS int);
