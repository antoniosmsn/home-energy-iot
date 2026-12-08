import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { AuthService } from '../core/auth/auth.service';
import { ConsumoRealtimeService } from '../core/realtime/consumo-realtime.service';
import { signal } from '@angular/core';
import { ConectividadService } from '../core/offline/conectividad.service';
import { SimulacionActivaService } from '../core/simulacion/simulacion-activa.service';
import { Subject } from 'rxjs';
import { AlertaCreada, AlertasApi } from '../core/api/alertas.api';
import { AlertasService } from '../core/alertas/alertas.service';
import { esperar } from '../shared/pruebas';
import { alerta } from '../features/alertas/alertas.prueba';
import { ShellComponent } from './shell.component';
import { ModoGuardadoService } from '../core/offline/modo-guardado.service';

const sinSimulacion = { provide: SimulacionActivaService, useValue: { vigente: signal(null), cargar: () => Promise.resolve(null) } };

const sinAlertas = { provide: AlertasService, useValue: { noLeidas: signal(0), iniciar: () => undefined } };

describe('ShellComponent', () => {
  it('si la sesión vence o se revoca (también por el hub), lleva al login; el cierre voluntario no', async () => {
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([]), provideHttpClient(), { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve() } }, sinAlertas, sinSimulacion],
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
        { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve() } }, sinAlertas,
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
        { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve() } }, sinAlertas,
        { provide: ConectividadService, useValue: { enLinea: signal(false) } },
        sinSimulacion,
      ],
    });
    const f = TestBed.createComponent(ShellComponent);
    f.detectChanges();

    expect(f.nativeElement.querySelector('[data-testid="sin-conexion"]')?.textContent).toContain('no puede editar ni controlar');
  });

  it('en el modo de información guardada solo navega a Inicio y Consumo, sin cerrar sesión ni tiempo real, y ofrece iniciar sesión', () => {
    const start = vi.fn(() => Promise.resolve());
    const salir = vi.fn(() => Promise.resolve());
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: ConsumoRealtimeService, useValue: { start } },
        { provide: AlertasService, useValue: { noLeidas: signal(0), iniciar: vi.fn() } },
        sinSimulacion,
        { provide: ConectividadService, useValue: { enLinea: signal(false) } },
        { provide: ModoGuardadoService, useValue: { activo: signal(true), salir } },
      ],
    });
    const f = TestBed.createComponent(ShellComponent);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;

    const nav = el.querySelector('nav[aria-label="Principal"]') as HTMLElement;
    expect([...nav.querySelectorAll('a')].map((a) => a.textContent?.trim())).toEqual(['Inicio', 'Consumo']);
    expect(el.textContent).not.toContain('Cerrar sesión');
    expect(el.querySelector('[data-testid="sin-conexion"]')?.textContent).toContain('solo lectura');
    expect(start).not.toHaveBeenCalled();
    (el.querySelector('[data-testid="salir-guardada"]') as HTMLButtonElement).click();
    expect(salir).toHaveBeenCalled();
  });

  it('la navegación tiene cinco secciones', () => {
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([]), provideHttpClient(), { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve() } }, sinAlertas, sinSimulacion],
    });
    const f = TestBed.createComponent(ShellComponent);
    f.detectChanges();

    const nav = f.nativeElement.querySelector('nav[aria-label="Principal"]') as HTMLElement;
    const textos = [...nav.querySelectorAll('a')].map((a) => a.textContent?.replace(/\d+/g, '').trim());
    expect(textos).toEqual(['Inicio', 'Equipos', 'Consumo', 'Alertas', 'Ajustes']);
  });

  it('la insignia cuenta las no leídas y se actualiza con AlertCreated', async () => {
    const creadas = new Subject<AlertaCreada>();
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: ConsumoRealtimeService, useValue: { start: () => Promise.resolve(), alertasCreadas$: creadas } },
        { provide: AlertasApi, useValue: { listar: () => Promise.resolve([alerta(1, false), alerta(2, false), alerta(3, true)]) } },
        sinSimulacion,
      ],
    });
    TestBed.inject(AuthService).establecer({ accessToken: 't', expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    const f = TestBed.createComponent(ShellComponent);
    f.detectChanges();
    await esperar();
    f.detectChanges();
    const insignia = () => f.nativeElement.querySelector('[data-testid="insignia-alertas"]')?.textContent?.trim() ?? null;
    expect(insignia()).toBe('2');

    const nueva = { alertaId: 4, dispositivoId: 7, dispositivo: 'TV', diaLocal: '2026-12-07', limiteKWh: 0.8, consumoKWh: 0.81, creadaUtc: '2026-12-07T21:00:00Z', contexto: 'normal' };
    creadas.next(nueva);
    creadas.next(nueva);
    creadas.next({ ...nueva, alertaId: 5, contexto: 'sim:abc' });
    f.detectChanges();

    expect(insignia()).toBe('3');
  });
});
