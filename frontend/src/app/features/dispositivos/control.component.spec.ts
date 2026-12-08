import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { vi } from 'vitest';
import { ComandosApi } from '../../core/api/comandos.api';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { ComandoCambiado, ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';
import { esperar } from '../../shared/pruebas';
import { ControlComponent } from './control.component';
import { equipo } from './equipo.prueba';

describe('ControlComponent (RF-24, RF-25)', () => {
  let comandos: Subject<ComandoCambiado>;
  let solicitar: ReturnType<typeof vi.fn>;
  let emitidos: Dispositivo[];

  async function render(e: Dispositivo): Promise<ComponentFixture<ControlComponent>> {
    comandos = new Subject();
    solicitar = vi.fn((_: number, c: { accion: string }) =>
      Promise.resolve({ comandoId: `c${solicitar.mock.calls.length}`, estado: 'pendiente', origen: 'manual', accion: c.accion, enviadoUtc: '2026-12-07T18:00:00Z' }),
    );
    emitidos = [];
    TestBed.configureTestingModule({
      imports: [ControlComponent],
      providers: [
        provideHttpClient(),
        { provide: ComandosApi, useValue: { solicitar } },
        { provide: DispositivosApi, useValue: { guardarControl: vi.fn() } },
        { provide: ConsumoRealtimeService, useValue: { comandos$: comandos, comandos: signal(new Map()) } },
      ],
    });
    const f = TestBed.createComponent(ControlComponent);
    f.componentRef.setInput('equipo', e);
    f.componentInstance.actualizado.subscribe((d) => {
      emitidos.push(d);
      f.componentRef.setInput('equipo', d);
    });
    f.detectChanges();
    await esperar();
    f.detectChanges();
    return f;
  }

  const el = (f: ComponentFixture<unknown>) => f.nativeElement as HTMLElement;
  const t = (f: ComponentFixture<unknown>, id: string) => el(f).querySelector(`[data-testid="${id}"]`)?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  const boton = (f: ComponentFixture<unknown>, id: string) => el(f).querySelector(`[data-testid="${id}"]`) as HTMLButtonElement;
  async function clic(f: ComponentFixture<unknown>, id: string) {
    boton(f, id).click();
    await esperar();
    f.detectChanges();
  }
  const aviso = (comandoId: string, estado: string, estadoConfirmado: boolean | null, extra: Partial<ComandoCambiado> = {}): ComandoCambiado => ({
    comandoId, dispositivoId: 7, accion: 'encender', origen: 'manual', estado, estadoConfirmado, bloqueadoPorLimite: false, contexto: 'normal', ...extra,
  });

  it('el encendido queda pendiente hasta el acuse', async () => {
    const f = await render(equipo());
    expect(t(f, 'estado-equipo')).toContain('Apagado');

    await clic(f, 'encender');
    expect(solicitar).toHaveBeenCalledWith(7, expect.objectContaining({ accion: 'encender', confirmarDesbloqueo: false }));
    expect(t(f, 'estado-comando')).toContain('Pendiente');
    expect(boton(f, 'encender').disabled).toBe(true);
    expect(boton(f, 'apagar').disabled).toBe(true);

    comandos.next(aviso('c1', 'confirmado', true));
    f.detectChanges();

    expect(t(f, 'estado-equipo')).toContain('Encendido');
    expect(t(f, 'estado-comando')).not.toContain('Pendiente');
    expect(emitidos.at(-1)?.estadoConfirmado).toBe(true);
    expect(boton(f, 'apagar').disabled).toBe(false);
  });

  it('sin respuesta conserva el estado y lo informa; cada intento lleva un requestId nuevo', async () => {
    const f = await render(equipo());
    await clic(f, 'encender');

    comandos.next(aviso('c1', 'sin_respuesta', null));
    f.detectChanges();

    expect(t(f, 'estado-equipo')).toContain('Apagado');
    expect(t(f, 'estado-comando')).toContain('no respondió');
    await clic(f, 'encender');
    const [a, b] = solicitar.mock.calls.map((c) => (c[1] as { requestId: string }).requestId);
    expect(a).toBeTruthy();
    expect(a).not.toBe(b);
  });

  it('un rechazo del equipo se informa', async () => {
    const f = await render(equipo());
    await clic(f, 'encender');

    comandos.next(aviso('c1', 'rechazado', null));
    f.detectChanges();

    expect(t(f, 'estado-comando')).toContain('rechazó');
  });

  it('equipo bloqueado pide confirmación antes de encender', async () => {
    const f = await render(equipo({ bloqueadoPorLimite: true }));
    expect(t(f, 'bloqueado')).toContain('límite');

    await clic(f, 'encender');
    expect(solicitar).not.toHaveBeenCalled();
    expect(el(f).querySelector('[role="alertdialog"]')?.textContent).toContain('límite');

    await clic(f, 'confirmar-desbloqueo');
    expect(solicitar).toHaveBeenCalledWith(7, expect.objectContaining({ accion: 'encender', confirmarDesbloqueo: true }));
    expect(el(f).querySelector('[role="alertdialog"]')).toBeNull();
  });

  it('protegido explica por qué no hay apagado automático', async () => {
    const f = await render(equipo({ protegido: true }));

    expect((el(f).querySelector('#apagado-automatico') as HTMLInputElement).disabled).toBe(true);
    expect(t(f, 'ayuda-apagado-automatico')).toContain('protegido');
  });

  it('sin control remoto no ofrece encender ni apagar', async () => {
    const f = await render(equipo({ controlRemotoHabilitado: false }));

    expect(boton(f, 'encender')).toBeNull();
    expect(t(f, 'sin-control')).toContain('control remoto');
  });

  it('si el aviso del hub no llega, consulta el comando y deja de esperar', async () => {
    const f = await render(equipo());
    const obtener = vi.fn(() => Promise.resolve({ comandoId: 'c1', estado: 'sin_respuesta', estadoConfirmado: null, dispositivoId: 7, accion: 'encender', origen: 'manual' }));
    (TestBed.inject(ComandosApi) as unknown as { obtener: unknown }).obtener = obtener;
    (f.componentInstance as unknown as { verificacionMs: number }).verificacionMs = 0;

    await clic(f, 'encender');
    await esperar();
    await esperar();
    f.detectChanges();

    expect(obtener).toHaveBeenCalledWith('c1');
    expect(t(f, 'estado-comando')).toContain('no respondió');
    expect(boton(f, 'encender').disabled).toBe(false);
  });

  it('si el hub no avisa, la consulta toma el estado y el bloqueo del equipo, no los de la orden', async () => {
    const f = await render(equipo({ estadoConfirmado: false, bloqueadoPorLimite: true }));
    (TestBed.inject(ComandosApi) as unknown as { obtener: unknown }).obtener = vi.fn(() =>
      Promise.resolve({ comandoId: 'c1', estado: 'confirmado', estadoConfirmado: true, dispositivoId: 7, accion: 'encender', origen: 'manual' }));
    // Entre el acuse y la consulta, el equipo ya cambió (p. ej. lo apagó el límite otra vez): manda el equipo.
    const obtenerEquipo = vi.fn(() => Promise.resolve(equipo({ estadoConfirmado: true, bloqueadoPorLimite: false })));
    (TestBed.inject(DispositivosApi) as unknown as { obtener: unknown }).obtener = obtenerEquipo;
    (f.componentInstance as unknown as { verificacionMs: number }).verificacionMs = 0;

    await clic(f, 'encender');
    await clic(f, 'confirmar-desbloqueo');
    for (let i = 0; i < 4; i++) await esperar();
    f.detectChanges();

    expect(obtenerEquipo).toHaveBeenCalledWith(7);
    expect(t(f, 'estado-equipo')).toContain('Encendido');
    expect(el(f).querySelector('[data-testid="bloqueado"]')).toBeNull();
    expect(t(f, 'estado-comando')).toContain('encendió');
  });

  it('un aviso del hub que llega mientras se consulta el equipo no lo pisa la respuesta más vieja', async () => {
    const f = await render(equipo({ estadoConfirmado: false }));
    (TestBed.inject(ComandosApi) as unknown as { obtener: unknown }).obtener = vi.fn(() =>
      Promise.resolve({ comandoId: 'c1', estado: 'confirmado', estadoConfirmado: true, dispositivoId: 7, accion: 'encender', origen: 'manual' }));
    let responder!: (d: Dispositivo) => void;
    (TestBed.inject(DispositivosApi) as unknown as { obtener: unknown }).obtener = () => new Promise((r) => (responder = r));
    (f.componentInstance as unknown as { verificacionMs: number }).verificacionMs = 0;

    await clic(f, 'encender');
    for (let i = 0; i < 3; i++) await esperar();
    // Mientras tanto un horario apaga el equipo y el hub lo avisa; después llega la consulta con el estado anterior.
    comandos.next(aviso('c9', 'confirmado', false, { accion: 'apagar', origen: 'horario' }));
    responder(equipo({ estadoConfirmado: true }));
    for (let i = 0; i < 3; i++) await esperar();
    f.detectChanges();

    expect(t(f, 'estado-equipo')).toContain('Apagado');
    expect(t(f, 'estado-comando')).toContain('encendió');
  });

  it('si el servidor dice que el equipo está bloqueado, pide la confirmación aunque la vista no lo supiera', async () => {
    // El aviso del apagado por límite se perdió (hub reconectando): la vista cree que el equipo no está bloqueado.
    const f = await render(equipo({ estadoConfirmado: false, bloqueadoPorLimite: false }));
    solicitar.mockImplementationOnce(() => Promise.reject(new HttpErrorResponse({
      status: 409, error: { type: 'https://home-energy.local/problems/requiere-confirmacion', title: 'El equipo está bloqueado por superar su límite diario: confirme el desbloqueo para encenderlo.' },
    })));

    await clic(f, 'encender');
    await esperar();
    f.detectChanges();

    expect(el(f).querySelector('[role="alertdialog"]')).not.toBeNull();
    expect(el(f).querySelector('[data-testid="bloqueado"]')).not.toBeNull();
    await clic(f, 'confirmar-desbloqueo');
    expect(solicitar).toHaveBeenLastCalledWith(7, expect.objectContaining({ accion: 'encender', confirmarDesbloqueo: true }));
  });

  it('un confirmado tardío reemplaza el aviso de sin respuesta', async () => {
    const f = await render(equipo());
    await clic(f, 'encender');
    comandos.next(aviso('c1', 'sin_respuesta', null));
    comandos.next(aviso('c1', 'confirmado', true));
    f.detectChanges();

    expect(t(f, 'estado-equipo')).toContain('Encendido');
    expect(t(f, 'estado-comando')).not.toContain('no respondió');
    expect(t(f, 'estado-comando')).toContain('encendió');
  });

  it('la respuesta de guardar el control no repone un estado del equipo más viejo', async () => {
    const f = await render(equipo());
    let responder!: (d: Dispositivo) => void;
    (TestBed.inject(DispositivosApi) as unknown as { guardarControl: unknown }).guardarControl = () => new Promise((r) => (responder = r));

    (el(f).querySelector('#apagado-automatico') as HTMLInputElement).click();
    comandos.next(aviso('cx', 'confirmado', true, { origen: 'horario' }));
    f.detectChanges();
    responder(equipo({ apagadoAutomatico: true, estadoConfirmado: false }));
    await esperar();
    f.detectChanges();

    expect(emitidos.at(-1)).toMatchObject({ apagadoAutomatico: true, estadoConfirmado: true });
    expect(t(f, 'estado-equipo')).toContain('Encendido');
  });
});
