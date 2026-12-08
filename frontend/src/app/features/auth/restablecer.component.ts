import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { leerProblema } from '../../core/api/problema';
import { AuthService } from '../../core/auth/auth.service';
import { CONTRASENA_MAX, CONTRASENA_MIN, coincidenContrasenas, mensajeContrasena } from '../../shared/validadores';
import { MarcoAuthComponent } from './marco-auth.component';

/** Nueva contraseña desde el enlace del correo (`/reset?token=…`, válido 15 minutos y de un solo uso). */
@Component({
  selector: 'app-restablecer',
  imports: [ReactiveFormsModule, RouterLink, MarcoAuthComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-marco-auth titulo="Nueva contraseña" subtitulo="Al guardarla se cerrarán las sesiones abiertas de su cuenta.">
      @if (!token) {
        <div class="aviso-error" role="alert">
          <p class="font-semibold">El enlace no es válido.</p>
          <p class="mt-0.5">Solicite uno nuevo desde <a routerLink="/recover" class="underline">Recuperar contraseña</a>.</p>
        </div>
      } @else {
        <form [formGroup]="form" (ngSubmit)="guardar()" novalidate class="space-y-5">
          @if (problema(); as p) {
            <div class="aviso-error" role="alert">
              <p class="font-semibold">{{ p }}</p>
              <p class="mt-0.5"><a routerLink="/recover" class="underline">Solicitar un enlace nuevo</a></p>
            </div>
          }
          <div>
            <label for="contrasena" class="etiqueta">Contraseña nueva</label>
            <input id="contrasena" type="password" autocomplete="new-password" formControlName="contrasena" class="campo"
              [attr.aria-invalid]="!!errorContrasena()" aria-describedby="contrasena-ayuda" />
            @if (errorContrasena(); as m) {
              <p id="contrasena-ayuda" class="error-campo">{{ m }}</p>
            } @else {
              <p id="contrasena-ayuda" class="ayuda">Entre 12 y 128 caracteres.</p>
            }
          </div>
          <div>
            <label for="confirmacion" class="etiqueta">Confirme la contraseña</label>
            <input id="confirmacion" type="password" autocomplete="new-password" formControlName="confirmacion" class="campo"
              [attr.aria-invalid]="noCoinciden()" [attr.aria-describedby]="noCoinciden() ? 'confirmacion-error' : null" />
            @if (noCoinciden()) {
              <p id="confirmacion-error" class="error-campo">Las contraseñas no coinciden.</p>
            }
          </div>
          <button type="submit" class="btn-primario w-full" [disabled]="enviando()">{{ enviando() ? 'Guardando…' : 'Guardar contraseña' }}</button>
        </form>
      }
      <p pie><a routerLink="/login" class="font-medium text-acento hover:underline">Volver a iniciar sesión</a></p>
    </app-marco-auth>
  `,
})
export class RestablecerComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly token = inject(ActivatedRoute).snapshot.queryParamMap.get('token');
  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      contrasena: ['', [Validators.required, Validators.minLength(CONTRASENA_MIN), Validators.maxLength(CONTRASENA_MAX)]],
      confirmacion: [''],
    },
    { validators: coincidenContrasenas },
  );
  protected readonly enviado = signal(false);
  protected readonly enviando = signal(false);
  protected readonly problema = signal<string | null>(null);

  protected errorContrasena = () => (this.enviado() ? mensajeContrasena(this.form.controls.contrasena.errors) : null);
  protected noCoinciden = () => this.enviado() && this.form.hasError('noCoincide');

  protected async guardar(): Promise<void> {
    this.enviado.set(true);
    this.problema.set(null);
    if (this.form.invalid || !this.token) return;
    this.enviando.set(true);
    try {
      await this.auth.restablecer(this.token, this.form.getRawValue().contrasena);
      await this.router.navigate(['/login'], { queryParams: { motivo: 'restablecida' } });
    } catch (e) {
      this.problema.set(leerProblema(e).titulo);
    } finally {
      this.enviando.set(false);
    }
  }
}
