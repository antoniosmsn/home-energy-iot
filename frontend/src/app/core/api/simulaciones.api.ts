import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';

/** Estado: iniciando | activa | cerrada | interrumpida (RF-35). */
export interface Simulacion {
  id: string;
  estado: string;
  velocidadSolicitada: number;
  velocidadEfectiva: number | null;
  inicioVirtualUtc: string;
  instanteVirtualUtc: string | null;
  instanteRealUtc: string;
  finUtc: string | null;
  dispositivos: { dispositivoId: number; estadoSensor: string; escenario: string; ultimaLecturaUtc: string | null }[];
}

export interface SimulacionSolicitud {
  deviceIds: number[];
  velocidad: number;
  inicioVirtualUtc: string | null;
}

export const VELOCIDADES = [1, 60, 360, 1440] as const;

/** Demostraciones aceleradas del hogar de la sesión (XVI-F-5). */
@Injectable({ providedIn: 'root' })
export class SimulacionesApi {
  private readonly http = inject(HttpClient);

  crear = (s: SimulacionSolicitud) => firstValueFrom(this.http.post<Simulacion>('/api/v1/simulations', s));
  /** La vigente del hogar, o null (204) si no hay. */
  activa = () =>
    firstValueFrom(this.http.get<Simulacion>('/api/v1/simulations/active', { observe: 'response' }).pipe(map((r) => (r.status === 204 ? null : r.body))));
  obtener = (id: string) => firstValueFrom(this.http.get<Simulacion>(`/api/v1/simulations/${id}`));
  detener = (id: string) => firstValueFrom(this.http.post<Simulacion>(`/api/v1/simulations/${id}/stop`, null));
  eliminar = (id: string) => firstValueFrom(this.http.delete<void>(`/api/v1/simulations/${id}`));
}
