import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';
import { CacheLecturaService } from './cache-lectura.service';

/** JWT mínimo con el `sub` indicado (solo se lee la carga). */
const token = (sub: number) => `x.${btoa(JSON.stringify({ sub: String(sub) }))}.y`;
const sesion = (sub: number) => ({ accessToken: token(sub), expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar' as const, hogarId: sub });

describe('CacheLecturaService (RF-27)', () => {
  let auth: AuthService;
  let cache: CacheLecturaService;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient()] });
    auth = TestBed.inject(AuthService);
    cache = TestBed.inject(CacheLecturaService);
  });

  it('guarda una copia por cuenta: otra cuenta no la ve', () => {
    auth.establecer(sesion(1));
    cache.guardar('resumen', { total: 100 });

    auth.establecer(sesion(2));

    expect(cache.leer('resumen')).toBeNull();
  });

  it('al guardar con otra cuenta se borra la copia de la anterior', () => {
    auth.establecer(sesion(1));
    cache.guardar('resumen', { total: 100 });
    auth.establecer(sesion(2));
    cache.guardar('historial', { total: 5 });

    auth.establecer(sesion(1));

    expect(cache.leer('resumen')).toBeNull();
  });

  it('se borra al cerrar sesión', () => {
    auth.establecer(sesion(1));
    cache.guardar('resumen', { total: 100 });

    auth.terminar('cierre');
    auth.establecer(sesion(1));

    expect(cache.leer('resumen')).toBeNull();
    expect(localStorage.length).toBe(0);
  });

  it('consultar sustituye la copia solo con una respuesta válida y, si falla, devuelve la guardada como desactualizada', async () => {
    auth.establecer(sesion(1));

    const fresca = await cache.consultar('resumen', () => Promise.resolve({ total: 100 }));
    const guardada = await cache.consultar<{ total: number }>('resumen', () => Promise.reject(new Error('sin red')));

    expect(fresca).toEqual(expect.objectContaining({ valor: { total: 100 }, guardada: false, desactualizada: false }));
    expect(guardada).toEqual(expect.objectContaining({ valor: { total: 100 }, guardada: true, desactualizada: true }));
    expect(guardada.guardadoUtc).toBe(fresca.guardadoUtc);
  });

  it('sin copia, una consulta fallida propaga el error', async () => {
    auth.establecer(sesion(1));
    await expect(cache.consultar('resumen', () => Promise.reject(new Error('sin red')))).rejects.toThrow('sin red');
  });

  it('una respuesta que llega después de cambiar de cuenta no se guarda como copia de la nueva', async () => {
    auth.establecer(sesion(1));
    let responder!: (v: unknown) => void;
    const pendiente = cache.consultar('resumen', () => new Promise((r) => (responder = r)));

    auth.terminar('cierre');
    auth.establecer(sesion(2));
    responder({ total: 100 });
    await pendiente.catch(() => undefined);

    expect(cache.leer('resumen')).toBeNull();
  });
});
