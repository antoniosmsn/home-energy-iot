import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { enviar, escribir, esperar, texto } from '../../shared/pruebas';
import { DispositivoFormComponent } from './dispositivo-form.component';

const tipos = [
  { tipoId: 1, nombre: 'Refrigeradora', potenciaBaseW: 150, variacionPct: 10, periodosUso: '00:00-24:00', limiteSugeridoKWh: 1.5, fuente: null, protegido: true, controlable: false },
  { tipoId: 9, nombre: 'Personalizado', potenciaBaseW: 0, variacionPct: 0, periodosUso: '', limiteSugeridoKWh: null, fuente: null, protegido: false, controlable: true },
];

describe('DispositivoFormComponent (alta)', () => {
  let http: HttpTestingController;
  let navegar: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [DispositivoFormComponent], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    navegar = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  });

  async function crear() {
    const f = TestBed.createComponent(DispositivoFormComponent);
    f.detectChanges();
    await esperar();
    http.expectOne('/api/v1/device-types').flush(tipos);
    await esperar();
    f.detectChanges();
    return f;
  }

  it('al elegir un tipo muestra los valores sugeridos', async () => {
    const f = await crear();
    escribir(f, '#tipo', '1');

    expect(texto(f)).toContain('Valores sugeridos');
    expect(texto(f)).toContain('150 W');
    expect(texto(f)).toContain('00:00-24:00');
  });

  it('guarda nombre, tipo y habitación con el perfil sugerido y vuelve a la lista', async () => {
    const f = await crear();
    escribir(f, '#nombre', 'Refri cocina');
    escribir(f, '#tipo', '1');
    escribir(f, '#habitacion', 'Cocina');
    await enviar(f);
    const req = http.expectOne({ method: 'POST', url: '/api/v1/devices' });
    expect(req.request.body).toEqual({ nombre: 'Refri cocina', tipoId: 1, habitacion: 'Cocina', perfil: null });
    req.flush({ dispositivoId: 4 }, { status: 201, statusText: 'Created' });
    await esperar();

    expect(navegar).toHaveBeenCalledWith('/devices');
  });

  it('un tipo sin perfil sugerido exige potencia y períodos de uso', async () => {
    const f = await crear();
    escribir(f, '#nombre', 'Bomba');
    escribir(f, '#tipo', '9');
    escribir(f, '#habitacion', 'Patio');
    await enviar(f);

    http.expectNone('/api/v1/devices');
    expect(texto(f)).toContain('Indique la potencia base.');
    expect(texto(f)).toContain('Indique al menos un período de uso.');
  });

  it('muestra los errores del servidor junto a cada campo', async () => {
    const f = await crear();
    escribir(f, '#nombre', 'Refri');
    escribir(f, '#tipo', '1');
    escribir(f, '#habitacion', 'Cocina');
    await enviar(f);
    http.expectOne('/api/v1/devices').flush({ title: 'Datos inválidos', errors: { habitacion: ['La habitación es demasiado larga.'] } }, { status: 400, statusText: 'Bad Request' });
    await esperar();
    f.detectChanges();

    expect(f.nativeElement.querySelector('#habitacion-error')?.textContent).toContain('La habitación es demasiado larga.');
  });
});

describe('DispositivoFormComponent (detalle)', () => {
  const detalle = (dispositivoId: number, nombre: string) => ({
    dispositivoId, nombre, tipoId: 1, tipo: 'Refrigeradora', habitacion: 'Cocina', controlRemotoHabilitado: false, protegido: true, controlable: false,
    estadoConfirmado: null, estadoSensor: 'activo', revision: 3, ultimaLecturaUtc: null,
    perfil: { potenciaBaseW: 150, variacionPct: 10, periodosUso: '00:00-24:00', escenario: 'normal' }, limite: null, apagadoAutomatico: false, bloqueadoPorLimite: false,
  });

  it('al pasar de un equipo a otro carga y edita el nuevo', async () => {
    const { RouterTestingHarness } = await import('@angular/router/testing');
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'devices/:id', component: DispositivoFormComponent }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);
    const harness = await RouterTestingHarness.create();

    const nav1 = harness.navigateByUrl('/devices/1');
    await esperar();
    http.expectOne('/api/v1/device-types').flush(tipos);
    http.expectOne('/api/v1/devices/1').flush(detalle(1, 'Refri'));
    await nav1;
    await esperar();

    const nav2 = harness.navigateByUrl('/devices/2');
    await esperar();
    http.match('/api/v1/device-types').forEach((r) => r.flush(tipos));
    http.expectOne('/api/v1/devices/2').flush(detalle(2, 'Congelador'));
    await nav2;
    await esperar();
    harness.detectChanges();

    expect((harness.routeNativeElement!.querySelector('#nombre') as HTMLInputElement).value).toBe('Congelador');
    (harness.routeNativeElement!.querySelector('button[type=submit]') as HTMLButtonElement).click();
    await esperar();
    expect(http.expectOne({ method: 'PUT', url: '/api/v1/devices/2' }).request.body.revision).toBe(3);
  });

  it('tras cambiar el escenario muestra «Pendiente» y pasa a «Activo» con el aviso del sensor de la revisión nueva', async () => {
    const { RouterTestingHarness } = await import('@angular/router/testing');
    const { ConsumoRealtimeService } = await import('../../core/realtime/consumo-realtime.service');
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'devices/:id', component: DispositivoFormComponent }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);
    const realtime = TestBed.inject(ConsumoRealtimeService);
    const harness = await RouterTestingHarness.create();
    const nav = harness.navigateByUrl('/devices/1');
    await esperar();
    http.expectOne('/api/v1/device-types').flush(tipos);
    http.expectOne('/api/v1/devices/1').flush(detalle(1, 'Refri'));
    await nav;
    await esperar();
    harness.detectChanges();
    const el = harness.routeNativeElement!;

    (el.querySelector('#escenario') as HTMLSelectElement).value = 'elevado';
    el.querySelector('#escenario')!.dispatchEvent(new Event('change'));
    harness.detectChanges();
    (el.querySelector('[data-testid="aplicar-escenario"]') as HTMLButtonElement).click();
    await esperar();
    http.expectOne({ method: 'PUT', url: '/api/v1/devices/1/profile' }).flush({ revision: 4 });
    await esperar();
    harness.detectChanges();
    expect(el.textContent).toContain('Pendiente');

    // Un aviso de la revisión anterior no cuenta como confirmación del cambio.
    realtime.recibirEstadoSensor({ dispositivoId: 1, estadoSensor: 'activo', revision: 3, contexto: 'normal', desdeUtc: new Date().toISOString() });
    harness.detectChanges();
    expect(el.textContent).toContain('Pendiente');

    realtime.recibirEstadoSensor({ dispositivoId: 1, estadoSensor: 'activo', revision: 4, contexto: 'normal', desdeUtc: new Date(Date.now() + 1000).toISOString() });
    harness.detectChanges();
    expect(el.textContent).not.toContain('Pendiente');
    expect(el.textContent).toContain('Activo');
  });

  it('el detalle incluye control, límite con el sugerido, horarios e historial de órdenes', async () => {
    const { RouterTestingHarness } = await import('@angular/router/testing');
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'devices/:id', component: DispositivoFormComponent }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);
    const harness = await RouterTestingHarness.create();
    const nav = harness.navigateByUrl('/devices/1');
    await esperar();
    http.expectOne('/api/v1/device-types').flush(tipos);
    http.expectOne('/api/v1/devices/1').flush(detalle(1, 'Refri'));
    await nav;
    await esperar();
    harness.detectChanges();
    const el = harness.routeNativeElement!;

    for (const id of ['control-titulo', 'limite-titulo', 'horarios-titulo', 'comandos-titulo']) expect(el.querySelector(`#${id}`)).not.toBeNull();
    expect(el.querySelector('#limite-titulo')!.closest('section')!.textContent).toContain('1,5 kWh');
  });
});
