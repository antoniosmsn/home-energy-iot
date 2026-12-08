import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { AuthService } from '../core/auth/auth.service';
import { ConsumoRealtimeService } from '../core/realtime/consumo-realtime.service';
import { signal } from '@angular/core';
import { ConectividadService } from '../core/offline/conectividad.service';
import { SimulacionActivaService } from '../core/simulacion/simulacion-activa.service';
import { ShellComponent } from './shell.component';

const sinSimulacion = { provide: SimulacionActivaService, useValue: { vigente: signal(null), cargar: () => Promise.resolve(null) } };

describe('ShellComponent', () => {
  it('si la sesión vence o se revoca (también por el hub), lleva al login; el cierre voluntario no', async () => {
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([]), provideHttpClient(), { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve() } }, sinSimulacion],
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

  it('muestra la banda «Simulación acelerada» con la velocidad y la fecha virtual mientras haya una vigente', async () => {
    const vigente = signal<unknown>(null);
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve() } },
        { provide: SimulacionActivaService, useValue: { vigente, cargar: () => Promise.resolve(null) } },
      ],
    });
    const f = TestBed.createComponent(ShellComponent);
    f.detectChanges();
    expect(f.nativeElement.querySelector('[data-testid="banda-simulacion"]')).toBeNull();

    vigente.set({ id: 'abc', estado: 'activa', velocidadSolicitada: 1440, velocidadEfectiva: 1400, instanteVirtualUtc: '2026-12-07T20:30:00Z', inicioVirtualUtc: '2026-12-07T06:00:00Z' });
    f.detectChanges();

    const banda = f.nativeElement.querySelector('[data-testid="banda-simulacion"]')?.textContent?.replace(/\s+/g, ' ') ?? '';
    expect(banda).toContain('Simulación acelerada');
    expect(banda).toContain('1440×');
    expect(banda).toContain('7/12/2026 14:30');
  });

  it('sin conexión avisa que muestra información guardada y que no se puede editar ni controlar', () => {
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve() } },
        { provide: ConectividadService, useValue: { enLinea: signal(false) } },
        sinSimulacion,
      ],
    });
    const f = TestBed.createComponent(ShellComponent);
    f.detectChanges();

    expect(f.nativeElement.querySelector('[data-testid="sin-conexion"]')?.textContent).toContain('no puede editar ni controlar');
  });
});
