import { expect, test } from '@playwright/test';

/**
 * Esqueleto de la fase 0 (RF-08, RF-09, RF-15 parcial, RNF-01): las muestras del simulador llegan a la PWA en
 * tiempo real atravesando el MQTT con TLS real, el backend y SignalR.
 */
test('la potencia actual se actualiza en tiempo real con las muestras del simulador', async ({ page }) => {
  await page.goto('/home');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Mi hogar · Datos simulados');

  const potencia = page.getByTestId('potencia-dispositivo-1');
  // La primera muestra llega en 5 s como máximo; se da margen para la conexión inicial.
  await expect(potencia).toHaveText(/^\d[\d\s.,]* W$/, { timeout: 15_000 });
  await expect(page.getByTestId('sin-lecturas')).toHaveCount(0);
  await expect(page.getByTestId('estado-conexion')).toHaveText('En línea');

  const actualizado = page.locator('mat-card', { has: potencia }).getByText(/Última actualización/);
  const primera = await actualizado.textContent();

  // RNF-01: una nueva muestra se refleja en la interfaz en el siguiente ciclo de 5 s.
  await page.waitForTimeout(6_000);
  await expect(actualizado).not.toHaveText(primera ?? '');
});
