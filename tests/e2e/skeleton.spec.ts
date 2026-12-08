import { expect, test } from '@playwright/test';
import { entrar, requerida } from './sesion';

/**
 * Esqueleto de la fase 0 (RF-08, RF-09, RF-15 parcial, RNF-01): las muestras del simulador llegan a la PWA en
 * tiempo real atravesando el MQTT con TLS real, el backend y SignalR. Desde el incremento 1 el hub exige sesión,
 * así que se entra con la cuenta demo del hogar sembrado.
 */
test('la potencia actual se actualiza en tiempo real con las muestras del simulador', async ({ page }) => {
  await entrar(page, 'demo@local.test', requerida('DEMO_PASSWORD'));
  await expect(page).toHaveURL(/\/home$/);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Mi hogar');
  await expect(page.getByText('Datos simulados')).toBeVisible();

  const id = requerida('SKELETON_DISPOSITIVO_ID');
  const potencia = page.getByTestId(`potencia-dispositivo-${id}`);
  // La primera muestra llega en 5 s como máximo; se da margen para la conexión inicial.
  await expect(potencia).toHaveText(/^\d[\d\s.,]* W$/, { timeout: 15_000 });
  await expect(page.getByTestId('sin-lecturas')).toHaveCount(0);
  await expect(page.getByTestId('estado-conexion')).toHaveText('En línea');

  const lectura = page.getByTestId(`estado-lectura-${id}`);
  await expect(lectura).toContainText('Última lectura');
  const primera = await lectura.textContent();

  // RNF-01: una nueva muestra se refleja en la interfaz en el siguiente ciclo de 5 s.
  await page.waitForTimeout(6_000);
  await expect(lectura).not.toHaveText(primera ?? '');
});
