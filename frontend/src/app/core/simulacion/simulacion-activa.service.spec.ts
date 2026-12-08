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

  it('una consulta sin sesión que termina después de crear una demostración no la borra', async () => {
    const store = TestBed.inject(SimulacionActivaService);
    const realtime = TestBed.inject(ConsumoRealtimeService);
    const carga = store.cargar();          // la del marco, en curso

    store.establecer(sesion);              // la pantalla acaba de crearla
    responder(null);                       // /active respondió 204 antes de que existiera
    await carga;

    expect(store.vigente()?.id).toBe('abc');
    expect(realtime.salirSimulacion).not.toHaveBeenCalled();
  });

  it('una consulta que termina después del aviso de cierre no vuelve a mostrar la sesión activa', async () => {
    const store = TestBed.inject(SimulacionActivaService);
    const realtime = TestBed.inject(ConsumoRealtimeService) as unknown as { estadosSimulacion$: Subject<unknown> };
    store.establecer(sesion);
    const carga = store.cargar();

    realtime.estadosSimulacion$.next({ id: 'abc', estado: 'cerrada', velocidadEfectiva: null, instanteVirtualUtc: null, ultimoTickConfirmado: null, instanteRealUtc: '2026-12-07T18:01:00Z' });
    responder(sesion);                     // respuesta vieja: todavía activa
    await carga;

    expect(store.actual()?.estado).toBe('cerrada');
  });
});
