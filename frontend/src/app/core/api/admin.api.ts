import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { FONDO } from '../auth/auth.interceptor';
import { EventoBitacora, Pagina, SaludAdmin, TipoAdmin, TipoSolicitud, UsuarioAdmin } from './modelos';

const ADMIN = '/api/v1/admin';

/** Operaciones del administrador (XVI-F-7, RF-34); ninguna expone consumo de los hogares. */
@Injectable({ providedIn: 'root' })
export class AdminApi {
  private readonly http = inject(HttpClient);

  usuarios = (page: number, pageSize: number) => firstValueFrom(this.http.get<Pagina<UsuarioAdmin>>(`${ADMIN}/users`, { params: { page, pageSize } }));
  cambiarEstadoUsuario = (id: number, activo: boolean) => firstValueFrom(this.http.patch<void>(`${ADMIN}/users/${id}/status`, { activo }));
  tipos = () => firstValueFrom(this.http.get<TipoAdmin[]>(`${ADMIN}/device-types`));
  crearTipo = (t: TipoSolicitud) => firstValueFrom(this.http.post<TipoAdmin>(`${ADMIN}/device-types`, t));
  actualizarTipo = (id: number, t: TipoSolicitud) => firstValueFrom(this.http.put<TipoAdmin>(`${ADMIN}/device-types/${id}`, t));
  cambiarEstadoTipo = (id: number, activo: boolean) => firstValueFrom(this.http.patch<void>(`${ADMIN}/device-types/${id}/status`, { activo }));
  /** `fondo`: actualización automática que no extiende la sesión. */
  salud = (fondo = false) => firstValueFrom(this.http.get<SaludAdmin>(`${ADMIN}/health`, { context: new HttpContext().set(FONDO, fondo) }));
  bitacora = (page: number, pageSize: number) => firstValueFrom(this.http.get<Pagina<EventoBitacora>>(`${ADMIN}/logs`, { params: { page, pageSize } }));
}
