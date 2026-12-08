# Procedimiento CP-23: usabilidad, compatibilidad y PWA (RNF-03, RNF-11, RNF-12)

**Requisitos (paper).**

- **RNF-03.** Interfaz en español, adaptable a computadora y celular. Se prioriza Chrome y Edge en computadora y
  Chrome para Android, y se registran las versiones usadas.
- **RNF-11.** Al menos tres personas que no hayan usado el prototipo registran un dispositivo y consultan su consumo
  en menos de tres minutos, sin ayuda. Los textos normales cumplen un contraste mínimo de 4,5:1 (WCAG 2.2, nivel AA).
- **RNF-12.** La PWA se instala en Chrome para Android y en computadora, y abre sin conexión la última información
  guardada. La auditoría de Lighthouse da al menos 80 puntos en rendimiento y en accesibilidad.

**CP-23 (Tabla XVII).** Ejecutar el alta, la consulta y la alerta en celular y en computadora con tres usuarios
externos y sin ayuda, y después ejecutar Lighthouse y la revisión de contraste. Se aprueba si todos completan el alta
y la consulta en menos de 3 min, el contraste es de 4,5:1 o más y Lighthouse da 80 o más en rendimiento y
accesibilidad.

**Estado.** El procedimiento está listo. Lo automatizado hasta ahora cubre solo una parte: la interfaz está en
español (`lang="es"` y textos de los componentes, verificados por sus pruebas), los flujos de alta, consulta y
alerta corren en Chromium de escritorio (`tests/e2e/`) y el modo sin conexión se comprueba con CP-11
(`tests/e2e/incremento2.spec.ts`). **No se han ejecutado la sesión con personas, la revisión de contraste, la
instalación en dispositivos reales ni la auditoría de Lighthouse sobre el despliegue final.** Sus resultados se registran en la tabla del final cuando se hagan; ningún valor de
esta página es un resultado inventado. Hasta entonces, RNF-03, RNF-11 y RNF-12 figuran como `parcial` en la
[matriz de trazabilidad](../trazabilidad.md).

## Preparación

1. Levantar el sistema según el [README](../../README.md#desarrollo-local) con una base exclusiva para la prueba
   (por ejemplo `SQL_DATABASE=HomeEnergyCp23`) y el simulador corriendo.
2. Para el celular, exponer la PWA en la red local (`npx ng serve --host 0.0.0.0`) o usar el despliegue con Docker
   Compose de la fase de cierre. La instalación como PWA exige HTTPS o `localhost`; si se prueba por la IP local, se
   usa el despliegue con certificado.
3. Anotar las versiones exactas de cada navegador (`chrome://version`, `edge://version`) y del sistema operativo.
4. Preparar una cuenta vacía por participante; no se reutilizan cuentas entre participantes.

| Entorno | Navegador | Versión | Sistema operativo | Equipo |
|---------|-----------|---------|-------------------|--------|
| Computadora | Chrome | _(anotar)_ | _(anotar)_ | _(anotar)_ |
| Computadora | Edge | _(anotar)_ | _(anotar)_ | _(anotar)_ |
| Celular | Chrome para Android | _(anotar)_ | _(anotar)_ | _(anotar)_ |

## Participantes

- Tres personas mayores de edad, externas al equipo de desarrollo, que no hayan visto el prototipo.
- Antes de empezar se les lee el aviso de privacidad de la prueba: solo se registra el tiempo, si completaron la
  tarea y sus comentarios, sin nombre ni correo personal (se usan cuentas de prueba).
- Se identifican como P1, P2 y P3.

## Tareas y medición

La persona moderadora entrega la tarea por escrito, inicia el cronómetro al terminar la lectura y no ayuda. Si la
persona lo pide, solo responde «haga lo que haría en su casa». Una tarea se da por no completada si pasan 3 min o si
la persona se rinde.

| N.º | Tarea entregada | Termina cuando | Límite |
|-----|-----------------|----------------|--------|
| T1 | «Agregue su televisor de la sala.» | El televisor aparece en la lista de equipos. | 3 min (RNF-11) |
| T2 | «Averigüe cuánta energía ha gastado hoy su televisor.» | La persona señala el valor en Inicio o en Consumo. | 3 min (RNF-11) |
| T3 | «Póngale al televisor un límite de 0,01 kWh por día y diga cuándo le llega un aviso.» | La persona señala la alerta (insignia o página Alertas). | Observación; sin límite en el paper |

T1 y T2 se cronometran por separado y el tiempo que se compara con RNF-11 es la suma T1 + T2 (alta y consulta).
Cada participante hace las tres tareas una vez en computadora y otra en el celular, alternando el orden entre
participantes (P1 empieza en computadora, P2 en celular y P3 en computadora) para repartir el aprendizaje.

Se anotan, además, los errores observados (clics en el lugar equivocado, mensajes de error que aparecen) y un
comentario libre al final.

## Revisión de contraste

1. Ejecutar la auditoría de accesibilidad de Lighthouse y revisar el apartado «Contrast».
2. Revisar a mano, con el selector de color de DevTools, los textos sobre fondos de color: insignia de alertas,
   avisos de error y de éxito, estado del equipo, aviso de bloqueo y banda de simulación.
3. Se aprueba si todo texto normal tiene una razón de 4,5:1 o más (3:1 para texto grande, según WCAG 2.2 AA).

## Lighthouse e instalación

1. Construir la PWA en modo producción (`npx ng build`) y servirla con el despliegue de cierre, porque el servidor de
   desarrollo no representa el rendimiento real.
2. En Chrome de computadora, ejecutar Lighthouse (modo navegación, móvil y escritorio) sobre `/login` y, con sesión,
   sobre `/` (Inicio). Guardar los informes HTML.
3. Instalar la PWA desde el menú de Chrome en computadora y en Android; abrirla, iniciar sesión, consultar Inicio y
   Consumo y, **sin cerrarla**, activar el modo avión y volver a navegar entre Inicio y Consumo: debe mostrar
   «Información guardada · última actualización …» (RNF-12). Después se cierra la PWA y se vuelve a abrir sin
   conexión: como el token vive en memoria (H-003), no hay sesión, y `/login` ofrece «Ver información guardada (solo
   lectura)». Al elegirla deben verse Inicio y Consumo con la copia, sin acciones (H-032). Al desactivar el modo
   avión, el modo termina y se recupera la sesión o se pide iniciar sesión.

## Criterios de aprobación

| Criterio | Aprobado si | Fuente |
|----------|-------------|--------|
| Alta y consulta (T1 + T2) | Las tres personas lo completan en menos de 3 min, sin ayuda, en computadora y en celular | RNF-11, CP-23 |
| Contraste | Todo texto normal ≥ 4,5:1 | RNF-11 |
| Lighthouse | Rendimiento ≥ 80 y accesibilidad ≥ 80 en Inicio y en `/login` | RNF-12 |
| Instalación y sin conexión | Se instala en Chrome de computadora y de Android y **abre** sin red la última información guardada, tanto con la PWA abierta como al reabrirla (modo de solo lectura, H-032) | RNF-12 |
| Navegadores | Las tareas funcionan en Chrome y Edge de computadora y en Chrome para Android, con las versiones anotadas | RNF-03 |

Si un criterio no se cumple, se registra el hallazgo, se corrige y se repite solo la parte afectada con personas
nuevas (quien ya vio el prototipo no cuenta para RNF-11).

## Resultados

_Pendiente de ejecución._

| Participante | Entorno | T1 (s) | T2 (s) | T1 + T2 (s) | ¿< 180 s sin ayuda? | T3 (observación) | Comentarios |
|--------------|---------|--------|--------|-------------|---------------------|------------------|-------------|
| P1 | Computadora | | | | | | |
| P1 | Celular | | | | | | |
| P2 | Computadora | | | | | | |
| P2 | Celular | | | | | | |
| P3 | Computadora | | | | | | |
| P3 | Celular | | | | | | |

| Página | Lighthouse rendimiento | Lighthouse accesibilidad | Contraste mínimo encontrado |
|--------|------------------------|--------------------------|-----------------------------|
| `/login` | 100 (automatizado) | 100 (automatizado) | Sin fallos en la auditoría automática; revisión manual pendiente |
| `/` (Inicio) | 92 (automatizado) | 100 (automatizado) | Sin fallos en la auditoría automática; revisión manual pendiente |

Los puntajes de Lighthouse provienen de la medición automatizada del 8 de diciembre de 2026 contra el despliegue de
Docker Compose, con Lighthouse 13.7.0, emulación móvil y Chrome 158 sin interfaz
([detalle en calidad.md](../calidad.md#lighthouse)). La ejecución manual en Chrome de computadora y la instalación en
dispositivos siguen pendientes.
