// Lighthouse de /login e Inicio contra el despliegue de Compose (RNF-12, CP-23).
// Uso (desde una carpeta con `npm i lighthouse@13 puppeteer-core`, copiando ahí este archivo):
//   node lighthouse-calidad.mjs <base https> <ruta de Chrome> <spki sha256 de web.crt> <carpeta de salida>
// El SPKI se obtiene con:
//   openssl x509 -in infrastructure/certs/out/web.crt -pubkey -noout | openssl pkey -pubin -outform der \
//     | openssl dgst -sha256 -binary | openssl enc -base64
// Chrome acepta solo ese certificado (--ignore-certificate-errors-spki-list), sin instalar la CA de desarrollo en el
// sistema ni ignorar otros errores de TLS. Inicio requiere sesión: se registra una cuenta de prueba desde la propia
// página (la cookie de refresco queda en el navegador) y Lighthouse corre sin borrar el almacenamiento.
import { writeFileSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import lighthouse from 'lighthouse';
import puppeteer from 'puppeteer-core';

const [base, chrome, spki, salida] = process.argv.slice(2);
if (!salida) {
  console.error('Uso: node lighthouse-calidad.mjs <base https> <chrome> <spki> <salida>');
  process.exit(2);
}
mkdirSync(salida, { recursive: true });

const navegador = await puppeteer.launch({
  executablePath: chrome,
  headless: true,
  args: [`--ignore-certificate-errors-spki-list=${spki}`],
});
const puerto = Number(new URL(navegador.wsEndpoint()).port);
const categorias = ['performance', 'accessibility', 'best-practices'];

async function medir(nombre, ruta) {
  const r = await lighthouse(`${base}${ruta}`, { port: puerto, output: ['html', 'json'], onlyCategories: categorias, disableStorageReset: true });
  const [html, json] = r.report;
  writeFileSync(join(salida, `${nombre}.html`), html);
  writeFileSync(join(salida, `${nombre}.json`), json);
  const puntajes = Object.fromEntries(categorias.map((c) => [c, Math.round(r.lhr.categories[c].score * 100)]));
  console.log(`${nombre} (${ruta} → ${r.lhr.finalDisplayedUrl}): ${JSON.stringify(puntajes)} · Lighthouse ${r.lhr.lighthouseVersion}, ${r.lhr.configSettings.formFactor}`);
  return puntajes;
}

try {
  const resultados = { login: await medir('login', '/login') };

  const pagina = await navegador.newPage();
  await pagina.goto(`${base}/login`, { waitUntil: 'networkidle0' });
  await pagina.evaluate(async () => {
    const correo = `lighthouse.${Date.now()}@example.com`;
    const contrasena = 'una frase larga de prueba lighthouse';
    const json = (cuerpo) => ({ method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(cuerpo) });
    let r = await fetch('/api/v1/auth/register', json({ nombre: 'Prueba Lighthouse', correo, contrasena, aceptaPrivacidad: true }));
    if (r.status !== 201) throw new Error(`registro ${r.status}`);
    r = await fetch('/api/v1/auth/login', json({ correo, contrasena }));
    if (!r.ok) throw new Error(`login ${r.status}`);
    const { accessToken } = await r.json();
    const auth = { Authorization: `Bearer ${accessToken}` };
    const tipos = await (await fetch('/api/v1/device-types', { headers: auth })).json();
    const tipoId = tipos.find((t) => t.nombre === 'Refrigeradora').tipoId;
    r = await fetch('/api/v1/devices', { ...json({ nombre: 'Refri', tipoId, habitacion: 'Cocina' }), headers: { ...auth, 'Content-Type': 'application/json' } });
    if (r.status !== 201) throw new Error(`equipo ${r.status}`);
  });
  await pagina.close();
  resultados.inicio = await medir('inicio', '/home');

  // Con la CSP estricta (connect-src 'self'), Inicio debe conectarse al hub por WSS a través de Nginx y no registrar
  // violaciones de la política en la consola.
  // SignalR puede caer a SSE o long polling, así que se exige ver el WebSocket del hub (wss://…/hubs/energy) en CDP.
  const vista = await navegador.newPage();
  const violaciones = [];
  const websockets = [];
  vista.on('console', (m) => /Content Security Policy/i.test(m.text()) && violaciones.push(m.text()));
  const cdp = await vista.createCDPSession();
  await cdp.send('Network.enable');
  cdp.on('Network.webSocketCreated', (e) => websockets.push(e.url));
  await vista.goto(`${base}/home`, { waitUntil: 'networkidle2' });
  await vista.waitForFunction(() => document.querySelector('[data-testid="estado-conexion"]')?.textContent?.includes('En línea'), { timeout: 30_000 });
  const hubPorWss = websockets.some((u) => u.startsWith('wss://') && u.includes('/hubs/energy'));
  resultados.tiempoReal = { enLinea: true, hubPorWss, violacionesCsp: violaciones };
  console.log(`tiempo real: «En línea»; hub por WSS: ${hubPorWss}; violaciones de CSP: ${violaciones.length}`);
  await vista.close();

  writeFileSync(join(salida, 'puntajes.json'), JSON.stringify(resultados, null, 2));

  // Meta de la Tabla XVIII: rendimiento y accesibilidad ≥ 80; además, sin violaciones de CSP y con el hub por WSS.
  const bajos = ['login', 'inicio'].flatMap((p) => ['performance', 'accessibility'].filter((c) => resultados[p][c] < 80).map((c) => `${p}.${c}`));
  if (bajos.length || violaciones.length || !hubPorWss) {
    console.error(`No cumple: ${[...bajos, violaciones.length ? 'violaciones de CSP' : '', hubPorWss ? '' : 'hub sin WSS'].filter(Boolean).join(', ')}`);
    process.exitCode = 1;
  }
} finally {
  await navegador.close();
}
