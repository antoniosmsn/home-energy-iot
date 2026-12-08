// Contratos de la API v1 (XVI-F-3, XVI-F-7) tal como los serializa el backend (camelCase).

export interface TipoDispositivo {
  tipoId: number;
  nombre: string;
  potenciaBaseW: number;
  variacionPct: number;
  periodosUso: string;
  limiteSugeridoKWh: number | null;
  fuente: string | null;
  protegido: boolean;
  controlable: boolean;
}

export interface TipoAdmin extends TipoDispositivo {
  proteccionFija: boolean;
  activo: boolean;
}

export interface Perfil {
  potenciaBaseW: number;
  variacionPct: number;
  periodosUso: string;
}

export interface Dispositivo {
  dispositivoId: number;
  nombre: string;
  tipoId: number;
  tipo: string;
  habitacion: string;
  controlRemotoHabilitado: boolean;
  protegido: boolean;
  controlable: boolean;
  estadoConfirmado: boolean | null;
  estadoSensor: string;
  revision: number;
  ultimaLecturaUtc: string | null;
  perfil: Perfil & { escenario: string };
  limite: { kWhDiarios: number; fuente: string | null } | null;
  /** Apagado automático al superar el límite (RF-25); nunca en un tipo protegido. */
  apagadoAutomatico: boolean;
  /** Se apagó por límite hoy: encenderlo exige confirmación explícita (RF-25). */
  bloqueadoPorLimite: boolean;
}

export interface DispositivoSolicitud {
  nombre: string;
  tipoId: number;
  habitacion: string;
  perfil: Perfil | null;
}

export interface Pagina<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

export interface UsuarioAdmin {
  usuarioId: number;
  nombre: string;
  correo: string;
  rol: string;
  activo: boolean;
}

export interface TipoSolicitud {
  nombre: string;
  potenciaBaseW: number;
  variacionPct: number;
  periodosUso: string;
  limiteSugeridoKWh: number | null;
  fuente: string | null;
  protegido: boolean;
  controlable: boolean;
}

export interface SaludAdmin {
  backend: string;
  sql: string;
  broker: string;
  simulador: string;
  conexionesTiempoReal: number;
  instanteUtc: string;
}

export interface EventoBitacora {
  bitacoraId: number;
  instanteUtc: string;
  evento: string;
  origen: string;
  usuarioId: number | null;
  detalle: string | null;
}

export interface PerfilUsuario {
  usuarioId: number;
  nombre: string;
  correo: string;
  rol: string;
  hogarId: number | null;
}
