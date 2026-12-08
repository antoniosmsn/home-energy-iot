import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'home' },
  { path: 'home', title: 'Mi hogar', loadComponent: () => import('./features/inicio/inicio.component').then((m) => m.InicioComponent) },
  { path: '**', redirectTo: 'home' },
];
