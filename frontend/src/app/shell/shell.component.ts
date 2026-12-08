import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter } from 'rxjs';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { formatearFechaHoraCR } from '../core/format/formato-cr';
import { AlertasService } from '../core/alertas/alertas.service';
import { ConectividadService } from '../core/offline/conectividad.service';
import { ModoGuardadoService } from '../core/offline/modo-guardado.service';
import { ConsumoRealtimeService } from '../core/realtime/consumo-realtime.service';
import { SimulacionActivaService } from '../core/simulacion/simulacion-activa.service';
import { IconoComponent, NombreIcono } from '../shared/icono.component';

interface Destino {
  ruta: string;
  texto: string;
  icono: NombreIcono;
}

/** Secciones del hogar (XVI-H-1). La simulación acelerada se abre desde Ajustes o desde su banda. */
const HOGAR: Destino[] = [
  { ruta: '/home', texto: 'Inicio', icono: 'inicio' },
  { ruta: '/devices', texto: 'Equipos', icono: 'equipos' },
  { ruta: '/consumption', texto: 'Consumo', icono: 'consumo' },
  { ruta: '/alerts', texto: 'Alertas', icono: 'alerta' },
  { ruta: '/settings', texto: 'Ajustes', icono: 'ajustes' },
];

/** Sin sesión, la información guardada solo se consulta en Inicio y Consumo (RNF-12). */
const GUARDADA: Destino[] = HOGAR.filter((d) => d.ruta === '/home' || d.ruta === '/consumption');

/** El administrador no tiene menú de hogar: solo sus cuatro vistas (XVI-H-2, RF-34). */
const ADMIN: Destino[] = [
  { ruta: '/admin/users', texto: 'Usuarios', icono: 'usuarios' },
  { ruta: '/admin/device-types', texto: 'Tipos', icono: 'tipos' },
  { ruta: '/admin/health', texto: 'Salud', icono: 'salud' },
  { ruta: '/admin/logs', texto: 'Bitácora', icono: 'bitacora' },
];

/** Marco con sesión: barra lateral en escritorio y navegación inferior en celular (Mobile First). */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, IconoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a href="#contenido" class="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-lg focus:bg-white focus:px-4 focus:py-2 focus:shadow-md">
      Saltar al contenido
    </a>
    <div class="min-h-dvh md:flex">
      <aside class="sticky top-0 hidden h-dvh w-64 shrink-0 flex-col border-r border-slate-200 bg-white md:flex">
        <div class="flex h-16 items-center gap-2.5 px-5">
          <span class="grid size-8 place-items-center rounded-lg bg-acento text-white"><app-icono nombre="rayo" [tamano]="18" /></span>
          <span class="font-semibold tracking-tight">{{ marca() }}</span>
        </div>
        <nav aria-label="Principal" class="flex-1 px-3 py-2">
          <ul class="space-y-1">
            @for (d of destinos(); track d.ruta) {
              <li>
                <a [routerLink]="d.ruta" routerLinkActive="bg-acento-suave text-acento" #rla="routerLinkActive"
                  [attr.aria-current]="rla.isActive ? 'page' : null"
                  class="flex min-h-11 items-center gap-3 rounded-lg px-3 text-sm font-medium text-slate-700 transition-colors duration-150 hover:bg-slate-100">
                  <app-icono [nombre]="d.icono" />{{ d.texto }}
                  @if (d.ruta === '/alerts' && noLeidas()) {
                    <span data-testid="insignia-alertas" class="ml-auto rounded-full bg-amber-600 px-2 py-0.5 text-xs font-semibold text-white tabular-nums"
                      [attr.aria-label]="noLeidas() + ' sin leer'">{{ noLeidas() }}</span>
                  }
                </a>
              </li>
            }
          </ul>
        </nav>
        @if (!modo.activo()) {
        <div class="border-t border-slate-200 p-3">
          <button type="button" (click)="salir()" class="flex min-h-11 w-full items-center gap-3 rounded-lg px-3 text-sm font-medium text-slate-700 hover:bg-slate-100">
            <app-icono nombre="salir" />Cerrar sesión
          </button>
        </div>
        }
      </aside>

      <div class="flex min-w-0 flex-1 flex-col">
        <header class="sticky top-0 z-20 flex h-14 items-center justify-between border-b border-slate-200 bg-white/95 px-4 backdrop-blur md:hidden">
          <span class="flex items-center gap-2 font-semibold tracking-tight">
            <span class="grid size-7 place-items-center rounded-md bg-acento text-white"><app-icono nombre="rayo" [tamano]="16" /></span>{{ marca() }}
          </span>
          @if (auth.esAdmin()) {
            <button type="button" (click)="salir()" class="btn-texto -mr-2 text-slate-700"><app-icono nombre="salir" />Salir</button>
          }
        </header>
        @if (modo.activo()) {
          <div data-testid="sin-conexion" role="status" class="flex flex-wrap items-center gap-x-3 gap-y-2 border-b border-amber-200 bg-amber-50 px-4 py-2.5 text-sm text-amber-900 md:px-10">
            <span class="flex items-center gap-2"><app-icono nombre="sinConexion" [tamano]="18" />Sin conexión · Información guardada en modo de solo lectura, sin sesión iniciada.</span>
            <button type="button" data-testid="salir-guardada" class="btn-texto text-amber-950 underline" (click)="modo.salir()">Iniciar sesión</button>
          </div>
        } @else if (!enLinea()) {
          <p data-testid="sin-conexion" role="status" class="flex items-center gap-2 border-b border-amber-200 bg-amber-50 px-4 py-2.5 text-sm text-amber-900 md:px-10">
            <app-icono nombre="sinConexion" [tamano]="18" />Sin conexión · Se muestra la información guardada; no puede editar ni controlar equipos.
          </p>
        }
        @if (simulacion(); as s) {
          <a routerLink="/simulation" data-testid="banda-simulacion" role="status"
            class="flex flex-wrap items-center gap-x-3 gap-y-0.5 border-b border-slate-800 bg-slate-900 px-4 py-2.5 text-sm text-white hover:bg-slate-800 md:px-10">
            <span class="flex items-center gap-2 font-semibold"><app-icono nombre="simulacion" [tamano]="16" />Simulación acelerada</span>
            <span class="tabular-nums text-slate-300">{{ s.velocidadSolicitada }}×</span>
            <span class="tabular-nums text-slate-300">Fecha virtual {{ fechaVirtual() }}</span>
          </a>
        }
        @if (errorSalida()) {
          <p class="aviso-error mx-4 mt-4 md:mx-10" role="alert">No se pudo cerrar la sesión: revise su conexión e intente de nuevo.</p>
        }
        <main id="contenido" tabindex="-1" class="flex-1 px-4 pt-6 pb-28 outline-none sm:px-6 md:px-10 md:pt-10 md:pb-12">
          <div class="mx-auto w-full max-w-4xl"><router-outlet /></div>
        </main>
      </div>

      <nav aria-label="Principal" class="fixed inset-x-0 bottom-0 z-20 border-t border-slate-200 bg-white pb-[env(safe-area-inset-bottom)] md:hidden">
        <ul class="grid" [style.grid-template-columns]="'repeat(' + destinos().length + ', minmax(0, 1fr))'">
          @for (d of destinos(); track d.ruta) {
            <li>
              <a [routerLink]="d.ruta" routerLinkActive="text-acento" #rla="routerLinkActive" [attr.aria-current]="rla.isActive ? 'page' : null"
                class="relative flex min-h-16 flex-col items-center justify-center gap-1 text-xs font-medium text-slate-600">
                <app-icono [nombre]="d.icono" [tamano]="22" />{{ d.texto }}
                @if (d.ruta === '/alerts' && noLeidas()) {
                  <span class="absolute top-1.5 left-1/2 ml-1.5 min-w-5 rounded-full bg-amber-600 px-1.5 text-center text-[0.6875rem] leading-5 font-semibold text-white tabular-nums"
                    [attr.aria-label]="noLeidas() + ' sin leer'">{{ noLeidas() }}</span>
                }
              </a>
            </li>
          }
        </ul>
      </nav>
    </div>
  `,
})
export class ShellComponent implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly realtime = inject(ConsumoRealtimeService);
  private readonly simulaciones = inject(SimulacionActivaService);
  private readonly alertas = inject(AlertasService);
  /** Insignia de Alertas (RF-19): no leídas del contexto normal. */
  protected readonly noLeidas = this.alertas.noLeidas;
  protected readonly enLinea = inject(ConectividadService).enLinea;
  protected readonly modo = inject(ModoGuardadoService);
  /** Banda persistente mientras haya una demostración vigente (RF-35). */
  protected readonly simulacion = computed(() => (this.auth.esAdmin() ? null : this.simulaciones.vigente()));
  protected readonly fechaVirtual = computed(() => {
    const s = this.simulacion();
    return s ? formatearFechaHoraCR(s.instanteVirtualUtc ?? s.inicioVirtualUtc) : '';
  });
  protected readonly destinos = computed(() => (this.auth.esAdmin() ? ADMIN : this.modo.activo() ? GUARDADA : HOGAR));
  protected readonly marca = computed(() => (this.auth.esAdmin() ? 'Administración' : 'Mi hogar'));

  constructor() {
    // Una sesión que vence o se revoca (detectado por REST o por el hub) saca de las pantallas protegidas.
    this.auth.salida$
      .pipe(
        filter((m) => m === 'expirada'),
        takeUntilDestroyed(),
      )
      .subscribe(() => void this.router.navigate(['/login'], { queryParams: { motivo: 'sesion' } }));
  }

  ngOnInit(): void {
    if (this.auth.esAdmin() || this.modo.activo()) return;
    void this.realtime.start();
    this.alertas.iniciar();
    void this.simulaciones.cargar().catch(() => null);
  }

  protected readonly errorSalida = signal(false);

  protected async salir(): Promise<void> {
    this.errorSalida.set(false);
    try {
      await this.auth.cerrarSesion();
    } catch {
      this.errorSalida.set(true);
      return;
    }
    await this.router.navigateByUrl('/login');
  }
}
