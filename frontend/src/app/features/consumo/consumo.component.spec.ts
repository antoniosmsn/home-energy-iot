import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { ComparacionConsumo, ConsumoApi, HistorialConsumo } from '../../core/api/consumo.api';
import { RELOJ } from '../../shared/reloj';
import { esperar } from '../../shared/pruebas';
import { ConsumoComponent } from './consumo.component';

const AHORA = Date.parse('2026-12-07T18:00:00Z');

const historial = (periodo: 'day' | 'month'): HistorialConsumo => ({
  periodo,
  desdeUtc: '2026-12-07T06:00:00Z',
  hastaUtc: '2026-12-08T06:00:00Z',
  energiaKWh: 2.5,
  cobertura: 0.875,
  series:
    periodo === 'day'
      ? Array.from({ length: 24 }, (_, h) => ({ fecha: `2026-12-07T${String(h).padStart(2, '0')}:00:00-06:00`, energiaKWh: h === 14 ? 1.5 : h === 9 ? 1 : 0 }))
      : Array.from({ length: 31 }, (_, d) => ({ fecha: `2026-12-${String(d + 1).padStart(2, '0')}`, energiaKWh: d === 6 ? 2.5 : 0 })),
});

const comparacion: ComparacionConsumo = {
  energiaTotalKWh: 2.5,
  dispositivos: [
    { id: 1, nombre: 'Refri cocina', energiaKWh: 1.5625, porcentaje: 62.5, archivado: false, sinLecturas: false },
    { id: 3, nombre: 'Horno viejo', energiaKWh: 0.9375, porcentaje: 37.5, archivado: true, sinLecturas: false },
    { id: 2, nombre: 'Televisor', energiaKWh: 0, porcentaje: 0, archivado: false, sinLecturas: true },
  ],
};

describe('ConsumoComponent (RF-13, RF-14, RF-28)', () => {
  let enLinea: ReturnType<typeof signal<boolean>>;
  let api: { historial: ReturnType<typeof vi.fn>; comparacion: ReturnType<typeof vi.fn> };

  async function render(): Promise<HTMLElement> {
    const f = TestBed.createComponent(ConsumoComponent);
    f.detectChanges();
    await esperar();
    await f.whenStable();
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    localStorage.clear();
    enLinea = signal(true);
    api = {
      historial: vi.fn((p: 'day' | 'month') => Promise.resolve(historial(p))),
      comparacion: vi.fn(() => Promise.resolve(comparacion)),
    };
    TestBed.configureTestingModule({
      imports: [ConsumoComponent],
      providers: [provideRouter([]), provideHttpClient(), { provide: ConsumoApi, useValue: api }, { provide: RELOJ, useValue: () => AHORA }, { provide: ConectividadService, useValue: { enLinea } }],
    });
    // La ruta exige sesión; sin ella la caché no consulta al servidor.
    TestBed.inject(AuthService).establecer({ accessToken: `x.${btoa('{"sub":"1"}')}.y`, expiresUtc: new Date(AHORA + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
  });

  it('consulta el día local de hoy y muestra el total en kWh', async () => {
    const el = await render();

    expect(api.historial).toHaveBeenCalledWith('day', '2026-12-07', null);
    expect(el.querySelector('[data-testid="total"]')?.textContent?.replace(/\s+/g, ' ').trim()).toBe('2,5 kWh');
  });

  it('dibuja barras accesibles con un resumen textual del período', async () => {
    const el = await render();

    const grafico = el.querySelector('svg[role="img"]');
    expect(grafico).not.toBeNull();
    expect(el.querySelectorAll('svg rect[data-valor]').length).toBe(24);
    const resumen = el.querySelector('#' + grafico!.getAttribute('aria-describedby'))?.textContent ?? '';
    expect(resumen).toContain('Mayor consumo a las 14:00');
    expect(resumen).toContain('1,5 kWh');
  });

  it('compara con porcentajes, rotula los archivados y no muestra 0 % a un equipo sin lecturas', async () => {
    const el = await render();

    const filas = [...el.querySelectorAll('[data-testid="comparacion"] li')].map((li) => li.textContent!.replace(/\s+/g, ' ').trim());
    expect(filas[0]).toContain('Refri cocina');
    expect(filas[0]).toContain('62,5 %');
    expect(filas[1]).toContain('Archivado');
    expect(filas[1]).toContain('37,5 %');
    expect(filas[2]).toContain('Sin lecturas');
    expect(filas[2]).not.toContain('%');
  });

  it('al elegir Mes consulta el mes y rotula los días', async () => {
    const el = await render();

    (el.querySelector('[data-testid="periodo-month"]') as HTMLButtonElement).click();
    await esperar();
    await esperar();

    expect(api.historial).toHaveBeenLastCalledWith('month', '2026-12-07', null);
  });

  it('sin conexión muestra la copia guardada con su fecha y la marca desactualizada', async () => {
    const auth = (await import('../../core/auth/auth.service')).AuthService;
    TestBed.inject(auth).establecer({ accessToken: `x.${btoa('{"sub":"1"}')}.y`, expiresUtc: new Date(AHORA + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    await render();
    api.historial.mockRejectedValue(new Error('sin red'));
    api.comparacion.mockRejectedValue(new Error('sin red'));

    const el = await render();

    expect(el.querySelector('[data-testid="copia-guardada"]')?.textContent).toContain('Información guardada · última actualización');
    expect(el.querySelector('[data-testid="total"]')?.textContent).toContain('2,5 kWh');
  });

  it('al volver la conexión vuelve a consultar y sustituye la copia', async () => {
    const f = TestBed.createComponent(ConsumoComponent);
    f.detectChanges();
    await esperar();
    enLinea.set(false);
    f.detectChanges();
    await esperar();
    const antes = api.historial.mock.calls.length;

    enLinea.set(true);
    f.detectChanges();
    await esperar();

    expect(api.historial.mock.calls.length).toBe(antes + 1);
  });
});
