import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { escribir, esperar } from '../../shared/pruebas';
import { equipo } from './equipo.prueba';
import { LimiteComponent } from './limite.component';

describe('LimiteComponent (RF-17)', () => {
  it('ofrece el límite sugerido con su fuente y guarda el que se indique', async () => {
    const guardarLimite = vi.fn(() => Promise.resolve(equipo({ limite: { kWhDiarios: 0.82, fuente: 'Ajuste propio' } })));
    TestBed.configureTestingModule({ imports: [LimiteComponent], providers: [provideHttpClient(), { provide: DispositivosApi, useValue: { guardarLimite } }] });
    const f = TestBed.createComponent(LimiteComponent);
    f.componentRef.setInput('equipo', equipo());
    f.componentRef.setInput('sugerido', { kWh: 0.6, fuente: 'Estimación ICE' });
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;

    expect(el.textContent).toContain('0,6 kWh');
    expect(el.textContent).toContain('Estimación ICE');
    (el.querySelector('[data-testid="usar-sugerido"]') as HTMLButtonElement).click();
    f.detectChanges();
    expect((el.querySelector('#limite-kwh') as HTMLInputElement).value).toBe('0,6');

    escribir(f, '#limite-kwh', '0,821');
    (el.querySelector('[data-testid="guardar-limite"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();
    expect(guardarLimite).not.toHaveBeenCalled();
    expect(el.querySelector('#limite-kwh-error')?.textContent).toContain('dos decimales');

    escribir(f, '#limite-kwh', '0,82');
    escribir(f, '#limite-fuente', 'Ajuste propio');
    (el.querySelector('[data-testid="guardar-limite"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();
    expect(guardarLimite).toHaveBeenCalledWith(7, { kWhDiarios: 0.82, fuente: 'Ajuste propio' });
    expect(el.textContent).toContain('Límite guardado');
  });
});
