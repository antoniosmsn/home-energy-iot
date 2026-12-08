import { defineConfig, devices } from '@playwright/test';

const REPO = '../..';

/**
 * Prueba de punta a punta del esqueleto: simulador → Mosquitto (TLS + ACL) → backend → SQL Server → SignalR → PWA.
 * Requiere la infraestructura de desarrollo arriba (docker-compose.dev.yml) y el .env de la raíz.
 * El backend y ng serve se arrancan aquí si no están corriendo; el simulador lo arranca global-setup.ts.
 */
export default defineConfig({
  testDir: '.',
  timeout: 60_000,
  retries: 0,
  reporter: [['list']],
  globalSetup: './global-setup.ts',
  use: {
    baseURL: 'http://localhost:4200',
    locale: 'es-CR',
    timezoneId: 'America/Costa_Rica',
    trace: 'retain-on-failure',
  },
  // El reinicio del broker (incremento2.spec.ts) afectaría a pruebas en paralelo.
  workers: 1,
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: [
    {
      command: `dotnet run --project ${REPO}/backend/src/HomeEnergy.Api --launch-profile https`,
      url: 'https://localhost:5001/api/v1/health',
      ignoreHTTPSErrors: true,
      reuseExistingServer: true,
      timeout: 180_000,
    },
    {
      command: 'npm start',
      cwd: `${REPO}/frontend`,
      url: 'http://localhost:4200',
      reuseExistingServer: true,
      timeout: 180_000,
    },
  ],
});
