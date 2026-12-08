# Matriz de trazabilidad (código)

Relaciona cada requerimiento del paper (Tablas XIII y XIV) con sus historias (HU), casos de uso (CU), casos de
prueba (CP, Tabla XVII) y las pruebas automatizadas que lo verifican en este repositorio.

**Estado:** `pendiente` · `parcial` (cubierto en parte por una fase) · `cubierto`

| Req. | HU / CU | CP | Prueba(s) en el repositorio | Fase | Estado |
|------|---------|----|-----------------------------|------|--------|
| RF-08 | HU-03 / CU-03 | — | `simulator/tests/test_messages.py`, `simulator/tests/test_skeleton_loop.py`, `simulator/tests/test_contract.py` | 0 | parcial |
| RF-09 | HU-03 / CU-03 | CP-03, CP-04 | `TelemetryServiceTests`, `MedicionMensajeContractTests`, `TelemetryTopicTests`, `MqttTelemetryListenerTests` | 0 | parcial |
| RF-10 | HU-03, HU-04 / CU-03, CU-04 | CP-02 | `StoredProceduresTelemetriaTests`, `MedicionRepositoryTests`, `ApiHostTests` (persistencia; la energía va en la fase 2) | 0 | parcial |
| RF-15 | HU-04 / CU-04 | CP-22 | `ApiHostTests.Medicion_publicada_por_MQTT_se_guarda_y_llega_por_SignalR_ConsumptionUpdated`, `EnergyHubTests` (hub autenticado, CP-22 por hogar), `inicio.component.spec.ts`, `consumo-realtime.service.spec.ts`, `tests/e2e/skeleton.spec.ts` | 0–1 | parcial |
| RNF-01 | — / CU-03, CU-04 | — | `tests/e2e/skeleton.spec.ts` (la interfaz cambia en el siguiente ciclo de 5 s) | 0 | parcial |
| RNF-05 | — / CU-03 | CP-24 | `docker-compose.dev.yml`, `infrastructure/scripts/verify-dev-infra.sh`, `MqttCertificateValidatorTests` | 0 | parcial |
| RNF-08 | — / CU-07 | CP-03 | `StoredProceduresTelemetriaTests`, `MedicionRepositoryTests` (duplicado y concurrencia), `SqlMigratorTests` | 0 | parcial |
| RNF-09 | — / CU-03 | CP-16 | `MqttTelemetryListenerTests` (reconexión cada 5 s, reintento ante error transitorio) | 0 | parcial |
| RF-01 | HU-01 / CU-01 | CP-01 | `AuthApiTests.CP01_registro_…`, `Registro_sin_aceptar_el_aviso_…`, `Registro_con_correo_existente_…_409`, `IdentityStoredProceduresTests`, `registro.component.spec.ts`, `tests/e2e/incremento1.spec.ts` | 1 | cubierto |
| RF-02 | HU-01 / CU-02 | CP-01 | `AuthApiTests` (login, cookie de refresco, rotación, bloqueo tras 5 fallos, inactividad de 30 min, logout), `AccountServiceTests`, `auth.service.spec.ts`, `auth.interceptor.spec.ts`, `guards.spec.ts`, `login.component.spec.ts`, E2E (sesión al recargar) | 1 | cubierto |
| RF-03 | HU-01 / CU-02 | — | `AuthApiTests.Recuperacion_responde_igual_…`, `Token_de_recuperacion_vencido_se_rechaza` | 1 | cubierto |
| RF-04 | HU-02 / CU-01 | CP-01 | `DevicesApiTests.Hogar_y_catalogo_activo_salen_de_la_identidad_del_token`, `CP01_registro_…` (hogar creado con la cuenta) | 1 | cubierto |
| RF-05 | HU-02 / CU-03 | — | `DevicesApiTests.Alta_…`, `DevicesStoredProceduresTests`, `dispositivo-form.component.spec.ts`, E2E (alta y lista) | 1 | cubierto |
| RF-06 | HU-02 / CU-03 | — | `DevicesApiTests.Edicion_con_revision_vieja_devuelve_409_…`, `Baja_logica_devuelve_204_…`, `dispositivo-form.component.spec.ts` (detalle) | 1 | cubierto |
| RF-07 | HU-02 / CU-03 | — | `PeriodosUsoTests`, `DevicesApiTests.Alta_con_perfil_propio_para_un_tipo_personalizado` (escenarios en el incremento 2) | 1 | parcial |
| RF-12 | HU-04 / CU-04 | — | `inicio.component.spec.ts` (potencia por equipo y del hogar, sin 0 W para equipos sin lectura) | 1 | parcial |
| RF-29 | HU-01 / CU-17 | — | `AuthApiTests.Eliminar_cuenta_exige_la_contrasena_y_borra_todo` | 1 | cubierto |
| RF-30 | HU-01 / CU-01 | CP-01 | `AuthApiTests.Registro_sin_aceptar_el_aviso_…`, `registro.component.spec.ts` | 1 | cubierto |
| RF-33 | — / CU-20 | CP-17 | `AdminApiTests.CP17_…` | 1 | cubierto |
| RF-34 | — / CU-21 | CP-18 | `AdminApiTests.CP18_…`, `Lista_de_usuarios_paginada_…`, `Salud_administrativa_…`, `AdminStoredProceduresTests`, `EnergyHubTests.CP18_deshabilitar_la_cuenta_cierra_su_conexion_del_hub`, E2E (administrador) | 1 | cubierto |
| RNF-02 | — / CU-21 | CP-10, CP-22 | `DevicesApiTests.CP10_cuenta_B_no_ve_ni_modifica_…`, `AdminApiTests.CP18_usuario_de_hogar_recibe_403_…`, `EnergyHubTests.CP22_…`, E2E (aislamiento) | 1 | cubierto |
| RNF-06 | — / CU-02 | CP-10 | `Argon2idPasswordHasherTests`, `AuthApiTests.Token_con_rol_o_hogar_distintos_…`, `El_backend_no_arranca_con_la_clave_JWT_de_ejemplo` | 1 | cubierto |
| RNF-11 | — | — | Componentes con etiquetas, errores junto al campo y foco visible (`login`, `registro`, `dispositivo-form` specs); la prueba con personas usuarias es manual | 1 | parcial |
| RNF-13 | — / CU-21 | CP-18 | `AdminStoredProceduresTests.Bitacora_…`, `AuthApiTests.Recuperacion_responde_igual_…` (el token de recuperación no aparece en la bitácora), `PRC_CUENTA_ELIMINAR` (limpia el detalle de la cuenta eliminada) | 1 | cubierto |
