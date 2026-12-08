import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo, DispositivoSolicitud, TipoDispositivo } from '../../core/api/modelos';
import { ProblemaApi, leerProblema } from '../../core/api/problema';
import { formatearFechaCR, formatearNumero } from '../../core/format/formato-cr';
import { IconoComponent } from '../../shared/icono.component';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { ComandosComponent } from './comandos.component';
import { ControlComponent } from './control.component';
import { EscenarioComponent } from './escenario.component';
import { HorariosComponent } from './horarios.component';
import { LimiteComponent } from './limite.component';
import { estadoSensor } from './estado-sensor';

const PERIODOS = /^\s*\d{2}:\d{2}-\d{2}:\d{2}(\s*,\s*\d{2}:\d{2}-\d{2}:\d{2})*\s*$/;
type Campo = 'nombre' | 'tipoId' | 'habitacion' | 'perfil.potenciaBaseW' | 'perfil.variacionPct' | 'perfil.periodosUso';

/**
 * Alta (`/devices/new`) y detalle/edición (`/devices/:id`) de un equipo (RF-04 a RF-07, CU-03/04). El alta básica pide
 * nombre, tipo y habitación y muestra los valores sugeridos; el perfil se personaliza aparte. El detalle agrega el
 * control (RF-24, RF-25), el límite diario (RF-17), los horarios (RF-23) y el historial de órdenes (RF-31).
 */
@Component({
  selector: 'app-dispositivo-form',
  imports: [ReactiveFormsModule, RouterLink, IconoComponent, EscenarioComponent, ControlComponent, LimiteComponent, HorariosComponent, ComandosComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a routerLink="/devices" class="btn-texto -ml-2"><app-icono nombre="atras" [tamano]="18" />Equipos</a>

    @if (noEncontrado()) {
      <div class="panel mt-4 p-6">
        <h1 class="titulo-pagina">Equipo no encontrado</h1>
        <p class="mt-2 text-sm text-slate-600">Puede que se haya eliminado. Vuelva a la lista para ver sus equipos actuales.</p>
      </div>
    } @else {
      <h1 class="titulo-pagina mt-2">{{ id() ? (equipo()?.nombre ?? 'Equipo') : 'Agregar equipo' }}</h1>

      @if (equipo(); as e) {
        <dl class="panel mt-6 grid grid-cols-2 gap-x-6 gap-y-4 p-5 sm:grid-cols-4">
          <div>
            <dt class="text-xs font-medium text-slate-600">Sensor</dt>
            <dd class="mt-1"><span class="rounded-full px-2 py-0.5 text-xs font-medium" [class]="sensor(e.estadoSensor).clase">{{ sensor(e.estadoSensor).texto }}</span></dd>
          </div>
          <div>
            <dt class="text-xs font-medium text-slate-600">Última lectura</dt>
            <dd class="mt-1 text-sm">{{ e.ultimaLecturaUtc ? fecha(e.ultimaLecturaUtc) : 'Sin lecturas' }}</dd>
          </div>
          <div>
            <dt class="text-xs font-medium text-slate-600">Límite diario</dt>
            <dd class="mt-1 text-sm">{{ e.limite ? numero(e.limite.kWhDiarios) + ' kWh' : 'Sin límite' }}</dd>
          </div>
          <div>
            <dt class="text-xs font-medium text-slate-600">Control remoto</dt>
            <dd class="mt-1 text-sm">{{ e.controlable ? (e.controlRemotoHabilitado ? 'Habilitado' : 'Deshabilitado') : 'No admite' }}</dd>
          </div>
        </dl>
        <div class="mt-4 space-y-4">
          <app-control [equipo]="e" (actualizado)="equipo.set($event)" />
          @if (!cargando()) {
            <app-limite [equipo]="e" [sugerido]="limiteSugerido()" (actualizado)="equipo.set($event)" />
          }
          <app-escenario [equipo]="e" (actualizado)="escenarioAplicado($event)" />
          <app-horarios [equipo]="e" />
          <app-comandos [dispositivoId]="e.dispositivoId" />
        </div>
      }

      @if (problema(); as p) {
        <div class="aviso-error mt-6" role="alert">
          <p class="font-semibold">{{ p.titulo }}</p>
          @if (p.detalle) {
            <p class="mt-0.5">{{ p.detalle }}</p>
          }
          @if (p.estado === 409) {
            <button type="button" class="btn-secundario mt-3" (click)="recargar()"><app-icono nombre="recargar" [tamano]="18" />Cargar la versión actual</button>
          }
        </div>
      }

      @if (cargando()) {
        <div class="panel mt-6 space-y-4 p-6" aria-busy="true" aria-label="Cargando">
          @for (i of [1, 2, 3]; track i) {
            <span class="block h-11 animate-pulse rounded-lg bg-slate-100"></span>
          }
        </div>
      } @else {
        <form [formGroup]="form" (ngSubmit)="guardar()" novalidate class="mt-6 space-y-6">
          <section class="panel space-y-5 p-5 sm:p-6">
            <div>
              <label for="nombre" class="etiqueta">Nombre</label>
              <input id="nombre" formControlName="nombre" class="campo" maxlength="80" placeholder="Por ejemplo, Refri de la cocina"
                [attr.aria-invalid]="!!error('nombre')" [attr.aria-describedby]="error('nombre') ? 'nombre-error' : null" />
              @if (error('nombre'); as m) {
                <p id="nombre-error" class="error-campo">{{ m }}</p>
              }
            </div>
            <div class="grid gap-5 sm:grid-cols-2">
              <div>
                <label for="tipo" class="etiqueta">Tipo</label>
                <select id="tipo" formControlName="tipoId" class="campo" [attr.aria-invalid]="!!error('tipoId')" [attr.aria-describedby]="error('tipoId') ? 'tipo-error' : null">
                  <option value="" disabled>Seleccione un tipo</option>
                  @for (t of tipos(); track t.tipoId) {
                    <option [value]="t.tipoId">{{ t.nombre }}</option>
                  }
                </select>
                @if (error('tipoId'); as m) {
                  <p id="tipo-error" class="error-campo">{{ m }}</p>
                }
              </div>
              <div>
                <label for="habitacion" class="etiqueta">Habitación</label>
                <input id="habitacion" formControlName="habitacion" class="campo" maxlength="60" placeholder="Por ejemplo, Cocina"
                  [attr.aria-invalid]="!!error('habitacion')" [attr.aria-describedby]="error('habitacion') ? 'habitacion-error' : null" />
                @if (error('habitacion'); as m) {
                  <p id="habitacion-error" class="error-campo">{{ m }}</p>
                }
              </div>
            </div>

            @if (tipo(); as t) {
              <div class="rounded-lg bg-acento-suave px-4 py-3 text-sm text-slate-800">
                @if (t.periodosUso) {
                  <p class="font-medium">Valores sugeridos para {{ t.nombre }}</p>
                  <p class="mt-1 tabular-nums">
                    {{ numero(t.potenciaBaseW) }} W · variación ±{{ numero(t.variacionPct) }} % · uso {{ t.periodosUso }}
                    @if (t.limiteSugeridoKWh !== null) {
                      · límite sugerido {{ numero(t.limiteSugeridoKWh) }} kWh/día
                    }
                  </p>
                  @if (t.protegido) {
                    <p class="mt-1 text-slate-600">Equipo protegido: no se apaga a distancia.</p>
                  }
                } @else {
                  <p>{{ t.nombre }} no tiene valores sugeridos: indique la potencia y los períodos de uso de su equipo.</p>
                }
              </div>
            }
          </section>

          <section class="panel p-5 sm:p-6" aria-labelledby="perfil-titulo">
            <h2 id="perfil-titulo" class="font-semibold">Perfil de consumo</h2>
            @if (!perfilObligatorio()) {
              <label class="mt-3 flex min-h-11 cursor-pointer items-center gap-3 text-sm">
                <input id="personalizar" type="checkbox" class="size-5 accent-acento" [checked]="personalizar()" (change)="personalizar.set(!personalizar())" />
                Personalizar los valores de mi equipo
              </label>
            } @else {
              <p class="mt-1 text-sm text-slate-600">{{ id() ? 'Ajuste los valores con los que se simula su equipo.' : 'Este tipo requiere sus propios valores.' }}</p>
            }
            @if (perfilVisible()) {
              <div class="mt-4 grid gap-5 sm:grid-cols-2">
                <div>
                  <label for="potencia" class="etiqueta">Potencia base (W)</label>
                  <input id="potencia" type="number" inputmode="decimal" min="0" max="999999.99" step="0.01" [formControl]="potencia" class="campo"
                    [attr.aria-invalid]="!!error('perfil.potenciaBaseW')" [attr.aria-describedby]="error('perfil.potenciaBaseW') ? 'potencia-error' : null" />
                  @if (error('perfil.potenciaBaseW'); as m) {
                    <p id="potencia-error" class="error-campo">{{ m }}</p>
                  }
                </div>
                <div>
                  <label for="variacion" class="etiqueta">Variación (%)</label>
                  <input id="variacion" type="number" inputmode="decimal" min="0" max="100" step="0.01" [formControl]="variacion" class="campo"
                    [attr.aria-invalid]="!!error('perfil.variacionPct')" [attr.aria-describedby]="error('perfil.variacionPct') ? 'variacion-error' : null" />
                  @if (error('perfil.variacionPct'); as m) {
                    <p id="variacion-error" class="error-campo">{{ m }}</p>
                  }
                </div>
                <div class="sm:col-span-2">
                  <label for="periodos" class="etiqueta">Períodos de uso</label>
                  <input id="periodos" [formControl]="periodos" class="campo" placeholder="06:00-08:00, 18:00-22:00"
                    [attr.aria-invalid]="!!error('perfil.periodosUso')" [attr.aria-describedby]="error('perfil.periodosUso') ? 'periodos-error' : 'periodos-ayuda'" />
                  @if (error('perfil.periodosUso'); as m) {
                    <p id="periodos-error" class="error-campo">{{ m }}</p>
                  } @else {
                    <p id="periodos-ayuda" class="ayuda">Horas en formato 24 h, separadas por comas. Use 00:00-24:00 para todo el día.</p>
                  }
                </div>
              </div>
            }
          </section>

          <div class="flex flex-wrap gap-3">
            <button type="submit" class="btn-primario" [disabled]="guardando() || !enLinea()">{{ guardando() ? 'Guardando…' : 'Guardar' }}</button>
            <a routerLink="/devices" class="btn-secundario">Cancelar</a>
          </div>
        </form>

        @if (equipo(); as e) {
          <section class="mt-10 border-t border-slate-200 pt-6" aria-labelledby="eliminar-titulo">
            <h2 id="eliminar-titulo" class="font-semibold">Eliminar equipo</h2>
            <p class="mt-1 text-sm text-slate-600">Deja de medirse y desaparece de su lista. Su historial de consumo se conserva.</p>
            @if (confirmarEliminar()) {
              <div class="mt-4 flex flex-wrap items-center gap-3" role="group" aria-label="Confirmar eliminación">
                <span class="text-sm font-medium">¿Eliminar «{{ e.nombre }}»?</span>
                <button type="button" class="btn-peligro" (click)="eliminar()" [disabled]="guardando() || !enLinea()">Sí, eliminar</button>
                <button type="button" class="btn-secundario" (click)="confirmarEliminar.set(false)">Cancelar</button>
              </div>
            } @else {
              <button type="button" class="btn-secundario mt-4 text-red-700" (click)="confirmarEliminar.set(true)">Eliminar equipo</button>
            }
          </section>
        }
      }
    }
  `,
})
export class DispositivoFormComponent {
  private readonly api = inject(DispositivosApi);
  private readonly router = inject(Router);
  /** Angular reutiliza el componente al pasar de /devices/1 a /devices/2: el id sigue a la ruta. */
  protected readonly id = signal<number | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    nombre: ['', [Validators.required, Validators.maxLength(80)]],
    tipoId: ['', [Validators.required]],
    habitacion: ['', [Validators.required, Validators.maxLength(60)]],
  });
  protected readonly potencia = new FormControl<number | null>(null, [Validators.required, Validators.min(0), Validators.max(999999.99)]);
  protected readonly variacion = new FormControl<number | null>(0, [Validators.required, Validators.min(0), Validators.max(100)]);
  protected readonly periodos = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(PERIODOS)] });

  protected readonly tipos = signal<TipoDispositivo[]>([]);
  protected readonly equipo = signal<Dispositivo | null>(null);
  protected readonly cargando = signal(true);
  protected readonly guardando = signal(false);
  protected readonly enviado = signal(false);
  protected readonly noEncontrado = signal(false);
  protected readonly confirmarEliminar = signal(false);
  protected readonly personalizar = signal(false);
  protected readonly problema = signal<ProblemaApi | null>(null);

  private readonly tipoId = toSignal(this.form.controls.tipoId.valueChanges, { initialValue: '' });
  protected readonly tipo = computed(() => this.tipos().find((t) => t.tipoId === Number(this.tipoId())) ?? null);
  /** Un tipo sin perfil sugerido exige valores propios; al editar el perfil siempre está visible. */
  protected readonly perfilObligatorio = computed(() => this.id() !== null || (this.tipo() !== null && !this.tipo()!.periodosUso));
  protected readonly perfilVisible = computed(() => this.perfilObligatorio() || this.personalizar());
  /** Límite sugerido del tipo del equipo (RF-16), con su fuente. */
  protected readonly limiteSugerido = computed(() => {
    const t = this.tipos().find((x) => x.tipoId === this.equipo()?.tipoId);
    return t?.limiteSugeridoKWh != null ? { kWh: t.limiteSugeridoKWh, fuente: t.fuente } : null;
  });

  protected readonly sensor = estadoSensor;
  /** El cambio de escenario sube la revisión y deja el sensor pendiente hasta que el simulador lo confirme (RF-32). */
  protected escenarioAplicado(p: { escenario: string; revision: number; potenciaBaseW: number; variacionPct: number; periodosUso: string }): void {
    const e = this.equipo();
    if (e) this.equipo.set({ ...e, revision: p.revision, estadoSensor: 'pendiente', perfil: { ...e.perfil, escenario: p.escenario } });
  }

  /** Sin conexión no se edita (RF-27). */
  protected readonly enLinea = inject(ConectividadService).enLinea;
  protected readonly fecha = formatearFechaCR;
  protected readonly numero = formatearNumero;

  constructor() {
    inject(ActivatedRoute)
      .paramMap.pipe(takeUntilDestroyed())
      .subscribe((p) => void this.cargar(Number(p.get('id')) || null));
    // Un aviso del sensor con la revisión vigente (o más nueva) confirma el cambio de escenario sin recargar.
    inject(ConsumoRealtimeService)
      .cambiosSensor$.pipe(takeUntilDestroyed())
      .subscribe((ev) => {
        const e = this.equipo();
        if (e && ev.dispositivoId === e.dispositivoId && ev.revision >= e.revision) this.equipo.set({ ...e, estadoSensor: ev.estadoSensor });
      });
  }

  private async cargar(id: number | null): Promise<void> {
    this.id.set(id);
    this.equipo.set(null);
    this.problema.set(null);
    this.noEncontrado.set(false);
    this.confirmarEliminar.set(false);
    this.enviado.set(false);
    this.cargando.set(true);
    try {
      const [tipos, equipo] = await Promise.all([this.api.tipos(), id ? this.api.obtener(id) : Promise.resolve(null)]);
      if (this.id() !== id) return;
      this.tipos.set(tipos);
      if (equipo) this.cargarEquipo(equipo);
    } catch (e) {
      if (this.id() !== id) return;
      const p = leerProblema(e);
      if (p.estado === 404) this.noEncontrado.set(true);
      else this.problema.set(p);
    } finally {
      if (this.id() === id) this.cargando.set(false);
    }
  }

  protected error(campo: Campo): string | null {
    const servidor = this.problema()?.campos[campo];
    if (servidor) return servidor;
    if (!this.enviado()) return null;
    switch (campo) {
      case 'nombre':
        return this.form.controls.nombre.value.trim() ? null : 'Ingrese un nombre para el equipo.';
      case 'tipoId':
        return this.form.controls.tipoId.valid ? null : 'Seleccione un tipo de equipo.';
      case 'habitacion':
        return this.form.controls.habitacion.value.trim() ? null : 'Indique la habitación donde está.';
      case 'perfil.potenciaBaseW':
        if (!this.perfilVisible() || this.potencia.valid) return null;
        return this.potencia.value === null ? 'Indique la potencia base.' : 'La potencia debe estar entre 0 y 999 999,99 W.';
      case 'perfil.variacionPct':
        if (!this.perfilVisible() || this.variacion.valid) return null;
        return this.variacion.value === null ? 'Indique la variación (0 si es constante).' : 'La variación debe estar entre 0 y 100 %.';
      default:
        if (!this.perfilVisible() || this.periodos.valid) return null;
        return this.periodos.value.trim() ? 'Use el formato HH:mm-HH:mm, separando varios períodos con comas.' : 'Indique al menos un período de uso.';
    }
  }

  protected async guardar(): Promise<void> {
    this.enviado.set(true);
    this.problema.set(null);
    const campos: Campo[] = ['nombre', 'tipoId', 'habitacion', 'perfil.potenciaBaseW', 'perfil.variacionPct', 'perfil.periodosUso'];
    if (campos.some((c) => this.error(c))) {
      queueMicrotask(() => (document.querySelector('[aria-invalid="true"]') as HTMLElement | null)?.focus());
      return;
    }
    const v = this.form.getRawValue();
    const solicitud: DispositivoSolicitud = {
      nombre: v.nombre.trim(),
      tipoId: Number(v.tipoId),
      habitacion: v.habitacion.trim(),
      perfil: this.perfilVisible() ? { potenciaBaseW: this.potencia.value!, variacionPct: this.variacion.value!, periodosUso: this.periodos.value.trim() } : null,
    };
    this.guardando.set(true);
    try {
      const id = this.id();
      if (id) await this.api.actualizar(id, { ...solicitud, revision: this.equipo()!.revision });
      else await this.api.crear(solicitud);
      await this.router.navigateByUrl('/devices');
    } catch (e) {
      const p = leerProblema(e);
      if (p.estado === 404) this.noEncontrado.set(true);
      else this.problema.set(p);
    } finally {
      this.guardando.set(false);
    }
  }

  protected async recargar(): Promise<void> {
    const id = this.id();
    if (!id) return;
    this.problema.set(null);
    try {
      this.cargarEquipo(await this.api.obtener(id));
    } catch (e) {
      this.problema.set(leerProblema(e));
    }
  }

  protected async eliminar(): Promise<void> {
    const id = this.id();
    if (!id) return;
    this.guardando.set(true);
    try {
      await this.api.eliminar(id);
      await this.router.navigateByUrl('/devices');
    } catch (e) {
      this.problema.set(leerProblema(e));
    } finally {
      this.guardando.set(false);
    }
  }

  private cargarEquipo(e: Dispositivo): void {
    this.equipo.set(e);
    this.form.setValue({ nombre: e.nombre, tipoId: String(e.tipoId), habitacion: e.habitacion });
    this.potencia.setValue(e.perfil.potenciaBaseW);
    this.variacion.setValue(e.perfil.variacionPct);
    this.periodos.setValue(e.perfil.periodosUso);
  }
}
