import { DestroyRef, Injectable, inject, signal } from '@angular/core';

/** Conectividad del navegador (RF-27): sin conexión la PWA solo muestra la copia guardada y no edita ni controla. */
@Injectable({ providedIn: 'root' })
export class ConectividadService {
  readonly enLinea = signal(typeof navigator === 'undefined' ? true : navigator.onLine);

  constructor() {
    const actualizar = () => this.enLinea.set(navigator.onLine);
    window.addEventListener('online', actualizar);
    window.addEventListener('offline', actualizar);
    inject(DestroyRef).onDestroy(() => {
      window.removeEventListener('online', actualizar);
      window.removeEventListener('offline', actualizar);
    });
  }
}
