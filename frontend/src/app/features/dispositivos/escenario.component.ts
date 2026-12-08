import { ChangeDetectionStrategy, Component, OnInit, inject, input, output, signal } from '@angular/core';
import { DispositivosApi, PerfilActualizado } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { ConectividadService } from '../../core/offline/conectividad.service';

export const ESCENARIOS: { valor: string; texto: string; ayuda: string }[] = [
  { valor: 'normal', texto: 'Normal', ayuda: 'Consumo según el perfil y sus períodos de uso.' },
  { valor: 'elevado', texto: 'Consumo elevado', ayuda: 'El equipo consume más de lo habitual.' },
  { valor: 'desconectado', texto: 'Sensor desconectado', ayuda: 'El sensor deja de enviar lecturas.' },
];

/** Escenario de simulación del equipo (RF-07): se aplica con la revisión vigente y el sensor queda pendiente (RF-32). */
@Component({
  selector: 'app-escenario',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="panel p-5 sm:p-6" aria-labelledby="escenario-titulo">
      <h2 id="escenario-titulo" class="font-semibold">Escenario de simulación</h2>
      <div class="mt-4 flex flex-col gap-3 sm:flex-row sm:items-end">
        <div class="flex-1">
          <label for="escenario" class="etiqueta">Escenario</label>
          <select id="escenario" class="campo" [value]="elegido()" (change)="elegido.set($any($event.target).value)">
            @for (e of escenarios; track e.valor) {
              <option [value]="e.valor">{{ e.texto }}</option>
            }
          </select>
        </div>
        <button type="button" class="btn-secundario" data-testid="aplicar-escenario" (click)="aplicar()"
          [disabled]="guardando() || !enLinea() || elegido() === equipo().perfil.escenario">{{ guardando() ? 'Aplicando…' : 'Aplicar' }}</button>
      </div>
      <p class="ayuda">{{ ayuda() }}</p>
      @if (aviso(); as a) {
        <p class="mt-3 text-sm" [class]="a.error ? 'aviso-error' : 'aviso-ok'" role="status">{{ a.texto }}</p>
      }
    </section>
  `,
})
export class EscenarioComponent implements OnInit {
  private readonly api = inject(DispositivosApi);
  protected readonly enLinea = inject(ConectividadService).enLinea;
  readonly equipo = input.required<Dispositivo>();
  readonly actualizado = output<PerfilActualizado>();

  protected readonly escenarios = ESCENARIOS;
  protected readonly elegido = signal('');
  protected readonly guardando = signal(false);
  protected readonly aviso = signal<{ texto: string; error: boolean } | null>(null);
  protected readonly ayuda = () => ESCENARIOS.find((e) => e.valor === this.elegido())?.ayuda ?? '';

  ngOnInit(): void {
    this.elegido.set(this.equipo().perfil.escenario);
  }

  protected async aplicar(): Promise<void> {
    const e = this.equipo();
    this.guardando.set(true);
    this.aviso.set(null);
    try {
      const p = await this.api.actualizarPerfil(e.dispositivoId, {
        potenciaBaseW: e.perfil.potenciaBaseW,
        variacionPct: e.perfil.variacionPct,
        periodosUso: e.perfil.periodosUso,
        escenario: this.elegido(),
        revision: e.revision,
      });
      this.aviso.set({ texto: 'Escenario guardado. El sensor queda pendiente hasta que el simulador aplique el cambio.', error: false });
      this.actualizado.emit(p);
    } catch (err) {
      const p = leerProblema(err);
      this.aviso.set({ texto: p.estado === 409 ? 'El equipo cambió mientras tanto: recargue la página e intente de nuevo.' : p.titulo, error: true });
    } finally {
      this.guardando.set(false);
    }
  }
}
