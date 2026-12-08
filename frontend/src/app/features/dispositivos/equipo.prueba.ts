import { Dispositivo } from '../../core/api/modelos';

/** Televisor controlable, con control remoto habilitado y apagado, para las pruebas. */
export const equipo = (extra: Partial<Dispositivo> = {}): Dispositivo => ({
  dispositivoId: 7,
  nombre: 'Televisor sala',
  tipoId: 3,
  tipo: 'Televisor',
  habitacion: 'Sala',
  controlRemotoHabilitado: true,
  protegido: false,
  controlable: true,
  estadoConfirmado: false,
  estadoSensor: 'activo',
  revision: 1,
  ultimaLecturaUtc: null,
  perfil: { potenciaBaseW: 120, variacionPct: 10, periodosUso: '18:00-23:00', escenario: 'normal' },
  limite: null,
  apagadoAutomatico: false,
  bloqueadoPorLimite: false,
  ...extra,
});
