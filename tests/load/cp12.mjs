// CP-12 (RNF-07): 5 hilos × 100 consultas de consumo diarias y mensuales sobre 3 110 400 muestras; meta p95 ≤ 3 s.
// Cliente equivalente al plan cp12.jmx (JMeter no está instalado en el equipo de desarrollo).
//
// Uso (con la infraestructura de desarrollo y el backend arriba en http://localhost:5000):
//   node tests/load/cp12.mjs
// Variables: API (por defecto http://localhost:5000), SQL_DATABASE (base del backend), HILOS (5), CONSULTAS (100).
// Crea una cuenta y 6 equipos nuevos, carga los datos con database/tools/cp12_carga.sql y mide con cinco sesiones
// (un inicio de sesión por hilo). Detenga el simulador antes: si publica en los equipos nuevos, la carga se rechaza.

import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const REPO = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const env = Object.fromEntries(
  readFileSync(path.join(REPO, '.env'), 'utf8')
    .split(/\r?\n/)
    .map((l) => /^\s*([A-Z0-9_]+)\s*=(.*)$/.exec(l))
    .filter(Boolean)
    .map((m) => [m[1], m[2].trim().replace(/^"+|"+$/g, '')]),
);
const API = process.env.API ?? 'http://localhost:5000';
const BASE = process.env.SQL_DATABASE ?? env.SQL_DATABASE;
const HILOS = Number(process.env.HILOS ?? 5);
const CONSULTAS = Number(process.env.CONSULTAS ?? 100);
const DIA_FIN = new Date(Date.now() - 6 * 3_600_000 - 86_400_000).toISOString().slice(0, 10); // ayer, hora de Costa Rica

async function json(metodo, ruta, cuerpo, token) {
  const r = await fetch(API + ruta, {
    method: metodo,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: cuerpo ? JSON.stringify(cuerpo) : undefined,
  });
  if (!r.ok) throw new Error(`${metodo} ${ruta} → ${r.status} ${await r.text()}`);
  return r.status === 204 ? null : r.json();
}

// 1. Cuenta y 6 equipos nuevos.
const correo = `cp12.${Date.now()}@example.com`;
const contrasena = 'una frase larga de prueba 1';
await json('POST', '/api/v1/auth/register', { nombre: 'CP-12', correo, contrasena, aceptaPrivacidad: true });
const { accessToken } = await json('POST', '/api/v1/auth/login', { correo, contrasena });
const tipos = await json('GET', '/api/v1/device-types', null, accessToken);
const ids = [];
for (let i = 0; i < 6; i++) {
  const t = tipos[i % tipos.length];
  ids.push((await json('POST', '/api/v1/devices', { nombre: `Equipo CP12 ${i + 1}`, tipoId: t.tipoId, habitacion: 'Carga' }, accessToken)).dispositivoId);
}

// 2. Carga de datos (3 110 400 muestras) dentro del contenedor de SQL Server.
const inicioCarga = Date.now();
const script = readFileSync(path.join(REPO, 'database/tools/cp12_carga.sql'), 'utf8');
const salida = execFileSync(
  'docker',
  ['exec', '-i', 'home-energy-dev-sqlserver-1', '/opt/mssql-tools18/bin/sqlcmd', '-C', '-S', 'localhost', '-U', 'sa', '-P', env.SQL_SA_PASSWORD,
    '-d', BASE, '-b', '-v', `DispositivoIds=${ids.join(',')}`, `DiaFinLocal=${DIA_FIN}`],
  { input: script, encoding: 'utf8', maxBuffer: 1 << 24, env: { ...process.env, MSYS_NO_PATHCONV: '1' } },
);
console.log(`Carga: ${salida.trim().split(/\r?\n/).pop()?.trim()} muestras en ${((Date.now() - inicioCarga) / 1000).toFixed(0)} s (equipos ${ids.join(', ')}, hasta ${DIA_FIN})`);

// 3. Medición: cada hilo alterna historial diario y mensual (y su comparación) sobre días al azar del período.
const dias = Array.from({ length: 30 }, (_, i) => new Date(Date.parse(DIA_FIN) - i * 86_400_000).toISOString().slice(0, 10));
const tiempos = { day: [], month: [] };
const errores = [];

async function hilo(n, token) {
  for (let i = 0; i < CONSULTAS; i++) {
    const periodo = (i + n) % 2 === 0 ? 'day' : 'month';
    const fecha = dias[Math.floor(Math.random() * dias.length)];
    const recurso = i % 4 < 2 ? 'history' : 'comparison';
    const t0 = performance.now();
    const r = await fetch(`${API}/api/v1/consumption/${recurso}?period=${periodo}&date=${fecha}`, { headers: { Authorization: `Bearer ${token}` } });
    await r.arrayBuffer();
    const ms = performance.now() - t0;
    if (!r.ok) errores.push(`${recurso} ${periodo} ${fecha} → ${r.status}`);
    tiempos[periodo].push(ms);
  }
}

// Calentamiento y control: el mes debe traer la energía cargada (30 días integrados de los 6 equipos).
const mes = await json('GET', `/api/v1/consumption/history?period=month&date=${DIA_FIN}`, null, accessToken);
const dia = await json('GET', `/api/v1/consumption/history?period=day&date=${DIA_FIN}`, null, accessToken);
console.log(`Control: mes ${mes.energiaKWh.toFixed(2)} kWh, día ${dia.energiaKWh.toFixed(2)} kWh (cobertura del día ${(dia.cobertura * 100).toFixed(1)} %)`);
if (!(dia.energiaKWh > 0 && mes.energiaKWh >= dia.energiaKWh)) throw new Error('Las consultas no devuelven los datos cargados.');
// Cinco sesiones simultáneas: cada hilo inicia la suya.
const sesiones = await Promise.all(Array.from({ length: HILOS }, () => json('POST', '/api/v1/auth/login', { correo, contrasena })));
const t0 = Date.now();
await Promise.all(sesiones.map((s, n) => hilo(n, s.accessToken)));
const duracion = (Date.now() - t0) / 1000;

const pct = (xs, p) => {
  const s = [...xs].sort((a, b) => a - b);
  return s[Math.min(s.length - 1, Math.ceil((p / 100) * s.length) - 1)];
};
const fila = (nombre, xs) => `| ${nombre} | ${xs.length} | ${pct(xs, 50).toFixed(0)} | ${pct(xs, 95).toFixed(0)} | ${Math.max(...xs).toFixed(0)} |`;
const todas = [...tiempos.day, ...tiempos.month];
console.log(`\n${HILOS} sesiones × ${CONSULTAS} consultas en ${duracion.toFixed(1)} s; errores: ${errores.length}`);
console.log('| Período | Consultas | p50 (ms) | p95 (ms) | Máx. (ms) |\n|---|---|---|---|---|');
console.log(fila('Día', tiempos.day));
console.log(fila('Mes', tiempos.month));
console.log(fila('Todas', todas));
const p95 = pct(todas, 95);
console.log(`\nCP-12: p95 = ${p95.toFixed(0)} ms → ${p95 <= 3000 && errores.length === 0 ? 'APROBADO' : 'RECHAZADO'} (meta ≤ 3000 ms, sin errores)`);
if (errores.length) console.log(errores.slice(0, 10).join('\n'));
process.exit(p95 <= 3000 && errores.length === 0 ? 0 : 1);
