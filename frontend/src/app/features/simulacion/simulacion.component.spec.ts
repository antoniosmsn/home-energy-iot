import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { vi } from 'vitest';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { Simulacion, SimulacionesApi } from '../../core/api/simulaciones.api';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { esperar, marcar, texto } from '../../shared/pruebas';
import { SimulacionComponent } from './simulacion.component';

const equipos = [1, 2, 3].map((id) => ({ dispositivoId: id, nombre: `Equipo ${id}`, habitacion: 'Sala', tipo: 'Televisor' }) as Dispositivo);

const sesion = (estado: string, extra: Partial<Simulacion> = {}): Simulacion => ({
  id: 'abc',
  estado,
  velocidadSolicitada: 360,
  velocidadEfectiva: 352.5,
  inicioVirtualUtc: '2026-12-07T06:00:00Z',
  instanteVirtualUtc: '2026-12-07T20:30:00Z',
  instanteRealUtc: '2026-12-07T18:00:00Z',
  finUtc: null,
  dispositivos: [{ dispositivoId: 1, estadoSensor: 'activo', escenario: 'normal', ultimaLecturaUtc: null }],
  ...extra,
});

describe('SimulacionComponent (RF-35, RNF-16)', () => {
  let api: Record<'crear' | 'activa' | 'obtener' | 'detener' | 'eliminar', ReturnType<typeof vi.fn>>;
  let enLinea: ReturnType<typeof signal<boolean>>;

  async function render() {
    const f = TestBed.createComponent(SimulacionComponent);
    f.detectChanges();
    await esperar();
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  beforeEach(() => {
    enLinea = signal(true);
    api = {
      crear: vi.fn(() => Promise.resolve(sesion('iniciando'))),
      activa: vi.fn(() => Promise.resolve(null)),
      obtener: vi.fn(),
      detener: vi.fn(() => Promise.resolve(sesion('cerrada', { finUtc: '2026-12-07T18:05:00Z' }))),
      eliminar: vi.fn(() => Promise.resolve()),
    };
    TestBed.configureTestingModule({
      imports: [SimulacionComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: SimulacionesApi, useValue: api },
        { provide: DispositivosApi, useValue: { listar: () => Promise.resolve(equipos) } },
        { provide: ConectividadService, useValue: { enLinea } },
        {
          provide: ConsumoRealtimeService,
          useValue: { unirseSimulacion: vi.fn(), salirSimulacion: vi.fn(), estadosSimulacion$: new Subject(), lecturasSimulacion: signal([]) },
        },
      ],
    });
  });

  it('inicia una demostración con los equipos y la velocidad elegidos', async () => {
    const f = await render();
    marcar(f, '#equipo-1');
    marcar(f, '#equipo-3');
    marcar(f, '#velocidad-360');

    (f.nativeElement.querySelector('[data-testid="iniciar"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(api.crear).toHaveBeenCalledWith({ deviceIds: [1, 3], velocidad: 360, inicioVirtualUtc: null });
    expect(texto(f)).toContain('Iniciando');
    expect(texto(f)).toContain('360×');
  });

  it('si ya hay una demostración en curso (409) lo explica y muestra la vigente', async () => {
    api.crear.mockRejectedValue(new HttpErrorResponse({ status: 409, error: { title: 'Ya existe una sesión de demostración activa.' } }));
    const f = await render();
    marcar(f, '#equipo-1');
    api.activa.mockResolvedValue(sesion('activa'));

    (f.nativeElement.querySelector('[data-testid="iniciar"]') as HTMLButtonElement).click();
    await esperar();
    await esperar();
    f.detectChanges();

    expect(f.nativeElement.querySelector('[role="alert"]')?.textContent).toContain('Ya hay una demostración en curso');
    expect(texto(f)).toContain('Detener demostración');
  });

  it('no permite elegir más de seis equipos', async () => {
    const muchos = Array.from({ length: 7 }, (_, i) => ({ ...equipos[0], dispositivoId: i + 1, nombre: `Equipo ${i + 1}` }));
    TestBed.overrideProvider(DispositivosApi, { useValue: { listar: () => Promise.resolve(muchos) } });
    const f = await render();
    for (let i = 1; i <= 6; i++) marcar(f, `#equipo-${i}`);

    expect((f.nativeElement.querySelector('#equipo-7') as HTMLInputElement).disabled).toBe(true);
  });

  it('detiene la vigente y luego permite eliminarla', async () => {
    api.activa.mockResolvedValue(sesion('activa'));
    const f = await render();

    (f.nativeElement.querySelector('[data-testid="detener"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();
    expect(api.detener).toHaveBeenCalledWith('abc');
    expect(texto(f)).toContain('Cerrada');

    (f.nativeElement.querySelector('[data-testid="eliminar"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();
    expect(api.eliminar).toHaveBeenCalledWith('abc');
  });

  it('sin conexión no permite iniciar ni detener', async () => {
    enLinea.set(false);
    const f = await render();

    expect((f.nativeElement.querySelector('[data-testid="iniciar"]') as HTMLButtonElement).disabled).toBe(true);
  });
});
