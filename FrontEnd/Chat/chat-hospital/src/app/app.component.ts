import { Component, signal, computed, effect, ElementRef, ViewChild } from '@angular/core';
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
  @ViewChild('contenedorMensajes') private contenedorMensajes!: ElementRef;

  servicios = [
    { codigo: 'GUARDIA', nombre: 'Guardia Pediátrica', icono: '🚑' },
    { codigo: 'LAB', nombre: 'Laboratorio Central', icono: '🔬' },
    { codigo: 'UCIP', nombre: 'Terapia Intensiva (UCIP)', icono: '🏥' },
    { codigo: 'FARM', nombre: 'Farmacia Interna', icono: '💊' }
  ];

  miServicio = signal<string>('GUARDIA');
  conectado = signal<boolean>(false);
  
  // Estado para saber con quién hablamos ahora
  tipoDestino = signal<'SERVICIO' | 'PRIVADO'>('SERVICIO');
  servicioDestino = signal<string>('LAB');
  usuarioDestinoPrivado = signal<string>('');

  textoMensaje = signal<string>('');
  esUrgente = signal<boolean>(false);
  nuevoContactoPrivado = signal<string>('');

  // Lista de colegas con los que tengo chats privados activos
  contactosPrivados = computed(() => {
    const miUsuario = this.chatService.miIdentidadWindows();
    const mensajes = this.chatService.mensajes();
    const contactos = new Set<string>();

    mensajes.forEach(m => {
      if (m.usuarioDestino) {
        if (m.usuario === miUsuario) contactos.add(m.usuarioDestino);
        if (m.usuarioDestino === miUsuario) contactos.add(m.usuario);
      }
    });
    return Array.from(contactos);
  });

  mensajesDeEstaCharla = computed(() => {
    const origen = this.miServicio();
    const miUser = this.chatService.miIdentidadWindows();

    if (this.tipoDestino() === 'SERVICIO') {
      const dest = this.servicioDestino();
      return this.chatService.mensajes().filter(m => 
        !m.usuarioDestino && // Solo mensajes públicos de servicio
        ((m.servicioOrigen === origen && m.servicioDestino === dest) ||
         (m.servicioOrigen === dest && m.servicioDestino === origen))
      );
    } else {
      // Filtro para chat PRIVADO
      const colega = this.usuarioDestinoPrivado();
      return this.chatService.mensajes().filter(m => 
        m.usuarioDestino && 
        ((m.usuario === miUser && m.usuarioDestino === colega) ||
         (m.usuario === colega && m.usuarioDestino === miUser))
      );
    }
  });

  constructor(public chatService: ChatService) {
    effect(() => {
      const msgs = this.mensajesDeEstaCharla();
      if (msgs.length > 0) {
        setTimeout(() => this.scrollHaciaAbajo(), 50);
      }
    });
  }

  conectarAlServicio() {
    this.chatService.iniciarConexion(this.miServicio());
    this.conectado.set(true);
  }

  seleccionarServicio(codigo: string) {
    this.tipoDestino.set('SERVICIO');
    this.servicioDestino.set(codigo);
  }

  seleccionarPrivado(usuarioColega: string) {
    this.tipoDestino.set('PRIVADO');
    this.usuarioDestinoPrivado.set(usuarioColega);
  }

  iniciarNuevoChatPrivado() {
    const nuevo = this.nuevoContactoPrivado().trim();
    if (nuevo) {
      this.seleccionarPrivado(nuevo);
      this.nuevoContactoPrivado.set('');
    }
  }

  obtenerNombreServicio(codigo: string): string {
    return this.servicios.find(s => s.codigo === codigo)?.nombre || codigo;
  }

  enviar() {
    const texto = this.textoMensaje().trim();
    if (!texto) return;

    const destPrivado = this.tipoDestino() === 'PRIVADO' ? this.usuarioDestinoPrivado() : null;

    this.chatService.enviarMensaje(
      this.miServicio(),
      this.servicioDestino(),
      destPrivado,
      texto,
      this.esUrgente()
    );

    this.textoMensaje.set('');
    this.esUrgente.set(false);
  }

  confirmarUrgencia(mensaje: any) {
    this.chatService.confirmarRecepcion(mensaje.id, mensaje.servicioOrigen, mensaje.servicioDestino);
  }

  private scrollHaciaAbajo() {
    if (this.contenedorMensajes) {
      const el = this.contenedorMensajes.nativeElement;
      el.scrollTop = el.scrollHeight;
    }
  }
}