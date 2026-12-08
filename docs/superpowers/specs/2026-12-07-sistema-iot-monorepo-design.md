# Diseño de construcción — Sistema IoT para el monitoreo inteligente del consumo eléctrico del hogar

Fecha: 2026-12-07 · Estado: borrador para aprobación

## 1. Intención y porqué

El paper final del curso SC-935 (Grupo D), `docs/paper/Entregable_final_Grupo_D_IEEE_organizado.pdf`,
contiene el análisis y el diseño completos del sistema. El objetivo de este repositorio es **comprobar que ese
análisis y ese diseño son suficientes para construir la aplicación**. Por eso el paper es la especificación
principal: se construye lo que dice, y cada punto donde el paper es ambiguo, contradictorio o no se puede
construir tal cual se registra como hallazgo, con la decisión tomada.

El repositorio será público en GitHub, en la cuenta `antoniosmsn`, e incluye el paper en `docs/paper/`.

No hay fecha límite. Se construye todo el alcance con el mismo rigor y en el orden de la §5, sin aplicar la regla de
aplazamiento de la Tabla IV. `docs/hallazgos-del-paper.md` es una bitácora técnica del repositorio que se va llenando
durante la construcción; no se usa para corregir el paper.

## 2. Objetivos, no objetivos y antiobjetivos

**Objetivos**
- Implementar RF-01 a RF-35 y RNF-01 a RNF-16 según las secciones XI, XII, XVI y XVII del paper.
- Convertir los casos CP-01 a CP-24 (Tabla XVII) en pruebas automatizadas, o en procedimientos manuales
  documentados cuando no se puedan automatizar (CP-23: usuarios reales).
- Mantener la trazabilidad RF/RNF → HU/CU → CP → prueba en el código y en `docs/`.
- Desarrollar con TDD: prueba que falla, implementación, refactorización.
- Entregar un `docker-compose.yml` completo y reproducible (CP-24).

**No objetivos**
- Artefactos de gestión del proyecto: el tablero de Excel (Fig. 19), las actas, los informes de estado y el registro de horas.
- Todo lo que la sección V excluye: sensores físicos, notificaciones Web Push, SMS o correo, pagos, integración con
  distribuidoras y Azure.
- Ejecutar la evaluación ISO/IEC 25010 completa ni la prueba con usuarios: se deja el procedimiento preparado.

**Antiobjetivos** (fracasaría aunque funcione)
- Desviarse del paper en silencio. Toda desviación queda en `docs/hallazgos-del-paper.md`.
- Funcionalidad que el paper no pide, como alertas adicionales, exportaciones o facturación.
- Datos de un hogar visibles desde otro hogar, incluido el rol Administrador (RNF-02, RF-34).
- Un estado de comando presentado como confirmado sin el acuse del simulador.

## 3. Restricciones y decisiones de la persona usuaria

- **Acceso a datos solo mediante stored procedures** llamados con Dapper. No hay SQL inline en C#. Esto es
  una desviación consciente del paper, que dice "consultas parametrizadas" y se registra como hallazgo H-001.
- **Contenedores solo para infraestructura durante el desarrollo.** SQL Server Express y Mosquitto corren en
  Docker (`docker-compose.dev.yml`). El backend, la PWA y el simulador Python corren de forma nativa para
  depurarlos con comodidad. Los Dockerfiles, Nginx y el Compose completo se crean al final, para la entrega
  y para CP-24.
- **Orden de construcción B:** primero un esqueleto que camina de punta a punta y después los tres incrementos de la Tabla III.
- Stack del paper (Tabla XV): Angular 21 + Angular Material (PWA); ASP.NET Core .NET 10 (`net10.0`), Dapper,
  Microsoft.Data.SqlClient, ASP.NET Core Identity con almacenes propios + JWT, SignalR y OpenAPI; SQL Server
  Express 2022; Python 3.12 + asyncio + Paho MQTT; MQTTnet; Eclipse Mosquitto; Nginx.
  La máquina tiene el SDK 11, que compila `net10.0`, y el runtime 10 instalado.
- Sin Entity Framework, Clean Architecture, CQRS ni microservicios (sección XVI-C).

## 4. Enfoques considerados

| Enfoque | Qué ofrece | Qué cuesta |
|---|---|---|
| A. Incrementos de la Tabla III tal cual | Máxima fidelidad al plan del paper | La cadena de integración más riesgosa (MQTT TLS → backend → SQL → SignalR → PWA) no se prueba completa hasta el incremento 2 |
| **B. Esqueleto que camina y luego los incrementos (elegido)** | Valida temprano la integración, que es lo que más pone a prueba que "el diseño alcanza", y conserva el orden de la Tabla III | Una fase 0 adicional, que corresponde a "Entorno" de la Fig. 1 |
| C. Por capas | — | No muestra nada funcionando hasta el final y contradice el modelo incremental del paper |

Codex coincidió con B. Señaló como riesgos principales el reloj virtual con tick-ack, la integración
energética concurrente y los almacenes propios de Identity.

## 5. Fases de construcción

Cada fase termina con sus pruebas en verde, una etiqueta de Git y la actualización de la matriz de
trazabilidad, siguiendo el ciclo de la sección XVII-D.

- **Fase 0 — Esqueleto que camina (v0.0).** Monorepo, `docker-compose.dev.yml` (SQL Server + Mosquitto con
  TLS en 8883 y ACL por rol), script para generar la CA y los certificados locales, y un migrador de scripts
  numerados con `SchemaVersion` + checksum (sección XVI-E-5). Un dispositivo fijo de prueba publica una muestra
  desde Python; el backend la valida, la guarda con un SP y la emite por SignalR; la PWA la muestra. CI en
  GitHub Actions: build y pruebas de .NET, Angular y Python.
- **Fase 1 — Incremento 1: identidad y hogar (v0.1).** RF-01 a RF-06, RF-29, RF-30, RF-33, RF-34; RNF-02,
  RNF-06, RNF-10. Casos CP-01, CP-10, CP-17 y CP-18.
- **Fase 2 — Incremento 2: medición y consulta (v0.2).** RF-07 a RF-15, RF-26 a RF-28, RF-32, RF-35; RNF-01,
  RNF-04, RNF-05, RNF-07, RNF-09, RNF-14 a RNF-16. Casos CP-02 a CP-05, CP-11, CP-12, CP-14 a CP-16, CP-19,
  CP-20 y CP-22. Dentro de esta fase, el reloj virtual y la integración energética empiezan con un
  prototipo acotado y sus invariantes probadas, antes de conectarlos al resto.
- **Fase 3 — Incremento 3: decisiones y control (v0.3).** RF-16 a RF-25, RF-31; RNF-03, RNF-08, RNF-11 a
  RNF-13. Casos CP-06 a CP-09, CP-13, CP-21 y CP-23 (procedimiento).
- **Fase 4 — Empaquetado y cierre (v1.0).** Dockerfiles, Nginx (HTTPS, WSS y fallback de Angular), el
  `docker-compose.yml` completo con los 5 servicios, `.env.example`, README y CP-24. Análisis de calidad
  disponible: Lighthouse, OWASP ZAP, JMeter (CP-12) y cobertura con Coverlet.

Cada fase tiene su propio spec y su plan en `docs/superpowers/` antes de empezar a construirla.

## 6. Estructura del repositorio (Tabla XVI, adaptada)

```
frontend/            Angular 21 + Material + PWA (manifest, service worker)
backend/             Solución .NET: src/Api (host), src/Modules/<Modulo>/{Controllers,BusinessLogic,Repositories,Models},
                     src/DataAccess, src/Integrations (MQTT, SignalR, workers), tests/{Unit,Integration}
simulator/           Python: sensor_manager, perfiles, reloj virtual, pytest
database/            migrations/NNNN_descripcion.sql (esquemas, tablas, SPs, semilla)
infrastructure/      mosquitto/ (conf, acl, passwd), certs/ (scripts, no certificados reales), nginx/ (fase 4)
contracts/           JSON Schema de MQTT, OpenAPI exportado
tests/               e2e (Playwright), carga (JMeter/k6), contrato
docs/                paper/, hallazgos-del-paper.md, trazabilidad.md, superpowers/specs|plans
docker-compose.dev.yml   infraestructura de desarrollo
docker-compose.yml       entrega (fase 4)
.env.example, README.md
```

## 7. Convenciones

- **Esquemas SQL por módulo** (sección XVI-A): `identity`, `households`, `devices`, `telemetry`, `billing`, `alerts`,
  `automation`, `simulation` y `audit`. Tablas con los nombres del paper (Fig. 6 y 7 y el diccionario de extensiones).
- **Stored procedures:** `esquema.PRC_<ENTIDAD>_<ACCION>`, por ejemplo `telemetry.PRC_MEDICION_INSERT` o
  `alerts.PRC_ALERTA_LIST_BY_HOGAR`. Cada cambio de un SP es un script nuevo de migración (`CREATE OR ALTER`). Las reglas
  que exigen atomicidad, como la integración de energía, la alerta única o el comando pendiente único, se
  apoyan en transacciones y en restricciones únicas, según la sección XVI-A.
- **Nombres en el código:** los módulos y las capas en inglés, como en el paper (`Devices`, `BusinessLogic`); las entidades del
  dominio y los campos de los contratos en español, como en el paper (`Dispositivo`, `potenciaW`, `consumoHoyKWh`).
- **Pruebas** con el ID del caso cuando lo hay: `CP02_dos_muestras_1000W_separadas_5s_suman_0_0013889_kWh`.
- **Tiempo:** UTC en la base de datos y en los mensajes; día, mes y horarios en `America/Costa_Rica`. Hay un reloj inyectable
  (`TimeProvider`) en todo el código y un reloj virtual por contexto de demostración.

## 8. Estrategia de pruebas

1. **Unitarias:** lógica de negocio con repositorios falsos y `FakeTimeProvider` (xUnit), y simulador con pytest
   y un reloj falso.
2. **Integración de datos:** repositorios y SPs contra SQL Server real con Testcontainers. Cada prueba parte de una
   base migrada desde cero. Aquí se prueban las restricciones únicas, la concurrencia y los SPs.
3. **Integración MQTT:** backend y simulador contra un Mosquitto en contenedor.
4. **Punta a punta:** pocos casos con Playwright y con todo levantado.
5. **CI:** GitHub Actions corre los niveles 1 y 2 y la compilación del frontend en cada push. La punta a punta se
   corre manualmente o a demanda.

## 9. Decisiones del builder sobre vacíos del paper (se registran también como hallazgos)

- **H-001** Acceso mediante SPs en vez de consultas parametrizadas inline (decisión de la persona usuaria).
- **H-002** "Canal controlado" de recuperación (RF-03): en Development, `IEmailSender` escribe el correo en
  `.mailbox/` (ignorado por git) y las pruebas usan un sender falso. El token nunca aparece en respuestas ni en la bitácora.
- **H-003** Sesión y JWT (RNF-06): access token JWT de 15 min en memoria del cliente; la renovación se hace con una cookie
  httpOnly ligada a `identity.Sesion`. La inactividad de 30 min se valida en el servidor con `UltimaActividadUtc`;
  los eventos SignalR no la prolongan.
- **H-004** Durante el desarrollo, el backend, la PWA y el simulador no se contenedorizan (decisión de la persona usuaria).
  El paper solo describe el despliegue final.
- **H-005** Las recomendaciones (RF-22) se calculan bajo demanda en `GET /recommendations`; no se guardan.
- **H-006** Los horarios (RF-23) se evalúan con un `BackgroundService` que revisa cada segundo los horarios vencidos
  según el reloj de cada contexto.

- **H-007** El paper se contradice en cuántos decimales mostrar en kWh: RNF-10 dice dos y XVI-A dice tres. Prevalece RNF-10
  porque es un requisito; XVI-A es un detalle de diseño.
- **H-008** Alcance de la regla de "solo SPs": aplica a todo el código de producción de los módulos, incluido el
  health check (`audit.PRC_SALUD_PING`). Las excepciones explícitas son dos: el migrador, que por definición ejecuta los
  scripts y lee y escribe `SchemaVersion`, y las aserciones de las pruebas, que pueden consultar tablas con SQL directo
  para verificar resultados (CP-03, CP-12).
- **H-009** Planificación: este documento es el plan maestro (§5). Antes de construir cada fase se escribe su plan TDD
  detallado, empezando por la fase 0.

## 9-bis. Columnas base del modelo de datos (transcritas de la Fig. 6 del paper)

Las Figs. 5 a 7 son imágenes. Estas son las columnas base de la Fig. 6. Las extensiones del texto de la sección XVI-A (diccionario
de extensiones) y de la Fig. 7 se suman a ellas.

| Tabla | Columnas |
|---|---|
| Usuario | UsuarioId int PK, Correo nvarchar(254) UQ, Nombre nvarchar(100), HashContrasena nvarchar(255), AvisoAceptadoUtc datetime2, IntentosFallidos tinyint, BloqueoHastaUtc datetime2 |
| Bitacora | BitacoraId bigint PK, UsuarioId int NULL FK, Evento nvarchar(60), Origen nvarchar(20), InstanteUtc datetime2 |
| Hogar | HogarId int PK, UsuarioId int FK UQ |
| Tarifa | TarifaId int PK, HogarId int FK UQ, Proveedor nvarchar(80), PrecioKWh decimal(10,4), Fuente nvarchar(200), FechaTarifa date |
| Dispositivo | DispositivoId int PK, HogarId int FK, Nombre nvarchar(80), Tipo nvarchar(40), Habitacion nvarchar(60), ApagadoAutomatico bit, BloqueadoPorLimite bit, EliminadoUtc datetime2 NULL |
| PerfilSimulacion | PerfilId int PK, DispositivoId int FK UQ, PotenciaBaseW decimal(8,2), VariacionW decimal(8,2) (pasa a porcentaje según XVI-A), PeriodoUso nvarchar(100) |
| LimiteDiario | LimiteId int PK, DispositivoId int FK UQ, KWhDiarios decimal(8,2), Fuente nvarchar(200) |
| Medicion | MedicionId bigint PK, DispositivoId int FK, MensajeId uniqueidentifier UQ, PotenciaW decimal(8,2), InstanteUtc datetime2 |
| Alerta | AlertaId int PK, DispositivoId int FK, DiaLocal date (UQ compuesta con DispositivoId, reemplazada por los índices filtrados por contexto de XVI-A), ConsumoKWh decimal(18,9), Leida bit |
| Horario | HorarioId int PK, DispositivoId int FK, Accion nvarchar(10), Hora time, Activo bit |
| Comando | ComandoId uniqueidentifier PK, DispositivoId int FK, Accion nvarchar(10), Origen nvarchar(10), Estado nvarchar(15), EnviadoUtc datetime2, ConfirmadoUtc datetime2 |

## 10. Lo que queda al builder

Versiones exactas de los paquetes (se fijan en archivos de bloqueo); el diseño visual detallado de la PWA, que
parte de la Fig. 18 y la sección XVI-H; la organización interna de cada módulo; y cómo se automatiza cada CP,
siempre que se cumpla el resultado esperado de la Tabla XVII.

## 11. Pendientes de la persona usuaria

- Iniciar sesión en `gh` con la cuenta `antoniosmsn` antes de crear el repositorio público.
- SonarQube/SonarCloud: necesita una cuenta o un servidor; se decide en la fase 3.
