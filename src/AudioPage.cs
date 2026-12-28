using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace JumpIT
{
    // Aba "Áudio": escolha de microfone e saída, pareamento e medidores.
    public class AudioPage : Panel
    {
        private const string CableUrl = "https://vb-audio.com/Cable/";

        private readonly ComboBox microphones = NewList();
        private readonly ComboBox speakers = NewList();
        private readonly TextBox address = NewInput(170);
        private readonly TextBox code = NewInput(100);
        private readonly TextBox port = NewInput(70);
        private readonly FlatButton connect = new FlatButton { Text = "Ligar áudio", Primary = true };
        private readonly Meter sentMeter = new Meter();
        private readonly Meter receivedMeter = new Meter();
        private readonly StatusLine status = new StatusLine();
        private readonly string settings;
        private AudioLink link;

        public bool Active { get { return link != null; } }

        public AudioPage(string settingsFile)
        {
            settings = settingsFile;
            Dock = DockStyle.Fill;
            Visible = false;
            AutoScroll = true;
            Padding = new Padding(Theme.S(24), Theme.S(16), Theme.S(24), Theme.S(8));

            var column = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            column.Controls.Add(NewLabel("Áudio", 17f, Theme.Text, 0));
            column.Controls.Add(NewLabel("Conversa nos dois sentidos entre os PCs. Use fone de ouvido para evitar eco.", 9.5f, Theme.Muted, 0));

            column.Controls.Add(NewLabel("Microfone deste PC (vai para o outro)", 8.5f, Theme.Muted, 14));
            column.Controls.Add(microphones);
            column.Controls.Add(sentMeter);
            column.Controls.Add(NewLabel("Onde tocar o que vem do outro PC", 8.5f, Theme.Muted, 10));
            column.Controls.Add(speakers);
            column.Controls.Add(receivedMeter);

            var hint = new LinkLabel
            {
                Text = "Para usar como microfone em um jogo ou no Discord, instale o VB-CABLE e toque em \"CABLE Input\".",
                AutoSize = true, LinkColor = Theme.Accent, ForeColor = Theme.Muted, Font = Theme.Font(8.5f),
                MaximumSize = new Size(Theme.S(640), 0), Margin = new Padding(0, Theme.S(4), 0, 0)
            };
            hint.LinkArea = new LinkArea(hint.Text.IndexOf("VB-CABLE", StringComparison.Ordinal), "VB-CABLE".Length);
            hint.LinkClicked += delegate
            {
                try { Process.Start(CableUrl); }
                catch (Exception) { MessageBox.Show(CableUrl, "Abra este endereço no navegador"); }
            };
            column.Controls.Add(hint);

            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Theme.S(14), 0, 0) };
            row.Controls.Add(Field("IP do outro PC (vazio = aguardar)", address));
            row.Controls.Add(Field("Código", code));
            row.Controls.Add(Field("Porta", port));
            connect.Margin = new Padding(0, Theme.S(16), 0, 0);
            row.Controls.Add(connect);
            column.Controls.Add(row);
            status.Width = Theme.S(640);
            column.Controls.Add(status);
            Controls.Add(column);

            FillDevices();
            Restore();
            status.Set("Áudio desligado. No Host, deixe o IP vazio; no Cliente, digite o IP do Host.", Theme.Muted);
            connect.Click += delegate { if (link == null) Start(); else Stop(); };
        }

        private void FillDevices()
        {
            microphones.Items.Add("Não enviar microfone");
            microphones.Items.Add("Microfone padrão do Windows");
            foreach (var name in Wave.Inputs()) microphones.Items.Add(name);
            speakers.Items.Add("Não reproduzir");
            speakers.Items.Add("Saída padrão do Windows");
            foreach (var name in Wave.Outputs()) speakers.Items.Add(name);
            microphones.SelectedIndex = speakers.SelectedIndex = 1;
        }

        private void Start()
        {
            int number;
            IPEndPoint target = null;
            IAudioInput microphone = null;
            IAudioOutput speaker = null;
            if (!int.TryParse(port.Text.Trim(), out number) || number < 1024 || number > 65535)
            {
                status.Set("A porta deve ser um número de 1024 a 65535.", Theme.Warn);
                return;
            }
            try
            {
                string host = address.Text.Trim();
                if (host.Length > 0)
                {
                    var ip = Array.Find(Dns.GetHostAddresses(host), a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (ip == null) { status.Set("Informe um endereço IPv4 válido.", Theme.Warn); return; }
                    target = new IPEndPoint(ip, number);
                    if (code.Text.Trim().Length == 0) { status.Set("Digite o código que aparece no outro PC.", Theme.Warn); return; }
                }
                else if (code.Text.Trim().Length == 0) code.Text = NewCode();

                if (microphones.SelectedIndex > 0) microphone = new Microphone(microphones.SelectedIndex - 2);
                if (speakers.SelectedIndex > 0) speaker = new Speaker(speakers.SelectedIndex - 2);
                link = new AudioLink(microphone, speaker, target, number, code.Text.Trim());
                link.Start();
                SetRunning(true);
                Save();
            }
            catch (Exception e)
            {
                if (link == null)
                {
                    if (microphone != null) microphone.Dispose();
                    if (speaker != null) speaker.Dispose();
                }
                status.Set("Não foi possível ligar o áudio: " + e.Message, Theme.Bad);
            }
        }

        public void Stop()
        {
            if (link == null) return;
            link.Dispose();
            link = null;
            SetRunning(false);
            sentMeter.Value = receivedMeter.Value = 0;
            status.Set("Áudio desligado.", Theme.Muted);
        }

        private void SetRunning(bool on)
        {
            connect.Text = on ? "Desligar áudio" : "Ligar áudio";
            connect.Primary = !on;
            connect.Invalidate();
            microphones.Enabled = speakers.Enabled = address.Enabled = code.Enabled = port.Enabled = !on;
        }

        // Chamado pelo temporizador da janela.
        public void UpdateScreen()
        {
            if (link == null) return;
            sentMeter.Value = link.SentLevel;
            receivedMeter.Value = link.ReceivedLevel;
            if (link.Error != null) status.Set(link.Error, Theme.Bad);
            else if (link.Connected) status.Set("Áudio conectado.", Theme.Good);
            else if (address.Text.Trim().Length == 0) status.Set("Aguardando o outro PC. Código: " + code.Text.Trim(), Theme.Warn);
            else status.Set("Sem resposta. Confira o IP, o código e se o outro PC está aguardando.", Theme.Warn);
        }

        private static string NewCode()
        {
            var bytes = new byte[4];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return (BitConverter.ToUInt32(bytes, 0) % 1000000).ToString("D6");
        }

        private void Restore()
        {
            var values = new[] { "", "", AudioLink.DefaultPort.ToString(), "", "" };
            try
            {
                if (File.Exists(settings))
                {
                    var lines = File.ReadAllLines(settings);
                    for (int i = 0; i < values.Length && i < lines.Length; i++) values[i] = lines[i];
                }
            }
            catch (IOException) { }
            address.Text = values[0];
            code.Text = values[1];
            port.Text = values[2];
            if (values[3].Length > 0 && microphones.Items.Contains(values[3])) microphones.SelectedItem = values[3];
            if (values[4].Length > 0 && speakers.Items.Contains(values[4])) speakers.SelectedItem = values[4];
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settings));
                File.WriteAllLines(settings, new[] { address.Text.Trim(), code.Text.Trim(), port.Text.Trim(),
                    (string)microphones.SelectedItem, (string)speakers.SelectedItem });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static ComboBox NewList()
        {
            return new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = Theme.S(420),
                BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(0, Theme.S(3), 0, 0)
            };
        }

        private static TextBox NewInput(int width)
        {
            return new TextBox
            {
                Width = Theme.S(width), BackColor = Theme.Card, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle, Font = Theme.Font(11.5f), Margin = new Padding(0, Theme.S(3), 0, 0)
            };
        }

        private static Label NewLabel(string text, float size, Color color, int top)
        {
            return new Label
            {
                Text = text, AutoSize = true, ForeColor = color, UseMnemonic = false,
                Font = Theme.Font(size, size >= 14 ? FontStyle.Bold : FontStyle.Regular),
                Margin = new Padding(0, Theme.S(top), 0, 0)
            };
        }

        private static Control Field(string caption, TextBox box)
        {
            var field = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, Theme.S(14), 0) };
            field.Controls.Add(NewLabel(caption, 8.5f, Theme.Muted, 0));
            field.Controls.Add(box);
            return field;
        }

        private class Meter : Control
        {
            private int value;

            public Meter()
            {
                DoubleBuffered = true;
                Size = new Size(Theme.S(420), Theme.S(6));
                Margin = new Padding(0, Theme.S(6), 0, 0);
            }

            public int Value
            {
                set { if (this.value != value) { this.value = value; Invalidate(); } }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                using (var back = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(back, ClientRectangle);
                using (var fill = new SolidBrush(Theme.Good)) e.Graphics.FillRectangle(fill, 0, 0, Width * value / 100, Height);
            }
        }
    }
}
