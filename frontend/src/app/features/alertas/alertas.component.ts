import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { leerProblema } from '../../core/api/problema';
import { AlertasService } from '../../core/alertas/alertas.service';
import { formatearEnergiaKWh, formatearHoraCR } from '../../core/format/formato-cr';
import { IconoComponent } from '../../shared/icono.component';

/**
 * Historial de alertas del hogar (RF-19, CU-09): cada equipo que superó su límite diario, con su consumo y el límite.
 * Marcar una alerta como leída la conserva en el historial.
 */
@Component({
  selector: 'app-alertas',
  imports: [RouterLink, IconoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="titulo-pagina">Alertas</h1>
    <p class="mt-1 text-sm text-slate-600">Avisos de los equipos que superaron su límite diario de consumo.</p>

    @if (error(); as m) {
      <p class="aviso-error mt-4" role="alert">{{ m }}</p>
    }

    @if (!servicio.cargada() && !servicio.lista().length) {
      @if (!errorCarga()) {
        <ul class="panel mt-6 divide-y divide-slate-100" aria-busy="true" aria-label="Cargando alertas">
          @for (i of [1, 2]; track i) {
            <li class="p-4"><span class="block h-4 w-48 animate-pulse rounded bg-slate-200"></span></li>
          }
        </ul>
      } @else {
        <p class="aviso-error mt-6" role="alert">No se pudieron cargar las alertas. Revise su conexión e intente de nuevo.</p>
      }
    } @else if (servicio.lista().length) {
      <ul class="panel mt-6 divide-y divide-slate-100" aria-label="Historial de alertas">
        @for (a of servicio.lista(); track a.alertaId) {
          <li data-testid="alerta" class="flex flex-wrap items-start justify-between gap-3 p-4" [class.bg-amber-50]="!a.leida">
            <div class="flex min-w-0 gap-3">
              <span class="mt-0.5 shrink-0" [class]="a.leida ? 'text-slate-400' : 'text-amber-700'"><app-icono nombre="alerta" [tamano]="20" /></span>
              <div class="min-w-0">
                <a [routerLink]="['/devices', a.dispositivoId]" class="font-medium text-slate-900 underline-offset-2 hover:underline">{{ a.dispositivo }}</a>
                <p class="text-sm text-slate-700">
                  Superó su límite diario: <span class="tabular-nums">{{ energia(a.consumoKWh) }}</span> de
                  <span class="tabular-nums">{{ energia(a.limiteKWh) }}</span>
                </p>
                <p class="text-xs text-slate-600">{{ dia(a.diaLocal) }} · {{ hora(a.creadaUtc) }}</p>
              </div>
            </div>
            <div class="flex shrink-0 items-center gap-3">
              <span class="rounded-full px-2.5 py-0.5 text-xs font-medium" [class]="a.leida ? 'bg-slate-100 text-slate-600' : 'bg-amber-100 text-amber-900'">
                {{ a.leida ? 'Leída' : 'No leída' }}
              </span>
              @if (!a.leida) {
                <button type="button" class="btn-texto" [attr.data-testid]="'marcar-leida-' + a.alertaId" [disabled]="marcando() === a.alertaId"
                  (click)="marcar(a.alertaId)">Marcar como leída</button>
              }
            </div>
          </li>
        }
      </ul>
    } @else {
      <div class="panel mt-6 p-6">
        <p class="font-medium">No hay alertas</p>
        <p class="mt-1 text-sm text-slate-600">Cuando un equipo supere el límite diario que le asignó, el aviso aparecerá aquí.</p>
      </div>
    }
  `,
})
export class AlertasComponent implements OnInit {
  protected readonly servicio = inject(AlertasService);
  protected readonly error = signal<string | null>(null);
  protected readonly errorCarga = signal(false);
  protected readonly marcando = signal<number | null>(null);
  protected readonly energia = formatearEnergiaKWh;
  protected readonly hora = formatearHoraCR;

  async ngOnInit(): Promise<void> {
    this.servicio.iniciar();
    try {
      await this.servicio.cargar();
    } catch {
      this.errorCarga.set(true);
    }
  }

  protected dia(iso: string): string {
    const [a, m, d] = iso.split('-').map(Number);
    return `${d}/${m}/${a}`;
  }

  protected async marcar(id: number): Promise<void> {
    this.error.set(null);
    this.marcando.set(id);
    try {
      await this.servicio.marcarLeida(id);
    } catch (e) {
      this.error.set(`No se pudo marcar la alerta como leída. ${leerProblema(e).titulo}`);
    } finally {
      this.marcando.set(null);
    }
  }
}
