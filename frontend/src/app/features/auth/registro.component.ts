import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ProblemaApi, leerProblema } from '../../core/api/problema';
import { AuthService } from '../../core/auth/auth.service';
import { CONTRASENA_MAX, CONTRASENA_MIN, coincidenContrasenas, mensajeContrasena } from '../../shared/validadores';
import { AvisoPrivacidadComponent } from './aviso-privacidad.component';
import { MarcoAuthComponent } from './marco-auth.component';

type Campo = 'nombre' | 'correo' | 'contrasena' | 'confirmacion' | 'aceptaPrivacidad';

/** Registro de la cuenta con aviso de privacidad (RF-01, RF-30, CU-01). */
@Component({
  selector: 'app-registro',
  imports: [ReactiveFormsModule, RouterLink, MarcoAuthComponent, AvisoPrivacidadComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-marco-auth titulo="Crear cuenta" subtitulo="Su cuenta crea también su hogar, donde registrará sus equipos.">
      <form [formGroup]="form" (ngSubmit)="registrar()" novalidate class="space-y-5">
        @if (problema(); as p) {
          @if (!p.campos['correo']) {
            <div class="aviso-error" role="alert"><p class="font-semibold">{{ p.titulo }}</p></div>
          }
        }
        <div>
          <label for="nombre" class="etiqueta">Nombre</label>
          <input id="nombre" autocomplete="name" formControlName="nombre" class="campo" maxlength="100"
            [attr.aria-invalid]="!!error('nombre')" [attr.aria-describedby]="error('nombre') ? 'nombre-error' : null" />
          @if (error('nombre'); as m) {
            <p id="nombre-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <div>
          <label for="correo" class="etiqueta">Correo</label>
          <input id="correo" type="email" autocomplete="email" inputmode="email" formControlName="correo" class="campo" maxlength="254"
            [attr.aria-invalid]="!!error('correo')" [attr.aria-describedby]="error('correo') ? 'correo-error' : null" />
          @if (error('correo'); as m) {
            <p id="correo-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <div>
          <label for="contrasena" class="etiqueta">Contraseña</label>
          <input id="contrasena" type="password" autocomplete="new-password" formControlName="contrasena" class="campo"
            [attr.aria-invalid]="!!error('contrasena')" [attr.aria-describedby]="error('contrasena') ? 'contrasena-error' : 'contrasena-ayuda'" />
          @if (error('contrasena'); as m) {
            <p id="contrasena-error" class="error-campo">{{ m }}</p>
          } @else {
            <p id="contrasena-ayuda" class="ayuda">Entre 12 y 128 caracteres. Una frase fácil de recordar funciona bien.</p>
          }
        </div>
        <div>
          <label for="confirmacion" class="etiqueta">Confirme la contraseña</label>
          <input id="confirmacion" type="password" autocomplete="new-password" formControlName="confirmacion" class="campo"
            [attr.aria-invalid]="!!error('confirmacion')" [attr.aria-describedby]="error('confirmacion') ? 'confirmacion-error' : null" />
          @if (error('confirmacion'); as m) {
            <p id="confirmacion-error" class="error-campo">{{ m }}</p>
          }
        </div>

        <app-aviso-privacidad />
        <div>
          <label class="flex min-h-11 cursor-pointer items-start gap-3 text-sm text-slate-800">
            <input id="privacidad" type="checkbox" formControlName="aceptaPrivacidad" class="mt-0.5 size-5 shrink-0 accent-acento"
              [attr.aria-invalid]="!!error('aceptaPrivacidad')" [attr.aria-describedby]="error('aceptaPrivacidad') ? 'privacidad-error' : null" />
            <span>He leído y acepto el aviso de privacidad.</span>
          </label>
          @if (error('aceptaPrivacidad'); as m) {
            <p id="privacidad-error" class="error-campo">{{ m }}</p>
          }
        </div>

        <button type="submit" class="btn-primario w-full" [disabled]="enviando()">{{ enviando() ? 'Creando cuenta…' : 'Crear cuenta' }}</button>
      </form>
      <p pie>¿Ya tiene cuenta? <a routerLink="/login" class="font-medium text-acento hover:underline">Iniciar sesión</a></p>
    </app-marco-auth>
  `,
})
export class RegistroComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      nombre: ['', [Validators.required, Validators.maxLength(100)]],
      correo: ['', [Validators.required, Validators.email, Validators.maxLength(254)]],
      contrasena: ['', [Validators.required, Validators.minLength(CONTRASENA_MIN), Validators.maxLength(CONTRASENA_MAX)]],
      confirmacion: [''],
      aceptaPrivacidad: [false, [Validators.requiredTrue]],
    },
    { validators: coincidenContrasenas },
  );
  protected readonly enviado = signal(false);
  protected readonly enviando = signal(false);
  protected readonly problema = signal<ProblemaApi | null>(null);

  protected error(campo: Campo): string | null {
    const servidor = this.problema()?.campos[campo];
    if (servidor) return servidor;
    if (!this.enviado()) return null;
    const c = this.form.controls[campo];
    switch (campo) {
      case 'nombre':
        return c.valid ? null : String(c.value).trim() ? 'Use como máximo 100 caracteres.' : 'Ingrese su nombre.';
      case 'correo':
        return c.valid ? null : c.hasError('required') ? 'Ingrese su correo.' : 'Escriba un correo válido, por ejemplo ana@correo.com.';
      case 'contrasena':
        return mensajeContrasena(c.errors);
      case 'confirmacion':
        return this.form.hasError('noCoincide') ? 'Las contraseñas no coinciden.' : null;
      default:
        return c.valid ? null : 'Debe aceptar el aviso de privacidad para crear la cuenta.';
    }
  }

  protected async registrar(): Promise<void> {
    this.enviado.set(true);
    this.problema.set(null);
    if (!this.form.controls.nombre.value.trim()) this.form.controls.nombre.setErrors({ required: true });
    if (this.form.invalid) return;
    this.enviando.set(true);
    const { nombre, correo, contrasena } = this.form.getRawValue();
    try {
      await this.auth.registrar({ nombre: nombre.trim(), correo: correo.trim(), contrasena, aceptaPrivacidad: true });
    } catch (e) {
      const p = leerProblema(e);
      this.problema.set(p.estado === 409 ? { ...p, campos: { ...p.campos, correo: p.titulo } } : p);
      this.enviando.set(false);
      return;
    }
    try {
      await this.auth.login(correo.trim(), contrasena);
      await this.router.navigateByUrl('/devices/new');
    } catch {
      await this.router.navigateByUrl('/login');
    } finally {
      this.enviando.set(false);
    }
  }
}
