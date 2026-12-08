import { Injectable, inject } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';

/** Título del documento: "<página> · Consumo eléctrico del hogar". */
@Injectable({ providedIn: 'root' })
export class TituloEstrategia extends TitleStrategy {
  private readonly title = inject(Title);

  override updateTitle(snapshot: RouterStateSnapshot): void {
    const pagina = this.buildTitle(snapshot);
    this.title.setTitle(pagina ? `${pagina} · Consumo eléctrico del hogar` : 'Consumo eléctrico del hogar');
  }
}
