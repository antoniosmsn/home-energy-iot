import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { AuthService } from './auth.service';

const enMinutos = (m: number) => new Date(Date.now() + m * 60_000).toISOString();

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('al iniciar sesión guarda el token solo en memoria y expone el rol', async () => {
    const p = auth.login('ana@example.com', 'contraseña-larga-1');
    const req = http.expectOne('/api/v1/auth/login');
    expect(req.request.body).toEqual({ correo: 'ana@example.com', contrasena: 'contraseña-larga-1' });
    req.flush({ accessToken: 'jwt-1', expiresUtc: enMinutos(15), rol: 'UsuarioHogar', hogarId: 7 });
    await p;

    expect(auth.autenticado()).toBe(true);
    expect(auth.esAdmin()).toBe(false);
    expect(auth.sesion()?.hogarId).toBe(7);
    expect(localStorage.length + sessionStorage.length).toBe(0);
  });

  it('restaurar usa la cookie de refresco y queda anónimo si responde 401', async () => {
    const p = auth.restaurar();
    http.expectOne({ method: 'POST', url: '/api/v1/auth/refresh' }).flush({ title: 'Sesión no vigente.' }, { status: 401, statusText: 'Unauthorized' });
    await new Promise((r) => setTimeout(r, 600));
    http.expectOne('/api/v1/auth/refresh').flush({ title: 'Sesión no vigente.' }, { status: 401, statusText: 'Unauthorized' });

    expect(await p).toBe(false);
    expect(auth.autenticado()).toBe(false);
    expect(auth.ultimaRenovacionRechazada).toBe(true);
  });

  it('tokenVigente renueva el token cuando le quedan menos de 30 s, con una sola solicitud para llamadas simultáneas', async () => {
    auth.establecer({ accessToken: 'viejo', expiresUtc: new Date(Date.now() + 10_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });

    const a = auth.tokenVigente();
    const b = auth.tokenVigente();
    await Promise.resolve();
    http.expectOne('/api/v1/auth/refresh').flush({ accessToken: 'nuevo', expiresUtc: enMinutos(15), rol: 'UsuarioHogar', hogarId: 1 });

    expect(await a).toBe('nuevo');
    expect(await b).toBe('nuevo');
  });

  it('tokenVigente devuelve el token actual si no está por vencer', async () => {
    auth.establecer({ accessToken: 'actual', expiresUtc: enMinutos(10), rol: 'UsuarioHogar', hogarId: 1 });
    expect(await auth.tokenVigente()).toBe('actual');
  });

  it('cerrar sesión limpia la sesión y avisa a los suscriptores', async () => {
    auth.establecer({ accessToken: 't', expiresUtc: enMinutos(10), rol: 'UsuarioHogar', hogarId: 1 });
    let avisos = 0;
    auth.salida$.subscribe(() => avisos++);

    const p = auth.cerrarSesion();
    http.expectOne({ method: 'POST', url: '/api/v1/auth/logout' }).flush(null, { status: 204, statusText: 'No Content' });
    await p;

    expect(auth.autenticado()).toBe(false);
    expect(avisos).toBe(1);
  });

  it('si el servidor no confirma el cierre, conserva la sesión y lo informa (la cookie seguiría vigente)', async () => {
    auth.establecer({ accessToken: 't', expiresUtc: enMinutos(10), rol: 'UsuarioHogar', hogarId: 1 });
    const p = auth.cerrarSesion().catch((e) => e);
    http.expectOne('/api/v1/auth/logout').flush(null, { status: 500, statusText: 'Error' });

    expect((await p).status).toBe(500);
    expect(auth.autenticado()).toBe(true);
  });

  it('un 401 al refrescar se reintenta una vez: otra pestaña pudo rotar la cookie', async () => {
    const p = auth.refrescar();
    http.expectOne('/api/v1/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await new Promise((r) => setTimeout(r, 600));
    http.expectOne('/api/v1/auth/refresh').flush({ accessToken: 'b', expiresUtc: enMinutos(15), rol: 'UsuarioHogar', hogarId: 1 });

    expect(await p).toBe(true);
    expect(auth.sesion()?.accessToken).toBe('b');
  });

  it('restaurar no bloquea el arranque si el servidor no responde', async () => {
    vi.useFakeTimers();
    try {
      const p = auth.restaurar();
      const req = http.expectOne('/api/v1/auth/refresh');
      await vi.advanceTimersByTimeAsync(8_000);
      expect(await p).toBe(false);
      expect(req.cancelled).toBe(true);
    } finally {
      vi.useRealTimers();
    }
  });

  it('informa el motivo de la salida: cierre voluntario o sesión vencida', async () => {
    const motivos: string[] = [];
    auth.salida$.subscribe((m) => motivos.push(m));
    auth.establecer({ accessToken: 't', expiresUtc: enMinutos(10), rol: 'UsuarioHogar', hogarId: 1 });
    const p = auth.cerrarSesion();
    http.expectOne('/api/v1/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await p;
    auth.establecer({ accessToken: 't', expiresUtc: enMinutos(10), rol: 'UsuarioHogar', hogarId: 1 });
    auth.terminar('expirada');

    expect(motivos).toEqual(['cierre', 'expirada']);
  });

  it('si la cookie ya es de otra cuenta (otra pestaña entró con otra cuenta), termina la sesión en lugar de adoptarla', async () => {
    const jwt = (sub: string) => `h.${btoa(JSON.stringify({ sub }))}.f`;
    auth.establecer({ accessToken: jwt('1'), expiresUtc: enMinutos(10), rol: 'UsuarioHogar', hogarId: 1 });
    const gen = auth.generacion;
    const motivos: string[] = [];
    auth.salida$.subscribe((m) => motivos.push(m));

    const p = auth.refrescar();
    http.expectOne('/api/v1/auth/refresh').flush({ accessToken: jwt('2'), expiresUtc: enMinutos(15), rol: 'UsuarioHogar', hogarId: 2 });

    expect(await p).toBe(false);
    expect(auth.autenticado()).toBe(false);
    expect(auth.generacion).not.toBe(gen);
    expect(motivos).toEqual(['expirada']);
  });
});
