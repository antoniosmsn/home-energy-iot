/** Estados del sensor (XVI-A): el texto acompaña siempre al color. */
export const ESTADO_SENSOR: Record<string, { texto: string; clase: string }> = {
  pendiente: { texto: 'Pendiente', clase: 'bg-slate-100 text-slate-700' },
  activo: { texto: 'Activo', clase: 'bg-emerald-50 text-emerald-800' },
  desconectado: { texto: 'Desconectado', clase: 'bg-amber-50 text-amber-900' },
  error: { texto: 'Error de aprovisionamiento', clase: 'bg-red-50 text-red-800' },
};

export const estadoSensor = (e: string) => ESTADO_SENSOR[e] ?? { texto: e, clase: 'bg-slate-100 text-slate-700' };
