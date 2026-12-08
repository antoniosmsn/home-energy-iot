import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Pagina } from './modelos';

export type Accion = 'encender' | 'apagar';

/** POST /devices/{id}/commands: un `requestId` nuevo por intento hace la orden idempotente ante reintentos. */
export interface ComandoSolicitud {
  accion: Accion;
  confirmarDesbloqueo: boolean;
  requestId: string;
}

/** 202: la orden quedó registrada y pendiente del acuse del equipo. */
export interface ComandoAceptado {
  comandoId: string;
  estado: string;
  origen: string;
  accion: string;
  enviadoUtc: string;
}

/** Fila del historial (RF-31). */
export interface Comando {
  comandoId: string;
  dispositivoId: number;
  dispositivo: string;
  sesionSimulacionId: string | null;
  accion: string;
  origen: string;
  estado: string;
  secuencia: number;
  creadoUtc: string;
  acuseUtc: string | null;
  acuseTardio: boolean;
  estadoConfirmado: boolean | null;
  motivo: string | null;
}

/** Filtro del historial: rango de creación [desdeUtc, hastaUtc). */
export interface FiltroComandos {
  dispositivoId: number;
  desdeUtc: string | null;
  hastaUtc: string | null;
  page: number;
  pageSize: number;
}

/** Horario de encendido o apagado (RF-23). `diasSemana`: bit 0 = lunes … bit 6 = domingo; `hora` local HH:mm. */
export interface Horario {
  horarioId: number;
  dispositivoId: number;
  accion: Accion;
  diasSemana: number;
  hora: string;
  activo: boolean;
}

export type HorarioSolicitud = Omit<Horario, 'horarioId' | 'dispositivoId'>;

@Injectable({ providedIn: 'root' })
export class ComandosApi {
  private readonly http = inject(HttpClient);

  solicitar = (dispositivoId: number, c: ComandoSolicitud) =>
    firstValueFrom(this.http.post<ComandoAceptado>(`/api/v1/devices/${dispositivoId}/commands`, c));

  obtener = (comandoId: string) => firstValueFrom(this.http.get<Comando>(`/api/v1/commands/${comandoId}`));

  listar = (f: FiltroComandos) => {
    let p = new HttpParams().set('deviceId', f.dispositivoId).set('page', f.page).set('pageSize', f.pageSize);
    if (f.desdeUtc) p = p.set('desde', f.desdeUtc);
    if (f.hastaUtc) p = p.set('hasta', f.hastaUtc);
    return firstValueFrom(this.http.get<Pagina<Comando>>('/api/v1/commands', { params: p }));
  };

  horarios = (dispositivoId: number) => firstValueFrom(this.http.get<Horario[]>(`/api/v1/devices/${dispositivoId}/schedules`));
  crearHorario = (dispositivoId: number, h: HorarioSolicitud) =>
    firstValueFrom(this.http.post<Horario>(`/api/v1/devices/${dispositivoId}/schedules`, h));
  actualizarHorario = (dispositivoId: number, horarioId: number, h: HorarioSolicitud) =>
    firstValueFrom(this.http.put<Horario>(`/api/v1/devices/${dispositivoId}/schedules/${horarioId}`, h));
  eliminarHorario = (dispositivoId: number, horarioId: number) =>
    firstValueFrom(this.http.delete<void>(`/api/v1/devices/${dispositivoId}/schedules/${horarioId}`));
}
