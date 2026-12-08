import { HttpErrorResponse } from '@angular/common/http';
import { leerProblema } from './problema';

describe('leerProblema', () => {
  it('toma el título y los errores por campo de un ValidationProblemDetails', () => {
    const e = new HttpErrorResponse({
      status: 400,
      error: { title: 'One or more validation errors occurred.', errors: { correo: ['El correo no es válido.'], 'perfil.potenciaBaseW': ['Fuera de rango.', 'Otro.'] } },
    });

    const p = leerProblema(e);

    expect(p.estado).toBe(400);
    expect(p.campos).toEqual({ correo: 'El correo no es válido.', 'perfil.potenciaBaseW': 'Fuera de rango.' });
  });

  it('usa title y detail de un ProblemDetails', () => {
    const p = leerProblema(new HttpErrorResponse({ status: 401, error: { title: 'Cuenta bloqueada temporalmente.', detail: 'Intente en 15 minutos.' } }));
    expect(p.titulo).toBe('Cuenta bloqueada temporalmente.');
    expect(p.detalle).toBe('Intente en 15 minutos.');
  });

  it('explica la falta de conexión cuando el estado es 0', () => {
    expect(leerProblema(new HttpErrorResponse({ status: 0 })).titulo).toBe('Sin conexión con el servidor. Revise su red e intente de nuevo.');
  });

  it('da un mensaje genérico ante un error desconocido', () => {
    expect(leerProblema(new Error('x')).titulo).toBe('Ocurrió un error inesperado. Intente de nuevo.');
  });
});
