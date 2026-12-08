import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { vi } from 'vitest';
import { AlertasApi } from '../../core/api/alertas.api';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { esperar } from '../../shared/pruebas';
import { AlertasComponent } from './alertas.component';
import { alerta } from './alertas.prueba';

describe('AlertasComponent (RF-19)', () => {
  it('alertas lista y marca como leída sin quitarla', async () => {
    const marcarLeida = vi.fn(() => Promise.resolve());
    TestBed.configureTestingModule({
      imports: [AlertasComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: AlertasApi, useValue: { listar: () => Promise.resolve([alerta(1, false), alerta(2, true, { dispositivo: 'Refri', creadaUtc: '2026-12-06T20:30:00Z' })]), marcarLeida } },
        { provide: ConsumoRealtimeService, useValue: { alertasCreadas$: new Subject() } },
      ],
    });
    const f = TestBed.createComponent(AlertasComponent);
    f.detectChanges();
    await esperar();
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;

    const items = () => [...el.querySelectorAll('[data-testid="alerta"]')].map((i) => i.textContent?.replace(/\s+/g, ' ') ?? '');
    expect(items()).toHaveLength(2);
    expect(items()[0]).toContain('Televisor sala');
    expect(items()[0]).toContain('0,813 kWh');
    expect(items()[0]).toContain('0,8 kWh');
    expect(items()[0]).toContain('No leída');

    (el.querySelector('[data-testid="marcar-leida-1"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(marcarLeida).toHaveBeenCalledWith(1);
    expect(items()).toHaveLength(2);
    expect(items()[0]).toContain('Leída');
    expect(items()[0]).not.toContain('No leída');
    expect(el.querySelector('[data-testid="marcar-leida-1"]')).toBeNull();
  });

  it('sin alertas lo dice', async () => {
    TestBed.configureTestingModule({
      imports: [AlertasComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: AlertasApi, useValue: { listar: () => Promise.resolve([]), marcarLeida: vi.fn() } },
        { provide: ConsumoRealtimeService, useValue: { alertasCreadas$: new Subject() } },
      ],
    });
    const f = TestBed.createComponent(AlertasComponent);
    f.detectChanges();
    await esperar();
    f.detectChanges();

    expect((f.nativeElement as HTMLElement).textContent).toContain('No hay alertas');
  });
});
