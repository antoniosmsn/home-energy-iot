# Procedimiento RNF-14: fiabilidad del flujo de mediciones en 24 h

**Requisito (paper, RNF-14).** En una ejecución continua de 24 horas del flujo de mediciones se debe obtener un
tiempo medio entre fallos (MTBF) de al menos ocho horas, un tiempo medio de recuperación (MTTR) de máximo un
minuto y una disponibilidad mínima del 99 %. Se registra un fallo cuando no se persiste ninguna muestra válida
durante 15 segundos, sin contar las desconexiones provocadas durante las pruebas, como la de CP-05.

**Estado (v1.0).** El procedimiento y el script de medición están listos, pero la ejecución de 24 h **no se ha
hecho**: requiere un equipo dedicado durante un día completo y no se realizó ni en el incremento 2 ni en el cierre.
Por eso RNF-14 sigue como `parcial` en la [matriz de trazabilidad](../trazabilidad.md) y no se declara cumplido. Desde
v1.0 la ejecución también puede hacerse sobre el despliegue de Docker Compose (`docker compose up -d --wait`). En
ese caso, el comando de medición se ejecuta con `docker compose exec -T sqlserver` en lugar de `docker exec -i
home-energy-dev-sqlserver-1`, y la base es la `SQL_DATABASE` del `.env`.

## Definiciones operativas

| Término | Definición usada en la medición |
|---------|---------------------------------|
| Muestra válida persistida | Fila de `telemetry.Medicion` del contexto normal (`SesionSimulacionId IS NULL`). Las muestras rechazadas (potencia negativa, otro hogar, duplicadas) no llegan a la tabla, de modo que no cuentan. |
| Instante | `RecibidoUtc`, el momento en que el backend guardó la muestra. Se usa este campo, y no `InstanteUtc`, porque mide el flujo completo (simulador → broker → backend → SQL). |
| Fallo | Un hueco de más de 15 s entre dos muestras persistidas consecutivas, descontada la parte que cae dentro de una ventana excluida. Un hueco que empieza antes de la ventana se mide desde la última muestra anterior; uno que sigue abierto al final se mide hasta el fin de la ventana. |
| Tiempo de recuperación | La duración del hueco dentro de la ventana, desde la última muestra hasta la siguiente. Es un criterio conservador, porque incluye los 15 s previos a la detección. |
| MTBF | (tiempo observado − tiempo caído) ÷ número de fallos. |
| MTTR | tiempo caído ÷ número de fallos. |
| Disponibilidad | (tiempo observado − tiempo caído) ÷ tiempo observado. |
| Tiempo observado | Las 24 h de la ventana menos las ventanas excluidas por desconexiones provocadas. |

## Preparación

1. Usar un equipo que no entre en suspensión durante 24 h, con Docker Desktop y el repositorio configurados según
   el [README](../../README.md#desarrollo-local).
2. Usar una base exclusiva para la prueba (por ejemplo `SQL_DATABASE=HomeEnergyRnf14`) para que ninguna otra
   prueba escriba en ella.
3. Levantar la infraestructura, el backend y el simulador, y registrar una cuenta con **seis equipos** de tipos
   distintos en el escenario normal. La PWA no hace falta durante la ejecución.
4. Anotar la hora UTC de inicio (`DesdeUtc`) cuando los seis sensores aparezcan activos en Inicio, y calcular
   `HastaUtc = DesdeUtc + 24 h`.

## Ejecución

- No se detiene ni se reinicia ningún componente, salvo las interrupciones que la prueba provoque a propósito.
- Toda desconexión provocada (por ejemplo, repetir CP-05 o CP-16 durante la ventana) se anota con su inicio y su
  fin en UTC, en una bitácora de la prueba, antes de provocarla. Esas ventanas se excluyen del cálculo.
- Una caída no provocada (reinicio del equipo, error del backend, pérdida del broker) **no** se excluye: es justo
  lo que la prueba mide. Se anota en la bitácora, con su causa, para el informe.

## Medición

Al terminar la ventana se ejecuta el script de solo lectura
[`database/tools/rnf14_fiabilidad.sql`](../../database/tools/rnf14_fiabilidad.sql):

```bash
source .env
MSYS_NO_PATHCONV=1 docker exec -i home-energy-dev-sqlserver-1 /opt/mssql-tools18/bin/sqlcmd -C -S localhost \
  -U sa -P "$SQL_SA_PASSWORD" -d HomeEnergyRnf14 -W -s '|' \
  -v DesdeUtc="2026-12-09T12:00:00" HastaUtc="2026-12-10T12:00:00" \
  'Excluidas=[{"desde":"2026-12-09T15:00:00","hasta":"2026-12-09T15:02:00"}]' \
  < database/tools/rnf14_fiabilidad.sql
```

Si no hubo desconexiones provocadas, se usa `Excluidas=[]`. El script devuelve primero la lista de fallos (inicio,
fin y duración) y después una fila con las horas observadas, el número de fallos, el MTBF, el MTTR, la
disponibilidad y el veredicto.

## Criterios de aceptación

| Indicador | Meta (RNF-14) | Resultado si no hay fallos |
|-----------|---------------|----------------------------|
| Duración de la ventana | 24 h continuas | — |
| MTBF | ≥ 8 h | Se informa «sin fallos en 24 h» (MTBF no calculable, cumple) |
| MTTR | ≤ 60 s | 0 s |
| Disponibilidad | ≥ 99 % | 100 % |

La prueba se **aprueba** cuando el script devuelve `APROBADO`, es decir, cuando se cumplen las cuatro filas. Se
**rechaza** si cualquiera falla. En ese caso se analiza la causa de cada fallo con el registro de la consola del
backend y la bitácora de la prueba, se corrige y se repite la ventana completa. No se aceptan ventanas parciales sumadas.

## Evidencias del informe

- La salida completa del script, con la lista de fallos y la fila de resumen.
- La bitácora de la prueba: las ventanas excluidas y las caídas no provocadas, con su causa.
- La versión del repositorio (`git rev-parse HEAD`) y el equipo usado.

## Comprobación del script

El script se probó con una base desechable de 24 h de muestras sintéticas cada 5 s:

| Escenario | Resultado del script |
|-----------|----------------------|
| Sin huecos, salvo uno de 1 min cubierto por una ventana excluida | 0 fallos, disponibilidad 100 %, `APROBADO` |
| Última muestra 14 s antes del inicio y la primera 10 s después | Fallo de 24 s (el hueco que cruza el inicio se mide completo); en la ventana cuentan 10 s |
| Hueco de 10 min con 1 min excluido en medio | Fallo de 540 s: solo se descuenta el minuto excluido; `RECHAZADO` por MTTR |

También se ejecutó en la base de las pruebas punta a punta, donde detecta como fallos los huecos entre corridas.
