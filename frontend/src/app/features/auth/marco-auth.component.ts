import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { IconoComponent } from '../../shared/icono.component';

/** Marco de las páginas sin sesión: marca, título y una sola columna legible en celular y escritorio. */
@Component({
  selector: 'app-marco-auth',
  imports: [IconoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex min-h-dvh flex-col items-center px-4 py-10 sm:justify-center">
      <div class="w-full max-w-md">
        <div class="mb-8 flex items-center gap-2.5 text-slate-900">
          <span class="grid size-9 place-items-center rounded-lg bg-acento text-white"><app-icono nombre="rayo" [tamano]="20" /></span>
          <span class="text-base font-semibold tracking-tight">Consumo eléctrico del hogar</span>
        </div>
        <main class="panel p-6 sm:p-8">
          <h1 class="titulo-pagina">{{ titulo() }}</h1>
          @if (subtitulo()) {
            <p class="mt-1.5 text-sm text-slate-600">{{ subtitulo() }}</p>
          }
          <div class="mt-6"><ng-content /></div>
        </main>
        <div class="mt-6 text-center text-sm text-slate-600"><ng-content select="[pie]" /></div>
      </div>
    </div>
  `,
})
export class MarcoAuthComponent {
  readonly titulo = input.required<string>();
  readonly subtitulo = input<string>('');
}
