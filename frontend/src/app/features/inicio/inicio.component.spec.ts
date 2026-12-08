import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { ConsumoActualizado, ConsumoRealtimeService, EstadoConexion } from '../../core/realtime/consumo-realtime.service';
import { RELOJ } from '../../shared/reloj';
import { InicioComponent } from './inicio.component';

const AHORA = Date.parse('2026-12-07T18:00:10Z');

class FakeRealtime {
  readonly estado = signal<EstadoConexion>('conectado');
  readonly eventos = signal<ConsumoActualizado[]>([]);
  readonly lecturas = computed(() => this.eventos());
  start = () => Promise.resolve();
}

const equipo = (dispositivoId: number, nombre: string, habitacion = 'Cocina') => ({ dispositivoId, nombre, habitacion, tipo: 'Refrigeradora' }) as Dispositivo;
const lectura = (dispositivoId: number, potenciaW: number, actualizadoUtc = '2026-12-07T18:00:05Z') => ({ dispositivoId, potenciaW, actualizadoUtc, contexto: 'normal' });

describe('InicioComponent', () => {
  let rt: FakeRealtime;
  let equipos: Dispositivo[] | Error;

  async function render(): Promise<HTMLElement> {
    const f = TestBed.createComponent(InicioComponent);
    await f.whenStable();
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    rt = new FakeRealtime();
    equipos = [equipo(1, 'Refri cocina'), equipo(2, 'Televisor', 'Sala')];
    TestBed.configureTestingModule({
      imports: [InicioComponent],
      providers: [
        provideRouter([]),
        { provide: ConsumoRealtimeService, useValue: rt },
        { provide: DispositivosApi, useValue: { listar: () => (equipos instanceof Error ? Promise.reject(equipos) : Promise.resolve(equipos)) } },
        { provide: RELOJ, useValue: () => AHORA },
      ],
    });
  });

  it('rotula los datos como simulados y muestra "Sin lecturas" en lugar de 0 W', async () => {
    const el = await render();
    expect(el.querySelector('h1')?.textContent).toContain('Mi hogar');
    expect(el.textContent).toContain('Datos simulados');
    expect(el.querySelector('[data-testid="sin-lecturas"]')).not.toBeNull();
    expect(el.textContent).not.toContain('0 W');
  });

  it('muestra la potencia de cada equipo con su nombre y la suma del hogar', async () => {
    rt.eventos.set([lectura(1, 100), lectura(2, 75.5)]);
    const el = await render();

    expect(el.querySelector('[data-testid="potencia-dispositivo-1"]')?.textContent?.trim()).toBe('100 W');
    expect(el.querySelector('[data-testid="potencia-total"]')?.textContent?.replace(/\s+/g, ' ').trim()).toBe('175,5 W');
    expect(el.textContent).toContain('Refri cocina');
    expect(el.textContent).toContain('Última lectura');
    expect(el.textContent).toContain('2 de 2 equipos con lectura');
  });

  it('marca como desactualizada una lectura de hace más de 15 s y no la suma', async () => {
    rt.eventos.set([lectura(1, 100), lectura(2, 75, '2026-12-07T17:59:40Z')]);
    const el = await render();

    expect(el.querySelector('[data-testid="estado-lectura-2"]')?.textContent).toContain('Desactualizada');
    expect(el.querySelector('[data-testid="potencia-total"]')?.textContent?.trim()).toBe('100 W');
  });

  it('dice "Sin conexión" con texto cuando se pierde el tiempo real', async () => {
    rt.estado.set('desconectado');
    const el = await render();
    expect(el.querySelector('[data-testid="estado-conexion"]')?.textContent).toContain('Sin conexión');
  });

  it('sin equipos invita a agregar el primero', async () => {
    equipos = [];
    const el = await render();
    expect(el.textContent).toContain('Aún no registra equipos');
    expect(el.querySelector('a[href="/devices/new"]')).not.toBeNull();
  });

  it('tras recargar, un equipo con lectura guardada espera la siguiente muestra sin mostrar 0 W', async () => {
    equipos = [{ ...equipo(1, 'Refri cocina'), ultimaLecturaUtc: '2026-12-07T18:00:05Z' }];
    const el = await render();
    expect(el.textContent).toContain('Esperando lectura');
    expect(el.textContent).toContain('12:00:05');
    expect(el.textContent).not.toContain('0 W');
  });

  it('no muestra ni suma lecturas de un equipo que ya no está en la lista (eliminado)', async () => {
    rt.eventos.set([lectura(1, 100), lectura(9, 500)]);
    const el = await render();
    expect(el.textContent).not.toContain('Dispositivo 9');
    expect(el.querySelector('[data-testid="potencia-total"]')?.textContent?.trim()).toBe('100 W');
  });

  it('si la lista no carga, muestra igual las lecturas que llegan', async () => {
    equipos = new Error('sin red');
    rt.eventos.set([lectura(1, 482)]);
    const el = await render();
    expect(el.querySelector('[data-testid="potencia-dispositivo-1"]')?.textContent?.trim()).toBe('482 W');
    expect(el.textContent).toContain('Dispositivo 1');
  });
});
