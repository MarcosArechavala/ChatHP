import { Injectable, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import * as signalR from '@microsoft/signalr';

@Injectable({
  providedIn: 'root'
})
export class ChatService {
  private hubConnection!: signalR.HubConnection;
  private apiUrl = 'https://localhost:7112'; // Tu puerto .NET
  
  public mensajes = signal<any[]>([]);

  constructor(private http: HttpClient) { }

  public iniciarConexion(miServicio: string) {
    // 1. Primero cargamos el historial guardado en SQL Server
    this.http.get<any[]>(`${this.apiUrl}/api/mensajes/${miServicio}`)
      .subscribe({
        next: (historial) => this.mensajes.set(historial),
        error: (err) => console.error('Error cargando historial SQL:', err)
      });

    // 2. Luego abrimos la conexión en tiempo real con SignalR
    this.hubConnection = new signalR.HubConnectionBuilder()
      .withUrl(`${this.apiUrl}/chathub`, {
        skipNegotiation: true,
        transport: signalR.HttpTransportType.WebSockets
      })
      .withAutomaticReconnect()
      .build();

    this.hubConnection.on('RecibirMensaje', (mensaje) => {
      this.mensajes.update(listaActual => [...listaActual, mensaje]);
      
      if (mensaje.esUrgente) {
        this.dispararAlertaSonora();
      }
    });

    this.hubConnection.start()
      .then(() => {
        console.log('⚡ Conectado por WebSockets puros');
        this.hubConnection.invoke('UnirseAServicio', miServicio);
      })
      .catch(err => console.error('Error al conectar a SignalR: ', err));
  }

  public enviarMensaje(origen: string, destino: string, usuario: string, texto: string, urgente: boolean) {
    this.hubConnection.invoke('EnviarMensajeAServicio', origen, destino, usuario, texto, urgente)
      .catch(err => console.error(err));
  }

  private dispararAlertaSonora() {
    const audio = new Audio('assets/alerta.mp3');
    audio.play().catch(() => {});
  }
}