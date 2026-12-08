import { Injectable, OnDestroy, computed, inject, signal } from '@angular/core';
import { Simulacion, SimulacionesApi } from '../api/simulaciones.api';
import { AuthService } from '../auth/auth.service';
import { ConsumoRealtimeService, EstadoSimulacionCambiado } from '../realtime/consumo-realtime.service';

const VIGENTES = ['iniciando', 'activa'];

/**
 * Demostración vigente del hogar (RF-35), compartida por la banda «Simulación acelerada» del marco y la pantalla de
 * simulación. Mientras haya una, la conexión en tiempo real se une a su grupo y aplica sus cambios de estado; un aviso
 * con instante real anterior al último aplicado se descarta.
 */
@Injectable({ providedIn: 'root' })
export class SimulacionActivaService implements OnDestroy {
  private readonly api = inject(SimulacionesApi);
  private readonly realtime = inject(ConsumoRealtimeService);
  private readonly auth = inject(AuthService);

  /** La sesión que se está mostrando (vigente o recién terminada). */
  readonly actual = signal<Simulacion | null>(null);
  readonly vigente = computed(() => {
    const s = this.actual();
    return s && VIGENTES.includes(s.estado) ? s : null;
  });

  /** Cambia al terminar la sesión: una consulta en curso de la cuenta anterior se descarta. */
  private generacion = 0;
  /** Cambia con cada `establecer`: una consulta que empezó antes ya no sabe cuál es la sesión vigente. */
  private cambios = 0;
  private readonly subs = [
    this.realtime.estadosSimulacion$.subscribe((e) => this.aplicar(e)),
    this.auth.salida$.subscribe(() => {
      this.generacion++;
      this.actual.set(null);
    }),
  ];

  /** Consulta la vigente del hogar; si no hay, conserva una terminada que se esté mostrando. */
  async cargar(): Promise<Simulacion | null> {
    const generacion = this.generacion;
    const cambios = this.cambios;
    const s = await this.api.activa();
    if (generacion !== this.generacion || cambios !== this.cambios) return this.vigente();
    if (s || this.vigente()) this.establecer(s);
    return s;
  }

  establecer(s: Simulacion | null): void {
    this.cambios++;
    const previa = this.actual();
    if (previa && previa.id !== s?.id) void this.realtime.salirSimulacion(previa.id);
    this.actual.set(s);
    if (s) void this.realtime.unirseSimulacion(s.id);
  }

  ngOnDestroy(): void {
    this.subs.forEach((s) => s.unsubscribe());
  }

  private aplicar(e: EstadoSimulacionCambiado): void {
    const s = this.actual();
    if (!s || s.id !== e.id || Date.parse(e.instanteRealUtc) < Date.parse(s.instanteRealUtc)) return;
    this.cambios++;
    this.actual.set({
      ...s,
      estado: e.estado,
      velocidadEfectiva: e.velocidadEfectiva ?? s.velocidadEfectiva,
      instanteVirtualUtc: e.instanteVirtualUtc ?? s.instanteVirtualUtc,
      instanteRealUtc: e.instanteRealUtc,
    });
  }
}
