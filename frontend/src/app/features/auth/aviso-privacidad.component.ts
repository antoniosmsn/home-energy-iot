import { ChangeDetectionStrategy, Component } from '@angular/core';

/** Aviso de privacidad (RF-30): qué datos se guardan y para qué. Se muestra al registrarse y en Ajustes. */
@Component({
  selector: 'app-aviso-privacidad',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section aria-labelledby="aviso-titulo" class="rounded-lg border border-slate-200 bg-slate-50 p-4 text-sm leading-relaxed text-slate-700">
      <h2 id="aviso-titulo" class="font-semibold text-slate-900">Aviso de privacidad</h2>
      <ul class="mt-2 list-disc space-y-1.5 pl-5">
        <li>Guardamos su nombre, su correo y su contraseña protegida con Argon2id; la contraseña nunca se guarda en texto.</li>
        <li>Guardamos los equipos que registre y las mediciones de consumo que generan. En esta versión las mediciones son simuladas.</li>
        <li>Usamos estos datos solo para mostrarle el consumo de su hogar, calcular alertas y recomendaciones y proteger su cuenta.</li>
        <li>La administración del sistema gestiona cuentas, pero no ve el consumo de su hogar.</li>
        <li>Registramos la fecha en que acepta este aviso. Puede eliminar su cuenta y sus datos cuando quiera desde Ajustes.</li>
      </ul>
    </section>
  `,
})
export class AvisoPrivacidadComponent {}
