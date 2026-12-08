# Calidad medida (fase 4, v1.0, y correcciones de v1.0.1)

Este documento registra las tres mediciones de calidad de la fase de cierre: la cobertura del dominio (RNF-13), el
análisis de seguridad con OWASP ZAP y la auditoría de Lighthouse de la PWA (RNF-12, CP-23). Los indicadores y sus
metas provienen de la Tabla XVIII del paper. Todos los valores de esta página son resultados reales del 8 de diciembre
de 2026; para repetirlos basta con seguir los comandos de cada sección. La última sección resume las correcciones
menores que se hicieron después de publicar v1.0 y cómo se verificaron.

## Cobertura de líneas del dominio (RNF-13)

| Campo | Valor |
|---|---|
| Cálculo | Líneas cubiertas ÷ líneas del dominio × 100 (Tabla XVIII) |
| Alcance | `HomeEnergy.Modules/*/BusinessLogic`, sin los repositorios: estos solo llaman a los SPs, que se prueban con integración contra SQL Server (H-033) |
| Fuente | Coverlet (`coverlet.MTP` 10.1.1) en los dos proyectos de prueba; los informes Cobertura se combinan con `infrastructure/scripts/cobertura_umbral.py`, que cuenta una línea como cubierta si alguna prueba la ejecuta |
| Meta | ≥ 80 % |
| Resultado | **91,3 %** con las 444 pruebas del backend: 798 de 874 líneas en la compilación Debug local y 686 de 751 en la Release de CI, que cuenta menos líneas instrumentables por las optimizaciones |
| Periodicidad | Cada integración: el trabajo «Backend (.NET)» de CI publica el valor en el resumen y falla por debajo de la meta |
| Acción ante incumplimiento | Agregar pruebas antes de aceptar el cambio (Tabla XVIII) |

```bash
dotnet test --solution backend/HomeEnergy.slnx --results-directory cobertura -- --coverlet \
  --coverlet-output-format cobertura --coverlet-include "[HomeEnergy.Modules]HomeEnergy.Modules.*.BusinessLogic.*"
python infrastructure/scripts/cobertura_umbral.py 80 cobertura/coverage.cobertura.*.xml
```

## OWASP ZAP (análisis pasivo de referencia)

El análisis se ejecutó con `zap-baseline.py` (imagen `ghcr.io/zaproxy/zaproxy:stable`) desde la red interna `web`
del despliegue de Compose, contra `https://frontend/`. Se aplicó el criterio del plan: corregir todo hallazgo de
riesgo medio o alto y registrar los demás.

| Ejecución | Riesgo alto | Riesgo medio | Riesgo bajo | Informativos |
|---|---|---|---|---|
| Primera | 0 | 2: CSP con comodín en `connect-src` (`wss:` admitía cualquier servidor) y `style-src 'unsafe-inline'` | 1: faltan COEP, COOP y CORP | 4 |
| Tras corregir | **0** | **0** | 1: falta COEP | 4 |

Correcciones aplicadas en `infrastructure/nginx/seguridad.inc.template`:

- `connect-src 'self'`. En los navegadores actuales, `'self'` ya incluye el WebSocket del mismo origen. La
  medición con Chrome confirmó que el hub de Inicio sigue conectado por WebSocket (WSS) a través de Nginx.
- `style-src 'self'`. La PWA no declara estilos de componente: Tailwind se compila a un archivo y los enlaces de
  estilo de Angular usan el CSSOM, que la CSP no restringe. Chrome no registró ninguna violación de la política al
  cargar `/login` e Inicio.
- Se agregan `Cross-Origin-Opener-Policy: same-origin` y `Cross-Origin-Resource-Policy: same-origin`. COEP
  (`require-corp`) no se activa porque la PWA no usa funciones que lo exijan; el hallazgo, de riesgo bajo, queda
  aceptado.

Después del análisis, HSTS pasó a ser configurable con `HSTS_MAX_AGE`. La imagen usa un año por defecto, pero el
despliegue local de Compose lo deja en 0, porque en `localhost` un año obligaría al navegador a usar HTTPS también en
el servidor de desarrollo de la PWA (`http://localhost:4200`). En un dominio real debe usarse 31536000. Con 0, ZAP
puede informar que HSTS está desactivado, lo que es un riesgo bajo aceptado solo para `localhost`.

Los informativos (directivas de caché, contenido almacenable y «aplicación web moderna») corresponden al
comportamiento esperado: `index.html` y `ngsw.json` no se guardan en caché, mientras que los archivos con hash sí.

**Límite.** El análisis de referencia es pasivo y no autenticado: recorre la superficie pública (15 URL) y no ataca la
API. La autorización y el aislamiento entre hogares de la API se cubren con las pruebas de integración de RNF-02 y RNF-06 (CP-10, CP-18, CP-22). Los
informes están en [`calidad/zap-baseline.html`](calidad/zap-baseline.html) y
[`calidad/zap-baseline.txt`](calidad/zap-baseline.txt).

## Lighthouse

Se midió con [`infrastructure/scripts/lighthouse-calidad.mjs`](../infrastructure/scripts/lighthouse-calidad.mjs)
(Lighthouse 13.7.0, emulación móvil, Chrome 158 sin interfaz) contra el despliegue de Compose. El script hace tres
cosas:

- Mide `/login` sin sesión.
- Registra una cuenta de prueba con un equipo y mide Inicio con sesión.
- Comprueba que Inicio quede «En línea» con el hub conectado por WebSocket (`wss://…/hubs/energy`, observado con
  el protocolo de depuración de Chrome, porque SignalR podría caer a otro transporte) y sin violaciones de la CSP.
  El script termina con error si algo de esto falla o si un puntaje queda por debajo de 80.

Chrome confía solo en el certificado de Nginx mediante su huella SPKI (`--ignore-certificate-errors-spki-list`), sin
instalar la CA de desarrollo en el sistema ni ignorar otros errores de TLS.

| Página | Rendimiento | Accesibilidad | Buenas prácticas | Meta (Tabla XVIII) |
|---|---|---|---|---|
| `/login` | 100 | 100 | 96 | ≥ 80 en rendimiento y accesibilidad |
| Inicio (`/home`) | 100 | 100 | 100 | ≥ 80 en rendimiento y accesibilidad |

**Resultado: cumple la meta.** Observaciones:

- En `/login`, «buenas prácticas» descuenta el 401 de `/api/v1/auth/refresh` que el navegador muestra en la consola.
  Es el intento esperado de recuperar la sesión cuando no la hay.
- En v1.0, el desplazamiento de diseño acumulado (CLS) de Inicio varió entre 0,126 y 0,331 según la ejecución, y el
  rendimiento registrado fue de 92. Lighthouse lo atribuía a la sección «Equipos por consumo», que bajaba cuando
  aparecían las tarjetas de costo y el gráfico del día. En v1.0.1 esas tarjetas reservan su altura mientras cargan,
  muestran un aviso en el mismo espacio si fallan y las recomendaciones, cuya cantidad varía, pasaron debajo de la
  lista. La medición actual, sobre el commit `8f074be`, da un CLS de 0,015 y un rendimiento de 100.

Los puntajes están en [`calidad/lighthouse-puntajes.json`](calidad/lighthouse-puntajes.json). La auditoría manual en
Chrome de computadora y la instalación en dispositivos forman parte de CP-23 y siguen pendientes
([procedimiento](procedimientos/cp23-usabilidad-compatibilidad.md)).

## Verificación final de v1.0

Antes de publicar v1.0 se ejecutaron todas las suites el 8 de diciembre de 2026:

| Suite | Resultado |
|---|---|
| Backend (unitarias e integración) | 444 de 444 |
| Simulador | 81 de 81 |
| Scripts de calidad (`infrastructure/scripts/tests`) | 3 de 3 |
| PWA | 144 de 144, después de las correcciones de la revisión final |
| Integración continua (GitHub Actions) | Backend, simulador y PWA en verde, con la cobertura del dominio en 91,3 % |
| Instalación desde un clon limpio (CP-24) | Aprobada sobre `cac28a5` ([resultado](procedimientos/cp24-instalacion.md)) |
| Punta a punta (Playwright, 12 pruebas) | 11 de 12 en la corrida completa |

La prueba de punta a punta que falló fue «la sesión se conserva al recargar la página». Ocurrió en el primer
arranque del servidor de desarrollo de la PWA, justo después de borrar su caché. La traza muestra que la renovación
de la sesión que siguió a la recarga quedó abortada en el navegador. Si el servidor ya había rotado la cookie, el
navegador no recibió la nueva y las renovaciones siguientes respondieron 401. Las pruebas de ese incremento se
repitieron tres veces y pasaron las 12 ejecuciones. Que una recarga a mitad de la renovación haga perder la sesión
quedó registrado como limitación conocida de la rotación de un solo uso y se corrigió en v1.0.1 (ver la última
sección).

## Correcciones de v1.0.1

Después de publicar v1.0 se corrigieron los problemas menores que la revisión final había dejado registrados. Cada
corrección empezó con una prueba que falló antes del cambio y pasó después:

| Problema | Corrección | Prueba |
|---|---|---|
| Una recarga a mitad de la renovación de la sesión hacía perderla (la limitación descrita arriba) | El secreto anterior sirve durante 30 s para repetir la misma rotación y recibe la misma cookie nueva, porque el secreto nuevo se deriva del anterior con HMAC y una clave del servidor (migración 0029, H-034) | `Refresh_repetido_con_el_secreto_anterior_dentro_de_30_s_devuelve_la_misma_cookie_nueva` y dos pruebas del SP |
| Al recrear solo el backend, Nginx respondía 502 hasta reiniciar el frontend | Nginx resuelve `backend` con el DNS de Docker en cada solicitud (`resolver` y `proxy_pass` con variable) | CP-24, comprobación j |
| Un archivo estático inexistente devolvía `index.html` con 200 | Las extensiones de archivos estáticos responden 404 si el archivo no existe | CP-24, comprobación i |
| Sin compresión ni caché larga para los archivos con hash | gzip para texto y `Cache-Control: public, max-age=31536000, immutable` para los archivos con hash | CP-24, comprobación i |
| Al terminar el modo de información guardada, una consulta tardía salía sin token y podía llevar a `/login?motivo=sesion` | La caché de lecturas nunca consulta al servidor sin sesión | Prueba de `ModoGuardadoService` |
| Desplazamiento de diseño en Inicio | Ver la sección de Lighthouse | Tres pruebas de `InicioComponent` y Lighthouse |
| `generate-dev-certs.sh` conservaba certificados firmados por una CA anterior | Reemite el certificado si no lo firma la CA vigente o no corresponde a su clave; `web.key` queda en 600 | `infrastructure/scripts/tests/test_generate_dev_certs.py` |
| La copia de demostración de un equipo bloqueado por límite quedaba apagada toda la demostración | La copia empieza encendida y sin bloqueo (migración 0030, H-035) | `Copia_de_un_equipo_bloqueado_por_limite_empieza_encendida_y_sin_bloqueo` |
| Borrar un horario borraba las ejecuciones de las demostraciones, y borrar la cuenta podía dejarlas huérfanas | Se conservan las de las demostraciones y se borran con las sesiones del hogar | `Eliminar_un_horario_conserva_las_ejecuciones_de_las_demostraciones_y_eliminar_la_cuenta_las_borra` |
| No se podía pausar un horario con el control remoto deshabilitado (422) | Pausar un horario existente no exige el control remoto; reactivarlo sí | `Pausar_un_horario_con_el_control_remoto_deshabilitado_se_permite_y_reactivarlo_no` |
| Reutilizar el propio `requestId` sobre un equipo ajeno daba 409 en vez de 404 | Primero se comprueba que el equipo sea del hogar | `Mismo_requestId_sobre_un_equipo_ajeno_o_eliminado_es_no_encontrado_y_no_conflicto` |

Verificación del 8 de diciembre de 2026 con las correcciones:

| Suite | Resultado |
|---|---|
| Backend (unitarias e integración) | 452 de 452 |
| Simulador | 81 de 81 |
| Scripts (`infrastructure/scripts/tests`) | 7 de 7; la prueba de permisos de archivo se omite en Windows y corre en la integración continua |
| PWA | 148 de 148 |
| Punta a punta (Playwright, 12 pruebas) | 12 de 12 en la primera corrida completa, incluida «la sesión se conserva al recargar la página» |
| Instalación desde un clon limpio (CP-24) | Aprobada sobre `8f074be`, con las comprobaciones nuevas i y j ([resultado](procedimientos/cp24-instalacion.md)) |
| Lighthouse | `/login` 100/100, Inicio 100/100 en rendimiento y accesibilidad, sin violaciones de CSP y con el hub por WSS |

El margen de 30 s tiene un costo de seguridad acotado: quien robe el secreto anterior y lo use dentro de esos 30 s
obtiene la misma sesión que la persona usuaria. Pasado el margen, o después de otra rotación, el secreto anterior ya
no sirve.

Queda un caso residual, señalado en la revisión con Codex. Dos pestañas renuevan a la vez con el mismo secreto y,
antes de que llegue la segunda respuesta, una tercera pestaña vuelve a rotar la cookie. Si esa segunda respuesta
llega de última, el navegador se queda con un secreto que ya fue reemplazado y que solo sirve 30 s más; la siguiente
renovación pide iniciar sesión. Exige tres renovaciones cruzadas en pocos segundos y su efecto es el mismo que tenía
cualquier renovación cruzada en v1.0, así que se acepta en lugar de guardar una cadena de secretos.
