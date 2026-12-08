import { provideHttpClient } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { vi } from 'vitest';
import { Simulacion, SimulacionesApi } from '../api/simulaciones.api';
import { AuthService } from '../auth/auth.service';
import { ConsumoRealtimeService } from '../realtime/consumo-realtime.service';
import { SimulacionActivaService } from './simulacion-activa.service';

const sesion = { id: 'abc', estado: 'activa', instanteRealUtc: '2026-12-07T18:00:00Z' } as Simulacion;
const cuenta = (sub: number) => ({ accessToken: `x.${btoa(`{"sub":"${sub}"}`)}.y`, expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar' as const, hogarId: sub });

describe('SimulacionActivaService', () => {
  let responder: (s: Simulacion | null) => void;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        { provide: SimulacionesApi, useValue: { activa: () => new Promise((r) => (responder = r)) } },
        {
          provide: ConsumoRealtimeService,
          useValue: { estadosSimulacion$: new Subject(), unirseSimulacion: vi.fn(), salirSimulacion: vi.fn(), lecturasSimulacion: signal([]) },
        },
      ],
    });
  });

  it('una consulta que termina después de cambiar de cuenta no muestra la demostración de la anterior', async () => {
    const auth = TestBed.inject(AuthService);
    const store = TestBed.inject(SimulacionActivaService);
    auth.establecer(cuenta(1));
    const carga = store.cargar();

    auth.terminar('cierre');
    auth.establecer(cuenta(2));
    responder(sesion);
    await carga;

    expect(store.actual()).toBeNull();
    expect(store.vigente()).toBeNull();
  });
});
