# home-energy-iot

Sistema IoT para el monitoreo inteligente del consumo eléctrico del hogar. Es el prototipo construido a partir
del paper final del curso SC-935 Ingeniería de Software (Universidad Fidélitas, Grupo D, 2026).

El propósito del repositorio es comprobar que el análisis y el diseño del paper alcanzan para construir la
aplicación. El paper es la especificación; cada desviación o vacío está en
[`docs/hallazgos-del-paper.md`](docs/hallazgos-del-paper.md).

- Paper: [`docs/paper/`](docs/paper/)
- Diseño de construcción: [`docs/superpowers/specs/`](docs/superpowers/specs/)
- Planes por fase: [`docs/superpowers/plans/`](docs/superpowers/plans/)
- Trazabilidad requerimiento → prueba: [`docs/trazabilidad.md`](docs/trazabilidad.md)

## Arquitectura

| Componente | Tecnología | Carpeta |
|------------|------------|---------|
| PWA | Angular 21 + Angular Material | `frontend/` |
| Backend | ASP.NET Core .NET 10, monolito modular en N capas, Dapper + stored procedures, SignalR | `backend/` |
| Base de datos | SQL Server Express 2022, migraciones numeradas | `database/` |
| Simulador | Python 3.12, asyncio, Paho MQTT | `simulator/` |
| Mensajería | Eclipse Mosquitto (MQTT 5, TLS, ACL) | `infrastructure/mosquitto/` |

## Requisitos

- Docker (Docker Desktop en Windows)
- SDK de .NET 11 (compila `net10.0`) y runtime de ASP.NET Core 10
- Node.js 20.19+ o 22
- Python 3.12
- OpenSSL y Bash (incluidos en Git for Windows)

## Desarrollo local

Ver la sección completa al cierre de la fase 0.
