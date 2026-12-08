import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../auth/auth.service';
import { inicioDe } from '../auth/inicio';
import { ConsumoRealtimeService } from '../realtime/consumo-realtime.service';
import { CacheLecturaService } from './cache-lectura.service';
import { ConectividadService } from './conectividad.service';

/**
 * Reapertura sin conexión (RNF-12). El token vive solo en memoria y la cookie de refresco no sirve sin red, así que al
 * abrir la PWA sin conexión no hay sesión. Si el dispositivo guarda una copia, la persona puede elegir verla en modo de
 * solo lectura: únicamente Inicio y Consumo, sin acciones ni datos de otra cuenta. No hay desbloqueo local con
 * contraseña; la copia es la de la última cuenta que usó el dispositivo y se borra al cerrar sesión. Al volver la red el
 * modo termina y se recupera la sesión con la cookie o se pide iniciar sesión; si el servidor la rechaza (401), la copia
 * se borra porque esa sesión ya no está autorizada.
 */
@Injectable({ providedIn: 'root' })
export class ModoGuardadoService {
  private readonly auth = inject(AuthService);
  private readonly cache = inject(CacheLecturaService);
  private readonly router = inject(Router);
  private readonly realtime = inject(ConsumoRealtimeService);
  private readonly enLinea = inject(ConectividadService).enLinea;
  private readonly estado = signal(false);
  /** La última restauración no obtuvo respuesta: hay red en el navegador, pero el servidor no contesta. */
  private readonly sinServidor = signal(false);

  readonly activo = this.estado.asReadonly();
  /**
   * Se ofrece sin sesión y con una copia guardada cuando no hay red o cuando el servidor no respondió al recuperar la
   * sesión (`navigator.onLine` no garantiza que el servidor esté accesible).
   */
  readonly disponible = computed(() => (!this.enLinea() || this.sinServidor()) && !this.auth.autenticado() && this.cache.hayCopia());

  constructor() {
    effect(() => {
      if (this.enLinea() && untracked(this.estado)) void this.alVolverLaRed();
    });
  }

  async entrar(): Promise<void> {
    if (!this.disponible() || !this.cache.abrirSinSesion()) return;
    this.estado.set(true);
    await this.router.navigateByUrl('/home');
  }

  /** La persona sale del modo para iniciar sesión. */
  async salir(): Promise<void> {
    this.cerrar();
    await this.router.navigateByUrl('/login');
  }

  /** Al abrir la PWA: recupera la sesión con la cookie; si el servidor la rechaza, la copia guardada se borra. */
  async restaurarSesion(): Promise<boolean> {
    const ok = await this.auth.restaurar();
    this.sinServidor.set(!ok && !this.auth.ultimaRenovacionRechazada);
    // Si mientras tanto alguien inició sesión, la copia ya es de esa sesión y el rechazo tardío no la toca.
    if (!ok && this.auth.ultimaRenovacionRechazada && !this.auth.autenticado()) this.cache.borrar();
    return ok;
  }

  private cerrar(): void {
    this.estado.set(false);
    this.cache.cerrarSinSesion();
    void this.realtime.detener();
  }

  /**
   * Sale primero de las pantallas de la copia: Inicio y el marco se destruyen y, con la sesión, se vuelven a crear y
   * arrancan el tiempo real (navegar a la misma URL no los recrearía). Si la persona inicia sesión mientras tanto, el
   * resultado de la restauración ya no decide nada.
   */
  private async alVolverLaRed(): Promise<void> {
    this.cerrar();
    await this.router.navigateByUrl('/login');
    const ok = await this.restaurarSesion();
    if (ok) await this.router.navigateByUrl(inicioDe(this.auth.esAdmin()));
    else if (!this.auth.autenticado() && this.auth.ultimaRenovacionRechazada) await this.router.navigateByUrl('/login?motivo=sesion');
  }
}
