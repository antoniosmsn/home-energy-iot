import { Page, expect, test } from '@playwright/test';
import { writeFileSync } from 'node:fs';
import { consultar, msUtc } from './bd';
import { registrar } from './sesion';

// Incremento 3: límite diario y alerta (RF-16 a RF-19), apagado automático y bloqueo (CP-07), horarios (RF-23),
// control manual con confirmación (RF-24, RF-25), tiempo de la alerta (CP-13, RNF-07), tarifa y costo (RF-20, RF-21),
// con el simulador real.

const HORA_MS = 3_600_000;

/**
 * Registra una cuenta con un equipo Personalizado de 0 W encendido todo el día y devuelve su id. A 0 W no acumula
 * energía: el límite se configura antes de que exista consumo y el cruce ocurre cuando se sube la potencia.
 */
async function hogarConEquipoApagable(page: Page): Promise<number> {
  await registrar(page, 'Ana Incremento 3');
  await page.getByLabel('Nombre').fill('Calentador del taller');
  await page.getByLabel('Tipo').selectOption({ label: 'Personalizado' });
  await page.getByLabel('Habitación').fill('Taller');
  await page.locator('#potencia').fill('0');
  await page.locator('#variacion').fill('0');
  await page.locator('#periodos').fill('00:00-24:00');
  await page.getByRole('button', { name: 'Guardar', exact: true }).click();
  await expect(page).toHaveURL(/\/devices$/);
  await page.getByRole('link', { name: /Calentador del taller/ }).click();
  await expect(page).toHaveURL(/\/devices\/\d+$/);
  return Number(/\/devices\/(\d+)$/.exec(page.url())![1]);
}

async function guardarLimite(page: Page, kwh: string): Promise<void> {
  await page.locator('#limite-kwh').fill(kwh);
  await page.getByTestId('guardar-limite').click();
  await expect(page.getByText('Límite guardado.')).toBeVisible();
}

/** Sube la potencia del perfil: el simulador la aplica en su siguiente muestra y la energía del día supera el límite. */
async function subirPotencia(page: Page, id: number, w: string): Promise<void> {
  await page.goto(`/devices/${id}`);
  await page.locator('#potencia').fill(w);
  await page.getByRole('button', { name: 'Guardar', exact: true }).click();
  await expect(page).toHaveURL(/\/devices$/);
}

/** Ejecuta la acción sobre un interruptor de control y espera la respuesta exitosa de su PUT. */
async function guardarControl(page: Page, accion: () => Promise<void>): Promise<void> {
  const respuesta = page.waitForResponse((r) => /\/api\/v1\/devices\/\d+\/control$/.test(r.url()) && r.request().method() === 'PUT');
  await accion();
  expect((await respuesta).ok()).toBe(true);
}

const insignia = (page: Page) => page.locator('[data-testid="insignia-alertas"]:visible').first();

test.describe.configure({ mode: 'serial' });

test('al superar el límite con apagado automático: alerta, apagado confirmado y bloqueo; un horario no lo enciende y el encendido manual con confirmación sí (CP-07)', async ({ page }) => {
  test.setTimeout(240_000);
  const id = await hogarConEquipoApagable(page);

  const remoto = page.locator('#control-remoto');
  if (!(await remoto.isChecked())) await guardarControl(page, () => remoto.check());
  await expect(page.getByTestId('encender')).toBeVisible();
  await guardarLimite(page, '0,01');
  // Se espera la respuesta del PUT: si la navegación siguiente lo interrumpe, habría alerta pero no apagado.
  await guardarControl(page, () => page.locator('#apagado-automatico').check());
  await expect(page.locator('#apagado-automatico')).toBeChecked();
  // Un equipo recién creado no tiene estado confirmado hasta su primera orden.
  await expect(page.getByTestId('estado-equipo')).toHaveText('Estado sin confirmar');

  // 36 000 W suman 0,01 kWh en un segundo.
  await subirPotencia(page, id, '36000');
  await expect(insignia(page)).toHaveText('1', { timeout: 30_000 });

  await page.goto(`/devices/${id}`);
  await expect(page.getByTestId('estado-equipo')).toHaveText('Apagado', { timeout: 30_000 });
  await expect(page.getByTestId('bloqueado')).toBeVisible();
  const porLimite = page.getByTestId('comando').filter({ hasText: 'Por límite' });
  await expect(porLimite).toHaveCount(1);
  await expect(porLimite).toContainText('Apagar');
  await expect(porLimite).toContainText('Confirmado');

  // Horario de encendido para el minuto siguiente, todos los días. Con al menos 30 s de margen para guardarlo: un
  // horario creado después de su hora no se ejecuta hasta el día siguiente (VigenteDesdeUtc).
  const local = new Date(Date.now() - 6 * HORA_MS);
  const minutos = local.getUTCSeconds() > 30 ? 2 : 1;
  const ocurrencia = new Date(Date.UTC(local.getUTCFullYear(), local.getUTCMonth(), local.getUTCDate(), local.getUTCHours(), local.getUTCMinutes() + minutos));
  const hora = ocurrencia.toISOString().slice(11, 16);
  await page.locator('#horario-accion').selectOption('encender');
  await page.locator('#horario-hora').fill(hora);
  for (let i = 0; i < 7; i++) await page.locator(`#dia-${i}`).check({ force: true });
  await page.getByTestId('guardar-horario').click();
  await expect(page.locator('[data-testid^="horario-"]').filter({ hasText: `${hora} · Encender` })).toHaveCount(1);

  // La ocurrencia se evalúa y se omite por el bloqueo: no hay orden de encendido y el equipo sigue apagado.
  await expect
    .poll(() => consultar(`SELECT e.Resultado + '|' + ISNULL(e.Motivo, '') FROM automation.EjecucionHorario e
                           JOIN automation.Horario h ON h.HorarioId = e.HorarioId WHERE h.DispositivoId = ${id}`),
      { timeout: 150_000, intervals: [2_000] })
    .toEqual(['omitido|BLOQUEADO']);
  await page.reload();
  await expect(page.getByTestId('estado-equipo')).toHaveText('Apagado');
  await expect(page.getByTestId('comando').filter({ hasText: 'Encender' })).toHaveCount(0);

  // Encender a mano exige confirmar y desbloquea el equipo.
  await page.getByTestId('encender').click();
  await expect(page.getByRole('alertdialog')).toContainText('¿Encender de todos modos?');
  await page.getByTestId('confirmar-desbloqueo').click();
  await expect(page.getByTestId('estado-comando')).toHaveText('Listo: el equipo se encendió.', { timeout: 30_000 });
  await expect(page.getByTestId('estado-equipo')).toHaveText('Encendido');
  await page.reload();
  await expect(page.getByTestId('bloqueado')).toHaveCount(0);
  await expect(page.getByTestId('estado-equipo')).toHaveText('Encendido');
});

test('la alerta aparece en 10 s o menos desde la recepción de la muestra que supera el límite, en 10 repeticiones (CP-13, RNF-07)', async ({ page }) => {
  test.setTimeout(900_000);
  const tiempos: number[] = [];
  for (let i = 0; i < 10; i++) {
    const id = await hogarConEquipoApagable(page);
    await guardarLimite(page, '0,01');
    await subirPotencia(page, id, '36000');
    await expect(insignia(page)).toBeVisible({ timeout: 30_000 });
    // Cota superior: incluye la espera de la navegación y el sondeo de Playwright.
    const visible = Date.now();
    // La alerta guarda como CreadaUtc el RecibidoUtc de la muestra que cruzó el límite (PRC_MEDICION_REGISTRAR).
    const [creada] = consultar(`SELECT CONVERT(varchar(23), CreadaUtc, 126) FROM alerts.Alerta WHERE DispositivoId = ${id} AND SesionSimulacionId IS NULL`);
    const [recibida] = consultar(`SELECT COUNT(*) FROM telemetry.Medicion WHERE DispositivoId = ${id} AND SesionSimulacionId IS NULL
                                  AND RecibidoUtc = '${creada}'`);
    expect(recibida).toBe('1');
    tiempos.push(visible - msUtc(creada));
    // Cada repetición usa una cuenta y un equipo nuevos.
    await page.getByRole('link', { name: /Ajustes/ }).first().click();
    await page.getByRole('button', { name: 'Cerrar sesión' }).click();
    await expect(page).toHaveURL(/\/login/);
  }
  // Evidencia de la ejecución: tiempos en ms desde RecibidoUtc hasta la alerta visible (carpeta de salida de Playwright).
  writeFileSync(test.info().outputPath('cp13.json'), JSON.stringify({ tiemposMs: tiempos, maximoMs: Math.max(...tiempos) }));
  test.info().annotations.push({ type: 'CP-13', description: tiempos.join(', ') });
  for (const t of tiempos) expect(t).toBeLessThanOrEqual(10_000);
});

test('las alertas se marcan como leídas y la tarifa registrada muestra el costo en Inicio (RF-19 a RF-21)', async ({ page }) => {
  test.setTimeout(120_000);
  const id = await hogarConEquipoApagable(page);
  await guardarLimite(page, '0,01');
  await subirPotencia(page, id, '36000');
  await expect(insignia(page)).toHaveText('1', { timeout: 30_000 });

  await page.getByRole('link', { name: /Alertas/ }).first().click();
  const alerta = page.getByTestId('alerta');
  await expect(alerta).toHaveCount(1);
  await expect(alerta).toContainText('Calentador del taller');
  await alerta.getByRole('button', { name: 'Marcar como leída' }).click();
  await expect(alerta.getByRole('button', { name: 'Marcar como leída' })).toHaveCount(0);
  await expect(insignia(page)).toHaveCount(0);

  await page.getByRole('link', { name: 'Inicio' }).first().click();
  await expect(page.getByTestId('costo')).toContainText('Configure su tarifa');
  await page.getByRole('link', { name: /Ajustes/ }).first().click();
  await page.locator('#tarifa-proveedor').fill('CNFL');
  await page.locator('#tarifa-precio').fill('110,50');
  await page.locator('#tarifa-fuente').fill('Pliego tarifario ARESEP');
  await page.locator('#tarifa-fecha').fill(new Date(Date.now() - 6 * HORA_MS).toISOString().slice(0, 10));
  await page.getByTestId('guardar-tarifa').click();
  await expect(page.getByTestId('tarifa-guardada')).toBeVisible();

  await page.getByRole('link', { name: 'Inicio' }).first().click();
  await expect(page.getByTestId('costo-hoy')).toHaveText(/₡\s?\d/, { timeout: 15_000 });
  // El primer día del mes la alerta pudo caer en el mes anterior y el costo del mes nuevo ser cero (sin tarjeta).
  if (new Date(Date.now() - 6 * HORA_MS).getUTCDate() !== 1) await expect(page.getByTestId('costo-mes')).toHaveText(/₡\s?\d/);
});
