import { Injectable, computed, inject, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { Alerta, AlertaCreada, AlertasApi } from '../api/alertas.api';
import { AuthService } from '../auth/auth.service';
import { ConsumoRealtimeService } from '../realtime/consumo-realtime.service';

/**
 * Alertas del contexto normal del hogar (RF-19): el historial y la cantidad de no leídas para la insignia del menú. Se
 * actualiza con `AlertCreated` y se recarga cada vez que el hub se pone al día (las alertas emitidas sin conexión no
 * llegan por el hub); una alerta repetida se cuenta una sola vez y una leída no vuelve a quedar sin leer.
 */
@Injectable({ providedIn: 'root' })
export class AlertasService {
  private readonly api = inject(AlertasApi);
  private readonly realtime = inject(ConsumoRealtimeService);
  private readonly porId = signal<ReadonlyMap<number, Alerta>>(new Map());
  readonly cargada = signal(false);
  /** Más recientes primero. */
  readonly lista = computed(() => [...this.porId().values()].sort((a, b) => Date.parse(b.creadaUtc) - Date.parse(a.creadaUtc) || b.alertaId - a.alertaId));
  readonly noLeidas = computed(() => this.lista().filter((a) => !a.leida).length);
  private suscripcion?: Subscription;
  private generacion = 0;

  constructor() {
    inject(AuthService).salida$.subscribe(() => {
      this.generacion++;
      this.suscripcion?.unsubscribe();
      this.suscripcion = undefined;
      this.porId.set(new Map());
      this.cargada.set(false);
    });
  }

  /** Escucha las alertas nuevas y carga el historial (una vez por sesión de la cuenta). */
  iniciar(): void {
    if (this.suscripcion) return;
    this.suscripcion = this.realtime.alertasCreadas$.subscribe((a) => this.agregar(a));
    const recargar = () => void this.cargar().catch(() => undefined);
    if (this.realtime.sincronizado$) this.suscripcion.add(this.realtime.sincronizado$.subscribe(recargar));
    recargar();
  }

  async cargar(): Promise<void> {
    const gen = this.generacion;
    const alertas = await this.api.listar();
    if (gen !== this.generacion) return;
    // Las que llegaron por el hub mientras tanto se conservan. Leída es definitiva: una respuesta que salió antes de
    // marcarla no la devuelve a no leída.
    this.porId.update((m) => {
      const n = new Map(m);
      for (const a of alertas) {
        const local = m.get(a.alertaId);
        n.set(a.alertaId, local?.leida && !a.leida ? { ...a, leida: true, leidaUtc: local.leidaUtc } : a);
      }
      return n;
    });
    this.cargada.set(true);
  }

  async marcarLeida(id: number): Promise<void> {
    await this.api.marcarLeida(id);
    const a = this.porId().get(id);
    if (a) this.porId.update((m) => new Map(m).set(id, { ...a, leida: true, leidaUtc: new Date().toISOString() }));
  }

  private agregar(e: AlertaCreada): void {
    if (e.contexto !== 'normal' || this.porId().has(e.alertaId)) return;
    const { contexto: _, ...datos } = e;
    this.porId.update((m) => new Map(m).set(e.alertaId, { ...datos, sesionSimulacionId: null, leida: false, leidaUtc: null }));
  }
}
