import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { leerProblema } from '../../core/api/problema';
import { AuthService } from '../../core/auth/auth.service';
import { MarcoAuthComponent } from './marco-auth.component';

/** Solicitud del enlace de recuperación (RF-03, CU-02 alternativo); la respuesta no revela si el correo existe. */
@Component({
  selector: 'app-recuperar',
  imports: [ReactiveFormsModule, RouterLink, MarcoAuthComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-marco-auth titulo="Recuperar contraseña" subtitulo="Le enviaremos un enlace para crear una contraseña nueva.">
      @if (mensaje(); as m) {
        <p class="aviso-ok" role="status">{{ m }}</p>
      } @else {
        <form [formGroup]="form" (ngSubmit)="enviar()" novalidate class="space-y-5">
          @if (problema(); as p) {
            <p class="aviso-error" role="alert">{{ p }}</p>
          }
          <div>
            <label for="correo" class="etiqueta">Correo de la cuenta</label>
            <input id="correo" type="email" autocomplete="email" inputmode="email" formControlName="correo" class="campo"
              [attr.aria-invalid]="enviado() && form.invalid" [attr.aria-describedby]="enviado() && form.invalid ? 'correo-error' : null" />
            @if (enviado() && form.invalid) {
              <p id="correo-error" class="error-campo">Escriba un correo válido.</p>
            }
          </div>
          <button type="submit" class="btn-primario w-full" [disabled]="enviando()">{{ enviando() ? 'Enviando…' : 'Enviar enlace' }}</button>
        </form>
      }
      <p pie><a routerLink="/login" class="font-medium text-acento hover:underline">Volver a iniciar sesión</a></p>
    </app-marco-auth>
  `,
})
export class RecuperarComponent {
  private readonly auth = inject(AuthService);
  protected readonly form = inject(NonNullableFormBuilder).group({ correo: ['', [Validators.required, Validators.email]] });
  protected readonly enviado = signal(false);
  protected readonly enviando = signal(false);
  protected readonly mensaje = signal<string | null>(null);
  protected readonly problema = signal<string | null>(null);

  protected async enviar(): Promise<void> {
    this.enviado.set(true);
    this.problema.set(null);
    if (this.form.invalid) return;
    this.enviando.set(true);
    try {
      this.mensaje.set(await this.auth.solicitarRecuperacion(this.form.getRawValue().correo.trim()));
    } catch (e) {
      this.problema.set(leerProblema(e).titulo);
    } finally {
      this.enviando.set(false);
    }
  }
}
