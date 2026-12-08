import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { SimulacionesApi, VELOCIDADES } from '../../core/api/simulaciones.api';
import { fechaLocalCR, formatearFechaHoraCR, formatearNumero, formatearPotenciaW } from '../../core/format/formato-cr';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { SimulacionActivaService } from '../../core/simulacion/simulacion-activa.service';
import { estadoSensor } from '../dispositivos/estado-sensor';

const MAX_EQUIPOS = 6;

const ESTADOS: Record<string, { texto: string; clase: string }> = {
  iniciando: { texto: 'Iniciando', clase: 'bg-slate-100 text-slate-700' },
  activa: { texto: 'Activa', clase: 'bg-emerald-50 text-emerald-800' },
  cerrada: { texto: 'Cerrada', clase: 'bg-slate-100 text-slate-700' },
  interrumpida: { texto: 'Interrumpida', clase: 'bg-amber-50 text-amber-900' },
};

const DESCRIPCION_VELOCIDAD: Record<number, string> = {
  1: 'Tiempo real',
  60: '1 hora en 1 minuto',
  360: '1 día en 4 minutos',
  1440: '1 día en 1 minuto',
};

/**
 * Demostraciones aceleradas (RF-35, RNF-16): elegir hasta seis equipos y una velocidad, seguir el avance en tiempo
 * virtual y detener o eliminar la sesión. Sin conexión no se puede iniciar ni detener (RF-27).
 */
@Component({
  selector: 'app-simulacion',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="titulo-pagina">Simulación acelerada</h1>
    <p class="mt-1 max-w-prose text-sm text-slate-600">
      Una demostración recorre horas o días de consumo en minutos con datos simulados. No altera el consumo normal del hogar.
    </p>

    @if (aviso(); as a) {
      <p class="aviso-error mt-5" role="alert">{{ a }}</p>
    }

    @if (sesion(); as s) {
      <section class="panel mt-6 p-5 sm:p-6" aria-labelledby="sesion-titulo">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <h2 id="sesion-titulo" class="font-semibold">Demostración</h2>
          <span class="rounded-full px-2.5 py-0.5 text-xs font-medium" [class]="estado(s.estado).clase" data-testid="estado-sesion">{{ estado(s.estado).texto }}</span>
        </div>
        <dl class="mt-4 grid grid-cols-2 gap-x-6 gap-y-4 sm:grid-cols-3">
          <div>
            <dt class="text-xs font-medium text-slate-600">Velocidad</dt>
            <dd class="mt-1 font-semibold tabular-nums">{{ s.velocidadSolicitada }}×</dd>
            @if (s.velocidadEfectiva !== null) {
              <dd class="text-xs text-slate-600 tabular-nums">Efectiva {{ numero(s.velocidadEfectiva) }}×</dd>
            }
          </div>
          <div>
            <dt class="text-xs font-medium text-slate-600">Fecha virtual</dt>
            <dd class="mt-1 font-semibold tabular-nums">{{ fechaHora(s.instanteVirtualUtc ?? s.inicioVirtualUtc) }}</dd>
          </div>
          <div>
            <dt class="text-xs font-medium text-slate-600">Inicio virtual</dt>
            <dd class="mt-1 text-sm tabular-nums">{{ fechaHora(s.inicioVirtualUtc) }}</dd>
          </div>
        </dl>

        <h3 class="mt-6 text-sm font-medium text-slate-600">Equipos</h3>
        <ul class="mt-2 divide-y divide-slate-100 rounded-lg border border-slate-200">
          @for (d of equiposSesion(); track d.id) {
            <li class="flex items-center justify-between gap-4 px-4 py-3">
              <span class="min-w-0 truncate text-sm font-medium">{{ d.nombre }}</span>
              <span class="shrink-0 text-right text-sm tabular-nums">
                @if (d.potencia) {
                  {{ d.potencia }}
                } @else {
                  <span class="text-slate-500">{{ d.sensor }}</span>
                }
              </span>
            </li>
          }
        </ul>

        <div class="mt-6 flex flex-wrap gap-3">
          @if (vigente()) {
            <button type="button" class="btn-peligro" data-testid="detener" (click)="detener()" [disabled]="ocupado() || !enLinea()">Detener demostración</button>
          } @else {
            <button type="button" class="btn-primario" (click)="nueva()">Nueva demostración</button>
            <button type="button" class="btn-secundario text-red-700" data-testid="eliminar" (click)="eliminar()" [disabled]="ocupado() || !enLinea()">Eliminar sus datos</button>
          }
          <a class="btn-texto" routerLink="/consumption" [queryParams]="{ sesion: s.id, date: fechaVirtual() }">Ver consumo de la demostración</a>
        </div>
      </section>
    } @else {
      <form class="panel mt-6 space-y-6 p-5 sm:p-6" (submit)="$event.preventDefault(); iniciar()">
        <fieldset>
          <legend class="etiqueta">Equipos (hasta {{ MAX }})</legend>
          @if (equipos().length) {
            <ul class="mt-1 grid gap-2 sm:grid-cols-2">
              @for (e of equipos(); track e.dispositivoId) {
                <li>
                  <label [for]="'equipo-' + e.dispositivoId" class="flex min-h-11 cursor-pointer items-center gap-3 rounded-lg border border-slate-200 px-3 hover:bg-slate-50"
                    [class.opacity-60]="!elegido(e.dispositivoId) && lleno()">
                    <input type="checkbox" [id]="'equipo-' + e.dispositivoId" class="size-4 accent-acento" [checked]="elegido(e.dispositivoId)"
                      [disabled]="!elegido(e.dispositivoId) && lleno()" (change)="alternar(e.dispositivoId)" />
                    <span class="min-w-0">
                      <span class="block truncate text-sm font-medium">{{ e.nombre }}</span>
                      <span class="block truncate text-xs text-slate-600">{{ e.tipo }}</span>
                    </span>
                  </label>
                </li>
              }
            </ul>
            <p class="ayuda" aria-live="polite">{{ elegidos().length }} de {{ MAX }} elegidos</p>
          } @else if (!cargando()) {
            <p class="ayuda">Agregue equipos para poder simular su consumo. <a routerLink="/devices/new" class="font-medium text-acento">Agregar equipo</a></p>
          }
        </fieldset>

        <fieldset>
          <legend class="etiqueta">Velocidad</legend>
          <div class="mt-1 grid grid-cols-2 gap-2 sm:grid-cols-4">
            @for (v of velocidades; track v) {
              <label [for]="'velocidad-' + v" class="flex min-h-11 cursor-pointer flex-col justify-center rounded-lg border px-3 py-2"
                [class]="velocidad() === v ? 'border-acento bg-acento-suave' : 'border-slate-200 hover:bg-slate-50'">
                <span class="flex items-center gap-2">
                  <input type="radio" name="velocidad" [id]="'velocidad-' + v" class="accent-acento" [checked]="velocidad() === v" (change)="velocidad.set(v)" />
                  <span class="font-semibold tabular-nums">{{ v }}×</span>
                </span>
                <span class="mt-0.5 text-xs text-slate-600">{{ descripcion[v] }}</span>
              </label>
            }
          </div>
        </fieldset>

        <div>
          <label for="inicio-virtual" class="etiqueta">Día virtual de inicio (opcional)</label>
          <input id="inicio-virtual" type="date" class="campo sm:w-60" [value]="inicioVirtual()" (change)="inicioVirtual.set($any($event.target).value)" />
          <p class="ayuda">Si lo deja vacío, la demostración empieza a la medianoche de hoy.</p>
        </div>

        <button type="submit" class="btn-primario" data-testid="iniciar" [disabled]="ocupado() || !enLinea() || !elegidos().length">
          {{ ocupado() ? 'Iniciando…' : 'Iniciar demostración' }}
        </button>
      </form>
    }
  `,
})
export class SimulacionComponent implements OnInit {
  private readonly api = inject(SimulacionesApi);
  private readonly dispositivos = inject(DispositivosApi);
  private readonly store = inject(SimulacionActivaService);
  private readonly realtime = inject(ConsumoRealtimeService);
  protected readonly enLinea = inject(ConectividadService).enLinea;

  protected readonly MAX = MAX_EQUIPOS;
  protected readonly velocidades = VELOCIDADES;
  protected readonly descripcion = DESCRIPCION_VELOCIDAD;
  protected readonly sesion = this.store.actual;
  protected readonly vigente = this.store.vigente;
  protected readonly equipos = signal<Dispositivo[]>([]);
  protected readonly elegidos = signal<number[]>([]);
  protected readonly velocidad = signal<number>(60);
  protected readonly inicioVirtual = signal('');
  protected readonly cargando = signal(true);
  protected readonly ocupado = signal(false);
  protected readonly aviso = signal<string | null>(null);
  protected readonly lleno = computed(() => this.elegidos().length >= MAX_EQUIPOS);

  protected readonly equiposSesion = computed(() => {
    const s = this.sesion();
    if (!s) return [];
    const nombres = new Map(this.equipos().map((e) => [e.dispositivoId, e.nombre]));
    const lecturas = new Map(this.realtime.lecturasSimulacion().map((l) => [l.dispositivoId, l]));
    return s.dispositivos.map((d) => {
      const l = lecturas.get(d.dispositivoId);
      return {
        id: d.dispositivoId,
        nombre: nombres.get(d.dispositivoId) ?? `Equipo ${d.dispositivoId}`,
        potencia: l && this.vigente() ? formatearPotenciaW(l.potenciaW) : null,
        sensor: estadoSensor(d.estadoSensor).texto,
      };
    });
  });

  protected readonly fechaVirtual = computed(() => {
    const s = this.sesion();
    return s ? fechaLocalCR(Date.parse(s.instanteVirtualUtc ?? s.inicioVirtualUtc)) : '';
  });

  protected readonly estado = (e: string) => ESTADOS[e] ?? { texto: e, clase: 'bg-slate-100 text-slate-700' };
  protected readonly fechaHora = formatearFechaHoraCR;
  protected readonly numero = formatearNumero;

  async ngOnInit(): Promise<void> {
    const [equipos] = await Promise.allSettled([this.dispositivos.listar(), this.store.cargar()]);
    if (equipos.status === 'fulfilled') this.equipos.set(equipos.value);
    this.cargando.set(false);
  }

  protected elegido = (id: number) => this.elegidos().includes(id);

  protected alternar(id: number): void {
    this.elegidos.update((ids) => (ids.includes(id) ? ids.filter((x) => x !== id) : ids.length < MAX_EQUIPOS ? [...ids, id] : ids));
  }

  protected async iniciar(): Promise<void> {
    if (this.ocupado() || !this.elegidos().length) return;
    this.ocupado.set(true);
    this.aviso.set(null);
    try {
      const dia = this.inicioVirtual();
      // Medianoche local de Costa Rica (UTC−6) del día elegido.
      const s = await this.api.crear({ deviceIds: this.elegidos(), velocidad: this.velocidad(), inicioVirtualUtc: dia ? `${dia}T06:00:00Z` : null });
      this.store.establecer(s);
    } catch (e) {
      const p = leerProblema(e);
      if (p.estado === 409) {
        this.aviso.set('Ya hay una demostración en curso. Se muestra la vigente: deténgala para iniciar otra.');
        await this.store.cargar().catch(() => null);
      } else {
        this.aviso.set(Object.values(p.campos)[0] ?? p.titulo);
      }
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async detener(): Promise<void> {
    const s = this.sesion();
    if (!s) return;
    await this.accion(async () => this.store.establecer(await this.api.detener(s.id)));
  }

  protected async eliminar(): Promise<void> {
    const s = this.sesion();
    if (!s) return;
    await this.accion(async () => {
      await this.api.eliminar(s.id);
      this.store.establecer(null);
    });
  }

  protected nueva(): void {
    this.aviso.set(null);
    this.store.establecer(null);
  }

  private async accion(fn: () => Promise<void>): Promise<void> {
    this.ocupado.set(true);
    this.aviso.set(null);
    try {
      await fn();
    } catch (e) {
      this.aviso.set(leerProblema(e).titulo);
    } finally {
      this.ocupado.set(false);
    }
  }
}
