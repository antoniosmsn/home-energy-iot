import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { DispositivosApi } from '../../core/api/dispositivos.api';
import { Dispositivo } from '../../core/api/modelos';
import { ConectividadService } from '../../core/offline/conectividad.service';
import { esperar, escribir, texto } from '../../shared/pruebas';
import { EscenarioComponent } from './escenario.component';

const equipo = {
  dispositivoId: 4,
  revision: 7,
  perfil: { potenciaBaseW: 150, variacionPct: 10, periodosUso: '00:00-24:00', escenario: 'normal' },
} as Dispositivo;

describe('EscenarioComponent (RF-07, RF-32)', () => {
  let actualizarPerfil: ReturnType<typeof vi.fn>;
  const enLinea = signal(true);

  async function render() {
    const f = TestBed.createComponent(EscenarioComponent);
    f.componentRef.setInput('equipo', equipo);
    f.detectChanges();
    await f.whenStable();
    return f;
  }

  beforeEach(() => {
    enLinea.set(true);
    actualizarPerfil = vi.fn(() => Promise.resolve({ ...equipo.perfil, escenario: 'desconectado', revision: 8 }));
    TestBed.configureTestingModule({
      imports: [EscenarioComponent],
      providers: [{ provide: DispositivosApi, useValue: { actualizarPerfil } }, { provide: ConectividadService, useValue: { enLinea } }],
    });
  });

  it('aplica el escenario con el perfil y la revisión vigentes y avisa que el sensor queda pendiente', async () => {
    const f = await render();
    escribir(f, '#escenario', 'desconectado');

    (f.nativeElement.querySelector('[data-testid="aplicar-escenario"]') as HTMLButtonElement).click();
    await esperar();
    f.detectChanges();

    expect(actualizarPerfil).toHaveBeenCalledWith(4, { potenciaBaseW: 150, variacionPct: 10, periodosUso: '00:00-24:00', escenario: 'desconectado', revision: 7 });
    expect(texto(f)).toContain('pendiente hasta que el simulador');
  });

  it('sin conexión no permite cambiarlo', async () => {
    enLinea.set(false);
    const f = await render();
    expect((f.nativeElement.querySelector('[data-testid="aplicar-escenario"]') as HTMLButtonElement).disabled).toBe(true);
  });
});
