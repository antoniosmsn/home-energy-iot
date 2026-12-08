import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Accion, ComandosApi } from '../../core/api/comandos.api';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { ComandoCambiado, ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { nuevoUuid } from '../../shared/uuid';

type Aviso = { texto: string; tipo: 'ok' | 'error' };

const RESULTADO: Record<string, (accion: string) => Aviso> = {
  confirmado: (a) => ({ texto: `Listo: el equipo se ${a === 'encender' ? 'encendió' : 'apagó'}.`, tipo: 'ok' }),
  rechazado: () => ({ texto: 'El equipo rechazó la orden y conserva su estado.', tipo: 'error' }),
  sin_respuesta: () => ({ texto: 'El equipo no respondió en 10 segundos y conserva su estado anterior. Puede intentarlo de nuevo.', tipo: 'error' }),
  sustituido: () => ({ texto: 'La orden fue reemplazada por el apagado por límite.', tipo: 'error' }),
};

/**
 * Control del equipo (RF-24, RF-25): interruptores de control remoto y apagado automático, y encendido o apagado
 * manual. Una orden queda «Pendiente…» hasta que el hub avisa su resultado; el estado solo cambia con la confirmación
 * del equipo. Encender un equipo apagado por límite exige confirmarlo. El backend es la barrera; aquí se explica.
 */
@Component({
  selector: 'app-control',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="panel p-5 sm:p-6" aria-labelledby="control-titulo">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <h2 id="control-titulo" class="font-semibold">Control</h2>
        <span data-testid="estado-equipo" class="rounded-full px-3 py-1 text-sm font-medium" [class]="estado().clase">{{ estado().texto }}</span>
      </div>

      @if (equipo().bloqueadoPorLimite) {
        <p data-testid="bloqueado" class="mt-3 rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-900">
          Se apagó por superar su límite diario. Para volver a encenderlo hoy debe confirmarlo.
        </p>
      }

      @if (puedeOperar()) {
        <div class="mt-4 flex flex-wrap gap-3">
          <button type="button" class="btn-primario" data-testid="encender" (click)="pedir('encender')" [disabled]="ocupado()">Encender</button>
          <button type="button" class="btn-secundario" data-testid="apagar" (click)="pedir('apagar')" [disabled]="ocupado()">Apagar</button>
        </div>
      } @else {
        <p data-testid="sin-control" class="mt-3 text-sm text-slate-600">
          {{ equipo().controlable ? 'Habilite el control remoto para encenderlo o apagarlo desde aquí.' : 'Este tipo de equipo no admite control remoto.' }}
        </p>
      }

      <p data-testid="estado-comando" role="status" aria-live="polite" class="mt-3 text-sm empty:hidden"
        [class]="pendiente() ? 'text-slate-700' : aviso()?.tipo === 'ok' ? 'font-medium text-emerald-800' : 'text-red-800'">@if (pendiente(); as p) {Pendiente… esperando que el equipo confirme la orden de {{ p.accion }}.} @else if (aviso(); as a) {{{ a.texto }}}</p>

      @if (confirmando()) {
        <div role="alertdialog" aria-modal="true" aria-labelledby="desbloqueo-titulo" aria-describedby="desbloqueo-texto"
          class="mt-4 rounded-lg border border-amber-300 bg-white p-4 shadow-md">
          <h3 id="desbloqueo-titulo" class="font-semibold">¿Encender de todos modos?</h3>
          <p id="desbloqueo-texto" class="mt-1 text-sm text-slate-700">
            Este equipo se apagó automáticamente por superar su límite diario. Si lo enciende, seguirá sumando consumo hoy.
          </p>
          <div class="mt-3 flex flex-wrap gap-3">
            <button #confirmar type="button" class="btn-primario" data-testid="confirmar-desbloqueo" (click)="confirmarDesbloqueo()">Sí, encender</button>
            <button type="button" class="btn-secundario" (click)="confirmando.set(false)">Cancelar</button>
          </div>
        </div>
      }

      <div class="mt-6 space-y-4 border-t border-slate-100 pt-4">
        <div>
          <label class="flex min-h-11 items-center gap-3 text-sm font-medium" [class.text-slate-400]="!equipo().controlable">
            <input id="control-remoto" type="checkbox" class="size-5 accent-acento" [checked]="equipo().controlRemotoHabilitado"
              [disabled]="!equipo().controlable || guardandoControl() || !enLinea()" (change)="cambiarControl($any($event.target))"
              aria-describedby="ayuda-control-remoto" />
            Control remoto
          </label>
          <p id="ayuda-control-remoto" class="ayuda">
            {{ equipo().controlable ? 'Permite encender y apagar el equipo desde la aplicación y con horarios.' : 'Este tipo de equipo no admite control remoto.' }}
          </p>
        </div>
        <div>
          <label class="flex min-h-11 items-center gap-3 text-sm font-medium" [class.text-slate-400]="!automaticoDisponible()">
            <input id="apagado-automatico" type="checkbox" class="size-5 accent-acento" [checked]="equipo().apagadoAutomatico"
              [disabled]="!automaticoDisponible() || guardandoControl() || !enLinea()" (change)="cambiarAutomatico($any($event.target))"
              aria-describedby="ayuda-apagado-automatico" />
            Apagado automático al superar el límite
          </label>
          <p id="ayuda-apagado-automatico" data-testid="ayuda-apagado-automatico" class="ayuda">{{ ayudaAutomatico() }}</p>
        </div>
        @if (errorControl(); as m) {
          <p class="error-campo" role="alert">{{ m }}</p>
        }
      </div>
    </section>
  `,
})
export class ControlComponent {
  private readonly comandos = inject(ComandosApi);
  private readonly dispositivos = inject(DispositivosApi);
  private readonly realtime = inject(ConsumoRealtimeService);
  protected readonly enLinea = inject(ConectividadService).enLinea;
  readonly equipo = input.required<Dispositivo>();
  readonly actualizado = output<Dispositivo>();

  protected readonly pendiente = signal<{ comandoId: string | null; accion: string } | null>(null);
  protected readonly aviso = signal<Aviso | null>(null);
  protected readonly confirmando = signal(false);
  protected readonly guardandoControl = signal(false);
  protected readonly errorControl = signal<string | null>(null);
  private readonly botonConfirmar = viewChild<ElementRef<HTMLButtonElement>>('confirmar');
  /** Última orden resuelta por esta vista: un confirmado tardío (acuse después de los 10 s) corrige su aviso. */
  private ultimo: { comandoId: string; accion: string } | null = null;
  /** Si el aviso del hub se pierde (desconexión), se consulta el comando poco después de su vencimiento. */
  protected verificacionMs = 12_000;
  private temporizador?: ReturnType<typeof setTimeout>;
  /** Cuenta los avisos que cambiaron el estado del equipo: una consulta que tardó no pisa uno llegado mientras tanto. */
  private avisosEquipo = 0;
  /** Estado del último aviso: el input `equipo` recién lo refleja en la siguiente detección de cambios del padre. */
  private ultimoAviso: Pick<Dispositivo, 'estadoConfirmado' | 'bloqueadoPorLimite'> | null = null;

  protected readonly puedeOperar = computed(() => this.equipo().controlable && this.equipo().controlRemotoHabilitado);
  protected readonly ocupado = computed(() => !!this.pendiente() || this.confirmando() || !this.enLinea());
  protected readonly automaticoDisponible = computed(() => !this.equipo().protegido && this.puedeOperar());
  protected readonly ayudaAutomatico = computed(() => {
    const e = this.equipo();
    if (e.protegido) return 'Equipo protegido: nunca se apaga automáticamente, aunque supere su límite.';
    if (!e.controlable) return 'Este tipo de equipo no admite control remoto.';
    if (!e.controlRemotoHabilitado) return 'Requiere tener el control remoto habilitado.';
    return 'Al superar el límite diario se apaga solo; volver a encenderlo hoy requiere confirmación.';
  });
  protected readonly estado = computed(() => {
    const s = this.equipo().estadoConfirmado;
    return s === null
      ? { texto: 'Estado sin confirmar', clase: 'bg-slate-100 text-slate-700' }
      : s
        ? { texto: 'Encendido', clase: 'bg-emerald-50 text-emerald-800' }
        : { texto: 'Apagado', clase: 'bg-slate-100 text-slate-700' };
  });

  constructor() {
    this.realtime.comandos$.pipe(takeUntilDestroyed()).subscribe((e) => this.aplicar(e));
    inject(DestroyRef).onDestroy(() => clearTimeout(this.temporizador));
  }

  protected pedir(accion: Accion): void {
    if (accion === 'encender' && this.equipo().bloqueadoPorLimite) {
      this.confirmando.set(true);
      queueMicrotask(() => this.botonConfirmar()?.nativeElement.focus());
      return;
    }
    void this.enviar(accion, false);
  }

  protected confirmarDesbloqueo(): void {
    this.confirmando.set(false);
    void this.enviar('encender', true);
  }

  /** Cada intento lleva un requestId nuevo: un reintento del navegador de la misma solicitud no duplica la orden. */
  private async enviar(accion: Accion, confirmarDesbloqueo: boolean): Promise<void> {
    this.aviso.set(null);
    this.pendiente.set({ comandoId: null, accion });
    try {
      const r = await this.comandos.solicitar(this.equipo().dispositivoId, { accion, confirmarDesbloqueo, requestId: nuevoUuid() });
      if (!this.pendiente()) return;
      this.pendiente.set({ comandoId: r.comandoId, accion });
      // El aviso del hub pudo llegar antes que la respuesta del POST.
      const ya = this.realtime.comandos().get(r.comandoId);
      if (ya) this.aplicar(ya);
      this.programarVerificacion(r.comandoId, this.verificacionMs);
    } catch (err) {
      this.pendiente.set(null);
      // La vista no sabía del bloqueo (se perdió el aviso del apagado por límite): se refleja y se pide confirmarlo.
      if (accion === 'encender' && !confirmarDesbloqueo && err instanceof HttpErrorResponse && err.status === 409
          && String(err.error?.type ?? '').endsWith('/requiere-confirmacion')) {
        this.actualizado.emit({ ...this.equipo(), estadoConfirmado: false, bloqueadoPorLimite: true });
        // Se abre el diálogo directamente: el equipo nuevo llega a esta vista en la siguiente detección de cambios.
        this.confirmando.set(true);
        queueMicrotask(() => this.botonConfirmar()?.nativeElement.focus());
        return;
      }
      this.aviso.set({ texto: leerProblema(err).titulo, tipo: 'error' });
    }
  }

  private programarVerificacion(comandoId: string, ms: number): void {
    clearTimeout(this.temporizador);
    if (this.pendiente()?.comandoId !== comandoId) return;
    this.temporizador = setTimeout(() => void this.verificar(comandoId), ms);
  }

  private async verificar(comandoId: string): Promise<void> {
    if (this.pendiente()?.comandoId !== comandoId) return;
    try {
      const c = await this.comandos.obtener(comandoId);
      if (c.estado !== 'pendiente') {
        // La fila de la orden guarda lo que aplicó esa orden; el estado vigente y el bloqueo son los del equipo, que
        // otra orden (p. ej. el apagado por límite) pudo cambiar después.
        const antes = this.avisosEquipo;
        const consultado = c.estado === 'confirmado' ? await this.dispositivos.obtener(c.dispositivoId) : this.equipo();
        const actual = this.avisosEquipo === antes ? consultado : (this.ultimoAviso ?? this.equipo());
        this.aplicar({
          comandoId: c.comandoId, dispositivoId: c.dispositivoId, accion: c.accion, origen: c.origen, estado: c.estado,
          estadoConfirmado: actual.estadoConfirmado, bloqueadoPorLimite: actual.bloqueadoPorLimite, contexto: 'normal',
        });
        return;
      }
    } catch {
      /* sin red: se reintenta */
    }
    this.programarVerificacion(comandoId, 5_000);
  }

  /** Avisos del hub del contexto normal: el estado del equipo cambia con cualquier orden confirmada (también por límite u horario). */
  private aplicar(e: ComandoCambiado): void {
    const equipo = this.equipo();
    if (e.contexto !== 'normal' || e.dispositivoId !== equipo.dispositivoId) return;
    if (e.estado === 'confirmado') {
      this.avisosEquipo++;
      this.ultimoAviso = { estadoConfirmado: e.estadoConfirmado, bloqueadoPorLimite: e.bloqueadoPorLimite };
      this.actualizado.emit({ ...equipo, estadoConfirmado: e.estadoConfirmado, bloqueadoPorLimite: e.bloqueadoPorLimite });
    }
    const p = this.pendiente();
    if (p?.comandoId === e.comandoId && RESULTADO[e.estado]) {
      clearTimeout(this.temporizador);
      this.pendiente.set(null);
      this.ultimo = { comandoId: e.comandoId, accion: p.accion };
      this.aviso.set(RESULTADO[e.estado](p.accion));
    } else if (!p && this.ultimo?.comandoId === e.comandoId && (e.estado === 'confirmado' || e.estado === 'rechazado')) {
      this.aviso.set(RESULTADO[e.estado](this.ultimo.accion));
    }
  }

  protected cambiarControl(casilla: HTMLInputElement): void {
    // Sin control remoto no hay apagado automático (el backend lo exige).
    const habilitado = casilla.checked;
    void this.guardarControl(habilitado, habilitado && this.equipo().apagadoAutomatico, casilla);
  }

  protected cambiarAutomatico(casilla: HTMLInputElement): void {
    void this.guardarControl(this.equipo().controlRemotoHabilitado, casilla.checked, casilla);
  }

  private async guardarControl(controlRemotoHabilitado: boolean, apagadoAutomatico: boolean, casilla: HTMLInputElement): Promise<void> {
    this.errorControl.set(null);
    this.guardandoControl.set(true);
    try {
      const d = await this.dispositivos.guardarControl(this.equipo().dispositivoId, { controlRemotoHabilitado, apagadoAutomatico });
      // El estado del equipo lo dicen los avisos de las órdenes: uno que llegó mientras tanto es más nuevo que esta respuesta.
      const actual = this.equipo();
      this.actualizado.emit({ ...d, estadoConfirmado: actual.estadoConfirmado, bloqueadoPorLimite: actual.bloqueadoPorLimite });
    } catch (err) {
      this.errorControl.set(`No se guardó el cambio. ${leerProblema(err).titulo}`);
      // La casilla vuelve a mostrar el valor vigente (el enlace no cambió, así que no la repinta solo).
      casilla.checked = !casilla.checked;
    } finally {
      this.guardandoControl.set(false);
    }
  }
}
