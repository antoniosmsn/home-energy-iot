import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ProblemaApi, leerProblema } from '../../core/api/problema';
import { AuthService } from '../../core/auth/auth.service';
import { inicioDe } from '../../core/auth/guards';
import { ModoGuardadoService } from '../../core/offline/modo-guardado.service';
import { MarcoAuthComponent } from './marco-auth.component';

const AVISOS: Record<string, string> = {
  sesion: 'Su sesión terminó. Inicie sesión de nuevo para continuar.',
  eliminada: 'Su cuenta y sus datos fueron eliminados.',
  restablecida: 'Contraseña actualizada. Ya puede iniciar sesión.',
};

/** Inicio de sesión (RF-02, CU-02). */
@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink, MarcoAuthComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-marco-auth titulo="Iniciar sesión" subtitulo="Consulte en tiempo real cuánto consume su hogar.">
      @if (aviso(); as a) {
        <p class="aviso-ok mb-5" role="status">{{ a }}</p>
      }
      <form [formGroup]="form" (ngSubmit)="entrar()" novalidate class="space-y-5">
        @if (problema(); as p) {
          <div class="aviso-error" role="alert">
            <p class="font-semibold">{{ p.titulo }}</p>
            @if (p.detalle) {
              <p class="mt-0.5">{{ p.detalle }}</p>
            }
          </div>
        }
        <div>
          <label for="correo" class="etiqueta">Correo</label>
          <input id="correo" type="email" autocomplete="email" inputmode="email" formControlName="correo" class="campo"
            [attr.aria-invalid]="!!error('correo')" [attr.aria-describedby]="error('correo') ? 'correo-error' : null" />
          @if (error('correo'); as m) {
            <p id="correo-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <div>
          <div class="flex items-baseline justify-between">
            <label for="contrasena" class="etiqueta">Contraseña</label>
            <a routerLink="/recover" class="text-sm font-medium text-acento hover:underline">¿La olvidó?</a>
          </div>
          <input id="contrasena" type="password" autocomplete="current-password" formControlName="contrasena" class="campo"
            [attr.aria-invalid]="!!error('contrasena')" [attr.aria-describedby]="error('contrasena') ? 'contrasena-error' : null" />
          @if (error('contrasena'); as m) {
            <p id="contrasena-error" class="error-campo">{{ m }}</p>
          }
        </div>
        <button type="submit" class="btn-primario w-full" [disabled]="enviando()">{{ enviando() ? 'Entrando…' : 'Entrar' }}</button>
      </form>
      @if (modo.disponible()) {
        <div class="mt-6 border-t border-slate-200 pt-5">
          <p class="text-sm text-slate-700">Sin conexión con el servidor no se puede iniciar sesión. Puede ver la última información guardada en este dispositivo, sin hacer cambios.</p>
          <button type="button" data-testid="ver-guardada" class="btn-secundario mt-3 w-full" (click)="modo.entrar()">Ver información guardada (solo lectura)</button>
        </div>
      }
      <p pie>¿No tiene cuenta? <a routerLink="/register" class="font-medium text-acento hover:underline">Crear una cuenta</a></p>
    </app-marco-auth>
  `,
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly modo = inject(ModoGuardadoService);
  private readonly parametros = toSignal(inject(ActivatedRoute).queryParamMap);
  /** Sigue al parámetro: al volver la red el login puede reutilizarse con otro motivo (RNF-12). */
  protected readonly aviso = computed(() => AVISOS[this.parametros()?.get('motivo') ?? ''] ?? null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    correo: ['', [Validators.required]],
    contrasena: ['', [Validators.required]],
  });
  protected readonly enviado = signal(false);
  protected readonly enviando = signal(false);
  protected readonly problema = signal<ProblemaApi | null>(null);

  protected error(campo: 'correo' | 'contrasena'): string | null {
    if (!this.enviado() || this.form.controls[campo].valid) return null;
    return campo === 'correo' ? 'Ingrese su correo.' : 'Ingrese su contraseña.';
  }

  protected async entrar(): Promise<void> {
    this.enviado.set(true);
    this.problema.set(null);
    if (this.form.invalid) return;
    this.enviando.set(true);
    try {
      const { correo, contrasena } = this.form.getRawValue();
      const s = await this.auth.login(correo.trim(), contrasena);
      await this.router.navigateByUrl(inicioDe(s.rol === 'Administrador'));
    } catch (e) {
      this.problema.set(leerProblema(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
