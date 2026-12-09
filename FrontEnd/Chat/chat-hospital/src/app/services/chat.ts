import { Injectable, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import * as signalR from '@microsoft/signalr';
import { forkJoin } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class ChatService {
  private hubConnection!: signalR.HubConnection;
 private apiUrl = typeof window === 'undefined'
  ? ''
  : (window.location.port === '4200' ? 'https://localhost:7112' : window.location.origin);

  public mensajes = signal<any[]>([]);
  public miUsuario = signal<string>('');
  public miNombreCompleto = signal<string>('Cargando...');
  public misServicios = signal<any[]>([]);
  public todosLosServicios = signal<any[]>([]);
  public estadoConexion = signal<'CONECTANDO' | 'CONECTADO' | 'ERROR'>('CONECTANDO');

  constructor(private http: HttpClient) { }

  public iniciarAutoLogin() {
    if ('Notification' in window && Notification.permission !== 'granted') {
      Notification.requestPermission();
    }

    // Cargamos en paralelo mi perfil AD, todos los servicios del hospital y el historial
    forkJoin({
      perfil: this.http.get<any>(`${this.apiUrl}/api/directorio/mi-perfil`, { withCredentials: true }),
      servicios: this.http.get<any[]>(`${this.apiUrl}/api/directorio/servicios`, { withCredentials: true }),
      historial: this.http.get<any[]>(`${this.apiUrl}/api/mensajes/historial`, { withCredentials: true })
    }).subscribe({
      next: ({ perfil, servicios, historial }) => {
        this.miUsuario.set(perfil.usuario);
        this.miNombreCompleto.set(perfil.nombreCompleto);
        this.misServicios.set(perfil.servicios);
        this.todosLosServicios.set(servicios);
        this.mensajes.set(historial);
        this.conectarSignalR();
      },
      error: (err) => {
        console.error('Error iniciando desde AD:', err);
        this.estadoConexion.set('ERROR');
      }
    });
  }

  public obtenerUsuariosDeServicio(codigoServicio: string) {
    return this.http.get<any[]>(`${this.apiUrl}/api/directorio/servicios/${encodeURIComponent(codigoServicio)}/usuarios`, { withCredentials: true });
  }

  private conectarSignalR() {
    this.hubConnection = new signalR.HubConnectionBuilder()
      .withUrl(`${this.apiUrl}/chathub`, {
        skipNegotiation: true,
        transport: signalR.HttpTransportType.WebSockets,
        withCredentials: true
      })
      .withAutomaticReconnect()
      .build();

  this.hubConnection.on('RecibirMensaje', (mensaje) => {
  this.mensajes.update(lista => [...lista, mensaje]);
  if (mensaje.usuario !== this.miUsuario()) {
    this.reproducirPitido(mensaje.esUrgente);
    this.mostrarNotificacionWindows(mensaje);

    // NUEVO: Si está corriendo dentro de la App de Escritorio (WebView2), le avisamos a Windows
    (window as any).chrome?.webview?.postMessage({
      tipo: mensaje.esUrgente ? 'URGENTE' : 'NORMAL',
      servicio: mensaje.servicioOrigen,
      remitente: mensaje.nombreUsuario || mensaje.usuario,
      texto: mensaje.texto
    });
  }
});

    this.hubConnection.on('MensajeConfirmado', (datos) => {
      this.mensajes.update(lista => lista.map(m => m.id === datos.id ? { ...m, ...datos } : m));
    });

    this.hubConnection.start()
      .then(() => this.estadoConexion.set('CONECTADO'))
      .catch(err => {
        console.error('Error SignalR:', err);
        this.estadoConexion.set('ERROR');
      });
  }

  public enviarMensaje(origen: string, destino: string, usuarioDestino: string | null, texto: string, urgente: boolean) {
    this.hubConnection.invoke('EnviarMensaje', origen, destino, usuarioDestino, texto, urgente)
      .catch(err => console.error(err));
  }

  public confirmarRecepcion(idMensaje: number) {
    this.hubConnection.invoke('ConfirmarMensajeUrgente', idMensaje)
      .catch(err => console.error(err));
  }

  public buscarUsuarios(query: string) {
  return this.http.get<any[]>(
    `${this.apiUrl}/api/directorio/buscar-usuarios?q=${encodeURIComponent(query)}`,
    { withCredentials: true }
  );
}

  private mostrarNotificacionWindows(mensaje: any) {
    if ('Notification' in window && Notification.permission === 'granted') {
      const emisor = mensaje.nombreUsuario || mensaje.usuario;
      const titulo = mensaje.usuarioDestino
        ? `${mensaje.esUrgente ? '🚨 URGENTE ' : '💬 '}Privado de ${emisor}`
        : `${mensaje.esUrgente ? '🚨 URGENTE ' : '💬 '}De ${mensaje.servicioOrigen} (${emisor})`;

      const notif = new Notification(titulo, { body: mensaje.texto, requireInteraction: mensaje.esUrgente });
      notif.onclick = () => { window.focus(); notif.close(); };
    }
  }

  private reproducirPitido(esUrgente: boolean) {
    try {
      const ctx = new AudioContext(); const osc = ctx.createOscillator(); const gain = ctx.createGain();
      osc.connect(gain); gain.connect(ctx.destination);
      osc.type = esUrgente ? 'sawtooth' : 'sine'; osc.frequency.value = esUrgente ? 880 : 520;
      gain.gain.value = 0.1; osc.start(); setTimeout(() => osc.stop(), esUrgente ? 400 : 120);
    } catch {}
  }
}