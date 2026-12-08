import { Injectable, OnDestroy, computed, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { AlertaCreada } from '../api/alertas.api';
import { ConsumoApi, ResumenActual } from '../api/consumo.api';
import { AuthService } from '../auth/auth.service';
import { CacheLecturaService, Lectura } from '../offline/cache-lectura.service';

/** Evento `ConsumptionUpdated` (ConsumoActualizadoEvento); `contexto` es `normal` o `sim:{sesión}`. */
export interface ConsumoActualizado {
  dispositivoId: number;
  potenciaW: number;
  consumoHoyKWh: number;
  actualizadoUtc: string;
  contexto: string;
}

/** Evento `SensorStatusChanged` (EstadoSensorEvento); un estado con `desdeUtc` anterior al vigente se descarta. */
export interface EstadoSensorCambiado {
  dispositivoId: number;
  estadoSensor: string;
  revision: number;
  contexto: string;
  desdeUtc: string;
}

/** Evento `SimulationStatusChanged` (EstadoSimulacionEvento), solo para el grupo de la sesión. */
export interface EstadoSimulacionCambiado {
  id: string;
  estado: string;
  velocidadEfectiva: number | null;
  instanteVirtualUtc: string | null;
  ultimoTickConfirmado: number | null;
  instanteRealUtc: string;
}

/** Evento `CommandStatusChanged` (ComandoEvento). */
export interface ComandoCambiado {
  comandoId: string;
  dispositivoId: number;
  accion: string;
  origen: string;
  estado: string;
  estadoConfirmado: boolean | null;
  bloqueadoPorLimite: boolean;
  contexto: string;
}

/**
 * Avance de un comando: un aviso reordenado no lo retrocede. `sin_respuesta` y `sustituido` todavía pueden pasar a
 * `confirmado` o `rechazado` con un acuse tardío; esos dos son definitivos.
 */
const AVANCE: Record<string, number> = { pendiente: 0, sin_respuesta: 1, sustituido: 1, confirmado: 2, rechazado: 2 };

export type EstadoConexion = 'conectando' | 'conectado' | 'desconectado';

const REINTENTO_MS = 5000;
const NORMAL = 'normal';

type Evento = { tipo: 'consumo'; e: ConsumoActualizado } | { tipo: 'sensor'; e: EstadoSensorCambiado };

/**
 * Conexión SignalR de la PWA (RF-15). El hub exige el JWT de la sesión; el grupo del hogar lo decide el servidor.
 * Cada vez que conecta (o no logra conectar) consulta primero el resumen REST y recién después aplica los eventos que
 * llegaron mientras tanto, para no perder ni retroceder estados (los avisos del hub son de mejor esfuerzo). Si el resumen
 * no llega usa la copia guardada de la cuenta (RF-27). Al terminar la sesión se detiene y olvida todo.
 */
@Injectable({ providedIn: 'root' })
export class ConsumoRealtimeService implements OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly api = inject(ConsumoApi);
  private readonly cache = inject(CacheLecturaService);

  readonly ultimoEvento = signal<ConsumoActualizado | null>(null);
  readonly estado = signal<EstadoConexion>('conectando');
  /** Resumen REST más reciente (o la copia guardada si no se pudo consultar). */
  readonly resumen = signal<Lectura<ResumenActual> | null>(null);
  private readonly porDispositivo = signal<ReadonlyMap<number, ConsumoActualizado>>(new Map());
  private readonly porDispositivoSim = signal<ReadonlyMap<number, ConsumoActualizado>>(new Map());
  private readonly sensores = signal<ReadonlyMap<number, { estado: string; desde: number }>>(new Map());
  /** Última lectura de cada dispositivo del hogar (contexto normal), ordenadas por dispositivo. */
  readonly lecturas = computed(() => ordenar(this.porDispositivo()));
  /** Lecturas de la demostración a la que se unió esta conexión. */
  readonly lecturasSimulacion = computed(() => ordenar(this.porDispositivoSim()));
  /** Estado vigente del sensor de cada dispositivo según el hub o el último resumen. */
  readonly estadosSensor = computed(() => new Map([...this.sensores()].map(([id, s]) => [id, s.estado])) as ReadonlyMap<number, string>);
  private readonly simulacion = new Subject<EstadoSimulacionCambiado>();
  readonly estadosSimulacion$ = this.simulacion.asObservable();
  private readonly sensor = new Subject<EstadoSensorCambiado>();
  /** Cada estado de sensor del contexto normal que se aplicó (los descartados por viejos no se avisan). */
  readonly cambiosSensor$ = this.sensor.asObservable();
  private readonly porComando = signal<ReadonlyMap<string, ComandoCambiado>>(new Map());
  /** Último estado conocido de cada comando avisado por el hub (todos los contextos). */
  readonly comandos = this.porComando.asReadonly();
  private readonly comando = new Subject<ComandoCambiado>();
  /** Cada cambio de comando aplicado (los que retrocederían su estado no se avisan). */
  readonly comandos$ = this.comando.asObservable();
  private readonly alerta = new Subject<AlertaCreada>();
  /** Alertas nuevas de cualquier contexto del hogar (RF-19, RNF-07). */
  readonly alertasCreadas$ = this.alerta.asObservable();
  private readonly sincronizado = new Subject<void>();
  /** Cada vez que la conexión se pone al día con el servidor: los avisos perdidos mientras tanto se recuperan por REST. */
  readonly sincronizado$ = this.sincronizado.asObservable();

  private connection?: HubConnection;
  private activo = false;
  private reintento?: ReturnType<typeof setTimeout>;
  private sesionUnida: string | null = null;
  private pendientes: Evento[] | null = null;
  private generacion = 0;
  /** Solo la sincronización más reciente aplica su resumen: una respuesta vieja que llega tarde se descarta. */
  private secuencia = 0;
  private readonly suscripcion = this.auth.salida$.subscribe(() => void this.detener());
  /** Al volver la red del navegador se repone el resumen aunque el hub no haya llegado a caerse. */
  private readonly alVolver = () => {
    if (this.activo) void this.sincronizar();
  };

  /** El servidor rechazó o cerró la conexión: si la sesión fue revocada, la renovación lo confirma y la termina. */
  private verificarSesion(): void {
    if (this.auth.autenticado()) void this.auth.refrescar();
  }

  async start(): Promise<void> {
    if (this.activo) return;
    this.activo = true;
    window.addEventListener('online', this.alVolver);
    this.connection = this.crearConexion();
    await this.conectar();
  }

  /** Arranca la conexión o, si ya estaba abierta, vuelve a pedir el resumen (p. ej. tras agregar un equipo). */
  asegurarAlDia(): Promise<void> {
    return this.activo ? this.sincronizar() : this.start();
  }

  /** Detiene la conexión y olvida las lecturas (cambio o cierre de sesión). */
  async detener(): Promise<void> {
    this.activo = false;
    window.removeEventListener('online', this.alVolver);
    this.generacion++;
    clearTimeout(this.reintento);
    const c = this.connection;
    this.connection = undefined;
    this.sesionUnida = null;
    this.pendientes = null;
    this.porDispositivo.set(new Map());
    this.porDispositivoSim.set(new Map());
    this.sensores.set(new Map());
    this.porComando.set(new Map());
    this.resumen.set(null);
    this.ultimoEvento.set(null);
    this.estado.set('conectando');
    await c?.stop();
  }

  /**
   * Consulta el resumen REST y lo toma como base; los eventos que llegan mientras tanto se aplican después. Un
   * dispositivo que el resumen no trae (eliminado) pierde su lectura.
   */
  async sincronizar(): Promise<void> {
    const gen = this.generacion;
    const n = ++this.secuencia;
    this.pendientes ??= [];
    let r: Lectura<ResumenActual> | null = null;
    try {
      r = await this.cache.consultar('resumen', () => this.api.actual(), () => gen === this.generacion && n === this.secuencia);
    } catch {
      /* sin resumen ni copia: quedan los eventos */
    }
    if (gen !== this.generacion || n !== this.secuencia) return;
    if (r) {
      this.resumen.set(r);
      const ids = new Set(r.valor.dispositivos.map((d) => d.id));
      const lecturas = new Map([...this.porDispositivo()].filter(([id]) => ids.has(id)));
      const sensores = new Map([...this.sensores()].filter(([id]) => ids.has(id)));
      for (const d of r.valor.dispositivos) {
        if (d.ultimaLecturaUtc && d.potenciaW !== null && !masNueva(lecturas.get(d.id), d.ultimaLecturaUtc))
          lecturas.set(d.id, { dispositivoId: d.id, potenciaW: d.potenciaW, consumoHoyKWh: d.consumoHoyKWh, actualizadoUtc: d.ultimaLecturaUtc, contexto: NORMAL });
        // El resumen no trae desde cuándo: cualquier aviso posterior del hub lo reemplaza.
        if (!r.guardada || !sensores.has(d.id)) sensores.set(d.id, { estado: d.estadoSensor, desde: 0 });
      }
      this.porDispositivo.set(lecturas);
      this.sensores.set(sensores);
    }
    const eventos = this.pendientes ?? [];
    this.pendientes = null;
    for (const ev of eventos) this.aplicar(ev);
    this.sincronizado.next();
  }

  /** Entrada del hub para `ConsumptionUpdated`; durante una sincronización queda en espera. */
  recibirConsumo(e: ConsumoActualizado): void {
    this.encolarOAplicar({ tipo: 'consumo', e });
  }

  /** Entrada del hub para `SensorStatusChanged`. */
  recibirEstadoSensor(e: EstadoSensorCambiado): void {
    this.encolarOAplicar({ tipo: 'sensor', e });
  }

  /** Entrada del hub para `CommandStatusChanged`. */
  recibirComando(e: ComandoCambiado): void {
    const vigente = this.porComando().get(e.comandoId);
    if (vigente && (AVANCE[e.estado] ?? 0) < (AVANCE[vigente.estado] ?? 0)) return;
    this.porComando.update((m) => new Map(m).set(e.comandoId, e));
    this.comando.next(e);
  }

  /** Entrada del hub para `AlertCreated`. */
  recibirAlerta(e: AlertaCreada): void {
    this.alerta.next(e);
  }

  /** Registra una lectura; una más antigua que la vigente del mismo dispositivo se ignora. */
  registrar(evento: ConsumoActualizado): void {
    const destino = evento.contexto === NORMAL ? this.porDispositivo : this.porDispositivoSim;
    if (evento.contexto !== NORMAL && this.sesionUnida && evento.contexto !== `sim:${this.sesionUnida}`) return;
    if (masNueva(destino().get(evento.dispositivoId), evento.actualizadoUtc)) return;
    destino.update((m) => new Map(m).set(evento.dispositivoId, evento));
    if (evento.contexto === NORMAL) this.ultimoEvento.set(evento);
  }

  /** Recibe los eventos de una demostración del hogar; se repite al reconectar porque el servidor olvida los grupos. */
  async unirseSimulacion(id: string): Promise<void> {
    if (this.sesionUnida === id) return;
    if (this.sesionUnida) await this.salirSimulacion(this.sesionUnida);
    this.sesionUnida = id;
    this.porDispositivoSim.set(new Map());
    await this.invocar('UnirseSimulacion', id);
  }

  async salirSimulacion(id: string): Promise<void> {
    if (this.sesionUnida !== id) return;
    this.sesionUnida = null;
    this.porDispositivoSim.set(new Map());
    await this.invocar('SalirSimulacion', id);
  }

  ngOnDestroy(): void {
    this.suscripcion.unsubscribe();
    void this.detener();
  }

  private encolarOAplicar(ev: Evento): void {
    if (this.pendientes) this.pendientes.push(ev);
    else this.aplicar(ev);
  }

  private aplicar(ev: Evento): void {
    if (ev.tipo === 'consumo') {
      this.registrar(ev.e);
      return;
    }
    if (ev.e.contexto !== NORMAL) return;
    const desde = Date.parse(ev.e.desdeUtc);
    const vigente = this.sensores().get(ev.e.dispositivoId);
    if (vigente && vigente.desde > desde) return;
    this.sensores.update((m) => new Map(m).set(ev.e.dispositivoId, { estado: ev.e.estadoSensor, desde }));
    this.sensor.next(ev.e);
  }

  private async invocar(metodo: string, id: string): Promise<void> {
    const c = this.connection;
    if (c?.state !== HubConnectionState.Connected) return;
    try {
      await c.invoke(metodo, id);
    } catch {
      /* la sesión ya no existe o la conexión cayó: al reconectar se repite */
    }
  }

  private async conectar(): Promise<void> {
    const c = this.connection;
    if (!this.activo || !c) return;
    this.estado.set('conectando');
    try {
      await c.start();
      if (c !== this.connection) return;
      this.estado.set('conectado');
      await this.alReconectar();
    } catch (e) {
      if (c !== this.connection) return;
      this.estado.set('desconectado');
      if ((e as { statusCode?: number }).statusCode === 401) this.verificarSesion();
      // Sin hub igual se muestra el resumen o la copia guardada.
      if (!this.resumen()) await this.sincronizar();
      this.programarReintento();
    }
  }

  private async alReconectar(): Promise<void> {
    const sesion = this.sesionUnida;
    if (sesion) await this.connection?.invoke('UnirseSimulacion', sesion).catch(() => undefined);
    await this.sincronizar();
  }

  private crearConexion(): HubConnection {
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/energy', { accessTokenFactory: async () => (await this.auth.tokenVigente()) ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    // Un evento tardío de la conexión de la cuenta anterior no se mezcla con la nueva.
    const propia = () => connection === this.connection;
    connection.on('ConsumptionUpdated', (e: ConsumoActualizado) => propia() && this.recibirConsumo(e));
    connection.on('SensorStatusChanged', (e: EstadoSensorCambiado) => propia() && this.recibirEstadoSensor(e));
    connection.on('CommandStatusChanged', (e: ComandoCambiado) => propia() && this.recibirComando(e));
    connection.on('AlertCreated', (e: AlertaCreada) => propia() && this.recibirAlerta(e));
    connection.on('SimulationStatusChanged', (e: EstadoSimulacionCambiado) => propia() && this.simulacion.next(e));
    connection.onreconnecting(() => propia() && this.estado.set('conectando'));
    connection.onreconnected(() => {
      if (!propia()) return;
      this.estado.set('conectado');
      void this.alReconectar();
    });
    connection.onclose(() => {
      if (!propia()) return;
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

function ordenar(m: ReadonlyMap<number, ConsumoActualizado>): ConsumoActualizado[] {
  return [...m.values()].sort((a, b) => a.dispositivoId - b.dispositivoId);
}

/** La lectura vigente es posterior al instante dado (el nuevo dato retrocedería). */
function masNueva(vigente: ConsumoActualizado | undefined, instante: string): boolean {
  return !!vigente && Date.parse(vigente.actualizadoUtc) > Date.parse(instante);
}
