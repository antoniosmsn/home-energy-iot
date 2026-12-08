import { Page, expect, test } from '@playwright/test';
import { execSync } from 'node:child_process';
import path from 'node:path';
import { agregarEquipo, registrar } from './sesion';

// Incremento 2: medición en vivo, desconexión (CP-05), sin conexión (CP-11), demostración acelerada (RF-35) y
// reconexión del simulador al broker (CP-16), con el simulador real.

const REPO = path.resolve(__dirname, '../..');
const W = /^\d[\d\s.,]* W$/;

/** Registra una cuenta con un equipo y devuelve su id. */
async function hogarConEquipo(page: Page, nombre = 'Refri de la cocina', tipo = 'Refrigeradora'): Promise<number> {
  await registrar(page, 'Ana Incremento 2');
  await agregarEquipo(page, nombre, tipo, 'Cocina');
  await page.getByRole('link', { name: new RegExp(nombre) }).click();
  await expect(page).toHaveURL(/\/devices\/\d+$/);
  return Number(/\/devices\/(\d+)$/.exec(page.url())![1]);
}

/** La simulación se abre desde Ajustes (la navegación del hogar tiene Alertas en su lugar desde el incremento 3). */
async function abrirSimulacion(page: Page): Promise<void> {
  await page.getByRole('link', { name: /Ajustes/ }).first().click();
  await page.getByRole('link', { name: 'Abrir simulación' }).click();
  await expect(page).toHaveURL(/\/simulation$/);
}

/** «0,00041 kWh» → 0.00041 */
const kwh = (t: string | null) => Number((t ?? '').replace(/[^\d,]/g, '').replace(',', '.'));

test.describe.configure({ mode: 'serial' });

test('alta de equipo → sensor activo y consumo en vivo; escenario desconectado → «Desconectado» con la última lectura (CP-05)', async ({ page }) => {
  test.setTimeout(120_000);
  const id = await hogarConEquipo(page);

  await page.getByRole('link', { name: 'Inicio' }).first().click();
  await expect(page.getByTestId(`potencia-dispositivo-${id}`)).toHaveText(W, { timeout: 30_000 });
  await expect(page.getByTestId('sensores')).toContainText('1 activo');

  await page.goto(`/devices/${id}`);
  await page.getByLabel('Escenario', { exact: true }).selectOption('desconectado');
  await page.getByTestId('aplicar-escenario').click();
  await expect(page.getByText('El sensor queda pendiente')).toBeVisible();

  await page.getByRole('link', { name: 'Inicio' }).first().click();
  // Sin muestras durante 15 s el backend marca el sensor desconectado y lo avisa por SignalR (RF-11).
  const estado = page.getByTestId(`estado-lectura-${id}`);
  await expect(estado).toHaveText('Desconectado', { timeout: 60_000 });
  await expect(page.getByTestId(`potencia-dispositivo-${id}`)).toHaveCount(0);
  await expect(page.getByText(/Última lectura \d{2}:\d{2}:\d{2}/)).toBeVisible();
  await expect(page.getByTestId('sensores')).toContainText('1 desconectado');
});

test('sin conexión muestra la copia guardada y al volver la sustituye (CP-11)', async ({ page, context }) => {
  test.setTimeout(90_000);
  await hogarConEquipo(page);
  await page.getByRole('link', { name: 'Consumo' }).first().click();
  await expect(page.getByTestId('total')).toBeVisible();
  await page.getByRole('link', { name: 'Inicio' }).first().click();
  await expect(page.getByTestId('energia-hoy')).toBeVisible();

  await context.setOffline(true);
  await expect(page.getByTestId('sin-conexion')).toContainText('no puede editar ni controlar');
  await expect(page.getByTestId('estado-conexion')).toHaveText(/Sin conexión/);
  await page.getByRole('link', { name: 'Consumo' }).first().click();
  await expect(page.getByTestId('copia-guardada')).toContainText('Información guardada · última actualización');
  await expect(page.getByTestId('total')).toBeVisible();

  await context.setOffline(false);
  await expect(page.getByTestId('sin-conexion')).toHaveCount(0);
  await expect(page.getByTestId('copia-guardada')).toHaveCount(0, { timeout: 15_000 });
});

test('una demostración a 1440× muestra la banda y no se mezcla con el consumo normal (RF-35, CP-20)', async ({ page }) => {
  test.setTimeout(120_000);
  await hogarConEquipo(page);

  await abrirSimulacion(page);
  await page.locator('label', { hasText: 'Refri de la cocina' }).click();
  await page.getByLabel(/1440×/).check();
  await page.getByTestId('iniciar').click();
  const banda = page.getByTestId('banda-simulacion');
  await expect(banda).toContainText('Simulación acelerada');
  await expect(banda).toContainText('1440×');
  await expect(page.getByTestId('estado-sesion')).toHaveText('Activa', { timeout: 30_000 });

  // A 1440× la fecha virtual avanza horas en segundos (se compara solo la fecha, no el estado ni la velocidad).
  const fechaVirtual = banda.getByText(/^Fecha virtual /);
  const fechaInicial = (await fechaVirtual.textContent()) ?? '';
  await expect(fechaVirtual).not.toHaveText(fechaInicial, { timeout: 30_000 });

  await page.getByRole('link', { name: 'Ver consumo de la demostración' }).click();
  await expect(page.getByText('Demostración acelerada')).toBeVisible();
  await expect.poll(async () => kwh(await page.getByTestId('total').textContent()), { timeout: 30_000 }).toBeGreaterThan(0.01);
  const demo = kwh(await page.getByTestId('total').textContent());

  await page.getByRole('link', { name: 'Inicio' }).first().click();
  await expect(banda).toBeVisible();
  // El consumo normal de un minuto de refrigeradora ronda 0,0025 kWh: si se filtrara la demostración superaría 0,01.
  const normal = kwh(await page.getByTestId('energia-hoy').textContent());
  expect(normal).toBeLessThan(0.01);
  expect(normal).toBeLessThan(demo);

  await abrirSimulacion(page);
  await page.getByTestId('detener').click();
  await expect(page.getByTestId('estado-sesion')).toHaveText('Cerrada');
  await expect(banda).toHaveCount(0);
  await page.getByTestId('eliminar').click();
  await expect(page.getByTestId('iniciar')).toBeVisible();
});

test('si el broker se reinicia, el simulador y el backend se reconectan y las lecturas vuelven (CP-16, RNF-09)', async ({ page }) => {
  test.setTimeout(150_000);
  const id = await hogarConEquipo(page);
  await page.getByRole('link', { name: 'Inicio' }).first().click();
  const estado = page.getByTestId(`estado-lectura-${id}`);
  await expect(estado).toContainText('Última lectura', { timeout: 30_000 });

  execSync('docker compose -f docker-compose.dev.yml restart mqtt', { cwd: REPO, stdio: 'ignore', timeout: 60_000 });
  const antes = await estado.textContent();

  // Ambos clientes reintentan cada 1–5 s; la siguiente muestra trae una hora nueva.
  await expect
    .poll(async () => { const t = (await estado.textContent())?.trim() ?? ''; return t.startsWith('Última lectura') && t !== antes?.trim(); }, { timeout: 90_000 })
    .toBe(true);
});
