import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { ConsumoRealtimeService } from './consumo-realtime.service';

beforeEach(() => TestBed.configureTestingModule({ providers: [provideHttpClient()] }));

describe('ConsumoRealtimeService', () => {
  it('acumula la última lectura de cada dispositivo, ordenadas por dispositivo', () => {
    const s = TestBed.inject(ConsumoRealtimeService);

    s.registrar({ dispositivoId: 2, potenciaW: 50, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });
    s.registrar({ dispositivoId: 1, potenciaW: 100, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });
    s.registrar({ dispositivoId: 2, potenciaW: 75, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' });

    expect(s.lecturas().map((l) => [l.dispositivoId, l.potenciaW])).toEqual([
      [1, 100],
      [2, 75],
    ]);
    expect(s.ultimoEvento()?.potenciaW).toBe(75);
  });

  it('ignora una lectura más antigua que la que ya tiene el dispositivo', () => {
    const s = TestBed.inject(ConsumoRealtimeService);

    s.registrar({ dispositivoId: 1, potenciaW: 100, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' });
    s.registrar({ dispositivoId: 1, potenciaW: 1, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });

    expect(s.lecturas()[0].potenciaW).toBe(100);
  });
});

describe('ConsumoRealtimeService al terminar la sesión', () => {
  it('olvida las lecturas de la cuenta anterior', async () => {
    const { AuthService } = await import('../auth/auth.service');
    const s = TestBed.inject(ConsumoRealtimeService);
    const auth = TestBed.inject(AuthService);
    auth.establecer({ accessToken: 't', expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    s.registrar({ dispositivoId: 1, potenciaW: 100, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' });

    auth.terminar();
    await Promise.resolve();

    expect(s.lecturas()).toEqual([]);
    expect(s.ultimoEvento()).toBeNull();
  });
});
