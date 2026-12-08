import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { Comando, ComandosApi } from '../../core/api/comandos.api';
import { escribir, esperar } from '../../shared/pruebas';
import { ComandosComponent } from './comandos.component';

const comando = (extra: Partial<Comando> = {}): Comando => ({
  comandoId: 'c1', dispositivoId: 7, dispositivo: 'Televisor sala', sesionSimulacionId: null, accion: 'apagar', origen: 'limite',
  estado: 'confirmado', secuencia: 3, creadoUtc: '2026-12-07T20:30:00Z', acuseUtc: '2026-12-07T20:30:01Z', acuseTardio: false,
  estadoConfirmado: false, motivo: null, ...extra,
});

describe('ComandosComponent (RF-31)', () => {
  it('historial filtra por fecha', async () => {
    const listar = vi.fn(() => Promise.resolve({ items: [comando(), comando({ comandoId: 'c2', origen: 'manual', estado: 'sin_respuesta', motivo: 'sin acuse en 10 s' })], total: 2, page: 1, pageSize: 20 }));
    TestBed.configureTestingModule({ imports: [ComandosComponent], providers: [provideHttpClient(), { provide: ComandosApi, useValue: { listar } }] });
    const f = TestBed.createComponent(ComandosComponent);
    f.componentRef.setInput('dispositivoId', 7);
    f.detectChanges();
    await esperar();
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;

    expect(listar).toHaveBeenLastCalledWith({ dispositivoId: 7, desdeUtc: null, hastaUtc: null, page: 1, pageSize: 20 });
    const filas = [...el.querySelectorAll('[data-testid="comando"]')].map((x) => x.textContent?.replace(/\s+/g, ' ') ?? '');
    expect(filas[0]).toContain('Apagar');
    expect(filas[0]).toContain('Por límite');
    expect(filas[0]).toContain('Confirmado');
    expect(filas[1]).toContain('Sin respuesta');
    expect(filas[1]).toContain('sin acuse en 10 s');

    // Fechas locales de Costa Rica (UTC−6); «hasta» incluye el día completo.
    escribir(f, '#comandos-desde', '2026-12-01');
    escribir(f, '#comandos-hasta', '2026-12-07');
    (el.querySelector('[data-testid="filtrar-comandos"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(listar).toHaveBeenLastCalledWith({ dispositivoId: 7, desdeUtc: '2026-12-01T06:00:00.000Z', hastaUtc: '2026-12-08T06:00:00.000Z', page: 1, pageSize: 20 });
  });

  it('rango invertido no consulta y lo indica', async () => {
    const listar = vi.fn(() => Promise.resolve({ items: [], total: 0, page: 1, pageSize: 20 }));
    TestBed.configureTestingModule({ imports: [ComandosComponent], providers: [provideHttpClient(), { provide: ComandosApi, useValue: { listar } }] });
    const f = TestBed.createComponent(ComandosComponent);
    f.componentRef.setInput('dispositivoId', 7);
    f.detectChanges();
    await esperar();
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;

    escribir(f, '#comandos-desde', '2026-12-07');
    escribir(f, '#comandos-hasta', '2026-12-01');
    (el.querySelector('[data-testid="filtrar-comandos"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(listar).toHaveBeenCalledTimes(1);
    expect(el.textContent).toContain('no puede ser anterior');
    expect(el.textContent).toContain('Sin órdenes');
  });

  it('si falla la consulta de otro rango no deja las órdenes anteriores', async () => {
    const listar = vi
      .fn()
      .mockResolvedValueOnce({ items: [comando()], total: 1, page: 1, pageSize: 20 })
      .mockRejectedValueOnce(new Error('sin red'));
    TestBed.configureTestingModule({ imports: [ComandosComponent], providers: [provideHttpClient(), { provide: ComandosApi, useValue: { listar } }] });
    const f = TestBed.createComponent(ComandosComponent);
    f.componentRef.setInput('dispositivoId', 7);
    f.detectChanges();
    await esperar();
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelectorAll('[data-testid="comando"]')).toHaveLength(1);

    escribir(f, '#comandos-desde', '2026-11-01');
    (el.querySelector('[data-testid="filtrar-comandos"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(el.querySelectorAll('[data-testid="comando"]')).toHaveLength(0);
    expect(el.textContent).toContain('No se pudo cargar el historial');
  });
});
