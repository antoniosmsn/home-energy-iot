import { ChangeDetectionStrategy, Component, OnInit, inject, input, output, signal } from '@angular/core';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { formatearNumero } from '../../core/format/formato-cr';
import { ConectividadService } from '../../core/offline/conectividad.service';

type Campo = 'kwh' | 'fuente';

/** Límite diario del equipo (RF-17): se ofrece el sugerido del tipo con su fuente; aplica desde la siguiente muestra. */
@Component({
  selector: 'app-limite',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="panel p-5 sm:p-6" aria-labelledby="limite-titulo">
      <h2 id="limite-titulo" class="font-semibold">Límite diario</h2>
      <p class="mt-1 text-sm text-slate-600">
        @if (equipo().limite; as l) {
          Límite actual: <span class="font-medium text-slate-900 tabular-nums">{{ numero(l.kWhDiarios) }} kWh por día</span>
          @if (l.fuente) {
            · {{ l.fuente }}
          }
        } @else {
          Sin límite. Al superarlo recibirá una alerta.
        }
      </p>
      @if (sugerido(); as s) {
        <div class="mt-3 flex flex-wrap items-center gap-x-3 gap-y-1 rounded-lg bg-acento-suave px-4 py-3 text-sm text-slate-800">
          <span>Sugerido para {{ equipo().tipo }}: <span class="font-medium tabular-nums">{{ numero(s.kWh) }} kWh por día</span>
            @if (s.fuente) {
              · Fuente: {{ s.fuente }}
            }
          </span>
          <button type="button" class="btn-texto" data-testid="usar-sugerido" (click)="usarSugerido()">Usar sugerido</button>
        </div>
      }
      <div class="mt-4 grid gap-4 sm:grid-cols-2">
        <div>
          <label for="limite-kwh" class="etiqueta">kWh por día</label>
          <input id="limite-kwh" inputmode="decimal" autocomplete="off" class="campo tabular-nums" placeholder="0,80" [value]="kwh()"
            (input)="kwh.set($any($event.target).value)"
            [attr.aria-invalid]="!!errores().kwh" [attr.aria-describedby]="errores().kwh ? 'limite-kwh-error' : null" />
          @if (errores().kwh; as m) {
            <p id="limite-kwh-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <div>
          <label for="limite-fuente" class="etiqueta">Fuente (opcional)</label>
          <input id="limite-fuente" maxlength="200" autocomplete="off" class="campo" placeholder="Por ejemplo, etiqueta del fabricante" [value]="fuente()"
            (input)="fuente.set($any($event.target).value)"
            [attr.aria-invalid]="!!errores().fuente" [attr.aria-describedby]="errores().fuente ? 'limite-fuente-error' : null" />
          @if (errores().fuente; as m) {
            <p id="limite-fuente-error" class="error-campo">{{ m }}</p>
          }
        </div>
      </div>
      <div class="mt-4 flex flex-wrap items-center gap-3">
        <button type="button" class="btn-secundario" data-testid="guardar-limite" (click)="guardar()" [disabled]="guardando() || !enLinea()">
          {{ guardando() ? 'Guardando…' : 'Guardar límite' }}
        </button>
        @if (aviso(); as a) {
          <p class="text-sm" [class]="a.error ? 'error-campo' : 'font-medium text-emerald-800'" role="status">{{ a.texto }}</p>
        }
      </div>
    </section>
  `,
})
export class LimiteComponent implements OnInit {
  private readonly api = inject(DispositivosApi);
  protected readonly enLinea = inject(ConectividadService).enLinea;
  readonly equipo = input.required<Dispositivo>();
  /** Límite sugerido del tipo (RF-16) con su fuente, si lo tiene. */
  readonly sugerido = input<{ kWh: number; fuente: string | null } | null>(null);
  readonly actualizado = output<Dispositivo>();

  protected readonly kwh = signal('');
  protected readonly fuente = signal('');
  protected readonly errores = signal<Partial<Record<Campo, string>>>({});
  protected readonly guardando = signal(false);
  protected readonly aviso = signal<{ texto: string; error: boolean } | null>(null);
  protected readonly numero = formatearNumero;

  ngOnInit(): void {
    const l = this.equipo().limite;
    if (l) {
      this.kwh.set(formatearNumero(l.kWhDiarios));
      this.fuente.set(l.fuente ?? '');
    }
  }

  protected usarSugerido(): void {
    const s = this.sugerido();
    if (!s) return;
    this.kwh.set(formatearNumero(s.kWh));
    this.fuente.set(s.fuente ?? '');
  }

  protected async guardar(): Promise<void> {
    this.aviso.set(null);
    const texto = this.kwh().trim().replace(',', '.');
    const e: Partial<Record<Campo, string>> = {};
    if (!texto) e.kwh = 'Indique el límite en kWh por día.';
    else if (!/^\d+(\.\d+)?$/.test(texto)) e.kwh = 'Use un número, por ejemplo 0,80.';
    else if (!/^\d+(\.\d{1,2})?$/.test(texto)) e.kwh = 'El límite admite como máximo dos decimales.';
    else if (Number(texto) < 0.01 || Number(texto) > 9999.99) e.kwh = 'El límite debe estar entre 0,01 y 9 999,99 kWh.';
    this.errores.set(e);
    if (e.kwh) return;
    this.guardando.set(true);
    try {
      const d = await this.api.guardarLimite(this.equipo().dispositivoId, { kWhDiarios: Number(texto), fuente: this.fuente().trim() || null });
      this.aviso.set({ texto: 'Límite guardado. Aplica desde la siguiente lectura.', error: false });
      // El estado del equipo lo dicen los avisos de las órdenes: uno que llegó mientras tanto es más nuevo que esta respuesta.
      const actual = this.equipo();
      this.actualizado.emit({ ...d, estadoConfirmado: actual.estadoConfirmado, bloqueadoPorLimite: actual.bloqueadoPorLimite });
    } catch (err) {
      const p = leerProblema(err);
      const campos: Partial<Record<Campo, string>> = {};
      if (p.campos['kWhDiarios']) campos.kwh = p.campos['kWhDiarios'];
      if (p.campos['fuente']) campos.fuente = p.campos['fuente'];
      this.errores.set(campos);
      if (!campos.kwh && !campos.fuente) this.aviso.set({ texto: p.titulo, error: true });
    } finally {
      this.guardando.set(false);
    }
  }
}
