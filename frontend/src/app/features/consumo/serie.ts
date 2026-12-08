import { HistorialConsumo } from '../../core/api/consumo.api';
import { formatearEnergiaKWh } from '../../core/format/formato-cr';
import { Barra } from '../../shared/barras.component';

/** Barras de un historial: horas locales (día) o días del mes. */
export function barrasDe(h: HistorialConsumo): Barra[] {
  return h.series.map((p) => {
    const kwh = formatearEnergiaKWh(p.energiaKWh);
    if (h.periodo === 'day') {
      const hh = p.fecha.slice(11, 13);
      return { etiqueta: hh, valor: p.energiaKWh, detalle: `${hh}:00 · ${kwh}` };
    }
    const dia = Number(p.fecha.slice(8, 10));
    return { etiqueta: String(dia), valor: p.energiaKWh, detalle: `${dia}/${Number(p.fecha.slice(5, 7))} · ${kwh}` };
  });
}

/** Resumen textual del gráfico: el tramo de mayor consumo y el total. */
export function resumenDe(h: HistorialConsumo): string {
  if (!h.series.some((p) => p.energiaKWh > 0)) return 'Sin consumo registrado en el período.';
  const mayor = h.series.reduce((a, b) => (b.energiaKWh > a.energiaKWh ? b : a));
  const cuando = h.periodo === 'day' ? `a las ${mayor.fecha.slice(11, 16)}` : `el ${Number(mayor.fecha.slice(8, 10))}/${Number(mayor.fecha.slice(5, 7))}`;
  return `Mayor consumo ${cuando} con ${formatearEnergiaKWh(mayor.energiaKWh)}. Total del período: ${formatearEnergiaKWh(h.energiaKWh)}.`;
}
