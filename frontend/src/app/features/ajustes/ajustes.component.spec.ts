import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { TarifaApi } from '../../core/api/tarifa.api';
import { escribir, esperar } from '../../shared/pruebas';
import { AjustesComponent } from './ajustes.component';

describe('AjustesComponent (RF-20)', () => {
  it('ajustes guarda la tarifa y muestra errores junto al campo', async () => {
    const guardar = vi
      .fn()
      .mockRejectedValueOnce(new HttpErrorResponse({ status: 400, error: { errors: { precioKWh: ['El precio admite como máximo cuatro decimales.'] } } }))
      .mockResolvedValueOnce({ proveedor: 'CNFL', precioKWh: 110.5, fuente: 'Pliego ARESEP', fechaTarifa: '2026-10-01', actualizadoUtc: '2026-12-07T18:00:00Z' });
    TestBed.configureTestingModule({
      imports: [AjustesComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: DispositivosApi, useValue: { perfil: () => Promise.resolve({ usuarioId: 1, nombre: 'Ana', correo: 'ana@example.com', rol: 'UsuarioHogar', hogarId: 1 }) } },
        { provide: TarifaApi, useValue: { obtener: () => Promise.resolve(null), guardar } },
      ],
    });
    const f = TestBed.createComponent(AjustesComponent);
    f.detectChanges();
    await esperar();
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const boton = () => el.querySelector('[data-testid="guardar-tarifa"]') as HTMLButtonElement;
    const enviarTarifa = async () => {
      boton().click();
      await esperar();
      f.detectChanges();
    };

    // Vacía: se valida en la PWA sin llamar a la API.
    await enviarTarifa();
    expect(guardar).not.toHaveBeenCalled();
    expect(el.querySelector('#tarifa-proveedor-error')?.textContent).toContain('proveedor');

    escribir(f, '#tarifa-proveedor', 'CNFL');
    escribir(f, '#tarifa-precio', '110.5');
    escribir(f, '#tarifa-fuente', 'Pliego ARESEP');
    escribir(f, '#tarifa-fecha', '2026-10-01');
    await enviarTarifa();
    expect(el.querySelector('#tarifa-precio-error')?.textContent).toContain('cuatro decimales');
    expect(el.querySelector('#tarifa-precio')?.getAttribute('aria-invalid')).toBe('true');

    await enviarTarifa();
    expect(guardar).toHaveBeenLastCalledWith({ proveedor: 'CNFL', precioKWh: 110.5, fuente: 'Pliego ARESEP', fechaTarifa: '2026-10-01' });
    expect(el.querySelector('#tarifa-precio-error')).toBeNull();
    expect(el.querySelector('[data-testid="tarifa-guardada"]')?.textContent).toContain('Tarifa guardada');
  });

  it('da acceso a la simulación acelerada', async () => {
    TestBed.configureTestingModule({
      imports: [AjustesComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: DispositivosApi, useValue: { perfil: () => Promise.reject(new Error()) } },
        { provide: TarifaApi, useValue: { obtener: () => Promise.resolve(null), guardar: vi.fn() } },
      ],
    });
    const f = TestBed.createComponent(AjustesComponent);
    f.detectChanges();
    await esperar();
    f.detectChanges();

    expect((f.nativeElement as HTMLElement).querySelector('a[href="/simulation"]')).not.toBeNull();
  });

  it('la tarifa guardada que llega tarde no pisa lo que la persona ya escribió', async () => {
    let responder!: (t: unknown) => void;
    TestBed.configureTestingModule({
      imports: [AjustesComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: DispositivosApi, useValue: { perfil: () => Promise.reject(new Error()) } },
        { provide: TarifaApi, useValue: { obtener: () => new Promise((r) => (responder = r)), guardar: vi.fn() } },
      ],
    });
    const f = TestBed.createComponent(AjustesComponent);
    f.detectChanges();
    escribir(f, '#tarifa-proveedor', 'ICE');

    responder({ proveedor: 'CNFL', precioKWh: 110.5, fuente: 'Pliego', fechaTarifa: '2026-10-01', actualizadoUtc: '2026-12-07T18:00:00Z' });
    await esperar();
    f.detectChanges();

    expect((f.nativeElement.querySelector('#tarifa-proveedor') as HTMLInputElement).value).toBe('ICE');
  });
});
