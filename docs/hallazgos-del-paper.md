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
| H-010 | Temporal | RF-15, RNF-02 | En la fase 0 todavía no existe la autenticación (incremento 1), pero el esqueleto necesita SignalR. | En Development, el hub `/hubs/energy` no exige autenticación y une cada conexión solo al grupo del hogar demo. Se elimina en el incremento 1, cuando se verifica CP-22. | 2026-12-07 |
