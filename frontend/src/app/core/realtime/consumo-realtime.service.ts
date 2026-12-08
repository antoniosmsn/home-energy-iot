import { Injectable, OnDestroy, computed, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';

/** Evento `ConsumptionUpdated` del hub `/hubs/energy` (payload ConsumoActualizadoEvento del backend). */
export interface ConsumoActualizado {
  dispositivoId: number;
  potenciaW: number;
  actualizadoUtc: string;
  contexto: string;
}

export type EstadoConexion = 'conectando' | 'conectado' | 'desconectado';

const REINTENTO_INICIAL_MS = 5000;

/**
 * Conexión SignalR de la PWA (RF-15). `withAutomaticReconnect` cubre las caídas después de conectar; si el
 * primer intento falla (backend aún sin levantar), se reintenta cada 5 s.
 */
@Injectable({ providedIn: 'root' })
export class ConsumoRealtimeService implements OnDestroy {
  readonly ultimoEvento = signal<ConsumoActualizado | null>(null);
  readonly estado = signal<EstadoConexion>('conectando');
  private readonly porDispositivo = signal<ReadonlyMap<number, ConsumoActualizado>>(new Map());
  /** Última lectura de cada dispositivo del hogar, ordenadas por dispositivo. */
  readonly lecturas = computed(() => [...this.porDispositivo().values()].sort((a, b) => a.dispositivoId - b.dispositivoId));

  private connection?: HubConnection;
  private iniciada = false;
  private destruido = false;
  private reintento?: ReturnType<typeof setTimeout>;

  async start(): Promise<void> {
    if (this.iniciada) return;
    this.iniciada = true;
    this.connection = this.crearConexion();
    await this.conectar();
  }

  /** Registra un evento; una lectura más antigua que la vigente del mismo dispositivo se ignora. */
  registrar(evento: ConsumoActualizado): void {
    const vigente = this.porDispositivo().get(evento.dispositivoId);
    if (vigente && Date.parse(vigente.actualizadoUtc) > Date.parse(evento.actualizadoUtc)) return;
    this.porDispositivo.update((m) => new Map(m).set(evento.dispositivoId, evento));
    this.ultimoEvento.set(evento);
  }

  ngOnDestroy(): void {
    this.destruido = true;
    clearTimeout(this.reintento);
    void this.connection?.stop();
  }

  private async conectar(): Promise<void> {
    if (this.destruido || !this.connection) return;
    this.estado.set('conectando');
    try {
      await this.connection.start();
      this.estado.set('conectado');
    } catch {
      this.estado.set('desconectado');
      this.programarReintento();
    }
  }

  private crearConexion(): HubConnection {
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/energy')
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    connection.on('ConsumptionUpdated', (evento: ConsumoActualizado) => this.registrar(evento));
    connection.onreconnecting(() => this.estado.set('conectando'));
    connection.onreconnected(() => this.estado.set('conectado'));
    connection.onclose(() => {
      this.estado.set('desconectado');
      this.programarReintento();
    });
    return connection;
  }

  private programarReintento(): void {
    if (this.destruido) return;
    clearTimeout(this.reintento);
    this.reintento = setTimeout(() => void this.conectar(), REINTENTO_INICIAL_MS);
  }
}
