import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { vi } from 'vitest';
import { enviar, escribir, esperar, texto } from '../../shared/pruebas';
import { LoginComponent } from './login.component';
import { signal } from '@angular/core';
import { ModoGuardadoService } from '../../core/offline/modo-guardado.service';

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

  it('sin red y con una copia guardada ofrece «Ver información guardada (solo lectura)»; si no, no la ofrece', async () => {
    const disponible = signal(false);
    const entrar = vi.fn(() => Promise.resolve());
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [LoginComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ModoGuardadoService, useValue: { disponible, entrar } }],
    });
    const f = crear();
    const boton = () => f.nativeElement.querySelector('[data-testid="ver-guardada"]') as HTMLButtonElement | null;
    expect(boton()).toBeNull();

    disponible.set(true);
    f.detectChanges();
    expect(boton()?.textContent).toContain('Ver información guardada (solo lectura)');
    boton()!.click();
    expect(entrar).toHaveBeenCalled();
  });

  it('el aviso sigue al parámetro motivo aunque el componente se reutilice en la misma ruta', async () => {
    const motivo = new BehaviorSubject(convertToParamMap({}));
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [LoginComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { queryParamMap: motivo } }],
    });
    const f = crear();
    expect(texto(f)).not.toContain('Su sesión terminó');

    motivo.next(convertToParamMap({ motivo: 'sesion' }));
    f.detectChanges();
    expect(texto(f)).toContain('Su sesión terminó');
  });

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
