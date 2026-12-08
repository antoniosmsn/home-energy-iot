import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { AuthService } from '../core/auth/auth.service';
import { ConsumoRealtimeService } from '../core/realtime/consumo-realtime.service';
import { ShellComponent } from './shell.component';

describe('ShellComponent', () => {
  it('si la sesión vence o se revoca (también por el hub), lleva al login; el cierre voluntario no', async () => {
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([]), provideHttpClient(), { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve() } }],
    });
    const auth = TestBed.inject(AuthService);
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    auth.establecer({ accessToken: 't', expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    TestBed.createComponent(ShellComponent).detectChanges();

    auth.terminar('cierre');
    expect(navegar).not.toHaveBeenCalled();

    auth.establecer({ accessToken: 't', expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    auth.terminar('expirada');
    expect(navegar).toHaveBeenCalledWith(['/login'], { queryParams: { motivo: 'sesion' } });
  });
});
