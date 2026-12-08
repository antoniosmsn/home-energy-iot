import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

const TRAZOS = {
  inicio: 'M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z',
  equipos: 'M9 2v5M15 2v5M6 7h12v4a6 6 0 0 1-12 0zM12 17v5',
  ajustes: 'M4 6h9M17 6h3M15 4v4M4 12h3M11 12h9M9 10v4M4 18h11M19 18h1M17 16v4',
  usuarios: 'M16 20v-1.5a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4V20M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7zM22 20v-1.5a4 4 0 0 0-3-3.87M16 4.13a3.5 3.5 0 0 1 0 6.74',
  tipos: 'M3 12V4a1 1 0 0 1 1-1h8l9 9-9 9zM7.5 7.5h.01',
  salud: 'M3 12h4l3-8 4 16 3-8h4',
  bitacora: 'M8 6h13M8 12h13M8 18h13M3.5 6h.01M3.5 12h.01M3.5 18h.01',
  salir: 'M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4M10 17l5-5-5-5M15 12H3',
  mas: 'M12 5v14M5 12h14',
  rayo: 'M13 2 4 14h7l-1 8 9-12h-7z',
  atras: 'M15 18l-6-6 6-6',
  adelante: 'M9 18l6-6-6-6',
  buscar: 'M11 19a8 8 0 1 0 0-16 8 8 0 0 0 0 16zM21 21l-4.3-4.3',
  alerta: 'M12 9v4M12 17h.01M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z',
  escudo: 'M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z',
  recargar: 'M21 12a9 9 0 1 1-2.64-6.36M21 3v6h-6',
  consumo: 'M3 3v18h18M8 17v-5M13 17V8M18 17v-8',
  simulacion: 'M4 5l8 7-8 7zM12 5l8 7-8 7z',
  sinConexion: 'M2 2l20 20M8.5 16.5a5 5 0 0 1 7 0M5 13a10 10 0 0 1 5.2-2.8M19 13a10 10 0 0 0-2.1-1.5M2 8.8a15 15 0 0 1 4.2-2.6M22 8.8A15 15 0 0 0 10.7 5M12 20h.01',
} as const;

export type NombreIcono = keyof typeof TRAZOS;

/** Íconos de trazo propios (DESIGN.md); decorativos salvo que se indique `etiqueta`. */
@Component({
  selector: 'app-icono',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex shrink-0' },
  template: `
    <svg [attr.width]="tamano()" [attr.height]="tamano()" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75"
      stroke-linecap="round" stroke-linejoin="round" [attr.aria-hidden]="etiqueta() ? null : 'true'" [attr.role]="etiqueta() ? 'img' : null"
      [attr.aria-label]="etiqueta()">
      <path [attr.d]="trazo()" />
    </svg>
  `,
})
export class IconoComponent {
  readonly nombre = input.required<NombreIcono>();
  readonly tamano = input(20);
  readonly etiqueta = input<string | null>(null);
  protected readonly trazo = computed(() => TRAZOS[this.nombre()]);
}
