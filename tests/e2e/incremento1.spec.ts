import { expect, test } from '@playwright/test';
import { CONTRASENA, agregarEquipo, entrar, registrar, requerida } from './sesion';

// Incremento 1: cuenta, hogar, equipos y administración (CP-01, CP-10, CP-18; CU-01, CU-02, CU-03, CU-21).

test('registro → alta de equipo → la lista lo muestra → cerrar sesión y volver a entrar', async ({ page }) => {
  const correo = await registrar(page, 'Ana E2E');
  await agregarEquipo(page, 'Refri de la cocina', 'Refrigeradora', 'Cocina');

  await expect(page.getByRole('link', { name: /Refri de la cocina/ })).toBeVisible();
  await expect(page.getByText('Cocina · Refrigeradora')).toBeVisible();

  await page.goto('/settings');
  await page.getByRole('region', { name: 'Sesión' }).getByRole('button', { name: 'Cerrar sesión' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await page.goto('/devices');
  await expect(page).toHaveURL(/\/login$/);

  await entrar(page, correo, CONTRASENA);
  await expect(page).toHaveURL(/\/home$/);
  await expect(page.getByText('Refri de la cocina')).toBeVisible();
});

test('la sesión se conserva al recargar la página (cookie de refresco)', async ({ page }) => {
  await registrar(page, 'Recarga E2E');
  await page.goto('/devices');
  await page.reload();
  await expect(page).toHaveURL(/\/devices$/);
  await expect(page.getByRole('heading', { name: 'Equipos' })).toBeVisible();
});

test('aislamiento: una cuenta no ve ni abre los equipos de otra (CP-10)', async ({ browser }) => {
  const a = await (await browser.newContext()).newPage();
  await registrar(a, 'Cuenta A');
  await agregarEquipo(a, 'Equipo secreto de A', 'Televisor', 'Sala');
  await a.getByRole('link', { name: /Equipo secreto de A/ }).click();
  await expect(a).toHaveURL(/\/devices\/\d+$/);
  const idA = /\/devices\/(\d+)$/.exec(a.url())![1];

  const b = await (await browser.newContext()).newPage();
  await registrar(b, 'Cuenta B');
  await b.goto('/devices');
  await expect(b.getByText('Aún no registra equipos')).toBeVisible();
  await expect(b.getByText('Equipo secreto de A')).toHaveCount(0);

  await b.goto(`/devices/${idA}`);
  await expect(b.getByRole('heading', { name: 'Equipo no encontrado' })).toBeVisible();
});

test('administrador: menú propio, sin rutas de hogar, y deshabilitar cierra el acceso (CP-18)', async ({ browser }) => {
  const hogar = await (await browser.newContext()).newPage();
  const correo = await registrar(hogar, 'Cuenta a deshabilitar');
  await hogar.goto('/admin/users');
  await expect(hogar).toHaveURL(/\/home$/);

  const admin = await (await browser.newContext()).newPage();
  await entrar(admin, requerida('ADMIN_EMAIL'), requerida('ADMIN_PASSWORD'));
  await expect(admin).toHaveURL(/\/admin\/users$/);
  const nav = admin.getByRole('navigation', { name: 'Principal' }).first();
  await expect(nav.getByRole('link', { name: 'Bitácora' })).toBeVisible();
  await expect(nav.getByRole('link', { name: 'Equipos' })).toHaveCount(0);
  await admin.goto('/home');
  await expect(admin).toHaveURL(/\/admin\/users$/);

  // La cuenta recién creada queda en la última página de la lista.
  await expect(admin.getByText(/^Página 1 de \d+/)).toBeVisible();
  for (let pagina = 1; !(await admin.getByText(correo).count()); ) {
    await admin.getByRole('button', { name: /Siguiente/ }).click();
    await expect(admin.getByText(new RegExp(`^Página ${++pagina} de`))).toBeVisible();
  }
  const fila = admin.getByRole('listitem').filter({ hasText: correo });
  await fila.getByRole('button', { name: 'Deshabilitar' }).click();
  await expect(fila.getByText('Deshabilitada')).toBeVisible();

  // La sesión del hogar fue revocada: la siguiente solicitud lo lleva al login.
  await hogar.goto('/devices');
  await expect(hogar).toHaveURL(/\/login/);
  await entrar(hogar, correo, CONTRASENA);
  await expect(hogar.getByRole('alert')).toContainText('Cuenta deshabilitada.');
});
