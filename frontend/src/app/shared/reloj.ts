import { InjectionToken } from '@angular/core';

/** Reloj de pared en milisegundos; las pruebas lo reemplazan por uno fijo. */
export const RELOJ = new InjectionToken<() => number>('RELOJ', { factory: () => Date.now });

/** RF-11: sin muestras durante 15 s (tres intervalos de 5 s) la lectura deja de ser actual. */
export const UMBRAL_DESACTUALIZADA_MS = 15_000;
