import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { adminGuard, hogarGuard, invitadoGuard } from './guards';
import { AuthService } from './auth.service';
import { provideHttpClient } from '@angular/common/http';

const sesion = (rol: 'UsuarioHogar' | 'Administrador') => ({ accessToken: 't', expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol, hogarId: rol === 'UsuarioHogar' ? 1 : null });

describe('guards', () => {
  let auth: AuthService;
  let router: Router;
  const correr = (g: typeof hogarGuard) =>
    TestBed.runInInjectionContext(() => g({} as ActivatedRouteSnapshot, { url: '/devices' } as RouterStateSnapshot));
  const url = (r: unknown) => router.serializeUrl(r as UrlTree);

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient()] });
    auth = TestBed.inject(AuthService);
    router = TestBed.inject(Router);
  });

  it('sin sesión, las rutas de hogar y de administración llevan al login', () => {
    expect(url(correr(hogarGuard))).toBe('/login');
    expect(url(correr(adminGuard))).toBe('/login');
  });

  it('el hogar entra a sus rutas y el administrador se redirige a su panel', () => {
    auth.establecer(sesion('UsuarioHogar'));
    expect(correr(hogarGuard)).toBe(true);
    expect(url(correr(adminGuard))).toBe('/home');

    auth.establecer(sesion('Administrador'));
    expect(correr(adminGuard)).toBe(true);
    expect(url(correr(hogarGuard))).toBe('/admin/users');
  });

  it('con sesión, las páginas de invitado llevan al inicio del rol', () => {
    expect(correr(invitadoGuard)).toBe(true);
    auth.establecer(sesion('Administrador'));
    expect(url(correr(invitadoGuard))).toBe('/admin/users');
  });
});
