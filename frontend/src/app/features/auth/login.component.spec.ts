import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { enviar, escribir, esperar, texto } from '../../shared/pruebas';
import { LoginComponent } from './login.component';

describe('LoginComponent', () => {
  let http: HttpTestingController;
  let navegar: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [LoginComponent], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    navegar = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  });

  function crear() {
    const f = TestBed.createComponent(LoginComponent);
    f.detectChanges();
    return f;
  }

  it('valida los campos antes de enviar y muestra el error junto al campo', async () => {
    const f = crear();
    await enviar(f);

    http.expectNone('/api/v1/auth/login');
    expect(texto(f)).toContain('Ingrese su correo.');
    expect(f.nativeElement.querySelector('#correo').getAttribute('aria-invalid')).toBe('true');
  });

  it('muestra el mensaje del servidor y conserva el correo escrito', async () => {
    const f = crear();
    escribir(f, '#correo', 'ana@example.com');
    escribir(f, '#contrasena', 'equivocada-123');
    await enviar(f);
    http.expectOne('/api/v1/auth/login').flush(
      { title: 'Cuenta bloqueada temporalmente.', detail: 'Intente de nuevo en 15 minutos.' },
      { status: 401, statusText: 'Unauthorized' },
    );
    await esperar();
    f.detectChanges();

    expect(f.nativeElement.querySelector('[role=alert]')?.textContent).toContain('Cuenta bloqueada temporalmente.');
    expect(texto(f)).toContain('Intente de nuevo en 15 minutos.');
    expect(f.nativeElement.querySelector('#correo').value).toBe('ana@example.com');
  });

  it.each([
    ['UsuarioHogar', '/home'],
    ['Administrador', '/admin/users'],
  ])('al entrar como %s va a %s', async (rol, destino) => {
    const f = crear();
    escribir(f, '#correo', 'ana@example.com');
    escribir(f, '#contrasena', 'contraseña-larga-1');
    await enviar(f);
    http.expectOne('/api/v1/auth/login').flush({ accessToken: 't', expiresUtc: new Date(Date.now() + 900_000).toISOString(), rol, hogarId: 1 });
    await esperar();

    expect(navegar).toHaveBeenCalledWith(destino);
  });
});
