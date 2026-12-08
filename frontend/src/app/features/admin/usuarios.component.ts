import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { AdminApi } from '../../core/api/admin.api';
import { Pagina, UsuarioAdmin } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { PaginadorComponent } from './paginador.component';

const TAMANO = 20;

/** Cuentas registradas (RF-34, CU-21): solo identificador, nombre, correo, rol y estado; nunca consumo. */
@Component({
  selector: 'app-admin-usuarios',
  imports: [PaginadorComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="titulo-pagina">Usuarios</h1>
    <p class="mt-1 text-sm text-slate-600">Deshabilitar una cuenta cierra sus sesiones de inmediato.</p>

    @if (problema(); as p) {
      <p class="aviso-error mt-6" role="alert">{{ p }}</p>
    }

    @if (pagina(); as pg) {
      <ul class="panel mt-6 divide-y divide-slate-100">
        @for (u of pg.items; track u.usuarioId) {
          <li class="flex flex-wrap items-center gap-x-4 gap-y-2 p-4">
            <span class="min-w-0 basis-full sm:basis-0 sm:flex-1">
              <span class="block truncate font-medium">{{ u.nombre }}</span>
              <span class="block truncate text-sm text-slate-600">{{ u.correo }}</span>
            </span>
            <span class="text-xs text-slate-600 max-sm:flex-1">{{ u.rol === 'Administrador' ? 'Administrador' : 'Hogar' }} · #{{ u.usuarioId }}</span>
            <span class="rounded-full px-2 py-0.5 text-xs font-medium" [class]="u.activo ? 'bg-emerald-50 text-emerald-800' : 'bg-slate-100 text-slate-700'">
              {{ u.activo ? 'Activa' : 'Deshabilitada' }}
            </span>
            @if (u.rol !== 'Administrador') {
              <button type="button" class="btn-secundario min-w-32" [disabled]="ocupado() === u.usuarioId" (click)="alternar(u)">
                {{ u.activo ? 'Deshabilitar' : 'Habilitar' }}
              </button>
            }
          </li>
        }
      </ul>
      <app-paginador [pagina]="pg.page" [total]="pg.total" [tamano]="pg.pageSize" (cambiar)="cargar($event)" />
    } @else if (!problema()) {
      <div class="panel mt-6 h-48 animate-pulse" aria-busy="true" aria-label="Cargando"></div>
    }
  `,
})
export class UsuariosComponent implements OnInit {
  private readonly api = inject(AdminApi);
  protected readonly pagina = signal<Pagina<UsuarioAdmin> | null>(null);
  protected readonly problema = signal<string | null>(null);
  protected readonly ocupado = signal<number | null>(null);

  ngOnInit(): void {
    void this.cargar(1);
  }

  protected async cargar(page: number): Promise<void> {
    this.problema.set(null);
    try {
      this.pagina.set(await this.api.usuarios(page, TAMANO));
    } catch (e) {
      this.problema.set(leerProblema(e).titulo);
    }
  }

  protected async alternar(u: UsuarioAdmin): Promise<void> {
    this.ocupado.set(u.usuarioId);
    this.problema.set(null);
    try {
      await this.api.cambiarEstadoUsuario(u.usuarioId, !u.activo);
      this.pagina.update((p) => p && { ...p, items: p.items.map((x) => (x.usuarioId === u.usuarioId ? { ...x, activo: !u.activo } : x)) });
    } catch (e) {
      this.problema.set(leerProblema(e).titulo);
    } finally {
      this.ocupado.set(null);
    }
  }
}
