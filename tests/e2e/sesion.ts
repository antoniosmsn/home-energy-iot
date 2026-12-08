import { Page, expect } from '@playwright/test';
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';

// Cuentas de prueba (ADMIN_*, DEMO_PASSWORD) del .env de la raíz. No se copian a process.env: el simulador que
// arranca global-setup heredaría rutas relativas (MQTT_CA_FILE) pensadas para la raíz del repositorio.
const archivo = path.resolve(__dirname, '../../.env');
const env: Record<string, string> = existsSync(archivo)
  ? Object.fromEntries(
      readFileSync(archivo, 'utf8')
        .split(/\r?\n/)
        .map((l) => /^\s*([A-Z0-9_]+)\s*=(.*)$/.exec(l))
        .filter((m): m is RegExpExecArray => m !== null)
        // Igual que LocalEnvironment.cs del backend: recorta espacios y comillas dobles alrededor del valor.
        .map((m) => [m[1], m[2].trim().replace(/^"+|"+$/g, '')]),
    )
  : {};

export const CONTRASENA = 'una frase larga de prueba 1';

export function requerida(nombre: string): string {
  const v = process.env[nombre] ?? env[nombre];
  if (!v) throw new Error(`Falta ${nombre} en el .env de la raíz`);
  return v;
}

export async function entrar(page: Page, correo: string, contrasena: string): Promise<void> {
  await page.goto('/login');
  await page.getByLabel('Correo').fill(correo);
  await page.getByLabel('Contraseña').fill(contrasena);
  await page.getByRole('button', { name: 'Entrar' }).click();
}

/** Registra una cuenta nueva; el registro inicia sesión y lleva al alta del primer equipo. */
export async function registrar(page: Page, nombre: string): Promise<string> {
  const correo = `e2e.${Date.now()}.${Math.random().toString(36).slice(2, 8)}@example.com`;
  await page.goto('/register');
  await page.getByLabel('Nombre').fill(nombre);
  await page.getByLabel('Correo').fill(correo);
  await page.getByLabel('Contraseña', { exact: true }).fill(CONTRASENA);
  await page.getByLabel('Confirme la contraseña').fill(CONTRASENA);
  await page.getByLabel('He leído y acepto el aviso de privacidad.').check();
  await page.getByRole('button', { name: 'Crear cuenta' }).click();
  await expect(page).toHaveURL(/\/devices\/new$/);
  return correo;
}

export async function agregarEquipo(page: Page, nombre: string, tipo: string, habitacion: string): Promise<void> {
  await page.goto('/devices/new');
  await page.getByLabel('Nombre').fill(nombre);
  await page.getByLabel('Tipo').selectOption({ label: tipo });
  await page.getByLabel('Habitación').fill(habitacion);
  await page.getByRole('button', { name: 'Guardar' }).click();
  await expect(page).toHaveURL(/\/devices$/);
}
