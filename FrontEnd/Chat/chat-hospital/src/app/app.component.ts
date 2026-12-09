import { Component, signal, computed, effect, untracked, ElementRef, ViewChild, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Subject, of, debounceTime, distinctUntilChanged, switchMap, catchError } from 'rxjs';
import { ChatService } from './services/chat';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './app.component.html',
  styleUrl: './app.css'
})
export class AppComponent implements OnInit {
  @ViewChild('contenedorMensajes') private contenedorMensajes!: ElementRef;

  miServicioActivo = signal<string>('');
  tipoDestino = signal<'SERVICIO' | 'PRIVADO'>('SERVICIO');
  servicioDestino = signal<string>('');
  usuarioDestinoPrivado = signal<string>('');
  nombreDestinoPrivado = signal<string>('');

  servicioExpandido = signal<string | null>(null);
  usuariosPorServicio = signal<Record<string, any[]>>({});
  cargandoUsuarios = signal<boolean>(false);

  // Barra de búsqueda
  busquedaSidebar = signal<string>('');
  resultadosPersonas = signal<any[]>([]);
  buscandoPersonas = signal<boolean>(false);
  private busquedaSubject = new Subject<string>();

  // Seguimiento de último ID visto por canal ('srv:CODIGO' o 'usr:usuario')
  vistosPorClave = signal<Record<string, number>>({});
  private vistosInicializados = false;

  textoMensaje = signal<string>('');
  esUrgente = signal<boolean>(false);

  serviciosFiltrados = computed(() => {
    const q = this.busquedaSidebar().toLowerCase().trim();
    if (!q) return this.chatService.todosLosServicios();
    return this.chatService.todosLosServicios().filter(s =>
      s.nombre.toLowerCase().includes(q) || s.codigo.toLowerCase().includes(q)
    );
  });

  mensajesDeEstaCharla = computed(() => {
    const origen = this.miServicioActivo();
    const miUser = this.chatService.miUsuario();

    if (this.tipoDestino() === 'SERVICIO') {
      const dest = this.servicioDestino();
      if (!dest) return [];

      return this.chatService.mensajes().filter(m => {
        if (m.usuarioDestino) return false;
        if (origen === dest) return m.servicioOrigen === origen && m.servicioDestino === origen;
        return (m.servicioOrigen === origen && m.servicioDestino === dest) ||
               (m.servicioOrigen === dest && m.servicioDestino === origen);
      });
    } else {
      const colega = this.usuarioDestinoPrivado();
      return this.chatService.mensajes().filter(m =>
        m.usuarioDestino &&
        ((m.usuario === miUser && m.usuarioDestino === colega) ||
         (m.usuario === colega && m.usuarioDestino === miUser))
      );
    }
  });

  // Lista reactiva de mensajes privados sin leer (para globitos y acceso rápido)
  privadosNoLeidos = computed(() => {
    const miUser = this.chatService.miUsuario();
    const vistos = this.vistosPorClave();
    const activoPrivado = this.tipoDestino() === 'PRIVADO' ? this.usuarioDestinoPrivado() : '';

    const porUsuario = new Map<string, { usuario: string; nombre: string; servicioOrigen: string; cantidad: number; tieneUrgente: boolean }>();

    for (const m of this.chatService.mensajes()) {
      if (!m.usuarioDestino || m.usuarioDestino !== miUser || m.usuario === miUser) continue;
      if (m.usuario === activoPrivado) continue;

      const ultimoVisto = vistos['usr:' + m.usuario] || 0;
      if ((m.id || 0) <= ultimoVisto) continue;

      const actual = porUsuario.get(m.usuario) || {
        usuario: m.usuario,
        nombre: m.nombreUsuario || m.usuario,
        servicioOrigen: m.servicioOrigen,
        cantidad: 0,
        tieneUrgente: false
      };
      actual.cantidad++;
      if (m.esUrgente && !m.confirmado) actual.tieneUrgente = true;
      porUsuario.set(m.usuario, actual);
    }

    return Array.from(porUsuario.values());
  });

  // Total general de no leídos para el título de la pestaña
  totalNoLeidos = computed(() => {
    const srvs = this.chatService.todosLosServicios()
      .reduce((acc, s) => acc + this.contarNoLeidosServicio(s.codigo), 0);
    const privs = this.privadosNoLeidos()
      .reduce((acc, p) => acc + p.cantidad, 0);
    return srvs + privs;
  });

  constructor(public chatService: ChatService) {
    // 1. Asignar servicio por defecto al cargar AD
    effect(() => {
      const misSrvs = this.chatService.misServicios();
      const todos = this.chatService.todosLosServicios();

      if (misSrvs.length > 0 && !this.miServicioActivo()) {
        this.miServicioActivo.set(misSrvs[0].codigo);
      }
      if (todos.length > 0 && !this.servicioDestino()) {
        const otro = todos.find(s => s.codigo !== this.miServicioActivo()) || todos[0];
        this.servicioDestino.set(otro.codigo);
      }
    });

    // 2. Inicializar vistos desde localStorage y marcar como leída la charla abierta
    effect(() => {
      if (this.chatService.estadoConexion() !== 'CONECTADO') return;

      const miUser = this.chatService.miUsuario();
      if (!this.vistosInicializados && miUser) {
        this.vistosInicializados = true;
        this.cargarOGuardarVistosIniciales(miUser);
      }

      const msgs = this.mensajesDeEstaCharla();
      const claveActiva = this.tipoDestino() === 'SERVICIO'
        ? (this.servicioDestino() ? 'srv:' + this.servicioDestino() : '')
        : (this.usuarioDestinoPrivado() ? 'usr:' + this.usuarioDestinoPrivado() : '');

      if (claveActiva && msgs.length > 0) {
        const maxId = Math.max(...msgs.map(m => m.id || 0));
        const actual = untracked(() => this.vistosPorClave()[claveActiva] || 0);

        if (maxId > actual) {
          this.vistosPorClave.update(mapa => {
            const nuevo = { ...mapa, [claveActiva]: maxId };
            this.guardarVistosEnStorage(miUser, nuevo);
            return nuevo;
          });
        }
      }
    });

    // 3. Auto-scroll al último mensaje
    effect(() => {
      if (this.mensajesDeEstaCharla().length > 0) {
        setTimeout(() => this.scrollHaciaAbajo(), 50);
      }
    });

    // 4. Actualizar título de la ventana/pestaña con la cantidad de no leídos
    effect(() => {
      const total = this.totalNoLeidos();
      if (typeof document !== 'undefined') {
        document.title = total > 0 ? `(${total}) Chat Hospital Pediátrico` : 'Chat Hospital Pediátrico';
      }
    });

    // 5. Búsqueda de personas en AD con debounce
    this.busquedaSubject.pipe(
      debounceTime(300),
      distinctUntilChanged(),
      switchMap(q => {
        const limpio = q.trim();
        if (limpio.length < 2) {
          this.resultadosPersonas.set([]);
          this.buscandoPersonas.set(false);
          return of([]);
        }
        this.buscandoPersonas.set(true);
        return this.chatService.buscarUsuarios(limpio).pipe(
          catchError(() => of([]))
        );
      })
    ).subscribe(res => {
      this.resultadosPersonas.set(res);
      this.buscandoPersonas.set(false);
    });
  }

  ngOnInit() {
    this.chatService.iniciarAutoLogin();
  }

  private cargarOGuardarVistosIniciales(miUser: string) {
    if (typeof window === 'undefined' || !window.localStorage) return;

    const storageKey = `chat_vistos_${miUser}`;
    const guardado = localStorage.getItem(storageKey);

    if (guardado) {
      try {
        this.vistosPorClave.set(JSON.parse(guardado));
        return;
      } catch {}
    }

    // Primera vez en esta PC: marcamos el historial previo como leído para arrancar limpio
    const miSrv = untracked(() => this.miServicioActivo());
    const historial = untracked(() => this.chatService.mensajes());
    const inicial: Record<string, number> = {};

    for (const m of historial) {
      const id = m.id || 0;
      let clave = '';
      if (m.usuarioDestino) {
        const colega = m.usuario === miUser ? m.usuarioDestino : m.usuario;
        clave = `usr:${colega}`;
      } else {
        const otroSrv = m.servicioOrigen === miSrv ? m.servicioDestino : m.servicioOrigen;
        clave = `srv:${otroSrv}`;
      }
      if (id > (inicial[clave] || 0)) inicial[clave] = id;
    }

    this.vistosPorClave.set(inicial);
    this.guardarVistosEnStorage(miUser, inicial);
  }

  private guardarVistosEnStorage(miUser: string, mapa: Record<string, number>) {
    if (typeof window !== 'undefined' && window.localStorage && miUser) {
      localStorage.setItem(`chat_vistos_${miUser}`, JSON.stringify(mapa));
    }
  }

  // Contar mensajes grupales no leídos de un canal de servicio
  contarNoLeidosServicio(codigoServicio: string): number {
    if (this.tipoDestino() === 'SERVICIO' && this.servicioDestino() === codigoServicio) return 0;

    const miUser = this.chatService.miUsuario();
    const miSrv = this.miServicioActivo();
    const ultimoVisto = this.vistosPorClave()['srv:' + codigoServicio] || 0;

    return this.chatService.mensajes().filter(m => {
      if (m.usuarioDestino || m.usuario === miUser) return false;
      if ((m.id || 0) <= ultimoVisto) return false;

      if (codigoServicio === miSrv) {
        return m.servicioOrigen === miSrv && m.servicioDestino === miSrv;
      }
      return m.servicioOrigen === codigoServicio && m.servicioDestino === miSrv;
    }).length;
  }

  // Contar mensajes privados no leídos de una persona
  contarNoLeidosPrivado(usuarioColega: string): number {
    return this.privadosNoLeidos().find(p => p.usuario === usuarioColega)?.cantidad || 0;
  }

  // Suma total para el encabezado del acordeón (canal grupal + privados de ese servicio)
  contarNoLeidosTotalServicio(codigoServicio: string): number {
    const usuariosCargados = this.usuariosPorServicio()[codigoServicio];
    const privadosDelServicio = this.privadosNoLeidos()
      .filter(p => usuariosCargados
        ? usuariosCargados.some(u => u.usuario === p.usuario)
        : p.servicioOrigen === codigoServicio)
      .reduce((acc, p) => acc + p.cantidad, 0);

    return this.contarNoLeidosServicio(codigoServicio) + privadosDelServicio;
  }

  // Verifica si hay algún mensaje urgente sin leer dentro de ese servicio (para que pulse el globito)
  tieneUrgenteNoLeidoServicio(codigoServicio: string): boolean {
    const miUser = this.chatService.miUsuario();
    const miSrv = this.miServicioActivo();
    const ultimoVisto = this.vistosPorClave()['srv:' + codigoServicio] || 0;

    const urgenteGrupal = this.chatService.mensajes().some(m =>
      !m.usuarioDestino && m.esUrgente && !m.confirmado && m.usuario !== miUser &&
      (m.id || 0) > ultimoVisto &&
      (codigoServicio === miSrv
        ? (m.servicioOrigen === miSrv && m.servicioDestino === miSrv)
        : (m.servicioOrigen === codigoServicio && m.servicioDestino === miSrv))
    );

    if (urgenteGrupal) return true;

    const usuariosCargados = this.usuariosPorServicio()[codigoServicio];
    return this.privadosNoLeidos().some(p =>
      p.tieneUrgente && (usuariosCargados
        ? usuariosCargados.some(u => u.usuario === p.usuario)
        : p.servicioOrigen === codigoServicio)
    );
  }

  alCambiarBusqueda(valor: string) {
    this.busquedaSidebar.set(valor);
    if (valor.trim().length < 2) {
      this.resultadosPersonas.set([]);
      this.buscandoPersonas.set(false);
    }
    this.busquedaSubject.next(valor);
  }

  limpiarBusqueda() {
    this.alCambiarBusqueda('');
  }

  toggleServicioAD(codigoServicio: string) {
    if (this.servicioExpandido() === codigoServicio) {
      this.servicioExpandido.set(null);
      return;
    }

    this.servicioExpandido.set(codigoServicio);
    if (!this.usuariosPorServicio()[codigoServicio]) {
      this.cargandoUsuarios.set(true);
      this.chatService.obtenerUsuariosDeServicio(codigoServicio).subscribe({
        next: (users) => {
          this.usuariosPorServicio.update(mapa => ({ ...mapa, [codigoServicio]: users }));
          this.cargandoUsuarios.set(false);
        },
        error: () => this.cargandoUsuarios.set(false)
      });
    }
  }

  seleccionarServicio(codigo: string) {
    this.tipoDestino.set('SERVICIO');
    this.servicioDestino.set(codigo);
  }

  seleccionarPrivado(usuario: any, codigoServicioColega: string) {
    this.tipoDestino.set('PRIVADO');
    this.servicioDestino.set(codigoServicioColega);
    this.usuarioDestinoPrivado.set(usuario.usuario);
    this.nombreDestinoPrivado.set(usuario.nombreCompleto);
  }

  obtenerNombreServicio(codigo: string): string {
    return this.chatService.todosLosServicios().find(s => s.codigo === codigo)?.nombre || codigo;
  }

  enviar() {
    const texto = this.textoMensaje().trim();
    if (!texto || !this.servicioDestino()) return;

    const destPrivado = this.tipoDestino() === 'PRIVADO' ? this.usuarioDestinoPrivado() : null;
    this.chatService.enviarMensaje(this.miServicioActivo(), this.servicioDestino(), destPrivado, texto, this.esUrgente());
    this.textoMensaje.set('');
    this.esUrgente.set(false);
  }

  confirmarUrgencia(mensaje: any) {
    this.chatService.confirmarRecepcion(mensaje.id);
  }

  private scrollHaciaAbajo() {
    if (this.contenedorMensajes) {
      this.contenedorMensajes.nativeElement.scrollTop = this.contenedorMensajes.nativeElement.scrollHeight;
    }
  }
}