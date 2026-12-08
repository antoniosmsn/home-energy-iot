import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { PerfilUsuario } from '../../core/api/modelos';
import { ProblemaApi, leerProblema } from '../../core/api/problema';
import { TarifaApi } from '../../core/api/tarifa.api';
import { AuthService } from '../../core/auth/auth.service';
import { fechaLocalCR, formatearFechaHoraCR } from '../../core/format/formato-cr';
import { IconoComponent } from '../../shared/icono.component';
import { RELOJ } from '../../shared/reloj';
import { AvisoPrivacidadComponent } from '../auth/aviso-privacidad.component';

type CampoTarifa = 'proveedor' | 'precio' | 'fuente' | 'fecha';
/** Clave camelCase con la que el backend devuelve el error de cada campo. */
const CLAVE_SERVIDOR: Record<CampoTarifa, string> = { proveedor: 'proveedor', precio: 'precioKWh', fuente: 'fuente', fecha: 'fechaTarifa' };

/**
 * Ajustes del hogar (XVI-H-1): cuenta, tarifa eléctrica (RF-20), acceso a la simulación acelerada (RF-35), privacidad,
 * sesión y eliminación de la cuenta (RF-29, CU-17).
 */
@Component({
  selector: 'app-ajustes',
  imports: [ReactiveFormsModule, RouterLink, IconoComponent, AvisoPrivacidadComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="titulo-pagina">Ajustes</h1>

    <section class="panel mt-6 p-5 sm:p-6" aria-labelledby="cuenta-titulo">
      <h2 id="cuenta-titulo" class="font-semibold">Cuenta</h2>
      @if (perfil(); as p) {
        <dl class="mt-3 grid gap-3 text-sm sm:grid-cols-2">
          <div><dt class="text-slate-600">Nombre</dt><dd class="mt-0.5 font-medium">{{ p.nombre }}</dd></div>
          <div><dt class="text-slate-600">Correo</dt><dd class="mt-0.5 font-medium break-all">{{ p.correo }}</dd></div>
        </dl>
      } @else if (errorPerfil()) {
        <p class="mt-3 text-sm text-slate-600">No se pudieron cargar los datos de la cuenta.</p>
      } @else {
        <span class="mt-3 block h-10 animate-pulse rounded bg-slate-100" aria-busy="true" aria-label="Cargando"></span>
      }
    </section>

    <section class="panel mt-4 p-5 sm:p-6" aria-labelledby="tarifa-titulo">
      <h2 id="tarifa-titulo" class="font-semibold">Tarifa eléctrica</h2>
      <p class="mt-1 text-sm text-slate-600">
        Con el precio por kWh de su proveedor la aplicación estima el costo aproximado de su consumo. Consulte el pliego vigente de su
        distribuidora o de la ARESEP.
      </p>
      @if (tarifaActual(); as t) {
        <p class="mt-2 text-sm text-slate-600">Última actualización {{ t }}</p>
      }
      <form [formGroup]="tarifa" (ngSubmit)="guardarTarifa()" novalidate class="mt-4 grid gap-4 sm:grid-cols-2">
        <div>
          <label for="tarifa-proveedor" class="etiqueta">Proveedor</label>
          <input id="tarifa-proveedor" formControlName="proveedor" maxlength="80" autocomplete="off" class="campo" placeholder="CNFL, ICE, ESPH…"
            [attr.aria-invalid]="!!errorTarifa('proveedor')" [attr.aria-describedby]="errorTarifa('proveedor') ? 'tarifa-proveedor-error' : null" />
          @if (errorTarifa('proveedor'); as m) {
            <p id="tarifa-proveedor-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <div>
          <label for="tarifa-precio" class="etiqueta">Precio por kWh (₡)</label>
          <input id="tarifa-precio" formControlName="precio" inputmode="decimal" autocomplete="off" class="campo tabular-nums" placeholder="110,50"
            [attr.aria-invalid]="!!errorTarifa('precio')" [attr.aria-describedby]="errorTarifa('precio') ? 'tarifa-precio-error' : null" />
          @if (errorTarifa('precio'); as m) {
            <p id="tarifa-precio-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <div>
          <label for="tarifa-fuente" class="etiqueta">Fuente</label>
          <input id="tarifa-fuente" formControlName="fuente" maxlength="200" autocomplete="off" class="campo" placeholder="Pliego tarifario ARESEP"
            [attr.aria-invalid]="!!errorTarifa('fuente')" [attr.aria-describedby]="errorTarifa('fuente') ? 'tarifa-fuente-error' : null" />
          @if (errorTarifa('fuente'); as m) {
            <p id="tarifa-fuente-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <div>
          <label for="tarifa-fecha" class="etiqueta">Fecha de la tarifa</label>
          <input id="tarifa-fecha" type="date" formControlName="fecha" [max]="hoy()" class="campo"
            [attr.aria-invalid]="!!errorTarifa('fecha')" [attr.aria-describedby]="errorTarifa('fecha') ? 'tarifa-fecha-error' : null" />
          @if (errorTarifa('fecha'); as m) {
            <p id="tarifa-fecha-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <div class="flex flex-wrap items-center gap-3 sm:col-span-2">
          <button type="submit" class="btn-primario" data-testid="guardar-tarifa" [disabled]="guardandoTarifa()">
            {{ guardandoTarifa() ? 'Guardando…' : 'Guardar tarifa' }}
          </button>
          @if (tarifaGuardada()) {
            <p data-testid="tarifa-guardada" role="status" class="text-sm font-medium text-emerald-800">Tarifa guardada.</p>
          }
          @if (problemaTarifa(); as p) {
            @if (sinErroresDeCampo()) {
              <p class="error-campo" role="alert">{{ p.titulo }}</p>
            }
          }
        </div>
      </form>
    </section>

    <section class="panel mt-4 p-5 sm:p-6" aria-labelledby="simulacion-titulo">
      <h2 id="simulacion-titulo" class="font-semibold">Simulación acelerada</h2>
      <p class="mt-1 text-sm text-slate-600">
        Recorra un día de consumo en minutos con copias de sus equipos, sin tocar sus datos reales.
      </p>
      <a routerLink="/simulation" class="btn-secundario mt-4"><app-icono nombre="simulacion" [tamano]="18" />Abrir simulación</a>
    </section>

    <section class="panel mt-4 p-5 sm:p-6" aria-labelledby="sesion-titulo">
      <h2 id="sesion-titulo" class="font-semibold">Sesión</h2>
      <p class="mt-1 text-sm text-slate-600">La sesión se cierra sola tras 30 minutos sin actividad.</p>
      <button type="button" class="btn-secundario mt-4" (click)="salir()">Cerrar sesión</button>
      @if (errorSalida(); as m) {
        <p class="error-campo" role="alert">{{ m }}</p>
      }
    </section>

    <div class="mt-4"><app-aviso-privacidad /></div>

    <section class="mt-10 border-t border-slate-200 pt-6" aria-labelledby="eliminar-titulo">
      <h2 id="eliminar-titulo" class="font-semibold text-red-800">Eliminar cuenta</h2>
      <p class="mt-1 text-sm text-slate-600">Se eliminan su cuenta, su hogar, sus equipos y sus mediciones. No se puede deshacer.</p>
      @if (!confirmando()) {
        <button type="button" class="btn-secundario mt-4 text-red-700" (click)="confirmando.set(true)">Eliminar mi cuenta</button>
      } @else {
        <form (ngSubmit)="eliminar()" novalidate class="mt-4 max-w-sm space-y-4">
          <div>
            <label for="confirmar-contrasena" class="etiqueta">Confirme con su contraseña</label>
            <input id="confirmar-contrasena" type="password" autocomplete="current-password" [formControl]="contrasena" class="campo"
              [attr.aria-invalid]="!!error()" [attr.aria-describedby]="error() ? 'confirmar-error' : null" />
            @if (error(); as m) {
              <p id="confirmar-error" class="error-campo">{{ m }}</p>
            }
          </div>
          <div class="flex flex-wrap gap-3">
            <button type="submit" class="btn-peligro" [disabled]="enviando()">{{ enviando() ? 'Eliminando…' : 'Eliminar definitivamente' }}</button>
            <button type="button" class="btn-secundario" (click)="cancelar()">Cancelar</button>
          </div>
        </form>
      }
    </section>
  `,
})
export class AjustesComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly api = inject(DispositivosApi);
  private readonly tarifas = inject(TarifaApi);
  private readonly router = inject(Router);
  private readonly reloj = inject(RELOJ);
  protected readonly perfil = signal<PerfilUsuario | null>(null);
  protected readonly errorPerfil = signal(false);
  protected readonly confirmando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly contrasena = new FormControl('', { nonNullable: true, validators: [Validators.required] });

  protected readonly tarifa = new FormGroup({
    proveedor: new FormControl('', { nonNullable: true }),
    precio: new FormControl('', { nonNullable: true }),
    fuente: new FormControl('', { nonNullable: true }),
    fecha: new FormControl('', { nonNullable: true }),
  });
  protected readonly hoy = () => fechaLocalCR(this.reloj());
  protected readonly tarifaActual = signal<string | null>(null);
  protected readonly guardandoTarifa = signal(false);
  protected readonly tarifaGuardada = signal(false);
  private readonly erroresTarifa = signal<Partial<Record<CampoTarifa, string>>>({});
  protected readonly problemaTarifa = signal<ProblemaApi | null>(null);

  async ngOnInit(): Promise<void> {
    void this.cargarTarifa();
    try {
      this.perfil.set(await this.api.perfil());
    } catch {
      this.errorPerfil.set(true);
    }
  }

  private async cargarTarifa(): Promise<void> {
    try {
      const t = await this.tarifas.obtener();
      // Si la persona ya empezó a escribir (o guardó), su versión manda.
      if (!t || this.tarifa.dirty || this.tarifaGuardada()) return;
      this.tarifa.setValue({ proveedor: t.proveedor, precio: String(t.precioKWh).replace('.', ','), fuente: t.fuente, fecha: t.fechaTarifa });
      this.tarifaActual.set(formatearFechaHoraCR(t.actualizadoUtc));
    } catch {
      /* el formulario queda vacío: se puede registrar igual */
    }
  }

  protected errorTarifa(campo: CampoTarifa): string | null {
    return this.erroresTarifa()[campo] ?? null;
  }

  /** Un error del servidor que no corresponde a ningún campo del formulario se muestra junto al botón. */
  protected sinErroresDeCampo(): boolean {
    return Object.keys(this.erroresTarifa()).length === 0;
  }

  /** Validación local con los mismos límites que la API (TarifaRequest). */
  private validarTarifa(): Partial<Record<CampoTarifa, string>> {
    const v = this.tarifa.getRawValue();
    const e: Partial<Record<CampoTarifa, string>> = {};
    if (!v.proveedor.trim()) e.proveedor = 'Indique el proveedor.';
    const precio = v.precio.trim().replace(',', '.');
    if (!precio) e.precio = 'Indique el precio por kWh.';
    else if (!/^\d+(\.\d{1,4})?$/.test(precio)) e.precio = 'Use un número con como máximo cuatro decimales.';
    else if (Number(precio) <= 0) e.precio = 'El precio por kWh debe ser mayor que cero.';
    if (!v.fuente.trim()) e.fuente = 'Indique la fuente de la tarifa.';
    if (!v.fecha) e.fecha = 'Indique la fecha de la tarifa.';
    else if (v.fecha > this.hoy()) e.fecha = 'La fecha de la tarifa no puede ser futura.';
    return e;
  }

  protected async guardarTarifa(): Promise<void> {
    this.tarifaGuardada.set(false);
    this.problemaTarifa.set(null);
    const errores = this.validarTarifa();
    this.erroresTarifa.set(errores);
    if (Object.keys(errores).length) return;
    const v = this.tarifa.getRawValue();
    this.guardandoTarifa.set(true);
    try {
      const t = await this.tarifas.guardar({
        proveedor: v.proveedor.trim(),
        precioKWh: Number(v.precio.trim().replace(',', '.')),
        fuente: v.fuente.trim(),
        fechaTarifa: v.fecha,
      });
      this.tarifaActual.set(formatearFechaHoraCR(t.actualizadoUtc));
      this.tarifaGuardada.set(true);
    } catch (e) {
      const p = leerProblema(e);
      this.problemaTarifa.set(p);
      const campos: Partial<Record<CampoTarifa, string>> = {};
      for (const c of Object.keys(CLAVE_SERVIDOR) as CampoTarifa[]) if (p.campos[CLAVE_SERVIDOR[c]]) campos[c] = p.campos[CLAVE_SERVIDOR[c]];
      this.erroresTarifa.set(campos);
    } finally {
      this.guardandoTarifa.set(false);
    }
  }

  protected readonly errorSalida = signal<string | null>(null);

  protected async salir(): Promise<void> {
    this.errorSalida.set(null);
    try {
      await this.auth.cerrarSesion();
    } catch (e) {
      this.errorSalida.set(`No se pudo cerrar la sesión. ${leerProblema(e).titulo}`);
      return;
    }
    await this.router.navigateByUrl('/login');
  }

  protected cancelar(): void {
    this.confirmando.set(false);
    this.contrasena.reset();
    this.error.set(null);
  }

  protected async eliminar(): Promise<void> {
    this.error.set(null);
    if (this.contrasena.invalid) {
      this.error.set('Ingrese su contraseña para confirmar.');
      return;
    }
    this.enviando.set(true);
    try {
      await this.auth.eliminarCuenta(this.contrasena.value);
      await this.router.navigate(['/login'], { queryParams: { motivo: 'eliminada' } });
    } catch (e) {
      this.error.set(leerProblema(e).titulo);
    } finally {
      this.enviando.set(false);
    }
  }
}
