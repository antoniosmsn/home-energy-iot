import { Injectable, OnDestroy, inject } from '@angular/core';
import { AuthService } from '../auth/auth.service';

/** Copia guardada de una consulta: el valor y cuándo se obtuvo del servidor. */
export interface Copia<T> {
  valor: T;
  guardadoUtc: string;
  /** La última consulta falló: el valor puede no ser el actual. */
  desactualizada: boolean;
}

/** Resultado de `consultar`: `guardada` indica que el valor viene de la copia y no del servidor. */
export type Lectura<T> = Copia<T> & { guardada: boolean };

interface Almacen {
  usuarioId: string;
  entradas: Record<string, Copia<unknown>>;
}

const CLAVE = 'he:lecturas';

/**
 * Copia local de consultas de solo lectura para el modo sin conexión (RF-27). Guarda una sola cuenta a la vez: lo que
 * guarde otra cuenta reemplaza la copia anterior, una cuenta distinta nunca lee la ajena y al cerrar sesión se borra.
 * No guarda datos de sesión (el token vive solo en memoria).
 */
@Injectable({ providedIn: 'root' })
export class CacheLecturaService implements OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly suscripcion = this.auth.salida$.subscribe(() => this.borrar());
  /** Cuenta dueña de la copia mientras se ve sin sesión (RNF-12); con sesión manda siempre la cuenta de la sesión. */
  private lectorSinSesion: string | null = null;

  /** Hay una copia guardada en el dispositivo (de cualquier cuenta). */
  hayCopia(): boolean {
    const a = this.almacen();
    return !!a && Object.keys(a.entradas).length > 0;
  }

  /** Permite leer, sin sesión, la copia de la cuenta que la guardó; devuelve false si no hay copia. */
  abrirSinSesion(): boolean {
    const a = this.almacen();
    if (!a || !Object.keys(a.entradas).length) return false;
    this.lectorSinSesion = a.usuarioId;
    return true;
  }

  cerrarSinSesion(): void {
    this.lectorSinSesion = null;
  }

  leer<T>(clave: string): Copia<T> | null {
    const a = this.almacen();
    const usuario = this.auth.usuarioId() ?? this.lectorSinSesion;
    if (!a || !usuario || a.usuarioId !== usuario) return null;
    return (a.entradas[clave] as Copia<T> | undefined) ?? null;
  }

  guardar<T>(clave: string, valor: T): Copia<T> | null {
    const usuario = this.auth.usuarioId();
    if (!usuario) return null;
    const previo = this.almacen();
    const a: Almacen = previo && previo.usuarioId === usuario ? previo : { usuarioId: usuario, entradas: {} };
    const copia: Copia<T> = { valor, guardadoUtc: new Date().toISOString(), desactualizada: false };
    a.entradas[clave] = copia;
    this.escribir(a);
    return copia;
  }

  /**
   * Consulta el servidor y, solo si responde, sustituye la copia. Si falla devuelve la copia de la cuenta marcada como
   * desactualizada; sin copia, propaga el error. Si la sesión cambió mientras se consultaba, la respuesta es de la
   * cuenta anterior: no se guarda ni se devuelve. `guardarSi` permite a quien consulta descartar una respuesta que ya no
   * le sirve (p. ej. una consulta más nueva terminó antes): se devuelve pero no sustituye la copia.
   */
  async consultar<T>(clave: string, fn: () => Promise<T>, guardarSi: () => boolean = () => true): Promise<Lectura<T>> {
    // Sin sesión nunca se consulta al servidor: en el modo de información guardada (RNF-12) se lee la copia, y al
    // terminarlo una consulta tardía falla aquí en vez de salir sin token y provocar un 401.
    if (!this.auth.autenticado()) {
      const copia = this.leer<T>(clave);
      if (!copia) throw new Error('No hay información guardada para esta consulta.');
      return { ...copia, guardada: true };
    }
    const generacion = this.auth.generacion;
    const vigente = () => {
      if (this.auth.generacion !== generacion) throw new Error('La sesión cambió durante la consulta.');
    };
    try {
      const valor = await fn();
      vigente();
      const copia = (guardarSi() ? this.guardar(clave, valor) : null) ?? { valor, guardadoUtc: new Date().toISOString(), desactualizada: false };
      return { ...copia, guardada: false };
    } catch (e) {
      vigente();
      const previa = this.leer<T>(clave);
      if (!previa) throw e;
      const marcada = { ...previa, desactualizada: true };
      const a = this.almacen();
      if (a) {
        a.entradas[clave] = marcada;
        this.escribir(a);
      }
      return { ...marcada, guardada: true };
    }
  }

  borrar(): void {
    try {
      localStorage.removeItem(CLAVE);
    } catch {
      /* almacenamiento no disponible */
    }
  }

  ngOnDestroy(): void {
    this.suscripcion.unsubscribe();
  }

  private almacen(): Almacen | null {
    try {
      const crudo = localStorage.getItem(CLAVE);
      return crudo ? (JSON.parse(crudo) as Almacen) : null;
    } catch {
      return null;
    }
  }

  private escribir(a: Almacen): void {
    try {
      localStorage.setItem(CLAVE, JSON.stringify(a));
    } catch {
      /* lleno o no disponible: la PWA sigue sin copia */
    }
  }
}
