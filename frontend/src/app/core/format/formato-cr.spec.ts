import { formatearFechaCR, formatearPotenciaW } from './formato-cr';

describe('formato es-CR (sección XVI-H-3)', () => {
  it('formatearFechaCR muestra la hora de Costa Rica (UTC−6)', () => {
    expect(formatearFechaCR('2026-12-07T18:00:05Z')).toContain('12:00:05');
  });

  it('formatearFechaCR incluye la fecha local', () => {
    expect(formatearFechaCR('2026-12-08T03:00:00Z')).toContain('7/12/2026');
  });

  it('formatearPotenciaW sin decimales', () => {
    expect(formatearPotenciaW(482)).toBe('482 W');
  });

  it('formatearPotenciaW redondea a 2 decimales con el formato de es-CR', () => {
    const esperado = new Intl.NumberFormat('es-CR', { maximumFractionDigits: 2 }).format(1234.57);
    expect(formatearPotenciaW(1234.567)).toBe(`${esperado} W`);
    expect(formatearPotenciaW(1234.567)).toContain(',57');
  });
});
