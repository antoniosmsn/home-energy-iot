import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export interface Barra {
  /** Rótulo corto del eje (hora o día). */
  etiqueta: string;
  valor: number;
  /** Texto completo para lectores de pantalla y la tabla de datos. */
  detalle: string;
}

let siguiente = 0;

const ALTO = 100;
const PASO = 10;

/**
 * Gráfico de barras SVG accesible: el SVG tiene nombre (`titulo`) y descripción (`resumen`, visible) y los datos están
 * también en una tabla para lectores de pantalla. El color no es el único medio: cada valor está en texto.
 */
@Component({
  selector: 'app-barras',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <figure class="m-0">
      <svg role="img" [attr.aria-label]="titulo()" [attr.aria-describedby]="idResumen" [attr.viewBox]="'0 0 ' + ancho() + ' ' + ALTO"
        preserveAspectRatio="none" class="block h-40 w-full">
        <line x1="0" [attr.x2]="ancho()" [attr.y1]="ALTO" [attr.y2]="ALTO" class="stroke-slate-300" stroke-width="0.5" vector-effect="non-scaling-stroke" />
        @for (b of barras(); track $index) {
          <rect [attr.x]="b.x" [attr.y]="b.y" [attr.width]="PASO * 0.7" [attr.height]="b.alto" [attr.data-valor]="b.valor" rx="1"
            [class]="b.mayor ? 'fill-acento' : 'fill-acento/45'"><title>{{ b.detalle }}</title></rect>
        }
      </svg>
      <div class="mt-1.5 flex justify-between text-xs text-slate-500 tabular-nums" aria-hidden="true">
        @for (e of ejes(); track $index) {
          <span>{{ e }}</span>
        }
      </div>
      <figcaption [id]="idResumen" class="mt-3 text-sm text-slate-700">{{ resumen() }}</figcaption>
      <table class="sr-only">
        <caption>{{ titulo() }}</caption>
        <tbody>
          @for (b of puntos(); track $index) {
            <tr><td>{{ b.detalle }}</td></tr>
          }
        </tbody>
      </table>
    </figure>
  `,
})
export class BarrasComponent {
  readonly puntos = input.required<Barra[]>();
  readonly titulo = input.required<string>();
  readonly resumen = input.required<string>();

  protected readonly ALTO = ALTO;
  protected readonly PASO = PASO;
  protected readonly idResumen = `barras-resumen-${++siguiente}`;
  protected readonly ancho = computed(() => Math.max(1, this.puntos().length) * PASO);

  protected readonly barras = computed(() => {
    const ps = this.puntos();
    const max = Math.max(0, ...ps.map((p) => p.valor));
    return ps.map((p, i) => {
      // Una barra con energía nunca queda invisible.
      const alto = max > 0 ? Math.max(p.valor > 0 ? 1.5 : 0, (p.valor / max) * (ALTO - 4)) : 0;
      return { x: i * PASO + PASO * 0.15, y: ALTO - alto, alto, valor: p.valor, detalle: p.detalle, mayor: max > 0 && p.valor === max };
    });
  });

  /** Unos pocos rótulos repartidos en el eje: el primero, el último y tres intermedios. */
  protected readonly ejes = computed(() => {
    const ps = this.puntos();
    if (ps.length <= 7) return ps.map((p) => p.etiqueta);
    const n = ps.length - 1;
    return [0, 0.25, 0.5, 0.75, 1].map((f) => ps[Math.round(f * n)].etiqueta);
  });
}
