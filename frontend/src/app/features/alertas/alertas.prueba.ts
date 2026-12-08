import { Alerta } from '../../core/api/alertas.api';

/** Alerta de ejemplo para las pruebas. */
export const alerta = (alertaId: number, leida: boolean, extra: Partial<Alerta> = {}): Alerta => ({
  alertaId,
  dispositivoId: 7,
  dispositivo: 'Televisor sala',
  sesionSimulacionId: null,
  diaLocal: '2026-12-07',
  limiteKWh: 0.8,
  consumoKWh: 0.8125,
  creadaUtc: '2026-12-07T20:30:00Z',
  leida,
  leidaUtc: leida ? '2026-12-07T21:00:00Z' : null,
  ...extra,
});
