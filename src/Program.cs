using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("Jump IT Network USB Port")]
[assembly: AssemblyProduct("Jump IT Network USB Port")]
[assembly: AssemblyCompany("Jump IT")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace JumpIT
{
    public class MainForm : Form
    {
        private const string VJoyUrl = "https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0";

        private readonly IJoystickSource joysticks;
        private readonly string settings;
        private readonly Panel content = new Panel { Dock = DockStyle.Fill };
        private readonly Panel clientPage, hostPage;
        private readonly FlatButton clientNav, hostNav, audioNav;
        private readonly AudioPage audioPage;

        private readonly FlowLayoutPanel clientCards = NewCardList();
        private readonly FlowLayoutPanel hostCards = NewCardList();
        private readonly TextBox host = NewInput(170);
        private readonly TextBox sendPort = NewInput(70);
        private readonly TextBox receivePort = NewInput(70);
        private readonly FlatButton send = new FlatButton { Text = "Conectar", Primary = true };
        private readonly FlatButton refresh = new FlatButton { Text = "Atualizar" };
        private readonly FlatButton receive = new FlatButton { Text = "Iniciar host", Primary = true };
        private readonly FlatButton getVJoy = new FlatButton { Text = "Baixar vJoy" };
        private readonly StatusLine sendStatus = new StatusLine();
        private readonly StatusLine receiveStatus = new StatusLine();
        private readonly Label vjoyState = NewLabel("", 9f, Theme.Muted);
        private readonly Timer timer = new Timer { Interval = 50 };
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly List<string> order = new List<string>();   // ordem em que os controles foram marcados

        private Sender sender;
        private Receiver receiver;

        public MainForm(IJoystickSource source, string role, string settingsFile)
        {
            joysticks = source;
            settings = settingsFile;
            Text = "Jump IT Network USB Port";
            Font = Theme.Font(9.5f);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            ClientSize = new Size(Theme.S(900), Theme.S(620));
            MinimumSize = new Size(Theme.S(820), Theme.S(560));
            StartPosition = FormStartPosition.CenterScreen;
            Icon = AppIcon();

            bool isClient = role != "host", isHost = role != "client";
            clientPage = BuildClientPage();
            hostPage = BuildHostPage();
            clientNav = NavButton("Cliente", delegate { Open(clientPage); });
            hostNav = NavButton("Host", delegate { Open(hostPage); });
            audioPage = new AudioPage(Path.Combine(Path.GetDirectoryName(settings), "audio.txt"));
            content.Controls.Add(audioPage);
            audioNav = NavButton("Áudio", delegate { Open(audioPage); });
            Controls.Add(content);
            Controls.Add(BuildSidebar(isClient, isHost));

            send.Click += delegate { if (sender == null) StartSending(); else StopSending(); };
            receive.Click += delegate { if (receiver == null) StartReceiving(); else StopReceiving(); };
            refresh.Click += delegate { RefreshDevices(); };
            getVJoy.Click += delegate { OpenUrl(VJoyUrl); };
            timer.Tick += delegate { UpdateScreen(); };
            FormClosing += delegate { Save(); StopSending(); StopReceiving(); audioPage.Stop(); tray.Visible = false; };

            tray.Icon = Icon;
            tray.Text = Text;
            tray.DoubleClick += delegate { Restore(); };
            Resize += delegate
            {
                // Em uso, minimizar esconde o app na bandeja para não atrapalhar o jogo.
                if (WindowState == FormWindowState.Minimized && (sender != null || receiver != null || audioPage.Active))
                {
                    Hide();
                    tray.Visible = true;
                }
            };

            var saved = Load3();
            host.Text = saved[0];
            sendPort.Text = receivePort.Text = saved[1];
            if (saved[2].Length > 0) order.AddRange(saved[2].Split(','));
            if (isClient) RefreshDevices();
            CheckVJoy();
            receiveStatus.Set("Host parado.", Theme.Muted);
            Open(isClient ? clientPage : hostPage);
            Shown += delegate { ActiveControl = isClient ? (Control)send : receive; };
            timer.Start();
        }

        // ---------- construção da tela ----------

        private Panel BuildSidebar(bool isClient, bool isHost)
        {
            var side = new Panel { Dock = DockStyle.Left, Width = Theme.S(190), BackColor = Theme.Side };
            side.Paint += delegate(object o, PaintEventArgs e)
            {
                Theme.Logo(e.Graphics, new Rectangle(Theme.S(20), Theme.S(22), Theme.S(40), Theme.S(40)));
                using (var big = Theme.Font(12f, FontStyle.Bold))
                    Theme.Write(e.Graphics, "Jump IT", big, Theme.Text, new Rectangle(Theme.S(68), Theme.S(20), Theme.S(115), Theme.S(24)));
                using (var small = Theme.Font(8.5f))
                    Theme.Write(e.Graphics, "Network USB Port", small, Theme.Muted, new Rectangle(Theme.S(68), Theme.S(43), Theme.S(118), Theme.S(20)));
            };
            int y = Theme.S(96);
            foreach (var pair in new[] { new { Button = clientNav, Show = isClient }, new { Button = hostNav, Show = isHost }, new { Button = audioNav, Show = true } })
            {
                if (!pair.Show) continue;
                pair.Button.SetBounds(Theme.S(16), y, Theme.S(158), Theme.S(42));
                side.Controls.Add(pair.Button);
                y += Theme.S(50);
            }
            return side;
        }

        private Panel BuildClientPage()
        {
            var bottom = NewColumn(DockStyle.Bottom, 150);
            bottom.Controls.Add(Row(Field("IP do Host", host), Field("Porta", sendPort), Spaced(send), Spaced(refresh)));
            bottom.Controls.Add(sendStatus);
            return Page("Cliente", "Este PC tem os controles. Marque os que deseja enviar ao PC do simulador.", clientCards, bottom, null);
        }

        private Panel BuildHostPage()
        {
            var top = NewColumn(DockStyle.Top, 92);
            var ips = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            ips.Controls.Add(NewLabel("IP deste PC (clique para copiar):", 9f, Theme.Muted, 9));
            foreach (string address in LocalAddresses())
            {
                string ip = address;
                var chip = new FlatButton { Text = ip, Width = Theme.S(128), Height = Theme.S(32) };
                chip.Click += delegate { Clipboard.SetText(ip); receiveStatus.Set("IP " + ip + " copiado.", Theme.Good); };
                ips.Controls.Add(chip);
                if (ips.Controls.Count > 3) break;
            }
            top.Controls.Add(ips);
            vjoyState.Margin = new Padding(0, Theme.S(9), Theme.S(12), 0);
            getVJoy.Height = Theme.S(30);
            top.Controls.Add(Row(vjoyState, getVJoy));

            var bottom = NewColumn(DockStyle.Bottom, 150);
            bottom.Controls.Add(Row(Field("Porta", receivePort), Spaced(receive)));
            bottom.Controls.Add(receiveStatus);
            return Page("Host", "Este PC roda o simulador. Os controles recebidos aparecem aqui.", hostCards, bottom, top);
        }

        private Panel Page(string title, string subtitle, FlowLayoutPanel cards, Control bottom, Control top)
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(24), Theme.S(16), Theme.S(24), Theme.S(8)), Visible = false };
            var header = NewColumn(DockStyle.Top, 66);
            header.Controls.Add(NewLabel(title, 17f, Theme.Text));
            header.Controls.Add(NewLabel(subtitle, 9.5f, Theme.Muted));
            // A ordem importa: o último adicionado é ancorado primeiro.
            page.Controls.Add(cards);
            page.Controls.Add(bottom);
            if (top != null) page.Controls.Add(top);
            page.Controls.Add(header);
            bottom.Resize += delegate
            {
                foreach (Control c in bottom.Controls) if (c is StatusLine) c.Width = bottom.ClientSize.Width;
            };
            content.Controls.Add(page);
            return page;
        }

        private void Open(Panel page)
        {
            clientPage.Visible = page == clientPage;
            hostPage.Visible = page == hostPage;
            audioPage.Visible = page == audioPage;
            clientNav.Primary = page == clientPage;
            hostNav.Primary = page == hostPage;
            audioNav.Primary = page == audioPage;
            clientNav.Invalidate();
            hostNav.Invalidate();
            audioNav.Invalidate();
        }

        // ---------- cliente ----------

        private void RefreshDevices()
        {
            var keys = new List<string>(order);
            foreach (Control c in new List<Control>(Cards(clientCards))) c.Dispose();
            clientCards.Controls.Clear();
            order.Clear();

            var devices = joysticks.List();
            foreach (var d in devices)
            {
                var card = new DeviceCard(d, true) { Title = d.Name, ButtonCount = d.Buttons };
                card.Subtitle = "USB " + d.Key + "  •  " + d.Axes + " eixos  •  " + d.Buttons + " botões";
                for (int i = 0; i < 6; i++) card.ShownAxes[i] = d.HasAxis(i);
                card.SelectedChanged += delegate(object o, EventArgs e)
                {
                    var changed = (DeviceCard)o;
                    if (changed.Selected) order.Add(changed.Info.Key); else order.Remove(changed.Info.Key);
                    UpdateBadges();
                };
                AddCard(clientCards, card);
            }
            // Restaura as marcações na mesma ordem (a ordem define o número do vJoy).
            foreach (var key in keys)
            {
                var card = Cards(clientCards).Find(c => !c.Selected && c.Info.Key == key);
                if (card != null) card.Selected = true;
            }
            if (devices.Count == 0)
                sendStatus.Set("Nenhum controle encontrado. Conecte e clique em Atualizar.", Theme.Warn);
            else
                sendStatus.Set("Pronto para conectar.", Theme.Muted);
        }

        private void UpdateBadges()
        {
            var selected = SelectedCards();
            foreach (var card in Cards(clientCards)) card.SetBadge(null);
            for (int i = 0; i < selected.Count; i++) selected[i].SetBadge("vJoy " + (i + 1));
        }

        private List<DeviceCard> SelectedCards()
        {
            var result = new List<DeviceCard>();
            var free = Cards(clientCards).FindAll(c => c.Selected);
            foreach (var key in order)
            {
                var card = free.Find(c => c.Info.Key == key);
                if (card == null) continue;
                result.Add(card);
                free.Remove(card);
            }
            return result;
        }

        private void StartSending()
        {
            var devices = new List<JoystickInfo>();
            foreach (var card in SelectedCards()) devices.Add(card.Info);
            int port;
            if (devices.Count == 0) { sendStatus.Set("Marque pelo menos um controle.", Theme.Warn); return; }
            if (host.Text.Trim().Length == 0) { sendStatus.Set("Digite o IP que aparece na tela do Host.", Theme.Warn); return; }
            if (!TryPort(sendPort, out port)) { sendStatus.Set("A porta deve ser um número de 1024 a 65535.", Theme.Warn); return; }
            try
            {
                var address = Array.Find(Dns.GetHostAddresses(host.Text.Trim()), a => a.AddressFamily == AddressFamily.InterNetwork);
                if (address == null) { sendStatus.Set("Informe um endereço IPv4 válido.", Theme.Warn); return; }
                sender = new Sender(joysticks, devices, new IPEndPoint(address, port));
                sender.Start();
                SetSending(true);
                Save();
            }
            catch (Exception e) { sendStatus.Set("Não foi possível conectar: " + e.Message, Theme.Bad); }
        }

        private void StopSending()
        {
            if (sender == null) return;
            sender.Dispose();
            sender = null;
            SetSending(false);
            sendStatus.Set("Desconectado.", Theme.Muted);
        }

        private void SetSending(bool on)
        {
            send.Text = on ? "Desconectar" : "Conectar";
            send.Primary = !on;
            send.Invalidate();
            host.Enabled = sendPort.Enabled = refresh.Enabled = clientCards.Enabled = !on;
        }

        // ---------- host ----------

        private void CheckVJoy()
        {
            bool installed = VJoyOutput.Installed;
            vjoyState.Text = installed
                ? "vJoy instalado. Crie um dispositivo no 'Configure vJoy' para cada controle."
                : "Falta o vJoy, o joystick virtual usado pelo Host.";
            vjoyState.ForeColor = installed ? Theme.Muted : Theme.Warn;
            getVJoy.Visible = !installed;
        }

        private void StartReceiving()
        {
            int port;
            if (!TryPort(receivePort, out port)) { receiveStatus.Set("A porta deve ser um número de 1024 a 65535.", Theme.Warn); return; }
            VJoyOutput output = null;
            try
            {
                output = VJoyOutput.Create();
                receiver = new Receiver(output, port);
                receiver.Start();
                receive.Text = "Parar host";
                receive.Primary = false;
                receive.Invalidate();
                receivePort.Enabled = false;
                Save();
            }
            catch (Exception e) { receiveStatus.Set(e.Message, Theme.Bad); }
            CheckVJoy();
        }

        private void StopReceiving()
        {
            if (receiver == null) return;
            receiver.Dispose();
            receiver = null;
            receive.Text = "Iniciar host";
            receive.Primary = true;
            receive.Invalidate();
            receivePort.Enabled = true;
            foreach (Control c in new List<Control>(Cards(hostCards))) c.Dispose();
            hostCards.Controls.Clear();
            receiveStatus.Set("Host parado.", Theme.Muted);
        }

        private void ShowReceived(List<DeviceState> states)
        {
            var cards = Cards(hostCards);
            bool sameSet = cards.Count == states.Count;
            for (int i = 0; sameSet && i < states.Count; i++) sameSet = (int)cards[i].Tag == states[i].Slot;
            if (!sameSet)
            {
                foreach (Control c in cards) c.Dispose();
                hostCards.Controls.Clear();
                foreach (var s in states)
                {
                    var card = new DeviceCard(null, false) { Tag = s.Slot, Title = "Controle " + s.Slot, Subtitle = "Recebido do Cliente" };
                    card.SetBadge("vJoy " + s.Slot);
                    AddCard(hostCards, card);
                }
                cards = Cards(hostCards);
            }
            for (int i = 0; i < states.Count; i++) cards[i].SetState(states[i]);
        }

        // ---------- atualização ----------

        private void UpdateScreen()
        {
            audioPage.UpdateScreen();
            if (sender != null)
            {
                if (sender.Error != null) sendStatus.Set(sender.Error, Theme.Bad);
                else if (sender.LatencyMs < 0) sendStatus.Set(sender.Status, Theme.Warn);
                else sendStatus.Set(sender.Status + "  Ida e volta: " + sender.LatencyMs + " ms.",
                    sender.Status.StartsWith("Conectado") ? Theme.Good : Theme.Warn);
            }
            if (receiver != null)
            {
                var states = receiver.Snapshot();
                ShowReceived(states);
                if (receiver.Error != null) receiveStatus.Set(receiver.Error, Theme.Bad);
                else receiveStatus.Set(receiver.Status, states.Count > 0 ? Theme.Good : Theme.Warn);
            }
            if (!clientPage.Visible || WindowState == FormWindowState.Minimized) return;
            foreach (var card in Cards(clientCards))
            {
                var s = new DeviceState();
                if (joysticks.Read(card.Info, s)) card.SetState(s);
            }
        }

        public void Restore()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            tray.Visible = false;
        }

        // ---------- apoio ----------

        private static List<DeviceCard> Cards(Control list)
        {
            var result = new List<DeviceCard>();
            foreach (Control c in list.Controls) result.Add((DeviceCard)c);
            return result;
        }

        private static void AddCard(FlowLayoutPanel list, DeviceCard card)
        {
            card.Width = CardWidth(list);
            list.Controls.Add(card);
        }

        private static int CardWidth(Control list)
        {
            return Math.Max(Theme.S(300), list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - Theme.S(2));
        }

        private static FlowLayoutPanel NewCardList()
        {
            var list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            list.Resize += delegate { foreach (Control c in list.Controls) c.Width = CardWidth(list); };
            return list;
        }

        private static FlowLayoutPanel NewColumn(DockStyle dock, int height)
        {
            return new FlowLayoutPanel { Dock = dock, Height = Theme.S(height), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        }

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Theme.S(6), 0, 0) };
            row.Controls.AddRange(controls);
            return row;
        }

        private static Control Field(string caption, TextBox box)
        {
            var field = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, Theme.S(14), 0) };
            field.Controls.Add(NewLabel(caption, 8.5f, Theme.Muted));
            field.Controls.Add(box);
            return field;
        }

        private static Control Spaced(Control c)
        {
            c.Margin = new Padding(0, Theme.S(16), Theme.S(10), 0);
            return c;
        }

        private static TextBox NewInput(int width)
        {
            return new TextBox
            {
                Width = Theme.S(width), BackColor = Theme.Card, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle, Font = Theme.Font(11.5f), Margin = new Padding(0, Theme.S(3), 0, 0)
            };
        }

        private static Label NewLabel(string text, float size, Color color, int top = 0)
        {
            return new Label
            {
                Text = text, AutoSize = true, ForeColor = color, UseMnemonic = false,
                Font = Theme.Font(size, size >= 14 ? FontStyle.Bold : FontStyle.Regular),
                Margin = new Padding(0, Theme.S(top), Theme.S(8), 0)
            };
        }

        private static FlatButton NavButton(string text, EventHandler click)
        {
            var b = new FlatButton { Text = text };
            b.Click += click;
            return b;
        }

        private static bool TryPort(TextBox box, out int port)
        {
            return int.TryParse(box.Text.Trim(), out port) && port >= 1024 && port <= 65535;
        }

        private string[] Load3()
        {
            var result = new[] { "", Protocol.DefaultPort.ToString(), "" };
            try
            {
                if (File.Exists(settings))
                {
                    var lines = File.ReadAllLines(settings);
                    for (int i = 0; i < 3 && i < lines.Length; i++) result[i] = lines[i];
                }
            }
            catch (IOException) { }
            return result;
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settings));
                File.WriteAllLines(settings, new[] { host.Text.Trim(), sendPort.Text.Trim(), string.Join(",", order.ToArray()) });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static List<string> LocalAddresses()
        {
            // Só placas ativas com gateway ou VPN (ex.: Tailscale), para não listar adaptadores virtuais.
            var result = new List<string>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                var p = nic.GetIPProperties();
                foreach (var a in p.UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a.Address)) continue;
                    var bytes = a.Address.GetAddressBytes();
                    bool tailscale = bytes[0] == 100 && bytes[1] >= 64 && bytes[1] < 128;
                    if (tailscale || p.GatewayAddresses.Count > 0) result.Add(a.Address.ToString());
                }
            }
            return result;
        }

        private static void OpenUrl(string url)
        {
            try { Process.Start(url); }
            catch (Exception) { MessageBox.Show(url, "Abra este endereço no navegador"); }
        }

        private static Icon AppIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { return SystemIcons.Application; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); tray.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            bool first;
            using (new Mutex(true, "JumpITNetworkUSBPort", out first))
            {
                if (!first)
                {
                    MessageBox.Show("O Jump IT já está aberto. Veja a barra de tarefas ou a bandeja do sistema.", "Jump IT Network USB Port");
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // O instalador grava role.txt: client, host ou both. Sem o arquivo, mostra os dois.
                string roleFile = Path.Combine(Application.StartupPath, "role.txt");
                string role = File.Exists(roleFile) ? File.ReadAllText(roleFile).Trim() : "both";
                string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"JumpITUSB\config.txt");
                Application.Run(new MainForm(new Joysticks(), role, settings));
            }
        }
    }
}
