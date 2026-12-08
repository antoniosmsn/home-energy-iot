import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Subject, firstValueFrom, timeout } from 'rxjs';

export type Rol = 'UsuarioHogar' | 'Administrador';

/** Respuesta de login y refresh (LoginResponse, XVI-F-2). */
export interface Sesion {
  accessToken: string;
  expiresUtc: string;
  rol: Rol;
  hogarId: number | null;
}

/** `cierre`: la persona cerró sesión o eliminó su cuenta; `expirada`: venció, se revocó o cambió de cuenta. */
export type MotivoSalida = 'cierre' | 'expirada';

/** `sub` del JWT (identificador de la cuenta), o null si el token no se puede leer. */
function usuarioDe(token: string): string | null {
  try {
    const carga = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
    const sub = (JSON.parse(atob(carga)) as { sub?: unknown }).sub;
    return sub === undefined || sub === null ? null : String(sub);
  } catch {
    return null;
  }
}

export interface RegistroDatos {
  nombre: string;
  correo: string;
  contrasena: string;
  aceptaPrivacidad: boolean;
}

const AUTH = '/api/v1/auth';
/** Margen antes del vencimiento del JWT (15 min) para renovarlo sin que una solicitud llegue con el token vencido. */
const MARGEN_MS = 30_000;
/** Una renovación sin respuesta no bloquea el arranque ni las solicitudes. */
const ESPERA_REFRESH_MS = 5_000;
/** Si otra pestaña rotó la cookie al mismo tiempo, el navegador ya guarda la vigente: se reintenta una vez. */
const REINTENTO_REFRESH_MS = 500;

/**
 * Sesión de la PWA (RNF-05). El JWT vive solo en memoria; la cookie HttpOnly `he_refresh` permite recuperar la sesión
 * al recargar la página y renovar el token. Ningún dato de sesión se guarda en localStorage.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly actual = signal<Sesion | null>(null);
  private renovacion?: Promise<boolean>;
  private readonly salida = new Subject<MotivoSalida>();
  private gen = 0;
  private rechazada = false;

  /** La última renovación terminó porque el servidor rechazó la cookie (401), no por falta de respuesta. */
  get ultimaRenovacionRechazada(): boolean {
    return this.rechazada;
  }

  /** Cambia cada vez que empieza o termina una sesión; una renovación del token no la cambia. */
  get generacion(): number {
    return this.gen;
  }

  readonly sesion = this.actual.asReadonly();
  readonly autenticado = computed(() => this.actual() !== null);
  readonly esAdmin = computed(() => this.actual()?.rol === 'Administrador');
  /** Identificador de la cuenta (`sub` del JWT), para aislar por cuenta los datos guardados en el dispositivo. */
  readonly usuarioId = computed(() => {
    const s = this.actual();
    return s ? usuarioDe(s.accessToken) : null;
  });
  /** Emite cuando la sesión termina (cierre, expiración o cuenta eliminada) para limpiar estado por cuenta. */
  readonly salida$ = this.salida.asObservable();

  establecer(sesion: Sesion): void {
    this.gen++;
    this.actual.set(sesion);
  }

  async login(correo: string, contrasena: string): Promise<Sesion> {
    const s = await firstValueFrom(this.http.post<Sesion>(`${AUTH}/login`, { correo, contrasena }));
    this.establecer(s);
    return s;
  }

  async registrar(datos: RegistroDatos): Promise<void> {
    await firstValueFrom(this.http.post(`${AUTH}/register`, datos));
  }

  /** Recupera la sesión desde la cookie de refresco (al abrir la PWA). */
  restaurar(): Promise<boolean> {
    return this.refrescar();
  }

  /** Renueva el JWT; las llamadas simultáneas comparten una sola solicitud (la rotación es de un solo uso). */
  refrescar(): Promise<boolean> {
    this.renovacion ??= this.renovar().finally(() => (this.renovacion = undefined));
    return this.renovacion;
  }

  private async renovar(): Promise<boolean> {
    const gen = this.gen;
    this.rechazada = false;
    for (let intento = 1; ; intento++) {
      try {
        const s = await firstValueFrom(this.http.post<Sesion>(`${AUTH}/refresh`, null).pipe(timeout(ESPERA_REFRESH_MS)));
        if (this.gen !== gen) return false;
        const previa = this.actual();
        if (!previa) {
          this.establecer(s);
          return true;
        }
        // La cookie es del navegador: si otra pestaña entró con otra cuenta, no se adopta esa sesión aquí.
        const antes = usuarioDe(previa.accessToken);
        const ahora = usuarioDe(s.accessToken);
        if (antes !== null && ahora !== null && antes !== ahora) {
          this.terminar('expirada');
          return false;
        }
        this.actual.set(s);
        return true;
      } catch (e) {
        const rechazada = e instanceof HttpErrorResponse && e.status === 401;
        if (!rechazada) return false;
        if (intento === 1) {
          await new Promise((r) => setTimeout(r, REINTENTO_REFRESH_MS));
          continue;
        }
        this.rechazada = true;
        if (this.gen === gen) this.terminar('expirada');
        return false;
      }
    }
  }

  /** Token listo para usar: lo renueva si le quedan menos de 30 s. */
  async tokenVigente(): Promise<string | null> {
    const s = this.actual();
    if (!s) return null;
    if (Date.parse(s.expiresUtc) - Date.now() > MARGEN_MS) return s.accessToken;
    return (await this.refrescar()) ? (this.actual()?.accessToken ?? null) : null;
  }

  /**
   * Cierra la sesión en el servidor, que revoca la sesión y borra la cookie. Si no lo confirma (sin red, error 5xx), la
   * sesión local se conserva y el error se propaga: limpiarla solo en memoria dejaría la cookie vigente y la sesión se
   * restauraría al recargar. Un 401 significa que ya no estaba vigente.
   */
  async cerrarSesion(): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`${AUTH}/logout`, null));
    } catch (e) {
      if (!(e instanceof HttpErrorResponse && e.status === 401)) throw e;
    }
    this.terminar('cierre');
  }

  async solicitarRecuperacion(correo: string): Promise<string> {
    const r = await firstValueFrom(this.http.post<{ mensaje: string }>(`${AUTH}/recovery`, { correo }));
    return r.mensaje;
  }

  async restablecer(token: string, nuevaContrasena: string): Promise<void> {
    await firstValueFrom(this.http.post(`${AUTH}/reset`, { token, nuevaContrasena }));
  }

  async eliminarCuenta(contrasena: string): Promise<void> {
    await firstValueFrom(this.http.delete('/api/v1/me', { body: { contrasena } }));
    this.terminar('cierre');
  }

  /** Termina la sesión local sin llamar al servidor. */
  terminar(motivo: MotivoSalida = 'expirada'): void {
    const habia = this.actual() !== null;
    this.gen++;
    this.actual.set(null);
    if (habia) this.salida.next(motivo);
  }
}
