import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { formatearFechaCR, formatearNumero } from '../../core/format/formato-cr';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { IconoComponent } from '../../shared/icono.component';
import { estadoSensor } from './estado-sensor';

/** Lista de equipos del hogar con búsqueda (RF-05, XVI-H-1 "Equipos"). */
@Component({
  selector: 'app-dispositivos',
  imports: [RouterLink, IconoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="flex flex-wrap items-center justify-between gap-3">
      <h1 class="titulo-pagina">Equipos</h1>
      <a routerLink="/devices/new" class="btn-primario"><app-icono nombre="mas" [tamano]="18" />Agregar equipo</a>
    </header>

    @if (equipos().length > 0) {
      <div class="relative mt-6">
        <label for="buscar" class="sr-only">Buscar por nombre, habitación o tipo</label>
        <app-icono nombre="buscar" class="pointer-events-none absolute top-1/2 left-3 -translate-y-1/2 text-slate-500" [tamano]="18" />
        <input id="buscar" type="search" class="campo pl-10" placeholder="Buscar por nombre, habitación o tipo" [value]="filtro()" (input)="filtro.set($any($event.target).value)" />
      </div>
    }

    @if (problema(); as p) {
      <div class="aviso-error mt-6 flex flex-wrap items-center justify-between gap-3" role="alert">
        <span>{{ p }}</span>
        <button type="button" class="btn-secundario" (click)="cargar()">Reintentar</button>
      </div>
    } @else if (cargando()) {
      <ul class="panel mt-4 divide-y divide-slate-100" aria-busy="true" aria-label="Cargando equipos">
        @for (i of [1, 2, 3, 4]; track i) {
          <li class="p-4"><span class="block h-4 w-48 animate-pulse rounded bg-slate-200"></span><span class="mt-2 block h-3 w-32 animate-pulse rounded bg-slate-100"></span></li>
        }
      </ul>
    } @else if (equipos().length === 0) {
      <div class="panel mt-6 flex flex-col items-start gap-3 p-6">
        <p class="font-medium">Aún no registra equipos</p>
        <p class="text-sm text-slate-600">Cada equipo que agregue tendrá su sensor simulado y su consumo aparecerá en Inicio.</p>
        <a routerLink="/devices/new" class="btn-primario"><app-icono nombre="mas" [tamano]="18" />Agregar el primero</a>
      </div>
    } @else if (visibles().length === 0) {
      <p class="mt-6 text-sm text-slate-600" role="status">Ningún equipo coincide con «{{ filtro() }}».</p>
    } @else {
      <p class="sr-only" role="status">{{ visibles().length }} equipos</p>
      <ul class="panel mt-4 divide-y divide-slate-100">
        @for (e of visibles(); track e.dispositivoId) {
          <li>
            <a [routerLink]="['/devices', e.dispositivoId]" class="flex items-center gap-4 p-4 transition-colors duration-150 hover:bg-slate-50">
              <span class="grid size-10 shrink-0 place-items-center rounded-lg bg-slate-100 text-slate-600"><app-icono nombre="equipos" /></span>
              <span class="min-w-0 flex-1">
                <span class="block truncate font-medium text-slate-900">{{ e.nombre }}</span>
                <span class="block truncate text-sm text-slate-600">{{ e.habitacion }} · {{ e.tipo }}</span>
                <span class="mt-1 block text-xs text-slate-600">{{ e.ultimaLecturaUtc ? 'Última lectura ' + fecha(e.ultimaLecturaUtc) : 'Sin lecturas todavía' }}</span>
              </span>
              <span class="flex shrink-0 flex-col items-end gap-1.5">
                @if (potencia(e.dispositivoId); as w) {
                  <span class="font-semibold tabular-nums">{{ w }}</span>
                }
                <span class="rounded-full px-2 py-0.5 text-xs font-medium" [class]="estado(e.estadoSensor).clase">{{ estado(e.estadoSensor).texto }}</span>
              </span>
              <app-icono nombre="adelante" class="text-slate-400" [tamano]="18" />
            </a>
          </li>
        }
      </ul>
    }
  `,
})
export class DispositivosComponent implements OnInit {
  private readonly api = inject(DispositivosApi);
  private readonly realtime = inject(ConsumoRealtimeService);
  protected readonly equipos = signal<Dispositivo[]>([]);
  protected readonly cargando = signal(true);
  protected readonly problema = signal<string | null>(null);
  protected readonly filtro = signal('');
  protected readonly estado = estadoSensor;
  protected readonly fecha = formatearFechaCR;

  protected readonly visibles = computed(() => {
    const q = this.filtro().trim().toLocaleLowerCase('es-CR');
    return q ? this.equipos().filter((e) => `${e.nombre} ${e.habitacion} ${e.tipo}`.toLocaleLowerCase('es-CR').includes(q)) : this.equipos();
  });
  private readonly lecturas = computed(() => new Map(this.realtime.lecturas().map((l) => [l.dispositivoId, l.potenciaW])));
  protected potencia(id: number): string | null {
    const w = this.lecturas().get(id);
    return w === undefined ? null : `${formatearNumero(w)} W`;
  }

  ngOnInit(): void {
    void this.cargar();
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    this.problema.set(null);
    try {
      this.equipos.set(await this.api.listar());
    } catch (e) {
      this.problema.set(leerProblema(e).titulo);
    } finally {
      this.cargando.set(false);
    }
  }
}
