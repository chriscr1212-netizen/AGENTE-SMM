using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SIPSorcery.Media;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;
using SIPSorceryMedia.Encoders;
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Agente
{
    public partial class Form1 : Form
    {
        public const string AGENT_VERSION = "v.9.5 - Enterprise Profile";

        // =========================================================================
        // 1. LIBRERÍAS NATIVAS Y CONTROL DE HARDWARE
        // =========================================================================
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, int dwExtraInfo);

        [DllImport("user32.dll")]
        static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);

        [DllImport("gdi32.dll")]
        static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        public const int WM_NCLBUTTONDOWN = 0xA1;
        public const int HT_CAPTION = 0x2;

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        // =========================================================================
        // 2. CONFIGURACIÓN MAESTRA Y VARIABLES
        // =========================================================================
        private static bool usarSSL = true;
        private static string protocolo = usarSSL ? "https://" : "http://";
        private static string dominio = "soporte.nsgroup.com.mx";

        private string urlActualizar => $"{protocolo}{dominio}/Activos/ActualizarDesdeAgente";
        private string urlCrearTicket => $"{protocolo}{dominio}/Tickets/CrearDesdeAgente";
        private string urlMisTickets => $"{protocolo}{dominio}/Tickets/MisTicketsAgente";
        private string urlResponderTicket => $"{protocolo}{dominio}/Tickets/ResponderDesdeAgente";
        private string urlSignalR => $"{protocolo}{dominio}/remoteControlHub";
        private string urlPerfil => $"{protocolo}{dominio}/Tickets/PerfilAgente";

        private readonly string claveMaestraHash = "37d9796e62e15bcda6a60db26f18ed4ebafb749d88b4eb1db0a210f994801cd6";
        private readonly string claveMaestraPlanaFallback = "Nutr1.SoporteOk";
        private string pinDinamico = new Random().Next(100000, 999999).ToString();

        private static readonly HttpClient _httpClient;
        private HubConnection _hubConnection;
        private System.Timers.Timer latidoTimer;

        private string miSerial = "";
        private string miIP = "0.0.0.0";
        private string visorIdObjetivo = "";
        private string _techConnectionId = "";
        private bool agenteHibernando = false;
        private bool modoEsclavo = false;
        private bool inicioOculto = false;
        private bool _streamingSignalR = false;
        private bool _streamingWebRTC = false;
        private bool _hasFullControl = true;
        private bool _viendoAbiertos = true;

        private readonly string _placeholderChat = "Escribe un comentario adicional o actualización...";

        private RTCPeerConnection _rtcPeerConnection;

        // COLORES UI
        private Color colorFondo = Color.FromArgb(243, 243, 243);
        private Color colorPanel = Color.White;
        private Color colorAzul = Color.FromArgb(0, 120, 212);
        private Color colorTexto = Color.FromArgb(36, 36, 36);
        private Color colorGris = Color.FromArgb(100, 100, 100);
        private Color bgSidebar = Color.FromArgb(10, 15, 28);
        private Color bgMain = Color.FromArgb(15, 23, 42);
        private Color primaryBlue = Color.FromArgb(0, 180, 216);
        private Color textMuted = Color.FromArgb(148, 163, 184);
        private Color textSidebar = Color.FromArgb(148, 163, 184);
        private Color cardColor = Color.FromArgb(30, 41, 59);

        // CONTROLES UI
        private Panel pnlContent, pnlRemote, pnlCrearTicket, pnlMisTickets, pnlChat, pnlPerfil, pnlNavIndicator;
        private Button btnMenuChat, btnResponderTicket, btnTabAbiertos, btnTabCerrados, btnEnviarChatEmergente, btnSendChat, btnMenuPerfil;
        private TextBox txtChatHistorial, txtChatEntrada, txtTicketTitulo, txtTicketDesc, txtTicketDetalleChat, txtTicketNuevaRespuesta;
        private TextBox txtChatHistorialEmergente, txtChatEntradaEmergente;
        private ComboBox cmbPrioridadTicket;

        // CONTROLES PERFIL (CORREGIDO CON NUEVOS LABELS)
        private Label lblPName, lblPEmail, lblPPhone, lblPCompany, lblPRole, lblPDepartment, lblPPassword, lblPPin;
        private DataGridView dgvActivos;

        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private Label lblStatusSidebar, lblInfoSysSidebar, lblHardwareTicket, lblTicketSeleccionadoStatus;
        private DataGridView dgvTickets;
        private Form formChatEmergente;
        private List<TicketModelo> _listaTickets = new List<TicketModelo>();

        public class TicketModelo
        {
            public string Ticket { get; set; }
            public string Fecha { get; set; }
            public string Tecnico { get; set; }
            public string Asunto { get; set; }
            public string Estado { get; set; }
            public string Chat { get; set; }
        }

        // =========================================================================
        // 3. FUNCIONES UTILITARIAS Y HELPERS
        // =========================================================================
        private string CleanString(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "";
            return new string(input.Where(c => char.IsLetterOrDigit(c)).ToArray()).ToUpper();
        }

        private static string ComputeSha256(string raw)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                StringBuilder builder = new StringBuilder();
                for (int i = 0; i < bytes.Length; i++)
                {
                    builder.Append(bytes[i].ToString("x2"));
                }
                return builder.ToString();
            }
        }

        static Form1()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;
            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (m, c, ch, e) => true
            };

            try
            {
                handler.UseProxy = true;
                handler.Proxy = WebRequest.GetSystemWebProxy();
                handler.DefaultProxyCredentials = CredentialCache.DefaultCredentials;
            }
            catch { }

            _httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        }

        public Form1(string[] args = null)
        {
            InitializeComponent();
            this.Size = new Size(950, 680);
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = bgMain;
            this.Text = "Soporte Corporativo";

            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            this.Opacity = 0;
            System.Windows.Forms.Timer fadeTimer = new System.Windows.Forms.Timer { Interval = 25 };
            fadeTimer.Tick += (s, e) =>
            {
                if (this.Opacity >= 1) fadeTimer.Stop();
                else this.Opacity += 0.05;
            };
            fadeTimer.Start();

            if (args != null && args.Length >= 2 && args[0] == "--start-video")
            {
                modoEsclavo = true;
                visorIdObjetivo = args[1];
                inicioOculto = true;
            }

            DeshabilitarSecureDesktop();
            ObtenerIPRealAntesDeIniciar();
            RecolectarHardware();

            if (!modoEsclavo)
            {
                ConstruirInterfaz();
                InicializarChatEmergente();
                ConfigurarSegundoPlano();
            }

            BlindarProceso();
            _ = InicializarServiciosEnSegundoPlano();
        }

        private void Form1_Load(object sender, EventArgs e) { }

        protected override void SetVisibleCore(bool value)
        {
            if (inicioOculto)
            {
                value = false;
                if (!IsHandleCreated) CreateHandle();
            }
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !modoEsclavo)
            {
                e.Cancel = true;
                this.Hide();
                this.ShowInTaskbar = false;
                MostrarToastPersonalizado("Agente Oculto", "El sistema de soporte sigue funcionando en segundo plano.");
            }
            else
            {
                base.OnFormClosing(e);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x1328 && !DesignMode) m.Result = (IntPtr)1;
            else base.WndProc(ref m);
        }

        private void DeshabilitarSecureDesktop()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", true))
                {
                    if (key != null) key.SetValue("PromptOnSecureDesktop", 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        private void ObtenerIPRealAntesDeIniciar()
        {
            try
            {
                using (Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
                {
                    s.Connect("8.8.8.8", 65530);
                    miIP = (s.LocalEndPoint as IPEndPoint)?.Address.ToString();
                }
            }
            catch { miIP = "127.0.0.1"; }
        }

        private void BlindarProceso()
        {
            if (modoEsclavo) return;

            if (System.Diagnostics.Debugger.IsAttached) return;

            try
            {
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", true))
                {
                    if (rk != null) rk.SetValue("NSGroup_ITSM_Agent", Application.ExecutablePath);
                }

                string taskName = "NSGroup_Agent_Watchdog";
                string exePath = Application.ExecutablePath;

                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", $"/c schtasks /create /tn \"{taskName}\" /tr \"'{exePath}'\" /sc minute /mo 1 /f")
                {
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);
            }
            catch { }
        }
        private Size ObtenerResolucionReal()
        {
            Graphics g = Graphics.FromHwnd(IntPtr.Zero);
            IntPtr desktop = g.GetHdc();
            int width = GetDeviceCaps(desktop, 118);
            int height = GetDeviceCaps(desktop, 117);
            g.ReleaseHdc(desktop);
            return new Size(width, height);
        }

        private void EjecutarEnUI(Action acc)
        {
            if (!this.IsHandleCreated)
            {
                try { this.CreateHandle(); } catch { }
            }
            if (this.InvokeRequired)
            {
                this.BeginInvoke((MethodInvoker)delegate { acc(); });
            }
            else
            {
                acc();
            }
        }

        private void MostrarVentanaAgresiva()
        {
            EjecutarEnUI(() =>
            {
                inicioOculto = false;
                this.ShowInTaskbar = true;
                this.Show();
                this.WindowState = FormWindowState.Normal;
                this.TopMost = true;
                this.Activate();
                this.TopMost = false;
            });
        }

        // =========================================================================
        // 🔴 NOTIFICACIONES TOAST 
        // =========================================================================
        private void MostrarToastPersonalizado(string titulo, string mensaje)
        {
            EjecutarEnUI(() =>
            {
                Form toast = new Form
                {
                    Width = 320,
                    Height = 90,
                    FormBorderStyle = FormBorderStyle.None,
                    BackColor = cardColor,
                    TopMost = true,
                    ShowInTaskbar = false,
                    StartPosition = FormStartPosition.Manual
                };

                toast.Paint += (s, e) => { ControlPaint.DrawBorder(e.Graphics, toast.ClientRectangle, primaryBlue, ButtonBorderStyle.Solid); };

                Label lblTit = new Label { Text = titulo, ForeColor = primaryBlue, Font = new Font("Segoe UI", 11, FontStyle.Bold), Location = new Point(15, 15), AutoSize = true };
                Label lblMsg = new Label { Text = mensaje, ForeColor = Color.White, Font = new Font("Segoe UI", 9), Location = new Point(15, 40), MaximumSize = new Size(290, 0), AutoSize = true };

                toast.Controls.Add(lblTit);
                toast.Controls.Add(lblMsg);

                try { toast.Icon = this.Icon; } catch { }

                int x = Screen.PrimaryScreen.WorkingArea.Width - toast.Width - 20;
                int y = Screen.PrimaryScreen.WorkingArea.Height - toast.Height - 20;
                toast.Location = new Point(x, y);

                System.Windows.Forms.Timer timerCierre = new System.Windows.Forms.Timer { Interval = 4000 };
                timerCierre.Tick += (s, e) => { timerCierre.Stop(); toast.Close(); };

                toast.Show();
                timerCierre.Start();
            });
        }

        // =========================================================================
        // FUNCIONES DE CHAT 
        // =========================================================================
        private void ActivarModoChat(string techName)
        {
            EjecutarEnUI(() =>
            {
                if (btnMenuChat != null)
                {
                    btnMenuChat.Enabled = true;
                    btnMenuChat.Text = "💬  Chat (Soporte)";
                }

                if (txtChatEntrada != null) txtChatEntrada.Enabled = true;
                if (btnSendChat != null) btnSendChat.Enabled = true;
                if (txtChatEntradaEmergente != null) txtChatEntradaEmergente.Enabled = true;
                if (btnEnviarChatEmergente != null) btnEnviarChatEmergente.Enabled = true;

                if (txtChatHistorial != null && txtChatHistorial.Text.Contains("cerrado")) txtChatHistorial.Clear();
                if (txtChatHistorialEmergente != null && txtChatHistorialEmergente.Text.Contains("cerrado")) txtChatHistorialEmergente.Clear();

                MostrarToastPersonalizado("Soporte Conectado", $"Técnico: {techName}");
            });
        }

        private void DesactivarModoChat()
        {
            EjecutarEnUI(() =>
            {
                if (btnMenuChat != null)
                {
                    btnMenuChat.Enabled = false;
                    btnMenuChat.Text = "💬  Chat (Inactivo)";
                }

                if (txtChatEntrada != null) txtChatEntrada.Enabled = false;
                if (btnSendChat != null) btnSendChat.Enabled = false;
                if (txtChatEntradaEmergente != null) txtChatEntradaEmergente.Enabled = false;
                if (btnEnviarChatEmergente != null) btnEnviarChatEmergente.Enabled = false;

                if (txtChatHistorial != null)
                {
                    txtChatHistorial.Clear();
                    txtChatHistorial.Text = "⚠️ El técnico se ha desconectado. Chat cerrado.\r\n\r\n";
                }
                if (txtChatHistorialEmergente != null)
                {
                    txtChatHistorialEmergente.Clear();
                    txtChatHistorialEmergente.Text = "⚠️ El técnico se ha desconectado. Chat cerrado.\r\n\r\n";
                }

                if (formChatEmergente != null && formChatEmergente.Visible)
                {
                    formChatEmergente.Hide();
                }

                foreach (Control c in this.Controls)
                {
                    if (c is Panel p && p.Width == 230)
                    {
                        foreach (Control btn in p.Controls)
                        {
                            if (btn is Button b && b.Text.Contains("Control"))
                            {
                                CambiarPanel(pnlRemote, b);
                            }
                        }
                    }
                }
            });
        }

        private void AgregarMensajeChat(string remitente, string mensaje)
        {
            if (modoEsclavo) return;
            EjecutarEnUI(() =>
            {
                string formattedMsg = $"[{DateTime.Now:HH:mm}] {remitente}: {mensaje}\r\n\r\n";
                if (txtChatHistorialEmergente != null) txtChatHistorialEmergente.AppendText(formattedMsg);
                if (txtChatHistorial != null) txtChatHistorial.AppendText(formattedMsg);

                if (formChatEmergente != null && !formChatEmergente.Visible) formChatEmergente.Show();
                if (formChatEmergente != null && formChatEmergente.WindowState == FormWindowState.Minimized) formChatEmergente.WindowState = FormWindowState.Normal;
                if (formChatEmergente != null) { formChatEmergente.BringToFront(); formChatEmergente.Activate(); }
            });
        }

        private void LimpiarHistorialChat()
        {
            if (modoEsclavo) return;
            EjecutarEnUI(() =>
            {
                if (txtChatHistorialEmergente != null) txtChatHistorialEmergente.Clear();
                if (txtChatHistorial != null) txtChatHistorial.Clear();
                if (formChatEmergente != null && formChatEmergente.Visible) formChatEmergente.Hide();
            });
        }

        private DialogResult MostrarAlertaProfesional(string titulo, string mensaje, bool esPregunta = false)
        {
            if (modoEsclavo) return DialogResult.OK;
            Form modal = new Form { Width = 400, Height = 220, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.CenterScreen, BackColor = cardColor, TopMost = true };

            modal.Paint += (s, e) =>
            {
                ControlPaint.DrawBorder(e.Graphics, modal.ClientRectangle, primaryBlue, ButtonBorderStyle.Solid);
            };

            Label lblTitulo = new Label { Text = titulo, ForeColor = Color.White, Font = new Font("Segoe UI", 14, FontStyle.Bold), Location = new Point(20, 20), AutoSize = true };
            Label lblMensaje = new Label { Text = mensaje, ForeColor = textMuted, Font = new Font("Segoe UI", 11), Location = new Point(20, 60), MaximumSize = new Size(360, 0), AutoSize = true };

            modal.Controls.Add(lblTitulo);
            modal.Controls.Add(lblMensaje);

            if (esPregunta)
            {
                Button btnYes = new Button { Text = "Aceptar", DialogResult = DialogResult.Yes, Location = new Point(60, 150), Size = new Size(120, 40), FlatStyle = FlatStyle.Flat, BackColor = primaryBlue, ForeColor = Color.White, Font = new Font("Segoe UI", 9, FontStyle.Bold) };
                btnYes.FlatAppearance.BorderSize = 0;

                Button btnNo = new Button { Text = "Cancelar", DialogResult = DialogResult.No, Location = new Point(220, 150), Size = new Size(120, 40), FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = colorTexto, Font = new Font("Segoe UI", 9, FontStyle.Bold) };
                btnNo.FlatAppearance.BorderSize = 0;

                modal.Controls.Add(btnYes);
                modal.Controls.Add(btnNo);
            }
            else
            {
                Button btnOk = new Button { Text = "Entendido", DialogResult = DialogResult.OK, Location = new Point(140, 150), Size = new Size(120, 40), FlatStyle = FlatStyle.Flat, BackColor = primaryBlue, ForeColor = Color.White, Font = new Font("Segoe UI", 9, FontStyle.Bold) };
                btnOk.FlatAppearance.BorderSize = 0;

                modal.Controls.Add(btnOk);
            }

            try { modal.Icon = this.Icon; } catch { }
            return modal.ShowDialog(this);
        }

        private void ConfigurarSegundoPlano()
        {
            trayMenu = new ContextMenuStrip();
            ConstruirMenuTray();
            trayIcon = new NotifyIcon { Text = "Soporte Corporativo", ContextMenuStrip = trayMenu, Visible = true };
            try { trayIcon.Icon = this.Icon; } catch { }
            trayIcon.DoubleClick += (s, ev) => MostrarVentanaAgresiva();
        }

        private void ConstruirMenuTray()
        {
            trayMenu.Items.Clear();
            trayMenu.Items.Add("Abrir Centro de Soporte", null, (s, ev) => MostrarVentanaAgresiva());
            trayMenu.Items.Add("Abrir Chat", null, (s, ev) =>
            {
                if (formChatEmergente != null)
                {
                    formChatEmergente.Show();
                    if (formChatEmergente.WindowState == FormWindowState.Minimized) formChatEmergente.WindowState = FormWindowState.Normal;
                    formChatEmergente.BringToFront();
                }
            });
            trayMenu.Items.Add("-");

            if (agenteHibernando)
            {
                trayMenu.Items.Add("▶ Iniciar Agente", null, async (s, ev) => await CambiarEstadoAgente(false));
            }
            else
            {
                trayMenu.Items.Add("⏸ Detener Agente", null, async (s, ev) => await CambiarEstadoAgente(true));
            }
        }

        private async Task CambiarEstadoAgente(bool pausar)
        {
            if (!ValidarContrasena()) return;

            agenteHibernando = pausar;
            ConstruirMenuTray();

            if (agenteHibernando)
            {
                if (latidoTimer != null) latidoTimer.Stop();
                if (_hubConnection != null && _hubConnection.State == HubConnectionState.Connected) await _hubConnection.StopAsync();

                trayIcon.Text = "Soporte (Detenido)";
                MostrarToastPersonalizado("Agente Detenido", "El monitoreo ha sido suspendido.");
            }
            else
            {
                if (latidoTimer != null) latidoTimer.Start();
                await IniciarControlRemotoConReintentos();
                await EjecutarHeartbeatAsync();

                trayIcon.Text = "Soporte Corporativo (Activo)";
                MostrarToastPersonalizado("Agente Iniciado", "El monitoreo ha sido reactivado.");
            }
        }

        private bool ValidarContrasena()
        {
            Form prompt = new Form { Width = 350, Height = 200, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.CenterScreen, TopMost = true, BackColor = colorPanel };
            prompt.Paint += (s, e) => { ControlPaint.DrawBorder(e.Graphics, prompt.ClientRectangle, Color.LightGray, ButtonBorderStyle.Solid); };

            Label lblTitle = new Label() { Left = 20, Top = 20, Text = "Seguridad", ForeColor = colorTexto, Font = new Font("Segoe UI", 12, FontStyle.Bold), AutoSize = true };
            Label textLabel = new Label() { Left = 20, Top = 60, Text = "Contraseña:", ForeColor = colorGris, Width = 300 };
            TextBox textBox = new TextBox() { Left = 20, Top = 85, Width = 310, PasswordChar = '•', BackColor = Color.White, ForeColor = colorTexto, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 11) };

            Button confirmation = new Button() { Text = "Acceder", Left = 190, Width = 140, Top = 135, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = colorAzul, ForeColor = Color.White, Font = new Font("Segoe UI", 9, FontStyle.Bold) };
            confirmation.FlatAppearance.BorderSize = 0;

            Button cancel = new Button() { Text = "Cancelar", Left = 40, Width = 140, Top = 135, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = colorTexto, Font = new Font("Segoe UI", 9, FontStyle.Bold) };
            cancel.FlatAppearance.BorderSize = 1;
            cancel.FlatAppearance.BorderColor = Color.LightGray;

            prompt.Controls.Add(lblTitle);
            prompt.Controls.Add(textLabel);
            prompt.Controls.Add(textBox);
            prompt.Controls.Add(confirmation);
            prompt.Controls.Add(cancel);
            prompt.AcceptButton = confirmation;

            if (prompt.ShowDialog() == DialogResult.OK)
            {
                if (ComputeSha256(textBox.Text) == claveMaestraHash || textBox.Text == claveMaestraPlanaFallback) return true;
                MostrarAlertaProfesional("Acceso Denegado", "La contraseña es incorrecta.");
            }
            return false;
        }

        // =========================================================================
        // 4. INTERFAZ GRÁFICA Y ANIMACIONES (INCLUYE PERFIL)
        // =========================================================================
        private void ConstruirInterfaz()
        {
            Panel pnlTop = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = bgSidebar };
            pnlTop.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, WM_NCLBUTTONDOWN, HT_CAPTION, 0); } };

            Button btnCerrar = new Button { Text = "X", ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Size = new Size(45, 40), Dock = DockStyle.Right, Cursor = Cursors.Hand };
            btnCerrar.FlatAppearance.BorderSize = 0;
            btnCerrar.Click += (s, e) => this.Close();
            btnCerrar.MouseEnter += (s, e) => { btnCerrar.BackColor = Color.Crimson; };
            btnCerrar.MouseLeave += (s, e) => { btnCerrar.BackColor = bgSidebar; };

            Button btnMin = new Button { Text = "—", ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Size = new Size(45, 40), Dock = DockStyle.Right, Cursor = Cursors.Hand };
            btnMin.FlatAppearance.BorderSize = 0;
            btnMin.Click += (s, e) => this.WindowState = FormWindowState.Minimized;

            pnlTop.Controls.Add(btnMin);
            pnlTop.Controls.Add(btnCerrar);

            Panel pnlSidebar = new Panel { Dock = DockStyle.Left, Width = 230, BackColor = bgSidebar };

            Label lblMenuTitle = new Label { Text = "Soporte TI", ForeColor = Color.White, Font = new Font("Segoe UI", 18, FontStyle.Bold), AutoSize = true, Location = new Point(20, 20) };

            pnlNavIndicator = new Panel { Width = 5, Height = 50, BackColor = primaryBlue, Location = new Point(0, 90) };
            pnlSidebar.Controls.Add(pnlNavIndicator);

            Button btnMenuRemote = CrearBotonMenu("💻  Control Remoto", 90);
            Button btnMenuCreate = CrearBotonMenu("📝  Crear Ticket", 140);
            Button btnMenuTickets = CrearBotonMenu("📋  Mis Tickets", 190);
            btnMenuChat = CrearBotonMenu("💬  Chat (Inactivo)", 240);
            btnMenuChat.Enabled = false;

            // 🔴 BOTÓN: MI PERFIL
            btnMenuPerfil = CrearBotonMenu("👤  Mi Perfil", 290);

            lblStatusSidebar = new Label { Text = "Buscando red...", ForeColor = primaryBlue, Font = new Font("Segoe UI", 9, FontStyle.Bold), AutoSize = true, Location = new Point(20, this.ClientSize.Height - 110) };
            lblInfoSysSidebar = new Label { Text = $"ECCR {AGENT_VERSION}\nIP: {miIP}\nSN: {miSerial}", ForeColor = textSidebar, Font = new Font("Segoe UI", 8), AutoSize = true, Location = new Point(20, this.ClientSize.Height - 85) };

            pnlSidebar.Controls.Add(lblMenuTitle);
            pnlSidebar.Controls.Add(btnMenuRemote);
            pnlSidebar.Controls.Add(btnMenuCreate);
            pnlSidebar.Controls.Add(btnMenuTickets);
            pnlSidebar.Controls.Add(btnMenuChat);
            pnlSidebar.Controls.Add(btnMenuPerfil);
            pnlSidebar.Controls.Add(lblStatusSidebar);
            pnlSidebar.Controls.Add(lblInfoSysSidebar);

            pnlContent = new Panel { Dock = DockStyle.Fill, BackColor = bgMain };

            // VISTA 1: CONTROL REMOTO
            pnlRemote = new Panel { Dock = DockStyle.Fill, Visible = true };
            Label lblRTitle = new Label { Text = "Recibir asistencia remota", Font = new Font("Segoe UI", 24, FontStyle.Regular), ForeColor = primaryBlue, AutoSize = true, Location = new Point(40, 30) };
            Label lblRSub = new Label { Text = "Proporciona este código de seguridad al técnico:", Font = new Font("Segoe UI", 12), ForeColor = textMuted, AutoSize = true, Location = new Point(45, 85) };

            Panel cardPin = new Panel { Size = new Size(280, 100), Location = new Point(45, 120), BackColor = primaryBlue };
            Label lblPin = new Label { Text = pinDinamico, Font = new Font("Consolas", 48, FontStyle.Bold), ForeColor = Color.White, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill };
            cardPin.Controls.Add(lblPin);

            Button btnRefrescar = new Button { Text = "🔄 Renovar", Font = new Font("Segoe UI", 10, FontStyle.Bold), Size = new Size(120, 45), Location = new Point(45, 235), BackColor = cardColor, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnRefrescar.FlatAppearance.BorderSize = 0;

            btnRefrescar.MouseEnter += (s, e) => btnRefrescar.BackColor = Color.FromArgb(50, 61, 79);
            btnRefrescar.MouseLeave += (s, e) => btnRefrescar.BackColor = cardColor;

            Button btnCompartir = new Button { Text = "Compartir con Soporte", Font = new Font("Segoe UI", 10, FontStyle.Bold), Size = new Size(220, 45), Location = new Point(175, 235), BackColor = primaryBlue, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnCompartir.FlatAppearance.BorderSize = 0;
            btnCompartir.MouseEnter += (s, e) => btnCompartir.BackColor = Color.FromArgb(0, 150, 186);
            btnCompartir.MouseLeave += (s, e) => btnCompartir.BackColor = primaryBlue;

            btnRefrescar.Click += (s, e) =>
            {
                pinDinamico = new Random().Next(100000, 999999).ToString();
                lblPin.Text = pinDinamico;
            };

            btnCompartir.Click += async (s, e) =>
            {
                if (_hubConnection != null && _hubConnection.State == HubConnectionState.Connected)
                {
                    await _hubConnection.InvokeAsync("SendPinToTech", miIP, Environment.UserName, pinDinamico);
                    MostrarToastPersonalizado("Notificado", "El PIN ha sido enviado a Soporte TI.");
                }
                else
                {
                    MostrarAlertaProfesional("Error", "No hay conexión con el servidor RMM.");
                }
            };

            pnlRemote.Controls.Add(lblRTitle);
            pnlRemote.Controls.Add(lblRSub);
            pnlRemote.Controls.Add(cardPin);
            pnlRemote.Controls.Add(btnRefrescar);
            pnlRemote.Controls.Add(btnCompartir);

            // VISTA 2: CREAR TICKET 
            pnlCrearTicket = new Panel { Dock = DockStyle.Fill, Visible = false };
            Label lblCTitle = new Label { Text = "Solicitar Ayuda", Font = new Font("Segoe UI", 24, FontStyle.Regular), ForeColor = primaryBlue, AutoSize = true, Location = new Point(40, 30) };

            lblHardwareTicket = new Label { Text = $"Detalles adjuntos automáticamente:\nEquipo: {Environment.MachineName} | IP: {miIP} | SN: {miSerial}", ForeColor = textMuted, Font = new Font("Segoe UI", 9), AutoSize = true, Location = new Point(45, 80) };

            Label l1 = new Label { Text = "Asunto breve:", ForeColor = Color.White, Font = new Font("Segoe UI", 10, FontStyle.Bold), AutoSize = true, Location = new Point(45, 120) };
            txtTicketTitulo = new TextBox { Location = new Point(45, 145), Width = 380, Font = new Font("Segoe UI", 12), BackColor = cardColor, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };

            Label lblPrio = new Label { Text = "Prioridad:", ForeColor = Color.White, Font = new Font("Segoe UI", 10, FontStyle.Bold), AutoSize = true, Location = new Point(445, 120) };
            cmbPrioridadTicket = new ComboBox { Location = new Point(445, 145), Width = 200, Font = new Font("Segoe UI", 11), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = cardColor, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            cmbPrioridadTicket.Items.AddRange(new string[] { "Baja", "Media", "Alta", "Critica" });
            cmbPrioridadTicket.SelectedIndex = 1;

            Label l2 = new Label { Text = "Describe tu problema a detalle:", ForeColor = Color.White, Font = new Font("Segoe UI", 10, FontStyle.Bold), AutoSize = true, Location = new Point(45, 190) };
            txtTicketDesc = new TextBox { Location = new Point(45, 215), Width = 600, Height = 220, Multiline = true, Font = new Font("Segoe UI", 11), BackColor = cardColor, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };

            Button btnEnviarTicket = new Button { Text = "Enviar Reporte", Font = new Font("Segoe UI", 10, FontStyle.Bold), Size = new Size(180, 45), Location = new Point(45, 455), BackColor = primaryBlue, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnEnviarTicket.FlatAppearance.BorderSize = 0;
            btnEnviarTicket.MouseEnter += (s, e) => btnEnviarTicket.BackColor = Color.FromArgb(0, 150, 186);
            btnEnviarTicket.MouseLeave += (s, e) => btnEnviarTicket.BackColor = primaryBlue;
            btnEnviarTicket.Click += async (s, e) => await CrearTicketAsync();

            pnlCrearTicket.Controls.Add(lblCTitle);
            pnlCrearTicket.Controls.Add(lblHardwareTicket);
            pnlCrearTicket.Controls.Add(l1);
            pnlCrearTicket.Controls.Add(txtTicketTitulo);
            pnlCrearTicket.Controls.Add(lblPrio);
            pnlCrearTicket.Controls.Add(cmbPrioridadTicket);
            pnlCrearTicket.Controls.Add(l2);
            pnlCrearTicket.Controls.Add(txtTicketDesc);
            pnlCrearTicket.Controls.Add(btnEnviarTicket);

            // VISTA 3: MIS TICKETS (TABLA MEJORADA)
            pnlMisTickets = new Panel { Dock = DockStyle.Fill, Visible = false };
            Label lblMTitle = new Label { Text = "Mis Tickets", Font = new Font("Segoe UI", 24, FontStyle.Regular), ForeColor = primaryBlue, AutoSize = true, Location = new Point(40, 30) };

            btnTabAbiertos = new Button { Text = "Abiertos", Font = new Font("Segoe UI", 10, FontStyle.Bold), Size = new Size(120, 35), Location = new Point(45, 90), BackColor = primaryBlue, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnTabCerrados = new Button { Text = "Cerrados", Font = new Font("Segoe UI", 10), Size = new Size(120, 35), Location = new Point(170, 90), BackColor = cardColor, ForeColor = textMuted, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            Button btnActualizarGrid = new Button { Text = "🔄 Actualizar", Font = new Font("Segoe UI", 9), Size = new Size(110, 35), Location = new Point(535, 90), BackColor = cardColor, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };

            btnTabAbiertos.FlatAppearance.BorderSize = 0;
            btnTabCerrados.FlatAppearance.BorderSize = 0;
            btnActualizarGrid.FlatAppearance.BorderSize = 0;

            btnTabAbiertos.Click += (s, e) => { _viendoAbiertos = true; EstilarTabsTickets(); FiltrarTicketsUI(); };
            btnTabCerrados.Click += (s, e) => { _viendoAbiertos = false; EstilarTabsTickets(); FiltrarTicketsUI(); };
            btnActualizarGrid.Click += async (s, e) =>
            {
                btnActualizarGrid.Text = "Cargando...";
                btnActualizarGrid.Enabled = false;
                await ObtenerMisTicketsAsync();
                btnActualizarGrid.Text = "🔄 Actualizar";
                btnActualizarGrid.Enabled = true;
            };

            dgvTickets = new DataGridView { Location = new Point(45, 135), Size = new Size(600, 160), BackgroundColor = cardColor, ForeColor = Color.Black, AllowUserToAddRows = false, ReadOnly = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, RowHeadersVisible = false, BorderStyle = BorderStyle.None };
            dgvTickets.EnableHeadersVisualStyles = false;
            dgvTickets.ColumnHeadersDefaultCellStyle.BackColor = bgSidebar;
            dgvTickets.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            dgvTickets.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9, FontStyle.Bold);
            dgvTickets.RowTemplate.Height = 30;
            dgvTickets.DefaultCellStyle.BackColor = Color.White;
            dgvTickets.DefaultCellStyle.ForeColor = Color.Black;
            dgvTickets.DefaultCellStyle.SelectionBackColor = primaryBlue;
            dgvTickets.DefaultCellStyle.SelectionForeColor = Color.White;

            dgvTickets.CellMouseEnter += (s, e) => { if (e.RowIndex >= 0) dgvTickets.Rows[e.RowIndex].DefaultCellStyle.BackColor = Color.FromArgb(240, 248, 255); };
            dgvTickets.CellMouseLeave += (s, e) => { if (e.RowIndex >= 0) dgvTickets.Rows[e.RowIndex].DefaultCellStyle.BackColor = Color.White; };

            dgvTickets.SelectionChanged += DgvTickets_SelectionChanged;

            lblTicketSeleccionadoStatus = new Label { Text = "Selecciona un ticket", Font = new Font("Segoe UI", 10, FontStyle.Bold), ForeColor = primaryBlue, AutoSize = true, Location = new Point(45, 310) };
            txtTicketDetalleChat = new TextBox { Location = new Point(45, 335), Size = new Size(600, 150), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = cardColor, ForeColor = Color.White, Font = new Font("Segoe UI", 10), BorderStyle = BorderStyle.FixedSingle };

            txtTicketNuevaRespuesta = new TextBox { Location = new Point(45, 495), Size = new Size(450, 45), Multiline = true, BackColor = Color.White, ForeColor = Color.Black, Font = new Font("Segoe UI", 10), BorderStyle = BorderStyle.FixedSingle };
            txtTicketNuevaRespuesta.Text = _placeholderChat;
            txtTicketNuevaRespuesta.GotFocus += (s, e) => { if (txtTicketNuevaRespuesta.Text == _placeholderChat) { txtTicketNuevaRespuesta.Text = ""; } };
            txtTicketNuevaRespuesta.LostFocus += (s, e) => { if (string.IsNullOrWhiteSpace(txtTicketNuevaRespuesta.Text)) { txtTicketNuevaRespuesta.Text = _placeholderChat; } };

            btnResponderTicket = new Button { Text = "Añadir Comentario", Font = new Font("Segoe UI", 9, FontStyle.Bold), Size = new Size(140, 45), Location = new Point(505, 495), BackColor = Color.FromArgb(16, 185, 129), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnResponderTicket.FlatAppearance.BorderSize = 0;
            btnResponderTicket.MouseEnter += (s, e) => btnResponderTicket.BackColor = Color.FromArgb(10, 150, 100);
            btnResponderTicket.MouseLeave += (s, e) => btnResponderTicket.BackColor = Color.FromArgb(16, 185, 129);
            btnResponderTicket.Click += async (s, e) => await ResponderTicketSeleccionado();

            pnlMisTickets.Controls.Add(lblMTitle);
            pnlMisTickets.Controls.Add(btnTabAbiertos);
            pnlMisTickets.Controls.Add(btnTabCerrados);
            pnlMisTickets.Controls.Add(btnActualizarGrid);
            pnlMisTickets.Controls.Add(dgvTickets);
            pnlMisTickets.Controls.Add(lblTicketSeleccionadoStatus);
            pnlMisTickets.Controls.Add(txtTicketDetalleChat);
            pnlMisTickets.Controls.Add(txtTicketNuevaRespuesta);
            pnlMisTickets.Controls.Add(btnResponderTicket);

            // VISTA 4: CHAT EN VIVO
            pnlChat = new Panel { Dock = DockStyle.Fill, Visible = false };
            Label lblChatTitle = new Label { Text = "Chat en Vivo", Font = new Font("Segoe UI", 24, FontStyle.Regular), ForeColor = primaryBlue, AutoSize = true, Location = new Point(40, 30) };

            txtChatHistorial = new TextBox { Location = new Point(45, 90), Size = new Size(600, 370), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = cardColor, ForeColor = Color.White, Font = new Font("Segoe UI", 11), BorderStyle = BorderStyle.FixedSingle };
            txtChatHistorial.Text = "⚠️ El chat está deshabilitado. Esperando a que un técnico se conecte...\r\n\r\n";

            txtChatEntrada = new TextBox { Location = new Point(45, 470), Width = 480, Font = new Font("Segoe UI", 14), BackColor = Color.White, ForeColor = Color.Black, BorderStyle = BorderStyle.FixedSingle };
            txtChatEntrada.Enabled = false;

            btnSendChat = new Button { Text = "Enviar", Font = new Font("Segoe UI", 10, FontStyle.Bold), Size = new Size(110, 34), Location = new Point(535, 470), BackColor = primaryBlue, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnSendChat.FlatAppearance.BorderSize = 0;
            btnSendChat.Enabled = false;

            btnSendChat.Click += async (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(txtChatEntrada.Text) && _hubConnection?.State == HubConnectionState.Connected)
                {
                    await _hubConnection.InvokeAsync("SendChatMessage", miIP, Environment.UserName, txtChatEntrada.Text);
                    txtChatEntrada.Text = "";
                }
            };

            txtChatEntrada.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    btnSendChat.PerformClick();
                }
            };

            pnlChat.Controls.Add(lblChatTitle);
            pnlChat.Controls.Add(txtChatHistorial);
            pnlChat.Controls.Add(txtChatEntrada);
            pnlChat.Controls.Add(btnSendChat);

            // 🔴 VISTA 5: MI PERFIL (NUEVO Y COMPLETO)
            pnlPerfil = new Panel { Dock = DockStyle.Fill, Visible = false };
            Label lblPTitle = new Label { Text = "Perfil Corporativo", Font = new Font("Segoe UI", 24, FontStyle.Regular), ForeColor = primaryBlue, AutoSize = true, Location = new Point(40, 30) };

            // Panel más alto para que quepan todos los datos confidenciales
            Panel cardUser = new Panel { Size = new Size(600, 180), Location = new Point(45, 90), BackColor = cardColor, BorderStyle = BorderStyle.FixedSingle };
            lblPName = new Label { Text = "Cargando...", Font = new Font("Segoe UI", 16, FontStyle.Bold), ForeColor = Color.White, AutoSize = true, Location = new Point(20, 15) };

            lblPEmail = new Label { Text = "✉️ ...", Font = new Font("Segoe UI", 10), ForeColor = primaryBlue, AutoSize = true, Location = new Point(20, 55) };
            lblPPhone = new Label { Text = "📞 ...", Font = new Font("Segoe UI", 10), ForeColor = primaryBlue, AutoSize = true, Location = new Point(20, 85) };

            // Datos confidenciales en rojo para resaltar
            lblPPassword = new Label { Text = "🔑 Clave Correo: ...", Font = new Font("Segoe UI", 10, FontStyle.Bold), ForeColor = Color.FromArgb(239, 68, 68), AutoSize = true, Location = new Point(20, 115) };
            lblPPin = new Label { Text = "🖨️ PIN Impresora: ...", Font = new Font("Segoe UI", 10, FontStyle.Bold), ForeColor = Color.FromArgb(239, 68, 68), AutoSize = true, Location = new Point(20, 145) };

            lblPRole = new Label { Text = "Puesto: ...", Font = new Font("Segoe UI", 10), ForeColor = textMuted, AutoSize = true, Location = new Point(320, 55) };
            lblPCompany = new Label { Text = "Empresa: ...", Font = new Font("Segoe UI", 10), ForeColor = textMuted, AutoSize = true, Location = new Point(320, 85) };
            lblPDepartment = new Label { Text = "Área: ...", Font = new Font("Segoe UI", 10), ForeColor = textMuted, AutoSize = true, Location = new Point(320, 115) };

            cardUser.Controls.Add(lblPName); cardUser.Controls.Add(lblPEmail); cardUser.Controls.Add(lblPPhone);
            cardUser.Controls.Add(lblPPassword); cardUser.Controls.Add(lblPPin);
            cardUser.Controls.Add(lblPRole); cardUser.Controls.Add(lblPCompany); cardUser.Controls.Add(lblPDepartment);

            Label lblPActivos = new Label { Text = "Mis Activos Asignados", Font = new Font("Segoe UI", 12, FontStyle.Bold), ForeColor = primaryBlue, AutoSize = true, Location = new Point(45, 290) };

            dgvActivos = new DataGridView { Location = new Point(45, 320), Size = new Size(600, 210), BackgroundColor = cardColor, ForeColor = Color.Black, AllowUserToAddRows = false, ReadOnly = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, RowHeadersVisible = false, BorderStyle = BorderStyle.None };
            dgvActivos.EnableHeadersVisualStyles = false; dgvActivos.ColumnHeadersDefaultCellStyle.BackColor = bgSidebar; dgvActivos.ColumnHeadersDefaultCellStyle.ForeColor = Color.White; dgvActivos.RowTemplate.Height = 30; dgvActivos.DefaultCellStyle.BackColor = Color.White; dgvActivos.DefaultCellStyle.ForeColor = Color.Black; dgvActivos.DefaultCellStyle.SelectionBackColor = Color.FromArgb(240, 248, 255); dgvActivos.DefaultCellStyle.SelectionForeColor = Color.Black;

            pnlPerfil.Controls.Add(lblPTitle); pnlPerfil.Controls.Add(cardUser); pnlPerfil.Controls.Add(lblPActivos); pnlPerfil.Controls.Add(dgvActivos);

            pnlContent.Controls.Add(pnlTop);
            pnlContent.Controls.Add(pnlRemote);
            pnlContent.Controls.Add(pnlCrearTicket);
            pnlContent.Controls.Add(pnlMisTickets);
            pnlContent.Controls.Add(pnlChat);
            pnlContent.Controls.Add(pnlPerfil);

            this.Controls.Add(pnlContent);
            this.Controls.Add(pnlSidebar);

            btnMenuRemote.Click += (s, e) => CambiarPanel(pnlRemote, btnMenuRemote);
            btnMenuCreate.Click += (s, e) => CambiarPanel(pnlCrearTicket, btnMenuCreate);
            btnMenuTickets.Click += async (s, e) => { CambiarPanel(pnlMisTickets, btnMenuTickets); await ObtenerMisTicketsAsync(); };
            btnMenuChat.Click += (s, e) => CambiarPanel(pnlChat, btnMenuChat);
            btnMenuPerfil.Click += async (s, e) => { CambiarPanel(pnlPerfil, btnMenuPerfil); await CargarPerfilAsync(); };

            CambiarPanel(pnlRemote, btnMenuRemote);
        }

        private void InicializarChatEmergente()
        {
            formChatEmergente = new Form { Text = "Soporte Corporativo", Size = new Size(400, 500), StartPosition = FormStartPosition.CenterScreen, TopMost = true, BackColor = colorFondo, FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false, MinimizeBox = true };
            try { formChatEmergente.Icon = this.Icon; } catch { }
            formChatEmergente.FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; formChatEmergente.Hide(); } };

            txtChatHistorialEmergente = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Top, Height = 390, BackColor = colorPanel, ForeColor = colorTexto, Font = new Font("Segoe UI", 10F), BorderStyle = BorderStyle.None };
            txtChatHistorialEmergente.Text = "⚠️ El chat está deshabilitado. Esperando a que un técnico se conecte...\r\n\r\n";

            txtChatEntradaEmergente = new TextBox { Location = new Point(10, 410), Width = 280, Font = new Font("Segoe UI", 11F), BackColor = Color.White, ForeColor = colorTexto, BorderStyle = BorderStyle.FixedSingle };
            txtChatEntradaEmergente.Enabled = false;

            btnEnviarChatEmergente = new Button { Text = "Enviar", Location = new Point(300, 409), Width = 75, Height = 30, BackColor = colorAzul, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            btnEnviarChatEmergente.FlatAppearance.BorderSize = 0;
            btnEnviarChatEmergente.Enabled = false;

            btnEnviarChatEmergente.Click += async (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(txtChatEntradaEmergente.Text) && _hubConnection?.State == HubConnectionState.Connected)
                {
                    string msg = txtChatEntradaEmergente.Text;
                    txtChatEntradaEmergente.Text = "";
                    await _hubConnection.InvokeAsync("SendChatMessage", miIP, Environment.UserName, msg);
                }
            };

            txtChatEntradaEmergente.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; btnEnviarChatEmergente.PerformClick(); } };

            formChatEmergente.Controls.Add(txtChatHistorialEmergente);
            formChatEmergente.Controls.Add(txtChatEntradaEmergente);
            formChatEmergente.Controls.Add(btnEnviarChatEmergente);
        }

        private Button CrearBotonMenu(string texto, int yPos)
        {
            Button btn = new Button { Text = texto, Font = new Font("Segoe UI", 11, FontStyle.Regular), ForeColor = textSidebar, BackColor = Color.Transparent, FlatStyle = FlatStyle.Flat, Size = new Size(230, 50), Location = new Point(0, yPos), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(20, 0, 0, 0), Cursor = Cursors.Hand };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 41, 59);
            return btn;
        }

        private async void AnimarIndicador(int targetY)
        {
            int steps = 15;
            int stepSize = (targetY - pnlNavIndicator.Top) / steps;
            for (int i = 0; i < steps; i++)
            {
                pnlNavIndicator.Top += stepSize;
                await Task.Delay(5);
            }
            pnlNavIndicator.Top = targetY;
        }

        private void CambiarPanel(Panel pnlActivo, Button btnActivo)
        {
            pnlRemote.Visible = false;
            pnlCrearTicket.Visible = false;
            pnlMisTickets.Visible = false;
            pnlChat.Visible = false;
            pnlPerfil.Visible = false;

            pnlActivo.Visible = true;

            foreach (Control c in this.Controls)
            {
                if (c is Panel p && p.Width == 230)
                {
                    foreach (Control btn in p.Controls)
                    {
                        if (btn is Button b)
                        {
                            b.ForeColor = textSidebar;
                            b.Font = new Font("Segoe UI", 11, FontStyle.Regular);
                        }
                    }
                }
            }

            if (btnActivo != null)
            {
                btnActivo.ForeColor = Color.White;
                btnActivo.Font = new Font("Segoe UI", 11, FontStyle.Bold);
                AnimarIndicador(btnActivo.Top);
            }
        }

        private void EstilarTabsTickets()
        {
            if (_viendoAbiertos)
            {
                btnTabAbiertos.BackColor = primaryBlue;
                btnTabAbiertos.ForeColor = Color.White;
                btnTabCerrados.BackColor = cardColor;
                btnTabCerrados.ForeColor = textMuted;
            }
            else
            {
                btnTabCerrados.BackColor = primaryBlue;
                btnTabCerrados.ForeColor = Color.White;
                btnTabAbiertos.BackColor = cardColor;
                btnTabAbiertos.ForeColor = textMuted;
            }
        }

        private async Task CrearTicketAsync()
        {
            if (string.IsNullOrWhiteSpace(txtTicketTitulo.Text) || string.IsNullOrWhiteSpace(txtTicketDesc.Text)) { MostrarToastPersonalizado("Aviso", "Llena todos los campos del reporte."); return; }
            try
            {
                var data = new
                {
                    Titulo = txtTicketTitulo.Text,
                    Descripcion = txtTicketDesc.Text,
                    SerialNumber = miSerial,
                    IPLocal = miIP,
                    Hostname = Environment.MachineName,
                    SistemaOperativo = RuntimeInformation.OSDescription,
                    Procesador = "N/D",
                    MemoriaRAM = "N/D",
                    UsuarioLogueado = Environment.UserName,
                    Dominio = Environment.UserDomainName,
                    Prioridad = cmbPrioridadTicket.SelectedItem?.ToString() ?? "Media"
                };

                var res = await _httpClient.PostAsync(urlCrearTicket, new StringContent(JsonConvert.SerializeObject(data), Encoding.UTF8, "application/json"));
                if (res.IsSuccessStatusCode)
                {
                    MostrarToastPersonalizado("Éxito", "Ticket enviado con éxito al soporte.");
                    txtTicketTitulo.Text = "";
                    txtTicketDesc.Text = "";
                    cmbPrioridadTicket.SelectedIndex = 1;
                    await ObtenerMisTicketsAsync();

                    foreach (Control c in this.Controls)
                    {
                        if (c is Panel p && p.Width == 230)
                        {
                            foreach (Control btn in p.Controls)
                            {
                                if (btn is Button b && b.Text.Contains("Mis Tickets"))
                                {
                                    CambiarPanel(pnlMisTickets, b);
                                }
                            }
                        }
                    }
                }
                else
                {
                    MostrarToastPersonalizado("Error", "No se pudo registrar el ticket en el servidor.");
                }
            }
            catch
            {
                MostrarToastPersonalizado("Error de Red", "No hay conexión con el servidor API.");
            }
        }

        // 🔴 CONSUMO DE LA NUEVA API DE PERFIL (CORREGIDO)
        private async Task CargarPerfilAsync()
        {
            try
            {
                var res = await _httpClient.GetStringAsync($"{urlPerfil}?sn={miSerial}&userWin={Environment.UserName}");
                var json = JObject.Parse(res);

                EjecutarEnUI(() => {
                    lblPName.Text = json["nombre"]?.ToString() ?? "Usuario";
                    lblPEmail.Text = "✉️ " + (json["correo"]?.ToString() ?? "N/A");
                    lblPPhone.Text = "📞 " + (json["telefono"]?.ToString() ?? "N/A");

                    lblPPassword.Text = "🔑 Clave Correo: " + (json["passwordCorreo"]?.ToString() ?? "Sin Asignar");
                    lblPPin.Text = "🖨️ PIN Impresora: " + (json["pinImpresora"]?.ToString() ?? "Sin Asignar");

                    lblPRole.Text = "Puesto: " + (json["puesto"]?.ToString() ?? "N/A");
                    lblPCompany.Text = "Empresa: " + (json["empresa"]?.ToString() ?? "N/A");
                    lblPDepartment.Text = "Área: " + (json["departamento"]?.ToString() ?? "N/A");

                    var activosArr = json["activos"] as JArray;
                    if (activosArr != null)
                    {
                        DataTable dt = new DataTable();
                        dt.Columns.Add("Equipo"); dt.Columns.Add("Etiqueta"); dt.Columns.Add("No. Serie");
                        foreach (var a in activosArr) { dt.Rows.Add($"{a["marca"]} {a["modelo"]}", a["etiquetaInventario"]?.ToString(), a["numeroSerie"]?.ToString()); }
                        dgvActivos.DataSource = dt;
                    }
                });
            }
            catch
            {
                EjecutarEnUI(() => {
                    lblPName.Text = "Equipo No Asignado";
                    lblPEmail.Text = $"User Windows: {Environment.UserName}";
                    lblPPhone.Text = "No hay datos de contacto.";
                    lblPPassword.Text = "🔑 Clave Correo: N/A";
                    lblPPin.Text = "🖨️ PIN Impresora: N/A";
                    lblPRole.Text = "Contacta a Soporte TI para asignación.";
                    lblPCompany.Text = "";
                    lblPDepartment.Text = "";
                    dgvActivos.DataSource = null;
                });
            }
        }

        // 🔴 MANTIENE EL TICKET SELECCIONADO TRAS ACTUALIZAR
        private async Task ObtenerMisTicketsAsync(string idASeleccionar = null)
        {
            try
            {
                var response = await _httpClient.GetStringAsync($"{urlMisTickets}?sn={miSerial}");
                var parsedJson = JToken.Parse(response);
                if (parsedJson is JObject obj && obj["data"] != null) parsedJson = obj["data"];

                _listaTickets = JsonConvert.DeserializeObject<List<TicketModelo>>(parsedJson.ToString()) ?? new List<TicketModelo>();
                EjecutarEnUI(() => { FiltrarTicketsUI(idASeleccionar); });
            }
            catch
            {
                _listaTickets = new List<TicketModelo>();
                EjecutarEnUI(() => { FiltrarTicketsUI(); });
            }
        }

        private void FiltrarTicketsUI(string idASeleccionar = null)
        {
            try
            {
                if (_listaTickets == null) _listaTickets = new List<TicketModelo>();

                var filtrados = _listaTickets.Where(t => _viendoAbiertos ? (t.Estado != "Cerrado" && t.Estado != "Resuelto") : (t.Estado == "Cerrado" || t.Estado == "Resuelto")).ToList();
                DataTable dt = new DataTable();
                dt.Columns.Add("Ticket");
                dt.Columns.Add("Fecha");
                dt.Columns.Add("Asunto");
                dt.Columns.Add("Técnico");
                dt.Columns.Add("Estado");

                foreach (var t in filtrados) dt.Rows.Add(t.Ticket, t.Fecha, t.Asunto, t.Tecnico, t.Estado);
                dgvTickets.DataSource = dt;

                try
                {
                    if (dgvTickets.Columns.Contains("Ticket")) dgvTickets.Columns["Ticket"].Width = 60;
                    if (dgvTickets.Columns.Contains("Fecha")) dgvTickets.Columns["Fecha"].Width = 90;
                    if (dgvTickets.Columns.Contains("Estado")) dgvTickets.Columns["Estado"].Width = 90;
                    if (dgvTickets.Columns.Contains("Técnico")) dgvTickets.Columns["Técnico"].Width = 120;
                }
                catch { }

                bool seleccionado = false;
                if (!string.IsNullOrEmpty(idASeleccionar))
                {
                    foreach (DataGridViewRow row in dgvTickets.Rows)
                    {
                        if (row.Cells["Ticket"].Value != null && row.Cells["Ticket"].Value.ToString() == idASeleccionar)
                        {
                            row.Selected = true;
                            dgvTickets.FirstDisplayedScrollingRowIndex = row.Index;
                            seleccionado = true;
                            break;
                        }
                    }
                }

                if (!seleccionado)
                {
                    txtTicketDetalleChat.Text = "";
                    lblTicketSeleccionadoStatus.Text = "Selecciona un ticket de la lista";
                    txtTicketNuevaRespuesta.Enabled = false;
                    btnResponderTicket.Enabled = false;
                    txtTicketNuevaRespuesta.Text = "Selecciona un ticket para añadir comentarios adicionales.";
                }
            }
            catch { }
        }

        private void DgvTickets_SelectionChanged(object sender, EventArgs e)
        {
            try
            {
                if (dgvTickets.SelectedRows.Count > 0 && dgvTickets.SelectedRows[0].Cells["Ticket"] != null)
                {
                    var celdaTicket = dgvTickets.SelectedRows[0].Cells["Ticket"].Value;
                    if (celdaTicket == null) return;

                    string idTicket = celdaTicket.ToString();
                    var ticketSelect = _listaTickets.FirstOrDefault(t => t.Ticket == idTicket);
                    if (ticketSelect != null)
                    {
                        lblTicketSeleccionadoStatus.Text = $"{ticketSelect.Ticket} - Estado: {ticketSelect.Estado}";
                        txtTicketDetalleChat.Text = ticketSelect.Chat;

                        bool estaAbierto = (ticketSelect.Estado != "Cerrado" && ticketSelect.Estado != "Resuelto");
                        txtTicketNuevaRespuesta.Enabled = estaAbierto;
                        btnResponderTicket.Enabled = estaAbierto;

                        if (estaAbierto)
                        {
                            txtTicketNuevaRespuesta.Text = _placeholderChat;
                        }
                        else
                        {
                            txtTicketNuevaRespuesta.Text = "El ticket está cerrado. No admite más comentarios.";
                        }
                    }
                }
            }
            catch { }
        }

        private async Task ResponderTicketSeleccionado()
        {
            if (dgvTickets.SelectedRows.Count == 0 || string.IsNullOrWhiteSpace(txtTicketNuevaRespuesta.Text) || txtTicketNuevaRespuesta.Text == _placeholderChat) return;
            try
            {
                var celda = dgvTickets.SelectedRows[0].Cells["Ticket"];
                if (celda == null || celda.Value == null) return;

                string idTicketRaw = celda.Value.ToString();
                string idASeleccionar = idTicketRaw; // Lo guardamos en memoria

                string idTicketNum = new string(idTicketRaw.Where(char.IsDigit).ToArray());
                int idTicketInt = string.IsNullOrEmpty(idTicketNum) ? 0 : int.Parse(idTicketNum);

                string comentario = txtTicketNuevaRespuesta.Text;

                btnResponderTicket.Enabled = false;
                btnResponderTicket.Text = "Enviando...";

                var data = new
                {
                    Ticket = idTicketInt.ToString(),
                    Comentario = comentario,
                    SerialNumber = miSerial
                };

                var res = await _httpClient.PostAsync(urlResponderTicket, new StringContent(JsonConvert.SerializeObject(data), Encoding.UTF8, "application/json"));

                if (res.IsSuccessStatusCode)
                {
                    txtTicketNuevaRespuesta.Text = _placeholderChat;
                    await ObtenerMisTicketsAsync(idASeleccionar); // <--- Le decimos al sistema que vuelva a seleccionar el mismo
                    MostrarToastPersonalizado("Enviado", "La respuesta se adjuntó al ticket correctamente.");
                }
                else
                {
                    MostrarToastPersonalizado("Error", "Fallo al enviar respuesta a la API.");
                }
            }
            catch { MostrarToastPersonalizado("Error de Red", "Revisa tu conexión a internet."); }

            btnResponderTicket.Enabled = true;
            btnResponderTicket.Text = "Añadir Comentario";
        }

        // =========================================================================
        // 7. MOTOR SIGNALR Y VIDEO (DUAL ENGINE)
        // =========================================================================
        private async Task InicializarServiciosEnSegundoPlano()
        {
            await Task.Delay(1000);
            _ = Task.Run(async () =>
            {
                try { await IniciarControlRemotoConReintentos(); } catch { }
                try { await ObtenerMisTicketsAsync(); } catch { }
                try { await EjecutarHeartbeatAsync(); } catch { }

                if (!modoEsclavo)
                {
                    latidoTimer = new System.Timers.Timer(60000);
                    latidoTimer.Elapsed += async (s, ev) => { try { await EjecutarHeartbeatAsync(); } catch { } };
                    latidoTimer.AutoReset = true;
                    latidoTimer.Start();
                }
            });
        }

        private async Task IniciarControlRemotoConReintentos()
        {
            if (_hubConnection == null)
            {
                _hubConnection = new HubConnectionBuilder().WithUrl(urlSignalR, options =>
                {
                    options.HttpMessageHandlerFactory = (m) =>
                    {
                        if (m is HttpClientHandler h)
                        {
                            h.ServerCertificateCustomValidationCallback += (sender, cert, chain, sslErrors) => true;
                            try { h.UseProxy = true; h.Proxy = WebRequest.GetSystemWebProxy(); h.DefaultProxyCredentials = CredentialCache.DefaultCredentials; } catch { }
                        }
                        return m;
                    };
                    options.WebSocketConfiguration = conf =>
                    {
                        conf.RemoteCertificateValidationCallback = (sender, cert, chain, sslErrors) => true;
                    };
                }).WithAutomaticReconnect().Build();

                _hubConnection.Closed += async (error) =>
                {
                    if (agenteHibernando) return;
                    EjecutarEnUI(() => { lblStatusSidebar.Text = "Desconectado..."; lblStatusSidebar.ForeColor = Color.Crimson; });
                    _streamingSignalR = false;
                    _streamingWebRTC = false;
                    await Task.Delay(5000);
                    await ConectarSignalRAsincrono();
                };

                Action<string, string> iniciarVideoAccion = (techId, ip) =>
                {
                    if (IsMyIP(ip))
                    {
                        _techConnectionId = techId;
                        _streamingSignalR = true;
                        _streamingWebRTC = false;
                        Task.Run(() => BucleStreamingSignalR(techId));
                    }
                };

                _hubConnection.On("IniciarTransmisionSignalR", iniciarVideoAccion);
                _hubConnection.On("IniciarTransmisionVideo", iniciarVideoAccion);

                _hubConnection.On<string>("DetenerTransmisionSignalR", (ip) => { if (IsMyIP(ip)) _streamingSignalR = false; });
                _hubConnection.On<string>("DetenerTransmisionVideo", (ip) => { if (IsMyIP(ip)) _streamingSignalR = false; });

                _hubConnection.On<string, string>("ReceiveWebRTCOffer", async (techId, sdp) =>
                {
                    if (!string.IsNullOrEmpty(_techConnectionId) && _techConnectionId != techId) return;
                    _techConnectionId = techId;
                    _streamingWebRTC = true;
                    _streamingSignalR = false;
                    await IniciarWebRTC(techId, sdp);
                });

                _hubConnection.On<string, string, int, string>("ReceiveIceCandidate", (techId, candidate, sdpMlineIndex, sdpMid) =>
                {
                    if (_rtcPeerConnection != null && techId == _techConnectionId)
                    {
                        _rtcPeerConnection.addIceCandidate(new RTCIceCandidateInit { candidate = candidate, sdpMLineIndex = (ushort)sdpMlineIndex, sdpMid = sdpMid });
                    }
                });

                _hubConnection.On<string>("DetenerTransmisionWebRTC", (ip) => { if (IsMyIP(ip)) { _streamingWebRTC = false; if (_rtcPeerConnection != null) _rtcPeerConnection.Close("Detenido"); } });

                _hubConnection.On<string, string, string>("OnAccessRequested", (viewerId, ip, techName) =>
                {
                    if (IsMyIP(ip) && !agenteHibernando)
                    {
                        EjecutarEnUI(() =>
                        {
                            System.Media.SystemSounds.Exclamation.Play();
                            MostrarVentanaAgresiva();
                            CambiarPanel(pnlChat, btnMenuChat);
                            DialogResult r = MostrarAlertaProfesional("Permitir conexión", $"Soporte Técnico ('{techName}') solicita conectarse a tu pantalla.\n¿Deseas permitirlo?", true);

                            if (r == DialogResult.Yes)
                            {
                                _hubConnection.InvokeAsync("AcceptAccess", viewerId, ip);
                                AgregarMensajeChat("Sistema", $"Conexión aceptada para {techName}.");
                                ActivarModoChat(techName);
                                _techConnectionId = viewerId;
                                _streamingSignalR = true;
                                _streamingWebRTC = false;
                                Task.Run(() => BucleStreamingSignalR(viewerId));
                            }
                            else
                            {
                                _hubConnection.InvokeAsync("DenyAccess", viewerId, "Rechazado por el usuario.");
                            }
                        });
                    }
                });

                _hubConnection.On<string, string, string, string>("OnForceAccess", async (viewerId, ip, techName, pinIntento) =>
                {
                    if (IsMyIP(ip) && !agenteHibernando)
                    {
                        string pinLimpiado = pinIntento?.Trim();
                        if (pinLimpiado == pinDinamico || ComputeSha256(pinLimpiado) == claveMaestraHash || pinLimpiado == claveMaestraPlanaFallback)
                        {
                            LimpiarHistorialChat();
                            EjecutarEnUI(() =>
                            {
                                MostrarVentanaAgresiva();
                                AgregarMensajeChat("Sistema", $"{techName} ha ingresado de forma forzada/segura.");
                                ActivarModoChat(techName);
                                if (pinLimpiado == pinDinamico) pinDinamico = new Random().Next(100000, 999999).ToString();
                            });

                            await _hubConnection.InvokeAsync("AcceptAccess", viewerId, ip);
                            _techConnectionId = viewerId;
                            _streamingSignalR = true;
                            _streamingWebRTC = false;
                            Task.Run(() => BucleStreamingSignalR(viewerId));
                        }
                        else
                        {
                            await _hubConnection.InvokeAsync("DenyAccess", viewerId, "PIN Incorrecto.");
                        }
                    }
                });

                _hubConnection.On<string, bool>("ReceiveControlMode", (ip, hasControl) => { if (IsMyIP(ip)) _hasFullControl = hasControl; });

                _hubConnection.On<string, int, int, string>("ReceiveInput", (ip, px, py, action) =>
                {
                    if (IsMyIP(ip) && !agenteHibernando && _hasFullControl)
                    {
                        try
                        {
                            int finalX = px; int finalY = py;
                            if (_streamingWebRTC)
                            {
                                Size resReal = ObtenerResolucionReal();
                                double factorX = (double)Screen.PrimaryScreen.Bounds.Width / (resReal.Width - (resReal.Width % 16));
                                double factorY = (double)Screen.PrimaryScreen.Bounds.Height / (resReal.Height - (resReal.Height % 16));
                                finalX = (int)Math.Round(px * factorX);
                                finalY = (int)Math.Round(py * factorY);
                            }
                            SetCursorPos(finalX, finalY);

                            if (action == "click") { mouse_event(0x0002, 0, 0, 0, 0); mouse_event(0x0004, 0, 0, 0, 0); }
                            else if (action == "rightclick") { mouse_event(0x0008, 0, 0, 0, 0); mouse_event(0x0010, 0, 0, 0, 0); }
                        }
                        catch { }
                    }
                });

                _hubConnection.On<string, int, string>("ReceiveKeyboardInput", (ip, keyCode, action) =>
                {
                    if (IsMyIP(ip) && _hasFullControl)
                    {
                        byte vKey = (byte)keyCode;
                        if (action == "keydown") keybd_event(vKey, 0, 0, 0);
                        else if (action == "keyup") keybd_event(vKey, 0, 0x0002, 0);
                    }
                });

                _hubConnection.On<string, string>("ReceiveSystemCommand", (ip, cmd) =>
                {
                    if (IsMyIP(ip))
                    {
                        if (cmd == "shutdown") Process.Start(new ProcessStartInfo("shutdown", "/s /t 5") { CreateNoWindow = true });
                        if (cmd == "restart") Process.Start(new ProcessStartInfo("shutdown", "/r /t 5") { CreateNoWindow = true });
                        if (cmd == "lock") Process.Start(new ProcessStartInfo("rundll32.exe", "user32.dll,LockWorkStation") { CreateNoWindow = true });
                    }
                });

                _hubConnection.On<string, string, string>("ExecuteCommand", async (viewerId, ip, cmd) =>
                {
                    if (IsMyIP(ip))
                    {
                        try
                        {
                            ProcessStartInfo psi = new ProcessStartInfo("cmd", "/c " + cmd) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                            using (Process p = Process.Start(psi))
                            {
                                string res = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                                await _hubConnection.InvokeAsync("SendCmdResult", viewerId, string.IsNullOrWhiteSpace(res) ? "Hecho." : res);
                            }
                        }
                        catch (Exception ex) { await _hubConnection.InvokeAsync("SendCmdResult", viewerId, "Error: " + ex.Message); }
                    }
                });

                _hubConnection.On<string>("GetClipboard", async (ip) =>
                {
                    if (IsMyIP(ip))
                    {
                        string txt = "";
                        EjecutarEnUI(() => { if (Clipboard.ContainsText()) txt = Clipboard.GetText(); });
                        await _hubConnection.InvokeAsync("SendClipboardResult", _techConnectionId, txt);
                    }
                });

                _hubConnection.On<string, string>("SetClipboard", (ip, text) =>
                {
                    if (IsMyIP(ip)) EjecutarEnUI(() => { if (!string.IsNullOrEmpty(text)) Clipboard.SetText(text); });
                });

                _hubConnection.On<string, string>("OnSilentScreenshot", async (viewerId, ip) =>
                {
                    if (IsMyIP(ip))
                    {
                        try
                        {
                            Rectangle bounds = Screen.PrimaryScreen.Bounds;
                            using (Bitmap bmp = new Bitmap(bounds.Width, bounds.Height))
                            {
                                using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(0, 0, 0, 0, bounds.Size);
                                using (MemoryStream ms = new MemoryStream())
                                {
                                    ImageCodecInfo jpgEncoder = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                                    EncoderParameters p = new EncoderParameters(1);
                                    p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 40L);
                                    bmp.Save(ms, jpgEncoder, p);
                                    await _hubConnection.InvokeAsync("SendSilentFrame", viewerId, Convert.ToBase64String(ms.ToArray()));
                                }
                            }
                        }
                        catch { }
                    }
                });

                _hubConnection.On<string, string>("OnRequestProcessList", async (viewerId, ip) =>
                {
                    if (IsMyIP(ip))
                    {
                        var procs = Process.GetProcesses().Select(p => { long r = 0; try { r = p.WorkingSet64; } catch { } return new { PID = p.Id, Proceso = p.ProcessName, Titulo = p.MainWindowTitle, MemoryMB = Math.Round(r / 1048576.0, 2) }; }).OrderByDescending(p => p.MemoryMB).ToList();
                        await _hubConnection.InvokeAsync("SendProcessList", viewerId, JsonConvert.SerializeObject(procs));
                    }
                });

                _hubConnection.On<string, int>("OnKillProcess", (ip, pid) =>
                {
                    if (IsMyIP(ip) && _hasFullControl) { try { Process processToKill = Process.GetProcessById(pid); processToKill.Kill(); } catch { } }
                });

                _hubConnection.On<string, string, string>("ReceiveChatMessage", (ip, sender, msg) =>
                {
                    if (IsMyIP(ip))
                    {
                        EjecutarEnUI(() =>
                        {
                            inicioOculto = false;
                            this.ShowInTaskbar = true;
                            this.Show();
                            this.WindowState = FormWindowState.Normal;
                            this.TopMost = true;
                            this.Activate();
                            this.TopMost = false;

                            AgregarMensajeChat(sender, msg);

                            if (!pnlChat.Visible)
                            {
                                foreach (Control c in this.Controls)
                                    if (c is Panel p && p.Width == 230)
                                        foreach (Control btn in p.Controls)
                                            if (btn is Button b && b.Text.Contains("Chat"))
                                                CambiarPanel(pnlChat, b);
                            }
                        });
                    }
                });

                _hubConnection.On<string>("OnSessionEnded", (ip) =>
                {
                    if (IsMyIP(ip))
                    {
                        _streamingSignalR = false;
                        _streamingWebRTC = false;
                        if (_rtcPeerConnection != null) _rtcPeerConnection.Close("Fin");
                        DesactivarModoChat();
                    }
                });
            }
            await ConectarSignalRAsincrono();
        }

        private async Task ConectarSignalRAsincrono()
        {
            while (!agenteHibernando)
            {
                try
                {
                    if (_hubConnection.State != HubConnectionState.Connected)
                    {
                        await _hubConnection.StartAsync();
                        EjecutarEnUI(() => { lblStatusSidebar.Text = "En Línea (NOC)"; lblStatusSidebar.ForeColor = Color.FromArgb(16, 185, 129); });
                    }
                    break;
                }
                catch
                {
                    EjecutarEnUI(() => { lblStatusSidebar.Text = "Buscando red..."; lblStatusSidebar.ForeColor = Color.Crimson; });
                    await Task.Delay(10000);
                }
            }
        }

        private async void BucleStreamingSignalR(string techId)
        {
            try
            {
                ImageCodecInfo jpgEncoder = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                EncoderParameters p = new EncoderParameters(1);
                p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 50L);
                Stopwatch sw = new Stopwatch();

                Rectangle bounds = Screen.PrimaryScreen.Bounds;
                using (Bitmap bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        while (_streamingSignalR && _hubConnection.State == HubConnectionState.Connected)
                        {
                            sw.Restart();
                            g.CopyFromScreen(0, 0, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);

                            using (MemoryStream ms = new MemoryStream())
                            {
                                bmp.Save(ms, jpgEncoder, p);
                                string base64Str = Convert.ToBase64String(ms.ToArray());

                                await _hubConnection.InvokeAsync("SendLiveFrame", techId, base64Str);
                                await _hubConnection.InvokeAsync("EnviarFramePantalla", techId, base64Str);
                            }

                            sw.Stop();
                            int sleep = 66 - (int)sw.ElapsedMilliseconds;
                            if (sleep > 0) await Task.Delay(sleep);
                        }
                    }
                }
            }
            catch { }
        }

        private async Task IniciarWebRTC(string techId, string remoteSdp)
        {
            try
            {
                if (_rtcPeerConnection != null) { _rtcPeerConnection.Close("Reinicio"); _rtcPeerConnection = null; }
                _rtcPeerConnection = new RTCPeerConnection(new RTCConfiguration { iceServers = new List<RTCIceServer> { new RTCIceServer { urls = "stun:stun.l.google.com:19302" } } });
                _rtcPeerConnection.addTrack(new MediaStreamTrack(new VideoFormat(VideoCodecsEnum.VP8, 96)));
                _rtcPeerConnection.onicecandidate += (candidate) => { if (_hubConnection.State == HubConnectionState.Connected) _hubConnection.InvokeAsync("RelayIceCandidate", techId, candidate.candidate, candidate.sdpMLineIndex, candidate.sdpMid); };
                _rtcPeerConnection.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.offer, sdp = remoteSdp });
                var answer = _rtcPeerConnection.createAnswer(null);
                _rtcPeerConnection.setLocalDescription(answer);
                await _hubConnection.InvokeAsync("RelayWebRTCAnswer", techId, answer.sdp);
                _ = Task.Run(() => BucleStreamingWebRTC());
            }
            catch { }
        }

        private void BucleStreamingWebRTC()
        {
            try
            {
                using (var encoder = new VpxVideoEncoder())
                {
                    uint timestampRTP = 0;
                    Stopwatch sw = new Stopwatch();

                    while (_streamingWebRTC && _hubConnection.State == HubConnectionState.Connected)
                    {
                        if (_rtcPeerConnection == null || _rtcPeerConnection.connectionState != RTCPeerConnectionState.connected) { Thread.Sleep(50); continue; }
                        sw.Restart();
                        Size resReal = ObtenerResolucionReal();
                        Point origen = Screen.PrimaryScreen.Bounds.Location;
                        int targetW = resReal.Width - (resReal.Width % 16);
                        int targetH = resReal.Height - (resReal.Height % 16);
                        if (targetW <= 0 || targetH <= 0) continue;

                        using (Bitmap bmpOriginal = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb))
                        {
                            using (Graphics g = Graphics.FromImage(bmpOriginal)) { g.CopyFromScreen(origen.X, origen.Y, 0, 0, new Size(targetW, targetH), CopyPixelOperation.SourceCopy); }
                            var bmpData = bmpOriginal.LockBits(new Rectangle(0, 0, targetW, targetH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                            byte[] rawBytes = new byte[targetW * targetH * 4];
                            Marshal.Copy(bmpData.Scan0, rawBytes, 0, rawBytes.Length);
                            bmpOriginal.UnlockBits(bmpData);

                            byte[] encodedBuffer = encoder.EncodeVideo(targetW, targetH, rawBytes, VideoPixelFormatsEnum.Bgra, VideoCodecsEnum.VP8);
                            if (encodedBuffer != null && encodedBuffer.Length > 0) { _rtcPeerConnection?.SendVideo(timestampRTP, encodedBuffer); timestampRTP += 3000; }
                        }
                        sw.Stop();
                        int tiempoRestante = 66 - (int)sw.ElapsedMilliseconds;
                        if (tiempoRestante > 0) Thread.Sleep(tiempoRestante);
                    }
                }
            }
            catch { }
        }

        private dynamic RecolectarHardware()
        {
            if (string.IsNullOrEmpty(miSerial))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("cmd", "/c wmic bios get serialnumber") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                    using (Process p = Process.Start(psi))
                    {
                        string output = p.StandardOutput.ReadToEnd();
                        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        if (lines.Length > 1) miSerial = lines[1].Trim();
                    }
                }
                catch { }

                if (string.IsNullOrWhiteSpace(miSerial) || miSerial.Contains("O.E.M"))
                {
                    miSerial = Environment.MachineName;
                }
            }
            miSerial = CleanString(miSerial);

            string ramFija = "N/D";
            try
            {
                MEMORYSTATUSEX memStatus = new MEMORYSTATUSEX();
                memStatus.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref memStatus))
                {
                    ramFija = Math.Round(memStatus.ullTotalPhys / 1073741824.0, 2) + " GB";
                }
            }
            catch { }

            string cpuFijo = "N/D";
            try { cpuFijo = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "N/D")?.ToString() ?? "N/D"; } catch { }

            return new
            {
                Hostname = Environment.MachineName,
                SistemaOperativo = RuntimeInformation.OSDescription,
                Procesador = cpuFijo,
                MemoriaRAM = ramFija,
                SerialNumber = miSerial,
                IPLocal = miIP,
                UsuarioLogueado = Environment.UserName,
                Software = "N/A"
            };
        }

        private async Task EjecutarHeartbeatAsync()
        {
            if (agenteHibernando) return;
            try
            {
                var hw = await Task.Run(() => RecolectarHardware());
                try
                {
                    var json = JsonConvert.SerializeObject(hw);
                    var content = new StringContent(json, Encoding.UTF8, "application/json");
                    await _httpClient.PostAsync(urlActualizar, content);
                }
                catch { }

                if (_hubConnection != null && _hubConnection.State == HubConnectionState.Connected)
                {
                    string serial = CleanString((string)hw.SerialNumber);
                    string ip = (string)hw.IPLocal ?? "0.0.0.0";
                    string host = (string)hw.Hostname ?? "Desconocido";
                    string os = (string)hw.SistemaOperativo ?? "N/A";
                    string cpu = (string)hw.Procesador ?? "N/A";
                    string ram = (string)hw.MemoriaRAM ?? "N/A";
                    await _hubConnection.InvokeAsync("RecibirLatido", serial, ip, host, os, cpu, ram, "N/A");
                }
            }
            catch { }
        }

        private string GetWMI(string clase, string propiedad) { try { using (var searcher = new ManagementObjectSearcher($"SELECT {propiedad} FROM {clase}")) { foreach (var obj in searcher.Get()) return obj[propiedad]?.ToString().Trim(); } } catch { } return "N/D"; }

        private bool IsMyIP(string ip)
        {
            if (string.IsNullOrWhiteSpace(ip)) return false;
            string i = CleanString(ip.Replace("::FFFF:", ""));
            if (string.IsNullOrEmpty(miSerial)) RecolectarHardware();

            if (CleanString(miSerial) == i || CleanString(miIP.Replace("::ffff:", "")) == i || i == "127001" || i == "LOCALHOST") return true;

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus == OperationalStatus.Up)
                    {
                        foreach (UnicastIPAddressInformation uipi in ni.GetIPProperties().UnicastAddresses)
                        {
                            if (CleanString(uipi.Address.ToString().Replace("::ffff:", "")) == i) return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }
    }
}