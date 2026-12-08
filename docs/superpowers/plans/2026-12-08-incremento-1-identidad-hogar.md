# Incremento 1 — Identidad y hogar (v0.1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** cuentas con hogar atómico, sesiones JWT revocables, recuperación de acceso, gestión de dispositivos del hogar, catálogo y supervisión administrativa, con aislamiento estricto entre hogares (RF-01 a RF-06, RF-29, RF-30, RF-33, RF-34; RNF-02, RNF-06, RNF-10; CP-01, CP-10, CP-17, CP-18).

**Architecture:** módulos `Identity`, `Households`, `Devices`, `Admin` y `Audit` del monolito modular (controladores → BusinessLogic → repositorios Dapper → SPs). ASP.NET Core Identity con almacenes Dapper y hasher Argon2id (libsodium); JWT de 15 min validado en cada solicitud contra `identity.Sesion`. La PWA pasa a Tailwind y agrega cuenta, equipos, ajustes y administración.

**Tech Stack:** .NET 10, Dapper, SQL Server, Sodium.Core (Argon2id), Microsoft.AspNetCore.Authentication.JwtBearer, SignalR; Angular 21 + Tailwind CSS 4 + @angular/cdk; Playwright.

**Spec:** `docs/superpowers/specs/2026-12-07-sistema-iot-monorepo-design.md` (§5 fase 1) y el paper, secciones XI (RF), XII (RNF), XIV-B (CU-01, 02, 14, 15, 17, 20, 21), XVI-A (diccionario de extensiones), XVI-F-1/2/3/6/7 (contratos REST y SignalR), XVI-H (interfaz) y Tabla XVII (CP-01, CP-10, CP-17, CP-18).

## Global Constraints

- Acceso a datos solo con SPs `esquema.PRC_<ENTIDAD>_<ACCION>` (H-001, H-008); cada cambio de esquema o SP es un script nuevo de `database/migrations`.
- API bajo `/api/v1`, JSON camelCase, Problem Details (`status,title,detail,traceId,errors`) sin secretos ni SQL; 200/201/202/204/400/401/403/404/409/503 según XVI-F-1. Paginación `{items,total,page,pageSize}`, page ≥ 1, pageSize 1–100 (20 por defecto).
- El hogar se obtiene de la identidad del token, nunca de un parámetro del cliente. Política por defecto: autenticado; las rutas `/admin/*` exigen rol `Administrador`; las de hogar exigen `UsuarioHogar`. Un recurso de otro hogar responde 404.
- Registro: nombre 1–100, correo válido ≤ 254 y único sin distinguir mayúsculas, contraseña 12–128, `aceptaPrivacidad = true`; cuenta + hogar + aceptación en una sola transacción (RNF-10).
- Argon2id con al menos 19 MiB, 2 iteraciones, 1 hilo (RNF-06). 5 fallos consecutivos → bloqueo de 15 min, aplicado atómicamente en SP. Sesión: inactividad 30 min, evaluada con el reloj de SQL Server; `/auth/refresh` y las solicitudes marcadas `X-Background: 1` no cuentan como actividad; SignalR tampoco.
- Recuperación: token aleatorio de 32 bytes, guardado solo como SHA-256, 15 min, un solo uso; respuesta de `/auth/recovery` siempre genérica; entrega por `IEmailSender` → `.mailbox/` en Development (H-002). El token nunca en respuestas ni bitácora.
- Bitácora (RNF-13): intentos de acceso, registro, recuperación, eliminaciones y operaciones administrativas, con `Evento`, `Origen` e instante UTC, sin correo ni contraseña.
- Tipos protegidos (RF-25/RF-33): Refrigeradora, Equipo médico, Módem/router, Alarma/cámaras; su protección no se puede desactivar.
- PWA: Tailwind (decisión de la persona usuaria, H-012), español, Mobile First, formato es-CR, áreas táctiles ≥ 44 px, foco visible, errores junto al campo, estados de carga/vacío/error explícitos.

## Review Focus

1. Un token de una sesión revocada (logout, cuenta deshabilitada o eliminada) sigue funcionando en REST o en SignalR → debe recibir 401 de inmediato y la conexión del hub debe cerrarse.
2. Registro concurrente con el mismo correo en distinta capitalización → una sola cuenta; el segundo recibe 409.
3. Intentos de login concurrentes contra la misma cuenta → el bloqueo se aplica exactamente al quinto fallo consecutivo.
4. Un dispositivo de otro hogar por ID (GET/PUT/DELETE) → 404 sin datos; el administrador no ve dispositivos ni consumos.
5. `PUT /devices/{id}` con una revisión vieja → 409, sin sobrescribir.

---

### Task 1 (Tarea): Esquema de identidad, catálogo y dispositivos

**Archivos:** `database/migrations/0004_identidad_sesiones_bitacora.sql`, `0005_catalogo_tipos_y_dispositivos.sql`, `0006_sps_identidad.sql`, `0007_sps_hogar_dispositivos_catalogo.sql`, `0008_sps_admin_bitacora.sql`; pruebas `backend/tests/HomeEnergy.IntegrationTests/Identity/*`, `.../Devices/*`.

- Usuario agrega `Rol nvarchar(20)` (CK UsuarioHogar/Administrador), `Activo bit`, `CorreoNormalizado` (calculada persistida `UPPER(Correo)`, UQ); se elimina `UQ_Usuario_Correo`. Hogar: un hogar por usuario; el administrador no tiene hogar.
- `identity.Sesion(SesionId, UsuarioId FK, CreadaUtc, UltimaActividadUtc, ExpiraUtc, RevocadaUtc NULL, HashRefresh varbinary(32))`, `identity.TokenRecuperacion(TokenId, UsuarioId FK, HashToken varbinary(32) UQ, ExpiraUtc, UsadoUtc NULL)`, `audit.Bitacora(BitacoraId, UsuarioId NULL FK ON DELETE SET NULL, Evento, Origen, Detalle NULL, InstanteUtc)`.
- `devices.TipoDispositivo` con los 11 tipos iniciales (Tabla I + computadora, equipo médico, módem/router, alarma/cámaras, personalizado); la Tabla I trae potencia, periodos, límite sugerido y fuente; los cuatro protegidos con `Protegido = 1` y `CK` que impide `Protegido = 0` para ellos (trigger o SP). Dispositivo agrega `TipoId FK`, `ControlRemotoHabilitado`, `EstadoConfirmado`, `Revision`, `EstadoSensor`, `UltimaLecturaUtc`; `devices.PerfilSimulacion` (uno por dispositivo, `VariacionPct`, `Escenario`); `alerts.LimiteDiario` (uno por dispositivo).
- SPs con pruebas Testcontainers: registro atómico (`PRC_CUENTA_REGISTRAR` con prueba de fallo forzado del hogar → sin cuenta, CP-01), login/bloqueo atómico, sesiones (crear, validar+tocar actividad, refrescar con rotación comparada, revocar, revocar todas), tokens, eliminación de cuenta en cascada (RF-29), dispositivos (alta copia el perfil del tipo, edición con revisión → conflicto, baja lógica), catálogo (alta, edición, estado, protección), admin (usuarios paginados, estado, bitácora paginada), bitácora.

### Task 2 (Tarea): Identidad en el backend

- `Argon2idPasswordHasher : IPasswordHasher<UsuarioIdentity>` (Sodium.Core, 19 MiB/2 iter); `DapperUserStore`/`DapperRoleStore`; `AccountService` (registrar, login con verificación ficticia para correos inexistentes, refresh, logout, recuperación, reset, eliminar cuenta); `JwtTokenService`; `SessionValidator` en `JwtBearerEvents.OnTokenValidated`; `IEmailSender` → `FileMailboxEmailSender`; `AdminBootstrapper` (crea el administrador desde `Admin:Correo`/`Admin:Contrasena` si no existe); `DevDemoAccount` (Development: contraseña del usuario demo desde `Seed:DemoPassword`).
- Endpoints XVI-F-2: `POST /auth/register|login|refresh|logout|recovery|reset`, `GET /me`, `DELETE /me`. Problem Details global.
- Pruebas: unitarias del hasher (parámetros en la cadena PHC, verificación), del servicio con fakes; integración con `WebApplicationFactory`: CP-01, login/logout/refresh, bloqueo al quinto fallo (incluido concurrente), inactividad con `FakeTimeProvider`/reloj SQL, recuperación con token válido, vencido y reutilizado.

### Task 3 (Tarea): Hogar, dispositivos y catálogo para el hogar

- `GET /household`, `GET /device-types` (activos), `GET/POST /devices`, `GET/PUT/DELETE /devices/{id}` con el DTO de XVI-F-3 (`perfil` copiado del tipo; `limite` null hasta el incremento 3; `estadoSensor` `pendiente` hasta el incremento 2).
- Telemetría: el contexto del dispositivo considera `EliminadoUtc` (ya) y actualiza `UltimaLecturaUtc`.
- Pruebas: CP-10 (cuenta B sobre dispositivo de A → 404 en GET/PUT/DELETE; lista sin datos de A), revisión vieja → 409, validaciones 400, tipo inactivo → 400.

### Task 4 (Tarea): Administración y SignalR autenticado

- `GET /admin/users`, `PATCH /admin/users/{id}/status` (revoca sesiones y cierra conexiones), `GET/POST /admin/device-types`, `PUT /admin/device-types/{id}`, `PATCH /admin/device-types/{id}/status`, `GET /admin/health` (backend, SQL, broker, simulador desconocido hasta el incremento 2), `GET /admin/logs` paginado.
- Hub: `[Authorize(Roles=UsuarioHogar)]`, token por `access_token` solo en `/hubs/energy`, grupo `hogar:{hogarId}:normal` desde el token, `IHubFilter` que revalida la sesión, registro conexión→sesión para cerrar al revocar, barrido de inactividad. Se elimina H-010.
- Pruebas: CP-17 (crear tipo, registrar dispositivo, editar tipo sin cambiar el perfil del dispositivo, desactivar → no se ofrece, desproteger protegido → 400), CP-18 (UsuarioHogar en `/admin` → 403; admin en `/devices` → 403; deshabilitar usuario con sesión → REST 401 y hub cerrado; auditoría registrada), CP-22 parcial (dos hogares por SignalR solo reciben lo suyo).

### Task 5 (Tarea): PWA con Tailwind, cuenta y equipos

- Quitar Angular Material; Tailwind 4; shell con navegación inferior (móvil) y lateral (escritorio) según rol; `AuthService` (token en memoria, refresh por cookie, `X-Background`), interceptor, guards; páginas `/login`, `/register` (aviso de privacidad), `/recover`, `/reset`, `/home`, `/devices`, `/devices/new`, `/devices/:id`, `/settings` (cerrar sesión, eliminar cuenta con contraseña), `/admin/users`, `/admin/device-types`, `/admin/health`, `/admin/logs`. SignalR con `accessTokenFactory`.
- Pruebas Vitest de servicios, guards y componentes clave; build.

### Task 6 (Tarea): E2E, documentación, revisión y v0.1

- Playwright: registro → login → alta de dispositivo → la lista lo muestra; aislamiento entre dos cuentas; administrador; el esqueleto sigue mostrando datos tras iniciar sesión con la cuenta demo.
- `docs/hallazgos-del-paper.md` (H-010 cerrado; H-011 en adelante), `docs/trazabilidad.md`, README, `.env.example` (JWT, admin, demo), CI.
- Codex revisa el diff completo; revisión final de la rama; CI verde; merge y etiqueta `v0.1`.
