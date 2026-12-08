import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/** Ruta de inicio de cada rol: el administrador no tiene menú de hogar (XVI-H-2). */
export function inicioDe(esAdmin: boolean): string {
  return esAdmin ? '/admin/users' : '/home';
}

export const hogarGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.autenticado()) return router.parseUrl('/login');
  return auth.esAdmin() ? router.parseUrl('/admin/users') : true;
};

export const adminGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.autenticado()) return router.parseUrl('/login');
  return auth.esAdmin() ? true : router.parseUrl('/home');
};

export const invitadoGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  return auth.autenticado() ? inject(Router).parseUrl(inicioDe(auth.esAdmin())) : true;
};
