import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { ModoGuardadoService } from '../offline/modo-guardado.service';
import { AuthService } from './auth.service';

import { inicioDe } from './inicio';

export { inicioDe };

/** Sin sesión, en el modo de información guardada (RNF-12) solo entran las rutas con `data.sinConexion`. */
export const hogarGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.autenticado()) {
    if (inject(ModoGuardadoService).activo()) return route.data?.['sinConexion'] ? true : router.parseUrl('/home');
    return router.parseUrl('/login');
  }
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
