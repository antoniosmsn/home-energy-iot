import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

/** Política de contraseña de la API (12 a 128 caracteres, RNF-06). */
export const CONTRASENA_MIN = 12;
export const CONTRASENA_MAX = 128;

export function mensajeContrasena(errores: ValidationErrors | null): string | null {
  if (!errores) return null;
  if (errores['required']) return 'Ingrese una contraseña.';
  if (errores['minlength']) return `Use al menos ${CONTRASENA_MIN} caracteres.`;
  if (errores['maxlength']) return `Use como máximo ${CONTRASENA_MAX} caracteres.`;
  return null;
}

/** El grupo es inválido con `noCoincide` si `confirmacion` difiere de `contrasena`. */
export const coincidenContrasenas: ValidatorFn = (g: AbstractControl) =>
  g.get('contrasena')?.value === g.get('confirmacion')?.value ? null : { noCoincide: true };
