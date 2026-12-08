import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { ConsumoRealtimeService } from '../realtime/consumo-realtime.service';
import { CacheLecturaService } from './cache-lectura.service';
import { ConectividadService } from './conectividad.service';
import { ModoGuardadoService } from './modo-guardado.service';

const token = (sub: number) => `x.${btoa(JSON.stringify({ sub: String(sub) }))}.y`;
const sesion = (sub: number) => ({ accessToken: token(sub), expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar' as const, hogarId: sub });
const rechazo = { status: 401, statusText: 'Unauthorized' };

describe('ModoGuardadoService (RNF-12)', () => {
  let auth: AuthService;
  let cache: CacheLecturaService;
  let conectividad: ConectividadService;
  let http: HttpTestingController;
  let navegar: ReturnType<typeof vi.spyOn>;
  const detener = vi.fn(() => Promise.resolve());

  beforeEach(() => {
    localStorage.clear();
    detener.mockClear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ConsumoRealtimeService, useValue: { detener } }],
    });
    auth = TestBed.inject(AuthService);
    cache = TestBed.inject(CacheLecturaService);
    conectividad = TestBed.inject(ConectividadService);
    http = TestBed.inject(HttpTestingController);
    navegar = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  });

  /**
   * La cuenta 7 guardó su resumen y la PWA se cerró sin cerrar sesión; al reabrirla no hay sesión en memoria (el token
   * no se guarda). Un cierre o una expiración durante el uso borra la copia, así que aquí se escribe como la dejó.
   */
  function copiaDeLaCuenta7(): void {
    localStorage.setItem('he:lecturas', JSON.stringify({ usuarioId: '7', entradas: { resumen: { valor: { total: 100 }, guardadoUtc: '2026-12-08T12:00:00Z', desactualizada: false } } }));
  }

  it('solo se ofrece sin red, sin sesión y con una copia guardada', () => {
    const modo = TestBed.inject(ModoGuardadoService);
    expect(modo.disponible()).toBe(false);

    copiaDeLaCuenta7();
    expect(modo.disponible()).toBe(false);

    conectividad.enLinea.set(false);
    expect(modo.disponible()).toBe(true);

    auth.establecer(sesion(7));
    expect(modo.disponible()).toBe(false);
  });

  it('al elegirlo muestra la copia de la cuenta que la guardó, sin sesión, y va a Inicio', async () => {
    copiaDeLaCuenta7();
    conectividad.enLinea.set(false);
    const modo = TestBed.inject(ModoGuardadoService);

    await modo.entrar();

    expect(modo.activo()).toBe(true);
    expect(auth.autenticado()).toBe(false);
    expect(cache.leer('resumen')?.valor).toEqual({ total: 100 });
    expect(navegar).toHaveBeenCalledWith('/home');
  });

  it('sin copia o con red no se puede activar', async () => {
    const modo = TestBed.inject(ModoGuardadoService);
    conectividad.enLinea.set(false);
    await modo.entrar();
    expect(modo.activo()).toBe(false);

    copiaDeLaCuenta7();
    conectividad.enLinea.set(true);
    await modo.entrar();
    expect(modo.activo()).toBe(false);
    expect(cache.leer('resumen')).toBeNull();
  });

  it('al volver la red termina el modo, olvida la copia en pantalla y, si la cookie sigue vigente, entra a Inicio', async () => {
    copiaDeLaCuenta7();
    conectividad.enLinea.set(false);
    const modo = TestBed.inject(ModoGuardadoService);
    await modo.entrar();
    navegar.mockClear();

    conectividad.enLinea.set(true);
    TestBed.tick();

    expect(modo.activo()).toBe(false);
    expect(detener).toHaveBeenCalled();
    // Primero sale de las pantallas de la copia (Inicio y el marco se destruyen) para que vuelvan a crearse con la sesión.
    await vi.waitFor(() => expect(navegar).toHaveBeenCalledWith('/login'));
    http.expectOne('/api/v1/auth/refresh').flush(sesion(7));
    await vi.waitFor(() => expect(navegar).toHaveBeenCalledWith('/home'));
    expect(cache.leer('resumen')?.valor).toEqual({ total: 100 });
  });

  it('si al volver la red la sesión fue rechazada (401), borra la copia y pide iniciar sesión', async () => {
    copiaDeLaCuenta7();
    conectividad.enLinea.set(false);
    const modo = TestBed.inject(ModoGuardadoService);
    await modo.entrar();
    navegar.mockClear();

    conectividad.enLinea.set(true);
    TestBed.tick();
    await vi.waitFor(() => http.expectOne('/api/v1/auth/refresh').flush(null, rechazo));
    await new Promise((r) => setTimeout(r, 600));
    http.expectOne('/api/v1/auth/refresh').flush(null, rechazo);

    await vi.waitFor(() => expect(navegar).toHaveBeenCalledWith('/login?motivo=sesion'));
    expect(localStorage.getItem('he:lecturas')).toBeNull();
  });

  it('si la persona inicia sesión mientras se restaura al volver la red, el rechazo tardío no borra ni redirige', async () => {
    copiaDeLaCuenta7();
    conectividad.enLinea.set(false);
    const modo = TestBed.inject(ModoGuardadoService);
    await modo.entrar();

    conectividad.enLinea.set(true);
    TestBed.tick();
    await vi.waitFor(() => http.expectOne('/api/v1/auth/refresh').flush(null, rechazo));
    auth.establecer(sesion(8));
    cache.guardar('resumen', { total: 5 });
    navegar.mockClear();
    await new Promise((r) => setTimeout(r, 600));
    http.expectOne('/api/v1/auth/refresh').flush(null, rechazo);
    await new Promise((r) => setTimeout(r, 0));

    expect(navegar).not.toHaveBeenCalled();
    expect(cache.leer('resumen')?.valor).toEqual({ total: 5 });
  });

  it('en el modo las consultas no llaman al servidor sin token: devuelven la copia', async () => {
    copiaDeLaCuenta7();
    conectividad.enLinea.set(false);
    const modo = TestBed.inject(ModoGuardadoService);
    await modo.entrar();
    const fn = vi.fn(() => Promise.resolve({ total: 1 }));

    const r = await cache.consultar('resumen', fn);

    expect(fn).not.toHaveBeenCalled();
    expect(r).toEqual(expect.objectContaining({ valor: { total: 100 }, guardada: true }));
    await expect(cache.consultar('otra', fn)).rejects.toThrow();
  });

  it('al terminar el modo, una consulta tardía de una pantalla de la copia no sale al servidor sin token', async () => {
    copiaDeLaCuenta7();
    conectividad.enLinea.set(false);
    const modo = TestBed.inject(ModoGuardadoService);
    await modo.entrar();
    conectividad.enLinea.set(true);
    TestBed.tick();
    const fn = vi.fn(() => Promise.resolve({ total: 1 }));

    // Consumo aún no se destruyó y vuelve a consultar mientras se restaura la sesión.
    await expect(cache.consultar('resumen', fn)).rejects.toThrow();

    expect(fn).not.toHaveBeenCalled();
    await vi.waitFor(() => http.expectOne('/api/v1/auth/refresh').error(new ProgressEvent('error')));
  });

  it('salir del modo a mano lleva al login y deja de leer la copia', async () => {
    copiaDeLaCuenta7();
    conectividad.enLinea.set(false);
    const modo = TestBed.inject(ModoGuardadoService);
    await modo.entrar();

    await modo.salir();

    expect(modo.activo()).toBe(false);
    expect(cache.leer('resumen')).toBeNull();
    expect(detener).toHaveBeenCalled();
    expect(navegar).toHaveBeenLastCalledWith('/login');
  });

  it('con red pero sin respuesta del servidor también se ofrece la copia; si el servidor la rechaza (401), no', async () => {
    copiaDeLaCuenta7();
    const modo = TestBed.inject(ModoGuardadoService);

    const caido = modo.restaurarSesion();
    http.expectOne('/api/v1/auth/refresh').error(new ProgressEvent('error'));
    await caido;
    expect(modo.disponible()).toBe(true);
    await modo.entrar();
    expect(modo.activo()).toBe(true);
    await modo.salir();

    const rechazada = modo.restaurarSesion();
    http.expectOne('/api/v1/auth/refresh').flush(null, rechazo);
    await new Promise((r) => setTimeout(r, 600));
    http.expectOne('/api/v1/auth/refresh').flush(null, rechazo);
    await rechazada;
    expect(modo.disponible()).toBe(false);
  });

  it('si la red vuelve pero el servidor no responde, el login vuelve a ofrecer la copia', async () => {
    copiaDeLaCuenta7();
    conectividad.enLinea.set(false);
    const modo = TestBed.inject(ModoGuardadoService);
    await modo.entrar();

    conectividad.enLinea.set(true);
    TestBed.tick();
    await vi.waitFor(() => http.expectOne('/api/v1/auth/refresh').error(new ProgressEvent('error')));
    await vi.waitFor(() => expect(modo.disponible()).toBe(true));
    expect(modo.activo()).toBe(false);
  });

  it('al abrir la PWA, una cookie rechazada (401) borra la copia; sin respuesta se conserva', async () => {
    copiaDeLaCuenta7();
    const modo = TestBed.inject(ModoGuardadoService);

    const sinRed = modo.restaurarSesion();
    http.expectOne('/api/v1/auth/refresh').error(new ProgressEvent('error'));
    await sinRed;
    expect(localStorage.getItem('he:lecturas')).not.toBeNull();

    const rechazada = modo.restaurarSesion();
    http.expectOne('/api/v1/auth/refresh').flush(null, rechazo);
    await new Promise((r) => setTimeout(r, 600));
    http.expectOne('/api/v1/auth/refresh').flush(null, rechazo);
    await rechazada;
    expect(localStorage.getItem('he:lecturas')).toBeNull();
  });
});
