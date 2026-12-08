import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ConsumoActualizado, ConsumoRealtimeService, EstadoConexion } from '../../core/realtime/consumo-realtime.service';
import { InicioComponent } from './inicio.component';

class FakeConsumoRealtimeService {
  readonly ultimoEvento = signal<ConsumoActualizado | null>(null);
  readonly estado = signal<EstadoConexion>('conectando');
  readonly lecturas = computed(() => {
    const e = this.ultimoEvento();
    return e ? [e] : [];
  });
  iniciado = 0;
  start(): Promise<void> {
    this.iniciado++;
    return Promise.resolve();
  }
}

describe('InicioComponent', () => {
  let servicio: FakeConsumoRealtimeService;

  async function render(): Promise<HTMLElement> {
    const fixture = TestBed.createComponent(InicioComponent);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(async () => {
    servicio = new FakeConsumoRealtimeService();
    await TestBed.configureTestingModule({
      imports: [InicioComponent],
      providers: [{ provide: ConsumoRealtimeService, useValue: servicio }],
    }).compileComponents();
  });

  it('muestra el título con la marca de datos simulados e inicia la conexión', async () => {
    const el = await render();
    expect(el.querySelector('h1')?.textContent).toContain('Mi hogar · Datos simulados');
    expect(servicio.iniciado).toBe(1);
  });

  it('muestra "Sin lecturas" cuando no hay eventos (no 0 W)', async () => {
    const el = await render();
    expect(el.textContent).toContain('Sin lecturas');
    expect(el.textContent).not.toContain('0 W');
  });

  it('muestra potencia y "Última actualización" al recibir un evento', async () => {
    servicio.estado.set('conectado');
    servicio.ultimoEvento.set({ dispositivoId: 1, potenciaW: 482, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' });

    const el = await render();

    expect(el.querySelector('[data-testid="potencia-dispositivo-1"]')?.textContent?.trim()).toBe('482 W');
    expect(el.textContent).toContain('Última actualización');
    expect(el.textContent).toContain('12:00:05');
    expect(el.textContent).not.toContain('Sin lecturas');
  });

  it('muestra el estado "Sin conexión" cuando estado = desconectado', async () => {
    servicio.estado.set('desconectado');
    const el = await render();
    expect(el.querySelector('[data-testid="estado-conexion"]')?.textContent).toContain('Sin conexión');
  });

  it('muestra una tarjeta por dispositivo con su propia potencia', async () => {
    const lecturas = signal<ConsumoActualizado[]>([
      { dispositivoId: 1, potenciaW: 100, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' },
      { dispositivoId: 2, potenciaW: 75, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' },
    ]);
    TestBed.overrideProvider(ConsumoRealtimeService, { useValue: { ...servicio, start: () => Promise.resolve(), lecturas } });

    const el = await render();

    expect(el.querySelector('[data-testid="potencia-dispositivo-1"]')?.textContent?.trim()).toBe('100 W');
    expect(el.querySelector('[data-testid="potencia-dispositivo-2"]')?.textContent?.trim()).toBe('75 W');
  });
});
