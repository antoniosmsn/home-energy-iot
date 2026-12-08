import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ConsumoApi, HistorialConsumo } from '../../core/api/consumo.api';
import { CostoConsumo, Recomendacion, TarifaApi } from '../../core/api/tarifa.api';
import { fechaLocalCR, formatearColones, formatearEnergiaKWh, formatearFechaCR, formatearHoraCR, formatearNumero } from '../../core/format/formato-cr';
import { CacheLecturaService } from '../../core/offline/cache-lectura.service';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { ModoGuardadoService } from '../../core/offline/modo-guardado.service';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { BarrasComponent } from '../../shared/barras.component';
import { IconoComponent } from '../../shared/icono.component';
import { RELOJ, UMBRAL_DESACTUALIZADA_MS } from '../../shared/reloj';
import { barrasDe, resumenDe } from '../consumo/serie';
import { estadoSensor } from '../dispositivos/estado-sensor';

interface Fila {
  id: number;
  nombre: string;
  sensor: string;
  potenciaW: number | null;
  potencia: string | null;
  hora: string | null;
  actual: boolean;
  desconectado: boolean;
  previa: string | null;
  consumoHoyKWh: number;
}

/**
 * Inicio del hogar (RF-12, RF-15): potencia actual, energía de hoy y sensores, el costo aproximado (RF-21), las
 * recomendaciones de ahorro (RF-22), el gráfico del día y los equipos ordenados por consumo. Parte del resumen REST (o la copia guardada sin conexión, RF-27) y lo actualiza en tiempo real.
 * Un sensor desconectado nunca se muestra como 0 W.
 */
@Component({
  selector: 'app-inicio',
  imports: [RouterLink, NgTemplateOutlet, IconoComponent, BarrasComponent],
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

    @if (guardada(); as g) {
      <p data-testid="copia-guardada" role="status" class="mt-4 rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-900">
        Información guardada · última actualización {{ g }}
      </p>
    }

    <div class="mt-6 grid gap-4 sm:grid-cols-3">
      <section aria-labelledby="potencia-titulo" class="panel p-5 sm:col-span-3 sm:p-6 lg:col-span-1">
        <h2 id="potencia-titulo" class="flex items-center gap-2 text-sm font-medium text-slate-600">
          @if (hayActual() && estado() === 'conectado') {
            <span class="relative flex size-2.5" aria-hidden="true">
              <span class="absolute inline-flex size-full animate-ping rounded-full bg-energia opacity-60"></span>
              <span class="relative inline-flex size-2.5 rounded-full bg-energia"></span>
            </span>
          }
          Potencia actual
        </h2>
        @if (hayActual()) {
          <p class="mt-2 font-semibold tracking-tight text-slate-900 tabular-nums" aria-live="polite">
            <span data-testid="potencia-total"><span class="text-5xl">{{ total() }}</span><span class="text-2xl text-slate-500"> W</span></span>
          </p>
        } @else {
          <p class="mt-2 text-4xl font-semibold tracking-tight text-slate-400" data-testid="sin-lecturas">Sin lecturas</p>
        }
        <p class="mt-2 text-sm text-slate-600">
          @if (filas().length) {
            {{ conLectura() }} de {{ filas().length }} equipos con lectura
          } @else if (!cargando()) {
            Esperando la primera muestra del simulador.
          }
        </p>
      </section>

      <section aria-labelledby="energia-titulo" class="panel p-5">
        <h2 id="energia-titulo" class="text-sm font-medium text-slate-600">Energía de hoy</h2>
        <p class="mt-2 text-3xl font-semibold tracking-tight tabular-nums" data-testid="energia-hoy">{{ energiaHoy() }}</p>
        <a routerLink="/consumption" class="mt-2 inline-block text-sm font-medium text-acento underline-offset-2 hover:underline">Ver consumo</a>
      </section>

      <section aria-labelledby="sensores-titulo" class="panel p-5">
        <h2 id="sensores-titulo" class="text-sm font-medium text-slate-600">Sensores</h2>
        <p class="mt-2 text-lg font-semibold" data-testid="sensores">
          <span class="text-emerald-800">{{ sensores().activos }} {{ sensores().activos === 1 ? 'activo' : 'activos' }}</span>
          <span class="text-slate-400" aria-hidden="true"> · </span>
          <span [class]="sensores().desconectados ? 'text-amber-900' : 'text-slate-600'">{{ sensores().desconectados }} {{ sensores().desconectados === 1 ? 'desconectado' : 'desconectados' }}</span>
        </p>
        @if (sensores().otros) {
          <p class="mt-1 text-sm text-slate-600">{{ sensores().otros }} sin datos aún</p>
        }
      </section>
    </div>

    <!-- Costo y gráfico llegan después de la lista: sus tarjetas reservan el espacio para no desplazarla (CLS). -->
    @if (!soloLectura() && estadoCosto() === 'cargando') {
      <div data-testid="costo-cargando" aria-busy="true" aria-label="Cargando el costo aproximado" class="panel mt-4 min-h-40 p-5 sm:p-6">
        <span class="block h-4 w-36 animate-pulse rounded bg-slate-200"></span>
        <span class="mt-3 block h-8 w-28 animate-pulse rounded bg-slate-200"></span>
      </div>
    } @else if (!soloLectura() && estadoCosto() === 'error') {
      <section data-testid="costo" aria-labelledby="costo-titulo" class="panel mt-4 min-h-40 p-5 sm:p-6">
        <h2 id="costo-titulo" class="text-sm font-medium text-slate-600">Costo aproximado</h2>
        <p class="mt-2 text-sm text-slate-700">No se pudo obtener el costo aproximado. Se volverá a consultar al abrir Inicio.</p>
      </section>
    } @else if (!soloLectura() && costoHoy(); as c) {
      <section data-testid="costo" aria-labelledby="costo-titulo" class="panel mt-4 min-h-40 p-5 sm:p-6">
        <h2 id="costo-titulo" class="text-sm font-medium text-slate-600">Costo aproximado</h2>
        @if (c.costoCRC !== null) {
          <dl class="mt-2 flex flex-wrap gap-x-10 gap-y-2">
            <div>
              <dt class="text-sm text-slate-600">Hoy</dt>
              <dd class="text-3xl font-semibold tracking-tight tabular-nums" data-testid="costo-hoy">{{ colones(c.costoCRC) }}</dd>
            </div>
            @if (costoMes()?.costoCRC; as mes) {
              <div>
                <dt class="text-sm text-slate-600">Este mes</dt>
                <dd class="text-3xl font-semibold tracking-tight tabular-nums" data-testid="costo-mes">{{ colones(mes) }}</dd>
              </div>
            }
          </dl>
          <p class="mt-2 text-xs text-slate-600">
            Estimación con la tarifa de {{ c.proveedor }} ({{ colones(c.precioKWh!) }} por kWh). No incluye cargos fijos ni impuestos.
          </p>
        } @else {
          <p class="mt-2 text-sm text-slate-700">Configure su tarifa para ver el costo aproximado de su consumo.</p>
          @if (!soloLectura()) {
            <a routerLink="/settings" class="mt-2 inline-block text-sm font-medium text-acento underline-offset-2 hover:underline">Configurar tarifa</a>
          }
        }
      </section>
    }

    @if (estadoDia() === 'cargando') {
      <div data-testid="dia-cargando" aria-busy="true" aria-label="Cargando el consumo de hoy por hora" class="panel mt-4 min-h-76 p-5 sm:p-6">
        <span class="block h-4 w-44 animate-pulse rounded bg-slate-200"></span>
        <span class="mt-4 block h-40 animate-pulse rounded bg-slate-100"></span>
      </div>
    } @else {
      <section data-testid="dia" aria-labelledby="dia-titulo" class="panel mt-4 min-h-76 p-5 sm:p-6">
        <h2 id="dia-titulo" class="text-sm font-medium text-slate-600">Consumo de hoy por hora</h2>
        @if (dia()) {
          <div class="mt-4"><app-barras [puntos]="barras()" titulo="Energía por hora de hoy" [resumen]="resumen()" /></div>
        } @else {
          <p class="mt-2 text-sm text-slate-700">No se pudo cargar el consumo de hoy por hora.</p>
        }
      </section>
    }

    <section aria-labelledby="equipos-titulo" class="mt-8">
      <div class="flex items-center justify-between">
        <h2 id="equipos-titulo" class="text-lg font-semibold">Equipos por consumo</h2>
        @if (!soloLectura()) {
          <a routerLink="/devices/new" class="btn-texto"><app-icono nombre="mas" [tamano]="18" />Agregar</a>
        }
      </div>

      @if (cargando()) {
        <ul class="panel mt-3 divide-y divide-slate-100" aria-busy="true" aria-label="Cargando equipos">
          @for (i of [1, 2, 3]; track i) {
            <li class="flex items-center justify-between p-4"><span class="h-4 w-40 animate-pulse rounded bg-slate-200"></span><span class="h-4 w-16 animate-pulse rounded bg-slate-200"></span></li>
          }
        </ul>
      } @else if (filas().length) {
        <ul class="panel mt-3 divide-y divide-slate-100" data-testid="lista-equipos">
          @for (f of filas(); track f.id) {
            <li>
              <ng-template #contenido>
                <span class="min-w-0">
                  <span class="block truncate font-medium text-slate-900">{{ f.nombre }}</span>
                  <span class="block truncate text-sm text-slate-600">{{ f.sensor }} · Hoy {{ energia(f.consumoHoyKWh) }}</span>
                </span>
                <span class="shrink-0 text-right">
                  @if (f.desconectado) {
                    <span class="block text-sm font-medium text-amber-900" [attr.data-testid]="'estado-lectura-' + f.id">Desconectado</span>
                    @if (f.hora ?? f.previa; as h) {
                      <span class="block text-xs text-slate-600">Última lectura {{ h }}</span>
                    }
                  } @else if (f.potencia) {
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
              </ng-template>
              @if (soloLectura()) {
                <div class="flex items-center justify-between gap-4 p-4"><ng-container [ngTemplateOutlet]="contenido" /></div>
              } @else {
                <a [routerLink]="['/devices', f.id]" class="flex items-center justify-between gap-4 p-4 transition-colors duration-150 hover:bg-slate-50">
                  <ng-container [ngTemplateOutlet]="contenido" />
                </a>
              }
            </li>
          }
        </ul>
      } @else if (sinDatos()) {
        <p class="aviso-error mt-3" role="alert">No se pudo cargar el consumo del hogar y no hay información guardada.</p>
      } @else {
        <div class="panel mt-3 flex flex-col items-start gap-3 p-6">
          <p class="font-medium">Aún no registra equipos</p>
          <p class="text-sm text-slate-600">Agregue su refrigeradora, televisor u otro equipo para ver cuánto consume cada uno.</p>
          @if (!soloLectura()) {
            <a routerLink="/devices/new" class="btn-primario"><app-icono nombre="mas" [tamano]="18" />Agregar equipo</a>
          }
        </div>
      }
    </section>

    @if (recomendaciones().length) {
      <section aria-labelledby="recomendaciones-titulo" class="mt-8">
        <h2 id="recomendaciones-titulo" class="text-lg font-semibold">Recomendaciones de ahorro</h2>
        <ul class="mt-3 grid gap-3 sm:grid-cols-2">
          @for (r of recomendaciones(); track r.regla + r.dispositivoId) {
            <li data-testid="recomendacion" class="panel flex gap-3 p-4">
              <span class="mt-0.5 shrink-0 text-energia"><app-icono nombre="rayo" [tamano]="18" /></span>
              <div>
                <p class="text-sm font-medium text-slate-900">{{ r.mensaje }}</p>
                <p class="mt-1 text-xs text-slate-600">Por qué: {{ r.condicion }}</p>
              </div>
            </li>
          }
        </ul>
      </section>
    }
  `,
})
export class InicioComponent implements OnInit {
  private readonly realtime = inject(ConsumoRealtimeService);
  private readonly api = inject(ConsumoApi);
  private readonly tarifas = inject(TarifaApi);
  private readonly cache = inject(CacheLecturaService);
  private readonly reloj = inject(RELOJ);
  private readonly ahora = signal(this.reloj());

  private readonly enLinea = inject(ConectividadService).enLinea;
  /** Información guardada sin sesión (RNF-12): sin hub, sin costo y sin enlaces para editar o configurar. */
  protected readonly soloLectura = inject(ModoGuardadoService).activo;
  /** Sin red en el navegador las lecturas dejan de ser actuales aunque el hub aún no haya notado la caída. */
  protected readonly estado = computed(() => (this.enLinea() ? this.realtime.estado() : 'desconectado'));
  protected readonly textoEstado = computed(() => ({ conectado: 'En línea', conectando: 'Conectando…', desconectado: 'Sin conexión' })[this.estado()]);
  protected readonly dia = signal<HistorialConsumo | null>(null);
  protected readonly estadoDia = signal<'cargando' | 'listo'>('cargando');
  protected readonly estadoCosto = signal<'cargando' | 'listo' | 'error'>('cargando');
  private readonly listo = signal(false);
  protected readonly cargando = computed(() => !this.realtime.resumen() && !this.listo());
  protected readonly sinDatos = computed(() => !this.realtime.resumen() && this.listo());

  protected readonly guardada = computed(() => {
    const r = this.realtime.resumen();
    return r?.guardada ? formatearFechaCR(r.guardadoUtc) : null;
  });

  protected readonly filas = computed<Fila[]>(() => {
    const r = this.realtime.resumen();
    if (!r) return [];
    const lecturas = new Map(this.realtime.lecturas().map((l) => [l.dispositivoId, l]));
    const estados = this.realtime.estadosSensor();
    const conectado = this.estado() === 'conectado';
    return r.valor.dispositivos
      .map((d) => {
        const l = lecturas.get(d.id);
        const sensor = estados.get(d.id) ?? d.estadoSensor;
        const desconectado = sensor === 'desconectado';
        const actual = !!l && !desconectado && conectado && this.ahora() - Date.parse(l.actualizadoUtc) <= UMBRAL_DESACTUALIZADA_MS;
        return {
          id: d.id,
          nombre: d.nombre,
          sensor: estadoSensor(sensor).texto,
          desconectado,
          potenciaW: l && !desconectado ? l.potenciaW : null,
          potencia: l && !desconectado ? `${formatearNumero(l.potenciaW)} W` : null,
          hora: l ? formatearHoraCR(l.actualizadoUtc) : null,
          actual,
          previa: d.ultimaLecturaUtc ? formatearHoraCR(d.ultimaLecturaUtc) : null,
          consumoHoyKWh: l?.consumoHoyKWh ?? d.consumoHoyKWh,
        };
      })
      .sort((a, b) => Number(b.actual) - Number(a.actual) || (b.actual ? b.potenciaW! - a.potenciaW! : 0) || b.consumoHoyKWh - a.consumoHoyKWh || a.nombre.localeCompare(b.nombre));
  });

  private readonly actuales = computed(() => this.filas().filter((f) => f.actual));
  protected readonly hayActual = computed(() => this.actuales().length > 0);
  protected readonly total = computed(() => formatearNumero(this.actuales().reduce((s, f) => s + f.potenciaW!, 0)));
  protected readonly conLectura = computed(() => this.filas().filter((f) => f.potencia).length);
  protected readonly energiaHoy = computed(() => formatearEnergiaKWh(this.filas().reduce((s, f) => s + f.consumoHoyKWh, 0)));
  protected readonly sensores = computed(() => {
    const r = this.realtime.resumen();
    const estados = this.realtime.estadosSensor();
    const todos = (r?.valor.dispositivos ?? []).map((d) => estados.get(d.id) ?? d.estadoSensor);
    const activos = todos.filter((e) => e === 'activo').length;
    const desconectados = todos.filter((e) => e === 'desconectado').length;
    return { activos, desconectados, otros: todos.length - activos - desconectados };
  });
  protected readonly barras = computed(() => (this.dia() ? barrasDe(this.dia()!) : []));
  protected readonly resumen = computed(() => (this.dia() ? resumenDe(this.dia()!) : ''));
  protected readonly energia = formatearEnergiaKWh;
  protected readonly colones = formatearColones;
  protected readonly costoHoy = signal<CostoConsumo | null>(null);
  protected readonly costoMes = signal<CostoConsumo | null>(null);
  protected readonly recomendaciones = signal<Recomendacion[]>([]);

  constructor() {
    const t = setInterval(() => this.ahora.set(this.reloj()), 1000);
    inject(DestroyRef).onDestroy(() => clearInterval(t));
  }

  async ngOnInit(): Promise<void> {
    const inicio = this.soloLectura() ? this.realtime.sincronizar() : this.realtime.asegurarAlDia();
    const hoy = fechaLocalCR(this.reloj());
    if (!this.soloLectura()) void this.cargarCostoYRecomendaciones(hoy);
    try {
      this.dia.set((await this.cache.consultar(`historial:normal:day:${hoy}`, () => this.api.historial('day', hoy, null))).valor);
    } catch {
      /* sin gráfico: su tarjeta lo avisa y el resto de la pantalla sigue */
    }
    this.estadoDia.set('listo');
    await inicio.catch(() => undefined);
    this.listo.set(true);
  }

  /** Costo y recomendaciones no tienen copia sin conexión: si el costo no llega, su tarjeta lo avisa; sin recomendaciones no se muestran. */
  private async cargarCostoYRecomendaciones(hoy: string): Promise<void> {
    await Promise.all([
      this.tarifas.costo('day', hoy).then(
        (c) => {
          this.costoHoy.set(c);
          this.estadoCosto.set('listo');
        },
        () => this.estadoCosto.set('error'),
      ),
      this.tarifas.costo('month', hoy).then((c) => this.costoMes.set(c), () => undefined),
      this.tarifas.recomendaciones().then((r) => this.recomendaciones.set(r), () => undefined),
    ]);
  }
}
