import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { PerfilUsuario } from '../../core/api/modelos';
import { leerProblema } from '../../core/api/problema';
import { AuthService } from '../../core/auth/auth.service';
import { AvisoPrivacidadComponent } from '../auth/aviso-privacidad.component';

/** Ajustes del hogar (XVI-H-1): cuenta, privacidad, sesión y eliminación de la cuenta (RF-29, CU-17). */
@Component({
  selector: 'app-ajustes',
  imports: [ReactiveFormsModule, AvisoPrivacidadComponent],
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
  private readonly router = inject(Router);
  protected readonly perfil = signal<PerfilUsuario | null>(null);
  protected readonly errorPerfil = signal(false);
  protected readonly confirmando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly contrasena = new FormControl('', { nonNullable: true, validators: [Validators.required] });

  async ngOnInit(): Promise<void> {
    try {
      this.perfil.set(await this.api.perfil());
    } catch {
      this.errorPerfil.set(true);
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
