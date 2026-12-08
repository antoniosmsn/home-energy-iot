# Bitácora de hallazgos del paper

Este repositorio construye el sistema descrito en
[`docs/paper/Entregable_final_Grupo_D_IEEE_organizado.pdf`](paper/Entregable_final_Grupo_D_IEEE_organizado.pdf)
para comprobar si su análisis y su diseño alcanzan para construir la aplicación. Esta bitácora registra cada
punto en que el paper fue ambiguo, contradictorio, incompleto o no se pudo construir tal cual, junto con la
decisión tomada. Es un registro técnico del repositorio; no se usa para corregir el paper.

**Tipos:** `Decisión` (elección consciente distinta de lo que dice el paper), `Vacío` (el paper no lo
define), `Contradicción` (el paper dice dos cosas distintas), `Temporal` (atajo que se elimina en una
fase posterior).

| ID | Tipo | Sección del paper | Hallazgo | Decisión | Fecha |
|----|------|-------------------|----------|----------|-------|
| H-001 | Decisión | XVI-C, Tabla XV | El paper pide que los repositorios ejecuten "consultas parametrizadas mediante Dapper". | Todo acceso a datos se hace mediante stored procedures `esquema.PRC_<ENTIDAD>_<ACCION>` llamados con Dapper (decisión de la persona usuaria). | 2026-12-07 |
| H-002 | Vacío | RF-03, XVI-F-2 | No define qué es el "canal controlado" para el token de recuperación. | En Development, `IEmailSender` escribe el correo en `.mailbox/`, que git ignora; las pruebas usan un sender falso. El token nunca aparece en respuestas ni en la bitácora. | 2026-12-07 |
| H-003 | Vacío | RNF-06, XVI-F-2 | Define JWT validado contra una sesión revocable y `POST /auth/refresh`, pero no la vigencia ni el transporte. | El access token dura 15 min y vive en la memoria del cliente; la renovación usa una cookie httpOnly ligada a `identity.Sesion`. La inactividad de 30 min se valida en el servidor con `UltimaActividadUtc`; los eventos SignalR no la prolongan. | 2026-12-07 |
| H-004 | Decisión | XVI-C, XVI-E | Solo describe el despliegue con los 5 servicios en Docker Compose. | Durante el desarrollo solo SQL Server y Mosquitto corren en contenedores; backend, PWA y simulador corren nativos para depurarlos. El Compose completo se arma en la fase de cierre (CP-24). | 2026-12-07 |
| H-005 | Vacío | RF-22, XVI-A | No dice si las recomendaciones se guardan. | Se calculan bajo demanda en `GET /recommendations` a partir de la energía y los límites; no se guardan. | 2026-12-07 |
| H-006 | Vacío | RF-23 | No define cómo se disparan los horarios. | Un `BackgroundService` revisa cada segundo los horarios vencidos según el reloj de cada contexto (normal o de demostración). | 2026-12-07 |
| H-007 | Contradicción | RNF-10 vs XVI-A | RNF-10 pide mostrar la energía en kWh con dos decimales; XVI-A dice tres. | Prevalece RNF-10 porque es un requisito: dos decimales. | 2026-12-07 |
| H-008 | Decisión | XVI-A, XVI-E-5 | La regla de solo SPs (H-001) choca con el migrador de scripts y con las pruebas que verifican mediante "consulta SQL" (CP-03, CP-12). | La regla aplica a todo el código de producción, incluido el health check. Las excepciones son el migrador, que ejecuta los scripts y mantiene `SchemaVersion`, y las aserciones de las pruebas. | 2026-12-07 |
| H-009 | Vacío | Fig. 5 a 7 | Las columnas base del modelo de datos solo aparecen en figuras (imágenes); el texto lista solo las extensiones. | Se transcribieron de la Fig. 6 en el anexo 9-bis del diseño. | 2026-12-07 |
| H-010 | Temporal | RF-15, RNF-02 | En la fase 0 todavía no existe la autenticación (incremento 1), pero el esqueleto necesita SignalR. | En Development, el hub `/hubs/energy` no exige autenticación y une cada conexión solo al grupo del hogar demo. Se elimina en el incremento 1, cuando se verifica CP-22. **Cerrado el 2026-12-08:** el hub exige sesión de hogar y toma el grupo del token (`EnergyHubTests`). | 2026-12-07 |
| H-011 | Vacío | RF-34, XVI-F-7 | No define cómo se crea la primera cuenta administradora ni la contraseña de la cuenta demo. | El administrador se asegura al arrancar desde `ADMIN_EMAIL`/`ADMIN_PASSWORD`; la contraseña de `demo@local.test` sale de `DEMO_PASSWORD` y solo en Development. | 2026-12-08 |
| H-012 | Decisión | XVI-H-1, Tabla XV | El paper especifica Angular Material para la PWA. | La PWA usa Tailwind CSS 4 con componentes propios (decisión de la persona usuaria); Angular CDK queda disponible solo para accesibilidad. Se conservan Mobile First, navegación inferior/lateral, foco visible, áreas táctiles de 44 px y estados con texto. | 2026-12-08 |
| H-013 | Vacío | RF-24, XVI-A | No dice si un tipo protegido puede marcarse como controlable. | Un tipo no controlable deshabilita el control remoto de sus equipos; los tipos protegidos de la semilla (refrigeradora, equipo médico, módem/router, alarma/cámaras) no se apagan a distancia y su protección no se edita (`ProteccionFija`). | 2026-12-08 |
| H-014 | Vacío | RNF-06, XVI-F-2 | Fija 30 min de inactividad, pero no una duración máxima de la sesión. | Duración absoluta de 12 h (`PRC_SESION_CREAR`), igual a la vida de la cookie de refresco. | 2026-12-08 |
| H-015 | Decisión | RNF-06 | Pide Argon2id con parámetros mínimos; la librería disponible (libsodium vía Sodium.Core) no acepta t < 3. | Argon2id con m = 19 MiB, t = 3, p = 1: cumple y supera los mínimos. | 2026-12-08 |
| H-016 | Contradicción | XVI-F-2, CU-01, RNF-02 | El registro debe responder 409 a un correo existente y el login debe informar el bloqueo, lo que permite saber si un correo está registrado. | Se cumple el contrato del paper y se acepta el riesgo de enumeración; la recuperación sí responde igual en ambos casos. | 2026-12-08 |
| H-017 | Vacío | Tabla I, RF-16, RF-33 | La Tabla I da fichas técnicas para seis tipos, pero no para computadora, equipo médico, módem/router y alarma/cámaras. | Esos cuatro tipos usan potencias ilustrativas sin límite sugerido y con `Fuente` nula; el administrador puede completarlas desde `/admin/device-types` (RF-33). | 2026-12-08 |
| H-018 | Vacío | XVI-A | No define cómo se compara el correo sin distinguir mayúsculas ni cómo se guarda el secreto de refresco. | `CorreoNormalizado` (mayúsculas invariantes) con índice único; la cookie lleva un secreto aleatorio de 32 bytes y la base guarda solo su SHA-256 (`HashRefresh`). | 2026-12-08 |
| H-019 | Vacío | RF-11, XVI-H-3 | La detección de sensores desconectados es del backend (incremento 2), pero la PWA ya debe distinguir datos desactualizados. | La PWA marca "Desactualizada" una lectura con más de 15 s (umbral de RF-11) o sin conexión en tiempo real, y no la suma a la potencia del hogar. | 2026-12-08 |
