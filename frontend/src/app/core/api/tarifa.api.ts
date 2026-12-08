import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { Periodo } from './consumo.api';

/** Tarifa del hogar (RF-20): colones por kWh, con proveedor, fuente y fecha de publicación (AAAA-MM-DD). */
export interface Tarifa {
  proveedor: string;
  precioKWh: number;
  fuente: string;
  fechaTarifa: string;
  actualizadoUtc: string;
}

export type TarifaSolicitud = Omit<Tarifa, 'actualizadoUtc'>;

/** Costo estimado del período (RF-21); sin tarifa, precio y costo son null. */
export interface CostoConsumo {
  periodo: Periodo;
  desdeUtc: string;
  hastaUtc: string;
  energiaKWh: number;
  precioKWh: number | null;
  costoCRC: number | null;
  proveedor: string | null;
  fuente: string | null;
  fechaTarifa: string | null;
}

/** Recomendación de ahorro (RF-22) con la condición que la activó. */
export interface Recomendacion {
  regla: string;
  dispositivoId: number;
  dispositivo: string;
  mensaje: string;
  condicion: string;
}

@Injectable({ providedIn: 'root' })
export class TarifaApi {
  private readonly http = inject(HttpClient);

  /** null si el hogar aún no registra tarifa (204). */
  obtener = () =>
    firstValueFrom(this.http.get<Tarifa>('/api/v1/tariff', { observe: 'response' }).pipe(map((r) => (r.status === 204 ? null : r.body))));

  guardar = (t: TarifaSolicitud) => firstValueFrom(this.http.put<Tarifa>('/api/v1/tariff', t));

  costo = (periodo: Periodo, fecha: string | null = null, sesion: string | null = null) => {
    let p = new HttpParams().set('period', periodo);
    if (fecha) p = p.set('date', fecha);
    if (sesion) p = p.set('sesionSimulacionId', sesion);
    return firstValueFrom(this.http.get<CostoConsumo>('/api/v1/consumption/cost', { params: p }));
  };

  recomendaciones = (sesion: string | null = null) =>
    firstValueFrom(
      this.http.get<Recomendacion[]>('/api/v1/recommendations', { params: sesion ? new HttpParams().set('sesionSimulacionId', sesion) : undefined }),
    );
}
