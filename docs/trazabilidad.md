# Matriz de trazabilidad (código)

Relaciona cada requerimiento del paper (Tablas XIII y XIV) con sus historias (HU), casos de uso (CU), casos de
prueba (CP, Tabla XVII) y las pruebas automatizadas que lo verifican en este repositorio.

**Estado:** `pendiente` · `parcial` (cubierto en parte por una fase) · `cubierto`

| Req. | HU / CU | CP | Prueba(s) en el repositorio | Fase | Estado |
|------|---------|----|-----------------------------|------|--------|
| RF-08 | HU-03 / CU-03 | — | `simulator/tests/test_messages.py`, `simulator/tests/test_skeleton_loop.py` | 0 | parcial |
| RF-09 | HU-03 / CU-03 | CP-03, CP-04 | `backend/tests/HomeEnergy.UnitTests/Telemetry/TelemetryServiceTests.cs` | 0 | parcial |
| RF-10 | HU-03, HU-04 / CU-03, CU-04 | CP-02 | `backend/tests/HomeEnergy.IntegrationTests/Telemetry/*` (persistencia; la energía va en la fase 2) | 0 | parcial |
| RF-15 | HU-04 / CU-04 | CP-22 | `tests/e2e/skeleton.spec.ts` (sin autenticación, H-010) | 0 | parcial |
| RNF-01 | — / CU-03, CU-04 | — | `tests/e2e/skeleton.spec.ts` | 0 | parcial |
| RNF-05 | — / CU-03 | CP-24 | `docker-compose.dev.yml`, `infrastructure/scripts/verify-dev-infra.sh` | 0 | parcial |
| RNF-08 | — / CU-07 | CP-03 | `MedicionRepositoryTests` (duplicado y concurrencia) | 0 | parcial |
| RNF-09 | — / CU-03 | CP-16 | `MqttTelemetryListenerTests` (reconexión cada 5 s) | 0 | parcial |
