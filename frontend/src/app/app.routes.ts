import { Routes } from '@angular/router';
import { adminGuard, hogarGuard, invitadoGuard } from './core/auth/guards';

// Rutas de XVI-H-2.
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'home' },
  { path: 'login', title: 'Iniciar sesión', canActivate: [invitadoGuard], loadComponent: () => import('./features/auth/login.component').then((m) => m.LoginComponent) },
  { path: 'register', title: 'Crear cuenta', canActivate: [invitadoGuard], loadComponent: () => import('./features/auth/registro.component').then((m) => m.RegistroComponent) },
  { path: 'recover', title: 'Recuperar contraseña', loadComponent: () => import('./features/auth/recuperar.component').then((m) => m.RecuperarComponent) },
  { path: 'reset', title: 'Nueva contraseña', loadComponent: () => import('./features/auth/restablecer.component').then((m) => m.RestablecerComponent) },
  {
    path: '',
    loadComponent: () => import('./shell/shell.component').then((m) => m.ShellComponent),
    children: [
      { path: 'home', title: 'Mi hogar', canActivate: [hogarGuard], data: { sinConexion: true }, loadComponent: () => import('./features/inicio/inicio.component').then((m) => m.InicioComponent) },
      { path: 'consumption', title: 'Consumo', canActivate: [hogarGuard], data: { sinConexion: true }, loadComponent: () => import('./features/consumo/consumo.component').then((m) => m.ConsumoComponent) },
      { path: 'alerts', title: 'Alertas', canActivate: [hogarGuard], loadComponent: () => import('./features/alertas/alertas.component').then((m) => m.AlertasComponent) },
      { path: 'simulation', title: 'Simulación', canActivate: [hogarGuard], loadComponent: () => import('./features/simulacion/simulacion.component').then((m) => m.SimulacionComponent) },
      { path: 'devices', title: 'Equipos', canActivate: [hogarGuard], loadComponent: () => import('./features/dispositivos/dispositivos.component').then((m) => m.DispositivosComponent) },
      { path: 'devices/new', title: 'Agregar equipo', canActivate: [hogarGuard], loadComponent: () => import('./features/dispositivos/dispositivo-form.component').then((m) => m.DispositivoFormComponent) },
      { path: 'devices/:id', title: 'Equipo', canActivate: [hogarGuard], loadComponent: () => import('./features/dispositivos/dispositivo-form.component').then((m) => m.DispositivoFormComponent) },
      { path: 'settings', title: 'Ajustes', canActivate: [hogarGuard], loadComponent: () => import('./features/ajustes/ajustes.component').then((m) => m.AjustesComponent) },
      { path: 'admin/users', title: 'Usuarios', canActivate: [adminGuard], loadComponent: () => import('./features/admin/usuarios.component').then((m) => m.UsuariosComponent) },
      { path: 'admin/device-types', title: 'Tipos de dispositivo', canActivate: [adminGuard], loadComponent: () => import('./features/admin/tipos.component').then((m) => m.TiposComponent) },
      { path: 'admin/health', title: 'Salud del sistema', canActivate: [adminGuard], loadComponent: () => import('./features/admin/salud.component').then((m) => m.SaludComponent) },
      { path: 'admin/logs', title: 'Bitácora', canActivate: [adminGuard], loadComponent: () => import('./features/admin/bitacora.component').then((m) => m.BitacoraComponent) },
    ],
  },
  { path: '**', redirectTo: 'home' },
];
