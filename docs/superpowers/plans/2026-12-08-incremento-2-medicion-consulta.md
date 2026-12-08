# Incremento 2 — Medición y consulta (v0.2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** mediciones integradas en energía con exactitud de RF-10, sensores administrados en caliente por un único servicio Python, consultas actual/historial/comparación, PWA en tiempo real y sin conexión, y demostraciones aceleradas aisladas (RF-07 a RF-15, RF-26 a RF-28, RF-32, RF-35; RNF-01, RNF-04, RNF-05, RNF-07, RNF-09, RNF-14 a RNF-16; CP-02 a CP-05, CP-11, CP-12, CP-14 a CP-16, CP-19, CP-20 parcial, CP-22).

**Architecture:** la integración energética vive en un SP transaccional serializado por (dispositivo, contexto) con `sp_getapplock`; reparte cada intervalo en tramos horarios locales (`AcumuladoHorario`) y diarios (`AcumuladoDiario`). Un bus MQTT único del backend reemplaza al listener de la fase 0 y atiende telemetría, acuses, inventario y demostraciones; `OperacionSensor` actúa como outbox de configuración. El simulador pasa del esqueleto a un `SensorManager` asyncio con una tarea por dispositivo y contextos de demostración con reloj virtual y crédito de pasos. Nuevo módulo `Energy` para consultas.

**Tech Stack:** .NET 10, Dapper, SQL Server 2022, MQTTnet 5, SignalR; Python 3.12 + asyncio + paho-mqtt 2; Angular 21 + Tailwind 4 + @angular/service-worker; Playwright; JMeter (CP-12).

**Spec:** `docs/superpowers/specs/2026-12-07-sistema-iot-monorepo-design.md` (§5 fase 2) y el paper: XI (RF-07 a RF-15, RF-26 a RF-28, RF-32, RF-35), XII (RNF), XVI-A (diccionario de extensiones), XVI-B, XVI-F-3/4/6/7, XVI-G (MQTT y simulador), XVI-H y Tabla XVII.

## Global Constraints

- Todo lo del incremento 1 sigue vigente (SPs `esquema.PRC_<ENTIDAD>_<ACCION>`, `/api/v1`, Problem Details, hogar desde el token, 404 para recursos ajenos, Tailwind, es-CR).
- Energía: `E(kWh) = P(W) × Δt(s) / 3 600 000` con la potencia de la muestra inicial; intervalo válido si Δt < 15 s entre muestras consecutivas del mismo dispositivo y contexto; primera muestra y la posterior a un hueco no suman; muestra con instante ≤ última integrada se guarda con `Integrada = 0`, no mueve la referencia y va a bitácora; decimal(18,9) sin redondeo intermedio; día y hora en `America/Costa_Rica` (en SQL: `AT TIME ZONE 'Central America Standard Time'`, UTC−6 sin horario de verano).
- Contextos: `SesionSimulacionId NULL` = normal. Toda consulta sin `sesionSimulacionId` explícito usa solo el normal. Un contexto cerrado o ajeno no admite muestras ni cambios.
- MQTT: QoS 1, `schemaVersion = 1`, `mensajeId` UUID, `enviadoUtc`; consumidores idempotentes; sin datos personales; tópicos y campos de XVI-G con prefijo `energy/v1`. Solo `simulator/status` es retenido (con LWT `offline`).
- Revisión de configuración monotónica por dispositivo; Python aplica solo revisiones mayores; `ignored` = ya tiene una igual o mayor.
- Tiempos reales (no virtuales): desconexión 15 s (RF-11), reintento de operaciones 5 s y error a 30 s (XVI-G-3), reconexión MQTT 5 s (RNF-09).
- Demostración: velocidades 1, 60, 360, 1440; una sesión activa por hogar; ≤ 6 dispositivos; pasos de 5 s virtuales; sin saltar pasos; PWA refrescada como máximo cada 5 s reales con resúmenes.
- Presentación: W con hasta 2 decimales, kWh con 2 (H-007), fecha de última lectura siempre visible; un equipo sin lectura no se muestra como 0 W.

## Review Focus

1. Muestras concurrentes del mismo dispositivo (reentrega QoS 1 en paralelo con la siguiente) → la energía total es la misma que en orden secuencial, sin doble cómputo.
2. Intervalo que cruza la medianoche local o una frontera de hora → el reparto proporcional suma exactamente la energía del intervalo y cada día/hora recibe su parte.
3. Una muestra de demostración (o de otro hogar) nunca cambia acumulados, estado del sensor ni eventos del contexto normal; una sesión detenida rechaza muestras tardías.
4. Reinicio de Python o del broker durante una configuración pendiente → el inventario converge sin tareas duplicadas y sin resucitar equipos eliminados.
5. PWA sin conexión tras cerrar sesión o con otra cuenta → no muestra la copia local de otra cuenta.

---

### Task 1: Integración energética y contextos en SQL (RF-09, RF-10; CP-02, CP-03, CP-04)

**Archivos:** `database/migrations/0013_energia_contextos_operaciones.sql` (esquema), `0014_sps_medicion_registrar.sql`; `backend/src/HomeEnergy.Modules/Telemetry/*`; `backend/src/HomeEnergy.Modules/StoredProcedures.cs`; pruebas `backend/tests/HomeEnergy.IntegrationTests/Telemetry/IntegracionEnergiaTests.cs`, `backend/tests/HomeEnergy.UnitTests/Telemetry/TelemetryServiceTests.cs`.

**Interfaces — Produces:** `ITelemetryService.ProcesarAsync` (misma firma) devuelve `Aceptada(long MedicionId, decimal ConsumoHoyKWh, bool Integrada, bool ActivoAhora)`; `ConsumoActualizadoEvento(int DispositivoId, decimal PotenciaW, decimal ConsumoHoyKWh, DateTime ActualizadoUtc, string Contexto)`; tablas `simulation.SesionSimulacion`, `simulation.DispositivoSimulacion`, `devices.OperacionSensor` (las usan las tareas 2, 3 y 6).

- Esquema (0013): Medicion agrega `Revision bigint`, `EnergiaKWh decimal(18,9) NULL`, `Integrada bit`; índice `(DispositivoId, SesionSimulacionId, InstanteUtc) INCLUDE (PotenciaW, EnergiaKWh, Integrada)`. `telemetry.ReferenciaIntegracion(DispositivoId, SesionSimulacionId NULL, UltimoInstanteUtc, UltimaPotenciaW)` con índices únicos filtrados por contexto. `telemetry.AcumuladoHorario(DispositivoId, SesionSimulacionId NULL, HoraLocal datetime2(0), EnergiaKWh decimal(18,9), SegundosIntegrados decimal(12,3))` y `telemetry.AcumuladoDiario(... DiaLocal date, EnergiaKWh, SegundosIntegrados, ActualizadoUtc)`, ambos con índices únicos filtrados normal/sesión. Dispositivo agrega `UltimaRecepcionUtc datetime2 NULL`, `EstadoDesdeUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME()`. `simulation.SesionSimulacion` y `simulation.DispositivoSimulacion` con las columnas de XVI-A más `UltimaRecepcionUtc`, `EstadoSensor`, `UltimaLecturaUtc`, `UltimoTickConfirmado bigint`; índice único filtrado `(HogarId) WHERE Estado = 'activa'`. `devices.OperacionSensor` según XVI-A más `Intentos int`, `UltimoEnvioUtc`, `Payload nvarchar(max)`; índice `(Estado, CreadoUtc)`.
- SP `telemetry.PRC_MEDICION_REGISTRAR(@MensajeId,@HogarId,@DispositivoId,@SesionSimulacionId,@Revision,@PotenciaW,@InstanteUtc,@RecibidoUtc)` en una transacción: `sp_getapplock` exclusivo de transacción sobre `med:{dispositivo}:{sesion|normal}`; valida pertenencia, baja lógica, revisión ≤ revisión vigente del contexto y sesión activa con el dispositivo incluido; deduplica por `MensajeId`; integra contra la referencia (Δt en ms, `< 15000`), reparte en tramos por cada frontera de hora local que cruce y actualiza horario y diario (UPDATE; si no hay fila, INSERT); mueve la referencia solo si el instante es posterior; normal: actualiza `UltimaLecturaUtc` (no retrocede), `UltimaRecepcionUtc` y pasa `EstadoSensor` a `activo` (sesión: lo mismo en `DispositivoSimulacion`). Devuelve `Resultado` (`INSERTADA|DUPLICADA|RECHAZADA`), `Motivo`, `MedicionId`, `Integrada`, `ConsumoHoyKWh` (día local del instante), `CambioAActivo`. Una muestra fuera de orden se inserta con `Integrada = 0` y `audit.PRC_BITACORA_INSERT` evento `MEDICION_FUERA_DE_ORDEN`. Reemplaza el uso de `PRC_MEDICION_INSERT`.
- `TelemetryService`: los descartes (estructura, dispositivo, contexto, revisión) se registran en la bitácora con `Origen = 'mqtt'` y `Evento = 'MEDICION_DESCARTADA'`, detalle sin datos personales (CP-04).
- Pruebas (todas con SQL real, `IntegracionEnergiaTests`): `CP02_dos_muestras_1000W_separadas_5s_suman_0_001388889_kWh`; `CP03_reenvio_del_mismo_mensajeId_deja_una_fila_y_no_cambia_el_acumulado`; `CP04_potencia_negativa_y_dispositivo_de_otro_hogar_se_descartan_y_quedan_en_bitacora` (unitaria + SQL); `Hueco_de_15_s_no_suma_energia`; `Muestra_atrasada_se_guarda_sin_integrar_y_no_mueve_la_referencia`; `Intervalo_que_cruza_medianoche_local_se_reparte_entre_ambos_dias` (05:59:58Z→06:00:03Z, 1000 W: 2 s al día anterior, 3 s al nuevo); `Intervalo_que_cruza_la_hora_se_reparte_en_dos_tramos`; `Cien_muestras_en_paralelo_suman_lo_mismo_que_en_orden` (Review Focus 1); `Muestra_de_demostracion_no_toca_el_contexto_normal`; `Sesion_detenida_rechaza_muestras`; `Revision_futura_se_rechaza`.

### Task 2: Estado del sensor y desconexión (RF-11; CP-05)

**Archivos:** `0015_sps_estado_sensor.sql`; `backend/src/HomeEnergy.Modules/Telemetry/BusinessLogic/MonitorSensores.cs` (lógica), `backend/src/HomeEnergy.Api/Workers/MonitorSensoresWorker.cs`; `IConsumoNotifier.EstadoSensorCambiadoAsync`; pruebas `IntegrationTests/Telemetry/EstadoSensorTests.cs`, `UnitTests/Telemetry/MonitorSensoresTests.cs`.

**Interfaces — Produces:** evento SignalR `SensorStatusChanged {dispositivoId, estadoSensor, revision, contexto}`; SP `devices.PRC_SENSOR_MARCAR_DESCONECTADOS(@AhoraUtc, @UmbralSegundos)` → filas `(HogarId, DispositivoId, SesionSimulacionId, Revision)` que cambiaron.

- Un sensor `activo` pasa a `desconectado` cuando `@AhoraUtc − COALESCE(UltimaRecepcionUtc, EstadoDesdeUtc) ≥ 15 s` (reloj real, por contexto); `pendiente` y `error` no cambian por tiempo; la última lectura se conserva. Una muestra aceptada lo devuelve a `activo` (tarea 1) y emite `SensorStatusChanged` tras confirmar.
- El worker corre cada segundo con `TimeProvider`; los errores de SQL se registran y el ciclo sigue.
- Pruebas: `CP05_sensor_sin_muestras_20_s_queda_desconectado_con_su_ultima_lectura`, `Pendiente_no_se_marca_desconectado`, `Muestra_nueva_lo_devuelve_a_activo_y_emite_evento`, `Contexto_de_demostracion_no_cambia_el_estado_normal`.

### Task 3: Inventario dinámico en el backend (RF-07, RF-32, RNF-15; CP-14 a CP-16 lado backend)

**Archivos:** `0016_sps_operaciones_sensor.sql` (y `CREATE OR ALTER` de los SPs de alta/cambio/baja de 0007 para encolar la operación en la misma transacción); `backend/src/HomeEnergy.Integrations/Mqtt/MqttBus.cs` (reemplaza a `MqttTelemetryListener`: una conexión, varias suscripciones, publicación QoS 1 tras confirmar SQL), `Mqtt/Topics.cs`; `HomeEnergy.Modules/Devices/BusinessLogic/InventarioSensores.cs`; `HomeEnergy.Api/Workers/PublicadorOperacionesWorker.cs`; `DevicesController` (perfil); `contracts/mqtt/devices-config.v1.schema.json`, `devices-ack.v1.schema.json`, `devices-sync.v1.schema.json`, `simulator-status.v1.schema.json`; pruebas `IntegrationTests/Devices/OperacionesSensorTests.cs`, `IntegrationTests/Mqtt/MqttBusTests.cs`, `IntegrationTests/Api/PerfilApiTests.cs`.

**Interfaces — Produces:** mensaje `devices/config {schemaVersion, mensajeId, operacionId, hogarId, dispositivoId, revision, accion: upsert|delete, config: {potenciaBaseW, variacionPct, periodosUso, escenario, estadoConfirmado, bloqueadoPorLimite, protegido} | null, enviadoUtc}`; `devices/ack {…, operacionId, dispositivoId, revision, resultado: applied|ignored|error, error?}`; `sync/response {solicitudId, inventarioRevision, devices: [{hogarId, dispositivoId, revision, config}], activeSimulations: [...], enviadoUtc}`; `GET/PUT /api/v1/devices/{id}/profile {potenciaBaseW, variacionPct, periodosUso, escenario, revision}` (PUT con revisión vigente → 200 con nueva revisión; vieja → 409).

- Alta, cambio de perfil o datos, y baja incrementan `Revision` y encolan `OperacionSensor (pendiente)` en la misma transacción; `EstadoSensor = 'pendiente'` hasta el acuse.
- Worker: cada 5 s publica operaciones `pendiente|error` cuyo último envío tiene ≥ 5 s; marca `error` a los 30 s sin acuse válido (sigue reintentando). Acuse válido = mismo `operacionId` y `revision`; `applied`/`ignored` → `confirmada`, dispositivo `activo` con `EstadoDesdeUtc = ahora` (upsert) o fin de la operación (delete); un acuse tardío resuelve un `error`. Una operación supersedida por una revisión mayor se cierra como `reemplazada`.
- `sync/request` → instantánea autorizada de todos los dispositivos no eliminados con su revisión y config, y las sesiones activas con sus copias.
- Salud (`GET /admin/health`) pasa a leer `simulator/status` retenido: Python disponible y `instanciasActivas`.
- Pruebas: `Alta_encola_operacion_y_queda_pendiente`, `Acuse_de_revision_vieja_no_confirma`, `Sin_acuse_30_s_marca_error_y_acuse_tardio_lo_resuelve`, `Baja_publica_delete_y_rechaza_muestras_posteriores` (CP-15), `Sync_request_responde_inventario_sin_eliminados`, `PUT_profile_con_revision_vieja_409`, `PUT_profile_escenario_invalido_400`, `MqttBus_reconecta_y_resuscribe` (broker de prueba).

### Task 4: Simulador dinámico (RF-07, RF-08, RF-32, RNF-09, RNF-15; CP-14 a CP-16 lado Python)

**Archivos:** `simulator/src/home_energy_sim/{manager.py, instance.py, profile.py, bus.py, contracts.py, status.py, __main__.py, config.py}`; se elimina `skeleton.py` y sus pruebas; `simulator/tests/test_profile.py`, `test_manager.py`, `test_instance.py`, `test_contracts.py` (valida contra `contracts/mqtt/*.json`).

**Interfaces — Consumes:** contratos de la tarea 3. **Produces:** `SensorManager(bus, clock, rng_factory)` con `apply_config(msg) -> ack`, `reconcile(snapshot)`, `instances: dict[int, DeviceInstance]`; `potencia(perfil, instante_local, encendido, rng) -> Decimal`.

- Potencia: fuera de período 0 W; apagado confirmado (`estadoConfirmado = false`) 0 W; normal = base × (1 + U(−v, +v)); elevado = 2 × base × (1 + U(−v, +v)); desconectado no publica. Hora local de Costa Rica con `zoneinfo`.
- Una tarea por dispositivo en grilla de 5 s con reloj monotónico; aplica la nueva revisión en su siguiente ciclo; `delete` cancela y espera la tarea; una excepción de una instancia se registra y se reinicia solo esa instancia.
- Al conectar o reconectar publica `sync/request`; mientras espera la respuesta encola los `config` recibidos y los aplica después (las bajas prevalecen sobre altas obsoletas); reconcilia: agrega faltantes, actualiza revisiones distintas, elimina no vigentes.
- `simulator/status` cada 5 s reales, retenido, con LWT `offline`. El proceso sigue vivo sin dispositivos.
- Pruebas: `test_rangos_normal_elevado_y_cero_fuera_de_periodo`, `test_apagado_publica_cero`, `test_desconectado_no_publica`, `test_misma_revision_dos_veces_no_duplica_tarea` (CP-14), `test_revision_vieja_ignored`, `test_baja_cancela_solo_esa_tarea` (CP-15), `test_reconcilia_inventario_tras_reinicio` (CP-16), `test_eventos_durante_sync_se_aplican_despues`, `test_excepcion_de_una_instancia_no_detiene_las_demas`.

### Task 5: Consultas y tiempo real (RF-12 a RF-15, RF-28; CP-22)

**Archivos:** `0017_sps_consultas_consumo.sql`; módulo `backend/src/HomeEnergy.Modules/Energy/{BusinessLogic/EnergyService.cs, Repositories/ConsumoRepository.cs, Models/*}`; `HomeEnergy.Api/Modules/Energy/ConsumptionController.cs`; `EnergyHub` grupos `hogar:{id}:normal` y `hogar:{id}:sim:{uuid}`; pruebas `IntegrationTests/Api/ConsumptionApiTests.cs`, `IntegrationTests/Api/EnergyHubTests.cs` (ampliar).

**Interfaces — Produces:** `GET /consumption/current` → `{actualizadoUtc, totalPotenciaW, parcial, dispositivos: [{id, nombre, potenciaW|null, consumoHoyKWh, estadoSensor, estadoConfirmado, ultimaLecturaUtc}]}` (total solo con lecturas vigentes < 15 s; `parcial` si falta alguna); `GET /consumption/history?period=day|month&date=YYYY-MM-DD&deviceId?&sesionSimulacionId?` → `{periodo, desdeUtc, hastaUtc, energiaKWh, series: [{fecha, energiaKWh}], cobertura}` (día: 24 horas locales; mes: días locales; `cobertura` = segundos integrados ÷ segundos transcurridos del período, 0–1); `GET /consumption/comparison` (mismos filtros) → `{energiaTotalKWh, dispositivos: [{id, nombre, energiaKWh, porcentaje, archivado, sinLecturas}]}` descendente; con total 0 los porcentajes son 0 y `sinLecturas` distingue.

- Los dispositivos eliminados aparecen como `archivado` en períodos donde tienen energía; `sinLecturas` no participa en los porcentajes.
- `sesionSimulacionId` de otro hogar → 404; omitido → solo normal. `date` inválida o `period` desconocido → 400.
- Pruebas: `RF13_historial_diario_tiene_24_horas_y_suma_el_total`, `RF13_mensual_suma_los_dias`, `RF14_comparacion_descendente_con_porcentajes`, `RF28_sin_lecturas_fuera_de_porcentajes`, `Archivado_conserva_su_participacion`, `Sin_sesion_explicita_no_mezcla_demostracion`, `Sesion_ajena_404`, `CP22_dos_hogares_solo_reciben_sus_eventos`, `CP22_sesion_revocada_deja_de_recibir`.

### Task 6: Demostraciones aceleradas (RF-35, RNF-16; CP-19, CP-20 parcial)

**Archivos:** `0018_sps_simulaciones.sql`; `backend/src/HomeEnergy.Modules/Simulation/*`; `HomeEnergy.Api/Modules/Simulation/SimulationsController.cs`; manejo de `simulations/ack` y `simulations/tick-ack` en `MqttBus`; `simulator/src/home_energy_sim/{virtual_clock.py, demo.py}`; `contracts/mqtt/simulations-*.v1.schema.json`; pruebas `IntegrationTests/Simulation/*`, `simulator/tests/test_demo.py`.

**Interfaces — Produces:** `POST /simulations {deviceIds (1–6, del hogar, no eliminados), velocidad ∈ {1,60,360,1440}, inicioVirtualUtc}` → 202 `{id, estado: 'iniciando', …}`; otra activa → 409; `GET /simulations/active`, `GET /simulations/{id}` → `{id, estado, velocidadSolicitada, velocidadEfectiva, instanteVirtualUtc, instanteRealUtc, dispositivos}`; `POST /simulations/{id}/stop` → 200; `DELETE /simulations/{id}` (cerrada) → 204 borra sus mediciones, acumulados y copias. MQTT `simulations/config {operacionId, sesionSimulacionId, hogarId, accion: start|stop|avance, velocidad, inicioVirtualUtc, deviceSnapshots, revision, tickConfirmado?}`; `tick-ack {sesionSimulacionId, tick, instanteVirtualUtc, estado, comandosPendientes, muestras}`.

- Contrapresión (hallazgo H-020): Python declara en cada `tick-ack` cuántas muestras publicó en ese paso; el backend confirma el paso cuando integró esa cantidad del contexto y publica `accion = 'avance'` con `tickConfirmado`; Python no genera más de 12 pasos por delante del último confirmado. `velocidadEfectiva` = Δvirtual ÷ Δreal medido en una ventana de 10 s.
- La copia de configuración (`DispositivoSimulacion`) no altera el dispositivo base. Detener: `cerrada`, se publican `stop`, las muestras posteriores se rechazan (tarea 1). Al reiniciar Python, `sync/response` incluye las sesiones activas; una sesión cuyo simulador no responde en 30 s se marca `interrumpida` (sin rellenar muestras).
- SignalR: `SimulationStatusChanged` y resúmenes `ConsumptionUpdated` de la sesión agrupados como máximo cada 5 s reales por sesión, solo al grupo de la sesión.
- Pruebas: `CP19_un_kW_3600_s_virtuales_da_1_kWh_en_las_cuatro_velocidades` (721 muestras por velocidad con `RecibidoUtc` según la velocidad; tolerancia 0,000001), `test_cp19_generador_produce_721_muestras_a_5_s_virtuales` (pytest con reloj falso en las cuatro velocidades), `CP20_parcial_sesion_no_altera_normal_ni_otro_hogar_y_cierre_rechaza_lecturas`, `Segunda_sesion_activa_409`, `Mas_de_seis_dispositivos_400`, `Credito_limita_pasos_adelantados` (pytest), `Avance_se_publica_al_completar_el_paso`.

### Task 7: PWA de consumo, simulación y sin conexión (RF-12 a RF-15, RF-26, RF-27, RF-28, RF-35, RNF-01, RNF-04)

**Archivos:** `frontend/src/app/core/api/consumo.api.ts`, `simulaciones.api.ts`; `core/realtime/*` (eventos nuevos, contexto, reconexión con resumen REST primero); `core/offline/cache-lectura.service.ts` (copia por `usuarioId`, borrada al cerrar sesión o cambiar de cuenta); `features/inicio` (tarjetas de potencia, energía de hoy, sensores activos/desconectados; gráfico del día; lista por consumo), `features/consumo` (día/mes, barras SVG accesibles con resumen textual, total, comparación con archivados y sin lecturas), `features/dispositivos/detalle` (perfil, escenario, estado de aprovisionamiento), `features/simulacion` (iniciar/detener, banda persistente «Simulación acelerada» con velocidades y fecha virtual); `ngsw-config.json`; `app.routes.ts` (`/consumption`, `/simulation`).

- Sin conexión: muestra la copia de la cuenta activa con «Información guardada · última actualización …», no permite editar ni controlar; al reconectar consulta REST y sustituye la copia solo con respuesta válida; si falla, la marca desactualizada (RF-27).
- Specs: `cache-lectura` (aislamiento por cuenta, borrado al salir), realtime (resumen REST antes de aplicar eventos tras reconectar; secuencia evita retrocesos), consumo (porcentajes y sin lecturas), simulación (banda y 409), inicio (tarjetas y desconectado sin 0 W).

### Task 8: Punta a punta, rendimiento y documentación (CP-05, CP-11, CP-12, CP-14–16, CP-22; RNF-07, RNF-14)

**Archivos:** `tests/e2e/incremento2.spec.ts`; `tests/load/cp12.jmx` y `database/tools/cp12_carga.sql` (3 110 400 muestras: 6 dispositivos × 30 días cada 5 s, con acumulados); `tests/load/README.md` con resultados; `docs/trazabilidad.md`, `docs/hallazgos-del-paper.md`, `docs/procedimientos/rnf14-fiabilidad-24h.md`, `README.md`.

- E2E con el simulador real: alta de equipo → sensor activo y consumo en vivo; escenario desconectado → «Desconectado» con la última lectura (CP-05); `context.setOffline` muestra la copia guardada y al volver la sustituye (CP-11); demostración a 1440× visible con la banda y sin mezclar el inicio normal.
- CP-12: cargar los datos, 5 hilos × 100 consultas diarias y mensuales; registrar p95 (meta ≤ 3 s). Si JMeter no está instalado, se instala o se documenta el procedimiento y se mide con un cliente equivalente, dejándolo como ruling.
- RNF-14 (24 h) queda como procedimiento documentado y script de medición; no se ejecuta en este incremento (ruling).
