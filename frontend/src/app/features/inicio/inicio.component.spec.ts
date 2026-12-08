import { provideHttpClient } from '@angular/common/http';
import { vi } from 'vitest';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { ConsumoApi, ConsumoDispositivoActual, ResumenActual } from '../../core/api/consumo.api';
import { Copia } from '../../core/offline/cache-lectura.service';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { ConsumoActualizado, ConsumoRealtimeService, EstadoConexion } from '../../core/realtime/consumo-realtime.service';
import { esperar } from '../../shared/pruebas';
import { RELOJ } from '../../shared/reloj';
import { CostoConsumo, Recomendacion, TarifaApi } from '../../core/api/tarifa.api';
import { InicioComponent } from './inicio.component';
import { ModoGuardadoService } from '../../core/offline/modo-guardado.service';

const costo = (periodo: 'day' | 'month', costoCRC: number | null): CostoConsumo => ({
  periodo,
  desdeUtc: '2026-12-07T06:00:00Z',
  hastaUtc: '2026-12-08T06:00:00Z',
  energiaKWh: 2.5,
  precioKWh: costoCRC === null ? null : 110.5,
  costoCRC,
  proveedor: costoCRC === null ? null : 'CNFL',
  fuente: costoCRC === null ? null : 'Pliego ARESEP',
  fechaTarifa: costoCRC === null ? null : '2026-10-01',
});

const AHORA = Date.parse('2026-12-07T18:00:10Z');

class FakeRealtime {
  readonly estado = signal<EstadoConexion>('conectado');
  readonly eventos = signal<ConsumoActualizado[]>([]);
  readonly lecturas = computed(() => this.eventos());
  readonly resumen = signal<(Copia<ResumenActual> & { guardada: boolean }) | null>(null);
  readonly estadosSensor = signal<ReadonlyMap<number, string>>(new Map());
  start = () => Promise.resolve();
  asegurarAlDia = vi.fn(() => Promise.resolve());
  sincronizar = vi.fn(() => Promise.resolve());
}

const equipo = (id: number, nombre: string, extra: Partial<ConsumoDispositivoActual> = {}): ConsumoDispositivoActual => ({
  id,
  nombre,
  potenciaW: null,
  consumoHoyKWh: 0,
  estadoSensor: 'activo',
  estadoConfirmado: true,
  ultimaLecturaUtc: null,
  ...extra,
});
const lectura = (dispositivoId: number, potenciaW: number, actualizadoUtc = '2026-12-07T18:00:05Z', consumoHoyKWh = 0) => ({
  dispositivoId,
  potenciaW,
  consumoHoyKWh,
  actualizadoUtc,
  contexto: 'normal',
});
const copia = (dispositivos: ConsumoDispositivoActual[], guardada = false) => ({
  valor: { actualizadoUtc: '2026-12-07T18:00:10Z', totalPotenciaW: 0, parcial: false, dispositivos },
  guardadoUtc: '2026-12-07T17:55:00Z',
  desactualizada: guardada,
  guardada,
});

describe('InicioComponent (RF-12, RF-15, RF-26)', () => {
  let rt: FakeRealtime;
  let enLinea: ReturnType<typeof signal<boolean>>;
  let tarifa: { costo: (p: 'day' | 'month') => Promise<CostoConsumo>; recomendaciones: () => Promise<Recomendacion[]> };

  async function render(): Promise<HTMLElement> {
    const f = TestBed.createComponent(InicioComponent);
    f.detectChanges();
    await esperar();
    await f.whenStable();
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  const t = (el: HTMLElement, id: string) => el.querySelector(`[data-testid="${id}"]`)?.textContent?.replace(/\s+/g, ' ').trim();

  beforeEach(() => {
    localStorage.clear();
    rt = new FakeRealtime();
    enLinea = signal(true);
    rt.resumen.set(copia([equipo(1, 'Refri cocina'), equipo(2, 'Televisor')]));
    tarifa = { costo: () => Promise.reject(new Error('sin red')), recomendaciones: () => Promise.resolve([]) };
    TestBed.configureTestingModule({
      imports: [InicioComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: ConsumoRealtimeService, useValue: rt },
        { provide: ConsumoApi, useValue: { historial: () => Promise.reject(new Error('sin datos')) } },
        { provide: RELOJ, useValue: () => AHORA },
        { provide: ConectividadService, useValue: { enLinea } },
        { provide: TarifaApi, useValue: { costo: (p: 'day' | 'month') => tarifa.costo(p), recomendaciones: () => tarifa.recomendaciones() } },
      ],
    });
  });

  it('rotula los datos como simulados y muestra "Sin lecturas" en lugar de 0 W', async () => {
    const el = await render();
    expect(el.querySelector('h1')?.textContent).toContain('Mi hogar');
    expect(el.textContent).toContain('Datos simulados');
    expect(el.querySelector('[data-testid="sin-lecturas"]')).not.toBeNull();
    expect(el.textContent).not.toContain('0 W');
  });

  it('tarjetas: potencia del hogar, energía de hoy y sensores activos y desconectados', async () => {
    rt.resumen.set(copia([equipo(1, 'Refri cocina', { consumoHoyKWh: 1.2 }), equipo(2, 'Televisor', { consumoHoyKWh: 0.3 }), equipo(3, 'Horno', { estadoSensor: 'desconectado' })]));
    rt.eventos.set([lectura(1, 100, undefined, 1.25), lectura(2, 75.5, undefined, 0.3)]);
    const el = await render();

    expect(t(el, 'potencia-total')).toBe('175,5 W');
    expect(t(el, 'energia-hoy')).toBe('1,55 kWh');
    expect(t(el, 'sensores')).toContain('2 activos');
    expect(t(el, 'sensores')).toContain('1 desconectado');
  });

  it('un sensor desconectado se muestra como desconectado, sin 0 W, aunque tenga una lectura vieja', async () => {
    rt.resumen.set(copia([equipo(1, 'Refri cocina'), equipo(2, 'Televisor')]));
    rt.eventos.set([lectura(1, 100), lectura(2, 75)]);
    rt.estadosSensor.set(new Map([[2, 'desconectado']]));
    const el = await render();

    expect(t(el, 'estado-lectura-2')).toContain('Desconectado');
    expect(el.querySelector('[data-testid="potencia-dispositivo-2"]')).toBeNull();
    expect(t(el, 'potencia-total')).toBe('100 W');
  });

  it('ordena la lista por consumo: primero la mayor potencia', async () => {
    rt.eventos.set([lectura(1, 50), lectura(2, 300)]);
    const el = await render();

    const nombres = [...el.querySelectorAll('[data-testid="lista-equipos"] li')].map((li) => li.textContent);
    expect(nombres[0]).toContain('Televisor');
    expect(nombres[1]).toContain('Refri cocina');
  });

  it('marca como desactualizada una lectura de hace más de 15 s y no la suma', async () => {
    rt.eventos.set([lectura(1, 100), lectura(2, 75, '2026-12-07T17:59:40Z')]);
    const el = await render();

    expect(t(el, 'estado-lectura-2')).toContain('Desactualizada');
    expect(t(el, 'potencia-total')).toBe('100 W');
  });

  it('dice "Sin conexión" con texto cuando se pierde el tiempo real', async () => {
    rt.estado.set('desconectado');
    const el = await render();
    expect(t(el, 'estado-conexion')).toContain('Sin conexión');
  });

  it('si el navegador pierde la red no muestra potencias en vivo aunque el hub siga abierto', async () => {
    rt.eventos.set([lectura(1, 100)]);
    enLinea.set(false);
    const el = await render();

    expect(t(el, 'estado-conexion')).toContain('Sin conexión');
    expect(el.querySelector('[data-testid="potencia-total"]')).toBeNull();
  });

  it('al entrar pide el resumen actual aunque la conexión ya estuviera abierta (un equipo recién agregado aparece)', async () => {
    await render();
    expect(rt.asegurarAlDia).toHaveBeenCalled();
  });

  it('en el modo de información guardada muestra la copia sin conectar el hub y sin enlaces para editar ni configurar', async () => {
    TestBed.overrideProvider(ModoGuardadoService, { useValue: { activo: signal(true) } });
    enLinea.set(false);
    rt.resumen.set(copia([equipo(1, 'Refri cocina', { consumoHoyKWh: 1 })], true));
    const el = await render();

    expect(rt.asegurarAlDia).not.toHaveBeenCalled();
    expect(rt.sincronizar).toHaveBeenCalled();
    expect(t(el, 'copia-guardada')).toContain('Información guardada');
    expect(el.textContent).toContain('Refri cocina');
    const enlaces = [...el.querySelectorAll('a')].map((a) => a.getAttribute('href'));
    expect(enlaces.filter((h) => h?.startsWith('/devices') || h === '/settings')).toEqual([]);

    rt.resumen.set(copia([], true));
    const vacio = await render();
    expect(vacio.querySelector('a[href="/devices/new"]')).toBeNull();
  });

  it('sin equipos invita a agregar el primero', async () => {
    rt.resumen.set(copia([]));
    const el = await render();
    expect(el.textContent).toContain('Aún no registra equipos');
    expect(el.querySelector('a[href="/devices/new"]')).not.toBeNull();
  });

  it('con la copia guardada avisa «Información guardada · última actualización …»', async () => {
    rt.resumen.set(copia([equipo(1, 'Refri cocina', { consumoHoyKWh: 1 })], true));
    const el = await render();

    expect(t(el, 'copia-guardada')).toContain('Información guardada · última actualización 7/12/2026 11:55:00');
    expect(t(el, 'energia-hoy')).toBe('1 kWh');
  });

  it('inicio muestra el costo aproximado en CRC o invita a configurar la tarifa', async () => {
    tarifa.costo = (p) => Promise.resolve(costo(p, p === 'day' ? 276.25 : 950));
    let el = await render();
    expect(t(el, 'costo-hoy')).toContain('₡276,25');
    expect(t(el, 'costo-mes')).toContain('₡950');
    expect(t(el, 'costo')).toContain('aproximado');
    expect(t(el, 'costo')).toContain('CNFL');

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [InicioComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: ConsumoRealtimeService, useValue: rt },
        { provide: ConsumoApi, useValue: { historial: () => Promise.reject(new Error('sin datos')) } },
        { provide: RELOJ, useValue: () => AHORA },
        { provide: ConectividadService, useValue: { enLinea } },
        { provide: TarifaApi, useValue: { costo: (p: 'day' | 'month') => Promise.resolve(costo(p, null)), recomendaciones: () => Promise.resolve([]) } },
      ],
    });
    el = await render();
    expect(t(el, 'costo')).toContain('Configure su tarifa');
    expect(el.querySelector('[data-testid="costo"] a[href="/settings"]')).not.toBeNull();
  });

  it('reserva el espacio del costo y del gráfico del día mientras cargan, para no desplazar la lista (CLS)', async () => {
    let costoHoy!: (c: CostoConsumo) => void;
    tarifa.costo = (p) => (p === 'day' ? new Promise((r) => (costoHoy = r)) : Promise.resolve(costo(p, 950)));
    TestBed.overrideProvider(ConsumoApi, { useValue: { historial: () => new Promise(() => undefined) } });
    TestBed.inject(AuthService).establecer({ accessToken: `x.${btoa('{"sub":"1"}')}.y`, expiresUtc: new Date(AHORA + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    const el = await render();

    for (const id of ['costo-cargando', 'dia-cargando']) {
      const reservado = el.querySelector(`[data-testid="${id}"]`);
      expect([id, reservado?.getAttribute('aria-busy')]).toEqual([id, 'true']);
      expect(reservado?.className).toMatch(/min-h-/);
    }
  });

  it('si el costo o el gráfico no llegan, sus tarjetas conservan el espacio con un aviso', async () => {
    const el = await render();

    expect(el.querySelector('[data-testid="costo-cargando"]')).toBeNull();
    expect(t(el, 'costo')).toContain('No se pudo obtener el costo aproximado');
    expect(el.querySelector('[data-testid="costo"]')?.className).toMatch(/min-h-/);
    expect(t(el, 'dia')).toContain('No se pudo cargar el consumo de hoy por hora');
    expect(el.querySelector('[data-testid="dia"]')?.className).toMatch(/min-h-/);
  });

  it('las recomendaciones (cantidad variable) van después de la lista de equipos', async () => {
    tarifa.recomendaciones = () =>
      Promise.resolve([{ regla: 'R1', dispositivoId: 2, dispositivo: 'Televisor', mensaje: 'Apague el televisor.', condicion: 'Consumo alto.' }]);
    const el = await render();

    const lista = el.querySelector('[data-testid="lista-equipos"]')!;
    const recomendacion = el.querySelector('[data-testid="recomendacion"]')!;
    expect(lista.compareDocumentPosition(recomendacion) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('inicio muestra las recomendaciones con su condición', async () => {
    tarifa.recomendaciones = () =>
      Promise.resolve([{ regla: 'R1', dispositivoId: 2, dispositivo: 'Televisor', mensaje: 'Televisor lleva 0,66 kWh de 0,82 kWh.', condicion: 'Consumo de hoy ≥ 80 % del límite.' }]);
    const el = await render();

    const r = el.querySelector('[data-testid="recomendacion"]')?.textContent?.replace(/\s+/g, ' ') ?? '';
    expect(r).toContain('Televisor lleva 0,66 kWh de 0,82 kWh.');
    expect(r).toContain('Consumo de hoy ≥ 80 % del límite.');
  });
});
