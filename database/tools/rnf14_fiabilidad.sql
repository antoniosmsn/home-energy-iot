-- RNF-14: fiabilidad del flujo de mediciones en una ejecución continua (24 h). NO es una migración; solo lectura.
-- Fallo: ninguna muestra válida persistida (telemetry.Medicion, contexto normal) durante más de 15 s, sin contar las
-- ventanas de desconexión provocadas a propósito (p. ej. CP-05). Se mide con RecibidoUtc, el instante en que el
-- backend persistió la muestra, no con el instante que declara el simulador.
-- Uso:
--   sqlcmd ... -v DesdeUtc="2026-12-09T12:00:00" HastaUtc="2026-12-10T12:00:00" ^
--              Excluidas="[{\"desde\":\"2026-12-09T15:00:00\",\"hasta\":\"2026-12-09T15:02:00\"}]"
--   Excluidas="[]" si no hubo desconexiones provocadas.
-- Criterio (paper, RNF-14): MTBF ≥ 8 h, MTTR ≤ 1 min, disponibilidad ≥ 99 %.
SET NOCOUNT ON;

DECLARE @Desde datetime2(3) = '$(DesdeUtc)';
DECLARE @Hasta datetime2(3) = '$(HastaUtc)';
DECLARE @Excluidas nvarchar(max) = N'$(Excluidas)';
DECLARE @UmbralS int = 15;

DECLARE @Ventanas TABLE (Desde datetime2(3) NOT NULL, Hasta datetime2(3) NOT NULL);
INSERT @Ventanas (Desde, Hasta)
SELECT CAST(JSON_VALUE(value, '$.desde') AS datetime2(3)), CAST(JSON_VALUE(value, '$.hasta') AS datetime2(3))
FROM OPENJSON(@Excluidas);

-- Instantes de persistencia del período. La marca inicial es la última muestra anterior a la ventana (si no hay,
-- el inicio de la ventana), para que un hueco que la cruza se mida completo; la final es el fin de la ventana.
DECLARE @Previa datetime2(3) = (SELECT MAX(RecibidoUtc) FROM telemetry.Medicion
                                WHERE SesionSimulacionId IS NULL AND RecibidoUtc < @Desde);
;WITH marcas AS (
    SELECT ISNULL(@Previa, @Desde) AS T
    UNION ALL
    SELECT RecibidoUtc FROM telemetry.Medicion
    WHERE SesionSimulacionId IS NULL AND RecibidoUtc >= @Desde AND RecibidoUtc < @Hasta
    UNION ALL
    SELECT @Hasta
),
huecos AS (
    SELECT T AS Inicio, LEAD(T) OVER (ORDER BY T) AS Fin FROM marcas
),
medidos AS (
    -- Hueco: completo para decidir si es un fallo; recortado a la ventana para la indisponibilidad. En ambos se
    -- descuenta solo la parte que se solapa con una desconexión provocada (las ventanas no deben solaparse entre sí).
    SELECT h.Inicio, h.Fin,
           MAX(DATEDIFF_BIG(millisecond, h.Inicio, h.Fin))
             -- GREATEST/LEAST ignoran NULL: sin ventana (LEFT JOIN vacío) no se descuenta nada.
             - ISNULL(SUM(CASE WHEN v.Desde IS NOT NULL
                               THEN DATEDIFF_BIG(millisecond, GREATEST(h.Inicio, v.Desde), LEAST(h.Fin, v.Hasta)) END), 0) AS EfectivoMs,
           MAX(DATEDIFF_BIG(millisecond, GREATEST(h.Inicio, @Desde), h.Fin))
             - ISNULL(SUM(CASE WHEN v.Hasta > GREATEST(h.Inicio, @Desde)
                               THEN DATEDIFF_BIG(millisecond, GREATEST(h.Inicio, @Desde, v.Desde), LEAST(h.Fin, v.Hasta)) END), 0) AS EnVentanaMs
    FROM huecos h
    LEFT JOIN @Ventanas v ON v.Desde < h.Fin AND v.Hasta > h.Inicio
    WHERE h.Fin IS NOT NULL AND h.Fin > @Desde
    GROUP BY h.Inicio, h.Fin
)
SELECT Inicio, Fin, EfectivoMs / 1000.0 AS DuracionS, EnVentanaMs / 1000.0 AS CaidaEnVentanaS
INTO #fallos
FROM medidos
WHERE EfectivoMs > @UmbralS * 1000;

-- Indisponibilidad conservadora: el hueco completo desde la última muestra persistida hasta la siguiente, recortado
-- a la ventana y sin la parte excluida.
DECLARE @TotalS decimal(18,3) = DATEDIFF_BIG(millisecond, @Desde, @Hasta) / 1000.0;
DECLARE @ExcluidoS decimal(18,3) = ISNULL((SELECT SUM(DATEDIFF_BIG(millisecond, GREATEST(Desde, @Desde), LEAST(Hasta, @Hasta))) / 1000.0
                                            FROM @Ventanas WHERE Desde < @Hasta AND Hasta > @Desde), 0);
DECLARE @Fallos int = (SELECT COUNT(*) FROM #fallos);
DECLARE @CaidaS decimal(18,3) = ISNULL((SELECT SUM(CaidaEnVentanaS) FROM #fallos), 0);
DECLARE @ObservadoS decimal(18,3) = @TotalS - @ExcluidoS;

SELECT Inicio, Fin, DuracionS, CaidaEnVentanaS FROM #fallos ORDER BY Inicio;

SELECT
    @ObservadoS / 3600.0                                                      AS HorasObservadas,
    @Fallos                                                                   AS Fallos,
    CASE WHEN @Fallos = 0 THEN NULL ELSE (@ObservadoS - @CaidaS) / @Fallos / 3600.0 END AS MtbfHoras,
    CASE WHEN @Fallos = 0 THEN 0 ELSE @CaidaS / @Fallos END                   AS MttrSegundos,
    CAST(100.0 * (@ObservadoS - @CaidaS) / NULLIF(@ObservadoS, 0) AS decimal(9,4)) AS DisponibilidadPct,
    CASE WHEN @TotalS >= 24 * 3600
          AND (@Fallos = 0 OR (@ObservadoS - @CaidaS) / @Fallos >= 8 * 3600)
          AND (@Fallos = 0 OR @CaidaS / @Fallos <= 60)
          AND (@ObservadoS - @CaidaS) / @ObservadoS >= 0.99
         THEN 'APROBADO' ELSE 'RECHAZADO' END                                 AS RNF14;
