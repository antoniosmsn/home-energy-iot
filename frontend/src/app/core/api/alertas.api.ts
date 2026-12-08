import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** Alerta por límite diario (RF-18, RF-19). `diaLocal` es la fecha de Costa Rica (AAAA-MM-DD). */
export interface Alerta {
  alertaId: number;
  dispositivoId: number;
  dispositivo: string;
  sesionSimulacionId: string | null;
  diaLocal: string;
  limiteKWh: number;
  consumoKWh: number;
  creadaUtc: string;
  leida: boolean;
  leidaUtc: string | null;
}

/** Evento `AlertCreated` (AlertaEvento); `contexto` es `normal` o `sim:{sesión}`. */
export interface AlertaCreada {
  alertaId: number;
  dispositivoId: number;
  dispositivo: string;
  diaLocal: string;
  limiteKWh: number;
  consumoKWh: number;
  creadaUtc: string;
  contexto: string;
}

@Injectable({ providedIn: 'root' })
export class AlertasApi {
  private readonly http = inject(HttpClient);

  /** Historial del hogar; sin sesión, solo el contexto normal. */
  listar = (sesion: string | null = null) =>
    firstValueFrom(this.http.get<Alerta[]>('/api/v1/alerts', { params: sesion ? new HttpParams().set('sesionSimulacionId', sesion) : undefined }));

  marcarLeida = (id: number) => firstValueFrom(this.http.patch<void>(`/api/v1/alerts/${id}/read`, null));
}
