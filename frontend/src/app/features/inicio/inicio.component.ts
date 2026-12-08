import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { formatearHoraCR, formatearNumero } from '../../core/format/formato-cr';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { IconoComponent } from '../../shared/icono.component';
import { RELOJ, UMBRAL_DESACTUALIZADA_MS } from '../../shared/reloj';

interface Fila {
  id: number;
  nombre: string;
  detalle: string;
  potencia: string | null;
  hora: string | null;
  actual: boolean;
  previa: string | null;
}

/** Inicio del hogar (RF-12, RF-15): potencia actual por equipo y del hogar, en tiempo real. */
@Component({
  selector: 'app-inicio',
  imports: [RouterLink, IconoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="flex flex-wrap items-center justify-between gap-3">
      <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
        <h1 class="titulo-pagina">Mi hogar</h1>
        <span class="rounded-full border border-slate-300 px-2.5 py-0.5 text-xs font-medium text-slate-600">Datos simulados</span>
      </div>
      <span data-testid="estado-conexion" role="status"
        class="inline-flex items-center gap-2 rounded-full px-3 py-1 text-sm font-medium"
        [class]="estado() === 'conectado' ? 'bg-emerald-50 text-emerald-800' : estado() === 'conectando' ? 'bg-slate-100 text-slate-700' : 'bg-red-50 text-red-800'">
        <span class="size-2 rounded-full" [class]="estado() === 'conectado' ? 'bg-emerald-600' : estado() === 'conectando' ? 'bg-slate-400' : 'bg-red-700'"></span>
        {{ textoEstado() }}
      </span>
    </header>

    <section aria-labelledby="potencia-titulo" class="panel mt-6 p-6 sm:p-8">
      <h2 id="potencia-titulo" class="flex items-center gap-2 text-sm font-medium text-slate-600">
        @if (hayActual() && estado() === 'conectado') {
          <span class="relative flex size-2.5" aria-hidden="true">
            <span class="absolute inline-flex size-full animate-ping rounded-full bg-energia opacity-60"></span>
            <span class="relative inline-flex size-2.5 rounded-full bg-energia"></span>
          </span>
        }
        Potencia actual del hogar
      </h2>
      @if (hayActual()) {
        <p class="mt-2 font-semibold tracking-tight text-slate-900 tabular-nums" aria-live="polite">
          <span data-testid="potencia-total"><span class="text-5xl sm:text-6xl">{{ total() }}</span><span class="text-2xl text-slate-500 sm:text-3xl"> W</span></span>
        </p>
      } @else {
        <p class="mt-2 text-4xl font-semibold tracking-tight text-slate-400 sm:text-5xl" data-testid="sin-lecturas">Sin lecturas</p>
      }
      <p class="mt-3 text-sm text-slate-600">
        @if (filas().length) {
          {{ conLectura() }} de {{ filas().length }} equipos con lectura
          @if (ultima(); as u) {
            · Última lectura {{ u }}
          }
        } @else if (!cargando()) {
          Esperando la primera muestra del simulador.
        }
      </p>
    </section>

    <section aria-labelledby="equipos-titulo" class="mt-8">
      <div class="flex items-center justify-between">
        <h2 id="equipos-titulo" class="text-lg font-semibold">Equipos</h2>
        <a routerLink="/devices/new" class="btn-texto"><app-icono nombre="mas" [tamano]="18" />Agregar</a>
      </div>

      @if (error()) {
        <p class="aviso-error mt-3" role="alert">No se pudo cargar la lista de equipos. Las lecturas en tiempo real siguen llegando.</p>
      }

      @if (cargando()) {
        <ul class="panel mt-3 divide-y divide-slate-100" aria-busy="true" aria-label="Cargando equipos">
          @for (i of [1, 2, 3]; track i) {
            <li class="flex items-center justify-between p-4"><span class="h-4 w-40 animate-pulse rounded bg-slate-200"></span><span class="h-4 w-16 animate-pulse rounded bg-slate-200"></span></li>
          }
        </ul>
      } @else if (filas().length) {
        <ul class="panel mt-3 divide-y divide-slate-100">
          @for (f of filas(); track f.id) {
            <li>
              <a [routerLink]="['/devices', f.id]" class="flex items-center justify-between gap-4 p-4 transition-colors duration-150 hover:bg-slate-50">
                <span class="min-w-0">
                  <span class="block truncate font-medium text-slate-900">{{ f.nombre }}</span>
                  <span class="block truncate text-sm text-slate-600">{{ f.detalle }}</span>
                </span>
                <span class="shrink-0 text-right">
                  @if (f.potencia) {
                    <span class="block font-semibold tabular-nums" [class.text-slate-500]="!f.actual" [attr.data-testid]="'potencia-dispositivo-' + f.id">{{ f.potencia }}</span>
                    <span class="block text-xs" [class]="f.actual ? 'text-slate-600' : 'font-medium text-amber-800'" [attr.data-testid]="'estado-lectura-' + f.id">
                      {{ f.actual ? 'Última lectura ' + f.hora : 'Desactualizada · ' + f.hora }}
                    </span>
                  } @else if (f.previa) {
                    <span class="block text-sm text-slate-600">Esperando lectura</span>
                    <span class="block text-xs text-slate-600">Última guardada {{ f.previa }}</span>
                  } @else {
                    <span class="block text-sm text-slate-500">Sin lecturas</span>
                  }
                </span>
              </a>
            </li>
          }
        </ul>
      } @else {
        <div class="panel mt-3 flex flex-col items-start gap-3 p-6">
          <p class="font-medium">Aún no registra equipos</p>
          <p class="text-sm text-slate-600">Agregue su refrigeradora, televisor u otro equipo para ver cuánto consume cada uno.</p>
          <a routerLink="/devices/new" class="btn-primario"><app-icono nombre="mas" [tamano]="18" />Agregar equipo</a>
        </div>
      }
    </section>
  `,
})
export class InicioComponent implements OnInit {
  private readonly realtime = inject(ConsumoRealtimeService);
  private readonly api = inject(DispositivosApi);
  private readonly reloj = inject(RELOJ);
  private readonly ahora = signal(this.reloj());

  protected readonly estado = this.realtime.estado;
  protected readonly cargando = signal(true);
  protected readonly error = signal(false);
  private readonly equipos = signal<Dispositivo[]>([]);

  protected readonly textoEstado = computed(() => ({ conectado: 'En línea', conectando: 'Conectando…', desconectado: 'Sin conexión' })[this.estado()]);

  protected readonly filas = computed<Fila[]>(() => {
    const lecturas = new Map(this.realtime.lecturas().map((l) => [l.dispositivoId, l]));
    const conectado = this.estado() === 'conectado';
    const base: Omit<Fila, 'potencia' | 'hora' | 'actual'>[] = this.equipos().map((e) => ({
      id: e.dispositivoId,
      nombre: e.nombre,
      detalle: [e.habitacion, e.tipo].filter(Boolean).join(' · '),
      previa: e.ultimaLecturaUtc ? formatearHoraCR(e.ultimaLecturaUtc) : null,
    }));
    // Solo si la lista no cargó se muestran lecturas de equipos desconocidos; con la lista, un equipo eliminado no reaparece.
    if (this.error()) for (const id of lecturas.keys()) if (!base.some((b) => b.id === id)) base.push({ id, nombre: `Dispositivo ${id}`, detalle: 'Equipo del hogar', previa: null });
    return base.map((b) => {
      const l = lecturas.get(b.id);
      return {
        ...b,
        potencia: l ? `${formatearNumero(l.potenciaW)} W` : null,
        hora: l ? formatearHoraCR(l.actualizadoUtc) : null,
        actual: !!l && conectado && this.ahora() - Date.parse(l.actualizadoUtc) <= UMBRAL_DESACTUALIZADA_MS,
      };
    });
  });

  private readonly actuales = computed(() => {
    const ids = new Set(this.filas().filter((f) => f.actual).map((f) => f.id));
    return this.realtime.lecturas().filter((l) => ids.has(l.dispositivoId));
  });
  protected readonly hayActual = computed(() => this.actuales().length > 0);
  protected readonly total = computed(() => formatearNumero(this.actuales().reduce((s, l) => s + l.potenciaW, 0)));
  protected readonly conLectura = computed(() => this.filas().filter((f) => f.potencia).length);
  protected readonly ultima = computed(() => {
    const ls = this.realtime.lecturas();
    if (!ls.length) return null;
    return formatearHoraCR(ls.reduce((a, b) => (Date.parse(a.actualizadoUtc) >= Date.parse(b.actualizadoUtc) ? a : b)).actualizadoUtc);
  });

  constructor() {
    const t = setInterval(() => this.ahora.set(this.reloj()), 1000);
    inject(DestroyRef).onDestroy(() => clearInterval(t));
  }

  async ngOnInit(): Promise<void> {
    void this.realtime.start();
    try {
      this.equipos.set(await this.api.listar());
    } catch {
      this.error.set(true);
    } finally {
      this.cargando.set(false);
    }
  }
}
