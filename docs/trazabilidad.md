# Matriz de trazabilidad (código)

Relaciona cada requerimiento del paper (Tablas XIII y XIV) con sus historias (HU), casos de uso (CU), casos de
prueba (CP, Tabla XVII) y las pruebas automatizadas que lo verifican en este repositorio.

**Estado:** `pendiente` · `parcial` (cubierto en parte por una fase) · `cubierto`

| Req. | HU / CU | CP | Prueba(s) en el repositorio | Fase | Estado |
|------|---------|----|-----------------------------|------|--------|
| RF-01 | HU-01 / CU-01 | CP-01 | `AuthApiTests.CP01_registro_…`, `Registro_sin_aceptar_el_aviso_…`, `Registro_con_correo_existente_…_409`, `IdentityStoredProceduresTests`, `registro.component.spec.ts`, `tests/e2e/incremento1.spec.ts` | 1 | cubierto |
| RF-02 | HU-01 / CU-02 | CP-01 | `AuthApiTests` (login, cookie de refresco, rotación, bloqueo tras 5 fallos, inactividad de 30 min, logout), `AccountServiceTests`, `auth.service.spec.ts`, `auth.interceptor.spec.ts`, `guards.spec.ts`, `login.component.spec.ts`, E2E (sesión al recargar) | 1 | cubierto |
| RF-03 | HU-01 / CU-02 | — | `AuthApiTests.Recuperacion_responde_igual_…`, `Token_de_recuperacion_vencido_se_rechaza` | 1 | cubierto |
| RF-04 | HU-02 / CU-01 | CP-01 | `DevicesApiTests.Hogar_y_catalogo_activo_salen_de_la_identidad_del_token`, `CP01_registro_…` (hogar creado con la cuenta) | 1 | cubierto |
| RF-05 | HU-02 / CU-03 | — | `DevicesApiTests.Alta_…`, `DevicesStoredProceduresTests`, `dispositivo-form.component.spec.ts`, E2E (alta y lista) | 1 | cubierto |
| RF-06 | HU-02 / CU-03 | — | `DevicesApiTests.Edicion_con_revision_vieja_devuelve_409_…`, `Baja_logica_devuelve_204_…`, `dispositivo-form.component.spec.ts` (detalle) | 1 | cubierto |
| RF-07 | HU-02 / CU-02 | CP-16 | `PeriodosUsoTests`, `PerfilApiTests` (perfil y escenario con revisión), `OperacionesSensorTests.PRC_PERFIL_UPDATE_…`, `test_profile.py` (normal ±10 %, elevado ×2, desconectado sin muestras, fuera de período 0 W), `escenario.component.spec.ts`, `tests/e2e/incremento2.spec.ts` (escenario desconectado desde la PWA) | 1–2 | cubierto |
| RF-08 | HU-03 / CU-03 | CP-14 | `test_instance.py` (publica cada 5 s con la revisión aplicada, sin ráfagas tras una pausa), `test_contracts.py`, `test_bus.py`, `ContratosSimuladorTests` | 0–2 | cubierto |
| RF-09 | HU-03 / CU-03 | CP-03, CP-04 | `TelemetryServiceTests`, `IntegracionEnergiaTests.CP03_…`, `CP04_…`, `Dispositivo_eliminado_o_inexistente_se_rechaza`, `Revision_futura_se_rechaza_…`, `MqttBusTests` | 0–2 | cubierto |
| RF-10 | HU-03, HU-04 / CU-03, CU-04 | CP-02 | `IntegracionEnergiaTests` (CP-02 0,001388889 kWh, hueco de 15 s sin energía, muestras atrasadas, cruce de hora y de medianoche local, 100 muestras en paralelo), `StoredProceduresTelemetriaTests`, `MedicionRepositoryTests` | 0–2 | cubierto |
| RF-11 | HU-13 / CU-13 | CP-05 | `EstadoSensorTests.CP05_sensor_sin_muestras_20_s_queda_desconectado_con_su_ultima_lectura`, `MonitorSensoresTests`, `inicio.component.spec.ts` («Desconectado», nunca 0 W), `tests/e2e/incremento2.spec.ts` (CP-05 con el simulador real) | 2 | cubierto |
| RF-12 | HU-04 / CU-04 | — | `ConsumptionApiTests.RF12_…` (solo lecturas vigentes, resumen parcial), `inicio.component.spec.ts`, `tests/e2e/incremento2.spec.ts` (potencia en vivo) | 1–2 | cubierto |
| RF-13 | HU-04 / CU-04 | — | `ConsumptionApiTests.RF13_historial_diario_tiene_24_horas_…`, `RF13_mensual_suma_los_dias_…`, `Cobertura_de_una_demostracion_usa_el_tiempo_virtual_transcurrido`, `consumo.component.spec.ts`, `serie.ts` (resumen textual del gráfico) | 2 | cubierto |
| RF-14 | HU-05 / CU-05 | — | `ConsumptionApiTests.RF14_comparacion_descendente_con_porcentajes`, `Archivado_conserva_su_participacion`, `consumo.component.spec.ts` | 2 | cubierto |
| RF-15 | HU-04 / CU-04 | CP-22 | `ApiHostTests.Medicion_publicada_por_MQTT_se_guarda_y_llega_por_SignalR_ConsumptionUpdated`, `EnergyHubTests` (CP-22 por hogar y por sesión de demostración), `consumo-realtime.service.spec.ts` (resincronización REST al reconectar), `inicio.component.spec.ts`, E2E | 0–2 | cubierto |
| RF-26 | HU-12 / CU-12 | CP-11 | `cache-lectura.service.spec.ts` (copia por cuenta, borrada al cerrar sesión), `consumo.component.spec.ts`, `inicio.component.spec.ts`, `shell.component.spec.ts` (aviso sin conexión), `tests/e2e/incremento2.spec.ts` (CP-11 con `setOffline`) | 2 | cubierto |
| RF-27 | HU-16 / CU-16 | CP-11 | `cache-lectura.service.spec.ts` (solo una respuesta válida sustituye la copia; una respuesta tardía de otra cuenta se descarta), `consumo.component.spec.ts` (vuelve a consultar al reconectar), E2E CP-11 | 2 | cubierto |
| RF-28 | HU-05 / CU-05 | — | `ConsumptionApiTests.RF28_sin_lecturas_fuera_de_porcentajes`, `Total_cero_con_lecturas_…`, `consumo.component.spec.ts` (sin 0 % para equipos sin lecturas) | 2 | cubierto |
| RF-29 | HU-01 / CU-17 | — | `AuthApiTests.Eliminar_cuenta_exige_la_contrasena_y_borra_todo` | 1 | cubierto |
| RF-30 | HU-01 / CU-01 | CP-01 | `AuthApiTests.Registro_sin_aceptar_el_aviso_…`, `registro.component.spec.ts` | 1 | cubierto |
| RF-32 | HU-19 / CU-19 | CP-14, CP-15, CP-16 | `OperacionesSensorTests`, `InventarioSensoresTests`, `PerfilApiTests`, `test_manager.py` (sin tareas duplicadas, revisión vieja ignorada, baja de una sola tarea, reconciliación tras reinicio), `tests/e2e/incremento2.spec.ts` (CP-16 reinicio del broker) | 2 | cubierto |
| RF-33 | — / CU-20 | CP-17 | `AdminApiTests.CP17_…` | 1 | cubierto |
| RF-34 | — / CU-21 | CP-18 | `AdminApiTests.CP18_…`, `Lista_de_usuarios_paginada_…`, `Salud_administrativa_…`, `AdminStoredProceduresTests`, `EnergyHubTests.CP18_deshabilitar_la_cuenta_cierra_su_conexion_del_hub`, E2E (administrador) | 1 | cubierto |
| RF-35 | HU-22 / CU-22 | CP-19, CP-20 | `SimulacionesSqlTests` (CP-19 en las cuatro velocidades, crédito por pasos, cierre y descarte), `SimulationsApiTests.CP20_parcial_…`, `CoordinadorSimulacionesTests`, `test_demo.py`, `simulacion.component.spec.ts`, `simulacion-activa.service.spec.ts`, E2E (1440× sin mezclar el consumo normal) | 2 | parcial (CP-20: falta comparar alertas, horarios y bloqueos del incremento 3) |
| RNF-01 | — / CU-03, CU-04 | — | `tests/e2e/skeleton.spec.ts`, `tests/e2e/incremento2.spec.ts` (la potencia aparece sin recargar), `consumo-realtime.service.spec.ts` | 0–2 | cubierto |
| RNF-02 | — / CU-21 | CP-10, CP-22 | `DevicesApiTests.CP10_cuenta_B_no_ve_ni_modifica_…`, `AdminApiTests.CP18_usuario_de_hogar_recibe_403_…`, `EnergyHubTests.CP22_…`, E2E (aislamiento) | 1 | cubierto |
| RNF-04 | — / CU-12 | CP-11 | `cache-lectura.service.spec.ts`, `consumo.component.spec.ts` («Información guardada · última actualización …»), `shell.component.spec.ts`, E2E CP-11 | 2 | cubierto |
| RNF-05 | — / CU-03 | CP-24 | `docker-compose.dev.yml`, `infrastructure/scripts/verify-dev-infra.sh`, `MqttCertificateValidatorTests` | 0 | parcial |
| RNF-06 | — / CU-02 | CP-10 | `Argon2idPasswordHasherTests`, `AuthApiTests.Token_con_rol_o_hogar_distintos_…`, `El_backend_no_arranca_con_la_clave_JWT_de_ejemplo` | 1 | cubierto |
| RNF-07 | — / CU-04, CU-05 | CP-12 | `tests/load/cp12.mjs` (p95 = 8 ms con cinco sesiones y 3 110 400 muestras; ver `tests/load/README.md`), `tests/load/cp12.jmx`; la parte de alertas (CP-13) es del incremento 3 | 2 | parcial |
| RNF-08 | — / CU-07 | CP-03 | `StoredProceduresTelemetriaTests`, `MedicionRepositoryTests` (duplicado y concurrencia), `SqlMigratorTests` | 0 | parcial |
| RNF-09 | — / CU-03 | CP-16 | `MqttBusTests` (reintento cada 5 s, reconexión y nueva suscripción), `test_manager.py` (sync reintentada cada 5 s), `tests/e2e/incremento2.spec.ts` (reinicio del broker y nuevas lecturas) | 0–2 | cubierto |
| RNF-11 | — | — | Componentes con etiquetas, errores junto al campo y foco visible (`login`, `registro`, `dispositivo-form` specs); la prueba con personas usuarias es manual | 1 | parcial |
| RNF-13 | — / CU-21 | CP-18 | `AdminStoredProceduresTests.Bitacora_…`, `AuthApiTests.Recuperacion_responde_igual_…` (el token de recuperación no aparece en la bitácora), `PRC_CUENTA_ELIMINAR` (limpia el detalle de la cuenta eliminada) | 1 | cubierto |
| RNF-14 | — / CU-03 | — | Procedimiento [`docs/procedimientos/rnf14-fiabilidad-24h.md`](procedimientos/rnf14-fiabilidad-24h.md) y `database/tools/rnf14_fiabilidad.sql`; la ejecución de 24 h queda para v1.0 | 2 | parcial |
| RNF-15 | HU-19 / CU-19 | CP-14 a CP-16 | `test_manager.py` (`test_misma_revision_dos_veces_no_duplica_tarea`, `test_reconcilia_inventario_tras_reinicio`, `test_excepcion_de_una_instancia_no_detiene_las_demas`), `OperacionesSensorTests` (reenvío 5 s, error a 30 s) | 2 | cubierto |
| RNF-16 | HU-22 / CU-22 | CP-19, CP-20 | `SimulacionesSqlTests.CP19_un_kW_3600_s_virtuales_da_1_kWh_en_las_cuatro_velocidades`, `test_demo.py` (`test_cp19_generador_…`), `IntegracionEnergiaTests.Muestra_de_demostracion_no_toca_el_contexto_normal`, `SimulationsApiTests.CP20_parcial_…`, `EstadoSensorTests.Contexto_de_demostracion_…` | 2 | parcial (CP-20 completo en el incremento 3) |
