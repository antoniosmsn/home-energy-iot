import { HttpClient, HttpContext, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { FONDO, authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

const enMinutos = (m: number) => new Date(Date.now() + m * 60_000).toISOString();
const flushMicro = () => new Promise((r) => setTimeout(r, 0));

describe('authInterceptor', () => {
  let http: HttpClient;
  let ctrl: HttpTestingController;
  let auth: AuthService;
  let navegaciones: unknown[][];

  beforeEach(() => {
    navegaciones = [];
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: Router, useValue: { navigate: (...a: unknown[]) => { navegaciones.push(a); return Promise.resolve(true); } } },
      ],
    });
    http = TestBed.inject(HttpClient);
    ctrl = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    auth.establecer({ accessToken: 'jwt', expiresUtc: enMinutos(10), rol: 'UsuarioHogar', hogarId: 1 });
  });

  afterEach(() => ctrl.verify());

  it('agrega el token Bearer a la API', async () => {
    const p = firstValueFrom(http.get('/api/v1/devices'));
    await flushMicro();
    const req = ctrl.expectOne('/api/v1/devices');
    expect(req.request.headers.get('Authorization')).toBe('Bearer jwt');
    expect(req.request.headers.has('X-Background')).toBe(false);
    req.flush([]);
    await p;
  });

  it('no agrega el token a login ni a recursos fuera de la API', async () => {
    const a = firstValueFrom(http.post('/api/v1/auth/login', {}));
    const b = firstValueFrom(http.get('/manifest.webmanifest'));
    await flushMicro();
    const login = ctrl.expectOne('/api/v1/auth/login');
    const manifest = ctrl.expectOne('/manifest.webmanifest');
    expect(login.request.headers.has('Authorization')).toBe(false);
    expect(manifest.request.headers.has('Authorization')).toBe(false);
    login.flush({});
    manifest.flush({});
    await Promise.all([a, b]);
  });

  it('marca con X-Background las solicitudes automáticas', async () => {
    const p = firstValueFrom(http.get('/api/v1/admin/health', { context: new HttpContext().set(FONDO, true) }));
    await flushMicro();
    const req = ctrl.expectOne('/api/v1/admin/health');
    expect(req.request.headers.get('X-Background')).toBe('1');
    req.flush({});
    await p;
  });

  it('ante un 401 renueva el token y repite la solicitud una vez', async () => {
    const p = firstValueFrom(http.get<unknown[]>('/api/v1/devices'));
    await flushMicro();
    ctrl.expectOne('/api/v1/devices').flush(null, { status: 401, statusText: 'Unauthorized' });
    await flushMicro();
    ctrl.expectOne('/api/v1/auth/refresh').flush({ accessToken: 'jwt-2', expiresUtc: enMinutos(15), rol: 'UsuarioHogar', hogarId: 1 });
    await flushMicro();
    const repetida = ctrl.expectOne('/api/v1/devices');
    expect(repetida.request.headers.get('Authorization')).toBe('Bearer jwt-2');
    repetida.flush([1]);

    expect(await p).toEqual([1]);
  });

  it('si la renovación falla, cierra la sesión local y lleva al login', async () => {
    const p = firstValueFrom(http.get('/api/v1/devices')).catch((e) => e);
    await flushMicro();
    ctrl.expectOne('/api/v1/devices').flush(null, { status: 401, statusText: 'Unauthorized' });
    await flushMicro();
    ctrl.expectOne('/api/v1/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await new Promise((r) => setTimeout(r, 600));
    ctrl.expectOne('/api/v1/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect((await p).status).toBe(401);
    expect(auth.autenticado()).toBe(false);
    expect(navegaciones).toEqual([[['/login'], { queryParams: { motivo: 'sesion' } }]]);
  });

  it('si el reintento también recibe 401, termina la sesión', async () => {
    const p = firstValueFrom(http.get('/api/v1/devices')).catch((e) => e);
    await flushMicro();
    ctrl.expectOne('/api/v1/devices').flush(null, { status: 401, statusText: 'Unauthorized' });
    await flushMicro();
    ctrl.expectOne('/api/v1/auth/refresh').flush({ accessToken: 'jwt-2', expiresUtc: enMinutos(15), rol: 'UsuarioHogar', hogarId: 1 });
    await flushMicro();
    ctrl.expectOne('/api/v1/devices').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect((await p).status).toBe(401);
    expect(auth.autenticado()).toBe(false);
  });

  it('no repite con otra cuenta una solicitud iniciada por la cuenta anterior', async () => {
    const p = firstValueFrom(http.post('/api/v1/devices', {})).catch((e) => e);
    await flushMicro();
    const original = ctrl.expectOne('/api/v1/devices');
    auth.terminar();
    auth.establecer({ accessToken: 'jwt-b', expiresUtc: enMinutos(10), rol: 'UsuarioHogar', hogarId: 2 });
    original.flush(null, { status: 401, statusText: 'Unauthorized' });

    expect((await p).status).toBe(401);
    ctrl.expectNone('/api/v1/auth/refresh');
    expect(auth.sesion()?.accessToken).toBe('jwt-b');
  });

  it('si el token venció y la renovación falla antes de enviar, lleva al login', async () => {
    auth.establecer({ accessToken: 'viejo', expiresUtc: new Date(Date.now() + 5_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    const p = firstValueFrom(http.get('/api/v1/devices')).catch((e) => e);
    await flushMicro();
    ctrl.expectOne('/api/v1/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await new Promise((r) => setTimeout(r, 600));
    ctrl.expectOne('/api/v1/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await flushMicro();
    ctrl.match('/api/v1/devices').forEach((r) => r.flush(null, { status: 401, statusText: 'Unauthorized' }));

    expect((await p).status).toBe(401);
    expect(auth.autenticado()).toBe(false);
    expect(navegaciones).toContainEqual([['/login'], { queryParams: { motivo: 'sesion' } }]);
  });
});
