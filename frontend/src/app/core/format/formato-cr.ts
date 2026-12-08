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
  return fecha.format(new Date(isoUtc));
}

/** Solo la hora (America/Costa_Rica) de un instante UTC. */
export function formatearHoraCR(isoUtc: string): string {
  return hora.format(new Date(isoUtc));
}
