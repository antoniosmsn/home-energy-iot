import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { vi } from 'vitest';
import { alerta } from '../../features/alertas/alertas.prueba';
import { Alerta, AlertaCreada, AlertasApi } from '../api/alertas.api';
import { ConsumoRealtimeService } from '../realtime/consumo-realtime.service';
import { AlertasService } from './alertas.service';

describe('AlertasService (RF-19)', () => {
  function servicio(listar: () => Promise<Alerta[]>) {
    const sincronizado = new Subject<void>();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        { provide: AlertasApi, useValue: { listar: vi.fn(listar), marcarLeida: () => Promise.resolve() } },
        { provide: ConsumoRealtimeService, useValue: { alertasCreadas$: new Subject<AlertaCreada>(), sincronizado$: sincronizado } },
      ],
    });
    return { s: TestBed.inject(AlertasService), sincronizado, api: TestBed.inject(AlertasApi) };
  }

  it('recarga el historial cada vez que el hub se pone al día (alertas perdidas sin conexión)', async () => {
    let respuesta = [alerta(1, false)];
    const { s, sincronizado } = servicio(() => Promise.resolve(respuesta));
    s.iniciar();
    await Promise.resolve();
    expect(s.noLeidas()).toBe(1);

    respuesta = [alerta(1, false), alerta(2, false)];
    sincronizado.next();
    await new Promise((r) => setTimeout(r, 0));

    expect(s.noLeidas()).toBe(2);
  });

  it('una carga que responde tarde no vuelve a marcar como no leída una alerta leída', async () => {
    let responder!: (a: Alerta[]) => void;
    const { s } = servicio(() => new Promise((r) => (responder = r)));
    const carga = s.cargar();
    s['porId'].set(new Map([[1, alerta(1, false)]]));
    await s.marcarLeida(1);

    responder([alerta(1, false)]);
    await carga;

    expect(s.noLeidas()).toBe(0);
    expect(s.lista()[0].leida).toBe(true);
  });
});
