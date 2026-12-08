# PWA (Angular 21 + Angular Material)

Aplicación web progresiva del hogar. En la fase 0 muestra la potencia actual de cada dispositivo del hogar demo,
actualizada en tiempo real por SignalR (`/hubs/energy`, evento `ConsumptionUpdated`), con fechas en hora de
Costa Rica.

```bash
cd frontend
npm ci
npm start                     # http://localhost:4200, proxy de /api y /hubs a https://localhost:5001
npx ng test --watch=false     # Vitest
npx ng build                  # incluye el service worker (solo en producción)
```
