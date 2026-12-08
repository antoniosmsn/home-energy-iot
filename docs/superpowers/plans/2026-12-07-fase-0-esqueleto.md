# Fase 0 — Esqueleto que camina: plan de implementación

> **Para agentes:** SUB-SKILL REQUERIDA: usar superpowers:subagent-driven-development (recomendado) o superpowers:executing-plans para ejecutar este plan tarea por tarea. Los pasos usan checkboxes (`- [ ]`).

**Meta:** una muestra simulada viaja Python → Mosquitto (TLS + ACL) → backend .NET → SP en SQL Server → SignalR → PWA Angular, con migraciones versionadas y CI en verde.

**Arquitectura:** solo SQL Server Express y Mosquitto corren en Docker (`docker-compose.dev.yml`); backend, PWA y simulador corren nativos. El backend es un monolito modular (Api / Modules / DataAccess / Integrations) que accede a datos solo mediante stored procedures con Dapper.

**Stack:** .NET `net10.0` (SDK 11), ASP.NET Core, Dapper, Microsoft.Data.SqlClient, MQTTnet, SignalR, xUnit, Testcontainers (MsSql); Python 3.12, paho-mqtt 2.x, pytest, jsonschema; Angular 21 + Material + PWA + @microsoft/signalr, Vitest; Mosquitto 2.x; SQL Server 2022 (`MSSQL_PID=Express`); GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-07-sistema-iot-monorepo-design.md` y el paper `docs/paper/Entregable_final_Grupo_D_IEEE_organizado.pdf` (secciones XVI-A, XVI-E, XVI-G).

## Restricciones globales

- Acceso a datos de producción solo mediante SPs `esquema.PRC_<ENTIDAD>_<ACCION>`; el migrador y las aserciones de prueba son las únicas excepciones (H-008).
- Cada cambio de esquema o de SP es un script nuevo `database/migrations/NNNN_descripcion.sql`; los scripts aplicados no se editan, porque el checksum lo detecta.
- Los instantes se guardan en UTC (`datetime2`); se muestran en `America/Costa_Rica` con formato `es-CR`.
- Contratos MQTT: prefijo `energy/v1`, `schemaVersion = 1`, `mensajeId` UUID, QoS 1 (sección XVI-G).
- Topic de telemetría: `energy/v1/telemetry/{hogarId}/{dispositivoId}`; el payload exacto está en la sección XVI-G-2.
- Mosquitto solo en 8883 con TLS; credenciales distintas `backend` y `simulator`; ACL por rol.
- Ningún secreto, certificado ni `.env` se versiona; solo `.env.example`.
- Nombres de pruebas con el ID del CP cuando aplique.
- Todo hallazgo o desviación del paper se anota en `docs/hallazgos-del-paper.md`.

## Foco de revisión

1. Duplicados concurrentes del mismo `mensajeId`: dos inserciones simultáneas dejan una sola fila, y el SP devuelve "duplicada" sin lanzar una excepción → prueba en la Tarea 3.
2. Payload malformado (JSON inválido, campos faltantes, `potenciaW` negativa o no numérica): se descarta y se registra sin tumbar el listener → pruebas en las Tareas 4 y 5.
3. Si el `hogarId` del topic no coincide con el del payload, o el dispositivo pertenece a otro hogar → se descarta (RF-09) → prueba en la Tarea 4.
4. Broker caído al arrancar el backend: la API arranca igual y reintenta cada 5 s (RNF-09) → prueba en la Tarea 5.
5. Script de migración con varios lotes `GO` (los SPs exigen lote propio) y un script que falla a mitad: rollback completo y no queda registrado → prueba en la Tarea 3.

---

### Task 1 (Tarea): Raíz del monorepo y documentación base

**Archivos:**
- Crear: `.gitignore`, `.editorconfig`, `.gitattributes`, `README.md`, `global.json`, `docs/hallazgos-del-paper.md`, `docs/trazabilidad.md`, `.env.example`

- [ ] **Paso 1:** `git init -b main`; crear `.gitignore` (bin/obj, node_modules, .angular, dist, __pycache__, .venv, .pytest_cache, `.env`, `infrastructure/certs/out/`, `.mailbox/`, `*.pfx`, `*.key`, `*.pem` salvo que estén en `infrastructure/certs/README`), `.gitattributes` (`* text=auto eol=lf`, `*.ps1 eol=crlf`).
- [ ] **Paso 2:** `global.json` con `{"sdk":{"version":"11.0.100","rollForward":"latestFeature"}}`.
- [ ] **Paso 3:** `docs/hallazgos-del-paper.md` con una tabla (ID, sección del paper, hallazgo, decisión, fecha) y las entradas H-001 a H-009 del diseño, más H-010 (en la fase 0 el hub SignalR no tiene autenticación y une solo al hogar demo en Development; se elimina en el incremento 1 con CP-22).
- [ ] **Paso 4:** `docs/trazabilidad.md`: matriz RF/RNF → HU → CU → CP → archivo de prueba, con estado; filas de RF-08, RF-09, RF-10 (parcial), RF-15 (parcial) y RNF-05 (parcial) para esta fase.
- [ ] **Paso 5:** `.env.example` con `SQL_SA_PASSWORD`, `SQL_SERVER=localhost,1433`, `SQL_DATABASE=HomeEnergy`, `SQL_USER`, `SQL_PASSWORD`, `MQTT_HOST=localhost`, `MQTT_PORT=8883`, `MQTT_BACKEND_USER/PASSWORD`, `MQTT_SIMULATOR_USER/PASSWORD`, `MQTT_CA_FILE=infrastructure/certs/out/ca.crt`, `TZ=America/Costa_Rica`, `SKELETON_HOGAR_ID=1`, `SKELETON_DISPOSITIVO_ID=1`.
- [ ] **Paso 6:** `README.md` con el propósito, un enlace al paper y al diseño, los requisitos (Docker, SDK de .NET, Node 20.19+, Python 3.12) y la sección "Desarrollo local" (se completa en la Tarea 9).
- [ ] **Paso 7:** commit `chore: estructura base del monorepo y bitácora de hallazgos`.

### Task 2 (Tarea): Infraestructura de desarrollo (SQL Server + Mosquitto TLS/ACL)

**Archivos:**
- Crear: `docker-compose.dev.yml`, `infrastructure/certs/generate-dev-certs.sh`, `infrastructure/certs/README.md`, `infrastructure/mosquitto/mosquitto.conf`, `infrastructure/mosquitto/acl`, `infrastructure/mosquitto/init-passwd.sh`, `infrastructure/scripts/verify-dev-infra.sh`

**Interfaces producidas:** SQL Server en `localhost,1433` (usuario `sa` con `SQL_SA_PASSWORD`); MQTT TLS en `localhost:8883`, con la CA en `infrastructure/certs/out/ca.crt` y SAN `localhost`, `mqtt`.

- [ ] **Paso 1:** `generate-dev-certs.sh`: genera con openssl una CA (`ca.key`, `ca.crt`, 3650 días) y un certificado de servidor (`server.key`, `server.crt`, SAN `DNS:localhost,DNS:mqtt,IP:127.0.0.1`) en `infrastructure/certs/out/`. Debe ser idempotente: si ya existen, no los regenera salvo con `--force`.
- [ ] **Paso 2:** `mosquitto.conf`: `listener 8883`, `cafile/certfile/keyfile` montados, `allow_anonymous false`, `password_file /mosquitto/config/passwd`, `acl_file /mosquitto/config/acl`, `persistence true`. Sin listener 1883.
- [ ] **Paso 3:** `acl`: el usuario `simulator` puede escribir en `energy/v1/telemetry/#`, `energy/v1/devices/ack`, `energy/v1/devices/commandack/#`, `energy/v1/devices/sync/request`, `energy/v1/simulations/ack`, `energy/v1/simulations/tick-ack` y `energy/v1/simulator/status`, y leer en `energy/v1/devices/config`, `energy/v1/devices/command/#`, `energy/v1/devices/sync/response` y `energy/v1/simulations/config`. El usuario `backend` tiene la ACL simétrica (lee lo que el simulator escribe y viceversa).
- [ ] **Paso 4:** `init-passwd.sh` crea `passwd` con `mosquitto_passwd -b` usando las variables de `.env`, ejecutado como entrypoint previo del contenedor.
- [ ] **Paso 5:** `docker-compose.dev.yml`: servicio `sqlserver` (`mcr.microsoft.com/mssql/server:2022-latest`, `ACCEPT_EULA=Y`, `MSSQL_PID=Express`, volumen `sqldata`, healthcheck con `sqlcmd -C -Q "SELECT 1"`) y servicio `mqtt` (`eclipse-mosquitto:2`, puerto `8883:8883`, volúmenes de conf y certs en solo lectura, `mqttdata`). Ambos con `env_file: .env`.
- [ ] **Paso 6:** `verify-dev-infra.sh` verifica cinco cosas: (a) `sqlcmd SELECT 1` responde; (b) `mosquitto_pub` con TLS + `simulator` en `energy/v1/telemetry/1/1` es recibido por `mosquitto_sub` con `backend`; (c) un `anonymous` es rechazado; (d) `simulator` no recibe en `energy/v1/telemetry/#` porque la ACL se lo niega; (e) una conexión sin `--cafile` falla. Debe imprimir `OK`/`FAIL` por cada chequeo y salir con 1 si alguno falla.
- [ ] **Paso 7:** correr `bash infrastructure/certs/generate-dev-certs.sh && docker compose -f docker-compose.dev.yml up -d && bash infrastructure/scripts/verify-dev-infra.sh` → esperado: cinco líneas `OK`.
- [ ] **Paso 8:** commit `feat(infra): SQL Server y Mosquitto TLS/ACL para desarrollo`.

### Task 3 (Tarea): Solución .NET, migrador y primer esquema

**Archivos:**
- Crear: `backend/HomeEnergy.slnx`, `backend/Directory.Build.props` (`net10.0`, `Nullable enable`, `TreatWarningsAsErrors true`, `ImplicitUsings enable`), `backend/Directory.Packages.props` (CPM)
- Crear: `backend/src/HomeEnergy.DataAccess/{ISqlConnectionFactory.cs, SqlConnectionFactory.cs, Migrations/SqlMigrator.cs, Migrations/MigrationScript.cs, Migrations/MigrationException.cs}`
- Crear: `database/migrations/0001_esquemas_y_schema_version.sql`, `0002_nucleo_hogar_dispositivo_medicion.sql`, `0003_sps_telemetria_y_salud.sql`, `database/seed-dev/0001_hogar_demo.sql`
- Prueba: `backend/tests/HomeEnergy.IntegrationTests/{SqlServerFixture.cs, Migrations/SqlMigratorTests.cs, Telemetry/MedicionRepositoryTests.cs}`

**Interfaces:**
- Produce: `SqlMigrator(string connectionString, string migrationsDir, ILogger<SqlMigrator>)` con `Task<int> ApplyAsync(CancellationToken)`, que devuelve el número de scripts aplicados; `Task ApplySeedAsync(string seedDir, CancellationToken)`.
- Produce: `ISqlConnectionFactory.CreateAsync(CancellationToken) -> Task<SqlConnection>` (abierta).
- Produce: `telemetry.PRC_MEDICION_INSERT(@MensajeId uniqueidentifier, @DispositivoId int, @PotenciaW decimal(8,2), @InstanteUtc datetime2, @RecibidoUtc datetime2)`, que devuelve una fila `{ Resultado: 'INSERTADA'|'DUPLICADA', MedicionId bigint NULL }`.
- Produce: `devices.PRC_DISPOSITIVO_GET_CONTEXTO(@DispositivoId int)`, que devuelve `{ DispositivoId, HogarId, Activo bit }`, o nada si no existe.
- Produce: `audit.PRC_SALUD_PING`, que devuelve `{ InstanteUtc = SYSUTCDATETIME() }`.

- [ ] **Paso 1: pruebas que fallan** (`SqlServerFixture` levanta `MsSqlBuilder` de Testcontainers con imagen `mcr.microsoft.com/mssql/server:2022-latest` y crea una base nueva por clase):
  - `ApplyAsync_base_vacia_aplica_todos_los_scripts_una_vez`: primera llamada = número de archivos; segunda = 0; `SchemaVersion` tiene N filas con checksum SHA-256.
  - `ApplyAsync_script_aplicado_modificado_lanza_MigrationException` (se reescribe un archivo de un directorio temporal).
  - `ApplyAsync_script_con_error_a_mitad_hace_rollback_y_no_registra_version` (script temporal: `CREATE TABLE t1(...)` `GO` `SELECT 1/0`; luego `t1` no existe y no hay fila de versión).
  - `ApplyAsync_divide_lotes_GO_sin_importar_mayusculas_ni_espacios`.
  - `ApplyAsync_concurrente_dos_instancias_aplican_una_sola_vez` (`sp_getapplock` exclusivo `HomeEnergy.Migrations`).
- [ ] **Paso 2:** correr `dotnet test backend --filter SqlMigratorTests` → FALLA (tipo no definido).
- [ ] **Paso 3:** implementar `SqlMigrator`. Crea `dbo.SchemaVersion(Version int PK, Nombre nvarchar(200), Checksum varbinary(32), AplicadoUtc datetime2)` si no existe; ordena `NNNN_*.sql` por número; divide por la regex `^\s*GO\s*$` (multilínea, sin distinguir mayúsculas); ejecuta cada script en una transacción con el applock; si el checksum de una versión aplicada difiere, lanza `MigrationException`. El seed solo corre si la opción lo pide y debe ser idempotente.
- [ ] **Paso 4:** escribir los scripts SQL:
  - `0001`: esquemas `identity, households, devices, telemetry, billing, alerts, automation, simulation, audit`.
  - `0002`: `identity.Usuario`, `households.Hogar`, `devices.Dispositivo` y `telemetry.Medicion`, con las columnas base del anexo 9-bis del diseño. `Medicion` recibe ya `RecibidoUtc datetime2` y `SesionSimulacionId uniqueidentifier NULL` (extensiones de XVI-A); `UQ(MensajeId)`, `CHECK(PotenciaW >= 0)`, índice `(DispositivoId, SesionSimulacionId, InstanteUtc)`.
  - `0003`: los tres SPs. `PRC_MEDICION_INSERT` hace `INSERT` dentro de `TRY/CATCH`; ante el error 2627/2601 sobre `UQ_Medicion_MensajeId` devuelve `DUPLICADA`, y cualquier otro error se relanza con `THROW`.
  - `seed-dev/0001`: usuario `demo@local.test` (hash marcador no utilizable para login), hogar 1 y dispositivo 1 «Refrigeradora», «Cocina»; solo con `IF NOT EXISTS`.
- [ ] **Paso 5: pruebas del repositorio** (fallan hasta la Tarea 4, que crea `MedicionRepository`; se escriben aquí junto con el SP):
  - `PRC_MEDICION_INSERT_mismo_mensajeId_devuelve_DUPLICADA_y_una_sola_fila` (CP-03 a nivel de datos).
  - `PRC_MEDICION_INSERT_concurrente_mismo_mensajeId_una_fila` (dos `Task` en paralelo; resultados {INSERTADA, DUPLICADA}).
  - `PRC_MEDICION_INSERT_potencia_negativa_lanza` (protege el CHECK).
- [ ] **Paso 6:** `dotnet test backend --filter SqlMigratorTests` → PASA.
- [ ] **Paso 7:** commit `feat(db): migrador con SchemaVersion y esquema inicial de telemetría`.

### Task 4 (Tarea): Módulo Telemetry — procesar una medición

**Archivos:**
- Crear: `backend/src/HomeEnergy.Modules/Telemetry/Models/{MedicionMensaje.cs, ResultadoMedicion.cs, ConsumoActualizadoEvento.cs}`, `Telemetry/BusinessLogic/{TelemetryService.cs, ITelemetryService.cs, IConsumoNotifier.cs}`, `Telemetry/Repositories/{IMedicionRepository.cs, MedicionRepository.cs}`, `Devices/Repositories/{IDispositivoContextoRepository.cs, DispositivoContextoRepository.cs}`
- Prueba: `backend/tests/HomeEnergy.UnitTests/Telemetry/TelemetryServiceTests.cs`; completar `IntegrationTests/Telemetry/MedicionRepositoryTests.cs`
- Crear: `contracts/mqtt/telemetry.v1.schema.json` (JSON Schema del payload de XVI-G-2; `recibidoVirtualSec` es opcional)

**Interfaces:**
- Produce: `record MedicionMensaje(int SchemaVersion, Guid MensajeId, int HogarId, int DispositivoId, Guid? SesionSimulacionId, long Revision, DateTime InstanteUtc, double? RecibidoVirtualSec, decimal PotenciaW, DateTime EnviadoUtc)`.
- Produce: `abstract record ResultadoMedicion` con `Aceptada(long MedicionId)`, `Duplicada`, `Descartada(string Motivo)`.
- Produce: `ITelemetryService.ProcesarAsync(string topicHogarId, string topicDispositivoId, MedicionMensaje m, CancellationToken) -> Task<ResultadoMedicion>`.
- Produce: `IConsumoNotifier.ConsumoActualizadoAsync(int hogarId, ConsumoActualizadoEvento e, CancellationToken)`; `record ConsumoActualizadoEvento(int DispositivoId, decimal PotenciaW, DateTime ActualizadoUtc, string Contexto)`, con `Contexto = "normal"` en esta fase.
- Produce: `IMedicionRepository.InsertarAsync(MedicionMensaje m, DateTime recibidoUtc, CancellationToken) -> Task<(bool Insertada, long? MedicionId)>`; `IDispositivoContextoRepository.ObtenerAsync(int dispositivoId, CancellationToken) -> Task<DispositivoContexto?>` con `record DispositivoContexto(int DispositivoId, int HogarId, bool Activo)`.

- [ ] **Paso 1: pruebas unitarias que fallan** (fakes en memoria y `FakeTimeProvider`):
  - `Procesar_muestra_valida_inserta_y_notifica_una_vez` (la notificación lleva `ActualizadoUtc = InstanteUtc` y `PotenciaW`).
  - `Procesar_duplicada_no_notifica` (CP-03, RNF-08).
  - `Procesar_potencia_negativa_se_descarta_sin_insertar` (CP-04).
  - `Procesar_dispositivo_de_otro_hogar_se_descarta` (CP-04; el contexto dice `HogarId = 2` y el mensaje dice 1).
  - `Procesar_topic_distinto_al_payload_se_descarta`.
  - `Procesar_dispositivo_inexistente_o_inactivo_se_descarta`.
  - `Procesar_schemaVersion_distinta_de_1_se_descarta`.
- [ ] **Paso 2:** `dotnet test backend --filter TelemetryServiceTests` → FALLA.
- [ ] **Paso 3:** implementar `TelemetryService`. Valida en este orden: schemaVersion, topic = payload, potencia ≥ 0 y ≤ 999999,99, contexto del dispositivo (existe, activo, mismo hogar); después inserta; notifica solo si se insertó, y siempre después del insert, porque el evento sale después de persistir (XVI-B). Los descartes se registran con `ILogger` a nivel Warning, con el motivo y el `mensajeId`.
- [ ] **Paso 4:** implementar los repositorios con Dapper: `connection.QuerySingleAsync<...>("telemetry.PRC_MEDICION_INSERT", params, commandType: CommandType.StoredProcedure)`.
- [ ] **Paso 5:** `dotnet test backend` → PASAN las unitarias y las de integración de la Tarea 3, paso 5.
- [ ] **Paso 6:** commit `feat(telemetry): validación, deduplicación y persistencia de mediciones`.

### Task 5 (Tarea): Host de la API, listener MQTT, SignalR y salud

**Archivos:**
- Crear: `backend/src/HomeEnergy.Api/{Program.cs, appsettings.json, appsettings.Development.json, Hubs/EnergyHub.cs, Hubs/SignalRConsumoNotifier.cs, Modules/Health/HealthController.cs}`
- Crear: `backend/src/HomeEnergy.Integrations/Mqtt/{MqttOptions.cs, MqttTelemetryListener.cs, TelemetryTopic.cs}`
- Prueba: `backend/tests/HomeEnergy.UnitTests/Mqtt/TelemetryTopicTests.cs`, `backend/tests/HomeEnergy.IntegrationTests/Mqtt/MqttTelemetryListenerTests.cs`

**Interfaces:**
- Consume: `ITelemetryService`, `IConsumoNotifier` (Tarea 4), `SqlMigrator` (Tarea 3).
- Produce: hub `/hubs/energy` con el evento `ConsumptionUpdated` (payload `ConsumoActualizadoEvento` en camelCase); `GET /api/v1/health` → `200 {sql:"ok"|"error", mqtt:"conectado"|"desconectado", instanteUtc}` (`503` si SQL falla).
- Produce: `TelemetryTopic.TryParse(string topic, out string hogarId, out string dispositivoId) -> bool` para `energy/v1/telemetry/{h}/{d}`.

- [ ] **Paso 1: pruebas que fallan:**
  - `TelemetryTopic_TryParse_valido` y `..._rechaza_niveles_extra_y_prefijo_distinto`.
  - Listener, con un Mosquitto en Testcontainers (`eclipse-mosquitto:2` con una configuración de prueba sin TLS, solo para estas pruebas; el TLS se verifica en la Tarea 9): `Listener_recibe_mensaje_y_llama_al_servicio`; `Listener_json_malformado_no_detiene_el_listener` (después de un payload basura, un mensaje válido sigue procesándose); `Listener_broker_caido_al_inicio_reintenta_cada_5s_y_conecta_al_levantar` (RNF-09; el contenedor se inicia después del host; aserción: procesa un mensaje en ≤ 30 s).
- [ ] **Paso 2:** `dotnet test backend --filter "TelemetryTopic|MqttTelemetryListener"` → FALLA.
- [ ] **Paso 3:** implementar `MqttTelemetryListener : BackgroundService` con MQTTnet. Es un cliente con TLS que valida contra la CA de `MqttOptions.CaFile` usando una cadena personalizada; sin TLS solo si `MqttOptions.UseTls = false`. Tiene `ClientId` `backend-{máquina}`, sesión limpia y suscripción a `energy/v1/telemetry/+/+` con QoS 1. Reintenta la conexión cada 5 s. Deserializa con `System.Text.Json` en camelCase; los errores se registran y el mensaje se descarta. Expone su estado de conexión para el health.
- [ ] **Paso 4:** `Program.cs`: opciones de `MqttOptions` y la cadena SQL desde la configuración y el entorno; aplica las migraciones al arrancar (y el seed si `Database:ApplyDevSeed=true`, que solo está en Development); registra los módulos; agrega SignalR, CORS para `http://localhost:4200` en Development y OpenAPI. `EnergyHub.OnConnectedAsync` une al grupo `hogar:{Skeleton:HogarId}:normal` solo en Development (H-010). `SignalRConsumoNotifier` envía `ConsumptionUpdated` al grupo `hogar:{id}:normal`.
- [ ] **Paso 5:** `dotnet test backend` → PASA todo.
- [ ] **Paso 6:** prueba manual: con la infraestructura arriba, `dotnet run --project backend/src/HomeEnergy.Api` → `GET https://localhost:5001/api/v1/health` devuelve `sql:"ok", mqtt:"conectado"`.
- [ ] **Paso 7:** commit `feat(api): host, listener MQTT con reconexión, hub SignalR y salud`.

### Task 6 (Tarea): Simulador Python mínimo

**Archivos:**
- Crear: `simulator/pyproject.toml` (paquete `home_energy_sim`; dependencias `paho-mqtt>=2,<3`; dev `pytest`, `pytest-asyncio`, `jsonschema`), `simulator/src/home_energy_sim/{__init__.py, config.py, messages.py, clock.py, publisher.py, skeleton.py, __main__.py}`
- Prueba: `simulator/tests/{test_messages.py, test_skeleton_loop.py, test_contract.py}`

**Interfaces:**
- Produce: `build_telemetry_message(hogar_id: int, dispositivo_id: int, potencia_w: Decimal, instante_utc: datetime, revision: int, sesion_simulacion_id: str | None = None) -> dict`; `telemetry_topic(hogar_id, dispositivo_id) -> str`.
- Produce: `class Clock(Protocol)`: `now_utc() -> datetime`, `async sleep(seconds: float)`; `SystemClock`, `FakeClock`.
- Produce: `class MqttPublisher` (envuelve `paho.mqtt.client.Client` con `CallbackAPIVersion.VERSION2`, TLS con `ca_certs`, usuario y contraseña, `loop_start`); `publish_json(topic: str, payload: dict, qos: int = 1)`.
- Produce: `async run_skeleton(publisher, clock, hogar_id, dispositivo_id, potencia_base_w, stop: asyncio.Event)`, que publica cada 5 s.

- [ ] **Paso 1: pruebas que fallan:**
  - `test_mensaje_tiene_campos_de_XVI_G2` (claves exactas; `schemaVersion == 1`; `mensajeId` UUID v4 distinto en cada llamada; `instanteUtc` ISO 8601 terminado en `Z`; `sesionSimulacionId` es `None` en contexto normal).
  - `test_mensaje_valida_contra_contracts_mqtt_telemetry_v1_schema` (lee `../contracts/mqtt/telemetry.v1.schema.json`).
  - `test_topic_formato`: `energy/v1/telemetry/1/7`.
  - `test_skeleton_publica_cada_5s_con_reloj_falso`: avanzando 15 s de `FakeClock` hay 3 publicaciones con instantes separados por 5 s exactos.
  - `test_skeleton_potencia_dentro_de_mas_menos_10_por_ciento` (RF-07; semilla fija).
- [ ] **Paso 2:** `cd simulator && python -m pytest` → FALLA.
- [ ] **Paso 3:** implementar. `__main__` lee la configuración desde el entorno o `.env` (`MQTT_*`, `SKELETON_*`) y ejecuta `run_skeleton` hasta Ctrl+C. Es el punto de partida del SensorManager del incremento 2; el `run_skeleton` se elimina allí.
- [ ] **Paso 4:** `python -m pytest` → PASA.
- [ ] **Paso 5:** commit `feat(simulator): publicación de muestras cada 5 s por MQTT TLS`.

### Task 7 (Tarea): PWA Angular mínima

**Archivos:**
- Crear: `frontend/` con `ng new frontend --routing --style=scss --ssr=false`, `ng add @angular/material`, `ng add @angular/pwa`, `npm i @microsoft/signalr`
- Crear: `frontend/proxy.conf.json` (`/api` y `/hubs` → `https://localhost:5001`, `secure:false`, `ws:true`), `src/app/core/realtime/consumo-realtime.service.ts`, `src/app/features/inicio/inicio.component.{ts,html,scss}`, `src/app/core/format/formato-cr.ts`
- Prueba: `inicio.component.spec.ts`, `formato-cr.spec.ts`

**Interfaces:**
- Produce: `ConsumoRealtimeService` con `ultimoEvento: Signal<ConsumoActualizado | null>`, `estado: Signal<'conectando'|'conectado'|'desconectado'>`, `start(): Promise<void>`; `interface ConsumoActualizado { dispositivoId: number; potenciaW: number; actualizadoUtc: string; contexto: string }`.
- Produce: `formatearPotenciaW(w: number): string` (`"482 W"`, máx. 2 decimales, `es-CR`); `formatearFechaCR(isoUtc: string): string` (zona `America/Costa_Rica`).

- [ ] **Paso 1: pruebas que fallan:**
  - `formatearFechaCR('2026-12-07T18:00:05Z')` contiene `12:00:05` (UTC−6).
  - `formatearPotenciaW(482)` es `"482 W"`; `formatearPotenciaW(1234.567)` es `"1234,57 W"`, con separador de miles según `es-CR`; la aserción toma el resultado real de `Intl` para `es-CR`.
  - `Inicio muestra "Sin lecturas" cuando no hay eventos` (no muestra 0 W; sección XVI-H-3).
  - `Inicio muestra potencia y "Última actualización" al recibir un evento` (servicio falso con signals).
  - `Inicio muestra el estado "Sin conexión" cuando estado = desconectado`.
- [ ] **Paso 2:** `npx ng test --watch=false` → FALLA.
- [ ] **Paso 3:** implementar. `InicioComponent` en `/home` (redirección desde `/`): título «Mi hogar · Datos simulados», tarjeta «Potencia actual» y la fecha de la última actualización. El servicio usa `HubConnectionBuilder().withUrl('/hubs/energy').withAutomaticReconnect()`.
- [ ] **Paso 4:** `npx ng test --watch=false && npx ng build` → PASA.
- [ ] **Paso 5:** commit `feat(frontend): PWA mínima con actualización por SignalR`.

### Task 8 (Tarea): CI en GitHub Actions

**Archivos:**
- Crear: `.github/workflows/ci.yml`

- [ ] **Paso 1:** tres jobs en `ubuntu-latest`:
  - `backend`: `actions/setup-dotnet` con `global-json-file` y además `10.0.x` para el runtime; `dotnet test backend -c Release`. Testcontainers usa el Docker del runner.
  - `simulator`: `setup-python 3.12`, `pip install -e simulator[dev]`, `pytest simulator`.
  - `frontend`: `setup-node 22`, `npm ci`, `ng test --watch=false`, `ng build`.

  Dispara en `push` y `pull_request`.
- [ ] **Paso 2:** validar la sintaxis con `gh workflow view` tras el push (Tarea 9) y comprobar que los tres jobs estén en verde con `gh run watch`.
- [ ] **Paso 3:** commit `ci: build y pruebas de backend, simulador y frontend`.

### Task 9 (Tarea): Prueba de punta a punta, README, repositorio y etiqueta v0.0

**Archivos:**
- Crear: `tests/e2e/package.json`, `tests/e2e/playwright.config.ts`, `tests/e2e/skeleton.spec.ts`
- Modificar: `README.md` (sección "Desarrollo local"), `docs/trazabilidad.md`

- [ ] **Paso 1: prueba E2E** `skeleton.spec.ts` (requiere la infraestructura, el backend, `ng serve` y el simulador corriendo): abre `http://localhost:4200/home` y espera hasta 15 s a que «Potencia actual» deje de decir «Sin lecturas»; registra la hora mostrada; espera 6 s y comprueba que la hora cambió (RNF-01). La prueba atraviesa el MQTT con TLS real.
- [ ] **Paso 2:** correr la cadena completa y la E2E → PASA. Revisar `SELECT COUNT(*) FROM telemetry.Medicion` crece ~1 cada 5 s.
- [ ] **Paso 3:** README "Desarrollo local" con los pasos exactos: copiar `.env.example`, generar los certificados, levantar `docker-compose.dev.yml`, verificar la infraestructura y arrancar backend, simulador (`python -m home_energy_sim`) y frontend (`npm start`), además de cómo correr cada suite de pruebas.
- [ ] **Paso 4:** pedir a Codex una revisión del diff completo de la fase 0; verificar sus hallazgos y corregir los válidos.
- [ ] **Paso 5:** nombre confirmado por la persona usuaria: `gh repo create antoniosmsn/home-energy-iot --public --source . --remote origin --push`.
- [ ] **Paso 6:** `gh run watch` → CI en verde. Luego `git tag v0.0 && git push origin v0.0`.
