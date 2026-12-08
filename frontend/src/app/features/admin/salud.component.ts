import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { AdminApi } from '../../core/api/admin.api';
import { SaludAdmin } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { formatearHoraCR } from '../../core/format/formato-cr';
import { IconoComponent } from '../../shared/icono.component';

const INTERVALO_MS = 15_000;
type Nivel = 'ok' | 'mal' | 'desconocido';
const NIVEL: Record<string, Nivel> = { ok: 'ok', conectado: 'ok', error: 'mal', desconectado: 'mal' };
const TEXTO: Record<string, string> = { ok: 'Disponible', conectado: 'Conectado', error: 'No disponible', desconectado: 'Desconectado', desconocido: 'Sin supervisión todavía' };

/** Salud del sistema (XVI-F-7). Se actualiza cada 15 s como solicitud de fondo: no extiende la sesión. */
@Component({
  selector: 'app-admin-salud',
  imports: [IconoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="flex flex-wrap items-center justify-between gap-3">
      <h1 class="titulo-pagina">Salud del sistema</h1>
      <button type="button" class="btn-secundario" (click)="cargar(false)" [disabled]="cargando()"><app-icono nombre="recargar" [tamano]="18" />Actualizar</button>
    </header>
    @if (problema(); as p) {
      <p class="aviso-error mt-6" role="alert">{{ p }}</p>
    }
    @if (salud(); as s) {
      <ul class="panel mt-6 divide-y divide-slate-100">
        @for (c of componentes(); track c.nombre) {
          <li class="flex items-center justify-between gap-4 p-4">
            <span class="font-medium">{{ c.nombre }}</span>
            <span class="inline-flex items-center gap-2 text-sm font-medium" [class]="c.nivel === 'ok' ? 'text-emerald-800' : c.nivel === 'mal' ? 'text-red-800' : 'text-slate-600'">
              <span class="size-2 rounded-full" [class]="c.nivel === 'ok' ? 'bg-emerald-600' : c.nivel === 'mal' ? 'bg-red-700' : 'bg-slate-400'"></span>{{ c.texto }}
            </span>
          </li>
        }
        <li class="flex items-center justify-between gap-4 p-4">
          <span class="font-medium">Conexiones en tiempo real</span>
          <span class="text-sm font-semibold tabular-nums">{{ s.conexionesTiempoReal }}</span>
        </li>
      </ul>
      <p class="mt-3 text-sm text-slate-600" role="status">Consultado a las {{ hora(s.instanteUtc) }}. Se actualiza cada 15 segundos.</p>
    } @else if (!problema()) {
      <div class="panel mt-6 h-56 animate-pulse" aria-busy="true" aria-label="Cargando"></div>
    }
  `,
})
export class SaludComponent implements OnInit {
  private readonly api = inject(AdminApi);
  protected readonly salud = signal<SaludAdmin | null>(null);
  protected readonly problema = signal<string | null>(null);
  protected readonly cargando = signal(false);
  protected readonly hora = formatearHoraCR;
  protected readonly componentes = computed(() => {
    const s = this.salud();
    if (!s) return [];
    return ([['Backend', s.backend], ['SQL Server', s.sql], ['Broker MQTT', s.broker], ['Simulador', s.simulador]] as const).map(([nombre, v]) => ({
      nombre,
      nivel: NIVEL[v] ?? 'desconocido',
      texto: TEXTO[v] ?? v,
    }));
  });

  constructor() {
    const t = setInterval(() => void this.cargar(true), INTERVALO_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(t));
  }

  ngOnInit(): void {
    void this.cargar(false);
  }

  protected async cargar(fondo: boolean): Promise<void> {
    this.cargando.set(true);
    try {
      this.salud.set(await this.api.salud(fondo));
      this.problema.set(null);
    } catch (e) {
      this.problema.set(leerProblema(e).estado === 0 ? 'El backend no responde.' : leerProblema(e).titulo);
    } finally {
      this.cargando.set(false);
    }
  }
}
