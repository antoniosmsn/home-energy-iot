import { Injectable, OnDestroy, computed, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { AuthService } from '../auth/auth.service';

/** Evento `ConsumptionUpdated` del hub `/hubs/energy` (payload ConsumoActualizadoEvento del backend). */
export interface ConsumoActualizado {
  dispositivoId: number;
  potenciaW: number;
  actualizadoUtc: string;
  contexto: string;
}

export type EstadoConexion = 'conectando' | 'conectado' | 'desconectado';

const REINTENTO_MS = 5000;

/**
 * Conexión SignalR de la PWA (RF-15). El hub exige el JWT de la sesión (`accessTokenFactory`); el grupo del hogar lo
 * decide el servidor. `withAutomaticReconnect` cubre caídas después de conectar; si un intento falla se reintenta cada
 * 5 s. Al terminar la sesión se detiene y se borran las lecturas, que pertenecen a la cuenta.
 */
@Injectable({ providedIn: 'root' })
export class ConsumoRealtimeService implements OnDestroy {
  private readonly auth = inject(AuthService);
  readonly ultimoEvento = signal<ConsumoActualizado | null>(null);
  readonly estado = signal<EstadoConexion>('conectando');
  private readonly porDispositivo = signal<ReadonlyMap<number, ConsumoActualizado>>(new Map());
  /** Última lectura de cada dispositivo del hogar, ordenadas por dispositivo. */
  readonly lecturas = computed(() => [...this.porDispositivo().values()].sort((a, b) => a.dispositivoId - b.dispositivoId));

  private connection?: HubConnection;
  private activo = false;
  private reintento?: ReturnType<typeof setTimeout>;
  private readonly suscripcion = this.auth.salida$.subscribe(() => void this.detener());

  /** El servidor rechazó o cerró la conexión: si la sesión fue revocada, la renovación lo confirma y la termina. */
  private verificarSesion(): void {
    if (this.auth.autenticado()) void this.auth.refrescar();
  }

  async start(): Promise<void> {
    if (this.activo) return;
    this.activo = true;
    this.connection = this.crearConexion();
    await this.conectar();
  }

  /** Detiene la conexión y olvida las lecturas (cambio o cierre de sesión). */
  async detener(): Promise<void> {
    this.activo = false;
    clearTimeout(this.reintento);
    const c = this.connection;
    this.connection = undefined;
    this.porDispositivo.set(new Map());
    this.ultimoEvento.set(null);
    this.estado.set('conectando');
    await c?.stop();
  }

  /** Registra un evento; una lectura más antigua que la vigente del mismo dispositivo se ignora. */
  registrar(evento: ConsumoActualizado): void {
    const vigente = this.porDispositivo().get(evento.dispositivoId);
    if (vigente && Date.parse(vigente.actualizadoUtc) > Date.parse(evento.actualizadoUtc)) return;
    this.porDispositivo.update((m) => new Map(m).set(evento.dispositivoId, evento));
    this.ultimoEvento.set(evento);
  }

  ngOnDestroy(): void {
    this.suscripcion.unsubscribe();
    void this.detener();
  }

  private async conectar(): Promise<void> {
    const c = this.connection;
    if (!this.activo || !c) return;
    this.estado.set('conectando');
    try {
      await c.start();
      if (c === this.connection) this.estado.set('conectado');
    } catch (e) {
      if (c !== this.connection) return;
      this.estado.set('desconectado');
      if ((e as { statusCode?: number }).statusCode === 401) this.verificarSesion();
      this.programarReintento();
    }
  }

  private crearConexion(): HubConnection {
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/energy', { accessTokenFactory: async () => (await this.auth.tokenVigente()) ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    connection.on('ConsumptionUpdated', (evento: ConsumoActualizado) => {
      // Un evento tardío de la conexión de la cuenta anterior no se mezcla con la nueva.
      if (connection === this.connection) this.registrar(evento);
    });
    connection.onreconnecting(() => connection === this.connection && this.estado.set('conectando'));
    connection.onreconnected(() => connection === this.connection && this.estado.set('conectado'));
    connection.onclose(() => {
      if (connection !== this.connection) return;
      this.estado.set('desconectado');
      this.verificarSesion();
      this.programarReintento();
    });
    return connection;
  }

  private programarReintento(): void {
    if (!this.activo) return;
    clearTimeout(this.reintento);
    this.reintento = setTimeout(() => void this.conectar(), REINTENTO_MS);
  }
}
