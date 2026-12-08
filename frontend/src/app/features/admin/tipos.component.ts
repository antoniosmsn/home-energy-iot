import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormControl, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { AdminApi } from '../../core/api/admin.api';
import { TipoAdmin, TipoSolicitud } from '../../core/api/modelos';
import { ProblemaApi, leerProblema } from '../../core/api/problema';
import { formatearNumero } from '../../core/format/formato-cr';
import { IconoComponent } from '../../shared/icono.component';

type Campo = 'nombre' | 'potenciaBaseW' | 'variacionPct' | 'periodosUso' | 'limiteSugeridoKWh' | 'fuente';

/** Catálogo de tipos de dispositivo (RF-34, XVI-F-7): alta, edición y activación; la protección fija no se edita. */
@Component({
  selector: 'app-admin-tipos',
  imports: [ReactiveFormsModule, IconoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="flex flex-wrap items-center justify-between gap-3">
      <h1 class="titulo-pagina">Tipos de dispositivo</h1>
      @if (editando() === null) {
        <button type="button" class="btn-primario" (click)="abrir(null)"><app-icono nombre="mas" [tamano]="18" />Nuevo tipo</button>
      }
    </header>

    @if (problemaLista(); as p) {
      <p class="aviso-error mt-6" role="alert">{{ p }}</p>
    }

    @if (editando() !== null) {
      <form [formGroup]="form" (ngSubmit)="guardar()" novalidate class="panel mt-6 space-y-5 p-5 sm:p-6" aria-labelledby="form-titulo">
        <h2 id="form-titulo" class="font-semibold">{{ editando() === 0 ? 'Nuevo tipo' : 'Editar ' + form.controls.nombre.value }}</h2>
        @if (problema(); as p) {
          @if (!tieneCampos(p)) {
            <p class="aviso-error" role="alert">{{ p.titulo }}</p>
          }
        }
        <div class="grid gap-5 sm:grid-cols-2">
          <div class="sm:col-span-2">
            <label for="t-nombre" class="etiqueta">Nombre</label>
            <input id="t-nombre" formControlName="nombre" class="campo" maxlength="40" [attr.aria-invalid]="!!error('nombre')" [attr.aria-describedby]="error('nombre') ? 't-nombre-error' : null" />
            @if (error('nombre'); as m) { <p id="t-nombre-error" class="error-campo">{{ m }}</p> }
          </div>
          <div>
            <label for="t-potencia" class="etiqueta">Potencia base (W)</label>
            <input id="t-potencia" type="number" inputmode="decimal" step="0.01" formControlName="potenciaBaseW" class="campo" [attr.aria-invalid]="!!error('potenciaBaseW')" [attr.aria-describedby]="error('potenciaBaseW') ? 't-potencia-error' : null" />
            @if (error('potenciaBaseW'); as m) { <p id="t-potencia-error" class="error-campo">{{ m }}</p> }
          </div>
          <div>
            <label for="t-variacion" class="etiqueta">Variación (%)</label>
            <input id="t-variacion" type="number" inputmode="decimal" step="0.01" formControlName="variacionPct" class="campo" [attr.aria-invalid]="!!error('variacionPct')" [attr.aria-describedby]="error('variacionPct') ? 't-variacion-error' : null" />
            @if (error('variacionPct'); as m) { <p id="t-variacion-error" class="error-campo">{{ m }}</p> }
          </div>
          <div>
            <label for="t-periodos" class="etiqueta">Períodos de uso sugeridos</label>
            <input id="t-periodos" formControlName="periodosUso" class="campo" placeholder="06:00-08:00, 18:00-22:00" [attr.aria-invalid]="!!error('periodosUso')" aria-describedby="t-periodos-ayuda" />
            @if (error('periodosUso'); as m) { <p id="t-periodos-ayuda" class="error-campo">{{ m }}</p> } @else { <p id="t-periodos-ayuda" class="ayuda">Vacío: quien lo use deberá indicar su propio perfil.</p> }
          </div>
          <div>
            <label for="t-limite" class="etiqueta">Límite sugerido (kWh/día)</label>
            <input id="t-limite" type="number" inputmode="decimal" step="0.01" [formControl]="limite" class="campo" [attr.aria-invalid]="!!error('limiteSugeridoKWh')" aria-describedby="t-limite-ayuda" />
            @if (error('limiteSugeridoKWh'); as m) { <p id="t-limite-ayuda" class="error-campo">{{ m }}</p> } @else { <p id="t-limite-ayuda" class="ayuda">Opcional.</p> }
          </div>
          <div class="sm:col-span-2">
            <label for="t-fuente" class="etiqueta">Fuente de los valores</label>
            <input id="t-fuente" formControlName="fuente" class="campo" maxlength="200" placeholder="Ficha técnica, norma o medición" [attr.aria-invalid]="!!error('fuente')" />
            @if (error('fuente'); as m) { <p class="error-campo">{{ m }}</p> }
          </div>
        </div>
        <fieldset class="space-y-1">
          <legend class="sr-only">Opciones</legend>
          <label class="flex min-h-11 items-center gap-3 text-sm" [class.text-slate-500]="proteccionFija()">
            <input type="checkbox" formControlName="protegido" class="size-5 accent-acento" />
            Protegido: nunca se apaga a distancia{{ proteccionFija() ? ' (fijo para este tipo)' : '' }}
          </label>
          <label class="flex min-h-11 items-center gap-3 text-sm">
            <input type="checkbox" formControlName="controlable" class="size-5 accent-acento" />
            Admite control remoto
          </label>
        </fieldset>
        <div class="flex flex-wrap gap-3">
          <button type="submit" class="btn-primario" [disabled]="guardando()">{{ guardando() ? 'Guardando…' : 'Guardar' }}</button>
          <button type="button" class="btn-secundario" (click)="cerrar()">Cancelar</button>
        </div>
      </form>
    }

    @if (tipos(); as lista) {
      <ul class="panel mt-6 divide-y divide-slate-100">
        @for (t of lista; track t.tipoId) {
          <li class="flex flex-wrap items-center gap-x-4 gap-y-2 p-4" [class.opacity-70]="!t.activo">
            <span class="min-w-0 flex-1">
              <span class="block font-medium">{{ t.nombre }}
                @if (t.protegido) { <span class="ml-1 rounded-full bg-slate-100 px-2 py-0.5 text-xs font-medium text-slate-700">Protegido</span> }
                @if (!t.activo) { <span class="ml-1 rounded-full bg-slate-100 px-2 py-0.5 text-xs font-medium text-slate-700">Inactivo</span> }
              </span>
              <span class="block text-sm text-slate-600 tabular-nums">
                {{ t.periodosUso ? numero(t.potenciaBaseW) + ' W · ±' + numero(t.variacionPct) + ' % · ' + t.periodosUso : 'Sin perfil sugerido' }}
              </span>
            </span>
            <span class="flex gap-2">
              <button type="button" class="btn-secundario" (click)="abrir(t)" [disabled]="guardando()">Editar</button>
              <button type="button" class="btn-secundario" (click)="alternar(t)" [disabled]="guardando()">{{ t.activo ? 'Desactivar' : 'Activar' }}</button>
            </span>
          </li>
        }
      </ul>
    } @else if (!problemaLista()) {
      <div class="panel mt-6 h-56 animate-pulse" aria-busy="true" aria-label="Cargando"></div>
    }
  `,
})
export class TiposComponent implements OnInit {
  private readonly api = inject(AdminApi);
  protected readonly tipos = signal<TipoAdmin[] | null>(null);
  /** null: formulario cerrado; 0: alta; n: edición del tipo n. */
  protected readonly editando = signal<number | null>(null);
  protected readonly proteccionFija = signal(false);
  protected readonly guardando = signal(false);
  protected readonly enviado = signal(false);
  protected readonly problema = signal<ProblemaApi | null>(null);
  protected readonly problemaLista = signal<string | null>(null);
  protected readonly numero = formatearNumero;

  protected readonly form = inject(NonNullableFormBuilder).group({
    nombre: ['', [Validators.required, Validators.maxLength(40)]],
    potenciaBaseW: [0, [Validators.required, Validators.min(0), Validators.max(999999.99)]],
    variacionPct: [0, [Validators.required, Validators.min(0), Validators.max(100)]],
    periodosUso: [''],
    fuente: ['', [Validators.maxLength(200)]],
    protegido: [false],
    controlable: [false],
  });
  protected readonly limite = new FormControl<number | null>(null, [Validators.min(0.01), Validators.max(999999.99)]);

  ngOnInit(): void {
    void this.cargar();
  }

  protected tieneCampos = (p: ProblemaApi) => Object.keys(p.campos).length > 0;

  protected error(campo: Campo): string | null {
    const servidor = this.problema()?.campos[campo];
    if (servidor) return servidor;
    if (!this.enviado()) return null;
    if (campo === 'limiteSugeridoKWh') return this.limite.valid ? null : 'El límite debe ser positivo y de hasta 999 999,99 kWh.';
    const c = this.form.controls[campo];
    if (campo === 'nombre') return c.value.toString().trim() ? null : 'Ingrese un nombre.';
    if (c.valid) return null;
    return { potenciaBaseW: 'La potencia debe estar entre 0 y 999 999,99 W.', variacionPct: 'La variación debe estar entre 0 y 100 %.', periodosUso: null, fuente: 'Máximo 200 caracteres.' }[campo];
  }

  protected abrir(t: TipoAdmin | null): void {
    this.problema.set(null);
    this.enviado.set(false);
    this.proteccionFija.set(!!t?.proteccionFija);
    this.form.reset({
      nombre: t?.nombre ?? '',
      potenciaBaseW: t?.potenciaBaseW ?? 0,
      variacionPct: t?.variacionPct ?? 0,
      periodosUso: t?.periodosUso ?? '',
      fuente: t?.fuente ?? '',
      protegido: t?.protegido ?? false,
      controlable: t?.controlable ?? false,
    });
    if (t?.proteccionFija) this.form.controls.protegido.disable();
    else this.form.controls.protegido.enable();
    this.limite.reset(t?.limiteSugeridoKWh ?? null);
    this.editando.set(t?.tipoId ?? 0);
    queueMicrotask(() => document.getElementById('t-nombre')?.focus());
  }

  protected cerrar(): void {
    this.editando.set(null);
  }

  protected async guardar(): Promise<void> {
    this.enviado.set(true);
    this.problema.set(null);
    const campos: Campo[] = ['nombre', 'potenciaBaseW', 'variacionPct', 'periodosUso', 'limiteSugeridoKWh', 'fuente'];
    if (campos.some((c) => this.error(c))) return;
    const v = this.form.getRawValue();
    const datos: TipoSolicitud = { ...v, nombre: v.nombre.trim(), periodosUso: v.periodosUso.trim(), fuente: v.fuente.trim() || null, limiteSugeridoKWh: this.limite.value };
    this.guardando.set(true);
    try {
      const id = this.editando();
      if (id) await this.api.actualizarTipo(id, datos);
      else await this.api.crearTipo(datos);
      this.editando.set(null);
      await this.cargar();
    } catch (e) {
      this.problema.set(leerProblema(e));
    } finally {
      this.guardando.set(false);
    }
  }

  protected async alternar(t: TipoAdmin): Promise<void> {
    this.guardando.set(true);
    try {
      await this.api.cambiarEstadoTipo(t.tipoId, !t.activo);
      await this.cargar();
    } catch (e) {
      this.problemaLista.set(leerProblema(e).titulo);
    } finally {
      this.guardando.set(false);
    }
  }

  private async cargar(): Promise<void> {
    try {
      this.tipos.set(await this.api.tipos());
      this.problemaLista.set(null);
    } catch (e) {
      this.problemaLista.set(leerProblema(e).titulo);
    }
  }
}
