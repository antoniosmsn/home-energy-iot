import { HttpErrorResponse } from '@angular/common/http';

/** Error de la API traducido a lo que la interfaz muestra (RFC 9457 Problem Details, XVI-F-1). */
export interface ProblemaApi {
  estado: number;
  titulo: string;
  detalle?: string;
  /** Primer mensaje de cada campo con error, con la clave camelCase que envía el backend. */
  campos: Record<string, string>;
}

const SIN_CONEXION = 'Sin conexión con el servidor. Revise su red e intente de nuevo.';
const INESPERADO = 'Ocurrió un error inesperado. Intente de nuevo.';

export function leerProblema(e: unknown): ProblemaApi {
  if (!(e instanceof HttpErrorResponse)) return { estado: -1, titulo: INESPERADO, campos: {} };
  if (e.status === 0) return { estado: 0, titulo: SIN_CONEXION, campos: {} };

  const cuerpo = (typeof e.error === 'object' && e.error) || {};
  const campos: Record<string, string> = {};
  for (const [clave, mensajes] of Object.entries((cuerpo.errors ?? {}) as Record<string, string[]>))
    if (Array.isArray(mensajes) && mensajes.length) campos[clave] = mensajes[0];

  const titulo = typeof cuerpo.title === 'string' && !cuerpo.errors ? cuerpo.title : Object.keys(campos).length ? 'Revise los campos marcados.' : INESPERADO;
  return { estado: e.status, titulo, detalle: typeof cuerpo.detail === 'string' ? cuerpo.detail : undefined, campos };
}
