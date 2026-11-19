import { Injectable, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import * as signalR from '@microsoft/signalr';

@Injectable({
  providedIn: 'root'
})
export class ChatService {
  private hubConnection!: signalR.HubConnection;
  private apiUrl = 'https://localhost:7112';
  
  public mensajes = signal<any[]>([]);
  // Señal para guardar tu nombre real de Windows
  public miIdentidadWindows = signal<string>('Cargando...'); 

  constructor(private http: HttpClient) { }

  public iniciarConexion(miServicio: string) {
    // 1. Pedimos permiso para notificaciones
    if ('Notification' in window && Notification.permission !== 'granted') {
      Notification.requestPermission();
    }

    // 2. Traemos tu usuario seguro de Windows
    this.http.get<{usuario: string}>(`${this.apiUrl}/api/mensajes/mi-identidad`, { withCredentials: true })
      .subscribe({
        next: (res) => {
          this.miIdentidadWindows.set(res.usuario);
          this.conectarSignalR(miServicio); // Solo nos conectamos si la autenticación funcionó
        },
        error: (err) => console.error('Error de Auth Windows:', err)
      });
  }

  private conectarSignalR(miServicio: string) {
    // Traemos el historial
    this.http.get<any[]>(`${this.apiUrl}/api/mensajes/${miServicio}`, { withCredentials: true })
      .subscribe({
        next: (historial) => this.mensajes.set(historial),
        error: (err) => console.error('Error cargando historial SQL:', err)
      });

    this.hubConnection = new signalR.HubConnectionBuilder()
      .withUrl(`${this.apiUrl}/chathub`, {
        skipNegotiation: true,
        transport: signalR.HttpTransportType.WebSockets,
        withCredentials: true // <- CLAVE para enviar la sesión de Windows por WebSockets
      })
      .withAutomaticReconnect()
      .build();

    this.hubConnection.on('RecibirMensaje', (mensaje) => {
      this.mensajes.update(listaActual => [...listaActual, mensaje]);
      
      // Si el mensaje no lo envié yo mismo
      if (mensaje.usuario !== this.miIdentidadWindows()) {
        this.reproducirPitido(mensaje.esUrgente);
        this.mostrarNotificacionWindows(mensaje);
      }
    });

    this.hubConnection.on('MensajeConfirmado', (datos) => {
      this.mensajes.update(listaActual => 
        listaActual.map(m => m.id === datos.id ? { ...m, ...datos } : m)
      );
    });

    this.hubConnection.start()
      .then(() => {
        this.hubConnection.invoke('UnirseAServicio', miServicio);
      })
      .catch(err => console.error('Error al conectar a SignalR: ', err));
  }

  // Agregamos 'usuarioDestino' al envío
  public enviarMensaje(origen: string, destino: string, usuarioDestino: string | null, texto: string, urgente: boolean) {
    this.hubConnection.invoke('EnviarMensaje', origen, destino, usuarioDestino, texto, urgente)
      .catch(err => console.error(err));
  }

  public confirmarRecepcion(idMensaje: number, origen: string, destino: string) {
    // Ya no pasamos el usuario desde Angular, el Hub usa el de Windows
    this.hubConnection.invoke('ConfirmarMensajeUrgente', idMensaje, origen, destino, this.miIdentidadWindows())
      .catch(err => console.error(err));
  }

  private mostrarNotificacionWindows(mensaje: any) {
    if ('Notification' in window && Notification.permission === 'granted') {
      const remitente = mensaje.usuarioDestino ? `Mensaje Privado de ${mensaje.usuario}` : `Canal ${mensaje.servicioOrigen} (${mensaje.usuario})`;
      const titulo = mensaje.esUrgente ? `🚨 URGENTE: ${remitente}` : `💬 ${remitente}`;

      const notif = new Notification(titulo, {
        body: mensaje.texto,
        requireInteraction: mensaje.esUrgente
      });

      notif.onclick = () => { window.focus(); notif.close(); };
    }
  }

  private reproducirPitido(esUrgente: boolean) {
    try {
      const ctx = new AudioContext();
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.connect(gain); gain.connect(ctx.destination);
      osc.type = esUrgente ? 'sawtooth' : 'sine';
      osc.frequency.value = esUrgente ? 880 : 520;
      gain.gain.value = 0.1;
      osc.start(); setTimeout(() => osc.stop(), esUrgente ? 400 : 120);
    } catch {}
  }
}