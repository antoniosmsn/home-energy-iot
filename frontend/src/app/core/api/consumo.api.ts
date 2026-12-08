import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

// Consultas de consumo (XVI-F-4). Energía en kWh y potencia en W (RF-10).

export type Periodo = 'day' | 'month';

/** Un equipo en el resumen actual; `potenciaW` es null si su última lectura ya no es vigente. */
export interface ConsumoDispositivoActual {
  id: number;
  nombre: string;
  potenciaW: number | null;
  consumoHoyKWh: number;
  estadoSensor: string;
  estadoConfirmado: boolean | null;
  ultimaLecturaUtc: string | null;
}

export interface ResumenActual {
  actualizadoUtc: string;
  totalPotenciaW: number;
  parcial: boolean;
  dispositivos: ConsumoDispositivoActual[];
}

/** `fecha`: hora local con desplazamiento (día) o AAAA-MM-DD (mes). */
export interface PuntoSerie {
  fecha: string;
  energiaKWh: number;
}

export interface HistorialConsumo {
  periodo: Periodo;
  desdeUtc: string;
  hastaUtc: string;
  energiaKWh: number;
  series: PuntoSerie[];
  /** Fracción integrada del tiempo transcurrido (0–1). */
  cobertura: number;
}

export interface ParticipacionDispositivo {
  id: number;
  nombre: string;
  energiaKWh: number;
  porcentaje: number;
  archivado: boolean;
  sinLecturas: boolean;
}

export interface ComparacionConsumo {
  energiaTotalKWh: number;
  dispositivos: ParticipacionDispositivo[];
}

/** Consumo del hogar de la sesión; `sesion` consulta una demostración en lugar del contexto normal. */
@Injectable({ providedIn: 'root' })
export class ConsumoApi {
  private readonly http = inject(HttpClient);

  actual = () => firstValueFrom(this.http.get<ResumenActual>('/api/v1/consumption/current'));
  historial = (periodo: Periodo, fecha: string, sesion: string | null) =>
    firstValueFrom(this.http.get<HistorialConsumo>('/api/v1/consumption/history', { params: parametros(periodo, fecha, sesion) }));
  comparacion = (periodo: Periodo, fecha: string, sesion: string | null) =>
    firstValueFrom(this.http.get<ComparacionConsumo>('/api/v1/consumption/comparison', { params: parametros(periodo, fecha, sesion) }));
}

function parametros(periodo: Periodo, fecha: string, sesion: string | null): HttpParams {
  const p = new HttpParams().set('period', periodo).set('date', fecha);
  return sesion ? p.set('sesionSimulacionId', sesion) : p;
}
