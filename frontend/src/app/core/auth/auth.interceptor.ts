import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';

/** Marca una solicitud automática (sondeo): el backend no la cuenta como actividad de la sesión (`X-Background: 1`). */
export const FONDO = new HttpContextToken<boolean>(() => false);

const PUBLICAS = ['login', 'register', 'refresh', 'recovery', 'reset'].map((r) => `/api/v1/auth/${r}`);

function preparar(req: HttpRequest<unknown>, token: string | null): HttpRequest<unknown> {
  const headers: Record<string, string> = {};
  if (token) headers['Authorization'] = `Bearer ${token}`;
  if (req.context.get(FONDO)) headers['X-Background'] = '1';
  return req.clone({ setHeaders: headers });
}

/** Agrega el JWT a la API; ante un 401 renueva el token una vez y repite, o cierra la sesión local y va al login. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith('/api/') || PUBLICAS.includes(req.url)) return next(req);
  const auth = inject(AuthService);
  const router = inject(Router);
  // La solicitud pertenece a la sesión con la que salió; nunca se repite con la sesión de otra cuenta.
  const generacion = auth.generacion;
  const es401 = (e: unknown): e is HttpErrorResponse => e instanceof HttpErrorResponse && e.status === 401;
  const expirar = (e: unknown) => {
    // Solo si la sesión vencida es la que sigue abierta (o ya no queda ninguna); otra cuenta que entró no se toca.
    if (auth.generacion === generacion || !auth.autenticado()) {
      auth.terminar('expirada');
      void router.navigate(['/login'], { queryParams: { motivo: 'sesion' } });
    }
    return throwError(() => e);
  };

  return from(auth.tokenVigente()).pipe(
    switchMap((token) => next(preparar(req, token))),
    catchError((e: unknown) => {
      if (!es401(e) || req.url === '/api/v1/auth/logout') return throwError(() => e);
      // La sesión cambió mientras la solicitud estaba en curso: si entró otra cuenta, no se toca; si ya no queda
      // ninguna (la renovación previa falló), se va al login.
      if (auth.generacion !== generacion) return auth.autenticado() ? throwError(() => e) : expirar(e);
      return from(auth.refrescar()).pipe(
        switchMap((ok) => {
          if (!ok || auth.generacion !== generacion) return expirar(e);
          return next(preparar(req, auth.sesion()?.accessToken ?? null)).pipe(catchError((e2: unknown) => (es401(e2) ? expirar(e2) : throwError(() => e2))));
        }),
      );
    }),
  );
};
