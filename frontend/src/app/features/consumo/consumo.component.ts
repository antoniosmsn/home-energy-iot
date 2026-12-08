import { ChangeDetectionStrategy, Component, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ComparacionConsumo, ConsumoApi, HistorialConsumo, Periodo } from '../../core/api/consumo.api';
import { fechaLocalCR, formatearEnergiaKWh, formatearFechaCR, formatearPorcentaje } from '../../core/format/formato-cr';
import { CacheLecturaService, Lectura } from '../../core/offline/cache-lectura.service';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { BarrasComponent } from '../../shared/barras.component';
import { IconoComponent } from '../../shared/icono.component';
import { RELOJ } from '../../shared/reloj';
import { barrasDe, resumenDe } from './serie';

/** Consumo por día o mes (RF-13), comparación entre equipos (RF-14) incluidos los archivados (RF-28). */
@Component({
  selector: 'app-consumo',
  imports: [BarrasComponent, IconoComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1 class="titulo-pagina">Consumo</h1>
        @if (sesion) {
          <p class="mt-1 text-sm text-slate-600">
            Demostración acelerada · <a routerLink="/simulation" class="font-medium text-acento underline-offset-2 hover:underline">volver a la simulación</a>
          </p>
        }
      </div>
      <div class="flex w-full flex-col gap-2 sm:w-auto sm:flex-row sm:items-center">
        <div class="inline-flex self-start rounded-lg border border-slate-300 bg-white p-0.5" role="group" aria-label="Período">
          @for (p of periodos; track p.valor) {
            <button type="button" [attr.data-testid]="'periodo-' + p.valor" [attr.aria-pressed]="periodo() === p.valor" (click)="elegirPeriodo(p.valor)"
              class="min-h-10 rounded-md px-4 text-sm font-medium transition-colors duration-150"
              [class]="periodo() === p.valor ? 'bg-acento text-white' : 'text-slate-700 hover:bg-slate-100'">{{ p.texto }}</button>
          }
        </div>
        <div class="flex items-center gap-2">
          <button type="button" class="btn-secundario shrink-0 px-3" (click)="mover(-1)" [attr.aria-label]="periodo() === 'day' ? 'Día anterior' : 'Mes anterior'">
            <app-icono nombre="atras" [tamano]="18" />
          </button>
          <label class="sr-only" for="fecha">{{ periodo() === 'day' ? 'Día' : 'Mes' }}</label>
          <input id="fecha" class="campo min-w-0 flex-1 sm:w-44 sm:flex-none" [type]="periodo() === 'day' ? 'date' : 'month'" [value]="periodo() === 'day' ? fecha() : fecha().slice(0, 7)"
            (change)="elegirFecha($any($event.target).value)" />
          <button type="button" class="btn-secundario shrink-0 px-3" (click)="mover(1)" [attr.aria-label]="periodo() === 'day' ? 'Día siguiente' : 'Mes siguiente'">
            <app-icono nombre="adelante" [tamano]="18" />
          </button>
        </div>
      </div>
    </header>

    @if (guardada(); as g) {
      <p data-testid="copia-guardada" role="status" class="mt-4 rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-900">
        Información guardada · última actualización {{ g }}
      </p>
    }
    @if (error()) {
      <p class="aviso-error mt-4" role="alert">No se pudo consultar el consumo y no hay información guardada de este período.</p>
    }

    <section class="panel mt-6 p-5 sm:p-6" aria-labelledby="serie-titulo" [attr.aria-busy]="cargando()">
      <div class="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="serie-titulo" class="text-sm font-medium text-slate-600">{{ periodo() === 'day' ? 'Energía por hora' : 'Energía por día' }}</h2>
        @if (historial(); as h) {
          <p class="text-xs text-slate-600">{{ textoCobertura() }}</p>
        }
      </div>
      @if (historial(); as h) {
        <p class="mt-1 font-semibold tracking-tight tabular-nums" data-testid="total">
          <span class="text-4xl">{{ numeroTotal() }}</span><span class="text-xl text-slate-500"> kWh</span>
        </p>
        <div class="mt-5">
          <app-barras [puntos]="barras()" [titulo]="tituloGrafico()" [resumen]="resumen()" />
        </div>
      } @else if (cargando()) {
        <div class="mt-3 h-52 animate-pulse rounded-lg bg-slate-100" aria-label="Cargando consumo"></div>
      }
    </section>

    <section class="mt-8" aria-labelledby="comparacion-titulo">
      <h2 id="comparacion-titulo" class="text-lg font-semibold">Por equipo</h2>
      @if (comparacion(); as c) {
        @if (c.dispositivos.length) {
          <ul class="panel mt-3 divide-y divide-slate-100" data-testid="comparacion">
            @for (d of c.dispositivos; track d.id) {
              <li class="p-4">
                <div class="flex items-baseline justify-between gap-4">
                  <span class="min-w-0 truncate font-medium text-slate-900">
                    {{ d.nombre }}
                    @if (d.archivado) {
                      <span class="ml-1.5 rounded-full bg-slate-100 px-2 py-0.5 align-middle text-xs font-medium text-slate-700">Archivado</span>
                    }
                  </span>
                  @if (d.sinLecturas) {
                    <span class="shrink-0 text-sm text-slate-500">Sin lecturas</span>
                  } @else {
                    <span class="shrink-0 text-right tabular-nums">
                      <span class="font-semibold">{{ porcentaje(d.porcentaje) }}</span>
                      <span class="ml-2 text-sm text-slate-600">{{ energia(d.energiaKWh) }}</span>
                    </span>
                  }
                </div>
                @if (!d.sinLecturas) {
                  <div class="mt-2 h-1.5 overflow-hidden rounded-full bg-slate-100" aria-hidden="true">
                    <div class="h-full rounded-full" [class]="d.archivado ? 'bg-slate-400' : 'bg-acento'" [style.width.%]="d.porcentaje"></div>
                  </div>
                }
              </li>
            }
          </ul>
        } @else {
          <p class="panel mt-3 p-5 text-sm text-slate-600">No hay equipos con consumo en este período.</p>
        }
      }
    </section>
  `,
})
export class ConsumoComponent implements OnInit {
  private readonly api = inject(ConsumoApi);
  private readonly cache = inject(CacheLecturaService);
  private readonly reloj = inject(RELOJ);
  private readonly ruta = inject(ActivatedRoute);

  protected readonly periodos: { valor: Periodo; texto: string }[] = [
    { valor: 'day', texto: 'Día' },
    { valor: 'month', texto: 'Mes' },
  ];
  /** Sesión de demostración a consultar (`?sesion=`); sin ella, el contexto normal. */
  protected readonly sesion = this.ruta.snapshot.queryParamMap.get('sesion');
  protected readonly periodo = signal<Periodo>('day');
  protected readonly fecha = signal(this.ruta.snapshot.queryParamMap.get('date') ?? fechaLocalCR(this.reloj()));
  protected readonly cargando = signal(true);
  protected readonly error = signal(false);
  private readonly lecturaHistorial = signal<Lectura<HistorialConsumo> | null>(null);
  private readonly lecturaComparacion = signal<Lectura<ComparacionConsumo> | null>(null);
  protected readonly historial = computed(() => this.lecturaHistorial()?.valor ?? null);
  protected readonly comparacion = computed(() => this.lecturaComparacion()?.valor ?? null);
  private consulta = 0;
  private readonly enLinea = inject(ConectividadService).enLinea;
  private estabaEnLinea = this.enLinea();

  constructor() {
    // Al volver la red se consulta de nuevo: la copia guardada se sustituye solo con una respuesta válida (RF-27).
    effect(() => {
      const ahora = this.enLinea();
      if (ahora && !this.estabaEnLinea) untracked(() => void this.cargar());
      this.estabaEnLinea = ahora;
    });
  }

  protected readonly guardada = computed(() => {
    const g = [this.lecturaHistorial(), this.lecturaComparacion()].find((l) => l?.guardada);
    return g ? `${formatearFechaCR(g.guardadoUtc)}${g.desactualizada ? ' · puede estar desactualizada' : ''}` : null;
  });
  protected readonly barras = computed(() => (this.historial() ? barrasDe(this.historial()!) : []));
  protected readonly resumen = computed(() => (this.historial() ? resumenDe(this.historial()!) : ''));
  protected readonly numeroTotal = computed(() => formatearEnergiaKWh(this.historial()?.energiaKWh ?? 0).replace(' kWh', ''));
  protected readonly tituloGrafico = computed(() => (this.periodo() === 'day' ? `Energía por hora del ${this.fecha()}` : `Energía por día de ${this.fecha().slice(0, 7)}`));
  protected readonly textoCobertura = computed(() => {
    const c = this.historial()?.cobertura ?? 0;
    return c >= 1 ? 'Datos completos del tiempo transcurrido' : `Datos registrados: ${formatearPorcentaje(c * 100)} del tiempo transcurrido`;
  });

  protected readonly energia = formatearEnergiaKWh;
  protected readonly porcentaje = formatearPorcentaje;

  ngOnInit(): void {
    void this.cargar();
  }

  protected elegirPeriodo(p: Periodo): void {
    if (p === this.periodo()) return;
    this.periodo.set(p);
    void this.cargar();
  }

  protected elegirFecha(valor: string): void {
    if (!valor) return;
    this.fecha.set(valor.length === 7 ? `${valor}-01` : valor);
    void this.cargar();
  }

  protected mover(delta: number): void {
    const [a, m, d] = this.fecha().split('-').map(Number);
    const f = this.periodo() === 'day' ? new Date(Date.UTC(a, m - 1, d + delta)) : new Date(Date.UTC(a, m - 1 + delta, 1));
    this.fecha.set(f.toISOString().slice(0, 10));
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    const n = ++this.consulta;
    const [p, f, s] = [this.periodo(), this.fecha(), this.sesion];
    const clave = `${s ?? 'normal'}:${p}:${f}`;
    this.cargando.set(true);
    this.error.set(false);
    const [h, c] = await Promise.allSettled([
      this.cache.consultar(`historial:${clave}`, () => this.api.historial(p, f, s)),
      this.cache.consultar(`comparacion:${clave}`, () => this.api.comparacion(p, f, s)),
    ]);
    if (n !== this.consulta) return;
    this.lecturaHistorial.set(h.status === 'fulfilled' ? h.value : null);
    this.lecturaComparacion.set(c.status === 'fulfilled' ? c.value : null);
    this.error.set(h.status === 'rejected' && c.status === 'rejected');
    this.cargando.set(false);
  }
}
