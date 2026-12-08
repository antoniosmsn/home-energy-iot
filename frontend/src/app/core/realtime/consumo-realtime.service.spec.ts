import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { AuthService } from '../auth/auth.service';
import { ConsumoRealtimeService } from './consumo-realtime.service';

beforeEach(() => TestBed.configureTestingModule({ providers: [provideHttpClient()] }));

/** Las pantallas que consultan exigen sesión; sin ella la caché no sale al servidor. */
function conSesion(): void {
  TestBed.inject(AuthService).establecer({ accessToken: `x.${btoa('{"sub":"1"}')}.y`, expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
}

describe('ConsumoRealtimeService', () => {
  it('acumula la última lectura de cada dispositivo, ordenadas por dispositivo', () => {
    const s = TestBed.inject(ConsumoRealtimeService);

    s.registrar({ dispositivoId: 2, potenciaW: 50, consumoHoyKWh: 0, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });
    s.registrar({ dispositivoId: 1, potenciaW: 100, consumoHoyKWh: 0, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });
    s.registrar({ dispositivoId: 2, potenciaW: 75, consumoHoyKWh: 0, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' });

    expect(s.lecturas().map((l) => [l.dispositivoId, l.potenciaW])).toEqual([
      [1, 100],
      [2, 75],
    ]);
    expect(s.ultimoEvento()?.potenciaW).toBe(75);
  });

  it('ignora una lectura más antigua que la que ya tiene el dispositivo', () => {
    const s = TestBed.inject(ConsumoRealtimeService);

    s.registrar({ dispositivoId: 1, potenciaW: 100, consumoHoyKWh: 0, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' });
    s.registrar({ dispositivoId: 1, potenciaW: 1, consumoHoyKWh: 0, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });

    expect(s.lecturas()[0].potenciaW).toBe(100);
  });
});

describe('ConsumoRealtimeService al terminar la sesión', () => {
  it('olvida las lecturas de la cuenta anterior', async () => {
    const { AuthService } = await import('../auth/auth.service');
    const s = TestBed.inject(ConsumoRealtimeService);
    const auth = TestBed.inject(AuthService);
    auth.establecer({ accessToken: 't', expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    s.registrar({ dispositivoId: 1, potenciaW: 100, consumoHoyKWh: 0, actualizadoUtc: '2026-12-07T18:00:05Z', contexto: 'normal' });

    auth.terminar();
    await Promise.resolve();

    expect(s.lecturas()).toEqual([]);
    expect(s.ultimoEvento()).toBeNull();
  });
});

describe('ConsumoRealtimeService al reconectar (RF-15, RF-27)', () => {
  const resumen = (potenciaW: number | null, ultimaLecturaUtc: string | null, estadoSensor = 'activo') => ({
    actualizadoUtc: '2026-12-07T18:00:10Z',
    totalPotenciaW: potenciaW ?? 0,
    parcial: potenciaW === null,
    dispositivos: [{ id: 1, nombre: 'Refri', potenciaW, consumoHoyKWh: 1.5, estadoSensor, estadoConfirmado: true, ultimaLecturaUtc }],
  });

  async function servicio(actual: () => Promise<unknown>) {
    const { ConsumoApi } = await import('../api/consumo.api');
    TestBed.overrideProvider(ConsumoApi, { useValue: { actual } });
    conSesion();
    return TestBed.inject(ConsumoRealtimeService);
  }

  it('aplica el resumen REST antes que los eventos recibidos mientras se consultaba, sin retroceder', async () => {
    let responder!: (r: unknown) => void;
    const s = await servicio(() => new Promise((r) => (responder = r)));

    const sincronizando = s.sincronizar();
    s.recibirConsumo({ dispositivoId: 1, potenciaW: 1, consumoHoyKWh: 1, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });
    s.recibirConsumo({ dispositivoId: 2, potenciaW: 60, consumoHoyKWh: 0.2, actualizadoUtc: '2026-12-07T18:00:12Z', contexto: 'normal' });
    expect(s.lecturas()).toEqual([]);
    responder(resumen(120, '2026-12-07T18:00:05Z'));
    await sincronizando;

    expect(s.lecturas().map((l) => [l.dispositivoId, l.potenciaW])).toEqual([
      [1, 120],
      [2, 60],
    ]);
    expect(s.resumen()?.valor.dispositivos[0].nombre).toBe('Refri');
  });

  it('un dispositivo que el resumen no trae (eliminado) deja de tener lectura', async () => {
    const s = await servicio(() => Promise.resolve({ ...resumen(null, null), dispositivos: [] }));
    s.recibirConsumo({ dispositivoId: 9, potenciaW: 500, consumoHoyKWh: 1, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });

    await s.sincronizar();

    expect(s.lecturas()).toEqual([]);
  });

  it('un estado de sensor más viejo que el vigente se descarta (desdeUtc)', async () => {
    const s = await servicio(() => Promise.resolve(resumen(null, null)));
    await s.sincronizar();

    s.recibirEstadoSensor({ dispositivoId: 1, estadoSensor: 'desconectado', revision: 3, contexto: 'normal', desdeUtc: '2026-12-07T18:00:20Z' });
    s.recibirEstadoSensor({ dispositivoId: 1, estadoSensor: 'activo', revision: 3, contexto: 'normal', desdeUtc: '2026-12-07T18:00:15Z' });

    expect(s.estadosSensor().get(1)).toBe('desconectado');
  });

  it('las lecturas de una demostración no se mezclan con las del hogar', async () => {
    const s = await servicio(() => Promise.resolve(resumen(null, null)));
    await s.sincronizar();

    s.recibirConsumo({ dispositivoId: 1, potenciaW: 900, consumoHoyKWh: 3, actualizadoUtc: '2026-12-07T18:00:00Z', contexto: 'sim:abc' });

    expect(s.lecturas()).toEqual([]);
    expect(s.lecturasSimulacion().map((l) => l.potenciaW)).toEqual([900]);
  });

  it('si el resumen no llega usa la copia guardada y la marca desactualizada', async () => {
    const { AuthService } = await import('../auth/auth.service');
    localStorage.clear();
    let falla = false;
    const s = await servicio(() => (falla ? Promise.reject(new Error('sin red')) : Promise.resolve(resumen(120, '2026-12-07T18:00:05Z'))));
    TestBed.inject(AuthService).establecer({ accessToken: `x.${btoa('{"sub":"1"}')}.y`, expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });
    await s.sincronizar();

    falla = true;
    await s.sincronizar();

    expect(s.resumen()).toEqual(expect.objectContaining({ guardada: true, desactualizada: true }));
    expect(s.lecturas().map((l) => l.potenciaW)).toEqual([120]);
  });

  it('si dos sincronizaciones se cruzan, la respuesta vieja no reemplaza a la nueva', async () => {
    const respuestas: ((r: unknown) => void)[] = [];
    const s = await servicio(() => new Promise((r) => respuestas.push(r)));

    const primera = s.sincronizar();
    const segunda = s.sincronizar();
    respuestas[1](resumen(200, '2026-12-07T18:00:20Z'));
    await segunda;
    respuestas[0]({ ...resumen(null, null, 'desconectado'), dispositivos: [] });
    await primera;

    expect(s.resumen()?.valor.dispositivos.map((d) => d.id)).toEqual([1]);
    expect(s.lecturas().map((l) => l.potenciaW)).toEqual([200]);
  });

  it('la respuesta vieja de dos sincronizaciones cruzadas tampoco reemplaza la copia guardada', async () => {
    const { AuthService } = await import('../auth/auth.service');
    localStorage.clear();
    const respuestas: ((r: unknown) => void)[] = [];
    const s = await servicio(() => new Promise((r) => respuestas.push(r)));
    TestBed.inject(AuthService).establecer({ accessToken: `x.${btoa('{"sub":"1"}')}.y`, expiresUtc: new Date(Date.now() + 600_000).toISOString(), rol: 'UsuarioHogar', hogarId: 1 });

    const primera = s.sincronizar();
    const segunda = s.sincronizar();
    respuestas[1](resumen(200, '2026-12-07T18:00:20Z'));
    await segunda;
    respuestas[0]({ ...resumen(null, null, 'desconectado'), dispositivos: [] });
    await primera;

    const { CacheLecturaService } = await import('../offline/cache-lectura.service');
    expect(TestBed.inject(CacheLecturaService).leer<{ dispositivos: unknown[] }>('resumen')?.valor.dispositivos).toHaveLength(1);
  });

  it('avisa cada estado de sensor aplicado y no los que descarta', async () => {
    const s = await servicio(() => Promise.resolve(resumen(null, null)));
    await s.sincronizar();
    const avisos: string[] = [];
    s.cambiosSensor$.subscribe((e) => avisos.push(e.estadoSensor));

    s.recibirEstadoSensor({ dispositivoId: 1, estadoSensor: 'desconectado', revision: 3, contexto: 'normal', desdeUtc: '2026-12-07T18:00:20Z' });
    s.recibirEstadoSensor({ dispositivoId: 1, estadoSensor: 'activo', revision: 3, contexto: 'normal', desdeUtc: '2026-12-07T18:00:15Z' });

    expect(avisos).toEqual(['desconectado']);
  });
});

describe('ConsumoRealtimeService comandos y alertas (RF-19, RF-24)', () => {
  const comando = { comandoId: 'c1', dispositivoId: 7, accion: 'apagar', origen: 'manual', estado: 'confirmado', estadoConfirmado: false, bloqueadoPorLimite: false, contexto: 'normal' };

  it('un pendiente que llega después de un estado terminal no lo retrocede', () => {
    const s = TestBed.inject(ConsumoRealtimeService);
    const vistos: string[] = [];
    s.comandos$.subscribe((e) => vistos.push(e.estado));

    s.recibirComando(comando);
    s.recibirComando({ ...comando, estado: 'pendiente', estadoConfirmado: null });

    expect(s.comandos().get('c1')?.estado).toBe('confirmado');
    expect(vistos).toEqual(['confirmado']);
  });

  it('un estado terminal reemplaza al pendiente', () => {
    const s = TestBed.inject(ConsumoRealtimeService);

    s.recibirComando({ ...comando, estado: 'pendiente', estadoConfirmado: null });
    s.recibirComando({ ...comando, estado: 'sin_respuesta', estadoConfirmado: null });

    expect(s.comandos().get('c1')?.estado).toBe('sin_respuesta');
  });

  it('un sin_respuesta atrasado no reemplaza un confirmado por acuse tardío', () => {
    const s = TestBed.inject(ConsumoRealtimeService);

    s.recibirComando(comando);
    s.recibirComando({ ...comando, estado: 'sin_respuesta', estadoConfirmado: null });

    expect(s.comandos().get('c1')?.estado).toBe('confirmado');
  });

  it('avisa cada alerta creada', () => {
    const s = TestBed.inject(ConsumoRealtimeService);
    const ids: number[] = [];
    s.alertasCreadas$.subscribe((a) => ids.push(a.alertaId));

    s.recibirAlerta({ alertaId: 9, dispositivoId: 7, dispositivo: 'TV', diaLocal: '2026-12-07', limiteKWh: 0.8, consumoKWh: 0.81, creadaUtc: '2026-12-07T18:00:00Z', contexto: 'normal' });

    expect(ids).toEqual([9]);
  });
});
