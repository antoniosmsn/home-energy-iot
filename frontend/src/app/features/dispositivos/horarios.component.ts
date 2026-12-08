import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { Accion, ComandosApi, Horario, HorarioSolicitud } from '../../core/api/comandos.api';
import { Dispositivo } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { ConectividadService } from '../../core/offline/conectividad.service';

/** Días de la semana en el orden de la máscara del backend: bit 0 = lunes … bit 6 = domingo. */
export const DIAS = [
  { corto: 'L', nombre: 'Lunes', abreviado: 'Lun' },
  { corto: 'K', nombre: 'Martes', abreviado: 'Mar' },
  { corto: 'M', nombre: 'Miércoles', abreviado: 'Mié' },
  { corto: 'J', nombre: 'Jueves', abreviado: 'Jue' },
  { corto: 'V', nombre: 'Viernes', abreviado: 'Vie' },
  { corto: 'S', nombre: 'Sábado', abreviado: 'Sáb' },
  { corto: 'D', nombre: 'Domingo', abreviado: 'Dom' },
];

export function describirDias(mascara: number): string {
  if (mascara === 127) return 'Todos los días';
  if (mascara === 31) return 'Lunes a viernes';
  if (mascara === 96) return 'Sábado y domingo';
  return DIAS.filter((_, i) => mascara & (1 << i)).map((d) => d.abreviado).join(', ');
}

const ordenar = (l: Horario[]) => [...l].sort((a, b) => a.hora.localeCompare(b.hora) || a.horarioId - b.horarioId);

/**
 * Horarios de encendido y apagado (RF-23): lista, alta, edición y borrado. La hora es local de Costa Rica. Un horario
 * contradictorio (otro activo a la misma hora con días en común) o que apagaría un equipo protegido lo rechaza el
 * backend y el motivo se muestra junto al formulario.
 */
@Component({
  selector: 'app-horarios',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="panel p-5 sm:p-6" aria-labelledby="horarios-titulo">
      <h2 id="horarios-titulo" class="font-semibold">Horarios</h2>
      <p class="mt-1 text-sm text-slate-600">Encienda o apague el equipo a una hora fija, en los días que elija (hora de Costa Rica).</p>

      @if (errorCarga()) {
        <p class="aviso-error mt-3" role="alert">No se pudieron cargar los horarios.</p>
      } @else if (lista().length) {
        <ul class="mt-4 divide-y divide-slate-100 rounded-lg border border-slate-200">
          @for (h of lista(); track h.horarioId) {
            <li [attr.data-testid]="'horario-' + h.horarioId" class="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
              <span class="min-w-0">
                <span class="font-medium tabular-nums">{{ h.hora }}</span>
                <span class="text-slate-700"> · {{ h.accion === 'encender' ? 'Encender' : 'Apagar' }}</span>
                <span class="block text-sm text-slate-600">{{ dias(h.diasSemana) }}{{ h.activo ? '' : ' · Pausado' }}</span>
              </span>
              <span class="flex gap-1">
                <button type="button" class="btn-texto" [attr.data-testid]="'editar-horario-' + h.horarioId" (click)="editar(h)"
                  [attr.aria-label]="'Editar el horario de las ' + h.hora">Editar</button>
                <button type="button" class="btn-texto text-red-700" [attr.data-testid]="'eliminar-horario-' + h.horarioId" (click)="eliminar(h)"
                  [disabled]="!enLinea()" [attr.aria-label]="'Eliminar el horario de las ' + h.hora">Eliminar</button>
              </span>
            </li>
          }
        </ul>
      } @else if (cargado()) {
        <p class="mt-3 text-sm text-slate-600">Sin horarios.</p>
      }

      @if (!disponible()) {
        <p class="mt-4 text-sm text-slate-600">
          {{ equipo().controlable ? 'Habilite el control remoto para programar horarios.' : 'Este tipo de equipo no admite control remoto ni horarios.' }}
        </p>
      } @else {
        <fieldset class="mt-5 grid gap-4 border-t border-slate-100 pt-4 sm:grid-cols-2">
          <legend class="sr-only">{{ editando() ? 'Editar horario' : 'Nuevo horario' }}</legend>
          <p class="text-sm font-medium sm:col-span-2">{{ editando() ? 'Editar horario' : 'Nuevo horario' }}</p>
          <div>
            <label for="horario-accion" class="etiqueta">Acción</label>
            <select id="horario-accion" class="campo" [value]="accion()" (change)="accion.set($any($event.target).value)">
              <option value="apagar">Apagar</option>
              <option value="encender">Encender</option>
            </select>
          </div>
          <div>
            <label for="horario-hora" class="etiqueta">Hora</label>
            <input id="horario-hora" type="time" class="campo tabular-nums" [value]="hora()" (input)="hora.set($any($event.target).value)" />
          </div>
          <div class="sm:col-span-2">
            <span class="etiqueta" id="dias-etiqueta">Días</span>
            <div class="mt-1 flex flex-wrap gap-2" role="group" aria-labelledby="dias-etiqueta">
              @for (d of diasSemana; track d.nombre; let i = $index) {
                <label class="flex min-h-11 min-w-11 cursor-pointer items-center justify-center rounded-lg border px-3 text-sm font-medium"
                  [class]="marcado(i) ? 'border-acento bg-acento-suave text-acento' : 'border-slate-300 text-slate-700'">
                  <input [id]="'dia-' + i" type="checkbox" class="sr-only" [checked]="marcado(i)" (change)="alternar(i)" [attr.aria-label]="d.nombre" />
                  <span aria-hidden="true">{{ d.corto }}</span>
                </label>
              }
            </div>
          </div>
          <label class="flex min-h-11 items-center gap-3 text-sm sm:col-span-2">
            <input id="horario-activo" type="checkbox" class="size-5 accent-acento" [checked]="activo()" (change)="activo.set($any($event.target).checked)" />
            Activo
          </label>
          @if (error(); as m) {
            <p data-testid="error-horario" class="aviso-error sm:col-span-2" role="alert">{{ m }}</p>
          }
          <div class="flex flex-wrap gap-3 sm:col-span-2">
            <button type="button" class="btn-secundario" data-testid="guardar-horario" (click)="guardar()" [disabled]="guardando() || !enLinea()">
              {{ guardando() ? 'Guardando…' : editando() ? 'Guardar cambios' : 'Agregar horario' }}
            </button>
            @if (editando()) {
              <button type="button" class="btn-texto" (click)="limpiar()">Cancelar</button>
            }
          </div>
        </fieldset>
      }
    </section>
  `,
})
export class HorariosComponent implements OnInit {
  private readonly api = inject(ComandosApi);
  protected readonly enLinea = inject(ConectividadService).enLinea;
  readonly equipo = input.required<Dispositivo>();

  protected readonly diasSemana = DIAS;
  protected readonly dias = describirDias;
  protected readonly lista = signal<Horario[]>([]);
  protected readonly cargado = signal(false);
  protected readonly errorCarga = signal(false);
  protected readonly editando = signal<number | null>(null);
  protected readonly accion = signal<Accion>('apagar');
  protected readonly hora = signal('');
  protected readonly mascara = signal(0);
  protected readonly activo = signal(true);
  protected readonly guardando = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly disponible = computed(() => this.equipo().controlable && this.equipo().controlRemotoHabilitado);

  async ngOnInit(): Promise<void> {
    try {
      this.lista.set(ordenar(await this.api.horarios(this.equipo().dispositivoId)));
      this.cargado.set(true);
    } catch {
      this.errorCarga.set(true);
    }
  }

  protected marcado(i: number): boolean {
    return (this.mascara() & (1 << i)) !== 0;
  }

  protected alternar(i: number): void {
    this.mascara.update((m) => m ^ (1 << i));
  }

  protected editar(h: Horario): void {
    this.editando.set(h.horarioId);
    this.accion.set(h.accion);
    this.hora.set(h.hora);
    this.mascara.set(h.diasSemana);
    this.activo.set(h.activo);
    this.error.set(null);
  }

  protected limpiar(): void {
    this.editando.set(null);
    this.accion.set('apagar');
    this.hora.set('');
    this.mascara.set(0);
    this.activo.set(true);
    this.error.set(null);
  }

  protected async guardar(): Promise<void> {
    this.error.set(null);
    if (!/^([01]\d|2[0-3]):[0-5]\d$/.test(this.hora())) {
      this.error.set('Indique la hora del horario.');
      return;
    }
    if (!this.mascara()) {
      this.error.set('Seleccione al menos un día.');
      return;
    }
    const solicitud: HorarioSolicitud = { accion: this.accion(), hora: this.hora(), diasSemana: this.mascara(), activo: this.activo() };
    const id = this.equipo().dispositivoId;
    const editando = this.editando();
    this.guardando.set(true);
    try {
      const h = editando ? await this.api.actualizarHorario(id, editando, solicitud) : await this.api.crearHorario(id, solicitud);
      this.lista.update((l) => ordenar([...l.filter((x) => x.horarioId !== h.horarioId), h]));
      this.limpiar();
    } catch (err) {
      const p = leerProblema(err);
      this.error.set(Object.values(p.campos)[0] ?? p.titulo);
    } finally {
      this.guardando.set(false);
    }
  }

  protected async eliminar(h: Horario): Promise<void> {
    this.error.set(null);
    try {
      await this.api.eliminarHorario(this.equipo().dispositivoId, h.horarioId);
      this.lista.update((l) => l.filter((x) => x.horarioId !== h.horarioId));
      if (this.editando() === h.horarioId) this.limpiar();
    } catch (err) {
      this.error.set(`No se pudo eliminar el horario. ${leerProblema(err).titulo}`);
    }
  }
}
