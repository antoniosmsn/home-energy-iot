import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { enviar, escribir, esperar, marcar, texto } from '../../shared/pruebas';
import { RegistroComponent } from './registro.component';

describe('RegistroComponent', () => {
  let http: HttpTestingController;
  let navegar: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [RegistroComponent], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    navegar = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  });

  function llenar() {
    const f = TestBed.createComponent(RegistroComponent);
    f.detectChanges();
    escribir(f, '#nombre', 'Ana');
    escribir(f, '#correo', 'ana@example.com');
    escribir(f, '#contrasena', 'contraseña-larga-1');
    escribir(f, '#confirmacion', 'contraseña-larga-1');
    return f;
  }

  it('muestra el aviso de privacidad y no crea la cuenta sin aceptarlo (RF-30)', async () => {
    const f = llenar();
    expect(texto(f)).toContain('Aviso de privacidad');
    await enviar(f);

    http.expectNone('/api/v1/auth/register');
    expect(texto(f)).toContain('Debe aceptar el aviso de privacidad para crear la cuenta.');
  });

  it('exige 12 caracteres y que la confirmación coincida', async () => {
    const f = llenar();
    escribir(f, '#contrasena', 'corta');
    escribir(f, '#confirmacion', 'otra');
    marcar(f, '#privacidad');
    await enviar(f);

    http.expectNone('/api/v1/auth/register');
    expect(texto(f)).toContain('Use al menos 12 caracteres.');
    expect(texto(f)).toContain('Las contraseñas no coinciden.');
  });

  it('muestra el correo duplicado junto al campo de correo', async () => {
    const f = llenar();
    marcar(f, '#privacidad');
    await enviar(f);
    http.expectOne('/api/v1/auth/register').flush({ title: 'El correo ya está registrado.' }, { status: 409, statusText: 'Conflict' });
    await esperar();
    f.detectChanges();

    expect(f.nativeElement.querySelector('#correo-error')?.textContent).toContain('El correo ya está registrado.');
  });

  it('crea la cuenta, inicia sesión y lleva a agregar el primer equipo', async () => {
    const f = llenar();
    marcar(f, '#privacidad');
    await enviar(f);
    const reg = http.expectOne('/api/v1/auth/register');
    expect(reg.request.body).toEqual({ nombre: 'Ana', correo: 'ana@example.com', contrasena: 'contraseña-larga-1', aceptaPrivacidad: true });
    reg.flush({ usuarioId: 5, hogarId: 3 }, { status: 201, statusText: 'Created' });
    await esperar();
    http.expectOne('/api/v1/auth/login').flush({ accessToken: 't', expiresUtc: new Date(Date.now() + 900_000).toISOString(), rol: 'UsuarioHogar', hogarId: 3 });
    await esperar();

    expect(navegar).toHaveBeenCalledWith('/devices/new');
  });
});
