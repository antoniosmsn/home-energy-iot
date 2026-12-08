import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { AdminApi } from '../../core/api/admin.api';
import { EventoBitacora, Pagina } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { formatearFechaCR } from '../../core/format/formato-cr';
import { PaginadorComponent } from './paginador.component';

const TAMANO = 50;

/** Bitácora sanitizada (RNF-13): eventos sin correos ni contraseñas, del más reciente al más antiguo. */
@Component({
  selector: 'app-admin-bitacora',
  imports: [PaginadorComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="titulo-pagina">Bitácora</h1>
    @if (problema(); as p) {
      <p class="aviso-error mt-6" role="alert">{{ p }}</p>
    }
    @if (pagina(); as pg) {
      @if (pg.items.length === 0) {
        <p class="panel mt-6 p-6 text-sm text-slate-600">Todavía no hay eventos registrados.</p>
      } @else {
        <div class="panel mt-6 overflow-x-auto">
          <table class="w-full text-left text-sm">
            <caption class="sr-only">Eventos de la bitácora</caption>
            <thead class="border-b border-slate-200 text-xs text-slate-600">
              <tr>
                <th scope="col" class="px-4 py-3 font-medium">Fecha</th>
                <th scope="col" class="px-4 py-3 font-medium">Evento</th>
                <th scope="col" class="px-4 py-3 font-medium">Origen</th>
                <th scope="col" class="px-4 py-3 font-medium">Usuario</th>
                <th scope="col" class="px-4 py-3 font-medium">Detalle</th>
              </tr>
            </thead>
            <tbody class="divide-y divide-slate-100">
              @for (e of pg.items; track e.bitacoraId) {
                <tr>
                  <td class="px-4 py-3 whitespace-nowrap tabular-nums">{{ fecha(e.instanteUtc) }}</td>
                  <td class="px-4 py-3 font-mono text-xs">{{ e.evento }}</td>
                  <td class="px-4 py-3">{{ e.origen }}</td>
                  <td class="px-4 py-3 tabular-nums">{{ e.usuarioId ?? '—' }}</td>
                  <td class="px-4 py-3 text-slate-600">{{ e.detalle ?? '—' }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-paginador [pagina]="pg.page" [total]="pg.total" [tamano]="pg.pageSize" (cambiar)="cargar($event)" />
      }
    } @else if (!problema()) {
      <div class="panel mt-6 h-64 animate-pulse" aria-busy="true" aria-label="Cargando"></div>
    }
  `,
})
export class BitacoraComponent implements OnInit {
  private readonly api = inject(AdminApi);
  protected readonly pagina = signal<Pagina<EventoBitacora> | null>(null);
  protected readonly problema = signal<string | null>(null);
  protected readonly fecha = (iso: string) => formatearFechaCR(iso.endsWith('Z') ? iso : `${iso}Z`);

  ngOnInit(): void {
    void this.cargar(1);
  }

  protected async cargar(page: number): Promise<void> {
    this.problema.set(null);
    try {
      this.pagina.set(await this.api.bitacora(page, TAMANO));
    } catch (e) {
      this.problema.set(leerProblema(e).titulo);
    }
  }
}
