import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Dispositivo, DispositivoSolicitud, PerfilUsuario, TipoDispositivo } from './modelos';

/** Equipos del hogar de la sesión (XVI-F-3); el hogar sale del token, nunca de la URL. */
@Injectable({ providedIn: 'root' })
export class DispositivosApi {
  private readonly http = inject(HttpClient);

  listar = () => firstValueFrom(this.http.get<Dispositivo[]>('/api/v1/devices'));
  obtener = (id: number) => firstValueFrom(this.http.get<Dispositivo>(`/api/v1/devices/${id}`));
  crear = (d: DispositivoSolicitud) => firstValueFrom(this.http.post<Dispositivo>('/api/v1/devices', d));
  actualizar = (id: number, d: DispositivoSolicitud & { revision: number }) => firstValueFrom(this.http.put<Dispositivo>(`/api/v1/devices/${id}`, d));
  eliminar = (id: number) => firstValueFrom(this.http.delete<void>(`/api/v1/devices/${id}`));
  tipos = () => firstValueFrom(this.http.get<TipoDispositivo[]>('/api/v1/device-types'));
  perfil = () => firstValueFrom(this.http.get<PerfilUsuario>('/api/v1/me'));
}
