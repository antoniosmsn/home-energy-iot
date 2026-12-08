import { ChangeDetectionStrategy, Component, OnInit, computed, inject } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { formatearFechaCR, formatearPotenciaW } from '../../core/format/formato-cr';
import { ConsumoRealtimeService } from '../../core/realtime/consumo-realtime.service';

/** Pantalla de inicio de la fase 0: potencia actual del dispositivo demo en tiempo real (RF-15 parcial). */
@Component({
  selector: 'app-inicio',
  imports: [MatCardModule, MatIconModule],
  templateUrl: './inicio.component.html',
  styleUrl: './inicio.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InicioComponent implements OnInit {
  private readonly realtime = inject(ConsumoRealtimeService);

  protected readonly estado = this.realtime.estado;
  protected readonly tarjetas = computed(() =>
    this.realtime.lecturas().map((l) => ({
      dispositivoId: l.dispositivoId,
      potencia: formatearPotenciaW(l.potenciaW),
      actualizado: formatearFechaCR(l.actualizadoUtc),
    })),
  );
  protected readonly textoEstado = computed(() => {
    switch (this.estado()) {
      case 'conectado':
        return 'En línea';
      case 'conectando':
        return 'Conectando…';
      default:
        return 'Sin conexión';
    }
  });

  ngOnInit(): void {
    void this.realtime.start();
  }
}
