import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Dispositivo, DispositivoSolicitud, PerfilUsuario, TipoDispositivo } from './modelos';

/** Perfil y escenario con la revisión con que se pide el cambio (PUT /devices/{id}/profile). */
export interface PerfilSolicitud {
  potenciaBaseW: number;
  variacionPct: number;
  periodosUso: string;
  escenario: string;
  revision: number;
}

export interface PerfilActualizado {
  potenciaBaseW: number;
  variacionPct: number;
  periodosUso: string;
  escenario: string;
  revision: number;
}

/** Equipos del hogar de la sesión (XVI-F-3); el hogar sale del token, nunca de la URL. */
@Injectable({ providedIn: 'root' })
export class DispositivosApi {
  private readonly http = inject(HttpClient);

  listar = () => firstValueFrom(this.http.get<Dispositivo[]>('/api/v1/devices'));
  obtener = (id: number) => firstValueFrom(this.http.get<Dispositivo>(`/api/v1/devices/${id}`));
  crear = (d: DispositivoSolicitud) => firstValueFrom(this.http.post<Dispositivo>('/api/v1/devices', d));
  actualizar = (id: number, d: DispositivoSolicitud & { revision: number }) => firstValueFrom(this.http.put<Dispositivo>(`/api/v1/devices/${id}`, d));
  actualizarPerfil = (id: number, p: PerfilSolicitud) => firstValueFrom(this.http.put<PerfilActualizado>(`/api/v1/devices/${id}/profile`, p));
  guardarLimite = (id: number, l: { kWhDiarios: number; fuente: string | null }) =>
    firstValueFrom(this.http.put<Dispositivo>(`/api/v1/devices/${id}/limit`, l));
  guardarControl = (id: number, c: { controlRemotoHabilitado: boolean; apagadoAutomatico: boolean }) =>
    firstValueFrom(this.http.put<Dispositivo>(`/api/v1/devices/${id}/control`, c));
  eliminar = (id: number) => firstValueFrom(this.http.delete<void>(`/api/v1/devices/${id}`));
  tipos = () => firstValueFrom(this.http.get<TipoDispositivo[]>('/api/v1/device-types'));
  perfil = () => firstValueFrom(this.http.get<PerfilUsuario>('/api/v1/me'));
}
