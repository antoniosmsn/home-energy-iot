import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { IconoComponent } from '../../shared/icono.component';

/** Paginación de las listas administrativas (XVI-F-1: page desde 1). */
@Component({
  selector: 'app-paginador',
  imports: [IconoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <nav class="mt-4 flex items-center justify-between gap-3 text-sm" aria-label="Paginación">
      <span class="text-slate-600">Página {{ pagina() }} de {{ paginas() }} · {{ total() }} en total</span>
      <span class="flex gap-2">
        <button type="button" class="btn-secundario px-3" [disabled]="pagina() <= 1" (click)="cambiar.emit(pagina() - 1)">
          <app-icono nombre="atras" [tamano]="18" /><span class="sr-only sm:not-sr-only">Anterior</span>
        </button>
        <button type="button" class="btn-secundario px-3" [disabled]="pagina() >= paginas()" (click)="cambiar.emit(pagina() + 1)">
          <span class="sr-only sm:not-sr-only">Siguiente</span><app-icono nombre="adelante" [tamano]="18" />
        </button>
      </span>
    </nav>
  `,
})
export class PaginadorComponent {
  readonly pagina = input.required<number>();
  readonly total = input.required<number>();
  readonly tamano = input.required<number>();
  readonly cambiar = output<number>();
  protected readonly paginas = computed(() => Math.max(1, Math.ceil(this.total() / this.tamano())));
}
