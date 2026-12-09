using System;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ClienteHospital
{
    public partial class Form1 : Form
    {
        private WebView2 navegador = null!;
        private NotifyIcon iconoReloj = null!;
        private string urlDestino = "https://progad:8443";

        public Form1()
        {
            InitializeComponent();
            urlDestino = ObtenerUrlChat();
            ConfigurarVentana();
            ConfigurarIconoReloj();
            ConfigurarNavegador();
        }

        // Lee la URL desde url.txt (si no existe, usa https://progad:8443 por defecto)
        private string ObtenerUrlChat()
        {
            string archivoUrl = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "url.txt");
            if (File.Exists(archivoUrl))
            {
                string contenido = File.ReadAllText(archivoUrl).Trim();
                if (!string.IsNullOrWhiteSpace(contenido))
                    return contenido;
            }
            return "https://progad:8443";
        }

        // Carga el logo oficial del hospital desde hospital.ico
        private Icon ObtenerIconoApp()
        {
            string rutaIcono = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hospital.ico");
            return File.Exists(rutaIcono) ? new Icon(rutaIcono) : SystemIcons.Shield;
        }

        private void ConfigurarVentana()
        {
            this.Text = "Chat Hospital Pediátrico";
            this.Size = new Size(1200, 760);
            this.MinimumSize = new Size(900, 600);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Icon = ObtenerIconoApp();
        }

        private void ConfigurarIconoReloj()
        {
            iconoReloj = new NotifyIcon
            {
                Icon = ObtenerIconoApp(),
                Text = "Chat Hospital Pediátrico (Conectado)",
                Visible = true
            };

            // Doble clic en el ícono o clic en el globo de aviso -> abre el chat
            iconoReloj.DoubleClick += (s, e) => MostrarVentana();
            iconoReloj.BalloonTipClicked += (s, e) => MostrarVentana();

            // Menú clic derecho (sin botón "Salir" para que no puedan cerrarlo)
            var menu = new ContextMenuStrip();
            menu.Items.Add("Abrir Chat Hospital", null, (s, e) => MostrarVentana());
            menu.Items.Add("Recargar conexión", null, (s, e) => navegador?.CoreWebView2?.Reload());
            iconoReloj.ContextMenuStrip = menu;
        }

        private async void ConfigurarNavegador()
        {
            try
            {
                navegador = new WebView2
                {
                    Dock = DockStyle.Fill
                };
                this.Controls.Add(navegador);

                // Carpeta de caché en LocalAppData (evita errores de permisos en PCs sin admin)
                string carpetaDatos = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ChatHospitalTray");

                var env = await CoreWebView2Environment.CreateAsync(null, carpetaDatos);
                await navegador.EnsureCoreWebView2Async(env);

                // Aspecto limpio de aplicación de escritorio
                navegador.CoreWebView2.Settings.IsStatusBarEnabled = false;
                navegador.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                navegador.CoreWebView2.Settings.AreDevToolsEnabled = false; // Oculta F12 a los usuarios finales

                // Acepta automáticamente el certificado SSL interno de nuestro servidor del hospital
                Uri.TryCreate(urlDestino, UriKind.Absolute, out Uri? uriPermitida);
                navegador.CoreWebView2.ServerCertificateErrorDetected += (s, e) =>
                {
                    if (uriPermitida != null &&
                        Uri.TryCreate(e.RequestUri, UriKind.Absolute, out Uri? uriActual) &&
                        uriActual.Host.Equals(uriPermitida.Host, StringComparison.OrdinalIgnoreCase))
                    {
                        e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
                    }
                };

                // Otorga permiso de Notificaciones automáticamente
                navegador.CoreWebView2.PermissionRequested += (s, e) =>
                {
                    if (e.PermissionKind == CoreWebView2PermissionKind.Notifications)
                    {
                        e.State = CoreWebView2PermissionState.Allow;
                    }
                };

                // Sincroniza el título y contador de no leídos con el ícono del reloj
                navegador.CoreWebView2.DocumentTitleChanged += (s, e) =>
                {
                    string titulo = navegador.CoreWebView2.DocumentTitle;
                    this.Text = titulo;
                    iconoReloj.Text = titulo.Length > 60 ? titulo.Substring(0, 60) : titulo;
                };

                // Recibe avisos desde Angular cuando entra un mensaje nuevo
                navegador.CoreWebView2.WebMessageReceived += (s, e) =>
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                        var root = doc.RootElement;
                        string tipo = root.GetProperty("tipo").GetString() ?? "";
                        string servicio = root.GetProperty("servicio").GetString() ?? "";
                        string remitente = root.GetProperty("remitente").GetString() ?? "";
                        string texto = root.GetProperty("texto").GetString() ?? "";

                        this.Invoke(() =>
                        {
                            if (tipo == "URGENTE")
                            {
                                MostrarVentana();
                                iconoReloj.ShowBalloonTip(
                                    6000,
                                    $"🚨 URGENTE de {servicio} ({remitente})",
                                    texto,
                                    ToolTipIcon.Warning);
                            }
                            else if (!this.Visible || this.WindowState == FormWindowState.Minimized)
                            {
                                iconoReloj.ShowBalloonTip(
                                    3500,
                                    $"💬 Mensaje de {servicio} ({remitente})",
                                    texto,
                                    ToolTipIcon.Info);
                            }
                        });
                    }
                    catch { }
                };

                navegador.CoreWebView2.Navigate(urlDestino);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "No se pudo iniciar el motor del chat (WebView2).\n\nDetalle: " + ex.Message,
                    "Error de inicio",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void MostrarVentana()
        {
            this.Show();
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.WindowState = FormWindowState.Normal;
            }
            this.Activate();
        }

        // Bloquea el botón "X" y Alt+F4 para mandar la app al reloj en vez de cerrarla
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();

                iconoReloj.ShowBalloonTip(
                    2500,
                    "Chat Hospitalario Activo",
                    "El sistema sigue conectado aquí al lado del reloj para recibir mensajes.",
                    ToolTipIcon.Info);
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            iconoReloj.Visible = false;
            iconoReloj.Dispose();
            base.OnFormClosed(e);
        }
    }
}