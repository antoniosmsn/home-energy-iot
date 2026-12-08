/** Formatos de presentación para Costa Rica (sección XVI-H-3): los instantes se guardan en UTC y se muestran en hora local. */

const numero = new Intl.NumberFormat('es-CR', { maximumFractionDigits: 2 });

const fecha = new Intl.DateTimeFormat('es-CR', {
  timeZone: 'America/Costa_Rica',
  day: 'numeric',
  month: 'numeric',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  hourCycle: 'h23',
});

const fechaMinutos = new Intl.DateTimeFormat('es-CR', {
  timeZone: 'America/Costa_Rica',
  day: 'numeric',
  month: 'numeric',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
});

const energia = new Intl.NumberFormat('es-CR', { maximumFractionDigits: 3 });
const energiaPequena = new Intl.NumberFormat('es-CR', { maximumSignificantDigits: 2 });

const porcentaje = new Intl.NumberFormat('es-CR', { maximumFractionDigits: 1 });

/** Costa Rica no usa horario de verano: UTC−6 fijo (RNF-10). */
const DESFASE_CR_MS = -6 * 3_600_000;

const hora = new Intl.DateTimeFormat('es-CR', { timeZone: 'America/Costa_Rica', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' });

/** Número con hasta 2 decimales en formato es-CR. */
export function formatearNumero(n: number): string {
  return numero.format(n);
}

/** Potencia instantánea en W, con hasta 2 decimales: `482 W`, `1234,57 W`. */
export function formatearPotenciaW(w: number): string {
  return `${numero.format(w)} W`;
}

/** Instante UTC (ISO 8601) en la zona America/Costa_Rica. */
export function formatearFechaCR(isoUtc: string): string {
  return fecha.format(new Date(isoUtc)).replace(',', '');
}

/** Fecha y hora sin segundos (America/Costa_Rica): `7/12/2026 14:30`. */
export function formatearFechaHoraCR(isoUtc: string): string {
  return fechaMinutos.format(new Date(isoUtc)).replace(',', '');
}

/** Energía en kWh con hasta 3 decimales (`1,55 kWh`); bajo 0,01 kWh, 2 cifras significativas para no mostrar 0. */
export function formatearEnergiaKWh(kwh: number): string {
  return `${(kwh !== 0 && Math.abs(kwh) < 0.01 ? energiaPequena : energia).format(kwh)} kWh`;
}

/** Colones con hasta 2 decimales: `₡276,25`. */
export function formatearColones(crc: number): string {
  return `₡${numero.format(crc)}`;
}

/** Porcentaje con hasta 1 decimal: `62,5 %`. */
export function formatearPorcentaje(p: number): string {
  return `${porcentaje.format(p)} %`;
}

/** Fecha local de Costa Rica (AAAA-MM-DD) de un instante en milisegundos. */
export function fechaLocalCR(ms: number): string {
  return new Date(ms + DESFASE_CR_MS).toISOString().slice(0, 10);
}

/** Solo la hora (America/Costa_Rica) de un instante UTC. */
export function formatearHoraCR(isoUtc: string): string {
  return hora.format(new Date(isoUtc));
}
