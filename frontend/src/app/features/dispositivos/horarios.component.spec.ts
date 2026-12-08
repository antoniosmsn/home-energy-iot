import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { ComandosApi, Horario } from '../../core/api/comandos.api';
import { escribir, esperar } from '../../shared/pruebas';
import { equipo } from './equipo.prueba';
import { HorariosComponent } from './horarios.component';

const horario = (horarioId: number, extra: Partial<Horario> = {}): Horario => ({
  horarioId, dispositivoId: 7, accion: 'apagar', diasSemana: 31, hora: '23:00', activo: true, ...extra,
});

describe('HorariosComponent (RF-23)', () => {
  async function render(api: Partial<Record<keyof ComandosApi, unknown>>) {
    TestBed.configureTestingModule({ imports: [HorariosComponent], providers: [provideHttpClient(), { provide: ComandosApi, useValue: api }] });
    const f = TestBed.createComponent(HorariosComponent);
    f.componentRef.setInput('equipo', equipo());
    f.detectChanges();
    await esperar();
    f.detectChanges();
    return f;
  }

  it('lista los horarios con sus días y crea uno nuevo', async () => {
    const crearHorario = vi.fn(() => Promise.resolve(horario(2, { accion: 'encender', hora: '06:30', diasSemana: 96 })));
    const f = await render({ horarios: () => Promise.resolve([horario(1)]), crearHorario });
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="horario-1"]')?.textContent).toContain('Lunes a viernes');

    escribir(f, '#horario-accion', 'encender');
    escribir(f, '#horario-hora', '06:30');
    (el.querySelector('#dia-5') as HTMLInputElement).click();
    (el.querySelector('#dia-6') as HTMLInputElement).click();
    (el.querySelector('[data-testid="guardar-horario"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(crearHorario).toHaveBeenCalledWith(7, { accion: 'encender', hora: '06:30', diasSemana: 96, activo: true });
    expect(el.querySelector('[data-testid="horario-2"]')?.textContent).toContain('Sábado y domingo');
  });

  it('horario contradictorio muestra el error', async () => {
    const crearHorario = vi.fn(() =>
      Promise.reject(new HttpErrorResponse({ status: 409, error: { title: 'Ya hay otro horario activo del equipo a la misma hora en alguno de esos días.' } })),
    );
    const f = await render({ horarios: () => Promise.resolve([horario(1)]), crearHorario });
    const el = f.nativeElement as HTMLElement;

    escribir(f, '#horario-hora', '23:00');
    (el.querySelector('#dia-0') as HTMLInputElement).click();
    (el.querySelector('[data-testid="guardar-horario"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(el.querySelector('[data-testid="error-horario"]')?.textContent).toContain('Ya hay otro horario activo');
  });

  it('sin días marcados no envía y lo indica', async () => {
    const crearHorario = vi.fn();
    const f = await render({ horarios: () => Promise.resolve([]), crearHorario });
    const el = f.nativeElement as HTMLElement;

    escribir(f, '#horario-hora', '23:00');
    (el.querySelector('[data-testid="guardar-horario"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(crearHorario).not.toHaveBeenCalled();
    expect(el.querySelector('[data-testid="error-horario"]')?.textContent).toContain('día');
  });

  it('edita y elimina un horario', async () => {
    const actualizarHorario = vi.fn(() => Promise.resolve(horario(1, { hora: '22:15' })));
    const eliminarHorario = vi.fn(() => Promise.resolve());
    const f = await render({ horarios: () => Promise.resolve([horario(1)]), actualizarHorario, eliminarHorario });
    const el = f.nativeElement as HTMLElement;

    (el.querySelector('[data-testid="editar-horario-1"]') as HTMLButtonElement).click();
    f.detectChanges();
    expect((el.querySelector('#horario-hora') as HTMLInputElement).value).toBe('23:00');
    escribir(f, '#horario-hora', '22:15');
    (el.querySelector('[data-testid="guardar-horario"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();
    expect(actualizarHorario).toHaveBeenCalledWith(7, 1, { accion: 'apagar', hora: '22:15', diasSemana: 31, activo: true });
    expect(el.querySelector('[data-testid="horario-1"]')?.textContent).toContain('22:15');

    (el.querySelector('[data-testid="eliminar-horario-1"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();
    expect(eliminarHorario).toHaveBeenCalledWith(7, 1);
    expect(el.querySelector('[data-testid="horario-1"]')).toBeNull();
  });
});
