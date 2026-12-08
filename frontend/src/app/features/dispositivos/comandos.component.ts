import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter } from 'rxjs';
import { Comando, ComandosApi } from '../../core/api/comandos.api';
import { formatearFechaHoraCR } from '../../core/format/formato-cr';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';

const ORIGEN: Record<string, string> = { manual: 'Manual', horario: 'Por horario', limite: 'Por límite' };
const ESTADO: Record<string, { texto: string; clase: string }> = {
  pendiente: { texto: 'Pendiente', clase: 'bg-slate-100 text-slate-700' },
  confirmado: { texto: 'Confirmado', clase: 'bg-emerald-50 text-emerald-800' },
  rechazado: { texto: 'Rechazado', clase: 'bg-red-50 text-red-800' },
  sin_respuesta: { texto: 'Sin respuesta', clase: 'bg-amber-50 text-amber-900' },
  sustituido: { texto: 'Sustituido', clase: 'bg-slate-100 text-slate-600' },
};
const TAMANO = 20;
const DIA_MS = 86_400_000;
const DESFASE_CR_MS = 6 * 3_600_000;

/** Fecha local de Costa Rica (AAAA-MM-DD) → inicio de ese día en UTC; `dias` desplaza el día. */
function inicioDiaUtc(fecha: string, dias = 0): string {
  return new Date(Date.parse(`${fecha}T00:00:00Z`) + DESFASE_CR_MS + dias * DIA_MS).toISOString();
}

/** Historial de órdenes del equipo (RF-31): fecha, acción, origen, resultado y motivo, filtrable por fechas locales. */
@Component({
  selector: 'app-comandos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="panel p-5 sm:p-6" aria-labelledby="comandos-titulo">
      <h2 id="comandos-titulo" class="font-semibold">Historial de órdenes</h2>
      <div class="mt-4 flex flex-wrap items-end gap-3">
        <div>
          <label for="comandos-desde" class="etiqueta">Desde</label>
          <input id="comandos-desde" type="date" class="campo" [value]="desde()" (input)="desde.set($any($event.target).value)" />
        </div>
        <div>
          <label for="comandos-hasta" class="etiqueta">Hasta</label>
          <input id="comandos-hasta" type="date" class="campo" [value]="hasta()" (input)="hasta.set($any($event.target).value)" />
        </div>
        <button type="button" class="btn-secundario" data-testid="filtrar-comandos" (click)="filtrar()">Filtrar</button>
      </div>
      @if (error(); as m) {
        <p class="error-campo" role="alert">{{ m }}</p>
      }

      @if (items().length) {
        <ul class="mt-4 divide-y divide-slate-100 rounded-lg border border-slate-200" aria-label="Órdenes">
          @for (c of items(); track c.comandoId) {
            <li data-testid="comando" class="flex flex-wrap items-start justify-between gap-2 px-4 py-3 text-sm">
              <span class="min-w-0">
                <span class="font-medium">{{ c.accion === 'encender' ? 'Encender' : 'Apagar' }}</span>
                <span class="text-slate-600"> · {{ origen(c.origen) }}</span>
                <span class="block text-xs text-slate-600 tabular-nums">{{ fecha(c.creadoUtc) }}{{ c.acuseTardio ? ' · acuse tardío' : '' }}</span>
                @if (c.motivo) {
                  <span class="block text-xs text-slate-600">{{ c.motivo }}</span>
                }
              </span>
              <span class="shrink-0 rounded-full px-2.5 py-0.5 text-xs font-medium" [class]="estado(c.estado).clase">{{ estado(c.estado).texto }}</span>
            </li>
          }
        </ul>
        @if (fallo()) {
          <p class="error-campo" role="alert">No se pudieron cargar más órdenes.</p>
        }
        @if (items().length < total()) {
          <button type="button" class="btn-texto mt-3" (click)="mas()" [disabled]="cargando()">Ver más</button>
        }
      } @else if (!cargando()) {
        <p class="mt-4 text-sm text-slate-600">{{ fallo() ? 'No se pudo cargar el historial.' : 'Sin órdenes en este período.' }}</p>
      }
    </section>
  `,
})
export class ComandosComponent implements OnInit {
  private readonly api = inject(ComandosApi);
  readonly dispositivoId = input.required<number>();

  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly items = signal<Comando[]>([]);
  protected readonly total = signal(0);
  protected readonly cargando = signal(true);
  protected readonly fallo = signal(false);
  protected readonly error = signal<string | null>(null);
  private filtro = { desdeUtc: null as string | null, hastaUtc: null as string | null };
  private pagina = 1;
  private consulta = 0;
  protected readonly fecha = formatearFechaHoraCR;
  protected readonly origen = (o: string) => ORIGEN[o] ?? o;
  protected readonly estado = (e: string) => ESTADO[e] ?? { texto: e, clase: 'bg-slate-100 text-slate-700' };

  constructor() {
    // Una orden de este equipo que cambia (de cualquier origen) se refleja sin recargar la página.
    inject(ConsumoRealtimeService)
      .comandos$.pipe(
        filter((e) => e.contexto === 'normal' && e.dispositivoId === this.dispositivoId()),
        takeUntilDestroyed(),
      )
      .subscribe(() => void this.cargar(1));
  }

  ngOnInit(): void {
    void this.cargar(1);
  }

  /** «Hasta» incluye el día completo: el rango pedido es [desde 00:00, hasta + 1 día 00:00) en hora local. */
  protected filtrar(): void {
    this.error.set(null);
    const d = this.desde();
    const h = this.hasta();
    if (d && h && h < d) {
      this.error.set('La fecha «hasta» no puede ser anterior a «desde».');
      return;
    }
    this.filtro = { desdeUtc: d ? inicioDiaUtc(d) : null, hastaUtc: h ? inicioDiaUtc(h, 1) : null };
    void this.cargar(1);
  }

  protected mas(): void {
    void this.cargar(this.pagina + 1);
  }

  private async cargar(pagina: number): Promise<void> {
    const n = ++this.consulta;
    this.cargando.set(true);
    this.fallo.set(false);
    try {
      const p = await this.api.listar({ dispositivoId: this.dispositivoId(), ...this.filtro, page: pagina, pageSize: TAMANO });
      if (n !== this.consulta) return;
      this.pagina = pagina;
      this.items.update((l) => (pagina === 1 ? p.items : [...l, ...p.items]));
      this.total.set(p.total);
    } catch {
      if (n !== this.consulta) return;
      this.fallo.set(true);
      // Las órdenes de otro rango no se dejan a la vista como si fueran de este.
      if (pagina === 1) {
        this.items.set([]);
        this.total.set(0);
      }
    } finally {
      if (n === this.consulta) this.cargando.set(false);
    }
  }
}
