import { ApplicationConfig, inject, isDevMode, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { TitleStrategy, provideRouter, withComponentInputBinding } from '@angular/router';
import { provideServiceWorker } from '@angular/service-worker';

import { routes } from './app.routes';
import { authInterceptor } from './core/auth/auth.interceptor';
import { ModoGuardadoService } from './core/offline/modo-guardado.service';
import { TituloEstrategia } from './shared/titulo-estrategia';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([authInterceptor])),
    { provide: TitleStrategy, useClass: TituloEstrategia },
    // Recupera la sesión desde la cookie de refresco antes de evaluar los guards de la primera ruta; si el servidor la
    // rechaza, la copia sin conexión de esa sesión se borra (RNF-12).
    provideAppInitializer(() => inject(ModoGuardadoService).restaurarSesion()),
    provideServiceWorker('ngsw-worker.js', {
      enabled: !isDevMode(),
      registrationStrategy: 'registerWhenStable:30000',
    }),
  ],
};
