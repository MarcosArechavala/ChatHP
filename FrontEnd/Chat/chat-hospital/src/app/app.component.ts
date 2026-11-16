import { Component, signal, computed } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ChatService } from './services/chat';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './app.component.html',
  styleUrl: './app.css'
})
export class AppComponent {
  servicios = [
    { codigo: 'GUARDIA', nombre: 'Guardia Pediátrica', icono: '🚑' },
    { codigo: 'LAB', nombre: 'Laboratorio Central', icono: '🔬' },
    { codigo: 'UCIP', nombre: 'Terapia Intensiva (UCIP)', icono: '🏥' },
    { codigo: 'FARM', nombre: 'Farmacia Interna', icono: '💊' }
  ];

  // Convertimos los estados a Signals para que Angular reaccione en 0ms sin tocar la pantalla
  miServicio = signal<string>('GUARDIA');
  servicioDestino = signal<string>('LAB');
  miUsuario = signal<string>('Dr. Gómez');
  
  textoMensaje = signal<string>('');
  esUrgente = signal<boolean>(false);
  conectado = signal<boolean>(false);

  // computed() recalcula la pantalla instantáneamente tanto al enviar como al recibir
  mensajesDeEstaCharla = computed(() => {
    const origen = this.miServicio();
    const destino = this.servicioDestino();
    
    return this.chatService.mensajes().filter(m => 
      (m.servicioOrigen === origen && m.servicioDestino === destino) ||
      (m.servicioOrigen === destino && m.servicioDestino === origen)
    );
  });

  constructor(public chatService: ChatService) {}

  conectarAlServicio() {
    const otro = this.servicios.find(s => s.codigo !== this.miServicio());
    if (otro) this.servicioDestino.set(otro.codigo);

    this.chatService.iniciarConexion(this.miServicio());
    this.conectado.set(true);
  }

  seleccionarDestino(codigo: string) {
    this.servicioDestino.set(codigo);
  }

  obtenerNombreServicio(codigo: string): string {
    return this.servicios.find(s => s.codigo === codigo)?.nombre || codigo;
  }

  enviar() {
    const texto = this.textoMensaje().trim();
    if (!texto) return;

    this.chatService.enviarMensaje(
      this.miServicio(),
      this.servicioDestino(),
      this.miUsuario(),
      texto,
      this.esUrgente()
    );

    // Al usar .set(), Angular limpia el input y redibuja la pantalla en el acto
    this.textoMensaje.set('');
    this.esUrgente.set(false);
  }
}