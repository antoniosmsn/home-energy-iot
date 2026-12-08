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

describe('formatos de consumo', () => {
  it('fechaLocalCR usa UTC−6: las 03:00 UTC del 8 son el 7 local', async () => {
    const { fechaLocalCR } = await import('./formato-cr');
    expect(fechaLocalCR(Date.parse('2026-12-08T03:00:00Z'))).toBe('2026-12-07');
  });

  it('energía con hasta 3 decimales y porcentaje con 1', async () => {
    const { formatearEnergiaKWh, formatearPorcentaje } = await import('./formato-cr');
    expect(formatearEnergiaKWh(1.5504)).toBe('1,55 kWh');
    expect(formatearPorcentaje(62.5)).toBe('62,5 %');
  });

  it('una energía pequeña pero no nula no se muestra como 0 kWh', async () => {
    const { formatearEnergiaKWh } = await import('./formato-cr');
    expect(formatearEnergiaKWh(0.000412)).toBe('0,00041 kWh');
    expect(formatearEnergiaKWh(0)).toBe('0 kWh');
  });
});
