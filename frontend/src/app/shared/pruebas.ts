import { ComponentFixture } from '@angular/core/testing';

/** Escribe en un control como lo haría la persona usuaria. */
export function escribir(fixture: ComponentFixture<unknown>, selector: string, valor: string): void {
  const el = fixture.nativeElement.querySelector(selector) as HTMLInputElement | HTMLSelectElement;
  if (!el) throw new Error(`No existe ${selector}`);
  el.value = valor;
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input'));
  fixture.detectChanges();
}

export function marcar(fixture: ComponentFixture<unknown>, selector: string): void {
  (fixture.nativeElement.querySelector(selector) as HTMLInputElement).click();
  fixture.detectChanges();
}

export async function enviar(fixture: ComponentFixture<unknown>): Promise<void> {
  (fixture.nativeElement.querySelector('button[type=submit]') as HTMLButtonElement).click();
  fixture.detectChanges();
  await fixture.whenStable();
}

export const texto = (fixture: ComponentFixture<unknown>) => (fixture.nativeElement as HTMLElement).textContent ?? '';

export const esperar = () => new Promise((r) => setTimeout(r, 0));
