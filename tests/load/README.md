# Pruebas de rendimiento

## CP-12 (RNF-07): consultas de consumo con 3 110 400 muestras

**Requisito.** En una prueba local con seis dispositivos, 30 días de muestras cada cinco segundos (3 110 400
registros) y cinco sesiones consultando simultáneamente, el percentil 95 del tiempo de respuesta de las consultas
diarias y mensuales no debe superar tres segundos.

**Criterio de aprobación.** p95 ≤ 3000 ms sobre las 500 consultas (5 sesiones × 100), sin respuestas de error. Si
alguna consulta falla o el p95 supera la meta, la prueba se rechaza y se revisan los planes de ejecución de
`telemetry.PRC_CONSUMO_SERIE` y `telemetry.PRC_CONSUMO_COMPARACION`.

### Archivos

| Archivo | Para qué sirve |
|---------|----------------|
| [`database/tools/cp12_carga.sql`](../../database/tools/cp12_carga.sql) | Carga 30 días de muestras cada 5 s de los dispositivos indicados (6 × 518 400 filas), ya integradas, y sus acumulados horarios y diarios. Rechaza dispositivos que ya tengan mediciones. No es una migración. |
| [`cp12.mjs`](cp12.mjs) | Cliente de carga en Node: crea una cuenta y seis equipos, ejecuta la carga, comprueba que las consultas devuelven la energía cargada y mide 5 hilos × 100 consultas; cada hilo inicia su propia sesión. |
| [`cp12.jmx`](cp12.jmx) | El mismo plan en Apache JMeter (herramienta que indica el paper): 5 hilos × 100 iteraciones; cada hilo inicia su propia sesión y en cada iteración hace una consulta al azar entre historial y comparación, diaria o mensual. |

### Ejecución con el cliente Node (la usada para el resultado)

Con la infraestructura y el backend arriba en `http://localhost:5000`, y el **simulador detenido**: si publica en
los equipos recién creados antes de la carga, `cp12_carga.sql` los rechaza porque ya tienen mediciones.

```bash
node tests/load/cp12.mjs
```

Variables opcionales: `API`, `SQL_DATABASE` (la base del backend), `HILOS` y `CONSULTAS`.

### Ejecución con JMeter

1. Ejecutar `node tests/load/cp12.mjs` una vez para crear la cuenta y cargar los datos, o crear la cuenta y los seis
   equipos a mano y lanzar `cp12_carga.sql` con `sqlcmd -v DispositivoIds="…" DiaFinLocal="AAAA-MM-DD"`.
2. Ejecutar con el correo y la contraseña de esa cuenta (cada hilo inicia sesión una vez):

```bash
jmeter -n -t tests/load/cp12.jmx -JCORREO=<correo> -JCONTRASENA=<contraseña> -JDESDE=<primer día> -JHASTA=<último día> \
       -l cp12.jtl -e -o cp12-informe
```

El percentil 95 aparece en `cp12-informe/index.html` («Statistics», columna «95th pct»).

### Resultado (2026-12-08)

Equipo de desarrollo (Windows 11, SQL Server 2022 en Docker Desktop), backend en Development y cliente Node. JMeter
no estaba instalado en el equipo, por lo que la medición se hizo con el cliente Node equivalente; `cp12.jmx` queda
para repetirla con la herramienta del paper.

- Carga: 3 110 400 muestras en 30 s (seis equipos, del 2026-11-08 al 2026-12-07). La base ya tenía otra carga
  igual de una corrida anterior, así que `Medicion` contenía unos 6,2 millones de filas durante la medición.
- Control: el historial mensual de diciembre devolvió 196,56 kWh y el del 2026-12-07 28,08 kWh, con una cobertura
  del 100 %.
- 5 sesiones × 100 consultas en 0,6 s, sin errores.

| Período | Consultas | p50 (ms) | p95 (ms) | Máx. (ms) |
|---------|-----------|----------|----------|-----------|
| Día | 250 | 6 | 9 | 22 |
| Mes | 250 | 6 | 8 | 23 |
| Todas | 500 | 6 | 8 | 23 |

**CP-12: APROBADO.** p95 = 8 ms frente a una meta de 3000 ms. Las consultas leen los acumulados horarios y
diarios (`AcumuladoHorario`, `AcumuladoDiario`) y no las 3,1 millones de filas de `Medicion`, por eso el tiempo
casi no depende del volumen. El margen es amplio, pero la medición es local: no incluye la latencia de red de un
despliegue real.
